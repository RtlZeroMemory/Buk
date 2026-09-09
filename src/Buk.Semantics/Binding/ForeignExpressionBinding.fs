// What this file is:
// ForeignExpressionBinding owns reasoned unsafe source admission and evidence facts.
// What it does:
// Admits an operation under the active reason and constructs raw reconstruction
// proof-site evidence from the enclosing declaration and source range. Prepares
// unary/binary pointer and reconstruction contracts, checks unsafe block reasons,
// builds static initialization/null values
// and raw-to-view operations, and checks unsafe callable/C callback admission.
// Why and how:
// The driver retains each receiver road's evaluation, result-type demand and
// unsafe-admission order. These helpers grant no authority and perform no binding;
// reconstruction assertions retain the existing unsafe-declaration restriction.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ForeignExpressionBinding =
    open BindingModel

    let unsafeReason tree (reason: Token) =
        let text = reason.Text.Trim('"')

        Ffi.unsafeReason true text
        |> Result.map (fun _ -> text)
        |> Result.mapError (diagnostic "SEM241" tree reason.Range)

    let unsafeOperation tree range declarationName category activeReason =
        match activeReason with
        | None ->
            Error(
                diagnostic
                    "SEM257"
                    tree
                    range
                    $"unsafe operation '{Ffi.unsafeCategoryName category}' requires a reasoned unsafe block"
            )
        | Some reason ->
            Ok
                { Category = category
                  Reason = reason
                  EnclosingDeclaration = declarationName
                  Authority = None
                  Origin = range }

    // Construct only after the driver records the admitted reconstruction site.
    let reconstructionEvidence (tree: SyntaxTree) (header: FunctionHeader) range reason =
        { Site =
            UnsafeSiteId.create
                (tree.ModulePath |> List.map _.Text |> String.concat ".")
                header.Name
                RawViewReconstruction
                range
          Reason = reason
          AssertedProofClasses =
            if
                header.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "unsafe")
            then
                Set.ofList [ ProvenanceProof; AlignmentProof; ExtentProof; InitializationProof ]
            else
                Set.empty }

    // Reject initialization-state pointers before resolving the target pointee.
    let reinterpretPointer tree range (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = RawPointerType((OutValue | OutPointer | Uninitialized), _) } ->
            Error(diagnostic "SEM258" tree range "initialization-state pointers cannot be reinterpreted")
        | Some { Kind = RawPointerType(kind, _) } -> Ok kind
        | _ -> Error(diagnostic "SEM258" tree range "Reinterpret requires a raw pointer")

    // These source forms retain their different declaration demand routes.
    type ReinterpretTarget =
        | NamedPointee of Token
        | AssociatedPointee of TypeSyntax

    let reinterpretTarget tree (targetType: BracketItemSyntax) =
        match targetType.Tokens with
        | [ name ] when name.Kind = Identifier -> Ok(NamedPointee name)
        | [ name; dot; associated ] when name.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier ->
            Ok(
                AssociatedPointee
                    { Boundary = NamedTypeSyntax
                      Name = Some name
                      Arguments = []
                      Associated = Some associated
                      FixedArray = None
                      Range = targetType.Range }
            )
        | _ -> Error(diagnostic "SEM259" tree targetType.Range "Reinterpret target must be a named pointee type")

    let reinterpretTemplate tree range kind =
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
        | Some template -> Ok template
        | None -> Error(diagnostic "SEM258" tree range "initialization-state pointers cannot be reinterpreted")

    let nullablePointer tree range (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = RawPointerType(ReadPointer, payload) } -> Ok(BuiltinNullablePtr, payload)
        | Some { Kind = RawPointerType(MutablePointer, payload) } -> Ok(BuiltinNullableMutPtr, payload)
        | _ -> Error(diagnostic "SEM258" tree range "Nullable requires a non-null raw pointer")

    let requireNullablePointer tree range (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = RawPointerType((NullableReadPointer | NullableMutablePointer), _) } -> Ok()
        | _ -> Error(diagnostic "SEM258" tree range "IsNotNull requires a nullable raw pointer")

    // Admission precedes unsafe evidence. The returned mutability selects the
    // matching view/span operation and template; readable pointers never upgrade.
    let viewReconstruction tree range typeName (definition: SemanticTypeDefinition option) =
        match typeName, definition with
        | name, Some { Kind = RawPointerType(ReadPointer, payload) } when
            name = BuiltinTypeIdentity.name BuiltinTypeIdentity.View
            ->
            Ok(false, payload)
        | name, Some { Kind = RawPointerType(MutablePointer, payload) } when
            name = BuiltinTypeIdentity.name BuiltinTypeIdentity.MutView
            ->
            Ok(true, payload)
        | _ -> Error(diagnostic "SEM312" tree range $"{typeName}.FromRaw requires its matching typed raw pointer")

    let spanReconstruction tree range typeName (definition: SemanticTypeDefinition option) =
        match typeName, definition with
        | name, Some { Kind = RawPointerType(ReadPointer, payload) } when
            name = BuiltinTypeIdentity.name BuiltinTypeIdentity.Span
            ->
            Ok(false, payload)
        | name, Some { Kind = RawPointerType(MutablePointer, payload) } when
            name = BuiltinTypeIdentity.name BuiltinTypeIdentity.MutableSpan
            ->
            Ok(true, payload)
        | _ ->
            Error(
                diagnostic
                    "SEM312"
                    tree
                    range
                    $"{typeName}.FromRaw requires its matching typed raw pointer and usize count"
            )

    let viewFromRaw mutableView range evidence pointer resultType =
        { Kind =
            BoundUnary(
                (if mutableView then
                     BoundMutViewFromRaw evidence
                 else
                     BoundViewFromRaw evidence),
                pointer
            )
          Type = resultType
          Origin = range }

    let spanFromRaw mutableSpan range evidence pointer count resultType =
        { Kind =
            BoundBinary(
                pointer,
                (if mutableSpan then
                     BoundMutableSpanFromRaw evidence
                 else
                     BoundSpanFromRaw evidence),
                count
            )
          Type = resultType
          Origin = range }

    let trustedUtf8 tree range byteType (definition: SemanticTypeDefinition option) =
        match definition with
        | Some { Kind = SpanType payload } when payload = byteType -> Ok()
        | _ -> Error(diagnostic "SEM205" tree range "StringView.FromTrustedUtf8 requires Span[u8]")

    type PointerUnaryContract =
        { Operation: BoundUnaryOperator
          Category: UnsafeCategory
          PayloadType: TypeId
          ResultTemplate: BuiltinTypeTemplate option
          RetiresLocal: bool }

    type PointerBinaryContract =
        { Operation: BoundBinaryOperator
          Category: UnsafeCategory
          ArgumentType: TypeId
          ResultType: TypeId }

    let tryPointerBinary (builtins: BuiltinTypes) receiverType (definition: SemanticTypeDefinition option) name =
        match definition, name with
        | Some { Kind = RawPointerType((ReadPointer | MutablePointer), _) }, "Offset" ->
            Some
                { Operation = BoundPointerOffset
                  Category = RawPointerArithmetic
                  ArgumentType = builtins.USize
                  ResultType = receiverType }
        | Some { Kind = RawPointerType(MutablePointer, payload) }, "Write" ->
            Some
                { Operation = BoundPointerWrite
                  Category = RawPointerDeref
                  ArgumentType = payload
                  ResultType = builtins.Unit }
        | _ -> None

    let pointerBinary range (contract: PointerBinaryContract) receiver argument =
        { Kind = BoundBinary(receiver, contract.Operation, argument)
          Type = contract.ResultType
          Origin = range }

    // Both receiver roads share these contracts, but retain their different
    // evaluation/admission order. Only the local road retires Out/Uninit bindings.
    let tryPointerUnary (definition: SemanticTypeDefinition option) name =
        match definition with
        | Some { Kind = RawPointerType(kind, payload) } ->
            let contract operation category template retires =
                Some
                    { Operation = operation
                      Category = category
                      PayloadType = payload
                      ResultTemplate = template
                      RetiresLocal = retires }

            match kind, name with
            | (ReadPointer | MutablePointer), "Read" -> contract BoundPointerRead RawPointerDeref None false
            | MutablePointer, "Take" -> contract BoundPointerTake RawPointerDeref None false
            | NullableReadPointer, "AssumeNonNull" -> contract BoundAssumeNonNull AssumeNonNull (Some BuiltinPtr) false
            | NullableMutablePointer, "AssumeNonNull" ->
                contract BoundAssumeNonNull AssumeNonNull (Some BuiltinMutPtr) false
            | (OutValue | OutPointer), "Take" -> contract BoundOutTake OutPointerTake None true
            | Uninitialized, "AssumeInit" -> contract BoundAssumeInit UninitAssume None true
            | _ -> None
        | _ -> None

    let unsafeCallable tree range description declarationName required activeReason =
        if required && Option.isNone activeReason then
            Error(diagnostic "SEM240" tree range $"{description} requires a reasoned unsafe block")
        elif required then
            unsafeOperation tree range declarationName UnsafeCall activeReason
            |> Result.map Some
        else
            Ok None

    let cCallbackMatches convention parameterTypes resultType (target: FunctionHeader) =
        convention = (if
                          target.Syntax.Attributes
                          |> List.exists (fun attribute ->
                              attribute.Text = "callconv(.WinApi)" || attribute.Text = "callconv(WinApi)")
                      then
                          WinApi
                      else
                          C)
        && target.CExported
        && target.GenericParameters.IsEmpty
        && target.ParameterRoles |> List.forall ((=) Ordinary)
        && target.ParameterModes |> List.forall ((=) Look)
        && target.ParameterTypes = parameterTypes
        && target.ResultType = resultType
        && target.FailureType.IsNone
        && target.ExecutionCeiling <> RequiresSuspending

    let private pointerConstant unitType range operation resultType =
        { Kind =
            BoundUnary(
                operation,
                { Kind = BoundUnitConstant
                  Type = unitType
                  Origin = range }
            )
          Type = resultType
          Origin = range }

    let createInitializationStorage tree range unitType resultType (arguments: ExpressionSyntax list) =
        if arguments.IsEmpty then
            Ok(pointerConstant unitType range BoundUninitCreate resultType)
        else
            Error(diagnostic "SEM018" tree range "function 'Create' expects no arguments")

    let nullPointer unitType range resultType =
        pointerConstant unitType range BoundNullPointer resultType
