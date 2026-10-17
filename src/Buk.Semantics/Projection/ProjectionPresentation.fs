// What this file is:
// ProjectionPresentation renders projected contracts for people.
// What it does:
// Synthesizes declaration text and relation descriptions from immutable facts.
// Why and how:
// Presentation does not feed canonical hashing, binding or semantic recovery.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionPresentation =
    open ProjectionIdentity
    open ProjectionCodec

    /// Canonical member keys of each projected failure-set contract.
    let failureSets (declarations: DeclarationContract list) =
        declarations
        |> List.choose (fun declaration ->
            match declaration.Shape with
            | TypeDeclaration { Kind = FailureSetContract members } -> Some(declaration.DeclarationKey, members)
            | _ -> None)
        |> Map.ofList

    let synthesizeDeclaration fixedArrays declarations (declaration: DeclarationContract) =
        let arrays =
            fixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

        let sets = failureSets declarations

        let rec renderType key =
            match Map.tryFind key sets with
            | Some members -> members |> List.map renderType |> String.concat " | "
            | None -> renderNominal key

        and renderNominal key =
            let dimensions = ResizeArray<ConstantExtentContract>()
            let visited = HashSet<StableKey>()
            let mutable current = key
            let mutable complete = false

            while not complete do
                match Map.tryFind current arrays with
                | Some array when visited.Add current ->
                    dimensions.Add array.Length
                    current <- array.ElementTypeKey
                | _ -> complete <- true

            let name = StableKey.value current

            let baseName =
                BuiltinTypeIdentity.tryParseStableKey name
                |> Option.map BuiltinTypeIdentity.name
                |> Option.defaultValue name

            let rendered = StringBuilder(baseName.Length + dimensions.Count * 8)

            for _ in dimensions do
                rendered.Append('[') |> ignore

            rendered.Append baseName |> ignore

            for length in dimensions |> Seq.rev do
                rendered.Append("; ").Append(extentShape length).Append(']') |> ignore

            rendered.ToString()

        let typeName = renderType

        let execution =
            function
            | DirectContract -> "Direct"
            | SelectableContract -> "Selectable"
            | SuspendingContract -> "Suspending"

        let generics values =
            values
            |> List.map fst
            |> function
                | [] -> ""
                | values -> "[" + String.concat ", " values + "]"

        let constraints values =
            values
            |> List.map (fun constraint' ->
                let arguments =
                    constraint'.ArgumentTypeKeys
                    |> List.map typeName
                    |> function
                        | [] -> ""
                        | values -> "[" + String.concat ", " values + "]"

                typeName constraint'.SubjectTypeKey
                + ": "
                + typeName constraint'.InterfaceKey
                + arguments)
            |> function
                | [] -> ""
                | values -> " requires " + String.concat ", " values

        let parameters values =
            values
            |> List.map (fun parameter ->
                let role =
                    match parameter.Role with
                    | Ordinary -> ""
                    | UsingCapability -> "using "
                    | StorageDestination -> "in "

                let passing =
                    match parameter.Role, parameter.Mode with
                    | StorageDestination, _ -> ""
                    | _, Look -> "look "
                    | _, Change -> "change "
                    | _, Take -> "take "

                role + passing + parameter.Name + ": " + typeName parameter.TypeKey)
            |> String.concat ", "

        let failure value =
            value
            |> Option.map (fun key -> " fails " + typeName key)
            |> Option.defaultValue ""

        let constant =
            function
            | FloatBitsConstantContract bits -> $"float bits {bits}"
            | Int32ConstantContract value -> string value
            | Int64ConstantContract value -> string value
            | UnsignedConstantContract value -> string value
            | BooleanConstantContract value -> if value then "true" else "false"
            | TextConstantContract value ->
                System.Text.Json.JsonSerializer.Serialize(ProjectionCodec.utf8.GetString(value.ToArray()))
            | UnitConstantContract -> "()"
            | ScalarRecipeConstantContract key -> "const(" + StableKey.value key + ")"

        let effects isPure noAlloc effectContract mayPanic mayTrap =
            let blocking =
                match effectContract.Blocking with
                | BlockingPolicy.NonBlocking -> "NonBlocking"
                | BlockingPolicy.Blocking -> "Blocking"
                | BlockingPolicy.BlockingUnknown -> "BlockingUnknown"

            " effects["
            + String.concat
                ", "
                [ if isPure then "Pure" else "Impure"
                  if noAlloc then "NoAlloc" else "MayAlloc"
                  "Uses("
                  + (effectContract.Domains |> List.map EffectDomain.name |> String.concat ",")
                  + ")"
                  blocking
                  if mayPanic then "MayPanic" else "NoPanic"
                  if mayTrap then "MayTrap" else "NoTrap" ]
            + "]"

        let interfaceEffects isPure noAlloc effectContract noPanic noTrap =
            effects isPure noAlloc effectContract (not noPanic) (not noTrap)

        let dispositions values =
            values
            |> List.map (fun (index, values) ->
                string index
                + "="
                + (values
                   |> List.map (function
                       | ReturnedContract -> "Returned"
                       | TransferredContract key -> "Transferred(" + typeName key + ")"
                       | DischargedContract key -> "Discharged(" + typeName key + ")"
                       | EnvironmentDischargedContract key -> "EnvironmentDischarged(" + typeName key + ")"
                       | CommittedContract key -> "Committed(" + typeName key + ")"
                       | InvokedContract key -> "Invoked(" + typeName key + ")"
                       | ReclaimedContract key -> "Reclaimed(" + typeName key + ")")
                   |> String.concat "|"))
            |> function
                | [] -> ""
                | values -> " take_failure[" + String.concat ", " values + "]"

        let relations values =
            values
            |> List.map ContentHash.value
            |> function
                | [] -> ""
                | values -> " relations[" + String.concat ", " values + "]"

        match declaration.Shape with
        | TypeDeclaration value ->
            let kind =
                match value.Kind with
                | ScalarConstantArgumentContract _ -> "const argument"
                | StructContract -> "struct"
                | ViewStructContract -> "view struct"
                | EnumContract -> "enum"
                | FlagsEnumContract -> "flags enum"
                | UnionContract -> "union"
                | FailureSetContract members -> "failure set " + (members |> List.map typeName |> String.concat " | ")
                | TupleContract _ -> "tuple"
                | OpaqueContract _ -> "opaque"
                | OpaqueInlineContract -> "opaque"
                | CFunctionPointerContract _ -> "extern function pointer"
                | CallableTypeContract _ -> "callable"

            let members =
                (if value.Kind = OpaqueInlineContract then
                     []
                 else
                     value.Fields)
                |> List.map (fun field -> field.Name + ": " + typeName field.TypeKey)
                |> fun fields ->
                    fields
                    @ (value.Cases
                       |> List.map (fun case' ->
                           case'.Name
                           + (case'.Fields
                              |> List.map (fun field -> typeName field.TypeKey)
                              |> function
                                  | [] -> ""
                                  | fields -> "(" + String.concat ", " fields + ")")))

            let ownership =
                [ if value.MoveOnlyRoot then
                      "move_only"
                  if value.MustDropRoot then
                      "must_drop"
                  if value.NoSendRoot then
                      "no_send"
                  if value.NoSuspendRoot then
                      "no_suspend" ]
                |> function
                    | [] -> ""
                    | values -> " [" + String.concat ", " values + "]"

            let members = String.concat "; " members
            let kind = if value.Sealed then "sealed " + kind else kind
            $"{kind} {declaration.Name}{generics value.GenericParameters}{ownership} {{ {members} }}{relations declaration.Relations}"
        | ConstantDeclaration(typeKey, value) -> $"const {declaration.Name}: {typeName typeKey} = {constant value}"
        | TypeAliasDeclaration value ->
            $"type {declaration.Name}{generics value.GenericParameters} = {typeName value.TargetTypeKey}"
        | FunctionDeclaration value ->
            let cleanup = if value.IsCleanup then "@cleanup " else ""
            $"{cleanup}func {declaration.Name}{generics value.GenericParameters}({parameters value.Parameters}): {typeName value.ResultType}{failure value.FailureType}{constraints value.Constraints} // {execution value.Execution}{effects value.Pure value.NoAlloc value.Effects value.MayPanic value.MayTrap}{dispositions value.TakeFailureDispositions}{relations declaration.Relations}"
        | InterfaceDeclaration value ->
            let associated =
                [ yield!
                      value.AssociatedTypes
                      |> List.map (fun (name, key, default') ->
                          "type "
                          + name
                          + ": "
                          + typeName key
                          + (default'
                             |> Option.map (fun value -> " = " + typeName value)
                             |> Option.defaultValue ""))
                  yield!
                      value.AssociatedConsts
                      |> List.map (fun (name, key, value) ->
                          "const "
                          + name
                          + ": "
                          + typeName key
                          + (value |> Option.map (constant >> (+) " = ") |> Option.defaultValue ""))
                  yield!
                      value.AssociatedRelations
                      |> List.map (fun (name, hash) -> "relation " + name + " = " + ContentHash.value hash) ]

            let members =
                value.Methods
                |> List.map (fun method' ->
                    let applications =
                        method'.RelationApplications
                        |> List.map (fun application ->
                            application.Name
                            + "("
                            + relationPlace application.Target
                            + " <- "
                            + relationPlace application.Source
                            + ")")
                        |> function
                            | [] -> ""
                            | values -> " applies[" + String.concat ", " values + "]"

                    $"func {method'.Name}{generics method'.GenericParameters}({parameters method'.Parameters}): {typeName method'.ResultType}{failure method'.FailureType} // {execution method'.Execution}{interfaceEffects method'.Pure method'.NoAlloc method'.Effects method'.NoPanic method'.NoTrap}{dispositions method'.TakeFailureDispositions}{applications}{relations method'.Relations}")
                |> fun members -> associated @ members
                |> String.concat "; "

            $"interface {declaration.Name}{generics value.GenericParameters}{constraints value.Constraints} {{ {members} }}{relations declaration.Relations}"

    let describeRelation descriptor =
        match RelationDescriptor.relations descriptor with
        | [] -> "independent"
        | relations -> relations |> List.map relationAtom |> String.concat "; "
