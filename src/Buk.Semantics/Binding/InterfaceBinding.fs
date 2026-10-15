// What this file is:
// InterfaceBinding owns interface declaration completion and source/import drafts.
// What it does:
// Prepares members, constraint kinds and associated scope candidates, checks method
// contracts, registers definitions, caches results and bounds active completion.
// Why and how:
// The declaration driver resolves member dependencies between begin and finish.
// Publication preserves draft, normalization, definition-index and result order;
// finally releases active membership after either success or failure. Consumers
// receive immutable map values or enumeration, not mutable completion tables.
// Private declaration/method drafts hold ordered diagnostics across dependency
// demands; relation-path resolution stays in the declaration driver.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal InterfaceBinding =
    open BindingModel
    open SignatureBinding

    type State =
        private
            { Headers: Map<InterfaceId, InterfaceHeader>
              Drafts: ResizeArray<SemanticInterface<AssociatedConstantDefault>>
              mutable ById: Map<InterfaceId, SemanticInterface<AssociatedConstantDefault>>
              // Self, the parameters and the associated slots of every known interface: the
              // type parameters an interface's own scope fixes (decision BF-G3, ruling A).
              mutable OwnerTypeIds: Set<TypeId>
              Results: Dictionary<InterfaceId, Result<SemanticInterface<AssociatedConstantDefault>, Diagnostic list>>
              Active: HashSet<InterfaceId>
              InProgressAssociated: Dictionary<InterfaceId, (string * TypeId * TypeId option) list> }

    let withInterfaceConstants constants (interface': SemanticInterface<'Before>) : SemanticInterface<'After> =
        { InterfaceId = interface'.InterfaceId
          SelfTypeId = interface'.SelfTypeId
          SelfKind = interface'.SelfKind
          Name = interface'.Name
          Exported = interface'.Exported
          DefaultNoop = interface'.DefaultNoop
          Parameters = interface'.Parameters
          Constraints = interface'.Constraints
          AssociatedTypes = interface'.AssociatedTypes
          AssociatedConstructors = interface'.AssociatedConstructors
          AssociatedConsts = constants
          AssociatedRelations = interface'.AssociatedRelations
          Methods = interface'.Methods }

    // The type parameters an interface fixes for its own scope (its default templates and slot
    // signatures): Self, the interface parameters and the associated type and constructor slots.
    let private ownerTypeIdsOf (interface': SemanticInterface<'Constant>) =
        interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
        @ (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
        @ (interface'.AssociatedConstructors
           |> List.map (fun (_, parameter, _) -> parameter.TypeId))

    let create (importedInterfaces: SemanticInterface list) (uniqueInterfaceHeaders: InterfaceHeader list) =
        let drafts =
            importedInterfaces
            |> Seq.map (fun interface' ->
                interface'
                |> withInterfaceConstants (
                    interface'.AssociatedConsts
                    |> List.map (fun (name, typeId, value) -> name, typeId, value |> Option.map NormalizedDefault)
                ))
            |> ResizeArray<SemanticInterface<AssociatedConstantDefault>>

        { Headers =
            uniqueInterfaceHeaders
            |> List.map (fun header -> header.InterfaceId, header)
            |> Map.ofList
          Drafts = drafts
          ById = drafts |> Seq.map (fun draft -> draft.InterfaceId, draft) |> Map.ofSeq
          OwnerTypeIds = drafts |> Seq.collect ownerTypeIdsOf |> Set.ofSeq
          Results = Dictionary<InterfaceId, Result<SemanticInterface<AssociatedConstantDefault>, Diagnostic list>>()
          Active = HashSet<InterfaceId>()
          InProgressAssociated = Dictionary<InterfaceId, (string * TypeId * TypeId option) list>() }

    /// The worker-private interface-completion state (T5.2): headers are an immutable
    /// map and shared; drafts, results, and the active/in-progress sets are copies (the
    /// by-id and owner-type maps are immutable values carried over).
    let fork (state: State) : State =
        { Headers = state.Headers
          Drafts = ResizeArray(state.Drafts)
          ById = state.ById
          OwnerTypeIds = state.OwnerTypeIds
          Results = Dictionary(state.Results)
          Active = HashSet(state.Active)
          InProgressAssociated = Dictionary(state.InProgressAssociated) }

    let beginCompletion state tree (header: InterfaceHeader) =
        match state.Results.TryGetValue header.InterfaceId with
        | true, result -> Some result
        | _ when state.Active.Contains header.InterfaceId ->
            Some(Error [ diagnostic "SEM325" tree header.Syntax.Range "cyclic interface member completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error
                    [ diagnostic
                          "SEM324"
                          tree
                          header.Syntax.Range
                          "interface member completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add header.InterfaceId |> ignore
            None

    let finishCompletion state normalization (header: InterfaceHeader) result =
        match result with
        | Ok draft ->
            state.Drafts.Add draft
            TypeNormalization.registerInterface normalization draft
            state.ById <- Map.add header.InterfaceId draft state.ById
            state.OwnerTypeIds <- Set.union state.OwnerTypeIds (Set.ofList (ownerTypeIdsOf draft))
        | Error _ -> ()

        state.Results.Add(header.InterfaceId, result)
        result

    let leaveCompletion state interfaceId =
        state.Active.Remove interfaceId |> ignore
        state.InProgressAssociated.Remove interfaceId |> ignore

    let noteInProgressAssociated state interfaceId items =
        state.InProgressAssociated[interfaceId] <- items

    // Constraint scope intern of I.Item must not complete Iterator again while
    // Iterator is already Active (MapIterator fields and cyclic interface
    // prerequisites). Use prepared slots, or skip until this completion finishes.
    let associatedTypesForConstraint state interfaceId =
        match state.Results.TryGetValue interfaceId with
        | true, Ok definition -> Some definition.AssociatedTypes
        | true, Error _ -> Some []
        | false, _ ->
            match state.InProgressAssociated.TryGetValue interfaceId with
            | true, items -> Some items
            | false, _ when state.Active.Contains interfaceId -> Some []
            | false, _ -> None

    let definitions state = state.ById
    let headers state = state.Headers

    /// Whether a type parameter is one an interface fixes for its own scope (Self, an interface
    /// parameter or an associated slot): the conformance supplies it, so a default template
    /// treats it as permitted to carry a cleanup obligation (decision BF-G3, ruling A).
    let isOwnerTypeId state typeId = Set.contains typeId state.OwnerTypeIds

    /// The source name of a completed or declared interface, for diagnostics.
    let tryName state interfaceId =
        Map.tryFind interfaceId state.ById
        |> Option.map _.Name
        |> Option.orElseWith (fun () -> Map.tryFind interfaceId state.Headers |> Option.map _.Name)

    let drafts state =
        state.Drafts :> seq<SemanticInterface<AssociatedConstantDefault>>

    // Reject invalid interface boundaries and arity before any argument demand.
    // A structural predicate (`Copy`) is a prelude name in bound position: it applies only when
    // the using module binds no declaration of that name itself (decision M10 shadowing).
    let prepareReference
        tree
        allocatorType
        (bindsName: string -> bool)
        (interfacesByName: Map<string, InterfaceReference>)
        (syntax: TypeSyntax)
        =
        match syntax.Boundary, syntax.Name with
        | TupleSyntax _, _ -> Error(diagnostic "SEM181" tree syntax.Range "a tuple type is not an interface")
        | FailureSetSyntax _, _ -> Error(diagnostic "SEM181" tree syntax.Range "a failure set is not an interface")
        | OpaqueInterfaceSyntax, _
        | ErasedInterfaceSyntax, _ ->
            Error(
                diagnostic
                    "SEM181"
                    tree
                    syntax.Range
                    "interface constraints use a named interface without an opaque or erased boundary"
            )
        | ForeignFunctionSyntax _, _ ->
            Error(diagnostic "SEM181" tree syntax.Range "a foreign function pointer is not an interface")
        | CallableSyntax _, _ -> Error(diagnostic "SEM181" tree syntax.Range "a callable type is not an interface")
        | NamedTypeSyntax, None -> Error(diagnostic "SEM086" tree syntax.Range "interface name is missing")
        | NamedTypeSyntax, Some name when
            BuiltinProtocolIdentity.is BuiltinProtocolIdentity.Allocator name.Text
            && syntax.Arguments.IsEmpty
            ->
            Ok(
                { InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                  SelfTypeId = allocatorType
                  SelfKind = ConcreteTypeKind
                  Name = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Allocator
                  Parameters = []
                  Origin = name.Range }
            )
        | NamedTypeSyntax, Some name when
            not (bindsName name.Text)
            && (BuiltinPredicateIdentity.tryParse name.Text).IsSome
            ->
            let predicate = (BuiltinPredicateIdentity.tryParse name.Text).Value

            if syntax.Arguments.IsEmpty then
                Ok(
                    { InterfaceId = BuiltinPredicateIdentity.interfaceId predicate
                      SelfTypeId = allocatorType
                      SelfKind = ConcreteTypeKind
                      Name = BuiltinPredicateIdentity.name predicate
                      Parameters = []
                      Origin = name.Range }
                )
            else
                Error(
                    diagnostic
                        "SEM087"
                        tree
                        name.Range
                        $"'{name.Text}' expects 0 arguments, found {syntax.Arguments.Length}"
                )
        | NamedTypeSyntax, Some name ->
            match Map.tryFind name.Text interfacesByName with
            | None -> Error(diagnostic "SEM086" tree name.Range $"unknown interface '{name.Text}'")
            | Some header when header.Parameters.Length <> syntax.Arguments.Length ->
                Error(
                    diagnostic
                        "SEM087"
                        tree
                        name.Range
                        $"interface '{name.Text}' expects {header.Parameters.Length} arguments, found {syntax.Arguments.Length}"
                )
            | Some header -> Ok header

    let finishReference tree allocatorType (syntax: TypeSyntax) header arguments =
        if List.contains allocatorType arguments then
            Error(diagnostic "SEM148" tree syntax.Range "Allocator cannot be used as a generic interface argument")
        else
            Ok(header, arguments)

    let nominalConsumingMethod (builtins: BuiltinTypes) (interface': SemanticInterface<AssociatedConstantDefault>) =
        interface'.Methods
        |> List.filter (fun method' ->
            not method'.HasReceiver
            && method'.GenericParameters.IsEmpty
            && method'.ParameterRoles = [ Ordinary ]
            && method'.ParameterModes = [ Take ]
            && method'.ParameterTypes.Length = 1
            && method'.ResultType = builtins.Unit
            && method'.FailureType.IsNone)
        |> List.tryExactlyOne

    let nominalDischargeMethod builtins interface' =
        nominalConsumingMethod builtins interface'
        |> Option.filter (fun method' ->
            method'.NoAlloc
            && method'.NoPanic
            && method'.NoTrap
            && method'.Execution = Direct)


    // One interface draft owns member admission and ordered semantic members.
    // Its substitution grows one associated slot at a time, before that slot's
    // default demand. Method-local substitutions remain separate immutable maps.
    type DeclarationDraft =
        private
            { Header: InterfaceHeader
              Tree: SyntaxTree
              Problems: ResizeArray<Diagnostic>
              Names: HashSet<string>
              mutable Substitution: Map<string, TypeId>
              Types: ResizeArray<string * TypeId * TypeId option>
              Constructors: ResizeArray<string * SemanticGenericParameter * TypeId option>
              Constants: ResizeArray<string * TypeId * AssociatedConstantDefault option>
              Relations: ResizeArray<string * AssociatedRelationValue>
              Methods: ResizeArray<SemanticInterfaceMethod> }

    let prepareDeclaration tree (header: InterfaceHeader) =
        { Header = header
          Tree = tree
          Problems = ResizeArray<Diagnostic>()
          Names = HashSet<string>(StringComparer.Ordinal)
          Substitution =
            ("Self", header.SelfTypeId)
            :: (header.Parameters
                |> List.map (fun parameter -> parameter.Name, parameter.TypeId))
            |> Map.ofList
          Types = ResizeArray<string * TypeId * TypeId option>()
          Constructors = ResizeArray<string * SemanticGenericParameter * TypeId option>()
          Constants = ResizeArray<string * TypeId * AssociatedConstantDefault option>()
          Relations = ResizeArray<string * AssociatedRelationValue>()
          Methods = ResizeArray<SemanticInterfaceMethod>() }

    let substitution draft = draft.Substitution

    let associatedTypeSlots draft =
        draft.Types |> Seq.map (fun (name, slot, _) -> name, slot) |> Seq.toList

    let associatedTypeItems draft = Seq.toList draft.Types

    let addProblem draft problem = draft.Problems.Add problem
    let admitMemberName draft name = draft.Names.Add name
    let addMethod draft method' = draft.Methods.Add method'

    let tryRelation draft name =
        draft.Relations |> Seq.tryFind (fst >> (=) name) |> Option.map snd

    let prepareAssociatedType draft catalog (associated: AssociatedTypeSyntax) context =
        match associated.Name with
        | None ->
            draft.Problems.Add(diagnostic "SEM089" draft.Tree associated.Range "associated type name is missing")
            None, context
        | Some name when not (draft.Names.Add name.Text) ->
            draft.Problems.Add(diagnostic "SEM090" draft.Tree name.Range $"duplicate interface member '{name.Text}'")
            None, context
        | Some name ->
            let typeId, next = SemanticContext.addType context

            SemanticTypeCatalog.registerStableTypeKey
                catalog
                typeId
                (StableIdentity.nestedKey
                    (SemanticTypeCatalog.stableInterfaceKey catalog draft.Header.InterfaceId)
                    "associated"
                    name.Text)

            draft.Substitution <- Map.add $"Self.{name.Text}" typeId draft.Substitution

            let parameter =
                { TypeId = typeId
                  Name = name.Text
                  Kind = ConstructorKind associated.ConstructorArity }

            if associated.ConstructorArity > 0 then
                SemanticTypeCatalog.registerParameter catalog parameter

            Some(name, parameter), next

    let finishAssociatedType
        draft
        catalog
        (associated: AssociatedTypeSyntax)
        (name: Token)
        (parameter: SemanticGenericParameter)
        value
        =
        let problems = draft.Problems
        let tree = draft.Tree
        let associatedTypes = draft.Types
        let associatedConstructors = draft.Constructors

        match value with
        | Some(Error problem) -> problems.Add problem
        | _ when associated.ConstructorArity = 0 ->
            associatedTypes.Add(name.Text, parameter.TypeId, value |> Option.bind Result.toOption)
        | _ ->
            let value = value |> Option.bind Result.toOption

            match value with
            | Some constructorId ->
                let arity =
                    match SemanticTypeCatalog.tryConstructor catalog constructorId with
                    | Some constructor -> Some constructor.HoleCount
                    | _ ->
                        match SemanticTypeCatalog.tryParameter catalog constructorId with
                        | Some { Kind = ConstructorKind arity } -> Some arity
                        | _ -> None

                if arity <> Some associated.ConstructorArity then
                    problems.Add(
                        diagnostic
                            "SEM286"
                            tree
                            associated.Range
                            $"associated constructor '{name.Text}' default must have arity {associated.ConstructorArity}"
                    )
            | None -> ()

            associatedConstructors.Add(name.Text, parameter, value)

    let finishAssociatedConstant draft (associated: AssociatedConstSyntax) result =
        let problems = draft.Problems
        let tree = draft.Tree
        let memberNames = draft.Names
        let associatedConsts = draft.Constants

        match associated.Name, result with
        | None, _ -> problems.Add(diagnostic "SEM091" tree associated.Range "associated const name is missing")
        | _, Error problem -> problems.Add problem
        | Some name, Ok _ when not (memberNames.Add name.Text) ->
            problems.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
        | Some name, Ok typeId ->
            associatedConsts.Add(name.Text, typeId, associated.Value |> Option.map DefaultInitializer)

    let admitAssociatedRelation draft (associated: AssociatedRelationSyntax) =
        let problems = draft.Problems
        let tree = draft.Tree
        let memberNames = draft.Names
        let associatedRelations = draft.Relations

        match associated.Name with
        | None -> problems.Add(diagnostic "SEM197" tree associated.Range "associated relation name is missing")
        | Some name when not (memberNames.Add name.Text) ->
            problems.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
        | Some name ->
            match bindRelationDescriptor associated.Descriptor with
            | Ok descriptor -> associatedRelations.Add(name.Text, descriptor)
            | Error message -> problems.Add(diagnostic "SEM198" tree associated.Range message)

    let completeDeclaration
        draft
        (builtins: BuiltinTypes)
        rawFfiPackage
        moduleName
        canonicalStdAuthority
        authenticatedTypes
        constraints
        =
        let header = draft.Header
        let tree = draft.Tree
        let problems = draft.Problems
        let associatedTypes = draft.Types
        let associatedConstructors = draft.Constructors
        let associatedConsts = draft.Constants
        let associatedRelations = draft.Relations
        let methods = draft.Methods
        let mutable completedDraft = None

        let canonicalStdAuthorizes semantic =
            canonicalStdAuthority
            |> Option.exists (Ffi.authorizeCanonicalStd rawFfiPackage semantic)

        match constraints with
        | Error problem -> problems.Add problem
        | Ok constraints ->
            let interface' =
                { InterfaceId = header.InterfaceId
                  SelfTypeId = header.SelfTypeId
                  SelfKind = header.SelfKind
                  Name = header.Name
                  Exported = Visibility.exported header.Syntax.Visibility
                  DefaultNoop =
                    header.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "default_noop")
                  Parameters = header.Parameters
                  Constraints = constraints
                  AssociatedTypes = associatedTypes |> Seq.toList
                  AssociatedConstructors = associatedConstructors |> Seq.toList
                  AssociatedConsts = associatedConsts |> Seq.toList
                  AssociatedRelations = associatedRelations |> Seq.toList
                  Methods = methods |> Seq.toList }

            header.Syntax.Attributes
            |> List.filter (fun attribute -> attribute.Text <> "default_noop")
            |> List.iter (fun attribute ->
                problems.Add(
                    diagnostic "SEM315" tree attribute.Range $"unknown interface attribute '@{attribute.Text}'"
                ))

            if interface'.DefaultNoop then
                let validMethod =
                    match interface'.Parameters, interface'.Methods with
                    | [ payload ], [ method' ] ->
                        not method'.HasReceiver
                        && method'.GenericParameters.IsEmpty
                        && method'.ParameterRoles = [ Ordinary ]
                        && method'.ParameterModes = [ Take ]
                        && method'.ParameterTypes = [ payload.TypeId ]
                        && method'.ResultType = builtins.Unit
                        && method'.FailureType.IsNone
                        && method'.NoAlloc
                        && method'.NoPanic
                        && method'.NoTrap
                        && method'.Execution = Direct
                        && not method'.HasDefault
                    | _ -> false

                if not validMethod then
                    problems.Add(
                        diagnostic
                            "SEM315"
                            tree
                            header.Syntax.Range
                            "@default_noop requires one declaration-only Direct noalloc/no_panic/no_trap infallible Unit method that takes its sole payload generic"
                    )

            match AuthenticatedProtocolIdentity.tryLocal rawFfiPackage moduleName interface'.Name with
            | Some(FromProtocol | TryFromProtocol as identity) when
                canonicalStdAuthorizes (AuthenticatedProtocolIdentity.stableKey identity)
                ->
                let validMethod =
                    match interface'.Parameters, interface'.Methods with
                    | [ source ], [ method' ] ->
                        interface'.Constraints.IsEmpty
                        && interface'.AssociatedTypes.IsEmpty
                        && interface'.AssociatedConstructors.IsEmpty
                        && interface'.AssociatedConsts.IsEmpty
                        && interface'.AssociatedRelations.IsEmpty
                        && not method'.HasReceiver
                        && method'.GenericParameters.IsEmpty
                        && method'.ParameterRoles = [ Ordinary ]
                        && method'.ParameterTypes = [ source.TypeId ]
                        && method'.ResultType = interface'.SelfTypeId
                        && method'.Name = (match identity with
                                           | FromProtocol -> "From"
                                           | TryFromProtocol -> "TryFrom"
                                           | _ -> "")
                        && method'.Pure
                        && method'.NoAlloc
                        && method'.Execution = Direct
                        && not method'.HasDefault
                        && (match identity with
                            | FromProtocol -> method'.ParameterModes = [ Take ] && method'.FailureType.IsNone
                            | TryFromProtocol ->
                                method'.ParameterModes = [ Look ]
                                && method'.FailureType = Map.tryFind NumericConversionErrorType authenticatedTypes
                            | _ -> false)
                    | _ -> false

                if not validMethod then
                    problems.Add(
                        diagnostic
                            "SEM315"
                            tree
                            header.Syntax.Range
                            "authenticated From/TryFrom requires its exact Direct pure/noalloc conversion contract"
                    )
            | _ -> ()

            if
                not interface'.Parameters.IsEmpty
                && not (
                    (match AuthenticatedProtocolIdentity.tryLocal rawFfiPackage moduleName interface'.Name with
                     | Some(FromProtocol | TryFromProtocol as identity) ->
                         canonicalStdAuthorizes (AuthenticatedProtocolIdentity.stableKey identity)
                     | _ -> false)
                    && interface'.Parameters.Length = 1
                )
                && not (
                    interface'.Parameters.Length = 1
                    && (nominalConsumingMethod builtins interface').IsSome
                )
                && not (
                    // Scalar-only generic contracts carry dependent constant
                    // recipes; they introduce no new generic method dispatch.
                    not interface'.AssociatedConsts.IsEmpty
                    && interface'.Methods.IsEmpty
                    && interface'.AssociatedTypes.IsEmpty
                    && interface'.AssociatedConstructors.IsEmpty
                    && interface'.AssociatedRelations.IsEmpty
                )
            then
                problems.Add(
                    diagnostic
                        "SEM108"
                        tree
                        header.Syntax.Range
                        "generic interface is outside the admitted named-static capability subset"
                )

            completedDraft <- Some interface'

        completedDraft

    // Dependency diagnostics follow local declaration problems, as in the driver.
    let finishDeclaration draft completed dependencyProblems =
        draft.Problems.AddRange dependencyProblems

        match completed with
        | Some value when draft.Problems.Count = 0 -> Ok value
        | _ when draft.Problems.Count > 0 -> Error(draft.Problems |> Seq.toList)
        | _ -> invalidOp "interface binding omitted its result and diagnostics"

    // Generic IDs and catalog entries are admitted before any parameter type demand.
    // Missing or duplicate names stop preparation. After name admission, policy
    // and generic diagnostics do not suppress later demands or identity allocation.
    let prepareMethod
        (builtins: BuiltinTypes)
        draft
        catalog
        (baseSubstitution: Map<string, TypeId>)
        (syntax: FunctionSyntax)
        context
        =
        let tree = draft.Tree
        let mutable context = context

        for attribute in syntax.Attributes do
            addProblem
                draft
                (diagnostic
                    (if attribute.Text = "cleanup" then "SEM161" else "SEM156")
                    tree
                    attribute.Range
                    (if attribute.Text = "cleanup" then
                         "@cleanup requires an inherent method"
                     else
                         $"unsupported attribute '@{attribute.Text}'"))

        match syntax.Name with
        | None ->
            addProblem draft (diagnostic "SEM092" tree syntax.Range "interface function name is missing")
            None, context
        | Some name when not (admitMemberName draft name.Text) ->
            addProblem draft (diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
            None, context
        | Some name ->
            let parameters = ResizeArray<SemanticGenericParameter>()
            let names = HashSet<string>(StringComparer.Ordinal)

            for parameter in syntax.GenericParameters do
                match parameter with
                | ConstParameterSyntax(token, annotation) when
                    (constantParameterKind builtins annotation |> Option.isSome)
                    && not (reservedTypeName token.Text)
                    && not (reservedCapabilityWitnessName token.Text)
                    && not (baseSubstitution.ContainsKey token.Text)
                    && names.Add token.Text
                    ->
                    let typeId, next = SemanticContext.addType context
                    context <- next

                    parameters.Add
                        { TypeId = typeId
                          Name = token.Text
                          Kind = (constantParameterKind builtins annotation).Value }
                | ConstParameterSyntax(token, _) ->
                    addProblem
                        draft
                        (diagnostic
                            "SEM081"
                            tree
                            token.Range
                            "const generic parameters require the admitted usize const domain")
                | ConstructorParameterSyntax(token, _) when
                    reservedCapabilityWitnessName token.Text
                    || not (names.Add token.Text)
                    || baseSubstitution.ContainsKey token.Text
                    ->
                    addProblem
                        draft
                        (diagnostic
                            "SEM077"
                            tree
                            token.Range
                            $"invalid or duplicate constructor parameter '{token.Text}'")
                | ConstructorParameterSyntax(token, arity) ->
                    let typeId, next = SemanticContext.addType context
                    context <- next

                    parameters.Add
                        { TypeId = typeId
                          Name = token.Text
                          Kind = ConstructorKind arity }
                | TypeParameterSyntax token when
                    reservedCapabilityWitnessName token.Text
                    || not (names.Add token.Text)
                    || baseSubstitution.ContainsKey token.Text
                    ->
                    addProblem
                        draft
                        (diagnostic "SEM077" tree token.Range $"invalid or duplicate type parameter '{token.Text}'")
                | TypeParameterSyntax token ->
                    let typeId, next = SemanticContext.addType context
                    context <- next

                    parameters.Add
                        { TypeId = typeId
                          Name = token.Text
                          Kind = ConcreteTypeKind }

            let parameters = parameters |> Seq.toList

            parameters
            |> List.iter (fun parameter ->
                SemanticTypeCatalog.registerParameter catalog parameter

                let owner =
                    StableIdentity.nestedKey
                        (SemanticTypeCatalog.stableInterfaceKey catalog draft.Header.InterfaceId)
                        "member"
                        name.Text

                SemanticTypeCatalog.registerStableTypeKey
                    catalog
                    parameter.TypeId
                    (StableIdentity.nestedKey owner "parameter" parameter.Name))

            let substitution =
                parameters
                |> List.fold (fun state parameter -> Map.add parameter.Name parameter.TypeId state) baseSubstitution

            Some(name, parameters, substitution), context

    // A resolved method waits for boundary-path demands before final publication.
    // This private draft cannot be mistaken for a completed semantic method.
    type MethodDraft =
        private
            { Syntax: FunctionSyntax
              Name: Token
              Parameters: SemanticGenericParameter list
              Constraints: SemanticConstraint list
              FunctionId: FunctionId
              ParameterTypes: TypeId list
              ExplicitParameterTypes: TypeId list
              ResultType: TypeId
              FailureType: Result<TypeId, Diagnostic> option
              Effects: Set<string>
              DeclaredEffects: DeclaredEffects }

    // Type demands are already complete. Nonfatal policy diagnostics do not
    // prevent function identity allocation; only failed type results do.
    let prepareResolvedMethod
        draft
        (applicationsById: IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        (builtins: BuiltinTypes)
        (syntax: FunctionSyntax)
        name
        parameters
        constraints
        (parameterTypes: Result<TypeId list, Diagnostic>)
        resultType
        failureType
        context
        =
        let tree = draft.Tree

        syntax.Parameters
        |> List.tryFind (fun parameter -> parameter.Role <> Ordinary && parameter.Mode <> Look)
        |> Option.iter (fun parameter ->
            addProblem
                draft
                (diagnostic
                    "SEM146"
                    tree
                    parameter.Range
                    "using and storage-destination parameters must use Look authority"))

        match parameterTypes, resultType, failureType with
        | Error problem, _, _
        | _, Error problem, _
        | _, _, Some(Error problem) ->
            addProblem draft problem
            None, context
        | Ok parameterTypes, Ok resultType, failureType ->
            let explicitParameterTypes =
                if syntax.Receiver.IsSome then
                    parameterTypes.Tail
                else
                    parameterTypes

            if
                List.zip explicitParameterTypes syntax.Parameters
                |> List.exists (fun (typeId, parameter) ->
                    typeId = builtins.Allocator
                    && (parameter.Role = UsingCapability || parameter.Mode <> Look))
            then
                addProblem
                    draft
                    (diagnostic
                        "SEM148"
                        tree
                        syntax.Range
                        "Allocator cannot be a using capability and must use Look authority")

            if
                List.zip explicitParameterTypes syntax.Parameters
                |> List.exists (fun (typeId, parameter) ->
                    parameter.Role = StorageDestination && typeId <> builtins.Allocator)
            then
                addProblem
                    draft
                    (diagnostic "SEM148" tree syntax.Range "StorageDestination requires an Allocator value")

            if
                syntax.Parameters
                |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                |> List.length
                |> fun count -> count > 1
            then
                addProblem
                    draft
                    (diagnostic "SEM145" tree syntax.Range "a function may declare at most one StorageDestination")

            if
                resultType = builtins.Allocator
                || failureType |> Option.bind Result.toOption = Some builtins.Allocator
            then
                addProblem draft (diagnostic "SEM148" tree syntax.Range "Allocator cannot be returned or failed")

            failureType
            |> Option.bind Result.toOption
            |> Option.bind (fun typeId ->
                match applicationsById.TryGetValue typeId with
                | true, { Template = BuiltinTemplate BuiltinBox } -> Some "Box"
                | true, { Template = BuiltinTemplate BuiltinList } -> Some "List"
                | _ -> None)
            |> Option.iter (TypeDefinitions.storageFailureDiagnostic tree syntax.Range >> addProblem draft)

            let functionId, next = SemanticContext.addFunction context


            let effects = bindEffectNames syntax.Effects

            let declaredEffects =
                match bindDeclaredEffects syntax.Effects with
                | Ok declared -> declared
                | Error message ->
                    addProblem draft (diagnostic "SEM310" tree syntax.Range message)

                    { Domains = Set.empty
                      DomainsSpecified = false
                      Blocking = None }

            let pureEffect = effects.Contains "pure"

            let declaredEffects =
                { declaredEffects with
                    DomainsSpecified = declaredEffects.DomainsSpecified || pureEffect }

            if pureEffect && not (Set.isEmpty declaredEffects.Domains) then
                addProblem draft (diagnostic "SEM310" tree syntax.Range "pure cannot declare effect domains")

            Some
                { Syntax = syntax
                  Name = name
                  Parameters = parameters
                  Constraints = constraints
                  FunctionId = functionId
                  ParameterTypes = parameterTypes
                  ExplicitParameterTypes = explicitParameterTypes
                  ResultType = resultType
                  FailureType = failureType
                  Effects = effects
                  DeclaredEffects = declaredEffects },
            next

    let methodBoundaryTypes method' =
        method'.ExplicitParameterTypes, method'.ResultType

    let finishMethod draft method' relationResult =
        let tree = draft.Tree
        let syntax, name, parameters = method'.Syntax, method'.Name, method'.Parameters
        let functionId, parameterTypes = method'.FunctionId, method'.ParameterTypes
        let resultType, failureType = method'.ResultType, method'.FailureType
        let effects, declaredEffects = method'.Effects, method'.DeclaredEffects
        let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
        let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

        let relations, relationApplications, accessSummary =
            match relationResult with
            | Ok value -> value
            | Error message ->
                addProblem draft (diagnostic "SEM201" tree syntax.Range message)

                RelationDescriptor.independent, [], AccessSummary.independent

        if (pureEffect && not noAlloc) || ((noPanic || noTrap) && not noAlloc) then
            addProblem draft (diagnostic "SEM196" tree syntax.Range "pure, no_panic, and no_trap require noalloc")

        addMethod
            draft
            { FunctionId = functionId
              Name = name.Text
              Origin = syntax.Range
              HasReceiver = syntax.Receiver.IsSome
              GenericParameters = parameters
              Constraints = method'.Constraints
              ParameterNames =
                (syntax.Receiver |> Option.map (fun _ -> [ "self" ]) |> Option.defaultValue [])
                @ (syntax.Parameters
                   |> List.map (fun parameter -> parameter.Name |> Option.map _.Text |> Option.defaultValue ""))
              ParameterRoles =
                (syntax.Receiver |> Option.map (fun _ -> [ Ordinary ]) |> Option.defaultValue [])
                @ (syntax.Parameters |> List.map _.Role)
              ParameterModes =
                (syntax.Receiver |> Option.map List.singleton |> Option.defaultValue [])
                @ (syntax.Parameters |> List.map _.Mode)
              ParameterTypes = parameterTypes
              TakeFailureDispositions = []
              ResultType = resultType
              FailureType = failureType |> Option.bind Result.toOption
              Pure = effects.Contains "pure"
              NoAlloc = effects.Contains "noalloc"
              NonBlocking = effects.Contains "nonblocking"
              Effects = DeclaredEffects.ceilingDomains declaredEffects
              Blocking = declaredEffects.Blocking |> Option.defaultValue BlockingUnknown
              NoPanic = effects.Contains "no_panic"
              NoTrap = effects.Contains "no_trap"
              Execution =
                match syntax.Execution with
                | None -> Direct
                | Some SelectableExecutionSyntax -> Selectable
                | Some SuspendingExecutionSyntax -> Suspending
              EntersRuntimeHost = false
              Relations = relations
              AccessSummary = accessSummary
              RelationApplications = relationApplications
              HasDefault = not syntax.DeclarationOnly
              DefaultImplementation = None }

    // Subject and interface demands finish before kind admission. The driver
    // preserves subject-error precedence and collects every constraint result.
    let finishConstraint tree catalog (syntax: TypeSyntax) subject (interface': InterfaceReference) arguments =
        let subjectConstructorArity =
            match SemanticTypeCatalog.tryParameter catalog subject with
            | Some { Kind = ConstructorKind arity } -> Some arity
            | _ ->
                match SemanticTypeCatalog.tryConstructor catalog subject with
                | Some constructor -> Some constructor.HoleCount
                | _ -> None

        if
            BuiltinPredicateIdentity.isPredicate interface'.InterfaceId
            && (SemanticTypeCatalog.tryParameter catalog subject).IsNone
        then
            Error(
                diagnostic
                    "SEM181"
                    tree
                    syntax.Range
                    $"the structural bound '{interface'.Name}' applies to a generic parameter of this declaration"
            )
        elif Hkt.accepts interface'.SelfKind subjectConstructorArity None then
            Ok
                { Subject = subject
                  InterfaceId = interface'.InterfaceId
                  Arguments = arguments }
        else
            Error(
                diagnostic
                    "SEM285"
                    tree
                    syntax.Range
                    $"constraint subject kind does not match interface '{interface'.Name}'"
            )

    // Only names already denoting the constraint subject receive projections;
    // the driver groups candidates and interns uniquely selected applications.
    let associatedScopeCandidates
        substitution
        (constraint': SemanticConstraint)
        (items: (string * TypeId * TypeId option) list)
        =
        substitution
        |> Map.toList
        |> List.filter (fun (_, typeId) -> typeId = constraint'.Subject)
        |> List.collect (fun (subjectName, _) ->
            items
            |> List.map (fun (name, slot, _) ->
                $"{subjectName}.{name}", (slot, constraint'.Subject :: constraint'.Arguments)))

    // A slot describes a callable contract; its default is a distinct ordinary
    // generic function. The finite prefix binds Self and declared associated
    // slots explicitly, so specialization performs substitution rather than
    // searching for associated evidence. Keeping the template ownerless also
    // prevents it from entering the inherent candidate set.
    let registerDefaultBodies
        (interface': SemanticInterface<AssociatedConstantDefault>)
        (syntax: InterfaceSyntax)
        context
        =
        let mutable context = context
        let headers = ResizeArray<FunctionHeader>()

        let ownerParameters =
            { TypeId = interface'.SelfTypeId
              Name = "Self"
              Kind = interface'.SelfKind }
            :: interface'.Parameters
            @ (interface'.AssociatedTypes
               |> List.map (fun (name, typeId, _) ->
                   { TypeId = typeId
                     Name = $"Self.{name}"
                     Kind = ConcreteTypeKind }))
            @ (interface'.AssociatedConstructors
               |> List.map (fun (name, parameter, _) -> { parameter with Name = $"Self.{name}" }))

        let constraints =
            { Subject = interface'.SelfTypeId
              InterfaceId = interface'.InterfaceId
              Arguments = interface'.Parameters |> List.map _.TypeId }
            :: interface'.Constraints

        let methods =
            interface'.Methods
            |> List.map (fun method' ->
                if not method'.HasDefault then
                    method'
                else
                    let bodySyntax =
                        syntax.Methods
                        |> List.find (fun candidate ->
                            candidate.Name |> Option.exists (fun name -> name.Text = method'.Name))

                    let functionId, next = SemanticContext.addFunction context
                    let bodyId, next = SemanticContext.addBody next
                    context <- next

                    headers.Add
                        { Syntax = bodySyntax
                          FunctionId = functionId
                          BodyId = bodyId
                          Name = $"{interface'.Name}.{method'.Name}.default"
                          Exported = false
                          CExported = false
                          ConcurrencyPrimitive = None
                          RuntimeLinkRole = None
                          CompilerPrimitive = None
                          OwnerTypeId = None
                          ConformanceId = None
                          IsCleanup = false
                          HasReceiver = method'.HasReceiver
                          GenericParameters = ownerParameters @ method'.GenericParameters
                          GenerativeParameter = None
                          Constraints = constraints @ method'.Constraints |> List.distinct
                          ParameterNames = method'.ParameterNames
                          ParameterRoles = method'.ParameterRoles
                          ParameterModes = method'.ParameterModes
                          ParameterTypes = method'.ParameterTypes
                          ResultType = method'.ResultType
                          FailureType = method'.FailureType
                          Pure = method'.Pure
                          NoAlloc = method'.NoAlloc
                          NonBlocking = method'.NonBlocking
                          NoPanic = method'.NoPanic
                          NoTrap = method'.NoTrap
                          DeclaredEffects =
                            { Domains = method'.Effects
                              DomainsSpecified = true
                              Blocking = Some method'.Blocking }
                          ExecutionCeiling =
                            match bodySyntax.Execution with
                            | None -> Inferred
                            | Some SelectableExecutionSyntax -> AdmitsSelectable
                            | Some SuspendingExecutionSyntax -> RequiresSuspending
                          Relations = method'.Relations
                          AccessSummary = method'.AccessSummary }

                    { method' with
                        DefaultImplementation = Some functionId })

        { interface' with Methods = methods }, headers |> Seq.toList, context
