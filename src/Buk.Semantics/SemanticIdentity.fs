// What this file is:
// SemanticIdentity owns typed rewriting at callable-identity completion.
// What it does:
// Rewrites semantic type and declaration facts through transient canonical
// type, member and application maps supplied by their identity owners.
// Why and how:
// Completion replaces every reference before rebuilding the owning indexes.
// These maps are migration data, not retained aliases or an equality fallback;
// each target is already a representative and each lookup is one substitution.
// Bound/HIR body owners use the same maps for their own exhaustive traversals.
namespace Buk.Semantics

open Buk.Base

type internal SemanticIdentityMaps =
    { Types: Map<TypeId, TypeId>
      Fields: Map<FieldId, FieldId>
      Cases: Map<CaseId, CaseId>
      Functions: Map<FunctionId, FunctionId>
      Bodies: Map<BodyId, BodyId>
      Locals: Map<LocalId, LocalId>
      CallableContracts: Map<TypeId, CallableContract> }

module internal SemanticIdentity =
    let empty =
        { Types = Map.empty
          Fields = Map.empty
          Cases = Map.empty
          Functions = Map.empty
          Bodies = Map.empty
          Locals = Map.empty
          CallableContracts = Map.empty }

    let typeId maps value =
        Map.tryFind value maps.Types |> Option.defaultValue value

    let fieldId maps value =
        Map.tryFind value maps.Fields |> Option.defaultValue value

    let caseId maps value =
        Map.tryFind value maps.Cases |> Option.defaultValue value

    let functionId maps value =
        Map.tryFind value maps.Functions |> Option.defaultValue value

    let bodyId maps value =
        Map.tryFind value maps.Bodies |> Option.defaultValue value

    let localId maps value =
        Map.tryFind value maps.Locals |> Option.defaultValue value

    let callable maps (value: CallableContract) =
        { value with
            ParameterTypes = List.map (typeId maps) value.ParameterTypes
            ResultType = typeId maps value.ResultType
            FailureType = Option.map (typeId maps) value.FailureType }

    let borrowView maps =
        function
        | BorrowLeaf writable -> BorrowLeaf writable
        | BorrowComposite(view, lends, fields, cases, held) ->
            let mapFields values =
                values |> List.map (fun (name, value) -> name, typeId maps value)

            BorrowComposite(
                view,
                lends,
                mapFields fields,
                cases |> List.map (fun (name, values) -> name, mapFields values),
                List.map (typeId maps) held
            )
        | BorrowLender held -> BorrowLender(Option.map (List.map (typeId maps)) held)
        | BorrowPlain held -> BorrowPlain(Option.map (List.map (typeId maps)) held)

    let extent maps =
        function
        | KnownExtent value -> KnownExtent value
        | DependentExtent value -> DependentExtent(typeId maps value)

    let genericKind maps =
        function
        | ConcreteTypeKind -> ConcreteTypeKind
        | ConstructorKind arity -> ConstructorKind arity
        | ConstKind value -> ConstKind(typeId maps value)

    let parameter maps (value: SemanticGenericParameter) =
        { value with
            TypeId = typeId maps value.TypeId
            Kind = genericKind maps value.Kind }

    let constraint' maps (value: SemanticConstraint) =
        { value with
            Subject = typeId maps value.Subject
            Arguments = List.map (typeId maps) value.Arguments }

    let field maps (value: SemanticField) =
        { value with
            FieldId = fieldId maps value.FieldId
            Type = typeId maps value.Type }

    let case maps (value: SemanticCase) =
        { value with
            CaseId = caseId maps value.CaseId
            Fields = List.map (field maps) value.Fields }

    let kind maps =
        function
        | StructType -> StructType
        | ViewStructType -> ViewStructType
        | EnumType -> EnumType
        | FlagsEnumType -> FlagsEnumType
        | UnionType -> UnionType
        | TupleType values -> TupleType(List.map (typeId maps) values)
        | OpaqueType value -> OpaqueType(typeId maps value)
        | ErasedInterfaceType value -> ErasedInterfaceType value
        | BoxType value -> BoxType(typeId maps value)
        | ViewType value -> ViewType(typeId maps value)
        | MutViewType value -> MutViewType(typeId maps value)
        | SpanType value -> SpanType(typeId maps value)
        | MutableSpanType value -> MutableSpanType(typeId maps value)
        | ListType value -> ListType(typeId maps value)
        | SmallListType(value, policy, length) ->
            SmallListType(typeId maps value, typeId maps policy, extent maps length)
        | SmallListIteratorType value -> SmallListIteratorType(typeId maps value)
        | OwnedArrayType value -> OwnedArrayType(typeId maps value)
        | SharedType value -> SharedType(typeId maps value)
        | WeakType value -> WeakType(typeId maps value)
        | AtomicType value -> AtomicType(typeId maps value)
        | RawPointerType(pointer, value) -> RawPointerType(pointer, typeId maps value)
        | CFunctionPointerType(convention, values, result) ->
            CFunctionPointerType(convention, List.map (typeId maps) values, typeId maps result)
        | CallableType value -> CallableType(callable maps value)
        | FailureSetType members -> FailureSetType(List.map (typeId maps) members)

    let definition maps (value: SemanticTypeDefinition) =
        let mappedId = typeId maps value.TypeId

        let mappedKind =
            match kind maps value.Kind with
            | CallableType contract ->
                CallableType(Map.tryFind mappedId maps.CallableContracts |> Option.defaultValue contract)
            | kind -> kind

        { value with
            TypeId = mappedId
            Kind = mappedKind
            Fields = List.map (field maps) value.Fields
            Cases = List.map (case maps) value.Cases
            FiniteScalar =
                value.FiniteScalar
                |> Option.map (fun value ->
                    { value with
                        IntegerType = typeId maps value.IntegerType }) }

    let template maps (value: SemanticTypeTemplate) =
        { value with
            Definition = definition maps value.Definition
            Parameters = List.map (parameter maps) value.Parameters
            Constraints = List.map (constraint' maps) value.Constraints }

    let alias maps (value: SemanticTypeAlias) =
        { value with
            Parameters = List.map (parameter maps) value.Parameters
            TargetTypeId = typeId maps value.TargetTypeId }

    let constructor maps (value: SemanticTypeConstructor) =
        { value with
            TypeId = typeId maps value.TypeId
            TemplateTypeId = typeId maps value.TemplateTypeId
            Arguments = List.map (Option.map (typeId maps)) value.Arguments }

    let application maps (value: SemanticTypeApplication) =
        { value with
            TypeId = typeId maps value.TypeId
            TemplateTypeId = typeId maps value.TemplateTypeId
            Arguments = List.map (typeId maps) value.Arguments
            FieldIds =
                value.FieldIds
                |> List.map (fun (source, target) -> fieldId maps source, fieldId maps target)
            CaseIds =
                value.CaseIds
                |> List.map (fun (source, target) -> caseId maps source, caseId maps target) }

    let array maps (value: SemanticFixedArray) =
        { value with
            TypeId = typeId maps value.TypeId
            ElementTypeId = typeId maps value.ElementTypeId
            Length = extent maps value.Length }

    let associatedSelection maps (value: AssociatedConstantSelection) =
        { value with
            Subject = typeId maps value.Subject
            Arguments = List.map (typeId maps) value.Arguments }

    let unary maps =
        function
        | BoundRetainedCallbackFinish target -> BoundRetainedCallbackFinish(functionId maps target)
        | BoundProcessArgumentCount target -> BoundProcessArgumentCount(functionId maps target)
        | BoundProcessArgument target -> BoundProcessArgument(functionId maps target)
        | operation -> operation

    let binary maps =
        function
        | BoundRetainedCallbackStart target -> BoundRetainedCallbackStart(functionId maps target)
        | BoundScopeSpawn target -> BoundScopeSpawn(functionId maps target)
        | BoundStructuredChildStart target -> BoundStructuredChildStart(functionId maps target)
        | operation -> operation

    let rec scalarTerm maps (value: ScalarConstantTerm) =
        { ValueType = typeId maps value.ValueType
          Expression =
            match value.Expression with
            | ScalarValue value -> ScalarValue value
            | ScalarParameter value -> ScalarParameter(typeId maps value)
            | ScalarAssociatedConstant value -> ScalarAssociatedConstant(associatedSelection maps value)
            | ScalarUnary(operation, value) -> ScalarUnary(unary maps operation, scalarTerm maps value)
            | ScalarBinary(left, operation, right) ->
                ScalarBinary(scalarTerm maps left, binary maps operation, scalarTerm maps right) }

    let constantArgument maps (value: SemanticConstantArgument) =
        { TypeId = typeId maps value.TypeId
          Term = scalarTerm maps value.Term }

    let takeFailure maps =
        function
        | Returned -> Returned
        | Transferred value -> Transferred(typeId maps value)
        | Discharged value -> Discharged(functionId maps value)
        | EnvironmentDischarged value -> EnvironmentDischarged(typeId maps value)
        | Committed value -> Committed(functionId maps value)
        | Invoked value -> Invoked(typeId maps value)

    let takeFailures maps values =
        values
        |> List.map (fun (index, values) -> index, List.map (takeFailure maps) values)

    let opaqueAccess maps (value: OpaqueAccess) =
        { Construction = Set.map (typeId maps) value.Construction
          Fields =
            value.Fields
            |> Set.map (fun (owner, field) -> typeId maps owner, fieldId maps field)
          Operations =
            value.Operations
            |> Set.map (fun (owner, field, mode, operation) -> typeId maps owner, fieldId maps field, mode, operation) }

    let importedFunction maps (value: ImportedFunction) =
        { value with
            FunctionId = functionId maps value.FunctionId
            BodyId = bodyId maps value.BodyId
            OwnerTypeId = Option.map (typeId maps) value.OwnerTypeId
            ParameterTypes = List.map (typeId maps) value.ParameterTypes
            TakeFailureDispositions = takeFailures maps value.TakeFailureDispositions
            ResultType = typeId maps value.ResultType
            FailureType = Option.map (typeId maps) value.FailureType
            OpaqueAccess = Option.map (opaqueAccess maps) value.OpaqueAccess }

    let importedTemplate maps (value: ImportedGenericFunction) =
        { value with
            Function = importedFunction maps value.Function
            GenericParameters = List.map (parameter maps) value.GenericParameters
            GenerativeParameter = Option.map (typeId maps) value.GenerativeParameter
            Constraints = List.map (constraint' maps) value.Constraints }

    let functionApplication maps (value: SemanticFunctionApplication) =
        { value with
            FunctionId = functionId maps value.FunctionId
            BodyId = bodyId maps value.BodyId
            TemplateFunctionId = functionId maps value.TemplateFunctionId
            Arguments = List.map (typeId maps) value.Arguments
            GenerativeDomain = Option.map (typeId maps) value.GenerativeDomain
            LocalIds =
                value.LocalIds
                |> List.map (fun (source, target) -> localId maps source, localId maps target) }

    let interfaceMethod maps (value: SemanticInterfaceMethod) =
        { value with
            // A slot remains its declaration's ID. Only concrete application
            // targets and a selected default body participate in migration.
            GenericParameters = List.map (parameter maps) value.GenericParameters
            Constraints = List.map (constraint' maps) value.Constraints
            ParameterTypes = List.map (typeId maps) value.ParameterTypes
            TakeFailureDispositions = takeFailures maps value.TakeFailureDispositions
            ResultType = typeId maps value.ResultType
            FailureType = Option.map (typeId maps) value.FailureType
            DefaultImplementation = Option.map (functionId maps) value.DefaultImplementation }

    let interface' mapConstant maps (value: SemanticInterface<'Constant>) =
        { value with
            SelfTypeId = typeId maps value.SelfTypeId
            SelfKind = genericKind maps value.SelfKind
            Parameters = List.map (parameter maps) value.Parameters
            Constraints = List.map (constraint' maps) value.Constraints
            AssociatedTypes =
                value.AssociatedTypes
                |> List.map (fun (name, subject, value) -> name, typeId maps subject, Option.map (typeId maps) value)
            AssociatedConstructors =
                value.AssociatedConstructors
                |> List.map (fun (name, subject, value) -> name, parameter maps subject, Option.map (typeId maps) value)
            AssociatedConsts =
                value.AssociatedConsts
                |> List.map (fun (name, subject, value) -> name, typeId maps subject, Option.map mapConstant value)
            Methods = List.map (interfaceMethod maps) value.Methods }

    let conformance mapExpression maps (value: SemanticConformance) =
        { value with
            Parameters = List.map (parameter maps) value.Parameters
            Constraints = List.map (constraint' maps) value.Constraints
            TargetTypeId = typeId maps value.TargetTypeId
            InterfaceArguments = List.map (typeId maps) value.InterfaceArguments
            AssociatedTypes = value.AssociatedTypes |> List.map (fun (name, value) -> name, typeId maps value)
            AssociatedConstructors =
                value.AssociatedConstructors
                |> List.map (fun (name, value) -> name, typeId maps value)
            AssociatedConsts =
                value.AssociatedConsts
                |> List.map (fun (name, value) -> name, mapExpression value)
            MethodBindings =
                value.MethodBindings
                |> List.map (fun value ->
                    { value with
                        Target = functionId maps value.Target }) }
