// What this file is:
// TypeSyntaxBinding owns source type-token classification and local alias admission.
// What it does:
// Prepares token/name demands, assigns alias and declared arguments, classifies
// alias reconstruction, completes callable/foreign and associated type facts,
// presents normalization failures, combines ordered results and caches resolved aliases.
// Why and how:
// The declaration driver performs recursive type and constant demands. This owner
// retains no resolver; aliases are identified by their declaration (two modules may declare the
// same alias name), cycles use the ordered active chain of those declarations and only
// successful aliases are cached. Source depth accounting stays at the demand.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal TypeSyntaxBinding =
    open BindingModel

    type State =
        private
            { Resolved: Dictionary<TextRange, SemanticTypeAlias>
              Active: ResizeArray<TextRange * string> }

    let create () =
        { Resolved = Dictionary<TextRange, SemanticTypeAlias>()
          Active = ResizeArray<TextRange * string>() }

    // EL1 reconciliation (CALLABLE-IDENTITY-EL1-001): resolved aliases follow
    // completeIdentities' representative maps.
    let rewriteIdentities state maps =
        for key in Seq.toList state.Resolved.Keys do
            state.Resolved[key] <- SemanticIdentity.alias maps state.Resolved[key]

    let aliasTargets state =
        state.Resolved.Values |> Seq.map _.TargetTypeId

    // An alias is identified by its declaration (two modules may declare the same name).
    let beginAlias state tree (alias: TypeAliasHeader) =
        let identity = alias.Syntax.Range

        match state.Resolved.TryGetValue identity with
        | true, value -> Some(Ok value)
        | _ when state.Active |> Seq.exists (fst >> (=) identity) ->
            let chain =
                (state.Active |> Seq.map snd |> Seq.toList) @ [ alias.Name ]
                |> String.concat " -> "

            Some(Error(diagnostic "SEM292" tree alias.Syntax.Range $"recursive type alias normalization: {chain}"))
        | _ ->
            state.Active.Add(identity, alias.Name)
            None

    let finishAlias state (alias: TypeAliasHeader) result =
        let resolved =
            result
            |> Result.map (fun target ->
                { Name = alias.Name
                  Exported = Visibility.exported alias.Syntax.Visibility
                  Imported = false
                  Parameters = alias.Parameters
                  TargetTypeId = target
                  Origin = alias.Syntax.Range })

        state.Active.RemoveAt(state.Active.Count - 1)

        resolved
        |> Result.map (fun value ->
            state.Resolved[value.Origin] <- value
            value)

    let labeledGenericArgument (tokens: Token list) =
        match tokens with
        | label :: separator :: value when
            label.Kind = Identifier
            && (separator.Kind = Colon || separator.Kind = Equal)
            && not value.IsEmpty
            ->
            Some(label, value)
        | _ -> None

    let splitArguments (tokens: Token list) =
        let result = ResizeArray<Token list>()
        let current = ResizeArray<Token>()
        let mutable depth = 0

        for token in tokens do
            match token.Kind with
            | LeftBracket ->
                depth <- depth + 1
                current.Add token
            | RightBracket ->
                depth <- depth - 1
                current.Add token
            | Comma when depth = 0 ->
                result.Add(current |> Seq.toList)
                current.Clear()
            | _ -> current.Add token

        result.Add(current |> Seq.toList)
        result |> Seq.toList


    let collectResults values =
        match
            values
            |> List.tryPick (function
                | Error problem -> Some problem
                | Ok _ -> None)
        with
        | Some problem -> Error problem
        | None -> Ok(values |> List.choose Result.toOption)

    let assignAliasArguments
        tree
        (name: Token)
        (parameters: SemanticGenericParameter list)
        (arguments: Token list list)
        =
        let assigned = Array.create parameters.Length None
        let mutable nextPosition = 0
        let mutable labeled = false
        let mutable problem = None

        for argument in arguments do
            match labeledGenericArgument argument with
            | Some(label, value) ->
                labeled <- true

                match parameters |> List.tryFindIndex (_.Name >> (=) label.Text) with
                | None ->
                    problem <-
                        Some(
                            diagnostic
                                "SEM287"
                                tree
                                label.Range
                                $"unknown generic parameter '{label.Text}' on type alias '{name.Text}'"
                        )
                | Some index when assigned[index].IsSome ->
                    problem <-
                        Some(
                            diagnostic
                                "SEM288"
                                tree
                                label.Range
                                $"generic parameter '{label.Text}' is supplied more than once"
                        )
                | Some index -> assigned[index] <- Some value
            | _ when labeled ->
                problem <-
                    Some(
                        diagnostic
                            "SEM289"
                            tree
                            name.Range
                            "positional generic arguments must precede labeled arguments"
                    )
            | _ when nextPosition < assigned.Length ->
                assigned[nextPosition] <- Some argument
                nextPosition <- nextPosition + 1
            | _ ->
                problem <-
                    Some(
                        diagnostic
                            "SEM076"
                            tree
                            name.Range
                            $"type alias '{name.Text}' expects {parameters.Length} arguments"
                    )

        if problem.IsNone && assigned |> Array.exists Option.isNone then
            problem <-
                Some(
                    diagnostic
                        "SEM290"
                        tree
                        name.Range
                        $"type alias '{name.Text}' is missing required generic arguments"
                )

        match problem with
        | Some problem -> Error problem
        | None -> Ok(assigned |> Array.toList |> List.choose id)

    type TokenDemand =
        | NamedTokens of Token * Token list list
        | FixedArrayTokens of Token list * Token list
        | CallableTokens of Token list
        | FailureSetTokens of Token list

    // Bracket classification preserves the first outer semicolon. The driver
    // parses/evaluates the extent before resolving the element type.
    let classifyTokens tree (tokens: Token list) =
        let mutable depth = 0

        let hasSet =
            tokens
            |> List.exists (fun token ->
                match token.Kind with
                | LeftBracket
                | LeftParen ->
                    depth <- depth + 1
                    false
                | RightBracket
                | RightParen ->
                    depth <- depth - 1
                    false
                | Pipe -> depth = 0
                | _ -> false)

        match tokens with
        | _ when hasSet -> Ok(FailureSetTokens tokens)
        | _ when tokens |> List.exists (fun token -> token.Kind = FuncKeyword) -> Ok(CallableTokens tokens)
        | { Kind = LeftBracket } :: rest when not rest.IsEmpty && (List.last rest).Kind = RightBracket ->
            let inner = rest |> List.take (rest.Length - 1)
            let mutable depth = 0
            let mutable separator = None

            inner
            |> List.iteri (fun index token ->
                match token.Kind with
                | LeftBracket -> depth <- depth + 1
                | RightBracket -> depth <- depth - 1
                | Semicolon when depth = 0 && separator.IsNone -> separator <- Some index
                | _ -> ())

            match separator with
            | Some index when index > 0 && index + 1 < inner.Length ->
                Ok(FixedArrayTokens(inner |> List.take index, inner |> List.skip (index + 1)))
            | _ -> Error(diagnostic "SEM207" tree (tokens |> List.head).Range "fixed-array type must be '[T; N]'")
        | [ name ] when name.Kind = Identifier -> Ok(NamedTokens(name, []))
        | [ owner; dot; associated ] when owner.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier ->
            Ok(
                NamedTokens(
                    { owner with
                        Text = $"{owner.Text}.{associated.Text}" },
                    []
                )
            )
        | name :: rest when
            name.Kind = Identifier
            && rest.Length >= 2
            && rest.Head.Kind = LeftBracket
            && rest[rest.Length - 1].Kind = RightBracket
            ->
            Ok(NamedTokens(name, rest.Tail |> List.take (rest.Length - 2) |> splitArguments))
        | _ ->
            Error(
                diagnosticAt
                    "SEM078"
                    tree
                    (tokens |> List.tryHead |> Option.map _.Range)
                    "generic argument must be a type"
            )

    let localAliasScope (alias: TypeAliasHeader) =
        alias.Parameters
        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
        |> Map.ofList

    type AliasApplication =
        | ExistingAliasTarget of TypeId
        | AliasArgumentDemands of (SemanticGenericParameter * Token list) list

    // Alias assignment errors prevent argument demands. Declared type arguments
    // have a different policy and must not reuse this early-failure boundary.
    let prepareAliasApplication tree (name: Token) arguments (alias: SemanticTypeAlias) =
        if alias.Parameters.IsEmpty then
            if List.isEmpty arguments then
                Ok(ExistingAliasTarget alias.TargetTypeId)
            else
                Error(diagnostic "SEM075" tree name.Range $"type alias '{name.Text}' is not generic")
        else
            assignAliasArguments tree name alias.Parameters arguments
            |> Result.map (List.zip alias.Parameters >> AliasArgumentDemands)

    let isAliasHole (tokens: Token list) =
        match tokens with
        | [ hole ] when hole.Kind = Identifier && hole.Text = "_" -> true
        | _ -> false

    let finishGenericArgument tree catalog (name: Token) (parameter: SemanticGenericParameter) typeId =
        let constructorArity =
            match SemanticTypeCatalog.tryConstructor catalog typeId with
            | Some constructor -> Some constructor.HoleCount
            | _ ->
                match SemanticTypeCatalog.tryParameter catalog typeId with
                | Some { Kind = ConstructorKind arity } -> Some arity
                | _ -> None

        let constantType =
            SemanticTypeCatalog.tryConstantArgument catalog typeId
            |> Option.map (fun argument -> argument.Term.ValueType)
            |> Option.orElseWith (fun () ->
                match SemanticTypeCatalog.tryParameter catalog typeId with
                | Some { Kind = ConstKind valueType } -> Some valueType
                | _ -> None)

        if Hkt.accepts parameter.Kind constructorArity constantType then
            Ok(Some typeId)
        else
            Error(
                diagnostic
                    "SEM282"
                    tree
                    name.Range
                    $"generic argument for '{parameter.Name}' does not match its declared kind"
            )

    type AliasSubstitution =
        private
            { Tree: SyntaxTree
              Name: Token
              Replacements: Map<TypeId, TypeId option> }

    type AliasStep =
        | AliasValue of TypeId option
        | AliasTuple of TypeId list
        | AliasFailureSet of TypeId list
        | AliasCallable of CallableContract
        | AliasConstructor of TypeId * TypeId option list
        | AliasApplication of TypeApplicationTemplate * TypeId list
        | AliasFixedArray of TypeId * ConstantExtent

    let prepareAliasSubstitution tree name (alias: SemanticTypeAlias) slots =
        { Tree = tree
          Name = name
          Replacements = List.zip (alias.Parameters |> List.map _.TypeId) slots |> Map.ofList }

    // Classify one source reconstruction step. The driver visits children eagerly
    // in source order and requests identities only after each reconstruction is ready.
    // No source-depth unit is charged for a step; resolveTokens owns that budget.
    let aliasStep
        prepared
        catalog
        (applications: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (arrays: seq<SemanticFixedArray>)
        visiting
        typeId
        =
        match Map.tryFind typeId prepared.Replacements with
        | Some value -> visiting, AliasValue value
        | None when Set.contains typeId visiting -> visiting, AliasValue(Some typeId)
        | None ->
            let visiting = Set.add typeId visiting

            let tuple =
                SemanticTypeCatalog.knownTuples catalog
                |> Seq.tryFind (fun definition -> definition.TypeId = typeId)

            let callable =
                SemanticTypeCatalog.knownCallables catalog
                |> Seq.tryFind (fun definition -> definition.TypeId = typeId)

            let step =
                match
                    tuple, callable, SemanticTypeCatalog.tryConstructor catalog typeId, applications.TryGetValue typeId
                with
                | Some { Kind = TupleType elements }, _, _, _ -> AliasTuple elements
                | _ when (SemanticTypeCatalog.tryFailureSet catalog typeId).IsSome ->
                    AliasFailureSet((SemanticTypeCatalog.tryFailureSet catalog typeId).Value)
                | _, Some { Kind = CallableType contract }, _, _ -> AliasCallable contract
                | _, _, Some constructor, _ -> AliasConstructor(constructor.TemplateTypeId, constructor.Arguments)
                | _, _, None, (true, application) -> AliasApplication(application.Template, application.Arguments)
                | _ ->
                    match arrays |> Seq.tryFind (_.TypeId >> (=) typeId) with
                    | Some array -> AliasFixedArray(array.ElementTypeId, array.Length)
                    | None -> AliasValue(Some typeId)

            visiting, step

    let aliasTupleElements prepared elements =
        if elements |> List.exists Option.isNone then
            Error(
                diagnostic
                    "SEM293"
                    prepared.Tree
                    prepared.Name.Range
                    "a type alias cannot abstract a tuple element without a type lambda"
            )
        else
            Ok(elements |> List.choose id)

    let aliasCallableMembers (contract: CallableContract) =
        [ yield! contract.ParameterTypes
          yield contract.ResultType
          yield! contract.FailureType |> Option.toList ]

    let aliasCallableContract prepared (contract: CallableContract) members =
        if members |> List.exists Option.isNone then
            Error(
                diagnostic
                    "SEM293"
                    prepared.Tree
                    prepared.Name.Range
                    "a type alias cannot abstract a callable member without a type lambda"
            )
        else
            let members = members |> List.choose id
            let parameterCount = contract.ParameterTypes.Length
            let parameters = members |> List.take parameterCount
            let result = members[parameterCount]

            let failure =
                if contract.FailureType.IsSome then
                    Some members[parameterCount + 1]
                else
                    None

            Ok
                { contract with
                    ParameterTypes = parameters
                    ResultType = result
                    FailureType = failure }

    let aliasArrayElement prepared element =
        match element with
        | Some element -> Ok element
        | None ->
            Error(
                diagnostic
                    "SEM293"
                    prepared.Tree
                    prepared.Name.Range
                    "a type alias cannot abstract a fixed-array element without a type lambda"
            )

    let finishAliasSubstitution prepared result =
        match result with
        | Some typeId -> Ok typeId
        | None ->
            Error(
                diagnostic
                    "SEM293"
                    prepared.Tree
                    prepared.Name.Range
                    "a bare alias hole requires the evidence-gated type-lambda capability"
            )

    type DeclaredArguments =
        { Assigned: (SemanticGenericParameter * Token list option) list
          Problem: Diagnostic option }

    // Return assigned slots even after an assignment diagnostic: the driver must
    // resolve every present slot before this last assignment problem takes precedence.
    let prepareDeclaredArguments tree (name: Token) (header: TypeHeader) (arguments: Token list list) =
        let assigned = Array.create header.Parameters.Length None
        let mutable nextPosition = 0
        let mutable labeled = false
        let mutable argumentProblem = None

        for argument in arguments do
            match labeledGenericArgument argument with
            | Some(label, value) ->
                labeled <- true

                match header.Parameters |> List.tryFindIndex (_.Name >> (=) label.Text) with
                | None ->
                    argumentProblem <-
                        Some(
                            diagnostic
                                "SEM287"
                                tree
                                label.Range
                                $"unknown generic parameter '{label.Text}' on type '{name.Text}'"
                        )
                | Some index when assigned[index].IsSome ->
                    argumentProblem <-
                        Some(
                            diagnostic
                                "SEM288"
                                tree
                                label.Range
                                $"generic parameter '{label.Text}' is supplied more than once"
                        )
                | Some index -> assigned[index] <- Some value
            | _ when labeled ->
                argumentProblem <-
                    Some(
                        diagnostic
                            "SEM289"
                            tree
                            name.Range
                            "positional generic arguments must precede labeled arguments"
                    )
            | _ when nextPosition < assigned.Length ->
                assigned[nextPosition] <- Some argument
                nextPosition <- nextPosition + 1
            | _ ->
                argumentProblem <-
                    Some(
                        diagnostic
                            "SEM076"
                            tree
                            name.Range
                            $"type '{name.Text}' expects {header.Parameters.Length} arguments"
                    )

        if argumentProblem.IsNone && assigned |> Array.exists Option.isNone then
            argumentProblem <-
                Some(diagnostic "SEM290" tree name.Range $"type '{name.Text}' is missing required generic arguments")

        { Assigned = List.zip header.Parameters (assigned |> Array.toList)
          Problem = argumentProblem }

    let declaredArgumentTokens tree (name: Token) tokens =
        match tokens with
        | Some tokens when isAliasHole tokens -> Ok None
        | Some tokens -> Ok(Some tokens)
        | None -> Error(diagnostic "SEM290" tree name.Range "missing generic argument")

    let finishDeclaredArguments prepared slots =
        match
            prepared.Problem,
            slots
            |> List.tryPick (function
                | Error problem -> Some problem
                | Ok _ -> None)
        with
        | Some problem, _
        | _, Some problem -> Error problem
        | None, None -> Ok(slots |> List.choose Result.toOption)

    type NamedTypeDemand =
        | ResolvedName of TypeId
        | ApplicationName of TypeApplicationTemplate
        | ConstructorName of TypeId
        | BoxName
        | SmallListName
        | DeclaredName of TypeHeader

    // Name precedence is lexical parameter, declared header, then builtin/import.
    // Classification allocates nothing. Builtin-specific arity diagnostics retain
    // their current distinctions; the driver resolves selected arguments afterwards.
    let classifyName
        tree
        (builtins: BuiltinTypes)
        catalog
        substitution
        (headers: Map<string, TypeHeader>)
        (importedTypes: Map<string, TypeId>)
        (name: Token)
        (arguments: Token list list)
        =
        let builtinIdentity = BuiltinTypeIdentity.tryParse name.Text

        match Map.tryFind name.Text substitution, Map.tryFind name.Text headers, builtinIdentity with
        | Some parameterId, _, _ when arguments.IsEmpty ->
            match SemanticTypeCatalog.tryParameter catalog parameterId with
            | Some { Kind = ConstructorKind arity } ->
                Error(
                    diagnostic
                        "SEM280"
                        tree
                        name.Range
                        $"constructor parameter '{name.Text}' of arity {arity} cannot be used as a concrete type"
                )
            | _ -> Ok(ResolvedName parameterId)
        | Some parameterId, _, _ ->
            match SemanticTypeCatalog.tryParameter catalog parameterId with
            | Some({ Kind = ConstructorKind arity } as parameter) when arguments.Length = arity ->
                Ok(ApplicationName(ParameterTemplate parameter))
            | Some { Kind = ConstructorKind arity } ->
                Error(
                    diagnostic
                        "SEM281"
                        tree
                        name.Range
                        $"constructor parameter '{name.Text}' expects {arity} arguments, found {arguments.Length}"
                )
            | _ -> Error(diagnostic "SEM075" tree name.Range $"type parameter '{name.Text}' takes no arguments")
        | None, None, Some identity when
            arguments.IsEmpty
            && match identity with
               | BuiltinTypeIdentity.I8
               | BuiltinTypeIdentity.I16
               | BuiltinTypeIdentity.I32
               | BuiltinTypeIdentity.I64
               | BuiltinTypeIdentity.ISize
               | BuiltinTypeIdentity.U8
               | BuiltinTypeIdentity.U16
               | BuiltinTypeIdentity.U32
               | BuiltinTypeIdentity.U64
               | BuiltinTypeIdentity.USize
               | BuiltinTypeIdentity.F32
               | BuiltinTypeIdentity.F64
               | BuiltinTypeIdentity.Bool
               | BuiltinTypeIdentity.Rune
               | BuiltinTypeIdentity.Unit
               | BuiltinTypeIdentity.StringView
               | BuiltinTypeIdentity.Allocator
               | BuiltinTypeIdentity.AllocError
               | BuiltinTypeIdentity.CVoid
               | BuiltinTypeIdentity.CChar
               | BuiltinTypeIdentity.CSChar
               | BuiltinTypeIdentity.CUChar
               | BuiltinTypeIdentity.CShort
               | BuiltinTypeIdentity.CUShort
               | BuiltinTypeIdentity.CInt
               | BuiltinTypeIdentity.CUInt
               | BuiltinTypeIdentity.CLong
               | BuiltinTypeIdentity.CULong
               | BuiltinTypeIdentity.CLongLong
               | BuiltinTypeIdentity.CULongLong
               | BuiltinTypeIdentity.CSize
               | BuiltinTypeIdentity.CSSize
               | BuiltinTypeIdentity.CFloat
               | BuiltinTypeIdentity.CDouble
               | BuiltinTypeIdentity.CWChar
               | BuiltinTypeIdentity.CBool -> true
               | _ -> false
            ->
            Ok(ResolvedName(BuiltinTypes.id builtins identity))
        | None, None, None when arguments.IsEmpty && importedTypes.ContainsKey name.Text ->
            Ok(ResolvedName importedTypes[name.Text])
        | None, None, Some BuiltinTypeIdentity.Box when arguments.Length = 1 ->
            match arguments with
            | [ [ hole ] ] when hole.Kind = Identifier && hole.Text = "_" -> Ok(ConstructorName builtins.Box)
            | _ -> Ok BoxName
        | None, None, Some BuiltinTypeIdentity.Box ->
            Error(diagnostic "SEM076" tree name.Range "type 'Box' expects one argument")
        | None, None, Some identity when
            arguments.Length = 1
            && match identity with
               | BuiltinTypeIdentity.View
               | BuiltinTypeIdentity.MutView
               | BuiltinTypeIdentity.Span
               | BuiltinTypeIdentity.MutableSpan
               | BuiltinTypeIdentity.List
               | BuiltinTypeIdentity.OwnedArray
               | BuiltinTypeIdentity.Shared
               | BuiltinTypeIdentity.Weak
               | BuiltinTypeIdentity.Atomic
               | BuiltinTypeIdentity.Ptr
               | BuiltinTypeIdentity.MutPtr
               | BuiltinTypeIdentity.NullablePtr
               | BuiltinTypeIdentity.NullableMutPtr
               | BuiltinTypeIdentity.Out
               | BuiltinTypeIdentity.OutPtr
               | BuiltinTypeIdentity.Uninit -> true
               | _ -> false
            ->
            let template =
                match identity with
                | BuiltinTypeIdentity.View -> BuiltinView
                | BuiltinTypeIdentity.MutView -> BuiltinMutView
                | BuiltinTypeIdentity.Span -> BuiltinSpan
                | BuiltinTypeIdentity.MutableSpan -> BuiltinMutableSpan
                | BuiltinTypeIdentity.List -> BuiltinList
                | BuiltinTypeIdentity.OwnedArray -> BuiltinOwnedArray
                | BuiltinTypeIdentity.Shared -> BuiltinShared
                | BuiltinTypeIdentity.Weak -> BuiltinWeak
                | BuiltinTypeIdentity.Atomic -> BuiltinAtomic
                | BuiltinTypeIdentity.Ptr -> BuiltinPtr
                | BuiltinTypeIdentity.MutPtr -> BuiltinMutPtr
                | BuiltinTypeIdentity.NullablePtr -> BuiltinNullablePtr
                | BuiltinTypeIdentity.NullableMutPtr -> BuiltinNullableMutPtr
                | BuiltinTypeIdentity.Out -> BuiltinOut
                | BuiltinTypeIdentity.OutPtr -> BuiltinOutPtr
                | BuiltinTypeIdentity.Uninit -> BuiltinUninit
                | _ -> invalidOp "matched non-application builtin"

            match arguments with
            | [ [ hole ] ] when hole.Kind = Identifier && hole.Text = "_" ->
                Ok(ConstructorName(SemanticTypeCatalog.templateId builtins (BuiltinTemplate template)))
            | _ -> Ok(ApplicationName(BuiltinTemplate template))
        | None, None, Some identity when
            match identity with
            | BuiltinTypeIdentity.View
            | BuiltinTypeIdentity.MutView
            | BuiltinTypeIdentity.Span
            | BuiltinTypeIdentity.MutableSpan
            | BuiltinTypeIdentity.List
            | BuiltinTypeIdentity.OwnedArray
            | BuiltinTypeIdentity.Shared
            | BuiltinTypeIdentity.Weak
            | BuiltinTypeIdentity.Ptr
            | BuiltinTypeIdentity.MutPtr
            | BuiltinTypeIdentity.NullablePtr
            | BuiltinTypeIdentity.NullableMutPtr
            | BuiltinTypeIdentity.Out
            | BuiltinTypeIdentity.OutPtr
            | BuiltinTypeIdentity.Uninit -> true
            | _ -> false
            ->
            Error(diagnostic "SEM076" tree name.Range $"type '{name.Text}' expects one argument")
        | None, None, Some BuiltinTypeIdentity.SmallList when arguments.Length = 2 -> Ok SmallListName
        | None, None, Some BuiltinTypeIdentity.SmallList ->
            Error(diagnostic "SEM076" tree name.Range "type 'SmallList' expects an element type and capacity")
        | None, None, _ -> Error(diagnostic "SEM010" tree name.Range $"unknown type '{name.Text}'")
        | None, Some header, _ when header.Parameters.IsEmpty && arguments.IsEmpty -> Ok(ResolvedName header.TypeId)
        | None, Some header, _ when header.Parameters.IsEmpty ->
            Error(diagnostic "SEM075" tree name.Range $"type '{name.Text}' is not generic")
        | None, Some header, _ -> Ok(DeclaredName header)

    // Convention and effects are prepared before child demands. Finishers select
    // the original diagnostic precedence after the driver resolves all children;
    // identity interning remains at the successful completion boundary.
    let prepareForeignConvention tree (syntax: TypeSyntax) (convention: Token option) =
        match convention |> Option.map (fun token -> token.Text.Trim('"')) with
        | Some "c" -> Ok C
        | Some "winapi" -> Ok WinApi
        | Some value ->
            Error(diagnostic "SEM260" tree syntax.Range $"unsupported foreign function-pointer convention '{value}'")
        | None -> Error(diagnostic "SEM260" tree syntax.Range "foreign function-pointer convention is missing")

    let finishForeignType convention (parameterTypes: Result<TypeId, Diagnostic> list) resultType =
        match convention, collectResults parameterTypes, resultType with
        | Ok convention, Ok parameterTypes, Ok resultType -> Ok(convention, parameterTypes, resultType)
        | Error problem, _, _
        | _, Error problem, _
        | _, _, Error problem -> Error problem

    let finishCallableType
        tree
        (syntax: TypeSyntax)
        (callable: CallableTypeSyntax)
        (parameterTypes: Result<TypeId, Diagnostic> list)
        resultType
        failureType
        (declaredEffects: Result<DeclaredEffects, string>)
        (validateBoundaryPath: TypeId -> string list -> bool)
        (isWriteToken: TypeId -> bool)
        (mayLendWrite: TypeId -> bool)
        (isCopyScalar: TypeId -> bool)
        =
        match collectResults parameterTypes, resultType, failureType, declaredEffects with
        // CE9: only a `func take` callable can own its environment; a repeatable kind
        // is always borrow-only, so the permission would only make a Copy type MoveOnly.
        | _ when callable.MustDrop.IsSome && callable.Invocation <> Take ->
            Error(
                diagnostic
                    "SEM419"
                    tree
                    callable.MustDrop.Value
                    "must_drop applies only to a `func take` callable type: a repeatable callable cannot take ownership of its environment"
            )
        | Ok parameterTypes, Ok resultType, Ok failureType, Ok declaredEffects when
            not (callable.Scoped && callable.Escaping)
            && not (callable.NonBlocking && declaredEffects.Blocking = Some BlockingPolicy.Blocking)
            ->
            let blocking =
                if callable.NonBlocking then
                    BlockingPolicy.NonBlocking
                else
                    declaredEffects.Blocking |> Option.defaultValue BlockingUnknown

            let parameters =
                callable.Parameters
                |> List.map (fun parameter ->
                    { Role = Ordinary
                      Mode = parameter.Mode
                      Type = parameter.Type
                      Name = parameter.Name
                      Range = parameter.Range })

            let validatePath root path =
                let typeId =
                    match root with
                    | ParameterRoot index -> parameterTypes |> List.tryItem index
                    | ResultRoot -> Some resultType
                    | ReceiverRoot -> None
                    | EnvironmentRoot -> None

                match root with
                | EnvironmentRoot -> List.isEmpty path
                | _ -> typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

            let parameterType root =
                match root with
                | ParameterRoot index -> parameterTypes |> List.tryItem index
                | _ -> None

            let writeToken root =
                parameterType root |> Option.exists isWriteToken

            let lendsWrite root =
                parameterType root |> Option.exists mayLendWrite

            let sourceLends (place: BoundaryPlace) =
                not place.Path.IsEmpty
                || (match place.Root with
                    | ParameterRoot index -> parameterTypes |> List.tryItem index |> Option.forall (isCopyScalar >> not)
                    | _ -> true)

            SignatureBinding.bindFunctionRelations
                None
                (Some callable.Invocation)
                parameters
                validatePath
                writeToken
                lendsWrite
                sourceLends
                (fun _ -> None)
                callable.Effects
            |> Result.bind (fun (relations, _, accesses) ->
                match
                    RelationDescriptor.validateSignatureWithEnvironment
                        false
                        (Some callable.Invocation)
                        (callable.Parameters |> List.map _.Mode)
                        (parameterTypes |> List.map isWriteToken)
                        relations
                with
                | [] -> Ok(relations, accesses)
                | errors -> Error($"callable boundary relation is incompatible with its invocation mode: {errors}"))
            |> Result.map (fun (relations, accesses) ->
                let relations =
                    if RelationDescriptor.relations relations |> List.isEmpty then
                        RelationDescriptor.unspecified
                    else
                        relations

                { UnsafeCallerObligation = callable.Unsafe
                  Scoped = callable.Scoped
                  Escaping = callable.Escaping
                  MustDrop = callable.MustDrop.IsSome
                  NoAlloc = callable.NoAlloc
                  NonBlocking = blocking = BlockingPolicy.NonBlocking
                  Effects = DeclaredEffects.ceilingDomains declaredEffects
                  Blocking = blocking
                  NoPanic = callable.NoPanic
                  NoTrap = callable.NoTrap
                  Invocation = callable.Invocation
                  ParameterModes = callable.Parameters |> List.map _.Mode
                  ParameterTypes = parameterTypes
                  ResultType = resultType
                  FailureType = failureType
                  Execution =
                    match callable.Execution with
                    | None -> Direct
                    | Some SelectableExecutionSyntax -> Selectable
                    | Some SuspendingExecutionSyntax -> Suspending
                  EntersRuntimeHost = false
                  Relations = relations
                  AccessSummary = accesses })
            |> Result.mapError (diagnostic "SEM311" tree syntax.Range)
        | Ok _, Ok _, Ok _, Error message -> Error(diagnostic "SEM310" tree syntax.Range message)
        | Ok _, Ok _, Ok _, Ok _ ->
            Error(diagnostic "SEM298" tree syntax.Range "callable type cannot be both scoped and escaping")
        | Error problem, _, _, _
        | _, Error problem, _, _
        | _, _, Error problem, _ -> Error problem

    let resolveAssociatedName tree builtins substitution (syntax: TypeSyntax) qualified =
        match Map.tryFind qualified substitution, BuiltinTypeIdentity.tryParse qualified with
        | Some typeId, _ -> Ok typeId
        | None, Some identity -> Ok(BuiltinTypes.id builtins identity)
        | None, None ->
            Error(diagnostic "SEM103" tree syntax.Range $"associated type '{qualified}' cannot be normalized")

    let prepareAssociatedConstructor tree substitution (syntax: TypeSyntax) qualified =
        match Map.tryFind qualified substitution with
        | Some constructorId -> Ok constructorId
        | None ->
            Error(diagnostic "SEM103" tree syntax.Range $"associated constructor '{qualified}' cannot be normalized")

    // Resolve every argument before kind admission. Parameter constructors take
    // precedence; represented constructors retain eager apply/template lookup.
    let finishAssociatedConstructor
        tree
        catalog
        builtins
        (syntax: TypeSyntax)
        qualified
        constructorId
        (arguments: TypeId list)
        =
        match SemanticTypeCatalog.tryParameter catalog constructorId with
        | Some({ Kind = ConstructorKind arity } as parameter) when arity = arguments.Length ->
            Ok(ParameterTemplate parameter, arguments)
        | Some { Kind = ConstructorKind arity } ->
            Error(
                diagnostic
                    "SEM281"
                    tree
                    syntax.Range
                    $"associated constructor '{qualified}' expects {arity} arguments, found {arguments.Length}"
            )
        | _ ->
            match SemanticTypeCatalog.tryConstructor catalog constructorId with
            | Some constructor ->
                match
                    Hkt.apply arguments constructor,
                    SemanticTypeCatalog.tryTemplate catalog builtins constructor.TemplateTypeId
                with
                | Ok completed, Some template -> Ok(template, completed)
                | Error message, _ -> Error(diagnostic "SEM281" tree syntax.Range message)
                | _, None ->
                    Error(diagnostic "SEM283" tree syntax.Range "constructor template identity cannot be normalized")
            | _ ->
                Error(diagnostic "SEM281" tree syntax.Range $"associated item '{qualified}' is not a type constructor")

    // Syntax admission returns one concrete request before any child resolution.
    // Fixed-array syntax takes precedence over the boundary tag. The driver keeps
    // extent-before-element, effect-before-parameter and result-before-failure order.
    type SourceTypeRequest =
        | UnitRequest
        | FixedArrayRequest of TypeSyntax * ExpressionSyntax
        | TupleRequest of TypeSyntax * TypeSyntax list
        | FailureSetRequest of TypeSyntax * TypeSyntax list
        | ForeignRequest of TypeSyntax * Token option * TypeSyntax list * TypeSyntax option
        | CallableRequest of TypeSyntax * CallableTypeSyntax
        | AssociatedNameRequest of TypeSyntax * string
        | AssociatedConstructorRequest of TypeSyntax * string
        | NamedRequest of Token * Token list list

    let prepareTypeRequest tree (syntax: TypeSyntax option) =
        match syntax with
        | None -> Ok UnitRequest
        | Some syntax ->
            match syntax.FixedArray with
            | Some(element, Some length) -> Ok(FixedArrayRequest(element, length))
            | Some(_, None) -> Error(diagnostic "SEM207" tree syntax.Range "fixed-array length is missing")
            | None ->
                match syntax.Boundary, syntax.Name, syntax.Associated with
                | TupleSyntax elements, _, _ -> Ok(TupleRequest(syntax, elements))
                | FailureSetSyntax members, _, _ -> Ok(FailureSetRequest(syntax, members))
                | ForeignFunctionSyntax(convention, parameters, result), _, _ ->
                    Ok(ForeignRequest(syntax, convention, parameters, result))
                | CallableSyntax callable, _, _ -> Ok(CallableRequest(syntax, callable))
                | OpaqueInterfaceSyntax, _, _ ->
                    Error(
                        diagnostic
                            "SEM179"
                            tree
                            syntax.Range
                            "opaque interface type is admitted only at a verified static return boundary"
                    )
                | ErasedInterfaceSyntax, _, _ ->
                    Error(
                        diagnostic
                            "SEM180"
                            tree
                            syntax.Range
                            "erased interface type requires a verified runtime dispatch representation"
                    )
                | NamedTypeSyntax, None, _ -> Error(diagnostic "SEM009" tree syntax.Range "type is missing")
                | NamedTypeSyntax, Some name, Some associated when syntax.Arguments.IsEmpty ->
                    Ok(AssociatedNameRequest(syntax, $"{name.Text}.{associated.Text}"))
                | NamedTypeSyntax, Some name, Some associated ->
                    Ok(AssociatedConstructorRequest(syntax, $"{name.Text}.{associated.Text}"))
                | NamedTypeSyntax, Some name, None -> Ok(NamedRequest(name, syntax.Arguments |> List.map _.Tokens))

    let prepareTupleElements tree allocatorType (syntax: TypeSyntax) elements =
        if List.contains allocatorType elements then
            Error(diagnostic "SEM148" tree syntax.Range "Allocator cannot be stored in a tuple")
        else
            Ok elements

    // The driver adopts normalization context and generated applications before
    // presenting failures in their original order. This adapter reads source ranges
    // and associated names only; semantic failure classification stays in normalization.
    // `anchor` is the innermost type syntax being resolved when the failure arose; a failure
    // with no source anchor at all is a package-level diagnostic (decision MD3).
    let normalizationProblem
        tree
        (templates: IReadOnlyDictionary<TypeId, TypeHeader>)
        normalization
        (interfaces: Map<InterfaceId, SemanticInterface<AssociatedConstantDefault>>)
        (anchor: TextRange option)
        failure
        =
        let templateRange template =
            match templates.TryGetValue template with
            | true, header -> Some header.Syntax.Range
            | _ -> anchor

        let code, range, message =
            match failure with
            | TypeNormalization.AllocatorTypeArgument ->
                "SEM148", anchor, "Allocator cannot be stored in a generic type"
            | TypeNormalization.ExpandingValueLayout template ->
                "SEM080", templateRange template, "generic application has expanding recursive value layout"
            | TypeNormalization.ConstructorApplicationFailure(TypeNormalization.InvalidConstructorApplication message) ->
                "SEM281", anchor, message
            | TypeNormalization.ConstructorApplicationFailure TypeNormalization.UnavailableConstructorTemplate ->
                "SEM283", anchor, "constructor template identity cannot be normalized"
            | TypeNormalization.ConstantNormalizationFailure(_, problem) ->
                problem.Id, Option.orElse anchor problem.Range, problem.Message
            | TypeNormalization.RecursiveAssociatedType slot ->
                let owner = TypeNormalization.associatedSlot normalization slot
                let interface' = interfaces[owner.InterfaceId]
                "SEM103", anchor, $"recursive associated type '{interface'.Name}.{owner.Name}' cannot be normalized"

        match range with
        | Some range -> diagnostic code tree range message
        | None -> packageDiagnostic code message
