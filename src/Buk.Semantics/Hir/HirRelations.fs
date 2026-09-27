// What this file is:
// HirRelations: the relation-adjacent normalization of verified HIR.
// What it does:
// Expands interface constraints through their prerequisites and marks Take-invoked callable
// type templates as move-only roots.
// Why and how:
// HIR produces no body-derived contract (decision BA6): binding and HIR read only stated
// (Explicit) facts and leave every other contract Unavailable (empty). Result relations,
// retention, application contracts and forwarded associated relations are produced once, on
// MIR, by MirSummaryScheduler (compiler/borrow-solver.md, "Summary production on MIR").
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

module internal HirRelations =
    open HirFacts

    let expandInterfaceConstraintsWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            interfacesById: Map<InterfaceId, HirInterface>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>
        )
        (available: (TypeId * InterfaceId * TypeId list) list)
        =
        let substitute =
            HirTypes.substituteWithFacts (
                activeAssociatedSubstitutions,
                applications,
                applicationsByKey,
                associatedSlots,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                program,
                tupleTypesById,
                tupleTypesByShape
            )

        Specialization.expandPrerequisites
            (fun (subject, interfaceId, arguments: TypeId list) ->
                match Map.tryFind interfaceId interfacesById with
                | Some interface' when interface'.Parameters.Length = arguments.Length ->
                    let bindings =
                        List.zip (interface'.Parameters |> List.map _.TypeId) arguments
                        |> Map.ofList
                        |> Map.add interface'.SelfTypeId subject

                    interface'.Constraints
                    |> List.map (fun value ->
                        substitute bindings value.Subject,
                        value.InterfaceId,
                        value.Arguments |> List.map (substitute bindings))
                | _ -> [])
            available


    /// The program with its type definitions normalized and every Take-invoked callable
    /// type template marked as a move-only root.
    let normalizeProgram (program: HirProgram, typeDefinitions: Map<TypeId, HirTypeDefinition>) =
        { program with
            Types =
                program.Types
                |> List.map (fun definition ->
                    Map.tryFind definition.TypeId typeDefinitions |> Option.defaultValue definition)
            TypeTemplates =
                program.TypeTemplates
                |> List.map (fun template ->
                    match template.Definition.Kind with
                    | HirCallable contract when contract.Invocation = Take ->
                        { template with
                            Definition =
                                { template.Definition with
                                    MoveOnlyRoot = true } }
                    | _ -> template) }
