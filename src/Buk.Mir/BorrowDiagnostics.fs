// What this file is:
// BorrowDiagnostics owns the explanations and source locations of borrow findings.
// What it does:
// Builds borrow relation explanations, maps conflicts, suspension conflicts and rule violations to source origins, and turns a boundary problem into a located rejection.
// Why and how:
// Diagnostics read the facts and never produce them (D3 module 12), so user-facing text stays apart from the fact producers.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

module internal BorrowDiagnostics =
    open MirFacts
    open BorrowPlaces

    let borrowRelationExplanations (body: UncheckedMir) =
        let associated =
            body.Conformances
            |> List.collect _.AssociatedRelations
            |> List.choose (fun (name, value) ->
                match value with
                | ExactRelation descriptor ->
                    let normalized =
                        if descriptor = RelationDescriptor.independent then
                            ".Independent"
                        elif descriptor = RelationDescriptor.stableShared then
                            ".StableShared"
                        elif descriptor = RelationDescriptor.sharedLend then
                            ".SharedLend"
                        elif descriptor = RelationDescriptor.exclusiveLend then
                            ".ExclusiveLend"
                        else
                            ".Forwarded (normalized exact)"

                    let expansion =
                        match RelationDescriptor.relations descriptor with
                        | [] -> "Independent"
                        | relations -> relations |> List.map RelationAtom.render |> String.concat "; "

                    Some $"{name} = {normalized}; expansion = {expansion}"
                | ForwardedRelation -> None)

        let place value =
            let root =
                match value.Root with
                | ReceiverRoot -> "self"
                | EnvironmentRoot -> "environment"
                | ParameterRoot index -> $"parameter[{index}]"
                | ResultRoot -> "result"

            root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

        let presentation descriptor =
            RelationDescriptor.presentation place descriptor

        let explain sourceRequirement label descriptor =
            presentation descriptor
            |> Option.map (fun normal ->
                let facts =
                    RelationDescriptor.relations descriptor
                    |> List.map (fun relation -> "  " + RelationAtom.render relation)
                    |> String.concat "\n"

                $"{label}\ninferred presentation:\n  {normal}\nnormalized truth:\n{facts}\nsource requirement:\n  {sourceRequirement}")

        let boundaries =
            (body.Functions
             |> List.choose (fun function' ->
                 explain "none # body-bearing" $"function {FunctionId.value function'.FunctionId}" function'.Relations))
            @ (body.Interfaces
               |> List.collect _.Methods
               |> List.choose (fun method' ->
                   explain
                       "finite presentation or exact atoms # bodyless"
                       $"interface method {FunctionId.value method'.FunctionId}"
                       method'.Relations))

        (associated @ boundaries) |> List.distinct

    // An application that records no instantiation origin (an interface default body that
    // MirMaterialization.internConcreteConformanceMethods applies for a consumer's concrete
    // receiver) is located at the first source-bearing call that reaches it in an executable
    // body: a direct call of the application, or an interface call whose receiver is the
    // application's Self and whose slot a default binding fulfils with its template. A site
    // that does not reach it is never named (the diagnostic then stays unlocated).
    let private invokingSite (body: UncheckedMir) (application: MirFunctionApplication) =
        let defaultSlots =
            body.Conformances
            |> List.collect _.MethodBindings
            |> List.filter (fun binding ->
                binding.Kind = DefaultFulfillment
                // Materialization rebinds an applied default to its application.
                && (binding.Target = application.FunctionId
                    || binding.Target = application.TemplateFunctionId))
            |> List.map _.Slot
            |> Set.ofList

        let interfaceReaches receiver slot =
            defaultSlots.Contains slot && List.tryHead application.Arguments = Some receiver

        // Calls are read by their form (BorrowForms), so every call shape is named here.
        let callReaches call =
            match call with
            | ValueCall.DirectCall(target, _) -> target = application.FunctionId
            | ValueCall.InterfaceCall(receiver, _, slot, _, _) -> interfaceReaches receiver slot
            | ValueCall.CallableCall _
            | ValueCall.ScopeCall _
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> false

        let rec valueReaches (value: MirValue) =
            callReaches (BorrowForms.call value)
            || MirValue.children value |> List.exists valueReaches

        let terminatorReaches terminator =
            terminator |> Option.exists (BorrowForms.terminatorCall >> callReaches)

        let pointAt (function': MirFunction) (block: MirBlock) index =
            body.SourcePoints
            |> List.filter (fun point ->
                point.FunctionId = function'.FunctionId
                && point.BlockId = block.Id
                && point.Index <= index)
            |> List.sortByDescending _.Index
            |> List.tryHead
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)

        body.Functions
        |> List.tryPick (fun function' ->
            function'.Blocks
            |> List.tryPick (fun block ->
                let instruction =
                    block.Instructions
                    |> List.tryFindIndex (fun instruction ->
                        MirInstruction.values instruction |> List.exists valueReaches)

                match instruction with
                | Some index -> pointAt function' block index
                | None when
                    terminatorReaches block.Terminator
                    || MirTerminator.blockValues block.Terminator |> List.exists valueReaches
                    ->
                    pointAt function' block block.Instructions.Length
                | None -> None))

    let sourceOrigins (body: UncheckedMir) functionId =
        let sourceFunction, templates, instantiation =
            body.FunctionApplications
            |> List.tryFind (fun application -> application.FunctionId = functionId)
            |> Option.map (fun application ->
                application.TemplateFunctionId,
                Some(MirApplicationLocals.templates application.LocalIds),
                application.InstantiationOrigin
                |> Option.orElseWith (fun () ->
                    // Only a body without source of its own (a published capsule) needs the
                    // consumer call; a source body is located in its own text.
                    let templateHasSource =
                        body.FunctionOrigins
                        |> List.exists (fun entry ->
                            entry.FunctionId = application.TemplateFunctionId
                            && not (SyntheticOrigin.isSynthetic entry.Origin))

                    if templateHasSource then
                        None
                    else
                        invokingSite body application))
            |> Option.defaultValue (functionId, None, None)

        // A generic instance's local through its template's (fails closed when unmapped); any
        // other function's local is its own.
        let sourceLocal local =
            match templates with
            | Some templates -> MirApplicationLocals.templateOf functionId templates local
            | None -> local

        let sourcePoint includeCurrent (blockId, index) =
            body.SourcePoints
            |> List.filter (fun point ->
                point.FunctionId = sourceFunction
                && point.BlockId = blockId
                && (if includeCurrent then
                        point.Index <= index
                    else
                        point.Index < index))
            |> List.sortByDescending _.Index
            |> List.tryHead
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)

        let localOrigin local =
            body.LocalOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction && entry.LocalId = sourceLocal local)
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)

        // A statement temporary: a local the source never names (no parameter, declaration
        // or pattern binding) that holds a value produced in place (a call result or an
        // aggregate), stored by MirLowering.materializeOwnedTemporary. With `lentAt`, the
        // loan is issued on it in its own statement: after its store, in the same block (a
        // loan that only followed a value moved into such a local is not one).
        let statementTemporary (lentAt: (BlockId * int) option) local =
            let source = sourceLocal local
            let key = sourceFunction, source

            let storesProducedValue (function': MirFunction) =
                function'.FunctionId = sourceFunction
                && function'.Blocks
                   |> List.exists (fun block ->
                       block.Instructions
                       |> List.indexed
                       |> List.exists (fun (index, instruction) ->
                           MirInstruction.wholeDefinition instruction
                           |> Option.exists (fun (stored, value) ->
                               stored = source
                               && MirValue.isProducedInPlace value
                               && (match lentAt with
                                   | Some(lentBlock, lentIndex) -> block.Id = lentBlock && index < lentIndex
                                   | None -> true))))

            not (
                List.contains key body.SourceLocals
                || List.contains key body.SourcePatternLocals
            )
            && (body.Functions |> List.exists storesProducedValue
                || body.FunctionTemplates |> List.exists (_.Function >> storesProducedValue))

        sourceFunction, localOrigin, sourcePoint, statementTemporary, instantiation

    // A place's projections below its root as the source spells them (`.A.B`, `[0]`), as
    // contract diagnostics print boundary paths. A field id with no single declared name, a
    // dynamic index, an unbounded range (the whole-element sentinel a dynamic index or a case
    // payload view lowers to) or a union case's payload (whose synthetic field no source can
    // spell) ends the printed path: a shorter path is honest, a guessed one is not.
    let private placePath (body: UncheckedMir) (place: Place) =
        let names =
            lazy
                (body.Types
                 |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
                 |> List.groupBy _.FieldId
                 |> List.choose (fun (field, definitions) ->
                     match definitions |> List.map _.Name |> List.distinct with
                     | [ name ] -> Some(field, name)
                     | _ -> None)
                 |> Map.ofList)

        let rec render projections =
            match projections with
            | [] -> []
            | projection :: rest ->
                let step =
                    match projection with
                    | FieldProjection field -> Map.tryFind field names.Value |> Option.map (fun name -> "." + name)
                    | IndexProjection index -> Some $"[{index}]"
                    | RangeProjection(start, finish) when finish <> System.UInt64.MaxValue ->
                        Some $"[{start}..{finish}]"
                    | RangeProjection _
                    | CaseFieldProjection _
                    | AffineIndexProjection _
                    | AffineRangeProjection _ -> None

                match step with
                | Some text -> text :: render rest
                | None -> []

        render place.Projections |> String.concat ""

    // IO-1: the deepest call at `location` whose operands hold every load of `local` there
    // (MirOperandOrigins.resolve), read in the source function (a generic instance's template,
    // through its local map); None keeps the statement's point.
    let private operandOrigin (body: UncheckedMir) functionId sourceFunction location local =
        let sourceLocal =
            body.FunctionApplications
            |> List.tryFind (fun application -> application.FunctionId = functionId)
            |> Option.map (fun application ->
                MirApplicationLocals.templateOf functionId (MirApplicationLocals.templates application.LocalIds) local)
            |> Option.defaultValue local

        Seq.append body.Functions (body.FunctionTemplates |> Seq.map _.Function)
        |> Seq.tryFind (fun function' -> function'.FunctionId = sourceFunction)
        |> Option.bind (fun function' -> MirOperandOrigins.resolve body.OperandOrigins function' location sourceLocal)
        |> Option.filter (SyntheticOrigin.isSynthetic >> not)

    let borrowConflictOrigins (body: UncheckedMir) (conflict: BorrowConflict) =
        let sourceFunction, localOrigin, sourcePoint, statementTemporary, instantiation =
            sourceOrigins body conflict.FunctionId

        // The source range of the instruction that stores the temporary (its producing
        // expression, MirLowering.materializeTemporary) and the stored type, read only for a
        // statement temporary.
        let temporaryStore local =
            let source =
                body.FunctionApplications
                |> List.tryFind (fun application -> application.FunctionId = conflict.FunctionId)
                |> Option.map (fun application ->
                    MirApplicationLocals.templateOf
                        conflict.FunctionId
                        (MirApplicationLocals.templates application.LocalIds)
                        local)
                |> Option.defaultValue local

            Seq.append body.Functions (body.FunctionTemplates |> Seq.map _.Function)
            |> Seq.filter (fun function' -> function'.FunctionId = sourceFunction)
            |> Seq.collect (fun function' -> function'.Blocks)
            |> Seq.tryPick (fun block ->
                block.Instructions
                |> List.indexed
                |> List.tryPick (fun (index, instruction) ->
                    match MirInstruction.wholeDefinition instruction with
                    | Some(stored, value) when stored = source && MirValue.isProducedInPlace value ->
                        body.SourcePoints
                        |> List.tryFind (fun point ->
                            point.FunctionId = sourceFunction
                            && point.BlockId = block.Id
                            && point.Index = index)
                        |> Option.map _.Origin
                        |> Option.filter (SyntheticOrigin.isSynthetic >> not)
                        |> Option.map (fun origin -> origin, value.Type)
                    | _ -> None))

        // Builtin storage, views and scalars run no user code when dropped; a nominal, opaque,
        // erased, callable or raw type might (its cleanup or a member's).
        let storageOnly typeId =
            let definitions =
                body.Types
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let visited = System.Collections.Generic.HashSet<TypeId>()

            let rec check typeId =
                if not (visited.Add typeId) then
                    true
                else
                    match Map.tryFind typeId definitions with
                    | None -> true
                    | Some definition ->
                        match definition.Kind with
                        | MirBox element
                        | MirView element
                        | MirMutView element
                        | MirSpan element
                        | MirMutableSpan element
                        | MirList element
                        | MirOwnedArray element
                        | MirShared element
                        | MirWeak element -> check element
                        | MirSmallList(element, _, _) -> check element
                        | MirTuple elements -> List.forall check elements
                        | MirStruct
                        | MirViewStruct
                        | MirEnum
                        | MirFlagsEnum
                        | MirUnion
                        | MirFailureSet _
                        | MirOpaque _
                        | MirErasedInterface _
                        | MirSmallListIterator _
                        | MirAtomic _
                        | MirRawPointer _
                        | MirCFunctionPointer _
                        | MirCallable _ -> false

            check typeId

        let sourceIsStatementTemporary =
            conflict.SourceParameterIndex.IsNone
            && statementTemporary (Some conflict.IssuedLocation) conflict.Source.Root

        // The borrowed place's own declaration, by its local (a generic instance's through its
        // template). A parameter's position is not a key: a closure body receives its captures
        // as leading parameters that have no declaration of their own, so the n-th declared
        // origin would name another parameter (BP-R98, a reserved capture named 'scope').
        // A capture parameter is recorded at its closure's own range, which names no place.
        let functionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)

        let sourceOrigin =
            localOrigin conflict.Source.Root
            |> Option.filter (fun origin -> Some origin <> functionOrigin)

        let temporary =
            if sourceIsStatementTemporary then
                temporaryStore conflict.Source.Root
            else
                None

        { FunctionOrigin = functionOrigin
          InstantiationOrigin = instantiation
          SourceOrigin = sourceOrigin
          SourceIsStatementTemporary = sourceIsStatementTemporary
          SourceIsScratchAllocator =
            Seq.append body.Functions (body.FunctionTemplates |> Seq.map _.Function)
            |> Seq.tryFind (fun function' -> function'.FunctionId = conflict.FunctionId)
            |> Option.exists (fun function' ->
                (MirFacts.functionStructures () function').ScratchLocals.Contains conflict.Source.Root)
          BackingOrigins = conflict.Backings |> List.map (fun (backing, _) -> localOrigin backing.Root)
          ItemOrigin =
            localOrigin conflict.Item.Root
            |> Option.filter (fun origin -> Some origin <> functionOrigin)
            |> Option.orElseWith (fun () -> sourcePoint false conflict.IssuedLocation)
          // A loan is issued at the point after the instruction that issues it, so that
          // instruction is the one before the location.
          IssuedOrigin =
            (match conflict.IssuedLocation with
             | blockId, index when index > 0 ->
                 operandOrigin body conflict.FunctionId sourceFunction (blockId, index - 1) conflict.Source.Root
             | _ -> None)
            |> Option.orElseWith (fun () -> sourcePoint false conflict.IssuedLocation)
          WitnessUseOrigin =
            conflict.WitnessUseLocation
            |> Option.bind (fun location ->
                operandOrigin body conflict.FunctionId sourceFunction location conflict.Item.Root
                |> Option.orElseWith (fun () -> sourcePoint true location))
          ConflictOrigin =
            operandOrigin body conflict.FunctionId sourceFunction conflict.ConflictLocation conflict.Source.Root
            |> Option.orElseWith (fun () -> sourcePoint true conflict.ConflictLocation)
            |> Option.orElse instantiation
          TemporaryOrigin = temporary |> Option.map fst
          TemporaryCleanupIsStorageOnly = temporary |> Option.exists (snd >> storageOnly)
          ActivatedOrigin = conflict.ActivatedLocation |> Option.bind (sourcePoint true)
          SourcePath = placePath body conflict.Source
          ItemPath = placePath body conflict.Item }

    let sourcedBorrowConflict (body: UncheckedMir) (conflict: BorrowConflict) : SourcedBorrowConflict =
        { Borrow = conflict
          BorrowOrigins = borrowConflictOrigins body conflict }

    // The nearest position after `location` (breadth first over the function's control flow,
    // successors in block order) whose instruction or terminator reads `local`, the use that
    // keeps a value live across a suspension. Diagnostics only: no verdict reads it.
    let private nearestLaterRead (body: UncheckedMir) functionId (location: BlockId * int) local =
        Seq.append body.Functions (body.FunctionTemplates |> Seq.map _.Function)
        |> Seq.tryFind (fun function' -> function'.FunctionId = functionId)
        |> Option.bind (fun function' ->
            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let reads = MirValue.readsLocal local

            let readsAt (blockId, index) =
                Map.tryFind blockId blocks
                |> Option.exists (fun block ->
                    match List.tryItem index block.Instructions with
                    | Some instruction -> MirInstruction.values instruction |> List.exists reads
                    | None -> MirTerminator.blockValues block.Terminator |> List.exists reads)

            let next (blockId, index) =
                Map.tryFind blockId blocks
                |> Option.map (fun block ->
                    if index < block.Instructions.Length then
                        [ blockId, index + 1 ]
                    else
                        MirTerminator.blockSuccessors block.Terminator
                        |> List.sortBy BlockId.value
                        |> List.map (fun successor -> successor, 0))
                |> Option.defaultValue []

            let visited = System.Collections.Generic.HashSet<BlockId * int>()
            let pending = System.Collections.Generic.Queue<BlockId * int>(next location)
            let mutable found = None

            while found.IsNone && pending.Count > 0 do
                let position = pending.Dequeue()

                if visited.Add position then
                    if readsAt position then
                        found <- Some position
                    else
                        next position |> List.iter pending.Enqueue

            found)

    let sourcedSuspensionConflict (body: UncheckedMir) (conflict: SuspensionConflict) : SourcedSuspensionConflict =
        let sourceFunction, localOrigin, sourcePoint, _, instantiation =
            sourceOrigins body conflict.FunctionId

        { Suspension = conflict
          ValueOrigin = localOrigin conflict.Place.Root
          SuspensionOrigin = sourcePoint true conflict.Location |> Option.orElse instantiation
          LaterUseOrigin =
            // A generic instance is read through its template (the SemanticGeneric body holds
            // the template's blocks, which the instance's locations index).
            let local =
                body.FunctionApplications
                |> List.tryFind (fun application -> application.FunctionId = conflict.FunctionId)
                |> Option.map (fun application ->
                    MirApplicationLocals.templateOf
                        conflict.FunctionId
                        (MirApplicationLocals.templates application.LocalIds)
                        conflict.Place.Root)
                |> Option.defaultValue conflict.Place.Root

            nearestLaterRead body sourceFunction conflict.Location local
            |> Option.bind (sourcePoint true)
          EnclosingFunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not) }

    let sourcedRuleViolation (body: UncheckedMir) (violation: MirRuleViolation) : SourcedRuleViolation =
        let sourceFunction, localOrigin, sourcePoint, statementTemporary, instantiation =
            sourceOrigins body violation.FunctionId

        let contract =
            match violation.Rule with
            | ConformanceRelationNotRefined witness
            | CallableRelationNotRefined witness -> Some witness
            | _ -> None

        let contractInputs =
            contract
            |> Option.map (fun witness ->
                let target, _, _, _, _ = sourceOrigins body witness.TargetFunction

                body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                |> List.tryFind (fun function' -> function'.FunctionId = target)
                |> Option.map (fun function' ->
                    function'.Parameters
                    |> List.mapi (fun index parameter ->
                        let root =
                            if index < witness.CaptureCount then
                                EnvironmentRoot
                            elif function'.HasReceiver && index = 0 then
                                ReceiverRoot
                            else
                                ParameterRoot(
                                    index - witness.CaptureCount - (if function'.HasReceiver then 1 else 0)
                                )

                        root,
                        (body.LocalOrigins
                         |> List.tryFind (fun origin ->
                             origin.FunctionId = target && origin.LocalId = parameter.LocalId)
                         |> Option.map _.Origin
                         |> Option.filter (SyntheticOrigin.isSynthetic >> not))))
                |> Option.defaultValue [])
            |> Option.defaultValue []

        { Violation = violation
          PointOrigin =
            violation.Location
            |> Option.bind (sourcePoint true)
            |> Option.orElse instantiation
          SourceOrigin = violation.SourceLocal |> Option.bind localOrigin
          SourceIsStatementTemporary = violation.SourceLocal |> Option.exists (statementTemporary None)
          TargetOrigin =
            match violation.Rule with
            | AllocationBackingEscape(IntoChangeInput(target, _))
            | AllocationBackingEscape(ThroughWriteToken(target, _, _, _, _))
            | AllocationBackingEscape(RetainedPastScratchRegion(target, _))
            | BorrowedResultEscape { Destination = EscapesIntoPlace target } -> localOrigin target
            | _ -> None
          RetentionOrigin =
            match violation.Rule with
            | AllocationBackingEscape(RetainedPastScratchRegion(_, at)) -> sourcePoint true at
            | _ -> None
          ValueOrigin =
            match violation.Rule with
            | BorrowedResultEscape { Value = Some value } -> localOrigin value
            | _ -> None
          EnclosingFunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)
          InstantiationOrigin = instantiation
          TemplateName =
            body.ImportedFunctions
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Name
            // A dependency's generic template is named by its declaration key
            // (StableKey.declarationName: `Std.Kernel.CollectStep`, a method's
            // `<module>.<Type>.<member>`), a type application's member by its owner type.
            |> Option.orElse (
                body.FunctionTemplates
                |> List.tryFind (fun template -> template.Function.FunctionId = sourceFunction)
                |> Option.bind (fun template ->
                    let key = template.Function.StableKey.Declaration

                    StableKey.declarationName key
                    // A member of a type application (`buk.structural/type-application/…`)
                    // is named by its owner type, when known, and its member step.
                    |> Option.orElse (
                        StableKey.memberName key
                        |> Option.map (fun memberName ->
                            template.Function.OwnerTypeId
                            |> Option.bind (fun owner -> body.Types |> List.tryFind (fun t -> t.TypeId = owner))
                            |> Option.map (fun (owner: MirTypeDefinition) -> owner.Name + "." + memberName)
                            |> Option.defaultValue memberName)
                    ))
            )
          ContractOrigin =
            contract
            |> Option.bind _.ContractFunction
            |> Option.bind (fun functionId ->
                body.Interfaces
                |> List.collect _.Methods
                |> List.tryFind (fun method' -> method'.FunctionId = functionId))
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)
          SuppliedContractOrigin =
            contract
            |> Option.bind (fun witness ->
                let target, _, _, _, _ = sourceOrigins body witness.TargetFunction
                body.FunctionOrigins |> List.tryFind (fun origin -> origin.FunctionId = target))
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)
          ContractInputs = contractInputs }

    // Producers classify by the rule they check (compiler/diagnostics.md): a problem that
    // comes with a borrow or suspension witness or a user-caused rule is the source
    // program's; any other problem is a compiler invariant.
    let rejection problem (witnesses: BoundaryWitnesses) =
        if
            witnesses.Borrows.IsEmpty
            && witnesses.Suspensions.IsEmpty
            && witnesses.Rules.IsEmpty
        then
            InvariantViolation problem
        else
            SourceViolation
                { VerifierProblem = problem
                  Borrows = witnesses.Borrows
                  Suspensions = List.distinct witnesses.Suspensions
                  Rules = List.distinct witnesses.Rules }

    /// Locates a source violation's witnesses against the SemanticGeneric body, whose
    /// application table maps every materialized function and local back to its source.
    let locate (generic: UncheckedMir) (violation: MirSourceViolation) : LocatedSourceViolation =
        { LocatedBorrows = violation.Borrows |> List.map (sourcedBorrowConflict generic)
          LocatedSuspensions = violation.Suspensions |> List.map (sourcedSuspensionConflict generic)
          LocatedRules = violation.Rules |> List.map (sourcedRuleViolation generic) }
