// What this file is:
// MirBorrow is the facade of MIR boundary loan reconstruction and the owner of borrow certificates.
// What it does:
// Runs one function through the borrow pipeline (affine facts, loan issue, forwarding, exports, accesses and solve) over MirFacts' shared function structures and reports the boundary conflicts of a program. A clean result is staged as a borrow certificate; admission publishes the certificates of an accepted phase.
// Why and how:
// The stages live in the Borrow* modules and talk through the records of BorrowModel; this facade fixes their order. A certificate holds the BorrowEnvironment catalogs, the function, its mutable, canonical and aggregate-store facts and every callee row it read, found or absent. A later phase or retained candidate reuses it only when all of these match and the value sharing of root and callees corresponds (sameFunctions); otherwise the solver runs. Point order preserves loan explanations without trusting producer summaries.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

// Certificates contain immutable inputs and actual positive/negative body reads.
// Recovery graphs, crossing state, call memos and prior phase wrappers never escape.
type internal BorrowEnvironment =
    { Builtins: BuiltinTypes
      Constructors: Map<TypeId, MirTypeConstructor>
      Applications: Map<TypeId, MirTypeApplication>
      Definitions: Map<TypeId, MirTypeDefinition>
      Arrays: Map<TypeId, MirFixedArray>
      Captures: Map<FunctionId, Set<LocalId>>
      ScopeBodies: Set<FunctionId>
      Imports: Map<FunctionId, MirImportedFunction>
      InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
      Conformances: MirConformance list
      Contracts: Map<FunctionId, MirContractStates>
      SourceLocals: Set<FunctionId * LocalId>
      DeclaredLocals: Map<FunctionId, Set<LocalId>>
      PatternLocals: Map<FunctionId, Set<LocalId>>
      Templates: Set<FunctionId>
      TypeParameters: Set<TypeId>
      CopyBound: CopyBounds<TypeId> }

type internal BorrowCertificate =
    private
        { Function: MirFunction
          MutableLocals: Set<LocalId>
          CanonicalDisjoint: FunctionId option
          AggregateStores: Set<BlockId * int>
          Reads: (FunctionId * MirFunction option) list }

type internal BorrowCertificates = private BorrowCertificates of BorrowEnvironment * Map<FunctionId, BorrowCertificate>

// One verification invocation stages candidates; only admission publishes them.
type internal BorrowReuse =
    private
        { Previous: BorrowCertificates list
          mutable Current: (BoundaryLoanProgram * BorrowEnvironment * BorrowCertificates list) option
          Candidates: Dictionary<FunctionId, BorrowCertificate>
          mutable Attempts: int64
          mutable Hits: int64
          mutable Captured: int64
          mutable Crossing: int64 }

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
    open BorrowAccesses
    open BorrowSolve

    let borrowReuseFrom previous =
        { Previous = previous
          Current = None
          Candidates = Dictionary()
          Attempts = 0L
          Hits = 0L
          Captured = 0L
          Crossing = 0L }

    let borrowReuse previous =
        borrowReuseFrom (Option.toList previous)

    let borrowReuseCounts (reuse: BorrowReuse) =
        [ "borrow-attempts", reuse.Attempts
          "borrow-hits", reuse.Hits
          "borrow-captured", reuse.Captured
          "borrow-crossing", reuse.Crossing ]

    let private environment (program: BoundaryLoanProgram) =
        { Builtins = program.Builtins
          Constructors = program.Constructors
          Applications = program.TypeApplications
          Definitions = program.TypeDefinitions
          Arrays = program.FixedArrays
          Captures = program.ClosureCaptures
          ScopeBodies = program.ScopeBodies
          Imports = program.ImportedFunctions
          InterfaceMethods = program.InterfaceMethods
          Conformances = MirFacts.conformanceRows program.Conformances
          Contracts = program.ContractStates
          SourceLocals = program.SourceLocals
          DeclaredLocals = program.DeclaredLocals
          PatternLocals = program.PatternLocals
          Templates = program.Templates
          TypeParameters = program.TypeParameters
          CopyBound = program.CopyBound }

    let private compatibleCertificates (reuse: BorrowReuse) program =
        match reuse.Current with
        | Some(previousProgram, _, compatible) when obj.ReferenceEquals(previousProgram, program) -> compatible
        | _ ->
            let current = environment program

            let compatible =
                reuse.Previous
                |> List.filter (fun (BorrowCertificates(previous, _)) -> previous = current)

            reuse.Candidates.Clear()
            reuse.Current <- Some(program, current, compatible)
            compatible

    // Structural equality alone erases sharing that structured callback and closure
    // loan sets observe. Compare the joint caller/callee graph in both directions.
    // When any row was rebuilt, even unchanged rows register their value identities.
    let internal sameFunctions (pairs: (MirFunction * MirFunction) list) =
        if
            pairs
            |> List.forall (fun (previous, current) -> obj.ReferenceEquals(previous, current))
        then
            true
        elif pairs |> List.exists (fun (previous, current) -> previous <> current) then
            false
        else
            let forward = Dictionary<MirValue, MirValue>(HashIdentity.Reference)
            let backward = Dictionary<MirValue, MirValue>(HashIdentity.Reference)
            let pending = Stack<MirValue * MirValue>()

            let roots (function': MirFunction) =
                [ for block in function'.Blocks do
                      for instruction in block.Instructions do
                          yield! MirInstruction.values instruction

                          match MirInstruction.argumentWindow instruction with
                          | Some(_, Some value) -> yield value
                          | _ -> ()

                      yield! MirTerminator.blockValues block.Terminator ]

            for previous, current in pairs do
                List.zip (roots previous) (roots current) |> List.iter pending.Push

            let mutable equal = true

            while equal && pending.Count > 0 do
                let previous, current = pending.Pop()

                match forward.TryGetValue previous, backward.TryGetValue current with
                | (true, expected), (true, original) ->
                    equal <-
                        obj.ReferenceEquals(expected, current)
                        && obj.ReferenceEquals(original, previous)
                | (false, _), (false, _) ->
                    forward.Add(previous, current)
                    backward.Add(current, previous)

                    List.zip (MirValue.children previous) (MirValue.children current)
                    |> List.iter pending.Push
                | _ -> equal <- false

            equal

    let private currentCertificate
        (program: BoundaryLoanProgram)
        canonicalDisjoint
        mutableLocals
        (function': MirFunction)
        (certificate: BorrowCertificate)
        =
        if
            certificate.MutableLocals <> mutableLocals
            || certificate.CanonicalDisjoint <> canonicalDisjoint
            || certificate.AggregateStores
               <> (Map.tryFind function'.FunctionId program.AggregateProjectionStores
                   |> Option.defaultValue Set.empty)
        then
            None
        elif
            obj.ReferenceEquals(certificate.Function, function')
            && (certificate.Reads
                |> List.forall (fun (target, expected) ->
                    match expected, Map.tryFind target program.Functions with
                    | None, None -> true
                    | Some expected, Some current -> obj.ReferenceEquals(expected, current)
                    | _ -> false))
        then
            Some certificate
        else
            let currentReads =
                certificate.Reads
                |> List.map (fun (target, _) -> target, Map.tryFind target program.Functions)

            let pairs = ResizeArray<MirFunction * MirFunction>()
            pairs.Add(certificate.Function, function')

            let readsMatch =
                List.zip certificate.Reads currentReads
                |> List.forall (fun ((_, expected), (_, current)) ->
                    match expected, current with
                    | None, None -> true
                    | Some expected, Some current ->
                        pairs.Add(expected, current)
                        true
                    | _ -> false)

            if readsMatch && sameFunctions (Seq.toList pairs) then
                Some
                    { certificate with
                        Function = function'
                        Reads = currentReads }
            else
                None

    let borrowCertificates (reuse: BorrowReuse) =
        match reuse.Current with
        | Some(_, current, _) when reuse.Candidates.Count > 0 ->
            Some(BorrowCertificates(current, reuse.Candidates |> Seq.map (fun row -> row.Key, row.Value) |> Map.ofSeq))
        | _ -> None

    let hasBorrowCertificate (reuse: BorrowReuse) functionId = reuse.Candidates.ContainsKey functionId

    let private currentBorrowCertificate reuse program canonicalDisjoint mutableLocals (function': MirFunction) =
        compatibleCertificates reuse program
        |> List.tryPick (fun (BorrowCertificates(_, functions)) ->
            Map.tryFind function'.FunctionId functions
            |> Option.bind (currentCertificate program canonicalDisjoint mutableLocals function'))

    let private acceptBorrowCertificate reuse (function': MirFunction) certificate =
        reuse.Hits <- reuse.Hits + 1L
        reuse.Candidates[function'.FunctionId] <- certificate

    // The flow owner can consume the same proof without running a second loan check.
    // A miss stages nothing; the ordinary verifier retains its original attempt order.
    let reuseBoundaryLoans reuse program canonicalDisjoint mutableLocals function' =
        match currentBorrowCertificate reuse program canonicalDisjoint mutableLocals function' with
        | Some certificate ->
            reuse.Attempts <- reuse.Attempts + 1L
            acceptBorrowCertificate reuse function' certificate
            true
        | None -> false

    // The immutable locals stored exactly once that are not source locals. A source
    // pattern binding is a named local too: its value was evaluated where it bound, so a
    // use of it carries its loans (a defer's capture of a BA10 alias) and never evaluates
    // its initializer again.
    let private argumentTemporaries
        (program: BoundaryLoanProgram)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        let patternLocals =
            Map.tryFind function'.FunctionId program.PatternLocals
            |> Option.defaultValue Set.empty

        function'.Blocks
        |> List.collect _.Instructions
        |> List.choose (function
            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) -> Some(local, value)
            | _ -> None)
        |> List.groupBy fst
        |> List.choose (fun (local, stores) ->
            match stores with
            | [ _, value ] when
                not (mutableLocals.Contains local)
                && not (program.SourceLocals.Contains(function'.FunctionId, local))
                && not (patternLocals.Contains local)
                ->
                Some(local, value)
            | _ -> None)
        |> Map.ofList

    // A borrowing initializer's result must be stored immediately into immutable
    // storage at the start of its success block.
    let private rejectUnmaterializedInitializers
        (originFacts: BorrowOriginFacts)
        (mutableLocals: Set<LocalId>)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        (function': MirFunction)
        entries
        (recoveryProblem: BorrowRecoveryProblem)
        =
        let typeDefinitions = originFacts.Boundary.Calls.Definitions
        let blocks = originFacts.Blocks
        let point block index = pointIds[(block, index)]
        let resolvedCall = resolvedCall originFacts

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
                        | [ at, Some((MirInitializeLocal(local, value) | MirStoreLocal(local, value))) ], Some block when
                            value = result && not (mutableLocals.Contains local)
                            ->
                            block.Instructions
                            |> List.indexed
                            |> List.exists (fun (index, instruction) ->
                                point block.Id index = at
                                && MirInstruction.wholeDefinition instruction = Some(local, result)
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

    // The empty loan collections of one function's pipeline.
    let private emptyCollectedLoans localTypes : BorrowCollectedLoans =
        { Issues = ResizeArray<LoanIssue * ResizeArray<Place>>()
          CarrierOrigins =
            { StoreAt = Map.empty
              IssuedCarriers = Dictionary()
              ForwardedAt = Dictionary()
              EnteredEdges = Dictionary()
              ForwardedEdges = Dictionary() }
          DisjointLoans = ResizeArray<LoanId * LoanId>()
          SameAuthorityLoans = ResizeArray()
          SharedLoanBackings = ResizeArray<LoanId * BackingId>()
          AllocationBackingLoans = HashSet<LoanId>()
          CarrierGuardIds = HashSet<LoanId>()
          HeldTokenLoans = HashSet<LoanId>()
          CaptureLoans = HashSet<LoanId>()
          LiteralCaptureLoans = HashSet<LoanId>()
          RawPointerLoans = HashSet<LoanId>()
          SourceGuards = HashSet<LoanId>()
          UnprovenIndexSources = ResizeArray<Place>()
          LoanKills = ResizeArray<LoanId * PointId>()
          LocalTypes = localTypes
          StructuredReservations = ResizeArray<ChangeReservation>()
          StructuredSharedLoans = HashSet<LoanId>()
          LoanedClosures = HashSet<MirValue>(HashIdentity.Reference)
          SharedStrongClaims = ResizeArray<SharedStrongClaim>()
          NextLoan = 0 }

    /// The loans one function's pipeline collects before forwarding, export checks and the
    /// solve: the first stage of deriveBoundaryLoans. The R20 evidence test reads it.
    type internal BoundaryLoanCollection =
        {
            Function: MirFunction
            Origins: BorrowOriginFacts
            Recovery: BorrowRecoveryFacts
            RecoveryProblem: BorrowRecoveryProblem
            Loans: BorrowCollectedLoans
            PointIds: IReadOnlyDictionary<BlockId * int, PointId>
            Edges: (PointId * PointId) list
            AffineFacts: (PointId * AffineFact) list
            Entries: (PointId * PointId option * MirInstruction option * MirValue list) list
            Retentions: CallRetention list
            InvokedEnvironments: DenseMap<PointId, (FunctionId * MirValue list) list>
            OwnerPaths: BorrowOwnerPathState
            RepeatedAllocations: Dictionary<PointId, bool>
            /// Each planned point's site (PLANS' planned events), for relocating conflicts.
            PlannedLocations: Map<BlockId * int, BlockId * int>
        }

    let internal collectBoundaryLoans
        (program: BoundaryLoanProgram)
        functionAt
        (canonicalDisjointFunctionId: FunctionId option)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        // The solver reads every awaited value as its awaited call (R20, R28): the form of the
        // body once its awaits are lowered, at the same positions. A template's suspensions
        // demand nothing of its own: which of its locals may cross a suspension depends on
        // the substituted types, so the demands are its applications' (T3.4).
        let function' =
            let stripped = MirAsync.awaitStripped function'

            if
                not stripped.AwaitPlan.IsEmpty
                && program.Templates.Contains function'.FunctionId
            then
                { stripped with AwaitPlan = [] }
            else
                stripped

        let callFacts =
            { FunctionAt = functionAt
              Imports = program.ImportedFunctions
              InterfaceMethods = program.InterfaceMethods
              Definitions = program.TypeDefinitions
              CallableRelations = program.CallableRelations }

        let boundaryFacts: BorrowBoundaryFacts =
            { Calls = callFacts
              StructureFor = program.StructureFor
              Constructors = program.Constructors
              TypeApplications = program.TypeApplications
              FixedArrays = program.FixedArrays
              Conformances = program.Conformances
              CallReadings = callReadings () }

        let boundaryFacts, plannedLocations =
            BorrowAccesses.withPlannedPoints program boundaryFacts function'

        let recoveryProblem = RecoveryProblem.create (program.PointOrder function')

        let scopeBodyCaptures =
            if program.ScopeBodies.Contains function'.FunctionId then
                Map.tryFind function'.FunctionId program.ClosureCaptures
                |> Option.defaultValue Set.empty
                |> Some
            else
                None

        let recoveryFacts =
            createFacts
                program.Builtins
                program.TypeParameters
                program.CopyBound
                program.Copy
                program.RelationCatalog
                program.CanHoldCallable
                canonicalDisjointFunctionId
                scopeBodyCaptures
                boundaryFacts
                mutableLocals
                function'
                recoveryProblem

        let recoveryGraphs = recoveryFacts.Graphs
        let graph = graphShapeFor boundaryFacts recoveryGraphs function'
        let blocks = graph.BlocksById
        let pointIds = graph.PointIds
        let affine = graph.Affine
        let affineFacts = collectAffineFacts blocks affine pointIds function'
        let entries = graph.FlowEntries

        let originFacts: BorrowOriginFacts =
            { Boundary = boundaryFacts
              Blocks = blocks
              Initializers = graph.Initializers
              Affine = affine
              Snapshots = snapshotSources ignore function'
              SnapshotPoints =
                entries
                |> List.choose (fun (point, _, instruction, _) ->
                    match instruction with
                    | Some(MirSnapshotLocal(local, _)) -> Some(local, point)
                    | _ -> None)
                |> Map.ofList
              ArgumentTemporaries = argumentTemporaries program mutableLocals function'
              Views =
                BorrowViewDefinitions.ofBody graph.LocalTypes (lazy (closureTokenStores recoveryFacts)) function'.Blocks }

        let collectedLoans = emptyCollectedLoans graph.LocalTypes
        rejectUnmaterializedInitializers originFacts mutableLocals pointIds function' entries recoveryProblem

        let backingClaimByLocal =
            collectSharedClaims originFacts function' pointIds collectedLoans.SharedStrongClaims entries

        let invokedEnvironments =
            (graphFor boundaryFacts recoveryGraphs function').Environments

        let ownerPathState: BorrowOwnerPathState =
            { Work = 0
              Cutoff = false
              Paths = Dictionary() }

        let repeatedAllocations = Dictionary<PointId, bool>()
        let retentions = callRetentions originFacts recoveryFacts entries

        let movingStores = projectionStorePoints program function'.FunctionId pointIds
        collectLoans originFacts recoveryFacts collectedLoans movingStores entries retentions backingClaimByLocal

        { Function = function'
          Origins = originFacts
          Recovery = recoveryFacts
          RecoveryProblem = recoveryProblem
          Loans = collectedLoans
          PointIds = pointIds
          Edges = graph.FlowEdges
          AffineFacts = affineFacts
          Entries = entries
          Retentions = retentions
          InvokedEnvironments = invokedEnvironments
          OwnerPaths = ownerPathState
          RepeatedAllocations = repeatedAllocations
          PlannedLocations = plannedLocations }

    let private deriveBoundaryLoans
        (program: BoundaryLoanProgram)
        functionAt
        (canonicalDisjointFunctionId: FunctionId option)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        let collection =
            collectBoundaryLoans program functionAt canonicalDisjointFunctionId mutableLocals function'

        let function' = collection.Function
        let originFacts = collection.Origins
        let recoveryFacts = collection.Recovery
        let recoveryProblem = collection.RecoveryProblem
        let collectedLoans = collection.Loans
        let entries = collection.Entries
        let retentions = collection.Retentions
        let repeatedAllocations = collection.RepeatedAllocations

        forwardLoans
            originFacts
            recoveryFacts
            collectedLoans
            program.ClosureCaptures
            program.ViewTypes
            repeatedAllocations
            entries
            retentions
            collection.InvokedEnvironments

        verifyBoundaryExports
            program.RelationCatalog
            (Map.tryFind function'.FunctionId program.ContractStates
             |> Option.map _.RelationState)
            (program.Templates.Contains function'.FunctionId)
            originFacts
            recoveryFacts
            collectedLoans
            entries
            retentions

        let accessFacts: BorrowAccessFacts =
            { AffineFacts = collection.AffineFacts
              Edges = collection.Edges
              Crossing = program.Crossing
              StableOwners = program.StableOwners
              OwnerPaths = collection.OwnerPaths
              RepeatedAllocations = repeatedAllocations }

        // A use that needs write authority from a downgraded token is the user's SEM202
        // (OD2b); the solve still runs, but reports the rule instead of conflicts.
        BorrowTokenReach.firstSharedWrite
            recoveryProblem.Order
            program.TypeDefinitions
            program.Copy.Bound
            (Map.tryFind function'.FunctionId program.AggregateProjectionStores
             |> Option.defaultValue Set.empty)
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
        |> BorrowAccesses.relocatePlanned collection.PlannedLocations

    let internal verifyBoundaryLoansWithReuse
        (reuse: BorrowReuse option)
        (program: BoundaryLoanProgram)
        canonicalDisjointFunctionId
        mutableLocals
        (function': MirFunction)
        =
        reuse |> Option.iter (fun reuse -> reuse.Attempts <- reuse.Attempts + 1L)

        let certificate =
            reuse
            |> Option.bind (fun reuse ->
                currentBorrowCertificate reuse program canonicalDisjointFunctionId mutableLocals function')

        match certificate with
        | Some certificate ->
            reuse
            |> Option.iter (fun reuse -> acceptBorrowCertificate reuse function' certificate)

            None,
            { Borrows = []
              Suspensions = []
              Rules = [] }
        | None ->
            let reads =
                if reuse.IsSome then
                    Some(Dictionary<FunctionId, MirFunction option>())
                else
                    None

            let observe target row =
                reads |> Option.iter (fun reads -> reads[target] <- row)

            let crossingQueries = program.Crossing.Queries

            let problem, witnesses =
                deriveBoundaryLoans
                    program
                    (functionLookup observe program.Functions)
                    canonicalDisjointFunctionId
                    mutableLocals
                    function'

            if program.Crossing.Queries <> crossingQueries then
                reuse |> Option.iter (fun reuse -> reuse.Crossing <- reuse.Crossing + 1L)

            if
                problem.IsNone
                && witnesses.Borrows.IsEmpty
                && witnesses.Suspensions.IsEmpty
                && witnesses.Rules.IsEmpty
                && program.Crossing.Queries = crossingQueries
            then
                reuse
                |> Option.iter (fun reuse ->
                    reuse.Captured <- reuse.Captured + 1L

                    reuse.Candidates[function'.FunctionId] <-
                        { Function = function'
                          MutableLocals = mutableLocals
                          CanonicalDisjoint = canonicalDisjointFunctionId
                          AggregateStores =
                            Map.tryFind function'.FunctionId program.AggregateProjectionStores
                            |> Option.defaultValue Set.empty
                          Reads = reads.Value |> Seq.map (fun row -> row.Key, row.Value) |> Seq.toList })

            problem, witnesses

    let internal verifyBoundaryLoans program canonicalDisjointFunctionId mutableLocals function' =
        verifyBoundaryLoansWithReuse None program canonicalDisjointFunctionId mutableLocals function'

    /// Runs `perFunction` over every function of a body with the boundary-loan program the
    /// borrow verifier builds for it; boundaryConflicts and the R20 evidence test share it.
    let internal boundaryFunctions
        checkWork
        (perFunction: BoundaryLoanProgram -> FunctionId option -> Set<LocalId> -> MirFunction -> 'T list)
        builtins
        (contractStates: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (functions: MirFunction list)
        (aggregateProjectionStores: Map<FunctionId, Set<BlockId * int>>)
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

        let closureCaptures =
            closureCaptureParameters checkWork (fun _ _ -> ()) body functions

        let program =
            lazy
                (boundaryLoanProgram
                    body.Phase
                    checkWork
                    (MirFacts.functionStructures ())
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
                    (conformanceIndex body.Conformances)
                    contractStates
                    (Set.ofList body.SourceLocals)
                    (Set.ofList body.SourcePatternLocals)
                    body.ApplicationLocals
                    (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                    (MirFacts.genericParameterTypes body)
                    (MirFacts.copyBoundTypes body)
                    aggregateProjectionStores
                    (MirDiagnosticOrder.pointOrder body))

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

            perFunction program.Value body.CanonicalDisjointFunctionId mutableLocals function')

    let boundaryConflicts checkWork select =
        boundaryFunctions checkWork (fun program canonicalDisjointFunctionId mutableLocals function' ->
            verifyBoundaryLoans program canonicalDisjointFunctionId mutableLocals function'
            |> snd
            |> select)
