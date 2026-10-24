// What this file is:
// MirSummaryScheduler is the one producer of the body-derived boundary contracts of
// local functions (decision BA6): result relations and retention (P3), forwarded
// associated relations (P3b), application contracts (P3c) and access summaries (P5).
// What it does:
// Orders the local call graph (bodies, templates, closure thunks, and the members of a
// conformance with a forwarded relation for its interface's callers) into strongly
// connected components, callees first, and infers each component's contracts to a
// fixed point from the bottom state with MirRelationInference, reading final
// contracts outside the component and the component's own iterates inside it. Each
// inference records the callee rows it read; a pass re-infers only the members whose
// reads changed, which yields the iterates of a pass over every member. Access
// summaries follow the binder's mode-based rule on each body, with no fixed point. It
// records each contract's state for admission, re-derives Verified ones and checks
// stated ones and refinements (P6).
// Why and how:
// A component's iterates are Provisional: they live only in this module's fixed point
// and never reach a function record, a projection or another phase. Iteration starts
// every member at "no facts" and is monotone in the callee contracts it reads, so the
// fixed point it reaches is the least one and holds the facts of every terminating
// path. Stated (Explicit) contracts are read, never replaced: the export check requires
// their bodies to refine them. A component that exhausts its budget takes its
// conservative ceiling, checked like a stated contract
// (compiler/borrow-solver.md, "Summary production on MIR: the phase schedule").
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirSummaryScheduler =
    open MirFacts
    open BorrowModel

    // The locals a body may store more than once: its Change parameters and its
    // mutable declarations (as the borrow check reads them).
    let internal mutableLocals (function': MirFunction) =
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

    // What a probe of another function's row read: its contract (relations, signature, access
    // summary) or its whole body (a created closure's, BorrowRecovery). The product kind of a
    // Contracts(scc) dependency (PERF-IDENTITY-001 T4.8, SCC review F6).
    type private RowRead =
        | ContractRow
        | BodyRow

    // The call facts every inference of one program reads, except the functions' and
    // conformances' contracts, which change while components converge.
    type private RelationProgram =
        { Builtins: BuiltinTypes
          TypeDefinitions: Map<TypeId, MirTypeDefinition>
          FixedArrays: Map<TypeId, MirFixedArray>
          Catalog: RelationInferenceCatalog
          // What a retention can keep: borrow-carrying, callable-holding and generic types.
          RetentionHolders: Set<TypeId>
          // The EL1 classifier and the structural substitution of P3c.
          Classifier: BorrowClassifier
          Substitute: Map<TypeId, TypeId> -> TypeId -> TypeId
          SubstitutionConstantRequests: unit -> int64
          // Every request of the shared substitution catalog (ruling R95: a component whose
          // inference made one is transient).
          SubstitutionRequests: unit -> int64
          // The templates: one whose result depends on its type arguments leaves it
          // undescribed, and each application completes it (P3c).
          Templates: Set<FunctionId>
          // Whether a type is a template's open value type (MirFacts.openTemplateType): a
          // template whose result is one is inferred, so a Replace result of it can state
          // its token's backing (BP-R175, BP-R191).
          OpenType: TypeId -> bool
          // One inference's boundary facts: every body probe, found or absent, passes
          // `observe` with what it read (the row's contract or its whole body), and the
          // call-reading memo is that inference's own, so no reading computed for another
          // member hides a probe from the reads it records.
          Boundary:
              (RowRead -> FunctionId -> MirFunction option -> unit)
                  -> Map<FunctionId, MirFunction>
                  -> MirConformance list
                  -> BorrowBoundaryFacts
          // The captured parameters a structured-scope body's recovery reads (from its creators'
          // bodies), None for other bodies.
          ScopeCaptures: FunctionId -> Set<LocalId> option
          // The closure bodies the program creates (MirFacts.createdClosures): decision FR1
          // infers no failure fact for one, since a callable type states none (its callers
          // assume an owned failure payload), so a closure failing with a borrow stays a
          // body rejection (SEM351).
          ClosureBodies: Set<FunctionId>
          Recovery: BorrowBoundaryFacts -> MirFunction -> BorrowRecoveryFacts
          // A recovery over a fresh private copy-query memo (the shared one's complete-root
          // answers are pure and uncharged): what a speculative contract task runs, so no
          // worker touches the shared memo (T5.3).
          RecoveryPrivate: unit -> (BorrowBoundaryFacts -> MirFunction -> BorrowRecoveryFacts) }

    // The facts one member's latest inference read: every callee row it probed, found or
    // absent, and the slot contracts and conformances it read. A member is inferred from
    // its lowered row (componentPass), never its iterate, and everything else an inference
    // reads is fixed for the production, so within a component these are the only inputs
    // that differ between passes: equal reads give an equal inference.
    // Private to the schedule; the MIR query families make them Contracts(scc)'s
    // dependencies (ruling R20).
    type private ContractReads =
        { Rows: (FunctionId * MirFunction option) list
          // The rows of `Rows` read whole (BodyRow).
          Bodies: FunctionId list
          Slots: Map<FunctionId, bool * RelationDescriptor>
          Conformances: MirConformance list }

    // A reading outside a component's fixed point records nothing.
    let private ignoreRead (_: RowRead) (_: FunctionId) (_: MirFunction option) = ()

    // A template's symbolic types (an associated item `I.Item` and the applications over it,
    // `Option[I.Item]`) hold whatever their substitution holds, as its type parameters do: a
    // stored item may keep an input's backing (CRS1's Collect over claim-retaining iterators).
    // They have no definition to read. A builtin Copy scalar or a fixed array argument has
    // none either, yet is no symbolic type (BP-R254): a scalar is plain data, which no
    // retention names (`Frontier[u8, P]`'s `u8`), and a fixed array holds what its element
    // holds (retentionHolderTypes reads it).
    let private symbolicTypes builtins (body: UncheckedMir) typeDefinitions (fixedArrays: Map<TypeId, MirFixedArray>) =
        body.TypeApplications
        |> List.filter (fun application -> not application.Concrete)
        |> List.collect (fun application ->
            application.TypeId
            :: (application.Arguments
                |> List.filter (fun argument ->
                    not (Map.containsKey argument typeDefinitions)
                    && not (Map.containsKey argument fixedArrays)
                    && not (BuiltinTypes.isCopyScalar builtins argument))))
        |> Set.ofList

    let private relationProgram builtins (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let materializedTypes, _, _ =
            MirMaterialization.materializeApplicationsWithWork ignore builtins constantFailures false body

        let typeDefinitions =
            body.Types @ materializedTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let imports =
            body.ImportedFunctions
            |> List.map (fun imported -> imported.FunctionId, imported)
            |> Map.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let constructors =
            body.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let parameters = MirFacts.typeParameters body

        // A template's call through a callable whose inputs are its type parameters has
        // no reading before substitution: the template leaves that result undescribed and
        // each application completes it (P3c), as for any other call it cannot read.
        let callableRelations =
            MirFacts.callableCallRelationsFor builtins parameters.Contains typeDefinitions fixedArrays

        let slotRelations =
            MirFacts.slotCallRelationsFor builtins parameters.Contains typeDefinitions fixedArrays

        let catalog =
            MirRelationCatalog.catalogWithWork ignore builtins typeDefinitions fixedArrays

        let substitute, substitution =
            MirMaterialization.structuralTypeSubstitutionCatalogWithWork ignore builtins constantFailures body

        let structureFor = MirFacts.functionStructures ()
        let copyBound = MirFacts.copyBoundTypes body
        let copy = MirFacts.copyQueries builtins typeDefinitions fixedArrays copyBound
        let canHoldCallable = BorrowModel.callableHolders typeDefinitions fixedArrays
        let recoveryParameters = MirFacts.genericParameterTypes body

        let recoveryFunctions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let recoveryCaptures =
            MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body recoveryFunctions

        let recoveryScopeBodies =
            MirFacts.structuredScopeBodies
                ignore
                (recoveryFunctions
                 |> List.map (fun function' -> function'.FunctionId, function')
                 |> Map.ofList)
                imports

        let scopeCaptures id =
            if recoveryScopeBodies.Contains id then
                Map.tryFind id recoveryCaptures |> Option.defaultValue Set.empty |> Some
            else
                None

        let boundary observe functions conformances =
            { Calls =
                { FunctionAt = BorrowModel.functionLookup (observe ContractRow) functions
                  BodyAt = BorrowModel.functionLookup (observe BodyRow) functions
                  Imports = imports
                  InterfaceMethods = interfaceMethods
                  Definitions = typeDefinitions
                  CallableRelations = callableRelations
                  SlotRelations = slotRelations
                  AllocationBacked = catalog.AllocationBackedTypes.Contains
                  CarriesBacking =
                    fun typeId ->
                        catalog.AllocationBackedTypes.Contains typeId
                        || catalog.CallableTypes.Contains typeId
                  // The scheduler issues no call-result loans; a local callee's state is still
                  // being produced here, so it reads as stated (exact).
                  RelationsStated = fun target -> Map.tryFind target imports |> Option.forall _.StatedRelations }
              StructureFor = structureFor
              Constructors = constructors
              TypeApplications = typeApplications
              FixedArrays = fixedArrays
              Conformances = conformanceIndex conformances
              CallReadings = BorrowModel.callReadings () }

        let recoveryWith (copy: MirCopyQueries) (boundary: BorrowBoundaryFacts) (function': MirFunction) =
            let scopeCaptures = scopeCaptures function'.FunctionId

            BorrowRecovery.createFacts
                builtins
                recoveryParameters
                copyBound
                copy
                catalog
                canHoldCallable
                body.CanonicalDisjointFunctionId
                scopeCaptures
                boundary
                (structureFor function').MutableLocals
                function'
                (RecoveryProblem.create (MirDiagnosticOrder.pointOrder body function'))

        { Builtins = builtins
          TypeDefinitions = typeDefinitions
          FixedArrays = fixedArrays
          Catalog = catalog
          RetentionHolders =
            symbolicTypes builtins body typeDefinitions fixedArrays
            |> Set.union parameters
            |> MirFacts.retentionHolderTypes ignore typeDefinitions fixedArrays
            |> Set.union catalog.RelationTypes
            |> Set.union catalog.AllocationBackedTypes
            |> Set.add builtins.StringView
          Classifier =
            MirParameterPassing.borrowClassifier builtins.StringView parameters.Contains typeDefinitions fixedArrays
          Substitute = substitute
          SubstitutionConstantRequests = fun () -> substitution.ConstantNormalizationRequests
          SubstitutionRequests = fun () -> substitution.SubstitutionRequests
          Templates = body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList
          OpenType =
            MirFacts.openTemplateType
                parameters
                (body.TypeApplications
                 |> List.map (fun application -> application.TypeId, application)
                 |> Map.ofList)
                typeDefinitions
          Boundary = boundary
          ScopeCaptures = scopeCaptures
          ClosureBodies = recoveryFunctions |> List.collect MirFacts.createdClosures |> Set.ofList
          Recovery = recoveryWith copy
          RecoveryPrivate = fun () -> recoveryWith (MirFacts.copyQueries builtins typeDefinitions fixedArrays copyBound) }

    // Whether a body's result type needs a relation contract: it can carry a borrow or
    // its allocation backing depends on an input.
    let private resultNeedsContract (program: RelationProgram) (function': MirFunction) =
        function'.ResultType = program.Builtins.StringView
        || program.Catalog.RelationTypes.Contains function'.ResultType
        || program.Catalog.AllocationBackedTypes.Contains function'.ResultType
        || program.Catalog.CallableTypes.Contains function'.ResultType

    // Whether some path of a body returns: a body without a return exit (every path fails,
    // traps or diverges, a trap-only trusted stub included) never hands its result to a caller
    // through that body; resultBound gives it the bodyless boundary reading (NORETURN-CEIL1).
    let private hasReturnExit (function': MirFunction) =
        function'.Blocks
        |> List.exists (fun block ->
            match block.Terminator with
            | Some(MirReturn _) -> true
            | _ -> false)

    // A body's result needs an inferred relation contract when its type needs one and
    // some path returns it.
    let private describesResult (program: RelationProgram) (function': MirFunction) =
        resultNeedsContract program function' && hasReturnExit function'

    // P3 reads ordinary callable contracts and initialized-owner backing through
    // separate facts: the initializer and constructor have different argument roots.
    let private callOrigins boundary (function': MirFunction) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        { Boundary = boundary
          Blocks = blocks
          Initializers = Map.empty
          ImmutableLocals = Set.empty
          Affine =
            { Initializers = Map.empty
              Ineligible = Set.empty
              Stores = Map.empty
              Resolution = BorrowPlaces.affineResolution blocks Map.empty (fun _ -> false) }
          Snapshots = Map.empty
          SnapshotPoints = Map.empty
          ArgumentTemporaries = Map.empty
          Views = BorrowViewDefinitions.empty }

    let private callReading boundary function' =
        callOrigins boundary function' |> BorrowCalls.inferenceCall

    let private ownerBackingReading boundary function' =
        callOrigins boundary function' |> BorrowCalls.initializerStorageBacking

    // A call reading outside a component's fixed point, which records nothing.
    let private unrecordedReading (program: RelationProgram) functions conformances function' =
        callReading (program.Boundary ignoreRead functions conformances) function'

    // The contract each conformance member may take from its interface method: the
    // method's relations at the conformance's associated relations (none while one is
    // forwarded), in the member's receiver form; a default body takes its method's own.
    let private slotContracts
        (interfaces: Map<InterfaceId, MirInterface>)
        (applicationTemplates: Map<FunctionId, FunctionId>)
        (conformances: MirConformance list)
        =
        let members =
            conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    Map.tryFind conformance.InterfaceId interfaces
                    |> Option.bind (fun interface' ->
                        interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot))
                    |> Option.filter (fun method' ->
                        method'.DefaultImplementation <> Some target
                        && (method'.DefaultImplementation.IsNone
                            || Map.tryFind target applicationTemplates <> method'.DefaultImplementation))
                    |> Option.bind (fun method' ->
                        MirContracts.effectiveMethodRelations conformance.AssociatedRelations method'
                        |> Option.map (fun expected -> target, (method'.HasReceiver, expected)))))

        let defaults =
            interfaces
            |> Map.values
            |> Seq.collect _.Methods
            |> Seq.choose (fun method' ->
                method'.DefaultImplementation
                |> Option.map (fun template -> template, (method'.HasReceiver, method'.Relations)))
            |> List.ofSeq

        members @ defaults |> Map.ofList

    // A conformance member or default body whose relations its source does not state
    // takes its slot's result facts when they cover its inferred ones (as the export check
    // covers a stated contract), so it refines its slot and passes as the slot does;
    // retention stays its own.
    let private adoptSlot (program: RelationProgram) slots (function': MirFunction) atoms =
        match Map.tryFind function'.FunctionId slots with
        | Some(slotReceiver, expected) ->
            (if slotReceiver && not function'.HasReceiver then
                 RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
             else
                 Some expected)
            |> Option.map (
                RelationDescriptor.relations
                >> List.filter (RelationDescriptor.isRetention >> not)
            )
            |> Option.filter (fun declared ->
                not declared.IsEmpty
                && BorrowExports.statedCovers program.TypeDefinitions function' declared atoms)
            |> Option.defaultValue atoms
        | None -> atoms

    // A signature's EL1 reading for every result path `stated` leaves undescribed, a
    // missing reading loaned conservatively (RE1), with `stated` kept; the reading's
    // sources name each borrowed field path of a source beside it (a view-struct field is
    // its own precise source; a transfer source carries every dependency of its whole
    // value, BA1). `forwarded` reads an input whose value the result can only copy
    // (copyForwarded); `bound` makes the reading an upper bound of what the body's returns
    // can reach (BodylessReading.bodyBound, None when not canonical). None when the reading
    // adds nothing.
    let private completedReading
        (classifier: BorrowClassifier)
        (function': MirFunction)
        bound
        (narrow: BoundaryRelation list -> BoundaryRelation list)
        (forwarded: BodylessSource -> BodylessSource list)
        (parameterTypes: TypeId list)
        resultType
        stated
        =
        let withFieldPaths (sources: BodylessSource list) =
            sources
            |> List.collect (fun source ->
                match source.Authority with
                | TransferSource _ -> [ source ]
                | SharedSource
                | ExclusiveSource
                | WriteTokenSource ->
                    let fields =
                        BoundarySignature.item function'.HasReceiver source.Place parameterTypes
                        |> Option.bind (BodylessReading.borrowedPaths classifier.BorrowShape)
                        |> Option.defaultValue []
                        |> List.choose (fun (path, _) ->
                            if path.IsEmpty then
                                None
                            else
                                Some
                                    { source with
                                        Place = { source.Place with Path = path } })

                    source :: fields)

        let sources =
            BorrowClassifier.parameterSources
                classifier
                function'.HasReceiver
                (function'.Parameters |> List.map _.Mode)
                parameterTypes
            |> Option.map (withFieldPaths >> List.collect forwarded >> List.distinct)

        match
            BorrowClassifier.conservativeReading classifier sources stated resultType
            |> narrow
        with
        | [] -> Ok None
        | added ->
            match bound (sources |> Option.defaultValue []) added with
            | None -> Error "reading is not canonical"
            | Some bound ->
                stated @ bound
                |> RelationDescriptor.create
                |> Result.map Some
                |> Result.mapError (fun _ -> "reading is not canonical")

    // The conservative reading of a member's own signature, made a bound by `bound`.
    let private signatureCeiling bound (program: RelationProgram) (function': MirFunction) =
        completedReading
            program.Classifier
            function'
            bound
            id
            List.singleton
            (function'.Parameters |> List.map _.Type)
            function'.ResultType
            []
        |> Result.map (Option.defaultValue RelationDescriptor.independent)

    // The bound a body's result reading is made (NORETURN-CEIL1, one rule): for a body with a
    // return exit, the body bound (BodylessReading.bodyBound: a return reaches through an
    // exclusive-capable source exclusively); for a body without one, the plain conservative
    // signature reading. A body without a return exit includes a trusted primitive stub whose
    // source body only traps (Std.Runtime Scope.Spawn, BP-R269). The plain reading is sound
    // because it is the reading callers already apply to a bodyless boundary of that signature
    // (EL1), and it asks for no exclusive promotion; promoting a read-only result of a Change-only
    // signature made a caller's join weaken its source loan (MIR061), and the mixed-authority
    // pair the bound refuses (FN3 stage 2) dropped the body's retention and failure facts with
    // the result (BP-R264), for a concrete body and for a template's application alike.
    let private resultBound (function': MirFunction) =
        if hasReturnExit function' then
            BodylessReading.bodyBound
        else
            fun _ added -> Some added

    // A member's ceiling (one rule for every ceiling, NORETURN-CEIL1 and C4b): the
    // conservative reading of its own signature (decision 2 of BA6), checked like a stated
    // contract, made a bound by resultBound; where the body bound refuses the reading (the
    // mixed-authority pair of a Change and a Look source, FN3 stage 2), the plain reading,
    // which callers already apply to a bodyless boundary of that signature (EL1), so the
    // ceiling never drops the body's contract (BP-R264 for a body without a return exit, C4b
    // for a component that exhausts its budget). A body with no return exit takes the plain
    // reading anyway. A reading that is not canonical stays no contract (fail closed).
    let private ceiling program (function': MirFunction) =
        signatureCeiling
            (fun sources added -> resultBound function' sources added |> Option.orElse (Some added))
            program
            function'

    // The retention ceiling of a member whose component exhausted its budget (C4b): its
    // inferred retention read callee contracts still short of their fixed point, so it states
    // the retention of a boundary no inference covers (BoundarySignature.conservativeRetentions:
    // every Change input that can hold a borrow keeps every Take and Look input that can carry
    // one, an allocator included, write tokens excluded, as inferRetentions reads sources), an
    // upper bound the loan check verifies the body's stores against like a stated one.
    let private ceilingRetentions (program: RelationProgram) (function': MirFunction) =
        let parameters =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                ({ Root = BoundarySignature.indexRoot function'.HasReceiver index
                   Path = [] }
                : BoundaryPlace),
                parameter)
            |> Map.ofList

        let signature =
            BoundarySignature.create function'.HasReceiver None (function'.Parameters |> List.map _.Mode)

        let holds (place: BoundaryPlace) =
            Map.tryFind place parameters
            |> Option.exists (fun parameter -> program.RetentionHolders.Contains parameter.Type)

        let carries (place: BoundaryPlace) =
            Map.tryFind place parameters
            |> Option.exists (fun parameter ->
                (program.RetentionHolders.Contains parameter.Type
                 || parameter.Type = program.Builtins.Allocator)
                && not (MirParameterPassing.writeToken program.TypeDefinitions parameter.Type))

        BoundarySignature.conservativeRetentions signature
        |> List.filter (fun (target, source) -> holds target && carries source)
        |> List.groupBy fst
        |> List.map (fun (target, pairs) -> BackedBy(target, pairs |> List.map snd |> List.distinct |> List.sort))

    // One body's contract, read against the current contracts through the export check's
    // call reading: its result relations (a conformance member's adopted from its slot)
    // and its retention. A template whose result inference cannot describe (it depends on
    // the type arguments) states no result fact, where a described independent result is
    // an owned one: each application completes it by the EL1 reading of its substituted
    // signature (P3c, compiler/borrow-solver.md "Generic templates"). None when inference
    // cannot describe any other body's result. Its contract also states the parameter
    // invalidation events its calls cause. Every callee row it reads passes `observe`;
    // it reads no relation of `function'` itself except through that row, which keeps a
    // recorded read the only way an iterate reaches it (ContractReads).
    let private inferContract
        observe
        checkWork
        (program: RelationProgram)
        slots
        functions
        conformances
        (function': MirFunction)
        =
        let boundary = program.Boundary observe functions conformances
        let resolve = callReading boundary function'
        let ownerBacking = ownerBackingReading boundary function'

        // A template's type-parameter result is inferred too, but only when every return is
        // a Replace exchange (BP-R175): inference describes only such a result and leaves
        // any other undescribed for its applications (P3c). The structural check runs first
        // and charges nothing, so any other open-result template (`Identity[T]`) runs no
        // charged inference (BP-R201).
        let typeParameterResult =
            program.Templates.Contains function'.FunctionId
            && program.OpenType function'.ResultType
            && MirRelationInference.everyReturnReaches
                (MirRelationInference.replaceExchangeToken >> Option.isSome)
                function'

        let result =
            if describesResult program function' || typeParameterResult then
                match
                    MirRelationInference.inferWithCatalogAndOwnerBacking
                        checkWork
                        program.Catalog
                        program.Builtins
                        program.TypeDefinitions
                        program.FixedArrays
                        resolve
                        ownerBacking
                        (Some(program.Recovery boundary function'))
                        false
                        function'
                with
                | Ok(MirRelationInference.ExitInference.Described facts) -> Some facts
                // Undetermined type arguments leave a template's result for P3c.
                // Known irreducibility is not undetermined and must remain unavailable
                // so source admission can reject the producer, never omit its sources.
                | Ok MirRelationInference.ExitInference.Deferred
                | Ok MirRelationInference.ExitInference.Undescribed ->
                    if program.Templates.Contains function'.FunctionId then
                        Some []
                    else
                        None
                | Error _ -> None
            elif resultNeedsContract program function' then
                // BP-R220: a body with no return exit (every path fails, traps or diverges)
                // never hands its result to a caller, so any contract holds of it vacuously.
                // It publishes the conservative signature reading (the ceiling), which every
                // caller reads like any stated contract; an empty one would read as an
                // undescribed result, which callers refuse for borrowed arguments (MIR061)
                // and forwarding bodies cannot infer through (MIR062).
                ceiling program function'
                |> Result.toOption
                |> Option.map RelationDescriptor.relations
            else
                Some []

        let retained =
            MirRelationInference.inferRetentions
                program.Builtins
                program.TypeDefinitions
                program.RetentionHolders.Contains
                resolve
                function'

        // The parameter invalidation events its calls cause (DG2, DIAG-003 item 12), read
        // as the export check reads them, which authenticates each one.
        let events =
            BorrowExports.inferredEvents
                program.Catalog
                (callOrigins boundary function')
                (mutableLocals function').Contains
                function'

        // The failure payload's facts (decision FR1), read at the fail exits as the result is
        // at the returns; an owned payload states none.
        let failure =
            if program.ClosureBodies.Contains function'.FunctionId then
                []
            else
                MirRelationInference.inferFailureWithCatalogAndOwnerBacking
                    checkWork
                    program.Catalog
                    program.Builtins
                    program.TypeDefinitions
                    program.FixedArrays
                    resolve
                    ownerBacking
                    (Some(program.Recovery boundary function'))
                    function'

        result
        |> Option.bind (fun atoms ->
            adoptSlot program slots function' atoms @ retained @ events @ failure
            |> RelationDescriptor.create
            |> Result.toOption)

    // One member's inference in its component's pass, with the reads it made.
    let private inferRecorded checkWork program slots functions conformances function' =
        let rows = Dictionary<FunctionId, MirFunction option>()
        let bodies = HashSet<FunctionId>()

        let observe read target row =
            rows.TryAdd(target, row) |> ignore

            match read with
            | BodyRow -> bodies.Add target |> ignore
            | ContractRow -> ()

        let result =
            inferContract observe checkWork program slots functions conformances function'

        result,
        { Rows = rows |> Seq.map (fun row -> row.Key, row.Value) |> Seq.toList
          Bodies = bodies |> Seq.toList
          Slots = slots
          Conformances = conformances }

    // Whether a pass's snapshot still holds every fact a member's latest inference read: the
    // same row objects (rows are replaced only when a contract changes), the same absences,
    // slots and conformances. Then inferring it again would repeat its latest result.
    let private readsHold (reads: ContractReads) slots conformances (functions: Map<FunctionId, MirFunction>) =
        obj.ReferenceEquals(reads.Slots, slots)
        && obj.ReferenceEquals(reads.Conformances, conformances)
        && reads.Rows
           |> List.forall (fun (target, read) ->
               match read, Map.tryFind target functions with
               | None, None -> true
               | Some read, Some row -> obj.ReferenceEquals(read, row)
               | Some _, None
               | None, Some _ -> false)

    // One pass of a component: infers each member whose recorded reads changed since its
    // latest inference, recording the result and the reads, and returns the members whose
    // inference produced a contract, in member order. A member is inferred from its lowered
    // row (`originals`), so its own iterate is an input only as a recorded read of its row.
    // A member whose reads hold would repeat its latest inference exactly and is not
    // inferred, so the pass yields the iterates of a pass over every member; the caller
    // counts a pass with nothing to infer against the budget.
    let private componentPass
        checkWork
        program
        slots
        functions
        conformances
        (originals: Map<FunctionId, MirFunction>)
        (latest: Dictionary<FunctionId, RelationDescriptor option>)
        (reads: Dictionary<FunctionId, ContractReads>)
        inferred
        =
        let mutable evaluations = 0L

        let updates =
            inferred
            |> List.choose (fun id ->
                match reads.TryGetValue id with
                | true, read when readsHold read slots conformances functions -> None
                | _ ->
                    evaluations <- evaluations + 1L

                    let result, read =
                        inferRecorded checkWork program slots functions conformances (Map.find id originals)

                    latest[id] <- result
                    reads[id] <- read
                    result |> Option.map (fun relations -> id, relations))

        updates, evaluations

    // The contract a member has before its component iterates: no facts (an owned
    // result when its result needs a contract), so no call reads a borrow from it.
    let private bottom (program: RelationProgram) (function': MirFunction) =
        if describesResult program function' then
            RelationDescriptor.create [ Owned { Root = ResultRoot; Path = [] } ]
            |> Result.defaultWith (fun _ -> invalidOp "invalid owned result contract")
        else
            RelationDescriptor.independent

    // P3c, the forwarded dependency of a Copy value of parameter type: a Change input
    // whose template type is a `requires T: Copy` parameter and whose substituted type is
    // a shared descriptor or Copy aggregate reaches the result only as a copy of its value, which lends
    // only shared (MirRelationCatalog.lendsShared, the rule body inference applies to
    // the same copy in the instance body), so it lends a read-only result shared, not
    // exclusively. A result with a writable path keeps the exclusive reading: a bound
    // method on the input may lend that path from the input's own storage.
    // RR-15, the forwarded dependency of a bound's associated relation: a Change input
    // whose template type is a bare type parameter, when no other input's template type
    // names a type parameter, reaches the result only through the operations of the
    // template's bounds. When every bound selects an exact conformance at the application
    // whose methods, at its associated relations (`relation ItemRelation = .StableShared`,
    // or the one a forwarded conformance derived from its members), lend nothing
    // exclusively (`boundLendsShared`), the input lends a read-only result shared, as the
    // materialized body's calls read it (generic `Pull`, `FirstItem`). The materialized
    // body is checked against this reading (BorrowExports), so a body that lends more fails
    // closed.
    let private copyForwarded
        (classifier: BorrowClassifier)
        typeDefinitions
        (catalog: RelationInferenceCatalog)
        (boundLendsShared: TypeId -> InterfaceId -> TypeId list -> bool)
        (template: MirFunctionTemplate)
        substituted
        parameterTypes
        =
        let function' = template.Function
        let templateTypes = function'.Parameters |> List.map _.Type

        let readOnlyResult =
            BodylessReading.borrowedPaths classifier.BorrowShape (substituted function'.ResultType)
            |> Option.exists (List.forall (snd >> not))

        let forwardsCopy (source: BodylessSource) =
            BoundarySignature.item function'.HasReceiver { source.Place with Path = [] } templateTypes
            |> Option.exists (fun templateType ->
                GenericBounds.provesCopy template.Constraints templateType
                && MirRelationCatalog.lendsShared typeDefinitions classifier (fun _ -> true) (substituted templateType))

        let boundsLendShared =
            lazy
                (not template.Constraints.IsEmpty
                 && template.Constraints
                    |> List.forall (fun bound ->
                        boundLendsShared
                            (substituted bound.Subject)
                            bound.InterfaceId
                            (bound.Arguments |> List.map substituted)))

        let forwardsAssociated (source: BodylessSource) =
            BoundarySignature.item function'.HasReceiver { source.Place with Path = [] } templateTypes
            |> Option.exists (fun templateType ->
                template.Parameters
                |> List.exists (fun parameter -> parameter.TypeId = templateType)
                && List.zip templateTypes parameterTypes
                   |> List.indexed
                   |> List.forall (fun (index, (templateType, parameterType)) ->
                       BoundarySignature.indexRoot function'.HasReceiver index = source.Place.Root
                       || templateType = parameterType)
                && boundsLendShared.Value)

        let canCarry = MirRelationCatalog.carriesRelations catalog

        fun (source: BodylessSource) ->
            let source =
                match source.Authority with
                | ExclusiveSource when readOnlyResult && (forwardsCopy source || forwardsAssociated source) ->
                    { source with Authority = SharedSource }
                | SharedSource
                | ExclusiveSource
                | WriteTokenSource
                | TransferSource _ -> source

            let sharedCopy =
                BoundarySignature.item function'.HasReceiver source.Place parameterTypes
                |> Option.bind (fun typeId ->
                    MirRelationCatalog.boundaryTypeAt ignore typeDefinitions typeId source.Place.Path)
                |> Option.exists catalog.SharedCopyTypes.Contains

            if source.Authority = SharedSource && sharedCopy then
                MirRelationCatalog.inPlaceSources
                    ignore
                    typeDefinitions
                    canCarry
                    function'.HasReceiver
                    parameterTypes
                    source.Place
                |> List.map (fun place -> { source with Place = place })
            else
                [ source ]

    // Whether no value of a type can hold a borrow (BP-R236b). The containment walk: fields, case payloads, tuple elements and the payloads of
    // Box, List, OwnedArray, SmallList, Shared and Atomic. Every other kind (a view, an
    // opaque or erased type, a raw or C function pointer, a callable, a Weak claim, an
    // iterator) may hold one; so may a type without a definition (a fixed array, a type
    // parameter, an associated projection) unless the classifier reads it as holding
    // no borrow at all (a scalar).
    let rec private cannotHoldBorrowAt
        (classifier: BorrowClassifier)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (catalog: RelationInferenceCatalog)
        visiting
        typeId
        =
        let cannotHoldBorrow = cannotHoldBorrowAt classifier typeDefinitions catalog

        Set.contains typeId visiting
        || not (catalog.RelationTypes.Contains typeId)
           && not (catalog.CallableTypes.Contains typeId)
           && (let visiting = Set.add typeId visiting

               match Map.tryFind typeId typeDefinitions with
               | None ->
                   match classifier.BorrowShape typeId with
                   | NoBorrow -> true
                   | ReadOnlyBorrow
                   | WritableBorrow
                   | UnknownBorrow
                   | BorrowPaths _ -> false
               | Some definition ->
                   let members =
                       definition.Fields @ (definition.Cases |> List.collect _.Fields)
                       |> List.map _.Type

                   match definition.Kind with
                   | MirStruct
                   | MirEnum
                   | MirFlagsEnum
                   | MirUnion
                   | MirFailureSet _ -> members |> List.forall (cannotHoldBorrow visiting)
                   | MirTuple elements -> elements @ members |> List.forall (cannotHoldBorrow visiting)
                   | MirBox payload
                   | MirList payload
                   | MirOwnedArray payload
                   | MirSmallList(payload, _, _)
                   | MirShared payload
                   | MirAtomic payload -> cannotHoldBorrow visiting payload
                   | MirViewStruct
                   | MirOpaque _
                   | MirErasedInterface _
                   | MirView _
                   | MirMutView _
                   | MirSpan _
                   | MirMutableSpan _
                   | MirSmallListIterator _
                   | MirWeak _
                   | MirRawPointer _
                   | MirCFunctionPointer _
                   | MirCallable _ -> false)

    // The type at a boundary place of an input (its parameter's substituted type read along
    // the place's path); None for a root no parameter names or a path that does not resolve.
    let private boundarySourceType
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        hasReceiver
        (parameterTypes: TypeId list)
        (source: BoundaryPlace)
        =
        parameterTypes
        |> List.indexed
        |> List.tryPick (fun (index, typeId) ->
            if BoundarySignature.indexRoot hasReceiver index = source.Root then
                Some typeId
            else
                None)
        |> Option.bind (fun typeId -> MirRelationCatalog.boundaryTypeAt ignore typeDefinitions typeId source.Path)

    // BP-R236i: the borrow is gone, the dependency is not. A template reading an open-typed
    // input as an access borrow (a slot's stated `backed_by(out, self)` on a Look `value: T`
    // whose `out` is returned) cannot tell at template level whether T is a view or an
    // allocation-backed owner; at an application whose result path holds no borrow
    // (`holdsBorrow` false), the input's backing can still reach that path (a retained claim
    // of `value`), so the borrow becomes BackedBy(target, sources), united with the
    // template's backing of that target. Fail closed: a dependency the result type cannot
    // carry as a borrow is kept as backing, never discarded; only a source that backs nothing
    // (`mayBack` false) adds none.
    let private keptAsBacking holdsBorrow mayBack (stated: BoundaryRelation list) =
        let converted, kept =
            stated
            |> List.partition (function
                | SharedBorrow({ Root = ResultRoot } as target, _)
                | ExclusiveBorrow({ Root = ResultRoot } as target, _) -> not (holdsBorrow target)
                | _ -> false)

        if converted.IsEmpty then
            stated
        else
            let backing =
                converted
                |> List.choose (function
                    | SharedBorrow(target, sources)
                    | ExclusiveBorrow(target, sources) -> Some(target, List.filter mayBack sources)
                    | _ -> None)
                |> List.append (
                    kept
                    |> List.choose (function
                        | BackedBy(target, sources) -> Some(target, sources)
                        | _ -> None)
                )
                |> List.groupBy fst
                |> List.choose (fun (target, sources) ->
                    match sources |> List.collect snd |> List.distinct |> List.sort with
                    | [] -> None
                    | sources -> Some(BackedBy(target, sources)))

            (kept
             |> List.filter (function
                 | BackedBy _ -> false
                 | _ -> true))
            @ backing

    /// P3c: an application's one contract (GENERIC-CALLABLE-RESULT-001): its template's
    /// contract, completed by the EL1 reading of the substituted signature for every
    /// result path the contract leaves undescribed (a template whose result depends on
    /// its type arguments describes none), a missing reading loaned conservatively. A
    /// template whose result's borrowed paths are known without its type arguments and
    /// that has relations is not read again: its relations describe those same paths, so
    /// a path they only back holds no borrow. Passing, the ABI and caller loans read
    /// this one value. Error when the application does not match its template.
    let internal applicationRelations
        (classifier: BorrowClassifier)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (catalog: RelationInferenceCatalog)
        (substitute: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (boundLendsShared: TypeId -> InterfaceId -> TypeId list -> bool)
        (template: MirFunctionTemplate)
        (application: MirFunctionApplication)
        =
        let function' = template.Function

        let stated =
            RelationDescriptor.relations (RelationDescriptor.withoutFailure function'.Relations)

        if template.Parameters.Length <> application.Arguments.Length then
            Error "arguments do not match its template's parameters"
        else
            let substituted =
                substitute (
                    List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                    |> Map.ofList
                )

            let parameterTypes = function'.Parameters |> List.map (_.Type >> substituted)

            let forwarded =
                copyForwarded classifier typeDefinitions catalog boundLendsShared template substituted parameterTypes

            // A borrow the template states of a result path whose substituted type cannot
            // hold one is no fact of this application (a `Chain[T]` head borrowed from a Look
            // `first: T`, at T = i32): none can be there, and its callers would otherwise keep
            // that argument borrowed (BP-R236b). Type-level and fail closed: a path whose type
            // may carry a relation (a view, a container or aggregate of one, a callable), is
            // not resolved, or reaches a type whose borrows are not known keeps the borrow.
            let substitutedResult = substituted function'.ResultType

            let cannotHoldBorrow = cannotHoldBorrowAt classifier typeDefinitions catalog

            let holdsBorrow (target: BoundaryPlace) =
                match MirRelationCatalog.boundaryTypeAt ignore typeDefinitions substitutedResult target.Path with
                | Some typeId -> not (cannotHoldBorrow Set.empty typeId)
                | None -> true

            // BP-R236i (keptAsBacking): a source whose substituted type can neither hold a
            // borrow nor own an allocation (`first: T` at T = i32) backs nothing; an unresolved
            // source is kept.
            let mayBack source =
                match boundarySourceType typeDefinitions function'.HasReceiver parameterTypes source with
                | Some typeId ->
                    catalog.AllocationBackedTypes.Contains typeId
                    || not (cannotHoldBorrow Set.empty typeId)
                | None -> true

            let stated = keptAsBacking holdsBorrow mayBack stated

            // PLACES S2 (BP-R222): the EL1 completion of a part of a product result keeps
            // only the parameters whose values the template's body can carry into that part
            // (MirTemplateResultFlow); a result the body does not return as a product
            // literal keeps the whole reading. The split also states the backing of an
            // allocation-backed part EL1 left undescribed (MirTemplateResultFlow.complete,
            // CO-R165): EL1 names no atom for a part without a borrowed path, and the
            // unsplit whole-result widening that used to state its backing is gone. A
            // template falls back to the whole reading per template when a part cannot be
            // stated exactly: its substituted type does not resolve or is still open (the
            // classifier cannot classify it), an allocation-backed part's flow is empty, or
            // the EL1 sources themselves are unknown while a part may need them.
            let split =
                lazy
                    (match MirTemplateResultFlow.partFlows typeDefinitions function' with
                     | None -> None
                     | Some parts ->
                         let classify part flow =
                             match
                                 MirRelationCatalog.boundaryTypeAt ignore typeDefinitions substitutedResult [ part ]
                             with
                             | Some typeId when (classifier.Lends typeId).IsNone -> None
                             | Some typeId when catalog.AllocationBackedTypes.Contains typeId ->
                                 if Set.isEmpty flow then None else Some true
                             | Some _ -> Some false
                             | None -> None

                         let classified =
                             parts |> Map.toList |> List.map (fun (part, flow) -> part, classify part flow)

                         if classified |> List.exists (snd >> Option.isNone) then
                             None
                         else
                             let backingParts =
                                 classified
                                 |> List.choose (fun (part, backing) ->
                                     match backing with
                                     | Some true -> Some part
                                     | _ -> None)
                                 |> Set.ofList

                             match
                                 BorrowClassifier.parameterSources
                                     classifier
                                     function'.HasReceiver
                                     (function'.Parameters |> List.map _.Mode)
                                     parameterTypes
                             with
                             | Some sources -> Some(parts, backingParts, sources |> List.map _.Place)
                             | None when Set.isEmpty backingParts -> Some(parts, backingParts, [])
                             | None -> None)

            let narrowParts atoms =
                match atoms, split.Force() with
                | [], _
                | _, None -> atoms
                | _, Some(parts, backingParts, el1Sources) ->
                    MirTemplateResultFlow.complete el1Sources backingParts parts atoms

            // A split reading keeps its parts' own sources: widening it to the whole result
            // would join them again, so partBound widens within each part instead.
            let partBound sources added =
                match split.Force() with
                | Some _ -> BodylessReading.partBound sources added
                | None -> BodylessReading.bodyBound sources added

            let templateRelations =
                RelationDescriptor.create stated
                |> Result.defaultValue (RelationDescriptor.withoutFailure function'.Relations)

            // The application's result reading is bounded by its body (resultBound). Where the
            // body bound would split one shared borrow of a read-only path into the
            // mixed-authority pair (an exclusive-capable and a shared source, such as a Change
            // list and a Look callable whose result reads it, C11 E2), the application keeps
            // the plain EL1 reading of its substituted signature, as a body without a return
            // exit does (NORETURN-CEIL1): it is what callers apply to that signature's bodyless
            // boundary, a shared loan of every source, and the application's body is checked
            // against it (BorrowExports.verifyResultContract, SEM358 at the template's return).
            // The template's own relations, which describe no result path, are never the
            // fallback: they hid the body's borrows from its callers.
            // The result and input facts; the failure facts are completed below.
            let result =
                if
                    stated |> List.exists (RelationDescriptor.isRetention >> not)
                    && (BodylessReading.borrowedPaths classifier.BorrowShape function'.ResultType).IsSome
                then
                    Ok templateRelations
                else
                    let reading bound narrow =
                        completedReading
                            classifier
                            function'
                            bound
                            narrow
                            forwarded
                            parameterTypes
                            substitutedResult
                            stated

                    // C2 (BORROW-CLOSEOUT-002): where the body bound refuses the reading (a
                    // shared result borrow of an exclusive-capable and a shared source would
                    // split into the mixed-authority pair, FN3 stage 2: `InvokeT[S, I, E]`
                    // returning `transform(item)` at a view type), the application takes the
                    // plain conservative reading of its substituted signature, the EL1 reading
                    // every bodyless boundary of that signature gets, which its body is then
                    // checked against like any application contract. Its template's empty
                    // relations were no reading of the result at all (MIR062 at the body check).
                    // C11's E2 precise fix is the same fallback stated as a per-source bound
                    // (applicationBound); the CO-R145 merge keeps this whole-reading form.
                    // The primary reading is C3's: partBound with the per-part narrowing
                    // (PLACES S2); the fallback stays the whole plain reading (bound and
                    // narrowing both plain), as signatureCeiling reads a bodyless boundary.
                    match
                        reading
                            (if hasReturnExit function' then
                                 partBound
                             else
                                 resultBound function')
                            narrowParts
                    with
                    | Error _ -> reading (fun _ added -> Some added) id
                    | read -> read
                    |> Result.map (Option.defaultValue templateRelations)

            // Decision FR1: the failure payload is completed the same way, by the EL1 reading
            // of the substituted failure type for every path its template's failure facts
            // leave undescribed (a template whose payload depends on its type arguments
            // describes none), so an application failing with a borrowed payload has a
            // failure contract its fail exits are checked against and its callers read.
            let statedFailure =
                RelationDescriptor.relations (RelationDescriptor.failure function'.Relations)

            match function'.FailureType, result with
            | Some failureType, Ok descriptor ->
                completedReading
                    classifier
                    function'
                    BodylessReading.bodyBound
                    id
                    forwarded
                    parameterTypes
                    (substituted failureType)
                    statedFailure
                |> Result.bind (fun completed ->
                    let failure =
                        completed
                        |> Option.map RelationDescriptor.relations
                        |> Option.defaultValue statedFailure

                    RelationDescriptor.withFailure failure descriptor
                    |> Result.mapError (fun _ -> "failure reading is not canonical"))
            | None, _
            | _, Error _ -> result

    // The boundary places a member's facts can name (RR-13): each input root and the
    // result root, with every borrowed path of their types and its prefixes (a type whose
    // borrows are not known yet counts its root only). A fact pairs a result place with
    // an input place (shared or exclusive, and backing), or a Change input with a Look or
    // Take input it retains; result and input places are disjoint, so a member's facts
    // number at most 3RI + CL + 1 <= its places squared, and a component's at most the
    // square of its members' places summed: an iterate that changes adds a fact or raises
    // one, which bounds the height of its lattice (an underestimate only costs precision:
    // the exhausted component takes its checked ceiling).
    let private latticePaths (program: RelationProgram) (function': MirFunction) =
        let places typeId =
            BodylessReading.borrowedPaths program.Classifier.BorrowShape typeId
            |> Option.map (
                List.collect (fun (path: string list, _) ->
                    List.init path.Length (fun count -> List.take (count + 1) path))
                >> List.distinct
                >> List.length
            )
            |> Option.defaultValue 0

        1
        + places function'.ResultType
        + (function'.Parameters |> List.sumBy (fun parameter -> 1 + places parameter.Type))

    // P3b support: the contract of the calls a member returns, mapped onto the member's
    // boundary through their arguments; Some only when every place maps (HirRelations'
    // authenticDescriptor, moved). A local stored once stands for its value.
    let private forwardedContract (program: RelationProgram) resolve (function': MirFunction) =
        let parameters =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                { Root = BoundarySignature.indexRoot function'.HasReceiver index
                  Path = [] })
            |> Map.ofList

        let written = mutableLocals function'

        let aliases =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value))
                | MirSnapshotLocal(local, value) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] when not (written.Contains local) -> Some(local, value)
                | _ -> None)
            |> Map.ofList

        let rec origin visiting (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local parameters
                |> Option.orElseWith (fun () ->
                    Map.tryFind local aliases |> Option.bind (origin (Set.add local visiting)))
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> origin visiting nested
            | MirField(receiver, field) ->
                origin visiting receiver
                |> Option.bind (fun place ->
                    Map.tryFind field program.Catalog.FieldNames
                    |> Option.map (fun name ->
                        { place with
                            Path = place.Path @ [ name ] }))
            | _ -> None

        let rec descriptor visiting (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local aliases |> Option.bind (descriptor (Set.add local visiting))
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> descriptor visiting nested
            | _ ->
                resolve value
                |> Option.bind (fun ((signature: BoundarySignature), _, relations, (arguments: MirValue list), _) ->
                    relations
                    |> RelationDescriptor.tryMapPlaces (fun place ->
                        let argument () =
                            BoundarySignature.item signature.HasReceiver place arguments
                            |> Option.bind (origin Set.empty)
                            |> Option.map (fun source ->
                                { source with
                                    Path = source.Path @ place.Path })

                        match place.Root with
                        | ResultRoot -> Some place
                        | ReceiverRoot when signature.HasReceiver -> argument ()
                        | ParameterRoot _ -> argument ()
                        | _ -> None))

        function'.Blocks
        |> List.choose (fun block ->
            match block.Terminator with
            | Some(MirReturn value) -> Some value
            | _ -> None)
        |> function
            | [] -> None
            | returned ->
                returned
                |> List.map (descriptor Set.empty >> Option.map RelationDescriptor.relations)
                |> List.fold (Option.map2 (@)) (Some [])
                |> Option.bind (RelationDescriptor.create >> Result.toOption)

    /// Whether a conformance member's relations refine its slot's `expected` contract in
    /// the member's coordinates: CONFREF1's one member rule
    /// (RelationDescriptor.refinesConformanceSlot), with the MIR verifier's classification
    /// (MirParameterPassing.holdsNoViewType). A generic parameter's type is not known to
    /// `classifier`, so its transfer is compared. `completed` is the slot's BA11 completion
    /// (memberSlotContract); the published reading alone is `refinesContract`.
    let private refinesCompleted (classifier: BorrowClassifier) (function': MirFunction) expected completed =
        RelationDescriptor.refinesConformanceSlot
            (MirFacts.functionSignature function')
            function'.HasReceiver
            (function'.Parameters |> List.map _.Type)
            classifier.HoldsNoView
            (BodylessReading.writableResultPlace classifier.BorrowShape function'.ResultType)
            expected
            completed
            function'.Relations

    let private refinesContract (classifier: BorrowClassifier) (function': MirFunction) expected =
        refinesCompleted classifier function' expected expected

    /// A member's slot contract completed at the conformance (BA11, T4.1): a slot whose
    /// published descriptor describes no result path takes BA11's transfer reading over the
    /// member's concrete types, in the slot's coordinates, as every caller through the slot
    /// reads it (BorrowClassifier.instantiatedSlotReading). Refinement is exact
    /// (RelationDescriptor.refinesConformance), so a member refines its slot when it
    /// refines either the published or the completed contract: both are within what a
    /// caller through the undescribed slot assumes.
    let private memberSlotContract
        (classifier: BorrowClassifier)
        (method': MirInterfaceMethod)
        (member': MirFunction)
        published
        =
        BorrowClassifier.instantiatedSlotReading
            classifier
            method'.HasReceiver
            method'.ParameterModes
            (member'.Parameters |> List.map _.Type)
            member'.ResultType
            published

    // An application's function: its template's body under the application's identity and
    // relation contract (P3b's members, the verifier's and P6's binding targets read it).
    let private applicationMember (template: MirFunction) (application: MirFunctionApplication) relations =
        { template with
            FunctionId = application.FunctionId
            StableKey = application.StableKey
            BodyId = application.BodyId
            Relations = relations }

    /// P3b: a conformance's associated relations, each forwarded one derived from its
    /// members' final contracts (HirRelations' normalizeAssociatedRelations, moved). A
    /// member that is independent or exactly forwards the calls it returns gives the
    /// relation by unapplying its contract; otherwise the one preset every member refines
    /// is chosen; otherwise a member independent but for allocation backing gives the
    /// relation by unapplying its contract, the unique normalized relation of the slot's
    /// target to its source (iteration.md's sealed Iterator inference; CONFREF1: no preset
    /// states backing alone, and the member keeps it). The conformance is
    /// unchanged when a relation stays forwarded or the derived set does not hold for
    /// every member.
    let private associatedRelations
        (classifier: BorrowClassifier)
        (interfaces: Map<InterfaceId, MirInterface>)
        (targets: Map<FunctionId, MirFunction>)
        (forwards: MirFunction -> bool)
        (conformance: MirConformance)
        =
        let slotOf slot =
            Map.tryFind conformance.InterfaceId interfaces
            |> Option.bind (fun interface' ->
                interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot))

        let matches selected =
            conformance.MethodBindings
            |> List.forall (fun { Slot = slot; Target = target } ->
                match slotOf slot, Map.tryFind target targets with
                | Some method', Some member' ->
                    RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
                    |> Result.toOption
                    |> Option.bind (fun expected ->
                        if method'.HasReceiver && not member'.HasReceiver then
                            RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                        else
                            Some expected)
                    |> Option.exists (fun expected -> refinesContract classifier member' expected)
                | _ -> false)

        let selected = conformance.AssociatedRelations |> Map.ofList

        // A member independent but for allocation backing (CONFREF1): every relation backs a
        // result path by inputs it does not take. No preset states such backing alone.
        let backedOnly (member': MirFunction) =
            let signature = MirFacts.functionSignature member'

            RelationDescriptor.relations member'.Relations
            |> List.forall (function
                | BackedBy({ Root = ResultRoot }, sources) ->
                    sources |> List.forall (BoundarySignature.isTransferSource signature >> not)
                | _ -> false)

        let derive eligible name =
            conformance.MethodBindings
            |> List.choose (fun { Slot = slot; Target = target } ->
                match slotOf slot, Map.tryFind target targets with
                | Some method', Some member' when eligible member' ->
                    match method'.RelationApplications |> List.filter (fun value -> value.Name = name) with
                    | [ application ] when
                        method'.RelationApplications
                        |> List.forall (fun candidate ->
                            candidate.Name = name
                            || Map.tryFind candidate.Name selected
                               |> Option.exists (function
                                   | ExactRelation _ -> true
                                   | ForwardedRelation -> false))
                        ->
                        let knownApplications =
                            method'.RelationApplications |> List.filter (fun value -> value.Name <> name)

                        RelationDescriptor.instantiateAssociated
                            conformance.AssociatedRelations
                            knownApplications
                            method'.Relations
                        |> Result.bind (fun known ->
                            (if method'.HasReceiver && not member'.HasReceiver then
                                 RelationDescriptor.firstParameterAsReceiver member'.Relations
                             else
                                 Ok member'.Relations)
                            |> Result.bind (fun actual ->
                                RelationDescriptor.relations actual
                                |> List.except (RelationDescriptor.relations known)
                                |> RelationDescriptor.create))
                        |> Result.bind (RelationDescriptor.unapply application.Target application.Source)
                        |> Result.toOption
                    | _ -> None
                | _ -> None)
            |> List.distinct
            |> function
                | [ descriptor ] -> Some descriptor
                | _ -> None

        let normalized =
            conformance.AssociatedRelations
            |> List.map (fun (name, value) ->
                match value with
                | ExactRelation _ -> name, value
                | ForwardedRelation ->
                    derive (fun member' -> member'.Relations = RelationDescriptor.independent || forwards member') name
                    |> Option.orElseWith (fun () ->
                        [ RelationDescriptor.independent
                          RelationDescriptor.stableShared
                          RelationDescriptor.sharedLend
                          RelationDescriptor.exclusiveLend ]
                        |> List.filter (fun descriptor ->
                            selected |> Map.add name (ExactRelation descriptor) |> Map.toList |> matches)
                        |> List.distinct
                        |> function
                            | [ descriptor ] -> Some descriptor
                            | _ -> None)
                    |> Option.orElseWith (fun () -> derive backedOnly name)
                    |> Option.map (fun descriptor -> name, ExactRelation descriptor)
                    |> Option.defaultValue (name, value))

        if normalized |> List.exists (snd >> (=) ForwardedRelation) then
            conformance.AssociatedRelations
        elif matches normalized then
            normalized
        else
            conformance.AssociatedRelations

    let private forwarded (conformance: MirConformance) =
        conformance.AssociatedRelations |> List.exists (snd >> (=) ForwardedRelation)

    // The interfaces a body calls through (a value or an invoke terminator).
    let private interfaceCalls (function': MirFunction) =
        let fromValue (value: MirValue) =
            match value.Kind with
            | MirInterfaceCall(_, interfaceId, _, _, _) -> Some interfaceId
            | _ -> None

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  yield!
                      MirInstruction.values instruction
                      |> List.collect BorrowPlaces.values
                      |> List.choose fromValue

              yield!
                  MirTerminator.blockValues block.Terminator
                  |> List.collect BorrowPlaces.values
                  |> List.choose fromValue

              match block.Terminator with
              | Some(MirInterfaceInvokeNoPanic(_, interfaceId, _, _, _, _))
              | Some(MirInterfaceInvoke(_, interfaceId, _, _, _, _, _))
              | Some(MirInterfaceInvokePanic(_, interfaceId, _, _, _, _, _))
              | Some(MirInterfaceInvokeFailurePanic(_, interfaceId, _, _, _, _, _, _)) -> yield interfaceId
              | _ -> () ]
        |> List.distinct

    // P5, access contracts (coordinator decision 3 of BORROW-OWNERS-001): the binder's
    // mode-based rule, moved to MIR. An access reads parameter modes at passes, callable
    // contracts at callable calls, and no callee summary, so it needs no fixed point;
    // transitive narrowing through callee summaries is not part of it. The one intended
    // difference from the binder is a soundness fix: a local copy of a value that may hold
    // a write token is an access path to the place it was copied from.

    /// One inferred access and the MIR point that performs it: (block, instruction index,
    /// or the instruction count for its terminator); None for a Take parameter's own root.
    type private WitnessedAccess =
        { Access: BoundaryAccess
          Point: (BlockId * int) option }

    // The facts access inference reads besides one function.
    type private AccessProgram =
        { TypeDefinitions: Map<TypeId, MirTypeDefinition>
          FieldNames: Map<FieldId, string>
          SourceLocals: Set<FunctionId * LocalId>
          // A directly held write token, or a type parameter, associated type or applied
          // type-constructor parameter, which may be one once substituted
          // (AccessSummary.instantiate reads each instance).
          LendsWrite: TypeId -> bool
          // Whether a value of the type may hold a write token: one that lends write, or a
          // composite with a writable or undetermined borrowed path. A copy of such a value
          // keeps its write authority.
          CarriesWrite: TypeId -> bool }

    let private accessProgram (relations: RelationProgram) (body: UncheckedMir) =
        let typeDefinitions = relations.TypeDefinitions
        let parameters = MirFacts.typeParameters body

        let slots =
            body.Interfaces
            |> List.collect (fun interface' ->
                (interface'.AssociatedTypes |> List.map fst)
                @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId)))
            |> Set.ofList
            |> Set.union parameters

        let applied =
            body.TypeApplications
            |> List.filter (fun application -> slots.Contains application.TemplateTypeId)
            |> List.map _.TypeId
            |> Set.ofList

        let definitions =
            (typeDefinitions |> Map.values |> Seq.toList)
            @ (body.TypeTemplates |> List.map _.Definition)

        let lendsWrite typeId =
            MirParameterPassing.writeToken typeDefinitions typeId
            || slots.Contains typeId
            || applied.Contains typeId

        let writableShape typeId =
            match relations.Classifier.BorrowShape typeId with
            | WritableBorrow
            | UnknownBorrow -> true
            | NoBorrow
            | ReadOnlyBorrow
            | BorrowPaths _ -> false

        { TypeDefinitions = typeDefinitions
          FieldNames =
            definitions
            |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> List.map (fun field -> field.FieldId, field.Name)
            |> Map.ofList
          SourceLocals = Set.ofList body.SourceLocals
          LendsWrite = lendsWrite
          CarriesWrite =
            fun typeId ->
                lendsWrite typeId
                || writableShape typeId
                || (match relations.Classifier.BorrowShape typeId with
                    | BorrowPaths paths -> paths |> List.exists (fun (_, leaf) -> lendsWrite leaf || writableShape leaf)
                    | NoBorrow
                    | ReadOnlyBorrow
                    | WritableBorrow
                    | UnknownBorrow -> false) }

    // The accesses of one body to its parameters' places. A place is a parameter local
    // with a field path; an element names its whole array, a view read the view it reads
    // through. A compiler temporary stands for the value lowering stored in it, and a
    // local copy of a write token for the places it was copied from (`aliases` below).
    // Paths stop at opaque storage; parameter modes cap each kind.
    let private witnessedAccesses (program: AccessProgram) (function': MirFunction) =
        let offset = if function'.HasReceiver then 1 else 0

        let rootAt index =
            if function'.HasReceiver && index = 0 then
                ReceiverRoot
            else
                ParameterRoot(index - offset)

        let roots =
            function'.Parameters
            |> List.mapi (fun index parameter -> parameter.LocalId, rootAt index)
            |> Map.ofList

        let parameterAt root =
            match root with
            | ReceiverRoot when function'.HasReceiver -> function'.Parameters |> List.tryHead
            | ParameterRoot index when index >= 0 -> function'.Parameters |> List.tryItem (index + offset)
            | _ -> None

        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let mutableLocals = mutableLocals function'

        let lendsWrite = program.LendsWrite

        let declared =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                | _ -> None)
            |> Map.ofList

        // The locals that stand for the values stored in them. A compiler temporary (not a
        // source local) stored once stands for its value, so a snapshot argument or an
        // element address is the place the binder saw. A source local (`let` or `var`)
        // whose value may hold a write token stands for every value stored in it: a copied
        // token writes its referent, so an access through the copy is an access of the
        // place it was copied from (the soundness fix of this port; the binder lost it). A
        // copy of any other value carries no authority over its source: its read was
        // recorded where it was copied.
        let aliases =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value))
                | MirSnapshotLocal(local, value) when not (roots.ContainsKey local) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                let values = stores |> List.map snd

                if program.SourceLocals.Contains(function'.FunctionId, local) then
                    if Map.tryFind local declared |> Option.exists program.CarriesWrite then
                        Some(local, values)
                    else
                        None
                elif values.Length = 1 && not (mutableLocals.Contains local) then
                    Some(local, values)
                else
                    None)
            |> Map.ofList

        // The parameter places a value names (several through a `var` token copy).
        let rec places visited (value: MirValue) : BoundaryPlace list =
            match value.Kind with
            | MirLoadLocal local ->
                match Map.tryFind local roots with
                | Some root -> [ { Root = root; Path = [] } ]
                | None when Set.contains local visited -> []
                | None ->
                    Map.tryFind local aliases
                    |> Option.defaultValue []
                    |> List.collect (places (Set.add local visited))
            | MirField(parent, field) ->
                match Map.tryFind field program.FieldNames with
                | Some name ->
                    places visited parent
                    |> List.map (fun parent ->
                        { parent with
                            Path = parent.Path @ [ name ] })
                | None -> []
            | MirBinary(parent, (MirFixedArrayIndex | MirFixedArrayGetChecked | MirFixedArrayGetMutChecked), _)
            | MirUnary(MirViewRead, parent)
            | MirPass(_, _, _, _, parent)
            | MirTransfer(_, _, parent) -> places visited parent
            // A checked element address: the terminator that computed it.
            | MirInvokeSuccess _ ->
                MirFacts.checkedPredecessorValue blocks value
                |> Option.map (places visited)
                |> Option.defaultValue []
            // Not rooted at a parameter: the callers walk the operands.
            | _ -> []

        let normalize target =
            let rec visiblePath typeId accepted remaining =
                match remaining, Map.tryFind typeId program.TypeDefinitions with
                | [], _ -> accepted
                | _, Some { Kind = MirOpaque _ } -> accepted
                | name :: rest, Some definition ->
                    definition.Fields
                    |> List.tryFind (fun field -> field.Name = name)
                    |> Option.map (fun field -> visiblePath field.Type (accepted @ [ name ]) rest)
                    |> Option.defaultValue accepted
                | _ -> accepted

            { target with
                Path =
                    parameterAt target.Root
                    |> Option.map (fun parameter -> visiblePath parameter.Type [] target.Path)
                    |> Option.defaultValue target.Path }

        let accesses = ResizeArray<WitnessedAccess>()
        let mutable point = None

        let record kind target =
            accesses.Add
                { Access =
                    { AccessKind = kind
                      Target = normalize target }
                  Point = point }

        // A Look parameter is only read, except a directly held write token (or a type
        // that may be one, `lendsWrite`): it lends exclusive authority over its referent
        // (OD2b), so a write, a Take or an invalidation through it is a Change of the
        // token's place. A Change parameter cannot be consumed: its Take is a Change.
        let add kind value =
            places Set.empty value
            |> List.iter (fun target ->
                let kind =
                    match
                        parameterAt target.Root
                        |> Option.map (fun parameter -> parameter.Mode, lendsWrite parameter.Type),
                        kind
                    with
                    | Some(Look, true), (AccessChange | AccessTake | AccessInvalidate) -> AccessChange
                    | Some(Look, _), _ -> AccessLook
                    | Some(Change, _), (AccessTake | AccessInvalidate) -> AccessChange
                    | _ -> kind

                record kind target)

        // The access a value passed (or captured) with `mode` performs. A write token (or
        // a value that may be one) passed or captured by Look lends exclusive authority
        // over its referent (OD2b): the callee or the deferred body may write it.
        let passKind mode typeId =
            match mode with
            | Look when lendsWrite typeId -> AccessChange
            | Look -> AccessLook
            | Change -> AccessChange
            | Take -> AccessTake

        // A callable call performs its contract's accesses on the arguments it passes.
        let callableAccesses (callable: MirValue) (arguments: MirValue list) =
            match Map.tryFind callable.Type program.TypeDefinitions with
            | Some { Kind = MirCallable contract } ->
                contract.AccessSummary
                |> AccessSummary.accesses
                |> List.iter (fun access ->
                    match access.Target.Root with
                    | ParameterRoot index when index >= 0 ->
                        arguments
                        |> List.tryItem index
                        |> Option.map (places Set.empty)
                        |> Option.defaultValue []
                        |> List.iter (fun target ->
                            record
                                access.AccessKind
                                { target with
                                    Path = target.Path @ access.Target.Path })
                    | _ -> ())
            | _ -> ()

        // The place a value changes where it evaluates: the receiver of a mutating
        // operator, or the source of an exclusive borrow it creates.
        let changedReceiver (value: MirValue) =
            match value.Kind with
            | MirUnary(operation, receiver) when MirOperation.unaryChangesReceiver operation -> Some receiver
            | MirBinary(receiver, operation, _) when
                match MirOperation.binaryReceiverChange program.TypeDefinitions value.Type operation with
                | ReceiverChange.Changed -> true
                | ReceiverChange.ChangedWhenExclusive ->
                    MirParameterPassing.writeToken program.TypeDefinitions value.Type
                | ReceiverChange.Unchanged -> false
                ->
                Some receiver
            | _ -> None

        let rec expression (value: MirValue) =
            match changedReceiver value with
            | Some receiver ->
                add AccessChange receiver
                MirValue.children value |> List.iter expression
            | None -> operands value

        and operands (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _
            | MirField _ -> passed AccessLook value
            | MirTransfer(true, _, nested) -> passed AccessTake nested
            | MirPass(_, mode, _, _, nested) -> passed (passKind mode nested.Type) nested
            | MirCallableCall(callable, arguments) ->
                expression callable
                arguments |> List.iter expression
                callableAccesses callable arguments
            // Any other form: its operands, so no nested access is dropped.
            | _ -> MirValue.children value |> List.iter expression

        // A place used with `kind`, and every access its evaluation performs (H-06).
        and passed kind (operand: MirValue) =
            add kind operand
            placeOperands operand

        // The evaluated parts of a place: its indices and a computed root.
        and placeOperands (target: MirValue) =
            match target.Kind with
            | MirLoadLocal _ -> ()
            | MirField(parent, _) -> placeOperands parent
            | MirBinary(parent, MirFixedArrayIndex, index) ->
                placeOperands parent
                expression index
            | _ -> expression target

        let binary left operation right resultType =
            expression
                { Kind = MirBinary(left, operation, right)
                  Type = resultType }

        let instruction =
            function
            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                Map.tryFind local roots
                |> Option.iter (fun root -> record AccessChange { Root = root; Path = [] })

                expression value
            | MirSnapshotLocal(_, value)
            | MirEvaluate value -> expression value
            // A field or element store changes the stored place (an element's address is a
            // temporary that stands for its array).
            | MirStoreField(local, path, value) ->
                path
                |> List.fold
                    (fun (receiver: MirValue) (owner, field) ->
                        { Kind = MirField(receiver, field)
                          Type = owner })
                    { Kind = MirLoadLocal local
                      Type = value.Type }
                |> add AccessChange

                expression value
            // A deferred body's captures are passed to it where it registers, by the same
            // rule as a call's arguments (a Look-captured write token is a Change, OD2b).
            | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                captures
                |> List.iter (fun (local, mode, typeId, _) ->
                    add
                        (passKind mode typeId)
                        { Kind = MirLoadLocal local
                          Type = typeId })
            | MirRetireLocal(local, typeId) ->
                add
                    AccessTake
                    { Kind = MirLoadLocal local
                      Type = typeId }
            | MirRegisterCleanup(_,
                                 (MirStaticCleanup _ | MirIntrinsicCleanup _ | MirCallableCleanup _ | MirStaticPlaceCleanup _ | MirIntrinsicPlaceCleanup _ | MirCallablePlaceCleanup _))
            | MirDeclareLocal _
            | MirRunCleanups _
            | MirStorageDead _
            // An argument window reserves a place its argument already accessed.
            | MirReserveArgument _
            | MirReleaseArgument _
            | MirStorageReclaim _
            | MirCancellationSnapshot _
            | MirSuspendPoint _ -> ()

        let terminator =
            function
            | MirReturn value
            | MirFail value
            | MirBranch(value, _, _)
            | MirTryResult(value, _, _, _, _) -> expression value
            | MirInvoke(_, values, _, _)
            | MirInvokeNoPanic(_, values, _)
            | MirInvokePanic(_, values, _, _)
            | MirInvokeFailurePanic(_, values, _, _, _)
            | MirInterfaceInvoke(_, _, _, values, _, _, _)
            | MirInterfaceInvokeNoPanic(_, _, _, values, _, _)
            | MirInterfaceInvokePanic(_, _, _, values, _, _, _)
            | MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _)
            | MirBoxCreate(_, _, values, _, _, _)
            | MirSystemBoxAllocate(_, _, values, _, _, _) -> values |> List.iter expression
            | MirCallableInvoke(callable, values, _, _, _) ->
                expression callable
                values |> List.iter expression
                callableAccesses callable values
            // List growth and element replacement change the list they mutate.
            | MirListReserve(receiver, operand, _, _)
            | MirSystemListReserve(receiver, operand, _, _)
            | MirSmallListAdd(receiver, operand, _, _) ->
                add AccessChange receiver
                expression receiver
                expression operand
            | MirSmallListSet(receiver, index, value, _, _) ->
                add AccessChange receiver
                [ receiver; index; value ] |> List.iter expression
            | MirCheckedBinary(left, operation, right, resultType, _, _) -> binary left operation right resultType
            | MirCheckedBinaryFailure(left, operation, right, resultType, _, _, _, _, _, bounds, distinct) ->
                binary left operation right resultType
                (Option.toList bounds @ Option.toList distinct) |> List.iter expression
            | MirCheckedRefCount(operation, operand, resultType, _, _) ->
                expression
                    { Kind = MirUnary(operation, operand)
                      Type = resultType }
            | MirPanic
            | MirTrap
            | MirGoto _
            | MirUnreachable -> ()

        function'.Parameters
        |> List.iteri (fun index parameter ->
            if parameter.Mode = Take then
                record AccessTake { Root = rootAt index; Path = [] })

        for block in function'.Blocks do
            block.Instructions
            |> List.iteri (fun index value ->
                point <- Some(block.Id, index)
                instruction value)

            block.Terminator
            |> Option.iter (fun value ->
                point <- Some(block.Id, block.Instructions.Length)
                terminator value)

        accesses |> Seq.toList

    let private inferAccess program function' =
        witnessedAccesses program function' |> List.map _.Access |> AccessSummary.create

    /// A program whose contracts the summary scheduler produced, and the states of each
    /// SemanticGeneric body-bearing function's and template's relation and access contracts.
    // Contracts(scc) (PERF-IDENTITY-001 T4.8): one component's inferred members with their final
    // relations and states, and the application elisions its passes counted.
    type private ComponentContracts =
        { Contracts: (FunctionId * RelationDescriptor * ContractState) list
          Elisions: int64 }

    // The mutable schedule a component solve runs against: the production's own state on the
    // caller (serial), or one speculative task's private rows over a caller-frozen snapshot
    // (T5.3). The solve algorithm is one; only this environment differs.
    type private SolveEnv =
        { Check: unit -> unit
          Program: RelationProgram
          Current: FunctionId -> MirFunction
          SetCurrent: FunctionId -> MirFunction -> unit
          SetState: FunctionId -> ContractState -> unit
          FunctionsNow: unit -> Map<FunctionId, MirFunction>
          SlotsNow: unit -> Map<FunctionId, bool * RelationDescriptor>
          ConformancesNow: unit -> MirConformance list
          // One inference pass with its member evaluations (measurement counts only).
          CountPass: int64 -> unit }

    // A speculative component solve's result, consumed by `contractsProduct` on the caller
    // after its reads validate: the inferred members' final rows and states, every read its
    // passes made, its pass count (the application elisions its passes count) and the charges
    // it recorded, replayed only on acceptance.
    type private PrecomputedComponent =
        { Rows: Map<FunctionId, MirFunction>
          States: Map<FunctionId, ContractState>
          Reads: ResizeArray<ContractReads>
          Passes: int
          Charges: WorkCharge list
          // The solve's measurement counts, added to the production's only on acceptance.
          InferencePasses: int64
          InferenceEvaluations: int64
          InferenceWork: int64 }

    let private header (function': MirFunction) = { function' with Blocks = [] }

    // The rows a component's inference may read outside its members, as its key binds them: each
    // function its members name, by contract, and the closures they create, whole.
    let private componentSlice rowAt targets closures =
        targets
        |> List.map (fun target -> target, rowAt target |> Option.map header)
        |> Map.ofList,
        closures |> List.map (fun target -> target, rowAt target) |> Map.ofList

    // Whether every row a component's passes read outside its members is the slice's row of the
    // same kind; a read outside the slice makes the component's product transient.
    let private componentCovered (members: Set<FunctionId>) (contracts, bodies) (reads: ContractReads seq) =
        reads
        |> Seq.forall (fun read ->
            read.Rows
            |> List.forall (fun (target, row) ->
                members.Contains target
                || (if List.contains target read.Bodies then
                        Map.tryFind target bodies = Some row
                    else
                        Map.tryFind target contracts = Some(Option.map header row))))

    // The program facts every component's inference reads besides rows, slots, conformances and
    // source points: types, applications, interfaces, imports and every function's header. Source
    // maps, origins and the semantic context are left out: they move with any body edit, and
    // inference reads only its members' source points (componentPoints).
    let private programDigest (body: UncheckedMir) =
        StructuralFingerprint.ofValue (
            (body.Phase,
             body.IdentityPackage,
             body.AuthenticatedTypes,
             body.AuthenticatedProtocols,
             body.OptionRoles,
             body.Types,
             body.StableTypeKeys,
             body.StableInterfaceKeys,
             body.TypeTemplates,
             body.TypeApplications),
            (body.TypeConstructors,
             body.ConstantArguments,
             body.FixedArrays,
             body.FunctionTemplates
             |> List.map (fun template ->
                 { template with
                     Function = header template.Function }),
             body.FunctionApplications,
             body.ImportedFunctionTemplateIds,
             body.OpaqueAccessRows,
             body.ImportedFunctions,
             body.Interfaces),
            (body.SpecializationSelections,
             body.OpaqueInterfaces,
             body.ErasedInterfaces,
             body.CanonicalDisjointFunctionId,
             body.CanonicalDisjointFunctionIds,
             body.Functions |> List.map header)
        )
        |> ContentHash.value

    // The source order a member's recovery problems take (MirDiagnosticOrder.pointOrder): its block
    // positions and origin, absolute today (declaration-relative ranges are stage 2, ruling R94).
    let private componentPoints (body: UncheckedMir) (function': MirFunction) =
        let positions, start =
            (MirDiagnosticOrder.pointOrder body function').Positions.Value

        (positions
         |> Seq.map (fun pair -> pair.Key, pair.Value)
         |> Seq.sort
         |> Seq.toList),
        start

    // A component's stable identity: the digest of its members' sorted function keys.
    let private componentIdentity (rows: MirFunction list) =
        rows
        |> List.map (_.StableKey >> FunctionKeys.text)
        |> List.sort
        |> String.concat "\n"
        |> ContentHash.ofString
        |> ContentHash.value

    // A digest memoized by the identity of the value it digests (slots, conformances).
    let private digestByIdentity () =
        let mutable last: (obj * string) option = None

        fun (value: obj) ->
            match last with
            | Some(previous, digest) when obj.ReferenceEquals(previous, value) -> digest
            | _ ->
                let digest = StructuralFingerprint.ofValue value |> ContentHash.value
                last <- Some(value, digest)
                digest

    type internal ProducedContracts =
        { Body: UncheckedMir
          States: Map<FunctionId, MirContractStates>
          Counts: (string * int64) list }

    /// P3, P3b and P3c (compiler/borrow-solver.md, "Summary production on MIR: the phase
    /// schedule"). Every local body and template whose relations its source does not
    /// state, and that is not a capsule's published template, gets the least fixed point
    /// of its component (Verified), or its conservative ceiling when the component
    /// exhausts its budget (Explicit); a body whose result inference cannot describe
    /// stays Unavailable with the bottom contract, which admission rejects (MIR062).
    /// Stated contracts are read, never replaced. Each forwarded associated relation is
    /// derived once its conformance's members are final, before any caller reads it (a
    /// caller through an interface with forwarded relations follows those members), and
    /// every application reads its template's contract at its substitution.
    // `checkWork` charges the owner's MIR work budget for every recursive point read of
    // contract inference; exhaustion fails the request closed (never an empty fact).
    let internal produceWithBudgetAndWork (work: MirWork) passBudget builtins (body: UncheckedMir) : ProducedContracts =
        let mutable inferenceWork = 0L

        let checkWork () =
            work.Check()
            inferenceWork <- inferenceWork + 1L

        let families = work.Families
        let program = relationProgram builtins body

        let owned = body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let ownedIds = owned |> List.map _.FunctionId |> Set.ofList

        let stated =
            owned
            |> List.filter (fun function' ->
                not (RelationDescriptor.relations function'.Relations).IsEmpty
                || body.ImportedFunctionTemplateIds.Contains function'.FunctionId)
            |> List.map _.FunctionId
            |> Set.ofList

        let templates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template)
            |> Map.ofList

        let applicationTemplates =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> Map.ofList

        let memberOf target =
            Map.tryFind target applicationTemplates |> Option.defaultValue target

        let interfaces =
            body.Interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList

        // A conformance with a forwarded relation is derived from its members, so a
        // caller through its interface follows them.
        let forwardingMembers =
            body.Conformances
            |> List.filter forwarded
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.map (fun binding -> conformance.InterfaceId, memberOf binding.Target))
            |> List.groupBy fst
            |> List.map (fun (interfaceId, members) -> interfaceId, members |> List.map snd)
            |> Map.ofList

        // Every function an owned function names: its direct targets, their templates and the
        // members its interface calls forward to (the successors are the owned ones of these).
        let named =
            owned
            |> List.map (fun function' ->
                let direct =
                    functionFunctionTargets ignore program.TypeDefinitions Map.empty function'

                function'.FunctionId,
                (direct,
                 (direct |> List.map memberOf)
                 @ (interfaceCalls function'
                    |> List.collect (fun interfaceId ->
                        Map.tryFind interfaceId forwardingMembers |> Option.defaultValue []))))
            |> Map.ofList

        let targetsOf id =
            let direct, members = Map.find id named
            direct @ members |> List.distinct

        let successors =
            named
            |> Map.map (fun _ (_, members) -> members |> List.filter ownedIds.Contains |> List.distinct)

        let mutable current =
            owned
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let originals = current
        let mutable conformances = body.Conformances
        let hasForwardedConformances = body.Conformances |> List.exists forwarded
        let states = Dictionary<FunctionId, ContractState>()

        for id in stated do
            states[id] <- Explicit

        // An application reads its template's current contract (P3c); one that does not
        // match its template keeps its own, which the export check then rejects.
        // The application, signature, constraints and type catalog are fixed for this
        // production. Cache only calculations that never entered constant
        // normalization, including failed or zero-charge attempts. Other calls retain
        // their original budget and normalization work. The non-normalizing path
        // reads fixed catalogs; missing-array failures are private and discarded.
        let constantFreeCatalog =
            body.ConstantArguments.IsEmpty
            && (body.FixedArrays
                |> List.forall (fun array ->
                    match array.Length with
                    | KnownExtent _ -> true
                    | DependentExtent _ -> false))
            && (body.Types
                |> List.forall (fun definition ->
                    match definition.Kind with
                    | MirSmallList(_, _, DependentExtent _) -> false
                    | _ -> true))

        // Keep the latest result per application object, not ID: malformed duplicate
        // IDs must retain functionsNow's existing list overwrite order. A result holds for
        // its template's contract and the conformance list it read (RR-15: a bound's
        // associated relations, which a forwarded derivation replaces).
        let applicationContracts =
            Dictionary<MirFunctionApplication, RelationDescriptor * MirConformance list * RelationDescriptor>(
                HashIdentity.Reference
            )

        let current' (previous, read, _) relations =
            previous = relations && obj.ReferenceEquals(read, conformances)

        let mutable applicationEvaluations = 0L
        let mutable applicationElisions = 0L
        let mutable inferencePasses = 0L
        let mutable inferenceEvaluations = 0L
        let mutable reusedComponents = 0L
        let componentSizes = Dictionary<int, int64>()
        let recursiveSizes = Dictionary<int, int64>()

        // RR-15: whether a bound of an application's template selects an exact conformance
        // whose interface methods, at its current associated relations, lend nothing
        // exclusively (copyForwarded's associated reading).
        let boundLendsShared () =
            let boundary = program.Boundary ignoreRead current conformances

            fun subject interfaceId interfaceArguments ->
                match
                    Map.tryFind interfaceId interfaces,
                    MirFacts.selectExactConformance
                        boundary.Constructors
                        boundary.TypeApplications
                        program.TypeDefinitions
                        program.FixedArrays
                        boundary.Conformances
                        subject
                        interfaceId
                        interfaceArguments
                with
                | Some interface', ExactConformance(conformance, _) ->
                    interface'.Methods
                    |> List.forall (fun method' ->
                        match
                            RelationDescriptor.instantiateAssociated
                                conformance.AssociatedRelations
                                method'.RelationApplications
                                method'.Relations
                        with
                        | Ok relations ->
                            RelationDescriptor.relations relations
                            |> List.forall (function
                                | ExclusiveBorrow _ -> false
                                | _ -> true)
                        | Error _ -> false)
                | _ -> false

        let applicationContract (application: MirFunctionApplication) =
            applicationEvaluations <- applicationEvaluations + 1L

            match Map.tryFind application.TemplateFunctionId templates with
            | Some template ->
                let function' = Map.find application.TemplateFunctionId current

                match applicationContracts.TryGetValue application with
                | true, ((_, _, relations) as memo) when current' memo function'.Relations -> relations
                | _ ->
                    let constantRequests = program.SubstitutionConstantRequests()

                    let relations =
                        applicationRelations
                            program.Classifier
                            program.TypeDefinitions
                            program.Catalog
                            program.Substitute
                            (boundLendsShared ())
                            { template with Function = function' }
                            application
                        |> Result.defaultValue application.Relations

                    if constantRequests = program.SubstitutionConstantRequests() then
                        applicationContracts[application] <- function'.Relations, conformances, relations
                    else
                        applicationContracts.Remove application |> ignore

                    relations
            | None -> application.Relations

        let rebuildFunctions () =
            body.FunctionApplications
            |> List.fold
                (fun functions application ->
                    match Map.tryFind application.TemplateFunctionId current with
                    | Some template ->
                        Map.add
                            application.FunctionId
                            (applicationMember template application (applicationContract application))
                            functions
                    | None -> functions)
                current

        // Disjoint rows retain their current snapshot nodes. A budget-sensitive
        // catalog revisits every application without an existing exact memo, plus
        // changed templates, in original ordinal order. Only a call that would
        // already return from applicationContracts before any substitution or
        // normalization entry can be elided. Its first publication always runs.
        // Constant-free catalogs preserve their existing changed-member order;
        // malformed collisions preserve the original complete fold.
        let applicationIds = body.FunctionApplications |> List.map _.FunctionId

        let incrementalFunctions =
            owned.Length = ownedIds.Count
            && applicationIds.Length = (Set.ofList applicationIds).Count
            && (applicationIds |> List.forall (ownedIds.Contains >> not))

        let applications = body.FunctionApplications |> List.toArray

        let applicationsByTemplate =
            body.FunctionApplications
            |> List.indexed
            |> List.groupBy (snd >> _.TemplateFunctionId)
            |> List.map (fun (id, rows) -> id, rows |> List.map fst)
            |> Map.ofList

        let nonReusableApplications = SortedSet<int>(seq { 0 .. applications.Length - 1 })

        let changedFunctions = HashSet<FunctionId>(ownedIds)
        let mutable functionSnapshot = current
        let mutable flushedConformances = conformances

        let setCurrent id function' =
            current <- Map.add id function' current
            changedFunctions.Add id |> ignore

        // The applications a functionsNow pass visits. A derived conformance list
        // invalidates every application's memo (RR-15).
        let scheduledVisits () =
            let conformancesChanged =
                not (obj.ReferenceEquals(flushedConformances, conformances))

            flushedConformances <- conformances

            if conformancesChanged then
                [| 0 .. applications.Length - 1 |]
            elif constantFreeCatalog then
                changedFunctions
                |> Seq.collect (fun id -> Map.tryFind id applicationsByTemplate |> Option.defaultValue [])
                |> Seq.toArray
            else
                let pending = SortedSet<int>(nonReusableApplications)

                for id in changedFunctions do
                    for index in Map.tryFind id applicationsByTemplate |> Option.defaultValue [] do
                        pending.Add index |> ignore

                pending |> Seq.toArray

        let functionsNow () =
            if not incrementalFunctions then
                rebuildFunctions ()
            else
                for id in changedFunctions do
                    let template = Map.find id current
                    functionSnapshot <- Map.add id template functionSnapshot

                let visits = scheduledVisits ()
                applicationElisions <- applicationElisions + int64 (applications.Length - visits.Length)

                for index in visits do
                    let application = applications[index]

                    match Map.tryFind application.TemplateFunctionId current with
                    | Some template ->
                        let relations = applicationContract application

                        if
                            Map.tryFind application.FunctionId functionSnapshot
                            |> Option.exists (fun previous -> previous.Relations = relations)
                        then
                            ()
                        else
                            functionSnapshot <-
                                Map.add
                                    application.FunctionId
                                    (applicationMember template application relations)
                                    functionSnapshot

                        // The application snapshot is current before its ordinal may
                        // leave the always-visit set. A later template update puts it
                        // back in the scheduled union, even after bottom or ceiling.
                        match applicationContracts.TryGetValue application with
                        | true, memo when current' memo template.Relations ->
                            nonReusableApplications.Remove index |> ignore
                        | _ -> nonReusableApplications.Add index |> ignore
                    | None -> ()

                changedFunctions.Clear()
                functionSnapshot

        let finalized = HashSet<FunctionId>()

        // Slot contracts read only interfaces, application-template identities and
        // conformance relations. A pass freezes this map just as it freezes functions.
        let mutable lastSlots = None

        let slotsNow () =
            match lastSlots with
            | Some(previous, slots) when obj.ReferenceEquals(previous, conformances) -> slots
            | _ ->
                let slots = slotContracts interfaces applicationTemplates conformances
                lastSlots <- Some(conformances, slots)
                slots

        let deriveReadyConformances () =
            // The former visit also charged constant normalization when no row
            // forwarded a contract. Retain that schedule for budget-sensitive catalogs.
            if not hasForwardedConformances && not constantFreeCatalog then
                functionsNow () |> ignore

            if hasForwardedConformances then
                let functions = functionsNow ()

                let forwards (member': MirFunction) =
                    forwardedContract program (unrecordedReading program functions conformances member') member' = Some
                        member'.Relations

                let mutable changed = false

                let derived =
                    conformances
                    |> List.map (fun conformance ->
                        if
                            forwarded conformance
                            && conformance.MethodBindings
                               |> List.forall (fun binding ->
                                   let target = memberOf binding.Target
                                   not (ownedIds.Contains target) || finalized.Contains target)
                        then
                            let relations =
                                associatedRelations program.Classifier interfaces functions forwards conformance

                            if relations <> conformance.AssociatedRelations then
                                changed <- true

                                { conformance with
                                    AssociatedRelations = relations }
                            else
                                conformance
                        else
                            conformance)

                if changed then
                    conformances <- derived

        // A converged or budget-exhausted solve's members' states: the ceiling when the
        // component still changed at its budget, else each member is Verified exactly when its
        // latest inference is its final contract.
        let solveStates
            (env: SolveEnv)
            (inferred: FunctionId list)
            (latest: Dictionary<FunctionId, RelationDescriptor option>)
            changed
            =
            if changed then
                for id in inferred do
                    let function' = env.Current id

                    match
                        ceiling env.Program function'
                        |> Result.bind (fun relations ->
                            RelationDescriptor.relations relations @ ceilingRetentions env.Program function'
                            |> RelationDescriptor.create
                            |> Result.mapError (fun _ -> "reading is not canonical"))
                    with
                    | Ok relations ->
                        env.SetCurrent id { function' with Relations = relations }
                        env.SetState id Explicit
                    | Error _ -> env.SetState id Unavailable
            else
                // The former confirming pass also visited the applications, which spends
                // the shared constant budget of a budget-sensitive catalog. Retain that
                // visit, as deriveReadyConformances does; it charges no MIR work.
                if not constantFreeCatalog then
                    env.FunctionsNow() |> ignore

                for id in inferred do
                    env.SetState
                        id
                        (match latest[id] with
                         | Some relations when relations = (env.Current id).Relations -> Verified
                         | _ -> Unavailable)

        // One component's inference (P3, P3b ceiling): bottom, passes to the fixed point or the
        // budget, then the members' states. Returns every read its passes made.
        let solve (env: SolveEnv) (inferred: FunctionId list) budget =
            for id in inferred do
                let function' = env.Current id

                env.SetCurrent
                    id
                    { function' with
                        Relations = bottom env.Program function' }

            let mutable changed = not inferred.IsEmpty
            let mutable passes = 0
            // Each member's latest inference and its reads (componentPass). A pass that changes
            // nothing read the same contracts, slots and conformances it leaves behind, so the
            // latest results classify the component.
            let latest = Dictionary<FunctionId, RelationDescriptor option>()
            let reads = Dictionary<FunctionId, ContractReads>()
            let allReads = ResizeArray<ContractReads>()

            while changed && passes <= budget do
                changed <- false
                passes <- passes + 1
                let functions = env.FunctionsNow()
                let slots = env.SlotsNow()

                let updates, evaluations =
                    componentPass
                        env.Check
                        env.Program
                        slots
                        functions
                        (env.ConformancesNow())
                        originals
                        latest
                        reads
                        inferred

                env.CountPass evaluations

                for id, relations in updates do
                    let function' = env.Current id

                    if relations <> function'.Relations then
                        env.SetCurrent id { function' with Relations = relations }
                        changed <- true

                allReads.AddRange reads.Values

            solveStates env inferred latest changed
            allReads

        // The caller's own schedule: the serial environment every non-speculative solve runs in.
        let serialEnv: SolveEnv =
            { Check = checkWork
              Program = program
              Current = fun id -> Map.find id current
              SetCurrent = setCurrent
              SetState = fun id state -> states[id] <- state
              FunctionsNow = functionsNow
              SlotsNow = slotsNow
              ConformancesNow = fun () -> conformances
              CountPass =
                fun evaluations ->
                    inferencePasses <- inferencePasses + 1L
                    inferenceEvaluations <- inferenceEvaluations + evaluations }

        // The caller-frozen state a speculative batch reads (T5.3): the flushed function
        // snapshot, slot map and conformance list at the batch's start. Set on the caller
        // before each batch dispatch and only read by its tasks.
        let mutable batchSnapshot: Map<FunctionId, MirFunction> = Map.empty
        let mutable batchSlots: Map<FunctionId, bool * RelationDescriptor> = Map.empty
        let mutable batchConformances: MirConformance list = []

        // One component solved speculatively over the frozen batch state: private member rows,
        // a private copy-query recovery and a substitution that refuses (a reusable component
        // touches no shared catalog; a task that tries is discarded and re-solved serially).
        // Its `FunctionsNow` flushes only its own changed rows, which is exact here: the
        // caller's flush before the batch cleared the pending rows and a reusable member
        // visits no application.
        let solveSpeculative (worker: MirWork) (inferred: FunctionId list, budget: int) =
            let mutable localCurrent =
                inferred |> List.map (fun id -> id, Map.find id originals) |> Map.ofList

            let mutable localSnapshot = batchSnapshot
            let localChanged = HashSet<FunctionId>()
            let mutable passes = 0
            let localStates = Dictionary<FunctionId, ContractState>()
            let mutable localPasses = 0L
            let mutable localEvaluations = 0L
            let mutable localWork = 0L

            let taskProgram =
                { program with
                    Recovery = program.RecoveryPrivate()
                    Substitute =
                        fun _ _ -> invalidOp "a speculative contract task entered the shared substitution catalog"
                    SubstitutionRequests = fun () -> 0L
                    SubstitutionConstantRequests = fun () -> 0L }

            let env: SolveEnv =
                { Check =
                    fun () ->
                        worker.Check()
                        localWork <- localWork + 1L
                  Program = taskProgram
                  Current = fun id -> Map.find id localCurrent
                  SetCurrent =
                    fun id function' ->
                        localCurrent <- Map.add id function' localCurrent
                        localChanged.Add id |> ignore
                  SetState = fun id state -> localStates[id] <- state
                  FunctionsNow =
                    fun () ->
                        passes <- passes + 1

                        for id in localChanged do
                            localSnapshot <- Map.add id (Map.find id localCurrent) localSnapshot

                        localChanged.Clear()
                        localSnapshot
                  SlotsNow = fun () -> batchSlots
                  ConformancesNow = fun () -> batchConformances
                  CountPass =
                    fun evaluations ->
                        localPasses <- localPasses + 1L
                        localEvaluations <- localEvaluations + evaluations }

            let reads = solve env inferred budget

            { Rows = localCurrent
              States = localStates |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq
              Reads = reads
              Passes = passes
              Charges = []
              InferencePasses = localPasses
              InferenceEvaluations = localEvaluations
              InferenceWork = localWork }

        let unit = body.IdentityPackage + "@" + work.Unit
        let program' = lazy (programDigest body)
        let slotsDigest = digestByIdentity ()
        let conformancesDigest = digestByIdentity ()

        let rowAt id =
            Map.tryFind id current |> Option.orElse (Map.tryFind id functionSnapshot)

        // A component is a Contracts(scc) product (PERF-IDENTITY-001 T4.8) when its passes visit
        // no application, so they touch no shared catalog: a constant-free catalog with
        // incremental application rows, no member with applications and none pending.
        let reusable (members: FunctionId list) =
            incrementalFunctions
            && constantFreeCatalog
            && not (members |> List.exists applicationsByTemplate.ContainsKey)
            && not (changedFunctions |> Seq.exists applicationsByTemplate.ContainsKey)

        // A component's key input: everything its inference reads (R94: a dense shift misses).
        let componentInput (members: FunctionId list) (inferred: FunctionId list) budget rows slice =
            StructuralFingerprint.ofValue (
                program'.Value,
                budget,
                inferred,
                rows,
                members |> List.map program.ScopeCaptures,
                rows |> List.map (componentPoints body),
                slotsDigest (box (slotsNow ())),
                conformancesDigest (box conformances),
                slice
            )
            |> ContentHash.value

        // A validated precompute applied in place of solving again: its recorded charges
        // replay, its final rows and states land, and its passes count the application
        // elisions the serial solve's functionsNow calls count (a reusable solve visits no
        // application, so every pass elides all of them). Returns the reads its passes made.
        let applyPrecomputed (pre: PrecomputedComponent) (inferred: FunctionId list) =
            families.Count "contracts-precomputed"
            work.Traces.Replay pre.Charges

            for id in inferred do
                setCurrent id (Map.find id pre.Rows)
                states[id] <- Map.find id pre.States

            applicationElisions <- applicationElisions + int64 (pre.Passes * applications.Length)
            inferencePasses <- inferencePasses + pre.InferencePasses
            inferenceEvaluations <- inferenceEvaluations + pre.InferenceEvaluations
            inferenceWork <- inferenceWork + pre.InferenceWork
            pre.Reads

        let contractsProduct
            (precompute: PrecomputedComponent option)
            (members: FunctionId list)
            (inferred: FunctionId list)
            budget
            =
            let rows = members |> List.map (fun id -> Map.find id originals)

            let slice =
                componentSlice rowAt (members |> List.collect targetsOf) (rows |> List.collect MirFacts.createdClosures)

            let input = lazy (componentInput members inferred budget rows slice)
            let mutable computed = false

            let product =
                families.Product(
                    (fun () -> "Contracts:" + unit + "/" + componentIdentity rows + "@" + input.Value),
                    (fun () ->
                        computed <- true
                        families.Count "contracts-inferred"

                        let shared () =
                            program.SubstitutionRequests(), program.SubstitutionConstantRequests()

                        let before, evaluations, elisions =
                            shared (), applicationEvaluations, applicationElisions

                        let reads =
                            match precompute with
                            | Some pre -> applyPrecomputed pre inferred
                            | None -> solve serialEnv inferred budget

                        if
                            shared () <> before
                            || applicationEvaluations <> evaluations
                            || not (componentCovered (Set.ofList members) slice reads)
                        then
                            families.MarkTransient()

                        { Contracts = inferred |> List.map (fun id -> id, (Map.find id current).Relations, states[id])
                          Elisions = applicationElisions - elisions }),
                    (fun _ -> ContentHash.ofString input.Value)
                )

            if not computed then
                reusedComponents <- reusedComponents + 1L

                for id, relations, state in product.Contracts do
                    setCurrent
                        id
                        { Map.find id current with
                            Relations = relations }

                    states[id] <- state

                applicationElisions <- applicationElisions + product.Elisions

        let components: FunctionId list array =
            GraphComponents.components (owned |> List.map _.FunctionId) (fun id -> Map.find id successors)
            |> List.toArray

        // Count the scheduler's actual components, including singleton self cycles. A call
        // chain contributes singletons; it never contributes one large SCC. The component
        // list is the schedule's own, independent of batching and job count.
        for members in components do
            let size = members.Length

            let increment (counts: Dictionary<int, int64>) =
                let previous =
                    match counts.TryGetValue size with
                    | true, value -> value
                    | _ -> 0L

                counts[size] <- previous + 1L

            increment componentSizes

            if size > 1 || (members |> List.exists (fun id -> List.contains id successors[id])) then
                increment recursiveSizes

        let componentPlan (members: FunctionId list) =
            let inferred = members |> List.filter (stated.Contains >> not)

            let paths =
                members |> List.sumBy (fun id -> latticePaths program (Map.find id current))

            inferred, passBudget paths

        let produceComponent precompute (members: FunctionId list) (inferred: FunctionId list) budget =
            if not inferred.IsEmpty && reusable members then
                contractsProduct precompute members inferred budget
            else
                solve serialEnv inferred budget |> ignore

            for id in members do
                finalized.Add id |> ignore

            deriveReadyConformances ()

        // Consecutive components a speculative batch may solve (T5.3): reusable (its passes
        // visit no application and touch no shared catalog) with no forwarded conformance in
        // the body (deriving one between components would change what later solves read) and
        // something to infer. Every other component keeps the serial schedule.
        let batchEligible (members: FunctionId list) (inferred: FunctionId list) =
            work.Jobs > 1
            && not inferred.IsEmpty
            && not hasForwardedConformances
            && reusable members

        // Whether a speculative outcome read exactly what the serial solve at this point
        // reads: every row outside its own members is the same object in the merged snapshot
        // (pending rows flushed), every absence still absent, and the frozen slots and
        // conformances are the schedule's own objects. Its own members' iterates are its
        // private schedule, identical once its outside reads are.
        let readsCurrent (pre: PrecomputedComponent) (own: Set<FunctionId>) =
            let merged =
                (functionSnapshot, changedFunctions)
                ||> Seq.fold (fun snapshot id -> Map.add id (Map.find id current) snapshot)

            // Slots and conformances compare against the schedule's CURRENT objects, not the
            // frozen batch ones the task read: equality with the batch snapshot alone would
            // accept a solve whose slot or conformance inputs a predecessor replaced.
            let slots = slotsNow ()

            pre.Reads
            |> Seq.forall (fun reads ->
                obj.ReferenceEquals(reads.Slots, slots)
                && obj.ReferenceEquals(reads.Conformances, conformances)
                && reads.Rows
                   |> List.forall (fun (target, row) ->
                       own.Contains target
                       || match row, Map.tryFind target merged with
                          | None, None -> true
                          | Some read, Some present -> obj.ReferenceEquals(read, present)
                          | Some _, None
                          | None, Some _ -> false))

        let mutable componentIndex = 0

        while componentIndex < components.Length do
            let members = components[componentIndex]
            let inferred, budget = componentPlan members

            if not (batchEligible members inferred) then
                produceComponent None members inferred budget
                componentIndex <- componentIndex + 1
            else
                // The whole consecutive run of batchable components, planned against the
                // rows this point of the schedule holds (a component's own members are
                // never another's writes, so their plans read the same rows serially).
                let batch = ResizeArray<FunctionId list * FunctionId list * int>()
                let mutable next = componentIndex
                let mutable planning = true

                while planning && next < components.Length do
                    let batchMembers = components[next]
                    let batchInferred, batchBudget = componentPlan batchMembers

                    if batchEligible batchMembers batchInferred then
                        batch.Add(batchMembers, batchInferred, batchBudget)
                        next <- next + 1
                    else
                        planning <- false

                if batch.Count < 2 then
                    produceComponent None members inferred budget
                    componentIndex <- componentIndex + 1
                else
                    // Freeze the snapshot the tasks read. The flush is the one the first
                    // component's first serial pass performs; its application elision is
                    // counted by that component's passes, not here.
                    let elisions = applicationElisions
                    batchSnapshot <- functionsNow ()
                    applicationElisions <- elisions
                    batchSlots <- slotsNow ()
                    batchConformances <- conformances

                    let speculations =
                        MirWorkSpeculation.map
                            work
                            (batch
                             |> Seq.map (fun (_, batchInferred, batchBudget) -> batchInferred, batchBudget)
                             |> Seq.toList)
                            solveSpeculative

                    for (batchMembers, batchInferred, batchBudget), speculation in Seq.zip batch speculations do
                        let precompute =
                            match speculation.Outcome with
                            | Choice1Of2 pre when readsCurrent pre (Set.ofList batchInferred) ->
                                Some
                                    { pre with
                                        Charges = speculation.Charges }
                            | _ ->
                                families.Count "contracts-speculative-discarded"
                                None

                        produceComponent precompute batchMembers batchInferred batchBudget

                    componentIndex <- next

        // P5: every body and template whose source states no access summary, and that is
        // not a capsule's published template, gets its inferred summary (Verified); a
        // stated ceiling stays the contract (Explicit), which P6 checks the body against.
        let accesses = accessProgram program body

        let accessStated (function': MirFunction) =
            not (AccessSummary.accesses function'.AccessSummary).IsEmpty
            || body.ImportedFunctionTemplateIds.Contains function'.FunctionId

        let finished (function': MirFunction) =
            let current = Map.find function'.FunctionId current

            { function' with
                Relations = current.Relations
                AccessSummary =
                    if accessStated function' then
                        function'.AccessSummary
                    else
                        inferAccess accesses function' }

        { Body =
            { body with
                Functions = body.Functions |> List.map finished
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function = finished template.Function })
                FunctionApplications =
                    body.FunctionApplications
                    |> List.map (fun application ->
                        { application with
                            Relations = applicationContract application })
                Conformances = conformances }
          States =
            let stated =
                owned |> List.filter accessStated |> List.map _.FunctionId |> Set.ofList

            states
            |> Seq.map (fun pair ->
                pair.Key,
                { RelationState = pair.Value
                  AccessState = if stated.Contains pair.Key then Explicit else Verified })
            |> Map.ofSeq
          Counts =
            [ "summary-application-calls", applicationEvaluations
              "summary-application-elisions", applicationElisions
              "summary-inference-passes", inferencePasses
              "summary-inference-evaluations", inferenceEvaluations
              "summary-inference-work", inferenceWork
              "summary-inference-reused-components", reusedComponents
              for KeyValue(size, count) in componentSizes |> Seq.sortBy _.Key do
                  "summary-component-size-" + string size, count
              for KeyValue(size, count) in recursiveSizes |> Seq.sortBy _.Key do
                  "summary-recursive-component-size-" + string size, count ] }

    /// P3, P3b and P3c with the schedule's pass budget: a component whose members name
    /// `places` boundary places in all (latticePaths) may iterate places x places + 1
    /// times, a bound of its lattice height plus the confirming pass (RR-13).
    let internal produceWithFamilies (work: MirWork) builtins body =
        produceWithBudgetAndWork work (fun places -> places * places + 1) builtins body

    /// `produceWithFamilies` outside a request (tests and tools): every component in place.
    let internal produceWithWork checkWork builtins body =
        produceWithFamilies (MirWork.unmetered checkWork ignore) builtins body

    // P6 at SemanticGeneric. Every policy checks that every body-bearing function and template
    // has exactly one contract state, that no access contract is Unavailable and that an imported
    // capsule template's published access contract covers its body (imported data). `rederive`
    // instead checks that a Verified relation or access contract, which the summary scheduler
    // produced in this compile, equals its body's re-derivation against the admitted contracts
    // (decision VC1-R: Paranoid and Shadow only). Error names the first violation (MIR062: a
    // producer or a forged contract, never the source program). An Unavailable contract is
    // rejected by the export check (BorrowExports), after the body's own source rules.
    let private checkContractsWithWork
        rederive
        checkWork
        builtins
        (states: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        =
        let program = lazy (relationProgram builtins body)

        let owned = body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let functions =
            let templates =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template.Function)
                |> Map.ofList

            body.FunctionApplications
            |> List.fold
                (fun functions application ->
                    match Map.tryFind application.TemplateFunctionId templates with
                    | Some template ->
                        Map.add
                            application.FunctionId
                            (applicationMember template application application.Relations)
                            functions
                    | None -> functions)
                (owned
                 |> List.map (fun function' -> function'.FunctionId, function')
                 |> Map.ofList)

        let ownedIds = owned |> List.map _.FunctionId |> Set.ofList
        let stateIds = states |> Map.keys |> Set.ofSeq

        let slots () =
            slotContracts
                (body.Interfaces
                 |> List.map (fun interface' -> interface'.InterfaceId, interface')
                 |> Map.ofList)
                (body.FunctionApplications
                 |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                 |> Map.ofList)
                body.Conformances

        let accesses = lazy (accessProgram program.Value body)

        // P6 for access: a Verified summary equals its body's re-derivation; a capsule's
        // published summary covers the consumer's derivation, or the imported fact is
        // invalid (a stated source ceiling is the program's own SEM201, located below).
        let accessProblem (function': MirFunction) =
            let name = $"function#{FunctionId.value function'.FunctionId}"

            match (Map.find function'.FunctionId states).AccessState with
            | Verified when rederive && inferAccess accesses.Value function' <> function'.AccessSummary ->
                Some $"MIR062 verified access contract of {name} differs from its body"
            | Explicit when
                not rederive
                && body.ImportedFunctionTemplateIds.Contains function'.FunctionId
                && not (AccessSummary.refines function'.AccessSummary (inferAccess accesses.Value function'))
                ->
                Some $"MIR062 published access contract of capsule template {name} does not cover its body"
            | Unavailable when not rederive -> Some $"MIR062 access contract of {name} was not produced"
            | Verified
            | Explicit
            | Unavailable -> None

        if ownedIds <> stateIds then
            Error "MIR062 contract states do not cover exactly the body-bearing functions"
        else
            owned
            |> List.tryPick (fun function' ->
                match (Map.find function'.FunctionId states).RelationState with
                // A member whose slot relation P3b derived after the member was final
                // did not adopt it: either derivation is its body's.
                | Verified when
                    rederive
                    && [ slots (); Map.empty ]
                       |> List.forall (fun slots ->
                           inferContract
                               ignoreRead
                               checkWork
                               program.Value
                               slots
                               functions
                               body.Conformances
                               function'
                           <> Some function'.Relations)
                    ->
                    Some
                        $"MIR062 verified relation contract of function#{FunctionId.value function'.FunctionId} differs from its body"
                | _ -> accessProblem function')
            |> function
                | Some problem -> Error problem
                | None -> Ok()

    /// P6 at SemanticGeneric in every policy: contract-state coverage, no Unavailable access
    /// contract, and imported capsule templates' published access contracts cover their bodies.
    let internal verifyContractStatesWithWork checkWork builtins states body =
        checkContractsWithWork false checkWork builtins states body

    /// P6's re-derivation of the Verified contracts this compile produced (decision VC1-R):
    /// Paranoid and Shadow only.
    let internal verifyRederivationWithWork checkWork builtins states body =
        checkContractsWithWork true checkWork builtins states body

    /// One kind of fact the FN7 capsule cross-check compares (capsuleContractProblem): its name in
    /// the BKI253 text and its facts in a descriptor, compared by BorrowExports.statedCovers (each
    /// re-derived fact listed by a published one of the same kind). This list is the cross-check's
    /// one extension point: a new re-derivable summary kind adds an arm here (BORROW-CLOSEOUT-002
    /// C10b; C6's TakeRetention summaries, CO-R64).
    type private CapsuleFactArm =
        { Kind: string
          Facts: RelationDescriptor -> BoundaryRelation list }

    let private capsuleFactArms =
        [ { Kind = "result"
            Facts =
              fun descriptor ->
                  RelationDescriptor.relations descriptor
                  |> List.filter (fun relation ->
                      not (RelationDescriptor.isRetention relation)
                      && (match relation with
                          | FailureRelation _ -> false
                          | _ -> true)) }
          { Kind = "retention"
            Facts =
              fun descriptor ->
                  RelationDescriptor.relations descriptor
                  |> List.filter RelationDescriptor.isRetention }
          // FR1: the failure payload's facts are result-shaped inner relations; they are compared
          // only with published failure facts, never with result facts (BP-R244a).
          { Kind = "failure"
            Facts =
              fun descriptor ->
                  RelationDescriptor.relations descriptor
                  |> List.choose (function
                      | FailureRelation inner -> Some inner
                      | _ -> None) } ]

    /// The FN7 capsule cross-check (BP-R170) at SemanticGeneric, in every policy: an imported
    /// capsule template's published relation contract must cover, kind by kind
    /// (capsuleFactArms: result, retention and FR1 failure facts), the facts the consumer
    /// re-derives from the shipped body (BorrowExports.statedCovers, RE1 upper bounds) under the
    /// template's own reading or its conformance slot reading; one reading must cover every kind.
    /// Some names the first template whose published contract omits a fact its body produces: an
    /// invalid imported fact (BKI253, owner decision 9), refused before the borrow verifier, which
    /// would report it as the consumer's own diagnostic (SEM358, SEM351). A reading inference
    /// cannot describe leaves the template to the verifier, which still fails closed. A published
    /// Disjoint is not re-derived here: inference never produces one, and only the borrow solve
    /// authenticates it (distinct exclusive loans, MIR061 in BorrowExports.authenticateReturn at
    /// the consumer's verification of the capsule body).
    let internal capsuleContractProblem
        checkWork
        builtins
        (states: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        =
        let imported =
            body.FunctionTemplates
            |> List.map _.Function
            |> List.filter (fun function' ->
                body.ImportedFunctionTemplateIds.Contains function'.FunctionId
                && Map.tryFind function'.FunctionId states
                   |> Option.exists (fun state -> state.RelationState = Explicit))

        if imported.IsEmpty then
            None
        else
            let program = relationProgram builtins body

            let functions =
                let templates =
                    body.FunctionTemplates
                    |> List.map (fun template -> template.Function.FunctionId, template.Function)
                    |> Map.ofList

                body.FunctionApplications
                |> List.fold
                    (fun functions application ->
                        match Map.tryFind application.TemplateFunctionId templates with
                        | Some template ->
                            Map.add
                                application.FunctionId
                                (applicationMember template application application.Relations)
                                functions
                        | None -> functions)
                    (body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                     |> List.map (fun function' -> function'.FunctionId, function')
                     |> Map.ofList)

            let slots =
                slotContracts
                    (body.Interfaces
                     |> List.map (fun interface' -> interface'.InterfaceId, interface')
                     |> Map.ofList)
                    (body.FunctionApplications
                     |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                     |> Map.ofList)
                    body.Conformances

            imported
            |> List.tryPick (fun function' ->
                let readings =
                    [ slots; Map.empty ]
                    |> List.map (fun slots ->
                        inferContract ignoreRead checkWork program slots functions body.Conformances function')

                // The first arm whose published facts omit a re-derived fact of its kind.
                let uncovered inferred =
                    capsuleFactArms
                    |> List.tryFind (fun arm ->
                        not (
                            BorrowExports.statedCovers
                                program.TypeDefinitions
                                function'
                                (arm.Facts function'.Relations)
                                (arm.Facts inferred)
                        ))

                let covered =
                    function
                    | Some inferred -> (uncovered inferred).IsNone
                    | None -> true

                if readings |> List.exists covered then
                    None
                else
                    readings
                    |> List.choose id
                    |> List.tryHead
                    |> Option.bind (fun inferred ->
                        uncovered inferred
                        |> Option.map (fun arm ->
                            $"BKI253 published relation contract of capsule template {StableKey.value function'.StableKey.Declaration} omits a {arm.Kind} fact its body produces: inferred={arm.Facts inferred}; declared={arm.Facts function'.Relations}")))

    // Presentation reads the same canonical refinement predicate as admission.
    // Removing retention atoms isolates the result contract; it does not change
    // the admitted contract or replace any verifier policy.
    let private contractMismatch refine signature holdsNoView writable expected actual =
        let resultOnly descriptor =
            if RelationDescriptor.isUnspecified descriptor then
                descriptor
            else
                RelationDescriptor.relations descriptor
                |> List.filter (RelationDescriptor.isRetention >> not)
                |> RelationDescriptor.create
                |> Result.defaultWith (fun problem -> invalidOp $"invalid result-only diagnostic relation: {problem}")

        let places descriptor =
            RelationDescriptor.relations descriptor
            |> List.collect RelationDescriptor.places
            |> List.distinct

        if
            not (
                RelationDescriptor.satisfiesBy
                    refine
                    signature
                    holdsNoView
                    writable
                    (resultOnly expected)
                    (resultOnly actual)
            )
        then
            ResultRelationMismatch(places actual, places expected)
        else
            RetentionMismatch(
                RelationDescriptor.relations actual
                |> List.filter RelationDescriptor.isRetention
                |> List.collect RelationDescriptor.places
                |> List.distinct
            )


    let private callableMismatch classifier (contract: CallableContract) captureCount relations access =
        let expected = (CallableContract.completed classifier contract).Relations

        let signature =
            BoundarySignature.create false (Some contract.Invocation) contract.ParameterModes

        let holdsNoView =
            BorrowClassifier.holdsNoView classifier false contract.ParameterTypes

        let writable =
            BodylessReading.writableResultPlace classifier.BorrowShape contract.ResultType

        let mismatch =
            if not (CallableContract.admits classifier contract relations) then
                if RelationDescriptor.satisfies signature holdsNoView writable expected relations then
                    UninhabitableCallable(
                        RelationDescriptor.relations contract.Relations
                        |> List.choose (function
                            | SharedBorrow(target, _) -> Some target
                            | _ -> None)
                    )
                else
                    contractMismatch RelationDescriptor.refines signature holdsNoView writable expected relations
            else
                let access = AccessSummary.closureParametersAsEnvironment captureCount access

                AccessSummary.accesses access
                |> List.find (fun access ->
                    not (AccessSummary.refines contract.AccessSummary (AccessSummary.create [ access ])))
                |> AccessMismatch

        mismatch

    // A member whose relations meet its slot's except for allocation backing (CONFREF1)
    // names the first result path it backs by an input the slot's contract does not state.
    let private memberMismatch classifier (member': MirFunction) expected =
        let signature = MirFacts.functionSignature member'

        let holdsNoView =
            BorrowClassifier.holdsNoView classifier member'.HasReceiver (member'.Parameters |> List.map _.Type)

        let writable =
            BodylessReading.writableResultPlace classifier.BorrowShape member'.ResultType

        let covers (broader: BoundaryPlace) (narrower: BoundaryPlace) =
            broader.Root = narrower.Root
            && broader.Path.Length <= narrower.Path.Length
            && List.take broader.Path.Length narrower.Path = broader.Path

        let unstatedBacking () =
            let stated target source =
                RelationDescriptor.relations expected
                |> List.exists (function
                    | BackedBy({ Root = ResultRoot } as backed, sources) ->
                        covers backed target
                        && sources |> List.exists (fun value -> covers value source)
                    | _ -> false)

            RelationDescriptor.relations member'.Relations
            |> List.tryPick (function
                | BackedBy({ Root = ResultRoot } as target, sources) ->
                    match
                        sources
                        |> List.filter (fun source ->
                            not (BoundarySignature.isTransferSource signature source)
                            && not (stated target source))
                    with
                    | [] -> None
                    | unstated -> Some(BackingMismatch(target, unstated))
                | _ -> None)

        // A member is admitted by conformance refinement (CONFREF1), so its presentation reads
        // that mode, with allocation backing set apart, never the callable-type mode.
        let shape = RelationDescriptor.refinesExact

        match unstatedBacking () with
        | Some mismatch when
            RelationDescriptor.satisfiesBy shape signature holdsNoView writable expected member'.Relations
            ->
            mismatch
        | _ -> contractMismatch shape signature holdsNoView writable expected member'.Relations

    let private witness target captures contract mismatch =
        { Mismatch = mismatch
          TargetFunction = target
          CaptureCount = captures
          ContractFunction = contract }


    let private coercionMismatch
        builtins
        typeDefinitions
        fixedArrays
        (body: UncheckedMir)
        (functions: Map<FunctionId, MirFunction>)
        =
        let targetContract target =
            Map.tryFind target functions
            |> Option.map (fun function' -> function'.Relations, function'.AccessSummary)
            |> Option.orElseWith (fun () ->
                body.ImportedFunctions
                |> List.tryFind (fun imported -> imported.FunctionId = target)
                |> Option.map (fun imported -> imported.Relations, imported.AccessSummary))

        // The verifier's callable classifier and admission predicates, with the body's type
        // parameters marked: a result shape that holds one is unknown before substitution,
        // so FN3 class A's upper bound is not applied to it and the coercion keeps the
        // fact-count refinement here, located, instead of an instance's verifier failure.
        let classifier =
            MirParameterPassing.borrowClassifier
                builtins.StringView
                (MirFacts.typeParameters body).Contains
                typeDefinitions
                fixedArrays

        let accessesRefined (contract: CallableContract) captureCount access =
            (AccessSummary.accesses contract.AccessSummary).IsEmpty
            || AccessSummary.refines
                contract.AccessSummary
                (AccessSummary.closureParametersAsEnvironment captureCount access)

        fun target captureCount contract ->
            targetContract target
            |> Option.bind (fun (relations, access) ->
                RelationDescriptor.closureParametersAsEnvironment captureCount relations
                |> Result.toOption
                |> Option.filter (fun relations ->
                    not (CallableContract.admits classifier contract relations)
                    || not (accessesRefined contract captureCount access))
                |> Option.map (fun relations -> callableMismatch classifier contract captureCount relations access))

    let private refinementViolation rule functionId location =
        { Rule = rule
          FunctionId = functionId
          Location = location
          SourceLocal = None }

    /// P6's located refinements at SemanticGeneric (decision BA6): a conformance member
    /// whose relations or accesses do not refine its interface method's (SEM356, at the
    /// member), an interface default body whose relations do not refine its method's
    /// (SEM356, at the body), a function or closure coerced to a callable type whose
    /// relations or accesses its contract does not refine (SEM359, at the coercion), and
    /// the first access of a body outside its stated access ceiling (SEM201, at the
    /// access). The verifier keeps each refinement as an invariant (MIR027, MIR078,
    /// MIR079); this names the source cause first. A member that is the interface's default or an application of it is checked
    /// at the default body. A body whose contract was not produced (Unavailable) is left to
    /// the export check, which reports its own error (SEM351, SEM358) or MIR062.
    let internal refinementViolations
        builtins
        (states: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        : MirRuleViolation list =
        let program = relationProgram builtins body

        let owned =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)
            |> List.filter (fun function' ->
                Map.tryFind function'.FunctionId states
                |> Option.forall (fun state -> state.RelationState <> Unavailable))

        let functions =
            owned
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        // A binding target is an owned body, or an application of an owned template whose
        // contract was produced (a generic conformance binds its member's application): that
        // member is the template's body under the application's contract, which the verifier
        // checks, and a violation is located at the template. A member that is the default
        // or an application of it is the template the default leg checks.
        let bindingMember target =
            match Map.tryFind target functions with
            | Some member' -> Some(member', target)
            | None ->
                body.FunctionApplications
                |> List.tryFind (fun application -> application.FunctionId = target)
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateFunctionId functions
                    |> Option.map (fun template ->
                        applicationMember template application application.Relations, template.FunctionId))

        let methods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, method')))
            |> Map.ofList

        let members =
            body.Conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    match Map.tryFind slot methods, bindingMember target with
                    | Some(interfaceId, method'), Some(member', located) when
                        interfaceId = conformance.InterfaceId
                        && method'.DefaultImplementation <> Some located
                        ->
                        let inMemberForm expected =
                            if method'.HasReceiver && not member'.HasReceiver then
                                RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                            else
                                Some expected

                        MirContracts.effectiveMethodRelations conformance.AssociatedRelations method'
                        |> Option.bind (fun published ->
                            Option.map2
                                (fun expected completed -> expected, completed)
                                (inMemberForm published)
                                (inMemberForm (memberSlotContract program.Classifier method' member' published)))
                        |> Option.filter (fun (expected, completed) ->
                            not (refinesContract program.Classifier member' expected)
                            && not (refinesCompleted program.Classifier member' expected completed))
                        |> Option.map (fst >> memberMismatch program.Classifier member')
                        |> Option.orElseWith (fun () ->
                            if
                                not (AccessSummary.accesses method'.AccessSummary).IsEmpty
                                && not (AccessSummary.refines method'.AccessSummary member'.AccessSummary)
                            then
                                AccessSummary.accesses member'.AccessSummary
                                |> List.tryFind (fun access ->
                                    not (
                                        AccessSummary.refines
                                            method'.AccessSummary
                                            (AccessSummary.create [ access ])
                                    ))
                                |> Option.map AccessMismatch
                            else
                                None)
                        |> Option.map (fun mismatch ->
                            refinementViolation
                                (ConformanceRelationNotRefined(witness located 0 (Some slot) mismatch))
                                located
                                None)
                    | _ -> None))

        // A forwarded associated relation that P3b could not derive from the members: the
        // members forward no one relation their interface methods admit.
        let underived =
            body.Conformances
            |> List.filter forwarded
            |> List.choose (fun conformance ->
                conformance.MethodBindings
                |> List.tryPick (fun binding -> bindingMember binding.Target)
                |> Option.map (fun (_, located) ->
                    refinementViolation
                        (ConformanceRelationNotRefined(witness located 0 None UndeterminedAssociatedRelation))
                        located
                        None))

        let defaults =
            methods
            |> Map.toList
            |> List.choose (fun (_, (_, method')) ->
                method'.DefaultImplementation
                |> Option.bind (fun templateId -> Map.tryFind templateId functions)
                |> Option.filter (fun template -> not (refinesContract program.Classifier template method'.Relations))
                |> Option.map (fun template ->
                    refinementViolation
                        (ConformanceRelationNotRefined(
                            witness
                                template.FunctionId
                                0
                                (Some method'.FunctionId)
                                (memberMismatch program.Classifier template method'.Relations)
                        ))
                        template.FunctionId
                        None))

        let coercionMismatch =
            coercionMismatch builtins program.TypeDefinitions program.FixedArrays body functions

        // A coerced function or closure whose relations the callable type does not admit,
        // with the closure's own body when the coercion creates one.
        let unrefinedCoercion (value: MirValue) =
            let coerced =
                match value.Kind with
                | MirFunctionAddress target -> Some(target, 0, None)
                | MirClosedThunk(target, captures, _, _, _) -> Some(target, captures.Length, Some target)
                | _ -> None

            match coerced, Map.tryFind value.Type program.TypeDefinitions with
            | Some(target, captureCount, closure), Some { Kind = MirCallable contract } ->
                coercionMismatch target captureCount contract
                |> Option.map (fun mismatch -> closure, witness target captureCount None mismatch)
            | _ -> None

        let rec values (value: MirValue) =
            value :: (MirValue.children value |> List.collect values)

        // SEM359 at the coercion's point, or at the closure it creates.
        let coercions =
            owned
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.collect (fun block ->
                    (block.Instructions |> List.map MirInstruction.values)
                    @ [ MirTerminator.blockValues block.Terminator ]
                    |> List.indexed
                    |> List.collect (fun (index, point) ->
                        point
                        |> List.collect values
                        |> List.choose unrefinedCoercion
                        |> List.map (fun (closure, witness) ->
                            match closure with
                            | Some closure -> refinementViolation (CallableRelationNotRefined witness) closure None
                            | None ->
                                refinementViolation
                                    (CallableRelationNotRefined witness)
                                    function'.FunctionId
                                    (Some(block.Id, index))))))

        // SEM201 at the first access of a body outside its stated ceiling (a capsule's
        // published contract is checked as an imported fact, in verifyContractStatesWithWork).
        let accesses = accessProgram program body

        let ceilings =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)
            |> List.filter (fun function' ->
                (Map.tryFind function'.FunctionId states
                 |> Option.exists (fun state -> state.AccessState = Explicit))
                && not (body.ImportedFunctionTemplateIds.Contains function'.FunctionId))
            |> List.choose (fun function' ->
                witnessedAccesses accesses function'
                |> List.tryFind (fun witnessed ->
                    not (AccessSummary.refines function'.AccessSummary (AccessSummary.create [ witnessed.Access ])))
                |> Option.map (fun witnessed ->
                    refinementViolation AccessOutsideStatedSummary function'.FunctionId witnessed.Point))

        members @ underived @ defaults @ coercions @ ceilings
