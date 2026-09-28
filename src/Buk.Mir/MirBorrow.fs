// What this file is:
// MirBorrow is the facade of MIR boundary loan reconstruction.
// What it does:
// Runs one function through the borrow pipeline (index, affine facts, loan issue, forwarding, exports, accesses and solve) and reports the boundary conflicts of a program.
// Why and how:
// The stages live in the Borrow* modules and talk through the records of BorrowModel; this facade fixes their order and owns the per-function caches (D3 module 13). Point order preserves loan explanations without trusting producer summaries.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirBorrow =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine
    open BorrowRecovery
    open BorrowIssue
    open BorrowForwarding
    open BorrowExports
    open BorrowSolve
    open BorrowAccesses

    let internal verifyBoundaryLoans
        (program: BoundaryLoanProgram)
        (canonicalDisjointFunctionId: FunctionId option)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        let builtins = program.Builtins
        let constructors = program.Constructors
        let typeApplications = program.TypeApplications
        let typeDefinitions = program.TypeDefinitions
        let fixedArrays = program.FixedArrays
        let crossingState = program.Crossing
        let functions = program.Functions
        let closureCaptures = program.ClosureCaptures
        let importedFunctions = program.ImportedFunctions
        let interfaceMethods = program.InterfaceMethods
        let conformances = program.Conformances

        let blocks, localTypes, storeCounts, immutableInitializers =
            indexFunction mutableLocals function'

        let functionPoints = Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>()

        let pointsFor = pointsFor functionPoints

        let pointIds = pointsFor function'

        let callableRelations = program.CallableRelations

        let callFacts =
            { Functions = functions
              Imports = importedFunctions
              InterfaceMethods = interfaceMethods
              Definitions = typeDefinitions
              CallableRelations = callableRelations }

        let point block index = pointIds[(block, index)]

        let edges =
            [ for block in function'.Blocks do
                  for index = 0 to block.Instructions.Length - 1 do
                      yield point block.Id index, point block.Id (index + 1)

                  for target in successors block.Terminator do
                      match pointIds.TryGetValue((target, 0)) with
                      | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint
                      | _ -> () ]


        let affine = affineScope callFacts function' pointIds

        let affineFacts = collectAffineFacts blocks affine pointIds function'

        let boundaryFacts: BorrowBoundaryFacts =
            { Calls = callFacts
              Constructors = constructors
              TypeApplications = typeApplications
              FixedArrays = fixedArrays
              Conformances = conformances }

        let snapshots = snapshotSources ignore function'

        let argumentTemporaries =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, value) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] when
                    not (mutableLocals.Contains local)
                    && not (program.SourceLocals.Contains(function'.FunctionId, local))
                    ->
                    Some(local, value)
                | _ -> None)
            |> Map.ofList

        let originFacts: BorrowOriginFacts =
            { Boundary = boundaryFacts
              Blocks = blocks
              Initializers = immutableInitializers
              Affine = affine
              Snapshots = snapshots
              ArgumentTemporaries = argumentTemporaries }

        let resolvedCall = resolvedCall originFacts

        let entries =
            [ for block in function'.Blocks do
                  for index, instruction in block.Instructions |> List.indexed do
                      yield
                          point block.Id index,
                          Some(point block.Id (index + 1)),
                          Some instruction,
                          instructionValues instruction

                  yield point block.Id block.Instructions.Length, None, None, terminatorValues block.Terminator ]

        let issues = ResizeArray<LoanIssue * ResizeArray<Place>>()
        let structuredReservations = ResizeArray<ChangeReservation>()
        let structuredSharedLoans = HashSet<LoanId>()
        let disjointLoans = ResizeArray<LoanId * LoanId>()
        let sharedStrongClaims = ResizeArray<SharedStrongClaim>()
        let sharedLoanBackings = ResizeArray<LoanId * BackingId>()
        let carrierGuardIds = HashSet<LoanId>()
        let unprovenIndexSources = ResizeArray<Place>()
        let loanKills = ResizeArray<LoanId * PointId>()
        let recoveryProblem: BorrowRecoveryProblem = { Problem = None; Rule = None }

        for predecessor in function'.Blocks do
            match initializationDescriptor typeDefinitions predecessor.Terminator with
            | Some(arrayType, _, _, _) ->
                let result =
                    { Kind = MirInvokeSuccess predecessor.Id
                      Type = arrayType }

                if resolvedCall result |> Option.exists borrowsResult then
                    let success =
                        match predecessor.Terminator with
                        | Some(MirBoxCreate(_, _, _, success, _, _))
                        | Some(MirSystemBoxAllocate(_, _, _, success, _, _)) -> success
                        | _ -> invalidOp "initializer descriptor has no success edge"

                    let occurrences =
                        entries
                        |> List.collect (fun (at, _, instruction, roots) ->
                            roots
                            |> List.collect values
                            |> List.filter ((=) result)
                            |> List.map (fun _ -> at, instruction))

                    let materialized =
                        match occurrences, Map.tryFind success blocks with
                        | [ at, Some(MirStoreLocal(local, value)) ], Some block when
                            value = result && not (mutableLocals.Contains local)
                            ->
                            block.Instructions
                            |> List.indexed
                            |> List.exists (fun (index, instruction) ->
                                point block.Id index = at
                                && instruction = MirStoreLocal(local, result)
                                && (block.Instructions
                                    |> List.take index
                                    |> List.forall (function
                                        | MirDeclareLocal _ -> true
                                        | _ -> false)))
                        | _ -> false

                    if not materialized then
                        RecoveryProblem.set recoveryProblem
                        <| Some "MIR061 initializer result requires immediate immutable storage"
            | None -> ()

        let backingClaimByLocal =
            collectSharedClaims originFacts function' pointIds sharedStrongClaims entries

        let boundaryViewTypes = program.ViewTypes
        let boundaryBorrowTypes = program.BorrowTypes

        let recoveryGraphs = Dictionary<FunctionId, BorrowStoreGraph>()

        let graphFor = graphFor boundaryFacts functionPoints recoveryGraphs

        let invokedEnvironments = (graphFor function').Environments

        let reachingStores =
            Dictionary<
                FunctionId * PointId * LocalId * PlaceProjection list,
                (PointId * MirValue * PlaceProjection list) list * bool * bool * PointId list
             >()

        let recoveryFacts: BorrowRecoveryFacts =
            { Builtins = builtins
              TypeParameters = program.TypeParameters
              CopyBound = program.CopyBound
              CanonicalDisjointFunctionId = canonicalDisjointFunctionId
              Boundary = boundaryFacts
              Function = function'
              FunctionPoints = functionPoints
              Graphs = recoveryGraphs
              ReachingStores = reachingStores
              BorrowTypes = boundaryBorrowTypes
              CallableTypes = program.CallableTypes
              CanHoldCallable = program.CanHoldCallable
              Blocks = blocks
              StoreCounts = storeCounts
              MutableLocals = mutableLocals
              PointIds = pointIds
              Problem = recoveryProblem }

        let stableOwnerTypes = program.StableOwnerTypes

        let ownerPathState: BorrowOwnerPathState = { Work = 0; Cutoff = false }
        let repeatedAllocations = Dictionary<PointId, bool>()

        let collectedLoans: BorrowCollectedLoans =
            { Issues = issues
              DisjointLoans = disjointLoans
              SameAuthorityLoans = ResizeArray()
              SharedLoanBackings = sharedLoanBackings
              CarrierGuardIds = carrierGuardIds
              RawPointerLoans = HashSet<LoanId>()
              SourceGuards = HashSet<LoanId>()
              UnprovenIndexSources = unprovenIndexSources
              LoanKills = loanKills
              LocalTypes = localTypes
              StructuredReservations = structuredReservations
              StructuredSharedLoans = structuredSharedLoans
              SharedStrongClaims = sharedStrongClaims
              NextLoan = 0 }

        let retentions = callRetentions originFacts recoveryFacts entries

        collectLoans originFacts recoveryFacts collectedLoans entries retentions backingClaimByLocal

        forwardLoans
            originFacts
            recoveryFacts
            collectedLoans
            closureCaptures
            boundaryViewTypes
            repeatedAllocations
            entries
            retentions
            invokedEnvironments

        verifyBoundaryExports
            program.RelationCatalog
            (Map.tryFind function'.FunctionId program.ContractStates
             |> Option.map _.RelationState)
            (program.Templates.Contains function'.FunctionId)
            originFacts
            recoveryFacts
            collectedLoans
            entries

        let accessFacts: BorrowAccessFacts =
            { AffineFacts = affineFacts
              Edges = edges
              Crossing = crossingState
              StableOwnerTypes = stableOwnerTypes
              OwnerPaths = ownerPathState
              RepeatedAllocations = repeatedAllocations }

        // A use that needs write authority from a downgraded token is the user's SEM202
        // (OD2b); the solve still runs, but reports the rule instead of conflicts.
        BorrowTokenReach.firstSharedWrite
            typeDefinitions
            (Map.tryFind function'.FunctionId program.DeclaredLocals
             |> Option.defaultValue Set.empty)
            (Map.tryFind function'.FunctionId program.PatternLocals
             |> Option.defaultValue Set.empty)
            function'
        |> Option.iter (fun (location, local, source) ->
            RecoveryProblem.setRule
                recoveryProblem
                { Rule = SharedTokenWrite source
                  FunctionId = function'.FunctionId
                  Location = Some location
                  SourceLocal = local }
                "MIR067 a write token reached through shared access lends no write authority")

        solveAccesses originFacts recoveryFacts collectedLoans accessFacts entries

    let boundaryConflicts
        checkWork
        select
        builtins
        (contractStates: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (functions: MirFunction list)
        =
        let functionsById =
            functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let crossingState = createCrossingFacts builtins typeDefinitions fixedArrays
        let closureCaptures = closureCaptureParameters checkWork body functions

        let program =
            lazy
                (boundaryLoanProgram
                    builtins
                    (body.TypeConstructors
                     |> List.map (fun constructor -> constructor.TypeId, constructor)
                     |> Map.ofList)
                    (body.TypeApplications
                     |> List.map (fun application -> application.TypeId, application)
                     |> Map.ofList)
                    typeDefinitions
                    fixedArrays
                    crossingState
                    functionsById
                    closureCaptures
                    (body.ImportedFunctions
                     |> List.map (fun imported -> imported.FunctionId, imported)
                     |> Map.ofList)
                    interfaceMethods
                    body.Conformances
                    contractStates
                    (Set.ofList body.SourceLocals)
                    (Set.ofList body.SourcePatternLocals)
                    body.FunctionApplications
                    (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                    (MirFacts.genericParameterTypes body)
                    (MirFacts.copyBoundTypes body))

        functions
        |> List.collect (fun function' ->
            let mutableLocals =
                (function'.Parameters
                 |> List.choose (fun parameter ->
                     if parameter.Mode = Change then
                         Some parameter.LocalId
                     else
                         None))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, true, _) -> Some local
                           | _ -> None)))
                |> Set.ofList

            verifyBoundaryLoans program.Value body.CanonicalDisjointFunctionId mutableLocals function'
            |> snd
            |> select)
