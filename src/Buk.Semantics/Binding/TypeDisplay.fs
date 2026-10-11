// What this file is:
// TypeDisplay owns the source-like spelling of semantic TypeIds in binder diagnostics.
// What it does:
// Renders builtin, nominal, generic-parameter, applied, tuple, fixed-array, callable and
// constant-argument types as Buk type syntax such as `Option[i32]`, `[u8; 4]` or `func(i32): bool`, and
// formats the shared `expected '...', found '...'` clause of type-mismatch diagnostics.
// Why and how:
// Rendering only reads facts the binder has already interned. It never demands a
// declaration or allocates an identity, so diagnosing a body cannot change completion
// order. The caller supplies the source-application and nominal-name views it owns.
// Each render carries a visiting set, and an identity without recorded facts falls back
// to `<unnamed type>` instead of guessing a name or showing its internal identity.
namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module internal TypeDisplay =
    type Facts =
        { Builtins: BuiltinTypes
          Catalog: SemanticTypeCatalog.Catalog
          SourceApplication: TypeId -> (TypeApplicationTemplate * TypeId list) option
          NominalName: TypeId -> string option }

    let private modePrefix =
        function
        | Look -> ""
        | Change -> "change "
        | Take -> "take "

    let render (facts: Facts) (typeId: TypeId) =
        // Type structure is acyclic, but a malformed or recursive projection must not
        // loop a diagnostic: a revisited identity prints its fallback form. The fallback
        // never shows the internal type identity.
        let rec spell (visiting: Set<TypeId>) typeId =
            let fallback () = "<unnamed type>"

            if visiting.Contains typeId then
                fallback ()
            else
                let visiting = visiting.Add typeId

                let spellList types =
                    types |> List.map (spell visiting) |> String.concat ", "

                let applied template arguments =
                    $"{spell visiting template}[{spellList arguments}]"

                let callable (contract: CallableContract) =
                    let unsafePrefix = if contract.UnsafeCallerObligation then "unsafe " else ""

                    let scope =
                        if contract.Scoped then "scoped "
                        elif contract.Escaping then "escaping "
                        else ""

                    let invocation =
                        match contract.Invocation with
                        | Look -> ""
                        | Change -> " change"
                        | Take -> " take"

                    let parameters =
                        List.zip contract.ParameterModes contract.ParameterTypes
                        |> List.map (fun (mode, parameter) -> modePrefix mode + spell visiting parameter)
                        |> String.concat ", "

                    let result =
                        if contract.ResultType = facts.Builtins.Unit then
                            ""
                        else
                            $": {spell visiting contract.ResultType}"

                    let failure =
                        contract.FailureType
                        |> Option.map (fun failure -> $" fails {spell visiting failure}")
                        |> Option.defaultValue ""

                    let place (value: BoundaryPlace) =
                        let root =
                            match value.Root with
                            | ReceiverRoot
                            | EnvironmentRoot -> "self"
                            | ResultRoot -> "result"
                            | ParameterRoot index -> $"parameter{index}"

                        root + (value.Path |> List.map (fun field -> "." + field) |> String.concat "")

                    let relations =
                        if (RelationDescriptor.relations contract.Relations).IsEmpty then
                            ""
                        else
                            let description =
                                RelationDescriptor.presentation place contract.Relations
                                |> Option.defaultWith (fun () ->
                                    // No finite presentation: the explicit relation atoms, as
                                    // explain renders them (NR1, never reflective union text).
                                    RelationDescriptor.relations contract.Relations
                                    |> List.map StableIdentity.relationAtom
                                    |> String.concat "; ")

                            $" [relation {description}]"

                    let restrictions =
                        [ if contract.NoAlloc then
                              "noalloc"
                          if contract.NonBlocking then
                              "nonblocking"
                          if contract.NoPanic then
                              "nopanic"
                          if contract.NoTrap then
                              "notrap"
                          if contract.Effects <> EffectDomain.universe then
                              let domains = contract.Effects |> Seq.map EffectDomain.name |> String.concat ", "
                              $"effects({domains})" ]
                        |> String.concat " "

                    let restrictions = if restrictions = "" then "" else " [" + restrictions + "]"

                    // The obligation permission is a prefix in its canonical place, after
                    // the scope (grammar: callable_signature).
                    let permission = if contract.MustDrop then "must_drop " else ""

                    $"{unsafePrefix}{scope}{permission}func{invocation}({parameters}){result}{failure}{relations}{restrictions}"

                let extent =
                    function
                    | KnownExtent length -> string length
                    | DependentExtent value -> spell visiting value

                // A constant argument spells its value, or its recipe over constant parameters
                // (`N + 1`); an operator without a source spelling falls back.
                let rec constant visiting (term: ScalarConstantTerm) =
                    let binary operator' =
                        match operator' with
                        | BoundAdd -> Some "+"
                        | BoundSubtract -> Some "-"
                        | BoundMultiply -> Some "*"
                        | BoundDivide -> Some "/"
                        | BoundRemainder -> Some "%"
                        | BoundBitAnd -> Some "&"
                        | BoundBitOr -> Some "|"
                        | BoundBitXor -> Some "^"
                        | BoundShiftLeft -> Some "<<"
                        | BoundShiftRight -> Some ">>"
                        | _ -> None

                    // A compound operand keeps its grouping: `(N + 1) * 2`, `-(N + 1)`.
                    let operand (value: ScalarConstantTerm) =
                        constant visiting value
                        |> Option.map (fun text ->
                            match value.Expression with
                            | ScalarBinary _ -> $"({text})"
                            | _ -> text)

                    match term.Expression with
                    | ScalarValue(ScalarFloatBits bits) -> Some($"float bits {bits}")
                    | ScalarValue(ScalarInt32 value) -> Some(string value)
                    | ScalarValue(ScalarInt64 value) -> Some(string value)
                    | ScalarValue(ScalarUnsigned value) -> Some(string value)
                    | ScalarValue(ScalarBoolean value) -> Some(if value then "true" else "false")
                    | ScalarParameter parameter -> Some(spell visiting parameter)
                    | ScalarUnary(BoundNegate, value) -> operand value |> Option.map (fun value -> "-" + value)
                    | ScalarBinary(left, operator', right) ->
                        match operand left, binary operator', operand right with
                        | Some left, Some operator', Some right -> Some $"{left} {operator'} {right}"
                        | _ -> None
                    | ScalarUnary _
                    | ScalarAssociatedConstant _ -> None

                BuiltinTypes.tryIdentity facts.Builtins typeId
                |> Option.map BuiltinTypeIdentity.name
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryParameter facts.Catalog typeId
                    |> Option.map _.Name
                    |> Option.filter (System.String.IsNullOrEmpty >> not))
                |> Option.orElseWith (fun () ->
                    facts.SourceApplication typeId
                    |> Option.map (fun (template, arguments) ->
                        applied (SemanticTypeCatalog.templateId facts.Builtins template) arguments))
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryApplicationById facts.Catalog typeId
                    |> Option.map (fun application -> applied application.TemplateTypeId application.Arguments))
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryFailureSet facts.Catalog typeId
                    |> Option.map (fun members -> members |> List.map (spell visiting) |> String.concat " | "))
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryTuple facts.Catalog typeId
                    |> Option.map (fun elements -> $"({spellList elements})"))
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryFixedArray facts.Catalog typeId
                    |> Option.map (fun array -> $"[{spell visiting array.ElementTypeId}; {extent array.Length}]"))
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryCallable facts.Catalog typeId |> Option.map callable)
                |> Option.orElseWith (fun () ->
                    SemanticTypeCatalog.tryConstantArgument facts.Catalog typeId
                    |> Option.bind (fun argument -> constant visiting argument.Term))
                |> Option.orElseWith (fun () -> facts.NominalName typeId)
                |> Option.defaultWith fallback

        spell Set.empty typeId

    // The single wording for a value whose type differs from the one its context requires.
    let mismatch (describe: TypeId -> string) (expected: TypeId) (actual: TypeId) =
        $"expected '{describe expected}', found '{describe actual}'"

    // The same wording when two distinct identities share a spelling (a user `Result`
    // and the canonical one): each side then names where its identity is declared.
    let mismatchWithOrigins
        (describe: TypeId -> string)
        (origin: TypeId -> string option)
        (expected: TypeId)
        (actual: TypeId)
        =
        let expectedText, actualText = describe expected, describe actual
        let head (text: string) = text.Split('[').[0]

        match origin expected, origin actual with
        | Some expectedOrigin, Some actualOrigin when
            expected <> actual
            && head expectedText = head actualText
            && expectedOrigin <> actualOrigin
            ->
            $"expected '{expectedText}' ({expectedOrigin}), found '{actualText}' ({actualOrigin})"
        | _ -> mismatch describe expected actual
