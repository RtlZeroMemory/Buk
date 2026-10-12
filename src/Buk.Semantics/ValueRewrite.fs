// What this file is:
// ValueRewrite, the one total rewriter of binder store values (PERF-IDENTITY-001 FRONT2, T4.7 d).
// What it does:
// Rebuilds any value a layered binder store holds (records, unions, tuples, lists, options,
// arrays, maps and sets of them, nested layered stores) with every dense identity passed
// through an IdentityMapping and every source range through its range mapping; bound functions,
// expressions and statements go through BoundRewrite, their owner.
// Why and how:
// A body product kept across requests logs its store writes as boxed data. Replaying it in a
// later binding of the package must translate those values exactly as BoundRewrite translates
// the bound tree, for value types that number in the dozens. A per-type plan built once by
// reflection (compiled accessors and constructors) visits every field, so no identity or range
// can be missed when a field is added; an unchanged value is returned as the same object. A type
// the plan cannot see through (a function, an unknown class) fails closed (BND006) instead of
// being copied unchanged.
// Reentrant synchronization publishes complete metadata plans; failed construction clears
// descendants that captured a placeholder. Actual value traversal runs outside that lock.
namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Linq.Expressions
open System.Reflection
open Microsoft.FSharp.Reflection
open Buk.Base

/// One translation of store values: identities and ranges, the scope a nested layered store is
/// rebuilt in, and the copies of mutable records made so far. A mutable record (an application
/// draft held by both a row list and an index) is always copied, once per translation, so the
/// stores that shared it share its copy and a later in-place mutation never reaches the source.
/// `References` names, per record type, the values that are references to an entity of the
/// frozen declaration layer (a template's function header): such a value is not rebuilt but
/// resolved, so a stale copy of the layer never enters the stores.
type internal ValueTranslation =
    { Mapping: IdentityMapping
      Scope: LayerScope
      Copies: Dictionary<obj, obj>
      References: IReadOnlyDictionary<Type, obj -> obj option> }

// What this module is:
// The constructor of one store-value translation context.
// What it does:
// Starts the mutable-record copy memo under the current identity mapping, layer scope and
// declaration references. Why and how: every replay owns its copies so shared retained drafts
// cannot be mutated by the new binding.
module internal ValueTranslation =
    let create mapping scope references =
        { Mapping = mapping
          Scope = scope
          Copies = Dictionary<obj, obj>(HashIdentity.Reference)
          References = references }

[<RequireQualifiedAccess>]
module internal ValueRewrite =
    type private Plan = ValueTranslation -> obj -> obj

    let private planGate = obj ()
    let private plans = Dictionary<Type, Plan option>()
    let private unsupported = HashSet<Type>()
    let private dependencies = Dictionary<Type, HashSet<Type>>()
    let private building = Stack<Type>()

    let private flags =
        BindingFlags.Public ||| BindingFlags.NonPublic ||| BindingFlags.Instance

    let private getter (property: PropertyInfo) : Func<obj, obj> =
        let value = Expression.Parameter(typeof<obj>, "value")

        let body =
            Expression.Convert(
                Expression.Property(Expression.Convert(value, property.DeclaringType), property),
                typeof<obj>
            )

        Expression.Lambda<Func<obj, obj>>(body, value).Compile()

    let private arguments (types: Type array) (values: ParameterExpression) =
        types
        |> Array.mapi (fun index parameter ->
            Expression.Convert(Expression.ArrayIndex(values, Expression.Constant index), parameter) :> Expression)

    let private recordConstructor (recordType: Type) (fields: PropertyInfo array) : Func<obj array, obj> =
        let types = fields |> Array.map _.PropertyType

        let constructor =
            recordType.GetConstructors(flags)
            |> Array.find (fun candidate -> candidate.GetParameters() |> Array.map _.ParameterType = types)

        let values = Expression.Parameter(typeof<obj array>, "values")

        let body =
            Expression.Convert(Expression.New(constructor, arguments types values), typeof<obj>)

        Expression.Lambda<Func<obj array, obj>>(body, values).Compile()

    let private unionConstructor (case: UnionCaseInfo) (fields: PropertyInfo array) : Func<obj array, obj> =
        let types = fields |> Array.map _.PropertyType

        let factory = FSharpValue.PreComputeUnionConstructorInfo(case, true)
        let values = Expression.Parameter(typeof<obj array>, "values")

        let body =
            Expression.Convert(Expression.Call(factory, arguments types values), typeof<obj>)

        Expression.Lambda<Func<obj array, obj>>(body, values).Compile()

    let private identityTypes: (Type * (IdentityMapping -> obj -> obj)) list =
        [ typeof<TypeId>, (fun mapping value -> box (mapping.Type(unbox value)))
          typeof<FieldId>, (fun mapping value -> box (mapping.Field(unbox value)))
          typeof<CaseId>, (fun mapping value -> box (mapping.Case(unbox value)))
          typeof<FunctionId>, (fun mapping value -> box (mapping.Function(unbox value)))
          typeof<BodyId>, (fun mapping value -> box (mapping.Body(unbox value)))
          typeof<LocalId>, (fun mapping value -> box (mapping.Local(unbox value)))
          typeof<CleanupId>, (fun mapping value -> box (mapping.Cleanup(unbox value)))
          typeof<InterfaceId>, (fun mapping value -> box (mapping.Interface(unbox value)))
          typeof<ConformanceId>, (fun mapping value -> box (mapping.Conformance(unbox value)))
          typeof<TextRange>, (fun mapping value -> box (mapping.Range(unbox value))) ]

    // Types whose values hold no identity and no range.
    let private inert (valueType: Type) =
        valueType.IsPrimitive
        || valueType.IsEnum
        || valueType = typeof<string>
        || valueType = typeof<decimal>
        || valueType = typeof<SourceFileId>
        || valueType = typeof<ModuleId>
        || valueType = typeof<ContentHash>
        || valueType = typeof<StableKey>
        || valueType = typeof<ImmutableBytes>

    // The declared type of a value: a union case's own class stands for its union.
    let private declared (valueType: Type) =
        if not (isNull valueType.BaseType) && FSharpType.IsUnion(valueType.BaseType, true) then
            valueType.BaseType
        else
            valueType

    let rec private planOf (valueType: Type) : Plan option =
        // Monitor is reentrant: recursive schemas may capture their own placeholder, but
        // another translator cannot obtain it before construction completes. Traversal runs
        // after this lock is released; no compiler request or backend work is serialized here.
        lock planGate (fun () ->
            if building.Count > 0 then
                dependencies[building.Peek()].Add valueType |> ignore

            match plans.TryGetValue valueType with
            | true, plan -> plan
            | _ ->
                let pending = ref None

                let deferred: Plan =
                    fun translation value ->
                        match pending.Value with
                        | Some plan -> plan translation value
                        | None -> invalidOp $"BND006 a binder store plan for {valueType.FullName} is incomplete"

                plans[valueType] <- Some deferred
                dependencies[valueType] <- HashSet()
                building.Push valueType

                try
                    try
                        let plan = build valueType
                        pending.Value <- plan
                        plans[valueType] <- plan
                        plan
                    finally
                        building.Pop() |> ignore
                with _ ->
                    // A completed descendant can capture this abandoned placeholder, so
                    // removing just the failed root would still publish poisoned plans.
                    plans.Clear()
                    dependencies.Clear()
                    unsupported.Clear()
                    reraise ())

    and private fieldPlan (valueType: Type) : Plan option =
        if inert valueType then None else planOf valueType

    and private rebuild
        (getters: Func<obj, obj> array)
        (fieldPlans: Plan option array)
        (make: Func<obj array, obj>)
        : Plan =
        fun translation value ->
            let values = Array.zeroCreate getters.Length
            let mutable changed = false

            for index = 0 to getters.Length - 1 do
                let field = getters[index].Invoke value

                let rewritten =
                    match fieldPlans[index] with
                    | Some plan when not (isNull field) -> plan translation field
                    | _ -> field

                if not (obj.ReferenceEquals(rewritten, field)) then
                    changed <- true

                values[index] <- rewritten

            if changed then make.Invoke values else value

    and private build (valueType: Type) : Plan option =
        match identityTypes |> List.tryFind (fun (candidate, _) -> candidate = valueType) with
        | Some(_, rewrite) -> Some(fun translation value -> rewrite translation.Mapping value)
        | None when inert valueType -> None
        // A field typed `obj` is translated by the runtime type of its value.
        | None when valueType = typeof<obj> -> Some(fun translation value -> dynamic translation value)
        | None when valueType = typeof<BoundFunction> ->
            Some(fun translation value -> box (BoundRewrite.function' translation.Mapping (unbox value)))
        | None when valueType = typeof<BoundExpression> ->
            Some(fun translation value -> box (BoundRewrite.expression translation.Mapping (unbox value)))
        | None when typeof<BoundStatement>.IsAssignableFrom valueType ->
            Some(fun translation value -> box (BoundRewrite.statement translation.Mapping (unbox value)))
        | None when valueType.IsArray ->
            match fieldPlan (valueType.GetElementType()) with
            | None -> None
            | Some element ->
                Some(fun translation value ->
                    let source = value :?> Array
                    let target = Array.CreateInstance(valueType.GetElementType(), source.Length)
                    let mutable changed = false

                    for index = 0 to source.Length - 1 do
                        let item = source.GetValue index

                        let rewritten = if isNull item then item else element translation item

                        if not (obj.ReferenceEquals(rewritten, item)) then
                            changed <- true

                        target.SetValue(rewritten, index)

                    if changed then box target else value)
        | None when
            valueType.IsGenericType
            && valueType.GetGenericTypeDefinition() = typedefof<list<_>>
            ->
            let elementType = valueType.GetGenericArguments()[0]

            match fieldPlan elementType with
            | None -> None
            | Some element ->
                let empty =
                    valueType.GetProperty("Empty", BindingFlags.Public ||| BindingFlags.Static).GetValue null

                let cons = valueType.GetMethod("Cons", BindingFlags.Public ||| BindingFlags.Static)

                Some(fun translation value ->
                    let items = (value :?> Collections.IEnumerable) |> Seq.cast<obj> |> Seq.toArray

                    let rewritten =
                        items
                        |> Array.map (fun item -> if isNull item then item else element translation item)

                    if Array.forall2 (fun left right -> obj.ReferenceEquals(left, right)) items rewritten then
                        value
                    else
                        Array.foldBack (fun item tail -> cons.Invoke(null, [| item; tail |])) rewritten empty)
        | None when
            valueType.IsGenericType
            && (valueType.GetGenericTypeDefinition() = typedefof<Map<_, _>>
                || valueType.GetGenericTypeDefinition() = typedefof<Set<_>>)
            ->
            let isMap = valueType.GetGenericTypeDefinition() = typedefof<Map<_, _>>

            let elementType =
                if isMap then
                    typedefof<KeyValuePair<_, _>>.MakeGenericType(valueType.GetGenericArguments())
                else
                    valueType.GetGenericArguments()[0]

            let parts = valueType.GetGenericArguments() |> Array.map fieldPlan

            if parts |> Array.forall Option.isNone then
                None
            else
                let tupleType =
                    if isMap then
                        FSharpType.MakeTupleType(valueType.GetGenericArguments())
                    else
                        elementType

                let constructor =
                    valueType.GetConstructor([| typedefof<seq<_>>.MakeGenericType [| tupleType |] |])

                let keyProperty = if isMap then elementType.GetProperty "Key" else null
                let valueProperty = if isMap then elementType.GetProperty "Value" else null

                Some(fun translation value ->
                    let rewrite (plan: Plan option) item =
                        match plan with
                        | Some plan when not (isNull item) -> plan translation item
                        | _ -> item

                    let items = (value :?> Collections.IEnumerable) |> Seq.cast<obj> |> Seq.toArray
                    let mutable changed = false

                    let rebuilt =
                        items
                        |> Array.map (fun item ->
                            if isMap then
                                let key = keyProperty.GetValue item
                                let entry = valueProperty.GetValue item
                                let key' = rewrite parts[0] key
                                let entry' = rewrite parts[1] entry

                                if not (obj.ReferenceEquals(key, key') && obj.ReferenceEquals(entry, entry')) then
                                    changed <- true

                                FSharpValue.MakeTuple([| key'; entry' |], tupleType)
                            else
                                let item' = rewrite parts[0] item

                                if not (obj.ReferenceEquals(item, item')) then
                                    changed <- true

                                item')

                    if not changed then
                        value
                    else
                        let typed = Array.CreateInstance(tupleType, rebuilt.Length)
                        rebuilt |> Array.iteri (fun index item -> typed.SetValue(item, index))
                        constructor.Invoke [| typed |])
        | None when
            valueType.IsGenericType
            && (valueType.GetGenericTypeDefinition() = typedefof<LayerList<_>>
                || valueType.GetGenericTypeDefinition() = typedefof<LayerSet<_>>
                || valueType.GetGenericTypeDefinition() = typedefof<LayerMap<_, _>>)
            ->
            // A nested store: rebuilt with translated contents in the translation's scope; the
            // map that receives it places it (its locator).
            let definition = valueType.GetGenericTypeDefinition()
            let arguments' = valueType.GetGenericArguments()

            let contentType =
                if definition = typedefof<LayerList<_>> then
                    typedefof<ResizeArray<_>>.MakeGenericType arguments'
                elif definition = typedefof<LayerSet<_>> then
                    typedefof<HashSet<_>>.MakeGenericType arguments'
                else
                    typedefof<Dictionary<_, _>>.MakeGenericType arguments'

            let constructor = valueType.GetConstructor([| typeof<LayerScope>; contentType |])

            let elementType =
                if definition = typedefof<LayerMap<_, _>> then
                    typedefof<KeyValuePair<_, _>>.MakeGenericType arguments'
                else
                    arguments'[0]

            let parts = arguments' |> Array.map fieldPlan

            Some(fun translation value ->
                let rewrite (plan: Plan option) item =
                    match plan with
                    | Some plan when not (isNull item) -> plan translation item
                    | _ -> item

                let content = Activator.CreateInstance contentType

                let add =
                    contentType.GetMethod(
                        "Add",
                        Seq.toArray (
                            if definition = typedefof<LayerMap<_, _>> then
                                arguments'
                            else
                                [| elementType |]
                        )
                    )

                for item in (value :?> Collections.IEnumerable) |> Seq.cast<obj> do
                    if definition = typedefof<LayerMap<_, _>> then
                        let key = elementType.GetProperty("Key").GetValue item
                        let entry = elementType.GetProperty("Value").GetValue item

                        add.Invoke(content, [| rewrite parts[0] key; rewrite parts[1] entry |])
                        |> ignore
                    else
                        add.Invoke(content, [| rewrite parts[0] item |]) |> ignore

                constructor.Invoke [| translation.Scope; content |])
        | None when FSharpType.IsTuple valueType ->
            let elements = FSharpType.GetTupleElements valueType
            let reader = FSharpValue.PreComputeTupleReader valueType
            let make = FSharpValue.PreComputeTupleConstructor valueType
            let parts = elements |> Array.map fieldPlan

            if parts |> Array.forall Option.isNone then
                None
            else
                Some(fun translation value ->
                    let items = reader value
                    let mutable changed = false

                    let rewritten =
                        items
                        |> Array.mapi (fun index item ->
                            let item' =
                                match parts[index] with
                                | Some plan when not (isNull item) -> plan translation item
                                | _ -> item

                            if not (obj.ReferenceEquals(item, item')) then
                                changed <- true

                            item')

                    if changed then make rewritten else value)
        | None when FSharpType.IsRecord(valueType, true) ->
            let fields = FSharpType.GetRecordFields(valueType, true)
            let parts = fields |> Array.map (fun field -> fieldPlan field.PropertyType)

            if fields |> Array.exists _.CanWrite then
                // A mutable record is copied even when no field changes (see ValueTranslation).
                let getters = fields |> Array.map getter
                let make = recordConstructor valueType fields

                Some(fun translation value ->
                    match translation.Copies.TryGetValue value with
                    | true, copy -> copy
                    | _ ->
                        let values =
                            Array.init getters.Length (fun index ->
                                let field = getters[index].Invoke value

                                match parts[index] with
                                | Some plan when not (isNull field) -> plan translation field
                                | _ -> field)

                        let copy = make.Invoke values
                        translation.Copies[value] <- copy
                        copy)
            elif parts |> Array.forall Option.isNone then
                None
            else
                let structural =
                    rebuild (fields |> Array.map getter) parts (recordConstructor valueType fields)

                Some(fun translation value ->
                    match translation.References.TryGetValue valueType with
                    | true, resolve ->
                        match resolve value with
                        | Some resolved -> resolved
                        | None -> structural translation value
                    | _ -> structural translation value)
        | None when FSharpType.IsUnion(valueType, true) ->
            let cases = FSharpType.GetUnionCases(valueType, true)
            let tag = FSharpValue.PreComputeUnionTagReader(valueType, true)

            let casePlans =
                cases
                |> Array.map (fun case ->
                    let fields = case.GetFields()
                    let parts = fields |> Array.map (fun field -> fieldPlan field.PropertyType)

                    if parts |> Array.forall Option.isNone then
                        None
                    else
                        Some(rebuild (fields |> Array.map getter) parts (unionConstructor case fields)))

            if casePlans |> Array.forall Option.isNone then
                None
            else
                Some(fun translation value ->
                    match casePlans[tag value] with
                    | Some plan -> plan translation value
                    | None -> value)
        | None ->
            unsupported.Add valueType |> ignore
            Some(fun _ _ -> invalidOp $"BND006 a binder store value of type {valueType.FullName} cannot be translated")

    and private dynamic (translation: ValueTranslation) (value: obj) =
        if isNull value then
            value
        else
            match planOf (declared (value.GetType())) with
            | Some plan -> plan translation value
            | None -> value

    /// Translates one boxed store value (null and inert values are returned unchanged).
    let value (translation: ValueTranslation) (value: obj) = dynamic translation value

    /// Test seam: build every registered store's complete field plan, including empty stores
    /// and absent union cases. Unsupported types still fail only when a value reaches them.
    let uncovered (storeTypes: Type seq) =
        lock planGate (fun () ->
            let pending = Stack<Type>(storeTypes)
            let reached = HashSet<Type>()
            let missing = ResizeArray<string>()

            while pending.Count > 0 do
                let valueType = pending.Pop()

                if reached.Add valueType then
                    planOf valueType |> ignore

                    if unsupported.Contains valueType then
                        missing.Add valueType.FullName

                    for child in dependencies[valueType] do
                        pending.Push child

            missing |> Seq.sort |> Seq.toList)
