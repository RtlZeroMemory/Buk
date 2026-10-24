// What this file is:
// ProjectionConformanceVerify checks projected conformance meaning.
// What it does:
// Matches executable generic contracts and associated relations against exact interface applications.
// Why and how:
// An explicit relation resolver supplies facts; scalar substitutions use Meta through a fresh
// context-owned identity adapter, and this phase never loads archives. The facts a conformance is
// verified against that do not depend on the conformance (the scalar declaration budget, the
// application and array indexes, constant parameters and terms, associated type slots) form one
// verification context, built once per selection and shared by every conformance it verifies.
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

/// The selection every conformance of one context is verified against, with the facts that do not
/// depend on the conformance computed once (PERF-VERIFY-001 T3.13). Each fact is a pure function of
/// the context's inputs, so verifying a conformance against it is verifying it against those inputs.
[<NoEquality; NoComparison>]
type ConformanceVerificationContext =
    private
        { Relation: ContentHash -> RelationDescriptor option
          ByKey: Map<StableKey, DeclarationContract>
          Applications: Map<StableKey, TypeApplicationContract>
          FixedArrays: Map<StableKey, FixedArrayContract>
          GenericDefinitions: Map<StableKey, GenericDefinition>
          FunctionApplications: GenericFunctionApplication list
          Conformances: ConformanceContract list
          // The shared scalar declaration budget, checked before each conformance.
          Budget: Result<unit, BkiError>
          ConstantParameterTypes: Map<StableKey, StableKey>
          ConstantTerms: Map<StableKey, ScalarConstantTermContract>
          AssociatedTypeSlots: Set<StableKey> }

module internal ProjectionConformanceVerify =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex
    open ProjectionIndexVerify

    let genericDefinitionMatchesDeclaration
        capsuleHash
        capsuleDefinitionKey
        (definition: GenericDefinition)
        (declaration: DeclarationContract)
        =
        match declaration with
        | { Shape = FunctionDeclaration contract
            GenericCapsule = contractCapsule
            CodeSymbol = None
            Relations = relations } ->
            (definition.DefinitionKey <> capsuleDefinitionKey
             || contractCapsule = Some capsuleHash)
            && (contract.GenericParameters |> List.map snd) = definition.GenericParameters
            && contract.GenerativeParameter = definition.GenerativeParameter
            && contract.Constraints = definition.Constraints
            && contract.Parameters = definition.Parameters
            && contract.ResultType = definition.ResultType
            && contract.FailureType = definition.FailureType
            && contract.IsCleanup = definition.IsCleanup
            && contract.UnsafeCallerObligation = definition.UnsafeCallerObligation
            && contract.CompilerPrimitive = definition.CompilerPrimitive
            && contract.ConcurrencyPrimitive = definition.ConcurrencyPrimitive
            && contract.RuntimeLinkRole = definition.RuntimeLinkRole
            && contract.HasReceiver = (definition.Parameters
                                       |> List.tryHead
                                       |> Option.exists (fun parameter -> parameter.Name = "self"))
            && contract.Pure = definition.Pure
            && contract.NoAlloc = definition.NoAlloc
            && contract.NonBlocking = definition.NonBlocking
            && contract.Effects = definition.Effects
            && contract.MayPanic = definition.MayPanic
            && contract.MayTrap = definition.MayTrap
            && contract.ActualExecution = definition.ActualExecution
            && contract.Execution = definition.Execution
            && contract.EntersRuntimeHost = definition.EntersRuntimeHost
            && contract.TakeFailureDispositions = definition.TakeFailureDispositions
            && relations = definition.Relations
            && contract.Accesses = definition.Accesses
            && contract.OpaqueAccess = definition.OpaqueAccess
            && contract.LockOrder = definition.LockOrder
        | _ -> false

    /// The EL1 HoldsNoView reading of a projected type (BorrowClassifier.mayHoldViewOver over
    /// stable keys), so a source-free conformance compares only the Take transfers whose input
    /// can hold a view (ruling B4), as the source side does. A state is a key under the
    /// generic substitution of the declarations entered on its path. Every key this reader
    /// cannot place (an unbound parameter, a type constructor, an inline opaque, a builtin
    /// other than a scalar, a declaration re-entered under another substitution, or past the
    /// work budget) may hold a view: the transfer is then compared (fail-closed).
    let private projectedClassifier
        (byKey: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        (fixedArrays: Map<StableKey, FixedArrayContract>)
        =
        let mutable work = 0

        let resolve (substitutions: Map<StableKey, StableKey>) key =
            let rec follow seen key =
                match Map.tryFind key substitutions with
                | Some replacement when not (Set.contains replacement seen) ->
                    follow (Set.add replacement seen) replacement
                | _ -> key

            follow (Set.singleton key) key

        let builtin key =
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

        let unknown = Some(BorrowPlain None)

        // A scalar holds nothing; every other builtin read here is placed by its arm below.
        let scalar identity =
            match identity with
            | I8
            | I16
            | I32
            | I64
            | ISize
            | U8
            | U16
            | U32
            | U64
            | USize
            | F32
            | F64
            | Bool
            | Rune
            | Unit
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
            | BuiltinTypeIdentity.StringView
            | BuiltinTypeIdentity.Allocator
            | BuiltinTypeIdentity.AllocError
            | BuiltinTypeIdentity.Box
            | BuiltinTypeIdentity.View
            | BuiltinTypeIdentity.MutView
            | BuiltinTypeIdentity.Span
            | BuiltinTypeIdentity.MutableSpan
            | BuiltinTypeIdentity.List
            | BuiltinTypeIdentity.SmallList
            | BuiltinTypeIdentity.SmallListIterator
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
            | BuiltinTypeIdentity.Uninit -> false

        let declaration substitutions (type': TypeDeclarationContract) =
            let at key = substitutions, key

            let fields (values: FieldContract list) =
                values |> List.map (fun field -> field.Name, at field.TypeKey)

            let cases () =
                type'.Cases |> List.map (fun case -> case.Name, fields case.Fields)

            match type'.Kind with
            | StructContract
            | EnumContract
            | UnionContract -> Some(BorrowComposite(false, false, fields type'.Fields, cases (), []))
            | FailureSetContract _ -> Some(BorrowComposite(false, false, fields type'.Fields, cases (), []))
            | ViewStructContract -> Some(BorrowComposite(true, false, fields type'.Fields, cases (), []))
            | TupleContract elements ->
                Some(BorrowComposite(false, false, fields type'.Fields, cases (), elements |> List.map at))
            | OpaqueContract representation ->
                Some(BorrowComposite(false, true, fields type'.Fields, cases (), [ at representation ]))
            | FlagsEnumContract
            | CFunctionPointerContract _ -> Some(BorrowPlain(Some []))
            | CallableTypeContract _ -> Some(BorrowLender None)
            | OpaqueInlineContract
            | ScalarConstantArgumentContract _ -> unknown

        let applied substitutions (application: TypeApplicationContract) =
            let payload () =
                match application.ArgumentKeys with
                | payload :: _ -> Some [ substitutions, payload ]
                | [] -> None

            if not application.HoleIndexes.IsEmpty then
                unknown
            else
                match builtin application.TemplateKey with
                | Some(View | Span | Ptr | MutPtr | NullablePtr | NullableMutPtr) -> Some(BorrowLeaf false)
                | Some(MutView | MutableSpan) -> Some(BorrowLeaf true)
                | Some(Box | List | SmallList | SmallListIterator | OwnedArray | Atomic | Shared) ->
                    payload () |> Option.map (Some >> BorrowLender) |> Option.orElse unknown
                | Some Weak -> payload () |> Option.map (Some >> BorrowPlain) |> Option.orElse unknown
                | Some _ -> unknown
                | None ->
                    match Map.tryFind application.TemplateKey byKey with
                    | Some { Shape = TypeDeclaration type' } when
                        type'.GenericParameters.Length = application.ArgumentKeys.Length
                        ->
                        let bindings =
                            List.zip
                                (type'.GenericParameters |> List.map snd)
                                (application.ArgumentKeys |> List.map (resolve substitutions))

                        // A declaration re-entered under another binding of its own
                        // parameters is not followed further.
                        let conflicting =
                            bindings
                            |> List.exists (fun (parameter, argument) ->
                                Map.tryFind parameter substitutions
                                |> Option.exists (fun bound -> resolve substitutions bound <> argument))

                        if conflicting then
                            unknown
                        else
                            declaration
                                (bindings
                                 |> List.fold (fun state (key, value) -> Map.add key value state) substitutions)
                                type'
                    | _ -> unknown

        let describe (substitutions, key) =
            work <- work + 1
            let key = resolve substitutions key

            if work > 4096 then
                unknown
            else
                match builtin key, Map.tryFind key applications with
                | Some identity, _ when scalar identity -> None
                | Some _, _ -> unknown
                | None, Some application -> applied substitutions application
                | None, None ->
                    match Map.tryFind key byKey with
                    | Some { Shape = TypeDeclaration type' } when type'.GenericParameters.IsEmpty ->
                        declaration substitutions type'
                    | _ -> unknown

        BorrowClassifier.createOver
            (fun (substitutions, key) -> builtin (resolve substitutions key) = Some StringView)
            (fun _ -> false)
            (fun (substitutions, key) ->
                Map.tryFind (resolve substitutions key) fixedArrays
                |> Option.map (fun array ->
                    (substitutions, array.ElementTypeKey), array.Length = KnownExtentContract 0UL))
            describe

    let private projectedHoldsNoView byKey applications fixedArrays (root: StableKey) =
        (projectedClassifier byKey applications fixedArrays).HoldsNoView(Map.empty, root)

    /// The caller-default reading of a projected type: CO-R78's one caller-default source
    /// predicate over stable keys, with the same roots and edges the source side's catalog
    /// walks for `MirRelationCatalog.callerDefaultSourceOf` (MirFacts' typesHolding): a
    /// type is a caller-default source when a string view, an allocator, a view descriptor
    /// or view struct, a raw pointer, an allocation-backed owner (Box, List, OwnedArray,
    /// Shared, Weak) or a callable is reachable through fields, cases, an opaque type's
    /// representation, fixed-array elements and held payloads (a raw pointer only through
    /// fields, cases, fixed arrays and owned arrays, as on the source side). A state is a
    /// key under the generic substitution of the declarations entered on its path. Every
    /// key this reader cannot place, and a walk past its work budget, is no caller-default
    /// source: the backing is then compared (fail-closed).
    let private projectedCallerDefault
        (byKey: Map<StableKey, DeclarationContract>)
        (applications: Map<StableKey, TypeApplicationContract>)
        (fixedArrays: Map<StableKey, FixedArrayContract>)
        (root: StableKey)
        =
        let resolve (substitutions: Map<StableKey, StableKey>) key =
            let rec follow seen key =
                match Map.tryFind key substitutions with
                | Some replacement when not (Set.contains replacement seen) ->
                    follow (Set.add replacement seen) replacement
                | _ -> key

            follow (Set.singleton key) key

        let builtin key =
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

        // One declaration read under a substitution: whether it is itself a root, and the
        // states it holds, in the held-payload reading (the raw-pointer reading shares
        // them; only an application's payload edge differs, below).
        let declaration substitutions (type': TypeDeclarationContract) =
            let at key = substitutions, key

            let fields =
                (type'.Fields |> List.map (_.TypeKey >> at))
                @ (type'.Cases
                   |> List.collect (fun case -> case.Fields |> List.map (_.TypeKey >> at)))

            let children =
                match type'.Kind with
                | OpaqueContract representation when not type'.InlineOpaque -> [ at representation ]
                | TupleContract elements -> (elements |> List.map at) @ fields
                | _ -> fields

            let isRoot =
                match type'.Kind with
                | ViewStructContract
                | CallableTypeContract _ -> true
                | _ -> false

            isRoot, children

        // The root test and the held states of one state. `raw` selects the raw-pointer
        // reading, whose only roots are the raw pointers themselves.
        let step raw (substitutions, key) =
            let key = resolve substitutions key
            let at value = substitutions, value

            match builtin key with
            | Some(BuiltinTypeIdentity.StringView | BuiltinTypeIdentity.Allocator) -> not raw, []
            | Some _ -> false, []
            | None ->
                match Map.tryFind key fixedArrays with
                | Some array when array.Length <> KnownExtentContract 0UL -> false, [ at array.ElementTypeKey ]
                | Some _ -> false, []
                | None ->
                    match Map.tryFind key applications with
                    | Some application when not application.HoleIndexes.IsEmpty -> false, []
                    | Some application ->
                        let payload =
                            match application.ArgumentKeys with
                            | first :: _ -> [ at first ]
                            | [] -> []

                        match builtin application.TemplateKey with
                        | Some(View | MutView | Span | MutableSpan) -> not raw, (if raw then [] else payload)
                        | Some(Ptr | MutPtr | NullablePtr | NullableMutPtr) -> raw, []
                        | Some((Box | List | OwnedArray | Shared | Weak) as identity) ->
                            not raw, (if not raw || identity = OwnedArray then payload else [])
                        | Some(SmallList | SmallListIterator | Atomic) -> false, (if raw then [] else payload)
                        | Some _ -> false, []
                        | None ->
                            match Map.tryFind application.TemplateKey byKey with
                            | Some { Shape = TypeDeclaration type' } when
                                type'.GenericParameters.Length = application.ArgumentKeys.Length
                                ->
                                let bindings =
                                    List.zip
                                        (type'.GenericParameters |> List.map snd)
                                        (application.ArgumentKeys |> List.map (resolve substitutions))

                                let conflicting =
                                    bindings
                                    |> List.exists (fun (parameter, argument) ->
                                        Map.tryFind parameter substitutions
                                        |> Option.exists (fun bound -> resolve substitutions bound <> argument))

                                if conflicting then
                                    false, []
                                else
                                    let entered =
                                        bindings
                                        |> List.fold (fun state (name, value) -> Map.add name value state) substitutions

                                    let isRoot, children = declaration entered type'
                                    (not raw && isRoot), children
                            | _ -> false, []
                    | None ->
                        match Map.tryFind key byKey with
                        | Some { Shape = TypeDeclaration type' } when type'.GenericParameters.IsEmpty ->
                            let isRoot, children = declaration substitutions type'
                            (not raw && isRoot), children
                        | _ -> false, []

        let reaches raw =
            let mutable work = 0
            let mutable visited = Set.empty
            let mutable pending = [ (Map.empty, root) ]
            let mutable found = false

            while not found && not pending.IsEmpty && work <= 4096 do
                match pending with
                | state :: rest ->
                    pending <- rest

                    if not (Set.contains state visited) then
                        visited <- Set.add state visited
                        work <- work + 1
                        let isRoot, children = step raw state
                        found <- isRoot
                        pending <- children @ pending
                | [] -> ()

            found && work <= 4096

        reaches false || reaches true

    let private verifyConformanceInContextCore (context: ConformanceVerificationContext) conformance =
        let relation = context.Relation
        let byKey = context.ByKey
        let genericDefinitions = context.GenericDefinitions
        let functionApplications = context.FunctionApplications
        let conformances = context.Conformances

        let descriptor hashes =
            hashes
            |> List.map (fun hash ->
                match relation hash with
                | Some value -> Ok value
                | None -> Error(VerificationFailed "BKI202 relation companion is unavailable"))
            |> collect
            |> Result.bind (
                List.collect RelationDescriptor.relations
                >> RelationDescriptor.create
                >> Result.mapError (fun _ -> VerificationFailed "BKI202 invalid relation composition")
            )

        match Map.tryFind conformance.InterfaceKey byKey with
        | Some { Shape = InterfaceDeclaration interface' } ->
            let associated = conformance.AssociatedItems |> Map.ofList

            let members =
                conformance.MemberBindings
                |> List.map (fun binding -> binding.Slot, binding.Target)
                |> Map.ofList

            let associatedProjection interfaceTypeKey =
                typeApplicationKey
                    interfaceTypeKey
                    (interface'.SelfTypeKey :: (interface'.GenericParameters |> List.map snd))

            // BKI202 counts logical substitution roots (Self, interface arguments,
            // associated slots). Self-application aliases of those slots are a
            // lookup convenience for Assoc[Self, …] and must not double the budget.
            let associatedSlotSubstitutions =
                [ yield interface'.SelfTypeKey, conformance.TargetTypeKey
                  yield! List.zip (interface'.GenericParameters |> List.map snd) conformance.InterfaceArguments
                  for name, typeKey, _ in interface'.AssociatedTypes do
                      match Map.tryFind name associated with
                      | Some(AssociatedTypeContract value) -> yield typeKey, value
                      | _ -> ()
                  for name, typeKey, _, _ in interface'.AssociatedConstructors do
                      match Map.tryFind name associated with
                      | Some(AssociatedConstructorContract(_, value)) -> yield typeKey, value
                      | _ -> () ]

            let substitutionProblem =
                let substitution = associatedSlotSubstitutions |> Map.ofList

                if substitution.Count > 16384 then
                    Some "BKI202 conformance substitution exceeds the bounded graph budget"
                else
                    let completed = HashSet<StableKey>()
                    let mutable steps = 0
                    let mutable problem = None

                    for root in Map.keys substitution do
                        if problem.IsNone && not (completed.Contains root) then
                            let path = HashSet<StableKey>()
                            let mutable current = root
                            let mutable walking = true

                            while walking && problem.IsNone do
                                steps <- steps + 1

                                if steps > 65536 then
                                    problem <- Some "BKI202 conformance substitution exceeds the bounded graph budget"
                                elif completed.Contains current then
                                    walking <- false
                                elif not (path.Add current) then
                                    problem <- Some "BKI202 cyclic conformance substitution"
                                else
                                    match Map.tryFind current substitution with
                                    | Some replacement -> current <- replacement
                                    | None -> walking <- false

                            path |> Seq.iter (completed.Add >> ignore)

                    problem

            let substitution =
                [ yield! associatedSlotSubstitutions
                  for name, typeKey, _ in interface'.AssociatedTypes do
                      match Map.tryFind name associated with
                      | Some(AssociatedTypeContract value) ->
                          let projection = associatedProjection typeKey

                          if projection <> typeKey then
                              yield projection, value
                      | _ -> ()
                  for name, typeKey, _, _ in interface'.AssociatedConstructors do
                      match Map.tryFind name associated with
                      | Some(AssociatedConstructorContract(_, value)) ->
                          let projection = associatedProjection typeKey

                          if projection <> typeKey then
                              yield projection, value
                      | _ -> () ]
                |> Map.ofList

            let mutable applications = context.Applications
            let fixedArrays = context.FixedArrays

            let obligationFree initialSubstitutions root =
                let work = Stack<bool * Map<StableKey, StableKey> * StableKey>()
                let active = HashSet<Map<StableKey, StableKey> * StableKey>()
                let completed = HashSet<Map<StableKey, StableKey> * StableKey>()
                let mutable nodes = 0
                let mutable edges = 0
                let mutable environmentWork = 0L
                let mutable valid = true

                let resolve substitutions key =
                    let seen = HashSet<StableKey>()
                    let mutable current = key
                    let mutable resolving = true

                    while resolving && valid do
                        if not (seen.Add current) then
                            valid <- false
                        else
                            match Map.tryFind current substitutions with
                            | Some replacement ->
                                edges <- edges + 1
                                valid <- edges <= 65536
                                current <- replacement
                            | None -> resolving <- false

                    current

                let enqueue substitutions key =
                    edges <- edges + 1

                    if edges > 65536 then
                        valid <- false
                    else
                        work.Push(false, substitutions, key)

                enqueue initialSubstitutions root

                while work.Count > 0 && valid do
                    let exiting, substitutions, unresolved = work.Pop()
                    environmentWork <- environmentWork + int64 substitutions.Count
                    valid <- environmentWork <= 1048576L
                    let key = resolve substitutions unresolved
                    let state = substitutions, key

                    if not valid then
                        ()
                    elif exiting then
                        active.Remove state |> ignore
                        completed.Add state |> ignore
                    elif completed.Contains state then
                        ()
                    elif active.Contains state then
                        valid <- false
                    else
                        nodes <- nodes + 1
                        valid <- nodes <= 16384

                        if valid then
                            active.Add state |> ignore
                            work.Push(true, substitutions, key)

                            let builtin = BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

                            match builtin, Map.tryFind key applications, Map.tryFind key fixedArrays with
                            | Some(Box | List | OwnedArray | Shared | Weak), _, _ -> valid <- false
                            | Some _, _, _ -> ()
                            | None, _, Some array ->
                                if array.Length <> KnownExtentContract 0UL then
                                    enqueue substitutions array.ElementTypeKey
                            | None, Some application, None ->
                                match
                                    BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey)
                                with
                                | Some(Box | List | OwnedArray | Shared | Weak) -> valid <- false
                                | Some View
                                | Some MutView
                                | Some Span
                                | Some MutableSpan
                                | Some Atomic
                                | Some Ptr
                                | Some MutPtr
                                | Some NullablePtr
                                | Some NullableMutPtr
                                | Some Out
                                | Some OutPtr
                                | Some Uninit -> ()
                                | Some SmallList ->
                                    match application.ArgumentKeys with
                                    | payload :: _ -> enqueue substitutions payload
                                    | [] -> valid <- false
                                | _ ->
                                    match Map.tryFind application.TemplateKey byKey with
                                    | Some { Shape = TypeDeclaration type' } when
                                        type'.GenericParameters.Length = application.ArgumentKeys.Length
                                        ->
                                        let arguments = application.ArgumentKeys |> List.map (resolve substitutions)

                                        let substitutions =
                                            List.zip (type'.GenericParameters |> List.map snd) arguments
                                            |> List.fold
                                                (fun state (parameter, argument) -> Map.add parameter argument state)
                                                substitutions

                                        enqueue substitutions application.TemplateKey
                                    | _ -> valid <- false
                            | None, None, None ->
                                match Map.tryFind key byKey with
                                | Some { Shape = TypeDeclaration type' } ->
                                    if type'.MustDropRoot then
                                        valid <- false
                                    else
                                        match type'.Kind with
                                        // CE5: an unmarked callable is obligation-free by its type
                                        // contract (a `must_drop` one is a MustDrop root, above).
                                        | CallableTypeContract _ -> ()
                                        | OpaqueContract representation -> enqueue substitutions representation
                                        | TupleContract elements -> elements |> List.iter (enqueue substitutions)
                                        | _ -> ()

                                        type'.Fields @ (type'.Cases |> List.collect _.Fields)
                                        |> List.iter (fun field -> enqueue substitutions field.TypeKey)
                                | _ -> valid <- false

                valid

            let defaultNoopBindingValid =
                if not interface'.DefaultNoop then
                    true
                else
                    match interface'.GenericParameters, interface'.Methods, conformance.InterfaceArguments with
                    | [ _ ], [ method' ], [ payload ] when
                        conformance.MemberBindings
                        |> List.exists (fun binding ->
                            binding.Slot = method'.MemberKey && binding.Kind = DefaultFulfillment)
                        ->
                        obligationFree Map.empty payload
                    | _ -> true

            // The conformance's own constant parameters follow the selection's (the last wins).
            let constantParameterTypes =
                conformance.ConstantParameters
                |> List.fold (fun types (key, typeKey) -> Map.add key typeKey types) context.ConstantParameterTypes

            let mutable constantTerms = context.ConstantTerms

            let scalarBudget = Meta.constantBudget ()

            let constantExtent key =
                match Map.tryFind key constantTerms with
                | Some { Kind = ScalarValueContract(UnsignedConstantContract length) } -> KnownExtentContract length
                | _ -> DependentExtentContract key

            let associatedTypeSlots = context.AssociatedTypeSlots

            let substitutionEvaluator substitutions =
                let resolved = Dictionary<StableKey, StableKey>()
                let mutable nodes = 0
                let mutable edges = 0

                fun root ->
                    let active = HashSet<StableKey>()
                    let pending = Stack<bool * StableKey>()
                    let mutable problem: BkiError option = None
                    pending.Push(false, root)

                    let value key =
                        match resolved.TryGetValue key with
                        | true, replacement -> replacement
                        | false, _ -> key

                    let children key =
                        match Map.tryFind key substitutions with
                        | Some replacement when replacement = key -> []
                        | Some replacement -> [ replacement ]
                        | None ->
                            match Map.tryFind key applications, Map.tryFind key fixedArrays with
                            | Some application, _ when associatedTypeSlots.Contains application.TemplateKey ->
                                application.ArgumentKeys
                            | Some application, _ -> application.TemplateKey :: application.ArgumentKeys
                            | None, Some array ->
                                array.ElementTypeKey :: ProjectionIdentity.extentDependencies array.Length
                            | None, None ->
                                match Map.tryFind key byKey with
                                | Some { Shape = TypeDeclaration type' } ->
                                    match type'.Kind with
                                    | CallableTypeContract { ParameterKeys = parameters
                                                             ResultKey = result
                                                             FailureKey = failure } ->
                                        parameters @ [ result ] @ Option.toList failure
                                    | CFunctionPointerContract(_, parameters, result) -> parameters @ [ result ]
                                    | TupleContract elements -> elements
                                    | ScalarConstantArgumentContract term -> scalarConstantDependencies term
                                    | _ -> []
                                | _ -> []

                    while pending.Count > 0 && problem.IsNone do
                        let exiting, key = pending.Pop()

                        if resolved.ContainsKey key then
                            ()
                        elif exiting then
                            active.Remove key |> ignore

                            match Map.tryFind key substitutions with
                            | Some replacement -> resolved[key] <- value replacement
                            | None ->
                                match Map.tryFind key applications, Map.tryFind key fixedArrays with
                                | Some application, _ ->
                                    let template =
                                        if associatedTypeSlots.Contains application.TemplateKey then
                                            application.TemplateKey
                                        else
                                            value application.TemplateKey

                                    let arguments = application.ArgumentKeys |> List.map value

                                    let mappedAssociated =
                                        match Map.tryFind application.TemplateKey substitutions, arguments with
                                        | Some replacement, subject :: _ when
                                            associatedTypeSlots.Contains application.TemplateKey
                                            && replacement <> application.TemplateKey
                                            ->
                                            let expectedSubject =
                                                Map.tryFind interface'.SelfTypeKey substitutions
                                                |> Option.defaultValue interface'.SelfTypeKey

                                            if subject = expectedSubject || subject = interface'.SelfTypeKey then
                                                Some(value replacement)
                                            else
                                                None
                                        | _ -> None

                                    match mappedAssociated with
                                    | Some replacement -> resolved[key] <- replacement
                                    | None when not application.HoleIndexes.IsEmpty ->
                                        let supplied = Queue<StableKey>(arguments)
                                        let holes = application.HoleIndexes |> Set.ofList
                                        let length = application.ArgumentKeys.Length + application.HoleIndexes.Length

                                        resolved[key] <-
                                            typeConstructorKey
                                                template
                                                [ for index in 0 .. length - 1 do
                                                      if holes.Contains index then
                                                          yield None
                                                      else
                                                          yield Some(supplied.Dequeue()) ]
                                    | None ->
                                        match Map.tryFind template applications with
                                        | Some constructor when not constructor.HoleIndexes.IsEmpty ->
                                            let supplied = Queue<StableKey>(arguments)
                                            let fixedArguments = Queue<StableKey>(constructor.ArgumentKeys)
                                            let holes = constructor.HoleIndexes |> Set.ofList

                                            let length =
                                                constructor.ArgumentKeys.Length + constructor.HoleIndexes.Length

                                            resolved[key] <-
                                                if supplied.Count = constructor.HoleIndexes.Length then
                                                    typeApplicationKey
                                                        constructor.TemplateKey
                                                        [ for index in 0 .. length - 1 do
                                                              if holes.Contains index then
                                                                  yield supplied.Dequeue()
                                                              else
                                                                  yield fixedArguments.Dequeue() ]
                                                else
                                                    key
                                        | _ ->
                                            let normalized = typeApplicationKey template arguments

                                            applications <-
                                                Map.add
                                                    normalized
                                                    { TypeKey = normalized
                                                      TemplateKey = template
                                                      ArgumentKeys = arguments
                                                      HoleIndexes = [] }
                                                    applications

                                            resolved[key] <- normalized
                                | None, Some array ->
                                    resolved[key] <-
                                        fixedArrayKey
                                            (value array.ElementTypeKey)
                                            (match array.Length with
                                             | KnownExtentContract _ -> array.Length
                                             | DependentExtentContract key -> constantExtent (value key))
                                | None, None ->
                                    match Map.tryFind key byKey with
                                    | Some { Shape = TypeDeclaration type' } ->
                                        match type'.Kind with
                                        | CallableTypeContract({ Invocation = invocation
                                                                 ParameterModes = parameterModes
                                                                 ParameterKeys = parameterTypes
                                                                 ResultKey = resultType
                                                                 FailureKey = failureType
                                                                 Execution = execution
                                                                 Effects = effects
                                                                 Relations = relations
                                                                 Accesses = accesses } as callable) ->
                                            let parameters = parameterTypes |> List.map value
                                            let result = value resultType
                                            let failure = failureType |> Option.map value
                                            let referenced = parameters @ [ result ] @ Option.toList failure

                                            let identity =
                                                callableTypeIdentity
                                                    (CallableShapeContract.identityFlags callable)
                                                    invocation
                                                    parameterModes
                                                    referenced
                                                    (callableExecutionIdentity execution)
                                                    effects
                                                    (relations |> List.map ContentHash.value)
                                                    accesses

                                            match StableKey.create $"buk.structural/type/callable/{identity}" with
                                            | Ok replacement -> resolved[key] <- replacement
                                            | Error detail ->
                                                problem <-
                                                    Some(
                                                        VerificationFailed
                                                            $"BKI202 invalid substituted callable identity: {detail}"
                                                    )
                                        | CFunctionPointerContract(convention, parameters, result) ->
                                            resolved[key] <-
                                                cFunctionPointerTypeKey
                                                    convention
                                                    (parameters |> List.map value)
                                                    (value result)
                                        | ScalarConstantArgumentContract term ->
                                            match
                                                normalizeScalarConstant
                                                    scalarBudget
                                                    (fun hash ->
                                                        match relation hash with
                                                        | Some descriptor ->
                                                            Ok { Hash = hash; Descriptor = descriptor }
                                                        | None ->
                                                            Error(
                                                                VerificationFailed
                                                                    "BKI202 relation companion is unavailable"
                                                            ))
                                                    (byKey |> Map.values |> Seq.toList)
                                                    (applications |> Map.values |> Seq.toList)
                                                    (fixedArrays |> Map.values |> Seq.toList)
                                                    conformances
                                                    constantParameterTypes
                                                    substitutions
                                                    constantTerms
                                                    term
                                            with
                                            | Error error -> problem <- Some error
                                            | Ok term ->
                                                let normalized = scalarConstantKey term
                                                constantTerms <- Map.add normalized term constantTerms
                                                resolved[key] <- normalized
                                        | TupleContract elements ->
                                            resolved[key] <- elements |> List.map value |> tupleTypeKey
                                        | _ -> resolved[key] <- key
                                    | _ -> resolved[key] <- key
                        elif not (active.Add key) then
                            problem <- Some(VerificationFailed "BKI202 cyclic conformance type graph")
                        else
                            nodes <- nodes + 1
                            let nested = children key
                            edges <- edges + nested.Length

                            if nodes > 16384 || edges > 65536 then
                                problem <-
                                    Some(
                                        VerificationFailed
                                            "BKI202 conformance substitution exceeds the bounded graph budget"
                                    )
                            else
                                pending.Push(true, key)
                                nested |> List.rev |> List.iter (fun child -> pending.Push(false, child))

                    match problem with
                    | Some problem -> Error problem
                    | None -> Ok(value root)

            if substitutionProblem.IsSome then
                Error(VerificationFailed substitutionProblem.Value)
            elif not defaultNoopBindingValid then
                Error(VerificationFailed "BKI202 @default_noop cannot discharge an ownership-bearing payload")
            else
                let accessCeilingMatches required actual =
                    // AccessSummary.independent is the canonical completed empty
                    // summary; bodyless producers publish it only after their
                    // coarse parameter disposition has supplied the boundary fact.
                    let required = required |> AccessSummary.create
                    let actual = actual |> AccessSummary.create
                    let requiredAccesses = required |> AccessSummary.accesses

                    requiredAccesses.IsEmpty || AccessSummary.refines required actual

                interface'.Methods
                |> List.map (fun method' ->
                    let selected =
                        conformance.MemberBindings
                        |> List.tryFind (fun binding -> binding.Slot = method'.MemberKey)

                    let recipe =
                        Map.tryFind method'.MemberKey members
                        |> Option.bind (fun key ->
                            functionApplications
                            |> List.tryFind (fun application -> application.ApplicationKey = key))

                    // A callable contract alone cannot authorize a slot target.
                    // Check its producer owner before applying its generic recipe.
                    let selectionValid =
                        selected
                        |> Option.exists (fun binding ->
                            let target =
                                recipe |> Option.map _.TemplateKey |> Option.defaultValue binding.Target

                            let explicitOwner =
                                $"{StableKey.value conformance.ConformanceKey}/member/{method'.Name}"

                            let inherentOwnerMatches () =
                                let suffix = $"/member/{method'.Name}"
                                let key = StableKey.value target

                                if not (key.EndsWith(suffix, StringComparison.Ordinal)) then
                                    false
                                else
                                    let owner =
                                        StableKey.create (key.Substring(0, key.Length - suffix.Length))
                                        |> Result.toOption

                                    let parameters =
                                        match Map.tryFind target byKey with
                                        | Some { Shape = FunctionDeclaration contract } ->
                                            contract.GenericParameters |> List.map snd
                                        | _ ->
                                            Map.tryFind target genericDefinitions
                                            |> Option.map _.GenericParameters
                                            |> Option.defaultValue []

                                    let bindings =
                                        match recipe with
                                        | Some application when application.ArgumentKeys.Length = parameters.Length ->
                                            Some(List.zip parameters application.ArgumentKeys |> Map.ofList)
                                        | None -> Some Map.empty
                                        | _ -> None

                                    match owner, bindings with
                                    | Some owner, Some bindings when
                                        Map.containsKey owner applications
                                        || (Map.tryFind owner byKey
                                            |> Option.exists (fun declaration ->
                                                match declaration.Shape with
                                                | TypeDeclaration _ -> true
                                                | _ -> false))
                                        ->
                                        substitutionEvaluator bindings owner = Ok conformance.TargetTypeKey
                                    | _ -> false

                            match binding.Kind with
                            | ExplicitFulfillment -> StableKey.value target = explicitOwner
                            | InherentFulfillment -> inherentOwnerMatches ()
                            | DefaultFulfillment ->
                                method'.DefaultImplementation = Some target
                                || (interface'.DefaultNoop
                                    && BuiltinTypeIdentity.tryParseStableKey (
                                        StableKey.value conformance.TargetTypeKey
                                    ) = Some BuiltinTypeIdentity.Unit
                                    && (StableKey.value target = explicitOwner || target = method'.MemberKey)))

                    let boundContract =
                        Map.tryFind method'.MemberKey members
                        |> Option.bind (fun key ->
                            let key = recipe |> Option.map _.TemplateKey |> Option.defaultValue key

                            match Map.tryFind key byKey with
                            | Some { Shape = FunctionDeclaration bound
                                     Relations = boundRelations } -> Some(bound, boundRelations)
                            | _ ->
                                Map.tryFind key genericDefinitions
                                |> Option.map (fun definition ->
                                    ({ GenericParameters =
                                        definition.GenericParameters |> List.mapi (fun index key -> $"T{index}", key)
                                       GenerativeParameter = definition.GenerativeParameter
                                       Constraints = definition.Constraints
                                       IsCleanup = definition.IsCleanup
                                       HasReceiver =
                                         definition.Parameters
                                         |> List.tryHead
                                         |> Option.exists (fun parameter -> parameter.Name = "self")
                                       Parameters = definition.Parameters
                                       ResultType = definition.ResultType
                                       FailureType = definition.FailureType
                                       Pure = definition.Pure
                                       NoAlloc = definition.NoAlloc
                                       NonBlocking = definition.NonBlocking
                                       Effects = definition.Effects
                                       MayPanic = definition.MayPanic
                                       MayTrap = definition.MayTrap
                                       ActualExecution = definition.ActualExecution
                                       Execution = definition.Execution
                                       EntersRuntimeHost = definition.EntersRuntimeHost
                                       CExported = false
                                       Ffi = None
                                       UnsafeCallerObligation = definition.UnsafeCallerObligation
                                       CompilerPrimitive = definition.CompilerPrimitive
                                       ConcurrencyPrimitive = definition.ConcurrencyPrimitive
                                       RuntimeLinkRole = definition.RuntimeLinkRole
                                       Accesses = definition.Accesses
                                       OpaqueAccess = definition.OpaqueAccess
                                       LockOrder = definition.LockOrder
                                       TakeFailureDispositions = definition.TakeFailureDispositions
                                       // A capsule's relations are re-derived at instantiation.
                                       StatedRelations = false
                                       TakeRetentions = definition.TakeRetentions },
                                     definition.Relations)))
                        |> Option.bind (fun (bound, relations) ->
                            match recipe with
                            | None -> Some(bound, relations)
                            | Some application when bound.GenericParameters.Length = application.ArgumentKeys.Length ->
                                let ownerCount = bound.GenericParameters.Length - method'.GenericParameters.Length

                                if
                                    ownerCount < 0
                                    || (application.ArgumentKeys |> List.skip ownerCount)
                                       <> (method'.GenericParameters |> List.map snd)
                                then
                                    None
                                else
                                    let bindings =
                                        List.zip (bound.GenericParameters |> List.map snd) application.ArgumentKeys
                                        |> Map.ofList

                                    let evaluate = substitutionEvaluator bindings
                                    let mutable valid = true

                                    let substitute key =
                                        match evaluate key with
                                        | Ok value -> value
                                        | Error _ ->
                                            valid <- false
                                            key

                                    let normalized =
                                        { bound with
                                            GenericParameters = method'.GenericParameters
                                            Constraints =
                                                bound.Constraints
                                                |> List.map (fun constraint' ->
                                                    { constraint' with
                                                        SubjectTypeKey = substitute constraint'.SubjectTypeKey
                                                        ArgumentTypeKeys =
                                                            List.map substitute constraint'.ArgumentTypeKeys })
                                            Parameters =
                                                bound.Parameters
                                                |> List.map (fun parameter ->
                                                    { parameter with
                                                        TypeKey = substitute parameter.TypeKey })
                                            ResultType = substitute bound.ResultType
                                            FailureType = bound.FailureType |> Option.map substitute
                                            TakeFailureDispositions =
                                                bound.TakeFailureDispositions
                                                |> List.map (fun (index, values) ->
                                                    index,
                                                    values
                                                    |> List.map (function
                                                        | TransferredContract key ->
                                                            TransferredContract(substitute key)
                                                        | value -> value))
                                                |> ProjectionCodec.canonicalTakeFailures }

                                    if valid then Some(normalized, relations) else None
                            | Some _ -> None)

                    let defaultBinding =
                        selected
                        |> Option.exists (fun binding ->
                            method'.DefaultImplementation = Some binding.Target && recipe.IsNone)

                    match boundContract with
                    | _ when not selectionValid ->
                        Error(
                            VerificationFailed
                                "BKI202 conformance target does not match its fulfillment kind and owner"
                        )
                    | Some(bound, boundRelations) ->
                        let boundMethodParameters =
                            if recipe.IsSome then
                                Some bound.GenericParameters
                            elif
                                defaultBinding
                                && bound.GenericParameters.Length >= method'.GenericParameters.Length
                            then
                                Some(
                                    bound.GenericParameters
                                    |> List.skip (bound.GenericParameters.Length - method'.GenericParameters.Length)
                                )
                            elif bound.GenericParameters.Length >= conformance.GenericParameters.Length then
                                Some(bound.GenericParameters |> List.skip conformance.GenericParameters.Length)
                            else
                                None

                        let matchingGenericParameters =
                            let defaultGenericParameters =
                                [ interface'.SelfTypeKey ]
                                @ (interface'.GenericParameters |> List.map snd)
                                @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                                @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                                @ (method'.GenericParameters |> List.map snd)

                            boundMethodParameters
                            |> Option.exists (fun parameters ->
                                method'.GenericParameters.Length = parameters.Length
                                && (not defaultBinding
                                    || (bound.GenericParameters |> List.map snd) = defaultGenericParameters))

                        let boundMethodParameters = boundMethodParameters |> Option.defaultValue []

                        let methodSubstitution =
                            if matchingGenericParameters then
                                List.zip
                                    (method'.GenericParameters |> List.map snd)
                                    (boundMethodParameters |> List.map snd)
                                |> List.fold
                                    (fun current (source, target) -> Map.add source target current)
                                    substitution
                            else
                                substitution

                        let evaluateSubstitution = substitutionEvaluator methodSubstitution
                        let mutable substitutionFailure = None

                        let substitute key =
                            match evaluateSubstitution key with
                            | Ok replacement -> replacement
                            | Error problem ->
                                substitutionFailure <- Some problem
                                key

                        let actualConstraints =
                            bound.Constraints
                            |> List.map (fun constraint' ->
                                { constraint' with
                                    SubjectTypeKey = substitute constraint'.SubjectTypeKey
                                    ArgumentTypeKeys = constraint'.ArgumentTypeKeys |> List.map substitute })

                        let actualParameters =
                            bound.Parameters
                            |> List.map (fun parameter ->
                                { parameter with
                                    TypeKey = substitute parameter.TypeKey })

                        let actualResult = substitute bound.ResultType
                        let actualFailure = bound.FailureType |> Option.map substitute

                        let actualTakeFailureDispositions =
                            bound.TakeFailureDispositions
                            |> List.map (fun (index, values) ->
                                index,
                                values
                                |> List.map (function
                                    | TransferredContract key -> TransferredContract(substitute key)
                                    | value -> value))

                        let expectedParameters =
                            method'.Parameters
                            |> List.map (fun value ->
                                { value with
                                    TypeKey = substitute value.TypeKey })

                        let expectedFailure = method'.FailureType |> Option.map substitute

                        let failureMatches =
                            actualFailure = expectedFailure
                            || (actualFailure.IsNone
                                && expectedFailure
                                   |> Option.exists (fun key ->
                                       Map.tryFind key byKey
                                       |> Option.exists (fun declaration ->
                                           AuthenticatedTypeIdentity.tryStableKey (StableKey.value key) = Some
                                               NeverType
                                           && match declaration.Shape with
                                              | TypeDeclaration { Kind = UnionContract; Cases = [] } -> true
                                              | _ -> false)))

                        let parametersMatch =
                            actualParameters.Length = expectedParameters.Length
                            && (List.zip actualParameters expectedParameters
                                |> List.forall (fun (actual, expected) ->
                                    actual.Role = expected.Role
                                    && actual.Mode = expected.Mode
                                    && actual.TypeKey = expected.TypeKey))

                        let signatureMatches =
                            let available =
                                conformance.Constraints
                                @ (interface'.Constraints
                                   |> List.map (fun value ->
                                       { value with
                                           SubjectTypeKey = substitute value.SubjectTypeKey
                                           ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map substitute }))
                                @ (method'.Constraints
                                   |> List.map (fun value ->
                                       { value with
                                           SubjectTypeKey = substitute value.SubjectTypeKey
                                           ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map substitute }))

                            let available =
                                Specialization.expandPrerequisites
                                    (fun (assumption: ConstraintContract) ->
                                        match Map.tryFind assumption.InterfaceKey byKey with
                                        | Some { Shape = InterfaceDeclaration assumed } when
                                            assumed.GenericParameters.Length = assumption.ArgumentTypeKeys.Length
                                            ->
                                            let bindings =
                                                List.zip
                                                    (assumed.GenericParameters |> List.map snd)
                                                    assumption.ArgumentTypeKeys
                                                |> Map.ofList
                                                |> Map.add assumed.SelfTypeKey assumption.SubjectTypeKey

                                            let evaluate = substitutionEvaluator bindings

                                            let normalize key =
                                                match evaluate key with
                                                | Ok replacement -> replacement
                                                | Error problem ->
                                                    substitutionFailure <- Some problem
                                                    key

                                            assumed.Constraints
                                            |> List.map (fun value ->
                                                { value with
                                                    SubjectTypeKey = normalize value.SubjectTypeKey
                                                    ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map normalize })
                                        | _ -> [])
                                    available

                            let mutable matchWork = 0

                            let charge () =
                                matchWork <- matchWork + 1

                                if matchWork > 1048576 then
                                    invalidOp "BND001 projection conformance matching exceeds the admitted work budget"

                            let candidates (required: ConstraintContract) =
                                conformances
                                |> List.choose (fun candidate ->
                                    if
                                        candidate.InterfaceKey <> required.InterfaceKey
                                        || candidate.InterfaceArguments.Length <> required.ArgumentTypeKeys.Length
                                    then
                                        None
                                    else
                                        SemanticTypeGraph.tryMatchPairs
                                            charge
                                            (Set.ofList candidate.GenericParameters)
                                            (conformanceMatchChildren applications)
                                            ((candidate.TargetTypeKey, required.SubjectTypeKey)
                                             :: List.zip candidate.InterfaceArguments required.ArgumentTypeKeys)
                                        |> Option.map (fun bindings ->
                                            let evaluate = substitutionEvaluator bindings

                                            let normalize key =
                                                match evaluate key with
                                                | Ok key -> key
                                                | Error problem ->
                                                    substitutionFailure <- Some problem
                                                    key

                                            candidate.ConformanceKey,
                                            candidate.ParentConformanceKey,
                                            candidate.Constraints
                                            |> List.map (fun value ->
                                                { value with
                                                    SubjectTypeKey = normalize value.SubjectTypeKey
                                                    ArgumentTypeKeys = value.ArgumentTypeKeys |> List.map normalize })))

                            let expectedDispositions =
                                method'.TakeFailureDispositions
                                |> List.map (fun (index, values) ->
                                    index,
                                    values
                                    |> List.map (function
                                        | TransferredContract key -> TransferredContract(substitute key)
                                        | value -> value))

                            let prerequisiteProof =
                                Specialization.provesPrerequisites
                                    (fun requirement -> List.contains requirement available)
                                    candidates
                                    actualConstraints

                            matchingGenericParameters
                            && prerequisiteProof
                            && bound.HasReceiver = method'.HasReceiver
                            && parametersMatch
                            && actualResult = substitute method'.ResultType
                            && failureMatches
                            && actualTakeFailureDispositions = expectedDispositions
                            && (not method'.Pure || bound.Pure)
                            && (not method'.NoAlloc || bound.NoAlloc)
                            && (not method'.NonBlocking || bound.NonBlocking)
                            && (not method'.NoPanic || not bound.MayPanic)
                            && (not method'.NoTrap || not bound.MayTrap)
                            && (method'.Execution = SelectableContract || bound.Execution = method'.Execution)
                            && bound.EntersRuntimeHost = method'.EntersRuntimeHost

                        match substitutionFailure with
                        | Some problem -> Error problem
                        | None ->
                            descriptor method'.Relations
                            |> Result.bind (fun direct ->
                                method'.RelationApplications
                                |> List.map (fun application ->
                                    match Map.tryFind application.Name associated with
                                    | Some(AssociatedRelationContract hash) ->
                                        descriptor [ hash ]
                                        |> Result.bind (fun value ->
                                            RelationDescriptor.apply application.Target application.Source value
                                            |> Result.mapError (fun _ ->
                                                VerificationFailed "BKI202 invalid associated relation application"))
                                    | _ ->
                                        Error(
                                            VerificationFailed
                                                "BKI202 associated relation application is unfulfilled"
                                        ))
                                |> collect
                                |> Result.bind (fun applied ->
                                    RelationDescriptor.create (
                                        RelationDescriptor.relations direct
                                        @ (applied |> List.collect RelationDescriptor.relations)
                                    )
                                    |> Result.mapError (fun _ ->
                                        VerificationFailed "BKI202 invalid expected member relations"))
                                |> Result.bind (fun expected ->
                                    descriptor boundRelations
                                    |> Result.bind (fun actual ->
                                        // CONFREF1's one member rule, as P6 and the MIR verifier
                                        // apply it (RelationDescriptor.refinesConformanceSlot):
                                        // a Take input whose projected type holds no view carries
                                        // only allocation backing, so its transfer is not compared
                                        // (ruling B4); every other backing is compared.
                                        // BA11 (T4.1): a slot that describes no result path is
                                        // also met by its transfer reading at the conformance,
                                        // over the member's projected types, as the source side and
                                        // every caller read it (BorrowClassifier.instantiatedSlotReading).
                                        let completed =
                                            BorrowClassifier.instantiatedSlotReading
                                                (projectedClassifier byKey applications fixedArrays)
                                                bound.HasReceiver
                                                (bound.Parameters |> List.map _.Mode)
                                                (actualParameters
                                                 |> List.map (fun parameter -> Map.empty, parameter.TypeKey))
                                                (Map.empty, actualResult)
                                                expected

                                        let relationsMatch =
                                            RelationDescriptor.refinesConformanceSlot
                                                (BoundarySignature.create
                                                    bound.HasReceiver
                                                    None
                                                    (bound.Parameters |> List.map _.Mode))
                                                bound.HasReceiver
                                                (actualParameters |> List.map _.TypeKey)
                                                (projectedHoldsNoView byKey applications fixedArrays)
                                                (projectedCallerDefault byKey applications fixedArrays)
                                                // Unstated: the slot states no result fact
                                                // (CO-R143), as P6 reads it.
                                                (not (
                                                    RelationDescriptor.describesResult (
                                                        RelationDescriptor.relations direct
                                                    )
                                                 )
                                                 && method'.RelationApplications.IsEmpty)
                                                // A projected slot satisfies RE5, so its shared
                                                // borrow of a writable place is always paired:
                                                // the required exclusive partner witnesses
                                                // writability for kind-for-kind refinement.
                                                (fun _ -> false)
                                                expected
                                                completed
                                                actual
                                        // An omitted slot ceiling remains unconstrained; once a
                                        // ceiling is published, the selected implementation may
                                        // only narrow it through the shared access owner.
                                        let accessesMatch = accessCeilingMatches method'.Accesses bound.Accesses

                                        if signatureMatches && relationsMatch && accessesMatch then
                                            Ok()
                                        else
                                            Error(
                                                VerificationFailed
                                                    $"BKI202 conformance member contract mismatch for '{method'.Name}': receiver={bound.HasReceiver = method'.HasReceiver}, parameters={parametersMatch}, generics={bound.GenericParameters |> List.map (snd >> StableKey.value)}/{conformance.GenericParameters |> List.map StableKey.value}, result={actualResult = substitute method'.ResultType}, failure={failureMatches}, execution={method'.Execution = SelectableContract || bound.Execution = method'.Execution}, relations={relationsMatch}, accesses={accessesMatch}, effects={signatureMatches}"
                                            ))))
                    | _ -> Error(VerificationFailed "BKI202 conformance member target is unavailable"))
                |> collect
                |> Result.map ignore
        | _ -> Error(VerificationFailed "BKI202 conformance interface is unavailable")

    /// The verification context of one selection: its declarations by key, the bundle's type
    /// applications and fixed arrays, generic definitions and applications, every selected
    /// conformance and a relation resolver. Build it once and verify each conformance against it.
    let conformanceVerificationContext
        relation
        (byKey: Map<StableKey, DeclarationContract>)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        genericDefinitions
        functionApplications
        conformances
        : ConformanceVerificationContext =
        { Relation = relation
          ByKey = byKey
          Applications =
            typeApplications
            |> List.map (fun (value: TypeApplicationContract) -> value.TypeKey, value)
            |> Map.ofList
          FixedArrays =
            fixedArrays
            |> List.map (fun (value: FixedArrayContract) -> value.TypeKey, value)
            |> Map.ofList
          GenericDefinitions = genericDefinitions
          FunctionApplications = functionApplications
          Conformances = conformances
          Budget = scalarDeclarationBudget (byKey |> Map.values |> Seq.toList)
          ConstantParameterTypes =
            byKey
            |> Map.values
            |> Seq.collect _.ConstantParameters
            |> Seq.toList
            |> Map.ofList
          ConstantTerms =
            byKey
            |> Map.toList
            |> List.choose (fun (key, declaration) ->
                match declaration.Shape with
                | TypeDeclaration { Kind = ScalarConstantArgumentContract term } -> Some(key, term)
                | _ -> None)
            |> Map.ofList
          AssociatedTypeSlots =
            byKey
            |> Map.values
            |> Seq.collect (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration interface' -> interface'.AssociatedTypes |> List.map (fun (_, slot, _) -> slot)
                | _ -> [])
            |> Set.ofSeq }

    /// Verifies one conformance against its selection's context: the shared scalar declaration
    /// budget, then the conformance's own semantics.
    let verifyConformanceInContext (context: ConformanceVerificationContext) conformance =
        context.Budget
        |> Result.bind (fun () -> verifyConformanceInContextCore context conformance)

    let verifyConformanceSemantics
        relation
        (declarations: DeclarationContract list)
        typeApplications
        fixedArrays
        genericDefinitions
        functionApplications
        conformances
        conformance
        =
        verifyConformanceInContext
            (conformanceVerificationContext
                relation
                (declarations
                 |> List.map (fun value -> value.DeclarationKey, value)
                 |> Map.ofList)
                typeApplications
                fixedArrays
                genericDefinitions
                functionApplications
                conformances)
            conformance
