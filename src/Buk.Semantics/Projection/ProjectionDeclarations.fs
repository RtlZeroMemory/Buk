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
        let prefix = source.Prefix
        let typeKeys = source.TypeKeys
        let externalGenericParameterHashes = source.ExternalGenericParameterHashes
        let resolveType = ProjectionSourceIndex.resolveType source

        resolveType definition.TypeId
        |> Result.bind (fun declarationKey ->
            let fieldShapes =
                match definition.Kind with
                | OpaqueType _ -> []
                | _ ->
                    definition.Fields
                    |> List.map (fun field ->
                        resolveType field.Type
                        |> Result.map (fun fieldType ->
                            { Name = field.Name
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
                                stable (
                                    match definition.Kind with
                                    | CFunctionPointerType _
                                    | CallableType _ -> "buk.structural"
                                    | _ -> prefix
                                )
                                |> Result.defaultWith (fun _ -> invalidOp "invalid module key"))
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
        let prefix = source.Prefix
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key

        match constant.OwnerTypeId with
        | Some owner ->
            resolveType owner
            |> Result.bind (fun key -> stable $"{StableKey.value key}/member/{constant.Name}")
        | None -> stable $"{prefix}/const/{constant.Name}"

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
        let prefix = source.Prefix
        let typeKeys = source.TypeKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key

        boundModule.TypeAliases
        |> List.filter (not << _.Imported)
        |> List.map (fun alias ->
            let declarationKey =
                stable $"{prefix}/alias/{alias.Name}"
                |> Result.defaultWith (fun _ -> invalidOp "invalid alias key")

            { DeclarationKey = declarationKey
              ModuleKey = stable prefix |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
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
        let prefix = source.Prefix
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key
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
                          ModuleKey = stable prefix |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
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
        let prefix = source.Prefix
        let lockOrder = source.LockOrder
        let typeKeys = source.TypeKeys
        let projectedFunctions = source.ProjectedFunctions
        let functionKeys = source.FunctionKeys
        let emittedSymbols = source.EmittedSymbols
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key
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
                                    stable prefix |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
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
        let prefix = source.Prefix
        let typeKeys = source.TypeKeys
        let externalDeclarationKeys = source.ExternalDeclarationKeys
        let interfaceKeys = source.InterfaceKeys
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key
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
                                        stable prefix
                                        |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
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
        let prefix = source.Prefix
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let stable = key

        boundModule.ImportedFunctions
        |> List.filter (fun function' ->
            function'.Ffi.IsSome
            && function'.DeclarationKey.StartsWith($"ffi/{boundModule.Name}/", StringComparison.Ordinal))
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
                      ModuleKey = stable prefix |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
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
