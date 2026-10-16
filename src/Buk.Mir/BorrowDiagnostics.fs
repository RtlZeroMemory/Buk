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

    let sourceOrigins (body: UncheckedMir) functionId =
        let sourceFunction, templates, instantiation =
            body.FunctionApplications
            |> List.tryFind (fun application -> application.FunctionId = functionId)
            |> Option.map (fun application ->
                application.TemplateFunctionId,
                Some(MirApplicationLocals.templates application.LocalIds),
                application.InstantiationOrigin)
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

    let borrowConflictOrigins (body: UncheckedMir) (conflict: BorrowConflict) =
        let sourceFunction, localOrigin, sourcePoint, statementTemporary, instantiation =
            sourceOrigins body conflict.FunctionId

        let sourceOrigin =
            conflict.SourceParameterIndex
            |> Option.bind (fun index ->
                body.LocalOrigins
                |> List.filter (fun entry -> entry.FunctionId = sourceFunction)
                |> List.tryItem index
                |> Option.map _.Origin)
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)
            |> Option.orElseWith (fun () -> localOrigin conflict.Source.Root)

        { FunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
            |> Option.filter (SyntheticOrigin.isSynthetic >> not)
          InstantiationOrigin = instantiation
          SourceOrigin = sourceOrigin
          SourceIsStatementTemporary =
            conflict.SourceParameterIndex.IsNone
            && statementTemporary (Some conflict.IssuedLocation) conflict.Source.Root
          SourceIsScratchAllocator =
            Seq.append body.Functions (body.FunctionTemplates |> Seq.map _.Function)
            |> Seq.tryFind (fun function' -> function'.FunctionId = conflict.FunctionId)
            |> Option.exists (fun function' ->
                (MirFacts.functionStructures () function').ScratchLocals.Contains conflict.Source.Root)
          BackingOrigins = conflict.Backings |> List.map (fun (backing, _) -> localOrigin backing.Root)
          ItemOrigin =
            localOrigin conflict.Item.Root
            |> Option.orElseWith (fun () -> sourcePoint false conflict.IssuedLocation)
          IssuedOrigin = sourcePoint false conflict.IssuedLocation
          WitnessUseOrigin = conflict.WitnessUseLocation |> Option.bind (sourcePoint true)
          ConflictOrigin = sourcePoint true conflict.ConflictLocation |> Option.orElse instantiation }

    let sourcedBorrowConflict (body: UncheckedMir) (conflict: BorrowConflict) : SourcedBorrowConflict =
        { Borrow = conflict
          BorrowOrigins = borrowConflictOrigins body conflict }

    let sourcedSuspensionConflict (body: UncheckedMir) (conflict: SuspensionConflict) : SourcedSuspensionConflict =
        let sourceFunction, localOrigin, sourcePoint, _, instantiation =
            sourceOrigins body conflict.FunctionId

        { Suspension = conflict
          ValueOrigin = localOrigin conflict.Place.Root
          SuspensionOrigin = sourcePoint true conflict.Location |> Option.orElse instantiation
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
