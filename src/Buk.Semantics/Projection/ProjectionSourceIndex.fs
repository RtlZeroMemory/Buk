// What this file is:
// ProjectionSourceIndex owns preparation and completion of source identities.
// What it does:
// Prepares canonical owners, resolves demanded structural keys and freezes the completed source graph.
// Why and how:
// The driver retains the original demand sequence. Explicit request-local preparation contains the original dictionaries and work counter; completion only snapshots them and no resolver callback escapes.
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

module internal ProjectionSourceIndex =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionIndexVerify

    // Source identities are `<package>/<module>/...`, where the module is the one the binder
    // recorded for the declaration (BoundModule.Modules). There is no fallback: a declaration
    // without a recorded module is an invariant failure.
    type ModulePrefixes =
        { Package: string
          Modules: DeclarationModuleTable }

    let private recorded kind (key: 'Key) (table: Map<'Key, string>) (prefixes: ModulePrefixes) =
        match Map.tryFind key table with
        | Some module' -> prefixes.Package + "/" + module'
        | None -> invalidOp $"BKI216 no declaring module is recorded for {kind} {key}"

    let typePrefix prefixes typeId =
        recorded "type" typeId prefixes.Modules.Types prefixes

    let functionPrefix prefixes functionId =
        recorded "function" functionId prefixes.Modules.Functions prefixes

    let interfacePrefix prefixes interfaceId =
        recorded "interface" interfaceId prefixes.Modules.Interfaces prefixes

    let conformancePrefix prefixes conformanceId =
        recorded "conformance" conformanceId prefixes.Modules.Conformances prefixes

    // Aliases and module constants are recorded by their declaration range: two modules may
    // declare the same name.
    let aliasPrefix prefixes (alias: SemanticTypeAlias) =
        recorded $"alias '{alias.Name}' at" alias.Origin prefixes.Modules.Aliases prefixes

    let constantPrefix prefixes (constant: SemanticConstant) =
        recorded $"constant '{constant.Name}' at" constant.Origin prefixes.Modules.Constants prefixes

    let generativePrefix prefixes domain =
        recorded "generative domain" domain prefixes.Modules.GenerativeDomains prefixes

    /// The module identity `<package>/<module>` for a recorded prefix.
    let moduleKey prefix =
        key prefix |> Result.defaultWith (fun _ -> invalidOp "invalid module key")

    type TypePreparation =
        { TypeKeys: Dictionary<TypeId, StableKey>
          ResolvedStructuralDeclarations: Dictionary<StableKey, DeclarationContract>
          Applications: Map<TypeId, SemanticTypeApplication>
          Constructors: Map<TypeId, SemanticTypeConstructor>
          FixedArrays: Map<TypeId, SemanticFixedArray>
          ForeignFunctionTypes: Map<TypeId, CCallingConvention * TypeId list * TypeId>
          CallableTypes: Map<TypeId, CallableContract>
          TupleTypes: Map<TypeId, TypeId list>
          HirTypesById: Map<TypeId, HirTypeDefinition>
          ConstantInterfaceKeys: Map<InterfaceId, StableKey>
          ConstantArguments: Map<TypeId, SemanticConstantArgument>
          ConstantArgumentIds: Dictionary<ScalarConstantTerm, TypeId>
          ConstantBuiltins: BuiltinTypes
          ConstantFileId: SourceFileId
          ConstantBudget: ConstantEvaluationBudget
          ResolvedStructuralTypes: HashSet<TypeId>
          mutable Work: int64 }

    type PreparedSourceIndex =
        { Prefixes: ModulePrefixes
          LockOrder: Map<FunctionId, LockOrderSummary>
          TypeKeys: Dictionary<TypeId, StableKey>
          ResolvedStructuralDeclarations: Dictionary<StableKey, DeclarationContract>
          ExternalDeclarationKeys: Set<StableKey>
          ExternalGenericParameterHashes: Map<StableKey, ContentHash>
          ImportedFunctions: ImportedFunction list
          ForeignFunctionTypes: Map<TypeId, CCallingConvention * TypeId list * TypeId>
          CallableTypes: Map<TypeId, CallableContract>
          TupleTypes: Map<TypeId, TypeId list>
          BuiltinTypes: (TypeId * string) list
          Applications: Map<TypeId, SemanticTypeApplication>
          Constructors: Map<TypeId, SemanticTypeConstructor>
          FixedArrays: Map<TypeId, SemanticFixedArray>
          TypeDefinitions: SemanticTypeDefinition list
          ProjectedTypeDefinitionIds: Set<TypeId>
          InterfaceKeys: Map<InterfaceId, StableKey>
          ConformanceKeys: Map<ConformanceId, StableKey>
          ProjectedFunctions: BoundFunction list
          FunctionKeys: Map<FunctionId, StableKey>
          EmittedSymbols: Map<FunctionId, string>
          ApplicationContracts: Map<FunctionId, GenericFunctionApplication>
          LocalApplicationsByKey: Map<StableKey, GenericFunctionApplication>
          FieldKeys: Dictionary<FieldId, StableKey>
          CaseKeys: Dictionary<CaseId, StableKey>
          Resolution: TypePreparation }

    type SourceIndex =
        { Prefixes: ModulePrefixes
          LockOrder: Map<FunctionId, LockOrderSummary>
          TypeKeys: Map<TypeId, StableKey>
          ResolvedStructuralDeclarations: DeclarationContract list
          ExternalDeclarationKeys: Set<StableKey>
          ExternalGenericParameterHashes: Map<StableKey, ContentHash>
          ImportedFunctions: ImportedFunction list
          ForeignFunctionTypes: Map<TypeId, CCallingConvention * TypeId list * TypeId>
          CallableTypes: Map<TypeId, CallableContract>
          TupleTypes: Map<TypeId, TypeId list>
          BuiltinTypes: (TypeId * string) list
          Applications: Map<TypeId, SemanticTypeApplication>
          Constructors: Map<TypeId, SemanticTypeConstructor>
          FixedArrays: Map<TypeId, SemanticFixedArray>
          TypeDefinitions: SemanticTypeDefinition list
          ProjectedTypeDefinitionIds: Set<TypeId>
          InterfaceKeys: Map<InterfaceId, StableKey>
          ConformanceKeys: Map<ConformanceId, StableKey>
          ProjectedFunctions: BoundFunction list
          FunctionKeys: Map<FunctionId, StableKey>
          EmittedSymbols: Map<FunctionId, string>
          ApplicationContracts: Map<FunctionId, GenericFunctionApplication>
          LocalApplicationsByKey: Map<StableKey, GenericFunctionApplication>
          FieldKeys: Map<FieldId, StableKey>
          CaseKeys: Map<CaseId, StableKey> }

    let private scalarChildren (root: ScalarConstantTerm) =
        let pending = Stack<ScalarConstantTerm>()
        let keys = HashSet<TypeId>()
        pending.Push root

        while pending.Count > 0 do
            let term = pending.Pop()
            keys.Add term.ValueType |> ignore

            match term.Expression with
            | ScalarValue _ -> ()
            | ScalarParameter key -> keys.Add key |> ignore
            | ScalarAssociatedConstant selection ->
                for id in selection.Subject :: selection.Arguments do
                    keys.Add id |> ignore
            | ScalarUnary(_, operand) -> pending.Push operand
            | ScalarBinary(left, _, right) ->
                pending.Push right
                pending.Push left

        keys |> Seq.toList

    let rec private scalarContract resolve interfaceKey (term: ScalarConstantTerm) =
        { ValueTypeKey = resolve term.ValueType
          Kind =
            match term.Expression with
            | ScalarValue value ->
                ScalarValueContract(
                    match value with
                    | ScalarInt32 value -> Int32ConstantContract value
                    | ScalarFloatBits value -> FloatBitsConstantContract value
                    | ScalarInt64 value -> Int64ConstantContract value
                    | ScalarUnsigned value -> UnsignedConstantContract value
                    | ScalarBoolean value -> BooleanConstantContract value
                )
            | ScalarParameter key -> ScalarParameterContract(resolve key)
            | ScalarAssociatedConstant selection ->
                ScalarAssociatedConstantContract
                    { SubjectTypeKey = resolve selection.Subject
                      InterfaceKey = interfaceKey selection.Interface
                      ArgumentKeys = List.map resolve selection.Arguments
                      Name = selection.Name }
            | ScalarUnary(operator, operand) ->
                ScalarUnaryContract(operator, scalarContract resolve interfaceKey operand)
            | ScalarBinary(left, operator, right) ->
                ScalarBinaryContract(
                    scalarContract resolve interfaceKey left,
                    operator,
                    scalarContract resolve interfaceKey right
                ) }

    let extentContract resolve =
        function
        | KnownExtent length -> KnownExtentContract length
        | DependentExtent key -> DependentExtentContract(resolve key)

    let private typeChildren (preparation: TypePreparation) typeId =
        let applications = preparation.Applications
        let constructors = preparation.Constructors
        let fixedArrays = preparation.FixedArrays
        let foreignFunctionTypes = preparation.ForeignFunctionTypes
        let callableTypes = preparation.CallableTypes
        let tupleTypes = preparation.TupleTypes

        match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays, Map.tryFind typeId constructors with
        | Some application, _, _ -> application.TemplateTypeId :: application.Arguments
        | _, Some array, _ ->
            array.ElementTypeId
            :: (match array.Length with
                | KnownExtent _ -> []
                | DependentExtent key -> [ key ])
        | _, _, Some constructor -> constructor.TemplateTypeId :: (constructor.Arguments |> List.choose id)
        | _ ->
            match
                Map.tryFind typeId foreignFunctionTypes, Map.tryFind typeId tupleTypes, Map.tryFind typeId callableTypes
            with
            | Some(_, parameters, result), _, _ -> parameters @ [ result ]
            | _, Some elements, _ -> elements
            | _, _, Some contract ->
                contract.ParameterTypes
                @ [ contract.ResultType ]
                @ (contract.FailureType |> Option.toList)
            | _ ->
                Map.tryFind typeId preparation.ConstantArguments
                |> Option.map (fun argument -> scalarChildren argument.Term)
                |> Option.defaultValue []

    let private resolvePreparedType (preparation: TypePreparation) root =
        let typeKeys = preparation.TypeKeys
        let resolvedStructuralDeclarations = preparation.ResolvedStructuralDeclarations
        let applications = preparation.Applications
        let constructors = preparation.Constructors
        let fixedArrays = preparation.FixedArrays
        let foreignFunctionTypes = preparation.ForeignFunctionTypes
        let callableTypes = preparation.CallableTypes
        let tupleTypes = preparation.TupleTypes
        let hirTypesById = preparation.HirTypesById
        let resolvedStructuralTypes = preparation.ResolvedStructuralTypes
        let stable = key
        let typeChildren = typeChildren preparation

        let structuralType typeId =
            applications.ContainsKey typeId
            || fixedArrays.ContainsKey typeId
            || constructors.ContainsKey typeId
            || foreignFunctionTypes.ContainsKey typeId
            || callableTypes.ContainsKey typeId
            || tupleTypes.ContainsKey typeId
            || preparation.ConstantArguments.ContainsKey typeId


        let active = HashSet<TypeId>()
        let pending = Stack<TypeId * bool>()
        let mutable failure = None
        pending.Push(root, false)

        let value typeId = typeKeys[typeId]

        while pending.Count > 0 && failure.IsNone do
            preparation.Work <- preparation.Work + 1L

            if preparation.Work > 1048576L then
                invalidOp "BND001 projection stable type resolution exceeds the admitted work budget"

            let typeId, expanded = pending.Pop()

            if
                typeKeys.ContainsKey typeId
                && (not (structuralType typeId) || resolvedStructuralTypes.Contains typeId)
            then
                ()
            elif expanded then
                active.Remove typeId |> ignore

                let resolved =
                    match
                        Map.tryFind typeId applications, Map.tryFind typeId fixedArrays, Map.tryFind typeId constructors
                    with
                    | Some application, _, _ ->
                        Ok(
                            typeApplicationKey
                                (value application.TemplateTypeId)
                                (application.Arguments |> List.map value)
                        )
                    | None, Some array, _ ->
                        Ok(fixedArrayKey (value array.ElementTypeId) (extentContract value array.Length))
                    | None, None, Some constructor ->
                        Ok(
                            typeConstructorKey
                                (value constructor.TemplateTypeId)
                                (constructor.Arguments |> List.map (Option.map value))
                        )
                    | None, None, None ->
                        match Map.tryFind typeId foreignFunctionTypes with
                        | Some(convention, parameters, result) ->
                            Ok(cFunctionPointerTypeKey convention (parameters |> List.map value) (value result))
                        | None ->
                            match Map.tryFind typeId tupleTypes with
                            | Some elements -> Ok(tupleTypeKey (elements |> List.map value))
                            | None ->
                                match Map.tryFind typeId callableTypes with
                                | None ->
                                    match Map.tryFind typeId preparation.ConstantArguments with
                                    | None ->
                                        Error(
                                            VerificationFailed
                                                $"BKI211 semantic type has no stable owner #{TypeId.value typeId}"
                                        )
                                    | Some argument ->
                                        let term =
                                            scalarContract
                                                value
                                                (fun id -> preparation.ConstantInterfaceKeys[id])
                                                argument.Term

                                        let key = scalarConstantKey term

                                        resolvedStructuralDeclarations[key] <-
                                            { DeclarationKey = key
                                              ModuleKey =
                                                StableKey.create "buk.structural" |> Result.defaultWith invalidOp
                                              Name = "Constant_" + ((StableKey.value key).Split('/') |> Array.last)
                                              ConstructorParameters = []
                                              ConstantParameters = []
                                              Shape =
                                                TypeDeclaration
                                                    { Kind = ScalarConstantArgumentContract term
                                                      GenericParameters = []
                                                      Constraints = []
                                                      Representation = None
                                                      Sealed = false
                                                      InlineOpaque = false
                                                      MoveOnlyRoot = false
                                                      MustDropRoot = false
                                                      NoSendRoot = false
                                                      NoSuspendRoot = false
                                                      Fields = []
                                                      Cases = []
                                                      IntegerRepresentation = None }
                                              Relations = []
                                              GenericCapsule = None
                                              CodeSymbol = None }

                                        Ok key
                                | Some contract ->
                                    let keys = typeChildren typeId |> List.map value

                                    let relationHashes =
                                        if RelationDescriptor.isUnspecified contract.Relations then
                                            []
                                        else
                                            [ ProjectionCodec.relationHash contract.Relations ]

                                    let accesses = AccessSummary.accesses contract.AccessSummary

                                    let identity =
                                        callableTypeIdentity
                                            contract.UnsafeCallerObligation
                                            contract.Scoped
                                            contract.Escaping
                                            contract.NoAlloc
                                            contract.NonBlocking
                                            contract.NoPanic
                                            contract.NoTrap
                                            contract.Invocation
                                            contract.ParameterModes
                                            keys
                                            (string contract.Execution)
                                            (effectContract contract.Effects contract.Blocking)
                                            (relationHashes |> List.map ContentHash.value)
                                            accesses

                                    stable $"buk.structural/type/callable/{identity}"
                                    |> Result.map (fun key ->
                                        let definition = Map.tryFind typeId hirTypesById

                                        resolvedStructuralDeclarations[key] <-
                                            { DeclarationKey = key
                                              ModuleKey =
                                                stable "buk.structural"
                                                |> Result.defaultWith (fun _ ->
                                                    invalidOp "invalid structural module key")
                                              Name = "Callable_" + ((StableKey.value key).Split('/') |> Array.last)
                                              ConstructorParameters = []
                                              ConstantParameters = []
                                              Shape =
                                                TypeDeclaration
                                                    { Kind =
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
                                                            keys |> List.take contract.ParameterTypes.Length,
                                                            keys[contract.ParameterTypes.Length],
                                                            (if contract.FailureType.IsSome then
                                                                 Some keys[keys.Length - 1]
                                                             else
                                                                 None),
                                                            executionContract contract.Execution,
                                                            effectContract contract.Effects contract.Blocking,
                                                            relationHashes,
                                                            accesses
                                                        )
                                                      GenericParameters = []
                                                      Constraints = []
                                                      Representation = None
                                                      Sealed = false
                                                      InlineOpaque = false
                                                      MoveOnlyRoot =
                                                        definition
                                                        |> Option.map _.MoveOnlyRoot
                                                        |> Option.defaultValue (contract.Invocation = Take)
                                                      MustDropRoot =
                                                        definition
                                                        |> Option.map _.MustDropRoot
                                                        |> Option.defaultValue false
                                                      NoSendRoot =
                                                        definition
                                                        |> Option.map _.NoSendRoot
                                                        |> Option.defaultValue false
                                                      NoSuspendRoot =
                                                        definition
                                                        |> Option.map _.NoSuspendRoot
                                                        |> Option.defaultValue false
                                                      Fields = []
                                                      Cases = []
                                                      IntegerRepresentation = None }
                                              Relations = []
                                              GenericCapsule = None
                                              CodeSymbol = None }

                                        key)

                match resolved with
                | Error error -> failure <- Some error
                | Ok key ->
                    typeKeys[typeId] <- key
                    resolvedStructuralTypes.Add typeId |> ignore
            elif active.Add typeId then
                pending.Push(typeId, true)

                for child in typeChildren typeId |> List.rev do
                    if
                        not (
                            typeKeys.ContainsKey child
                            && (not (structuralType child) || resolvedStructuralTypes.Contains child)
                        )
                    then
                        pending.Push(child, false)
            else
                failure <- Some(VerificationFailed "BKI210 cyclic stable type shape")

        match failure with
        | Some error -> Error error
        | None -> Ok(value root)

    let prepare
        package
        builtins
        externalDeclarations
        externalGenerics
        (hirProgram: HirProgram)
        (boundModule: BoundModule)
        =
        let stable value = key value

        let prefixes =
            { Package = StableKey.value package
              Modules = boundModule.Modules }

        let lockOrder = (Concurrency.analyze boundModule).Summaries
        let typeKeys = Dictionary<TypeId, StableKey>()
        let resolvedStructuralDeclarations = Dictionary<StableKey, DeclarationContract>()

        let addType typeId value =
            stable value
            |> Result.map (fun stableKey ->
                typeKeys[typeId] <- stableKey
                stableKey)

        let addStableType typeId stableKey =
            typeKeys[typeId] <- stableKey
            Ok stableKey

        let externalFunctions =
            externalDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | FunctionDeclaration function' -> Some(StableKey.value declaration.DeclarationKey, function')
                | _ -> None)
            |> Map.ofList

        // An imported type or interface takes the key its import resolved (never a name match:
        // two dependency modules may export the same name, and a local declaration may share a
        // dependency's name); a source declaration takes its own module's key.
        let externalTypeContracts =
            externalDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration type' -> Some(declaration.DeclarationKey, type')
                | _ -> None)
            |> Map.ofList

        let importedKey (keys: Map<'Id, string>) id =
            Map.tryFind id keys
            |> Option.map (stable >> Result.defaultWith (fun _ -> invalidOp "invalid key"))

        let importedTypeKey (definition: SemanticTypeDefinition) =
            if Buk.SourceSyntax.SyntheticOrigin.isSynthetic definition.Origin then
                importedKey boundModule.ImportedKeys.Types definition.TypeId
            else
                None

        let importedInterfaceKey (interface': SemanticInterface) =
            if boundModule.Modules.Interfaces.ContainsKey interface'.InterfaceId then
                None
            else
                importedKey boundModule.ImportedKeys.Interfaces interface'.InterfaceId

        let externalDeclarationKeys =
            externalDeclarations |> List.map _.DeclarationKey |> Set.ofList

        let externalGenericDefinitions =
            externalGenerics
            |> List.collect _.Definitions
            |> List.map (fun definition -> StableKey.value definition.DefinitionKey, definition)
            |> Map.ofList

        let externalGenericParameterHashes =
            externalGenerics
            |> List.collect (fun capsule ->
                capsule.Definitions
                |> List.collect (fun definition ->
                    definition.GenericParameters
                    |> List.map (fun parameter -> parameter, capsule.Hash)))
            |> Map.ofList

        let importedFunctions =
            boundModule.ImportedFunctions @ boundModule.ImportedFunctionTemplates
            |> List.distinctBy _.FunctionId

        let importedFunctionKeys =
            importedFunctions
            |> List.map (fun function' -> function'.FunctionId, function'.DeclarationKey)
            |> Map.ofList

        let foreignFunctionTypes =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCFunctionPointer(convention, parameters, result) ->
                    Some(definition.TypeId, (convention, parameters, result))
                | _ -> None)
            |> Map.ofList

        let callableTypes =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let tupleTypes =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let hirTypesById =
            hirProgram.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let builtinTypes =
            BuiltinTypeIdentity.all
            |> List.map (fun (identity, _) -> BuiltinTypes.id builtins identity, BuiltinTypeIdentity.stableKey identity)

        let seedResults =
            [ for typeId, name in builtinTypes do
                  yield addType typeId name

              for definition in boundModule.Types do
                  if
                      not (
                          foreignFunctionTypes.ContainsKey definition.TypeId
                          || callableTypes.ContainsKey definition.TypeId
                          || tupleTypes.ContainsKey definition.TypeId
                      )
                  then
                      match importedTypeKey definition with
                      | Some key -> yield addStableType definition.TypeId key
                      | None ->
                          yield
                              addType
                                  definition.TypeId
                                  $"{typePrefix prefixes definition.TypeId}/type/{definition.Name}"

              for template in boundModule.TypeTemplates do
                  let imported = importedTypeKey template.Definition

                  match imported with
                  | Some key -> yield addStableType template.Definition.TypeId key
                  | None ->
                      yield
                          addType
                              template.Definition.TypeId
                              $"{typePrefix prefixes template.Definition.TypeId}/type/{template.Definition.Name}"

                  match imported |> Option.bind (fun key -> Map.tryFind key externalTypeContracts) with
                  | Some contract when contract.GenericParameters.Length = template.Parameters.Length ->
                      for parameter, (_, key) in List.zip template.Parameters contract.GenericParameters do
                          yield addStableType parameter.TypeId key
                  | _ ->
                      for parameter in template.Parameters do
                          yield
                              addType
                                  parameter.TypeId
                                  $"{typePrefix prefixes template.Definition.TypeId}/type/{template.Definition.Name}/parameter/{parameter.Name}"

              for alias in boundModule.TypeAliases |> List.filter (not << _.Imported) do
                  for parameter in alias.Parameters do
                      yield
                          addType
                              parameter.TypeId
                              $"{aliasPrefix prefixes alias}/alias/{alias.Name}/parameter/{parameter.Name}"

              for interface' in boundModule.Interfaces do
                  let interfacePrefix =
                      importedInterfaceKey interface'
                      |> Option.map StableKey.value
                      |> Option.defaultWith (fun () ->
                          $"{interfacePrefix prefixes interface'.InterfaceId}/interface/{interface'.Name}")

                  yield addType interface'.SelfTypeId $"{interfacePrefix}/Self"

                  for parameter in interface'.Parameters do
                      yield addType parameter.TypeId $"{interfacePrefix}/parameter/{parameter.Name}"

                  for name, associatedType, _ in interface'.AssociatedTypes do
                      yield addType associatedType $"{interfacePrefix}/associated/{name}"

                  for name, parameter, _ in interface'.AssociatedConstructors do
                      yield addType parameter.TypeId $"{interfacePrefix}/associated/{name}"

                  for method' in interface'.Methods do
                      for parameter in method'.GenericParameters do
                          yield
                              addType
                                  parameter.TypeId
                                  $"{interfacePrefix}/member/{method'.Name}/parameter/{parameter.Name}"

              for function' in importedFunctions do
                  match Map.tryFind function'.DeclarationKey externalFunctions with
                  | Some contract when contract.Parameters.Length = function'.ParameterTypes.Length ->
                      for typeId, parameter in List.zip function'.ParameterTypes contract.Parameters do
                          yield addStableType typeId parameter.TypeKey

                      yield addStableType function'.ResultType contract.ResultType

                      match function'.FailureType, contract.FailureType with
                      | Some typeId, Some key -> yield addStableType typeId key
                      | _ -> ()
                  | _ -> ()

              for template in hirProgram.FunctionTemplates do
                  match
                      Map.tryFind template.Body.FunctionId importedFunctionKeys
                      |> Option.bind (fun key -> Map.tryFind key externalGenericDefinitions)
                  with
                  | Some definition when definition.GenericParameters.Length = template.Parameters.Length ->
                      for parameter, key in List.zip template.Parameters definition.GenericParameters do
                          yield addStableType parameter.TypeId key
                  | _ -> ()

              // A generative domain takes the module of the function whose body allocated it.
              for index, domain in
                  boundModule.FunctionApplications
                  |> List.choose _.GenerativeDomain
                  |> List.distinct
                  |> List.indexed do
                  yield addType domain $"{generativePrefix prefixes domain}/generative/{index}" ]

        let interfaceKeys =
            boundModule.Interfaces
            |> List.map (fun value ->
                match importedInterfaceKey value with
                | Some key -> Ok(value.InterfaceId, key)
                | None ->
                    stable $"{interfacePrefix prefixes value.InterfaceId}/interface/{value.Name}"
                    |> Result.map (fun key -> value.InterfaceId, key))
            |> collect
            |> Result.bind (fun values ->
                BuiltinBoundIdentity.all
                |> List.map (fun (interfaceId, key) -> stable key |> Result.map (fun key -> interfaceId, key))
                |> collect
                |> Result.map (fun builtins -> values @ builtins |> Map.ofList))

        seedResults
        |> collect
        |> Result.bind (fun _ -> interfaceKeys)
        |> Result.bind (fun constantInterfaceKeys ->
            let applications =
                let boundApplications =
                    boundModule.TypeApplications
                    |> List.map (fun value -> value.TypeId, value)
                    |> Map.ofList

                // HIR completion can intern associated projections that binding
                // never published. Projection still needs a stable owner for them.
                hirProgram.TypeApplications
                |> List.fold
                    (fun map application ->
                        if Map.containsKey application.TypeId map then
                            map
                        else
                            Map.add
                                application.TypeId
                                ({ TypeId = application.TypeId
                                   TemplateTypeId = application.TemplateTypeId
                                   Arguments = application.Arguments
                                   FieldIds = application.FieldIds
                                   CaseIds = application.CaseIds
                                   Concrete = application.Concrete }
                                : SemanticTypeApplication)
                                map)
                    boundApplications

            let constructors =
                boundModule.TypeConstructors
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let fixedArrays =
                boundModule.FixedArrays
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let resolution: TypePreparation =
                { TypeKeys = typeKeys
                  ResolvedStructuralDeclarations = resolvedStructuralDeclarations
                  Applications = applications
                  Constructors = constructors
                  FixedArrays = fixedArrays
                  ForeignFunctionTypes = foreignFunctionTypes
                  CallableTypes = callableTypes
                  TupleTypes = tupleTypes
                  HirTypesById = hirTypesById
                  ConstantInterfaceKeys = constantInterfaceKeys
                  ConstantArguments =
                    boundModule.ConstantArguments
                    |> List.map (fun argument -> argument.TypeId, argument)
                    |> Map.ofList
                  ConstantArgumentIds =
                    Dictionary<ScalarConstantTerm, TypeId>(
                        boundModule.ConstantArguments
                        |> Seq.map (fun argument -> KeyValuePair(argument.Term, argument.TypeId))
                    )
                  ConstantBuiltins = builtins
                  ConstantFileId = boundModule.FileId
                  ConstantBudget = Meta.constantBudget ()
                  ResolvedStructuralTypes = HashSet<TypeId>()
                  Work = 0L }

            let typeChildren = typeChildren resolution
            let resolveType = resolvePreparedType resolution

            let functionPath (function': BoundFunction) =
                match function'.OwnerTypeId with
                | None -> Ok $"{functionPrefix prefixes function'.FunctionId}/function/{function'.Name}"
                | Some owner ->
                    resolveType owner
                    |> Result.map (fun owner -> $"{StableKey.value owner}/member/{function'.Name}")

            let semanticTypeIds =
                seq {
                    yield! typeKeys.Keys
                    yield! applications |> Map.keys
                    yield! fixedArrays |> Map.keys
                    yield! constructors |> Map.keys
                    yield! foreignFunctionTypes |> Map.keys
                    yield! tupleTypes |> Map.keys
                    yield! callableTypes |> Map.keys

                    for typeId in
                        Seq.concat
                            [ applications |> Map.keys
                              fixedArrays |> Map.keys
                              constructors |> Map.keys
                              foreignFunctionTypes |> Map.keys
                              tupleTypes |> Map.keys
                              callableTypes |> Map.keys ] do
                        yield! typeChildren typeId
                }
                |> Set.ofSeq

            let privateAliasParameters =
                boundModule.TypeAliases
                |> List.filter (fun alias -> not alias.Imported && not alias.Exported)
                |> List.collect _.Parameters
                |> List.map _.TypeId
                |> Set.ofList

            let privateAliasDependentTypeIds =
                SemanticTypeGraph.typesReaching semanticTypeIds typeChildren privateAliasParameters

            let templateTypeDefinitions = boundModule.TypeTemplates |> List.map _.Definition

            let templateTypeDefinitionIds =
                templateTypeDefinitions |> List.map _.TypeId |> Set.ofList

            let boundTypeDefinitions =
                templateTypeDefinitions
                @ (boundModule.Types
                   |> List.filter (fun definition -> not (templateTypeDefinitionIds.Contains definition.TypeId)))

            let boundTypeIds = boundTypeDefinitions |> List.map _.TypeId |> Set.ofList

            let hirOnlyStructuralTypes =
                hirProgram.Types
                |> List.choose (fun definition ->
                    if boundTypeIds.Contains definition.TypeId then
                        None
                    else
                        let kind =
                            match definition.Kind with
                            | HirCallable contract -> Some(CallableType contract)
                            | HirCFunctionPointer(convention, parameters, result) ->
                                Some(CFunctionPointerType(convention, parameters, result))
                            | HirTuple elements -> Some(TupleType elements)
                            | _ -> None

                        kind
                        |> Option.map (fun kind ->
                            { TypeId = definition.TypeId
                              Name = definition.Name
                              Exported = false
                              Sealed = false
                              InlineOpaque = false
                              ModuleOwned = false
                              Kind = kind
                              Representation = definition.Representation
                              MoveOnlyRoot = definition.MoveOnlyRoot
                              MustDropRoot = definition.MustDropRoot
                              NoSendRoot = definition.NoSendRoot
                              NoSuspendRoot = definition.NoSuspendRoot
                              Fields =
                                definition.Fields
                                |> List.map (fun field ->
                                    { FieldId = field.FieldId
                                      Name = field.Name
                                      Type = field.Type
                                      Origin = Buk.SourceSyntax.SyntheticOrigin.range })
                              Cases = []
                              FiniteScalar = None
                              Origin = Buk.SourceSyntax.SyntheticOrigin.range }))

            let typeDefinitions = boundTypeDefinitions @ hirOnlyStructuralTypes

            let structuralTypeIds =
                hirProgram.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | HirCallable _
                    | HirCFunctionPointer _
                    | HirTuple _ -> Some definition.TypeId
                    | _ -> None)
                |> Set.ofList

            let projectedTypeDefinitionIds =
                typeDefinitions
                |> List.filter (fun definition ->
                    structuralTypeIds.Contains definition.TypeId
                    || not (privateAliasDependentTypeIds.Contains definition.TypeId))
                |> List.map _.TypeId
                |> Set.ofList

            let stableOwners =
                interfaceKeys
                |> Result.bind (fun interfaceKeys ->
                    let mutable stableShapeWork = 0L

                    let chargeStableShape amount =
                        stableShapeWork <- stableShapeWork + int64 amount

                        if stableShapeWork > 1048576L then
                            invalidOp "BND001 projection stable type shape exceeds the admitted work budget"

                    let conformanceKey (conformance: SemanticConformance) =
                        match conformance.DeclarationKey, Map.tryFind conformance.InterfaceId interfaceKeys with
                        | Some imported, _ -> stable imported
                        | None, None -> Error(VerificationFailed "BKI212 conformance interface has no stable owner")
                        | None, Some interfaceKey ->
                            if conformance.Parameters.IsEmpty then
                                resolveType conformance.TargetTypeId
                                |> Result.bind (fun target ->
                                    conformance.InterfaceArguments
                                    |> List.map resolveType
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        let head =
                                            StableKey.value target
                                            + ":"
                                            + StableKey.value interfaceKey
                                            + "["
                                            + (arguments |> List.map StableKey.value |> String.concat ",")
                                            + "]"

                                        stable
                                            $"{conformancePrefix prefixes conformance.ConformanceId}/conformance/{ContentHash.value (hashText head)}"))
                            else
                                let parameters =
                                    conformance.Parameters
                                    |> List.indexed
                                    |> List.map (fun (index, parameter) -> parameter.TypeId, (index, parameter))
                                    |> Map.ofList

                                let shapes = Dictionary<TypeId, string>()
                                let active = HashSet<TypeId>()

                                let typeShape root =
                                    let pending = Stack<TypeId * bool>()
                                    let mutable failure = None
                                    pending.Push(root, false)

                                    let value typeId = shapes[typeId]

                                    while pending.Count > 0 && failure.IsNone do
                                        let typeId, expanded = pending.Pop()
                                        chargeStableShape 1

                                        if shapes.ContainsKey typeId then
                                            ()
                                        elif expanded then
                                            active.Remove typeId |> ignore

                                            let rendered =
                                                match Map.tryFind typeId parameters with
                                                | Some(index, parameter) ->
                                                    match parameter.Kind with
                                                    | ConcreteTypeKind -> $"${index}:type"
                                                    | ConstructorKind arity -> $"${index}:constructor:{arity}"
                                                    | ConstKind valueType -> $"${index}:const:{value valueType}"
                                                | None ->
                                                    match typeKeys.TryGetValue typeId with
                                                    | true, key -> StableKey.value key
                                                    | false, _ ->
                                                        match
                                                            Map.tryFind typeId applications,
                                                            Map.tryFind typeId fixedArrays,
                                                            Map.tryFind typeId constructors
                                                        with
                                                        | Some application, _, _ ->
                                                            let arguments =
                                                                application.Arguments
                                                                |> List.map value
                                                                |> String.concat ","

                                                            $"application({value application.TemplateTypeId};{arguments})"
                                                        | None, Some array, _ ->
                                                            $"array({value array.ElementTypeId};{match array.Length with
                                                                                                 | KnownExtent length -> string length
                                                                                                 | DependentExtent key -> value key})"
                                                        | None, None, Some constructor ->
                                                            let arguments =
                                                                constructor.Arguments
                                                                |> List.map (
                                                                    Option.map value >> Option.defaultValue "_"
                                                                )
                                                                |> String.concat ","

                                                            $"constructor({value constructor.TemplateTypeId};{arguments})"
                                                        | None, None, None ->
                                                            match Map.tryFind typeId foreignFunctionTypes with
                                                            | Some(convention, parameterTypes, resultType) ->
                                                                let parameters =
                                                                    parameterTypes
                                                                    |> List.map value
                                                                    |> String.concat ","

                                                                $"c-function({convention};{parameters};{value resultType})"
                                                            | None ->
                                                                match Map.tryFind typeId tupleTypes with
                                                                | Some elements ->
                                                                    let elements =
                                                                        elements
                                                                        |> List.map value
                                                                        |> String.concat ","

                                                                    $"tuple({elements})"
                                                                | None ->
                                                                    match Map.tryFind typeId callableTypes with
                                                                    | Some contract ->
                                                                        let referenced =
                                                                            contract.ParameterTypes
                                                                            @ [ contract.ResultType ]
                                                                            @ (contract.FailureType |> Option.toList)
                                                                            |> List.map value

                                                                        let identity =
                                                                            [ string contract.UnsafeCallerObligation
                                                                              string contract.Scoped
                                                                              string contract.Escaping
                                                                              string contract.NoAlloc
                                                                              string contract.NonBlocking
                                                                              string contract.NoPanic
                                                                              string contract.NoTrap
                                                                              string contract.Invocation
                                                                              String.concat
                                                                                  ","
                                                                                  (contract.ParameterModes
                                                                                   |> List.map string)
                                                                              String.concat "," referenced
                                                                              string contract.Execution ]
                                                                            |> String.concat "|"

                                                                        $"callable({identity})"
                                                                    | None ->
                                                                        match
                                                                            Map.tryFind
                                                                                typeId
                                                                                resolution.ConstantArguments
                                                                        with
                                                                        | Some argument ->
                                                                            // Positional parameter spelling is hashed into valid temporary keys solely for canonical shape rendering.
                                                                            let shapeKey typeId =
                                                                                StableKey.create (
                                                                                    "buk.shape/"
                                                                                    + (ContentHash.ofString (
                                                                                        value typeId
                                                                                       )
                                                                                       |> ContentHash.value)
                                                                                )
                                                                                |> Result.defaultWith invalidOp

                                                                            scalarContract
                                                                                shapeKey
                                                                                (fun id -> interfaceKeys[id])
                                                                                argument.Term
                                                                            |> scalarConstantShape
                                                                        | None -> ""

                                            if String.IsNullOrEmpty rendered then
                                                failure <-
                                                    Some(
                                                        VerificationFailed "BKI211 semantic type has no stable owner"
                                                    )
                                            else
                                                chargeStableShape rendered.Length
                                                shapes[typeId] <- rendered
                                        else
                                            match typeKeys.TryGetValue typeId with
                                            | true, key -> shapes[typeId] <- StableKey.value key
                                            | false, _ when not (active.Add typeId) ->
                                                failure <- Some(VerificationFailed "BKI210 cyclic stable type shape")
                                            | false, _ ->
                                                let children =
                                                    match Map.tryFind typeId parameters with
                                                    | Some(_, { Kind = ConstKind valueType }) -> [ valueType ]
                                                    | Some _ -> []
                                                    | None -> typeChildren typeId

                                                pending.Push(typeId, true)

                                                for child in List.rev children do
                                                    if not (shapes.ContainsKey child) then
                                                        pending.Push(child, false)

                                    match failure with
                                    | Some error -> Error error
                                    | None -> Ok shapes[root]

                                typeShape conformance.TargetTypeId
                                |> Result.bind (fun target ->
                                    conformance.InterfaceArguments
                                    |> List.map typeShape
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        let head =
                                            target
                                            + ":"
                                            + StableKey.value interfaceKey
                                            + "["
                                            + String.concat "," arguments
                                            + "]"

                                        stable
                                            $"{conformancePrefix prefixes conformance.ConformanceId}/conformance/{ContentHash.value (hashText head)}"))

                    boundModule.Conformances
                    |> List.map (fun conformance ->
                        conformanceKey conformance
                        |> Result.map (fun key -> conformance.ConformanceId, key))
                    |> collect
                    |> Result.bind (fun values ->
                        let conformanceKeys = values |> Map.ofList

                        [ for conformance in boundModule.Conformances do
                              let owner = conformanceKeys[conformance.ConformanceId]

                              for parameter in conformance.Parameters do
                                  if not (typeKeys.ContainsKey parameter.TypeId) then
                                      yield
                                          addType
                                              parameter.TypeId
                                              $"{StableKey.value owner}/parameter/{parameter.Name}" ]
                        |> collect
                        |> Result.bind (fun _ ->
                            let functionOwnerPath (function': BoundFunction) =
                                match
                                    function'.ConformanceId
                                    |> Option.bind (fun conformanceId -> Map.tryFind conformanceId conformanceKeys)
                                with
                                | Some conformance -> Ok $"{StableKey.value conformance}/member/{function'.Name}"
                                | None ->
                                    boundModule.Interfaces
                                    |> List.tryPick (fun interface' ->
                                        interface'.Methods
                                        |> List.tryPick (fun method' ->
                                            if method'.DefaultImplementation = Some function'.FunctionId then
                                                Map.tryFind interface'.InterfaceId interfaceKeys
                                                |> Option.map (fun owner ->
                                                    let name = function'.Name.Replace('.', '_')
                                                    Ok $"{StableKey.value owner}/default/{name}")
                                            else
                                                None))
                                    |> Option.defaultWith (fun () -> functionPath function')

                            [ for template in boundModule.FunctionTemplates do
                                  for parameter in template.Parameters do
                                      if not (typeKeys.ContainsKey parameter.TypeId) then
                                          yield
                                              functionOwnerPath template.Function
                                              |> Result.bind (fun owner ->
                                                  addType parameter.TypeId $"{owner}/parameter/{parameter.Name}") ]
                            |> collect
                            |> Result.map (fun _ -> interfaceKeys, conformanceKeys, functionOwnerPath))))

            stableOwners
            |> Result.bind (fun (interfaceKeys, conformanceKeys, functionOwnerPath) ->
                let functionKeyValues = ResizeArray<FunctionId * StableKey>()

                let allFunctions =
                    boundModule.Functions @ (boundModule.FunctionTemplates |> List.map _.Function)
                    |> List.distinctBy _.FunctionId

                let applicationFunctionIds =
                    boundModule.FunctionApplications |> List.map _.FunctionId |> Set.ofList

                let projectedFunctions =
                    allFunctions
                    |> List.filter (fun function' -> not (applicationFunctionIds.Contains function'.FunctionId))

                let addFunctionKey (function': BoundFunction) =
                    functionOwnerPath function'
                    |> Result.bind stable
                    |> Result.map (fun key -> functionKeyValues.Add(function'.FunctionId, key))

                allFunctions
                |> List.map addFunctionKey
                |> collect
                |> Result.bind (fun _ ->
                    importedFunctions
                    |> List.map (fun function' ->
                        // A local extern projects under its declaring module.
                        (if
                             function'.Ffi.IsSome
                             && boundModule.Modules.Functions.ContainsKey function'.FunctionId
                         then
                             stable $"{functionPrefix prefixes function'.FunctionId}/ffi/{function'.Name}"
                         else
                             stable function'.DeclarationKey)
                        |> Result.map (fun key -> functionKeyValues.Add(function'.FunctionId, key)))
                    |> collect)
                |> Result.bind (fun _ ->
                    boundModule.Interfaces
                    |> List.collect (fun interface' ->
                        interface'.Methods
                        |> List.map (fun method' ->
                            stable $"{StableKey.value interfaceKeys[interface'.InterfaceId]}/member/{method'.Name}"
                            |> Result.map (fun key -> functionKeyValues.Add(method'.FunctionId, key))))
                    |> collect)
                |> Result.bind (fun _ ->
                    boundModule.FunctionApplications
                    |> List.collect _.Arguments
                    |> List.distinct
                    |> List.map resolveType
                    |> collect)
                |> Result.bind (fun _ ->
                    let baseFunctionKeys = functionKeyValues |> Seq.toList |> Map.ofList

                    let applicationContractEntries =
                        boundModule.FunctionApplications
                        |> List.map (fun application ->
                            let templateKey =
                                Map.tryFind application.TemplateFunctionId baseFunctionKeys
                                |> Option.defaultWith (fun () ->
                                    invalidOp "projected generic application template has no stable identity")

                            let argumentKeys =
                                application.Arguments |> List.map (fun typeId -> typeKeys[typeId])

                            let applicationKey = genericFunctionApplicationKey templateKey argumentKeys

                            application.FunctionId,
                            { ApplicationKey = applicationKey
                              TemplateKey = templateKey
                              ArgumentKeys = argumentKeys
                              GenerativeDomain =
                                application.GenerativeDomain |> Option.map (fun typeId -> typeKeys[typeId])
                              Concrete = application.Concrete })

                    let canonicalApplicationMap key values =
                        values
                        |> List.groupBy key
                        |> List.map (fun (identity, copies) ->
                            if copies |> List.forall ((=) copies.Head) then
                                Ok(identity, copies.Head)
                            else
                                Error(
                                    VerificationFailed
                                        "BKI217 generic function applications disagree on a shared semantic identity"
                                ))
                        |> collect
                        |> Result.map Map.ofList

                    let applicationsByFunction =
                        applicationContractEntries
                        |> canonicalApplicationMap fst
                        |> Result.map (Map.map (fun _ -> snd))

                    let applicationsByIdentity =
                        applicationContractEntries
                        |> List.map snd
                        |> canonicalApplicationMap _.ApplicationKey

                    applicationsByFunction
                    |> Result.bind (fun applicationContracts ->
                        applicationsByIdentity
                        |> Result.bind (fun localApplicationsByKey ->
                            let functionKeys =
                                boundModule.FunctionApplications
                                |> List.fold
                                    (fun keys application ->
                                        match Map.tryFind application.FunctionId applicationContracts with
                                        | Some contract ->
                                            Map.add application.FunctionId contract.ApplicationKey keys
                                        | None -> keys)
                                    baseFunctionKeys

                            let emittedSymbols =
                                boundModule.Functions
                                |> List.map (fun function' ->
                                    function'.FunctionId,
                                    if function'.CExported then
                                        function'.Name
                                    else
                                        codeSymbol functionKeys[function'.FunctionId])
                                |> Map.ofList

                            let fieldKeys = Dictionary<FieldId, StableKey>()
                            let caseKeys = Dictionary<CaseId, StableKey>()

                            let fieldSegment index name =
                                match name with
                                | "" -> $"item{index}"
                                | "<representation>" -> "representation"
                                | name -> name

                            let fieldSegmentForDefinition (definition: HirTypeDefinition) index name =
                                match definition.Kind with
                                | HirOpaque _ when definition.InlineOpaque -> $"Item{index + 1}"
                                | _ -> fieldSegment index name

                            let fieldSegmentForSemanticDefinition (definition: SemanticTypeDefinition) index name =
                                match definition.Kind with
                                | OpaqueType _ when definition.InlineOpaque -> $"Item{index + 1}"
                                | _ -> fieldSegment index name

                            for definition in
                                hirProgram.Types @ (hirProgram.TypeTemplates |> List.map _.Definition) do
                                if
                                    not (
                                        foreignFunctionTypes.ContainsKey definition.TypeId
                                        || callableTypes.ContainsKey definition.TypeId
                                    )
                                then
                                    let owner =
                                        resolveType definition.TypeId
                                        |> Result.defaultWith (fun _ ->
                                            invalidOp "projected type has no stable identity")

                                    match definition.Kind with
                                    | HirOpaque _ when definition.InlineOpaque ->
                                        for index, field in definition.Fields |> List.indexed do
                                            fieldKeys[field.FieldId] <-
                                                stable $"{StableKey.value owner}/field/Item{index + 1}"
                                                |> Result.defaultWith (fun _ ->
                                                    invalidOp "invalid projected inline opaque field key")
                                    | HirOpaque _ ->
                                        for field in definition.Fields do
                                            fieldKeys[field.FieldId] <-
                                                stable $"{StableKey.value owner}/field/Value"
                                                |> Result.defaultWith (fun _ ->
                                                    invalidOp "invalid projected field key")
                                    | _ ->
                                        for index, field in definition.Fields |> List.indexed do
                                            fieldKeys[field.FieldId] <-
                                                stable
                                                    $"{StableKey.value owner}/field/{fieldSegmentForDefinition definition index field.Name}"
                                                |> Result.defaultWith (fun _ ->
                                                    invalidOp "invalid projected field key")

                                    for case in definition.Cases do
                                        let caseKey =
                                            stable $"{StableKey.value owner}/case/{case.Name}"
                                            |> Result.defaultWith (fun _ -> invalidOp "invalid projected case key")

                                        caseKeys[case.CaseId] <- caseKey

                                        for index, field in case.Fields |> List.indexed do
                                            fieldKeys[field.FieldId] <-
                                                stable
                                                    $"{StableKey.value caseKey}/field/{fieldSegmentForDefinition definition index field.Name}"
                                                |> Result.defaultWith (fun _ ->
                                                    invalidOp "invalid projected field key")

                            let typeTemplates =
                                boundModule.TypeTemplates
                                |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                                |> Map.ofList

                            for application in boundModule.TypeApplications do
                                match Map.tryFind application.TemplateTypeId typeTemplates with
                                | None -> ()
                                | Some template ->
                                    match resolveType application.TypeId with
                                    | Error _ -> ()
                                    | Ok owner ->
                                        let appliedCases = application.CaseIds |> Map.ofList
                                        let appliedFields = application.FieldIds |> Map.ofList

                                        let complete =
                                            template.Fields @ (template.Cases |> List.collect _.Fields)
                                            |> List.forall (fun field -> appliedFields.ContainsKey field.FieldId)
                                            && (template.Cases
                                                |> List.forall (fun case' -> appliedCases.ContainsKey case'.CaseId))

                                        if complete then
                                            for index, field in template.Fields |> List.indexed do
                                                fieldKeys[appliedFields[field.FieldId]] <-
                                                    stable
                                                        $"{StableKey.value owner}/field/{fieldSegmentForSemanticDefinition template index field.Name}"
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid projected field key")

                                            for case' in template.Cases do
                                                let caseKey =
                                                    stable $"{StableKey.value owner}/case/{case'.Name}"
                                                    |> Result.defaultWith (fun _ ->
                                                        invalidOp "invalid projected case key")

                                                caseKeys[appliedCases[case'.CaseId]] <- caseKey

                                                for index, field in case'.Fields |> List.indexed do
                                                    fieldKeys[appliedFields[field.FieldId]] <-
                                                        stable
                                                            $"{StableKey.value caseKey}/field/{fieldSegmentForSemanticDefinition template index field.Name}"
                                                        |> Result.defaultWith (fun _ ->
                                                            invalidOp "invalid projected field key")

                            Ok(
                                { Prefixes = prefixes
                                  LockOrder = lockOrder
                                  TypeKeys = typeKeys
                                  ResolvedStructuralDeclarations = resolvedStructuralDeclarations
                                  ExternalDeclarationKeys = externalDeclarationKeys
                                  ExternalGenericParameterHashes = externalGenericParameterHashes
                                  ImportedFunctions = importedFunctions
                                  ForeignFunctionTypes = foreignFunctionTypes
                                  CallableTypes = callableTypes
                                  TupleTypes = tupleTypes
                                  BuiltinTypes = builtinTypes
                                  Applications = applications
                                  Constructors = constructors
                                  FixedArrays = fixedArrays
                                  TypeDefinitions = typeDefinitions
                                  ProjectedTypeDefinitionIds = projectedTypeDefinitionIds
                                  InterfaceKeys = interfaceKeys
                                  ConformanceKeys = conformanceKeys
                                  ProjectedFunctions = projectedFunctions
                                  FunctionKeys = functionKeys
                                  EmittedSymbols = emittedSymbols
                                  ApplicationContracts = applicationContracts
                                  LocalApplicationsByKey = localApplicationsByKey
                                  FieldKeys = fieldKeys
                                  CaseKeys = caseKeys
                                  Resolution = resolution }
                                : PreparedSourceIndex
                            ))))))

    // Resolution retains the exact caller demand order and original cumulative work charge.
    // It allocates stable keys only on demand, using the same request-owned identity caches.
    let resolveType (source: PreparedSourceIndex) typeId =
        resolvePreparedType source.Resolution typeId

    // Called after exported constant-key selection, the last source-identity demand.
    // This is a snapshot only: it never resolves a node, changes a key, or raises a new diagnostic.
    let complete (source: PreparedSourceIndex) : SourceIndex =
        { Prefixes = source.Prefixes
          LockOrder = source.LockOrder
          TypeKeys = source.TypeKeys |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          ResolvedStructuralDeclarations = source.ResolvedStructuralDeclarations.Values |> Seq.toList
          ExternalDeclarationKeys = source.ExternalDeclarationKeys
          ExternalGenericParameterHashes = source.ExternalGenericParameterHashes
          ImportedFunctions = source.ImportedFunctions
          ForeignFunctionTypes = source.ForeignFunctionTypes
          CallableTypes = source.CallableTypes
          TupleTypes = source.TupleTypes
          BuiltinTypes = source.BuiltinTypes
          Applications = source.Applications
          Constructors = source.Constructors
          FixedArrays = source.FixedArrays
          TypeDefinitions = source.TypeDefinitions
          ProjectedTypeDefinitionIds = source.ProjectedTypeDefinitionIds
          InterfaceKeys = source.InterfaceKeys
          ConformanceKeys = source.ConformanceKeys
          ProjectedFunctions = source.ProjectedFunctions
          FunctionKeys = source.FunctionKeys
          EmittedSymbols = source.EmittedSymbols
          ApplicationContracts = source.ApplicationContracts
          LocalApplicationsByKey = source.LocalApplicationsByKey
          FieldKeys = source.FieldKeys |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
          CaseKeys = source.CaseKeys |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq }
