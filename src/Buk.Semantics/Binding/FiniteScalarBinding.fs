// What this file is:
// FiniteScalarBinding owns synthesized enum/flags Eq/Hash bodies and Cases/Count tables.
// What it does:
// Builds inherent Count plus compiler-known comparison/hash functions from
// normalized FiniteScalar facts. Cases is reconstructed at use from the same
// table; it is not a scalar constant recipe.
// Why and how:
// TypeDefinitions produces the shared representation/domain. These members reuse that
// table so conversion, matching, projection and LLVM consume one fact.

namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

module internal FiniteScalarBinding =
    open BindingModel

    let integerNamed name =
        match name with
        | "WrappingAdd" -> Some IntegerWrappingAdd
        | "WrappingSub" -> Some IntegerWrappingSub
        | "WrappingMul" -> Some IntegerWrappingMul
        | "WrappingNeg" -> Some IntegerWrappingNeg
        | "SaturatingAdd" -> Some IntegerSaturatingAdd
        | "SaturatingSub" -> Some IntegerSaturatingSub
        | "SaturatingMul" -> Some IntegerSaturatingMul
        | "CheckedAdd" -> Some IntegerCheckedAdd
        | "CheckedSub" -> Some IntegerCheckedSub
        | "CheckedMul" -> Some IntegerCheckedMul
        | "CheckedDiv" -> Some IntegerCheckedDiv
        | "CheckedShl" -> Some IntegerCheckedShl
        | "LeadingZeros" -> Some IntegerLeadingZeros
        | "TrailingZeros" -> Some IntegerTrailingZeros
        | "PopCount" -> Some IntegerPopCount
        | "RotateLeft" -> Some IntegerRotateLeft
        | "RotateRight" -> Some IntegerRotateRight
        | "ByteSwap" -> Some IntegerByteSwap
        | "ToLittleEndianBytes" -> Some IntegerToLittleEndianBytes
        | "FromLittleEndianBytes" -> Some IntegerFromLittleEndianBytes
        | "ToBigEndianBytes" -> Some IntegerToBigEndianBytes
        | "FromBigEndianBytes" -> Some IntegerFromBigEndianBytes
        | _ -> None

    let integerNamedArity =
        function
        | IntegerWrappingNeg
        | IntegerLeadingZeros
        | IntegerTrailingZeros
        | IntegerPopCount
        | IntegerByteSwap
        | IntegerToLittleEndianBytes
        | IntegerToBigEndianBytes
        | IntegerHashSeed -> 1
        | IntegerFromLittleEndianBytes
        | IntegerFromBigEndianBytes -> 1
        | IntegerHashMix -> 2
        | _ -> 2

    let integerNamedUnary =
        function
        | IntegerWrappingNeg
        | IntegerLeadingZeros
        | IntegerTrailingZeros
        | IntegerPopCount
        | IntegerByteSwap
        | IntegerToLittleEndianBytes
        | IntegerToBigEndianBytes
        | IntegerFromLittleEndianBytes
        | IntegerFromBigEndianBytes
        | IntegerHashSeed -> true
        | _ -> false

    let integerNamedResult (builtins: BuiltinTypes) optionType bytesType integerType signed operation =
        match operation with
        | IntegerCheckedAdd
        | IntegerCheckedSub
        | IntegerCheckedMul
        | IntegerCheckedDiv
        | IntegerCheckedShl -> optionType
        | IntegerLeadingZeros
        | IntegerTrailingZeros
        | IntegerPopCount -> Some builtins.U32
        | IntegerToLittleEndianBytes
        | IntegerToBigEndianBytes -> bytesType
        | IntegerFromLittleEndianBytes
        | IntegerFromBigEndianBytes -> Some integerType
        | IntegerWrappingNeg when not signed -> None
        | IntegerHashSeed
        | IntegerHashMix -> None
        | _ -> Some integerType

    let countConstant (builtins: BuiltinTypes) origin count =
        { Kind = BoundUnsignedConstant(uint64 count)
          Type = builtins.USize
          Origin = origin }

    let casesConstant origin arrayType (definition: SemanticTypeDefinition) =
        let values =
            TypeDefinitions.tableCases definition
            |> List.map (fun case ->
                { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                  Type = definition.TypeId
                  Origin = origin })

        { Kind = BoundFixedArray values
          Type = arrayType
          Origin = origin }

    let bitsConstant (builtins: BuiltinTypes) origin (facts: FiniteScalarFacts) bits =
        if facts.Signed then
            if facts.Width = 32 then
                { Kind = BoundInt32Constant(int32 bits)
                  Type = facts.IntegerType
                  Origin = origin }
            else
                { Kind = BoundInt64Constant(int64 bits)
                  Type = facts.IntegerType
                  Origin = origin }
        elif facts.IntegerType = builtins.U8 then
            { Kind = BoundUnsignedConstant(bits &&& 0xFFUL)
              Type = facts.IntegerType
              Origin = origin }
        elif facts.IntegerType = builtins.U16 then
            { Kind = BoundUnsignedConstant(bits &&& 0xFFFFUL)
              Type = facts.IntegerType
              Origin = origin }
        elif facts.IntegerType = builtins.U32 then
            { Kind = BoundUnsignedConstant(bits &&& 0xFFFFFFFFUL)
              Type = facts.IntegerType
              Origin = origin }
        else
            { Kind = BoundUnsignedConstant bits
              Type = facts.IntegerType
              Origin = origin }

    let private token text range =
        { Kind = Identifier
          Text = text
          Range = range }

    // Derived members follow their owner: exported with an exported owner, otherwise
    // package-internal so every module that can name the owner can use them.
    let private visibility exported range =
        if exported then
            { Kind = ExportKeyword
              Text = "export"
              Range = range }
        else
            { Kind = InternalKeyword
              Text = "internal"
              Range = range }

    let private emptyHeader
        syntax
        functionId
        bodyId
        name
        ownerTypeId
        (conformanceId: ConformanceId option)
        (parameters: BoundParameter list)
        resultType
        failureType
        hasReceiver
        exported
        : FunctionHeader =
        { Syntax = syntax
          FunctionId = functionId
          BodyId = bodyId
          Name = name
          Exported = exported
          CExported = false
          ConcurrencyPrimitive = None
          RuntimeLinkRole = None
          CompilerPrimitive = None
          OwnerTypeId = Some ownerTypeId
          ConformanceId = conformanceId
          IsCleanup = false
          HasReceiver = hasReceiver
          GenericParameters = []
          GenerativeParameter = None
          Constraints = []
          ParameterNames = parameters |> List.map (fun parameter -> parameter.Name)
          ParameterRoles = parameters |> List.map (fun parameter -> parameter.Role)
          ParameterModes = parameters |> List.map (fun parameter -> parameter.Mode)
          ParameterTypes = parameters |> List.map (fun parameter -> parameter.Type)
          ResultType = resultType
          FailureType = failureType
          Pure = true
          NoAlloc = true
          NonBlocking = true
          NoPanic = true
          NoTrap = true
          DeclaredEffects =
            { Domains = Set.empty
              DomainsSpecified = true
              Blocking = Some NonBlocking }
          ExecutionCeiling = Inferred
          Relations = RelationDescriptor.independent
          AccessSummary = AccessSummary.independent }

    let private boundFunction
        (header: FunctionHeader)
        (parameters: BoundParameter list)
        resultType
        statements
        origin
        : BoundFunction =
        { FunctionId = header.FunctionId
          BodyId = header.BodyId
          Name = header.Name
          Exported = header.Exported
          CExported = false
          UnsafeCallerObligation = false
          ConcurrencyPrimitive = None
          RuntimeLinkRole = None
          CompilerPrimitive = None
          OwnerTypeId = header.OwnerTypeId
          ConformanceId = header.ConformanceId
          IsCleanup = false
          HasReceiver = header.HasReceiver
          Pure = true
          NoAlloc = true
          NonBlocking = true
          Infallible = false
          NoPanic = false
          NoTrap = false
          Effects = Set.empty
          Blocking = NonBlocking
          ActualExecution = Direct
          PublishedExecution = Direct
          EntersRuntimeHost = false
          Relations = RelationDescriptor.independent
          AccessSummary = AccessSummary.independent
          Parameters = parameters
          TakeFailureDispositions = []
          TakeRetentions = []
          ResultType = resultType
          FailureType = header.FailureType
          Body =
            { ResultType = resultType
              FailureType = header.FailureType
              Parameters = parameters
              Statements = statements }
          Origin = origin }

    let eqMembers
        (builtins: BuiltinTypes)
        (definition: SemanticTypeDefinition)
        conformanceId
        functionId
        bodyId
        selfLocal
        otherLocal
        returnLocal
        =
        let origin = definition.Origin

        let syntax =
            { FunctionSignatures.emptySyntax () with
                Visibility = Some(visibility definition.Exported origin)
                Name = Some(token "Equals" origin)
                Receiver = Some Look
                DeclarationOnly = false
                Range = origin }

        let self: BoundParameter =
            { LocalId = selfLocal
              Name = "self"
              Role = Ordinary
              Mode = Look
              Type = definition.TypeId
              Origin = origin }

        let other: BoundParameter =
            { LocalId = otherLocal
              Name = "other"
              Role = Ordinary
              Mode = Look
              Type = definition.TypeId
              Origin = origin }

        let header =
            emptyHeader
                syntax
                functionId
                bodyId
                "Equals"
                definition.TypeId
                (Some conformanceId)
                [ self; other ]
                builtins.Bool
                None
                true
                definition.Exported

        let value =
            { Kind =
                BoundBinary(
                    { Kind = BoundLocal selfLocal
                      Type = definition.TypeId
                      Origin = origin },
                    BoundEqual,
                    { Kind = BoundLocal otherLocal
                      Type = definition.TypeId
                      Origin = origin }
                )
              Type = builtins.Bool
              Origin = origin }

        header, boundFunction header [ self; other ] builtins.Bool [ BoundReturn(returnLocal, value, origin) ] origin

    let hashMembers
        (definition: SemanticTypeDefinition)
        hashStateType
        conformanceId
        functionId
        bodyId
        selfLocal
        stateLocal
        returnLocal
        =
        let origin = definition.Origin

        let syntax =
            { FunctionSignatures.emptySyntax () with
                Visibility = Some(visibility definition.Exported origin)
                Name = Some(token "Hash" origin)
                Receiver = Some Look
                DeclarationOnly = false
                Range = origin }

        let self: BoundParameter =
            { LocalId = selfLocal
              Name = "self"
              Role = Ordinary
              Mode = Look
              Type = definition.TypeId
              Origin = origin }

        let state: BoundParameter =
            { LocalId = stateLocal
              Name = "state"
              Role = Ordinary
              Mode = Look
              Type = hashStateType
              Origin = origin }

        let header =
            emptyHeader
                syntax
                functionId
                bodyId
                "Hash"
                definition.TypeId
                (Some conformanceId)
                [ self; state ]
                hashStateType
                None
                true
                definition.Exported

        let value =
            { Kind =
                BoundIntegerNamed(
                    IntegerHashMix,
                    [ { Kind = BoundLocal stateLocal
                        Type = hashStateType
                        Origin = origin }
                      { Kind = BoundLocal selfLocal
                        Type = definition.TypeId
                        Origin = origin } ]
                )
              Type = hashStateType
              Origin = origin }

        header, boundFunction header [ self; state ] hashStateType [ BoundReturn(returnLocal, value, origin) ] origin

    let tryFromMembers
        (builtins: BuiltinTypes)
        (definition: SemanticTypeDefinition)
        errorType
        invalidCase
        undeclaredCase
        (conformanceId: ConformanceId option)
        functionId
        bodyId
        nextLocal
        valueLocal
        failureLocal
        =
        let origin = definition.Origin
        let facts = definition.FiniteScalar.Value

        let syntax =
            { FunctionSignatures.emptySyntax () with
                Visibility = Some(visibility definition.Exported origin)
                Name = Some(token "TryFrom" origin)
                Receiver = None
                DeclarationOnly = false
                Range = origin }

        let value: BoundParameter =
            { LocalId = valueLocal
              Name = "value"
              Role = Ordinary
              Mode = Look
              Type = facts.IntegerType
              Origin = origin }

        let header =
            emptyHeader
                syntax
                functionId
                bodyId
                "TryFrom"
                definition.TypeId
                conformanceId
                [ value ]
                definition.TypeId
                (Some errorType)
                false
                definition.Exported

        let raw =
            { Kind = BoundLocal valueLocal
              Type = facts.IntegerType
              Origin = origin }

        let failCase caseId =
            { Kind =
                BoundFail(
                    failureLocal,
                    { Kind = BoundSumCase(errorType, caseId, [])
                      Type = errorType
                      Origin = origin },
                    errorType,
                    BoundPropagate BoundFailureIdentity
                )
              Type = definition.TypeId
              Origin = origin }

        let equalBits bits =
            { Kind = BoundBinary(raw, BoundEqual, bitsConstant builtins origin facts bits)
              Type = builtins.Bool
              Origin = origin }

        let statements =
            match definition.Kind, facts.Kind with
            | FlagsEnumType, FlagsDomain allBits ->
                let extra =
                    { Kind =
                        BoundBinary(
                            { Kind =
                                BoundBinary(
                                    raw,
                                    BoundBitAnd,
                                    { Kind = BoundUnary(BoundBitNot, bitsConstant builtins origin facts allBits)
                                      Type = facts.IntegerType
                                      Origin = origin }
                                )
                              Type = facts.IntegerType
                              Origin = origin },
                            BoundNotEqual,
                            bitsConstant builtins origin facts 0UL
                        )
                      Type = builtins.Bool
                      Origin = origin }

                let admitted =
                    { Kind = BoundUnary(BoundIntegerConvert TruncatingIntegerConversion, raw)
                      Type = definition.TypeId
                      Origin = origin }

                // Each BoundReturn owns a distinct LocalId. HIR020 treats every
                // HirReturn local as a definition, so a shared result slot across
                // admitted cases looks like a duplicate identity.
                [ BoundIf(
                      extra,
                      [ BoundExpressionStatement(failCase undeclaredCase, origin) ],
                      [ BoundReturn(nextLocal (), admitted, origin) ],
                      origin
                  ) ]
            | _ ->
                let rec chain cases =
                    match cases with
                    | [] -> [ BoundExpressionStatement(failCase invalidCase, origin) ]
                    | case :: rest ->
                        match case.DiscriminantBits with
                        | None -> chain rest
                        | Some bits ->
                            [ BoundIf(
                                  equalBits bits,
                                  [ BoundReturn(
                                        nextLocal (),
                                        { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                                          Type = definition.TypeId
                                          Origin = origin },
                                        origin
                                    ) ],
                                  chain rest,
                                  origin
                              ) ]

                chain (TypeDefinitions.tableCases definition)

        header, boundFunction header [ value ] definition.TypeId statements origin

    let fromMembers
        (_builtins: BuiltinTypes)
        (definition: SemanticTypeDefinition)
        conformanceId
        functionId
        bodyId
        valueLocal
        returnLocal
        =
        let origin = definition.Origin
        let facts = definition.FiniteScalar.Value

        let syntax =
            { FunctionSignatures.emptySyntax () with
                Visibility = Some(visibility true origin)
                Name = Some(token "From" origin)
                Receiver = None
                DeclarationOnly = false
                Range = origin }

        let value: BoundParameter =
            { LocalId = valueLocal
              Name = "value"
              Role = Ordinary
              Mode = Take
              Type = definition.TypeId
              Origin = origin }

        let header =
            emptyHeader
                syntax
                functionId
                bodyId
                "From"
                facts.IntegerType
                (Some conformanceId)
                [ value ]
                facts.IntegerType
                None
                false
                true

        let converted =
            { Kind =
                BoundUnary(
                    BoundIntegerConvert ExactIntegerConversion,
                    { Kind = BoundLocal valueLocal
                      Type = definition.TypeId
                      Origin = origin }
                )
              Type = facts.IntegerType
              Origin = origin }

        header, boundFunction header [ value ] facts.IntegerType [ BoundReturn(returnLocal, converted, origin) ] origin
