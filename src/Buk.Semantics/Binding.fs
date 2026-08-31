namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Globalization
open System.Text
open Buk.Base
open Buk.SourceSyntax

type private FunctionHeader =
    { Syntax: FunctionSyntax
      FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      CExported: bool
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      CompilerPrimitive: CompilerPrimitive option
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      NoPanic: bool
      NoTrap: bool
      ExecutionCeiling: ExecutionCeiling
      Relations: RelationDescriptor
      AccessSummary: AccessSummary }

type private FunctionApplicationDraft =
    { FunctionId: FunctionId
      BodyId: BodyId
      Template: FunctionHeader
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      mutable LocalIds: (LocalId * LocalId) list }

type private TypeHeader =
    { Syntax: TypeDeclarationSyntax
      TypeId: TypeId
      Name: string
      Parameters: SemanticGenericParameter list }

type private TypeAliasHeader =
    { Syntax: TypeAliasSyntax
      Name: string
      Parameters: SemanticGenericParameter list }

type private InterfaceHeader =
    { Syntax: InterfaceSyntax
      InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Parameters: SemanticGenericParameter list }

type private InterfaceReference =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Parameters: SemanticGenericParameter list
      Origin: TextRange }

type private ConformanceDraft =
    { ConformanceId: ConformanceId
      Syntax: ConformanceSyntax
      TargetTypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      Parameters: SemanticGenericParameter list }

type private OpaqueInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      mutable FunctionId: FunctionId option
      mutable ImplementerTypeId: TypeId option }

type private ErasedInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list }

type private TypeApplicationDraft =
    { TypeId: TypeId
      Template: TypeApplicationTemplate
      Arguments: TypeId list
      Imported: bool
      ImportedConcrete: bool option
      mutable FieldIds: (FieldId * FieldId) list
      mutable CaseIds: (CaseId * CaseId) list }

and private TypeApplicationTemplate =
    | DeclaredTemplate of TypeHeader
    | BuiltinTemplate of BuiltinTypeTemplate
    | ParameterTemplate of SemanticGenericParameter

and private BuiltinTypeTemplate =
    | BuiltinBox
    | BuiltinView
    | BuiltinMutView
    | BuiltinSpan
    | BuiltinMutableSpan
    | BuiltinList
    | BuiltinSmallList
    | BuiltinSmallListIterator
    | BuiltinOwnedArray
    | BuiltinShared
    | BuiltinWeak
    | BuiltinAtomic
    | BuiltinPtr
    | BuiltinMutPtr
    | BuiltinNullablePtr
    | BuiltinNullableMutPtr
    | BuiltinOut
    | BuiltinOutPtr
    | BuiltinUninit

type private LocalBinding =
    { Id: LocalId
      Type: TypeId
      Mutable: bool
      mutable Available: bool
      mutable Retirements: int }

[<RequireQualifiedAccess>]
module Binding =
    open SignatureBinding

    let private reservedTypeName name =
        BuiltinTypeIdentity.tryParse name |> Option.isSome

    let private diagnostic id (tree: SyntaxTree) range message =
        { Id = id
          Category = Semantic
          Stage = "binding"
          FileId = Some tree.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }

    let private syntaxDiagnostics (tree: SyntaxTree) =
        tree.Diagnostics
        |> List.map (fun problem ->
            { Id = problem.Id
              Category = Syntax
              Stage = "syntax"
              FileId = Some tree.FileId
              Range = Some problem.Range
              Message = problem.Message
              Related = []
              Notes = [] })

    let private typeRange (syntax: TypeSyntax option) =
        syntax |> Option.map _.Range |> Option.defaultValue (TextRange.create 0 0)

    let private expressionRange (expression: ExpressionSyntax) =
        match expression with
        | IntegerExpression token
        | StringExpression token
        | BooleanExpression(token, _)
        | NameExpression token -> token.Range
        | PassingExpression(_, _, range)
        | FailExpression(_, range)
        | CatchExpression(_, _, range)
        | AttemptExpression(_, range)
        | TryExpression(_, range)
        | AwaitExpression(_, range)
        | UnsafeExpression(_, _, range)
        | PanicExpression range
        | TrapExpression range
        | LabeledExpression(_, _, range)
        | UnaryExpression(_, _, range)
        | BinaryExpression(_, _, _, range)
        | BracketExpression(_, _, range)
        | CallExpression(_, _, range)
        | MemberExpression(_, _, range)
        | ProductExpression(_, _, range)
        | FixedArrayExpression(_, range)
        | FixedArrayRepeatExpression(_, _, range)
        | MatchExpression(_, _, range)
        | IsExpression(_, _, range)
        | ClosureExpression(_, _, _, range)
        | InvalidExpression range -> range

    let private bindHeader
        (tree: SyntaxTree)
        (trustedPrimitive: TrustedPrimitive option)
        (ownerTypeId: TypeId option)
        (conformanceId: ConformanceId option)
        (genericParameters: SemanticGenericParameter list)
        (constraints: SemanticConstraint list)
        (resolveType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (resolveResultType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (validateBoundaryPath: TypeId -> string list -> bool)
        (allocate: unit -> FunctionId * BodyId)
        (syntax: FunctionSyntax)
        =
        match syntax.Name with
        | None -> Error(diagnostic "SEM008" tree syntax.Range "function name is missing")
        | Some name ->
            let receiverType =
                match syntax.Receiver, ownerTypeId with
                | None, _ -> Ok []
                | Some _, Some owner -> Ok [ owner ]
                | Some _, None -> Error(diagnostic "SEM154" tree syntax.Range "receiver requires an owning type")

            let parameterTypes =
                syntax.Parameters
                |> List.map (fun (parameter: ParameterSyntax) -> resolveType (Some parameter.Type))

            let resultType = resolveResultType syntax.ReturnType
            let failureType = syntax.FailureType |> Option.map (Some >> resolveType)

            let errors =
                (parameterTypes
                 |> List.choose (function
                     | Error problem -> Some problem
                     | Ok _ -> None))
                @ (syntax.Parameters
                   |> List.choose (fun parameter ->
                       if parameter.Role <> Ordinary && parameter.Mode <> Look then
                           Some(
                               diagnostic
                                   "SEM146"
                                   tree
                                   parameter.Range
                                   "using and storage-destination parameters must use Look authority"
                           )
                       else
                           None))

            match errors, receiverType, resultType, failureType with
            | problem :: _, _, _, _ -> Error problem
            | [], Error problem, _, _ -> Error problem
            | [], _, Error problem, _ -> Error problem
            | [], _, _, Some(Error problem) -> Error problem
            | [], Ok receiverTypes, Ok resultType, failureType ->
                let functionId, bodyId = allocate ()

                let trusted =
                    if
                        syntax.Attributes
                        |> List.exists (fun attribute ->
                            attribute.Text = "trusted"
                            || attribute.Text.StartsWith("trusted(", StringComparison.Ordinal))
                    then
                        trustedPrimitive
                    else
                        None

                let effects = bindEffectNames syntax.Effects

                let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
                let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

                if (pureEffect && not noAlloc) || ((noPanic || noTrap) && not noAlloc) then
                    Error(diagnostic "SEM196" tree syntax.Range "pure, no_panic, and no_trap require noalloc")
                else
                    let explicitTypes = parameterTypes |> List.choose Result.toOption

                    let validatePath root path =
                        let typeId =
                            match root with
                            | ReceiverRoot -> receiverTypes |> List.tryHead
                            | ParameterRoot index -> explicitTypes |> List.tryItem index
                            | ResultRoot -> Some resultType

                        typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

                    bindFunctionRelations syntax.Receiver syntax.Parameters validatePath (fun _ -> None) syntax.Effects
                    |> Result.mapError (fun message -> diagnostic "SEM201" tree syntax.Range message)
                    |> Result.map (fun (relations, _, accessSummary) ->
                        { Syntax = syntax
                          FunctionId = functionId
                          BodyId = bodyId
                          Name = name.Text
                          Exported = syntax.ExportKeyword.IsSome
                          CExported =
                            syntax.Attributes
                            |> List.exists (fun attribute ->
                                attribute.Text = "export(.C)" || attribute.Text = "export(C)")
                          ConcurrencyPrimitive =
                            trusted
                            |> Option.bind (function
                                | TrustedRuntimeHostRun -> Some RuntimeHostRun
                                | TrustedRuntimeScopeSpawn -> Some RuntimeScopeSpawn
                                | TrustedMutexAcquire -> Some MutexAcquire
                                | TrustedMutexScopedAcquire -> Some MutexScopedAcquire
                                | TrustedRwLockReadAcquire -> Some RwLockReadAcquire
                                | TrustedRwLockWriteAcquire -> Some RwLockWriteAcquire
                                | TrustedRwLockScopedReadAcquire -> Some RwLockScopedReadAcquire
                                | TrustedRwLockScopedWriteAcquire -> Some RwLockScopedWriteAcquire
                                | TrustedLockGuardRelease -> Some LockGuardRelease
                                | TrustedNativeThreadSpawn -> Some NativeThreadSpawn
                                | TrustedNativeThreadJoin -> Some NativeThreadJoin
                                | TrustedNativeThreadScope -> Some NativeThreadScope
                                | TrustedNativeThreadScopeSpawn -> Some NativeThreadScopeSpawn
                                | TrustedSuspendExecution
                                | TrustedNativeThreadStartSupport
                                | TrustedNativeThreadJoinSupport -> None)
                          RuntimeLinkRole =
                            trusted
                            |> Option.bind (function
                                | TrustedNativeThreadStartSupport -> Some NativeThreadStartSupport
                                | TrustedNativeThreadJoinSupport -> Some NativeThreadJoinSupport
                                | _ -> None)
                          CompilerPrimitive =
                            trusted
                            |> Option.bind (function
                                | TrustedSuspendExecution -> Some SuspendExecution
                                | _ -> None)
                          OwnerTypeId = ownerTypeId
                          ConformanceId = conformanceId
                          HasReceiver = syntax.Receiver.IsSome
                          IsCleanup = syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "cleanup")
                          GenericParameters = genericParameters
                          GenerativeParameter =
                            syntax.Attributes
                            |> List.tryPick (fun attribute ->
                                let prefix = "generative("

                                if
                                    attribute.Text.StartsWith(prefix, StringComparison.Ordinal)
                                    && attribute.Text.EndsWith(')')
                                then
                                    Some(
                                        attribute.Text.Substring(
                                            prefix.Length,
                                            attribute.Text.Length - prefix.Length - 1
                                        )
                                    )
                                else
                                    None)
                            |> Option.bind (fun name ->
                                genericParameters
                                |> List.tryFind (fun parameter -> parameter.Name = name)
                                |> Option.map _.TypeId)
                          Constraints = constraints
                          ParameterNames =
                            (syntax.Receiver |> Option.map (fun _ -> [ "self" ]) |> Option.defaultValue [])
                            @ (syntax.Parameters
                               |> List.map (fun parameter ->
                                   parameter.Name |> Option.map _.Text |> Option.defaultValue ""))
                          ParameterRoles =
                            (syntax.Receiver |> Option.map (fun _ -> [ Ordinary ]) |> Option.defaultValue [])
                            @ (syntax.Parameters |> List.map _.Role)
                          ParameterModes =
                            (syntax.Receiver |> Option.map List.singleton |> Option.defaultValue [])
                            @ (syntax.Parameters |> List.map _.Mode)
                          ParameterTypes =
                            receiverTypes
                            @ (parameterTypes
                               |> List.choose (function
                                   | Ok value -> Some value
                                   | Error _ -> None))
                          ResultType = resultType
                          FailureType = failureType |> Option.bind Result.toOption
                          Pure = pureEffect
                          NoAlloc = noAlloc
                          NonBlocking = effects.Contains "nonblocking"
                          NoPanic = noPanic
                          NoTrap = noTrap
                          ExecutionCeiling =
                            match syntax.Execution with
                            | None -> Inferred
                            | Some SelectableExecutionSyntax -> AdmitsSelectable
                            | Some SuspendingExecutionSyntax -> RequiresSuspending
                          Relations = relations
                          AccessSummary = accessSummary })

    let private bindBody
        (tree: SyntaxTree)
        (recordCanonicalFix: CanonicalFixCandidate -> unit)
        (recordUnsafeOperation: UnsafeOperation -> unit)
        (unsafeCategory: FunctionId -> UnsafeCategory option)
        (knownTypes: Map<string, TypeId>)
        (typeDefinitions: Map<TypeId, SemanticTypeDefinition>)
        (isLocalType: TypeId -> bool)
        (resolveDeclaredApplication: TypeId -> SemanticTypeDefinition option)
        (requestCallableType: CallableContract -> TypeId)
        (resolveCallableDefinition: TypeId -> SemanticTypeDefinition option)
        (headers: Map<string, FunctionHeader>)
        (methods: Map<TypeId * string, FunctionHeader>)
        (staticMethods: Map<TypeId * string, FunctionHeader>)
        (resolveOwnedFunction: bool -> TypeId -> Token -> Result<FunctionHeader option, Diagnostic>)
        (resolveOwnedGenericApplication: TypeId -> Token -> TypeId list -> Result<FunctionHeader option, Diagnostic>)
        (resolveCleanup: TypeId -> Result<FunctionHeader option, Diagnostic>)
        (resolveType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (resolveTypeExpression: ExpressionSyntax -> Result<TypeId, Diagnostic>)
        (resolveFunctionExpression: ExpressionSyntax -> Result<FunctionHeader, Diagnostic>)
        (resolvePartialFunctionExpression: ExpressionSyntax -> Result<FunctionHeader * TypeId option list, Diagnostic>)
        (specializeFunction: FunctionHeader -> TypeId list -> Result<FunctionHeader, Diagnostic>)
        (specializePartialFunction: FunctionHeader -> (TypeId * TypeId) list -> FunctionHeader)
        (nominalDischargeMethods: unit -> (ConformanceId * string) list)
        (resolveInferredFunction:
            FunctionHeader -> TypeId option list -> TypeId list -> TypeId option -> Result<FunctionHeader, Diagnostic>)
        (containsInferenceType: Set<TypeId> -> TypeId -> bool)
        (containsTypeIdentity: TypeId -> TypeId -> bool)
        (isResultApplication: TypeId -> bool)
        (resolveInterfaceMethod:
            TypeId
                -> Token
                -> BracketItemSyntax list option
                -> Result<
                    InterfaceId *
                    FunctionId *
                    string list *
                    ParameterRole list *
                    PassingMode list *
                    TypeId list *
                    TypeId *
                    TypeId option,
                    Diagnostic
                 >)
        (resolveFailureConversion: TypeId -> TypeId -> TextRange -> Result<BoundFailureConversion, Diagnostic>)
        (isOpaqueReturn: TypeId -> bool)
        (bindOpaqueReturn: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic>)
        (bindErasedArgument: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic>)
        (requestBuiltinApplication: BuiltinTypeTemplate -> TypeId -> TypeId)
        (requestNamedApplication: string -> TypeId -> TypeId option)
        (requestNamedGenericApplication: string -> TypeId list -> TypeId option)
        (requestRejectedApplication: TypeId -> TypeId -> (TypeId * FieldId * FieldId) option)
        (resolveNamedType: string -> TypeId option)
        (resolveBuiltinApplication: TypeId -> (SemanticTypeKind * bool) option)
        (tryFixedArray: TypeId -> SemanticFixedArray option)
        (requestFixedArray: TypeId -> uint64 -> TypeId)
        (requestFixedArrayIterator: TypeId -> TypeId -> TypeId)
        (allocateGenerativeDomain: unit -> TypeId)
        (allocateFunctionBody: unit -> FunctionId * BodyId)
        (allocateClosureEnvironment:
            TextRange
                -> SemanticGenericParameter list
                -> (PassingMode * TypeId * TextRange) list
                -> TypeId * FieldId list)
        (initialContext: SemanticContext)
        (header: FunctionHeader)
        =
        let mutable ambientFailureType = header.FailureType
        let builtins = SemanticContext.builtins initialContext
        let locals = Dictionary<string, LocalBinding>(StringComparer.Ordinal)
        let errors = ResizeArray<Diagnostic>()
        let mutable context = initialContext
        let mutable captureFailure = false
        let mutable expectedType = None
        let mutable inferenceTypes = Set.empty<TypeId>
        let mutable activeGenerativeDomains = Set.empty<TypeId>
        let mutable deferredLocals = Set.empty<LocalId>
        let mutable armedUses = Map.empty<LocalId, CleanupId>
        let mutable ownerScopeDepth = 0
        let mutable activeUnsafeReason: string option = None

        let bindUnsafeOperation range category create =
            match activeUnsafeReason with
            | None ->
                Error(
                    diagnostic
                        "SEM257"
                        tree
                        range
                        $"unsafe operation '{Ffi.unsafeCategoryName category}' requires a reasoned unsafe block"
                )
            | Some reason ->
                recordUnsafeOperation
                    { Category = category
                      Reason = reason
                      EnclosingDeclaration = header.Name
                      Authority = None
                      Origin = range }

                Ok(create ())

        let resolveOwned (table: Map<TypeId * string, FunctionHeader>) hasReceiver owner (name: Token) =
            match Map.tryFind (owner, name.Text) table with
            | Some target -> Ok(Some target)
            | None -> resolveOwnedFunction hasReceiver owner name

        let deferredThunks =
            ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>()

        let tryDefinition typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.orElseWith (fun () -> resolveDeclaredApplication typeId)
            |> Option.orElseWith (fun () -> resolveCallableDefinition typeId)
            |> Option.orElseWith (fun () ->
                resolveBuiltinApplication typeId
                |> Option.map (fun (kind, moveOnly) ->
                    { TypeId = typeId
                      Name = ""
                      Exported = true
                      Kind = kind
                      Representation = None
                      MoveOnlyRoot = moveOnly
                      MustDropRoot = false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      Fields = []
                      Cases = []
                      Origin = TextRange.create 0 0 }))

        let rec crossingFacts visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                Set.ofList [ SendRequired; ShareRequired ]
            elif Set.contains typeId visiting then
                Set.empty
            else
                let visiting = Set.add typeId visiting

                match tryFixedArray typeId, tryDefinition typeId with
                | Some array, _ -> crossingFacts visiting array.ElementTypeId
                | None, Some definition ->
                    let nested payload = crossingFacts visiting payload

                    let structural =
                        match definition.Kind with
                        | BoxType payload
                        | ListType payload
                        | OwnedArrayType payload
                        | SharedType payload
                        | WeakType payload
                        | AtomicType payload
                        | SmallListType(payload, _, _) -> nested payload
                        | ViewType payload
                        | SpanType payload ->
                            if nested payload |> Set.contains ShareRequired then
                                Set.singleton ShareRequired
                            else
                                Set.empty
                        | MutViewType _
                        | MutableSpanType _
                        | RawPointerType _
                        | CFunctionPointerType _ -> Set.empty
                        | StructType
                        | EnumType
                        | FlagsEnumType
                        | UnionType
                        | OpaqueType _ when
                            not (definition.Fields @ (definition.Cases |> List.collect _.Fields)).IsEmpty
                            ->
                            let fields = definition.Fields @ (definition.Cases |> List.collect _.Fields)
                            let facts = fields |> List.map (fun field -> nested field.Type)

                            [ if facts |> List.forall (Set.contains SendRequired) then
                                  SendRequired
                              if facts |> List.forall (Set.contains ShareRequired) then
                                  ShareRequired
                              if facts |> List.exists (Set.contains NoSendRequired) then
                                  NoSendRequired ]
                            |> Set.ofList
                        | OpaqueType representation -> nested representation
                        | _ -> Set.empty

                    let structural =
                        if definition.NoSendRoot then
                            structural |> Set.remove SendRequired |> Set.add NoSendRequired
                        else
                            structural

                    if definition.NoSuspendRoot then
                        Set.add NoSuspendRequired structural
                    else
                        structural
                | None, None -> Set.empty

        let requireThreadOutcomeSend operation range resultType failureType =
            if crossingFacts Set.empty resultType |> Set.contains SendRequired |> not then
                Error(diagnostic "SEM297" tree range $"{operation} result does not prove Send")
            elif
                failureType
                |> Option.exists (fun typeId -> crossingFacts Set.empty typeId |> Set.contains SendRequired |> not)
            then
                Error(diagnostic "SEM297" tree range $"{operation} failure does not prove Send")
            else
                Ok()

        let ensureNativeThreadOutcome range resultType failureType =
            methods
            |> Map.values
            |> Seq.filter (fun target ->
                target.ConcurrencyPrimitive = Some NativeThreadJoin
                && not target.IsCleanup
                && target.GenericParameters.Length = 2)
            |> Seq.choose (fun target ->
                specializeFunction target [ resultType; failureType |> Option.defaultValue builtins.Unit ]
                |> Result.toOption
                |> Option.map _.ResultType)
            |> Seq.distinct
            |> Seq.toList
            |> function
                | [ outcome ] -> Ok outcome
                | _ -> Error(diagnostic "SEM039" tree range "missing authenticated Thread outcome surface")

        let rec isAllocatorType visiting typeId =
            typeId = builtins.Allocator
            || (header.Constraints
                |> List.exists (fun constraint' ->
                    constraint'.Subject = typeId
                    && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                    && constraint'.Arguments.IsEmpty))
            || (not (Set.contains typeId visiting)
                && (tryDefinition typeId
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | OpaqueType representation -> isAllocatorType (Set.add typeId visiting) representation
                        | _ -> false)))

        let bindCaptured bind syntax =
            let previous = captureFailure
            captureFailure <- true
            let result = bind syntax
            captureFailure <- previous
            result

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match tryFixedArray typeId with
                | Some array -> isCopy (Set.add typeId visiting) array.ElementTypeId
                | None ->
                    match tryDefinition typeId with
                    | None -> false
                    | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | Some definition ->
                        match definition.Kind with
                        | BoxType _
                        | ListType _ -> false
                        | ErasedInterfaceType _ -> false
                        | OpaqueType representation -> isCopy (Set.add typeId visiting) representation
                        | _ ->
                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

        let bindExpected
            expected
            (bind: ExpressionSyntax -> Result<BoundExpression, Diagnostic>)
            syntax
            : Result<BoundExpression, Diagnostic> =
            let previous = expectedType
            expectedType <- Some expected
            let result = bind syntax
            expectedType <- previous

            result
            |> Result.map (fun (value: BoundExpression) ->
                match tryDefinition value.Type with
                | Some { Kind = ViewType payload } when payload = expected && isCopy Set.empty expected ->
                    { Kind = BoundUnary(BoundViewRead, value)
                      Type = expected
                      Origin = value.Origin }
                | _ -> value)

        let bindWithoutExpected bind syntax =
            let previous = expectedType
            expectedType <- None
            let result = bind syntax
            expectedType <- previous
            result

        let callableInvocationSatisfies required actual =
            match required, actual with
            | Look, Look
            | Change, (Look | Change)
            | Take, _ -> true
            | _ -> false

        let callableContractSatisfies (required: CallableContract) (actual: CallableContract) =
            required.UnsafeCallerObligation = actual.UnsafeCallerObligation
            && (required.Scoped || not actual.Scoped)
            && (not required.Escaping || actual.Escaping)
            && (not required.NoAlloc || actual.NoAlloc)
            && (not required.NonBlocking || actual.NonBlocking)
            && (not required.NoPanic || actual.NoPanic)
            && (not required.NoTrap || actual.NoTrap)
            && callableInvocationSatisfies required.Invocation actual.Invocation
            && required.ParameterModes = actual.ParameterModes
            && required.ParameterTypes = actual.ParameterTypes
            && required.ResultType = actual.ResultType
            && required.FailureType = actual.FailureType
            && (required.Execution = Selectable || required.Execution = actual.Execution)

        let callableTypeSatisfies requiredType actualType =
            match tryDefinition requiredType, tryDefinition actualType with
            | Some { Kind = CallableType required }, Some { Kind = CallableType actual } ->
                callableContractSatisfies required actual
            | _ -> false

        let rec isMustDrop visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match tryFixedArray typeId with
                | Some array -> isMustDrop (Set.add typeId visiting) array.ElementTypeId
                | None ->
                    match tryDefinition typeId with
                    | None -> false
                    | Some definition ->
                        definition.MustDropRoot
                        || (match definition.Kind with
                            | ListType payload
                            | OwnedArrayType payload
                            | SmallListType(payload, _, _) -> isMustDrop (Set.add typeId visiting) payload
                            | _ -> false)
                        || ((definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

        let rec isViewField (expression: BoundExpression) =
            match expression.Kind with
            | BoundField(receiver, _) ->
                (tryDefinition receiver.Type
                 |> Option.exists (fun definition ->
                     match definition.Kind with
                     | ViewType _
                     | MutViewType _ -> true
                     | _ -> false))
                || isViewField receiver
            | BoundMatch(subject, _, arms, _) ->
                isViewField subject
                || (arms
                    |> List.exists (fun arm -> (arm.Condition |> Option.exists isViewField) || isViewField arm.Value))
            | BoundCatch(value, _, handler, _) -> isViewField value || isViewField handler
            | _ -> false

        let isNonCopyViewField (expression: BoundExpression) =
            isViewField expression
            && (match resolveBuiltinApplication expression.Type |> Option.map fst with
                | Some(ViewType payload)
                | Some(MutViewType payload) -> not (isCopy Set.empty payload)
                | _ -> not (isCopy Set.empty expression.Type))

        let rec expressionLocals (expression: BoundExpression) =
            let many values = values |> List.collect expressionLocals

            match expression.Kind with
            | BoundLocal local -> [ local ]
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values)
            | BoundSumCase(_, _, values) -> many values
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundAwait value -> expressionLocals value
            | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
            | BoundFixedArray values -> values |> List.collect expressionLocals
            | BoundFixedArrayRepeat(value, _) -> expressionLocals value
            | BoundMatch(subject, _, arms, _) ->
                expressionLocals subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                       @ expressionLocals arm.Value))
            | BoundFail(_, value, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAttempt(value, _, _, _, _) -> expressionLocals value
            | BoundCatch(value, _, handler, _) -> expressionLocals value @ expressionLocals handler
            | _ -> []

        let armedLocals expression =
            expressionLocals expression |> List.filter armedUses.ContainsKey |> Set.ofList

        let isBox typeId =
            tryDefinition typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | BoxType _
                | ListType _ -> true
                | _ -> false)

        let addLocal name type' mutable' range =
            if locals.ContainsKey name then
                errors.Add(diagnostic "SEM011" tree range $"duplicate local binding '{name}'")
                None
            else
                let localId, next = SemanticContext.addLocal context
                context <- next

                locals.Add(
                    name,
                    { Id = localId
                      Type = type'
                      Mutable = mutable'
                      Available = true
                      Retirements = 0 }
                )

                Some localId

        let localNames () = locals.Keys |> Seq.toList |> Set.ofList

        let availability (names: Set<string>) =
            names |> Seq.map (fun name -> name, locals[name].Available) |> Map.ofSeq

        let retirements (names: Set<string>) =
            names |> Seq.map (fun name -> name, locals[name].Retirements) |> Map.ofSeq

        let restoreAvailability (state: Map<string, bool>) =
            state |> Map.iter (fun name available -> locals[name].Available <- available)

        let restoreLocals (before: Set<string>) =
            locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (locals.Remove >> ignore)

        let parameters =
            let origins =
                (header.Syntax.Receiver
                 |> Option.map (fun _ -> [ header.Syntax.Range ])
                 |> Option.defaultValue [])
                @ (header.Syntax.Parameters |> List.map _.Range)

            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterRoles header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.choose (fun (((name, role, mode), type'), origin) ->
                if String.IsNullOrEmpty name then
                    errors.Add(diagnostic "SEM012" tree header.Syntax.Range "parameter name is missing")
                    None
                else
                    let mutable' = mode <> Look

                    addLocal name type' mutable' origin
                    |> Option.map (fun localId ->
                        { LocalId = localId
                          Name = name
                          Role = role
                          Mode = mode
                          Type = type'
                          Origin = origin }))

        let lookParameters =
            let genericParameters = header.GenericParameters |> List.map _.TypeId |> Set.ofList

            let rec dependsOnGeneric visiting typeId =
                if genericParameters.Contains typeId then
                    true
                elif visiting |> Set.contains typeId then
                    false
                else
                    match tryFixedArray typeId with
                    | Some array -> dependsOnGeneric (Set.add typeId visiting) array.ElementTypeId
                    | None ->
                        tryDefinition typeId
                        |> Option.exists (fun definition ->
                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> dependsOnGeneric (Set.add typeId visiting) field.Type))

            parameters
            |> List.filter (fun parameter ->
                parameter.Mode = Look
                && not (dependsOnGeneric Set.empty parameter.Type)
                && not (isCopy Set.empty parameter.Type))
            |> List.map _.LocalId
            |> Set.ofList

        let validateMustDropExit failureEdge range =
            if not header.IsCleanup then
                parameters
                |> List.filter (fun parameter ->
                    parameter.Mode = Take
                    && (isMustDrop Set.empty parameter.Type
                        || (failureEdge
                            && ambientFailureType.IsSome
                            && not (isCopy Set.empty parameter.Type)))
                    && not (deferredLocals.Contains parameter.LocalId)
                    && (locals.Values
                        |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available)))
                |> List.iter (fun parameter ->
                    errors.Add(
                        diagnostic
                            (if ambientFailureType.IsSome then "SEM174" else "SEM170")
                            tree
                            range
                            (if ambientFailureType.IsSome then
                                 $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition on this failure edge"
                             else
                                 $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
                    ))

        let rec bindPattern subjectType allowBindings syntax =
            let patternSubjectType, lendField =
                match tryDefinition subjectType |> Option.map _.Kind with
                | Some(ViewType payload) -> payload, (requestBuiltinApplication BuiltinView)
                | Some(MutViewType payload) -> payload, (requestBuiltinApplication BuiltinMutView)
                | _ -> subjectType, id

            match syntax with
            | WildcardPattern _ -> Ok BoundWildcard
            | BindingPattern token when allowBindings ->
                match addLocal token.Text subjectType false token.Range with
                | Some local -> Ok(BoundBinding local)
                | None -> Error(diagnostic "SEM047" tree token.Range $"duplicate pattern binding '{token.Text}'")
            | BindingPattern token ->
                Error(diagnostic "SEM048" tree token.Range "'is' patterns cannot introduce bindings")
            | IntegerRangePattern(lower, Some upper, inclusive, range) when subjectType = builtins.I32 ->
                match
                    Int32.TryParse(lower.Text, NumberStyles.None, CultureInfo.InvariantCulture),
                    Int32.TryParse(upper.Text, NumberStyles.None, CultureInfo.InvariantCulture)
                with
                | (true, lower), (true, upper) when lower < upper || (inclusive && lower = upper) ->
                    Ok(BoundInt32RangePattern(lower, upper, inclusive))
                | (true, _), (true, _) -> Error(diagnostic "SEM074" tree range "integer pattern range is empty")
                | _ -> Error(diagnostic "SEM006" tree range "integer literal is outside i32 range")
            | IntegerRangePattern(lower, _, _, range) ->
                Error(
                    diagnostic
                        "SEM049"
                        tree
                        (if subjectType = builtins.I32 then range else lower.Range)
                        "pattern range has the wrong type or missing bound"
                )
            | IntegerPattern token when subjectType = builtins.I32 ->
                match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Ok(BoundInt32Pattern value)
                | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
            | BooleanPattern(_, value) when subjectType = builtins.Bool -> Ok(BoundBooleanPattern value)
            | IntegerPattern token
            | BooleanPattern(token, _) ->
                Error(diagnostic "SEM049" tree token.Range "pattern literal has the wrong type")
            | ProductPattern(typeName, syntaxFields, hasRest, range) ->
                match tryDefinition patternSubjectType with
                | None -> Error(diagnostic "SEM069" tree range "product pattern requires a product type")
                | Some definition when definition.Kind <> StructType && definition.Kind <> ViewStructType ->
                    Error(diagnostic "SEM069" tree range "product pattern requires a product type")
                | Some definition when definition.Name <> typeName.Text ->
                    Error(
                        diagnostic
                            "SEM070"
                            tree
                            typeName.Range
                            $"pattern type '{typeName.Text}' does not match '{definition.Name}'"
                    )
                | Some definition ->
                    let syntaxFields =
                        syntaxFields
                        |> List.choose (fun (name, pattern) -> name |> Option.map (fun name -> name, pattern))

                    let duplicate =
                        syntaxFields
                        |> List.groupBy (fst >> _.Text)
                        |> List.tryFind (fun (_, values) -> values.Length > 1)

                    match duplicate with
                    | Some(name, values) ->
                        Error(diagnostic "SEM071" tree (values[1] |> fst).Range $"duplicate field '{name}'")
                    | None ->
                        let byName =
                            syntaxFields
                            |> List.map (fun (name, pattern) -> name.Text, (name, pattern))
                            |> Map.ofList

                        match
                            byName
                            |> Map.toList
                            |> List.tryFind (fun (name, _) ->
                                definition.Fields |> List.exists (fun field -> field.Name = name) |> not)
                        with
                        | Some(name, (token, _)) ->
                            Error(diagnostic "SEM072" tree token.Range $"unknown field '{name}' on '{definition.Name}'")
                        | None ->
                            let missing =
                                definition.Fields
                                |> List.filter (fun field -> not (byName.ContainsKey field.Name))

                            if not hasRest && not missing.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM073"
                                        tree
                                        range
                                        $"product pattern is missing field '{missing.Head.Name}' or '..'"
                                )
                            else
                                let values =
                                    definition.Fields
                                    |> List.map (fun field ->
                                        match Map.tryFind field.Name byName with
                                        | Some(_, pattern) ->
                                            field, bindPattern (lendField field.Type) allowBindings pattern
                                        | None -> field, Ok BoundWildcard)

                                match
                                    values
                                    |> List.tryPick (fun (_, value) ->
                                        match value with
                                        | Error problem -> Some problem
                                        | Ok _ -> None)
                                with
                                | Some problem -> Error problem
                                | None ->
                                    Ok(
                                        BoundProductPattern(
                                            definition.TypeId,
                                            values
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok pattern -> Some(field.FieldId, pattern)
                                                | Error _ -> None)
                                        )
                                    )
            | CasePattern(typeName, caseName, payload, range) ->
                match tryDefinition patternSubjectType, caseName with
                | None, _ -> Error(diagnostic "SEM050" tree range "case pattern requires a sum type")
                | _, None -> Error(diagnostic "SEM051" tree range "case name is missing")
                | Some definition, Some caseName ->
                    match typeName with
                    | Some name when name.Text <> definition.Name ->
                        Error(
                            diagnostic
                                "SEM052"
                                tree
                                name.Range
                                $"pattern type '{name.Text}' does not match '{definition.Name}'"
                        )
                    | _ ->
                        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM053"
                                    tree
                                    caseName.Range
                                    $"unknown case '{caseName.Text}' on '{definition.Name}'"
                            )
                        | Some case when case.Fields.Length <> payload.Length ->
                            Error(
                                diagnostic
                                    "SEM054"
                                    tree
                                    range
                                    $"case '{case.Name}' expects {case.Fields.Length} payload patterns, found {payload.Length}"
                            )
                        | Some case ->
                            let values =
                                List.zip case.Fields payload
                                |> List.map (fun (field, pattern) ->
                                    bindPattern (lendField field.Type) allowBindings pattern)

                            match
                                values
                                |> List.tryPick (function
                                    | Error problem -> Some problem
                                    | Ok _ -> None)
                            with
                            | Some problem -> Error problem
                            | None ->
                                Ok(
                                    BoundCasePattern(
                                        definition.TypeId,
                                        case.CaseId,
                                        values
                                        |> List.choose (function
                                            | Ok value -> Some value
                                            | Error _ -> None)
                                    )
                                )

        let rec patternLocals pattern =
            match pattern with
            | BoundBinding local -> [ local ]
            | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
            | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
            | _ -> []

        let rec patternHasBinding pattern =
            match pattern with
            | BoundBinding _ -> true
            | BoundCasePattern(_, _, payload) -> payload |> List.exists patternHasBinding
            | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasBinding)
            | _ -> false

        let rec completeOwnerPattern checkCleanup allowRootCleanup subjectType pattern =
            let hasCleanup =
                match resolveCleanup subjectType with
                | Ok None -> false
                | Ok(Some _)
                | Error _ -> true

            let cleanupSafe =
                not checkCleanup
                || not hasCleanup
                || (allowRootCleanup && header.IsCleanup && header.OwnerTypeId = Some subjectType)

            match pattern with
            | BoundBinding _ -> true
            | BoundWildcard
            | BoundInt32Pattern _
            | BoundInt32RangePattern _
            | BoundBooleanPattern _ -> isCopy Set.empty subjectType
            | BoundProductPattern(_, fields) ->
                match tryDefinition subjectType with
                | Some definition when definition.Kind = StructType && not definition.Fields.IsEmpty && cleanupSafe ->
                    let byField = fields |> Map.ofList

                    byField.Count = fields.Length
                    && (definition.Fields
                        |> List.forall (fun field ->
                            match Map.tryFind field.FieldId byField with
                            | Some nested -> completeOwnerPattern checkCleanup false field.Type nested
                            | None -> isCopy Set.empty field.Type))
                | _ -> false
            | BoundCasePattern(_, caseId, payload) ->
                match tryDefinition subjectType with
                | Some definition when definition.Kind = UnionType && cleanupSafe ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.CaseId = caseId)
                    |> Option.exists (fun case ->
                        (case.Fields |> List.forall (fun field -> isCopy Set.empty field.Type))
                        || (payload.Length = case.Fields.Length
                            && List.forall2
                                (fun (field: SemanticField) nested ->
                                    completeOwnerPattern checkCleanup false field.Type nested)
                                case.Fields
                                payload))
                | _ -> false

        let consumesCompleteOwner checkCleanup subjectType pattern =
            match pattern with
            | BoundBinding _ when not (isCopy Set.empty subjectType) -> true
            | BoundProductPattern _
            | BoundCasePattern _ when not (isCopy Set.empty subjectType) ->
                completeOwnerPattern checkCleanup true subjectType pattern
            | _ -> false

        let resultShape typeId =
            tryDefinition typeId
            |> Option.bind (fun (definition: SemanticTypeDefinition) ->
                if
                    not (isResultApplication typeId)
                    || not (BuiltinProtocolIdentity.is BuiltinProtocolIdentity.Result definition.Name)
                    || definition.Kind <> UnionType
                    || not definition.Fields.IsEmpty
                    || definition.Cases.Length <> 2
                then
                    None
                else
                    match
                        definition.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                        definition.Cases |> List.tryFind (fun case -> case.Name = "Err")
                    with
                    | Some ok, Some error when ok.Fields.Length = 1 && error.Fields.Length = 1 ->
                        Some(ok, ok.Fields.Head, error, error.Fields.Head)
                    | _ -> None)

        let rec capturedFailures (expression: BoundExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | BoundCall(_, Some failureType, Some BoundCapture, arguments) -> failureType :: many arguments
            | BoundInterfaceCall(_, _, _, Some failureType, Some BoundCapture, arguments) ->
                failureType :: many arguments
            | BoundCallableCall(callable, Some failureType, Some BoundCapture, arguments) ->
                failureType :: many (callable :: arguments)
            | BoundBoxCreate(_, BoundCapture, arguments) -> builtins.AllocError :: many arguments
            | BoundListReserve(receiver, additional, BoundCapture) ->
                builtins.AllocError :: many [ receiver; additional ]
            | BoundListAdd(_, receiver, value, rejectedType, _, _, BoundCapture) ->
                rejectedType :: many [ receiver; value ]
            | BoundSmallListSet(receiver, index, value, rejectedType, _, _, BoundCapture) ->
                rejectedType :: many [ receiver; index; value ]
            | BoundFail(_, value, failureType, BoundCapture) -> failureType :: capturedFailures value
            | BoundTryResult(value, _, _, _, _, _, failureType, BoundCapture) -> failureType :: capturedFailures value
            | BoundCall(_, _, _, arguments)
            | BoundBoxCreate(_, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments)
            | BoundSumCase(_, _, arguments) -> many arguments
            | BoundCallableCall(callable, _, _, arguments) -> many (callable :: arguments)
            | BoundListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _)
            | BoundAwait operand -> capturedFailures operand
            | BoundBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> capturedFailures)
            | BoundFixedArray values -> many values
            | BoundFixedArrayRepeat(value, _) -> capturedFailures value
            | BoundMatch(subject, _, arms, _) ->
                capturedFailures subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map capturedFailures |> Option.defaultValue [])
                       @ capturedFailures arm.Value))
            | BoundCatch(_, _, handler, _) -> capturedFailures handler
            | BoundAttempt _ -> []
            | _ -> []

        let capturedFailure expression =
            match capturedFailures expression |> List.distinct with
            | [ failureType ] -> Some failureType
            | _ -> None

        let rec containsTransfer (expression: BoundExpression) =
            let any values = values |> List.exists containsTransfer

            match expression.Kind with
            | BoundTransfer _
            | BoundPass(_, Take, true, _, _) -> true
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundAwait value -> containsTransfer value
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values)
            | BoundSumCase(_, _, values) -> any values
            | BoundBinary(left, _, right) -> containsTransfer left || containsTransfer right
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
            | BoundFixedArray values -> any values
            | BoundFixedArrayRepeat(value, _) -> containsTransfer value
            | BoundMatch(subject, _, arms, _) ->
                containsTransfer subject
                || (arms
                    |> List.exists (fun arm ->
                        arm.Condition |> Option.exists containsTransfer || containsTransfer arm.Value))
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _) -> containsTransfer value
            | BoundCatch(value, _, handler, _) -> containsTransfer value || containsTransfer handler
            | _ -> false

        let rec mayExitBeforeStorage (expression: BoundExpression) =
            let any values =
                values |> List.exists mayExitBeforeStorage

            match expression.Kind with
            | BoundPanic
            | BoundTrap
            | BoundFail _
            | BoundCall _
            | BoundBoxCreate _
            | BoundInterfaceCall _ -> true
            | BoundBinary(_,
                          (BoundAdd | BoundSubtract | BoundMultiply | BoundDivide | BoundRemainder | BoundListAddReserved),
                          _) -> true
            | BoundUnary(BoundNegate, _) -> true
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _)
            | BoundAwait value -> mayExitBeforeStorage value
            | BoundBinary(left, _, right) -> mayExitBeforeStorage left || mayExitBeforeStorage right
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> mayExitBeforeStorage)
            | BoundFixedArray values -> any values
            | BoundFixedArrayRepeat(value, _) -> mayExitBeforeStorage value
            | BoundSumCase(_, _, values) -> any values
            | BoundMatch _
            | BoundCatch _
            | BoundAttempt _
            | BoundTryResult _ -> true
            | _ -> false

        let transferPrecedesExit values =
            values
            |> List.mapi (fun index value ->
                containsTransfer value
                && (values
                    |> List.mapi (fun otherIndex other -> otherIndex, other)
                    |> List.exists (fun (otherIndex, other) -> otherIndex <> index && mayExitBeforeStorage other)))
            |> List.exists id

        let rec expressionDiverges (expression: BoundExpression) =
            match expression.Kind with
            | BoundFail _
            | BoundPanic
            | BoundTrap -> true
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _)
            | BoundAwait operand -> expressionDiverges operand
            | BoundBinary(left, _, right) -> expressionDiverges left || expressionDiverges right
            | BoundCall(_, _, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments)
            | BoundSumCase(_, _, arguments) -> arguments |> List.exists expressionDiverges
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> expressionDiverges)
            | BoundFixedArray values -> values |> List.exists expressionDiverges
            | BoundFixedArrayRepeat(value, _) -> expressionDiverges value
            | BoundMatch(subject, _, arms, _) ->
                expressionDiverges subject
                || (arms |> List.forall (fun arm -> expressionDiverges arm.Value))
            | BoundCatch(value, _, handler, _) -> expressionDiverges value && expressionDiverges handler
            | BoundAttempt _
            | BoundTryResult _ -> false
            | _ -> false

        let rec bindRepeatedCallback
            (range: TextRange)
            (owner: string)
            (expectedParameters: (PassingMode * PassingMode * TypeId) list)
            (expectedResultType: TypeId option)
            (expectedFailureType: TypeId option)
            (closeEnvironment: bool)
            (repeatable: bool)
            (allowedChangeCapture: bool)
            (requireNonBlocking: bool)
            (requireSafe: bool)
            (arguments: ExpressionSyntax list)
            =
            match arguments with
            | [ ClosureExpression(captures, closureParameters, bodySyntax, closureRange) ] ->
                let closureParameterBindings =
                    if closureParameters.Length = expectedParameters.Length then
                        List.zip closureParameters expectedParameters
                        |> List.map (fun (closureParameter, (closureMode, parameterMode, parameterType)) ->
                            if closureParameter.Mode = closureMode then
                                Some(closureParameter, parameterMode, parameterType)
                            else
                                None)
                    else
                        []

                let validParameters =
                    closureParameterBindings.Length = expectedParameters.Length
                    && (closureParameterBindings |> List.forall Option.isSome)

                if not validParameters then
                    errors.Add(diagnostic "SEM227" tree closureRange $"{owner} callback has an invalid parameter")

                if validParameters then
                    let outer = locals |> Seq.map (fun pair -> pair.Key, pair.Value) |> Seq.toList

                    let outerState =
                        outer
                        |> List.map (fun (_, binding) -> binding.Id, binding.Available, binding.Retirements)

                    let seen = HashSet<string>(StringComparer.Ordinal)

                    let captureBindings =
                        captures
                        |> List.map (fun capture ->
                            match locals.TryGetValue capture.Name.Text with
                            | false, _ ->
                                Error(diagnostic "SEM010" tree capture.Range $"unknown binding '{capture.Name.Text}'")
                            | true, binding when not (seen.Add capture.Name.Text) ->
                                Error(diagnostic "SEM011" tree capture.Range "duplicate closure capture")
                            | true, _ when capture.Mode = Take && repeatable ->
                                Error(
                                    diagnostic
                                        "SEM227"
                                        tree
                                        capture.Range
                                        $"{owner} repeatable callback cannot take its environment"
                                )
                            | true, _ when capture.Mode = Change && not allowedChangeCapture ->
                                Error(
                                    diagnostic
                                        "SEM227"
                                        tree
                                        capture.Range
                                        $"{owner} func callable cannot change its environment"
                                )
                            | true, binding when capture.Mode = Change && not binding.Mutable ->
                                Error(
                                    diagnostic "SEM119" tree capture.Range "change capture requires a mutable binding"
                                )
                            | true, binding -> Ok(capture, binding))

                    match captureBindings |> List.tryFind Result.isError with
                    | Some(Error problem) -> Error problem
                    | _ when
                        closureParameterBindings
                        |> List.choose id
                        |> List.exists (fun (closureParameter, _, _) -> seen.Contains closureParameter.Name.Text)
                        ->
                        let closureParameter, _, _ =
                            closureParameterBindings
                            |> List.choose id
                            |> List.find (fun (closureParameter, _, _) -> seen.Contains closureParameter.Name.Text)

                        Error(diagnostic "SEM011" tree closureParameter.Range "duplicate closure binding")
                    | _ ->
                        let captureBindings =
                            captureBindings
                            |> List.choose (function
                                | Ok value -> Some value
                                | _ -> None)

                        let parameters = ResizeArray<BoundParameter>()
                        let arguments = ResizeArray<BoundExpression>()

                        captureBindings
                        |> List.iteri (fun index (capture, outerBinding) ->
                            let localId, next = SemanticContext.addLocal context
                            context <- next

                            locals[capture.Name.Text] <-
                                { Id = localId
                                  Type = outerBinding.Type
                                  Mutable = capture.Mode = Change
                                  Available = true
                                  Retirements = 0 }

                            parameters.Add
                                { LocalId = localId
                                  Name = capture.Name.Text
                                  Role = Ordinary
                                  Mode = capture.Mode
                                  Type = outerBinding.Type
                                  Origin = capture.Range }

                            arguments.Add
                                { Kind =
                                    BoundPass(
                                        index,
                                        capture.Mode,
                                        capture.Mode = Take,
                                        (if capture.Mode = Take then
                                             Map.tryFind outerBinding.Id armedUses
                                         else
                                             None),
                                        { Kind = BoundLocal outerBinding.Id
                                          Type = outerBinding.Type
                                          Origin = capture.Range }
                                    )
                                  Type = outerBinding.Type
                                  Origin = capture.Range })

                        let payloads =
                            closureParameterBindings
                            |> List.choose id
                            |> List.map (fun (closureParameter, parameterMode, parameterType) ->
                                let payloadLocal, next = SemanticContext.addLocal context
                                context <- next

                                locals[closureParameter.Name.Text] <-
                                    { Id = payloadLocal
                                      Type = parameterType
                                      Mutable = false
                                      Available = true
                                      Retirements = 0 }

                                closureParameter, parameterMode, parameterType, payloadLocal)

                        let previousFailureType = ambientFailureType
                        ambientFailureType <- expectedFailureType

                        let body =
                            match expectedResultType with
                            | Some resultType -> bindExpected resultType bindExpression bodySyntax
                            | None -> bindExpression bodySyntax

                        ambientFailureType <- previousFailureType

                        outerState
                        |> List.iter (fun (localId, available, retirements) ->
                            outer
                            |> List.find (fun (_, binding) -> binding.Id = localId)
                            |> snd
                            |> fun binding ->
                                binding.Available <- available
                                binding.Retirements <- retirements)

                        locals.Clear()
                        outer |> List.iter locals.Add

                        let inferSharedCaptures body =
                            let outerById =
                                outer
                                |> List.map (fun (name, binding) -> binding.Id, (name, binding))
                                |> Map.ofList

                            let modes = Dictionary<LocalId, PassingMode>()

                            let capture local mode =
                                if outerById.ContainsKey local then
                                    match modes.TryGetValue local with
                                    | true, Take -> ()
                                    | true, Change when mode <> Take -> ()
                                    | _ -> modes[local] <- mode

                            let rec visit (expression: BoundExpression) =
                                let many values = values |> List.iter visit

                                match expression.Kind with
                                | BoundLocal local -> capture local Look
                                | BoundTransfer(retires, _, { Kind = BoundLocal local }) ->
                                    capture local (if retires then Take else Look)
                                | BoundPass(_, mode, retires, _, { Kind = BoundLocal local }) ->
                                    capture local (if retires then Take else mode)
                                | BoundTransfer(_, _, value)
                                | BoundPass(_, _, _, _, value)
                                | BoundOpaquePack(_, value)
                                | BoundErasedPack(_, _, value)
                                | BoundUnary(_, value)
                                | BoundField(value, _)
                                | BoundIs(value, _, _, _) -> visit value
                                | BoundCall(_, _, _, values)
                                | BoundBoxCreate(_, _, values)
                                | BoundInterfaceCall(_, _, _, _, _, values)
                                | BoundAtomicOperation(_, values)
                                | BoundSumCase(_, _, values)
                                | BoundFixedArray values -> many values
                                | BoundCallableCall(callable, _, _, values) ->
                                    visit callable
                                    many values
                                | BoundClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> visit)
                                | BoundListReserve(receiver, capacity, _) ->
                                    visit receiver
                                    visit capacity
                                | BoundListAdd(_, receiver, value, _, _, _, _)
                                | BoundBinary(receiver, _, value) ->
                                    visit receiver
                                    visit value
                                | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                    visit receiver
                                    visit index
                                    visit value
                                | BoundProduct(_, fields) -> fields |> List.iter (snd >> visit)
                                | BoundFixedArrayRepeat(value, _) -> visit value
                                | BoundMatch(subject, _, arms, _) ->
                                    visit subject

                                    arms
                                    |> List.iter (fun arm ->
                                        arm.Condition |> Option.iter visit
                                        visit arm.Value)
                                | BoundFail(_, value, _, _)
                                | BoundAttempt(value, _, _, _, _)
                                | BoundTryResult(value, _, _, _, _, _, _, _)
                                | BoundAwait value -> visit value
                                | BoundCatch(value, _, handler, _) ->
                                    visit value
                                    visit handler
                                | _ -> ()

                            visit body

                            match modes |> Seq.tryFind (fun pair -> pair.Value <> Look) with
                            | Some pair ->
                                let name, _ = outerById[pair.Key]

                                Error(
                                    diagnostic
                                        "SEM015"
                                        tree
                                        closureRange
                                        $"binding '{name}' requires an explicit change capture"
                                )
                            | None ->
                                let replacements = ResizeArray<LocalId * LocalId>()

                                modes
                                |> Seq.sortBy (fun pair -> LocalId.value pair.Key)
                                |> Seq.iter (fun pair ->
                                    let name, binding = outerById[pair.Key]
                                    let localId, next = SemanticContext.addLocal context
                                    context <- next
                                    replacements.Add(pair.Key, localId)

                                    parameters.Add
                                        { LocalId = localId
                                          Name = name
                                          Role = Ordinary
                                          Mode = Look
                                          Type = binding.Type
                                          Origin = closureRange }

                                    arguments.Add
                                        { Kind =
                                            BoundPass(
                                                arguments.Count,
                                                Look,
                                                false,
                                                None,
                                                { Kind = BoundLocal binding.Id
                                                  Type = binding.Type
                                                  Origin = closureRange }
                                            )
                                          Type = binding.Type
                                          Origin = closureRange })

                                payloads
                                |> List.iter (fun (closureParameter, parameterMode, parameterType, payloadLocal) ->
                                    parameters.Add
                                        { LocalId = payloadLocal
                                          Name = closureParameter.Name.Text
                                          Role = Ordinary
                                          Mode = parameterMode
                                          Type = parameterType
                                          Origin = closureParameter.Range })

                                let replacements = replacements |> Seq.toList |> Map.ofList

                                let local value =
                                    Map.tryFind value replacements |> Option.defaultValue value

                                let rec rewrite (expression: BoundExpression) =
                                    let many values = values |> List.map rewrite

                                    let kind =
                                        match expression.Kind with
                                        | BoundLocal value -> BoundLocal(local value)
                                        | BoundTransfer(retires, cleanup, value) ->
                                            BoundTransfer(retires, cleanup, rewrite value)
                                        | BoundPass(index, mode, retires, cleanup, value) ->
                                            BoundPass(index, mode, retires, cleanup, rewrite value)
                                        | BoundCall(target, failureType, failure, values) ->
                                            BoundCall(target, failureType, failure, many values)
                                        | BoundCallableCall(callable, failureType, failure, values) ->
                                            BoundCallableCall(rewrite callable, failureType, failure, many values)
                                        | BoundClosedThunk(target, captures, resultType, failureType) ->
                                            BoundClosedThunk(
                                                target,
                                                captures |> List.map (fun (field, value) -> field, rewrite value),
                                                resultType,
                                                failureType
                                            )
                                        | BoundBoxCreate(payload, failure, values) ->
                                            BoundBoxCreate(payload, failure, many values)
                                        | BoundListReserve(receiver, capacity, failure) ->
                                            BoundListReserve(rewrite receiver, rewrite capacity, failure)
                                        | BoundListAdd(reserved,
                                                       receiver,
                                                       value,
                                                       rejected,
                                                       valueField,
                                                       errorField,
                                                       failure) ->
                                            BoundListAdd(
                                                reserved,
                                                rewrite receiver,
                                                rewrite value,
                                                rejected,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                        | BoundSmallListSet(receiver,
                                                            index,
                                                            value,
                                                            rejected,
                                                            valueField,
                                                            errorField,
                                                            failure) ->
                                            BoundSmallListSet(
                                                rewrite receiver,
                                                rewrite index,
                                                rewrite value,
                                                rejected,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                        | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, values) ->
                                            BoundInterfaceCall(
                                                subject,
                                                interfaceId,
                                                target,
                                                failureType,
                                                failure,
                                                many values
                                            )
                                        | BoundOpaquePack(implementer, value) ->
                                            BoundOpaquePack(implementer, rewrite value)
                                        | BoundErasedPack(implementer, interfaceId, value) ->
                                            BoundErasedPack(implementer, interfaceId, rewrite value)
                                        | BoundUnary(operation, value) -> BoundUnary(operation, rewrite value)
                                        | BoundBinary(left, operation, right) ->
                                            BoundBinary(rewrite left, operation, rewrite right)
                                        | BoundAtomicOperation(operation, values) ->
                                            BoundAtomicOperation(operation, many values)
                                        | BoundProduct(typeId, fields) ->
                                            BoundProduct(
                                                typeId,
                                                fields |> List.map (fun (field, value) -> field, rewrite value)
                                            )
                                        | BoundFixedArray values -> BoundFixedArray(many values)
                                        | BoundFixedArrayRepeat(value, length) ->
                                            BoundFixedArrayRepeat(rewrite value, length)
                                        | BoundField(value, field) -> BoundField(rewrite value, field)
                                        | BoundSumCase(typeId, caseId, values) ->
                                            BoundSumCase(typeId, caseId, many values)
                                        | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                                            BoundMatch(
                                                rewrite subject,
                                                local subjectLocal,
                                                arms
                                                |> List.map (fun arm ->
                                                    { arm with
                                                        Condition = arm.Condition |> Option.map rewrite
                                                        Value = rewrite arm.Value }),
                                                local resultLocal
                                            )
                                        | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                                            BoundIs(rewrite subject, local subjectLocal, pattern, local resultLocal)
                                        | BoundFail(errorLocal, value, failureType, failure) ->
                                            BoundFail(local errorLocal, rewrite value, failureType, failure)
                                        | BoundCatch(value, errorLocal, handler, resultLocal) ->
                                            BoundCatch(
                                                rewrite value,
                                                local errorLocal,
                                                rewrite handler,
                                                local resultLocal
                                            )
                                        | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                                            BoundAttempt(
                                                rewrite value,
                                                okCase,
                                                errorCase,
                                                local resultLocal,
                                                local errorLocal
                                            )
                                        | BoundTryResult(value,
                                                         okCase,
                                                         okField,
                                                         errorCase,
                                                         errorField,
                                                         resultLocal,
                                                         failureType,
                                                         failure) ->
                                            BoundTryResult(
                                                rewrite value,
                                                okCase,
                                                okField,
                                                errorCase,
                                                errorField,
                                                local resultLocal,
                                                failureType,
                                                failure
                                            )
                                        | other -> other

                                    { expression with Kind = kind }

                                Ok(rewrite body)

                        body
                        |> Result.bind inferSharedCaptures
                        |> Result.bind (fun body ->
                            if not repeatable then
                                captureBindings
                                |> List.iter (fun (capture, binding) ->
                                    if capture.Mode = Take then
                                        binding.Available <- false
                                        binding.Retirements <- binding.Retirements + 1
                                        armedUses <- Map.remove binding.Id armedUses)

                            let functionId, bodyId = allocateFunctionBody ()
                            let returnLocal, next = SemanticContext.addLocal context
                            context <- next
                            let parameters = parameters |> Seq.toList
                            let resultType = body.Type

                            let thunk =
                                { FunctionId = functionId
                                  BodyId = bodyId
                                  Name = $"closure_at_{closureRange.Start}"
                                  Exported = false
                                  CExported = false
                                  UnsafeCallerObligation = false
                                  ConcurrencyPrimitive = None
                                  RuntimeLinkRole = None
                                  CompilerPrimitive = None
                                  OwnerTypeId = None
                                  ConformanceId = None
                                  HasReceiver = false
                                  IsCleanup = false
                                  Pure = false
                                  NoAlloc = false
                                  NonBlocking = requireNonBlocking
                                  ActualExecution = Direct
                                  PublishedExecution = Direct
                                  Relations = RelationDescriptor.independent
                                  AccessSummary = AccessSummary.independent
                                  Parameters = parameters
                                  TakeFailureDispositions = []
                                  ResultType = resultType
                                  FailureType = expectedFailureType
                                  Body =
                                    { ResultType = resultType
                                      FailureType = expectedFailureType
                                      Parameters = parameters
                                      Statements = [ BoundReturn(returnLocal, body, closureRange) ] }
                                  Origin = closureRange }

                            let thunkHeader =
                                { header with
                                    FunctionId = functionId
                                    BodyId = bodyId
                                    Name = $"closure_at_{closureRange.Start}"
                                    Exported = false
                                    OwnerTypeId = None
                                    ConformanceId = None
                                    HasReceiver = false
                                    IsCleanup = false
                                    ParameterNames = parameters |> List.map _.Name
                                    ParameterRoles = parameters |> List.map _.Role
                                    ParameterModes = parameters |> List.map _.Mode
                                    ParameterTypes = parameters |> List.map _.Type
                                    ResultType = resultType
                                    FailureType = expectedFailureType
                                    ExecutionCeiling = Inferred }

                            deferredThunks.Add(thunk, header.GenericParameters, thunkHeader)

                            if closeEnvironment then
                                let captures =
                                    parameters
                                    |> List.take arguments.Count
                                    |> List.map (fun parameter -> parameter.Mode, parameter.Type, parameter.Origin)

                                if
                                    activeGenerativeDomains
                                    |> Seq.exists (fun domain ->
                                        captures
                                        |> List.exists (fun (_, captureType, _) ->
                                            containsTypeIdentity domain captureType))
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM309"
                                            tree
                                            closureRange
                                            "generative domain cannot escape in a captured callable environment"
                                    )

                                let environmentType, fields =
                                    allocateClosureEnvironment closureRange header.GenericParameters captures

                                Ok
                                    { Kind =
                                        BoundClosedThunk(
                                            functionId,
                                            List.zip fields (arguments |> Seq.toList),
                                            resultType,
                                            expectedFailureType
                                        )
                                      Type = environmentType
                                      Origin = closureRange }
                            else
                                Ok
                                    { Kind = BoundCall(functionId, expectedFailureType, None, arguments |> Seq.toList)
                                      Type = resultType
                                      Origin = closureRange })
                else
                    Error(diagnostic "SEM227" tree closureRange $"{owner} callback has an invalid parameter")
            | [ consumer ] ->
                resolveFunctionExpression consumer
                |> Result.bind (fun target ->
                    let effects = bindEffectNames target.Syntax.Effects

                    match expectedResultType with
                    | Some resultType when
                        target.OwnerTypeId.IsNone
                        && target.GenericParameters.IsEmpty
                        && target.ParameterRoles = List.replicate expectedParameters.Length Ordinary
                        && target.ParameterModes = (expectedParameters |> List.map (fun (mode, _, _) -> mode))
                        && target.ParameterTypes = (expectedParameters |> List.map (fun (_, _, typeId) -> typeId))
                        && target.ResultType = resultType
                        && target.FailureType = expectedFailureType
                        && (not requireNonBlocking || effects.Contains "nonblocking")
                        && (not requireSafe || (effects.Contains "no_panic" && effects.Contains "no_trap"))
                        ->
                        Ok
                            { Kind = BoundCall(target.FunctionId, None, None, [])
                              Type = resultType
                              Origin = range }
                    | _ ->
                        Error(diagnostic "SEM227" tree range $"{owner} callback has an invalid signature or effects"))
            | _ -> Error(diagnostic "SEM018" tree range $"{owner} expects one callback")

        and bindSmallListDrain range payloadType receiver arguments =
            bindRepeatedCallback
                range
                "SmallList.Drain"
                [ Take, Take, payloadType ]
                (Some builtins.Unit)
                None
                false
                true
                true
                false
                true
                arguments
            |> Result.map (fun callback ->
                { Kind = BoundBinary(receiver, BoundSmallListDrain, callback)
                  Type = builtins.Unit
                  Origin = range })

        and bindExpression (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
            let range = expressionRange syntax

            let rec mutableSyntax =
                function
                | NameExpression name when locals.ContainsKey name.Text -> locals[name.Text].Mutable
                | MemberExpression(receiver, Some _, _) -> mutableSyntax receiver
                | _ -> false

            let binary (leftSyntax: ExpressionSyntax) operator (rightSyntax: ExpressionSyntax) =
                let isInteger typeId =
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize

                let integerValueType typeId =
                    if isInteger typeId then
                        Some typeId
                    else
                        match tryDefinition typeId with
                        | Some { Kind = ViewType payload } when isCopy Set.empty payload && isInteger payload ->
                            Some payload
                        | _ -> None

                let readCopyView (value: BoundExpression) =
                    match tryDefinition value.Type with
                    | Some { Kind = ViewType payload } when isCopy Set.empty payload ->
                        { Kind = BoundUnary(BoundViewRead, value)
                          Type = payload
                          Origin = value.Origin }
                    | _ -> value

                let left, right =
                    match expectedType with
                    | Some expected when isInteger expected ->
                        bindExpected expected bindExpression leftSyntax,
                        bindExpected expected bindExpression rightSyntax
                    | _ ->
                        match leftSyntax with
                        | IntegerExpression _ ->
                            let right = bindWithoutExpected bindExpression rightSyntax

                            match right with
                            | Ok value ->
                                match integerValueType value.Type with
                                | Some typeId -> bindExpected typeId bindExpression leftSyntax, right
                                | None -> bindWithoutExpected bindExpression leftSyntax, right
                            | _ -> bindWithoutExpected bindExpression leftSyntax, right
                        | _ ->
                            let left = bindWithoutExpected bindExpression leftSyntax

                            match left with
                            | Ok value ->
                                match integerValueType value.Type with
                                | Some typeId -> left, bindExpected typeId bindExpression rightSyntax
                                | None -> left, bindWithoutExpected bindExpression rightSyntax
                            | _ -> left, bindWithoutExpected bindExpression rightSyntax

                let left = left |> Result.map readCopyView
                let right = right |> Result.map readCopyView

                let left, right =
                    match left, right with
                    | Ok left, Ok right when left.Type <> right.Type ->
                        match left.Kind, right.Kind with
                        | (BoundFail _ | BoundPanic | BoundTrap), _ -> Ok { left with Type = right.Type }, Ok right
                        | _, (BoundFail _ | BoundPanic | BoundTrap) -> Ok left, Ok { right with Type = left.Type }
                        | _ -> Ok left, Ok right
                    | _ -> left, right

                match left, right with
                | Ok left, Ok right when left.Type = right.Type ->
                    let arithmetic =
                        match operator with
                        | Add -> Some BoundAdd
                        | Subtract -> Some BoundSubtract
                        | Multiply -> Some BoundMultiply
                        | Divide -> Some BoundDivide
                        | Remainder -> Some BoundRemainder
                        | _ -> None

                    let comparison =
                        match operator with
                        | EqualTo -> Some BoundEqual
                        | NotEqualTo -> Some BoundNotEqual
                        | LessThan -> Some BoundLess
                        | LessThanOrEqual -> Some BoundLessEqual
                        | GreaterThan -> Some BoundGreater
                        | GreaterThanOrEqual -> Some BoundGreaterEqual
                        | _ -> None

                    match arithmetic, comparison with
                    | Some operation, _ when isInteger left.Type ->
                        Ok
                            { Kind = BoundBinary(left, operation, right)
                              Type = left.Type
                              Origin = range }
                    | _, Some operation when isInteger left.Type || left.Type = builtins.Bool ->
                        Ok
                            { Kind = BoundBinary(left, operation, right)
                              Type = builtins.Bool
                              Origin = range }
                    | _ -> Error(diagnostic "SEM013" tree range "operator is not defined for these operands")
                | Ok _, Ok _ -> Error(diagnostic "SEM014" tree range "operator operands must have the same type")
                | Error problem, _
                | _, Error problem -> Error problem

            let bindSumCase (definition: SemanticTypeDefinition) (caseName: Token) (arguments: ExpressionSyntax list) =
                match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                | None ->
                    Error(
                        diagnostic "SEM056" tree caseName.Range $"unknown case '{caseName.Text}' on '{definition.Name}'"
                    )
                | Some case when case.Fields.Length <> arguments.Length ->
                    Error(
                        diagnostic
                            "SEM057"
                            tree
                            range
                            $"case '{case.Name}' expects {case.Fields.Length} arguments, found {arguments.Length}"
                    )
                | Some case ->
                    let values =
                        List.zip case.Fields arguments
                        |> List.map (fun (field, argument) -> bindTransfer field.Type argument)

                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        let values =
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)

                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    tree
                                    range
                                    "owning aggregate transfer must follow every operation that can exit"
                            )
                        else
                            match
                                List.zip case.Fields values
                                |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                            with
                            | Some(field, _) ->
                                Error(diagnostic "SEM058" tree range $"payload '{field.Name}' has the wrong type")
                            | None ->
                                Ok
                                    { Kind = BoundSumCase(definition.TypeId, case.CaseId, values)
                                      Type = definition.TypeId
                                      Origin = range }

            let bindEmptyCase typeExpression (caseName: Token) =
                match resolveTypeExpression typeExpression with
                | Error problem -> Error problem
                | Ok typeId ->
                    match tryDefinition typeId with
                    | None -> Error(diagnostic "SEM055" tree range "case selection requires a sum type")
                    | Some definition ->
                        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                        | Some case when case.Fields.IsEmpty ->
                            Ok
                                { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                                  Type = definition.TypeId
                                  Origin = range }
                        | Some case ->
                            Error(diagnostic "SEM060" tree range $"case '{case.Name}' requires payload arguments")
                        | None ->
                            Error(
                                diagnostic
                                    "SEM056"
                                    tree
                                    caseName.Range
                                    $"unknown case '{caseName.Text}' on '{definition.Name}'"
                            )

            let bindArguments
                (name: Token)
                (parameterNames: string list)
                (parameterRoles: ParameterRole list)
                (parameterModes: PassingMode list)
                (parameterTypes: TypeId list)
                (arguments: ExpressionSyntax list)
                =
                let slots = Array.create parameterTypes.Length None
                let resolved = ResizeArray<int * ExpressionSyntax>()
                let mutable positional = 0
                let mutable labeled = false
                let mutable argumentProblem: Diagnostic option = None

                let setSlot index value labelRange =
                    if slots[index].IsSome then
                        argumentProblem <- Some(diagnostic "SEM142" tree labelRange "duplicate call argument")
                    else
                        slots[index] <- Some value
                        resolved.Add(index, value)

                for argument in arguments do
                    if argumentProblem.IsNone then
                        match argument with
                        | LabeledExpression(label, value, _) ->
                            labeled <- true

                            let matchesLabel index =
                                if label.Text = "in" then
                                    parameterRoles[index] = StorageDestination
                                elif label.Text = "into" then
                                    parameterModes[index] = Change
                                else
                                    parameterNames[index] = label.Text
                                    && parameterRoles[index] <> StorageDestination

                            let candidates =
                                [ 0 .. parameterTypes.Length - 1 ]
                                |> List.filter (fun index -> slots[index].IsNone && matchesLabel index)

                            match candidates with
                            | [ index ] -> setSlot index value label.Range
                            | [] ->
                                argumentProblem <-
                                    Some(diagnostic "SEM141" tree label.Range $"unknown argument label '{label.Text}:'")
                            | _ ->
                                argumentProblem <-
                                    Some(
                                        diagnostic "SEM143" tree label.Range $"ambiguous argument label '{label.Text}:'"
                                    )
                        | value when labeled ->
                            argumentProblem <-
                                Some(
                                    diagnostic
                                        "SEM141"
                                        tree
                                        (expressionRange value)
                                        "positional argument follows a label"
                                )
                        | value ->
                            while positional < slots.Length
                                  && (slots[positional].IsSome || parameterRoles[positional] <> Ordinary) do
                                positional <- positional + 1

                            if positional = slots.Length then
                                argumentProblem <-
                                    Some(diagnostic "SEM018" tree range $"too many arguments to '{name.Text}'")
                            else
                                setSlot positional value (expressionRange value)
                                positional <- positional + 1

                match argumentProblem with
                | Some problem -> Error problem
                | None when
                    slots
                    |> Array.mapi (fun index value -> value.IsNone && parameterRoles[index] = Ordinary)
                    |> Array.exists id
                    ->
                    Error(
                        diagnostic
                            "SEM018"
                            tree
                            range
                            $"function '{name.Text}' expects {parameterTypes.Length} arguments, found {resolved.Count}"
                    )
                | None ->
                    let seen =
                        Dictionary<string, ResizeArray<string list * PassingMode * bool * bool>>(StringComparer.Ordinal)

                    let passing syntax =
                        match syntax with
                        | PassingExpression(mode, operand, _) -> Some mode, operand
                        | _ -> None, syntax

                    let rec rootLocal syntax =
                        match syntax with
                        | NameExpression token -> Some token
                        | MemberExpression(receiver, _, _) -> rootLocal receiver
                        | _ -> None

                    let rec localPlace syntax =
                        match syntax with
                        | NameExpression token -> Some(token, [])
                        | MemberExpression(receiver, Some field, _) ->
                            localPlace receiver
                            |> Option.map (fun (root, path) -> root, path @ [ field.Text ])
                        | _ -> None

                    let rec prefix left right =
                        match left, right with
                        | [], _ -> true
                        | _, [] -> false
                        | leftHead :: leftTail, rightHead :: rightTail when leftHead = rightHead ->
                            prefix leftTail rightTail
                        | _ -> false

                    let overlaps left right = prefix left right || prefix right left

                    let wholeOwnerFieldRoot syntax =
                        match syntax with
                        | MemberExpression(NameExpression root, Some field, _) ->
                            match locals.TryGetValue root.Text with
                            | true, local ->
                                tryDefinition local.Type
                                |> Option.bind (fun definition ->
                                    definition.Fields
                                    |> List.tryFind (fun owned -> owned.Name = field.Text)
                                    |> Option.filter (fun owned ->
                                        definition.Fields
                                        |> List.filter (fun candidate -> candidate.FieldId <> owned.FieldId)
                                        |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                                    |> Option.map (fun _ -> root))
                            | _ -> None
                        | _ -> None

                    let bindArgument index expectedMode expectedType syntax =
                        let suppliedMode, operand = passing syntax

                        let bind mode retires =
                            (match tryDefinition expectedType with
                             | Some { Kind = ErasedInterfaceType _ } ->
                                 match operand with
                                 | NameExpression _ ->
                                     bindExpression operand
                                     |> Result.bind (fun value ->
                                         if value.Type = expectedType then
                                             Ok value
                                         else
                                             bindErasedArgument expectedType value)
                                 | _ ->
                                     Error(
                                         diagnostic
                                             "SEM194"
                                             tree
                                             (expressionRange operand)
                                             "scoped erased dispatch requires a stable local value"
                                     )
                             | Some { Kind = CallableType _ } -> bindExpected expectedType bindExpression operand
                             | _ when containsInferenceType inferenceTypes expectedType ->
                                 bindWithoutExpected bindExpression operand
                             | _ -> bindExpected expectedType bindExpression operand)
                            |> Result.bind (fun value ->
                                let value =
                                    match mode, tryDefinition value.Type with
                                    | Look, Some { Kind = ViewType payload } when payload = expectedType ->
                                        { Kind = BoundUnary(BoundViewRead, value)
                                          Type = expectedType
                                          Origin = value.Origin }
                                    | _ -> value

                                let value =
                                    if value.Type <> expectedType && callableTypeSatisfies expectedType value.Type then
                                        { value with Type = expectedType }
                                    else
                                        value

                                if
                                    value.Type <> expectedType
                                    && not (
                                        parameterRoles[index] = StorageDestination
                                        && isAllocatorType Set.empty value.Type
                                        && isAllocatorType Set.empty expectedType
                                    )
                                    && not (containsInferenceType inferenceTypes expectedType)
                                then
                                    Error(
                                        diagnostic
                                            "SEM019"
                                            tree
                                            range
                                            $"argument {index + 1} to '{name.Text}' has the wrong type"
                                    )
                                else
                                    let disarm =
                                        if retires then
                                            rootLocal operand
                                            |> Option.bind (fun token ->
                                                match locals.TryGetValue token.Text with
                                                | true, local -> Map.tryFind local.Id armedUses
                                                | _ -> None)
                                        else
                                            None

                                    Ok
                                        { Kind = BoundPass(index, mode, retires, disarm, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax })

                        match expectedMode, suppliedMode with
                        | Look, None -> bind Look false
                        | Look, Some _ ->
                            Error(
                                diagnostic "SEM121" tree (expressionRange syntax) "Look argument has a passing marker"
                            )
                        | Change, Some Change ->
                            match operand with
                            | ClosureExpression _ when
                                tryDefinition expectedType
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | CallableType contract -> contract.Scoped
                                    | _ -> false)
                                ->
                                bind Change false
                            | NameExpression token ->
                                match locals.TryGetValue token.Text with
                                | true, local when local.Available && local.Mutable -> bind Change false
                                | true, local when not local.Available ->
                                    Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                                | true, _ ->
                                    Error(
                                        diagnostic
                                            "SEM122"
                                            tree
                                            token.Range
                                            $"change requires mutable binding '{token.Text}'"
                                    )
                                | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                            | MemberExpression _ ->
                                match rootLocal operand with
                                | Some token ->
                                    match locals.TryGetValue token.Text with
                                    | true, local when local.Available && local.Mutable -> bind Change false
                                    | true, local when not local.Available ->
                                        Error(
                                            diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired"
                                        )
                                    | true, _ ->
                                        Error(
                                            diagnostic
                                                "SEM122"
                                                tree
                                                token.Range
                                                $"change requires mutable binding '{token.Text}'"
                                        )
                                    | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM122"
                                            tree
                                            (expressionRange operand)
                                            "change requires a mutable local binding"
                                    )
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM122"
                                        tree
                                        (expressionRange operand)
                                        "change requires a mutable local binding"
                                )
                        | Change, None when
                            tryDefinition expectedType
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | CallableType contract -> contract.Scoped
                                | _ -> false)
                            ->
                            bind Change false
                        | Change, _ ->
                            Error(
                                diagnostic
                                    "SEM119"
                                    tree
                                    (expressionRange syntax)
                                    $"argument {index + 1} to '{name.Text}' requires 'change'"
                            )
                        | Take, Some Change ->
                            Error(diagnostic "SEM121" tree (expressionRange syntax) "Take argument uses 'change'")
                        | Take, Some Take ->
                            match operand with
                            | NameExpression token when
                                locals.TryGetValue token.Text
                                |> function
                                    | true, local -> deferredLocals.Contains local.Id
                                    | _ -> false
                                ->
                                Error(
                                    diagnostic
                                        "SEM155"
                                        tree
                                        token.Range
                                        $"binding '{token.Text}' is required by an active defer"
                                )
                            | MemberExpression _ ->
                                match wholeOwnerFieldRoot operand with
                                | Some token ->
                                    let local = locals[token.Text]

                                    if deferredLocals.Contains local.Id then
                                        Error(
                                            diagnostic
                                                "SEM155"
                                                tree
                                                token.Range
                                                $"binding '{token.Text}' is required by an active defer"
                                        )
                                    elif not local.Available then
                                        Error(
                                            diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired"
                                        )
                                    else
                                        bind Take true
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM124"
                                            tree
                                            (expressionRange operand)
                                            "field transfer requires consuming its single-field owner"
                                    )
                            | _ ->
                                bind
                                    Take
                                    (match operand with
                                     | NameExpression _ -> true
                                     | _ -> false)
                            |> Result.map (fun value ->
                                match rootLocal operand with
                                | Some token ->
                                    let local = locals[token.Text]
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses
                                | _ -> ()

                                value)
                        | Take, None ->
                            match operand with
                            | MemberExpression _ ->
                                Error(
                                    diagnostic
                                        "SEM124"
                                        tree
                                        (expressionRange operand)
                                        "field transfer requires Phase 3 place analysis"
                                )
                            | NameExpression token ->
                                match locals.TryGetValue token.Text with
                                | true, local when not local.Available ->
                                    Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                                | true, local when not (isCopy Set.empty local.Type) ->
                                    Error(
                                        diagnostic
                                            "SEM120"
                                            tree
                                            token.Range
                                            $"Take argument '{token.Text}' requires explicit 'take'"
                                    )
                                | _ -> bind Take false
                            | _ -> bind Take false
                        | _, Some Look -> Error(diagnostic "SEM121" tree (expressionRange syntax) "invalid Look marker")

                    let boundValues = ResizeArray<BoundExpression>()

                    let rec bindImplicit index =
                        if index = slots.Length then
                            Ok(boundValues |> Seq.toList)
                        elif slots[index].IsSome then
                            bindImplicit (index + 1)
                        else
                            let role = parameterRoles[index]

                            let typed =
                                parameters
                                |> List.filter (fun parameter ->
                                    parameter.Role = role
                                    && (parameter.Type = parameterTypes[index]
                                        || (role = StorageDestination
                                            && isAllocatorType Set.empty parameter.Type
                                            && isAllocatorType Set.empty parameterTypes[index])))

                            let candidates =
                                typed
                                |> List.filter (fun parameter ->
                                    locals[parameter.Name].Available
                                    && (match seen.TryGetValue parameter.Name with
                                        | true, accesses ->
                                            accesses
                                            |> Seq.exists (fun (_, mode, retires, _) -> mode = Change || retires)
                                            |> not
                                        | _ -> true))

                            let missingMessage =
                                if role = StorageDestination then
                                    $"missing StorageDestination argument 'in: {parameterNames[index]}'"
                                else
                                    $"missing lexical using argument '{parameterNames[index]}'"

                            let unavailableMessage =
                                if role = StorageDestination then
                                    $"forwarded StorageDestination '{parameterNames[index]}' is not passable"
                                else
                                    $"lexical using argument '{parameterNames[index]}' is not passable"

                            let ambiguousMessage =
                                if role = StorageDestination then
                                    $"ambiguous StorageDestination forwarding for '{parameterNames[index]}'"
                                else
                                    $"ambiguous lexical using argument '{parameterNames[index]}'"

                            match typed, candidates with
                            | [], _ -> Error(diagnostic "SEM144" tree range missingMessage)
                            | _, [] -> Error(diagnostic "SEM147" tree range unavailableMessage)
                            | _, [ candidate ] ->
                                let token =
                                    { Kind = Identifier
                                      Text = candidate.Name
                                      Range = candidate.Origin }

                                bindArgument index parameterModes[index] parameterTypes[index] (NameExpression token)
                                |> Result.bind (fun bound ->
                                    boundValues.Add bound
                                    bindImplicit (index + 1))
                            | _ -> Error(diagnostic "SEM145" tree range ambiguousMessage)

                    let rec bindAll values =
                        match values with
                        | [] -> bindImplicit 0
                        | (index, value) :: remaining ->
                            let mode = parameterModes[index]
                            let type' = parameterTypes[index]
                            let suppliedMode, operand = passing value
                            let retires = mode = Take && suppliedMode = Some Take

                            let conflict =
                                match localPlace operand with
                                | Some(token, path) ->
                                    match seen.TryGetValue token.Text with
                                    | true, accesses ->
                                        accesses
                                        |> Seq.tryPick
                                            (fun (previousPath, previousMode, previousRetires, previousCopy) ->
                                                if
                                                    overlaps previousPath path
                                                    && (previousMode = Change
                                                        || previousRetires
                                                        || ((mode = Change || retires) && not previousCopy))
                                                then
                                                    Some token
                                                else
                                                    None)
                                    | _ -> None
                                | _ -> None

                            match conflict with
                            | Some token ->
                                Error(
                                    diagnostic
                                        "SEM125"
                                        tree
                                        token.Range
                                        $"conflicting call authority for binding '{token.Text}'"
                                )
                            | None ->
                                bindArgument index mode type' value
                                |> Result.bind (fun bound ->
                                    boundValues.Add bound

                                    match localPlace operand with
                                    | Some(token, path) ->
                                        let copy = isCopy Set.empty type'

                                        let accesses =
                                            match seen.TryGetValue token.Text with
                                            | true, accesses -> accesses
                                            | _ ->
                                                let accesses = ResizeArray()
                                                seen[token.Text] <- accesses
                                                accesses

                                        accesses.Add(path, mode, retires, copy)
                                    | _ -> ()

                                    bindAll remaining)

                    bindAll (resolved |> Seq.toList)
                    |> Result.bind (fun values ->
                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    tree
                                    range
                                    "owning call transfer must follow every argument that can exit"
                            )
                        else
                            Ok values)

            let bindAtomicMethod receiver (methodName: Token) arguments payloadType =
                let operation = methodName.Text

                let orderType name =
                    match resolveNamedType name with
                    | Some typeId -> Ok typeId
                    | None -> Error(diagnostic "SEM302" tree range $"Atomic.{operation} requires Std.Sync.{name}")

                let orderName (value: BoundExpression) =
                    let value =
                        match value.Kind with
                        | BoundPass(_, _, _, _, passed) -> passed
                        | _ -> value

                    match value.Kind, tryDefinition value.Type with
                    | BoundSumCase(_, caseId, []), Some definition ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId)
                        |> Option.map _.Name
                    | _ -> None

                let validComparison success failure =
                    match success, failure with
                    | "Relaxed", "Relaxed"
                    | "Acquire", ("Relaxed" | "Acquire")
                    | "Release", "Relaxed"
                    | "AcqRel", ("Relaxed" | "Acquire")
                    | "SeqCst", ("Relaxed" | "Acquire" | "SeqCst") -> true
                    | _ -> false

                let bindAtomic names types atomicOperation resultType =
                    bindArguments
                        methodName
                        names
                        (List.replicate names.Length Ordinary)
                        (List.replicate names.Length Look)
                        types
                        arguments
                    |> Result.bind (fun values ->
                        let validOrders =
                            match atomicOperation, values with
                            | (AtomicCompareExchange | AtomicCompareExchangeWeak), [ _; _; success; failure ] ->
                                match orderName success, orderName failure with
                                | Some success, Some failure -> validComparison success failure
                                | _ -> false
                            | _ -> true

                        if validOrders then
                            Ok
                                { Kind = BoundAtomicOperation(atomicOperation, receiver :: values)
                                  Type = resultType
                                  Origin = range }
                        else
                            Error(diagnostic "SEM304" tree range "Atomic compare-exchange order pair is invalid"))

                match operation with
                | "Load" ->
                    orderType "LoadOrder"
                    |> Result.bind (fun order -> bindAtomic [ "order" ] [ order ] AtomicLoad payloadType)
                | "Store" ->
                    orderType "StoreOrder"
                    |> Result.bind (fun order ->
                        bindAtomic [ "value"; "order" ] [ payloadType; order ] AtomicStore builtins.Unit)
                | "Exchange" ->
                    orderType "RmwOrder"
                    |> Result.bind (fun order ->
                        bindAtomic [ "value"; "order" ] [ payloadType; order ] AtomicExchange payloadType)
                | "FetchAdd" when payloadType = builtins.Bool ->
                    Error(diagnostic "SEM303" tree range "Atomic.FetchAdd requires the sealed AtomicInteger domain")
                | "FetchAdd" ->
                    orderType "RmwOrder"
                    |> Result.bind (fun order ->
                        bindAtomic [ "value"; "order" ] [ payloadType; order ] AtomicFetchAdd payloadType)
                | ("CompareExchange" | "CompareExchangeWeak") as comparison ->
                    orderType "RmwOrder"
                    |> Result.bind (fun successOrder ->
                        orderType "CompareFailureOrder"
                        |> Result.bind (fun failureOrder ->
                            let resultName =
                                if comparison = "CompareExchange" then
                                    "CompareExchange"
                                else
                                    "WeakCompareExchange"

                            match requestNamedApplication resultName payloadType with
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM302"
                                        tree
                                        range
                                        $"Atomic.{comparison} requires Std.Sync.{resultName}[T]"
                                )
                            | Some resultType ->
                                bindAtomic
                                    [ "expected"; "desired"; "success"; "failure" ]
                                    [ payloadType; payloadType; successOrder; failureOrder ]
                                    (if comparison = "CompareExchange" then
                                         AtomicCompareExchange
                                     else
                                         AtomicCompareExchangeWeak)
                                    resultType))
                | _ -> Error(diagnostic "SEM039" tree methodName.Range "Atomic has no such function")

            let bindCallValues (name: Token) (target: FunctionHeader) values =
                match target.FailureType with
                | None ->
                    Ok
                        { Kind = BoundCall(target.FunctionId, None, None, values)
                          Type = target.ResultType
                          Origin = range }
                | Some failureType when captureFailure ->
                    Ok
                        { Kind = BoundCall(target.FunctionId, Some failureType, Some BoundCapture, values)
                          Type = target.ResultType
                          Origin = range }
                | Some failureType ->
                    match ambientFailureType with
                    | None ->
                        Error(
                            diagnostic
                                "SEM127"
                                tree
                                range
                                $"call to failing function '{name.Text}' requires catch or attempt"
                        )
                    | Some ambient ->
                        resolveFailureConversion failureType ambient range
                        |> Result.map (fun conversion ->
                            validateMustDropExit true range

                            { Kind =
                                BoundCall(target.FunctionId, Some failureType, Some(BoundPropagate conversion), values)
                              Type = target.ResultType
                              Origin = range })

            let bindCall (name: Token) (target: FunctionHeader) arguments =
                let unsafeCallable =
                    target.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "unsafe")

                if unsafeCallable && activeUnsafeReason.IsNone then
                    Error(
                        diagnostic
                            "SEM240"
                            tree
                            range
                            $"call to unsafe function '{name.Text}' requires a reasoned unsafe block"
                    )
                else
                    match activeUnsafeReason, unsafeCategory target.FunctionId with
                    | Some reason, Some category ->
                        recordUnsafeOperation
                            { Category = category
                              Reason = reason
                              EnclosingDeclaration = header.Name
                              Authority = Some "RawFfi"
                              Origin = range }
                    | _ -> ()

                    bindArguments
                        name
                        target.ParameterNames
                        target.ParameterRoles
                        target.ParameterModes
                        target.ParameterTypes
                        arguments
                    |> Result.bind (bindCallValues name target)

            let bindInferredCall
                (name: Token)
                (target: FunctionHeader)
                (explicitArguments: TypeId option list)
                (explicitRange: TextRange option)
                arguments
                =
                let expectedResult = expectedType
                let previous = inferenceTypes

                let explicitArguments =
                    match target.GenerativeParameter with
                    | None -> Ok explicitArguments
                    | Some parameter ->
                        let index =
                            target.GenericParameters
                            |> List.findIndex (fun candidate -> candidate.TypeId = parameter)

                        if explicitArguments[index].IsSome then
                            Error(
                                diagnostic
                                    "SEM309"
                                    tree
                                    (explicitRange |> Option.defaultValue range)
                                    $"generative parameter '{target.GenericParameters[index].Name}' is compiler-created"
                            )
                        else
                            let domain = allocateGenerativeDomain ()
                            Ok(explicitArguments |> List.updateAt index (Some domain))

                match explicitArguments with
                | Error problem -> Error problem
                | Ok explicitArguments ->
                    inferenceTypes <-
                        target.GenericParameters
                        |> List.choose (fun parameter ->
                            if target.GenerativeParameter = Some parameter.TypeId then
                                None
                            else
                                Some parameter.TypeId)
                        |> Set.ofList

                    let supplied =
                        List.zip target.GenericParameters explicitArguments
                        |> List.choose (fun (parameter, argument) ->
                            argument |> Option.map (fun argument -> parameter.TypeId, argument))

                    let bindingTarget =
                        if explicitArguments |> List.forall Option.isSome then
                            specializeFunction target (explicitArguments |> List.choose id)
                        else
                            Ok(specializePartialFunction target supplied)

                    let generativeDomain =
                        target.GenerativeParameter
                        |> Option.bind (fun parameter ->
                            target.GenericParameters
                            |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                            |> Option.bind (fun index -> explicitArguments |> List.tryItem index)
                            |> Option.flatten)

                    let previousGenerativeDomains = activeGenerativeDomains

                    activeGenerativeDomains <-
                        generativeDomain
                        |> Option.map (fun domain -> Set.add domain activeGenerativeDomains)
                        |> Option.defaultValue activeGenerativeDomains

                    let values =
                        bindingTarget
                        |> Result.bind (fun target ->
                            bindArguments
                                name
                                target.ParameterNames
                                target.ParameterRoles
                                target.ParameterModes
                                target.ParameterTypes
                                arguments)

                    activeGenerativeDomains <- previousGenerativeDomains
                    inferenceTypes <- previous

                    values
                    |> Result.bind (fun values ->
                        let actualTypes =
                            values
                            |> List.choose (fun value ->
                                match value.Kind with
                                | BoundPass(index, _, _, _, _) -> Some(index, value.Type)
                                | _ -> None)
                            |> Map.ofList
                            |> fun byIndex ->
                                [ 0 .. target.ParameterTypes.Length - 1 ]
                                |> List.map (fun index ->
                                    Map.tryFind index byIndex |> Option.defaultValue target.ParameterTypes[index])

                        resolveInferredFunction target explicitArguments actualTypes expectedResult
                        |> Result.bind (fun application ->
                            let domainEscapes =
                                generativeDomain
                                |> Option.exists (fun domain ->
                                    containsTypeIdentity domain application.ResultType
                                    || (application.FailureType |> Option.exists (containsTypeIdentity domain)))

                            if domainEscapes then
                                Error(
                                    diagnostic
                                        "SEM309"
                                        tree
                                        range
                                        "generative domain cannot escape through a callback result or failure"
                                )
                            else
                                Ok application)
                        |> Result.bind (fun application ->
                            match explicitRange with
                            | Some range when explicitArguments |> List.exists Option.isSome ->
                                match
                                    resolveInferredFunction
                                        target
                                        (List.replicate target.GenericParameters.Length None)
                                        actualTypes
                                        expectedResult
                                with
                                | Ok inferred when inferred.FunctionId = application.FunctionId ->
                                    recordCanonicalFix
                                        { Id = "CAN004"
                                          Range = range
                                          Replacement = ""
                                          Message = "generic arguments are uniquely inferable and may be omitted"
                                          Facts = [ "template", target.Name; "proof", "principal-local-inference" ] }
                                | _ -> ()
                            | _ -> ()

                            bindCallValues name application values))

            let bindInterfaceCall
                (name: Token)
                subjectType
                interfaceId
                functionId
                parameterNames
                parameterRoles
                parameterModes
                parameterTypes
                resultType
                failureType
                arguments
                =
                bindArguments name parameterNames parameterRoles parameterModes parameterTypes arguments
                |> Result.bind (fun values ->
                    match failureType with
                    | None ->
                        Ok
                            { Kind = BoundInterfaceCall(subjectType, interfaceId, functionId, None, None, values)
                              Type = resultType
                              Origin = range }
                    | Some source when captureFailure ->
                        Ok
                            { Kind =
                                BoundInterfaceCall(
                                    subjectType,
                                    interfaceId,
                                    functionId,
                                    Some source,
                                    Some BoundCapture,
                                    values
                                )
                              Type = resultType
                              Origin = range }
                    | Some source ->
                        match ambientFailureType with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM127"
                                    tree
                                    range
                                    $"call to failing interface function '{name.Text}' requires catch or attempt"
                            )
                        | Some ambient ->
                            resolveFailureConversion source ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range

                                { Kind =
                                    BoundInterfaceCall(
                                        subjectType,
                                        interfaceId,
                                        functionId,
                                        Some source,
                                        Some(BoundPropagate conversion),
                                        values
                                    )
                                  Type = resultType
                                  Origin = range }))

            let bindStorageCreate (name: Token) ownerType payloadType names modes types arguments =
                bindArguments name names [ Ordinary; StorageDestination ] modes types arguments
                |> Result.bind (fun values ->
                    if captureFailure then
                        Ok
                            { Kind = BoundBoxCreate(payloadType, BoundCapture, values)
                              Type = ownerType
                              Origin = range }
                    else
                        match ambientFailureType with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM127"
                                    tree
                                    range
                                    "call to failing function 'Create' requires catch or attempt"
                            )
                        | Some ambient ->
                            resolveFailureConversion builtins.AllocError ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range

                                { Kind = BoundBoxCreate(payloadType, BoundPropagate conversion, values)
                                  Type = ownerType
                                  Origin = range }))

            let bindBoxCreate name boxType payloadType arguments =
                bindStorageCreate
                    name
                    boxType
                    payloadType
                    [ "value"; "storage" ]
                    [ Take; Look ]
                    [ payloadType; builtins.Allocator ]
                    arguments

            let bindDischargeProvider owner payloadType providerSyntax =
                match providerSyntax with
                | NameExpression name when locals.ContainsKey name.Text ->
                    bindWithoutExpected bindExpression providerSyntax
                    |> Result.bind (fun provider ->
                        let methods = nominalDischargeMethods ()

                        let targets =
                            methods
                            |> List.choose (fun (conformanceId, methodName) ->
                                let token =
                                    { Kind = Identifier
                                      Text = methodName
                                      Range = expressionRange providerSyntax }

                                match resolveOwned staticMethods false provider.Type token with
                                | Ok(Some target) when
                                    target.ConformanceId = Some conformanceId
                                    && target.GenericParameters.IsEmpty
                                    && target.ParameterRoles = [ Ordinary ]
                                    && target.ParameterModes = [ Take ]
                                    && target.ParameterTypes = [ payloadType ]
                                    && target.ResultType = builtins.Unit
                                    && target.FailureType.IsNone
                                    ->
                                    Some target
                                | _ -> None)
                            |> List.distinctBy _.FunctionId

                        match targets with
                        | [ target ] when
                            (tryDefinition provider.Type
                             |> Option.exists (fun definition ->
                                 definition.Fields.IsEmpty
                                 && (definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty))))
                            ->
                            Ok
                                { Kind = BoundFunctionAddress target.FunctionId
                                  Type = builtins.USize
                                  Origin = range }
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM227"
                                    tree
                                    range
                                    $"{owner} discharge provider must have one stateless nominal noalloc/no_panic/no_trap consuming capability method"
                            ))
                | _ ->
                    Error(
                        diagnostic
                            "SEM227"
                            tree
                            (expressionRange providerSyntax)
                            $"{owner} discharge provider must be a lexical capability binding"
                    )

            let bindDischarge owner payloadType arguments =
                match arguments with
                | [] when not (isMustDrop Set.empty payloadType) ->
                    Ok
                        { Kind = BoundUnsignedConstant 0UL
                          Type = builtins.USize
                          Origin = range }
                | [ LabeledExpression(label, provider, _) ] when label.Text = "discharge" ->
                    bindDischargeProvider owner payloadType provider
                | [] ->
                    let candidates =
                        parameters
                        |> List.filter (fun parameter -> parameter.Role = UsingCapability)
                        |> List.choose (fun parameter ->
                            let binding = locals[parameter.Name]

                            if binding.Available then
                                let token =
                                    { Kind = Identifier
                                      Text = parameter.Name
                                      Range = parameter.Origin }

                                match bindDischargeProvider owner payloadType (NameExpression token) with
                                | Ok value -> Some value
                                | Error _ -> None
                            else
                                None)

                    match candidates with
                    | [ candidate ] -> Ok candidate
                    | [] ->
                        Error(
                            diagnostic
                                "SEM227"
                                tree
                                range
                                $"resource-bearing {owner} requires a lexical Discharge[T] capability"
                        )
                    | _ -> Error(diagnostic "SEM145" tree range "ambiguous lexical Discharge[T] capability")
                | _ -> Error(diagnostic "SEM018" tree range $"{owner} expects only discharge: for a resource payload")

            let bindListCreate name listType payloadType arguments =
                let dischargeArguments, storageArguments =
                    arguments
                    |> List.partition (function
                        | LabeledExpression(label, _, _) -> label.Text = "discharge"
                        | _ -> false)

                bindStorageCreate
                    name
                    listType
                    payloadType
                    [ "capacity"; "storage" ]
                    [ Look; Look ]
                    [ builtins.USize; builtins.Allocator ]
                    storageArguments
                |> Result.bind (fun created ->
                    bindDischarge "List.Create" payloadType dischargeArguments
                    |> Result.map (fun discharge ->
                        match created.Kind with
                        | BoundBoxCreate(payload, failure, values) ->
                            { created with
                                Kind =
                                    BoundBoxCreate(
                                        payload,
                                        failure,
                                        values
                                        @ [ { Kind = BoundPass(2, Look, false, None, discharge)
                                              Type = builtins.USize
                                              Origin = range } ]
                                    ) }
                        | _ -> invalidOp "verified List.Create did not bind a storage creation"))

            let bindOwnedArrayCreate name ownedArrayType payloadType arguments =
                let dischargeArguments, arguments =
                    arguments
                    |> List.partition (function
                        | LabeledExpression(label, _, _) -> label.Text = "discharge"
                        | _ -> false)

                let rec separateInitializer positional kept remaining =
                    match remaining with
                    | [] -> None
                    | (LabeledExpression _ as argument) :: rest ->
                        separateInitializer positional (argument :: kept) rest
                    | argument :: rest when positional = 0 -> separateInitializer 1 (argument :: kept) rest
                    | initializer :: rest -> Some(initializer, List.rev kept @ rest)

                match separateInitializer 0 [] arguments with
                | None -> Error(diagnostic "SEM018" tree range "OwnedArray.Create expects count and initialize")
                | Some(initializer, storageArguments) ->
                    bindStorageCreate
                        name
                        ownedArrayType
                        payloadType
                        [ "count"; "storage" ]
                        [ Look; Look ]
                        [ builtins.USize; builtins.Allocator ]
                        storageArguments
                    |> Result.bind (fun created ->
                        bindDischarge "OwnedArray.Create" payloadType dischargeArguments
                        |> Result.bind (fun discharge ->
                            bindRepeatedCallback
                                range
                                "OwnedArray.Create"
                                [ Look, Take, builtins.USize ]
                                (Some payloadType)
                                None
                                false
                                true
                                true
                                false
                                false
                                [ initializer ]
                            |> Result.map (fun initialize ->
                                match created.Kind with
                                | BoundBoxCreate(payload, failure, values) ->
                                    { created with
                                        Kind =
                                            BoundBoxCreate(
                                                payload,
                                                failure,
                                                values
                                                @ [ { Kind = BoundPass(2, Look, false, None, discharge)
                                                      Type = builtins.USize
                                                      Origin = range }
                                                    initialize ]
                                            ) }
                                | _ -> invalidOp "verified OwnedArray.Create did not bind storage creation")))

            let decodeString (token: Token) =
                let value = StringBuilder()
                let mutable index = 1
                let mutable problem = None

                while index < token.Text.Length - 1 && problem.IsNone do
                    if token.Text[index] <> '\\' then
                        value.Append token.Text[index] |> ignore
                        index <- index + 1
                    elif index + 1 >= token.Text.Length - 1 then
                        problem <- Some "incomplete string escape"
                    else
                        match token.Text[index + 1] with
                        | '"' -> value.Append '"' |> ignore
                        | '\\' -> value.Append '\\' |> ignore
                        | 'n' -> value.Append '\n' |> ignore
                        | 'r' -> value.Append '\r' |> ignore
                        | 't' -> value.Append '\t' |> ignore
                        | '0' -> value.Append '\u0000' |> ignore
                        | escape -> problem <- Some $"unsupported string escape '\\{escape}'"

                        index <- index + 2

                match problem with
                | Some message -> Error(diagnostic "SEM209" tree token.Range message)
                | None -> Ok(Encoding.UTF8.GetBytes(value.ToString()))

            match syntax with
            | IntegerExpression token ->
                let typeId = expectedType |> Option.defaultValue builtins.I32

                if
                    typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                then
                    match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value when
                        typeId = builtins.USize
                        || (typeId = builtins.U32 && value <= uint64 UInt32.MaxValue)
                        || (typeId = builtins.U16 && value <= uint64 UInt16.MaxValue)
                        || (typeId = builtins.U8 && value <= uint64 Byte.MaxValue)
                        ->
                        Ok
                            { Kind = BoundUnsignedConstant value
                              Type = typeId
                              Origin = token.Range }
                    | _ ->
                        let name =
                            if typeId = builtins.U8 then "u8"
                            elif typeId = builtins.U16 then "u16"
                            elif typeId = builtins.U32 then "u32"
                            else "usize"

                        Error(diagnostic "SEM006" tree token.Range $"integer literal is outside {name} range")
                elif typeId = builtins.I64 then
                    match Int64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value ->
                        Ok
                            { Kind = BoundInt64Constant value
                              Type = builtins.I64
                              Origin = token.Range }
                    | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i64 range")
                else
                    match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value ->
                        Ok
                            { Kind = BoundInt32Constant value
                              Type = builtins.I32
                              Origin = token.Range }
                    | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
            | StringExpression token when expectedType |> Option.exists (fun typeId -> typeId <> builtins.StringView) ->
                Error(diagnostic "SEM210" tree token.Range "text literal requires StringView")
            | StringExpression token ->
                decodeString token
                |> Result.map (fun value ->
                    { Kind = BoundStringConstant value
                      Type = builtins.StringView
                      Origin = token.Range })
            | BooleanExpression(token, value) ->
                Ok
                    { Kind = BoundBooleanConstant value
                      Type = builtins.Bool
                      Origin = token.Range }
            | ClosureExpression _ ->
                match expectedType |> Option.bind tryDefinition with
                | Some { Kind = CallableType contract } ->
                    bindRepeatedCallback
                        range
                        "callable"
                        (List.zip3 contract.ParameterModes contract.ParameterModes contract.ParameterTypes)
                        (Some contract.ResultType)
                        contract.FailureType
                        true
                        (contract.Invocation <> Take)
                        (contract.Invocation <> Look)
                        contract.NonBlocking
                        (contract.NoPanic || contract.NoTrap)
                        [ syntax ]
                    |> Result.bind (fun callable ->
                        match callable.Kind with
                        | BoundClosedThunk(_, captures, _, _) when contract.Escaping && not captures.IsEmpty ->
                            Error(
                                diagnostic
                                    "SEM299"
                                    tree
                                    range
                                    "capturing closure cannot satisfy an escaping callable without explicit stable storage"
                            )
                        | BoundClosedThunk(_, _, resultType, failureType) ->
                            Ok
                                { callable with
                                    Type =
                                        requestCallableType
                                            { contract with
                                                ResultType = resultType
                                                FailureType = failureType } }
                        | _ -> Ok callable)
                | _ -> Error(diagnostic "SEM299" tree range "closure requires an expected callable type")
            | AwaitExpression(operand, range) ->
                bindExpression operand
                |> Result.map (fun value ->
                    { Kind = BoundAwait value
                      Type = value.Type
                      Origin = range })
            | NameExpression token ->
                match locals.TryGetValue token.Text with
                | true, local when local.Available ->
                    Ok
                        { Kind = BoundLocal local.Id
                          Type = local.Type
                          Origin = token.Range }
                | true, _ -> Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                | _ ->
                    match expectedType |> Option.bind tryDefinition, Map.tryFind token.Text headers with
                    | Some { Kind = CallableType contract }, Some target when
                        target.GenericParameters.IsEmpty
                        && target.ParameterRoles = List.replicate contract.ParameterTypes.Length Ordinary
                        && target.ParameterModes = contract.ParameterModes
                        && (List.zip target.ParameterTypes contract.ParameterTypes
                            |> List.forall (fun (actual, expected) ->
                                actual = expected || inferenceTypes.Contains expected))
                        && (target.ResultType = contract.ResultType
                            || inferenceTypes.Contains contract.ResultType)
                        && (match target.FailureType, contract.FailureType with
                            | None, None -> true
                            | Some actual, Some expected -> actual = expected || inferenceTypes.Contains expected
                            | _ -> false)
                        && contract.UnsafeCallerObligation = (target.Syntax.Attributes
                                                              |> List.exists (fun attribute ->
                                                                  attribute.Text = "unsafe"))
                        && (not contract.NoAlloc || target.NoAlloc || not target.Syntax.DeclarationOnly)
                        && (not contract.NonBlocking
                            || target.NonBlocking
                            || not target.Syntax.DeclarationOnly)
                        && (not contract.NoPanic || target.NoPanic || not target.Syntax.DeclarationOnly)
                        && (not contract.NoTrap || target.NoTrap || not target.Syntax.DeclarationOnly)
                        && (match contract.Execution, target.ExecutionCeiling with
                            | Direct, Inferred
                            | Selectable, _
                            | Suspending, RequiresSuspending -> true
                            | Suspending, Inferred when not target.Syntax.DeclarationOnly -> true
                            | _ -> false)
                        ->
                        let callableType =
                            requestCallableType
                                { contract with
                                    ParameterTypes = target.ParameterTypes
                                    ResultType = target.ResultType
                                    FailureType = target.FailureType }

                        Ok
                            { Kind = BoundFunctionAddress target.FunctionId
                              Type = callableType
                              Origin = token.Range }
                    | Some { Kind = CallableType _ }, Some _ ->
                        Error(
                            diagnostic
                                "SEM299"
                                tree
                                token.Range
                                $"function '{token.Text}' does not satisfy the callable type"
                        )
                    | Some { Kind = CallableType _ }, None ->
                        Error(diagnostic "SEM299" tree token.Range $"unknown callable '{token.Text}'")
                    | Some { Kind = CFunctionPointerType(convention, parameterTypes, resultType) }, Some target when
                        convention = C
                        && target.CExported
                        && target.GenericParameters.IsEmpty
                        && target.ParameterRoles |> List.forall ((=) Ordinary)
                        && target.ParameterModes |> List.forall ((=) Look)
                        && target.ParameterTypes = parameterTypes
                        && target.ResultType = resultType
                        && target.FailureType.IsNone
                        && target.ExecutionCeiling <> RequiresSuspending
                        ->
                        bindUnsafeOperation token.Range ExternCallback (fun () ->
                            { Kind = BoundFunctionAddress target.FunctionId
                              Type = expectedType.Value
                              Origin = token.Range })
                    | Some { Kind = CFunctionPointerType _ }, Some _ ->
                        Error(
                            diagnostic
                                "SEM261"
                                tree
                                token.Range
                                $"function '{token.Text}' does not match the capture-free C callback type"
                        )
                    | Some { Kind = CFunctionPointerType _ }, None ->
                        Error(
                            diagnostic
                                "SEM261"
                                tree
                                token.Range
                                $"no visible capture-free C export '{token.Text}' matches the callback type"
                        )
                    | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
            | UnsafeExpression(reason, value, _) ->
                match reason with
                | None -> Error(diagnostic "SEM241" tree range "unsafe requires a reason")
                | Some reason ->
                    let text = reason.Text.Trim('"')

                    match Ffi.unsafeReason true text with
                    | Error message -> Error(diagnostic "SEM241" tree reason.Range message)
                    | Ok _ ->
                        let previous = activeUnsafeReason
                        activeUnsafeReason <- Some text

                        try
                            bindExpression value
                        finally
                            activeUnsafeReason <- previous
            | PassingExpression(Take,
                                (CallExpression(MemberExpression(NameExpression receiver, Some methodName, _), [], _) as call),
                                _) when
                methodName.Text = "IntoIter"
                && (match locals.TryGetValue receiver.Text with
                    | true, local ->
                        tryDefinition local.Type
                        |> Option.exists (fun value ->
                            match value.Kind with
                            | ListType _ -> true
                            | _ -> false)
                    | _ -> false)
                ->
                bindExpression call
            | PassingExpression _ ->
                Error(diagnostic "SEM118" tree range "change/take is only valid on a call argument")
            | LabeledExpression _ -> Error(diagnostic "SEM141" tree range "argument label is only valid in a call")
            | PanicExpression _ ->
                validateMustDropExit false range

                Ok
                    { Kind = BoundPanic
                      Type = expectedType |> Option.defaultValue header.ResultType
                      Origin = range }
            | TrapExpression _ ->
                Ok
                    { Kind = BoundTrap
                      Type = expectedType |> Option.defaultValue header.ResultType
                      Origin = range }
            | FailExpression(valueSyntax, _) ->
                bindExpression valueSyntax
                |> Result.bind (fun value ->
                    let successType = expectedType |> Option.defaultValue header.ResultType

                    let failureLocal, next = SemanticContext.addLocal context
                    context <- next

                    if captureFailure then
                        Ok
                            { Kind = BoundFail(failureLocal, value, value.Type, BoundCapture)
                              Type = successType
                              Origin = range }
                    else
                        validateMustDropExit true range

                        match ambientFailureType with
                        | None -> Error(diagnostic "SEM128" tree range "fail requires a function with 'fails E'")
                        | Some ambient ->
                            resolveFailureConversion value.Type ambient range
                            |> Result.map (fun conversion ->
                                { Kind = BoundFail(failureLocal, value, ambient, BoundPropagate conversion)
                                  Type = successType
                                  Origin = range }))
            | CatchExpression(operandSyntax, arms, _) ->
                let outer = localNames ()
                let operand = bindCaptured bindExpression operandSyntax

                operand
                |> Result.bind (fun (operand: BoundExpression) ->
                    match capturedFailure operand with
                    | None -> Error(diagnostic "SEM129" tree range "catch requires one stable native failure type")
                    | Some failureType when
                        isMustDrop Set.empty failureType
                        && (arms
                            |> List.forall (fun arm ->
                                match arm.Pattern with
                                | WildcardPattern _ -> true
                                | _ -> false))
                        ->
                        Error(diagnostic "SEM175" tree range "catch cannot discard a resource-bearing failure")
                    | Some failureType ->
                        let errorLocal, next = SemanticContext.addLocal context
                        context <- next
                        let internalName = $"$catch{LocalId.value errorLocal}"

                        locals.Add(
                            internalName,
                            { Id = errorLocal
                              Type = failureType
                              Mutable = false
                              Available = true
                              Retirements = 0 }
                        )

                        let token =
                            { Kind = Identifier
                              Text = internalName
                              Range = range }

                        let afterOperand = availability outer
                        let afterOperandUses = armedUses

                        let handler =
                            match expectedType with
                            | Some expected ->
                                bindExpected
                                    expected
                                    bindExpression
                                    (MatchExpression(NameExpression token, arms, range))
                            | None -> bindExpression (MatchExpression(NameExpression token, arms, range))

                        let afterHandler = availability outer
                        let handlerDiverges = handler |> Result.toOption |> Option.exists expressionDiverges

                        locals.Remove internalName |> ignore

                        if handlerDiverges then
                            restoreAvailability afterOperand
                            armedUses <- afterOperandUses
                        elif
                            afterOperand
                            |> Map.exists (fun name _ ->
                                isMustDrop Set.empty locals[name].Type
                                && afterOperand[name] <> afterHandler[name])
                        then
                            errors.Add(
                                diagnostic "SEM169" tree range "catch cannot conditionally consume MustDrop ownership"
                            )

                            restoreAvailability afterOperand

                        if not handlerDiverges && armedUses <> afterOperandUses then
                            errors.Add(diagnostic "SEM169" tree range "catch cannot conditionally consume a resource")

                            armedUses <- afterOperandUses

                        handler
                        |> Result.bind (fun handler ->
                            let operand =
                                match expectedType, operand.Kind with
                                | None, BoundFail _ -> { operand with Type = handler.Type }
                                | _ -> operand

                            if handler.Type <> operand.Type then
                                Error(diagnostic "SEM130" tree range "catch handler has the wrong success type")
                            elif isBox operand.Type then
                                Error(diagnostic "SEM152" tree range "Box-valued catch requires owner provenance")
                            else
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next

                                match handler.Kind with
                                | BoundMatch({ Kind = BoundLocal subject }, _, [ arm ], _) ->
                                    match arm.Pattern, arm.Condition, arm.Value.Kind with
                                    | BoundBinding binding,
                                      None,
                                      BoundFail(_,
                                                { Kind = BoundLocal forwarded },
                                                ambient,
                                                BoundPropagate BoundFailureIdentity) when
                                        subject = errorLocal
                                        && binding = forwarded
                                        && ambient = failureType
                                        && ambientFailureType = Some failureType
                                        ->
                                        let operandEnd = TextRange.finish (expressionRange operandSyntax)

                                        recordCanonicalFix
                                            { Id = "CAN001"
                                              Range =
                                                TextRange.create operandEnd (TextRange.finish range - operandEnd)
                                              Replacement = ""
                                              Message =
                                                "same-domain forwarding catch is identical to direct propagation"
                                              Facts =
                                                [ "proof", "identity-failure-propagation"; "function", header.Name ] }
                                    | _ -> ()
                                | _ -> ()

                                Ok
                                    { Kind = BoundCatch(operand, errorLocal, handler, resultLocal)
                                      Type = operand.Type
                                      Origin = range }))
            | AttemptExpression(operandSyntax, _) ->
                let operand =
                    match expectedType |> Option.bind resultShape with
                    | Some(_, okField, _, _) -> bindCaptured (bindExpected okField.Type bindExpression) operandSyntax
                    | None -> bindCaptured bindExpression operandSyntax

                operand
                |> Result.bind (fun (operand: BoundExpression) ->
                    match capturedFailure operand with
                    | None -> Error(diagnostic "SEM131" tree range "attempt requires one stable native failure type")
                    | Some failureType when isMustDrop Set.empty failureType ->
                        Error(diagnostic "SEM175" tree range "attempt cannot hide a resource-bearing failure")
                    | Some failureType ->
                        requestNamedGenericApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Result)
                            [ operand.Type; failureType ]
                        |> Option.bind (fun resultType ->
                            resultShape resultType
                            |> Option.map (fun (ok, _, error, _) -> resultType, ok.CaseId, error.CaseId))
                        |> function
                            | Some(resultType, okCase, errorCase) ->
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next
                                let errorLocal, next = SemanticContext.addLocal context
                                context <- next

                                Ok
                                    { Kind = BoundAttempt(operand, okCase, errorCase, resultLocal, errorLocal)
                                      Type = resultType
                                      Origin = range }
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM132"
                                        tree
                                        range
                                        "attempt requires an ordinary Result[success,failure] union application"
                                ))
            | TryExpression(operandSyntax, _) ->
                match operandSyntax with
                | PassingExpression(Take, _, _) ->
                    Error(diagnostic "SEM136" tree range "try consumes Result data; remove 'take'")
                | _ ->
                    bindExpression operandSyntax
                    |> Result.bind (fun operand ->
                        match resultShape operand.Type with
                        | None -> Error(diagnostic "SEM133" tree range "try requires Result data")
                        | Some(ok, okField, error, errorField) ->
                            let retirement =
                                match operandSyntax with
                                | NameExpression _ when isCopy Set.empty operand.Type -> Ok()
                                | NameExpression token ->
                                    match locals.TryGetValue token.Text with
                                    | true, local when deferredLocals.Contains local.Id ->
                                        Error(
                                            diagnostic
                                                "SEM155"
                                                tree
                                                token.Range
                                                $"binding '{token.Text}' is required by an active defer"
                                        )
                                    | true, local when
                                        parameters
                                        |> List.tryFind (fun parameter -> parameter.LocalId = local.Id)
                                        |> Option.exists (fun parameter -> parameter.Mode <> Take)
                                        ->
                                        Error(
                                            diagnostic
                                                "SEM207"
                                                tree
                                                token.Range
                                                "consuming Result transition requires Take authority"
                                        )
                                    | true, local when local.Available ->
                                        local.Available <- false
                                        local.Retirements <- local.Retirements + 1
                                        Ok()
                                    | true, _ ->
                                        Error(
                                            diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired"
                                        )
                                    | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                                | _ -> Ok()

                            retirement
                            |> Result.bind (fun () ->
                                let failure =
                                    if captureFailure then
                                        Ok BoundCapture
                                    else
                                        match ambientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM134"
                                                    tree
                                                    range
                                                    "try requires a function with 'fails E'"
                                            )
                                        | Some ambient ->
                                            resolveFailureConversion errorField.Type ambient range
                                            |> Result.map (fun conversion ->
                                                validateMustDropExit true range
                                                BoundPropagate conversion)

                                failure
                                |> Result.map (fun failure ->
                                    let resultLocal, next = SemanticContext.addLocal context
                                    context <- next

                                    { Kind =
                                        BoundTryResult(
                                            operand,
                                            ok.CaseId,
                                            okField.FieldId,
                                            error.CaseId,
                                            errorField.FieldId,
                                            resultLocal,
                                            errorField.Type,
                                            failure
                                        )
                                      Type = okField.Type
                                      Origin = range })))
            | UnaryExpression(Negate, operand, _) ->
                match bindExpected builtins.I32 bindExpression operand with
                | Ok operand when operand.Type = builtins.I32 ->
                    Ok
                        { Kind = BoundUnary(BoundNegate, operand)
                          Type = builtins.I32
                          Origin = range }
                | Ok _ -> Error(diagnostic "SEM016" tree range "negation requires i32")
                | Error problem -> Error problem
            | UnaryExpression(Not, operand, _) ->
                match bindExpected builtins.Bool bindExpression operand with
                | Ok operand when operand.Type = builtins.Bool ->
                    Ok
                        { Kind = BoundUnary(BoundNot, operand)
                          Type = builtins.Bool
                          Origin = range }
                | Ok _ -> Error(diagnostic "SEM016" tree range "logical negation requires bool")
                | Error problem -> Error problem
            | BinaryExpression(left, operator, right, _) -> binary left operator right
            | CallExpression(BracketExpression(MemberExpression(receiverSyntax, Some methodName, _), [ targetType ], _),
                             [],
                             _) when methodName.Text = "Reinterpret" ->
                bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryDefinition receiver.Type with
                    | Some { Kind = RawPointerType((OutValue | OutPointer | Uninitialized), _) } ->
                        Error(diagnostic "SEM258" tree range "initialization-state pointers cannot be reinterpreted")
                    | Some { Kind = RawPointerType(kind, _) } ->
                        (match targetType.Tokens with
                         | [ name ] when name.Kind = Identifier -> resolveTypeExpression (NameExpression name)
                         | [ name; dot; associated ] when
                             name.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier
                             ->
                             resolveType (
                                 Some
                                     { Boundary = NamedTypeSyntax
                                       Name = Some name
                                       Arguments = []
                                       Associated = Some associated
                                       FixedArray = None
                                       Range = targetType.Range }
                             )
                         | _ ->
                             Error(
                                 diagnostic
                                     "SEM259"
                                     tree
                                     targetType.Range
                                     "Reinterpret target must be a named pointee type"
                             ))
                        |> Result.bind (fun payload ->
                            let template =
                                match kind with
                                | ReadPointer -> Some BuiltinPtr
                                | MutablePointer -> Some BuiltinMutPtr
                                | NullableReadPointer -> Some BuiltinNullablePtr
                                | NullableMutablePointer -> Some BuiltinNullableMutPtr
                                | OutValue
                                | OutPointer
                                | Uninitialized -> None

                            match template with
                            | Some template ->
                                bindUnsafeOperation range PointerReinterpret (fun () ->
                                    { Kind = BoundUnary(BoundPointerReinterpret, receiver)
                                      Type = requestBuiltinApplication template payload
                                      Origin = range })
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM258"
                                        tree
                                        range
                                        "initialization-state pointers cannot be reinterpreted"
                                ))
                    | _ -> Error(diagnostic "SEM258" tree range "Reinterpret requires a raw pointer"))
            | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), [], _) when
                methodName.Text = "Nullable"
                ->
                bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryDefinition receiver.Type with
                    | Some { Kind = RawPointerType(ReadPointer, payload) } ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundPointerNullable, receiver)
                              Type = requestBuiltinApplication BuiltinNullablePtr payload
                              Origin = range })
                    | Some { Kind = RawPointerType(MutablePointer, payload) } ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundPointerNullable, receiver)
                              Type = requestBuiltinApplication BuiltinNullableMutPtr payload
                              Origin = range })
                    | _ -> Error(diagnostic "SEM258" tree range "Nullable requires a non-null raw pointer"))
            | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), [], _) when
                methodName.Text = "IsNotNull"
                ->
                bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryDefinition receiver.Type with
                    | Some { Kind = RawPointerType((NullableReadPointer | NullableMutablePointer), _) } ->
                        bindUnsafeOperation range RawPointerDeref (fun () ->
                            { Kind = BoundUnary(BoundPointerIsNotNull, receiver)
                              Type = builtins.Bool
                              Origin = range })
                    | _ -> Error(diagnostic "SEM258" tree range "IsNotNull requires a nullable raw pointer"))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.StringView
                && methodName.Text = "FromTrustedUtf8"
                ->
                bindExpression argument
                |> Result.bind (fun value ->
                    match tryDefinition value.Type with
                    | Some { Kind = SpanType payload } when payload = builtins.U8 ->
                        bindUnsafeOperation range TrustedIntrinsic (fun () ->
                            { Kind = BoundUnary(BoundSpanUtf8View, value)
                              Type = builtins.StringView
                              Origin = range })
                    | _ -> Error(diagnostic "SEM205" tree range "StringView.FromTrustedUtf8 requires Span[u8]"))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.USize
                && methodName.Text = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.From
                ->
                bindExpression argument
                |> Result.bind (fun value ->
                    let value =
                        match tryDefinition value.Type with
                        | Some { Kind = ViewType payload } when
                            isCopy Set.empty payload && (payload = builtins.U8 || payload = builtins.U32)
                            ->
                            { Kind = BoundUnary(BoundViewRead, value)
                              Type = payload
                              Origin = value.Origin }
                        | _ -> value

                    if value.Type = builtins.U8 then
                        Ok
                            { Kind = BoundUnary(BoundUSizeFromU8, value)
                              Type = builtins.USize
                              Origin = range }
                    elif value.Type = builtins.U32 then
                        Ok
                            { Kind = BoundUnary(BoundUSizeFromU32, value)
                              Type = builtins.USize
                              Origin = range }
                    else
                        Error(diagnostic "SEM205" tree range "usize.From requires u8 or u32"))
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.U16
                && methodName.Text = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.From
                ->
                bindExpected builtins.U8 bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundU16FromU8, value)
                      Type = builtins.U16
                      Origin = range })
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.U32
                && methodName.Text = "Truncate"
                ->
                bindExpected builtins.USize bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundU32TruncateUSize, value)
                      Type = builtins.U32
                      Origin = range })
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.I32
                && methodName.Text = "Truncate"
                ->
                bindExpected builtins.U32 bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundI32TruncateU32, value)
                      Type = builtins.I32
                      Origin = range })
            | CallExpression(MemberExpression(MemberExpression(NameExpression namespaceName, Some typeName, _),
                                              Some methodName,
                                              _),
                             [ argument ],
                             _) when namespaceName.Text = "C" && typeName.Text = "Size" && methodName.Text = "From" ->
                bindExpected builtins.USize bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundCSizeFromUSize, value)
                      Type = builtins.CSize
                      Origin = range })
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = BuiltinTypeIdentity.name BuiltinTypeIdentity.USize
                && methodName.Text = "Truncate"
                ->
                bindExpected builtins.I64 bindExpression argument
                |> Result.map (fun value ->
                    { Kind = BoundUnary(BoundUSizeTruncateI64, value)
                      Type = builtins.USize
                      Origin = range })
            | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                             [],
                             _) when locals.ContainsKey receiverName.Text ->
                let local = locals[receiverName.Text]

                let sharedMember =
                    tryDefinition local.Type
                    |> Option.bind (fun definition -> Ownership.trySharedMember definition.Kind methodName.Text)

                match tryDefinition local.Type, methodName.Text with
                | Some { Kind = RawPointerType((ReadPointer | MutablePointer), payload) }, "Read" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range RawPointerDeref (fun () ->
                            { Kind = BoundUnary(BoundPointerRead, receiver)
                              Type = payload
                              Origin = range }))
                | Some { Kind = RawPointerType(MutablePointer, payload) }, "Take" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range RawPointerDeref (fun () ->
                            { Kind = BoundUnary(BoundPointerTake, receiver)
                              Type = payload
                              Origin = range }))
                | Some { Kind = RawPointerType(NullableReadPointer, payload) }, "AssumeNonNull" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range AssumeNonNull (fun () ->
                            { Kind = BoundUnary(BoundAssumeNonNull, receiver)
                              Type = requestBuiltinApplication BuiltinPtr payload
                              Origin = range }))
                | Some { Kind = RawPointerType(NullableMutablePointer, payload) }, "AssumeNonNull" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range AssumeNonNull (fun () ->
                            { Kind = BoundUnary(BoundAssumeNonNull, receiver)
                              Type = requestBuiltinApplication BuiltinMutPtr payload
                              Origin = range }))
                | Some { Kind = RawPointerType((OutValue | OutPointer), payload) }, "Take" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range OutPointerTake (fun () ->
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1

                            { Kind = BoundUnary(BoundOutTake, receiver)
                              Type = payload
                              Origin = range }))
                | Some { Kind = RawPointerType(Uninitialized, payload) }, "AssumeInit" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range UninitAssume (fun () ->
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1

                            { Kind = BoundUnary(BoundAssumeInit, receiver)
                              Type = payload
                              Origin = range }))
                | None, "Count" when tryFixedArray local.Type |> Option.isSome ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | None, "AsSpan" when tryFixedArray local.Type |> Option.isSome ->
                    let array = tryFixedArray local.Type |> Option.get

                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan array.ElementTypeId
                          Origin = range })
                | None, "Iter" when tryFixedArray local.Type |> Option.isSome ->
                    let array = tryFixedArray local.Type |> Option.get

                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan array.ElementTypeId
                          Origin = range })
                | None, ("AsMutableSpan" | "Mut") when tryFixedArray local.Type |> Option.isSome && not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "mutable fixed-array access requires a mutable array")
                | None, ("AsMutableSpan" | "Mut") when tryFixedArray local.Type |> Option.isSome ->
                    let array = tryFixedArray local.Type |> Option.get

                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundFixedArrayAsMutableSpan, receiver)
                          Type = requestBuiltinApplication BuiltinMutableSpan array.ElementTypeId
                          Origin = range })
                | None, "IntoIter" when tryFixedArray local.Type |> Option.isSome && deferredLocals.Contains local.Id ->
                    Error(
                        diagnostic "SEM155" tree range $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | None, "IntoIter" when tryFixedArray local.Type |> Option.isSome ->
                    let array = tryFixedArray local.Type |> Option.get

                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindDischarge "fixed-array IntoIter" array.ElementTypeId []
                        |> Result.map (fun discharge ->
                            let iteratorType = requestFixedArrayIterator array.ElementTypeId local.Type

                            let receiver =
                                if isCopy Set.empty local.Type then
                                    receiver
                                else
                                    let disarm = Map.tryFind local.Id armedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses

                                    { Kind = BoundTransfer(true, disarm, receiver)
                                      Type = receiver.Type
                                      Origin = range }

                            { Kind = BoundBinary(receiver, BoundFixedArrayIntoIter, discharge)
                              Type = iteratorType
                              Origin = range }))
                | None, "ByteLength" when local.Type = builtins.StringView ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundStringByteCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | None, "AsBytes" when local.Type = builtins.StringView ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundStringAsBytes, receiver)
                          Type = requestBuiltinApplication BuiltinSpan builtins.U8
                          Origin = range })
                | _, _ when sharedMember.IsSome ->
                    match sharedMember.Value with
                    | GetShared payloadType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSharedGet, receiver)
                              Type = requestBuiltinApplication BuiltinView payloadType
                              Origin = range })
                    | RetainShared ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSharedRetain, receiver)
                              Type = local.Type
                              Origin = range })
                    | DowngradeShared payloadType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSharedDowngrade, receiver)
                              Type = requestBuiltinApplication BuiltinWeak payloadType
                              Origin = range })
                    | UpgradeWeak payloadType ->
                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                (requestBuiltinApplication BuiltinShared payloadType)
                        with
                        | Some resultType ->
                            bindExpression receiverSyntax
                            |> Result.map (fun receiver ->
                                { Kind = BoundUnary(BoundWeakUpgrade, receiver)
                                  Type = resultType
                                  Origin = range })
                        | None -> Error(diagnostic "SEM206" tree range "Weak.Upgrade requires Option[Shared[T]]")
                    | (ReleaseShared | ReleaseWeak) as operation ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            let cleanup = Map.tryFind local.Id armedUses
                            local.Available <- false
                            local.Retirements <- local.Retirements + 1
                            armedUses <- Map.remove local.Id armedUses

                            { Kind =
                                BoundUnary(
                                    (if operation = ReleaseShared then
                                         BoundSharedRelease
                                     else
                                         BoundWeakRelease),
                                    { Kind = BoundTransfer(true, cleanup, receiver)
                                      Type = receiver.Type
                                      Origin = range }
                                )
                              Type = builtins.Unit
                              Origin = range })
                | Some { Kind = BoxType payloadType }, "Get" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundBoxGet, receiver)
                          Type = requestBuiltinApplication BuiltinView payloadType
                          Origin = range })
                | Some { Kind = BoxType payloadType }, "GetMut" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "Box.GetMut requires a mutable owner")
                | Some { Kind = BoxType payloadType }, "GetMut" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundBoxGetMut, receiver)
                          Type = requestBuiltinApplication BuiltinMutView payloadType
                          Origin = range })
                | Some { Kind = SpanType _ }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSpanCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = MutableSpanType _ }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = MutableSpanType payloadType }, "AsSpan" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = SpanType payloadType }, "AsPointer" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundSpanAsPointer, receiver)
                              Type = requestBuiltinApplication BuiltinPtr payloadType
                              Origin = range }))
                | Some { Kind = MutableSpanType payloadType }, "AsPointer" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundMutableSpanAsPointer, receiver)
                              Type = requestBuiltinApplication BuiltinMutPtr payloadType
                              Origin = range }))
                | Some { Kind = SpanType _ }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSpanIter, receiver)
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = MutableSpanType payloadType }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanIter, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = MutableSpanType _ }, "Mut" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "MutableSpan.Mut requires a mutable span")
                | Some { Kind = MutableSpanType _ }, "Mut" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanMut, receiver)
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = SpanType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "Span iterator Next requires a mutable iterator")
                | Some { Kind = SpanType payloadType }, "Next" ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSpanNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "Span.Next requires Option[T]")
                | Some { Kind = MutableSpanType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "MutableSpan iterator Next requires a mutable iterator")
                | Some { Kind = MutableSpanType payloadType }, "Next" ->
                    let viewType = requestBuiltinApplication BuiltinMutView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundMutableSpanNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "MutableSpan.Next requires Option[T]")
                | Some { Kind = ListType _ }, "Count"
                | Some { Kind = OwnedArrayType _ }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = ListType _ }, "Capacity" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListCapacity, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = ListType _ }, "IsEmpty"
                | Some { Kind = OwnedArrayType _ }, "IsEmpty" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListIsEmpty, receiver)
                          Type = builtins.Bool
                          Origin = range })
                | Some { Kind = ListType payloadType }, "AsSpan"
                | Some { Kind = OwnedArrayType payloadType }, "AsSpan" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "AsMutableSpan"
                | Some { Kind = OwnedArrayType _ }, "AsMutableSpan" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "AsMutableSpan requires a mutable collection")
                | Some { Kind = ListType payloadType }, "AsMutableSpan"
                | Some { Kind = OwnedArrayType payloadType }, "AsMutableSpan" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | Some { Kind = OwnedArrayType _ }, "StablePointer" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "StablePointer requires a mutable OwnedArray")
                | Some { Kind = OwnedArrayType payloadType }, "StablePointer" ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindUnsafeOperation range PointerReinterpret (fun () ->
                            { Kind = BoundUnary(BoundOwnedArrayAsPointer, receiver)
                              Type = requestBuiltinApplication BuiltinMutPtr payloadType
                              Origin = range }))
                | Some { Kind = ListType payloadType }, "Iter"
                | Some { Kind = OwnedArrayType payloadType }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "Mut"
                | Some { Kind = OwnedArrayType _ }, "Mut" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "Mut requires a mutable collection")
                | Some { Kind = ListType payloadType }, "Mut"
                | Some { Kind = OwnedArrayType payloadType }, "Mut" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "DischargeRemaining"
                | Some { Kind = OwnedArrayType _ }, "DischargeRemaining" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let disarm = Map.tryFind local.Id armedUses
                        local.Available <- false
                        local.Retirements <- local.Retirements + 1
                        armedUses <- Map.remove local.Id armedUses

                        { Kind =
                            BoundUnary(
                                BoundListDischargeRemaining,
                                { Kind = BoundTransfer(true, disarm, receiver)
                                  Type = receiver.Type
                                  Origin = range }
                            )
                          Type = builtins.Unit
                          Origin = range })
                | Some { Kind = ListType _ }, "IntoIter"
                | Some { Kind = OwnedArrayType _ }, "IntoIter" when deferredLocals.Contains local.Id ->
                    Error(
                        diagnostic "SEM155" tree range $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | Some { Kind = ListType _ }, "IntoIter"
                | Some { Kind = OwnedArrayType _ }, "IntoIter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let disarm = Map.tryFind local.Id armedUses
                        local.Available <- false
                        local.Retirements <- local.Retirements + 1
                        armedUses <- Map.remove local.Id armedUses

                        { Kind =
                            BoundUnary(
                                BoundListIntoIter,
                                { Kind = BoundTransfer(true, disarm, receiver)
                                  Type = receiver.Type
                                  Origin = range }
                            )
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = ListType payloadType }, "Next"
                | Some { Kind = OwnedArrayType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "owning iterator Next requires a mutable iterator")
                | Some { Kind = ListType payloadType }, "Next"
                | Some { Kind = OwnedArrayType payloadType }, "Next" ->
                    match
                        requestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            payloadType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundListNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "List.Next requires Option[T]")
                | Some { Kind = SmallListType _ }, "IntoIter" when deferredLocals.Contains local.Id ->
                    Error(
                        diagnostic "SEM155" tree range $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | Some { Kind = SmallListType _ }, "IntoIter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let iteratorType = requestBuiltinApplication BuiltinSmallListIterator receiver.Type

                        { Kind =
                            BoundUnary(
                                BoundSmallListIntoIter,
                                if isCopy Set.empty local.Type then
                                    receiver
                                else
                                    let disarm = Map.tryFind local.Id armedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses

                                    { Kind = BoundTransfer(true, disarm, receiver)
                                      Type = receiver.Type
                                      Origin = range }
                            )
                          Type = iteratorType
                          Origin = range })
                | Some { Kind = OpaqueType _
                         Name = "<SmallList.IntoIter>" },
                  "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "SmallList iterator Next requires a mutable iterator")
                | Some { Kind = OpaqueType representation
                         Name = "<SmallList.IntoIter>" },
                  "Next" ->
                    let payloadType =
                        match tryDefinition representation with
                        | Some { Kind = SmallListType(payload, _, _) } -> payload
                        | _ -> invalidOp "authenticated SmallList iterator has no SmallList representation"

                    match
                        requestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            payloadType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind =
                                BoundBinary(
                                    receiver,
                                    BoundSmallListRemove,
                                    { Kind = BoundUnsignedConstant 0UL
                                      Type = builtins.USize
                                      Origin = range }
                                )
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "SmallList.Next requires Option[T]")
                | Some { Kind = SmallListType(_, _, _) }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = SmallListType(_, _, _) }, "Capacity" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListCapacity, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = SmallListType(_, _, _) }, "IsEmpty" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind =
                            BoundBinary(
                                { Kind = BoundUnary(BoundSmallListCount, receiver)
                                  Type = builtins.USize
                                  Origin = range },
                                BoundEqual,
                                { Kind = BoundUnsignedConstant 0UL
                                  Type = builtins.USize
                                  Origin = range }
                            )
                          Type = builtins.Bool
                          Origin = range })
                | Some { Kind = SmallListType _ }, "Clear" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "SmallList.Clear requires a mutable collection")
                | Some { Kind = SmallListType _ }, "Clear" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListClear, receiver)
                          Type = builtins.Unit
                          Origin = range })
                | Some { Kind = SmallListType(payloadType, _, _) }, "AsSpan"
                | Some { Kind = SmallListType(payloadType, _, _) }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = SmallListType(_, _, _) }, ("AsMutableSpan" | "Mut") when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "mutable SmallList access requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, ("AsMutableSpan" | "Mut") ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | _ ->
                    match resolveOwned methods true local.Type methodName with
                    | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindInferredCall
                            methodName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            [ receiver ]
                    | Ok(Some target) ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindCall methodName target [ receiver ]
                    | Ok None ->
                        resolveInterfaceMethod local.Type methodName None
                        |> Result.bind
                            (fun
                                (interfaceId,
                                 functionId,
                                 parameterNames,
                                 parameterRoles,
                                 parameterModes,
                                 parameterTypes,
                                 resultType,
                                 failureType) ->
                                let receiver =
                                    match parameterModes with
                                    | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                    | _ -> receiverSyntax

                                bindInterfaceCall
                                    methodName
                                    local.Type
                                    interfaceId
                                    functionId
                                    parameterNames
                                    parameterRoles
                                    parameterModes
                                    parameterTypes
                                    resultType
                                    failureType
                                    [ receiver ])
                    | Error problem -> Error problem
            | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                             arguments,
                             _) when locals.ContainsKey receiverName.Text ->
                let receiverType = locals[receiverName.Text].Type

                let bindSpanAccess operation resultType index =
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression index
                        |> Result.map (fun index ->
                            { Kind = BoundBinary(receiver, operation, index)
                              Type = resultType
                              Origin = range }))

                match tryDefinition receiverType, methodName.Text, arguments with
                | Some { Kind = AtomicType payloadType }, _, _ ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver -> bindAtomicMethod receiver methodName arguments payloadType)
                | Some { Kind = ViewType atomicType }, _, _
                | Some { Kind = MutViewType atomicType }, _, _ ->
                    match tryDefinition atomicType with
                    | Some { Kind = AtomicType payloadType } ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver -> bindAtomicMethod receiver methodName arguments payloadType)
                    | _ -> Error(diagnostic "SEM039" tree methodName.Range $"type has no function '{methodName.Text}'")
                | Some { Kind = RawPointerType((ReadPointer | MutablePointer), _) }, "Offset", [ index ] ->
                    bindExpected builtins.USize bindExpression index
                    |> Result.bind (fun index ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindUnsafeOperation range RawPointerArithmetic (fun () ->
                                { Kind = BoundBinary(receiver, BoundPointerOffset, index)
                                  Type = receiverType
                                  Origin = range })))
                | Some { Kind = RawPointerType(MutablePointer, payload) }, "Write", [ value ] ->
                    bindExpected payload bindExpression value
                    |> Result.bind (fun value ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindUnsafeOperation range RawPointerDeref (fun () ->
                                { Kind = BoundBinary(receiver, BoundPointerWrite, value)
                                  Type = builtins.Unit
                                  Origin = range })))
                | None, "GetChecked", [ index ] when tryFixedArray receiverType |> Option.isSome ->
                    let array = tryFixedArray receiverType |> Option.get
                    let viewType = requestBuiltinApplication BuiltinView array.ElementTypeId

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType -> bindSpanAccess BoundFixedArrayGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "fixed-array GetChecked requires Option[T]")
                | None, "GetMutChecked", _ when
                    tryFixedArray receiverType |> Option.isSome
                    && not locals[receiverName.Text].Mutable
                    ->
                    Error(diagnostic "SEM202" tree range "fixed-array GetMutChecked requires a mutable array")
                | None, "GetMutChecked", [ index ] when tryFixedArray receiverType |> Option.isSome ->
                    let array = tryFixedArray receiverType |> Option.get
                    let viewType = requestBuiltinApplication BuiltinMutView array.ElementTypeId

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType -> bindSpanAccess BoundFixedArrayGetMutChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "fixed-array GetMutChecked requires Option[T]")
                | None, "GetByteChecked", [ index ] when receiverType = builtins.StringView ->
                    match
                        requestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            builtins.U8
                    with
                    | Some resultType -> bindSpanAccess BoundStringGetByteChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "StringView.GetByteChecked requires Option[T]")
                | Some { Kind = SpanType payloadType }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType -> bindSpanAccess BoundSpanGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "Span.GetChecked requires Option[T]")
                | Some { Kind = SpanType _ }, "Prefix", [ count ] -> bindSpanAccess BoundSpanPrefix receiverType count
                | Some { Kind = MutableSpanType payloadType }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType -> bindSpanAccess BoundMutableSpanGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "MutableSpan.GetChecked requires Option[T]")
                | Some { Kind = MutableSpanType _ }, "GetMutChecked", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "MutableSpan.GetMutChecked requires a mutable span")
                | Some { Kind = MutableSpanType payloadType }, "GetMutChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinMutView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType -> bindSpanAccess BoundMutableSpanGetMutChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "MutableSpan.GetMutChecked requires Option[T]")
                | Some { Kind = ListType payloadType }, "GetChecked", [ index ]
                | Some { Kind = OwnedArrayType payloadType }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType -> bindSpanAccess BoundListGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "List.GetChecked requires Option[T]")
                | Some { Kind = OwnedArrayType _ }, "GetMutChecked", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "OwnedArray.GetMutChecked requires a mutable collection")
                | Some { Kind = OwnedArrayType payloadType }, "GetMutChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinMutView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                                          Origin = range },
                                        BoundMutableSpanGetMutChecked,
                                        index
                                    )
                                  Type = resultType
                                  Origin = range }))
                    | None -> Error(diagnostic "SEM206" tree range "OwnedArray.GetMutChecked requires Option[T]")
                | Some { Kind = SmallListType(payloadType, _, _) }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundSmallListAsSpan, receiver)
                                          Type = requestBuiltinApplication BuiltinSpan payloadType
                                          Origin = range },
                                        BoundSpanGetChecked,
                                        index
                                    )
                                  Type = resultType
                                  Origin = range }))
                    | None -> Error(diagnostic "SEM206" tree range "SmallList.GetChecked requires Option[T]")
                | Some { Kind = SmallListType _ }, "GetMutChecked", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "SmallList.GetMutChecked requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "GetMutChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinMutView payloadType

                    match
                        requestNamedApplication (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option) viewType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                                          Origin = range },
                                        BoundMutableSpanGetMutChecked,
                                        index
                                    )
                                  Type = resultType
                                  Origin = range }))
                    | None -> Error(diagnostic "SEM206" tree range "SmallList.GetMutChecked requires Option[T]")
                | Some { Kind = SmallListType _ }, "Remove", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "SmallList.Remove requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Remove", [ index ] ->
                    match
                        requestNamedApplication
                            (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                            payloadType
                    with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, BoundSmallListRemove, index)
                                  Type = resultType
                                  Origin = range }))
                    | None -> Error(diagnostic "SEM206" tree range "SmallList.Remove requires Option[T]")
                | Some { Kind = SmallListType _ }, "Drain", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "SmallList.Drain requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Drain", _ ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver -> bindSmallListDrain range payloadType receiver arguments)
                | Some { Kind = SmallListType _ }, "Set", _
                | Some { Kind = OwnedArrayType _ }, "Set", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "Set requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Set", [ index; value ]
                | Some { Kind = OwnedArrayType payloadType }, "Set", [ index; value ] ->
                    match
                        resolveNamedType "BoundsError"
                        |> Option.bind (requestRejectedApplication payloadType)
                    with
                    | None -> Error(diagnostic "SEM206" tree range "Set requires Rejected[T,BoundsError]")
                    | Some(rejectedType, valueField, errorField) ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.bind (fun index ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    let failure =
                                        if captureFailure then
                                            Ok BoundCapture
                                        else
                                            match ambientFailureType with
                                            | None ->
                                                Error(
                                                    diagnostic
                                                        "SEM127"
                                                        tree
                                                        range
                                                        "call to failing function 'Set' requires catch or attempt"
                                                )
                                            | Some ambient ->
                                                resolveFailureConversion rejectedType ambient range
                                                |> Result.map (fun conversion ->
                                                    validateMustDropExit true range
                                                    BoundPropagate conversion)

                                    failure
                                    |> Result.map (fun failure ->
                                        { Kind =
                                            BoundSmallListSet(
                                                receiver,
                                                index,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                          Type = payloadType
                                          Origin = range }))))
                | Some { Kind = SmallListType _ }, "Add", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "SmallList.Add requires a mutable collection")
                | Some { Kind = SmallListType(payloadType, _, _) }, "Add", [ value ] ->
                    match
                        resolveNamedType "CapacityError"
                        |> Option.bind (requestRejectedApplication payloadType)
                    with
                    | None -> Error(diagnostic "SEM206" tree range "SmallList.Add requires Rejected[T,CapacityError]")
                    | Some(rejectedType, valueField, errorField) ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                let failure =
                                    if captureFailure then
                                        Ok BoundCapture
                                    else
                                        match ambientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM127"
                                                    tree
                                                    range
                                                    "call to failing function 'Add' requires catch or attempt"
                                            )
                                        | Some ambient ->
                                            resolveFailureConversion rejectedType ambient range
                                            |> Result.map (fun conversion ->
                                                validateMustDropExit true range
                                                BoundPropagate conversion)

                                failure
                                |> Result.map (fun failure ->
                                    { Kind =
                                        BoundListAdd(
                                            true,
                                            receiver,
                                            values.Head,
                                            rejectedType,
                                            valueField,
                                            errorField,
                                            failure
                                        )
                                      Type = builtins.Unit
                                      Origin = range })))
                | Some { Kind = ListType _ }, "Add", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "List.Add requires a mutable list")
                | Some { Kind = ListType payloadType }, "Add", [ value ] ->
                    match requestRejectedApplication payloadType builtins.AllocError with
                    | None -> Error(diagnostic "SEM206" tree range "List.Add requires Rejected[T,AllocError]")
                    | Some(rejectedType, valueField, errorField) ->
                        bindExpression receiverSyntax
                        |> Result.bind (fun receiver ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                if captureFailure then
                                    Ok
                                        { Kind =
                                            BoundListAdd(
                                                false,
                                                receiver,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                BoundCapture
                                            )
                                          Type = builtins.Unit
                                          Origin = range }
                                else
                                    match ambientFailureType with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM127"
                                                tree
                                                range
                                                "call to failing function 'Add' requires catch or attempt"
                                        )
                                    | Some ambient ->
                                        resolveFailureConversion rejectedType ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range

                                            { Kind =
                                                BoundListAdd(
                                                    false,
                                                    receiver,
                                                    values.Head,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    BoundPropagate conversion
                                                )
                                              Type = builtins.Unit
                                              Origin = range })))
                | Some { Kind = ListType _ }, "AddReserved", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "List.AddReserved requires a mutable list")
                | Some { Kind = ListType payloadType }, "AddReserved", [ value ] ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                        |> Result.map (fun values ->
                            { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                              Type = builtins.Unit
                              Origin = range }))
                | Some { Kind = ListType _ }, "Reserve", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "List.Reserve requires a mutable list")
                | Some { Kind = ListType _ }, "Reserve", [ additional ] ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression additional
                        |> Result.bind (fun additional ->
                            if captureFailure then
                                Ok
                                    { Kind = BoundListReserve(receiver, additional, BoundCapture)
                                      Type = builtins.Unit
                                      Origin = range }
                            else
                                match ambientFailureType with
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM127"
                                            tree
                                            range
                                            "call to failing function 'Reserve' requires catch or attempt"
                                    )
                                | Some ambient ->
                                    resolveFailureConversion builtins.AllocError ambient range
                                    |> Result.map (fun conversion ->
                                        validateMustDropExit true range

                                        { Kind = BoundListReserve(receiver, additional, BoundPropagate conversion)
                                          Type = builtins.Unit
                                          Origin = range })))
                | Some _, "Join", [] ->
                    resolveOwned methods true receiverType methodName
                    |> Result.bind (function
                        | Some target when target.ConcurrencyPrimitive = Some NativeThreadJoin ->
                            bindExpression (PassingExpression(Take, receiverSyntax, range))
                            |> Result.map (fun receiver ->
                                { Kind = BoundUnary(BoundThreadJoin target.FunctionId, receiver)
                                  Type = target.ResultType
                                  Origin = range })
                        | Some target ->
                            let receiver =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindCall methodName target [ receiver ]
                        | None -> Error(diagnostic "SEM039" tree range "missing trusted ThreadHandle.Join surface"))
                | Some _, "Spawn", _ when
                    (resolveOwnedFunction true receiverType methodName
                     |> Result.toOption
                     |> Option.flatten
                     |> Option.exists (fun target ->
                         target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                         || target.ConcurrencyPrimitive = Some NativeThreadScopeSpawn))
                    && not locals[receiverName.Text].Mutable
                    ->
                    Error(diagnostic "SEM202" tree range "Scope.Spawn requires a mutable scope")
                | Some _, "Spawn", _ when
                    resolveOwnedFunction true receiverType methodName
                    |> Result.toOption
                    |> Option.flatten
                    |> Option.exists (fun target ->
                        target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                        || target.ConcurrencyPrimitive = Some NativeThreadScopeSpawn)
                    ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindRepeatedCallback
                            range
                            "Scope.Spawn"
                            []
                            None
                            ambientFailureType
                            true
                            false
                            true
                            false
                            false
                            arguments
                        |> Result.bind (fun work ->
                            let resultType, failureType =
                                match work.Kind with
                                | BoundClosedThunk(_, _, resultType, failureType) -> resultType, failureType
                                | _ -> invalidOp "Scope.Spawn did not bind closed work"

                            requireThreadOutcomeSend "Scope.Spawn" range resultType failureType
                            |> Result.bind (fun () ->
                                resolveOwnedGenericApplication receiverType methodName [ resultType; work.Type ])
                            |> Result.bind (function
                                | Some target when target.ConcurrencyPrimitive = Some NativeThreadScopeSpawn ->
                                    Ok
                                        { Kind = BoundBinary(receiver, BoundThreadScopeSpawn target.FunctionId, work)
                                          Type = target.ResultType
                                          Origin = range }
                                | Some target when target.ConcurrencyPrimitive = Some RuntimeScopeSpawn ->
                                    Ok
                                        { Kind = BoundBinary(receiver, BoundScopeSpawn target.FunctionId, work)
                                          Type = target.ResultType
                                          Origin = range }
                                | Some _
                                | None -> Error(diagnostic "SEM039" tree range "missing trusted Scope.Spawn surface"))))
                | _ ->
                    match resolveOwned methods true receiverType methodName with
                    | Ok(Some target) when target.ConcurrencyPrimitive = Some NativeThreadJoin ->
                        bindExpression (PassingExpression(Take, receiverSyntax, range))
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundThreadJoin target.FunctionId, receiver)
                              Type = target.ResultType
                              Origin = range })
                    | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindInferredCall
                            methodName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            (receiver :: arguments)
                    | Ok(Some target) ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindCall methodName target (receiver :: arguments)
                    | Ok None ->
                        resolveInterfaceMethod receiverType methodName None
                        |> Result.bind
                            (fun
                                (interfaceId,
                                 functionId,
                                 parameterNames,
                                 parameterRoles,
                                 parameterModes,
                                 parameterTypes,
                                 resultType,
                                 failureType) ->
                                let receiver =
                                    match parameterModes with
                                    | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                    | _ -> receiverSyntax

                                bindInterfaceCall
                                    methodName
                                    receiverType
                                    interfaceId
                                    functionId
                                    parameterNames
                                    parameterRoles
                                    parameterModes
                                    parameterTypes
                                    resultType
                                    failureType
                                    (receiver :: arguments))
                    | Error problem -> Error problem
            | CallExpression(MemberExpression((NameExpression typeName as typeExpression), Some caseName, _),
                             arguments,
                             _) when knownTypes.ContainsKey typeName.Text ->
                match
                    resolveTypeExpression typeExpression
                    |> Result.bind (fun id ->
                        match tryDefinition id with
                        | Some definition -> Ok definition
                        | None -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type"))
                with
                | Error _ -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type")
                | Ok definition ->
                    match resolveOwned staticMethods false definition.TypeId caseName with
                    | Ok(Some target) when target.ConcurrencyPrimitive = Some NativeThreadSpawn && arguments.Length = 1 ->
                        bindRepeatedCallback
                            range
                            "Thread.Spawn"
                            []
                            None
                            ambientFailureType
                            true
                            false
                            true
                            false
                            false
                            arguments
                        |> Result.bind (fun work ->
                            match work.Kind with
                            | BoundClosedThunk(_, captures, resultType, failureType) when
                                captures
                                |> List.forall (fun (_, capture) ->
                                    match capture.Kind with
                                    | BoundPass(_, Take, true, _, passed) ->
                                        crossingFacts Set.empty passed.Type |> Set.contains SendRequired
                                    | _ -> false)
                                ->
                                requireThreadOutcomeSend "Thread.Spawn" range resultType failureType
                                |> Result.bind (fun () ->
                                    ensureNativeThreadOutcome range resultType failureType
                                    |> Result.bind (fun _ ->
                                        specializeFunction
                                            target
                                            [ resultType
                                              failureType |> Option.defaultValue builtins.Unit
                                              work.Type ]
                                        |> Result.map (fun specialized ->
                                            { Kind = BoundUnary(BoundThreadSpawn specialized.FunctionId, work)
                                              Type = specialized.ResultType
                                              Origin = range })))
                            | BoundClosedThunk(_, captures, _, _) when
                                captures
                                |> List.exists (fun (_, capture) ->
                                    match capture.Kind with
                                    | BoundPass(_, Take, true, _, passed) ->
                                        crossingFacts Set.empty passed.Type |> Set.contains SendRequired |> not
                                    | _ -> false)
                                ->
                                Error(diagnostic "SEM297" tree range "Thread.Spawn capture does not prove Send")
                            | BoundClosedThunk _ ->
                                Error(diagnostic "SEM227" tree range "Thread.Spawn requires every capture to use take")
                            | _ -> invalidOp "Thread.Spawn did not bind closed work")
                    | Ok(Some target) when target.GenericParameters.IsEmpty -> bindCall caseName target arguments
                    | Ok(Some target) ->
                        bindInferredCall
                            caseName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            arguments
                    | Ok None -> bindSumCase definition caseName arguments
                    | Error problem -> Error problem
            | CallExpression(MemberExpression((BracketExpression(NameExpression _, _, _) as typeExpression),
                                              Some caseName,
                                              _),
                             arguments,
                             _) ->
                match
                    resolveTypeExpression typeExpression
                    |> Result.bind (fun id ->
                        match tryDefinition id with
                        | Some definition -> Ok definition
                        | None -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type"))
                with
                | Error _ -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type")
                | Ok definition ->
                    match resolveOwned staticMethods false definition.TypeId caseName with
                    | Ok(Some target) when target.GenericParameters.IsEmpty -> bindCall caseName target arguments
                    | Ok(Some target) ->
                        bindInferredCall
                            caseName
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            arguments
                    | Ok None ->
                        match definition.Kind with
                        | BoxType payloadType when caseName.Text = "Create" ->
                            bindBoxCreate caseName definition.TypeId payloadType arguments
                        | BoxType _ -> Error(diagnostic "SEM039" tree caseName.Range "Box has no such static function")
                        | SharedType payloadType when caseName.Text = "Create" ->
                            bindStorageCreate
                                caseName
                                definition.TypeId
                                payloadType
                                [ "value"; "storage" ]
                                [ Take; Look ]
                                [ payloadType; builtins.Allocator ]
                                arguments
                        | SharedType _ ->
                            Error(diagnostic "SEM039" tree caseName.Range "Shared has no such static function")
                        | AtomicType payloadType when caseName.Text = "Create" ->
                            if
                                payloadType <> builtins.Bool
                                && payloadType <> builtins.I32
                                && payloadType <> builtins.I64
                                && payloadType <> builtins.U8
                                && payloadType <> builtins.U16
                                && payloadType <> builtins.U32
                                && payloadType <> builtins.USize
                            then
                                Error(
                                    diagnostic
                                        "SEM301"
                                        tree
                                        range
                                        "Atomic payload is outside the sealed AtomicValue domain"
                                )
                            else
                                bindArguments caseName [ "value" ] [ Ordinary ] [ Look ] [ payloadType ] arguments
                                |> Result.map (fun values ->
                                    { Kind = BoundAtomicOperation(AtomicCreate, values)
                                      Type = definition.TypeId
                                      Origin = range })
                        | AtomicType payloadType when caseName.Text = "IsAlwaysLockFree" && arguments.IsEmpty ->
                            if
                                payloadType <> builtins.Bool
                                && payloadType <> builtins.I32
                                && payloadType <> builtins.I64
                                && payloadType <> builtins.U8
                                && payloadType <> builtins.U16
                                && payloadType <> builtins.U32
                                && payloadType <> builtins.USize
                            then
                                Error(
                                    diagnostic
                                        "SEM301"
                                        tree
                                        range
                                        "Atomic payload is outside the sealed AtomicValue domain"
                                )
                            else
                                Ok
                                    { Kind = BoundAtomicOperation(AtomicIsAlwaysLockFree, [])
                                      Type = builtins.Bool
                                      Origin = range }
                        | AtomicType _ ->
                            Error(diagnostic "SEM039" tree caseName.Range "Atomic has no such static function")
                        | ListType payloadType when caseName.Text = "Create" ->
                            bindListCreate caseName definition.TypeId payloadType arguments
                        | ListType _ ->
                            Error(diagnostic "SEM039" tree caseName.Range "List has no such static function")
                        | OwnedArrayType payloadType when caseName.Text = "Create" ->
                            bindOwnedArrayCreate caseName definition.TypeId payloadType arguments
                        | OwnedArrayType payloadType when caseName.Text = "FromList" ->
                            bindArguments
                                caseName
                                [ "values" ]
                                [ Ordinary ]
                                [ Take ]
                                [ requestBuiltinApplication BuiltinList payloadType ]
                                arguments
                            |> Result.map (fun values ->
                                { Kind = BoundUnary(BoundOwnedArrayFromList, values.Head)
                                  Type = definition.TypeId
                                  Origin = range })
                        | OwnedArrayType _ ->
                            Error(diagnostic "SEM039" tree caseName.Range "OwnedArray has no such static function")
                        | SmallListType(payloadType, _, _) when caseName.Text = "Create" ->
                            bindDischarge "SmallList.Create" payloadType arguments
                            |> Result.map (fun discharge ->
                                { Kind = BoundUnary(BoundSmallListCreate, discharge)
                                  Type = definition.TypeId
                                  Origin = range })
                        | SmallListType _ ->
                            Error(diagnostic "SEM039" tree caseName.Range "SmallList has no such static function")
                        | RawPointerType((OutValue | Uninitialized), _) when
                            caseName.Text = "Create" && arguments.IsEmpty
                            ->
                            Ok
                                { Kind =
                                    BoundUnary(
                                        BoundUninitCreate,
                                        { Kind = BoundUnitConstant
                                          Type = builtins.Unit
                                          Origin = range }
                                    )
                                  Type = definition.TypeId
                                  Origin = range }
                        | RawPointerType((OutValue | Uninitialized), _) when caseName.Text = "Create" ->
                            Error(diagnostic "SEM018" tree range "function 'Create' expects no arguments")
                        | RawPointerType((NullableReadPointer | NullableMutablePointer), _) when
                            caseName.Text = "Null" && arguments.IsEmpty
                            ->
                            Ok
                                { Kind =
                                    BoundUnary(
                                        BoundNullPointer,
                                        { Kind = BoundUnitConstant
                                          Type = builtins.Unit
                                          Origin = range }
                                    )
                                  Type = definition.TypeId
                                  Origin = range }
                        | _ -> bindSumCase definition caseName arguments
                    | Error problem -> Error problem
            | CallExpression(BracketExpression(MemberExpression((NameExpression _ as subjectSyntax), Some methodName, _),
                                               methodArguments,
                                               _),
                             arguments,
                             _) ->
                let subjectType =
                    match subjectSyntax with
                    | NameExpression name ->
                        header.GenericParameters
                        |> List.tryFind (_.Name >> (=) name.Text)
                        |> Option.map (_.TypeId >> Ok)
                        |> Option.defaultWith (fun () -> resolveTypeExpression subjectSyntax)
                    | _ -> resolveTypeExpression subjectSyntax

                match subjectType with
                | Error problem -> Error problem
                | Ok subjectType ->
                    resolveInterfaceMethod subjectType methodName (Some methodArguments)
                    |> Result.bind
                        (fun
                            (interfaceId,
                             functionId,
                             parameterNames,
                             parameterRoles,
                             parameterModes,
                             parameterTypes,
                             resultType,
                             failureType) ->
                            bindInterfaceCall
                                methodName
                                subjectType
                                interfaceId
                                functionId
                                parameterNames
                                parameterRoles
                                parameterModes
                                parameterTypes
                                resultType
                                failureType
                                arguments)
            | CallExpression(MemberExpression((NameExpression _ as subjectSyntax), Some methodName, _), arguments, _) ->
                let subjectType =
                    match subjectSyntax with
                    | NameExpression name ->
                        header.GenericParameters
                        |> List.tryFind (_.Name >> (=) name.Text)
                        |> Option.map (_.TypeId >> Ok)
                        |> Option.defaultWith (fun () -> resolveTypeExpression subjectSyntax)
                    | _ -> resolveTypeExpression subjectSyntax

                match subjectType with
                | Error problem -> Error problem
                | Ok subjectType ->
                    resolveInterfaceMethod subjectType methodName None
                    |> Result.bind
                        (fun
                            (interfaceId,
                             functionId,
                             parameterNames,
                             parameterRoles,
                             parameterModes,
                             parameterTypes,
                             resultType,
                             failureType) ->
                            bindInterfaceCall
                                methodName
                                subjectType
                                interfaceId
                                functionId
                                parameterNames
                                parameterRoles
                                parameterModes
                                parameterTypes
                                resultType
                                failureType
                                arguments)
            | CallExpression(NameExpression name, arguments, _) ->
                match locals.TryGetValue name.Text with
                | true, local when local.Available ->
                    match tryDefinition local.Type with
                    | Some { Kind = CallableType contract } ->
                        if contract.UnsafeCallerObligation && activeUnsafeReason.IsNone then
                            Error(
                                diagnostic
                                    "SEM240"
                                    tree
                                    range
                                    $"call to unsafe callable '{name.Text}' requires a reasoned unsafe block"
                            )
                        else
                            let targetSyntax =
                                if contract.Invocation = Look then
                                    NameExpression name
                                else
                                    PassingExpression(contract.Invocation, NameExpression name, name.Range)

                            bindArguments
                                name
                                [ "callable" ]
                                [ Ordinary ]
                                [ contract.Invocation ]
                                [ local.Type ]
                                [ targetSyntax ]
                            |> Result.bind (fun target ->
                                bindArguments
                                    name
                                    (List.replicate contract.ParameterTypes.Length "argument")
                                    (List.replicate contract.ParameterTypes.Length Ordinary)
                                    contract.ParameterModes
                                    contract.ParameterTypes
                                    arguments
                                |> Result.bind (fun values ->
                                    let finish failure =
                                        Ok
                                            { Kind =
                                                BoundCallableCall(target.Head, contract.FailureType, failure, values)
                                              Type = contract.ResultType
                                              Origin = range }

                                    match contract.FailureType with
                                    | None -> finish None
                                    | Some failureType when captureFailure -> finish (Some BoundCapture)
                                    | Some failureType ->
                                        match ambientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM127"
                                                    tree
                                                    range
                                                    $"call to failing callable '{name.Text}' requires catch or attempt"
                                            )
                                        | Some ambient ->
                                            resolveFailureConversion failureType ambient range
                                            |> Result.bind (BoundPropagate >> Some >> finish)))
                    | _ -> Error(diagnostic "SEM031" tree name.Range $"binding '{name.Text}' is not callable")
                | true, _ -> Error(diagnostic "SEM117" tree name.Range $"binding '{name.Text}' was retired")
                | _ ->
                    match headers |> Map.tryFind name.Text with
                    | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                    | Some target when not target.GenericParameters.IsEmpty ->
                        bindInferredCall
                            name
                            target
                            (List.replicate target.GenericParameters.Length None)
                            None
                            arguments
                    | Some target -> bindCall name target arguments
            | CallExpression((BracketExpression(NameExpression name, _, targetRange) as targetSyntax), arguments, _) ->
                resolvePartialFunctionExpression targetSyntax
                |> Result.bind (fun (target, explicitArguments) ->
                    let suffix =
                        TextRange.create
                            (TextRange.finish name.Range)
                            (TextRange.finish targetRange - TextRange.finish name.Range)

                    bindInferredCall name target explicitArguments (Some suffix) arguments)
            | CallExpression(MemberExpression(receiverSyntax, Some methodName, _), arguments, _) ->
                let rec mutablePlace =
                    function
                    | NameExpression name when locals.ContainsKey name.Text -> locals[name.Text].Mutable
                    | MemberExpression(receiver, Some _, _) -> mutablePlace receiver
                    | _ -> false

                bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    let unary operation resultType =
                        if arguments.IsEmpty then
                            Ok
                                { Kind = BoundUnary(operation, receiver)
                                  Type = resultType
                                  Origin = range }
                        else
                            Error(diagnostic "SEM018" tree range $"function '{methodName.Text}' expects no arguments")

                    let indexed operation resultType =
                        match arguments with
                        | [ index ] ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, operation, index)
                                  Type = resultType
                                  Origin = range })
                        | _ ->
                            Error(diagnostic "SEM018" tree range $"function '{methodName.Text}' expects one argument")

                    match tryDefinition receiver.Type, methodName.Text with
                    | Some { Kind = SharedType payloadType }, ("Get" | "Retain" | "Downgrade") ->
                        match methodName.Text with
                        | "Get" -> unary BoundSharedGet (requestBuiltinApplication BuiltinView payloadType)
                        | "Retain" -> unary BoundSharedRetain receiver.Type
                        | _ -> unary BoundSharedDowngrade (requestBuiltinApplication BuiltinWeak payloadType)
                    | Some { Kind = ViewType ownerType }, ("Get" | "Retain" | "Downgrade")
                    | Some { Kind = MutViewType ownerType }, ("Get" | "Retain" | "Downgrade") ->
                        match tryDefinition ownerType with
                        | Some { Kind = SharedType payloadType } ->
                            let owner =
                                { Kind = BoundUnary(BoundViewRead, receiver)
                                  Type = ownerType
                                  Origin = range }

                            match methodName.Text with
                            | "Get" ->
                                unary BoundSharedGet (requestBuiltinApplication BuiltinView payloadType)
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(BoundSharedGet, owner) })
                            | "Retain" ->
                                unary BoundSharedRetain ownerType
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(BoundSharedRetain, owner) })
                            | _ ->
                                unary BoundSharedDowngrade (requestBuiltinApplication BuiltinWeak payloadType)
                                |> Result.map (fun value ->
                                    { value with
                                        Kind = BoundUnary(BoundSharedDowngrade, owner) })
                        | _ ->
                            Error(
                                diagnostic "SEM039" tree methodName.Range $"type has no function '{methodName.Text}'"
                            )
                    | Some { Kind = AtomicType payloadType }, _ ->
                        bindAtomicMethod receiver methodName arguments payloadType
                    | Some { Kind = ViewType atomicType }, _
                    | Some { Kind = MutViewType atomicType }, _ when
                        tryDefinition atomicType
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | AtomicType _ -> true
                            | _ -> false)
                        ->
                        match (tryDefinition atomicType).Value.Kind with
                        | AtomicType payloadType -> bindAtomicMethod receiver methodName arguments payloadType
                        | _ -> invalidOp "guarded Atomic view did not resolve to Atomic"
                    | Some { Kind = RawPointerType((ReadPointer | MutablePointer), payload) }, "Read" ->
                        unary BoundPointerRead payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range RawPointerDeref (fun () -> expression))
                    | Some { Kind = RawPointerType(MutablePointer, payload) }, "Take" ->
                        unary BoundPointerTake payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range RawPointerDeref (fun () -> expression))
                    | Some { Kind = RawPointerType((ReadPointer | MutablePointer), _) }, "Offset" ->
                        indexed BoundPointerOffset receiver.Type
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range RawPointerArithmetic (fun () -> expression))
                    | Some { Kind = RawPointerType(MutablePointer, payload) }, "Write" ->
                        match arguments with
                        | [ value ] ->
                            bindExpected payload bindExpression value
                            |> Result.bind (fun value ->
                                bindUnsafeOperation range RawPointerDeref (fun () ->
                                    { Kind = BoundBinary(receiver, BoundPointerWrite, value)
                                      Type = builtins.Unit
                                      Origin = range }))
                        | _ -> Error(diagnostic "SEM018" tree range "function 'Write' expects one argument")
                    | Some { Kind = RawPointerType(NullableReadPointer, payload) }, "AssumeNonNull" ->
                        unary BoundAssumeNonNull (requestBuiltinApplication BuiltinPtr payload)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range AssumeNonNull (fun () -> expression))
                    | Some { Kind = RawPointerType(NullableMutablePointer, payload) }, "AssumeNonNull" ->
                        unary BoundAssumeNonNull (requestBuiltinApplication BuiltinMutPtr payload)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range AssumeNonNull (fun () -> expression))
                    | Some { Kind = RawPointerType((OutValue | OutPointer), payload) }, "Take" ->
                        unary BoundOutTake payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range OutPointerTake (fun () -> expression))
                    | Some { Kind = RawPointerType(Uninitialized, payload) }, "AssumeInit" ->
                        unary BoundAssumeInit payload
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range UninitAssume (fun () -> expression))
                    | None, "AsSpan" when tryFixedArray receiver.Type |> Option.isSome ->
                        let array = tryFixedArray receiver.Type |> Option.get
                        unary BoundFixedArrayAsSpan (requestBuiltinApplication BuiltinSpan array.ElementTypeId)
                    | None, ("AsMutableSpan" | "Mut") when
                        tryFixedArray receiver.Type |> Option.isSome
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(diagnostic "SEM202" tree range "mutable fixed-array access requires a mutable array")
                    | None, ("AsMutableSpan" | "Mut") when tryFixedArray receiver.Type |> Option.isSome ->
                        let array = tryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsMutableSpan
                            (requestBuiltinApplication BuiltinMutableSpan array.ElementTypeId)
                    | None, "Iter" when tryFixedArray receiver.Type |> Option.isSome ->
                        let array = tryFixedArray receiver.Type |> Option.get
                        unary BoundFixedArrayAsSpan (requestBuiltinApplication BuiltinSpan array.ElementTypeId)
                    | None, "AsMutableSpan" when
                        tryFixedArray receiver.Type |> Option.isSome
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(diagnostic "SEM202" tree range "fixed-array AsMutableSpan requires a mutable array")
                    | None, "AsMutableSpan" when tryFixedArray receiver.Type |> Option.isSome ->
                        let array = tryFixedArray receiver.Type |> Option.get

                        unary
                            BoundFixedArrayAsMutableSpan
                            (requestBuiltinApplication BuiltinMutableSpan array.ElementTypeId)
                    | None, "GetChecked" when tryFixedArray receiver.Type |> Option.isSome ->
                        let array = tryFixedArray receiver.Type |> Option.get
                        let viewType = requestBuiltinApplication BuiltinView array.ElementTypeId

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundFixedArrayGetChecked resultType
                        | None -> Error(diagnostic "SEM206" tree range "fixed-array GetChecked requires Option[T]")
                    | None, "GetMutChecked" when
                        tryFixedArray receiver.Type |> Option.isSome
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(diagnostic "SEM202" tree range "fixed-array GetMutChecked requires a mutable array")
                    | None, "GetMutChecked" when tryFixedArray receiver.Type |> Option.isSome ->
                        let array = tryFixedArray receiver.Type |> Option.get
                        let viewType = requestBuiltinApplication BuiltinMutView array.ElementTypeId

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundFixedArrayGetMutChecked resultType
                        | None -> Error(diagnostic "SEM206" tree range "fixed-array GetMutChecked requires Option[T]")
                    | Some { Kind = SpanType _ }, "Count" -> unary BoundSpanCount builtins.USize
                    | Some { Kind = MutableSpanType _ }, "Count" -> unary BoundMutableSpanCount builtins.USize
                    | Some { Kind = SpanType payloadType }, "GetChecked" ->
                        let viewType = requestBuiltinApplication BuiltinView payloadType

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundSpanGetChecked resultType
                        | None -> Error(diagnostic "SEM206" tree range "Span.GetChecked requires Option[T]")
                    | Some { Kind = SpanType _ }, "Prefix" -> indexed BoundSpanPrefix receiver.Type
                    | Some { Kind = SpanType _ }, "Iter" -> Ok receiver
                    | Some { Kind = MutableSpanType payloadType }, "GetChecked" ->
                        let viewType = requestBuiltinApplication BuiltinView payloadType

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundMutableSpanGetChecked resultType
                        | None -> Error(diagnostic "SEM206" tree range "MutableSpan.GetChecked requires Option[T]")
                    | Some { Kind = MutableSpanType _ }, "GetMutChecked" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "MutableSpan.GetMutChecked requires a mutable span")
                    | Some { Kind = MutableSpanType payloadType }, "GetMutChecked" ->
                        let viewType = requestBuiltinApplication BuiltinMutView payloadType

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundMutableSpanGetMutChecked resultType
                        | None -> Error(diagnostic "SEM206" tree range "MutableSpan.GetMutChecked requires Option[T]")
                    | Some { Kind = MutableSpanType payloadType }, "AsSpan" ->
                        unary BoundMutableSpanAsSpan (requestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = MutableSpanType payloadType }, "Iter" ->
                        unary BoundMutableSpanIter (requestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = SpanType payloadType }, "AsPointer" ->
                        unary BoundSpanAsPointer (requestBuiltinApplication BuiltinPtr payloadType)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range PointerReinterpret (fun () -> expression))
                    | Some { Kind = MutableSpanType payloadType }, "AsPointer" ->
                        unary BoundMutableSpanAsPointer (requestBuiltinApplication BuiltinMutPtr payloadType)
                        |> Result.bind (fun expression ->
                            bindUnsafeOperation range PointerReinterpret (fun () -> expression))
                    | Some { Kind = ListType _ }, "Count"
                    | Some { Kind = OwnedArrayType _ }, "Count" -> unary BoundListCount builtins.USize
                    | Some { Kind = ListType _ }, "Capacity" -> unary BoundListCapacity builtins.USize
                    | Some { Kind = ListType _ }, "IsEmpty"
                    | Some { Kind = OwnedArrayType _ }, "IsEmpty" ->
                        Ok
                            { Kind =
                                BoundBinary(
                                    { Kind = BoundUnary(BoundListCount, receiver)
                                      Type = builtins.USize
                                      Origin = range },
                                    BoundEqual,
                                    { Kind = BoundUnsignedConstant 0UL
                                      Type = builtins.USize
                                      Origin = range }
                                )
                              Type = builtins.Bool
                              Origin = range }
                    | Some { Kind = ListType payloadType }, "AsSpan"
                    | Some { Kind = OwnedArrayType payloadType }, "AsSpan" ->
                        unary BoundListAsSpan (requestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = ListType payloadType }, "Iter"
                    | Some { Kind = OwnedArrayType payloadType }, "Iter" ->
                        unary BoundListAsSpan (requestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = ListType payloadType }, "GetChecked"
                    | Some { Kind = OwnedArrayType payloadType }, "GetChecked" ->
                        let viewType = requestBuiltinApplication BuiltinView payloadType

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType -> indexed BoundListGetChecked resultType
                        | None -> Error(diagnostic "SEM206" tree range "List.GetChecked requires Option[T]")
                    | Some { Kind = ListType _ }, "Reserve" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "List.Reserve requires a mutable list")
                    | Some { Kind = ListType _ }, "Reserve" ->
                        match arguments with
                        | [ additional ] ->
                            bindExpected builtins.USize bindExpression additional
                            |> Result.bind (fun additional ->
                                if captureFailure then
                                    Ok
                                        { Kind = BoundListReserve(receiver, additional, BoundCapture)
                                          Type = builtins.Unit
                                          Origin = range }
                                else
                                    match ambientFailureType with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM127"
                                                tree
                                                range
                                                "call to failing function 'Reserve' requires catch or attempt"
                                        )
                                    | Some ambient ->
                                        resolveFailureConversion builtins.AllocError ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range

                                            { Kind =
                                                BoundListReserve(receiver, additional, BoundPropagate conversion)
                                              Type = builtins.Unit
                                              Origin = range }))
                        | _ -> Error(diagnostic "SEM018" tree range "function 'Reserve' expects one argument")
                    | Some { Kind = SmallListType _ }, "Add" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "SmallList.Add requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Add" ->
                        let rejected =
                            resolveNamedType "CapacityError"
                            |> Option.bind (requestRejectedApplication payloadType)

                        match arguments, rejected with
                        | [ value ], Some(rejectedType, valueField, errorField) ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                let failure =
                                    if captureFailure then
                                        Ok BoundCapture
                                    else
                                        match ambientFailureType with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM127"
                                                    tree
                                                    range
                                                    "call to failing function 'Add' requires catch or attempt"
                                            )
                                        | Some ambient ->
                                            resolveFailureConversion rejectedType ambient range
                                            |> Result.map (fun conversion ->
                                                validateMustDropExit true range
                                                BoundPropagate conversion)

                                failure
                                |> Result.map (fun failure ->
                                    { Kind =
                                        BoundListAdd(
                                            true,
                                            receiver,
                                            values.Head,
                                            rejectedType,
                                            valueField,
                                            errorField,
                                            failure
                                        )
                                      Type = builtins.Unit
                                      Origin = range }))
                        | [ _ ], None ->
                            Error(diagnostic "SEM206" tree range "SmallList.Add requires Rejected[T,CapacityError]")
                        | _ -> Error(diagnostic "SEM018" tree range "function 'Add' expects one argument")
                    | Some { Kind = ListType _ }, "Add" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "List.Add requires a mutable list")
                    | Some { Kind = ListType payloadType }, "Add" ->
                        match arguments, requestRejectedApplication payloadType builtins.AllocError with
                        | [ value ], Some(rejectedType, valueField, errorField) ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.bind (fun values ->
                                if captureFailure then
                                    Ok
                                        { Kind =
                                            BoundListAdd(
                                                false,
                                                receiver,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                BoundCapture
                                            )
                                          Type = builtins.Unit
                                          Origin = range }
                                else
                                    match ambientFailureType with
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM127"
                                                tree
                                                range
                                                "call to failing function 'Add' requires catch or attempt"
                                        )
                                    | Some ambient ->
                                        resolveFailureConversion rejectedType ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range

                                            { Kind =
                                                BoundListAdd(
                                                    false,
                                                    receiver,
                                                    values.Head,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    BoundPropagate conversion
                                                )
                                              Type = builtins.Unit
                                              Origin = range }))
                        | [ _ ], None ->
                            Error(diagnostic "SEM206" tree range "List.Add requires Rejected[T,AllocError]")
                        | _ -> Error(diagnostic "SEM018" tree range "function 'Add' expects one argument")
                    | Some { Kind = ListType _ }, "AddReserved" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "List.AddReserved requires a mutable list")
                    | Some { Kind = ListType payloadType }, "AddReserved" ->
                        match arguments with
                        | [ value ] ->
                            bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                            |> Result.map (fun values ->
                                { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                                  Type = builtins.Unit
                                  Origin = range })
                        | _ -> Error(diagnostic "SEM018" tree range "function 'AddReserved' expects one argument")
                    | Some { Kind = SmallListType(_, _, _) }, "Count" -> unary BoundSmallListCount builtins.USize
                    | Some { Kind = SmallListType(_, _, _) }, "Capacity" -> unary BoundSmallListCapacity builtins.USize
                    | Some { Kind = SmallListType(_, _, _) }, "IsEmpty" ->
                        match arguments with
                        | [] ->
                            Ok
                                { Kind =
                                    BoundBinary(
                                        { Kind = BoundUnary(BoundSmallListCount, receiver)
                                          Type = builtins.USize
                                          Origin = range },
                                        BoundEqual,
                                        { Kind = BoundUnsignedConstant 0UL
                                          Type = builtins.USize
                                          Origin = range }
                                    )
                                  Type = builtins.Bool
                                  Origin = range }
                        | _ -> Error(diagnostic "SEM018" tree range "function 'IsEmpty' expects no arguments")
                    | Some { Kind = SmallListType _ }, "Clear" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "SmallList.Clear requires a mutable collection")
                    | Some { Kind = SmallListType _ }, "Clear" -> unary BoundSmallListClear builtins.Unit
                    | Some { Kind = SmallListType _ }, "Drain" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "SmallList.Drain requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Drain" ->
                        bindSmallListDrain range payloadType receiver arguments
                    | Some { Kind = SmallListType(payloadType, _, _) }, "AsSpan"
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Iter" ->
                        unary BoundSmallListAsSpan (requestBuiltinApplication BuiltinSpan payloadType)
                    | Some { Kind = SmallListType _ }, ("AsMutableSpan" | "Mut") when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "mutable SmallList access requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, ("AsMutableSpan" | "Mut") ->
                        unary BoundSmallListAsMutableSpan (requestBuiltinApplication BuiltinMutableSpan payloadType)
                    | Some { Kind = SmallListType(payloadType, _, _) }, "GetChecked" ->
                        let viewType = requestBuiltinApplication BuiltinView payloadType

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType ->
                            let span =
                                { Kind = BoundUnary(BoundSmallListAsSpan, receiver)
                                  Type = requestBuiltinApplication BuiltinSpan payloadType
                                  Origin = range }

                            match arguments with
                            | [ index ] ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(span, BoundSpanGetChecked, index)
                                      Type = resultType
                                      Origin = range })
                            | _ -> Error(diagnostic "SEM018" tree range "function 'GetChecked' expects one argument")
                        | None -> Error(diagnostic "SEM206" tree range "SmallList.GetChecked requires Option[T]")
                    | Some { Kind = SmallListType _ }, "GetMutChecked" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "SmallList.GetMutChecked requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "GetMutChecked" ->
                        let viewType = requestBuiltinApplication BuiltinMutView payloadType

                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                viewType
                        with
                        | Some resultType ->
                            let span =
                                { Kind = BoundUnary(BoundSmallListAsMutableSpan, receiver)
                                  Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                                  Origin = range }

                            match arguments with
                            | [ index ] ->
                                bindExpected builtins.USize bindExpression index
                                |> Result.map (fun index ->
                                    { Kind = BoundBinary(span, BoundMutableSpanGetMutChecked, index)
                                      Type = resultType
                                      Origin = range })
                            | _ ->
                                Error(diagnostic "SEM018" tree range "function 'GetMutChecked' expects one argument")
                        | None -> Error(diagnostic "SEM206" tree range "SmallList.GetMutChecked requires Option[T]")
                    | Some { Kind = SmallListType _ }, "Set"
                    | Some { Kind = OwnedArrayType _ }, "Set" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "Set requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Set"
                    | Some { Kind = OwnedArrayType payloadType }, "Set" ->
                        let rejected =
                            resolveNamedType "BoundsError"
                            |> Option.bind (requestRejectedApplication payloadType)

                        match arguments, rejected with
                        | [ index; value ], Some(rejectedType, valueField, errorField) ->
                            bindExpected builtins.USize bindExpression index
                            |> Result.bind (fun index ->
                                bindArguments methodName [ "value" ] [ Ordinary ] [ Take ] [ payloadType ] [ value ]
                                |> Result.bind (fun values ->
                                    let failure =
                                        if captureFailure then
                                            Ok BoundCapture
                                        else
                                            match ambientFailureType with
                                            | None ->
                                                Error(
                                                    diagnostic
                                                        "SEM127"
                                                        tree
                                                        range
                                                        "call to failing function 'Set' requires catch or attempt"
                                                )
                                            | Some ambient ->
                                                resolveFailureConversion rejectedType ambient range
                                                |> Result.map (fun conversion ->
                                                    validateMustDropExit true range
                                                    BoundPropagate conversion)

                                    failure
                                    |> Result.map (fun failure ->
                                        { Kind =
                                            BoundSmallListSet(
                                                receiver,
                                                index,
                                                values.Head,
                                                rejectedType,
                                                valueField,
                                                errorField,
                                                failure
                                            )
                                          Type = payloadType
                                          Origin = range })))
                        | [ _; _ ], None ->
                            Error(diagnostic "SEM206" tree range "Set requires Rejected[T,BoundsError]")
                        | _ -> Error(diagnostic "SEM018" tree range "function 'Set' expects two arguments")
                    | Some { Kind = SmallListType _ }, "Remove" when not (mutablePlace receiverSyntax) ->
                        Error(diagnostic "SEM202" tree range "SmallList removal requires a mutable collection")
                    | Some { Kind = SmallListType(payloadType, _, _) }, "Remove" ->
                        match
                            requestNamedApplication
                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Option)
                                payloadType
                        with
                        | Some resultType ->
                            let index =
                                match arguments with
                                | [ index ] -> bindExpected builtins.USize bindExpression index
                                | _ -> Error(diagnostic "SEM018" tree range "function 'Remove' expects one argument")

                            index
                            |> Result.map (fun index ->
                                { Kind = BoundBinary(receiver, BoundSmallListRemove, index)
                                  Type = resultType
                                  Origin = range })
                        | None -> Error(diagnostic "SEM206" tree range "SmallList.Remove requires Option[T]")
                    | Some _, "Join" ->
                        if not arguments.IsEmpty then
                            Error(diagnostic "SEM018" tree range "function 'Join' expects no arguments")
                        else
                            resolveOwned methods true receiver.Type methodName
                            |> Result.bind (function
                                | Some target when target.ConcurrencyPrimitive = Some NativeThreadJoin ->
                                    bindOrdinaryTransfer receiver.Type (PassingExpression(Take, receiverSyntax, range))
                                    |> Result.map (fun consumed ->
                                        { Kind = BoundUnary(BoundThreadJoin target.FunctionId, consumed)
                                          Type = target.ResultType
                                          Origin = range })
                                | Some target ->
                                    let receiverSyntax =
                                        match target.ParameterModes with
                                        | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                        | _ -> receiverSyntax

                                    bindCall methodName target (receiverSyntax :: arguments)
                                | None ->
                                    Error(diagnostic "SEM039" tree range "missing trusted ThreadHandle.Join surface"))
                    | Some _, "Spawn" when
                        (resolveOwnedFunction true receiver.Type methodName
                         |> Result.toOption
                         |> Option.flatten
                         |> Option.exists (fun target ->
                             target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                             || target.ConcurrencyPrimitive = Some NativeThreadScopeSpawn))
                        && not (mutablePlace receiverSyntax)
                        ->
                        Error(diagnostic "SEM202" tree range "Scope.Spawn requires a mutable scope")
                    | Some _, "Spawn" when
                        resolveOwnedFunction true receiver.Type methodName
                        |> Result.toOption
                        |> Option.flatten
                        |> Option.exists (fun target ->
                            target.ConcurrencyPrimitive = Some RuntimeScopeSpawn
                            || target.ConcurrencyPrimitive = Some NativeThreadScopeSpawn)
                        ->
                        bindRepeatedCallback
                            range
                            "Scope.Spawn"
                            []
                            None
                            ambientFailureType
                            true
                            false
                            true
                            false
                            false
                            arguments
                        |> Result.bind (fun work ->
                            let resultType, failureType =
                                match work.Kind with
                                | BoundClosedThunk(_, _, resultType, failureType) -> resultType, failureType
                                | _ -> invalidOp "Scope.Spawn did not bind closed work"

                            requireThreadOutcomeSend "Scope.Spawn" range resultType failureType
                            |> Result.bind (fun () ->
                                resolveOwnedGenericApplication receiver.Type methodName [ resultType; work.Type ])
                            |> Result.bind (function
                                | Some target when target.ConcurrencyPrimitive = Some NativeThreadScopeSpawn ->
                                    Ok
                                        { Kind = BoundBinary(receiver, BoundThreadScopeSpawn target.FunctionId, work)
                                          Type = target.ResultType
                                          Origin = range }
                                | Some target when target.ConcurrencyPrimitive = Some RuntimeScopeSpawn ->
                                    Ok
                                        { Kind = BoundBinary(receiver, BoundScopeSpawn target.FunctionId, work)
                                          Type = target.ResultType
                                          Origin = range }
                                | Some _
                                | None -> Error(diagnostic "SEM039" tree range "missing trusted Scope.Spawn surface")))
                    | _ when tryFixedArray receiver.Type |> Option.isSome && methodName.Text = "Count" ->
                        unary BoundFixedArrayCount builtins.USize
                    | _ when tryFixedArray receiver.Type |> Option.isSome && methodName.Text = "AsSpan" ->
                        let array = tryFixedArray receiver.Type |> Option.get
                        unary BoundFixedArrayAsSpan (requestBuiltinApplication BuiltinSpan array.ElementTypeId)
                    | _ ->
                        let methodOwner =
                            match tryDefinition receiver.Type with
                            | Some { Kind = ViewType payload }
                            | Some { Kind = MutViewType payload } -> payload
                            | _ -> receiver.Type

                        match resolveOwned methods true methodOwner methodName with
                        | Ok(Some target) when target.ConcurrencyPrimitive = Some NativeThreadJoin ->
                            bindOrdinaryTransfer receiver.Type (PassingExpression(Take, receiverSyntax, range))
                            |> Result.map (fun consumed ->
                                { Kind = BoundUnary(BoundThreadJoin target.FunctionId, consumed)
                                  Type = target.ResultType
                                  Origin = range })
                        | Ok(Some target) when not target.GenericParameters.IsEmpty ->
                            let receiverSyntax =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindInferredCall
                                methodName
                                target
                                (List.replicate target.GenericParameters.Length None)
                                None
                                (receiverSyntax :: arguments)
                        | Ok(Some target) ->
                            let receiverSyntax =
                                match target.ParameterModes with
                                | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                | _ -> receiverSyntax

                            bindCall methodName target (receiverSyntax :: arguments)
                        | Ok None ->
                            Error(
                                diagnostic "SEM039" tree methodName.Range $"type has no function '{methodName.Text}'"
                            )
                        | Error problem -> Error problem)
            | CallExpression(_, _, _) -> Error(diagnostic "SEM031" tree range "call target must be a function name")
            | FixedArrayExpression(values, _) ->
                let finish typeId (bound: Result<BoundExpression, Diagnostic> list) =
                    match
                        bound
                        |> List.tryPick (function
                            | Ok _ -> None
                            | Error problem -> Some problem)
                    with
                    | Some problem -> Error problem
                    | None ->
                        let values = bound |> List.choose Result.toOption

                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    tree
                                    range
                                    "owning aggregate transfer must follow every operation that can exit"
                            )
                        else
                            Ok
                                { Kind = BoundFixedArray values
                                  Type = typeId
                                  Origin = range }

                match expectedType |> Option.bind tryFixedArray with
                | Some array when uint64 values.Length <> array.Length ->
                    Error(
                        diagnostic
                            "SEM211"
                            tree
                            range
                            $"fixed-array literal expects {array.Length} elements, found {values.Length}"
                    )
                | Some array -> values |> List.map (bindTransfer array.ElementTypeId) |> finish array.TypeId
                | None when expectedType.IsSome ->
                    Error(diagnostic "SEM212" tree range "fixed-array literal requires a fixed-array expected type")
                | None ->
                    match values with
                    | [] -> Error(diagnostic "SEM213" tree range "empty fixed-array literal requires an expected type")
                    | firstSyntax :: remaining ->
                        bindWithoutExpected bindExpression firstSyntax
                        |> Result.bind (fun first ->
                            if not (isCopy Set.empty first.Type) then
                                Error(
                                    diagnostic
                                        "SEM214"
                                        tree
                                        range
                                        "inferred fixed-array literal requires Copy elements or an explicit array type"
                                )
                            else
                                let typeId = requestFixedArray first.Type (uint64 values.Length)

                                (Ok first :: (remaining |> List.map (bindExpected first.Type bindExpression)))
                                |> finish typeId)
            | FixedArrayRepeatExpression(valueSyntax, lengthSyntax, _) ->
                let length =
                    match lengthSyntax with
                    | IntegerExpression token ->
                        match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value -> Ok value
                        | _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside usize range")
                    | _ ->
                        Error(
                            diagnostic
                                "SEM215"
                                tree
                                (expressionRange lengthSyntax)
                                "fixed-array repeat length must be a compile-time usize integer"
                        )

                length
                |> Result.bind (fun length ->
                    match expectedType |> Option.bind tryFixedArray with
                    | Some array when array.Length <> length ->
                        Error(
                            diagnostic
                                "SEM216"
                                tree
                                range
                                $"fixed-array repeat length {length} does not match expected length {array.Length}"
                        )
                    | Some array ->
                        bindTransfer array.ElementTypeId valueSyntax
                        |> Result.bind (fun value ->
                            if isCopy Set.empty value.Type then
                                Ok
                                    { Kind = BoundFixedArrayRepeat(value, length)
                                      Type = array.TypeId
                                      Origin = range }
                            else
                                Error(diagnostic "SEM217" tree range "fixed-array repeat requires a Copy element"))
                    | None when expectedType.IsSome ->
                        Error(
                            diagnostic "SEM212" tree range "fixed-array literal requires a fixed-array expected type"
                        )
                    | None ->
                        bindWithoutExpected bindExpression valueSyntax
                        |> Result.bind (fun value ->
                            if isCopy Set.empty value.Type then
                                Ok
                                    { Kind = BoundFixedArrayRepeat(value, length)
                                      Type = requestFixedArray value.Type length
                                      Origin = range }
                            else
                                Error(diagnostic "SEM217" tree range "fixed-array repeat requires a Copy element")))
            | ProductExpression(typeExpression, fields, _) ->
                match resolveTypeExpression typeExpression with
                | Error problem -> Error problem
                | Ok typeId ->
                    match tryDefinition typeId with
                    | None -> Error(diagnostic "SEM033" tree range "type is not constructible")
                    | Some { Kind = OpaqueType _ } when not (isLocalType typeId) ->
                        Error(diagnostic "SEM176" tree range "opaque representation is module-owned")
                    | Some definition when
                        (match definition.Kind with
                         | ViewType _
                         | MutViewType _
                         | SpanType _
                         | MutableSpanType _
                         | ListType _ -> true
                         | _ -> false)
                        ->
                        Error(
                            diagnostic
                                "SEM204"
                                tree
                                range
                                "compiler-known view construction requires an authenticated place"
                        )
                    | Some definition when not definition.Cases.IsEmpty ->
                        Error(diagnostic "SEM059" tree range $"sum case construction requires '{definition.Name}.Case'")
                    | Some definition ->
                        let supplied =
                            fields
                            |> List.choose (fun (name, value) ->
                                name |> Option.map (fun name -> name.Text, (name, value)))

                        let duplicate =
                            supplied
                            |> List.groupBy fst
                            |> List.tryFind (fun (_, values) -> values.Length > 1)

                        match duplicate with
                        | Some(name, values) ->
                            let token, _ = values[1] |> snd
                            Error(diagnostic "SEM034" tree token.Range $"duplicate field '{name}'")
                        | None ->
                            let byName = supplied |> Map.ofList

                            let unknown =
                                byName
                                |> Map.toList
                                |> List.tryFind (fun (name, _) ->
                                    definition.Fields |> List.exists (fun field -> field.Name = name) |> not)

                            match unknown with
                            | Some(name, (token, _)) ->
                                Error(
                                    diagnostic
                                        "SEM035"
                                        tree
                                        token.Range
                                        $"unknown field '{name}' on '{definition.Name}'"
                                )
                            | None ->
                                let missing =
                                    definition.Fields
                                    |> List.tryFind (fun field -> not (byName.ContainsKey field.Name))

                                match missing with
                                | Some field ->
                                    Error(
                                        diagnostic
                                            "SEM036"
                                            tree
                                            range
                                            $"missing field '{field.Name}' on '{definition.Name}'"
                                    )
                                | None ->
                                    let boundFields =
                                        definition.Fields
                                        |> List.map (fun field ->
                                            let _, syntax = byName[field.Name]
                                            field, bindTransfer field.Type syntax)

                                    match
                                        boundFields
                                        |> List.tryPick (fun (_, value) ->
                                            match value with
                                            | Error problem -> Some problem
                                            | Ok _ -> None)
                                    with
                                    | Some problem -> Error problem
                                    | None ->
                                        let values =
                                            boundFields
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok value -> Some(field, value)
                                                | Error _ -> None)

                                        if transferPrecedesExit (values |> List.map snd) then
                                            Error(
                                                diagnostic
                                                    "SEM173"
                                                    tree
                                                    range
                                                    "owning aggregate transfer must follow every operation that can exit"
                                            )
                                        else
                                            match
                                                values |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                                            with
                                            | Some(field, _) ->
                                                Error(
                                                    diagnostic
                                                        "SEM037"
                                                        tree
                                                        range
                                                        $"field '{field.Name}' has the wrong type"
                                                )
                                            | None ->
                                                Ok
                                                    { Kind =
                                                        BoundProduct(
                                                            typeId,
                                                            values
                                                            |> List.map (fun (field, value) -> field.FieldId, value)
                                                        )
                                                      Type = typeId
                                                      Origin = range }
            | BracketExpression((NameExpression receiverName as receiverSyntax), [ item ], _) when
                locals.ContainsKey receiverName.Text
                && (tryFixedArray locals[receiverName.Text].Type |> Option.isSome)
                ->
                let local = locals[receiverName.Text]
                let array = tryFixedArray local.Type |> Option.get

                let indexSyntax =
                    match item.Tokens with
                    | [ token ] when token.Kind = Integer -> Some(IntegerExpression token)
                    | [ token ] when token.Kind = Identifier -> Some(NameExpression token)
                    | _ -> None

                match indexSyntax with
                | None ->
                    Error(
                        diagnostic
                            "SEM218"
                            tree
                            item.Range
                            "fixed-array index currently requires one usize value or integer literal"
                    )
                | Some indexSyntax ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression indexSyntax
                        |> Result.bind (fun index ->
                            match index.Kind with
                            | BoundUnsignedConstant value when value >= array.Length ->
                                Error(diagnostic "SEM219" tree item.Range "fixed-array index is out of bounds")
                            | _ ->
                                let resultType =
                                    if isCopy Set.empty array.ElementTypeId then
                                        array.ElementTypeId
                                    else
                                        requestBuiltinApplication BuiltinView array.ElementTypeId

                                Ok
                                    { Kind = BoundBinary(receiver, BoundFixedArrayIndex, index)
                                      Type = resultType
                                      Origin = range }))
            | BracketExpression(receiverSyntax, [ item ], _) ->
                bindExpression receiverSyntax
                |> Result.bind (fun receiver ->
                    match tryFixedArray receiver.Type with
                    | None ->
                        Error(
                            diagnostic
                                "SEM079"
                                tree
                                range
                                "bracket suffix is neither a generic application nor an index"
                        )
                    | Some array ->
                        let indexSyntax =
                            match item.Tokens with
                            | [ token ] when token.Kind = Integer -> Some(IntegerExpression token)
                            | [ token ] when token.Kind = Identifier -> Some(NameExpression token)
                            | _ -> None

                        match indexSyntax with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM218"
                                    tree
                                    item.Range
                                    "fixed-array index currently requires one usize value or integer literal"
                            )
                        | Some indexSyntax ->
                            bindExpected builtins.USize bindExpression indexSyntax
                            |> Result.bind (fun index ->
                                match index.Kind with
                                | BoundUnsignedConstant value when value >= array.Length ->
                                    Error(diagnostic "SEM219" tree item.Range "fixed-array index is out of bounds")
                                | _ ->
                                    let resultType =
                                        if isCopy Set.empty array.ElementTypeId then
                                            array.ElementTypeId
                                        else
                                            requestBuiltinApplication BuiltinView array.ElementTypeId

                                    Ok
                                        { Kind = BoundBinary(receiver, BoundFixedArrayIndex, index)
                                          Type = resultType
                                          Origin = range }))
            | MemberExpression((NameExpression typeName as typeExpression), Some caseName, _) when
                knownTypes.ContainsKey typeName.Text
                ->
                bindEmptyCase typeExpression caseName
            | MemberExpression((BracketExpression(NameExpression typeName, _, _) as typeExpression), Some caseName, _) when
                knownTypes.ContainsKey typeName.Text
                ->
                bindEmptyCase typeExpression caseName
            | MemberExpression(receiverSyntax, name, _) ->
                match name, bindExpression receiverSyntax with
                | None, _ -> Error(diagnostic "SEM038" tree range "member name is missing")
                | _, Error problem -> Error problem
                | Some name, Ok receiver ->
                    let receiverKind =
                        tryDefinition receiver.Type
                        |> Option.map _.Kind
                        |> Option.orElseWith (fun () -> resolveBuiltinApplication receiver.Type |> Option.map fst)

                    match
                        receiverKind
                        |> Option.filter (fun definition ->
                            match definition with
                            | OpaqueType _ -> isLocalType receiver.Type
                            | _ -> true)
                        |> Option.bind (fun definition ->
                            match definition with
                            | ViewType payload
                            | MutViewType payload -> tryDefinition payload
                            | _ -> tryDefinition receiver.Type)
                        |> Option.bind (fun definition ->
                            definition.Fields |> List.tryFind (fun field -> field.Name = name.Text))
                    with
                    | None -> Error(diagnostic "SEM039" tree name.Range $"type has no field '{name.Text}'")
                    | Some field ->
                        let resultType =
                            match expectedType |> Option.bind tryDefinition with
                            | Some { Kind = ViewType payload } when payload = field.Type -> expectedType.Value
                            | Some { Kind = MutViewType payload } when
                                payload = field.Type && mutableSyntax receiverSyntax
                                ->
                                expectedType.Value
                            | _ when
                                isCopy Set.empty field.Type
                                || (match tryDefinition field.Type |> Option.map _.Kind with
                                    | Some(ViewType _)
                                    | Some(MutViewType _) -> true
                                    | _ -> false)
                                ->
                                field.Type
                            | _ ->
                                match receiverKind with
                                | Some(ViewType _) -> requestBuiltinApplication BuiltinView field.Type
                                | Some(MutViewType _) -> requestBuiltinApplication BuiltinMutView field.Type
                                | _ -> field.Type

                        Ok
                            { Kind = BoundField(receiver, field.FieldId)
                              Type = resultType
                              Origin = range }
            | BracketExpression(_, _, _) ->
                Error(diagnostic "SEM079" tree range "bracket suffix is neither a generic application nor an index")
            | IsExpression(subject, pattern, _) ->
                match bindExpression subject with
                | Error problem -> Error problem
                | Ok subject when isBox subject.Type ->
                    Error(diagnostic "SEM153" tree range "Box pattern subject requires owner provenance")
                | Ok subject ->
                    bindPattern subject.Type false pattern
                    |> Result.map (fun pattern ->
                        let subjectLocal, next = SemanticContext.addLocal context
                        context <- next
                        let resultLocal, next = SemanticContext.addLocal context
                        context <- next

                        { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                          Type = builtins.Bool
                          Origin = range })
            | MatchExpression(subjectSyntax, arms, _) ->
                match bindExpression subjectSyntax with
                | Error problem -> Error problem
                | Ok subject when isBox subject.Type ->
                    Error(diagnostic "SEM153" tree range "Box match subject requires owner provenance")
                | Ok subject ->
                    let boundArms = ResizeArray<BoundMatchArm>()
                    let covered = HashSet<string>(StringComparer.Ordinal)
                    let coveredCases = HashSet<CaseId>()
                    let mutable wildcardCovered = false
                    let mutable productCovered = false
                    let outer = localNames ()
                    let initial = availability outer
                    let initialUses = armedUses
                    let armStates = ResizeArray<Map<string, bool>>()
                    let mutable inferredArmType = expectedType

                    let rec coverageKey pattern =
                        match pattern with
                        | BoundWildcard
                        | BoundBinding _ -> "*"
                        | BoundInt32Pattern value -> $"i:{value}"
                        | BoundInt32RangePattern(lower, upper, inclusive) -> $"r:{lower}:{upper}:{inclusive}"
                        | BoundBooleanPattern value -> $"b:{value}"
                        | BoundCasePattern(_, caseId, payload) ->
                            let payloadKey = payload |> List.map coverageKey |> String.concat ","
                            $"c:{CaseId.value caseId}({payloadKey})"
                        | BoundProductPattern(typeId, fields) ->
                            let fieldKey =
                                fields
                                |> List.map (fun (fieldId, fieldPattern) ->
                                    $"{FieldId.value fieldId}:{coverageKey fieldPattern}")
                                |> String.concat ","

                            $"p:{TypeId.value typeId}({fieldKey})"

                    let rec payloadIrrefutable pattern =
                        match pattern with
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let irrefutable pattern =
                        match pattern with
                        | BoundCasePattern(_, _, payload) -> payload |> List.forall payloadIrrefutable
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let caseIdentity pattern =
                        match pattern with
                        | BoundCasePattern(_, caseId, _) -> Some caseId
                        | _ -> None

                    for arm in arms do
                        restoreAvailability initial
                        armedUses <- initialUses

                        match bindPattern subject.Type true arm.Pattern with
                        | Error problem -> errors.Add problem
                        | Ok pattern ->
                            let bindArmCondition syntax =
                                match syntax with
                                | IsExpression(conditionSubjectSyntax, conditionPatternSyntax, _) ->
                                    match bindExpression conditionSubjectSyntax with
                                    | Error problem -> Error problem
                                    | Ok conditionSubject when isNonCopyViewField conditionSubject ->
                                        Error(
                                            diagnostic
                                                "SEM206"
                                                tree
                                                (expressionRange syntax)
                                                "non-Copy View field cannot bind an owning pattern"
                                        )
                                    | Ok conditionSubject when isBox conditionSubject.Type ->
                                        Error(
                                            diagnostic
                                                "SEM153"
                                                tree
                                                (expressionRange syntax)
                                                "Box pattern subject requires owner provenance"
                                        )
                                    | Ok conditionSubject ->
                                        bindPattern conditionSubject.Type true conditionPatternSyntax
                                        |> Result.map (fun conditionPattern ->
                                            let subjectLocal, next = SemanticContext.addLocal context
                                            context <- next
                                            let resultLocal, next = SemanticContext.addLocal context
                                            context <- next

                                            { Kind =
                                                BoundIs(conditionSubject, subjectLocal, conditionPattern, resultLocal)
                                              Type = builtins.Bool
                                              Origin = expressionRange syntax })
                                | _ -> bindExpected builtins.Bool bindExpression syntax

                            let condition = arm.Condition |> Option.map bindArmCondition
                            let afterCondition = availability outer

                            if
                                patternLocals pattern
                                |> List.exists (fun local ->
                                    locals.Values
                                    |> Seq.exists (fun binding -> binding.Id = local && not binding.Available))
                            then
                                errors.Add(
                                    diagnostic "SEM126" tree arm.Range "match condition cannot retire a pattern binding"
                                )

                            if
                                initial
                                |> Map.exists (fun name available -> available && not afterCondition[name])
                            then
                                errors.Add(
                                    diagnostic "SEM126" tree arm.Range "match condition cannot retire an outer binding"
                                )

                            let value =
                                match inferredArmType with
                                | Some expected -> bindExpected expected bindExpression arm.Value
                                | None -> bindExpression arm.Value

                            match condition with
                            | Some(Ok condition) when condition.Type <> builtins.Bool ->
                                errors.Add(diagnostic "SEM061" tree condition.Origin "match arm condition must be bool")
                            | Some(Error problem) -> errors.Add problem
                            | _ -> ()

                            match value with
                            | Error problem -> errors.Add problem
                            | Ok value ->
                                if inferredArmType.IsNone then
                                    match value.Kind with
                                    | BoundFail _
                                    | BoundPanic
                                    | BoundTrap -> ()
                                    | _ -> inferredArmType <- Some value.Type

                                if armedUses <> initialUses then
                                    errors.Add(
                                        diagnostic
                                            "SEM169"
                                            tree
                                            arm.Range
                                            "match arm cannot conditionally consume a resource"
                                    )

                                armStates.Add(availability outer)
                                let key = coverageKey pattern
                                let caseCovered = caseIdentity pattern |> Option.exists coveredCases.Contains

                                if wildcardCovered || productCovered || caseCovered || covered.Contains key then
                                    errors.Add(diagnostic "SEM062" tree arm.Range "unreachable match arm")
                                else
                                    if arm.Condition.IsNone then
                                        covered.Add key |> ignore
                                        wildcardCovered <- key = "*"

                                        match caseIdentity pattern with
                                        | Some caseId when irrefutable pattern -> coveredCases.Add caseId |> ignore
                                        | _ -> ()

                                        match pattern with
                                        | BoundProductPattern _ when irrefutable pattern -> productCovered <- true
                                        | _ -> ()

                                    boundArms.Add(
                                        { Pattern = pattern
                                          Condition =
                                            condition
                                            |> Option.bind (function
                                                | Ok value -> Some value
                                                | Error _ -> None)
                                          Value = value
                                          Origin = arm.Range }
                                    )

                        restoreLocals outer

                    restoreAvailability initial
                    armedUses <- initialUses

                    if armStates.Count > 0 then
                        initial
                        |> Map.iter (fun name _ ->
                            locals[name].Available <- armStates |> Seq.forall (fun state -> state[name]))

                    if boundArms.Count = 0 then
                        Error(diagnostic "SEM063" tree range "match must have at least one valid arm")
                    else
                        let terminalRoot (expression: BoundExpression) =
                            match expression.Kind with
                            | BoundFail _
                            | BoundPanic
                            | BoundTrap -> true
                            | _ -> false

                        let resultType =
                            boundArms
                            |> Seq.tryFind (fun arm -> not (terminalRoot arm.Value))
                            |> Option.map (fun arm -> arm.Value.Type)
                            |> Option.defaultValue boundArms[0].Value.Type

                        let resultArms =
                            boundArms
                            |> Seq.map (fun arm ->
                                if terminalRoot arm.Value then
                                    { arm with
                                        Value = { arm.Value with Type = resultType } }
                                else
                                    arm)
                            |> Seq.toList

                        if resultArms |> List.exists (fun arm -> arm.Value.Type <> resultType) then
                            Error(diagnostic "SEM064" tree range "match arms must have the same result type")
                        else
                            let exhaustive =
                                if wildcardCovered then
                                    true
                                elif subject.Type = builtins.Bool then
                                    covered.Contains "b:True" && covered.Contains "b:False"
                                else
                                    let definition =
                                        match tryDefinition subject.Type with
                                        | Some { Kind = ViewType payload }
                                        | Some { Kind = MutViewType payload } -> tryDefinition payload
                                        | definition -> definition

                                    match definition with
                                    | Some definition when not definition.Cases.IsEmpty ->
                                        definition.Cases |> List.forall (fun case -> coveredCases.Contains case.CaseId)
                                    | Some definition when
                                        definition.Kind = StructType || definition.Kind = ViewStructType
                                        ->
                                        productCovered
                                    | _ -> false

                            if not exhaustive then
                                Error(diagnostic "SEM065" tree range "match is not exhaustive")
                            elif isBox resultType then
                                Error(diagnostic "SEM152" tree range "Box-valued match requires owner provenance")
                            else
                                let aggregateOwner =
                                    not (isCopy Set.empty subject.Type)
                                    && (tryDefinition subject.Type
                                        |> Option.exists (fun definition ->
                                            definition.Kind = StructType || definition.Kind = UnionType))

                                let completeOwner =
                                    aggregateOwner
                                    && (resultArms
                                        |> List.forall (fun arm -> consumesCompleteOwner false subject.Type arm.Pattern))

                                let cleanupSafeOwner =
                                    completeOwner
                                    && (resultArms
                                        |> List.forall (fun arm -> consumesCompleteOwner true subject.Type arm.Pattern))

                                let partialOwner =
                                    aggregateOwner
                                    && not completeOwner
                                    && (resultArms |> List.exists (fun arm -> patternHasBinding arm.Pattern))

                                let retire local =
                                    let disarm = Map.tryFind local.Id armedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses
                                    disarm

                                let rec ownsFreshResult (value: BoundExpression) =
                                    match value.Kind with
                                    | BoundLocal _
                                    | BoundField _
                                    | BoundPass _ -> false
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested) -> ownsFreshResult nested
                                    | _ -> true

                                let boundSubject =
                                    if completeOwner && not cleanupSafeOwner then
                                        Error(
                                            diagnostic
                                                "SEM170"
                                                tree
                                                range
                                                "aggregate pattern cannot bypass an exact cleanup owner"
                                        )
                                    elif partialOwner then
                                        Error(
                                            diagnostic
                                                "SEM207"
                                                tree
                                                range
                                                "partial non-Copy aggregate decomposition has no residual owner"
                                        )
                                    elif completeOwner then
                                        match subject.Kind with
                                        | BoundTransfer(true, _, { Kind = BoundLocal _ }) -> Ok subject
                                        | _ when ownsFreshResult subject -> Ok subject
                                        | _ ->
                                            match subjectSyntax with
                                            | NameExpression name when locals.ContainsKey name.Text ->
                                                let local = locals[name.Text]

                                                let takeAuthority =
                                                    parameters
                                                    |> List.tryFind (fun parameter -> parameter.LocalId = local.Id)
                                                    |> Option.forall (fun parameter -> parameter.Mode = Take)

                                                if not takeAuthority then
                                                    Error(
                                                        diagnostic
                                                            "SEM207"
                                                            tree
                                                            name.Range
                                                            "consuming aggregate match requires Take authority"
                                                    )
                                                elif not local.Available then
                                                    Error(
                                                        diagnostic
                                                            "SEM117"
                                                            tree
                                                            name.Range
                                                            $"binding '{name.Text}' was retired"
                                                    )
                                                else
                                                    Ok
                                                        { subject with
                                                            Kind = BoundTransfer(true, retire local, subject) }
                                            | _ ->
                                                Error(
                                                    diagnostic
                                                        "SEM207"
                                                        tree
                                                        range
                                                        "consuming aggregate match requires an owned local subject"
                                                )
                                    elif aggregateOwner then
                                        Ok subject
                                    else
                                        match subjectSyntax with
                                        | NameExpression name when
                                            locals.ContainsKey name.Text && not (isCopy Set.empty subject.Type)
                                            ->
                                            let local = locals[name.Text]

                                            if local.Available then
                                                retire local |> ignore

                                            Ok subject
                                        | _ -> Ok subject

                                boundSubject
                                |> Result.map (fun subject ->
                                    let subjectLocal, next = SemanticContext.addLocal context
                                    context <- next
                                    let resultLocal, next = SemanticContext.addLocal context
                                    context <- next

                                    { Kind = BoundMatch(subject, subjectLocal, resultArms, resultLocal)
                                      Type = resultType
                                      Origin = range })
            | InvalidExpression _ -> Error(diagnostic "SEM020" tree range "invalid expression")

        and bindTransfer expectedType syntax : Result<BoundExpression, Diagnostic> =
            if isOpaqueReturn expectedType then
                match syntax with
                | PassingExpression(_, _, range) ->
                    Error(
                        diagnostic
                            "SEM183"
                            tree
                            range
                            "explicit transfer into an opaque return requires projected owner disposition"
                    )
                | _ ->
                    bindWithoutExpected bindExpression syntax
                    |> Result.bind (bindOpaqueReturn expectedType)
            else
                bindOrdinaryTransfer expectedType syntax

        and bindOrdinaryTransfer expectedType syntax : Result<BoundExpression, Diagnostic> =
            let explicitTake, operand =
                match syntax with
                | PassingExpression(Take, operand, _) -> true, operand
                | PassingExpression(_, _, range) -> false, InvalidExpression range
                | _ -> false, syntax

            let wholeOwnerFieldRoot syntax =
                match syntax with
                | MemberExpression(NameExpression root, Some field, _) ->
                    match locals.TryGetValue root.Text with
                    | true, local ->
                        tryDefinition local.Type
                        |> Option.bind (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun owned -> owned.Name = field.Text)
                            |> Option.filter (fun owned ->
                                definition.Fields
                                |> List.filter (fun candidate -> candidate.FieldId <> owned.FieldId)
                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                            |> Option.map (fun _ -> root, local))
                    | _ -> None
                | _ -> None

            let rec lookParameterRoot =
                function
                | NameExpression root when locals.ContainsKey root.Text -> lookParameters.Contains locals[root.Text].Id
                | MemberExpression(receiver, Some _, _) -> lookParameterRoot receiver
                | _ -> false

            match operand with
            | InvalidExpression range -> Error(diagnostic "SEM121" tree range "storage transfer cannot use 'change'")
            | _ ->
                (match operand, tryDefinition expectedType |> Option.map _.Kind with
                 | MemberExpression _, (Some(ViewType _) | Some(MutViewType _)) ->
                     bindExpected expectedType bindExpression operand
                 | MemberExpression _, _ -> bindExpression operand
                 | _ -> bindExpected expectedType bindExpression operand)
                |> Result.bind (fun value ->
                    if
                        explicitTake
                        && (match operand with
                            | MemberExpression _ -> wholeOwnerFieldRoot operand |> Option.isNone
                            | _ -> false)
                    then
                        Error(
                            diagnostic
                                "SEM124"
                                tree
                                (expressionRange operand)
                                "field transfer requires consuming its single-field owner"
                        )
                    elif
                        isNonCopyViewField value
                        && not explicitTake
                        && (match tryDefinition expectedType |> Option.map _.Kind with
                            | Some(ViewType _)
                            | Some(MutViewType _) -> false
                            | _ -> true)
                    then
                        Error(
                            diagnostic
                                "SEM206"
                                tree
                                (expressionRange operand)
                                "non-Copy field observation through a View cannot transfer ownership"
                        )
                    elif value.Type <> expectedType then
                        Error(diagnostic "SEM019" tree (expressionRange syntax) "stored value has the wrong type")
                    elif not (isCopy Set.empty expectedType) && lookParameterRoot operand then
                        Error(
                            diagnostic
                                "SEM207"
                                tree
                                (expressionRange operand)
                                "Look parameter ownership cannot be transferred"
                        )
                    elif not explicitTake && not (isMustDrop Set.empty expectedType) then
                        Ok value
                    elif isCopy Set.empty expectedType then
                        Ok value
                    else
                        match operand with
                        | MemberExpression _ when explicitTake ->
                            match wholeOwnerFieldRoot operand with
                            | Some(token, local) when not local.Available ->
                                Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                            | Some(token, local) when deferredLocals.Contains local.Id ->
                                Error(
                                    diagnostic
                                        "SEM155"
                                        tree
                                        token.Range
                                        $"binding '{token.Text}' is required by an active defer"
                                )
                            | Some(_, local) ->
                                let disarm = Map.tryFind local.Id armedUses
                                local.Available <- false
                                local.Retirements <- local.Retirements + 1
                                armedUses <- Map.remove local.Id armedUses

                                Ok
                                    { Kind = BoundTransfer(true, disarm, value)
                                      Type = value.Type
                                      Origin = expressionRange syntax }
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM124"
                                        tree
                                        (expressionRange operand)
                                        "field transfer requires consuming its single-field owner"
                                )
                        | NameExpression token ->
                            match locals.TryGetValue token.Text with
                            | true, local when not local.Available ->
                                Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                            | true, local when explicitTake ->
                                if deferredLocals.Contains local.Id then
                                    Error(
                                        diagnostic
                                            "SEM155"
                                            tree
                                            token.Range
                                            $"binding '{token.Text}' is required by an active defer"
                                    )
                                else
                                    let disarm = Map.tryFind local.Id armedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses

                                    Ok
                                        { Kind = BoundTransfer(true, disarm, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax }
                            | true, local when not (isCopy Set.empty local.Type) ->
                                Error(
                                    diagnostic
                                        "SEM120"
                                        tree
                                        token.Range
                                        $"storage transfer of '{token.Text}' requires explicit 'take'"
                                )
                            | true, _ ->
                                Ok
                                    { Kind = BoundTransfer(false, None, value)
                                      Type = value.Type
                                      Origin = expressionRange syntax }
                            | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                        | _ ->
                            Ok
                                { Kind = BoundTransfer(false, None, value)
                                  Type = value.Type
                                  Origin = expressionRange syntax })

        let rec containsBreakForCurrentLoop statement =
            match statement with
            | BoundBreak _ -> true
            | BoundIf(_, whenTrue, whenFalse, _) ->
                List.exists containsBreakForCurrentLoop whenTrue
                || List.exists containsBreakForCurrentLoop whenFalse
            | BoundBlock(statements, _) -> List.exists containsBreakForCurrentLoop statements
            | BoundWhile _
            | BoundLoop _ -> false
            | _ -> false

        let rec statementDiverges statement =
            match statement with
            | BoundReturn _ -> true
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _) -> expressionDiverges value
            | BoundFieldAssignment(_, value, _) -> expressionDiverges value
            | BoundIf(_, whenTrue, whenFalse, _) -> sequenceDiverges whenTrue && sequenceDiverges whenFalse
            | BoundWhile({ Kind = BoundBooleanConstant true }, body, _)
            | BoundLoop(body, _) when not (List.exists containsBreakForCurrentLoop body) -> true
            | BoundDefer _ -> false
            | BoundBlock(statements, _) -> sequenceDiverges statements
            | _ -> false

        and sequenceDiverges statements =
            statements |> List.exists statementDiverges

        let rec bindStatements (loopDepth: int) (statements: StatementSyntax list) : BoundStatement list =
            statements |> List.choose (bindStatement loopDepth)

        and bindNestedStatements loopDepth statements =
            ownerScopeDepth <- ownerScopeDepth + 1
            let outerDeferredLocals = deferredLocals
            let outerUses = armedUses |> Map.toSeq |> Seq.map fst |> Set.ofSeq

            try
                bindStatements loopDepth statements
            finally
                deferredLocals <- outerDeferredLocals
                armedUses <- armedUses |> Map.filter (fun local _ -> outerUses.Contains local)
                ownerScopeDepth <- ownerScopeDepth - 1

        and bindScopedStatements loopDepth statements =
            let before = locals.Keys |> Seq.toList |> Set.ofList
            let bound = bindNestedStatements loopDepth statements

            locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (locals.Remove >> ignore)

            bound

        and bindStatement (loopDepth: int) (statement: StatementSyntax) : BoundStatement option =
            let rec retainsOwnerLocal (expression: BoundExpression) =
                let many values = values |> List.exists retainsOwnerLocal

                match expression.Kind with
                | BoundLocal localId ->
                    locals.Values
                    |> Seq.exists (fun local -> local.Id = localId && isMustDrop Set.empty local.Type)
                | BoundTransfer(true, _, _)
                | BoundPass(_, Take, true, _, _) -> false
                | BoundTransfer(_, _, value)
                | BoundPass(_, _, _, _, value)
                | BoundOpaquePack(_, value)
                | BoundErasedPack(_, _, value)
                | BoundUnary(_, value)
                | BoundField(value, _)
                | BoundIs(value, _, _, _)
                | BoundFail(_, value, _, _)
                | BoundAttempt(value, _, _, _, _)
                | BoundTryResult(value, _, _, _, _, _, _, _)
                | BoundAwait value -> retainsOwnerLocal value
                | BoundCall _
                | BoundBoxCreate _
                | BoundInterfaceCall _ -> false
                | BoundSumCase(_, _, values)
                | BoundFixedArray values -> many values
                | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                | BoundListReserve(left, right, _)
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) -> many [ left; right ]
                | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
                | BoundProduct(_, fields) -> fields |> List.map snd |> many
                | BoundFixedArrayRepeat(value, _) -> retainsOwnerLocal value
                | BoundMatch(subject, _, arms, _) ->
                    retainsOwnerLocal subject
                    || (arms
                        |> List.exists (fun arm ->
                            (arm.Condition |> Option.exists retainsOwnerLocal)
                            || retainsOwnerLocal arm.Value))
                | _ -> false

            let bindCondition syntax =
                match syntax with
                | IsExpression(subjectSyntax, patternSyntax, _) ->
                    match bindExpression subjectSyntax with
                    | Error problem -> Error problem
                    | Ok subject when isNonCopyViewField subject ->
                        Error(
                            diagnostic
                                "SEM206"
                                tree
                                (expressionRange syntax)
                                "non-Copy View field cannot bind an owning pattern"
                        )
                    | Ok subject when isBox subject.Type ->
                        Error(
                            diagnostic
                                "SEM153"
                                tree
                                (expressionRange syntax)
                                "Box pattern subject requires owner provenance"
                        )
                    | Ok subject ->
                        bindPattern subject.Type true patternSyntax
                        |> Result.map (fun pattern ->
                            let subjectLocal, next = SemanticContext.addLocal context
                            context <- next
                            let resultLocal, next = SemanticContext.addLocal context
                            context <- next

                            { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                              Type = builtins.Bool
                              Origin = expressionRange syntax })
                | _ -> bindExpected builtins.Bool bindExpression syntax

            match statement with
            | UnsafeStatement(reason, body, range) ->
                match reason with
                | None -> None
                | Some reason ->
                    let text = reason.Text.Trim('"')

                    match Ffi.unsafeReason true text with
                    | Error message ->
                        errors.Add(diagnostic "SEM241" tree reason.Range message)
                        None
                    | Ok _ ->
                        let previous = activeUnsafeReason
                        activeUnsafeReason <- Some text

                        try
                            Some(BoundBlock(bindScopedStatements loopDepth body, range))
                        finally
                            activeUnsafeReason <- previous
            | UseStatement(name, initializer, range) ->
                match name, bindExpression initializer with
                | None, _ ->
                    errors.Add(diagnostic "SEM023" tree range "resource binding name is missing")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
                | Some name, Ok value when not (isMustDrop Set.empty value.Type) ->
                    errors.Add(diagnostic "SEM164" tree range "use requires a MustDrop initializer")
                    None
                | Some _, Ok value when
                    (match value.Kind with
                     | BoundUnary(BoundListIntoIter, { Kind = BoundTransfer(true, _, _) })
                     | BoundUnary(BoundSmallListIntoIter, { Kind = BoundTransfer(true, _, _) })
                     | BoundUnary(BoundOwnedArrayFromList, { Kind = BoundPass(_, Take, true, _, _) })
                     | BoundUnary(BoundSharedRetain, _)
                     | BoundUnary(BoundSharedDowngrade, _)
                     | BoundUnary(BoundWeakUpgrade, _)
                     | BoundBinary({ Kind = BoundTransfer(true, _, _) }, BoundFixedArrayIntoIter, _) -> false
                     | _ -> retainsOwnerLocal value)
                    ->
                    errors.Add(diagnostic "SEM171" tree range "use initializer must create a fresh owner")
                    None
                | Some name, Ok value ->
                    match resolveCleanup value.Type with
                    | Error problem ->
                        errors.Add problem
                        None
                    | Ok None ->
                        errors.Add(diagnostic "SEM165" tree range "use requires one exact @cleanup method")
                        None
                    | Ok(Some cleanup) ->
                        match addLocal name.Text value.Type true range with
                        | None -> None
                        | Some local ->
                            let cleanupId, next = SemanticContext.addCleanup context
                            context <- next
                            armedUses <- Map.add local cleanupId armedUses
                            Some(BoundUse(cleanupId, local, cleanup.FunctionId, value, range))
            | BindingStatement(kind, name, annotation, value, range) ->
                let declared = annotation |> Option.map (fun syntax -> resolveType (Some syntax))

                let boundValue =
                    match declared with
                    | Some(Ok type') -> bindExpected type' bindExpression value
                    | _ -> bindExpression value

                match name, boundValue with
                | Some name, Ok value ->
                    match declared with
                    | _ when isNonCopyViewField value ->
                        errors.Add(
                            diagnostic
                                "SEM206"
                                tree
                                range
                                "non-Copy field observation through a View cannot transfer ownership"
                        )

                        None
                    | _ when value.Type = builtins.Allocator ->
                        errors.Add(
                            diagnostic "SEM148" tree range "Allocator can only be transported through using parameters"
                        )

                        None
                    | _ when isMustDrop Set.empty value.Type ->
                        errors.Add(
                            diagnostic "SEM166" tree range "MustDrop values must be bound with use or transferred"
                        )

                        None
                    | _ when
                        isBox value.Type
                        && (match value.Kind with
                            | BoundLocal _ -> true
                            | _ -> false)
                        ->
                        errors.Add(diagnostic "SEM149" tree range "Box assignment requires ownership transfer")
                        None
                    | _ when
                        isBox value.Type
                        && ownerScopeDepth > 0
                        && not (name.Text.StartsWith("<for:", StringComparison.Ordinal))
                        ->
                        errors.Add(
                            diagnostic
                                "SEM151"
                                tree
                                range
                                "Box owners are not admitted in nested control scopes before edge cleanup"
                        )

                        None
                    | Some(Error problem) ->
                        errors.Add problem
                        None
                    | Some(Ok type') when type' <> value.Type ->
                        errors.Add(
                            diagnostic "SEM022" tree range $"binding '{name.Text}' initializer has the wrong type"
                        )

                        None
                    | _ ->
                        addLocal name.Text value.Type (kind = Mutable) range
                        |> Option.map (fun id -> BoundLocalDeclaration(id, (kind = Mutable), value, range))
                | None, _ ->
                    errors.Add(diagnostic "SEM023" tree range "binding name is missing")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
            | AssignmentStatement(name, value, range) ->
                let local = locals.TryGetValue name.Text

                let boundValue =
                    match local with
                    | true, local -> bindExpected local.Type bindExpression value
                    | _ -> bindExpression value

                match local, boundValue with
                | (true, local), Ok value when not local.Mutable ->
                    errors.Add(diagnostic "SEM024" tree name.Range $"cannot assign immutable binding '{name.Text}'")
                    None
                | (true, local), Ok _ when armedUses.ContainsKey local.Id ->
                    errors.Add(diagnostic "SEM171" tree range "use owner cannot be replaced")
                    None
                | (true, local), Ok value when local.Type <> value.Type ->
                    errors.Add(diagnostic "SEM025" tree range $"assignment to '{name.Text}' has the wrong type")
                    None
                | (true, _), Ok value when isNonCopyViewField value ->
                    errors.Add(
                        diagnostic
                            "SEM206"
                            tree
                            range
                            "non-Copy field observation through a View cannot transfer ownership"
                    )

                    None
                | (true, local), Ok _ when isBox local.Type ->
                    errors.Add(diagnostic "SEM149" tree range "Box assignment is not admitted before owner replacement")
                    None
                | (true, _), Ok value when not (Set.isEmpty (armedLocals value)) ->
                    errors.Add(diagnostic "SEM171" tree range "use owner cannot escape into storage")
                    None
                | (true, local), Ok value ->
                    local.Available <- true
                    Some(BoundAssignment(local.Id, value, range))
                | (false, _), _ ->
                    errors.Add(diagnostic "SEM015" tree name.Range $"unknown value '{name.Text}'")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
            | FieldAssignmentStatement(target, value, range) ->
                let boundTarget = bindExpression target

                let rootLocal (expression: BoundExpression) =
                    let rec find (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundLocal local -> Some local
                        | BoundField(receiver, _) -> find receiver
                        | _ -> None

                    find expression

                let rec writesThroughMutView (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundField(receiver, _) ->
                        match tryDefinition receiver.Type |> Option.map _.Kind with
                        | Some(MutViewType _) -> true
                        | Some(ViewType _) -> false
                        | _ -> writesThroughMutView receiver
                    | _ -> false

                let rec crossesSharedView (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundField(receiver, _) ->
                        match tryDefinition receiver.Type |> Option.map _.Kind with
                        | Some(ViewType _) -> true
                        | _ -> crossesSharedView receiver
                    | _ -> false

                let boundValue =
                    match boundTarget with
                    | Ok target -> bindExpected target.Type bindExpression value
                    | Error _ -> bindExpression value

                match boundTarget, boundValue with
                | Error problem, _
                | _, Error problem ->
                    errors.Add problem
                    None
                | Ok target, Ok value ->
                    match target.Kind, rootLocal target with
                    | BoundField _, Some localId ->
                        match locals.Values |> Seq.tryFind (fun local -> local.Id = localId) with
                        | Some _ when crossesSharedView target ->
                            errors.Add(diagnostic "SEM202" tree range "field assignment cannot cross a shared View")
                            None
                        | Some local when not local.Mutable && not (writesThroughMutView target) ->
                            errors.Add(diagnostic "SEM202" tree range "field assignment requires a mutable root")
                            None
                        | Some local when not local.Available ->
                            errors.Add(diagnostic "SEM117" tree range "field assignment root was retired")
                            None
                        | Some _ when not (isCopy Set.empty target.Type) ->
                            errors.Add(
                                diagnostic
                                    "SEM203"
                                    tree
                                    range
                                    "field owner replacement is not admitted for non-Copy values"
                            )

                            None
                        | Some _ when not (Set.isEmpty (armedLocals value)) ->
                            errors.Add(diagnostic "SEM171" tree range "use owner cannot escape into storage")
                            None
                        | Some _ -> Some(BoundFieldAssignment(target, value, range))
                        | None ->
                            errors.Add(diagnostic "SEM202" tree range "field assignment requires a local root")
                            None
                    | _ ->
                        errors.Add(diagnostic "SEM202" tree range "assignment target is not a field place")
                        None
            | ExpressionStatement(value, range) ->
                match bindExpression value with
                | Ok value ->
                    match value.Kind with
                    | BoundFail _
                    | BoundPanic
                    | BoundTrap ->
                        validateMustDropExit false range
                        Some(BoundExpressionStatement(value, range))
                    | _ when isMustDrop Set.empty value.Type ->
                        errors.Add(diagnostic "SEM167" tree range "MustDrop result cannot be discarded")
                        None
                    | _ when isBox value.Type ->
                        errors.Add(diagnostic "SEM149" tree range "Box result requires an owning binding")
                        None
                    | _ -> Some(BoundExpressionStatement(value, range))
                | Error problem ->
                    errors.Add problem
                    None
            | ReturnStatement(Some value, range) ->
                match bindTransfer header.ResultType value with
                | Ok value when value.Type = header.ResultType ->
                    validateMustDropExit false range
                    let returnLocal, next = SemanticContext.addLocal context
                    context <- next
                    Some(BoundReturn(returnLocal, value, range))
                | Ok _ ->
                    errors.Add(diagnostic "SEM026" tree range "return value has the wrong type")
                    None
                | Error problem ->
                    errors.Add problem
                    None
            | ReturnStatement(None, range) ->
                if header.ResultType = builtins.Unit then
                    validateMustDropExit false range
                    let returnLocal, next = SemanticContext.addLocal context
                    context <- next

                    Some(
                        BoundReturn(
                            returnLocal,
                            { Kind = BoundUnitConstant
                              Type = builtins.Unit
                              Origin = range },
                            range
                        )
                    )
                else
                    errors.Add(diagnostic "SEM027" tree range "return value is required")
                    None
            | IfStatement(condition, whenTrue, whenFalse, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let initial = availability before
                    let initialUses = armedUses
                    let boundTrue = bindNestedStatements loopDepth whenTrue
                    let afterTrue = availability before
                    let afterTrueUses = armedUses
                    restoreLocals before
                    restoreAvailability initial
                    armedUses <- initialUses
                    let boundFalse = bindNestedStatements loopDepth whenFalse
                    let afterFalse = availability before
                    let afterFalseUses = armedUses
                    restoreLocals before

                    let trueDiverges = sequenceDiverges boundTrue
                    let falseDiverges = sequenceDiverges boundFalse

                    if not trueDiverges && not falseDiverges then
                        before
                        |> Seq.filter (fun name ->
                            isMustDrop Set.empty locals[name].Type && afterTrue[name] <> afterFalse[name])
                        |> Seq.iter (fun _ ->
                            errors.Add(
                                diagnostic "SEM169" tree range "MustDrop ownership differs across control-flow join"
                            ))

                    armedUses <-
                        match trueDiverges, falseDiverges with
                        | true, false -> afterFalseUses
                        | false, true -> afterTrueUses
                        | false, false when afterTrueUses = afterFalseUses -> afterTrueUses
                        | false, false ->
                            errors.Add(
                                diagnostic "SEM169" tree range "resource ownership differs across control-flow join"
                            )

                            Map.empty
                        | true, true -> initialUses

                    initial
                    |> Map.iter (fun name available ->
                        locals[name].Available <-
                            match trueDiverges, falseDiverges with
                            | true, false -> afterFalse[name]
                            | false, true -> afterTrue[name]
                            | false, false -> afterTrue[name] && afterFalse[name]
                            | true, true -> available)

                    Some(BoundIf(condition, boundTrue, boundFalse, range))
                | Ok condition ->
                    restoreLocals before
                    errors.Add(diagnostic "SEM021" tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    errors.Add problem
                    None
            | AwaitForStatement(pattern, source, body, range) ->
                let markNext (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundIs(next, pattern, locals, bindings) ->
                        match next.Kind with
                        | BoundCall _
                        | BoundInterfaceCall _ ->
                            { expression with
                                Kind =
                                    BoundIs(
                                        { Kind = BoundAwait next
                                          Type = next.Type
                                          Origin = next.Origin },
                                        pattern,
                                        locals,
                                        bindings
                                    ) }
                        | _ -> expression
                    | _ -> expression

                let rec markLoop (statement: BoundStatement) =
                    match statement with
                    | BoundWhile(condition, body, origin) -> BoundWhile(markNext condition, body, origin)
                    | BoundBlock(statements, origin) -> BoundBlock(List.map markLoop statements, origin)
                    | statement -> statement

                bindStatement loopDepth (ForStatement(pattern, source, body, range))
                |> Option.map (markLoop >> fun statement -> BoundAwaitFor([ statement ], range))
            | ForStatement(pattern, source, body, range) ->
                let token kind text =
                    { Kind = kind
                      Text = text
                      Range = range }

                let iteratorName = token Identifier $"<for:{range.Start}>"
                let sourceName = token Identifier $"<for-source:{range.Start}>"

                let alreadyIterator =
                    match source with
                    | CallExpression(MemberExpression(_, Some methodName, _), [], _) ->
                        methodName.Text = "Iter"
                        || methodName.Text = "Mut"
                        || methodName.Text = "IntoIter"
                    | PassingExpression(Take, CallExpression(MemberExpression(_, Some methodName, _), [], _), _) ->
                        methodName.Text = "IntoIter"
                    | NameExpression name when
                        locals.ContainsKey name.Text
                        && tryFixedArray locals[name.Text].Type |> Option.isSome
                        ->
                        false
                    | NameExpression name when locals.ContainsKey name.Text ->
                        match tryDefinition locals[name.Text].Type with
                        | Some { Kind = SpanType _ }
                        | Some { Kind = MutableSpanType _ }
                        | Some { Kind = ListType _ }
                        | Some { Kind = OwnedArrayType _ }
                        | Some { Kind = SmallListType _ } -> false
                        | _ -> true
                    | _ -> false

                let consumingIterable =
                    match source with
                    | PassingExpression(Take, _, _) -> not alreadyIterator
                    | _ -> false

                let consumingIterator =
                    match source with
                    | CallExpression(MemberExpression(_, Some methodName, _), [], _)
                    | PassingExpression(Take, CallExpression(MemberExpression(_, Some methodName, _), [], _), _) ->
                        methodName.Text = "IntoIter"
                    | _ -> false

                let iterableSource =
                    match source with
                    | PassingExpression(Take, value, _) -> value
                    | _ -> source

                let consumingMustDrop =
                    match iterableSource with
                    | NameExpression name when locals.ContainsKey name.Text ->
                        match tryDefinition locals[name.Text].Type with
                        | Some { Kind = ListType payload }
                        | Some { Kind = OwnedArrayType payload }
                        | Some { Kind = SmallListType(payload, _, _) } -> isMustDrop Set.empty payload
                        | _ ->
                            tryFixedArray locals[name.Text].Type
                            |> Option.exists (fun array -> isMustDrop Set.empty array.ElementTypeId)
                    | _ -> false

                let rec isLocalPlace =
                    function
                    | NameExpression name -> locals.ContainsKey name.Text
                    | MemberExpression(receiver, Some _, _) -> isLocalPlace receiver
                    | _ -> false

                let directIterablePlace = isLocalPlace source && not alreadyIterator
                let directIteratorPlace = isLocalPlace source && alreadyIterator

                let iterator =
                    CallExpression(
                        MemberExpression(
                            (if directIterablePlace || consumingIterable then
                                 iterableSource
                             else
                                 NameExpression sourceName),
                            Some(token Identifier (if consumingIterable then "IntoIter" else "Iter")),
                            range
                        ),
                        [],
                        range
                    )

                let next =
                    CallExpression(
                        MemberExpression(
                            (if directIteratorPlace then
                                 source
                             else
                                 NameExpression iteratorName),
                            Some(token Identifier "Next"),
                            range
                        ),
                        [],
                        range
                    )

                let condition =
                    IsExpression(next, CasePattern(None, Some(token Identifier "Some"), [ pattern ], range), range)

                let desugared =
                    if directIteratorPlace then
                        [ WhileStatement(condition, body, range) ]
                    elif consumingIterable then
                        [ (if consumingMustDrop then
                               UseStatement(Some iteratorName, iterator, range)
                           else
                               BindingStatement(Mutable, Some iteratorName, None, iterator, range))
                          WhileStatement(condition, body, range) ]
                    elif alreadyIterator then
                        [ (if consumingIterator then
                               UseStatement(Some iteratorName, source, range)
                           else
                               BindingStatement(Mutable, Some iteratorName, None, source, range))
                          WhileStatement(condition, body, range) ]
                    elif directIterablePlace then
                        [ BindingStatement(Mutable, Some iteratorName, None, iterator, range)
                          WhileStatement(condition, body, range) ]
                    else
                        [ BindingStatement(Immutable, Some sourceName, None, source, range)
                          BindingStatement(Mutable, Some iteratorName, None, iterator, range)
                          WhileStatement(condition, body, range) ]

                Some(BoundBlock(bindScopedStatements loopDepth desugared, range))
            | WhileStatement(condition, body, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList
                let beforeCondition = availability before
                let beforeRetirements = retirements before
                let beforeUses = armedUses

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let afterCondition = availability before
                    let afterConditionRetirements = retirements before

                    if armedUses <> beforeUses then
                        errors.Add(diagnostic "SEM169" tree condition.Origin "loop condition cannot consume a resource")

                    if
                        beforeRetirements
                        |> Map.exists (fun name count -> afterConditionRetirements[name] > count)
                    then
                        errors.Add(diagnostic "SEM123" tree condition.Origin "loop condition cannot retire a binding")

                    let boundBody = bindNestedStatements (loopDepth + 1) body
                    let afterBody = availability before
                    let afterBodyRetirements = retirements before

                    if
                        afterConditionRetirements
                        |> Map.exists (fun name count -> afterBodyRetirements[name] > count)
                    then
                        errors.Add(diagnostic "SEM123" tree range "loop body cannot retire an outer binding")

                    if armedUses <> beforeUses then
                        errors.Add(diagnostic "SEM169" tree range "loop body cannot consume an outer resource")

                    restoreLocals before
                    armedUses <- beforeUses

                    beforeCondition
                    |> Map.iter (fun name available -> locals[name].Available <- available && afterBody[name])

                    Some(BoundWhile(condition, boundBody, range))
                | Ok condition ->
                    restoreLocals before
                    errors.Add(diagnostic "SEM021" tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    errors.Add problem
                    None
            | LoopStatement(body, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList
                let initial = availability before
                let beforeRetirements = retirements before
                let beforeUses = armedUses
                let bound = bindNestedStatements (loopDepth + 1) body
                let afterBody = availability before
                let afterRetirements = retirements before

                if
                    beforeRetirements
                    |> Map.exists (fun name count -> afterRetirements[name] > count)
                then
                    errors.Add(diagnostic "SEM123" tree range "loop body cannot retire an outer binding")

                if armedUses <> beforeUses then
                    errors.Add(diagnostic "SEM169" tree range "loop body cannot consume an outer resource")

                restoreLocals before
                armedUses <- beforeUses

                initial
                |> Map.iter (fun name available -> locals[name].Available <- available && afterBody[name])

                Some(BoundLoop(bound, range))
            | BreakStatement range when loopDepth > 0 -> Some(BoundBreak range)
            | ContinueStatement range when loopDepth > 0 -> Some(BoundContinue range)
            | BreakStatement range ->
                errors.Add(diagnostic "SEM028" tree range "break is only valid inside a loop")
                None
            | ContinueStatement range ->
                errors.Add(diagnostic "SEM029" tree range "continue is only valid inside a loop")
                None
            | DeferStatement(actions, range) ->
                let rec transfersControl statement =
                    match statement with
                    | ReturnStatement _
                    | BreakStatement _
                    | ContinueStatement _ -> true
                    | IfStatement(_, yes, no, _) -> List.exists transfersControl yes || List.exists transfersControl no
                    | ForStatement(_, _, body, _) -> List.exists transfersControl body
                    | WhileStatement(_, body, _)
                    | LoopStatement(body, _)
                    | DeferStatement(body, _)
                    | BlockStatement(body, _) -> List.exists transfersControl body
                    | _ -> false

                let outerNames = locals.Keys |> Seq.toList |> Set.ofList
                let beforeActions = availability outerNames
                let beforeUses = armedUses
                let boundActions = bindNestedStatements loopDepth actions

                let captureModes = Dictionary<LocalId, PassingMode * bool * CleanupId option>()

                let capture (local: LocalId) (mode: PassingMode) (cleanup: CleanupId option) =
                    if outerNames |> Seq.exists (fun name -> locals[name].Id = local) then
                        match captureModes.TryGetValue local with
                        | true, (previous, conflict, previousCleanup) ->
                            let conflict =
                                conflict
                                || (previous = Change && mode = Take)
                                || (previous = Take && mode = Change)
                                || (cleanup.IsSome && previousCleanup.IsSome && cleanup <> previousCleanup)

                            let mode =
                                if previous = Take || mode = Take then Take
                                elif previous = Change || mode = Change then Change
                                else Look

                            captureModes[local] <- mode, conflict, (cleanup |> Option.orElse previousCleanup)
                        | _ -> captureModes.Add(local, (mode, false, cleanup))

                let rec captureExpression (expression: BoundExpression) =
                    let many values = values |> List.iter captureExpression

                    let rec rootLocal (value: BoundExpression) =
                        match value.Kind with
                        | BoundLocal local -> Some local
                        | BoundField(receiver, _) -> rootLocal receiver
                        | _ -> None

                    match expression.Kind with
                    | BoundLocal local -> capture local Look None
                    | BoundTransfer(retires, cleanup, { Kind = BoundLocal local }) ->
                        capture local (if retires then Take else Look) cleanup
                    | BoundTransfer(_, _, value)
                    | BoundOpaquePack(_, value)
                    | BoundErasedPack(_, _, value) -> captureExpression value
                    | BoundPass(_, mode, retires, cleanup, { Kind = BoundLocal local }) ->
                        capture
                            local
                            (if retires then Take
                             elif mode = Change then Change
                             else Look)
                            cleanup
                    | BoundPass(_, Change, false, cleanup, value) ->
                        match rootLocal value with
                        | Some local -> capture local Change cleanup
                        | None -> captureExpression value
                    | BoundPass(_, _, _, _, value) -> captureExpression value
                    | BoundCall(_, _, _, values)
                    | BoundBoxCreate(_, _, values)
                    | BoundInterfaceCall(_, _, _, _, _, values)
                    | BoundSumCase(_, _, values) -> many values
                    | BoundUnary(_, value)
                    | BoundField(value, _)
                    | BoundIs(value, _, _, _) -> captureExpression value
                    | BoundBinary(left, _, right) ->
                        captureExpression left
                        captureExpression right
                    | BoundProduct(_, fields) -> fields |> List.iter (snd >> captureExpression)
                    | BoundFixedArray values -> many values
                    | BoundFixedArrayRepeat(value, _) -> captureExpression value
                    | BoundMatch(subject, _, arms, _) ->
                        captureExpression subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter captureExpression
                            captureExpression arm.Value)
                    | BoundFail(_, value, _, _)
                    | BoundTryResult(value, _, _, _, _, _, _, _)
                    | BoundAttempt(value, _, _, _, _) -> captureExpression value
                    | BoundCatch(value, _, handler, _) ->
                        captureExpression value
                        captureExpression handler
                    | _ -> ()

                let rec captureStatement statement =
                    match statement with
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> captureExpression value
                    | BoundAssignment(local, value, _) ->
                        capture local Change None
                        captureExpression value
                    | BoundFieldAssignment(target, value, _) ->
                        target |> expressionLocals |> List.iter (fun local -> capture local Change None)
                        captureExpression value
                    | BoundIf(condition, yes, no, _) ->
                        captureExpression condition
                        List.iter captureStatement yes
                        List.iter captureStatement no
                    | BoundWhile(condition, body, _) ->
                        captureExpression condition
                        List.iter captureStatement body
                    | BoundLoop(body, _)
                    | BoundBlock(body, _) -> List.iter captureStatement body
                    | BoundDefer(_, _, captures, _) ->
                        captures
                        |> List.iter (fun (local, mode, _, cleanup) -> capture local mode cleanup)
                    | BoundUse(_, _, _, value, _) -> captureExpression value
                    | _ -> ()

                boundActions |> List.iter captureStatement
                restoreLocals outerNames

                let conflicting =
                    captureModes
                    |> Seq.tryFind (fun pair ->
                        let _, conflict, _ = pair.Value
                        conflict)

                if
                    actions.IsEmpty
                    || boundActions.Length <> actions.Length
                    || List.exists transfersControl actions
                then
                    errors.Add(
                        diagnostic
                            "SEM154"
                            tree
                            range
                            "defer requires a non-empty synchronous action without return, break, or continue"
                    )

                    restoreAvailability beforeActions
                    armedUses <- beforeUses
                    None
                elif conflicting.IsSome then
                    errors.Add(
                        diagnostic "SEM154" tree range "one defer capture cannot require both Change and Take authority"
                    )

                    restoreAvailability beforeActions
                    armedUses <- beforeUses
                    None
                else
                    let cleanupId, next = SemanticContext.addCleanup context
                    context <- next
                    let functionId, bodyId = allocateFunctionBody ()

                    let captures =
                        captureModes
                        |> Seq.map (fun pair ->
                            let local = pair.Key
                            let mode, _, cleanup = pair.Value
                            let binding = locals.Values |> Seq.find (fun binding -> binding.Id = local)
                            local, mode, binding.Type, cleanup)
                        |> Seq.sortBy (fun (local, _, _, _) -> LocalId.value local)
                        |> Seq.toList

                    restoreAvailability beforeActions
                    armedUses <- beforeUses

                    deferredLocals <-
                        captures
                        |> List.map (fun (local, _, _, _) -> local)
                        |> Set.ofList
                        |> Set.union deferredLocals

                    let captureParameters = ResizeArray<LocalId * LocalId>()

                    let parameters =
                        captures
                        |> List.map (fun (outerLocal, mode, typeId, _) ->
                            let parameterLocal, next = SemanticContext.addLocal context
                            context <- next
                            captureParameters.Add(outerLocal, parameterLocal)

                            { LocalId = parameterLocal
                              Name = "$capture"
                              Role = Ordinary
                              Mode = mode
                              Type = typeId
                              Origin = range })

                    let captureParameters = captureParameters |> Seq.toList |> Map.ofList

                    let outerCleanupIds =
                        captures |> List.choose (fun (_, _, _, cleanup) -> cleanup) |> Set.ofList

                    let transferredCleanup cleanup =
                        cleanup
                        |> Option.filter (fun cleanupId -> not (outerCleanupIds.Contains cleanupId))

                    let local localId =
                        Map.tryFind localId captureParameters |> Option.defaultValue localId

                    let rec rewriteExpression (expression: BoundExpression) =
                        let rewriteMany values = values |> List.map rewriteExpression

                        let kind =
                            match expression.Kind with
                            | BoundLocal localId -> BoundLocal(local localId)
                            | BoundTransfer(retires, cleanup, value) ->
                                BoundTransfer(retires, transferredCleanup cleanup, rewriteExpression value)
                            | BoundOpaquePack(implementer, value) ->
                                BoundOpaquePack(implementer, rewriteExpression value)
                            | BoundErasedPack(implementer, interfaceId, value) ->
                                BoundErasedPack(implementer, interfaceId, rewriteExpression value)
                            | BoundPass(index, mode, retires, cleanup, value) ->
                                BoundPass(index, mode, retires, transferredCleanup cleanup, rewriteExpression value)
                            | BoundCall(target, failureType, failure, values) ->
                                BoundCall(target, failureType, failure, rewriteMany values)
                            | BoundBoxCreate(payloadType, failure, values) ->
                                BoundBoxCreate(payloadType, failure, rewriteMany values)
                            | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, values) ->
                                BoundInterfaceCall(
                                    subject,
                                    interfaceId,
                                    target,
                                    failureType,
                                    failure,
                                    rewriteMany values
                                )
                            | BoundUnary(operation, value) -> BoundUnary(operation, rewriteExpression value)
                            | BoundBinary(left, operation, right) ->
                                BoundBinary(rewriteExpression left, operation, rewriteExpression right)
                            | BoundProduct(typeId, fields) ->
                                BoundProduct(
                                    typeId,
                                    fields |> List.map (fun (field, value) -> field, rewriteExpression value)
                                )
                            | BoundFixedArray values -> BoundFixedArray(rewriteMany values)
                            | BoundFixedArrayRepeat(value, length) ->
                                BoundFixedArrayRepeat(rewriteExpression value, length)
                            | BoundField(value, field) -> BoundField(rewriteExpression value, field)
                            | BoundSumCase(typeId, caseId, values) -> BoundSumCase(typeId, caseId, rewriteMany values)
                            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                                BoundMatch(
                                    rewriteExpression subject,
                                    subjectLocal,
                                    arms
                                    |> List.map (fun arm ->
                                        { arm with
                                            Condition = arm.Condition |> Option.map rewriteExpression
                                            Value = rewriteExpression arm.Value }),
                                    resultLocal
                                )
                            | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                                BoundIs(rewriteExpression subject, subjectLocal, pattern, resultLocal)
                            | BoundFail(errorLocal, value, failureType, failure) ->
                                BoundFail(errorLocal, rewriteExpression value, failureType, failure)
                            | BoundCatch(value, errorLocal, handler, resultLocal) ->
                                BoundCatch(rewriteExpression value, errorLocal, rewriteExpression handler, resultLocal)
                            | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                                BoundAttempt(rewriteExpression value, okCase, errorCase, resultLocal, errorLocal)
                            | BoundTryResult(value,
                                             okCase,
                                             okField,
                                             errorCase,
                                             errorField,
                                             resultLocal,
                                             failureType,
                                             failure) ->
                                BoundTryResult(
                                    rewriteExpression value,
                                    okCase,
                                    okField,
                                    errorCase,
                                    errorField,
                                    resultLocal,
                                    failureType,
                                    failure
                                )
                            | other -> other

                        { expression with Kind = kind }

                    let rec rewriteStatement statement =
                        match statement with
                        | BoundLocalDeclaration(localId, mutable', value, origin) ->
                            BoundLocalDeclaration(localId, mutable', rewriteExpression value, origin)
                        | BoundAssignment(localId, value, origin) ->
                            BoundAssignment(local localId, rewriteExpression value, origin)
                        | BoundFieldAssignment(target, value, origin) ->
                            BoundFieldAssignment(rewriteExpression target, rewriteExpression value, origin)
                        | BoundExpressionStatement(value, origin) ->
                            BoundExpressionStatement(rewriteExpression value, origin)
                        | BoundReturn(localId, value, origin) -> BoundReturn(localId, rewriteExpression value, origin)
                        | BoundIf(condition, yes, no, origin) ->
                            BoundIf(
                                rewriteExpression condition,
                                List.map rewriteStatement yes,
                                List.map rewriteStatement no,
                                origin
                            )
                        | BoundWhile(condition, body, origin) ->
                            BoundWhile(rewriteExpression condition, List.map rewriteStatement body, origin)
                        | BoundLoop(body, origin) -> BoundLoop(List.map rewriteStatement body, origin)
                        | BoundDefer(cleanupId, target, nestedCaptures, origin) ->
                            BoundDefer(
                                cleanupId,
                                target,
                                nestedCaptures
                                |> List.map (fun (localId, mode, typeId, cleanup) ->
                                    local localId, mode, typeId, transferredCleanup cleanup),
                                origin
                            )
                        | BoundUse(cleanupId, localId, target, value, origin) ->
                            BoundUse(cleanupId, localId, target, rewriteExpression value, origin)
                        | BoundBlock(body, origin) -> BoundBlock(List.map rewriteStatement body, origin)
                        | other -> other

                    let returnLocal, next = SemanticContext.addLocal context
                    context <- next

                    let statements =
                        (boundActions |> List.map rewriteStatement)
                        @ [ BoundReturn(
                                returnLocal,
                                { Kind = BoundUnitConstant
                                  Type = builtins.Unit
                                  Origin = range },
                                range
                            ) ]

                    let thunk =
                        { FunctionId = functionId
                          BodyId = bodyId
                          Name = $"defer_at_{range.Start}"
                          Exported = false
                          CExported = false
                          UnsafeCallerObligation = false
                          ConcurrencyPrimitive = None
                          RuntimeLinkRole = None
                          CompilerPrimitive = None
                          OwnerTypeId = None
                          ConformanceId = None
                          HasReceiver = false
                          IsCleanup = false
                          Pure = false
                          NoAlloc = true
                          NonBlocking = false
                          ActualExecution = Direct
                          PublishedExecution = Direct
                          Relations = RelationDescriptor.independent
                          AccessSummary = AccessSummary.independent
                          Parameters = parameters
                          TakeFailureDispositions = []
                          ResultType = builtins.Unit
                          FailureType = None
                          Body =
                            { ResultType = builtins.Unit
                              FailureType = None
                              Parameters = parameters
                              Statements = statements }
                          Origin = range }

                    let thunkHeader =
                        { header with
                            FunctionId = functionId
                            BodyId = bodyId
                            Name = $"defer_at_{range.Start}"
                            Exported = false
                            OwnerTypeId = None
                            ConformanceId = None
                            HasReceiver = false
                            IsCleanup = false
                            ParameterNames = parameters |> List.map _.Name
                            ParameterRoles = parameters |> List.map _.Role
                            ParameterModes = parameters |> List.map _.Mode
                            ParameterTypes = parameters |> List.map _.Type
                            ResultType = builtins.Unit
                            FailureType = None
                            ExecutionCeiling = Inferred }

                    deferredThunks.Add(thunk, header.GenericParameters, thunkHeader)

                    Some(BoundDefer(cleanupId, functionId, captures, range))
            | BlockStatement(body, range) -> Some(BoundBlock(bindScopedStatements loopDepth body, range))

        let statements = bindStatements 0 header.Syntax.Body

        match header.ResultType, header.Syntax.Body |> List.tryLast with
        | resultType, Some(ReturnStatement(None, range)) when resultType = builtins.Unit && errors.Count = 0 ->
            recordCanonicalFix
                { Id = "CAN002"
                  Range = range
                  Replacement = ""
                  Message = "terminal Unit return is identical to lexical fallthrough"
                  Facts = [ "proof", "unit-fallthrough"; "function", header.Name ] }
        | _ -> ()

        let statements =
            if header.ResultType = builtins.Unit && not (sequenceDiverges statements) then
                let returnLocal, next = SemanticContext.addLocal context
                context <- next

                statements
                @ [ BoundReturn(
                        returnLocal,
                        { Kind = BoundUnitConstant
                          Type = builtins.Unit
                          Origin = header.Syntax.Range },
                        header.Syntax.Range
                    ) ]
            else
                statements

        if not (sequenceDiverges statements) then
            parameters
            |> List.filter (fun parameter ->
                parameter.Mode = Take
                && isMustDrop Set.empty parameter.Type
                && not (deferredLocals.Contains parameter.LocalId)
                && not (header.IsCleanup && parameter.Name = "self"))
            |> List.filter (fun parameter ->
                locals.Values
                |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available))
            |> List.iter (fun parameter ->
                errors.Add(
                    diagnostic
                        (if ambientFailureType.IsSome then "SEM174" else "SEM170")
                        tree
                        parameter.Origin
                        (if ambientFailureType.IsSome then
                             $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition"
                         else
                             $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
                ))

        if header.ResultType <> builtins.Unit && not (sequenceDiverges statements) then
            errors.Add(diagnostic "SEM030" tree header.Syntax.Range $"function '{header.Name}' may not return a value")

        if errors.Count > 0 then
            Error(errors |> Seq.toList)
        else
            Ok(
                { FunctionId = header.FunctionId
                  BodyId = header.BodyId
                  Name = header.Name
                  Exported = header.Exported
                  CExported = header.CExported
                  UnsafeCallerObligation =
                    header.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "unsafe")
                  ConcurrencyPrimitive = header.ConcurrencyPrimitive
                  RuntimeLinkRole = header.RuntimeLinkRole
                  CompilerPrimitive = header.CompilerPrimitive
                  OwnerTypeId = header.OwnerTypeId
                  ConformanceId = header.ConformanceId
                  HasReceiver = header.HasReceiver
                  IsCleanup = header.IsCleanup
                  Pure = header.Pure
                  NoAlloc = header.NoAlloc
                  NonBlocking = (bindEffectNames header.Syntax.Effects).Contains "nonblocking"
                  ActualExecution = Direct
                  PublishedExecution = Direct
                  Relations = header.Relations
                  AccessSummary = header.AccessSummary
                  Parameters = parameters
                  TakeFailureDispositions = []
                  ResultType = header.ResultType
                  FailureType = header.FailureType
                  Body =
                    { ResultType = header.ResultType
                      FailureType = header.FailureType
                      Parameters = parameters
                      Statements = statements }
                  Origin = header.Syntax.Range },
                deferredThunks |> Seq.toList,
                context
            )

    let private bindConcurrencyPrimitiveBody
        (tree: SyntaxTree)
        (initialContext: SemanticContext)
        (header: FunctionHeader)
        =
        let mutable context = initialContext

        let origins =
            (header.Syntax.Receiver
             |> Option.map (fun _ -> [ header.Syntax.Range ])
             |> Option.defaultValue [])
            @ (header.Syntax.Parameters |> List.map _.Range)

        let parameters =
            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterRoles header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.map (fun (((name, role, mode), typeId), origin) ->
                let localId, next = SemanticContext.addLocal context
                context <- next

                { LocalId = localId
                  Name = name
                  Role = role
                  Mode = mode
                  Type = typeId
                  Origin = origin })

        let local (parameter: BoundParameter) =
            { Kind = BoundLocal parameter.LocalId
              Type = parameter.Type
              Origin = parameter.Origin }

        let transfer (parameter: BoundParameter) =
            { Kind = BoundTransfer(true, None, local parameter)
              Type = parameter.Type
              Origin = parameter.Origin }

        let primitive =
            match header.ConcurrencyPrimitive, parameters with
            | Some NativeThreadSpawn, [ work ] ->
                Ok
                    { Kind = BoundUnary(BoundThreadSpawn header.FunctionId, transfer work)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | Some NativeThreadJoin, [ handle ] ->
                Ok
                    { Kind = BoundUnary(BoundThreadJoin header.FunctionId, transfer handle)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | Some NativeThreadScopeSpawn, [ scope; work ] ->
                Ok
                    { Kind = BoundBinary(local scope, BoundThreadScopeSpawn header.FunctionId, transfer work)
                      Type = header.ResultType
                      Origin = header.Syntax.Range }
            | Some NativeThreadScope, _ ->
                Error(
                    diagnostic "SEM307" tree header.Syntax.Range "native Thread.Scope primitive lowering is unavailable"
                )
            | _ -> Error(diagnostic "SEM306" tree header.Syntax.Range "invalid declaration-only concurrency primitive")

        primitive
        |> Result.map (fun primitive ->
            let returnLocal, next = SemanticContext.addLocal context
            context <- next

            let statements = [ BoundReturn(returnLocal, primitive, header.Syntax.Range) ]

            { FunctionId = header.FunctionId
              BodyId = header.BodyId
              Name = header.Name
              Exported = header.Exported
              CExported = header.CExported
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = header.ConcurrencyPrimitive
              RuntimeLinkRole = header.RuntimeLinkRole
              CompilerPrimitive = None
              OwnerTypeId = header.OwnerTypeId
              ConformanceId = header.ConformanceId
              HasReceiver = header.HasReceiver
              IsCleanup = header.IsCleanup
              Pure = header.Pure
              NoAlloc = header.NoAlloc
              NonBlocking = header.NonBlocking
              ActualExecution = Direct
              PublishedExecution = Direct
              Relations = header.Relations
              AccessSummary = header.AccessSummary
              Parameters = parameters
              TakeFailureDispositions = []
              ResultType = header.ResultType
              FailureType = header.FailureType
              Body =
                { ResultType = header.ResultType
                  FailureType = header.FailureType
                  Parameters = parameters
                  Statements = statements }
              Origin = header.Syntax.Range },
            [],
            context)
        |> Result.mapError List.singleton

    let private bindModuleCore
        (importedTypes: SemanticTypeDefinition list)
        (importedTypeTemplates: SemanticTypeTemplate list)
        (importedTypeApplications: SemanticTypeApplication list)
        (importedTypeConstructors: SemanticTypeConstructor list)
        (importedTypeAliases: SemanticTypeAlias list)
        (importedFixedArrays: SemanticFixedArray list)
        (importedFunctions: ImportedFunction list)
        (importedTemplates: ImportedGenericFunction list)
        (importedInterfaces: SemanticInterface list)
        (importedConformances: SemanticConformance list)
        (rawFfiPackage: string)
        (rawFfiAuthority: RawFfiAuthority option)
        (trustedAuthority: TrustedAuthority option)
        (context: SemanticContext)
        (tree: SyntaxTree)
        =
        if not (List.isEmpty tree.Diagnostics) then
            Error(syntaxDiagnostics tree)
        else
            match tree.ModulePath with
            | [] -> Error [ diagnostic "SEM007" tree (TextRange.create 0 0) "module declaration is missing" ]
            | modulePath ->
                let moduleName = modulePath |> List.map _.Text |> String.concat "."

                let rawFfiAuthorized =
                    rawFfiAuthority |> Option.exists (Ffi.authorizeModule rawFfiPackage moduleName)

                let trustedPrimitive key =
                    trustedAuthority |> Option.bind (Ffi.trustedPrimitive rawFfiPackage key)

                let importedTypeIds =
                    [ yield! importedTypes |> List.map _.TypeId
                      yield! importedTypeTemplates |> List.map _.Definition.TypeId
                      yield!
                          importedTypeTemplates
                          |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                      yield!
                          importedTypeApplications
                          |> List.collect (fun application -> application.TypeId :: application.Arguments)
                      yield!
                          importedTypeConstructors
                          |> List.collect (fun constructor ->
                              constructor.TypeId
                              :: constructor.TemplateTypeId
                              :: (constructor.Arguments |> List.choose id))
                      yield!
                          importedTypeAliases
                          |> List.collect (fun alias -> alias.TargetTypeId :: (alias.Parameters |> List.map _.TypeId))
                      yield!
                          importedFixedArrays
                          |> List.collect (fun array -> [ array.TypeId; array.ElementTypeId ])
                      yield!
                          importedInterfaces
                          |> List.collect (fun interface' ->
                              interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)) ]

                let reservedContext =
                    importedTypeIds
                    |> List.fold (fun state typeId -> SemanticContext.reserveTypesThrough typeId state) context

                let moduleId, mutableContext = SemanticContext.addModule reservedContext
                let mutable currentContext = mutableContext
                let typeHeaders = ResizeArray<TypeHeader>()
                let aliasHeaders = ResizeArray<TypeAliasHeader>()
                let interfaceHeaders = ResizeArray<InterfaceHeader>()
                let headers = ResizeArray<FunctionHeader>()
                let errors = ResizeArray<Diagnostic>()
                let canonicalFixCandidates = ResizeArray<CanonicalFixCandidate>()
                let unsafeOperations = ResizeArray<UnsafeOperation>()

                for syntax in tree.Types do
                    match syntax.Name with
                    | None -> errors.Add(diagnostic "SEM040" tree syntax.Range "type name is missing")
                    | Some name ->
                        if reservedTypeName name.Text then
                            errors.Add(diagnostic "SEM041" tree name.Range $"reserved type '{name.Text}'")

                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next
                        let parameters = ResizeArray<SemanticGenericParameter>()
                        let parameterNames = HashSet<string>(StringComparer.Ordinal)

                        for parameter in syntax.GenericParameters do
                            match parameter with
                            | ConstParameterSyntax(token, _) ->
                                errors.Add(
                                    diagnostic
                                        "SEM081"
                                        tree
                                        token.Range
                                        "const generic parameters require the admitted usize const domain"
                                )
                            | ConstructorParameterSyntax(token, arity) when
                                reservedTypeName token.Text || not (parameterNames.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate constructor parameter '{token.Text}'"
                                )
                            | ConstructorParameterSyntax(token, arity) ->
                                let parameterId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add
                                    { TypeId = parameterId
                                      Name = token.Text
                                      Kind = ConstructorKind arity }
                            | TypeParameterSyntax token when
                                reservedTypeName token.Text || not (parameterNames.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate type parameter '{token.Text}'"
                                )
                            | TypeParameterSyntax token ->
                                let parameterId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add(
                                    { TypeId = parameterId
                                      Name = token.Text
                                      Kind = ConcreteTypeKind }
                                )

                        typeHeaders.Add(
                            { Syntax = syntax
                              TypeId = typeId
                              Name = name.Text
                              Parameters = parameters |> Seq.toList }
                        )

                for syntax in tree.TypeAliases do
                    match syntax.Name with
                    | None -> errors.Add(diagnostic "SEM291" tree syntax.Range "type alias name is missing")
                    | Some name ->
                        if reservedTypeName name.Text then
                            errors.Add(diagnostic "SEM041" tree name.Range $"reserved type alias '{name.Text}'")

                        let parameters = ResizeArray<SemanticGenericParameter>()
                        let parameterNames = HashSet<string>(StringComparer.Ordinal)

                        for parameter in syntax.GenericParameters do
                            match parameter with
                            | ConstParameterSyntax(token, _) ->
                                errors.Add(
                                    diagnostic
                                        "SEM081"
                                        tree
                                        token.Range
                                        "const generic parameters require the admitted usize const domain"
                                )
                            | ConstructorParameterSyntax(token, arity) when
                                reservedTypeName token.Text || not (parameterNames.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate constructor parameter '{token.Text}'"
                                )
                            | ConstructorParameterSyntax(token, arity) ->
                                let parameterId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add
                                    { TypeId = parameterId
                                      Name = token.Text
                                      Kind = ConstructorKind arity }
                            | TypeParameterSyntax token when
                                reservedTypeName token.Text || not (parameterNames.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate type parameter '{token.Text}'"
                                )
                            | TypeParameterSyntax token ->
                                let parameterId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add
                                    { TypeId = parameterId
                                      Name = token.Text
                                      Kind = ConcreteTypeKind }

                        aliasHeaders.Add
                            { Syntax = syntax
                              Name = name.Text
                              Parameters = parameters |> Seq.toList }

                let duplicateTypes =
                    typeHeaders
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for name, values in duplicateTypes do
                    errors.Add(
                        diagnostic
                            "SEM041"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate type '{name}'"
                    )

                let duplicateAliases =
                    aliasHeaders
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for name, values in duplicateAliases do
                    errors.Add(
                        diagnostic
                            "SEM291"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate type alias '{name}'"
                    )

                for syntax in tree.Interfaces do
                    match syntax.Name with
                    | None -> errors.Add(diagnostic "SEM084" tree syntax.Range "interface name is missing")
                    | Some name ->
                        if reservedTypeName name.Text then
                            errors.Add(diagnostic "SEM085" tree name.Range $"reserved interface '{name.Text}'")

                        let interfaceId, next = SemanticContext.addInterface currentContext
                        currentContext <- next
                        let selfTypeId, next = SemanticContext.addType currentContext
                        currentContext <- next
                        let parameters = ResizeArray<SemanticGenericParameter>()
                        let names = HashSet<string>(StringComparer.Ordinal)

                        for parameter in syntax.GenericParameters do
                            match parameter with
                            | ConstParameterSyntax(token, _) ->
                                errors.Add(
                                    diagnostic
                                        "SEM081"
                                        tree
                                        token.Range
                                        "const generic parameters require the admitted usize const domain"
                                )
                            | ConstructorParameterSyntax(token, arity) when
                                token.Text = "Self" || reservedTypeName token.Text || not (names.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate constructor parameter '{token.Text}'"
                                )
                            | ConstructorParameterSyntax(token, arity) ->
                                let typeId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add
                                    { TypeId = typeId
                                      Name = token.Text
                                      Kind = ConstructorKind arity }
                            | TypeParameterSyntax token when
                                token.Text = "Self" || reservedTypeName token.Text || not (names.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate type parameter '{token.Text}'"
                                )
                            | TypeParameterSyntax token ->
                                let typeId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add
                                    { TypeId = typeId
                                      Name = token.Text
                                      Kind = ConcreteTypeKind }

                        let selfArities =
                            syntax.Methods
                            |> List.collect (fun method' ->
                                [ yield! method'.Parameters |> List.map _.Type
                                  yield! method'.ReturnType |> Option.toList
                                  yield! method'.FailureType |> Option.toList ])
                            |> List.choose (fun type' ->
                                match type'.Name, type'.Associated with
                                | Some name, None when name.Text = "Self" && not type'.Arguments.IsEmpty ->
                                    Some type'.Arguments.Length
                                | _ -> None)
                            |> List.distinct

                        if selfArities.Length > 1 then
                            errors.Add(
                                diagnostic
                                    "SEM284"
                                    tree
                                    syntax.Range
                                    "constructor interface uses Self with inconsistent arity"
                            )

                        let selfKind =
                            selfArities
                            |> List.tryHead
                            |> Option.map ConstructorKind
                            |> Option.defaultValue ConcreteTypeKind

                        interfaceHeaders.Add
                            { Syntax = syntax
                              InterfaceId = interfaceId
                              SelfTypeId = selfTypeId
                              SelfKind = selfKind
                              Name = name.Text
                              Parameters = parameters |> Seq.toList }

                let duplicateInterfaces =
                    interfaceHeaders
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)

                for name, values in duplicateInterfaces do
                    errors.Add(
                        diagnostic
                            "SEM085"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate interface '{name}'"
                    )

                let uniqueHeaders = typeHeaders |> Seq.distinctBy _.Name |> Seq.toList
                let uniqueAliasHeaders = aliasHeaders |> Seq.distinctBy _.Name |> Seq.toList
                let uniqueInterfaceHeaders = interfaceHeaders |> Seq.distinctBy _.Name |> Seq.toList

                for alias in uniqueAliasHeaders do
                    if uniqueHeaders |> List.exists (_.Name >> (=) alias.Name) then
                        errors.Add(
                            diagnostic
                                "SEM291"
                                tree
                                alias.Syntax.Range
                                $"type alias '{alias.Name}' conflicts with a type declaration"
                        )

                let interfacesByName =
                    ((uniqueInterfaceHeaders
                      |> List.map (fun header ->
                          header.Name,
                          { InterfaceId = header.InterfaceId
                            SelfTypeId = header.SelfTypeId
                            SelfKind = header.SelfKind
                            Name = header.Name
                            Parameters = header.Parameters
                            Origin = header.Syntax.Range }))
                     @ (importedInterfaces
                        |> List.map (fun interface' ->
                            interface'.Name,
                            { InterfaceId = interface'.InterfaceId
                              SelfTypeId = interface'.SelfTypeId
                              SelfKind = interface'.SelfKind
                              Name = interface'.Name
                              Parameters = interface'.Parameters
                              Origin = TextRange.create 0 0 })))
                    |> Map.ofList

                let importedTypeHeaders =
                    importedTypeTemplates
                    |> List.map (fun template ->
                        let definition = template.Definition

                        { Syntax =
                            { Attributes = []
                              ExportKeyword = None
                              Kind =
                                match definition.Kind with
                                | StructType -> StructDeclaration
                                | ViewStructType -> ViewStructDeclaration
                                | EnumType -> EnumDeclaration
                                | FlagsEnumType -> FlagsEnumDeclaration
                                | UnionType -> UnionDeclaration
                                | _ -> OpaqueDeclaration
                              Name = None
                              GenericParameters = []
                              Representation = None
                              Fields = []
                              Cases = []
                              Methods = []
                              Range = TextRange.create 0 0 }
                          TypeId = definition.TypeId
                          Name = definition.Name
                          Parameters = template.Parameters })

                let headersByName =
                    (importedTypeHeaders @ uniqueHeaders)
                    |> List.map (fun header -> header.Name, header)
                    |> Map.ofList

                let compilerHeadersByName =
                    (importedTypeHeaders @ uniqueHeaders)
                    |> List.map (fun header -> header.Name, header)
                    |> Map.ofList

                let importedTypesByName =
                    importedTypes
                    |> List.map (fun definition -> definition.Name, definition.TypeId)
                    |> Map.ofList

                for definition in importedTypes do
                    let name = definition.Name

                    if uniqueHeaders |> List.exists (fun header -> header.Name = name) then
                        errors.Add(
                            diagnostic
                                "SEM187"
                                tree
                                (TextRange.create 0 0)
                                $"imported type '{name}' conflicts with a local declaration"
                        )

                for header in importedTypeHeaders do
                    if uniqueHeaders |> List.exists (fun local -> local.Name = header.Name) then
                        errors.Add(
                            diagnostic
                                "SEM187"
                                tree
                                (TextRange.create 0 0)
                                $"imported type '{header.Name}' conflicts with a local declaration"
                        )

                for alias in importedTypeAliases do
                    if
                        uniqueHeaders |> List.exists (_.Name >> (=) alias.Name)
                        || uniqueAliasHeaders |> List.exists (_.Name >> (=) alias.Name)
                    then
                        errors.Add(
                            diagnostic
                                "SEM291"
                                tree
                                (TextRange.create 0 0)
                                $"imported type alias '{alias.Name}' conflicts with a local declaration"
                        )

                let knownTypes =
                    (uniqueHeaders |> Seq.map (fun header -> header.Name, header.TypeId) |> Map.ofSeq)
                    |> Map.fold (fun state name typeId -> Map.add name typeId state) importedTypesByName

                let aliasesByName =
                    uniqueAliasHeaders |> List.map (fun alias -> alias.Name, alias) |> Map.ofList

                let importedAliasesByName =
                    importedTypeAliases |> List.map (fun alias -> alias.Name, alias) |> Map.ofList

                let builtins = SemanticContext.builtins currentContext
                let applications = ResizeArray<TypeApplicationDraft>()
                let applicationsByKey = Dictionary<TypeId * TypeId list, TypeApplicationDraft>()
                let applicationsById = Dictionary<TypeId, TypeApplicationDraft>()
                let constructors = ResizeArray<SemanticTypeConstructor>(importedTypeConstructors)

                let constructorsById =
                    Dictionary<TypeId, SemanticTypeConstructor>(
                        importedTypeConstructors
                        |> Seq.map (fun value -> KeyValuePair(value.TypeId, value))
                    )

                let constructorsByShape =
                    Dictionary<TypeId * TypeId option list, SemanticTypeConstructor>(
                        importedTypeConstructors
                        |> Seq.map (fun value -> KeyValuePair((value.TemplateTypeId, value.Arguments), value))
                    )

                let fixedArrays = ResizeArray<SemanticFixedArray>(importedFixedArrays)
                let foreignFunctionTypes = ResizeArray<SemanticTypeDefinition>()
                let callableTypes = ResizeArray<SemanticTypeDefinition>()

                let foreignFunctionTypesByShape =
                    Dictionary<CCallingConvention * TypeId list * TypeId, SemanticTypeDefinition>(
                        importedTypes
                        |> Seq.choose (fun definition ->
                            match definition.Kind with
                            | CFunctionPointerType(convention, parameters, result) ->
                                Some(KeyValuePair((convention, parameters, result), definition))
                            | _ -> None)
                    )

                let requestForeignFunctionType convention parameters result =
                    match foreignFunctionTypesByShape.TryGetValue((convention, parameters, result)) with
                    | true, definition -> definition.TypeId
                    | _ ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        let definition =
                            { TypeId = typeId
                              Name = "<extern-function>"
                              Exported = true
                              Kind = CFunctionPointerType(convention, parameters, result)
                              Representation = None
                              MoveOnlyRoot = false
                              MustDropRoot = false
                              NoSendRoot = false
                              NoSuspendRoot = false
                              Fields = []
                              Cases = []
                              Origin = TextRange.create 0 0 }

                        foreignFunctionTypes.Add definition
                        foreignFunctionTypesByShape.Add((convention, parameters, result), definition)
                        typeId

                let callableTypesByShape =
                    Dictionary<CallableContract, SemanticTypeDefinition>(
                        importedTypes
                        |> Seq.choose (fun definition ->
                            match definition.Kind with
                            | CallableType contract -> Some(KeyValuePair(contract, definition))
                            | _ -> None)
                    )

                let requestCallableType contract =
                    match callableTypesByShape.TryGetValue contract with
                    | true, definition -> definition.TypeId
                    | _ ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        let definition =
                            { TypeId = typeId
                              Name = "<callable>"
                              Exported = true
                              Kind = CallableType contract
                              Representation = None
                              MoveOnlyRoot = contract.Invocation = Take
                              MustDropRoot = false
                              NoSendRoot = false
                              NoSuspendRoot = false
                              Fields = []
                              Cases = []
                              Origin = TextRange.create 0 0 }

                        callableTypes.Add definition
                        callableTypesByShape.Add(contract, definition)
                        typeId

                let fixedArraysByShape =
                    Dictionary<TypeId * uint64, SemanticFixedArray>(
                        importedFixedArrays
                        |> Seq.map (fun array -> KeyValuePair((array.ElementTypeId, array.Length), array))
                    )

                let requestFixedArray elementType length =
                    match fixedArraysByShape.TryGetValue((elementType, length)) with
                    | true, array -> array.TypeId
                    | _ ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        let array =
                            { TypeId = typeId
                              ElementTypeId = elementType
                              Length = length }

                        fixedArrays.Add array
                        fixedArraysByShape.Add((elementType, length), array)
                        typeId

                let applicationTemplateId =
                    function
                    | DeclaredTemplate template -> template.TypeId
                    | ParameterTemplate parameter -> parameter.TypeId
                    | BuiltinTemplate BuiltinBox -> builtins.Box
                    | BuiltinTemplate BuiltinView -> builtins.View
                    | BuiltinTemplate BuiltinMutView -> builtins.MutView
                    | BuiltinTemplate BuiltinSpan -> builtins.Span
                    | BuiltinTemplate BuiltinMutableSpan -> builtins.MutableSpan
                    | BuiltinTemplate BuiltinList -> builtins.List
                    | BuiltinTemplate BuiltinSmallList -> builtins.SmallList
                    | BuiltinTemplate BuiltinSmallListIterator -> builtins.SmallListIterator
                    | BuiltinTemplate BuiltinOwnedArray -> builtins.OwnedArray
                    | BuiltinTemplate BuiltinShared -> builtins.Shared
                    | BuiltinTemplate BuiltinWeak -> builtins.Weak
                    | BuiltinTemplate BuiltinAtomic -> builtins.Atomic
                    | BuiltinTemplate BuiltinPtr -> builtins.Ptr
                    | BuiltinTemplate BuiltinMutPtr -> builtins.MutPtr
                    | BuiltinTemplate BuiltinNullablePtr -> builtins.NullablePtr
                    | BuiltinTemplate BuiltinNullableMutPtr -> builtins.NullableMutPtr
                    | BuiltinTemplate BuiltinOut -> builtins.Out
                    | BuiltinTemplate BuiltinOutPtr -> builtins.OutPtr
                    | BuiltinTemplate BuiltinUninit -> builtins.Uninit

                let genericParametersById =
                    [ yield! importedTypeTemplates |> List.collect _.Parameters
                      yield!
                          importedTemplates
                          |> List.collect _.GenericParameters
                          |> List.filter (fun parameter ->
                              match parameter.Kind with
                              | ConstructorKind _ -> true
                              | _ -> false)
                      yield! uniqueHeaders |> List.collect _.Parameters
                      yield! importedTypeAliases |> List.collect _.Parameters
                      yield! uniqueAliasHeaders |> List.collect _.Parameters
                      yield! uniqueInterfaceHeaders |> List.collect _.Parameters
                      yield!
                          uniqueInterfaceHeaders
                          |> List.map (fun header ->
                              { TypeId = header.SelfTypeId
                                Name = "Self"
                                Kind = header.SelfKind })
                      yield!
                          importedInterfaces
                          |> List.map (fun interface' ->
                              { TypeId = interface'.SelfTypeId
                                Name = "Self"
                                Kind = interface'.SelfKind })
                      yield!
                          importedInterfaces
                          |> List.collect (fun interface' ->
                              interface'.AssociatedConstructors
                              |> List.map (fun (_, parameter, _) -> parameter))
                      yield!
                          importedInterfaces
                          |> List.collect (fun interface' -> interface'.Methods |> List.collect _.GenericParameters) ]
                    |> Seq.distinctBy _.TypeId
                    |> Seq.map (fun parameter -> KeyValuePair(parameter.TypeId, parameter))
                    |> Dictionary<TypeId, SemanticGenericParameter>

                let requestConstructor templateTypeId arguments =
                    match constructorsByShape.TryGetValue((templateTypeId, arguments)) with
                    | true, constructor -> constructor.TypeId
                    | _ ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next
                        let constructor = Hkt.create typeId templateTypeId arguments
                        constructors.Add constructor
                        constructorsById.Add(typeId, constructor)
                        constructorsByShape.Add((templateTypeId, arguments), constructor)
                        typeId

                for definition in importedTypes do
                    let template, arguments =
                        match definition.Kind with
                        | BoxType argument -> Some(BuiltinTemplate BuiltinBox), [ argument ]
                        | ViewType argument -> Some(BuiltinTemplate BuiltinView), [ argument ]
                        | MutViewType argument -> Some(BuiltinTemplate BuiltinMutView), [ argument ]
                        | SpanType argument -> Some(BuiltinTemplate BuiltinSpan), [ argument ]
                        | MutableSpanType argument -> Some(BuiltinTemplate BuiltinMutableSpan), [ argument ]
                        | ListType argument -> Some(BuiltinTemplate BuiltinList), [ argument ]
                        | SmallListType(element, storage, _) ->
                            Some(BuiltinTemplate BuiltinSmallList), [ element; storage ]
                        | OpaqueType representation when definition.Name = "<SmallList.IntoIter>" ->
                            Some(BuiltinTemplate BuiltinSmallListIterator), [ representation ]
                        | OwnedArrayType argument -> Some(BuiltinTemplate BuiltinOwnedArray), [ argument ]
                        | SharedType argument -> Some(BuiltinTemplate BuiltinShared), [ argument ]
                        | WeakType argument -> Some(BuiltinTemplate BuiltinWeak), [ argument ]
                        | AtomicType argument -> Some(BuiltinTemplate BuiltinAtomic), [ argument ]
                        | RawPointerType(ReadPointer, argument) -> Some(BuiltinTemplate BuiltinPtr), [ argument ]
                        | RawPointerType(MutablePointer, argument) -> Some(BuiltinTemplate BuiltinMutPtr), [ argument ]
                        | RawPointerType(NullableReadPointer, argument) ->
                            Some(BuiltinTemplate BuiltinNullablePtr), [ argument ]
                        | RawPointerType(NullableMutablePointer, argument) ->
                            Some(BuiltinTemplate BuiltinNullableMutPtr), [ argument ]
                        | RawPointerType(OutValue, argument) -> Some(BuiltinTemplate BuiltinOut), [ argument ]
                        | RawPointerType(OutPointer, argument) -> Some(BuiltinTemplate BuiltinOutPtr), [ argument ]
                        | RawPointerType(Uninitialized, argument) -> Some(BuiltinTemplate BuiltinUninit), [ argument ]
                        | _ -> None, []

                    match template with
                    | Some template ->
                        let application =
                            { TypeId = definition.TypeId
                              Template = template
                              Arguments = arguments
                              Imported = true
                              ImportedConcrete =
                                importedTypeApplications
                                |> List.tryFind (fun application -> application.TypeId = definition.TypeId)
                                |> Option.map _.Concrete
                                |> Option.orElse (Some true)
                              FieldIds = []
                              CaseIds = [] }

                        if applicationsById.TryAdd(definition.TypeId, application) then
                            applicationsByKey.TryAdd((applicationTemplateId template, arguments), application)
                            |> ignore

                            applications.Add application
                    | None -> ()

                let importedTypeHeadersById =
                    importedTypeHeaders
                    |> List.map (fun header -> header.TypeId, header)
                    |> Map.ofList

                let builtinTemplate typeId =
                    if typeId = builtins.Box then
                        Some(BuiltinTemplate BuiltinBox)
                    elif typeId = builtins.View then
                        Some(BuiltinTemplate BuiltinView)
                    elif typeId = builtins.MutView then
                        Some(BuiltinTemplate BuiltinMutView)
                    elif typeId = builtins.Span then
                        Some(BuiltinTemplate BuiltinSpan)
                    elif typeId = builtins.MutableSpan then
                        Some(BuiltinTemplate BuiltinMutableSpan)
                    elif typeId = builtins.List then
                        Some(BuiltinTemplate BuiltinList)
                    elif typeId = builtins.SmallList then
                        Some(BuiltinTemplate BuiltinSmallList)
                    elif typeId = builtins.SmallListIterator then
                        Some(BuiltinTemplate BuiltinSmallListIterator)
                    elif typeId = builtins.OwnedArray then
                        Some(BuiltinTemplate BuiltinOwnedArray)
                    elif typeId = builtins.Shared then
                        Some(BuiltinTemplate BuiltinShared)
                    elif typeId = builtins.Weak then
                        Some(BuiltinTemplate BuiltinWeak)
                    elif typeId = builtins.Atomic then
                        Some(BuiltinTemplate BuiltinAtomic)
                    elif typeId = builtins.Ptr then
                        Some(BuiltinTemplate BuiltinPtr)
                    elif typeId = builtins.MutPtr then
                        Some(BuiltinTemplate BuiltinMutPtr)
                    elif typeId = builtins.NullablePtr then
                        Some(BuiltinTemplate BuiltinNullablePtr)
                    elif typeId = builtins.NullableMutPtr then
                        Some(BuiltinTemplate BuiltinNullableMutPtr)
                    elif typeId = builtins.Out then
                        Some(BuiltinTemplate BuiltinOut)
                    elif typeId = builtins.OutPtr then
                        Some(BuiltinTemplate BuiltinOutPtr)
                    elif typeId = builtins.Uninit then
                        Some(BuiltinTemplate BuiltinUninit)
                    else
                        None

                let declaredTemplatesById =
                    (uniqueHeaders @ importedTypeHeaders)
                    |> List.map (fun header -> header.TypeId, header)
                    |> Map.ofList

                let templateById typeId =
                    Map.tryFind typeId declaredTemplatesById
                    |> Option.map DeclaredTemplate
                    |> Option.orElseWith (fun () ->
                        match genericParametersById.TryGetValue typeId with
                        | true, ({ Kind = ConstructorKind _ } as parameter) -> Some(ParameterTemplate parameter)
                        | _ -> None)
                    |> Option.orElseWith (fun () -> builtinTemplate typeId)

                for imported in importedTypeApplications do
                    let template =
                        Map.tryFind imported.TemplateTypeId importedTypeHeadersById
                        |> Option.map DeclaredTemplate
                        |> Option.orElseWith (fun () ->
                            match genericParametersById.TryGetValue imported.TemplateTypeId with
                            | true, ({ Kind = ConstructorKind _ } as parameter) -> Some(ParameterTemplate parameter)
                            | _ -> None)
                        |> Option.orElseWith (fun () -> builtinTemplate imported.TemplateTypeId)

                    match template with
                    | Some template when not (applicationsById.ContainsKey imported.TypeId) ->
                        let application =
                            { TypeId = imported.TypeId
                              Template = template
                              Arguments = imported.Arguments
                              Imported = true
                              ImportedConcrete = Some imported.Concrete
                              FieldIds = imported.FieldIds
                              CaseIds = imported.CaseIds }

                        applicationsByKey[(applicationTemplateId template, imported.Arguments)] <- application
                        applicationsById[imported.TypeId] <- application
                        applications.Add application
                    | None -> ()
                    | Some _ -> ()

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

                let resolvedAliases = Dictionary<string, SemanticTypeAlias>(StringComparer.Ordinal)
                let resolvingAliases = ResizeArray<string>()

                let collectAliasResults values =
                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None -> Ok(values |> List.choose Result.toOption)

                let assignAliasArguments
                    (name: Token)
                    (parameters: SemanticGenericParameter list)
                    (arguments: Token list list)
                    =
                    let assigned = Array.create parameters.Length None
                    let mutable nextPosition = 0
                    let mutable labeled = false
                    let mutable problem = None

                    for argument in arguments do
                        match argument with
                        | label :: colon :: value when
                            label.Kind = Identifier && colon.Kind = Colon && not value.IsEmpty
                            ->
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

                let rec resolveTokens substitution (tokens: Token list) =
                    match tokens with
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
                        | Some index when index > 0 && index + 2 = inner.Length && inner[index + 1].Kind = Integer ->
                            match UInt64.TryParse inner[index + 1].Text with
                            | true, length ->
                                resolveTokens substitution (inner |> List.take index)
                                |> Result.map (fun element -> requestFixedArray element length)
                            | _ -> Error(diagnostic "SEM207" tree inner[index + 1].Range "invalid fixed-array length")
                        | _ ->
                            Error(
                                diagnostic "SEM207" tree (tokens |> List.head).Range "fixed-array type must be '[T; N]'"
                            )
                    | [ name ] when name.Kind = Identifier -> resolveName substitution name []
                    | [ owner; dot; associated ] when
                        owner.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier
                        ->
                        resolveName
                            substitution
                            { owner with
                                Text = $"{owner.Text}.{associated.Text}" }
                            []
                    | name :: rest when
                        name.Kind = Identifier
                        && rest.Length >= 2
                        && rest.Head.Kind = LeftBracket
                        && rest[rest.Length - 1].Kind = RightBracket
                        ->
                        resolveName substitution name (rest.Tail |> List.take (rest.Length - 2) |> splitArguments)
                    | _ ->
                        let range =
                            tokens
                            |> List.tryHead
                            |> Option.map _.Range
                            |> Option.defaultValue (TextRange.create 0 0)

                        Error(diagnostic "SEM078" tree range "generic argument must be a type")

                and resolveName substitution (name: Token) (arguments: Token list list) =
                    match Map.tryFind name.Text aliasesByName, Map.tryFind name.Text importedAliasesByName with
                    | Some alias, _ ->
                        resolveLocalAlias alias
                        |> Result.bind (fun alias -> applyAlias substitution name arguments alias)
                    | None, Some alias -> applyAlias substitution name arguments alias
                    | None, None -> resolveNonAliasName substitution name arguments

                and resolveLocalAlias (alias: TypeAliasHeader) =
                    match resolvedAliases.TryGetValue alias.Name with
                    | true, value -> Ok value
                    | _ when resolvingAliases.Contains alias.Name ->
                        let chain =
                            (resolvingAliases |> Seq.toList) @ [ alias.Name ] |> String.concat " -> "

                        Error(
                            diagnostic "SEM292" tree alias.Syntax.Range $"recursive type alias normalization: {chain}"
                        )
                    | _ ->
                        resolvingAliases.Add alias.Name

                        let substitution =
                            alias.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                            |> Map.ofList

                        let resolved =
                            resolveType substitution (Some alias.Syntax.Value)
                            |> Result.map (fun target ->
                                { Name = alias.Name
                                  Exported = alias.Syntax.ExportKeyword.IsSome
                                  Imported = false
                                  Parameters = alias.Parameters
                                  TargetTypeId = target })

                        resolvingAliases.RemoveAt(resolvingAliases.Count - 1)

                        resolved
                        |> Result.map (fun value ->
                            resolvedAliases[value.Name] <- value
                            value)

                and applyAlias substitution (name: Token) (arguments: Token list list) (alias: SemanticTypeAlias) =
                    if alias.Parameters.IsEmpty then
                        if arguments.IsEmpty then
                            Ok alias.TargetTypeId
                        else
                            Error(diagnostic "SEM075" tree name.Range $"type alias '{name.Text}' is not generic")
                    else
                        assignAliasArguments name alias.Parameters arguments
                        |> Result.bind (fun assigned ->
                            List.zip alias.Parameters assigned
                            |> List.map (fun (parameter, tokens) ->
                                match tokens with
                                | [ hole ] when hole.Kind = Identifier && hole.Text = "_" -> Ok None
                                | tokens ->
                                    resolveTokens substitution tokens
                                    |> Result.bind (fun typeId ->
                                        let constructorArity =
                                            match constructorsById.TryGetValue typeId with
                                            | true, constructor -> Some constructor.HoleCount
                                            | _ ->
                                                match genericParametersById.TryGetValue typeId with
                                                | true, { Kind = ConstructorKind arity } -> Some arity
                                                | _ -> None

                                        if Hkt.accepts parameter.Kind constructorArity None then
                                            Ok(Some typeId)
                                        else
                                            Error(
                                                diagnostic
                                                    "SEM282"
                                                    tree
                                                    name.Range
                                                    $"generic argument for '{parameter.Name}' does not match its declared kind"
                                            )))
                            |> collectAliasResults
                            |> Result.bind (instantiateAlias name alias))

                and instantiateAlias (name: Token) (alias: SemanticTypeAlias) (slots: TypeId option list) =
                    let replacements =
                        List.zip (alias.Parameters |> List.map _.TypeId) slots |> Map.ofList

                    let rec substitute visiting (typeId: TypeId) : Result<TypeId option, Diagnostic> =
                        match Map.tryFind typeId replacements with
                        | Some value -> Ok value
                        | None when Set.contains typeId visiting -> Ok(Some typeId)
                        | None ->
                            let visiting = Set.add typeId visiting

                            match constructorsById.TryGetValue typeId, applicationsById.TryGetValue typeId with
                            | (true, constructor), _ ->
                                constructor.Arguments
                                |> List.map (function
                                    | None -> Ok None
                                    | Some argument -> substitute visiting argument)
                                |> collectAliasResults
                                |> Result.map (requestConstructor constructor.TemplateTypeId >> Some)
                            | (false, _), (true, application) ->
                                application.Arguments
                                |> List.map (substitute visiting)
                                |> collectAliasResults
                                |> Result.map (fun arguments ->
                                    if arguments |> List.exists Option.isNone then
                                        requestConstructor (applicationTemplateId application.Template) arguments
                                    else
                                        requestApplicationCore application.Template (arguments |> List.choose id)
                                    |> Some)
                            | _ ->
                                match fixedArrays |> Seq.tryFind (_.TypeId >> (=) typeId) with
                                | Some array ->
                                    substitute visiting array.ElementTypeId
                                    |> Result.bind (function
                                        | Some element -> Ok(Some(requestFixedArray element array.Length))
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM293"
                                                    tree
                                                    name.Range
                                                    "a type alias cannot abstract a fixed-array element without a type lambda"
                                            ))
                                | None -> Ok(Some typeId)

                    substitute Set.empty alias.TargetTypeId
                    |> Result.bind (function
                        | Some typeId -> Ok typeId
                        | None ->
                            Error(
                                diagnostic
                                    "SEM293"
                                    tree
                                    name.Range
                                    "a bare alias hole requires the evidence-gated type-lambda capability"
                            ))

                and resolveNonAliasName substitution (name: Token) arguments =
                    let builtinIdentity = BuiltinTypeIdentity.tryParse name.Text

                    match Map.tryFind name.Text substitution, Map.tryFind name.Text headersByName, builtinIdentity with
                    | Some parameterId, _, _ when arguments.IsEmpty ->
                        match genericParametersById.TryGetValue parameterId with
                        | true, { Kind = ConstructorKind arity } ->
                            Error(
                                diagnostic
                                    "SEM280"
                                    tree
                                    name.Range
                                    $"constructor parameter '{name.Text}' of arity {arity} cannot be used as a concrete type"
                            )
                        | _ -> Ok parameterId
                    | Some parameterId, _, _ ->
                        match genericParametersById.TryGetValue parameterId with
                        | true, ({ Kind = ConstructorKind arity } as parameter) when arguments.Length = arity ->
                            arguments
                            |> List.map (resolveTokens substitution)
                            |> collectResults
                            |> Result.map (fun values -> requestApplicationCore (ParameterTemplate parameter) values)
                        | true, { Kind = ConstructorKind arity } ->
                            Error(
                                diagnostic
                                    "SEM281"
                                    tree
                                    name.Range
                                    $"constructor parameter '{name.Text}' expects {arity} arguments, found {arguments.Length}"
                            )
                        | _ ->
                            Error(
                                diagnostic "SEM075" tree name.Range $"type parameter '{name.Text}' takes no arguments"
                            )
                    | None, None, Some identity when
                        arguments.IsEmpty
                        && match identity with
                           | BuiltinTypeIdentity.I32
                           | BuiltinTypeIdentity.I64
                           | BuiltinTypeIdentity.U8
                           | BuiltinTypeIdentity.U16
                           | BuiltinTypeIdentity.U32
                           | BuiltinTypeIdentity.USize
                           | BuiltinTypeIdentity.Bool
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
                        Ok(BuiltinTypes.id builtins identity)
                    | None, None, None when arguments.IsEmpty && importedTypesByName.ContainsKey name.Text ->
                        Ok importedTypesByName[name.Text]
                    | None, None, Some BuiltinTypeIdentity.Box when arguments.Length = 1 ->
                        match arguments with
                        | [ [ hole ] ] when hole.Kind = Identifier && hole.Text = "_" ->
                            Ok(requestConstructor builtins.Box [ None ])
                        | _ ->
                            arguments
                            |> List.map (resolveTokens substitution)
                            |> collectResults
                            |> Result.map (requestBoxApplication name.Range)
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
                            Ok(requestConstructor (applicationTemplateId (BuiltinTemplate template)) [ None ])
                        | _ ->
                            arguments
                            |> List.map (resolveTokens substitution)
                            |> collectResults
                            |> Result.map (fun values -> requestApplicationCore (BuiltinTemplate template) values)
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
                    | None, None, Some BuiltinTypeIdentity.SmallList when arguments.Length = 2 ->
                        match arguments[1] with
                        | [ length ] when length.Kind = Integer ->
                            match UInt64.TryParse(length.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                            | true, value when value > 0UL ->
                                resolveTokens substitution arguments[0]
                                |> Result.map (fun element ->
                                    let storage = requestFixedArray element value
                                    requestApplicationCore (BuiltinTemplate BuiltinSmallList) [ element; storage ])
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM225"
                                        tree
                                        length.Range
                                        "SmallList capacity must be a positive usize constant"
                                )
                        | _ ->
                            Error(
                                diagnostic
                                    "SEM225"
                                    tree
                                    name.Range
                                    "SmallList capacity must be a positive usize constant"
                            )
                    | None, None, Some BuiltinTypeIdentity.SmallList ->
                        Error(
                            diagnostic "SEM076" tree name.Range "type 'SmallList' expects an element type and capacity"
                        )
                    | None, None, _ -> Error(diagnostic "SEM010" tree name.Range $"unknown type '{name.Text}'")
                    | None, Some header, _ when header.Parameters.IsEmpty && arguments.IsEmpty -> Ok header.TypeId
                    | None, Some header, _ when header.Parameters.IsEmpty ->
                        Error(diagnostic "SEM075" tree name.Range $"type '{name.Text}' is not generic")
                    | None, Some header, _ ->
                        let assigned = Array.create header.Parameters.Length None
                        let mutable nextPosition = 0
                        let mutable labeled = false
                        let mutable argumentProblem = None

                        for argument in arguments do
                            match argument with
                            | label :: colon :: value when
                                label.Kind = Identifier && colon.Kind = Colon && not value.IsEmpty
                                ->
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
                                Some(
                                    diagnostic
                                        "SEM290"
                                        tree
                                        name.Range
                                        $"type '{name.Text}' is missing required generic arguments"
                                )

                        let slots =
                            List.zip header.Parameters (assigned |> Array.toList)
                            |> List.map (fun (parameter, tokens) ->
                                match tokens with
                                | Some [ hole ] when hole.Kind = Identifier && hole.Text = "_" -> Ok None
                                | Some tokens ->
                                    resolveTokens substitution tokens
                                    |> Result.bind (fun typeId ->
                                        let constructorArity =
                                            match constructorsById.TryGetValue typeId with
                                            | true, constructor -> Some constructor.HoleCount
                                            | _ ->
                                                match genericParametersById.TryGetValue typeId with
                                                | true, { Kind = ConstructorKind arity } -> Some arity
                                                | _ -> None

                                        if Hkt.accepts parameter.Kind constructorArity None then
                                            Ok(Some typeId)
                                        else
                                            Error(
                                                diagnostic
                                                    "SEM282"
                                                    tree
                                                    name.Range
                                                    $"generic argument for '{parameter.Name}' does not match its declared kind"
                                            ))
                                | None -> Error(diagnostic "SEM290" tree name.Range "missing generic argument"))

                        match
                            argumentProblem,
                            slots
                            |> List.tryPick (function
                                | Error problem -> Some problem
                                | Ok _ -> None)
                        with
                        | Some problem, _
                        | _, Some problem -> Error problem
                        | None, None ->
                            let slots = slots |> List.choose Result.toOption

                            if slots |> List.exists Option.isNone then
                                Ok(requestConstructor header.TypeId slots)
                            else
                                slots |> List.choose id |> requestApplication header |> Ok

                and requestBoxApplication range arguments =
                    requestApplicationCore (BuiltinTemplate BuiltinBox) arguments

                and requestApplication header arguments =
                    requestApplicationCore (DeclaredTemplate header) arguments

                and requestApplicationCore template arguments =
                    if List.contains builtins.Allocator arguments then
                        errors.Add(
                            diagnostic
                                "SEM148"
                                tree
                                (TextRange.create 0 0)
                                "Allocator cannot be stored in a generic type"
                        )

                    if
                        match template with
                        | BuiltinTemplate _ -> false
                        | ParameterTemplate _ -> false
                        | DeclaredTemplate _ ->
                            arguments
                            |> List.exists (fun typeId ->
                                match applicationsById.TryGetValue typeId with
                                | true, { Template = BuiltinTemplate BuiltinBox } -> true
                                | _ -> false)
                    then
                        errors.Add(
                            diagnostic
                                "SEM150"
                                tree
                                (match template with
                                 | DeclaredTemplate template -> template.Syntax.Range
                                 | ParameterTemplate _ -> TextRange.create 0 0
                                 | BuiltinTemplate _ -> TextRange.create 0 0)
                                "Box cannot be used as a generic type argument before owner provenance"
                        )

                    let templateId = applicationTemplateId template

                    match applicationsByKey.TryGetValue((templateId, arguments)) with
                    | true, application -> application.TypeId
                    | _ ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        let application =
                            { TypeId = typeId
                              Template = template
                              Arguments = arguments
                              Imported = false
                              ImportedConcrete = None
                              FieldIds = []
                              CaseIds = [] }

                        applications.Add application
                        applicationsByKey.Add((templateId, arguments), application)
                        applicationsById.Add(typeId, application)
                        typeId

                and collectResults values =
                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        Ok(
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)
                        )

                and resolveType (substitution: Map<string, TypeId>) (syntax: TypeSyntax option) =
                    match syntax with
                    | None -> Ok builtins.Unit
                    | Some syntax ->
                        match syntax.FixedArray with
                        | Some(element, Some length) ->
                            match UInt64.TryParse length.Text with
                            | true, value ->
                                resolveType substitution (Some element)
                                |> Result.map (fun elementType -> requestFixedArray elementType value)
                            | _ -> Error(diagnostic "SEM207" tree length.Range "invalid fixed-array length")
                        | Some(_, None) -> Error(diagnostic "SEM207" tree syntax.Range "fixed-array length is missing")
                        | None ->
                            match syntax.Boundary, syntax.Name, syntax.Associated with
                            | ForeignFunctionSyntax(convention, parameters, result), _, _ ->
                                let convention =
                                    match convention |> Option.map (fun token -> token.Text.Trim('"')) with
                                    | Some "c" -> Ok C
                                    | Some "winapi" -> Ok WinApi
                                    | Some value ->
                                        Error(
                                            diagnostic
                                                "SEM260"
                                                tree
                                                syntax.Range
                                                $"unsupported foreign function-pointer convention '{value}'"
                                        )
                                    | None ->
                                        Error(
                                            diagnostic
                                                "SEM260"
                                                tree
                                                syntax.Range
                                                "foreign function-pointer convention is missing"
                                        )

                                let parameterTypes = parameters |> List.map (Some >> resolveType substitution)
                                let resultType = resolveType substitution result

                                match convention, collectResults parameterTypes, resultType with
                                | Ok convention, Ok parameterTypes, Ok resultType ->
                                    Ok(requestForeignFunctionType convention parameterTypes resultType)
                                | Error problem, _, _
                                | _, Error problem, _
                                | _, _, Error problem -> Error problem
                            | CallableSyntax callable, _, _ ->
                                let parameterTypes =
                                    callable.Parameters
                                    |> List.map (fun parameter -> resolveType substitution (Some parameter.Type))

                                let resultType = resolveType substitution callable.Result

                                let failureType =
                                    match callable.Failure with
                                    | Some failure -> resolveType substitution (Some failure) |> Result.map Some
                                    | None -> Ok None

                                match collectResults parameterTypes, resultType, failureType with
                                | Ok parameterTypes, Ok resultType, Ok failureType when
                                    not (callable.Scoped && callable.Escaping)
                                    ->
                                    Ok(
                                        requestCallableType
                                            { UnsafeCallerObligation = callable.Unsafe
                                              Scoped = callable.Scoped
                                              Escaping = callable.Escaping
                                              NoAlloc = callable.NoAlloc
                                              NonBlocking = callable.NonBlocking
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
                                                | Some SuspendingExecutionSyntax -> Suspending }
                                    )
                                | Ok _, Ok _, Ok _ ->
                                    Error(
                                        diagnostic
                                            "SEM298"
                                            tree
                                            syntax.Range
                                            "callable type cannot be both scoped and escaping"
                                    )
                                | Error problem, _, _
                                | _, Error problem, _
                                | _, _, Error problem -> Error problem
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
                                let qualified = $"{name.Text}.{associated.Text}"

                                match Map.tryFind qualified substitution, BuiltinTypeIdentity.tryParse qualified with
                                | Some typeId, _ -> Ok typeId
                                | None, Some identity -> Ok(BuiltinTypes.id builtins identity)
                                | None, None ->
                                    Error(
                                        diagnostic
                                            "SEM103"
                                            tree
                                            syntax.Range
                                            $"associated type '{qualified}' cannot be normalized"
                                    )
                            | NamedTypeSyntax, Some name, Some associated ->
                                let qualified = $"{name.Text}.{associated.Text}"

                                match Map.tryFind qualified substitution with
                                | None ->
                                    Error(
                                        diagnostic
                                            "SEM103"
                                            tree
                                            syntax.Range
                                            $"associated constructor '{qualified}' cannot be normalized"
                                    )
                                | Some constructorId ->
                                    syntax.Arguments
                                    |> List.map (_.Tokens >> resolveTokens substitution)
                                    |> collectResults
                                    |> Result.bind (fun arguments ->
                                        match genericParametersById.TryGetValue constructorId with
                                        | true, ({ Kind = ConstructorKind arity } as parameter) when
                                            arity = arguments.Length
                                            ->
                                            Ok(requestApplicationCore (ParameterTemplate parameter) arguments)
                                        | true, { Kind = ConstructorKind arity } ->
                                            Error(
                                                diagnostic
                                                    "SEM281"
                                                    tree
                                                    syntax.Range
                                                    $"associated constructor '{qualified}' expects {arity} arguments, found {arguments.Length}"
                                            )
                                        | _ ->
                                            match constructorsById.TryGetValue constructorId with
                                            | true, constructor ->
                                                match
                                                    Hkt.apply arguments constructor,
                                                    templateById constructor.TemplateTypeId
                                                with
                                                | Ok completed, Some template ->
                                                    Ok(requestApplicationCore template completed)
                                                | Error message, _ ->
                                                    Error(diagnostic "SEM281" tree syntax.Range message)
                                                | _, None ->
                                                    Error(
                                                        diagnostic
                                                            "SEM283"
                                                            tree
                                                            syntax.Range
                                                            "constructor template identity cannot be normalized"
                                                    )
                                            | _ ->
                                                Error(
                                                    diagnostic
                                                        "SEM281"
                                                        tree
                                                        syntax.Range
                                                        $"associated item '{qualified}' is not a type constructor"
                                                ))
                            | NamedTypeSyntax, Some name, None ->
                                resolveName substitution name (syntax.Arguments |> List.map _.Tokens)

                let localAliases =
                    uniqueAliasHeaders
                    |> List.choose (fun alias ->
                        match resolveLocalAlias alias with
                        | Ok value -> Some value
                        | Error problem ->
                            errors.Add problem
                            None)

                let definitionFor (header: TypeHeader) =
                    let substitution =
                        header.Parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    let fields = ResizeArray<SemanticField>()
                    let cases = ResizeArray<SemanticCase>()
                    let seen = HashSet<string>(StringComparer.Ordinal)

                    let representation =
                        header.Syntax.Attributes
                        |> List.tryPick (fun attribute ->
                            match attribute.Text with
                            | "repr(C)" -> Some CRepresentation
                            | "repr(transparent)" -> Some TransparentRepresentation
                            | text when
                                text.StartsWith("repr(C,packed:", StringComparison.Ordinal)
                                && text.EndsWith(')')
                                ->
                                match Int32.TryParse(text.Substring(14, text.Length - 15)) with
                                | true, packing when packing > 0 && (packing &&& (packing - 1)) = 0 ->
                                    Some(PackedCRepresentation packing)
                                | _ ->
                                    errors.Add(
                                        diagnostic
                                            "SEM242"
                                            tree
                                            attribute.Range
                                            "C packing must be a positive power of two"
                                    )

                                    None
                            | text when text.StartsWith("repr(", StringComparison.Ordinal) ->
                                errors.Add(
                                    diagnostic "SEM243" tree attribute.Range $"unsupported representation '{text}'"
                                )

                                None
                            | _ -> None)

                    match representation, header.Syntax.Kind with
                    | Some CRepresentation, (StructDeclaration | UnionDeclaration) -> ()
                    | Some(PackedCRepresentation _), (StructDeclaration | UnionDeclaration) -> ()
                    | Some TransparentRepresentation, (StructDeclaration | OpaqueDeclaration) -> ()
                    | Some _, _ ->
                        errors.Add(
                            diagnostic
                                "SEM244"
                                tree
                                header.Syntax.Range
                                "C representation is not valid for this declaration kind"
                        )
                    | None, _ -> ()

                    if
                        header.Syntax.Kind = UnionDeclaration
                        && representation.IsSome
                        && not (
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "unsafe")
                        )
                    then
                        errors.Add(diagnostic "SEM245" tree header.Syntax.Range "a raw C union must be declared unsafe")

                    if header.Syntax.Kind = FlagsEnumDeclaration then
                        errors.Add(
                            diagnostic
                                "SEM067"
                                tree
                                header.Syntax.Range
                                "flags enum requires unsigned bit-value semantics not yet admitted"
                        )

                    if header.Syntax.Kind = OpaqueDeclaration then
                        match header.Syntax.Representation with
                        | None ->
                            errors.Add(
                                diagnostic
                                    "SEM177"
                                    tree
                                    header.Syntax.Range
                                    "representationless opaque types require a compiler primitive owner"
                            )
                        | Some representation when representation.Boundary <> NamedTypeSyntax ->
                            errors.Add(
                                diagnostic
                                    "SEM178"
                                    tree
                                    representation.Range
                                    "opaque representation must be a named type"
                            )
                        | Some representation ->
                            match resolveType substitution (Some representation) with
                            | Error problem -> errors.Add problem
                            | Ok type' ->
                                let fieldId, next = SemanticContext.addField currentContext
                                currentContext <- next

                                fields.Add
                                    { FieldId = fieldId
                                      Name = "Value"
                                      Type = type'
                                      Origin = representation.Range }

                    for field in header.Syntax.Fields do
                        match field.Name, resolveType substitution (Some field.Type) with
                        | None, _ -> errors.Add(diagnostic "SEM042" tree field.Range "field name is missing")
                        | _, Error problem -> errors.Add problem
                        | Some name, Ok _ when not (seen.Add name.Text) ->
                            errors.Add(diagnostic "SEM043" tree name.Range $"duplicate field '{name.Text}'")
                        | Some name, Ok type' ->
                            let fieldId, next = SemanticContext.addField currentContext
                            currentContext <- next

                            fields.Add
                                { FieldId = fieldId
                                  Name = name.Text
                                  Type = type'
                                  Origin = field.Range }

                    let seenCases = HashSet<string>(StringComparer.Ordinal)

                    for case in header.Syntax.Cases do
                        match case.Name with
                        | None -> errors.Add(diagnostic "SEM045" tree case.Range "case name is missing")
                        | Some name when not (seenCases.Add name.Text) ->
                            errors.Add(diagnostic "SEM046" tree name.Range $"duplicate case '{name.Text}'")
                        | Some name ->
                            let caseId, next = SemanticContext.addCase currentContext
                            currentContext <- next
                            let payload = ResizeArray<SemanticField>()

                            if header.Syntax.Kind <> UnionDeclaration && not case.Payload.IsEmpty then
                                errors.Add(diagnostic "SEM068" tree case.Range "only union cases may carry payloads")

                            for index, syntax in
                                (if header.Syntax.Kind = UnionDeclaration then
                                     case.Payload
                                 else
                                     [])
                                |> List.indexed do
                                match resolveType substitution (Some syntax) with
                                | Error problem -> errors.Add problem
                                | Ok type' ->
                                    let fieldId, next = SemanticContext.addField currentContext
                                    currentContext <- next

                                    payload.Add
                                        { FieldId = fieldId
                                          Name = $"Item{index + 1}"
                                          Type = type'
                                          Origin = syntax.Range }

                            cases.Add
                                { CaseId = caseId
                                  Name = name.Text
                                  Fields = payload |> Seq.toList
                                  Origin = case.Range }

                    { TypeId = header.TypeId
                      Name = header.Name
                      Exported = header.Syntax.ExportKeyword.IsSome
                      Representation = representation
                      MoveOnlyRoot =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "move_only")
                      MustDropRoot =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "must_drop")
                      NoSendRoot =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "no_send")
                      NoSuspendRoot =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "no_suspend")
                      Kind =
                        match header.Syntax.Kind with
                        | StructDeclaration -> StructType
                        | ViewStructDeclaration -> ViewStructType
                        | EnumDeclaration -> EnumType
                        | FlagsEnumDeclaration -> FlagsEnumType
                        | UnionDeclaration -> UnionType
                        | OpaqueDeclaration ->
                            match fields |> Seq.tryHead with
                            | Some field -> OpaqueType field.Type
                            | None -> OpaqueType builtins.Unit
                      Fields = fields |> Seq.toList
                      Cases = cases |> Seq.toList
                      Origin = header.Syntax.Range }

                let allDefinitions =
                    uniqueHeaders |> List.map (fun header -> header, definitionFor header)

                let definitionsById =
                    (importedTypes
                     @ (allDefinitions |> List.map snd)
                     @ (foreignFunctionTypes |> Seq.toList)
                     @ (callableTypes |> Seq.toList))
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let rec substituteBoundaryType substitution typeId =
                    match Map.tryFind typeId substitution with
                    | Some replacement -> replacement
                    | None ->
                        match applicationsById.TryGetValue typeId with
                        | true, application ->
                            application.Arguments
                            |> List.map (substituteBoundaryType substitution)
                            |> requestApplicationCore application.Template
                        | _ -> typeId

                let rec validateBoundaryPath typeId path =
                    match path with
                    | [] -> true
                    | name :: rest ->
                        let definition, substitution =
                            match applicationsById.TryGetValue typeId with
                            | true,
                              { Template = DeclaredTemplate template
                                Arguments = arguments } ->
                                Map.tryFind template.TypeId definitionsById,
                                List.zip (template.Parameters |> List.map _.TypeId) arguments |> Map.ofList
                            | _ -> Map.tryFind typeId definitionsById, Map.empty

                        match definition with
                        | Some definition when definition.Kind = StructType || definition.Kind = ViewStructType ->
                            definition.Fields
                            |> List.tryFind (fun field -> field.Name = name)
                            |> Option.exists (fun field ->
                                validateBoundaryPath (substituteBoundaryType substitution field.Type) rest)
                        | Some definition when definition.Kind = UnionType || definition.Kind = EnumType ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.Name = name)
                            |> Option.exists (fun case ->
                                match rest, case.Fields with
                                | [], _ -> true
                                | fieldName :: fieldRest, fields ->
                                    (fields
                                     |> List.tryFind (fun field -> field.Name = fieldName)
                                     |> Option.exists (fun field ->
                                         validateBoundaryPath
                                             (substituteBoundaryType substitution field.Type)
                                             fieldRest))
                                    || (match fields with
                                        | [ field ] ->
                                            validateBoundaryPath (substituteBoundaryType substitution field.Type) rest
                                        | _ -> false))
                        | _ -> false

                let ordinaryTypes =
                    (importedTypes
                     |> List.filter (fun definition ->
                         importedTypeTemplates
                         |> List.exists (fun template -> template.Definition.TypeId = definition.TypeId)
                         |> not))
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then Some definition else None))

                let templates =
                    importedTypeTemplates
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then
                               None
                           else
                               Some
                                   { Definition = definition
                                     Parameters = header.Parameters }))

                let templateDefinitions =
                    Dictionary<TypeId, SemanticTypeDefinition>(
                        templates
                        |> Seq.map (fun template -> KeyValuePair(template.Definition.TypeId, template.Definition))
                    )

                let resolveInterfaceType substitution (syntax: TypeSyntax) =
                    match syntax.Boundary, syntax.Name with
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
                    | CallableSyntax _, _ ->
                        Error(diagnostic "SEM181" tree syntax.Range "a callable type is not an interface")
                    | NamedTypeSyntax, None -> Error(diagnostic "SEM086" tree syntax.Range "interface name is missing")
                    | NamedTypeSyntax, Some name when
                        BuiltinProtocolIdentity.is BuiltinProtocolIdentity.Allocator name.Text
                        && syntax.Arguments.IsEmpty
                        ->
                        Ok(
                            { InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                              SelfTypeId = builtins.Allocator
                              SelfKind = ConcreteTypeKind
                              Name = BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Allocator
                              Parameters = []
                              Origin = name.Range },
                            []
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
                        | Some header ->
                            syntax.Arguments
                            |> List.map (_.Tokens >> resolveTokens substitution)
                            |> collectResults
                            |> Result.bind (fun arguments ->
                                if List.contains builtins.Allocator arguments then
                                    Error(
                                        diagnostic
                                            "SEM148"
                                            tree
                                            syntax.Range
                                            "Allocator cannot be used as a generic interface argument"
                                    )
                                else
                                    Ok(header, arguments))

                let resolveConstraints (substitution: Map<string, TypeId>) (constraints: ConstraintSyntax list) =
                    let resolveSubject (syntax: TypeSyntax) =
                        match syntax.Name, syntax.Associated, syntax.Arguments with
                        | Some name, None, [] ->
                            match Map.tryFind name.Text substitution with
                            | Some typeId -> Ok typeId
                            | None -> resolveType substitution (Some syntax)
                        | _ -> resolveType substitution (Some syntax)

                    let values =
                        constraints
                        |> List.collect (fun constraint' ->
                            constraint'.Interfaces
                            |> List.map (fun interfaceSyntax ->
                                match
                                    resolveSubject constraint'.Subject,
                                    resolveInterfaceType substitution interfaceSyntax
                                with
                                | Ok subject, Ok(interface', arguments) ->
                                    let subjectConstructorArity =
                                        match genericParametersById.TryGetValue subject with
                                        | true, { Kind = ConstructorKind arity } -> Some arity
                                        | _ ->
                                            match constructorsById.TryGetValue subject with
                                            | true, constructor -> Some constructor.HoleCount
                                            | _ -> None

                                    if Hkt.accepts interface'.SelfKind subjectConstructorArity None then
                                        Ok
                                            { Subject = subject
                                              InterfaceId = interface'.InterfaceId
                                              Arguments = arguments }
                                    else
                                        Error(
                                            diagnostic
                                                "SEM285"
                                                tree
                                                constraint'.Subject.Range
                                                $"constraint subject kind does not match interface '{interface'.Name}'"
                                        )
                                | Error problem, _
                                | _, Error problem -> Error problem))

                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        Ok(
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)
                        )

                let bindConst typeId syntax =
                    match syntax with
                    | IntegerExpression token when typeId = builtins.I32 ->
                        match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value ->
                            Ok
                                { Kind = BoundInt32Constant value
                                  Type = typeId
                                  Origin = token.Range }
                        | _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
                    | IntegerExpression token when typeId = builtins.I64 ->
                        match Int64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value ->
                            Ok
                                { Kind = BoundInt64Constant value
                                  Type = typeId
                                  Origin = token.Range }
                        | _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i64 range")
                    | IntegerExpression token when
                        typeId = builtins.U8
                        || typeId = builtins.U16
                        || typeId = builtins.U32
                        || typeId = builtins.USize
                        ->
                        match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value when
                            typeId = builtins.USize
                            || (typeId = builtins.U32 && value <= uint64 UInt32.MaxValue)
                            || (typeId = builtins.U16 && value <= uint64 UInt16.MaxValue)
                            || (typeId = builtins.U8 && value <= uint64 Byte.MaxValue)
                            ->
                            Ok
                                { Kind = BoundUnsignedConstant value
                                  Type = typeId
                                  Origin = token.Range }
                        | _ ->
                            let name =
                                if typeId = builtins.U8 then "u8"
                                elif typeId = builtins.U16 then "u16"
                                elif typeId = builtins.U32 then "u32"
                                else "usize"

                            Error(diagnostic "SEM006" tree token.Range $"integer literal is outside {name} range")
                    | BooleanExpression(token, value) when typeId = builtins.Bool ->
                        Ok
                            { Kind = BoundBooleanConstant value
                              Type = typeId
                              Origin = token.Range }
                    | _ ->
                        Error(
                            diagnostic
                                "SEM088"
                                tree
                                (expressionRange syntax)
                                "associated const default must be a matching primitive constant"
                        )

                let semanticInterfaces = ResizeArray<SemanticInterface>(importedInterfaces)

                let nominalConsumingMethod (interface': SemanticInterface) =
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

                let nominalDischargeMethod interface' =
                    nominalConsumingMethod interface'
                    |> Option.filter (fun method' -> method'.NoAlloc && method'.NoPanic && method'.NoTrap)

                for header in uniqueInterfaceHeaders do
                    let baseSubstitution =
                        ("Self", header.SelfTypeId)
                        :: (header.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId))
                        |> Map.ofList

                    let mutable interfaceSubstitution = baseSubstitution
                    let associatedTypes = ResizeArray<string * TypeId * TypeId option>()

                    let associatedConstructors =
                        ResizeArray<string * SemanticGenericParameter * TypeId option>()

                    let associatedConsts = ResizeArray<string * TypeId * BoundExpression option>()
                    let associatedRelations = ResizeArray<string * AssociatedRelationValue>()
                    let methods = ResizeArray<SemanticInterfaceMethod>()
                    let memberNames = HashSet<string>(StringComparer.Ordinal)

                    for associated in header.Syntax.AssociatedTypes do
                        match associated.Name with
                        | None ->
                            errors.Add(diagnostic "SEM089" tree associated.Range "associated type name is missing")
                        | Some name when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name ->
                            let associatedTypeId, next = SemanticContext.addType currentContext
                            currentContext <- next
                            interfaceSubstitution <- Map.add $"Self.{name.Text}" associatedTypeId interfaceSubstitution

                            let parameter =
                                { TypeId = associatedTypeId
                                  Name = name.Text
                                  Kind = ConstructorKind associated.ConstructorArity }

                            if associated.ConstructorArity > 0 then
                                genericParametersById[associatedTypeId] <- parameter

                            let value =
                                associated.Value
                                |> Option.map (fun syntax -> resolveType interfaceSubstitution (Some syntax))

                            match value with
                            | Some(Error problem) -> errors.Add problem
                            | _ when associated.ConstructorArity = 0 ->
                                associatedTypes.Add(name.Text, associatedTypeId, value |> Option.bind Result.toOption)
                            | _ ->
                                let value = value |> Option.bind Result.toOption

                                match value with
                                | Some constructorId ->
                                    let arity =
                                        match constructorsById.TryGetValue constructorId with
                                        | true, constructor -> Some constructor.HoleCount
                                        | _ ->
                                            match genericParametersById.TryGetValue constructorId with
                                            | true, { Kind = ConstructorKind arity } -> Some arity
                                            | _ -> None

                                    if arity <> Some associated.ConstructorArity then
                                        errors.Add(
                                            diagnostic
                                                "SEM286"
                                                tree
                                                associated.Range
                                                $"associated constructor '{name.Text}' default must have arity {associated.ConstructorArity}"
                                        )
                                | None -> ()

                                associatedConstructors.Add(name.Text, parameter, value)

                    for associated in header.Syntax.AssociatedConsts do
                        match associated.Name, resolveType interfaceSubstitution (Some associated.Type) with
                        | None, _ ->
                            errors.Add(diagnostic "SEM091" tree associated.Range "associated const name is missing")
                        | _, Error problem -> errors.Add problem
                        | Some name, Ok _ when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name, Ok typeId ->
                            let value = associated.Value |> Option.map (bindConst typeId)

                            match value with
                            | Some(Error problem) -> errors.Add problem
                            | _ -> associatedConsts.Add(name.Text, typeId, value |> Option.bind Result.toOption)

                    for associated in header.Syntax.AssociatedRelations do
                        match associated.Name with
                        | None ->
                            errors.Add(diagnostic "SEM197" tree associated.Range "associated relation name is missing")
                        | Some name when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name ->
                            match bindRelationDescriptor associated.Descriptor with
                            | Ok descriptor -> associatedRelations.Add(name.Text, descriptor)
                            | Error message -> errors.Add(diagnostic "SEM198" tree associated.Range message)

                    for syntax in header.Syntax.Methods do
                        for attribute in syntax.Attributes do
                            errors.Add(
                                diagnostic
                                    (if attribute.Text = "cleanup" then "SEM161" else "SEM156")
                                    tree
                                    attribute.Range
                                    (if attribute.Text = "cleanup" then
                                         "@cleanup requires an inherent method"
                                     else
                                         $"unsupported attribute '@{attribute.Text}'")
                            )

                        if not syntax.DeclarationOnly then
                            errors.Add(
                                diagnostic
                                    "SEM109"
                                    tree
                                    syntax.Range
                                    "interface default bodies are not admitted by the named-static checkpoint"
                            )

                        if not syntax.Constraints.IsEmpty then
                            errors.Add(
                                diagnostic
                                    "SEM116"
                                    tree
                                    syntax.Range
                                    "interface method prerequisites are not admitted by the named-static checkpoint"
                            )

                        match syntax.Name with
                        | None -> errors.Add(diagnostic "SEM092" tree syntax.Range "interface function name is missing")
                        | Some name when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name ->
                            let parameters = ResizeArray<SemanticGenericParameter>()
                            let names = HashSet<string>(StringComparer.Ordinal)

                            for parameter in syntax.GenericParameters do
                                match parameter with
                                | ConstParameterSyntax(token, _) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM081"
                                            tree
                                            token.Range
                                            "const generic parameters require the admitted usize const domain"
                                    )
                                | ConstructorParameterSyntax(token, arity) when
                                    not (names.Add token.Text) || interfaceSubstitution.ContainsKey token.Text
                                    ->
                                    errors.Add(
                                        diagnostic
                                            "SEM077"
                                            tree
                                            token.Range
                                            $"invalid or duplicate constructor parameter '{token.Text}'"
                                    )
                                | ConstructorParameterSyntax(token, arity) ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next

                                    parameters.Add
                                        { TypeId = typeId
                                          Name = token.Text
                                          Kind = ConstructorKind arity }
                                | TypeParameterSyntax token when
                                    not (names.Add token.Text) || interfaceSubstitution.ContainsKey token.Text
                                    ->
                                    errors.Add(
                                        diagnostic
                                            "SEM077"
                                            tree
                                            token.Range
                                            $"invalid or duplicate type parameter '{token.Text}'"
                                    )
                                | TypeParameterSyntax token ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next

                                    parameters.Add
                                        { TypeId = typeId
                                          Name = token.Text
                                          Kind = ConcreteTypeKind }

                            let parameters = parameters |> Seq.toList

                            parameters
                            |> List.iter (fun parameter -> genericParametersById[parameter.TypeId] <- parameter)

                            let substitution =
                                parameters
                                |> List.fold
                                    (fun state parameter -> Map.add parameter.Name parameter.TypeId state)
                                    interfaceSubstitution

                            let receiverTypes =
                                syntax.Receiver
                                |> Option.map (fun _ -> [ Ok header.SelfTypeId ])
                                |> Option.defaultValue []

                            let parameterTypes =
                                receiverTypes
                                @ (syntax.Parameters
                                   |> List.map (fun parameter -> resolveType substitution (Some parameter.Type)))

                            let resultType = resolveType substitution syntax.ReturnType

                            let failureType =
                                syntax.FailureType
                                |> Option.map (fun syntax -> resolveType substitution (Some syntax))

                            syntax.Parameters
                            |> List.tryFind (fun parameter -> parameter.Role <> Ordinary && parameter.Mode <> Look)
                            |> Option.iter (fun parameter ->
                                errors.Add(
                                    diagnostic
                                        "SEM146"
                                        tree
                                        parameter.Range
                                        "using and storage-destination parameters must use Look authority"
                                ))

                            match collectResults parameterTypes, resultType, failureType with
                            | Error problem, _, _
                            | _, Error problem, _
                            | _, _, Some(Error problem) -> errors.Add problem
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
                                    errors.Add(
                                        diagnostic
                                            "SEM148"
                                            tree
                                            syntax.Range
                                            "Allocator cannot be a using capability and must use Look authority"
                                    )

                                if
                                    List.zip explicitParameterTypes syntax.Parameters
                                    |> List.exists (fun (typeId, parameter) ->
                                        parameter.Role = StorageDestination && typeId <> builtins.Allocator)
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM148"
                                            tree
                                            syntax.Range
                                            "StorageDestination requires an Allocator value"
                                    )

                                if
                                    syntax.Parameters
                                    |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                                    |> List.length
                                    |> fun count -> count > 1
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM145"
                                            tree
                                            syntax.Range
                                            "a function may declare at most one StorageDestination"
                                    )

                                if
                                    List.zip explicitParameterTypes syntax.Parameters
                                    |> List.exists (fun (typeId, parameter) ->
                                        parameter.Mode <> Take
                                        && (match applicationsById.TryGetValue typeId with
                                            | true, { Template = BuiltinTemplate BuiltinBox } -> true
                                            | _ -> false))
                                then
                                    errors.Add(
                                        diagnostic "SEM153" tree syntax.Range "Box parameters require Take authority"
                                    )

                                if
                                    resultType = builtins.Allocator
                                    || failureType |> Option.bind Result.toOption = Some builtins.Allocator
                                then
                                    errors.Add(
                                        diagnostic "SEM148" tree syntax.Range "Allocator cannot be returned or failed"
                                    )

                                if
                                    failureType
                                    |> Option.bind Result.toOption
                                    |> Option.exists (fun typeId ->
                                        match applicationsById.TryGetValue typeId with
                                        | true, { Template = BuiltinTemplate BuiltinBox } -> true
                                        | _ -> false)
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM153"
                                            tree
                                            syntax.Range
                                            "Box failure type requires owner provenance"
                                    )

                                let functionId, next = SemanticContext.addFunction currentContext
                                currentContext <- next

                                let effects = bindEffectNames syntax.Effects

                                let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
                                let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

                                let validatePath root path =
                                    let typeId =
                                        match root with
                                        | ReceiverRoot ->
                                            if syntax.Receiver.IsSome then
                                                Some header.SelfTypeId
                                            else
                                                None
                                        | ParameterRoot index -> explicitParameterTypes |> List.tryItem index
                                        | ResultRoot -> Some resultType

                                    typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

                                let relations, relationApplications, accessSummary =
                                    match
                                        bindFunctionRelations
                                            syntax.Receiver
                                            syntax.Parameters
                                            validatePath
                                            (fun name ->
                                                associatedRelations |> Seq.tryFind (fst >> (=) name) |> Option.map snd)
                                            syntax.Effects
                                    with
                                    | Ok value -> value
                                    | Error message ->
                                        errors.Add(diagnostic "SEM201" tree syntax.Range message)
                                        RelationDescriptor.independent, [], AccessSummary.independent

                                if (pureEffect && not noAlloc) || ((noPanic || noTrap) && not noAlloc) then
                                    errors.Add(
                                        diagnostic
                                            "SEM196"
                                            tree
                                            syntax.Range
                                            "pure, no_panic, and no_trap require noalloc"
                                    )

                                methods.Add
                                    { FunctionId = functionId
                                      Name = name.Text
                                      HasReceiver = syntax.Receiver.IsSome
                                      GenericParameters = parameters
                                      ParameterNames =
                                        (syntax.Receiver |> Option.map (fun _ -> [ "self" ]) |> Option.defaultValue [])
                                        @ (syntax.Parameters
                                           |> List.map (fun parameter ->
                                               parameter.Name |> Option.map _.Text |> Option.defaultValue ""))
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
                                      NoPanic = effects.Contains "no_panic"
                                      NoTrap = effects.Contains "no_trap"
                                      Execution =
                                        match syntax.Execution with
                                        | None -> Direct
                                        | Some SelectableExecutionSyntax -> Selectable
                                        | Some SuspendingExecutionSyntax -> Suspending
                                      Relations = relations
                                      AccessSummary = accessSummary
                                      RelationApplications = relationApplications
                                      HasDefault = not syntax.DeclarationOnly }

                    match resolveConstraints interfaceSubstitution header.Syntax.Constraints with
                    | Error problem -> errors.Add problem
                    | Ok constraints ->
                        let interface' =
                            { InterfaceId = header.InterfaceId
                              SelfTypeId = header.SelfTypeId
                              SelfKind = header.SelfKind
                              Name = header.Name
                              Exported = header.Syntax.ExportKeyword.IsSome
                              Parameters = header.Parameters
                              Constraints = constraints
                              AssociatedTypes = associatedTypes |> Seq.toList
                              AssociatedConstructors = associatedConstructors |> Seq.toList
                              AssociatedConsts = associatedConsts |> Seq.toList
                              AssociatedRelations = associatedRelations |> Seq.toList
                              Methods = methods |> Seq.toList }

                        if
                            not interface'.Parameters.IsEmpty
                            && not (
                                BuiltinProtocolIdentity.is BuiltinProtocolIdentity.From interface'.Name
                                && interface'.Parameters.Length = 1
                            )
                            && not (interface'.Parameters.Length = 1 && (nominalConsumingMethod interface').IsSome)
                        then
                            errors.Add(
                                diagnostic
                                    "SEM108"
                                    tree
                                    header.Syntax.Range
                                    "generic interface is outside the admitted named-static capability subset"
                            )

                        semanticInterfaces.Add interface'

                let semanticInterfacesById =
                    semanticInterfaces
                    |> Seq.map (fun interface' -> interface'.InterfaceId, interface')
                    |> Map.ofSeq

                let opaqueDrafts = Dictionary<TypeId, OpaqueInterfaceDraft>()
                let erasedDrafts = Dictionary<TypeId, ErasedInterfaceDraft>()
                let erasedByContract = Dictionary<InterfaceId * TypeId list, ErasedInterfaceDraft>()

                let resolveClosedType syntax = resolveType Map.empty syntax

                let pendingFunctionApplications =
                    ResizeArray<Map<string, TypeId> * ExpressionSyntax>()

                let functionDeclarations =
                    (tree.Functions |> List.map (fun syntax -> None, syntax))
                    @ (uniqueHeaders
                       |> List.collect (fun owner ->
                           owner.Syntax.Methods |> List.map (fun syntax -> Some owner, syntax)))

                for owner, syntax in functionDeclarations do
                    let parameters = ResizeArray<SemanticGenericParameter>()
                    let names = HashSet<string>(StringComparer.Ordinal)

                    if
                        (syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "cleanup"))
                        && not syntax.GenericParameters.IsEmpty
                    then
                        errors.Add(
                            diagnostic
                                "SEM159"
                                tree
                                syntax.Range
                                "cleanup cannot declare method-local generic parameters"
                        )

                    owner
                    |> Option.iter (fun owner ->
                        for parameter in owner.Parameters do
                            names.Add parameter.Name |> ignore)

                    for parameter in syntax.GenericParameters do
                        match parameter with
                        | ConstParameterSyntax(token, _) ->
                            errors.Add(
                                diagnostic
                                    "SEM081"
                                    tree
                                    token.Range
                                    "const generic parameters require the admitted usize const domain"
                            )
                        | ConstructorParameterSyntax(token, arity) when
                            reservedTypeName token.Text || not (names.Add token.Text)
                            ->
                            errors.Add(
                                diagnostic
                                    "SEM077"
                                    tree
                                    token.Range
                                    $"invalid or duplicate constructor parameter '{token.Text}'"
                            )
                        | ConstructorParameterSyntax(token, arity) ->
                            let typeId, next = SemanticContext.addType currentContext
                            currentContext <- next

                            parameters.Add
                                { TypeId = typeId
                                  Name = token.Text
                                  Kind = ConstructorKind arity }
                        | TypeParameterSyntax token when reservedTypeName token.Text || not (names.Add token.Text) ->
                            errors.Add(
                                diagnostic
                                    "SEM077"
                                    tree
                                    token.Range
                                    $"invalid or duplicate type parameter '{token.Text}'"
                            )
                        | TypeParameterSyntax token ->
                            let typeId, next = SemanticContext.addType currentContext
                            currentContext <- next

                            parameters.Add
                                { TypeId = typeId
                                  Name = token.Text
                                  Kind = ConcreteTypeKind }

                    let parameters =
                        (owner |> Option.map _.Parameters |> Option.defaultValue [])
                        @ (parameters |> Seq.toList)

                    parameters
                    |> List.iter (fun parameter -> genericParametersById[parameter.TypeId] <- parameter)

                    let ownerTypeId =
                        owner
                        |> Option.map (fun owner ->
                            if owner.Parameters.IsEmpty then
                                owner.TypeId
                            else
                                requestApplicationCore (DeclaredTemplate owner) (owner.Parameters |> List.map _.TypeId))

                    let substitution =
                        parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    let substitution =
                        owner
                        |> Option.bind (fun _ -> ownerTypeId)
                        |> Option.map (fun ownerType -> Map.add "Self" ownerType substitution)
                        |> Option.defaultValue substitution

                    let allocate () =
                        let functionId, next = SemanticContext.addFunction currentContext
                        currentContext <- next
                        let bodyId, next = SemanticContext.addBody currentContext
                        currentContext <- next
                        functionId, bodyId

                    let isExtern =
                        syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "extern")

                    let trusted =
                        syntax.Name
                        |> Option.bind (fun name ->
                            (match owner with
                             | Some owner -> Ffi.trustedMemberKey rawFfiPackage moduleName owner.Name name.Text
                             | None -> Ffi.trustedFunctionKey rawFfiPackage moduleName name.Text)
                            |> trustedPrimitive)

                    let declarationOnlyPrimitive =
                        (syntax.Attributes
                         |> List.exists (fun attribute ->
                             attribute.Text = "trusted"
                             || attribute.Text.StartsWith("trusted(", StringComparison.Ordinal)))
                        && (match trusted with
                            | Some TrustedNativeThreadSpawn
                            | Some TrustedNativeThreadJoin
                            | Some TrustedNativeThreadScope
                            | Some TrustedNativeThreadScopeSpawn -> true
                            | _ -> false)

                    if syntax.DeclarationOnly && not isExtern && not declarationOnlyPrimitive then
                        errors.Add(diagnostic "SEM093" tree syntax.Range "only interface functions may omit a body")

                    if isExtern && not syntax.DeclarationOnly then
                        errors.Add(diagnostic "SEM234" tree syntax.Range "extern function must omit its body")

                    if
                        isExtern
                        && not (syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "unsafe"))
                    then
                        errors.Add(diagnostic "SEM235" tree syntax.Range "extern function must be unsafe")

                    if isExtern && not rawFfiAuthorized then
                        errors.Add(
                            diagnostic
                                "SEM236"
                                tree
                                syntax.Range
                                "RawFfi authority is required for the exact extern module"
                        )

                    syntax.FailureType
                    |> Option.filter (fun type' -> type'.Boundary = ErasedInterfaceSyntax)
                    |> Option.iter (fun type' ->
                        errors.Add(
                            diagnostic "SEM180" tree type'.Range "erased interface cannot be a typed failure payload"
                        ))

                    let resolveResultType syntax =
                        match syntax with
                        | Some { Boundary = OpaqueInterfaceSyntax } as boundary ->
                            if not parameters.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM182"
                                        tree
                                        boundary.Value.Range
                                        "generic opaque interface returns require projected generic capsules"
                                )
                            else
                                resolveInterfaceType
                                    substitution
                                    { boundary.Value with
                                        Boundary = NamedTypeSyntax }
                                |> Result.bind (fun (interface', arguments) ->
                                    let semanticInterface = semanticInterfacesById[interface'.InterfaceId]

                                    if
                                        not semanticInterface.AssociatedTypes.IsEmpty
                                        || not semanticInterface.AssociatedConsts.IsEmpty
                                    then
                                        Error(
                                            diagnostic
                                                "SEM188"
                                                tree
                                                boundary.Value.Range
                                                "opaque associated contracts require projected normalization"
                                        )
                                    else
                                        let typeId, next = SemanticContext.addType currentContext
                                        currentContext <- next

                                        opaqueDrafts.Add(
                                            typeId,
                                            { TypeId = typeId
                                              Interface = interface'
                                              InterfaceArguments = arguments
                                              FunctionId = None
                                              ImplementerTypeId = None }
                                        )

                                        Ok typeId)
                        | Some { Boundary = ErasedInterfaceSyntax } ->
                            Error(
                                diagnostic
                                    "SEM180"
                                    tree
                                    syntax.Value.Range
                                    "erased interface type requires a verified runtime dispatch representation"
                            )
                        | _ -> resolveType substitution syntax

                    let resolveParameterType syntax =
                        match syntax with
                        | Some { Boundary = ErasedInterfaceSyntax } as boundary ->
                            if not parameters.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM192"
                                        tree
                                        boundary.Value.Range
                                        "generic erased parameters require projected dispatch capsules"
                                )
                            else
                                resolveInterfaceType
                                    substitution
                                    { boundary.Value with
                                        Boundary = NamedTypeSyntax }
                                |> Result.bind (fun (interfaceHeader, arguments) ->
                                    let interface' = semanticInterfacesById[interfaceHeader.InterfaceId]

                                    let rec containsSelf visiting typeId =
                                        if typeId = interface'.SelfTypeId then
                                            true
                                        elif Set.contains typeId visiting then
                                            false
                                        else
                                            match applicationsById.TryGetValue typeId with
                                            | true, application ->
                                                application.Arguments
                                                |> List.exists (containsSelf (Set.add typeId visiting))
                                            | _ -> false

                                    let supported =
                                        interface'.Parameters.IsEmpty
                                        && interface'.Constraints.IsEmpty
                                        && interface'.AssociatedTypes.IsEmpty
                                        && interface'.AssociatedConsts.IsEmpty
                                        && interface'.Methods.Length = 1
                                        && (interface'.Methods
                                            |> List.forall (fun method' ->
                                                method'.GenericParameters.IsEmpty
                                                && method'.FailureType.IsNone
                                                && method'.Pure
                                                && method'.NoAlloc
                                                && method'.NoPanic
                                                && method'.NoTrap
                                                && not method'.ParameterModes.IsEmpty
                                                && method'.ParameterModes.Head = Look
                                                && method'.ParameterTypes.Head = interface'.SelfTypeId
                                                && not (containsSelf Set.empty method'.ResultType)
                                                && (method'.ParameterTypes.Tail
                                                    |> List.forall (containsSelf Set.empty >> not))))

                                    if not supported then
                                        Error(
                                            diagnostic
                                                "SEM193"
                                                tree
                                                boundary.Value.Range
                                                "erased interface requires scoped pure/noalloc/no_panic/no_trap Look dispatch without associated contracts"
                                        )
                                    else
                                        let key = interfaceHeader.InterfaceId, arguments

                                        match erasedByContract.TryGetValue key with
                                        | true, draft -> Ok draft.TypeId
                                        | _ ->
                                            let typeId, next = SemanticContext.addType currentContext
                                            currentContext <- next

                                            let draft =
                                                { TypeId = typeId
                                                  Interface = interfaceHeader
                                                  InterfaceArguments = arguments }

                                            erasedDrafts.Add(typeId, draft)
                                            erasedByContract.Add(key, draft)
                                            Ok typeId)
                        | _ -> resolveType substitution syntax

                    match resolveConstraints substitution syntax.Constraints with
                    | Error problem -> errors.Add problem
                    | Ok constraints ->
                        match
                            bindHeader
                                tree
                                trusted
                                ownerTypeId
                                None
                                parameters
                                constraints
                                resolveParameterType
                                resolveResultType
                                validateBoundaryPath
                                allocate
                                syntax
                        with
                        | Ok header ->
                            headers.Add header

                            match opaqueDrafts.TryGetValue header.ResultType with
                            | true, draft -> draft.FunctionId <- Some header.FunctionId
                            | _ -> ()
                        | Error problem -> errors.Add problem

                let rec discoverExpression substitution expression =
                    match expression with
                    | BracketExpression(NameExpression name, arguments, _) ->
                        resolveName substitution name (arguments |> List.map _.Tokens) |> ignore
                    | UnaryExpression(_, operand, _)
                    | FailExpression(operand, _)
                    | AttemptExpression(operand, _)
                    | TryExpression(operand, _)
                    | LabeledExpression(_, operand, _) -> discoverExpression substitution operand
                    | BinaryExpression(left, _, right, _) ->
                        discoverExpression substitution left
                        discoverExpression substitution right
                    | CallExpression(target, arguments, _) ->
                        match target with
                        | BracketExpression(NameExpression _, _, _) ->
                            pendingFunctionApplications.Add(substitution, target)
                        | _ -> ()

                        discoverExpression substitution target
                        arguments |> List.iter (discoverExpression substitution)
                    | MemberExpression(receiver, _, _) -> discoverExpression substitution receiver
                    | ProductExpression(target, fields, _) ->
                        discoverExpression substitution target
                        fields |> List.iter (snd >> discoverExpression substitution)
                    | MatchExpression(subject, arms, _) ->
                        discoverExpression substitution subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter (discoverExpression substitution)
                            discoverExpression substitution arm.Value)
                    | CatchExpression(subject, arms, _) ->
                        discoverExpression substitution subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter (discoverExpression substitution)
                            discoverExpression substitution arm.Value)
                    | IsExpression(subject, _, _) -> discoverExpression substitution subject
                    | _ -> ()

                let rec discoverStatement substitution statement =
                    match statement with
                    | BindingStatement(_, _, annotation, value, _) ->
                        annotation
                        |> Option.iter (fun syntax -> resolveType substitution (Some syntax) |> ignore)

                        discoverExpression substitution value
                    | UseStatement(_, value, _) -> discoverExpression substitution value
                    | AssignmentStatement(_, value, _)
                    | ExpressionStatement(value, _)
                    | ReturnStatement(Some value, _) -> discoverExpression substitution value
                    | FieldAssignmentStatement(target, value, _) ->
                        discoverExpression substitution target
                        discoverExpression substitution value
                    | IfStatement(condition, yes, no, _) ->
                        discoverExpression substitution condition
                        yes |> List.iter (discoverStatement substitution)
                        no |> List.iter (discoverStatement substitution)
                    | WhileStatement(condition, body, _) ->
                        discoverExpression substitution condition
                        body |> List.iter (discoverStatement substitution)
                    | ForStatement(_, source, body, _) ->
                        discoverExpression substitution source
                        body |> List.iter (discoverStatement substitution)
                    | LoopStatement(body, _)
                    | DeferStatement(body, _)
                    | BlockStatement(body, _) -> body |> List.iter (discoverStatement substitution)
                    | _ -> ()

                for header in headers do
                    let substitution =
                        header.GenericParameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    header.Syntax.Body |> List.iter (discoverStatement substitution)

                let rec substituteType substitution visiting typeId =
                    match Map.tryFind typeId substitution with
                    | Some replacement -> replacement
                    | None ->
                        let callable =
                            callableTypesByShape.Values
                            |> Seq.tryFind (fun definition -> definition.TypeId = typeId)

                        match callable, applicationsById.TryGetValue typeId with
                        | Some { Kind = CallableType contract }, _ ->
                            requestCallableType
                                { contract with
                                    ParameterTypes =
                                        contract.ParameterTypes |> List.map (substituteType substitution visiting)
                                    ResultType = substituteType substitution visiting contract.ResultType
                                    FailureType =
                                        contract.FailureType |> Option.map (substituteType substitution visiting) }
                        | Some _, _ -> typeId
                        | None, (false, _) ->
                            fixedArrays
                            |> Seq.tryFind (fun array -> array.TypeId = typeId)
                            |> Option.map (fun array ->
                                requestFixedArray
                                    (substituteType substitution (Set.add typeId visiting) array.ElementTypeId)
                                    array.Length)
                            |> Option.defaultValue typeId
                        | None, (true, symbolic) ->
                            let arguments =
                                symbolic.Arguments |> List.map (substituteType substitution visiting)

                            match symbolic.Template with
                            | ParameterTemplate parameter ->
                                match
                                    Map.tryFind parameter.TypeId substitution,
                                    Map.tryFind parameter.TypeId substitution
                                    |> Option.bind (fun typeId ->
                                        match constructorsById.TryGetValue typeId with
                                        | true, constructor -> Some constructor
                                        | _ -> None)
                                with
                                | Some _, Some constructor ->
                                    match Hkt.apply arguments constructor, templateById constructor.TemplateTypeId with
                                    | Ok completed, Some template -> requestApplicationCore template completed
                                    | Error message, _ ->
                                        errors.Add(diagnostic "SEM281" tree (TextRange.create 0 0) message)
                                        symbolic.TypeId
                                    | _, None ->
                                        errors.Add(
                                            diagnostic
                                                "SEM283"
                                                tree
                                                (TextRange.create 0 0)
                                                "constructor template identity cannot be normalized"
                                        )

                                        symbolic.TypeId
                                | Some replacement, None ->
                                    match genericParametersById.TryGetValue replacement with
                                    | true, ({ Kind = ConstructorKind arity } as replacementParameter) when
                                        arity = arguments.Length
                                        ->
                                        requestApplicationCore (ParameterTemplate replacementParameter) arguments
                                    | _ -> symbolic.TypeId
                                | _ -> symbolic.TypeId
                            | _ ->
                                let templateId = applicationTemplateId symbolic.Template
                                let key = templateId, arguments

                                match applicationsByKey.TryGetValue key with
                                | true, application -> application.TypeId
                                | _ when Set.contains templateId visiting ->
                                    errors.Add(
                                        diagnostic
                                            "SEM080"
                                            tree
                                            (match symbolic.Template with
                                             | DeclaredTemplate template -> template.Syntax.Range
                                             | ParameterTemplate _ -> TextRange.create 0 0
                                             | BuiltinTemplate _ -> TextRange.create 0 0)
                                            "generic application has expanding recursive value layout"
                                    )

                                    symbolic.TypeId
                                | _ -> requestApplicationCore symbolic.Template arguments

                let emptySyntax name =
                    { Attributes = []
                      ExportKeyword = None
                      Name = None
                      GenericParameters = []
                      Receiver = None
                      Parameters = []
                      ReturnType = None
                      FailureType = None
                      Execution = None
                      Effects = []
                      Constraints = []
                      DeclarationOnly = true
                      Body = []
                      Range = TextRange.create 0 0 }

                let importedTemplateFunctionIds =
                    importedTemplates |> List.map _.Function.FunctionId |> Set.ofList

                let importedHeaders =
                    importedFunctions
                    |> List.filter (fun imported -> not (importedTemplateFunctionIds.Contains imported.FunctionId))
                    |> List.map (fun (imported: ImportedFunction) ->
                        ({ Syntax =
                            { emptySyntax imported.Name with
                                Attributes =
                                    if imported.UnsafeCallerObligation then
                                        [ { Kind = UnsafeKeyword
                                            Text = "unsafe"
                                            Range = TextRange.create 0 0 } ]
                                    else
                                        []
                                Receiver =
                                    if imported.HasReceiver then
                                        imported.ParameterModes |> List.tryHead
                                    else
                                        None }
                           FunctionId = imported.FunctionId
                           BodyId = imported.BodyId
                           Name = imported.Name
                           Exported = true
                           CExported = false
                           ConcurrencyPrimitive = imported.ConcurrencyPrimitive
                           RuntimeLinkRole = imported.RuntimeLinkRole
                           CompilerPrimitive = None
                           OwnerTypeId = imported.OwnerTypeId
                           ConformanceId = None
                           IsCleanup = imported.IsCleanup
                           HasReceiver = imported.HasReceiver
                           GenericParameters = []
                           GenerativeParameter = None
                           Constraints = []
                           ParameterNames = imported.ParameterNames
                           ParameterRoles = imported.ParameterRoles
                           ParameterModes = imported.ParameterModes
                           ParameterTypes = imported.ParameterTypes
                           ResultType = imported.ResultType
                           FailureType = imported.FailureType
                           Pure = imported.Pure
                           NoAlloc = imported.NoAlloc
                           NonBlocking = imported.NonBlocking
                           NoPanic = not imported.MayPanic
                           NoTrap = not imported.MayTrap
                           ExecutionCeiling =
                             match imported.Execution with
                             | Direct -> Inferred
                             | Selectable -> AdmitsSelectable
                             | Suspending -> RequiresSuspending
                           Relations = imported.Relations
                           AccessSummary = imported.AccessSummary }
                        : FunctionHeader))

                if not rawFfiAuthorized then
                    importedFunctions
                    |> List.filter _.Ffi.IsSome
                    |> List.iter (fun imported ->
                        errors.Add(
                            diagnostic
                                "SEM236"
                                tree
                                (TextRange.create 0 0)
                                $"import of raw FFI function '{imported.Name}' requires authenticated RawFfi authority"
                        ))

                let importedTemplateHeaders =
                    importedTemplates
                    |> List.map (fun template ->
                        let function' = template.Function

                        ({ Syntax =
                            { emptySyntax function'.Name with
                                Receiver =
                                    if function'.HasReceiver then
                                        function'.ParameterModes |> List.tryHead
                                    else
                                        None }
                           FunctionId = function'.FunctionId
                           BodyId = function'.BodyId
                           Name = function'.Name
                           Exported = true
                           CExported = false
                           ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                           RuntimeLinkRole = function'.RuntimeLinkRole
                           CompilerPrimitive = None
                           OwnerTypeId = function'.OwnerTypeId
                           ConformanceId = None
                           IsCleanup = function'.IsCleanup
                           HasReceiver = function'.HasReceiver
                           GenericParameters = template.GenericParameters
                           GenerativeParameter = template.GenerativeParameter
                           Constraints = template.Constraints
                           ParameterNames = function'.ParameterNames
                           ParameterRoles = function'.ParameterRoles
                           ParameterModes = function'.ParameterModes
                           ParameterTypes = function'.ParameterTypes
                           ResultType = function'.ResultType
                           FailureType = function'.FailureType
                           Pure = template.Pure
                           NoAlloc = template.NoAlloc
                           NonBlocking = template.NonBlocking
                           NoPanic = not function'.MayPanic
                           NoTrap = not function'.MayTrap
                           ExecutionCeiling =
                             match function'.Execution with
                             | Direct -> Inferred
                             | Selectable -> AdmitsSelectable
                             | Suspending -> RequiresSuspending
                           Relations = function'.Relations
                           AccessSummary = function'.AccessSummary }
                        : FunctionHeader))

                let headersByFunctionName =
                    let localHeaders =
                        headers |> Seq.filter (fun header -> header.OwnerTypeId.IsNone) |> Seq.toList

                    for imported in
                        (importedHeaders @ importedTemplateHeaders)
                        |> List.filter (fun header -> header.OwnerTypeId.IsNone) do
                        if localHeaders |> List.exists (fun local -> local.Name = imported.Name) then
                            errors.Add(
                                diagnostic
                                    "SEM188"
                                    tree
                                    (TextRange.create 0 0)
                                    $"imported function '{imported.Name}' conflicts with a local declaration"
                            )

                    ((importedHeaders @ importedTemplateHeaders)
                     |> List.filter (fun header -> header.OwnerTypeId.IsNone))
                    @ localHeaders
                    |> List.map (fun header -> header.Name, header)
                    |> Map.ofList

                let conformanceDrafts = ResizeArray<ConformanceDraft>()
                let functionApplications = ResizeArray<FunctionApplicationDraft>()
                let interfaceFunctionApplications = ResizeArray<SemanticFunctionApplication>()

                let functionApplicationsByKey =
                    Dictionary<FunctionId * TypeId list, FunctionHeader>()

                let interfaceFunctionApplicationsByKey =
                    Dictionary<FunctionId * TypeId list, FunctionId>()

                let matchConformancePattern
                    (parameters: SemanticGenericParameter list)
                    (pattern: TypeId)
                    (actual: TypeId)
                    =
                    let parameterIds = parameters |> List.map _.TypeId |> Set.ofList

                    let rec matchType visiting bindings expected found =
                        if parameterIds.Contains expected then
                            match Map.tryFind expected bindings with
                            | Some bound when bound = found -> Some bindings
                            | Some _ -> None
                            | None -> Some(Map.add expected found bindings)
                        elif expected = found then
                            Some bindings
                        elif Set.contains (expected, found) visiting then
                            Some bindings
                        else
                            let visiting = Set.add (expected, found) visiting

                            match
                                constructorsById.TryGetValue expected,
                                constructorsById.TryGetValue found,
                                applicationsById.TryGetValue expected,
                                applicationsById.TryGetValue found
                            with
                            | (true, left), (true, right), _, _ when
                                left.TemplateTypeId = right.TemplateTypeId
                                && left.Arguments.Length = right.Arguments.Length
                                ->
                                List.zip left.Arguments right.Arguments
                                |> List.fold
                                    (fun state (left, right) ->
                                        state
                                        |> Option.bind (fun current ->
                                            match left, right with
                                            | None, None -> Some current
                                            | Some left, Some right -> matchType visiting current left right
                                            | _ -> None))
                                    (Some bindings)
                            | _, _, (true, left), (true, right) when
                                applicationTemplateId left.Template = applicationTemplateId right.Template
                                && left.Arguments.Length = right.Arguments.Length
                                ->
                                List.zip left.Arguments right.Arguments
                                |> List.fold
                                    (fun state (left, right) ->
                                        state |> Option.bind (fun current -> matchType visiting current left right))
                                    (Some bindings)
                            | _ -> None

                    matchType Set.empty Map.empty pattern actual

                let conformanceMatches
                    (target: TypeId)
                    (arguments: TypeId list)
                    (candidateInterfaceId: InterfaceId)
                    (subject: TypeId)
                    (interfaceArguments: TypeId list)
                    (requestedInterfaceId: InterfaceId)
                    (parameters: SemanticGenericParameter list)
                    =
                    if
                        candidateInterfaceId <> requestedInterfaceId
                        || arguments.Length <> interfaceArguments.Length
                    then
                        None
                    else
                        matchConformancePattern parameters target subject
                        |> Option.bind (fun initial ->
                            List.zip arguments interfaceArguments
                            |> List.fold
                                (fun state (expected, found) ->
                                    state
                                    |> Option.bind (fun bindings ->
                                        let parameterIds = parameters |> List.map _.TypeId |> Set.ofList

                                        if parameterIds.Contains expected then
                                            match Map.tryFind expected bindings with
                                            | Some bound when bound = found -> Some bindings
                                            | Some _ -> None
                                            | None -> Some(Map.add expected found bindings)
                                        elif expected = found then
                                            Some bindings
                                        else
                                            None))
                                (Some initial))

                let conformancesOverlap
                    (leftParameters: SemanticGenericParameter list)
                    (leftTarget: TypeId)
                    (leftArguments: TypeId list)
                    (leftInterface: InterfaceId)
                    (rightParameters: SemanticGenericParameter list)
                    (rightTarget: TypeId)
                    (rightArguments: TypeId list)
                    (rightInterface: InterfaceId)
                    =
                    if leftInterface <> rightInterface || leftArguments.Length <> rightArguments.Length then
                        false
                    else
                        let variables =
                            (leftParameters @ rightParameters) |> List.map _.TypeId |> Set.ofList

                        let rec unify visiting bindings left right =
                            let rec resolve seen value =
                                match Map.tryFind value bindings with
                                | Some next when not (Set.contains value seen) -> resolve (Set.add value seen) next
                                | _ -> value

                            let left = resolve Set.empty left
                            let right = resolve Set.empty right

                            if left = right || Set.contains (left, right) visiting then
                                Some bindings
                            elif variables.Contains left then
                                Some(Map.add left right bindings)
                            elif variables.Contains right then
                                Some(Map.add right left bindings)
                            else
                                let visiting = Set.add (left, right) visiting

                                match
                                    constructorsById.TryGetValue left,
                                    constructorsById.TryGetValue right,
                                    applicationsById.TryGetValue left,
                                    applicationsById.TryGetValue right
                                with
                                | (true, left), (true, right), _, _ when
                                    left.TemplateTypeId = right.TemplateTypeId
                                    && left.Arguments.Length = right.Arguments.Length
                                    ->
                                    List.zip left.Arguments right.Arguments
                                    |> List.fold
                                        (fun state (left, right) ->
                                            state
                                            |> Option.bind (fun current ->
                                                match left, right with
                                                | None, None -> Some current
                                                | Some left, Some right -> unify visiting current left right
                                                | _ -> None))
                                        (Some bindings)
                                | _, _, (true, left), (true, right) when
                                    applicationTemplateId left.Template = applicationTemplateId right.Template
                                    && left.Arguments.Length = right.Arguments.Length
                                    ->
                                    List.zip left.Arguments right.Arguments
                                    |> List.fold
                                        (fun state (left, right) ->
                                            state |> Option.bind (fun current -> unify visiting current left right))
                                        (Some bindings)
                                | _ -> None

                        unify Set.empty Map.empty leftTarget rightTarget
                        |> Option.bind (fun initial ->
                            List.zip leftArguments rightArguments
                            |> List.fold
                                (fun state (left, right) ->
                                    state |> Option.bind (fun current -> unify Set.empty current left right))
                                (Some initial))
                        |> Option.isSome

                let rec isAllocatorImplementation visiting typeId =
                    if typeId = builtins.Allocator then
                        true
                    elif Set.contains typeId visiting then
                        false
                    else
                        Map.tryFind typeId definitionsById
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | OpaqueType representation ->
                                isAllocatorImplementation (Set.add typeId visiting) representation
                            | _ -> false)

                let requestFunctionApplication (template: FunctionHeader) arguments =
                    let kindMismatch =
                        List.zip template.GenericParameters arguments
                        |> List.tryFind (fun (parameter, argument) ->
                            let constructorArity =
                                match constructorsById.TryGetValue argument with
                                | true, constructor -> Some constructor.HoleCount
                                | _ -> None

                            not (Hkt.accepts parameter.Kind constructorArity None))

                    let allocatorArgumentsAdmitted =
                        List.zip template.GenericParameters arguments
                        |> List.forall (fun (parameter, argument) ->
                            not (isAllocatorImplementation Set.empty argument)
                            || ((template.Constraints
                                 |> List.exists (fun constraint' ->
                                     constraint'.Subject = parameter.TypeId
                                     && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                     && constraint'.Arguments.IsEmpty))
                                && (List.zip template.ParameterTypes template.ParameterRoles
                                    |> List.exists (fun (typeId, role) ->
                                        typeId = parameter.TypeId && role = StorageDestination))))

                    if kindMismatch.IsSome then
                        let parameter, argument = kindMismatch.Value

                        let actual =
                            match constructorsById.TryGetValue argument with
                            | true, constructor -> $"constructor arity {constructor.HoleCount}"
                            | _ -> "concrete type"

                        Error(
                            diagnostic
                                "SEM282"
                                tree
                                template.Syntax.Range
                                $"generic parameter '{parameter.Name}' expects {parameter.Kind}, found {actual}"
                        )
                    elif
                        (arguments |> List.exists (isAllocatorImplementation Set.empty))
                        && not allocatorArgumentsAdmitted
                    then
                        Error(
                            diagnostic
                                "SEM148"
                                tree
                                template.Syntax.Range
                                "Allocator cannot be used as a generic function argument"
                        )
                    elif
                        arguments
                        |> List.exists (fun typeId ->
                            match applicationsById.TryGetValue typeId with
                            | true, { Template = BuiltinTemplate BuiltinBox } -> true
                            | _ -> false)
                    then
                        Error(
                            diagnostic
                                "SEM150"
                                tree
                                template.Syntax.Range
                                "Box cannot be used as a generic function argument before owner provenance"
                        )
                    else
                        match functionApplicationsByKey.TryGetValue((template.FunctionId, arguments)) with
                        | true, application -> Ok application
                        | _ ->
                            let mutable substitution =
                                List.zip template.GenericParameters arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            let unsatisfied =
                                template.Constraints
                                |> List.tryFind (fun constraint' ->
                                    let subject = substituteType substitution Set.empty constraint'.Subject

                                    let interfaceArguments =
                                        constraint'.Arguments |> List.map (substituteType substitution Set.empty)

                                    not (
                                        (constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                         && isAllocatorImplementation Set.empty subject
                                         && interfaceArguments.IsEmpty)
                                        || (conformanceDrafts
                                            |> Seq.exists (fun conformance ->
                                                conformanceMatches
                                                    conformance.TargetTypeId
                                                    conformance.InterfaceArguments
                                                    conformance.Interface.InterfaceId
                                                    subject
                                                    interfaceArguments
                                                    constraint'.InterfaceId
                                                    conformance.Parameters
                                                |> Option.isSome))
                                        || (importedConformances
                                            |> List.exists (fun conformance ->
                                                conformanceMatches
                                                    conformance.TargetTypeId
                                                    conformance.InterfaceArguments
                                                    conformance.InterfaceId
                                                    subject
                                                    interfaceArguments
                                                    constraint'.InterfaceId
                                                    conformance.Parameters
                                                |> Option.isSome))
                                    ))

                            match unsatisfied with
                            | Some constraint' ->
                                Error(
                                    diagnostic
                                        "SEM095"
                                        tree
                                        template.Syntax.Range
                                        $"type argument does not satisfy interface constraint #{InterfaceId.value constraint'.InterfaceId}"
                                )
                            | None ->
                                let functionId, next = SemanticContext.addFunction currentContext
                                currentContext <- next
                                let bodyId, next = SemanticContext.addBody currentContext
                                currentContext <- next

                                let application =
                                    { template with
                                        FunctionId = functionId
                                        BodyId = bodyId
                                        GenericParameters = []
                                        GenerativeParameter = None
                                        OwnerTypeId =
                                            template.OwnerTypeId |> Option.map (substituteType substitution Set.empty)
                                        ParameterTypes =
                                            template.ParameterTypes |> List.map (substituteType substitution Set.empty)
                                        ResultType = substituteType substitution Set.empty template.ResultType
                                        FailureType =
                                            template.FailureType |> Option.map (substituteType substitution Set.empty) }

                                functionApplications.Add
                                    { FunctionId = functionId
                                      BodyId = bodyId
                                      Template = template
                                      Arguments = arguments
                                      GenerativeDomain =
                                        template.GenerativeParameter
                                        |> Option.bind (fun parameter ->
                                            template.GenericParameters
                                            |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                                            |> Option.map (fun index -> arguments[index]))
                                      LocalIds = [] }

                                functionApplicationsByKey.Add((template.FunctionId, arguments), application)
                                Ok application

                let requestInterfaceFunctionApplication (method': SemanticInterfaceMethod) arguments =
                    let mismatch =
                        List.zip method'.GenericParameters arguments
                        |> List.tryFind (fun (parameter, argument) ->
                            let constructorArity =
                                match constructorsById.TryGetValue argument with
                                | true, constructor -> Some constructor.HoleCount
                                | _ -> None

                            not (Hkt.accepts parameter.Kind constructorArity None))

                    if method'.GenericParameters.Length <> arguments.Length then
                        Error(
                            diagnostic
                                "SEM076"
                                tree
                                (TextRange.create 0 0)
                                $"interface method '{method'.Name}' expects {method'.GenericParameters.Length} generic arguments, found {arguments.Length}"
                        )
                    elif mismatch.IsSome then
                        Error(
                            diagnostic
                                "SEM282"
                                tree
                                (TextRange.create 0 0)
                                $"generic argument kind does not match interface method '{method'.Name}'"
                        )
                    else
                        match interfaceFunctionApplicationsByKey.TryGetValue((method'.FunctionId, arguments)) with
                        | true, functionId -> Ok functionId
                        | _ ->
                            let functionId, next = SemanticContext.addFunction currentContext
                            currentContext <- next
                            let bodyId, next = SemanticContext.addBody currentContext
                            currentContext <- next

                            interfaceFunctionApplications.Add
                                { FunctionId = functionId
                                  BodyId = bodyId
                                  TemplateFunctionId = method'.FunctionId
                                  Arguments = arguments
                                  GenerativeDomain = None
                                  LocalIds = []
                                  Concrete = false }

                            interfaceFunctionApplicationsByKey.Add((method'.FunctionId, arguments), functionId)
                            Ok functionId

                let resolveFunctionExpression substitution expression =
                    match expression with
                    | NameExpression name ->
                        match Map.tryFind name.Text headersByFunctionName with
                        | Some header when header.GenericParameters.IsEmpty -> Ok header
                        | Some _ ->
                            Error(
                                diagnostic
                                    "SEM083"
                                    tree
                                    name.Range
                                    $"generic function '{name.Text}' requires type arguments"
                            )
                        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                    | BracketExpression(NameExpression name, arguments, _) ->
                        match Map.tryFind name.Text headersByFunctionName with
                        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                        | Some header when header.GenericParameters.IsEmpty ->
                            Error(diagnostic "SEM075" tree name.Range $"function '{name.Text}' is not generic")
                        | Some header when header.GenerativeParameter.IsSome ->
                            Error(
                                diagnostic
                                    "SEM309"
                                    tree
                                    name.Range
                                    $"generative function '{name.Text}' cannot be constructed as a function address"
                            )
                        | Some header when header.GenericParameters.Length <> arguments.Length ->
                            Error(
                                diagnostic
                                    "SEM076"
                                    tree
                                    name.Range
                                    $"function '{name.Text}' expects {header.GenericParameters.Length} arguments, found {arguments.Length}"
                            )
                        | Some header ->
                            arguments
                            |> List.map (_.Tokens >> resolveTokens substitution)
                            |> collectResults
                            |> Result.bind (requestFunctionApplication header)
                    | _ ->
                        Error(
                            diagnostic "SEM031" tree (expressionRange expression) "call target must be a function name"
                        )

                let resolvePartialFunctionExpression substitution expression =
                    match expression with
                    | BracketExpression(NameExpression name, arguments, _) ->
                        match Map.tryFind name.Text headersByFunctionName with
                        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                        | Some header when header.GenericParameters.IsEmpty ->
                            Error(diagnostic "SEM075" tree name.Range $"function '{name.Text}' is not generic")
                        | Some header ->
                            let rec bind remaining nextPosition labeled assigned =
                                match remaining with
                                | [] ->
                                    Ok(
                                        header,
                                        [ 0 .. header.GenericParameters.Length - 1 ]
                                        |> List.map (fun index -> Map.tryFind index assigned)
                                    )
                                | item :: rest ->
                                    match item.Tokens with
                                    | label :: colon :: value when
                                        label.Kind = Identifier && colon.Kind = Colon && not value.IsEmpty
                                        ->
                                        match
                                            header.GenericParameters
                                            |> List.tryFindIndex (fun parameter -> parameter.Name = label.Text)
                                        with
                                        | None ->
                                            Error(
                                                diagnostic
                                                    "SEM229"
                                                    tree
                                                    label.Range
                                                    $"unknown generic parameter '{label.Text}' on function '{name.Text}'"
                                            )
                                        | Some index when Map.containsKey index assigned ->
                                            Error(
                                                diagnostic
                                                    "SEM230"
                                                    tree
                                                    label.Range
                                                    $"generic parameter '{label.Text}' is supplied more than once"
                                            )
                                        | Some index ->
                                            resolveTokens substitution value
                                            |> Result.bind (fun argument ->
                                                bind rest nextPosition true (Map.add index argument assigned))
                                    | _ when labeled ->
                                        Error(
                                            diagnostic
                                                "SEM231"
                                                tree
                                                item.Range
                                                "positional generic arguments must precede labeled arguments"
                                        )
                                    | _ when nextPosition >= header.GenericParameters.Length ->
                                        Error(
                                            diagnostic
                                                "SEM076"
                                                tree
                                                item.Range
                                                $"function '{name.Text}' expects {header.GenericParameters.Length} generic arguments"
                                        )
                                    | _ ->
                                        resolveTokens substitution item.Tokens
                                        |> Result.bind (fun argument ->
                                            bind rest (nextPosition + 1) false (Map.add nextPosition argument assigned))

                            bind arguments 0 false Map.empty
                    | _ ->
                        Error(
                            diagnostic "SEM031" tree (expressionRange expression) "call target must be a function name"
                        )

                for syntax in tree.Conformances do
                    if not syntax.Constraints.IsEmpty then
                        errors.Add(
                            diagnostic
                                "SEM113"
                                tree
                                syntax.Range
                                "conformance prerequisites are not admitted by the named-static checkpoint"
                        )

                    let parameters = ResizeArray<SemanticGenericParameter>()
                    let names = HashSet<string>(StringComparer.Ordinal)

                    for parameter in syntax.GenericParameters do
                        match parameter with
                        | ConstParameterSyntax(token, _) ->
                            errors.Add(
                                diagnostic
                                    "SEM081"
                                    tree
                                    token.Range
                                    "const generic parameters require the admitted usize const domain"
                            )
                        | ConstructorParameterSyntax(token, arity) when not (names.Add token.Text) ->
                            errors.Add(
                                diagnostic
                                    "SEM077"
                                    tree
                                    token.Range
                                    $"invalid or duplicate constructor parameter '{token.Text}'"
                            )
                        | ConstructorParameterSyntax(token, arity) ->
                            let typeId, next = SemanticContext.addType currentContext
                            currentContext <- next

                            parameters.Add
                                { TypeId = typeId
                                  Name = token.Text
                                  Kind = ConstructorKind arity }
                        | TypeParameterSyntax token when not (names.Add token.Text) ->
                            errors.Add(
                                diagnostic
                                    "SEM077"
                                    tree
                                    token.Range
                                    $"invalid or duplicate type parameter '{token.Text}'"
                            )
                        | TypeParameterSyntax token ->
                            let typeId, next = SemanticContext.addType currentContext
                            currentContext <- next

                            parameters.Add
                                { TypeId = typeId
                                  Name = token.Text
                                  Kind = ConcreteTypeKind }

                    let parameters = parameters |> Seq.toList

                    parameters
                    |> List.iter (fun parameter -> genericParametersById[parameter.TypeId] <- parameter)

                    let substitution =
                        parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    match
                        resolveType substitution (Some syntax.Target),
                        resolveInterfaceType substitution syntax.Interface
                    with
                    | Error problem, _
                    | _, Error problem -> errors.Add problem
                    | Ok targetTypeId, Ok(interface', interfaceArguments) ->
                        let targetConstructorArity =
                            match constructorsById.TryGetValue targetTypeId with
                            | true, constructor -> Some constructor.HoleCount
                            | _ -> None

                        if not (Hkt.accepts interface'.SelfKind targetConstructorArity None) then
                            errors.Add(
                                diagnostic
                                    "SEM285"
                                    tree
                                    syntax.Target.Range
                                    $"conformance target kind does not match interface '{interface'.Name}'"
                            )

                        let conformanceId, next = SemanticContext.addConformance currentContext
                        currentContext <- next

                        conformanceDrafts.Add
                            { ConformanceId = conformanceId
                              Syntax = syntax
                              TargetTypeId = targetTypeId
                              Interface = interface'
                              InterfaceArguments = interfaceArguments
                              Parameters = parameters }

                        let conformanceSubstitution = Map.add "Self" targetTypeId substitution

                        for methodSyntax in syntax.Methods do
                            let methodParameters = ResizeArray<SemanticGenericParameter>()
                            let methodNames = HashSet<string>(names, StringComparer.Ordinal)

                            for parameter in methodSyntax.GenericParameters do
                                match parameter with
                                | ConstParameterSyntax(token, _) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM081"
                                            tree
                                            token.Range
                                            "const generic parameters require the admitted usize const domain"
                                    )
                                | ConstructorParameterSyntax(token, arity) when not (methodNames.Add token.Text) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM077"
                                            tree
                                            token.Range
                                            $"invalid or duplicate constructor parameter '{token.Text}'"
                                    )
                                | ConstructorParameterSyntax(token, arity) ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next

                                    methodParameters.Add
                                        { TypeId = typeId
                                          Name = token.Text
                                          Kind = ConstructorKind arity }
                                | TypeParameterSyntax token when not (methodNames.Add token.Text) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM077"
                                            tree
                                            token.Range
                                            $"invalid or duplicate type parameter '{token.Text}'"
                                    )
                                | TypeParameterSyntax token ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next

                                    methodParameters.Add
                                        { TypeId = typeId
                                          Name = token.Text
                                          Kind = ConcreteTypeKind }

                            let allParameters = parameters @ (methodParameters |> Seq.toList)

                            allParameters
                            |> List.iter (fun parameter -> genericParametersById[parameter.TypeId] <- parameter)

                            let methodSubstitution =
                                methodParameters
                                |> Seq.fold
                                    (fun state parameter -> Map.add parameter.Name parameter.TypeId state)
                                    conformanceSubstitution

                            let allocate () =
                                let functionId, next = SemanticContext.addFunction currentContext
                                currentContext <- next
                                let bodyId, next = SemanticContext.addBody currentContext
                                currentContext <- next
                                functionId, bodyId

                            match resolveConstraints methodSubstitution methodSyntax.Constraints with
                            | Error problem -> errors.Add problem
                            | Ok constraints ->
                                match
                                    bindHeader
                                        tree
                                        None
                                        (Some targetTypeId)
                                        (Some conformanceId)
                                        allParameters
                                        constraints
                                        (resolveType methodSubstitution)
                                        (resolveType methodSubstitution)
                                        validateBoundaryPath
                                        allocate
                                        methodSyntax
                                with
                                | Error problem -> errors.Add problem
                                | Ok methodHeader ->
                                    headers.Add methodHeader
                                    methodSyntax.Body |> List.iter (discoverStatement methodSubstitution)

                let conformanceParents = Dictionary<ConformanceId, ConformanceId option>()

                let candidates =
                    [ yield!
                          importedConformances
                          |> List.map (fun conformance ->
                              conformance.ConformanceId,
                              conformance.Parameters,
                              conformance.TargetTypeId,
                              conformance.InterfaceArguments,
                              conformance.InterfaceId,
                              true,
                              TextRange.create 0 0)
                      yield!
                          conformanceDrafts
                          |> Seq.map (fun conformance ->
                              conformance.ConformanceId,
                              conformance.Parameters,
                              conformance.TargetTypeId,
                              conformance.InterfaceArguments,
                              conformance.Interface.InterfaceId,
                              false,
                              conformance.Syntax.Range) ]

                let subsumes
                    (_, parameters, target, arguments, interfaceId, _, _)
                    (_, _, childTarget, childArguments, childInterface, _, _)
                    =
                    conformanceMatches target arguments interfaceId childTarget childArguments childInterface parameters
                    |> Option.isSome

                for child in candidates |> List.filter (fun (_, _, _, _, _, imported, _) -> not imported) do
                    let childId, childParameters, childTarget, childArguments, childInterface, _, childRange =
                        child

                    let overlapping =
                        candidates
                        |> List.filter (fun candidate ->
                            let candidateId, parameters, target, arguments, interfaceId, _, _ = candidate

                            candidateId <> childId
                            && conformancesOverlap
                                parameters
                                target
                                arguments
                                interfaceId
                                childParameters
                                childTarget
                                childArguments
                                childInterface)

                    let identical =
                        overlapping
                        |> List.filter (fun candidate -> subsumes candidate child && subsumes child candidate)

                    let ambiguous =
                        overlapping
                        |> List.filter (fun candidate -> not (subsumes candidate child || subsumes child candidate))

                    let parents =
                        Specialization.immediateParents
                            subsumes
                            child
                            (overlapping
                             |> List.filter (fun parent -> subsumes parent child && not (subsumes child parent)))

                    if not identical.IsEmpty then
                        errors.Add(
                            diagnostic
                                "SEM293"
                                tree
                                childRange
                                "specialization must be strictly more specific than its parent"
                        )
                    elif not ambiguous.IsEmpty || parents.Length > 1 then
                        errors.Add(
                            diagnostic "SEM294" tree childRange "specialization has ambiguous overlapping parents"
                        )
                    else
                        match parents with
                        | [ parent ] ->
                            let parentId, _, _, _, _, imported, _ = parent

                            if imported then
                                errors.Add(
                                    diagnostic
                                        "SEM295"
                                        tree
                                        childRange
                                        "only the defining module may publish a child specialization"
                                )

                            conformanceParents[childId] <- Some parentId
                        | [] -> conformanceParents[childId] <- None
                        | _ -> ()

                for substitution, target in pendingFunctionApplications do
                    resolveFunctionExpression substitution target |> ignore

                match Map.tryFind (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Rejected) headersByName with
                | Some rejected when
                    rejected.Parameters.Length = 2
                    && (match templateDefinitions.TryGetValue rejected.TypeId with
                        | true, definition ->
                            definition.Kind = StructType
                            && definition.Fields.Length = 2
                            && definition.Fields[0].Name = "Value"
                            && definition.Fields[1].Name = "Error"
                        | _ -> false)
                    ->
                    applications
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | BuiltinTemplate BuiltinList -> Some application.Arguments.Head
                        | _ -> None)
                    |> Seq.distinct
                    |> Seq.toList
                    |> List.iter (fun payload -> requestApplication rejected [ payload; builtins.AllocError ] |> ignore)
                | _ -> ()

                match
                    Map.tryFind (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Rejected) headersByName,
                    Map.tryFind "CapacityError" knownTypes
                with
                | Some rejected, Some capacityError when
                    rejected.Parameters.Length = 2
                    && (match templateDefinitions.TryGetValue rejected.TypeId with
                        | true, definition ->
                            definition.Kind = StructType
                            && definition.Fields.Length = 2
                            && definition.Fields[0].Name = "Value"
                            && definition.Fields[1].Name = "Error"
                        | _ -> false)
                    ->
                    applications
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | BuiltinTemplate BuiltinSmallList -> Some application.Arguments.Head
                        | _ -> None)
                    |> Seq.distinct
                    |> Seq.toList
                    |> List.iter (fun payload -> requestApplication rejected [ payload; capacityError ] |> ignore)
                | _ -> ()

                applications
                |> Seq.choose (fun application ->
                    match application.Template with
                    | BuiltinTemplate BuiltinSmallList -> Some application.TypeId
                    | _ -> None)
                |> Seq.toList
                |> List.iter (fun smallList ->
                    requestApplicationCore (BuiltinTemplate BuiltinSmallListIterator) [ smallList ]
                    |> ignore)

                applications
                |> Seq.choose (fun application ->
                    match application.Template with
                    | BuiltinTemplate BuiltinShared -> Some application.Arguments.Head
                    | _ -> None)
                |> Seq.toList
                |> List.iter (fun payload -> requestApplicationCore (BuiltinTemplate BuiltinWeak) [ payload ] |> ignore)

                let applicationDefinitions = Dictionary<TypeId, SemanticTypeDefinition>()

                let materializeApplication application =
                    if not (applicationDefinitions.ContainsKey application.TypeId) then
                        match application.Template with
                        | ParameterTemplate _ -> ()
                        | BuiltinTemplate builtin ->
                            let name, kind, moveOnly =
                                match builtin with
                                | BuiltinBox -> "Box", BoxType application.Arguments.Head, true
                                | BuiltinView -> "View", ViewType application.Arguments.Head, false
                                | BuiltinMutView -> "MutView", MutViewType application.Arguments.Head, true
                                | BuiltinSpan -> "Span", SpanType application.Arguments.Head, false
                                | BuiltinMutableSpan -> "MutableSpan", MutableSpanType application.Arguments.Head, true
                                | BuiltinList -> "List", ListType application.Arguments.Head, true
                                | BuiltinOwnedArray -> "OwnedArray", OwnedArrayType application.Arguments.Head, true
                                | BuiltinShared -> "Shared", SharedType application.Arguments.Head, true
                                | BuiltinWeak -> "Weak", WeakType application.Arguments.Head, true
                                | BuiltinAtomic -> "Atomic", AtomicType application.Arguments.Head, true
                                | BuiltinPtr -> "Ptr", RawPointerType(ReadPointer, application.Arguments.Head), false
                                | BuiltinMutPtr ->
                                    "MutPtr", RawPointerType(MutablePointer, application.Arguments.Head), false
                                | BuiltinNullablePtr ->
                                    "NullablePtr",
                                    RawPointerType(NullableReadPointer, application.Arguments.Head),
                                    false
                                | BuiltinNullableMutPtr ->
                                    "NullableMutPtr",
                                    RawPointerType(NullableMutablePointer, application.Arguments.Head),
                                    false
                                | BuiltinOut -> "Out", RawPointerType(OutValue, application.Arguments.Head), true
                                | BuiltinOutPtr ->
                                    "OutPtr", RawPointerType(OutPointer, application.Arguments.Head), true
                                | BuiltinUninit ->
                                    "Uninit", RawPointerType(Uninitialized, application.Arguments.Head), true
                                | BuiltinSmallListIterator ->
                                    "<SmallList.IntoIter>", OpaqueType application.Arguments.Head, true
                                | BuiltinSmallList ->
                                    let storage =
                                        fixedArrays |> Seq.find (fun array -> array.TypeId = application.Arguments[1])

                                    "SmallList",
                                    SmallListType(application.Arguments[0], storage.TypeId, storage.Length),
                                    true

                            applicationDefinitions.Add(
                                application.TypeId,
                                { TypeId = application.TypeId
                                  Name = name
                                  Exported = true
                                  Kind = kind
                                  Representation = None
                                  MoveOnlyRoot = moveOnly
                                  MustDropRoot = Ownership.isClaim kind
                                  NoSendRoot = false
                                  NoSuspendRoot = false
                                  Fields = []
                                  Cases = []
                                  Origin = TextRange.create 0 0 }
                            )
                        | DeclaredTemplate applicationTemplate ->
                            let template = templateDefinitions[applicationTemplate.TypeId]

                            let substitution =
                                List.zip applicationTemplate.Parameters application.Arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            let fieldMappings = ResizeArray<FieldId * FieldId>()
                            let caseMappings = ResizeArray<CaseId * CaseId>()
                            let importedFields = application.FieldIds |> Map.ofList
                            let importedCases = application.CaseIds |> Map.ofList

                            let cloneField field =
                                let fieldId =
                                    match Map.tryFind field.FieldId importedFields with
                                    | Some fieldId -> fieldId
                                    | None ->
                                        let fieldId, next = SemanticContext.addField currentContext
                                        currentContext <- next
                                        fieldId

                                fieldMappings.Add(field.FieldId, fieldId)

                                { field with
                                    FieldId = fieldId
                                    Type =
                                        substituteType
                                            substitution
                                            (Set.singleton applicationTemplate.TypeId)
                                            field.Type }

                            let fields = template.Fields |> List.map cloneField

                            let cases =
                                template.Cases
                                |> List.map (fun case ->
                                    let caseId =
                                        match Map.tryFind case.CaseId importedCases with
                                        | Some caseId -> caseId
                                        | None ->
                                            let caseId, next = SemanticContext.addCase currentContext
                                            currentContext <- next
                                            caseId

                                    caseMappings.Add(case.CaseId, caseId)

                                    { case with
                                        CaseId = caseId
                                        Fields = case.Fields |> List.map cloneField })

                            application.FieldIds <- fieldMappings |> Seq.toList
                            application.CaseIds <- caseMappings |> Seq.toList

                            applicationDefinitions.Add(
                                application.TypeId,
                                { template with
                                    TypeId = application.TypeId
                                    Kind =
                                        match template.Kind with
                                        | OpaqueType representation ->
                                            OpaqueType(
                                                substituteType
                                                    substitution
                                                    (Set.singleton applicationTemplate.TypeId)
                                                    representation
                                            )
                                        | kind -> kind
                                    Fields = fields
                                    Cases = cases }
                            )

                let mutable applicationIndex = 0

                while applicationIndex < applications.Count do
                    materializeApplication applications[applicationIndex]
                    applicationIndex <- applicationIndex + 1

                let applicationShapeDefinitions =
                    Seq.concat
                        [ ordinaryTypes :> seq<_>
                          templateDefinitions.Values
                          applicationDefinitions.Values ]
                    |> Seq.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofSeq

                let rec moveOnly visiting typeId =
                    if Set.contains typeId visiting then
                        false
                    else
                        match Map.tryFind typeId applicationShapeDefinitions with
                        | None -> false
                        | Some definition ->
                            definition.MoveOnlyRoot
                            || (match definition.Kind with
                                | BoxType _
                                | MutViewType _
                                | MutableSpanType _
                                | ListType _
                                | OwnedArrayType _ -> true
                                | SmallListType(payload, _, _) -> moveOnly (Set.add typeId visiting) payload
                                | _ ->
                                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                    |> List.exists (fun field -> moveOnly (Set.add typeId visiting) field.Type))

                let rec mustDrop visiting typeId =
                    if Set.contains typeId visiting then
                        false
                    else
                        match Map.tryFind typeId applicationShapeDefinitions with
                        | None -> false
                        | Some definition ->
                            definition.MustDropRoot
                            || (match definition.Kind with
                                | ListType payload
                                | OwnedArrayType payload
                                | SmallListType(payload, _, _) -> mustDrop (Set.add typeId visiting) payload
                                | OpaqueType representation -> mustDrop (Set.add typeId visiting) representation
                                | _ ->
                                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                    |> List.exists (fun field -> mustDrop (Set.add typeId visiting) field.Type))

                let rec noSuspend visiting typeId =
                    if Set.contains typeId visiting then
                        false
                    else
                        match Map.tryFind typeId applicationShapeDefinitions with
                        | None -> false
                        | Some definition ->
                            definition.NoSuspendRoot
                            || (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                |> List.exists (fun field -> noSuspend (Set.add typeId visiting) field.Type))

                let rec noSend visiting typeId =
                    if Set.contains typeId visiting then
                        false
                    else
                        match Map.tryFind typeId applicationShapeDefinitions with
                        | None -> false
                        | Some definition ->
                            definition.NoSendRoot
                            || (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                |> List.exists (fun field -> noSend (Set.add typeId visiting) field.Type))

                applicationDefinitions.Values
                |> Seq.toList
                |> List.iter (fun definition ->
                    let moveOnlyRoot = definition.MoveOnlyRoot || moveOnly Set.empty definition.TypeId

                    let mustDropRoot = definition.MustDropRoot || mustDrop Set.empty definition.TypeId

                    let noSuspendRoot =
                        definition.NoSuspendRoot || noSuspend Set.empty definition.TypeId

                    let noSendRoot = definition.NoSendRoot || noSend Set.empty definition.TypeId

                    if
                        moveOnlyRoot <> definition.MoveOnlyRoot
                        || mustDropRoot <> definition.MustDropRoot
                        || noSendRoot <> definition.NoSendRoot
                        || noSuspendRoot <> definition.NoSuspendRoot
                    then
                        applicationDefinitions[definition.TypeId] <-
                            { definition with
                                MoveOnlyRoot = moveOnlyRoot
                                MustDropRoot = mustDropRoot
                                NoSendRoot = noSendRoot
                                NoSuspendRoot = noSuspendRoot })

                let erasedDefinitions =
                    erasedDrafts.Values
                    |> Seq.map (fun draft ->
                        { TypeId = draft.TypeId
                          Name = $"<erased:{draft.Interface.Name}>"
                          Exported = false
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Kind = ErasedInterfaceType draft.Interface.InterfaceId
                          Fields = []
                          Cases = []
                          Origin = draft.Interface.Origin })
                    |> Seq.toList

                let definitionsById =
                    Seq.concat
                        [ ordinaryTypes :> seq<_>
                          erasedDefinitions
                          templateDefinitions.Values
                          applicationDefinitions.Values ]
                    |> Seq.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofSeq

                let tryGenerativeDefinition typeId =
                    Map.tryFind typeId definitionsById
                    |> Option.orElseWith (fun () ->
                        callableTypes |> Seq.tryFind (fun definition -> definition.TypeId = typeId))

                let rec containsSemanticType needle visiting typeId =
                    if typeId = needle then
                        true
                    elif Set.contains typeId visiting then
                        false
                    else
                        let visiting = Set.add typeId visiting

                        let applicationContains =
                            match applicationsById.TryGetValue typeId with
                            | true, application ->
                                application.Arguments |> List.exists (containsSemanticType needle visiting)
                            | _ -> false

                        let fixedArrayContains =
                            fixedArrays
                            |> Seq.tryFind (fun array -> array.TypeId = typeId)
                            |> Option.exists (fun array -> containsSemanticType needle visiting array.ElementTypeId)

                        applicationContains
                        || fixedArrayContains
                        || (tryGenerativeDefinition typeId
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | CallableType contract ->
                                    [ yield! contract.ParameterTypes
                                      yield contract.ResultType
                                      yield! contract.FailureType |> Option.toList ]
                                    |> List.exists (containsSemanticType needle visiting)
                                | OpaqueType payload
                                | BoxType payload
                                | ViewType payload
                                | MutViewType payload
                                | SpanType payload
                                | MutableSpanType payload
                                | ListType payload
                                | OwnedArrayType payload
                                | SharedType payload
                                | WeakType payload
                                | AtomicType payload
                                | RawPointerType(_, payload) -> containsSemanticType needle visiting payload
                                | SmallListType(payload, storage, _) ->
                                    containsSemanticType needle visiting payload
                                    || containsSemanticType needle visiting storage
                                | CFunctionPointerType(_, parameters, result) ->
                                    containsSemanticType needle visiting result
                                    || (parameters |> List.exists (containsSemanticType needle visiting))
                                | _ ->
                                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                    |> List.exists (fun field -> containsSemanticType needle visiting field.Type)))

                let validGenerativeShape (header: FunctionHeader) marker =
                    let escapingCallableContainsMarker =
                        [ yield! definitionsById |> Map.values |> Seq.toList
                          yield! callableTypes |> Seq.toList ]
                        |> List.distinctBy _.TypeId
                        |> List.exists (fun definition ->
                            match definition.Kind with
                            | CallableType contract when contract.Escaping ->
                                containsSemanticType marker Set.empty definition.TypeId
                            | CFunctionPointerType _ -> containsSemanticType marker Set.empty definition.TypeId
                            | _ -> false)

                    let carriers =
                        List.zip3 header.ParameterRoles header.ParameterModes header.ParameterTypes
                        |> List.filter (fun (_, _, typeId) -> containsSemanticType marker Set.empty typeId)

                    let validCarrier (role, mode, typeId) =
                        match tryGenerativeDefinition typeId with
                        | Some { Kind = CallableType contract } ->
                            role = Ordinary
                            && mode = Take
                            && contract.Scoped
                            && not contract.Escaping
                            && contract.Invocation = Take
                            && (contract.ParameterTypes |> List.exists (containsSemanticType marker Set.empty))
                            && not (containsSemanticType marker Set.empty contract.ResultType)
                            && (contract.FailureType
                                |> Option.forall (containsSemanticType marker Set.empty >> not))
                        | _ -> false

                    carriers.Length = 1
                    && (carriers |> List.forall validCarrier)
                    && not escapingCallableContainsMarker
                    && (header.OwnerTypeId
                        |> Option.forall (containsSemanticType marker Set.empty >> not))
                    && not (containsSemanticType marker Set.empty header.ResultType)
                    && (header.FailureType
                        |> Option.forall (containsSemanticType marker Set.empty >> not))
                    && (header.Constraints
                        |> List.forall (fun constraint' ->
                            not (containsSemanticType marker Set.empty constraint'.Subject)
                            && (constraint'.Arguments
                                |> List.forall (containsSemanticType marker Set.empty >> not))))

                let storedFields (definition: SemanticTypeDefinition) =
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)

                let rec isMustDrop visiting typeId =
                    if Set.contains typeId visiting then
                        false
                    else
                        match Map.tryFind typeId definitionsById with
                        | None -> false
                        | Some definition ->
                            definition.MustDropRoot
                            || (match definition.Kind with
                                | ListType payload
                                | OwnedArrayType payload
                                | SmallListType(payload, _, _) -> isMustDrop (Set.add typeId visiting) payload
                                | OpaqueType representation -> isMustDrop (Set.add typeId visiting) representation
                                | _ -> false)
                            || (storedFields definition
                                |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

                let rec isDispositionCopy visiting typeId =
                    if
                        typeId = builtins.I32
                        || typeId = builtins.I64
                        || typeId = builtins.U8
                        || typeId = builtins.U16
                        || typeId = builtins.U32
                        || typeId = builtins.USize
                        || typeId = builtins.Bool
                        || typeId = builtins.Unit
                        || typeId = builtins.AllocError
                        || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                    then
                        true
                    elif Set.contains typeId visiting then
                        true
                    else
                        match Map.tryFind typeId definitionsById with
                        | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                        | Some { Kind = BoxType _ }
                        | Some { Kind = ListType _ } -> false
                        | Some definition ->
                            storedFields definition
                            |> List.forall (fun field -> isDispositionCopy (Set.add typeId visiting) field.Type)
                        | None -> false

                let collectionCleanupHeaders = ResizeArray<FunctionHeader>()
                let collectionCleanupFunctions = ResizeArray<BoundFunction>()

                for definition in applicationDefinitions.Values do
                    let payload, operation, cleanupName, required =
                        match definition.Kind with
                        | ListType payload
                        | OwnedArrayType payload ->
                            Some payload,
                            BoundListDischargeRemaining,
                            "DischargeRemaining",
                            isMustDrop Set.empty payload
                        | SmallListType(payload, _, _) ->
                            Some payload,
                            BoundSmallListDischargeRemaining,
                            "DischargeRemaining",
                            isMustDrop Set.empty payload
                        | SharedType payload -> Some payload, BoundSharedRelease, "Release", true
                        | WeakType payload -> Some payload, BoundWeakRelease, "Release", true
                        | OpaqueType representation when definition.Name = "<SmallList.IntoIter>" ->
                            match applicationDefinitions.TryGetValue representation with
                            | true, { Kind = SmallListType(payload, _, _) } ->
                                Some payload,
                                BoundSmallListDischargeRemaining,
                                "DischargeRemaining",
                                isMustDrop Set.empty payload
                            | _ -> None, BoundSmallListDischargeRemaining, "DischargeRemaining", false
                        | _ -> None, BoundSmallListDischargeRemaining, "DischargeRemaining", false

                    match payload with
                    | Some _ when required ->
                        let functionId, next = SemanticContext.addFunction currentContext
                        currentContext <- next
                        let bodyId, next = SemanticContext.addBody currentContext
                        currentContext <- next
                        let ownerLocal, next = SemanticContext.addLocal currentContext
                        currentContext <- next
                        let returnLocal, next = SemanticContext.addLocal currentContext
                        currentContext <- next
                        let range = definition.Origin

                        let cleanupToken =
                            { Kind = Identifier
                              Text = cleanupName
                              Range = range }

                        let syntax =
                            { emptySyntax cleanupName with
                                Attributes =
                                    if required then
                                        [ { Kind = Identifier
                                            Text = "cleanup"
                                            Range = range } ]
                                    else
                                        []
                                Name = Some cleanupToken
                                Receiver = Some Take
                                DeclarationOnly = false
                                Range = range }

                        let parameter =
                            { LocalId = ownerLocal
                              Name = "self"
                              Role = Ordinary
                              Mode = Take
                              Type = definition.TypeId
                              Origin = range }

                        let header =
                            { Syntax = syntax
                              FunctionId = functionId
                              BodyId = bodyId
                              Name = cleanupName
                              Exported = true
                              CExported = false
                              ConcurrencyPrimitive = None
                              RuntimeLinkRole = None
                              CompilerPrimitive = None
                              OwnerTypeId = Some definition.TypeId
                              ConformanceId = None
                              IsCleanup = required
                              HasReceiver = true
                              GenericParameters = []
                              GenerativeParameter = None
                              Constraints = []
                              ParameterNames = [ "self" ]
                              ParameterRoles = [ Ordinary ]
                              ParameterModes = [ Take ]
                              ParameterTypes = [ definition.TypeId ]
                              ResultType = builtins.Unit
                              FailureType = None
                              Pure = false
                              NoAlloc = true
                              NonBlocking = false
                              NoPanic = true
                              NoTrap = true
                              ExecutionCeiling = Inferred
                              Relations = RelationDescriptor.independent
                              AccessSummary = AccessSummary.independent }

                        let owner =
                            { Kind = BoundLocal ownerLocal
                              Type = definition.TypeId
                              Origin = range }

                        let discharge =
                            { Kind =
                                BoundUnary(
                                    operation,
                                    if required then
                                        { Kind = BoundTransfer(true, None, owner)
                                          Type = definition.TypeId
                                          Origin = range }
                                    else
                                        owner
                                )
                              Type = builtins.Unit
                              Origin = range }

                        collectionCleanupHeaders.Add header

                        collectionCleanupFunctions.Add
                            { FunctionId = functionId
                              BodyId = bodyId
                              Name = cleanupName
                              Exported = true
                              CExported = false
                              UnsafeCallerObligation = false
                              ConcurrencyPrimitive = None
                              RuntimeLinkRole = None
                              CompilerPrimitive = None
                              OwnerTypeId = Some definition.TypeId
                              ConformanceId = None
                              IsCleanup = required
                              HasReceiver = true
                              Pure = false
                              NoAlloc = true
                              NonBlocking = false
                              ActualExecution = Direct
                              PublishedExecution = Direct
                              Relations = RelationDescriptor.independent
                              AccessSummary = AccessSummary.independent
                              Parameters = [ parameter ]
                              TakeFailureDispositions = []
                              ResultType = builtins.Unit
                              FailureType = None
                              Body =
                                { ResultType = builtins.Unit
                                  FailureType = None
                                  Parameters = [ parameter ]
                                  Statements =
                                    [ BoundExpressionStatement(discharge, range)
                                      BoundReturn(
                                          returnLocal,
                                          { Kind = BoundUnitConstant
                                            Type = builtins.Unit
                                            Origin = range },
                                          range
                                      ) ] }
                              Origin = range }
                    | _ -> ()

                let validateAttributes (allowed: Set<string>) (_range: TextRange) (attributes: Token list) =
                    attributes
                    |> List.groupBy (fun attribute ->
                        let opening = attribute.Text.IndexOf('(')

                        if opening < 0 then
                            attribute.Text
                        else
                            attribute.Text.Substring(0, opening))
                    |> List.iter (fun (name, values) ->
                        if not (Set.contains name allowed) then
                            errors.Add(diagnostic "SEM156" tree values.Head.Range $"unsupported attribute '@{name}'")
                        elif values.Length > 1 then
                            errors.Add(diagnostic "SEM157" tree values[1].Range $"duplicate attribute '@{name}'"))

                for header in typeHeaders do
                    validateAttributes
                        (Set.ofList [ "must_drop"; "move_only"; "no_send"; "no_suspend"; "repr"; "unsafe" ])
                        header.Syntax.Range
                        header.Syntax.Attributes

                    if header.Syntax.Kind = ViewStructDeclaration && isMustDrop Set.empty header.TypeId then
                        errors.Add(
                            diagnostic "SEM158" tree header.Syntax.Range "view types cannot carry MustDrop ownership"
                        )

                for header in headers do
                    validateAttributes
                        (Set.ofList
                            [ "cleanup"
                              "extern"
                              "trusted"
                              "unsafe"
                              "callconv"
                              "extern_name"
                              "export"
                              "generative" ])
                        header.Syntax.Range
                        header.Syntax.Attributes

                    let generativeAttributes =
                        header.Syntax.Attributes
                        |> List.filter (fun attribute ->
                            attribute.Text = "generative"
                            || attribute.Text.StartsWith("generative(", StringComparison.Ordinal))

                    match generativeAttributes, header.GenerativeParameter with
                    | [], None -> ()
                    | [ _ ], Some parameter ->
                        match
                            header.GenericParameters
                            |> List.tryFind (fun candidate -> candidate.TypeId = parameter)
                        with
                        | Some { Kind = ConcreteTypeKind } ->
                            if header.ConcurrencyPrimitive <> Some RuntimeHostRun then
                                errors.Add(
                                    diagnostic
                                        "SEM309"
                                        tree
                                        header.Syntax.Range
                                        "@generative is reserved for an authenticated generative primitive"
                                )
                            elif not (validGenerativeShape header parameter) then
                                errors.Add(
                                    diagnostic
                                        "SEM309"
                                        tree
                                        header.Syntax.Range
                                        "@generative requires one nonescaping one-shot callback carrier and forbids domain escape"
                                )
                        | _ ->
                            errors.Add(
                                diagnostic
                                    "SEM309"
                                    tree
                                    header.Syntax.Range
                                    "@generative requires one concrete generic type parameter"
                            )
                    | _ ->
                        errors.Add(
                            diagnostic
                                "SEM309"
                                tree
                                header.Syntax.Range
                                "@generative requires one named generic type parameter"
                        )

                    if
                        not header.Syntax.DeclarationOnly
                        && header.Syntax.Execution = Some SuspendingExecutionSyntax
                    then
                        errors.Add(
                            diagnostic
                                "SEM308"
                                tree
                                header.Syntax.Range
                                "body-bearing functions infer exact suspending execution; remove 'suspends always'"
                        )

                    let trustedAttribute =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute ->
                            attribute.Text = "trusted"
                            || attribute.Text.StartsWith("trusted(", StringComparison.Ordinal))

                    if trustedAttribute then
                        let common bodyRequired =
                            header.ConformanceId.IsNone
                            && header.Syntax.DeclarationOnly <> bodyRequired
                            && not header.CExported

                        let concurrencyShape primitive =
                            header.CompilerPrimitive.IsNone
                            && (match primitive with
                                | RuntimeHostRun ->
                                    common true
                                    && header.OwnerTypeId.IsSome
                                    && not header.HasReceiver
                                    && not header.IsCleanup
                                    && header.GenerativeParameter.IsSome
                                | RuntimeScopeSpawn ->
                                    common true
                                    && header.OwnerTypeId.IsSome
                                    && header.HasReceiver
                                    && not header.IsCleanup
                                    && List.tryHead header.ParameterModes = Some Change
                                | MutexAcquire
                                | MutexScopedAcquire
                                | RwLockReadAcquire
                                | RwLockWriteAcquire
                                | RwLockScopedReadAcquire
                                | RwLockScopedWriteAcquire ->
                                    common true
                                    && header.OwnerTypeId.IsSome
                                    && header.HasReceiver
                                    && not header.IsCleanup
                                    && List.tryHead header.ParameterModes = Some Change
                                | LockGuardRelease ->
                                    common true
                                    && header.OwnerTypeId.IsSome
                                    && header.HasReceiver
                                    && header.IsCleanup
                                    && header.ParameterModes = [ Take ]
                                | NativeThreadJoin ->
                                    common false
                                    && header.OwnerTypeId.IsSome
                                    && header.HasReceiver
                                    && header.ParameterModes = [ Take ]
                                    && (if header.IsCleanup then
                                            header.ResultType = builtins.Unit && header.FailureType.IsNone
                                        else
                                            true)
                                | NativeThreadSpawn
                                | NativeThreadScope ->
                                    common false
                                    && header.OwnerTypeId.IsSome
                                    && not header.HasReceiver
                                    && not header.IsCleanup
                                | NativeThreadScopeSpawn ->
                                    common false
                                    && header.OwnerTypeId.IsSome
                                    && header.HasReceiver
                                    && not header.IsCleanup
                                    && List.tryHead header.ParameterModes = Some Change)

                        let runtimeLinkShape role =
                            header.CompilerPrimitive.IsNone
                            && header.ConcurrencyPrimitive.IsNone
                            && common true
                            && header.OwnerTypeId.IsNone
                            && not header.HasReceiver
                            && not header.IsCleanup
                            && header.GenericParameters.IsEmpty
                            && header.FailureType.IsNone
                            && (match role with
                                | NativeThreadStartSupport ->
                                    header.ParameterRoles = [ Ordinary; Ordinary ]
                                    && header.ParameterModes = [ Look; Look ]
                                | NativeThreadJoinSupport ->
                                    header.ParameterRoles = [ Ordinary ]
                                    && header.ParameterModes = [ Take ]
                                    && header.ResultType = builtins.Bool)

                        let trustedContract =
                            match header.CompilerPrimitive, header.ConcurrencyPrimitive, header.RuntimeLinkRole with
                            | Some SuspendExecution, None, None when
                                common true
                                && header.OwnerTypeId.IsNone
                                && header.GenericParameters.IsEmpty
                                && header.Syntax.Execution.IsNone
                                ->
                                Some "authenticated compiler suspension primitive"
                            | None, Some primitive, None when concurrencyShape primitive ->
                                Some "authenticated concurrency primitive"
                            | None, None, Some role when runtimeLinkShape role -> Some "authenticated runtime link role"
                            | _ -> None

                        match trustedContract with
                        | None ->
                            errors.Add(
                                diagnostic
                                    "SEM306"
                                    tree
                                    header.Syntax.Range
                                    "trusted declaration requires exact resolved-graph authority and primitive shape"
                            )
                        | Some reason ->
                            let declaration =
                                match header.OwnerTypeId with
                                | Some owner ->
                                    typeHeaders
                                    |> Seq.tryFind (fun type' ->
                                        type'.TypeId = owner
                                        || (match applicationsById.TryGetValue owner with
                                            | true, { Template = DeclaredTemplate application } ->
                                                application.TypeId = type'.TypeId
                                            | _ -> false))
                                    |> Option.map (fun owner ->
                                        Ffi.trustedMemberKey rawFfiPackage moduleName owner.Name header.Name)
                                    |> Option.defaultValue ""
                                | None -> Ffi.trustedFunctionKey rawFfiPackage moduleName header.Name

                            unsafeOperations.Add
                                { Category = TrustedIntrinsic
                                  Reason = reason
                                  EnclosingDeclaration = header.Name
                                  Authority =
                                    trustedAuthority |> Option.bind (Ffi.trustedEvidence rawFfiPackage declaration)
                                  Origin = header.Syntax.Range }

                let cleanupGroups =
                    headers |> Seq.filter _.IsCleanup |> Seq.groupBy _.OwnerTypeId |> Seq.toList

                let validCleanupContract (cleanup: FunctionHeader) =
                    cleanup.ConformanceId.IsNone
                    && cleanup.Syntax.GenericParameters.IsEmpty
                    && cleanup.Syntax.Receiver = Some Take
                    && cleanup.Syntax.Parameters.IsEmpty
                    && cleanup.ResultType = builtins.Unit
                    && cleanup.FailureType.IsNone
                    && (not cleanup.Syntax.DeclarationOnly
                        || cleanup.ConcurrencyPrimitive = Some NativeThreadJoin)

                for owner, values in cleanupGroups do
                    let values = values |> Seq.toList

                    if values.Length > 1 then
                        errors.Add(
                            diagnostic "SEM160" tree values[1].Syntax.Range "type has more than one @cleanup method"
                        )

                    for cleanup in values do
                        match owner with
                        | None ->
                            errors.Add(
                                diagnostic "SEM161" tree cleanup.Syntax.Range "@cleanup requires an inherent method"
                            )
                        | Some owner when not (isMustDrop Set.empty owner) ->
                            errors.Add(diagnostic "SEM162" tree cleanup.Syntax.Range "@cleanup owner must be MustDrop")
                        | _ -> ()

                        if not (validCleanupContract cleanup) then
                            errors.Add(
                                diagnostic
                                    "SEM163"
                                    tree
                                    cleanup.Syntax.Range
                                    "@cleanup requires one inherent 'take self' receiver, Unit result, and no failure"
                            )

                let declaredCleanupByType =
                    cleanupGroups
                    |> List.choose (fun (owner, values) ->
                        match owner, values |> Seq.toList with
                        | Some owner, [ cleanup ] when validCleanupContract cleanup -> Some(owner, cleanup)
                        | _ -> None)
                    |> Map.ofList

                let declaredCleanupByTemplate =
                    declaredCleanupByType
                    |> Map.toSeq
                    |> Seq.choose (fun (owner, cleanup) ->
                        match applicationsById.TryGetValue owner with
                        | true, { Template = DeclaredTemplate template } -> Some(template.TypeId, cleanup)
                        | _ -> None)
                    |> Map.ofSeq

                let cleanupByType =
                    applications
                    |> Seq.choose (fun application ->
                        if declaredCleanupByType.ContainsKey application.TypeId then
                            None
                        else
                            match application.Template with
                            | BuiltinTemplate _ -> None
                            | ParameterTemplate _ -> None
                            | DeclaredTemplate template ->
                                match Map.tryFind template.TypeId declaredCleanupByTemplate with
                                | None -> None
                                | Some cleanup ->
                                    match requestFunctionApplication cleanup application.Arguments with
                                    | Ok target -> Some(application.TypeId, target)
                                    | Error problem ->
                                        errors.Add problem
                                        None)
                    |> Map.ofSeq
                    |> Map.fold (fun state typeId cleanup -> Map.add typeId cleanup state) declaredCleanupByType

                let importedCleanupGroups =
                    (importedHeaders @ importedTemplateHeaders)
                    |> List.filter _.IsCleanup
                    |> List.groupBy _.OwnerTypeId

                for owner, values in importedCleanupGroups do
                    if owner.IsNone || values.Length <> 1 then
                        errors.Add(
                            diagnostic
                                "SEM160"
                                tree
                                (TextRange.create 0 0)
                                "imported type has an invalid or duplicate @cleanup method"
                        )

                let cleanupByType =
                    importedCleanupGroups
                    |> List.choose (function
                        | Some owner, [ cleanup ] -> Some(owner, cleanup)
                        | _ -> None)
                    |> List.fold (fun state (owner, cleanup) -> Map.add owner cleanup state) cleanupByType

                let importedCleanupByTemplate =
                    importedCleanupGroups
                    |> List.choose (function
                        | Some owner, [ cleanup ] ->
                            match applicationsById.TryGetValue owner with
                            | true, { Template = DeclaredTemplate template } -> Some(template.TypeId, cleanup)
                            | _ -> Some(owner, cleanup)
                        | _ -> None)
                    |> Map.ofList

                let cleanupByType =
                    applications
                    |> Seq.toList
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | DeclaredTemplate template ->
                            Map.tryFind template.TypeId importedCleanupByTemplate
                            |> Option.bind (fun cleanup ->
                                match requestFunctionApplication cleanup application.Arguments with
                                | Ok target -> Some(application.TypeId, target)
                                | Error problem ->
                                    errors.Add problem
                                    None)
                        | _ -> None)
                    |> Seq.fold (fun state (owner, cleanup) -> Map.add owner cleanup state) cleanupByType

                let cleanupByType =
                    collectionCleanupHeaders
                    |> Seq.fold (fun state cleanup -> Map.add cleanup.OwnerTypeId.Value cleanup state) cleanupByType

                let resolveTypeExpression substitution expression =
                    match expression with
                    | NameExpression name -> resolveName substitution name []
                    | BracketExpression(NameExpression name, arguments, _) ->
                        resolveName substitution name (arguments |> List.map _.Tokens)
                    | _ ->
                        Error(
                            diagnostic
                                "SEM079"
                                tree
                                (expressionRange expression)
                                "bracket suffix is neither a generic application nor an index"
                        )

                let duplicates =
                    headers
                    |> Seq.groupBy (fun header -> header.OwnerTypeId, header.ConformanceId, header.Name)
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for (_, _, name), values in duplicates do
                    errors.Add(
                        diagnostic
                            "SEM003"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate function '{name}'"
                    )

                let rec hasValueCycle visiting typeId =
                    if Set.contains typeId visiting then
                        true
                    else
                        match Map.tryFind typeId definitionsById with
                        | None -> false
                        | Some definition ->
                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

                let isBoxType typeId =
                    Map.tryFind typeId definitionsById
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | BoxType _
                        | ListType _ -> true
                        | _ -> false)

                for definition in Seq.append ordinaryTypes applicationDefinitions.Values do
                    let storedFields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                    let isOpaqueAllocatorImplementation =
                        match definition.Kind with
                        | OpaqueType representation -> representation = builtins.Allocator
                        | _ -> false

                    if
                        not isOpaqueAllocatorImplementation
                        && (storedFields |> List.exists (fun field -> field.Type = builtins.Allocator))
                    then
                        errors.Add(
                            diagnostic "SEM148" tree definition.Origin "Allocator cannot be stored in a user type"
                        )

                    if
                        storedFields
                        |> List.exists (fun field ->
                            match applicationsById.TryGetValue field.Type with
                            | true, { Template = BuiltinTemplate BuiltinBox } -> true
                            | _ -> false)
                    then
                        errors.Add(
                            diagnostic
                                "SEM150"
                                tree
                                definition.Origin
                                "Box storage in user-defined values is not admitted before payload discharge"
                        )

                    if hasValueCycle Set.empty definition.TypeId then
                        errors.Add(
                            diagnostic
                                "SEM044"
                                tree
                                definition.Origin
                                $"type '{definition.Name}' has recursive value layout"
                        )

                for header in headers do
                    if
                        header.ResultType = builtins.Allocator
                        || header.FailureType = Some builtins.Allocator
                    then
                        errors.Add(
                            diagnostic "SEM148" tree header.Syntax.Range "Allocator cannot be returned or failed"
                        )

                    if header.FailureType |> Option.exists isBoxType then
                        errors.Add(
                            diagnostic "SEM153" tree header.Syntax.Range "Box failure type requires owner provenance"
                        )

                    if
                        List.zip3 header.ParameterTypes header.ParameterRoles header.ParameterModes
                        |> List.exists (fun (typeId, role, mode) ->
                            typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
                    then
                        errors.Add(
                            diagnostic
                                "SEM148"
                                tree
                                header.Syntax.Range
                                "Allocator cannot be a using capability and must use Look authority"
                        )

                    if
                        List.zip header.ParameterTypes header.ParameterRoles
                        |> List.exists (fun (typeId, role) ->
                            role = StorageDestination
                            && typeId <> builtins.Allocator
                            && not (
                                header.Constraints
                                |> List.exists (fun constraint' ->
                                    constraint'.Subject = typeId
                                    && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                    && constraint'.Arguments.IsEmpty)
                            ))
                    then
                        errors.Add(
                            diagnostic
                                "SEM148"
                                tree
                                header.Syntax.Range
                                "StorageDestination requires an Allocator value"
                        )

                    if (header.ParameterRoles |> List.filter ((=) StorageDestination) |> List.length) > 1 then
                        errors.Add(
                            diagnostic
                                "SEM145"
                                tree
                                header.Syntax.Range
                                "a function may declare at most one StorageDestination"
                        )

                    if
                        List.zip header.ParameterTypes header.ParameterModes
                        |> List.exists (fun (typeId, mode) ->
                            match applicationsById.TryGetValue typeId with
                            | true, { Template = BuiltinTemplate BuiltinBox } -> mode <> Take
                            | _ -> false)
                    then
                        errors.Add(diagnostic "SEM149" tree header.Syntax.Range "Box parameters require Take ownership")

                let genericParameterIds =
                    (uniqueHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                    @ (importedTypeTemplates |> List.collect _.Parameters |> List.map _.TypeId)
                    @ (uniqueAliasHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                    @ (importedTypeAliases |> List.collect _.Parameters |> List.map _.TypeId)
                    @ (headers |> Seq.collect _.GenericParameters |> Seq.map _.TypeId |> Seq.toList)
                    @ (importedTemplates |> List.collect _.GenericParameters |> List.map _.TypeId)
                    @ (semanticInterfaces
                       |> Seq.collect (fun interface' ->
                           interface'.SelfTypeId
                           :: ((interface'.Parameters |> List.map _.TypeId)
                               @ (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                               @ (interface'.AssociatedConstructors
                                  |> List.map (fun (_, parameter, _) -> parameter.TypeId))
                               @ (interface'.Methods
                                  |> List.collect (fun method' -> method'.GenericParameters |> List.map _.TypeId))))
                       |> Seq.toList)
                    |> Set.ofList

                let rec isConcrete visiting typeId =
                    if genericParameterIds.Contains typeId || constructorsById.ContainsKey typeId then
                        false
                    elif Set.contains typeId visiting then
                        true
                    else
                        match
                            callableTypesByShape.Values
                            |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
                        with
                        | Some { Kind = CallableType contract } ->
                            [ yield! contract.ParameterTypes
                              yield contract.ResultType
                              yield! contract.FailureType |> Option.toList ]
                            |> List.forall (isConcrete (Set.add typeId visiting))
                        | _ ->
                            match applicationsById.TryGetValue typeId with
                            | false, _ -> true
                            | true, application ->
                                not (genericParameterIds.Contains(applicationTemplateId application.Template))
                                && (application.Arguments |> List.forall (isConcrete (Set.add typeId visiting)))

                let rec isClosedGenericArgument visiting typeId =
                    if genericParameterIds.Contains typeId then
                        false
                    elif Set.contains typeId visiting then
                        true
                    else
                        match
                            callableTypesByShape.Values
                            |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
                        with
                        | Some { Kind = CallableType contract } ->
                            [ yield! contract.ParameterTypes
                              yield contract.ResultType
                              yield! contract.FailureType |> Option.toList ]
                            |> List.forall (isClosedGenericArgument (Set.add typeId visiting))
                        | _ ->
                            match constructorsById.TryGetValue typeId, applicationsById.TryGetValue typeId with
                            | (true, constructor), _ ->
                                constructor.Arguments
                                |> List.choose id
                                |> List.forall (isClosedGenericArgument (Set.add typeId visiting))
                            | (false, _), (true, application) ->
                                not (genericParameterIds.Contains(applicationTemplateId application.Template))
                                && (application.Arguments
                                    |> List.forall (isClosedGenericArgument (Set.add typeId visiting)))
                            | _ -> true

                let attributeArgument prefix (attributes: Token list) =
                    attributes
                    |> List.tryPick (fun attribute ->
                        let opening = prefix + "("

                        if
                            attribute.Text.StartsWith(opening, StringComparison.Ordinal)
                            && attribute.Text.EndsWith(')')
                        then
                            Some(attribute.Text.Substring(opening.Length, attribute.Text.Length - opening.Length - 1))
                        else
                            None)

                let moduleLink = attributeArgument "link" tree.ModuleAttributes

                let ffiFixedArrays =
                    fixedArrays |> Seq.map (fun array -> array.TypeId, array) |> Map.ofSeq

                let definitionsById =
                    (definitionsById |> Map.toList)
                    @ (foreignFunctionTypes
                       |> Seq.map (fun definition -> definition.TypeId, definition)
                       |> Seq.toList)
                    @ (callableTypes
                       |> Seq.map (fun definition -> definition.TypeId, definition)
                       |> Seq.toList)
                    |> Map.ofList

                let scopedCallable typeId =
                    Map.tryFind typeId definitionsById
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | CallableType contract -> contract.Scoped
                        | _ -> false)

                headers
                |> Seq.filter (fun header -> scopedCallable header.ResultType)
                |> Seq.iter (fun header ->
                    errors.Add(
                        diagnostic
                            "SEM299"
                            tree
                            header.Syntax.Range
                            "scoped callable cannot escape through a function result"
                    ))

                definitionsById
                |> Map.values
                |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
                |> Seq.filter (_.Type >> scopedCallable)
                |> Seq.iter (fun field ->
                    errors.Add(
                        diagnostic "SEM299" tree field.Origin "scoped callable cannot escape into durable storage"
                    ))

                for header in headers |> Seq.filter _.CExported do
                    let effects = bindEffectNames header.Syntax.Effects

                    if
                        not header.Exported
                        || header.OwnerTypeId.IsSome
                        || header.Syntax.DeclarationOnly
                    then
                        errors.Add(
                            diagnostic
                                "SEM250"
                                tree
                                header.Syntax.Range
                                "@export(.C) requires a public body-bearing free function"
                        )

                    if header.GenericParameters.IsEmpty |> not || header.FailureType.IsSome then
                        errors.Add(
                            diagnostic
                                "SEM251"
                                tree
                                header.Syntax.Range
                                "@export(.C) cannot expose generics or typed failure"
                        )

                    if not (effects.Contains "no_panic" && effects.Contains "no_trap") then
                        errors.Add(
                            diagnostic
                                "SEM252"
                                tree
                                header.Syntax.Range
                                "@export(.C) requires explicit no_panic and no_trap containment"
                        )

                    for index, parameterType in header.ParameterTypes |> List.indexed do
                        match FfiBinding.requireValue builtins definitionsById ffiFixedArrays parameterType with
                        | Ok(CScalarValue CVoid) ->
                            errors.Add(
                                diagnostic
                                    "SEM253"
                                    tree
                                    header.Syntax.Range
                                    $"C export parameter {index + 1} cannot be void"
                            )
                        | Ok _ -> ()
                        | Error path ->
                            errors.Add(
                                diagnostic
                                    "SEM254"
                                    tree
                                    header.Syntax.Range
                                    $"C export parameter {index + 1} is not CAbiSafe: {path}"
                            )

                    match FfiBinding.requireValue builtins definitionsById ffiFixedArrays header.ResultType with
                    | Ok _ -> ()
                    | Error path ->
                        errors.Add(
                            diagnostic "SEM255" tree header.Syntax.Range $"C export result is not CAbiSafe: {path}"
                        )

                let localExternFunctions =
                    headers
                    |> Seq.filter (fun header ->
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "extern"))
                    |> Seq.map (fun header ->
                        if header.GenericParameters.IsEmpty |> not then
                            errors.Add(
                                diagnostic "SEM237" tree header.Syntax.Range "extern function cannot be generic"
                            )

                        if not header.Exported then
                            errors.Add(diagnostic "SEM256" tree header.Syntax.Range "extern function must be exported")

                        if header.FailureType.IsSome || header.ExecutionCeiling <> Inferred then
                            errors.Add(
                                diagnostic
                                    "SEM238"
                                    tree
                                    header.Syntax.Range
                                    "extern function cannot fail or suspend across C"
                            )

                        if moduleLink.IsNone then
                            errors.Add(
                                diagnostic
                                    "SEM239"
                                    tree
                                    header.Syntax.Range
                                    "extern module requires one @link(logical_dependency)"
                            )

                        for index, parameterType in header.ParameterTypes |> List.indexed do
                            match FfiBinding.requireValue builtins definitionsById ffiFixedArrays parameterType with
                            | Ok(CScalarValue CVoid) ->
                                errors.Add(
                                    diagnostic
                                        "SEM246"
                                        tree
                                        header.Syntax.Range
                                        $"extern parameter {index + 1} cannot have type C.Void"
                                )
                            | Ok _ -> ()
                            | Error path ->
                                errors.Add(
                                    diagnostic
                                        "SEM247"
                                        tree
                                        header.Syntax.Range
                                        $"extern parameter {index + 1} is not CAbiSafe: {path}"
                                )

                        match FfiBinding.requireValue builtins definitionsById ffiFixedArrays header.ResultType with
                        | Ok _ -> ()
                        | Error path ->
                            errors.Add(
                                diagnostic "SEM248" tree header.Syntax.Range $"extern result is not CAbiSafe: {path}"
                            )

                        match attributeArgument "callconv" header.Syntax.Attributes with
                        | None
                        | Some "C"
                        | Some ".C"
                        | Some "WinApi"
                        | Some ".WinApi" -> ()
                        | Some convention ->
                            errors.Add(
                                diagnostic
                                    "SEM249"
                                    tree
                                    header.Syntax.Range
                                    $"unsupported C calling convention '{convention}'"
                            )

                        { FunctionId = header.FunctionId
                          BodyId = header.BodyId
                          Name = header.Name
                          DeclarationKey = $"ffi/{moduleName}/{header.Name}"
                          LinkName =
                            attributeArgument "extern_name" header.Syntax.Attributes
                            |> Option.defaultValue header.Name
                          Ffi =
                            Some
                                { Convention =
                                    match attributeArgument "callconv" header.Syntax.Attributes with
                                    | Some "WinApi"
                                    | Some ".WinApi" -> WinApi
                                    | _ -> C
                                  NativeDependency = moduleLink |> Option.defaultValue ""
                                  RawFfiAuthenticated = rawFfiAuthorized
                                  Blocking = BlockingUnknown
                                  TreatyIdentity = None }
                          UnsafeCallerObligation = true
                          OwnerTypeId = None
                          ConcurrencyPrimitive = None
                          RuntimeLinkRole = None
                          IsCleanup = false
                          HasReceiver = false
                          ParameterNames = header.ParameterNames
                          ParameterRoles = header.ParameterRoles
                          ParameterModes = header.ParameterModes
                          ParameterTypes = header.ParameterTypes
                          TakeFailureDispositions = []
                          ResultType = header.ResultType
                          FailureType = None
                          Pure = false
                          NoAlloc = header.NoAlloc
                          NonBlocking = false
                          MayPanic = false
                          MayTrap = false
                          ActualExecution = Direct
                          Execution = Direct
                          Relations = header.Relations
                          LockOrder = LockOrderSummary.empty
                          AccessSummary = header.AccessSummary })
                    |> Seq.toList

                let importedFunctions = importedFunctions @ localExternFunctions

                if errors.Count > 0 then
                    Error(errors |> Seq.toList)
                else
                    let byName = headersByFunctionName
                    let functions = ResizeArray<BoundFunction>()
                    let functionTemplates = ResizeArray<SemanticFunctionTemplate>()
                    let syntheticHeaders = ResizeArray<FunctionHeader>()
                    let syntheticTypes = ResizeArray<SemanticTypeDefinition>()
                    let syntheticTypeTemplates = ResizeArray<SemanticTypeTemplate>()

                    syntheticHeaders.AddRange importedTemplateHeaders
                    functions.AddRange collectionCleanupFunctions

                    for header in
                        headers
                        |> Seq.filter (fun header ->
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "extern")
                            |> not) do
                        let substitution =
                            header.GenericParameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                            |> Map.ofList

                        let resolveInterfaceMethod
                            subjectType
                            (name: Token)
                            (methodArguments: BracketItemSyntax list option)
                            =
                            let matchMethod (interface': SemanticInterface) (arguments: TypeId list) =
                                interface'.Methods
                                |> List.tryFind (fun method' -> method'.Name = name.Text)
                                |> Option.bind (fun method' ->
                                    let unsupportedTypes =
                                        interface'.AssociatedTypes
                                        |> List.map (fun (_, typeId, _) -> typeId)
                                        |> Set.ofList

                                    let rec containsUnsupported visiting typeId =
                                        if unsupportedTypes.Contains typeId then
                                            true
                                        elif Set.contains typeId visiting then
                                            false
                                        else
                                            match applicationsById.TryGetValue typeId with
                                            | false, _ -> false
                                            | true, application ->
                                                application.Arguments
                                                |> List.exists (containsUnsupported (Set.add typeId visiting))

                                    if
                                        containsUnsupported Set.empty method'.ResultType
                                        || (method'.ParameterTypes |> List.exists (containsUnsupported Set.empty))
                                        || (method'.FailureType |> Option.exists (containsUnsupported Set.empty))
                                    then
                                        None
                                    else
                                        let interfaceSubstitution =
                                            List.zip interface'.Parameters arguments
                                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                            |> Map.ofList
                                            |> Map.add interface'.SelfTypeId subjectType

                                        let application =
                                            match methodArguments with
                                            | None when method'.GenericParameters.IsEmpty ->
                                                Some(method'.FunctionId, [])
                                            | Some syntax when syntax.Length = method'.GenericParameters.Length ->
                                                syntax
                                                |> List.map (fun item -> resolveTokens substitution item.Tokens)
                                                |> collectResults
                                                |> Result.toOption
                                                |> Option.bind (fun supplied ->
                                                    requestInterfaceFunctionApplication method' supplied
                                                    |> Result.map (fun functionId ->
                                                        for conformance in conformanceDrafts do
                                                            if
                                                                conformance.Interface.InterfaceId = interface'.InterfaceId
                                                            then
                                                                headers
                                                                |> Seq.tryFind (fun candidate ->
                                                                    candidate.ConformanceId = Some
                                                                        conformance.ConformanceId
                                                                    && candidate.Name = method'.Name)
                                                                |> Option.iter (fun candidate ->
                                                                    let implementationArguments =
                                                                        (conformance.Parameters |> List.map _.TypeId)
                                                                        @ supplied

                                                                    if
                                                                        candidate.GenericParameters.Length = implementationArguments.Length
                                                                    then
                                                                        match
                                                                            requestFunctionApplication
                                                                                candidate
                                                                                implementationArguments
                                                                        with
                                                                        | Ok _ -> ()
                                                                        | Error problem -> errors.Add problem)

                                                        functionId, supplied)
                                                    |> Result.toOption)
                                            | _ -> None

                                        application
                                        |> Option.map (fun (functionId, supplied) ->
                                            let typeSubstitution =
                                                List.zip method'.GenericParameters supplied
                                                |> List.fold
                                                    (fun state (parameter, argument) ->
                                                        Map.add parameter.TypeId argument state)
                                                    interfaceSubstitution

                                            interface'.InterfaceId,
                                            functionId,
                                            method'.ParameterNames,
                                            method'.ParameterRoles,
                                            method'.ParameterModes,
                                            method'.ParameterTypes
                                            |> List.map (substituteType typeSubstitution Set.empty),
                                            substituteType typeSubstitution Set.empty method'.ResultType,
                                            method'.FailureType
                                            |> Option.map (substituteType typeSubstitution Set.empty)))

                            let constraintMatches =
                                header.Constraints
                                |> List.choose (fun constraint' ->
                                    if constraint'.Subject <> subjectType then
                                        None
                                    else
                                        matchMethod
                                            semanticInterfacesById[constraint'.InterfaceId]
                                            constraint'.Arguments)

                            let opaqueMatches =
                                match opaqueDrafts.TryGetValue subjectType with
                                | true, draft ->
                                    matchMethod
                                        semanticInterfacesById[draft.Interface.InterfaceId]
                                        draft.InterfaceArguments
                                    |> Option.toList
                                | _ -> []

                            let erasedMatches =
                                match erasedDrafts.TryGetValue subjectType with
                                | true, draft ->
                                    matchMethod
                                        semanticInterfacesById[draft.Interface.InterfaceId]
                                        draft.InterfaceArguments
                                    |> Option.toList
                                | _ -> []

                            let matches = erasedMatches @ opaqueMatches @ constraintMatches

                            match matches with
                            | [ result ] -> Ok result
                            | [] ->
                                Error(
                                    diagnostic
                                        "SEM105"
                                        tree
                                        name.Range
                                        $"type has no constrained interface method '{name.Text}'"
                                )
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM106"
                                        tree
                                        name.Range
                                        $"constrained interface method '{name.Text}' is ambiguous"
                                )

                        let resolveFailureConversion source target range =
                            if source = target then
                                Ok BoundFailureIdentity
                            else
                                let localCandidates =
                                    conformanceDrafts
                                    |> Seq.filter (fun conformance ->
                                        conformance.TargetTypeId = target
                                        && BuiltinProtocolIdentity.is
                                            BuiltinProtocolIdentity.From
                                            conformance.Interface.Name
                                        && conformance.InterfaceArguments = [ source ])
                                    |> Seq.collect (fun conformance ->
                                        let explicit =
                                            headers
                                            |> Seq.filter (fun candidate ->
                                                candidate.ConformanceId = Some conformance.ConformanceId
                                                && BuiltinProtocolIdentity.is
                                                    BuiltinProtocolIdentity.From
                                                    candidate.Name)
                                            |> Seq.toList

                                        (if explicit.IsEmpty then
                                             headers
                                             |> Seq.filter (fun candidate ->
                                                 candidate.ConformanceId.IsNone
                                                 && candidate.OwnerTypeId = Some target
                                                 && BuiltinProtocolIdentity.is
                                                     BuiltinProtocolIdentity.From
                                                     candidate.Name)
                                         else
                                             explicit)
                                        |> Seq.filter (fun candidate ->
                                            candidate.GenericParameters.IsEmpty
                                            && candidate.Constraints.IsEmpty
                                            && candidate.ParameterModes = [ Look ]
                                            && candidate.ParameterTypes = [ source ]
                                            && candidate.ResultType = target
                                            && candidate.FailureType.IsNone))
                                    |> Seq.map _.FunctionId

                                let importedCandidates =
                                    importedConformances
                                    |> Seq.filter (fun (conformance: SemanticConformance) ->
                                        conformance.TargetTypeId = target
                                        && conformance.InterfaceArguments = [ source ]
                                        && (Map.tryFind conformance.InterfaceId semanticInterfacesById
                                            |> Option.exists (fun interface' ->
                                                BuiltinProtocolIdentity.is
                                                    BuiltinProtocolIdentity.From
                                                    interface'.Name)))
                                    |> Seq.collect (fun conformance -> conformance.MethodBindings)
                                    |> Seq.map snd
                                    |> Seq.filter (fun functionId ->
                                        importedFunctions
                                        |> List.exists (fun candidate ->
                                            candidate.FunctionId = functionId
                                            && BuiltinProtocolIdentity.is BuiltinProtocolIdentity.From candidate.Name
                                            && candidate.ParameterModes = [ Look ]
                                            && candidate.ParameterTypes = [ source ]
                                            && candidate.ResultType = target
                                            && candidate.FailureType.IsNone))

                                let candidates =
                                    Seq.append localCandidates importedCandidates |> Seq.distinct |> Seq.toList

                                match candidates with
                                | [ candidate ] -> Ok(BoundFailureFrom candidate)
                                | [] ->
                                    Error(
                                        diagnostic
                                            "SEM137"
                                            tree
                                            range
                                            "failure type requires one visible direct From conversion"
                                    )
                                | _ ->
                                    Error(
                                        diagnostic
                                            "SEM139"
                                            tree
                                            range
                                            "failure type has multiple visible direct From conversions"
                                    )

                        let resolveCleanup actualOwner =
                            match Map.tryFind actualOwner cleanupByType with
                            | Some cleanup -> Ok(Some cleanup)
                            | None ->
                                let candidates =
                                    Seq.concat
                                        [ headers :> seq<FunctionHeader>
                                          collectionCleanupHeaders :> seq<FunctionHeader>
                                          importedHeaders :> seq<FunctionHeader>
                                          importedTemplateHeaders :> seq<FunctionHeader> ]
                                    |> Seq.filter (fun candidate ->
                                        candidate.IsCleanup && candidate.Syntax.Receiver.IsSome)
                                    |> Seq.distinctBy _.FunctionId
                                    |> Seq.choose (fun candidate ->
                                        let genericIds = candidate.GenericParameters |> List.map _.TypeId |> Set.ofList

                                        let rec infer visiting expected actual =
                                            if genericIds.Contains expected then
                                                Some(Map.ofList [ expected, actual ])
                                            elif expected = actual then
                                                Some Map.empty
                                            elif Set.contains (expected, actual) visiting then
                                                Some Map.empty
                                            else
                                                match
                                                    applicationsById.TryGetValue expected,
                                                    applicationsById.TryGetValue actual
                                                with
                                                | (true, expectedApplication), (true, actualApplication) when
                                                    applicationTemplateId expectedApplication.Template = applicationTemplateId
                                                        actualApplication.Template
                                                    && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                    ->
                                                    List.zip expectedApplication.Arguments actualApplication.Arguments
                                                    |> List.fold
                                                        (fun state (nestedExpected, nestedActual) ->
                                                            state
                                                            |> Option.bind (fun accumulated ->
                                                                infer
                                                                    (Set.add (expected, actual) visiting)
                                                                    nestedExpected
                                                                    nestedActual
                                                                |> Option.bind (fun nested ->
                                                                    nested
                                                                    |> Map.fold
                                                                        (fun current key value ->
                                                                            current
                                                                            |> Option.bind (fun bindings ->
                                                                                match
                                                                                    Map.tryFind key bindings
                                                                                with
                                                                                | None ->
                                                                                    Some(
                                                                                        Map.add key value bindings
                                                                                    )
                                                                                | Some existing when
                                                                                    existing = value
                                                                                    ->
                                                                                    Some bindings
                                                                                | Some _ -> None))
                                                                        (Some accumulated))))
                                                        (Some Map.empty)
                                                | _ -> None

                                        candidate.OwnerTypeId
                                        |> Option.bind (fun expectedOwner -> infer Set.empty expectedOwner actualOwner)
                                        |> Option.bind (fun inferred ->
                                            if
                                                candidate.GenericParameters
                                                |> List.forall (fun parameter ->
                                                    Map.containsKey parameter.TypeId inferred)
                                            then
                                                Some(
                                                    candidate,
                                                    candidate.GenericParameters
                                                    |> List.map (fun parameter -> inferred[parameter.TypeId])
                                                )
                                            else
                                                None))
                                    |> Seq.toList

                                match candidates with
                                | [] -> Ok None
                                | [ cleanup, [] ] -> Ok(Some cleanup)
                                | [ cleanup, arguments ] ->
                                    requestFunctionApplication cleanup arguments |> Result.map Some
                                | _ ->
                                    Error(
                                        diagnostic
                                            "SEM160"
                                            tree
                                            header.Syntax.Range
                                            "type has more than one exact @cleanup method"
                                    )

                        let bindOrdinaryBody () =
                            bindBody
                                tree
                                canonicalFixCandidates.Add
                                unsafeOperations.Add
                                (fun functionId ->
                                    importedFunctions
                                    |> List.tryFind (fun function' -> function'.FunctionId = functionId)
                                    |> Option.bind (fun function' -> function'.Ffi |> Option.map (fun _ -> FfiCall)))
                                knownTypes
                                definitionsById
                                (let localTypes =
                                    allDefinitions
                                    |> List.map (fun (_, definition) -> definition.TypeId)
                                    |> Set.ofList

                                 fun typeId ->
                                     localTypes.Contains typeId
                                     || (match applicationsById.TryGetValue typeId with
                                         | true,
                                           { Template = DeclaredTemplate header
                                             Imported = false } -> localTypes.Contains header.TypeId
                                         | _ -> false))
                                (fun typeId ->
                                    match applicationDefinitions.TryGetValue typeId with
                                    | true, definition -> Some definition
                                    | _ ->
                                        match applicationsById.TryGetValue typeId with
                                        | true, application ->
                                            materializeApplication application

                                            match applicationDefinitions.TryGetValue typeId with
                                            | true, definition -> Some definition
                                            | _ -> None
                                        | _ -> None)
                                requestCallableType
                                (fun typeId ->
                                    callableTypesByShape.Values
                                    |> Seq.tryFind (fun definition -> definition.TypeId = typeId))
                                byName
                                (Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      collectionCleanupHeaders :> seq<FunctionHeader>
                                      importedTemplateHeaders :> seq<FunctionHeader>
                                      importedHeaders :> seq<FunctionHeader> ]
                                 |> Seq.choose (fun candidate ->
                                     (if candidate.Syntax.Receiver.IsSome then
                                          candidate.OwnerTypeId
                                      else
                                          None)
                                     |> Option.map (fun owner -> (owner, candidate.Name), candidate))
                                 |> Seq.distinctBy fst
                                 |> Map.ofSeq)
                                (Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      collectionCleanupHeaders :> seq<FunctionHeader>
                                      importedTemplateHeaders :> seq<FunctionHeader>
                                      importedHeaders :> seq<FunctionHeader> ]
                                 |> Seq.choose (fun candidate ->
                                     (if candidate.Syntax.Receiver.IsNone then
                                          candidate.OwnerTypeId
                                      else
                                          None)
                                     |> Option.map (fun owner -> (owner, candidate.Name), candidate))
                                 |> Seq.distinctBy fst
                                 |> Map.ofSeq)
                                (fun hasReceiver actualOwner name ->
                                    let candidates =
                                        Seq.concat
                                            [ headers :> seq<FunctionHeader>
                                              collectionCleanupHeaders :> seq<FunctionHeader>
                                              importedHeaders :> seq<FunctionHeader>
                                              importedTemplateHeaders :> seq<FunctionHeader> ]
                                        |> Seq.filter (fun candidate ->
                                            candidate.Name = name.Text
                                            && candidate.Syntax.Receiver.IsSome = hasReceiver
                                            && not candidate.GenericParameters.IsEmpty)
                                        |> Seq.choose (fun candidate ->
                                            let genericIds =
                                                candidate.GenericParameters |> List.map _.TypeId |> Set.ofList

                                            let rec infer visiting expected actual =
                                                if genericIds.Contains expected then
                                                    Some [ expected, actual ]
                                                elif expected = actual then
                                                    Some []
                                                elif Set.contains expected visiting then
                                                    Some []
                                                else
                                                    match
                                                        applicationsById.TryGetValue expected,
                                                        applicationsById.TryGetValue actual
                                                    with
                                                    | (true, expectedApplication), (true, actualApplication) when
                                                        applicationTemplateId expectedApplication.Template = applicationTemplateId
                                                            actualApplication.Template
                                                        && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                        ->
                                                        List.zip
                                                            expectedApplication.Arguments
                                                            actualApplication.Arguments
                                                        |> List.fold
                                                            (fun state (nestedExpected, nestedActual) ->
                                                                state
                                                                |> Option.bind (fun inferred ->
                                                                    infer
                                                                        (Set.add expected visiting)
                                                                        nestedExpected
                                                                        nestedActual
                                                                    |> Option.map ((@) inferred)))
                                                            (Some [])
                                                    | _ -> None

                                            candidate.OwnerTypeId
                                            |> Option.bind (fun expectedOwner ->
                                                infer Set.empty expectedOwner actualOwner)
                                            |> Option.bind (fun inferred ->
                                                let grouped = inferred |> List.groupBy fst

                                                if
                                                    grouped
                                                    |> List.exists (
                                                        snd >> List.map snd >> List.distinct >> List.length >> (<>) 1
                                                    )
                                                then
                                                    None
                                                else
                                                    Some(
                                                        candidate,
                                                        grouped
                                                        |> List.map (fun (key, values) -> key, snd values.Head)
                                                        |> Map.ofList
                                                    )))
                                        |> Seq.toList

                                    match candidates with
                                    | [] -> Ok None
                                    | [ candidate, inferred ] when
                                        candidate.GenericParameters
                                        |> List.forall (fun parameter -> Map.containsKey parameter.TypeId inferred)
                                        ->
                                        candidate.GenericParameters
                                        |> List.map (fun parameter -> inferred[parameter.TypeId])
                                        |> requestFunctionApplication candidate
                                        |> Result.map Some
                                    | [ candidate, _ ] -> Ok(Some candidate)
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM106"
                                                tree
                                                name.Range
                                                $"generic owner method '{name.Text}' is ambiguous"
                                        ))
                                (fun actualOwner name methodArguments ->
                                    let candidates =
                                        Seq.concat
                                            [ headers :> seq<FunctionHeader>
                                              collectionCleanupHeaders :> seq<FunctionHeader>
                                              importedHeaders :> seq<FunctionHeader>
                                              importedTemplateHeaders :> seq<FunctionHeader> ]
                                        |> Seq.filter (fun candidate ->
                                            candidate.Name = name.Text
                                            && candidate.Syntax.Receiver.IsSome
                                            && not candidate.GenericParameters.IsEmpty)
                                        |> Seq.choose (fun candidate ->
                                            let genericIds =
                                                candidate.GenericParameters |> List.map _.TypeId |> Set.ofList

                                            let rec infer visiting expected actual =
                                                if genericIds.Contains expected then
                                                    [ expected, actual ]
                                                elif Set.contains expected visiting then
                                                    []
                                                else
                                                    match
                                                        applicationsById.TryGetValue expected,
                                                        applicationsById.TryGetValue actual
                                                    with
                                                    | (true, expectedApplication), (true, actualApplication) when
                                                        applicationTemplateId expectedApplication.Template = applicationTemplateId
                                                            actualApplication.Template
                                                        && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                        ->
                                                        List.zip
                                                            expectedApplication.Arguments
                                                            actualApplication.Arguments
                                                        |> List.collect (fun (nestedExpected, nestedActual) ->
                                                            infer
                                                                (Set.add expected visiting)
                                                                nestedExpected
                                                                nestedActual)
                                                    | _ -> []

                                            candidate.OwnerTypeId
                                            |> Option.bind (fun expectedOwner ->
                                                let inferred =
                                                    infer Set.empty expectedOwner actualOwner |> Map.ofList

                                                let unresolved =
                                                    candidate.GenericParameters
                                                    |> List.filter (fun parameter ->
                                                        not (Map.containsKey parameter.TypeId inferred))

                                                if unresolved.Length <> methodArguments.Length then
                                                    None
                                                else
                                                    let supplied =
                                                        List.zip unresolved methodArguments
                                                        |> List.fold
                                                            (fun values (parameter, argument) ->
                                                                Map.add parameter.TypeId argument values)
                                                            inferred

                                                    Some(
                                                        candidate,
                                                        candidate.GenericParameters
                                                        |> List.map (fun parameter -> supplied[parameter.TypeId])
                                                    )))
                                        |> Seq.toList

                                    match candidates with
                                    | [] -> Ok None
                                    | [ candidate, arguments ] ->
                                        requestFunctionApplication candidate arguments |> Result.map Some
                                    | _ ->
                                        Error(
                                            diagnostic
                                                "SEM106"
                                                tree
                                                name.Range
                                                $"generic owner method '{name.Text}' is ambiguous"
                                        ))
                                resolveCleanup
                                (resolveType substitution)
                                (resolveTypeExpression substitution)
                                (resolveFunctionExpression substitution)
                                (resolvePartialFunctionExpression substitution)
                                requestFunctionApplication
                                (fun template supplied ->
                                    let substitution = supplied |> Map.ofList

                                    { template with
                                        OwnerTypeId =
                                            template.OwnerTypeId |> Option.map (substituteType substitution Set.empty)
                                        ParameterTypes =
                                            template.ParameterTypes |> List.map (substituteType substitution Set.empty)
                                        ResultType = substituteType substitution Set.empty template.ResultType
                                        FailureType =
                                            template.FailureType |> Option.map (substituteType substitution Set.empty) })
                                (fun () ->
                                    Seq.append
                                        (conformanceDrafts
                                         |> Seq.map (fun conformance ->
                                             conformance.ConformanceId, conformance.Interface.InterfaceId))
                                        (importedConformances
                                         |> Seq.map (fun conformance ->
                                             conformance.ConformanceId, conformance.InterfaceId))
                                    |> Seq.choose (fun (id, interfaceId) ->
                                        Seq.append semanticInterfaces importedInterfaces
                                        |> Seq.tryFind (fun interface' -> interface'.InterfaceId = interfaceId)
                                        |> Option.bind (fun interface' ->
                                            nominalDischargeMethod interface'
                                            |> Option.map (fun method' -> id, method'.Name)))
                                    |> Seq.distinct
                                    |> Seq.toList)
                                (fun template explicitArguments actualTypes expectedResult ->
                                    let genericIds = template.GenericParameters |> List.map _.TypeId |> Set.ofList

                                    let tryCallable typeId =
                                        callableTypesByShape.Values
                                        |> Seq.tryPick (fun definition ->
                                            if definition.TypeId = typeId then
                                                match definition.Kind with
                                                | CallableType contract -> Some contract
                                                | _ -> None
                                            else
                                                None)

                                    let rec infer visiting expected actual =
                                        if genericIds.Contains expected then
                                            [ expected, actual ]
                                        elif Set.contains expected visiting then
                                            []
                                        else
                                            match tryCallable expected, tryCallable actual with
                                            | Some expectedCallable, Some actualCallable when
                                                (match expectedCallable.Invocation, actualCallable.Invocation with
                                                 | Look, Look
                                                 | Change, (Look | Change)
                                                 | Take, _ -> true
                                                 | _ -> false)
                                                && expectedCallable.ParameterModes = actualCallable.ParameterModes
                                                && expectedCallable.ParameterTypes.Length = actualCallable.ParameterTypes.Length
                                                && expectedCallable.FailureType.IsSome = actualCallable.FailureType.IsSome
                                                ->
                                                [ yield!
                                                      List.zip
                                                          expectedCallable.ParameterTypes
                                                          actualCallable.ParameterTypes
                                                      |> List.collect (fun (nestedExpected, nestedActual) ->
                                                          infer
                                                              (Set.add expected visiting)
                                                              nestedExpected
                                                              nestedActual)
                                                  yield!
                                                      infer
                                                          (Set.add expected visiting)
                                                          expectedCallable.ResultType
                                                          actualCallable.ResultType
                                                  match expectedCallable.FailureType, actualCallable.FailureType with
                                                  | Some nestedExpected, Some nestedActual ->
                                                      yield!
                                                          infer (Set.add expected visiting) nestedExpected nestedActual
                                                  | _ -> () ]
                                            | _ ->
                                                match
                                                    applicationsById.TryGetValue expected,
                                                    applicationsById.TryGetValue actual
                                                with
                                                | (true,
                                                   ({ Template = ParameterTemplate parameter } as expectedApplication)),
                                                  (true, actualApplication) when
                                                    genericIds.Contains parameter.TypeId
                                                    && match parameter.Kind with
                                                       | ConstructorKind arity ->
                                                           arity = expectedApplication.Arguments.Length
                                                           && arity <= actualApplication.Arguments.Length
                                                       | _ -> false
                                                    ->
                                                    let rec compatible visiting expected actual =
                                                        expected = actual
                                                        || genericIds.Contains expected
                                                        || (not (Set.contains expected visiting)
                                                            && match
                                                                applicationsById.TryGetValue expected,
                                                                applicationsById.TryGetValue actual
                                                               with
                                                               | (true, expectedApplication), (true, actualApplication) ->
                                                                   applicationTemplateId expectedApplication.Template = applicationTemplateId
                                                                       actualApplication.Template
                                                                   && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                                   && (List.zip
                                                                           expectedApplication.Arguments
                                                                           actualApplication.Arguments
                                                                       |> List.forall
                                                                           (fun (nestedExpected, nestedActual) ->
                                                                               compatible
                                                                                   (Set.add expected visiting)
                                                                                   nestedExpected
                                                                                   nestedActual))
                                                               | _ -> false)

                                                    let rec choose count start =
                                                        if count = 0 then
                                                            [ [] ]
                                                        else
                                                            [ for index in
                                                                  start .. actualApplication.Arguments.Length - count do
                                                                  for rest in choose (count - 1) (index + 1) do
                                                                      yield index :: rest ]

                                                    let candidates =
                                                        choose expectedApplication.Arguments.Length 0
                                                        |> List.filter (fun indexes ->
                                                            List.zip
                                                                expectedApplication.Arguments
                                                                (indexes
                                                                 |> List.map (fun index ->
                                                                     actualApplication.Arguments[index]))
                                                            |> List.forall (fun (nestedExpected, nestedActual) ->
                                                                compatible Set.empty nestedExpected nestedActual))

                                                    match candidates with
                                                    | [ indexes ] ->
                                                        let openIndexes = indexes |> Set.ofList

                                                        let constructor =
                                                            requestConstructor
                                                                (applicationTemplateId actualApplication.Template)
                                                                (actualApplication.Arguments
                                                                 |> List.mapi (fun index argument ->
                                                                     if openIndexes.Contains index then
                                                                         None
                                                                     else
                                                                         Some argument))

                                                        (parameter.TypeId, constructor)
                                                        :: (List.zip
                                                                expectedApplication.Arguments
                                                                (indexes
                                                                 |> List.map (fun index ->
                                                                     actualApplication.Arguments[index]))
                                                            |> List.collect (fun (nestedExpected, nestedActual) ->
                                                                infer
                                                                    (Set.add expected visiting)
                                                                    nestedExpected
                                                                    nestedActual))
                                                    | _ -> []
                                                | (true, expectedApplication), (true, actualApplication) when
                                                    applicationTemplateId expectedApplication.Template = applicationTemplateId
                                                        actualApplication.Template
                                                    && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                    ->
                                                    List.zip expectedApplication.Arguments actualApplication.Arguments
                                                    |> List.collect (fun (nestedExpected, nestedActual) ->
                                                        infer (Set.add expected visiting) nestedExpected nestedActual)
                                                | _ -> []

                                    let explicit =
                                        List.zip template.GenericParameters explicitArguments
                                        |> List.choose (fun (parameter, argument) ->
                                            argument |> Option.map (fun argument -> parameter.TypeId, argument))

                                    let explicitlyBound = explicit |> List.map fst |> Set.ofList

                                    let inferred =
                                        explicit
                                        @ ((List.zip template.ParameterTypes actualTypes
                                            |> List.collect (fun (expected, actual) -> infer Set.empty expected actual))
                                           @ (expectedResult
                                              |> Option.map (infer Set.empty template.ResultType)
                                              |> Option.defaultValue [])
                                           |> List.filter (fst >> explicitlyBound.Contains >> not))
                                        |> List.groupBy fst

                                    let conflict =
                                        inferred
                                        |> List.exists (snd >> List.map snd >> List.distinct >> List.length >> (<) 1)

                                    let arguments =
                                        template.GenericParameters
                                        |> List.map (fun parameter ->
                                            inferred
                                            |> List.tryFind (fst >> (=) parameter.TypeId)
                                            |> Option.bind (snd >> List.tryHead)
                                            |> Option.map snd)

                                    if conflict || arguments |> List.exists Option.isNone then
                                        Error(
                                            diagnostic
                                                "SEM083"
                                                tree
                                                template.Syntax.Range
                                                $"generic function '{template.Name}' requires type arguments"
                                        )
                                    else
                                        arguments |> List.choose id |> requestFunctionApplication template)
                                (fun genericIds typeId ->
                                    let tryCallable typeId =
                                        callableTypesByShape.Values
                                        |> Seq.tryPick (fun definition ->
                                            if definition.TypeId = typeId then
                                                match definition.Kind with
                                                | CallableType contract -> Some contract
                                                | _ -> None
                                            else
                                                None)

                                    let rec contains visiting current =
                                        genericIds.Contains current
                                        || (not (Set.contains current visiting)
                                            && match tryCallable current with
                                               | Some contract ->
                                                   [ yield! contract.ParameterTypes
                                                     yield contract.ResultType
                                                     yield! contract.FailureType |> Option.toList ]
                                                   |> List.exists (contains (Set.add current visiting))
                                               | None ->
                                                   match applicationsById.TryGetValue current with
                                                   | true, application ->
                                                       genericIds.Contains(applicationTemplateId application.Template)
                                                       || (application.Arguments
                                                           |> List.exists (contains (Set.add current visiting)))
                                                   | _ -> false)

                                    contains Set.empty typeId)
                                (fun needle typeId -> containsSemanticType needle Set.empty typeId)
                                (fun typeId ->
                                    match applicationsById.TryGetValue typeId with
                                    | true, application ->
                                        match application.Template with
                                        | BuiltinTemplate _ -> false
                                        | ParameterTemplate _ -> false
                                        | DeclaredTemplate applicationTemplate ->
                                            match templateDefinitions.TryGetValue applicationTemplate.TypeId with
                                            | true, template when
                                                BuiltinProtocolIdentity.is
                                                    BuiltinProtocolIdentity.Result
                                                    applicationTemplate.Name
                                                && applicationTemplate.Parameters.Length = 2
                                                && template.Kind = UnionType
                                                && template.Fields.IsEmpty
                                                ->
                                                match
                                                    template.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                                                    template.Cases |> List.tryFind (fun case -> case.Name = "Err")
                                                with
                                                | Some ok, Some error ->
                                                    ok.Fields.Length = 1
                                                    && error.Fields.Length = 1
                                                    && ok.Fields.Head.Type = applicationTemplate.Parameters[0].TypeId
                                                    && error.Fields.Head.Type = applicationTemplate.Parameters[1]
                                                        .TypeId
                                                | _ -> false
                                            | _ -> false
                                    | _ -> false)
                                resolveInterfaceMethod
                                resolveFailureConversion
                                opaqueDrafts.ContainsKey
                                (fun opaqueType value ->
                                    let draft = opaqueDrafts[opaqueType]

                                    match draft.ImplementerTypeId with
                                    | Some implementer when implementer <> value.Type ->
                                        Error(
                                            diagnostic
                                                "SEM185"
                                                tree
                                                value.Origin
                                                "opaque return paths select different concrete implementers"
                                        )
                                    | _ ->
                                        let conforms =
                                            conformanceDrafts
                                            |> Seq.exists (fun conformance ->
                                                conformance.TargetTypeId = value.Type
                                                && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                                                && conformance.InterfaceArguments = draft.InterfaceArguments)
                                            || (importedConformances
                                                |> List.exists (fun conformance ->
                                                    conformance.TargetTypeId = value.Type
                                                    && conformance.InterfaceId = draft.Interface.InterfaceId
                                                    && conformance.InterfaceArguments = draft.InterfaceArguments))

                                        if not conforms then
                                            Error(
                                                diagnostic
                                                    "SEM184"
                                                    tree
                                                    value.Origin
                                                    "opaque return implementer lacks the required nominal conformance"
                                            )
                                        elif
                                            isMustDrop Set.empty value.Type
                                            || (Map.tryFind value.Type definitionsById
                                                |> Option.exists (fun definition ->
                                                    match definition.Kind with
                                                    | BoxType _
                                                    | ListType _ -> true
                                                    | _ -> false))
                                        then
                                            Error(
                                                diagnostic
                                                    "SEM189"
                                                    tree
                                                    value.Origin
                                                    "opaque return cannot erase a resource ownership obligation"
                                            )
                                        else
                                            draft.ImplementerTypeId <- Some value.Type

                                            Ok
                                                { Kind = BoundOpaquePack(value.Type, value)
                                                  Type = opaqueType
                                                  Origin = value.Origin })
                                (fun erasedType value ->
                                    let draft = erasedDrafts[erasedType]

                                    let conforms =
                                        conformanceDrafts
                                        |> Seq.exists (fun conformance ->
                                            conformance.TargetTypeId = value.Type
                                            && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                                            && conformance.InterfaceArguments = draft.InterfaceArguments)

                                    if not conforms then
                                        Error(
                                            diagnostic
                                                "SEM195"
                                                tree
                                                value.Origin
                                                "erased argument lacks the required nominal conformance"
                                        )
                                    else
                                        Ok
                                            { Kind = BoundErasedPack(value.Type, draft.Interface.InterfaceId, value)
                                              Type = erasedType
                                              Origin = value.Origin })
                                (fun builtin payload -> requestApplicationCore (BuiltinTemplate builtin) [ payload ])
                                (fun name payload ->
                                    Map.tryFind name compilerHeadersByName
                                    |> Option.filter (fun template -> template.Parameters.Length = 1)
                                    |> Option.map (fun template -> requestApplication template [ payload ]))
                                (fun name arguments ->
                                    Map.tryFind name compilerHeadersByName
                                    |> Option.filter (fun template -> template.Parameters.Length = arguments.Length)
                                    |> Option.map (fun template -> requestApplication template arguments))
                                (fun payload error ->
                                    Map.tryFind
                                        (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Rejected)
                                        headersByName
                                    |> Option.filter (fun template ->
                                        template.Parameters.Length = 2
                                        && (match templateDefinitions.TryGetValue template.TypeId with
                                            | true, definition ->
                                                definition.Kind = StructType
                                                && definition.Fields.Length = 2
                                                && definition.Fields[0].Name = "Value"
                                                && definition.Fields[1].Name = "Error"
                                            | _ -> false))
                                    |> Option.bind (fun template ->
                                        let typeId = requestApplication template [ payload; error ]

                                        match applicationDefinitions.TryGetValue typeId with
                                        | true, definition when definition.Fields.Length = 2 ->
                                            Some(typeId, definition.Fields[0].FieldId, definition.Fields[1].FieldId)
                                        | _ -> None))
                                (fun name -> Map.tryFind name knownTypes)
                                (fun typeId ->
                                    match applicationsById.TryGetValue typeId with
                                    | true, application ->
                                        match application.Template with
                                        | ParameterTemplate _ -> None
                                        | BuiltinTemplate BuiltinBox -> Some(BoxType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinView ->
                                            Some(ViewType application.Arguments.Head, false)
                                        | BuiltinTemplate BuiltinMutView ->
                                            Some(MutViewType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinSpan ->
                                            Some(SpanType application.Arguments.Head, false)
                                        | BuiltinTemplate BuiltinMutableSpan ->
                                            Some(MutableSpanType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinList ->
                                            Some(ListType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinSmallListIterator ->
                                            Some(OpaqueType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinOwnedArray ->
                                            Some(OwnedArrayType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinShared ->
                                            Some(SharedType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinWeak ->
                                            Some(WeakType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinAtomic ->
                                            Some(AtomicType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinPtr ->
                                            Some(RawPointerType(ReadPointer, application.Arguments.Head), false)
                                        | BuiltinTemplate BuiltinMutPtr ->
                                            Some(RawPointerType(MutablePointer, application.Arguments.Head), false)
                                        | BuiltinTemplate BuiltinNullablePtr ->
                                            Some(
                                                RawPointerType(NullableReadPointer, application.Arguments.Head),
                                                false
                                            )
                                        | BuiltinTemplate BuiltinNullableMutPtr ->
                                            Some(
                                                RawPointerType(NullableMutablePointer, application.Arguments.Head),
                                                false
                                            )
                                        | BuiltinTemplate BuiltinOut ->
                                            Some(RawPointerType(OutValue, application.Arguments.Head), true)
                                        | BuiltinTemplate BuiltinOutPtr ->
                                            Some(RawPointerType(OutPointer, application.Arguments.Head), true)
                                        | BuiltinTemplate BuiltinUninit ->
                                            Some(RawPointerType(Uninitialized, application.Arguments.Head), true)
                                        | BuiltinTemplate BuiltinSmallList ->
                                            fixedArrays
                                            |> Seq.tryFind (fun array -> array.TypeId = application.Arguments[1])
                                            |> Option.map (fun storage ->
                                                SmallListType(
                                                    application.Arguments[0],
                                                    storage.TypeId,
                                                    storage.Length
                                                ),
                                                true)
                                        | DeclaredTemplate _ -> None
                                    | _ -> None)
                                (fun typeId -> fixedArrays |> Seq.tryFind (fun array -> array.TypeId = typeId))
                                requestFixedArray
                                (fun payload storage ->
                                    let smallList =
                                        requestApplicationCore (BuiltinTemplate BuiltinSmallList) [ payload; storage ]

                                    materializeApplication applicationsById[smallList]

                                    let iterator =
                                        requestApplicationCore (BuiltinTemplate BuiltinSmallListIterator) [ smallList ]

                                    materializeApplication applicationsById[iterator]
                                    iterator)
                                (fun () ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next
                                    typeId)
                                (fun () ->
                                    let functionId, next = SemanticContext.addFunction currentContext
                                    currentContext <- next
                                    let bodyId, next = SemanticContext.addBody currentContext
                                    currentContext <- next
                                    functionId, bodyId)
                                (fun origin enclosingParameters captures ->
                                    let environmentParameters =
                                        enclosingParameters
                                        |> List.filter (fun parameter ->
                                            captures
                                            |> List.exists (fun (_, captureType, _) ->
                                                containsSemanticType parameter.TypeId Set.empty captureType))

                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next

                                    let templateParameters =
                                        environmentParameters
                                        |> List.map (fun parameter ->
                                            let parameterTypeId, next = SemanticContext.addType currentContext

                                            currentContext <- next

                                            let templateParameter =
                                                { parameter with
                                                    TypeId = parameterTypeId }

                                            genericParametersById[parameterTypeId] <- templateParameter
                                            templateParameter)

                                    let parameterSubstitution =
                                        List.zip environmentParameters templateParameters
                                        |> List.map (fun (argument, parameter) -> argument.TypeId, parameter.TypeId)
                                        |> Map.ofList

                                    let fields =
                                        captures
                                        |> List.mapi (fun index (_, captureType, captureOrigin) ->
                                            let fieldId, next = SemanticContext.addField currentContext
                                            currentContext <- next

                                            { FieldId = fieldId
                                              Name = $"capture{index}"
                                              Type =
                                                if Map.isEmpty parameterSubstitution then
                                                    captureType
                                                else
                                                    substituteType parameterSubstitution Set.empty captureType
                                              Origin = captureOrigin })

                                    let definition =
                                        { TypeId = typeId
                                          Name = $"Closure{TypeId.value typeId}"
                                          Exported = false
                                          Kind = StructType
                                          Representation = None
                                          MoveOnlyRoot = true
                                          MustDropRoot = false
                                          NoSendRoot = false
                                          NoSuspendRoot = false
                                          Fields = fields
                                          Cases = []
                                          Origin = origin }

                                    if environmentParameters.IsEmpty then
                                        syntheticTypes.Add definition
                                        typeId, (fields |> List.map _.FieldId)
                                    else
                                        let templateHeader: TypeHeader =
                                            { Syntax =
                                                { Attributes = []
                                                  ExportKeyword = None
                                                  Kind = StructDeclaration
                                                  Name = None
                                                  GenericParameters = []
                                                  Representation = None
                                                  Fields = []
                                                  Cases = []
                                                  Methods = []
                                                  Range = origin }
                                              TypeId = typeId
                                              Name = definition.Name
                                              Parameters = templateParameters }

                                        templateDefinitions[typeId] <- definition

                                        syntheticTypeTemplates.Add
                                            { Definition = definition
                                              Parameters = templateParameters }

                                        let applicationTypeId =
                                            requestApplicationCore
                                                (DeclaredTemplate templateHeader)
                                                (environmentParameters |> List.map _.TypeId)

                                        let application = applicationsById[applicationTypeId]
                                        materializeApplication application

                                        applicationTypeId, (application.FieldIds |> List.map snd))
                                currentContext
                                header

                        let bound =
                            match header.ConcurrencyPrimitive, header.Syntax.DeclarationOnly with
                            | Some NativeThreadSpawn, true
                            | Some NativeThreadJoin, true
                            | Some NativeThreadScope, true
                            | Some NativeThreadScopeSpawn, true ->
                                bindConcurrencyPrimitiveBody tree currentContext header
                            | _ -> bindOrdinaryBody ()

                        match bound with
                        | Ok(function', thunks, next) ->
                            if header.GenericParameters.IsEmpty then
                                functions.Add function'
                            else
                                functionTemplates.Add
                                    { Function = function'
                                      Parameters = header.GenericParameters
                                      GenerativeParameter = header.GenerativeParameter
                                      Constraints = header.Constraints }

                            for thunk, parameters, thunkHeader in thunks do
                                syntheticHeaders.Add thunkHeader

                                if parameters.IsEmpty then
                                    functions.Add thunk
                                else
                                    functionTemplates.Add
                                        { Function = thunk
                                          Parameters = parameters
                                          GenerativeParameter = None
                                          Constraints = thunkHeader.Constraints }

                            currentContext <- SemanticContext.merge currentContext next
                        | Error problems -> errors.AddRange problems

                    while applicationIndex < applications.Count do
                        materializeApplication applications[applicationIndex]
                        applicationIndex <- applicationIndex + 1

                    let templatesByFunctionId =
                        functionTemplates
                        |> Seq.map (fun template -> template.Function.FunctionId, template.Function)
                        |> Map.ofSeq

                    let syntheticHeadersByFunctionId =
                        syntheticHeaders
                        |> Seq.map (fun header -> header.FunctionId, header)
                        |> Map.ofSeq

                    let rec expressionCalls (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundCall(target, _, _, arguments) -> target :: (arguments |> List.collect expressionCalls)
                        | BoundClosedThunk(target, captures, _, _) ->
                            target :: (captures |> List.collect (snd >> expressionCalls))
                        | BoundInterfaceCall(_, _, _, _, _, arguments)
                        | BoundSumCase(_, _, arguments) -> arguments |> List.collect expressionCalls
                        | BoundTransfer(_, _, operand)
                        | BoundOpaquePack(_, operand)
                        | BoundErasedPack(_, _, operand)
                        | BoundPass(_, _, _, _, operand)
                        | BoundUnary(_, operand)
                        | BoundField(operand, _) -> expressionCalls operand
                        | BoundBinary(left, _, right) -> expressionCalls left @ expressionCalls right
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionCalls)
                        | BoundFixedArray values -> values |> List.collect expressionCalls
                        | BoundFixedArrayRepeat(value, _) -> expressionCalls value
                        | BoundMatch(subject, _, arms, _) ->
                            expressionCalls subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.map expressionCalls |> Option.defaultValue [])
                                   @ expressionCalls arm.Value))
                        | BoundIs(subject, _, _, _) -> expressionCalls subject
                        | BoundFail(_, value, _, BoundPropagate BoundFailureIdentity)
                        | BoundFail(_, value, _, BoundCapture) -> expressionCalls value
                        | BoundFail(_, value, _, BoundPropagate(BoundFailureFrom conversion)) ->
                            conversion :: expressionCalls value
                        | BoundCatch(value, _, handler, _) -> expressionCalls value @ expressionCalls handler
                        | BoundAttempt(value, _, _, _, _) -> expressionCalls value
                        | BoundAwait value -> expressionCalls value
                        | BoundTryResult(value, _, _, _, _, _, _, BoundPropagate BoundFailureIdentity)
                        | BoundTryResult(value, _, _, _, _, _, _, BoundCapture) -> expressionCalls value
                        | BoundTryResult(value, _, _, _, _, _, _, BoundPropagate(BoundFailureFrom conversion)) ->
                            conversion :: expressionCalls value
                        | _ -> []

                    let rec expressionCallableExecution (expression: BoundExpression) =
                        let many values =
                            values
                            |> List.fold
                                (fun execution value -> Execution.join execution (expressionCallableExecution value))
                                Direct

                        match expression.Kind with
                        | BoundCallableCall(callable, _, _, arguments) ->
                            let execution =
                                Map.tryFind callable.Type definitionsById
                                |> Option.bind (fun definition ->
                                    match definition.Kind with
                                    | CallableType contract -> Some contract.Execution
                                    | _ -> None)
                                |> Option.defaultValue Direct

                            Execution.join execution (many (callable :: arguments))
                        | BoundCall(_, _, _, values)
                        | BoundInterfaceCall(_, _, _, _, _, values)
                        | BoundBoxCreate(_, _, values)
                        | BoundSumCase(_, _, values)
                        | BoundFixedArray values -> many values
                        | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                        | BoundListReserve(left, right, _)
                        | BoundBinary(left, _, right)
                        | BoundCatch(left, _, right, _) -> many [ left; right ]
                        | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                        | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
                        | BoundTransfer(_, _, value)
                        | BoundPass(_, _, _, _, value)
                        | BoundOpaquePack(_, value)
                        | BoundErasedPack(_, _, value)
                        | BoundUnary(_, value)
                        | BoundField(value, _)
                        | BoundIs(value, _, _, _)
                        | BoundFail(_, value, _, _)
                        | BoundAttempt(value, _, _, _, _)
                        | BoundTryResult(value, _, _, _, _, _, _, _)
                        | BoundAwait value
                        | BoundFixedArrayRepeat(value, _) -> expressionCallableExecution value
                        | BoundProduct(_, fields) -> fields |> List.map snd |> many
                        | BoundMatch(subject, _, arms, _) ->
                            subject
                            :: (arms
                                |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                            |> many
                        | _ -> Direct

                    let rec statementCalls statement =
                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _) -> expressionCalls value
                        | BoundFieldAssignment(target, value, _) -> expressionCalls target @ expressionCalls value
                        | BoundIf(condition, yes, no, _) ->
                            expressionCalls condition
                            @ (yes |> List.collect statementCalls)
                            @ (no |> List.collect statementCalls)
                        | BoundWhile(condition, body, _) ->
                            expressionCalls condition @ (body |> List.collect statementCalls)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementCalls
                        | BoundDefer(_, target, _, _) -> [ target ]
                        | BoundUse(_, _, target, value, _) -> target :: expressionCalls value
                        | _ -> []

                    let rec expressionInterfaceCalls (expression: BoundExpression) =
                        let many values =
                            values |> List.collect expressionInterfaceCalls

                        match expression.Kind with
                        | BoundInterfaceCall(subject, interfaceId, slot, _, _, arguments) ->
                            (subject, interfaceId, slot) :: many arguments
                        | BoundCall(_, _, _, arguments)
                        | BoundBoxCreate(_, _, arguments)
                        | BoundSumCase(_, _, arguments) -> many arguments
                        | BoundTransfer(_, _, value)
                        | BoundOpaquePack(_, value)
                        | BoundErasedPack(_, _, value)
                        | BoundPass(_, _, _, _, value)
                        | BoundUnary(_, value)
                        | BoundField(value, _)
                        | BoundIs(value, _, _, _)
                        | BoundFail(_, value, _, _)
                        | BoundAttempt(value, _, _, _, _)
                        | BoundTryResult(value, _, _, _, _, _, _, _) -> expressionInterfaceCalls value
                        | BoundAwait value -> expressionInterfaceCalls value
                        | BoundBinary(left, _, right) -> many [ left; right ]
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionInterfaceCalls)
                        | BoundFixedArray values -> many values
                        | BoundFixedArrayRepeat(value, _) -> expressionInterfaceCalls value
                        | BoundMatch(subject, _, arms, _) ->
                            expressionInterfaceCalls subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.map expressionInterfaceCalls |> Option.defaultValue [])
                                   @ expressionInterfaceCalls arm.Value))
                        | BoundCatch(value, _, handler, _) ->
                            expressionInterfaceCalls value @ expressionInterfaceCalls handler
                        | _ -> []

                    let rec statementInterfaceCalls statement =
                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _) -> expressionInterfaceCalls value
                        | BoundFieldAssignment(target, value, _) ->
                            expressionInterfaceCalls target @ expressionInterfaceCalls value
                        | BoundIf(condition, yes, no, _) ->
                            expressionInterfaceCalls condition
                            @ (yes |> List.collect statementInterfaceCalls)
                            @ (no |> List.collect statementInterfaceCalls)
                        | BoundWhile(condition, body, _) ->
                            expressionInterfaceCalls condition
                            @ (body |> List.collect statementInterfaceCalls)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementInterfaceCalls
                        | BoundUse(_, _, _, value, _) -> expressionInterfaceCalls value
                        | _ -> []

                    let rec statementDeferredTargets statement =
                        match statement with
                        | BoundDefer(_, target, _, _) -> [ target ]
                        | BoundIf(_, yes, no, _) ->
                            (yes |> List.collect statementDeferredTargets)
                            @ (no |> List.collect statementDeferredTargets)
                        | BoundWhile(_, body, _)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementDeferredTargets
                        | _ -> []

                    let rec expressionDrainTargets (expression: BoundExpression) =
                        let many values =
                            values |> List.collect expressionDrainTargets

                        match expression.Kind with
                        | BoundBinary(left, BoundSmallListDrain, { Kind = BoundCall(target, _, _, captures) }) ->
                            target :: expressionDrainTargets left @ many captures
                        | BoundCall(_, _, _, values)
                        | BoundBoxCreate(_, _, values)
                        | BoundInterfaceCall(_, _, _, _, _, values)
                        | BoundSumCase(_, _, values) -> many values
                        | BoundTransfer(_, _, value)
                        | BoundOpaquePack(_, value)
                        | BoundErasedPack(_, _, value)
                        | BoundPass(_, _, _, _, value)
                        | BoundUnary(_, value)
                        | BoundField(value, _)
                        | BoundIs(value, _, _, _)
                        | BoundFail(_, value, _, _)
                        | BoundAttempt(value, _, _, _, _)
                        | BoundTryResult(value, _, _, _, _, _, _, _) -> expressionDrainTargets value
                        | BoundAwait value -> expressionDrainTargets value
                        | BoundBinary(left, _, right) -> expressionDrainTargets left @ expressionDrainTargets right
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionDrainTargets)
                        | BoundFixedArray values -> many values
                        | BoundFixedArrayRepeat(value, _) -> expressionDrainTargets value
                        | BoundMatch(subject, _, arms, _) ->
                            expressionDrainTargets subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.map expressionDrainTargets |> Option.defaultValue [])
                                   @ expressionDrainTargets arm.Value))
                        | BoundCatch(value, _, handler, _) ->
                            expressionDrainTargets value @ expressionDrainTargets handler
                        | _ -> []

                    let rec statementDrainTargets statement =
                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _) -> expressionDrainTargets value
                        | BoundFieldAssignment(target, value, _) ->
                            expressionDrainTargets target @ expressionDrainTargets value
                        | BoundIf(condition, yes, no, _) ->
                            expressionDrainTargets condition
                            @ (yes |> List.collect statementDrainTargets)
                            @ (no |> List.collect statementDrainTargets)
                        | BoundWhile(condition, body, _) ->
                            expressionDrainTargets condition @ (body |> List.collect statementDrainTargets)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementDrainTargets
                        | BoundUse(_, _, _, value, _) -> expressionDrainTargets value
                        | _ -> []

                    let mutable functionApplicationIndex = 0

                    while functionApplicationIndex < functionApplications.Count do
                        let caller = functionApplications[functionApplicationIndex]

                        if caller.Arguments.Length = caller.Template.GenericParameters.Length then
                            match Map.tryFind caller.Template.FunctionId templatesByFunctionId with
                            | None -> ()
                            | Some template ->
                                let substitution =
                                    List.zip caller.Template.GenericParameters caller.Arguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList

                                let applicationsByFunctionId =
                                    functionApplications
                                    |> Seq.map (fun application -> application.FunctionId, application)
                                    |> Map.ofSeq

                                template.Body.Statements
                                |> List.collect statementCalls
                                |> List.iter (fun target ->
                                    match
                                        Map.tryFind target applicationsByFunctionId,
                                        Map.tryFind target templatesByFunctionId
                                    with
                                    | Some nested, _ ->
                                        let arguments =
                                            nested.Arguments |> List.map (substituteType substitution Set.empty)

                                        match requestFunctionApplication nested.Template arguments with
                                        | Ok _ -> ()
                                        | Error problem -> errors.Add problem
                                    | None, Some nestedTemplate ->
                                        let nestedParameters =
                                            functionTemplates
                                            |> Seq.find (fun nested -> nested.Function.FunctionId = target)
                                            |> _.Parameters

                                        let arguments =
                                            nestedParameters
                                            |> List.map (fun parameter ->
                                                substituteType substitution Set.empty parameter.TypeId)

                                        match Map.tryFind nestedTemplate.FunctionId syntheticHeadersByFunctionId with
                                        | Some nestedHeader ->
                                            match requestFunctionApplication nestedHeader arguments with
                                            | Ok _ -> ()
                                            | Error problem -> errors.Add problem
                                        | None -> ()
                                    | _ -> ())

                                let interfaceApplicationsById =
                                    interfaceFunctionApplications
                                    |> Seq.map (fun application -> application.FunctionId, application)
                                    |> Map.ofSeq

                                template.Body.Statements
                                |> List.collect statementInterfaceCalls
                                |> List.iter (fun (subject, interfaceId, slot) ->
                                    match Map.tryFind slot interfaceApplicationsById with
                                    | None -> ()
                                    | Some interfaceApplication ->
                                        let methodArguments =
                                            interfaceApplication.Arguments
                                            |> List.map (substituteType substitution Set.empty)

                                        let method' =
                                            semanticInterfacesById[interfaceId].Methods
                                            |> List.find (fun method' ->
                                                method'.FunctionId = interfaceApplication.TemplateFunctionId)

                                        requestInterfaceFunctionApplication method' methodArguments |> ignore

                                        let actualSubject = substituteType substitution Set.empty subject

                                        conformanceDrafts
                                        |> Seq.choose (fun conformance ->
                                            conformanceMatches
                                                conformance.TargetTypeId
                                                conformance.InterfaceArguments
                                                conformance.Interface.InterfaceId
                                                actualSubject
                                                []
                                                interfaceId
                                                conformance.Parameters
                                            |> Option.map (fun bindings -> conformance, bindings))
                                        |> Seq.tryExactlyOne
                                        |> Option.iter (fun (conformance, bindings) ->
                                            headers
                                            |> Seq.tryFind (fun candidate ->
                                                candidate.ConformanceId = Some conformance.ConformanceId
                                                && candidate.Name = method'.Name)
                                            |> Option.iter (fun candidate ->
                                                let implementationArguments =
                                                    (conformance.Parameters
                                                     |> List.map (fun parameter -> bindings[parameter.TypeId]))
                                                    @ methodArguments

                                                match
                                                    requestFunctionApplication candidate implementationArguments
                                                with
                                                | Ok _ -> ()
                                                | Error problem -> errors.Add problem))

                                        importedConformances
                                        |> List.choose (fun conformance ->
                                            conformanceMatches
                                                conformance.TargetTypeId
                                                conformance.InterfaceArguments
                                                conformance.InterfaceId
                                                actualSubject
                                                []
                                                interfaceId
                                                conformance.Parameters
                                            |> Option.map (fun bindings -> conformance, bindings))
                                        |> List.tryExactlyOne
                                        |> Option.iter (fun (conformance, bindings) ->
                                            conformance.MethodBindings
                                            |> List.tryFind (fst >> (=) method'.FunctionId)
                                            |> Option.bind (fun (_, target) ->
                                                importedTemplateHeaders |> List.tryFind (_.FunctionId >> (=) target))
                                            |> Option.iter (fun candidate ->
                                                let implementationArguments =
                                                    (conformance.Parameters
                                                     |> List.map (fun parameter -> bindings[parameter.TypeId]))
                                                    @ methodArguments

                                                match
                                                    requestFunctionApplication candidate implementationArguments
                                                with
                                                | Ok _ -> ()
                                                | Error problem -> errors.Add problem)))

                        functionApplicationIndex <- functionApplicationIndex + 1

                    while applicationIndex < applications.Count do
                        materializeApplication applications[applicationIndex]
                        applicationIndex <- applicationIndex + 1

                    let rec patternLocals (pattern: BoundPattern) =
                        match pattern with
                        | BoundBinding local -> [ local ]
                        | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
                        | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
                        | _ -> []

                    let rec expressionLocals (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundLocal local -> [ local ]
                        | BoundCall(_, _, _, arguments)
                        | BoundInterfaceCall(_, _, _, _, _, arguments)
                        | BoundSumCase(_, _, arguments) -> arguments |> List.collect expressionLocals
                        | BoundUnary(_, operand)
                        | BoundField(operand, _) -> expressionLocals operand
                        | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
                        | BoundFixedArray values -> values |> List.collect expressionLocals
                        | BoundFixedArrayRepeat(value, _) -> expressionLocals value
                        | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                            subjectLocal :: resultLocal :: expressionLocals subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   patternLocals arm.Pattern
                                   @ (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                                   @ expressionLocals arm.Value))
                        | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                            subjectLocal :: resultLocal :: patternLocals pattern @ expressionLocals subject
                        | BoundFail(local, value, _, _) -> local :: expressionLocals value
                        | BoundCatch(value, errorLocal, handler, resultLocal) ->
                            errorLocal :: resultLocal :: expressionLocals value @ expressionLocals handler
                        | BoundAttempt(value, _, _, resultLocal, errorLocal) ->
                            resultLocal :: errorLocal :: expressionLocals value
                        | BoundTryResult(value, _, _, _, _, resultLocal, _, _) -> resultLocal :: expressionLocals value
                        | BoundAwait value -> expressionLocals value
                        | _ -> []

                    let rec statementLocals (statement: BoundStatement) =
                        match statement with
                        | BoundLocalDeclaration(local, _, value, _)
                        | BoundAssignment(local, value, _) -> local :: expressionLocals value
                        | BoundUse(_, local, _, value, _) -> local :: expressionLocals value
                        | BoundExpressionStatement(value, _) -> expressionLocals value
                        | BoundFieldAssignment(target, value, _) -> expressionLocals target @ expressionLocals value
                        | BoundReturn(local, value, _) -> local :: expressionLocals value
                        | BoundIf(condition, yes, no, _) ->
                            expressionLocals condition
                            @ (yes |> List.collect statementLocals)
                            @ (no |> List.collect statementLocals)
                        | BoundWhile(condition, body, _) ->
                            expressionLocals condition @ (body |> List.collect statementLocals)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementLocals
                        | BoundDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
                        | _ -> []

                    for application in functionApplications do
                        match Map.tryFind application.Template.FunctionId templatesByFunctionId with
                        | None -> ()
                        | Some template ->
                            let locals =
                                (template.Parameters |> List.map _.LocalId)
                                @ (template.Body.Statements |> List.collect statementLocals)
                                |> List.distinct

                            application.LocalIds <-
                                locals
                                |> List.map (fun local ->
                                    let replacement, next = SemanticContext.addLocal currentContext
                                    currentContext <- next
                                    local, replacement)

                    let semanticInterfacesById =
                        semanticInterfaces
                        |> Seq.map (fun interface' -> interface'.InterfaceId, interface')
                        |> Map.ofSeq

                    let semanticConformances = ResizeArray<SemanticConformance>(importedConformances)
                    let conformanceConstraints = Dictionary<ConformanceId, SemanticConstraint list>()

                    for conformance in conformanceDrafts do
                        let interface' = semanticInterfacesById[conformance.Interface.InterfaceId]

                        let mutable substitution =
                            List.zip interface'.Parameters conformance.InterfaceArguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        let mutable nameSubstitution =
                            conformance.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                            |> Map.ofList
                            |> Map.add "Self" conformance.TargetTypeId

                        match resolveConstraints nameSubstitution conformance.Syntax.Constraints with
                        | Error problem -> errors.Add problem
                        | Ok constraints -> conformanceConstraints.Add(conformance.ConformanceId, constraints)

                        let suppliedTypes =
                            conformance.Syntax.AssociatedTypes
                            |> List.filter (_.ConstructorArity >> (=) 0)
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        let suppliedConstructors =
                            conformance.Syntax.AssociatedTypes
                            |> List.filter (_.ConstructorArity >> (<) 0)
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        let suppliedConsts =
                            conformance.Syntax.AssociatedConsts
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        let suppliedRelations =
                            conformance.Syntax.AssociatedRelations
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        suppliedTypes
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]
                            errors.Add(diagnostic "SEM114" tree duplicate.Range $"duplicate associated type '{name}'"))

                        suppliedConstructors
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]

                            errors.Add(
                                diagnostic "SEM114" tree duplicate.Range $"duplicate associated constructor '{name}'"
                            ))

                        suppliedConsts
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]
                            errors.Add(diagnostic "SEM115" tree duplicate.Range $"duplicate associated const '{name}'"))

                        suppliedRelations
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]

                            errors.Add(
                                diagnostic "SEM199" tree duplicate.Range $"duplicate associated relation '{name}'"
                            ))

                        let associatedTypes = ResizeArray<string * TypeId>()
                        let associatedConstructors = ResizeArray<string * TypeId>()
                        let associatedConsts = ResizeArray<string * BoundExpression>()
                        let associatedRelations = ResizeArray<string * AssociatedRelationValue>()

                        let iteratorCandidates =
                            if
                                BuiltinProtocolIdentity.is BuiltinProtocolIdentity.Iterator interface'.Name
                                && interface'.AssociatedTypes |> List.exists (fun (name, _, _) -> name = "Item")
                                && interface'.AssociatedRelations |> List.exists (fst >> (=) "ItemRelation")
                                && interface'.Methods |> List.exists (fun method' -> method'.Name = "Next")
                            then
                                headers
                                |> Seq.filter (fun header ->
                                    header.ConformanceId.IsNone
                                    && header.OwnerTypeId = Some conformance.TargetTypeId
                                    && header.Name = "Next"
                                    && header.HasReceiver
                                    && header.GenericParameters.IsEmpty
                                    && header.Constraints.IsEmpty
                                    && header.ParameterRoles = [ Ordinary ]
                                    && header.ParameterModes = [ Change ])
                                |> Seq.toList
                            else
                                []

                        let unique values =
                            match List.distinct values with
                            | [ value ] -> Some value
                            | _ -> None

                        let inferredIteratorItems =
                            iteratorCandidates
                            |> List.choose (fun candidate ->
                                match applicationsById.TryGetValue candidate.ResultType with
                                | true,
                                  { Template = DeclaredTemplate option
                                    Arguments = [ itemType ] } when
                                    BuiltinProtocolIdentity.is BuiltinProtocolIdentity.Option option.Name
                                    ->
                                    Some(candidate, itemType)
                                | _ -> None)

                        let inferredIteratorItem = inferredIteratorItems |> List.map snd |> unique

                        let inferredIteratorError =
                            iteratorCandidates
                            |> List.choose (fun candidate ->
                                candidate.FailureType
                                |> Option.orElseWith (fun () ->
                                    Map.tryFind
                                        (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Never)
                                        knownTypes))
                            |> unique

                        let inferredIteratorRelation =
                            let target = { Root = ResultRoot; Path = [ "Some" ] }

                            let source = { Root = ReceiverRoot; Path = [] }

                            inferredIteratorItems
                            |> List.map (fun (candidate, _) ->
                                if RelationDescriptor.relations candidate.Relations |> List.isEmpty then
                                    ForwardedRelation
                                else
                                    match RelationDescriptor.unapply target source candidate.Relations with
                                    | Ok descriptor when RelationDescriptor.isAssociatedPreset descriptor ->
                                        ExactRelation descriptor
                                    | _ -> ForwardedRelation)
                            |> unique

                        for name, defaultDescriptor in interface'.AssociatedRelations do
                            match suppliedRelations |> List.tryFind (fst >> (=) name) with
                            | Some(_, item) ->
                                match bindRelationDescriptor item.Descriptor with
                                | Ok descriptor ->
                                    associatedRelations.Add(name, descriptor)

                                    if name = "ItemRelation" && inferredIteratorRelation = Some descriptor then
                                        canonicalFixCandidates.Add(
                                            { Id = "CAN008"
                                              Range = item.Range
                                              Replacement = ""
                                              Message = "Iterator ItemRelation is uniquely inferred from Next"
                                              Facts = [ "proof", "sealed-iterator-inference"; "associated-item", name ] }
                                        )
                                | Error message -> errors.Add(diagnostic "SEM198" tree item.Range message)
                            | None when name = "ItemRelation" ->
                                match inferredIteratorRelation with
                                | Some relation -> associatedRelations.Add(name, relation)
                                | None -> associatedRelations.Add(name, defaultDescriptor)
                            | None -> associatedRelations.Add(name, defaultDescriptor)

                        for name, associatedTypeId, defaultType in interface'.AssociatedTypes do
                            let selected =
                                match suppliedTypes |> List.tryFind (fst >> (=) name) with
                                | Some(_, item) ->
                                    match resolveType nameSubstitution item.Value with
                                    | Ok typeId ->
                                        let inferred =
                                            if name = "Item" then inferredIteratorItem
                                            elif name = "Error" then inferredIteratorError
                                            else None

                                        if inferred = Some typeId then
                                            canonicalFixCandidates.Add(
                                                { Id = "CAN008"
                                                  Range = item.Range
                                                  Replacement = ""
                                                  Message = $"Iterator {name} is uniquely inferred from Next"
                                                  Facts =
                                                    [ "proof", "sealed-iterator-inference"; "associated-item", name ] }
                                            )

                                        Some typeId
                                    | Error problem ->
                                        errors.Add problem
                                        None
                                | None when name = "Item" ->
                                    match inferredIteratorItem with
                                    | Some itemType -> Some itemType
                                    | None ->
                                        match defaultType with
                                        | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                        | None ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM096"
                                                    tree
                                                    conformance.Syntax.Range
                                                    $"conformance must define associated type '{name}'"
                                            )

                                            None
                                | None when name = "Error" ->
                                    match inferredIteratorError with
                                    | Some failureType -> Some failureType
                                    | None ->
                                        match defaultType with
                                        | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                        | None ->
                                            Map.tryFind
                                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Never)
                                                knownTypes
                                | None ->
                                    match defaultType with
                                    | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                    | None ->
                                        errors.Add(
                                            diagnostic
                                                "SEM096"
                                                tree
                                                conformance.Syntax.Range
                                                $"conformance must define associated type '{name}'"
                                        )

                                        None

                            selected
                            |> Option.iter (fun typeId ->
                                associatedTypes.Add(name, typeId)
                                substitution <- Map.add associatedTypeId typeId substitution
                                nameSubstitution <- Map.add $"Self.{name}" typeId nameSubstitution)

                        for name, parameter, defaultConstructor in interface'.AssociatedConstructors do
                            let expectedArity =
                                match parameter.Kind with
                                | ConstructorKind arity -> arity
                                | _ -> 0

                            let selected =
                                match suppliedConstructors |> List.tryFind (fst >> (=) name) with
                                | Some(_, item) when item.ConstructorArity <> expectedArity ->
                                    errors.Add(
                                        diagnostic
                                            "SEM286"
                                            tree
                                            item.Range
                                            $"associated constructor '{name}' expects {expectedArity} holes, found {item.ConstructorArity}"
                                    )

                                    None
                                | Some(_, item) ->
                                    match resolveType nameSubstitution item.Value with
                                    | Ok constructorId -> Some constructorId
                                    | Error problem ->
                                        errors.Add problem
                                        None
                                | None -> defaultConstructor |> Option.map (substituteType substitution Set.empty)

                            match selected with
                            | None ->
                                errors.Add(
                                    diagnostic
                                        "SEM286"
                                        tree
                                        conformance.Syntax.Range
                                        $"conformance must define associated constructor '{name}'"
                                )
                            | Some constructorId ->
                                let actualArity =
                                    match constructorsById.TryGetValue constructorId with
                                    | true, constructor -> Some constructor.HoleCount
                                    | _ ->
                                        match genericParametersById.TryGetValue constructorId with
                                        | true, { Kind = ConstructorKind arity } -> Some arity
                                        | _ -> None

                                if actualArity = Some expectedArity then
                                    associatedConstructors.Add(name, constructorId)
                                    substitution <- Map.add parameter.TypeId constructorId substitution
                                    nameSubstitution <- Map.add $"Self.{name}" constructorId nameSubstitution
                                else
                                    errors.Add(
                                        diagnostic
                                            "SEM286"
                                            tree
                                            conformance.Syntax.Range
                                            $"associated constructor '{name}' expects arity {expectedArity}"
                                    )

                        for name, typeId, defaultValue in interface'.AssociatedConsts do
                            let typeId = substituteType substitution Set.empty typeId

                            match suppliedConsts |> List.tryFind (fst >> (=) name) with
                            | Some(_, item) ->
                                match item.Value with
                                | None ->
                                    errors.Add(
                                        diagnostic
                                            "SEM097"
                                            tree
                                            item.Range
                                            $"associated const '{name}' requires a value"
                                    )
                                | Some value ->
                                    match bindConst typeId value with
                                    | Ok value -> associatedConsts.Add(name, value)
                                    | Error problem -> errors.Add problem
                            | None ->
                                match defaultValue with
                                | Some value -> associatedConsts.Add(name, { value with Type = typeId })
                                | None ->
                                    errors.Add(
                                        diagnostic
                                            "SEM097"
                                            tree
                                            conformance.Syntax.Range
                                            $"conformance must define associated const '{name}'"
                                    )

                        let knownAssociatedTypes =
                            interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name) |> Set.ofList

                        let knownAssociatedConstructors =
                            interface'.AssociatedConstructors
                            |> List.map (fun (name, _, _) -> name)
                            |> Set.ofList

                        let knownAssociatedConsts =
                            interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name) |> Set.ofList

                        let knownAssociatedRelations =
                            interface'.AssociatedRelations |> List.map fst |> Set.ofList

                        suppliedTypes
                        |> List.filter (fst >> knownAssociatedTypes.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM098" tree item.Range $"unknown associated type '{name}'"))

                        suppliedConstructors
                        |> List.filter (fst >> knownAssociatedConstructors.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM098" tree item.Range $"unknown associated constructor '{name}'"))

                        suppliedConsts
                        |> List.filter (fst >> knownAssociatedConsts.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM107" tree item.Range $"unknown associated const '{name}'"))

                        suppliedRelations
                        |> List.filter (fst >> knownAssociatedRelations.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM200" tree item.Range $"unknown associated relation '{name}'"))

                        let bindings = ResizeArray<FunctionId * FunctionId>()

                        for method in interface'.Methods do
                            let explicit =
                                headers
                                |> Seq.filter (fun header ->
                                    header.ConformanceId = Some conformance.ConformanceId
                                    && header.Name = method.Name)
                                |> Seq.toList

                            let inherent =
                                headers
                                |> Seq.filter (fun header ->
                                    header.ConformanceId.IsNone
                                    && header.OwnerTypeId = Some conformance.TargetTypeId
                                    && header.Name = method.Name)
                                |> Seq.toList

                            let candidates = if explicit.IsEmpty then inherent else explicit

                            let exact =
                                candidates
                                |> List.filter (fun candidate ->
                                    let candidateMethodParameters =
                                        candidate.GenericParameters |> List.skip conformance.Parameters.Length

                                    if
                                        not candidate.Constraints.IsEmpty
                                        || candidateMethodParameters.Length <> method.GenericParameters.Length
                                    then
                                        false
                                    else
                                        let methodSubstitution =
                                            List.zip method.GenericParameters candidateMethodParameters
                                            |> List.map (fun (source, target) -> source.TypeId, target.TypeId)
                                            |> List.fold
                                                (fun state (source, target) -> Map.add source target state)
                                                substitution

                                        let expectedFailure =
                                            method.FailureType
                                            |> Option.map (substituteType methodSubstitution Set.empty)

                                        let infallibleIterator =
                                            candidate.FailureType.IsNone
                                            && expectedFailure = Map.tryFind
                                                (BuiltinProtocolIdentity.name BuiltinProtocolIdentity.Never)
                                                knownTypes
                                            && iteratorCandidates
                                               |> List.exists (fun inferred ->
                                                   inferred.FunctionId = candidate.FunctionId)

                                        candidate.ParameterRoles = method.ParameterRoles
                                        && candidate.ParameterModes = method.ParameterModes
                                        && candidate.ParameterTypes = (method.ParameterTypes
                                                                       |> List.map (
                                                                           substituteType methodSubstitution Set.empty
                                                                       ))
                                        && candidate.ResultType = substituteType
                                            methodSubstitution
                                            Set.empty
                                            method.ResultType
                                        && (candidate.FailureType = expectedFailure || infallibleIterator))

                            match exact with
                            | [ candidate ] -> bindings.Add(method.FunctionId, candidate.FunctionId)
                            | [] when method.HasDefault -> bindings.Add(method.FunctionId, method.FunctionId)
                            | [] ->
                                errors.Add(
                                    diagnostic
                                        "SEM100"
                                        tree
                                        conformance.Syntax.Range
                                        $"no exact inherent member satisfies '{method.Name}'"
                                )
                            | _ ->
                                errors.Add(
                                    diagnostic
                                        "SEM101"
                                        tree
                                        conformance.Syntax.Range
                                        $"multiple exact members satisfy '{method.Name}'"
                                )

                        let knownMethods = interface'.Methods |> List.map _.Name |> Set.ofList

                        conformance.Syntax.Methods
                        |> List.choose _.Name
                        |> List.filter (_.Text >> knownMethods.Contains >> not)
                        |> List.iter (fun name ->
                            errors.Add(
                                diagnostic "SEM102" tree name.Range $"unknown conformance function '{name.Text}'"
                            ))

                        semanticConformances.Add
                            { ConformanceId = conformance.ConformanceId
                              ParentConformanceId =
                                match conformanceParents.TryGetValue conformance.ConformanceId with
                                | true, parent -> parent
                                | _ -> None
                              Parameters = conformance.Parameters
                              TargetTypeId = conformance.TargetTypeId
                              InterfaceId = interface'.InterfaceId
                              InterfaceArguments = conformance.InterfaceArguments
                              AssociatedTypes = associatedTypes |> Seq.toList
                              AssociatedConstructors = associatedConstructors |> Seq.toList
                              AssociatedConsts = associatedConsts |> Seq.toList
                              AssociatedRelations = associatedRelations |> Seq.toList
                              MethodBindings = bindings |> Seq.toList }

                    let semanticConformancesById =
                        semanticConformances
                        |> Seq.map (fun conformance -> conformance.ConformanceId, conformance)
                        |> Map.ofSeq

                    for child in semanticConformances do
                        match
                            child.ParentConformanceId
                            |> Option.bind (fun parent -> Map.tryFind parent semanticConformancesById)
                        with
                        | None -> ()
                        | Some parent ->
                            let bindings =
                                conformanceMatches
                                    parent.TargetTypeId
                                    parent.InterfaceArguments
                                    parent.InterfaceId
                                    child.TargetTypeId
                                    child.InterfaceArguments
                                    child.InterfaceId
                                    parent.Parameters

                            let substitute bindings typeId =
                                substituteType bindings Set.empty typeId

                            let sameTypes bindings left right =
                                let normalize values =
                                    values
                                    |> List.map (fun (name, typeId) -> name, substitute bindings typeId)
                                    |> Map.ofList

                                normalize left = (right |> Map.ofList)

                            let sameContract =
                                match bindings with
                                | None -> false
                                | Some bindings ->
                                    sameTypes bindings parent.AssociatedTypes child.AssociatedTypes
                                    && sameTypes bindings parent.AssociatedConstructors child.AssociatedConstructors
                                    && (parent.AssociatedRelations |> Map.ofList) = (child.AssociatedRelations
                                                                                     |> Map.ofList)
                                    && (parent.AssociatedConsts |> List.map fst |> Set.ofList) = (child.AssociatedConsts
                                                                                                  |> List.map fst
                                                                                                  |> Set.ofList)
                                    && (parent.MethodBindings |> List.map fst |> Set.ofList) = (child.MethodBindings
                                                                                                |> List.map fst
                                                                                                |> Set.ofList)

                            if not sameContract then
                                let origin =
                                    conformanceDrafts
                                    |> Seq.tryFind (fun draft -> draft.ConformanceId = child.ConformanceId)
                                    |> Option.map _.Syntax.Range
                                    |> Option.defaultValue (TextRange.create 0 0)

                                errors.Add(
                                    diagnostic
                                        "SEM296"
                                        tree
                                        origin
                                        "specialization must preserve its parent's public contract"
                                )

                    for conformance in semanticConformances do
                        let interface': SemanticInterface = semanticInterfacesById[conformance.InterfaceId]

                        let origin =
                            conformanceDrafts
                            |> Seq.tryFind (fun draft -> draft.ConformanceId = conformance.ConformanceId)
                            |> Option.map _.Syntax.Range
                            |> Option.defaultValue (TextRange.create 0 0)

                        if
                            interface'.Parameters.Length = conformance.InterfaceArguments.Length
                            && interface'.AssociatedTypes.Length = conformance.AssociatedTypes.Length
                            && interface'.AssociatedConstructors.Length = conformance.AssociatedConstructors.Length
                        then
                            let substitution =
                                ((List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                                 @ (List.zip
                                     (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                                     (conformance.AssociatedTypes |> List.map snd))
                                 @ (List.zip
                                     (interface'.AssociatedConstructors
                                      |> List.map (fun (_, parameter, _) -> parameter.TypeId))
                                     (conformance.AssociatedConstructors |> List.map snd)))
                                |> Map.ofList
                                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                            let declared =
                                conformanceConstraints
                                |> _.TryGetValue(conformance.ConformanceId)
                                |> function
                                    | true, constraints -> constraints
                                    | _ -> []

                            for prerequisite in interface'.Constraints do
                                let subject = substituteType substitution Set.empty prerequisite.Subject

                                let arguments =
                                    prerequisite.Arguments |> List.map (substituteType substitution Set.empty)

                                let satisfied =
                                    semanticConformances
                                    |> Seq.exists (fun candidate ->
                                        candidate.TargetTypeId = subject
                                        && candidate.InterfaceId = prerequisite.InterfaceId
                                        && candidate.InterfaceArguments = arguments)
                                    || (declared
                                        |> List.exists (fun constraint' ->
                                            constraint'.Subject = subject
                                            && constraint'.InterfaceId = prerequisite.InterfaceId
                                            && constraint'.Arguments = arguments))

                                if not satisfied then
                                    errors.Add(
                                        diagnostic
                                            "SEM187"
                                            tree
                                            origin
                                            "conformance does not satisfy an interface prerequisite"
                                    )

                    let allBoundFunctions =
                        Seq.append functions (functionTemplates |> Seq.map _.Function) |> Seq.toList

                    let functionsById =
                        allBoundFunctions
                        |> Seq.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofSeq

                    let applicationTemplatesById =
                        functionApplications
                        |> Seq.map (fun application -> application.FunctionId, application.Template.FunctionId)
                        |> Map.ofSeq

                    let rec cleanupSafe visiting functionId =
                        if Set.contains functionId visiting then
                            true
                        else
                            let bodyFunctionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            match Map.tryFind bodyFunctionId functionsById with
                            | None ->
                                importedFunctions
                                |> List.exists (fun imported ->
                                    imported.FunctionId = functionId
                                    && imported.FailureType.IsNone
                                    && imported.NoAlloc
                                    && not imported.MayPanic
                                    && not imported.MayTrap)
                            | Some function' when function'.FailureType.IsSome -> false
                            | Some function' ->
                                let visiting = Set.add functionId visiting

                                let rec expressionSafe (expression: BoundExpression) =
                                    let many values = values |> List.forall expressionSafe

                                    match expression.Kind with
                                    | BoundPanic
                                    | BoundTrap
                                    | BoundBoxCreate _
                                    | BoundInterfaceCall _
                                    | BoundFail _ -> false
                                    | BoundCall(target, _, _, arguments) ->
                                        many arguments && cleanupSafe visiting target
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _) -> expressionSafe nested
                                    | BoundUnary(BoundNegate, _) -> false
                                    | BoundUnary(_, nested) -> expressionSafe nested
                                    | BoundBinary(left, operation, right) ->
                                        expressionSafe left
                                        && expressionSafe right
                                        && (match operation with
                                            | BoundAdd
                                            | BoundSubtract
                                            | BoundMultiply
                                            | BoundDivide
                                            | BoundRemainder
                                            | BoundListAddReserved -> false
                                            | _ -> true)
                                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                    | BoundFixedArray values -> many values
                                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                    | BoundSumCase(_, _, values) -> many values
                                    | BoundMatch(subject, _, arms, _) ->
                                        expressionSafe subject
                                        && (arms
                                            |> List.forall (fun arm ->
                                                arm.Condition |> Option.forall expressionSafe
                                                && expressionSafe arm.Value))
                                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                                    | BoundAttempt(value, _, _, _, _)
                                    | BoundTryResult(value, _, _, _, _, _, _, _)
                                    | BoundAwait value -> expressionSafe value
                                    | _ -> true

                                let rec statementSafe (statement: BoundStatement) =
                                    match statement with
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionSafe value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionSafe target && expressionSafe value
                                    | BoundIf(condition, yes, no, _) ->
                                        expressionSafe condition
                                        && List.forall statementSafe yes
                                        && List.forall statementSafe no
                                    | BoundWhile(condition, body, _) ->
                                        expressionSafe condition && List.forall statementSafe body
                                    | BoundLoop(body, _)
                                    | BoundBlock(body, _) -> List.forall statementSafe body
                                    | BoundDefer(_, target, _, _) -> cleanupSafe visiting target
                                    | BoundUse(_, _, target, value, _) ->
                                        expressionSafe value && cleanupSafe visiting target
                                    | _ -> true

                                function'.Body.Statements |> List.forall statementSafe

                    let rec bodyExitSafe requireNoPanic requireNoTrap visiting functionId =
                        if Set.contains functionId visiting then
                            true
                        else
                            let bodyFunctionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            match Map.tryFind bodyFunctionId functionsById with
                            | None ->
                                importedFunctions
                                |> List.exists (fun imported ->
                                    imported.FunctionId = functionId
                                    && (not requireNoPanic || not imported.MayPanic)
                                    && (not requireNoTrap || not imported.MayTrap))
                            | Some function' ->
                                let visiting = Set.add functionId visiting

                                let rec expressionSafe (expression: BoundExpression) =
                                    let many values = values |> List.forall expressionSafe

                                    match expression.Kind with
                                    | BoundPanic -> not requireNoPanic
                                    | BoundTrap -> not requireNoTrap
                                    | BoundCall(target, _, _, arguments) ->
                                        many arguments && bodyExitSafe requireNoPanic requireNoTrap visiting target
                                    | BoundInterfaceCall(_, _, slot, _, _, arguments) ->
                                        many arguments
                                        && (semanticInterfaces
                                            |> Seq.collect _.Methods
                                            |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                            |> Option.exists (fun method' ->
                                                (not requireNoPanic || method'.NoPanic)
                                                && (not requireNoTrap || method'.NoTrap)))
                                    | BoundCallableCall(callable, _, _, arguments) ->
                                        many (callable :: arguments)
                                        && (Map.tryFind callable.Type definitionsById
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | CallableType contract ->
                                                    (not requireNoPanic || contract.NoPanic)
                                                    && (not requireNoTrap || contract.NoTrap)
                                                | _ -> false))
                                    | BoundBoxCreate(_, _, arguments)
                                    | BoundSumCase(_, _, arguments)
                                    | BoundFixedArray arguments -> many arguments
                                    | BoundListReserve(receiver, capacity, _) ->
                                        expressionSafe receiver && expressionSafe capacity
                                    | BoundListAdd(_, receiver, value, _, _, _, _) ->
                                        expressionSafe receiver && expressionSafe value
                                    | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                        expressionSafe receiver && expressionSafe index && expressionSafe value
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _)
                                    | BoundFail(_, nested, _, _)
                                    | BoundAttempt(nested, _, _, _, _)
                                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                                    | BoundAwait nested -> expressionSafe nested
                                    | BoundUnary(operation, nested) ->
                                        expressionSafe nested && (not requireNoPanic || operation <> BoundNegate)
                                    | BoundBinary(left, operation, right) ->
                                        expressionSafe left
                                        && expressionSafe right
                                        && (not requireNoPanic
                                            || (operation <> BoundAdd
                                                && operation <> BoundSubtract
                                                && operation <> BoundMultiply
                                                && operation <> BoundDivide
                                                && operation <> BoundRemainder
                                                && operation <> BoundSpanPrefix
                                                && operation <> BoundFixedArrayIndex))
                                        && (not requireNoTrap || operation <> BoundListAddReserved)
                                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                    | BoundMatch(subject, _, arms, _) ->
                                        expressionSafe subject
                                        && (arms
                                            |> List.forall (fun arm ->
                                                arm.Condition |> Option.forall expressionSafe
                                                && expressionSafe arm.Value))
                                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                                    | _ -> true

                                let rec statementSafe =
                                    function
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionSafe value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionSafe target && expressionSafe value
                                    | BoundIf(condition, yes, no, _) ->
                                        expressionSafe condition
                                        && List.forall statementSafe yes
                                        && List.forall statementSafe no
                                    | BoundWhile(condition, body, _) ->
                                        expressionSafe condition && List.forall statementSafe body
                                    | BoundLoop(body, _)
                                    | BoundBlock(body, _) -> List.forall statementSafe body
                                    | BoundDefer(_, target, _, _) -> cleanupSafe visiting target
                                    | BoundUse(_, _, target, value, _) ->
                                        expressionSafe value && cleanupSafe visiting target
                                    | _ -> true

                                function'.Body.Statements |> List.forall statementSafe

                    let drainSafe visiting functionId =
                        bodyExitSafe true true visiting functionId

                    let rec bodyNonBlocking visiting functionId =
                        if Set.contains functionId visiting then
                            true
                        else
                            let bodyFunctionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            match Map.tryFind bodyFunctionId functionsById with
                            | None ->
                                importedFunctions
                                |> List.exists (fun imported ->
                                    imported.FunctionId = functionId && imported.NonBlocking)
                            | Some function' ->
                                let visiting = Set.add functionId visiting

                                let rec expressionSafe (expression: BoundExpression) =
                                    let many values = values |> List.forall expressionSafe

                                    match expression.Kind with
                                    | BoundCall(target, _, _, arguments) ->
                                        many arguments && bodyNonBlocking visiting target
                                    | BoundInterfaceCall(_, _, slot, _, _, arguments) ->
                                        many arguments
                                        && (semanticInterfaces
                                            |> Seq.collect _.Methods
                                            |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                            |> Option.exists _.NonBlocking)
                                    | BoundCallableCall(callable, _, _, arguments) ->
                                        many (callable :: arguments)
                                        && (Map.tryFind callable.Type definitionsById
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | CallableType contract -> contract.NonBlocking
                                                | _ -> false))
                                    | BoundUnary((BoundListDischargeRemaining | BoundSmallListDischargeRemaining | BoundSharedRelease | BoundWeakRelease),
                                                 _) -> false
                                    | BoundUnary(BoundThreadJoin _, _) -> false
                                    | BoundBoxCreate(_, _, arguments)
                                    | BoundSumCase(_, _, arguments)
                                    | BoundFixedArray arguments -> many arguments
                                    | BoundListReserve(receiver, capacity, _) ->
                                        expressionSafe receiver && expressionSafe capacity
                                    | BoundListAdd(_, receiver, value, _, _, _, _) ->
                                        expressionSafe receiver && expressionSafe value
                                    | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                                        expressionSafe receiver && expressionSafe index && expressionSafe value
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundUnary(_, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _)
                                    | BoundFail(_, nested, _, _)
                                    | BoundAttempt(nested, _, _, _, _)
                                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                                    | BoundAwait nested -> expressionSafe nested
                                    | BoundBinary(left, _, right) -> expressionSafe left && expressionSafe right
                                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                    | BoundMatch(subject, _, arms, _) ->
                                        expressionSafe subject
                                        && (arms
                                            |> List.forall (fun arm ->
                                                arm.Condition |> Option.forall expressionSafe
                                                && expressionSafe arm.Value))
                                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                                    | _ -> true

                                let rec statementSafe =
                                    function
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionSafe value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionSafe target && expressionSafe value
                                    | BoundIf(condition, yes, no, _) ->
                                        expressionSafe condition
                                        && List.forall statementSafe yes
                                        && List.forall statementSafe no
                                    | BoundWhile(condition, body, _) ->
                                        expressionSafe condition && List.forall statementSafe body
                                    | BoundLoop(body, _)
                                    | BoundBlock(body, _) -> List.forall statementSafe body
                                    | BoundDefer(_, target, _, _) -> bodyNonBlocking visiting target
                                    | BoundUse(_, _, target, value, _) ->
                                        expressionSafe value && bodyNonBlocking visiting target
                                    | _ -> true

                                function'.Body.Statements |> List.forall statementSafe

                    let rec effectSafe requirePure visiting functionId =
                        if Set.contains functionId visiting then
                            true
                        else
                            let bodyFunctionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            match Map.tryFind bodyFunctionId functionsById with
                            | None ->
                                importedFunctions
                                |> List.exists (fun imported ->
                                    imported.FunctionId = functionId
                                    && imported.NoAlloc
                                    && (not requirePure || imported.Pure))
                            | Some function' ->
                                let visiting = Set.add functionId visiting

                                let rec expressionSafe (expression: BoundExpression) =
                                    let many values = values |> List.forall expressionSafe

                                    match expression.Kind with
                                    | BoundBoxCreate _
                                    | BoundListReserve _
                                    | BoundListAdd _
                                    | BoundSmallListSet _ -> false
                                    | BoundCall(target, _, _, arguments) ->
                                        many arguments && effectSafe requirePure visiting target
                                    | BoundCallableCall(callable, _, _, arguments) ->
                                        many (callable :: arguments)
                                        && not requirePure
                                        && (Map.tryFind callable.Type definitionsById
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | CallableType contract -> contract.NoAlloc
                                                | _ -> false))
                                    | BoundInterfaceCall(_, _, slot, _, _, arguments) ->
                                        many arguments
                                        && (semanticInterfaces
                                            |> Seq.collect _.Methods
                                            |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                            |> Option.exists (fun method' ->
                                                method'.NoAlloc && (not requirePure || method'.Pure)))
                                    | BoundUnary((BoundListDischargeRemaining | BoundSmallListDischargeRemaining | BoundSharedRelease | BoundWeakRelease),
                                                 nested) -> expressionSafe nested && not requirePure
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundUnary(_, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _)
                                    | BoundFail(_, nested, _, _)
                                    | BoundAttempt(nested, _, _, _, _)
                                    | BoundTryResult(nested, _, _, _, _, _, _, _)
                                    | BoundAwait nested -> expressionSafe nested
                                    | BoundBinary(left, _, right) -> expressionSafe left && expressionSafe right
                                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                    | BoundFixedArray values -> many values
                                    | BoundFixedArrayRepeat(value, _) -> expressionSafe value
                                    | BoundSumCase(_, _, values) -> many values
                                    | BoundMatch(subject, _, arms, _) ->
                                        expressionSafe subject
                                        && (arms
                                            |> List.forall (fun arm ->
                                                arm.Condition |> Option.forall expressionSafe
                                                && expressionSafe arm.Value))
                                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                                    | _ -> true

                                let rec statementSafe =
                                    function
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionSafe value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionSafe target && expressionSafe value
                                    | BoundIf(condition, yes, no, _) ->
                                        expressionSafe condition
                                        && List.forall statementSafe yes
                                        && List.forall statementSafe no
                                    | BoundWhile(condition, body, _) ->
                                        expressionSafe condition && List.forall statementSafe body
                                    | BoundLoop(body, _)
                                    | BoundBlock(body, _) -> List.forall statementSafe body
                                    | BoundDefer(_, target, _, _) -> effectSafe requirePure visiting target
                                    | BoundUse(_, _, target, value, _) ->
                                        expressionSafe value && effectSafe requirePure visiting target
                                    | _ -> true

                                function'.Body.Statements |> List.forall statementSafe

                    let exitCeilings =
                        Seq.concat
                            [ headers :> seq<FunctionHeader>
                              collectionCleanupHeaders :> seq<FunctionHeader>
                              syntheticHeaders :> seq<FunctionHeader> ]
                        |> Seq.map (fun header -> header.FunctionId, header)
                        |> Map.ofSeq

                    allBoundFunctions
                    |> Seq.iter (fun function' ->
                        match Map.tryFind function'.FunctionId exitCeilings with
                        | Some header when
                            (header.NoPanic && not (bodyExitSafe true false Set.empty function'.FunctionId))
                            || (header.NoTrap && not (bodyExitSafe false true Set.empty function'.FunctionId))
                            ->
                            errors.Add(
                                diagnostic
                                    "SEM309"
                                    tree
                                    function'.Origin
                                    "function exceeds its no_panic/no_trap effect ceiling"
                            )
                        | _ -> ())

                    allBoundFunctions
                    |> Seq.filter _.IsCleanup
                    |> Seq.filter (fun cleanup -> not (cleanupSafe Set.empty cleanup.FunctionId))
                    |> Seq.iter (fun cleanup ->
                        errors.Add(
                            diagnostic
                                "SEM168"
                                tree
                                cleanup.Origin
                                "@cleanup must be transitively noalloc, no_panic, no_trap, and infallible"
                        ))

                    for conformance in semanticConformances do
                        let interface' = semanticInterfacesById[conformance.InterfaceId]

                        for slot, target in conformance.MethodBindings do
                            match interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot) with
                            | Some method' when
                                functionsById.ContainsKey target
                                && ((method'.Pure && not (effectSafe true Set.empty target))
                                    || (method'.NoAlloc && not (effectSafe false Set.empty target))
                                    || (method'.NonBlocking && not (bodyNonBlocking Set.empty target))
                                    || (method'.NoPanic && not (bodyExitSafe true false Set.empty target))
                                    || (method'.NoTrap && not (bodyExitSafe false true Set.empty target)))
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM191"
                                        tree
                                        functionsById[target].Origin
                                        "interface implementation exceeds its pure/noalloc effect ceiling"
                                )
                            | _ -> ()

                    allBoundFunctions
                    |> Seq.filter (fun function' ->
                        function'.NonBlocking && not (bodyNonBlocking Set.empty function'.FunctionId))
                    |> Seq.iter (fun function' ->
                        errors.Add(
                            diagnostic "SEM300" tree function'.Origin "function exceeds its nonblocking effect ceiling"
                        ))

                    allBoundFunctions
                    |> Seq.collect (fun function' -> function'.Body.Statements |> List.collect statementDeferredTargets)
                    |> Seq.distinct
                    |> Seq.filter (cleanupSafe Set.empty >> not)
                    |> Seq.iter (fun target ->
                        let thunk = functionsById[target]

                        errors.Add(
                            diagnostic
                                "SEM168"
                                tree
                                thunk.Origin
                                "defer action must be transitively noalloc, no_panic, no_trap, and infallible"
                        ))

                    allBoundFunctions
                    |> Seq.collect (fun function' -> function'.Body.Statements |> List.collect statementDrainTargets)
                    |> Seq.distinct
                    |> Seq.filter (drainSafe Set.empty >> not)
                    |> Seq.iter (fun target ->
                        let consumer = functionsById[target]

                        errors.Add(
                            diagnostic
                                "SEM227"
                                tree
                                consumer.Origin
                                "SmallList.Drain consumer must be transitively no_panic, no_trap, and infallible"
                        ))

                    let exactFunction functionId =
                        Map.tryFind functionId applicationTemplatesById
                        |> Option.defaultValue functionId
                        |> fun target -> Map.tryFind target functionsById

                    let interfaceTargets subject interfaceId slot =
                        let targets exact =
                            semanticConformances
                            |> Seq.filter (fun conformance ->
                                conformance.InterfaceId = interfaceId
                                && (not exact || conformance.TargetTypeId = subject))
                            |> Seq.choose (fun conformance ->
                                conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)
                            |> Seq.distinct
                            |> Seq.toList

                        match targets true with
                        | [] -> targets false
                        | exact -> exact

                    let directTakenLocal (value: BoundExpression) =
                        match value with
                        | { Kind = BoundPass(index, Take, true, _, { Kind = BoundLocal local }) } -> Some(index, local)
                        | _ -> None

                    let directDisposition target =
                        match exactFunction target with
                        | Some function' when function'.FailureType.IsSome -> None
                        | Some function' when function'.IsCleanup -> Some(Discharged target)
                        | Some _ -> Some(Committed target)
                        | None ->
                            importedFunctions
                            |> List.tryFind (fun imported -> imported.FunctionId = target)
                            |> Option.bind (fun imported ->
                                if imported.FailureType.IsSome then None
                                elif imported.IsCleanup then Some(Discharged target)
                                else Some(Committed target))

                    let analyzeParameter (function': BoundFunction) (parameter: BoundParameter) =
                        let rec analyzeExpression inFailurePayload (value: BoundExpression) =
                            let many values =
                                values
                                |> List.map (analyzeExpression inFailurePayload)
                                |> List.fold
                                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                        Set.union dispositions nextDispositions,
                                        Set.union dependencies nextDependencies)
                                    (Set.empty, Set.empty)

                            let call target values =
                                let nested = many values

                                values
                                |> List.choose directTakenLocal
                                |> List.filter (snd >> (=) parameter.LocalId)
                                |> List.fold
                                    (fun (dispositions, dependencies) (index, _) ->
                                        match directDisposition target with
                                        | Some disposition -> Set.add disposition dispositions, dependencies
                                        | None -> dispositions, Set.add (target, index) dependencies)
                                    nested

                            match value.Kind with
                            | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                                if inFailurePayload then
                                    Set.singleton Returned, Set.empty
                                else
                                    Set.empty, Set.empty
                            | BoundCall(target, _, _, values) -> call target values
                            | BoundListAdd(_, receiver, added, _, _, _, BoundPropagate _) ->
                                let receiverDispositions, receiverDependencies = analyzeExpression false receiver
                                let addedDispositions, addedDependencies = analyzeExpression true added

                                Set.union receiverDispositions addedDispositions,
                                Set.union receiverDependencies addedDependencies
                            | BoundListAdd(_, receiver, added, _, _, _, BoundCapture) -> many [ receiver; added ]
                            | BoundSmallListSet(receiver, index, added, _, _, _, BoundPropagate _) ->
                                let receiverDispositions, receiverDependencies = analyzeExpression false receiver
                                let indexDispositions, indexDependencies = analyzeExpression false index
                                let addedDispositions, addedDependencies = analyzeExpression true added

                                Set.unionMany [ receiverDispositions; indexDispositions; addedDispositions ],
                                Set.unionMany [ receiverDependencies; indexDependencies; addedDependencies ]
                            | BoundSmallListSet(receiver, index, added, _, _, _, BoundCapture) ->
                                many [ receiver; index; added ]
                            | BoundInterfaceCall(subject, interfaceId, slot, _, _, values) ->
                                interfaceTargets subject interfaceId slot
                                |> List.map (fun target -> call target values)
                                |> List.fold
                                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                        Set.union dispositions nextDispositions,
                                        Set.union dependencies nextDependencies)
                                    (many values)
                            | BoundBoxCreate(_, _, values) ->
                                let dispositions, dependencies = many values

                                values
                                |> List.choose directTakenLocal
                                |> List.filter (snd >> (=) parameter.LocalId)
                                |> List.fold
                                    (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                                    (dispositions, dependencies)
                            | BoundFail(_, nested, _, BoundPropagate _) -> analyzeExpression true nested
                            | BoundFail(_, nested, _, BoundCapture) -> analyzeExpression false nested
                            | BoundTransfer(_, _, nested)
                            | BoundOpaquePack(_, nested)
                            | BoundErasedPack(_, _, nested)
                            | BoundPass(_, _, _, _, nested)
                            | BoundUnary(_, nested)
                            | BoundField(nested, _)
                            | BoundIs(nested, _, _, _) -> analyzeExpression inFailurePayload nested
                            | BoundBinary(left, _, right) -> many [ left; right ]
                            | BoundProduct(_, fields) -> fields |> List.map snd |> many
                            | BoundFixedArray values -> many values
                            | BoundFixedArrayRepeat(value, _) -> analyzeExpression inFailurePayload value
                            | BoundSumCase(_, _, values) -> many values
                            | BoundMatch(subject, _, arms, _) ->
                                subject
                                :: (arms
                                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                                |> many
                            | BoundCatch(value, _, handler, _) -> many [ value; handler ]
                            | BoundTryResult(({ Kind = BoundLocal local } as nested), _, _, _, _, _, _, BoundPropagate _) when
                                local = parameter.LocalId
                                ->
                                let dispositions, dependencies = analyzeExpression inFailurePayload nested
                                Set.add Returned dispositions, dependencies
                            | BoundAttempt(nested, _, _, _, _)
                            | BoundTryResult(nested, _, _, _, _, _, _, _)
                            | BoundAwait nested -> analyzeExpression inFailurePayload nested
                            | _ -> Set.empty, Set.empty

                        let rec statement =
                            function
                            | BoundLocalDeclaration(_, _, value, _)
                            | BoundAssignment(_, value, _)
                            | BoundExpressionStatement(value, _)
                            | BoundReturn(_, value, _) -> analyzeExpression false value
                            | BoundFieldAssignment(target, value, _) ->
                                let firstDispositions, firstDependencies = analyzeExpression false target
                                let secondDispositions, secondDependencies = analyzeExpression false value

                                Set.union firstDispositions secondDispositions,
                                Set.union firstDependencies secondDependencies
                            | BoundIf(condition, yes, no, _) ->
                                sequence (BoundExpressionStatement(condition, condition.Origin) :: yes @ no)
                            | BoundWhile(condition, body, _) ->
                                sequence (BoundExpressionStatement(condition, condition.Origin) :: body)
                            | BoundLoop(body, _)
                            | BoundBlock(body, _) -> sequence body
                            | BoundUse(_, _, target, value, _) ->
                                let dispositions, dependencies = analyzeExpression false value

                                if value.Kind = BoundLocal parameter.LocalId then
                                    Set.add (Discharged target) dispositions, dependencies
                                else
                                    match value.Kind with
                                    | BoundUnary(BoundOwnedArrayFromList,
                                                 { Kind = BoundPass(_, Take, true, _, { Kind = BoundLocal local }) }) when
                                        local = parameter.LocalId
                                        ->
                                        Set.add (Transferred value.Type) dispositions, dependencies
                                    | _ -> dispositions, dependencies
                            | BoundDefer(_, target, captures, _) when
                                captures
                                |> List.exists (fun (local, mode, _, _) -> local = parameter.LocalId && mode = Take)
                                ->
                                Set.singleton (Discharged target), Set.empty
                            | _ -> Set.empty, Set.empty

                        and sequence statements =
                            statements
                            |> List.map statement
                            |> List.fold
                                (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                    Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                (Set.empty, Set.empty)

                        sequence function'.Body.Statements

                    let requiredParameters (function': BoundFunction) =
                        function'.Parameters
                        |> List.mapi (fun index parameter -> index, parameter)
                        |> List.filter (fun (_, parameter) ->
                            function'.FailureType.IsSome
                            && parameter.Mode = Take
                            && not (isDispositionCopy Set.empty parameter.Type))

                    let analyses =
                        allBoundFunctions
                        |> List.collect (fun function' ->
                            requiredParameters function'
                            |> List.map (fun (index, parameter) ->
                                (function'.FunctionId, index), analyzeParameter function' parameter))
                        |> Map.ofList

                    let mutable summaries =
                        importedFunctions
                        |> List.collect (fun imported ->
                            imported.TakeFailureDispositions
                            |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
                        |> List.fold
                            (fun state (key, values) -> Map.add key values state)
                            (analyses |> Map.map (fun _ (dispositions, _) -> dispositions))

                    let mutable changed = true

                    while changed do
                        changed <- false

                        for KeyValue(key, (direct, dependencies)) in analyses do
                            let resolved =
                                dependencies
                                |> Seq.fold
                                    (fun state (target, index) ->
                                        let target =
                                            Map.tryFind target applicationTemplatesById |> Option.defaultValue target

                                        Map.tryFind (target, index) summaries
                                        |> Option.map (Set.union state)
                                        |> Option.defaultValue state)
                                    direct

                            if Map.tryFind key summaries <> Some resolved then
                                summaries <- Map.add key resolved summaries
                                changed <- true

                    let finalizeFunction (function': BoundFunction) =
                        let dispositions =
                            requiredParameters function'
                            |> List.map (fun (index, parameter) ->
                                let key = function'.FunctionId, index

                                let values =
                                    match Map.tryFind key analyses with
                                    | Some(_, dependencies) when
                                        dependencies
                                        |> Set.forall (fun dependency ->
                                            Map.tryFind dependency summaries |> Option.exists (Set.isEmpty >> not))
                                        ->
                                        Map.tryFind key summaries |> Option.defaultValue Set.empty
                                    | _ -> Set.empty

                                if values.IsEmpty then
                                    errors.Add(
                                        diagnostic
                                            "SEM174"
                                            tree
                                            parameter.Origin
                                            $"fallible Take owner '{parameter.Name}' has no verified Returned, Transferred, Discharged, or Committed disposition"
                                    )

                                index, values |> Set.toList)

                        { function' with
                            Pure = function'.Pure || effectSafe true Set.empty function'.FunctionId
                            NoAlloc =
                                function'.NoAlloc
                                || (function'.IsCleanup && cleanupSafe Set.empty function'.FunctionId)
                                || effectSafe false Set.empty function'.FunctionId
                            NonBlocking = function'.NonBlocking || bodyNonBlocking Set.empty function'.FunctionId
                            TakeFailureDispositions = dispositions }

                    let effectFinalizedFunctions = functions |> Seq.map finalizeFunction |> Seq.toList

                    let effectFinalizedFunctionTemplates =
                        functionTemplates
                        |> Seq.map (fun template ->
                            { template with
                                Function = finalizeFunction template.Function })
                        |> Seq.toList

                    for template in effectFinalizedFunctionTemplates do
                        template.GenerativeParameter
                        |> Option.iter (fun marker ->
                            let invalidCarrierDisposition =
                                template.Function.Parameters
                                |> List.tryFindIndex (fun parameter ->
                                    containsSemanticType marker Set.empty parameter.Type)
                                |> Option.bind (fun index ->
                                    template.Function.TakeFailureDispositions |> List.tryFind (fst >> (=) index))
                                |> Option.exists (fun (_, dispositions) ->
                                    dispositions
                                    |> List.exists (function
                                        | Discharged _
                                        | Committed _ -> false
                                        | Returned
                                        | Transferred _ -> true))

                            if invalidCarrierDisposition then
                                errors.Add(
                                    diagnostic
                                        "SEM309"
                                        tree
                                        template.Function.Origin
                                        "generative callback ownership cannot escape on typed failure"
                                ))

                    let fieldNames: Map<FieldId, string> =
                        definitionsById
                        |> Map.values
                        |> Seq.collect (fun (definition: SemanticTypeDefinition) ->
                            definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> Seq.map (fun (field: SemanticField) -> field.FieldId, field.Name)
                        |> Map.ofSeq

                    let inferAccessSummary (function': BoundFunction) =
                        let offset = if function'.HasReceiver then 1 else 0

                        let roots =
                            function'.Parameters
                            |> List.indexed
                            |> List.map (fun (index, parameter) ->
                                parameter.LocalId,
                                { Root =
                                    if function'.HasReceiver && index = 0 then
                                        ReceiverRoot
                                    else
                                        ParameterRoot(index - offset)
                                  Path = [] })
                            |> Map.ofList

                        let rec place (expression: BoundExpression) =
                            match expression.Kind with
                            | BoundLocal local -> Map.tryFind local roots
                            | BoundField(parent, field) ->
                                Option.map2
                                    (fun parent name ->
                                        { parent with
                                            Path = parent.Path @ [ name ] })
                                    (place parent)
                                    (Map.tryFind field fieldNames)
                            | BoundPass(_, _, _, _, nested)
                            | BoundTransfer(_, _, nested) -> place nested
                            | _ -> None

                        let accesses = ResizeArray<BoundaryAccess>()

                        let normalize target =
                            let rootType =
                                match target.Root with
                                | ReceiverRoot when function'.HasReceiver ->
                                    function'.Parameters |> List.tryHead |> Option.map _.Type
                                | ParameterRoot index when index >= 0 ->
                                    function'.Parameters |> List.tryItem (index + offset) |> Option.map _.Type
                                | _ -> None

                            let rec visiblePath typeId accepted remaining =
                                match remaining, Map.tryFind typeId definitionsById with
                                | [], _ -> accepted
                                | _, Some { Kind = OpaqueType _ } -> accepted
                                | name :: rest, Some definition ->
                                    definition.Fields
                                    |> List.tryFind (fun field -> field.Name = name)
                                    |> Option.map (fun field -> visiblePath field.Type (accepted @ [ name ]) rest)
                                    |> Option.defaultValue accepted
                                | _ -> accepted

                            { target with
                                Path =
                                    rootType
                                    |> Option.map (fun typeId -> visiblePath typeId [] target.Path)
                                    |> Option.defaultValue target.Path }

                        function'.Parameters
                        |> List.indexed
                        |> List.iter (fun (index, parameter) ->
                            if parameter.Mode = Take then
                                accesses.Add
                                    { AccessKind = AccessTake
                                      Target =
                                        normalize
                                            { Root =
                                                if function'.HasReceiver && index = 0 then
                                                    ReceiverRoot
                                                else
                                                    ParameterRoot(index - offset)
                                              Path = [] } })

                        let add kind expression =
                            place expression
                            |> Option.iter (fun target ->
                                let mode =
                                    match target.Root with
                                    | ReceiverRoot when function'.HasReceiver ->
                                        function'.Parameters |> List.tryHead |> Option.map _.Mode
                                    | ParameterRoot index when index >= 0 ->
                                        function'.Parameters |> List.tryItem (index + offset) |> Option.map _.Mode
                                    | _ -> None

                                let kind =
                                    match mode, kind with
                                    | Some Look, _ -> AccessLook
                                    | Some Change, (AccessTake | AccessInvalidate) -> AccessChange
                                    | _ -> kind

                                accesses.Add
                                    { AccessKind = kind
                                      Target = normalize target })

                        let rec expression (value: BoundExpression) =
                            let many values = values |> List.iter expression

                            match value.Kind with
                            | BoundLocal _
                            | BoundField _ -> add AccessLook value
                            | BoundTransfer(true, _, nested) -> add AccessTake nested
                            | BoundTransfer(false, _, nested) -> expression nested
                            | BoundPass(_, mode, _, _, nested) ->
                                match mode with
                                | Look -> add AccessLook nested
                                | Change -> add AccessChange nested
                                | Take -> add AccessTake nested
                            | BoundCall(_, _, _, values)
                            | BoundInterfaceCall(_, _, _, _, _, values)
                            | BoundBoxCreate(_, _, values)
                            | BoundSumCase(_, _, values)
                            | BoundFixedArray values -> many values
                            | BoundClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expression)
                            | BoundListReserve(left, right, _)
                            | BoundBinary(left, _, right)
                            | BoundCatch(left, _, right, _) -> many [ left; right ]
                            | BoundListAdd(_, receiver, item, _, _, _, _) ->
                                add AccessChange receiver
                                expression item
                            | BoundSmallListSet(receiver, index, item, _, _, _, _) ->
                                add AccessChange receiver
                                many [ index; item ]
                            | BoundOpaquePack(_, nested)
                            | BoundErasedPack(_, _, nested)
                            | BoundUnary(_, nested)
                            | BoundIs(nested, _, _, _)
                            | BoundFail(_, nested, _, _)
                            | BoundAttempt(nested, _, _, _, _)
                            | BoundTryResult(nested, _, _, _, _, _, _, _)
                            | BoundAwait nested -> expression nested
                            | BoundProduct(_, fields) -> fields |> List.iter (snd >> expression)
                            | BoundFixedArrayRepeat(nested, _) -> expression nested
                            | BoundMatch(subject, _, arms, _) ->
                                expression subject

                                arms
                                |> List.iter (fun arm ->
                                    arm.Condition |> Option.iter expression
                                    expression arm.Value)
                            | _ -> ()

                        let rec statement =
                            function
                            | BoundLocalDeclaration(_, _, value, _)
                            | BoundExpressionStatement(value, _)
                            | BoundReturn(_, value, _)
                            | BoundUse(_, _, _, value, _) -> expression value
                            | BoundAssignment(local, value, _) ->
                                Map.tryFind local roots
                                |> Option.iter (fun target ->
                                    accesses.Add
                                        { AccessKind = AccessChange
                                          Target = normalize target })

                                expression value
                            | BoundFieldAssignment(target, value, _) ->
                                add AccessChange target
                                expression value
                            | BoundIf(condition, yes, no, _) ->
                                expression condition
                                (yes @ no) |> List.iter statement
                            | BoundWhile(condition, body, _) ->
                                expression condition
                                body |> List.iter statement
                            | BoundLoop(body, _)
                            | BoundAwaitFor(body, _)
                            | BoundBlock(body, _) -> body |> List.iter statement
                            | BoundDefer(_, _, captures, _) ->
                                captures
                                |> List.iter (fun (local, mode, _, _) ->
                                    Map.tryFind local roots
                                    |> Option.iter (fun target ->
                                        accesses.Add
                                            { AccessKind =
                                                match mode with
                                                | Look -> AccessLook
                                                | Change -> AccessChange
                                                | Take -> AccessTake
                                              Target = normalize target }))
                            | _ -> ()

                        function'.Body.Statements |> List.iter statement
                        let inferred = accesses |> Seq.toList |> AccessSummary.create

                        if
                            function'.AccessSummary <> AccessSummary.independent
                            && not (AccessSummary.refines function'.AccessSummary inferred)
                        then
                            errors.Add(
                                diagnostic
                                    "SEM201"
                                    tree
                                    function'.Origin
                                    $"declared access summary for '{function'.Name}' does not cover its body"
                            )

                        { function' with
                            AccessSummary =
                                if function'.AccessSummary = AccessSummary.independent then
                                    inferred
                                else
                                    function'.AccessSummary }

                    let accessFinalizedFunctions =
                        effectFinalizedFunctions |> List.map inferAccessSummary

                    let accessFinalizedFunctionTemplates =
                        effectFinalizedFunctionTemplates
                        |> List.map (fun template ->
                            { template with
                                Function = inferAccessSummary template.Function })

                    let executionHeaders =
                        Seq.concat
                            [ headers :> seq<FunctionHeader>
                              collectionCleanupHeaders :> seq<FunctionHeader>
                              syntheticHeaders :> seq<FunctionHeader> ]
                        |> Seq.map (fun header -> header.FunctionId, header.ExecutionCeiling)
                        |> Map.ofSeq

                    let rec expressionCalls (expression: BoundExpression) =
                        let many values = values |> List.collect expressionCalls

                        match expression.Kind with
                        | BoundCall(target, _, _, values) -> target :: many values
                        | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                        | BoundInterfaceCall(_, _, target, _, _, values) -> target :: many values
                        | BoundBoxCreate(_, _, values)
                        | BoundSumCase(_, _, values)
                        | BoundFixedArray values -> many values
                        | BoundListReserve(left, right, _)
                        | BoundBinary(left, _, right)
                        | BoundCatch(left, _, right, _) -> many [ left; right ]
                        | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                        | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
                        | BoundTransfer(_, _, value)
                        | BoundPass(_, _, _, _, value)
                        | BoundOpaquePack(_, value)
                        | BoundErasedPack(_, _, value)
                        | BoundUnary(_, value)
                        | BoundField(value, _)
                        | BoundIs(value, _, _, _)
                        | BoundFail(_, value, _, _)
                        | BoundAttempt(value, _, _, _, _)
                        | BoundTryResult(value, _, _, _, _, _, _, _)
                        | BoundAwait value -> expressionCalls value
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionCalls)
                        | BoundFixedArrayRepeat(value, _) -> expressionCalls value
                        | BoundMatch(subject, _, arms, _) ->
                            expressionCalls subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.toList |> List.collect expressionCalls)
                                   @ expressionCalls arm.Value))
                        | _ -> []

                    let rec statementCalls statement =
                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _)
                        | BoundUse(_, _, _, value, _) -> expressionCalls value
                        | BoundFieldAssignment(left, right, _) -> expressionCalls left @ expressionCalls right
                        | BoundIf(condition, yes, no, _) ->
                            expressionCalls condition @ ((yes @ no) |> List.collect statementCalls)
                        | BoundWhile(condition, body, _) ->
                            expressionCalls condition @ (body |> List.collect statementCalls)
                        | BoundLoop(body, _)
                        | BoundAwaitFor(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementCalls
                        | BoundDefer(_, target, _, _) -> [ target ]
                        | _ -> []

                    let rec statementCallableExecution statement =
                        let many statements =
                            statements
                            |> List.fold
                                (fun execution statement ->
                                    Execution.join execution (statementCallableExecution statement))
                                Direct

                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _)
                        | BoundUse(_, _, _, value, _) -> expressionCallableExecution value
                        | BoundFieldAssignment(left, right, _) ->
                            Execution.join (expressionCallableExecution left) (expressionCallableExecution right)
                        | BoundIf(condition, yes, no, _) ->
                            Execution.join (expressionCallableExecution condition) (many (yes @ no))
                        | BoundWhile(condition, body, _) ->
                            Execution.join (expressionCallableExecution condition) (many body)
                        | BoundLoop(body, _)
                        | BoundAwaitFor(body, _)
                        | BoundBlock(body, _) -> many body
                        | _ -> Direct

                    let externalExecutions = Dictionary<FunctionId, ExecutionKind>()

                    importedFunctions
                    |> List.iter (fun function' ->
                        externalExecutions[function'.FunctionId] <- function'.ActualExecution)

                    importedTemplates
                    |> List.iter (fun template ->
                        externalExecutions[template.Function.FunctionId] <- template.Function.ActualExecution)

                    semanticInterfaces
                    |> Seq.collect _.Methods
                    |> Seq.iter (fun method' -> externalExecutions[method'.FunctionId] <- method'.Execution)

                    let allEffectFinalized =
                        accessFinalizedFunctions
                        @ (accessFinalizedFunctionTemplates |> List.map _.Function)

                    let equations =
                        (allEffectFinalized
                         |> List.map (fun function' ->
                             { FunctionId = function'.FunctionId
                               Ceiling =
                                 Map.tryFind function'.FunctionId executionHeaders
                                 |> Option.defaultValue Inferred
                               Calls = function'.Body.Statements |> List.collect statementCalls |> List.distinct
                               Intrinsic =
                                 function'.Body.Statements
                                 |> List.fold
                                     (fun execution statement ->
                                         Execution.join execution (statementCallableExecution statement))
                                     (function'.CompilerPrimitive
                                      |> Option.map CompilerPrimitive.execution
                                      |> Option.defaultValue Direct) }))
                        @ (functionApplications
                           |> Seq.map (fun application ->
                               { FunctionId = application.FunctionId
                                 Ceiling = Inferred
                                 Calls = [ application.Template.FunctionId ]
                                 Intrinsic = Direct })
                           |> Seq.toList)

                    let inferredExecutions =
                        Execution.infer externalExecutions equations
                        |> List.map (fun (functionId, actual, ceiling) -> functionId, (actual, ceiling))
                        |> Map.ofList

                    let withExecution (function': BoundFunction) =
                        let actual, ceiling =
                            Map.tryFind function'.FunctionId inferredExecutions
                            |> Option.defaultValue (Direct, Inferred)

                        if not (Execution.satisfies ceiling actual) then
                            errors.Add(
                                diagnostic
                                    "SEM229"
                                    tree
                                    function'.Origin
                                    $"function execution {actual} does not satisfy its {ceiling} ceiling"
                            )

                        if ceiling = AdmitsSelectable && actual = Selectable then
                            errors.Add(
                                diagnostic
                                    "SEM310"
                                    tree
                                    function'.Origin
                                    "body-bearing functions infer selectable execution; remove redundant 'suspends'"
                            )

                        { function' with
                            ActualExecution = actual
                            PublishedExecution = Execution.published ceiling actual }

                    let finalizedFunctions = accessFinalizedFunctions |> List.map withExecution

                    let finalizedFunctionTemplates =
                        accessFinalizedFunctionTemplates
                        |> List.map (fun template ->
                            { template with
                                Function = withExecution template.Function })

                    let templateExecutions =
                        finalizedFunctionTemplates
                        |> List.map (fun template -> template.Function.FunctionId, template.Function)
                        |> Map.ofList

                    let publishedExecutions =
                        Seq.concat
                            [ finalizedFunctions
                              |> Seq.map (fun function' -> function'.FunctionId, function'.PublishedExecution)
                              finalizedFunctionTemplates
                              |> Seq.map (fun template ->
                                  template.Function.FunctionId, template.Function.PublishedExecution)
                              importedFunctions
                              |> Seq.map (fun function' -> function'.FunctionId, function'.Execution)
                              functionApplications
                              |> Seq.map (fun application ->
                                  application.FunctionId,
                                  (Map.tryFind application.Template.FunctionId templateExecutions
                                   |> Option.map _.PublishedExecution
                                   |> Option.defaultWith (fun () ->
                                       match application.Template.ExecutionCeiling with
                                       | Inferred -> Direct
                                       | AdmitsSelectable -> Selectable
                                       | RequiresSuspending -> Suspending)))
                              semanticInterfaces
                              |> Seq.collect _.Methods
                              |> Seq.map (fun method' -> method'.FunctionId, method'.Execution) ]
                        |> Map.ofSeq

                    let executionName target =
                        Map.tryFind target functionsById
                        |> Option.map _.Name
                        |> Option.orElseWith (fun () ->
                            importedFunctions
                            |> List.tryFind (fun function' -> function'.FunctionId = target)
                            |> Option.map _.Name)
                        |> Option.orElseWith (fun () ->
                            semanticInterfaces
                            |> Seq.collect _.Methods
                            |> Seq.tryFind (fun method' -> method'.FunctionId = target)
                            |> Option.map _.Name)
                        |> Option.defaultValue $"function#{FunctionId.value target}"

                    for conformance in semanticConformances do
                        let interface' = semanticInterfacesById[conformance.InterfaceId]

                        for slot, target in conformance.MethodBindings do
                            match interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot) with
                            | Some method' ->
                                let actual = Map.tryFind target publishedExecutions |> Option.defaultValue Direct

                                if method'.Execution <> Selectable && actual <> method'.Execution then
                                    errors.Add(
                                        diagnostic
                                            "SEM233"
                                            tree
                                            (Map.tryFind target functionsById
                                             |> Option.map _.Origin
                                             |> Option.defaultValue (TextRange.create 0 0))
                                            $"interface member '{method'.Name}' requires {method'.Execution} execution but implementation publishes {actual}"
                                    )
                            | None -> ()

                    let rec validateAwaitExpression awaitFor awaited (expression: BoundExpression) =
                        let many values =
                            values |> List.iter (validateAwaitExpression awaitFor false)

                        let validateCall target =
                            let execution = Map.tryFind target publishedExecutions |> Option.defaultValue Direct
                            let loopAwait = awaitFor && executionName target = "Next"
                            let selectedAwait = awaited || loopAwait

                            if execution <> Direct && not selectedAwait then
                                errors.Add(
                                    diagnostic
                                        "SEM230"
                                        tree
                                        expression.Origin
                                        $"call to '{executionName target}' has {execution} execution and requires source await"
                                )
                            elif execution = Direct && awaited && not loopAwait then
                                errors.Add(
                                    diagnostic
                                        "SEM231"
                                        tree
                                        expression.Origin
                                        $"call to '{executionName target}' is Direct and cannot suspend"
                                )

                        match expression.Kind with
                        | BoundAwait value ->
                            match value.Kind with
                            | BoundCall _
                            | BoundCallableCall _
                            | BoundInterfaceCall _ -> validateAwaitExpression awaitFor true value
                            | _ ->
                                errors.Add(
                                    diagnostic
                                        "SEM232"
                                        tree
                                        expression.Origin
                                        "await requires one selected callable operation"
                                )

                                validateAwaitExpression awaitFor false value
                        | BoundCall(target, _, _, values) ->
                            validateCall target
                            many values
                        | BoundCallableCall(callable, _, _, values) ->
                            let execution =
                                Map.tryFind callable.Type definitionsById
                                |> Option.bind (fun definition ->
                                    match definition.Kind with
                                    | CallableType contract -> Some contract.Execution
                                    | _ -> None)
                                |> Option.defaultValue Direct

                            if execution <> Direct && not awaited then
                                errors.Add(
                                    diagnostic
                                        "SEM230"
                                        tree
                                        expression.Origin
                                        $"callable has {execution} execution and requires source await"
                                )
                            elif execution = Direct && awaited then
                                errors.Add(diagnostic "SEM231" tree expression.Origin "Direct callable cannot suspend")

                            validateAwaitExpression awaitFor false callable
                            many values
                        | BoundInterfaceCall(_, _, target, _, _, values) ->
                            validateCall target
                            many values
                        | BoundBoxCreate(_, _, values)
                        | BoundSumCase(_, _, values)
                        | BoundFixedArray values -> many values
                        | BoundListReserve(left, right, _)
                        | BoundBinary(left, _, right)
                        | BoundCatch(left, _, right, _) -> many [ left; right ]
                        | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
                        | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
                        | BoundTransfer(_, _, value)
                        | BoundPass(_, _, _, _, value)
                        | BoundOpaquePack(_, value)
                        | BoundErasedPack(_, _, value)
                        | BoundUnary(_, value)
                        | BoundField(value, _)
                        | BoundIs(value, _, _, _)
                        | BoundFail(_, value, _, _)
                        | BoundAttempt(value, _, _, _, _)
                        | BoundTryResult(value, _, _, _, _, _, _, _) -> validateAwaitExpression awaitFor false value
                        | BoundProduct(_, fields) -> fields |> List.iter (snd >> validateAwaitExpression awaitFor false)
                        | BoundFixedArrayRepeat(value, _) -> validateAwaitExpression awaitFor false value
                        | BoundMatch(subject, _, arms, _) ->
                            validateAwaitExpression awaitFor false subject

                            arms
                            |> List.iter (fun arm ->
                                arm.Condition |> Option.iter (validateAwaitExpression awaitFor false)
                                validateAwaitExpression awaitFor false arm.Value)
                        | _ -> ()

                    let rec validateAwaitStatement awaitFor statement =
                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _)
                        | BoundUse(_, _, _, value, _) -> validateAwaitExpression awaitFor false value
                        | BoundFieldAssignment(left, right, _) ->
                            validateAwaitExpression awaitFor false left
                            validateAwaitExpression awaitFor false right
                        | BoundIf(condition, yes, no, _) ->
                            validateAwaitExpression awaitFor false condition
                            (yes @ no) |> List.iter (validateAwaitStatement awaitFor)
                        | BoundWhile(condition, body, _) ->
                            validateAwaitExpression awaitFor false condition
                            body |> List.iter (validateAwaitStatement awaitFor)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.iter (validateAwaitStatement awaitFor)
                        | BoundAwaitFor(body, _) -> body |> List.iter (validateAwaitStatement true)
                        | _ -> ()

                    finalizedFunctions
                    |> List.iter (fun function' ->
                        function'.Body.Statements |> List.iter (validateAwaitStatement false))

                    finalizedFunctionTemplates
                    |> List.iter (fun template ->
                        template.Function.Body.Statements |> List.iter (validateAwaitStatement false))

                    let dispositionRows
                        (functionId: FunctionId)
                        (parameterModes: PassingMode list)
                        (parameterTypes: TypeId list)
                        (failureType: TypeId option)
                        =
                        if failureType.IsSome then
                            List.zip parameterModes parameterTypes
                            |> List.indexed
                            |> List.choose (fun (index, (mode, typeId)) ->
                                if mode = Take && not (isDispositionCopy Set.empty typeId) then
                                    Map.tryFind (functionId, index) summaries
                                    |> Option.map (Set.toList >> fun values -> index, values)
                                else
                                    None)
                        else
                            []

                    let finalizedInterfaces =
                        semanticInterfaces
                        |> Seq.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        let implementations =
                                            semanticConformances
                                            |> Seq.choose (fun conformance ->
                                                if conformance.InterfaceId = interface'.InterfaceId then
                                                    conformance.MethodBindings
                                                    |> List.tryFind (fst >> (=) method'.FunctionId)
                                                    |> Option.map snd
                                                else
                                                    None)
                                            |> Seq.distinct
                                            |> Seq.toList

                                        let candidates =
                                            implementations
                                            |> List.map (fun target ->
                                                dispositionRows
                                                    target
                                                    method'.ParameterModes
                                                    method'.ParameterTypes
                                                    method'.FailureType)
                                            |> List.distinct

                                        let dispositions =
                                            if not method'.TakeFailureDispositions.IsEmpty then
                                                method'.TakeFailureDispositions
                                            else
                                                match candidates with
                                                | [ values ] -> values
                                                | _ -> []

                                        if
                                            (method'.FailureType.IsSome
                                             && List.zip method'.ParameterModes method'.ParameterTypes
                                                |> List.exists (fun (mode, typeId) ->
                                                    mode = Take && not (isDispositionCopy Set.empty typeId)))
                                            && (dispositions.IsEmpty || candidates |> List.exists ((<>) dispositions))
                                        then
                                            errors.Add(
                                                diagnostic
                                                    "SEM174"
                                                    tree
                                                    (TextRange.create 0 0)
                                                    $"fallible Take interface method '{method'.Name}' has no single verified disposition"
                                            )

                                        { method' with
                                            TakeFailureDispositions = dispositions }) })
                        |> Seq.toList

                    for draft in opaqueDrafts.Values do
                        if draft.ImplementerTypeId.IsNone then
                            errors.Add(
                                diagnostic
                                    "SEM186"
                                    tree
                                    draft.Interface.Origin
                                    "opaque return has no verified concrete implementer"
                            )

                    if errors.Count > 0 then
                        Error(errors |> Seq.toList)
                    else
                        let bound =
                            { ModuleId = moduleId
                              Context = currentContext
                              Name = moduleName
                              FileId = tree.FileId
                              CExports =
                                finalizedFunctions
                                |> List.choose (fun function' ->
                                    if function'.CExported then
                                        Some(function'.FunctionId, function'.Name)
                                    else
                                        None)
                              NativeDependencies = moduleLink |> Option.toList
                              UnsafeOperations = unsafeOperations |> Seq.toList
                              Types =
                                (ordinaryTypes
                                 |> List.filter (fun definition -> not (applicationsById.ContainsKey definition.TypeId)))
                                @ erasedDefinitions
                                @ (syntheticTypes |> Seq.toList)
                                @ (foreignFunctionTypes |> Seq.toList)
                                @ (callableTypes |> Seq.toList)
                              TypeTemplates = templates @ (syntheticTypeTemplates |> Seq.toList)
                              TypeApplications =
                                applications
                                |> Seq.map (fun application ->
                                    { TypeId = application.TypeId
                                      TemplateTypeId = applicationTemplateId application.Template
                                      Arguments = application.Arguments
                                      FieldIds = application.FieldIds
                                      CaseIds = application.CaseIds
                                      Concrete =
                                        application.ImportedConcrete
                                        |> Option.defaultWith (fun () -> isConcrete Set.empty application.TypeId) })
                                |> Seq.toList
                              TypeConstructors = constructors |> Seq.toList
                              TypeAliases = importedTypeAliases @ localAliases
                              FixedArrays = fixedArrays |> Seq.toList
                              Functions = finalizedFunctions
                              FunctionTemplates = finalizedFunctionTemplates
                              FunctionApplications =
                                (functionApplications
                                 |> Seq.map (fun application ->
                                     { FunctionId = application.FunctionId
                                       BodyId = application.BodyId
                                       TemplateFunctionId = application.Template.FunctionId
                                       Arguments = application.Arguments
                                       GenerativeDomain = application.GenerativeDomain
                                       LocalIds = application.LocalIds
                                       Concrete =
                                         application.Arguments |> List.forall (isClosedGenericArgument Set.empty) })
                                 |> Seq.toList)
                                @ (interfaceFunctionApplications
                                   |> Seq.map (fun application ->
                                       { application with
                                           Concrete =
                                               application.Arguments |> List.forall (isClosedGenericArgument Set.empty) })
                                   |> Seq.toList)
                              ImportedFunctions = importedFunctions
                              ImportedFunctionTemplates = importedTemplates |> List.map _.Function
                              Interfaces = finalizedInterfaces
                              Conformances = semanticConformances |> Seq.toList
                              OpaqueInterfaces =
                                opaqueDrafts.Values
                                |> Seq.choose (fun draft ->
                                    match draft.FunctionId, draft.ImplementerTypeId with
                                    | Some functionId, Some implementer ->
                                        Some
                                            { TypeId = draft.TypeId
                                              FunctionId = functionId
                                              InterfaceId = draft.Interface.InterfaceId
                                              InterfaceArguments = draft.InterfaceArguments
                                              ImplementerTypeId = implementer }
                                    | _ -> None)
                                |> Seq.toList
                              ErasedInterfaces =
                                erasedDrafts.Values
                                |> Seq.map (fun draft ->
                                    { TypeId = draft.TypeId
                                      InterfaceId = draft.Interface.InterfaceId
                                      InterfaceArguments = draft.InterfaceArguments })
                                |> Seq.toList
                              CanonicalFixCandidates = canonicalFixCandidates |> Seq.toList }

                        let recursionDiagnostics =
                            (Concurrency.analyze bound).Findings
                            |> List.choose (fun finding ->
                                if finding.Classification = DefiniteRecursion then
                                    Some(
                                        diagnostic
                                            "SEM305"
                                            tree
                                            finding.Origin
                                            "definite recursive acquisition of the same non-reentrant lock"
                                    )
                                else
                                    None)
                            |> List.distinct

                        if recursionDiagnostics.IsEmpty then
                            Ok bound
                        else
                            Error recursionDiagnostics

    let bindModule context tree =
        bindModuleCore [] [] [] [] [] [] [] [] [] [] "" None None context tree

    let bindFfiModule package authority context tree =
        bindModuleCore [] [] [] [] [] [] [] [] [] [] package (Some authority) None context tree

    let bindPackageModule rawFfiPackage rawFfiAuthority trustedAuthority context tree =
        bindModuleCore [] [] [] [] [] [] [] [] [] [] rawFfiPackage rawFfiAuthority trustedAuthority context tree

    let bindModuleWithImports
        importedTypes
        importedTypeTemplates
        importedTypeApplications
        importedTypeConstructors
        importedTypeAliases
        importedFixedArrays
        importedFunctions
        importedTemplates
        importedInterfaces
        importedConformances
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        context
        tree
        =
        bindModuleCore
            importedTypes
            importedTypeTemplates
            importedTypeApplications
            importedTypeConstructors
            importedTypeAliases
            importedFixedArrays
            importedFunctions
            importedTemplates
            importedInterfaces
            importedConformances
            rawFfiPackage
            rawFfiAuthority
            trustedAuthority
            context
            tree
