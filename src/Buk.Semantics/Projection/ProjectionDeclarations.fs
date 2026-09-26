// What this file is:
// ProjectionDeclarations emits immutable declaration rows.
// What it does:
// Projects signatures, constants, interfaces, conformances and foreign contracts from prepared source identities.
// Why and how:
// Concrete source preparation and a request-owned relation table supply facts; this owner never completes generic reachability.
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

module internal ProjectionDeclarations =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex
    open ProjectionIndexVerify
    open ProjectionCompanions

    let relationHash (relationSummaries: Dictionary<ContentHash, RelationSummary>) descriptor =
        let summary = relationSummary descriptor
        relationSummaries[summary.Hash] <- summary
        summary.Hash

    let constContract (source: ProjectionSourceIndex.PreparedSourceIndex) (expression: BoundExpression) =
        let flagsType typeId =
            source.TypeDefinitions
            |> List.exists (fun definition -> definition.TypeId = typeId && definition.Kind = FlagsEnumType)

        match expression.Kind with
        | BoundInt32Constant value -> Ok(Int32ConstantContract value)
        | BoundInt64Constant value -> Ok(Int64ConstantContract value)
        | BoundUnsignedConstant value -> Ok(UnsignedConstantContract value)
        | BoundBooleanConstant value -> Ok(BooleanConstantContract value)
        | BoundUnitConstant -> Ok UnitConstantContract
        | BoundUnary(BoundIntegerConvert _, { Kind = BoundUnsignedConstant value }) when flagsType expression.Type ->
            Ok(UnsignedConstantContract value)
        | _ ->
            let constants = source.Resolution

            Meta.constantTermOfExpression
                constants.ConstantBudget
                constants.ConstantBuiltins
                constants.ConstantFileId
                expression
            |> Result.mapError (fun error -> VerificationFailed $"BKI213 invalid associated scalar recipe: {error.Id}")
            |> Result.bind (fun term ->
                match term.Expression with
                | ScalarValue(ScalarInt32 value) -> Ok(Int32ConstantContract value)
                | ScalarValue(ScalarInt64 value) -> Ok(Int64ConstantContract value)
                | ScalarValue(ScalarUnsigned value) -> Ok(UnsignedConstantContract value)
                | ScalarValue(ScalarBoolean value) -> Ok(BooleanConstantContract value)
                | _ ->
                    match constants.ConstantArgumentIds.TryGetValue term with
                    | true, identity ->
                        ProjectionSourceIndex.resolveType source identity
                        |> Result.map ScalarRecipeConstantContract
                    | false, _ ->
                        Error(VerificationFailed "BKI213 associated scalar recipe has no admitted constant identity"))

    let passingMode =
        function
        | Look -> "look"
        | Change -> "change"
        | Take -> "take"

    let functionSignature
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (parameters: BoundParameter list)
        (resultType: TypeId)
        =
        let resolveType = ProjectionSourceIndex.resolveType source
        let passingMode = passingMode

        parameters
        |> List.map (fun parameter ->
            resolveType parameter.Type
            |> Result.map (fun typeKey ->
                (match parameter.Role with
                 | Ordinary -> ""
                 | UsingCapability -> "using-"
                 | StorageDestination -> "storage-")
                + passingMode parameter.Mode
                + " "
                + StableKey.value typeKey
                + " "
                + parameter.Name))
        |> collect
        |> Result.bind (fun parameters ->
            resolveType resultType
            |> Result.map (fun result -> "(" + String.concat "," parameters + "):" + StableKey.value result))

    let functionParameters (source: ProjectionSourceIndex.PreparedSourceIndex) (parameters: BoundParameter list) =
        let resolveType = ProjectionSourceIndex.resolveType source

        parameters
        |> List.map (fun parameter ->
            resolveType parameter.Type
            |> Result.map (fun typeKey ->
                { Name = parameter.Name
                  Role = parameter.Role
                  Mode = parameter.Mode
                  TypeKey = typeKey }))
        |> collect

    let opaqueAccessContract
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (function': BoundFunction)
        : OpaqueAccessContract option =
        let definitions =
            source.TypeDefinitions
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let isCopy =
            OwnershipObligations.isDispositionCopy
                (fun typeId ->
                    source.BuiltinTypes
                    |> List.exists (fun (candidate, name) ->
                        candidate = typeId
                        && (match BuiltinTypeIdentity.tryParseStableKey name with
                            | Some(BuiltinTypeIdentity.I8 | BuiltinTypeIdentity.I16 | BuiltinTypeIdentity.I32 | BuiltinTypeIdentity.I64 | BuiltinTypeIdentity.ISize | BuiltinTypeIdentity.U8 | BuiltinTypeIdentity.U16 | BuiltinTypeIdentity.U32 | BuiltinTypeIdentity.U64 | BuiltinTypeIdentity.USize | BuiltinTypeIdentity.Bool | BuiltinTypeIdentity.Rune | BuiltinTypeIdentity.Unit | BuiltinTypeIdentity.StringView | BuiltinTypeIdentity.AllocError | BuiltinTypeIdentity.CVoid | BuiltinTypeIdentity.CChar | BuiltinTypeIdentity.CSChar | BuiltinTypeIdentity.CUChar | BuiltinTypeIdentity.CShort | BuiltinTypeIdentity.CUShort | BuiltinTypeIdentity.CInt | BuiltinTypeIdentity.CUInt | BuiltinTypeIdentity.CLong | BuiltinTypeIdentity.CULong | BuiltinTypeIdentity.CLongLong | BuiltinTypeIdentity.CULongLong | BuiltinTypeIdentity.CSize | BuiltinTypeIdentity.CSSize | BuiltinTypeIdentity.CFloat | BuiltinTypeIdentity.CDouble | BuiltinTypeIdentity.CWChar | BuiltinTypeIdentity.CBool) ->
                                true
                            | _ -> false)))
                (fun typeId ->
                    match Map.tryFind typeId definitions with
                    | Some { Kind = BoxType _ }
                    | Some { Kind = ListType _ }
                    | Some { Kind = OwnedArrayType _ }
                    | Some { Kind = ErasedInterfaceType _ }
                    | Some { Kind = MutViewType _ }
                    | Some { Kind = MutableSpanType _ } -> Some DispositionStorageOwner
                    | Some definition ->
                        Some(
                            DispositionAggregate(
                                definition.MoveOnlyRoot,
                                definition.MustDropRoot,
                                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                |> List.map _.Type
                            )
                        )
                    | None ->
                        Map.tryFind typeId source.FixedArrays
                        |> Option.map (fun array ->
                            match array.Length with
                            | KnownExtent length -> DispositionFixedArray(length, array.ElementTypeId)
                            | DependentExtent _ -> DispositionAggregate(false, false, [ array.ElementTypeId ])))

        let rec patternHasBinding pattern =
            match pattern with
            | BoundBinding _ -> true
            | BoundCasePattern(_, _, payload) -> List.exists patternHasBinding payload
            | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasBinding)
            | _ -> false

        let rec patternTakes pattern =
            match pattern with
            | BoundBinding(_, true) -> true
            | BoundCasePattern(_, _, payload) -> List.exists patternTakes payload
            | BoundProductPattern(_, fields) -> fields |> List.exists (snd >> patternTakes)
            | _ -> false

        let rec addCaseTake (access: Buk.Semantics.OpaqueAccess) pattern =
            match pattern with
            | BoundCasePattern(typeId, caseId, payload) ->
                let application = Map.tryFind typeId source.Applications

                let owner = application |> Option.map _.TemplateTypeId |> Option.defaultValue typeId

                let templateCaseId =
                    application
                    |> Option.bind (fun application ->
                        application.CaseIds
                        |> List.tryPick (fun (candidate, concrete) ->
                            if concrete = caseId then Some candidate else None))
                    |> Option.defaultValue caseId

                let access =
                    match Map.tryFind owner definitions with
                    | Some definition when definition.ModuleOwned && definition.Sealed ->
                        match definition.Cases |> List.tryFind (fun case' -> case'.CaseId = templateCaseId) with
                        | Some case' when case'.Fields.Length = payload.Length ->
                            (access, List.zip case'.Fields payload)
                            ||> List.fold (fun access (field, nested) ->
                                if patternTakes nested || (patternHasBinding nested && not (isCopy field.Type)) then
                                    { access with
                                        Fields = Set.add (owner, field.FieldId) access.Fields
                                        Operations =
                                            Set.add (owner, field.FieldId, OpaqueDirect, AccessTake) access.Operations }
                                else
                                    access)
                        | _ -> access
                    | _ -> access

                List.fold addCaseTake access payload
            | BoundProductPattern(_, fields) ->
                fields |> List.fold (fun access (_, nested) -> addCaseTake access nested) access
            | _ -> access

        let rec opaqueOwner typeId =
            match Map.tryFind typeId definitions with
            | Some definition ->
                match definition.Kind with
                | OpaqueType _ -> Some typeId
                | _ when definition.Sealed -> Some typeId
                | ViewType payload
                | MutViewType payload -> opaqueOwner payload
                | _ -> None
            | None ->
                source.Applications
                |> Map.tryFind typeId
                |> Option.bind (fun application -> opaqueOwner application.TemplateTypeId)

        let builtinReceiverMode typeId =
            source.BuiltinTypes
            |> List.tryFind (fun (candidate, _) -> candidate = typeId)
            |> Option.bind (fun (_, name) ->
                match BuiltinTypeIdentity.tryParseStableKey name with
                | Some BuiltinTypeIdentity.View -> Some OpaqueView
                | Some BuiltinTypeIdentity.MutView -> Some OpaqueMutView
                | _ -> None)

        let rec opaqueReceiverMode typeId =
            match Map.tryFind typeId definitions with
            | Some { Kind = ViewType _ } -> OpaqueView
            | Some { Kind = MutViewType _ } -> OpaqueMutView
            | Some _ -> OpaqueDirect
            | None ->
                source.Applications
                |> Map.tryFind typeId
                |> Option.bind (fun application ->
                    match Map.tryFind application.TemplateTypeId definitions with
                    | Some { Kind = ViewType _ } -> Some OpaqueView
                    | Some { Kind = MutViewType _ } -> Some OpaqueMutView
                    | Some _ -> Some OpaqueDirect
                    | None -> builtinReceiverMode application.TemplateTypeId)
                |> Option.defaultValue OpaqueDirect

        let rec subjectRoot (subject: BoundExpression) =
            match subject.Kind with
            | BoundLocal local -> Some local
            | BoundField(receiver, _) -> subjectRoot receiver
            | BoundTransfer(false, _, nested)
            | BoundPass(_, _, false, _, nested) -> subjectRoot nested
            | _ -> None

        let borrowedSubject (subject: BoundExpression) =
            opaqueReceiverMode subject.Type <> OpaqueDirect
            || (not (isCopy subject.Type)
                && subjectRoot subject
                   |> Option.exists (fun local ->
                       function'.Parameters
                       |> List.exists (fun parameter -> parameter.LocalId = local && parameter.Mode = Look)))

        let rec opaqueFieldRoot (value: BoundExpression) =
            match value.Kind with
            | BoundField(receiver, field) ->
                match opaqueOwner receiver.Type with
                | Some owner -> Some(owner, field, opaqueReceiverMode receiver.Type)
                | None -> opaqueFieldRoot receiver
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value) -> opaqueFieldRoot value
            | _ -> None

        // A match's coverage proof may read the representation of an opaque type its
        // subject reaches, so every match records a Look of each representation field of
        // the opaque types it reaches that the function's own module declares (the reach
        // is the one the capsule verifier recomputes: application arguments, views, tuple
        // elements, and the fields and cases of struct, enum, union and same-module opaque
        // types). A member function's module is its owner type's module.
        // The owner's stable key names its declaring module, the identity the row
        // verifier compares with the function's module.
        let functionModule =
            Map.tryFind function'.FunctionId source.Prefixes.Modules.Functions
            |> Option.map (fun module' -> $"{source.Prefixes.Package}/{module'}/type/")

        let representationReads (access: Buk.Semantics.OpaqueAccess) subjectType =
            let rec walk (visited: Set<TypeId>, access: Buk.Semantics.OpaqueAccess) typeId =
                if visited.Contains typeId then
                    visited, access
                else
                    let visited = visited.Add typeId
                    let application = Map.tryFind typeId source.Applications

                    let visited, access =
                        application
                        |> Option.map _.Arguments
                        |> Option.defaultValue []
                        |> List.fold walk (visited, access)

                    let owner = application |> Option.map _.TemplateTypeId |> Option.defaultValue typeId

                    let nestedTypes (definition: SemanticTypeDefinition) =
                        (definition.Fields |> List.map _.Type)
                        @ (definition.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.Type))

                    match Map.tryFind owner definitions with
                    | Some { Kind = ViewType payload }
                    | Some { Kind = MutViewType payload } -> walk (visited, access) payload
                    | Some({ Kind = OpaqueType _ } as definition) ->
                        let sameModule =
                            match functionModule, source.TypeKeys.TryGetValue owner with
                            | Some prefix, (true, key) ->
                                (StableKey.value key).StartsWith(prefix, StringComparison.Ordinal)
                            | _ -> false

                        if sameModule then
                            let access =
                                (access, definition.Fields)
                                ||> List.fold (fun access field ->
                                    { access with
                                        Fields = Set.add (owner, field.FieldId) access.Fields
                                        Operations =
                                            Set.add (owner, field.FieldId, OpaqueDirect, AccessLook) access.Operations })

                            nestedTypes definition |> List.fold walk (visited, access)
                        else
                            visited, access
                    | Some { Kind = TupleType elements } -> elements |> List.fold walk (visited, access)
                    | Some({ Kind = StructType | ViewStructType | EnumType | UnionType } as definition) ->
                        nestedTypes definition |> List.fold walk (visited, access)
                    | _ -> visited, access

            walk (Set.empty, access) subjectType |> snd

        let rec expression (access: Buk.Semantics.OpaqueAccess) (value: BoundExpression) =
            let nested = expression

            let fieldOperation
                (access: Buk.Semantics.OpaqueAccess)
                (operation: BoundaryAccessKind)
                (value: BoundExpression)
                : Buk.Semantics.OpaqueAccess =
                match opaqueFieldRoot value with
                | Some(owner, field, mode) ->
                    { access with
                        Operations = Set.add (owner, field, mode, operation) access.Operations }
                | None -> access

            match value.Kind with
            | BoundProduct(typeId, fields) ->
                let access =
                    fields |> List.fold (fun access (_, value) -> nested access value) access

                match opaqueOwner typeId with
                | Some owner ->
                    { access with
                        Construction = Set.add owner access.Construction }
                | None -> access
            | BoundField(receiver, _) ->
                let access = nested access receiver

                match opaqueFieldRoot value with
                | Some(owner, field, mode) ->
                    let operation =
                        if opaqueReceiverMode value.Type = OpaqueMutView then
                            AccessChange
                        else
                            AccessLook

                    { access with
                        Fields = Set.add (owner, field) access.Fields
                        Operations = Set.add (owner, field, mode, operation) access.Operations }
                | None -> access
            | BoundTransfer(retires, _, value) ->
                let access = nested access value

                if retires then
                    fieldOperation access AccessTake value
                else
                    access
            | BoundPass(_, mode, _, _, value) ->
                let access = nested access value

                match mode with
                | Take -> fieldOperation access AccessTake value
                | Change -> fieldOperation access AccessChange value
                | Look -> access
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundAwait(_, value)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _) -> nested access value
            | BoundAssociatedConstant _ -> access
            | BoundConstantParameter _
            | BoundInt32Constant _
            | BoundInt64Constant _
            | BoundUnsignedConstant _
            | BoundStringConstant _
            | BoundBooleanConstant _
            | BoundUnitConstant
            | BoundLocal _
            | BoundFunctionAddress _
            | BoundInterfaceMethodAddress _
            | BoundPanic
            | BoundTrap
            | BoundScratchAllocator _ -> access
            | BoundClosedThunk(_, captures, _, _) ->
                captures |> List.fold (fun access (_, value) -> nested access value) access
            | BoundCall(_, _, _, arguments)
            | BoundAtomicOperation(_, _, arguments)
            | BoundIntegerNamed(_, arguments)
            | BoundStructuredCallbackScope(_, arguments) ->
                arguments |> List.fold (fun access value -> nested access value) access
            | BoundCallableCall(callable, _, _, arguments) ->
                let access = nested access callable
                arguments |> List.fold (fun access value -> nested access value) access
            | BoundBoxCreate(_, _, arguments) -> arguments |> List.fold (fun access value -> nested access value) access
            | BoundListReserve(receiver, additional, _)
            | BoundBinary(receiver, _, additional)
            | BoundCatch(receiver, _, additional, _) -> nested (nested access receiver) additional
            | BoundListAdd(_, receiver, value, _, _, _, _)
            | BoundSmallListSet(receiver, _, value, _, _, _, _) -> nested (nested access receiver) value
            | BoundInterfaceCall(_, _, _, _, _, arguments, _) ->
                arguments |> List.fold (fun access value -> nested access value) access
            | BoundMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) -> nested (nested access left) right
            | BoundFixedArray values -> values |> List.fold (fun access value -> nested access value) access
            | BoundFixedArrayRepeat(value, _) -> nested access value
            | BoundSumCase(typeId, _, values) ->
                let access = values |> List.fold (fun access value -> nested access value) access

                match opaqueOwner typeId with
                | Some owner ->
                    { access with
                        Construction = Set.add owner access.Construction }
                | None -> access
            | BoundIs(subject, _, pattern, _, _) ->
                let access = nested access subject

                if borrowedSubject subject then
                    access
                else
                    addCaseTake access pattern
            | BoundMatch(subject, _, arms, _) ->
                let access = representationReads (nested access subject) subject.Type

                arms
                |> List.fold
                    (fun access arm ->
                        let access = arm.Condition |> Option.fold nested access
                        let access = nested access arm.Value

                        if borrowedSubject subject then
                            access
                        else
                            addCaseTake access arm.Pattern)
                    access

        let rec statement (access: Buk.Semantics.OpaqueAccess) item =
            match item with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> expression access value
            | BoundFieldAssignment(target, value, _) ->
                let access = expression access target

                let access =
                    match opaqueFieldRoot target with
                    | Some(owner, field, mode) ->
                        { access with
                            Operations = Set.add (owner, field, mode, AccessChange) access.Operations }
                    | None -> access

                expression access value
            | BoundIf(condition, consequent, alternate, _) ->
                let access = expression access condition
                let access = consequent |> List.fold statement access
                alternate |> List.fold statement access
            | BoundWhile(condition, consequent, _) ->
                let access = expression access condition
                consequent |> List.fold statement access
            | BoundLoop(statements, _)
            | BoundAwaitFor(statements, _)
            | BoundBlock(statements, _) -> statements |> List.fold statement access
            | BoundDefer _
            | BoundBreak _
            | BoundContinue _ -> access

        let access: Buk.Semantics.OpaqueAccess =
            function'.Body.Statements
            |> List.fold
                statement
                { Construction = Set.empty
                  Fields = Set.empty
                  Operations = Set.empty }

        let stableType typeId =
            match source.TypeKeys.TryGetValue typeId with
            | true, value -> Some value
            | _ -> None

        let applicationFieldKeys =
            source.Applications
            |> Map.values
            |> Seq.collect (fun application ->
                application.FieldIds
                |> Seq.choose (fun (templateField, concreteField) ->
                    match source.FieldKeys.TryGetValue templateField with
                    | true, value -> Some(concreteField, value)
                    | _ -> None))
            |> Seq.groupBy fst
            |> Seq.choose (fun (fieldId, entries) ->
                let keys = entries |> Seq.map snd |> Seq.distinct |> Seq.toList

                match keys with
                | [ key ] -> Some(fieldId, key)
                | _ -> None)
            |> Map.ofSeq

        let stableField fieldId =
            match Map.tryFind fieldId applicationFieldKeys with
            | Some value -> Some value
            | None ->
                match source.FieldKeys.TryGetValue fieldId with
                | true, value -> Some value
                | _ -> None

        let construction = access.Construction |> Set.toList |> List.choose stableType

        let opaqueFieldKey owner field =
            match
                source.TypeDefinitions
                |> List.tryFind (fun definition -> definition.TypeId = owner)
            with
            | Some { Kind = OpaqueType _
                     InlineOpaque = false } ->
                stableType owner
                |> Option.map (fun owner ->
                    StableKey.create $"{StableKey.value owner}/field/Value"
                    |> Result.defaultWith (fun _ -> invalidOp "invalid opaque access field key"))
            | _ -> stableField field

        let fields =
            access.Fields
            |> Set.toList
            |> List.choose (fun (owner, field) ->
                let fieldKey = opaqueFieldKey owner field

                match stableType owner, fieldKey with
                | Some owner, Some field -> Some(owner, field)
                | _ -> None)

        let operations =
            access.Operations
            |> Set.toList
            |> List.choose (fun (owner, field, mode, operation) ->
                match stableType owner, opaqueFieldKey owner field with
                | Some owner, Some field -> Some(owner, field, mode, operation)
                | _ -> None)

        // The rows are in canonical key order, the order the capsule verifier recomputes; the
        // semantic IDs they came from are ordered by allocation, not by key.
        if construction.IsEmpty && fields.IsEmpty && operations.IsEmpty then
            None
        else
            Some
                { Construction = construction |> List.distinct |> List.sort
                  Fields = fields |> List.distinct |> List.sort
                  Operations = operations |> List.distinct |> List.sort }

    let interfaceMethodShape (source: ProjectionSourceIndex.PreparedSourceIndex) (method': SemanticInterfaceMethod) =
        let stable = key
        let resolveType = ProjectionSourceIndex.resolveType source
        let passingMode = passingMode

        if
            method'.ParameterNames.Length <> method'.ParameterTypes.Length
            || method'.ParameterNames.Length <> method'.ParameterModes.Length
            || method'.ParameterNames.Length <> method'.ParameterRoles.Length
        then
            Error(VerificationFailed "BKI215 malformed interface method parameters")
        else
            [ 0 .. method'.ParameterNames.Length - 1 ]
            |> List.map (fun index ->
                resolveType method'.ParameterTypes[index]
                |> Result.map (fun typeKey ->
                    (match method'.ParameterRoles[index] with
                     | Ordinary -> ""
                     | UsingCapability -> "using-"
                     | StorageDestination -> "storage-")
                    + passingMode method'.ParameterModes[index]
                    + " "
                    + StableKey.value typeKey
                    + " "
                    + method'.ParameterNames[index]))
            |> collect
            |> Result.bind (fun parameters ->
                resolveType method'.ResultType
                |> Result.bind (fun result ->
                    (match method'.FailureType with
                     | Some failure -> resolveType failure
                     | None -> BuiltinProtocolIdentity.Never |> BuiltinProtocolIdentity.stableKey |> stable)
                    |> Result.map (fun failure ->
                        let applications =
                            method'.RelationApplications
                            |> List.map (fun application ->
                                application.Name
                                + "("
                                + relationPlace application.Target
                                + ","
                                + relationPlace application.Source
                                + ")")
                            |> String.concat ","

                        method'.Name
                        + "("
                        + String.concat "," parameters
                        + "):"
                        + StableKey.value result
                        + "!"
                        + StableKey.value failure
                        + (if String.IsNullOrEmpty applications then
                               ""
                           else
                               "[" + applications + "]"))))

    let typeDeclaration
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (boundModule: BoundModule)
        (externalDeclarations: DeclarationContract list)
        (relationSummaries: Dictionary<ContentHash, RelationSummary>)
        (definition: SemanticTypeDefinition)
        =
        let stable = key
        let typeKeys = source.TypeKeys
        let externalGenericParameterHashes = source.ExternalGenericParameterHashes
        let resolveType = ProjectionSourceIndex.resolveType source

        resolveType definition.TypeId
        |> Result.bind (fun declarationKey ->
            let fieldShapes =
                match definition.Kind with
                | OpaqueType _ when not definition.InlineOpaque -> []
                | _ ->
                    definition.Fields
                    |> List.mapi (fun index field ->
                        resolveType field.Type
                        |> Result.map (fun fieldType ->
                            { Name =
                                if definition.InlineOpaque then
                                    $"Item{index + 1}"
                                else
                                    field.Name
                              TypeKey = fieldType }))

            let caseShapes =
                definition.Cases
                |> List.map (fun case ->
                    case.Fields
                    |> List.map (fun field ->
                        resolveType field.Type
                        |> Result.map (fun fieldType ->
                            { Name = field.Name
                              TypeKey = fieldType }))
                    |> collect
                    |> Result.map (fun fields ->
                        { Name = case.Name
                          Fields = fields
                          DiscriminantBits = case.DiscriminantBits
                          FlagsRole = case.FlagsRole }))

            fieldShapes
            |> collect
            |> Result.bind (fun fields ->
                caseShapes
                |> collect
                |> Result.bind (fun cases ->
                    (match definition.Kind with
                     | OpaqueType _ when definition.InlineOpaque -> Ok OpaqueInlineContract
                     | OpaqueType payload -> resolveType payload |> Result.map OpaqueContract
                     | StructType -> Ok StructContract
                     | ViewStructType -> Ok ViewStructContract
                     | EnumType -> Ok EnumContract
                     | FlagsEnumType -> Ok FlagsEnumContract
                     | UnionType -> Ok UnionContract
                     | TupleType elements -> elements |> List.map resolveType |> collect |> Result.map TupleContract
                     | CFunctionPointerType(convention, parameters, result) ->
                         parameters
                         |> List.map resolveType
                         |> collect
                         |> Result.bind (fun parameters ->
                             resolveType result
                             |> Result.map (fun result -> CFunctionPointerContract(convention, parameters, result)))
                     | CallableType contract ->
                         contract.ParameterTypes
                         |> List.map resolveType
                         |> collect
                         |> Result.bind (fun parameters ->
                             resolveType contract.ResultType
                             |> Result.bind (fun result ->
                                 (match contract.FailureType with
                                  | Some failure -> resolveType failure |> Result.map Some
                                  | None -> Ok None)
                                 |> Result.map (fun failure ->
                                     CallableTypeContract(
                                         contract.UnsafeCallerObligation,
                                         contract.Scoped,
                                         contract.Escaping,
                                         contract.NoAlloc,
                                         contract.NonBlocking,
                                         contract.NoPanic,
                                         contract.NoTrap,
                                         contract.Invocation,
                                         contract.ParameterModes,
                                         parameters,
                                         result,
                                         failure,
                                         executionContract contract.Execution,
                                         effectContract contract.Effects contract.Blocking,
                                         (if RelationDescriptor.isUnspecified contract.Relations then
                                              []
                                          else
                                              [ relationHash relationSummaries contract.Relations ]),
                                         AccessSummary.accesses contract.AccessSummary
                                     ))))
                     | _ -> Error(VerificationFailed "BKI211 unsupported projected type kind"))
                    |> Result.map (fun kind ->
                        let typeTemplate =
                            boundModule.TypeTemplates
                            |> List.tryFind (fun template -> template.Definition.TypeId = definition.TypeId)

                        let genericParameters =
                            match typeTemplate with
                            | Some template ->
                                template.Parameters
                                |> List.map (fun parameter -> parameter.Name, typeKeys[parameter.TypeId])
                            | None -> []

                        let inheritedDeclaration =
                            externalDeclarations
                            |> List.tryFind (fun declaration -> declaration.DeclarationKey = declarationKey)

                        let inheritedCapsule = inheritedDeclaration |> Option.bind _.GenericCapsule

                        let genericCapsule =
                            inheritedCapsule
                            |> Option.orElseWith (fun () ->
                                match kind with
                                | CallableTypeContract(_,
                                                       _,
                                                       _,
                                                       _,
                                                       _,
                                                       _,
                                                       _,
                                                       _,
                                                       _,
                                                       parameters,
                                                       result,
                                                       failure,
                                                       _,
                                                       _,
                                                       _,
                                                       _) ->
                                    result :: (failure |> Option.toList) @ parameters
                                    |> List.choose (fun key -> Map.tryFind key externalGenericParameterHashes)
                                    |> List.distinct
                                    |> function
                                        | [ hash ] -> Some hash
                                        | _ -> None
                                | _ -> None)

                        { DeclarationKey = declarationKey
                          ModuleKey =
                            inheritedDeclaration
                            |> Option.map _.ModuleKey
                            |> Option.defaultWith (fun () ->
                                match definition.Kind with
                                // Structural types have no declaring module. Every package that
                                // projects the same tuple, callable or C function pointer must
                                // project one identical contract, so a consumer importing several
                                // of them sees one declaration (BKI217 otherwise).
                                | CFunctionPointerType _
                                | CallableType _
                                | TupleType _ ->
                                    stable "buk.structural"
                                    |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
                                | _ ->
                                    ProjectionSourceIndex.typePrefix source.Prefixes definition.TypeId
                                    |> ProjectionSourceIndex.moduleKey)
                          Name =
                            match definition.Kind with
                            | CFunctionPointerType _ ->
                                "CFunctionPointer_"
                                + ((StableKey.value declarationKey).Split('/') |> Array.last)
                            | CallableType _ ->
                                "Callable_" + ((StableKey.value declarationKey).Split('/') |> Array.last)
                            | _ -> definition.Name
                          ConstantParameters =
                            boundModule.TypeTemplates
                            |> List.tryFind (fun template -> template.Definition.TypeId = definition.TypeId)
                            |> Option.map (fun template ->
                                template.Parameters
                                |> List.choose (fun parameter ->
                                    match parameter.Kind with
                                    | ConstKind valueType -> Some(typeKeys[parameter.TypeId], typeKeys[valueType])
                                    | _ -> None))
                            |> Option.defaultValue []
                          ConstructorParameters =
                            boundModule.TypeTemplates
                            |> List.tryFind (fun template -> template.Definition.TypeId = definition.TypeId)
                            |> Option.map (fun template ->
                                template.Parameters
                                |> List.choose (fun parameter ->
                                    match parameter.Kind with
                                    | ConstructorKind arity -> Some(typeKeys[parameter.TypeId], arity)
                                    | _ -> None))
                            |> Option.defaultValue []
                          Shape =
                            TypeDeclaration
                                { Kind = kind
                                  GenericParameters = genericParameters
                                  Constraints =
                                    typeTemplate
                                    |> Option.map (fun template ->
                                        template.Constraints
                                        |> List.map (fun constraint' ->
                                            { SubjectTypeKey = typeKeys[constraint'.Subject]
                                              InterfaceKey = source.InterfaceKeys[constraint'.InterfaceId]
                                              ArgumentTypeKeys =
                                                constraint'.Arguments |> List.map (fun typeId -> typeKeys[typeId]) }))
                                    |> Option.defaultValue []
                                  Representation = definition.Representation
                                  Sealed = definition.Sealed
                                  InlineOpaque = definition.InlineOpaque
                                  MoveOnlyRoot = definition.MoveOnlyRoot
                                  MustDropRoot = definition.MustDropRoot
                                  NoSendRoot = definition.NoSendRoot
                                  NoSuspendRoot = definition.NoSuspendRoot
                                  Fields = fields
                                  Cases = cases
                                  IntegerRepresentation =
                                    definition.FiniteScalar |> Option.map (fun facts -> typeKeys[facts.IntegerType]) }
                          Relations = []
                          GenericCapsule = genericCapsule
                          CodeSymbol = None }))))

    let constraintContracts
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (constraints: SemanticConstraint list)
        missingOwner
        =
        let interfaceKeys = source.InterfaceKeys
        let resolveType = ProjectionSourceIndex.resolveType source

        // Constraint subjects and arguments include associated projections such as
        // I.Error / Directory.Error. Those identities are interned on demand; they
        // are not always present in the seed TypeKeys table.
        constraints
        |> List.map (fun constraint' ->
            resolveType constraint'.Subject
            |> Result.bind (fun subject ->
                match Map.tryFind constraint'.InterfaceId interfaceKeys with
                | None -> Error(VerificationFailed missingOwner)
                | Some interface' ->
                    constraint'.Arguments
                    |> List.map resolveType
                    |> collect
                    |> Result.map (fun arguments ->
                        { SubjectTypeKey = subject
                          InterfaceKey = interface'
                          ArgumentTypeKeys = arguments })))
        |> collect

    let genericConstraints (source: ProjectionSourceIndex.PreparedSourceIndex) (template: SemanticFunctionTemplate) =
        constraintContracts source template.Constraints "BKI212 generic constraint has no stable owner"

    let constantKey (source: ProjectionSourceIndex.PreparedSourceIndex) (constant: SemanticConstant) =
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key

        match constant.OwnerTypeId with
        | Some owner ->
            resolveType owner
            |> Result.bind (fun key -> stable $"{StableKey.value key}/member/{constant.Name}")
        | None -> stable $"{ProjectionSourceIndex.constantPrefix source.Prefixes constant}/const/{constant.Name}"

    let takeFailureDispositions
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (parameterTypes: TypeId list)
        values
        =
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source

        values
        |> List.map (fun (index, dispositions) ->
            dispositions
            |> List.map (function
                | Returned -> Ok ReturnedContract
                | Transferred typeId -> resolveType typeId |> Result.map TransferredContract
                | EnvironmentDischarged typeId -> resolveType typeId |> Result.map EnvironmentDischargedContract
                | Discharged functionId ->
                    Map.tryFind functionId functionKeys
                    |> Option.map (DischargedContract >> Ok)
                    |> Option.defaultValue (
                        Error(VerificationFailed "BKI224 unresolved take-failure discharge identity")
                    )
                | Committed functionId ->
                    Map.tryFind functionId functionKeys
                    |> Option.map (CommittedContract >> Ok)
                    |> Option.defaultValue (Error(VerificationFailed "BKI224 unresolved take-failure commit identity"))
                | Invoked _ -> resolveType parameterTypes[index] |> Result.map InvokedContract)
            |> collect
            |> Result.map (fun values -> index, values))
        |> collect

    let projectAliases (source: ProjectionSourceIndex.PreparedSourceIndex) (boundModule: BoundModule) =
        let prefix = ProjectionSourceIndex.aliasPrefix source.Prefixes
        let typeKeys = source.TypeKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key

        boundModule.TypeAliases
        |> List.filter (not << _.Imported)
        |> List.map (fun alias ->
            let declarationKey =
                stable $"{prefix alias}/alias/{alias.Name}"
                |> Result.defaultWith (fun _ -> invalidOp "invalid alias key")

            { DeclarationKey = declarationKey
              ModuleKey = ProjectionSourceIndex.moduleKey (prefix alias)
              Name = alias.Name
              ConstantParameters =
                alias.Parameters
                |> List.choose (fun parameter ->
                    match parameter.Kind with
                    | ConstKind valueType -> Some(typeKeys[parameter.TypeId], typeKeys[valueType])
                    | _ -> None)
              ConstructorParameters =
                alias.Parameters
                |> List.choose (fun parameter ->
                    match parameter.Kind with
                    | ConstructorKind arity -> Some(typeKeys[parameter.TypeId], arity)
                    | _ -> None)
              Shape =
                TypeAliasDeclaration
                    { GenericParameters =
                        alias.Parameters
                        |> List.map (fun parameter -> parameter.Name, typeKeys[parameter.TypeId])
                      TargetTypeKey =
                        resolveType alias.TargetTypeId
                        |> Result.defaultWith (fun problem -> raise (InvalidOperationException $"{problem}")) }
              Relations = []
              GenericCapsule = None
              CodeSymbol = None })

    let projectConstants (source: ProjectionSourceIndex.PreparedSourceIndex) (boundModule: BoundModule) =
        let resolveType = ProjectionSourceIndex.resolveType source
        let constContract = constContract source
        let constantKey = constantKey source

        boundModule.Constants
        |> List.filter (not << _.Imported)
        |> List.map (fun constant ->
            resolveType constant.Value.Type
            |> Result.bind (fun typeKey ->
                constContract constant.Value
                |> Result.bind (fun value ->
                    constantKey constant
                    |> Result.map (fun key ->
                        { DeclarationKey = key
                          ModuleKey =
                            match constant.OwnerTypeId with
                            | Some owner -> ProjectionSourceIndex.typePrefix source.Prefixes owner
                            | None -> ProjectionSourceIndex.constantPrefix source.Prefixes constant
                            |> ProjectionSourceIndex.moduleKey
                          Name = constant.Name
                          ConstantParameters = []
                          ConstructorParameters = []
                          Shape = ConstantDeclaration(typeKey, value)
                          Relations = []
                          GenericCapsule = None
                          CodeSymbol = None }))))
        |> collect

    let projectValues
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (boundModule: BoundModule)
        (panicFunctions: Set<FunctionId>)
        (trapFunctions: Set<FunctionId>)
        (relationSummaries: Dictionary<ContentHash, RelationSummary>)
        (genericCapsules: Map<FunctionId, GenericCapsule>)
        =
        let lockOrder = source.LockOrder
        let typeKeys = source.TypeKeys
        let projectedFunctions = source.ProjectedFunctions
        let functionKeys = source.FunctionKeys
        let emittedSymbols = source.EmittedSymbols
        let resolveType = ProjectionSourceIndex.resolveType source
        let relationHash = relationHash relationSummaries
        let functionParameters = functionParameters source
        let genericConstraints = genericConstraints source
        let takeFailureDispositions = takeFailureDispositions source

        projectedFunctions
        |> List.map (fun (function': BoundFunction) ->
            let defaultTemplate =
                boundModule.Interfaces
                |> List.exists (fun interface' ->
                    interface'.Methods
                    |> List.exists (fun method' -> method'.DefaultImplementation = Some function'.FunctionId))

            let genericTemplate =
                boundModule.FunctionTemplates
                |> List.tryFind (fun template -> template.Function.FunctionId = function'.FunctionId)

            let genericParameters =
                genericTemplate
                |> Option.map (fun template ->
                    template.Parameters
                    |> List.mapi (fun index parameter ->
                        (if defaultTemplate then $"T{index}" else parameter.Name), typeKeys[parameter.TypeId]))
                |> Option.defaultValue []

            genericTemplate
            |> Option.map genericConstraints
            |> Option.defaultValue (Ok [])
            |> Result.bind (fun constraints ->
                functionParameters function'.Parameters
                |> Result.bind (fun parameters ->
                    resolveType function'.ResultType
                    |> Result.bind (fun resultType ->
                        (match function'.FailureType with
                         | None -> Ok None
                         | Some failure -> resolveType failure |> Result.map Some)
                        |> Result.bind (fun failure ->
                            takeFailureDispositions
                                (function'.Parameters |> List.map (fun parameter -> parameter.Type))
                                function'.TakeFailureDispositions
                            |> Result.map (fun takeFailureDispositions ->
                                { DeclarationKey = functionKeys[function'.FunctionId]
                                  ModuleKey =
                                    ProjectionSourceIndex.functionPrefix source.Prefixes function'.FunctionId
                                    |> ProjectionSourceIndex.moduleKey
                                  Name =
                                    if defaultTemplate then
                                        function'.Name.Replace('.', '_')
                                    else
                                        function'.Name
                                  ConstantParameters =
                                    genericTemplate
                                    |> Option.map (fun template ->
                                        template.Parameters
                                        |> List.choose (fun parameter ->
                                            match parameter.Kind with
                                            | ConstKind valueType ->
                                                Some(typeKeys[parameter.TypeId], typeKeys[valueType])
                                            | _ -> None))
                                    |> Option.defaultValue []
                                  ConstructorParameters =
                                    genericTemplate
                                    |> Option.map (fun template ->
                                        template.Parameters
                                        |> List.choose (fun parameter ->
                                            match parameter.Kind with
                                            | ConstructorKind arity -> Some(typeKeys[parameter.TypeId], arity)
                                            | _ -> None))
                                    |> Option.defaultValue []
                                  Shape =
                                    FunctionDeclaration
                                        { GenericParameters = genericParameters
                                          GenerativeParameter =
                                            genericTemplate
                                            |> Option.bind _.GenerativeParameter
                                            |> Option.map (fun typeId -> typeKeys[typeId])
                                          Constraints = constraints
                                          IsCleanup = function'.IsCleanup
                                          HasReceiver = function'.HasReceiver
                                          Parameters = parameters
                                          ResultType = resultType
                                          FailureType = failure
                                          Pure = function'.Pure
                                          NoAlloc = function'.NoAlloc
                                          NonBlocking = function'.NonBlocking
                                          Effects = effectContract function'.Effects function'.Blocking
                                          MayPanic = panicFunctions.Contains function'.FunctionId
                                          MayTrap = trapFunctions.Contains function'.FunctionId
                                          ActualExecution = executionContract function'.ActualExecution
                                          Execution = executionContract function'.PublishedExecution
                                          EntersRuntimeHost = function'.EntersRuntimeHost
                                          CExported = function'.CExported
                                          Ffi = None
                                          UnsafeCallerObligation = function'.UnsafeCallerObligation
                                          CompilerPrimitive = function'.CompilerPrimitive
                                          ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                                          RuntimeLinkRole = function'.RuntimeLinkRole
                                          Accesses = function'.AccessSummary |> AccessSummary.accesses
                                          OpaqueAccess =
                                            if Map.containsKey function'.FunctionId genericCapsules then
                                                opaqueAccessContract source function'
                                            else
                                                None
                                          LockOrder =
                                            Map.tryFind function'.FunctionId lockOrder
                                            |> Option.defaultValue LockOrderSummary.empty
                                          TakeFailureDispositions = takeFailureDispositions }
                                  Relations =
                                    if RelationDescriptor.relations function'.Relations |> List.isEmpty then
                                        []
                                    else
                                        [ relationHash function'.Relations ]
                                  GenericCapsule =
                                    Map.tryFind function'.FunctionId genericCapsules |> Option.map _.Hash
                                  CodeSymbol =
                                    if function'.CExported then
                                        Some function'.Name
                                    elif Map.containsKey function'.FunctionId genericCapsules then
                                        None
                                    else
                                        Map.tryFind function'.FunctionId emittedSymbols }))))))
        |> collect

    let projectInterfaces
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (boundModule: BoundModule)
        (relationSummaries: Dictionary<ContentHash, RelationSummary>)
        =
        let typeKeys = source.TypeKeys
        let externalDeclarationKeys = source.ExternalDeclarationKeys
        let interfaceKeys = source.InterfaceKeys
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let relationHash = relationHash relationSummaries
        let constContract = constContract source
        let takeFailureDispositions = takeFailureDispositions source

        boundModule.Interfaces
        |> List.filter (fun interface' -> not (externalDeclarationKeys.Contains interfaceKeys[interface'.InterfaceId]))
        |> List.map (fun interface' ->
            let associatedTypes =
                interface'.AssociatedTypes
                |> List.map (fun (name, typeId, defaultType) ->
                    resolveType typeId
                    |> Result.bind (fun typeKey ->
                        (match defaultType with
                         | None -> Ok None
                         | Some value -> resolveType value |> Result.map Some)
                        |> Result.map (fun defaultType -> name, typeKey, defaultType)))

            let associatedConstructors =
                interface'.AssociatedConstructors
                |> List.map (fun (name, parameter, defaultType) ->
                    (match parameter.Kind with
                     | ConstructorKind arity -> Ok arity
                     | _ -> Error(VerificationFailed "BKI214 associated constructor has a concrete kind"))
                    |> Result.bind (fun arity ->
                        (match defaultType with
                         | None -> Ok None
                         | Some value -> resolveType value |> Result.map Some)
                        |> Result.map (fun defaultType -> name, typeKeys[parameter.TypeId], arity, defaultType)))

            let associatedConsts =
                interface'.AssociatedConsts
                |> List.map (fun (name, typeId, defaultValue) ->
                    resolveType typeId
                    |> Result.bind (fun typeKey ->
                        defaultValue
                        |> Option.map constContract
                        |> Option.defaultValue (Ok UnitConstantContract)
                        |> Result.map (fun value -> name, typeKey, if defaultValue.IsSome then Some value else None)))

            let associatedRelations =
                interface'.AssociatedRelations
                |> List.map (fun (name, relation) ->
                    match relation with
                    | ExactRelation descriptor ->
                        let hash = relationHash descriptor
                        Ok(name, hash)
                    | ForwardedRelation ->
                        Error(VerificationFailed "BKI214 forwarded relation must normalize before projection"))

            let methods =
                interface'.Methods
                |> List.map (fun method' ->
                    [ 0 .. method'.ParameterNames.Length - 1 ]
                    |> List.map (fun index ->
                        resolveType method'.ParameterTypes[index]
                        |> Result.map (fun typeKey ->
                            { Name = method'.ParameterNames[index]
                              Role = method'.ParameterRoles[index]
                              Mode = method'.ParameterModes[index]
                              TypeKey = typeKey }))
                    |> collect
                    |> Result.bind (fun parameters ->
                        resolveType method'.ResultType
                        |> Result.bind (fun resultType ->
                            (match method'.FailureType with
                             | None -> Ok None
                             | Some failure -> resolveType failure |> Result.map Some)
                            |> Result.bind (fun failureType ->
                                takeFailureDispositions method'.ParameterTypes method'.TakeFailureDispositions
                                |> Result.bind (fun takeFailureDispositions ->
                                    let relations =
                                        if RelationDescriptor.relations method'.Relations |> List.isEmpty then
                                            []
                                        else
                                            [ relationHash method'.Relations ]

                                    constraintContracts
                                        source
                                        method'.Constraints
                                        "BKI212 interface method constraint has no stable owner"
                                    |> Result.map (fun constraints ->
                                        { MemberKey = functionKeys[method'.FunctionId]
                                          DefaultImplementation =
                                            method'.DefaultImplementation
                                            |> Option.map (fun target -> functionKeys[target])
                                          Name = method'.Name
                                          GenericParameters =
                                            method'.GenericParameters
                                            |> List.map (fun parameter ->
                                                parameter.Name, typeKeys[parameter.TypeId])
                                          Constraints = constraints
                                          HasReceiver = method'.HasReceiver
                                          Parameters = parameters
                                          ResultType = resultType
                                          FailureType = failureType
                                          TakeFailureDispositions = takeFailureDispositions
                                          Pure = method'.Pure
                                          NoAlloc = method'.NoAlloc
                                          NonBlocking = method'.NonBlocking
                                          Effects = effectContract method'.Effects method'.Blocking
                                          NoPanic = method'.NoPanic
                                          NoTrap = method'.NoTrap
                                          Execution = executionContract method'.Execution
                                          EntersRuntimeHost = method'.EntersRuntimeHost
                                          Relations = relations
                                          Accesses = AccessSummary.accesses method'.AccessSummary
                                          RelationApplications =
                                            method'.RelationApplications
                                            |> List.map (fun application ->
                                                { Name = application.Name
                                                  Target = application.Target
                                                  Source = application.Source }) }))))))

            associatedTypes
            |> collect
            |> Result.bind (fun associatedTypes ->
                associatedConstructors
                |> collect
                |> Result.bind (fun associatedConstructors ->
                    associatedConsts
                    |> collect
                    |> Result.bind (fun associatedConsts ->
                        associatedRelations
                        |> collect
                        |> Result.bind (fun associatedRelations ->
                            methods
                            |> collect
                            |> Result.bind (fun methods ->
                                constraintContracts
                                    source
                                    interface'.Constraints
                                    "BKI212 interface constraint has no stable owner"
                                |> Result.map (fun constraints ->
                                    { DeclarationKey = interfaceKeys[interface'.InterfaceId]
                                      ModuleKey =
                                        ProjectionSourceIndex.interfacePrefix
                                            source.Prefixes
                                            interface'.InterfaceId
                                        |> ProjectionSourceIndex.moduleKey
                                      Name = interface'.Name
                                      ConstantParameters =
                                        [ match interface'.SelfKind with
                                          | ConstKind valueType ->
                                              yield typeKeys[interface'.SelfTypeId], typeKeys[valueType]
                                          | _ -> ()
                                          for parameter in interface'.Parameters do
                                              match parameter.Kind with
                                              | ConstKind valueType ->
                                                  yield typeKeys[parameter.TypeId], typeKeys[valueType]
                                              | _ -> ()
                                          for method' in interface'.Methods do
                                              for parameter in method'.GenericParameters do
                                                  match parameter.Kind with
                                                  | ConstKind valueType ->
                                                      yield typeKeys[parameter.TypeId], typeKeys[valueType]
                                                  | _ -> () ]
                                      ConstructorParameters =
                                        [ match interface'.SelfKind with
                                          | ConstructorKind arity -> yield typeKeys[interface'.SelfTypeId], arity
                                          | _ -> ()
                                          for parameter in interface'.Parameters do
                                              match parameter.Kind with
                                              | ConstructorKind arity -> yield typeKeys[parameter.TypeId], arity
                                              | _ -> ()
                                          for _, parameter, _ in interface'.AssociatedConstructors do
                                              match parameter.Kind with
                                              | ConstructorKind arity -> yield typeKeys[parameter.TypeId], arity
                                              | _ -> () ]
                                      Shape =
                                        InterfaceDeclaration
                                            { SelfTypeKey = typeKeys[interface'.SelfTypeId]
                                              DefaultNoop = interface'.DefaultNoop
                                              GenericParameters =
                                                interface'.Parameters
                                                |> List.map (fun parameter ->
                                                    parameter.Name, typeKeys[parameter.TypeId])
                                              Constraints = constraints
                                              AssociatedTypes = associatedTypes
                                              AssociatedConstructors = associatedConstructors
                                              AssociatedConsts = associatedConsts
                                              AssociatedRelations = associatedRelations
                                              Methods = methods }
                                      Relations =
                                        ((associatedRelations |> List.map snd)
                                         @ (methods |> List.collect _.Relations))
                                        |> List.distinct
                                        |> List.sort
                                      GenericCapsule = None
                                      CodeSymbol = None })))))))
        |> collect

    let projectFfi (source: ProjectionSourceIndex.PreparedSourceIndex) (boundModule: BoundModule) =
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source

        boundModule.ImportedFunctions
        |> List.filter (fun function' ->
            function'.Ffi.IsSome
            && boundModule.Modules.Functions.ContainsKey function'.FunctionId)
        |> List.map (fun function' ->
            List.zip
                function'.ParameterNames
                (List.zip3 function'.ParameterRoles function'.ParameterModes function'.ParameterTypes)
            |> List.map (fun (name, (role, mode, typeId)) ->
                resolveType typeId
                |> Result.map (fun typeKey ->
                    { Name = name
                      Role = role
                      Mode = mode
                      TypeKey = typeKey }))
            |> collect
            |> Result.bind (fun parameters ->
                resolveType function'.ResultType
                |> Result.map (fun resultType ->
                    { DeclarationKey = functionKeys[function'.FunctionId]
                      ModuleKey =
                        ProjectionSourceIndex.functionPrefix source.Prefixes function'.FunctionId
                        |> ProjectionSourceIndex.moduleKey
                      Name = function'.Name
                      ConstantParameters = []
                      ConstructorParameters = []
                      Shape =
                        FunctionDeclaration
                            { GenericParameters = []
                              GenerativeParameter = None
                              Constraints = []
                              IsCleanup = false
                              HasReceiver = false
                              Parameters = parameters
                              ResultType = resultType
                              FailureType = None
                              Pure = false
                              NoAlloc = function'.NoAlloc
                              NonBlocking = function'.NonBlocking
                              Effects = effectContract function'.Effects function'.Blocking
                              MayPanic = false
                              MayTrap = false
                              ActualExecution = DirectContract
                              Execution = DirectContract
                              EntersRuntimeHost = function'.EntersRuntimeHost
                              CExported = false
                              Ffi = function'.Ffi
                              UnsafeCallerObligation = function'.UnsafeCallerObligation
                              CompilerPrimitive = None
                              ConcurrencyPrimitive = None
                              RuntimeLinkRole = None
                              Accesses = function'.AccessSummary |> AccessSummary.accesses
                              OpaqueAccess = None
                              LockOrder = function'.LockOrder
                              TakeFailureDispositions = [] }
                      Relations = []
                      GenericCapsule = None
                      CodeSymbol = Some function'.LinkName })))
        |> collect
        |> Result.defaultWith (fun problem -> raise (InvalidOperationException $"{problem}"))

    let projectConformances
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (boundModule: BoundModule)
        (relationSummaries: Dictionary<ContentHash, RelationSummary>)
        =
        let typeKeys = source.TypeKeys
        let interfaceKeys = source.InterfaceKeys
        let conformanceKeys = source.ConformanceKeys
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let relationHash = relationHash relationSummaries

        boundModule.Conformances
        |> List.map (fun (conformance: SemanticConformance) ->
            match Map.tryFind conformance.InterfaceId interfaceKeys with
            | None -> Error(VerificationFailed "BKI212 conformance interface has no stable owner")
            | Some interfaceKey ->
                resolveType conformance.TargetTypeId
                |> Result.bind (fun target ->
                    let associatedTypes =
                        conformance.AssociatedTypes
                        |> List.map (fun (name, typeId) ->
                            resolveType typeId
                            |> Result.map (fun typeKey -> name, AssociatedTypeContract typeKey))

                    let associatedRelations =
                        conformance.AssociatedRelations
                        |> List.map (fun (name, value) ->
                            match value with
                            | ExactRelation descriptor ->
                                Ok(name, AssociatedRelationContract(relationHash descriptor))
                            | ForwardedRelation ->
                                Error(
                                    VerificationFailed "BKI214 forwarded relation must normalize before projection"
                                ))

                    let associatedConstructors =
                        conformance.AssociatedConstructors
                        |> List.map (fun (name, typeId) ->
                            resolveType typeId
                            |> Result.bind (fun typeKey ->
                                boundModule.Interfaces
                                |> List.find (_.InterfaceId >> (=) conformance.InterfaceId)
                                |> _.AssociatedConstructors
                                |> List.tryFind (fun (candidate, _, _) -> candidate = name)
                                |> Option.bind (fun (_, parameter, _) ->
                                    match parameter.Kind with
                                    | ConstructorKind arity -> Some arity
                                    | _ -> None)
                                |> Option.map (fun arity -> name, AssociatedConstructorContract(arity, typeKey))
                                |> Option.map Ok
                                |> Option.defaultValue (
                                    Error(VerificationFailed "BKI214 associated constructor arity is unavailable")
                                )))

                    let associatedConsts =
                        conformance.AssociatedConsts
                        |> List.map (fun (name, value) ->
                            constContract source value
                            |> Result.map (fun value -> name, AssociatedConstContract value))

                    associatedTypes
                    @ associatedConstructors
                    @ associatedRelations
                    @ associatedConsts
                    |> collect
                    |> Result.bind (fun associated ->
                        constraintContracts
                            source
                            conformance.Constraints
                            "BKI212 conformance constraint has no stable owner"
                        |> Result.bind (fun constraints ->
                            conformance.InterfaceArguments
                            |> List.map resolveType
                            |> collect
                            |> Result.bind (fun interfaceArguments ->
                                conformance.MethodBindings
                                |> List.map
                                    (fun
                                        { Slot = contract
                                          Target = bound
                                          Kind = kind } ->
                                        match
                                            Map.tryFind contract functionKeys, Map.tryFind bound functionKeys
                                        with
                                        | Some contract, Some bound ->
                                            Ok
                                                { Slot = contract
                                                  Target = bound
                                                  Kind = kind }
                                        | _ ->
                                            Error(
                                                VerificationFailed "BKI224 unresolved conformance member identity"
                                            ))
                                |> collect
                                |> Result.map (fun members ->
                                    { ConformanceKey = conformanceKeys[conformance.ConformanceId]
                                      ParentConformanceKey =
                                        conformance.ParentConformanceId
                                        |> Option.map (fun parent -> conformanceKeys[parent])
                                      GenericParameters =
                                        conformance.Parameters
                                        |> List.map (fun parameter -> typeKeys[parameter.TypeId])
                                      ConstantParameters =
                                        conformance.Parameters
                                        |> List.choose (fun parameter ->
                                            match parameter.Kind with
                                            | ConstKind valueType ->
                                                Some(typeKeys[parameter.TypeId], typeKeys[valueType])
                                            | _ -> None)
                                      ConstructorParameters =
                                        conformance.Parameters
                                        |> List.choose (fun parameter ->
                                            match parameter.Kind with
                                            | ConstructorKind arity -> Some(typeKeys[parameter.TypeId], arity)
                                            | _ -> None)
                                      TargetTypeKey = target
                                      Constraints = constraints
                                      InterfaceKey = interfaceKey
                                      InterfaceArguments = interfaceArguments
                                      AssociatedItems = associated
                                      MemberBindings = members }))))))
        |> collect
