// What this file is:
// TypeNormalization owns substitution, associated selection and prerequisite proof.
// What it does:
// Matches structural contracts and conformance heads, fills constructor holes and interns substituted
// types through SemanticTypeCatalog, using semantic facts without source or wire keys.
// Why and how:
// Compilation-local facts distinguish registered rules from completed associated
// bindings; readiness enables selection at the existing completion boundary.
// Substitution, selection and prerequisite proof form one genuine recursive group.
// Each run retains context advances and semantic failures; adapters own diagnostics.
// Active associated selections are removed in finally, including failed selection.
// Represented imports retain compilation-local concreteness/matching budgets;
// the wire adapter uses semantic shape demands to preserve reserved-key IDs.
// Pure shape matching groups callable members so callers retain their established
// traversal and work-accounting order while sharing exact authority/effect checks.
// Two fork owners serve two different consumers. `fork` gives a body-binding worker (FRONT,
// T5.2) a private state on its own LayerScope whose journal the canonical owner merges and
// replays. `forkSpeculative` gives MIR speculation (T5.3) a copy-on-write state whose only
// output is "changed or not": a changed fork is discarded and the work redone serially.
// Layered stores are journaled; the plain registration tables count every write
// (RegistrationWrites), so an overwrite at equal size is still a change.
namespace Buk.Semantics

open Buk.Base
open System.Collections.Generic

[<RequireQualifiedAccess>]
module TypeNormalization =
    type AssociatedTypeSlot =
        { InterfaceId: InterfaceId
          Name: string
          SelfTypeId: TypeId
          Parameters: SemanticGenericParameter list
          BindingCount: int }

    type ConformanceRule =
        { ConformanceId: ConformanceId
          Parent: ConformanceId option
          Parameters: SemanticGenericParameter list
          Target: TypeId
          InterfaceId: InterfaceId
          Arguments: TypeId list
          Prerequisites: SemanticConstraint list
          AssociatedTypes: (string * TypeId) list option }

    type RuleOrigin =
        | ImportedRule
        | DeclaredRule

    type private InterfaceFacts =
        { SelfTypeId: TypeId
          Parameters: SemanticGenericParameter list
          Prerequisites: SemanticConstraint list }

    type RepresentedProduct =
        | FailureSetInstance of SemanticTypeDefinition
        | CallableInstance of source: TypeId * instance: TypeId * contract: CallableContract
        | FixedArrayInstance of SemanticFixedArray
        | ConstantArgumentInstance of SemanticConstantArgument
        | ApplicationInstance of SemanticTypeApplication

    type Reconstruction =
        private
            { Catalog: SemanticTypeCatalog.Catalog
              Templates: Map<TypeId, SemanticTypeTemplate>
              SymbolicTypes: Set<TypeId>
              ClosedFields: HashSet<TypeId>
              ConcreteTypes: Dictionary<TypeId, bool>
              Products: ResizeArray<RepresentedProduct>
              mutable ConcreteWork: int64
              mutable MatchWork: int }

    type State =
        private
            { Catalog: SemanticTypeCatalog.Catalog
              Interfaces: Dictionary<InterfaceId, InterfaceFacts>
              Slots: Dictionary<TypeId, AssociatedTypeSlot>
              Rules: LayerMap<ConformanceId, ConformanceRule>
              AssociatedConstants: Dictionary<ConformanceId, (string * ScalarConstantTerm) list>
              AssociatedConstantDefaults: Dictionary<InterfaceId, (string * ScalarConstantTerm) list>
              ImportedRules: LayerList<ConformanceId>
              DeclaredRules: LayerList<ConformanceId>
              // Per origin and interface, that origin's rules of the interface in
              // registration order (PERF-IDENTITY-001 T4.11(c)), journaled with the rules
              // (R48): a discarded frame leaves no bucket entry.
              RulesByInterface: LayerMap<RuleOrigin * InterfaceId, LayerList<ConformanceId>>
              RuleScope: LayerScope
              ActiveAssociated: HashSet<TypeId * TypeId list>
              mutable Reconstruction: Reconstruction option
              mutable AssociatedReady: bool
              mutable FromInterfaceId: InterfaceId option
              mutable NeverType: TypeId option
              // Every write to the plain registration tables (Interfaces, Slots,
              // AssociatedConstants, AssociatedConstantDefaults), counted so that the
              // speculative fork and the write watch also see an overwrite at equal size.
              mutable RegistrationWrites: int64
              // The structural Copy predicate (decision GC4), supplied by the binder that owns
              // type definitions; without it a Copy row holds only where a bound proves it.
              mutable CopyProof: (SemanticConstraint list -> TypeId -> bool) option }

    /// A normalization state whose rule registrations the binder's frames journal.
    let createIn scope catalog =
        { Catalog = catalog
          Interfaces = Dictionary()
          Slots = Dictionary()
          Rules = LayerMap(scope, Dictionary())
          AssociatedConstants = Dictionary()
          AssociatedConstantDefaults = Dictionary()
          ImportedRules = LayerList(scope, ResizeArray())
          DeclaredRules = LayerList(scope, ResizeArray())
          RulesByInterface = LayerMap(scope, Dictionary())
          RuleScope = scope
          ActiveAssociated = HashSet()
          Reconstruction = None
          AssociatedReady = false
          FromInterfaceId = None
          NeverType = None
          RegistrationWrites = 0L
          CopyProof = None }

    let create catalog = createIn (LayerScope()) catalog

    /// The worker-private normalization state (T5.2): layered stores are their fork
    /// counterparts, plain caches are copies seeded with the canonical contents, and the
    /// Copy predicate is dropped — it closes over the canonical declaration state, so the
    /// dispatcher registers the same producer rebound to the private state. A live
    /// reconstruction's caches and cumulative work are copied with it.
    let fork (scope: LayerScope) (catalog: SemanticTypeCatalog.Catalog) (state: State) : State =
        { Catalog = catalog
          Interfaces = Dictionary(state.Interfaces)
          Slots = Dictionary(state.Slots)
          Rules = scope.Forked state.Rules
          AssociatedConstants = Dictionary(state.AssociatedConstants)
          AssociatedConstantDefaults = Dictionary(state.AssociatedConstantDefaults)
          ImportedRules = scope.Forked state.ImportedRules
          DeclaredRules = scope.Forked state.DeclaredRules
          RulesByInterface = scope.Forked state.RulesByInterface
          RuleScope = scope
          ActiveAssociated = HashSet(state.ActiveAssociated)
          Reconstruction =
            state.Reconstruction
            |> Option.map (fun reconstruction ->
                { Catalog = catalog
                  Templates = reconstruction.Templates
                  SymbolicTypes = reconstruction.SymbolicTypes
                  ClosedFields = HashSet(reconstruction.ClosedFields)
                  ConcreteTypes = Dictionary(reconstruction.ConcreteTypes)
                  Products = ResizeArray(reconstruction.Products)
                  ConcreteWork = reconstruction.ConcreteWork
                  MatchWork = reconstruction.MatchWork })
          AssociatedReady = state.AssociatedReady
          FromInterfaceId = state.FromInterfaceId
          NeverType = state.NeverType
          RegistrationWrites = state.RegistrationWrites
          CopyProof = None }

    /// A private fork of `state` over the forked `catalog` for speculative read-mostly
    /// work (PERF-PARALLEL-001 T5.3): layered stores share frozen backing until a first
    /// write, plain registration dictionaries are copied, and the active-associated guard
    /// starts from the original's (empty between selections). The returned predicate
    /// reports whether the fork changed any of that state. A state with a live
    /// reconstruction has no fork: its products and budgets are the owner's own.
    let forkSpeculative (catalog: SemanticTypeCatalog.Catalog) (state: State) : (State * (unit -> bool)) option =
        match state.Reconstruction with
        | Some _ -> None
        | None ->
            let scope = LayerScope()
            scope.Push()

            let counts (state: State) =
                state.RegistrationWrites,
                state.Interfaces.Count,
                state.Slots.Count,
                state.AssociatedConstants.Count,
                state.AssociatedConstantDefaults.Count,
                state.ActiveAssociated.Count

            let rulesByInterface =
                let table = Dictionary<RuleOrigin * InterfaceId, LayerList<ConformanceId>>()

                for KeyValue(key, rules) in state.RulesByInterface do
                    table.Add(key, LayerList(scope, rules.Share()))

                LayerMap(scope, table)

            let forked: State =
                { Catalog = catalog
                  Interfaces = Dictionary(state.Interfaces)
                  Slots = Dictionary(state.Slots)
                  Rules = LayerMap(scope, state.Rules.Share())
                  AssociatedConstants = Dictionary(state.AssociatedConstants)
                  AssociatedConstantDefaults = Dictionary(state.AssociatedConstantDefaults)
                  ImportedRules = LayerList(scope, state.ImportedRules.Share())
                  DeclaredRules = LayerList(scope, state.DeclaredRules.Share())
                  RulesByInterface = rulesByInterface
                  RuleScope = scope
                  ActiveAssociated = HashSet(state.ActiveAssociated)
                  Reconstruction = None
                  AssociatedReady = state.AssociatedReady
                  FromInterfaceId = state.FromInterfaceId
                  NeverType = state.NeverType
                  RegistrationWrites = state.RegistrationWrites
                  CopyProof = state.CopyProof }

            let initial = counts forked

            Some(
                forked,
                fun () ->
                    scope.JournalCount > 0
                    || counts forked <> initial
                    || forked.Reconstruction.IsSome
                    || forked.AssociatedReady <> state.AssociatedReady
                    || forked.FromInterfaceId <> state.FromInterfaceId
                    || forked.NeverType <> state.NeverType
            )

    /// Opens a write watch on `state`: layered writes journal until `endWatch`, and the
    /// returned predicate reports (and forgets) whether any journaled write, plain
    /// registration or readiness change landed since the last call.
    let watchWrites (state: State) : unit -> bool =
        state.RuleScope.Push()

        let snapshot () =
            state.RuleScope.JournalCount,
            state.RegistrationWrites,
            state.Interfaces.Count,
            state.Slots.Count,
            state.AssociatedConstants.Count,
            state.AssociatedConstantDefaults.Count,
            state.ActiveAssociated.Count,
            state.Reconstruction.IsSome,
            state.AssociatedReady,
            state.FromInterfaceId,
            state.NeverType

        let mutable seen = snapshot ()

        fun () ->
            let current = snapshot ()
            let changed = current <> seen
            seen <- current
            changed

    /// Closes the frame `watchWrites` opened, keeping every watched write.
    let endWatch (state: State) = state.RuleScope.Commit()

    // Represented applications carry exact field/case recipes. Their reconstruction
    // queries and work budgets live for this compilation, while the catalogue owns
    // each resulting representation. Open declaration substitution has no recipes.

    let beginReconstruction state symbolicTypes (templates: SemanticTypeTemplate list) applications =
        applications
        |> List.iter (SemanticTypeCatalog.registerRepresentation state.Catalog)

        let reconstruction =
            { Catalog = state.Catalog
              Templates =
                templates
                |> List.map (fun template -> template.Definition.TypeId, template)
                |> Map.ofList
              SymbolicTypes = symbolicTypes
              ClosedFields = HashSet()
              ConcreteTypes = Dictionary()
              Products = ResizeArray()
              ConcreteWork = 0L
              MatchWork = 0 }

        state.Reconstruction <- Some reconstruction
        reconstruction

    /// The conformance-matching work charged so far (tests read the budget's input).
    let internal matchWork (reconstruction: Reconstruction) = reconstruction.MatchWork

    let takeRepresentedProducts reconstruction =
        let products = reconstruction.Products |> Seq.toList
        reconstruction.Products.Clear()
        products

    // Expanded frames compute only after their children have memoized results.
    // An active back edge is conservatively nonconcrete. Both the cache and the
    // charged node/edge work span this reconstruction, not an individual query.
    let isConcrete (reconstruction: Reconstruction) root =
        let catalog = reconstruction.Catalog
        let active = HashSet<TypeId>()
        let pending = Stack<TypeId * bool>()
        pending.Push(root, false)

        let charge amount =
            reconstruction.ConcreteWork <- reconstruction.ConcreteWork + amount

            if reconstruction.ConcreteWork > 1048576L then
                invalidOp "BND001 source-free type concreteness exceeds the admitted work budget"

        let children typeId =
            match
                SemanticTypeCatalog.tryCallable catalog typeId,
                SemanticTypeCatalog.tryRepresentation catalog typeId,
                SemanticTypeCatalog.tryFixedArray catalog typeId
            with
            | Some contract, _, _ ->
                contract.ParameterTypes
                @ [ contract.ResultType ]
                @ (contract.FailureType |> Option.toList)
            | None, Some application, _ -> application.Arguments
            | None, None, Some array -> array.ElementTypeId :: ConstantExtent.dependencies array.Length
            | _ when (SemanticTypeCatalog.tryFailureSet catalog typeId).IsSome ->
                (SemanticTypeCatalog.tryFailureSet catalog typeId).Value
            | _ ->
                match SemanticTypeCatalog.tryConstantArgument catalog typeId with
                | None -> []
                | Some argument ->
                    let terms = Stack<ScalarConstantTerm>()
                    let dependencies = HashSet<TypeId>()
                    terms.Push argument.Term

                    while terms.Count > 0 do
                        charge 1L

                        match terms.Pop().Expression with
                        | ScalarValue _ -> ()
                        | ScalarParameter id -> dependencies.Add id |> ignore
                        | ScalarAssociatedConstant selection ->
                            for id in selection.Subject :: selection.Arguments do
                                dependencies.Add id |> ignore
                        | ScalarUnary(_, nested) -> terms.Push nested
                        | ScalarBinary(left, _, right) ->
                            terms.Push right
                            terms.Push left

                    dependencies |> Seq.toList

        while pending.Count > 0 do
            charge 1L
            let typeId, expanded = pending.Pop()

            if reconstruction.ConcreteTypes.ContainsKey typeId then
                ()
            elif reconstruction.SymbolicTypes.Contains typeId then
                reconstruction.ConcreteTypes[typeId] <- false
            elif expanded then
                active.Remove typeId |> ignore
                let dependencies = children typeId
                charge (int64 dependencies.Length)

                reconstruction.ConcreteTypes[typeId] <-
                    dependencies |> List.forall (fun child -> reconstruction.ConcreteTypes[child])
            elif active.Add typeId then
                let dependencies = children typeId
                pending.Push(typeId, true)

                for child in List.rev dependencies do
                    if not (reconstruction.ConcreteTypes.ContainsKey child) then
                        pending.Push(child, false)
            else
                reconstruction.ConcreteTypes[typeId] <- false

        reconstruction.ConcreteTypes[root]

    // Rehydration supplies only its real interface head facts. Member signatures
    // and associated type slots retain their separate registration owners.
    let registerInterfaceHead state interfaceId selfType parameters prerequisites =
        state.RegistrationWrites <- state.RegistrationWrites + 1L

        state.Interfaces[interfaceId] <-
            { SelfTypeId = selfType
              Parameters = parameters
              Prerequisites = prerequisites }

    let registerInterface state (interface': SemanticInterface<'Constant>) =
        registerInterfaceHead
            state
            interface'.InterfaceId
            interface'.SelfTypeId
            interface'.Parameters
            interface'.Constraints

        if interface'.Name = "From" && interface'.Parameters.Length = 1 then
            state.FromInterfaceId <- Some interface'.InterfaceId

        for name, valueType, _ in interface'.AssociatedConsts do
            SemanticTypeCatalog.registerAssociatedConstantSignature
                state.Catalog
                interface'.InterfaceId
                name
                interface'.Parameters.Length
                valueType

        for name, slot, _ in interface'.AssociatedTypes do
            state.RegistrationWrites <- state.RegistrationWrites + 1L

            state.Slots[slot] <-
                { InterfaceId = interface'.InterfaceId
                  Name = name
                  SelfTypeId = interface'.SelfTypeId
                  Parameters = interface'.Parameters
                  BindingCount = interface'.AssociatedTypes.Length }

    let private addToInterface state origin interfaceId conformanceId =
        match state.RulesByInterface.TryGetValue((origin, interfaceId)) with
        | true, rules -> rules.Add conformanceId
        | _ -> state.RulesByInterface[(origin, interfaceId)] <- LayerList(state.RuleScope, [ conformanceId ])

    // A re-registration that moves a rule to another interface rebuilds the buckets from
    // the ordered origin lists, so each bucket stays its origin list filtered by interface.
    let private rebuildInterfaces state =
        state.RulesByInterface.Clear()

        for origin, rules in [ ImportedRule, state.ImportedRules; DeclaredRule, state.DeclaredRules ] do
            for conformanceId in rules do
                addToInterface state origin state.Rules[conformanceId].InterfaceId conformanceId

    let registerRule state origin rule =
        match state.Rules.TryGetValue rule.ConformanceId with
        | true, previous ->
            state.Rules[rule.ConformanceId] <- rule

            if previous.InterfaceId <> rule.InterfaceId then
                rebuildInterfaces state
        | _ ->
            match origin with
            | ImportedRule -> state.ImportedRules.Add rule.ConformanceId
            | DeclaredRule -> state.DeclaredRules.Add rule.ConformanceId

            state.Rules[rule.ConformanceId] <- rule
            addToInterface state origin rule.InterfaceId rule.ConformanceId

    /// The rules of one origin and interface, in registration order: the origin's rule list
    /// filtered by interface.
    let internal interfaceRules state origin interfaceId : IReadOnlyList<ConformanceId> =
        match state.RulesByInterface.TryGetValue((origin, interfaceId)) with
        | true, rules -> rules :> IReadOnlyList<ConformanceId>
        | _ -> [||]

    let setParent state conformanceId parent =
        state.Rules[conformanceId] <-
            { state.Rules[conformanceId] with
                Parent = parent }

    let completeAssociatedTypes state conformanceId types =
        state.Rules[conformanceId] <-
            { state.Rules[conformanceId] with
                AssociatedTypes = Some types }

    // The binder/import owner registers validated, default-checked scalar recipes
    // in conformance parameter scope. Incomplete rules never supply a value.
    let registerAssociatedConstantDefaults state interfaceId values =
        state.RegistrationWrites <- state.RegistrationWrites + 1L
        state.AssociatedConstantDefaults[interfaceId] <- values

    let completeAssociatedConstants state conformanceId values =
        state.RegistrationWrites <- state.RegistrationWrites + 1L
        state.AssociatedConstants[conformanceId] <- values

    // Registration and completion are different phases. The initial declaration
    // pass retains symbolic associated applications even for imported rules; only
    // the existing associated-completion boundary makes selection available.
    let enableAssociatedSelection state = state.AssociatedReady <- true

    // Identity and empty Never sources are From facts without a stored
    // conformance. Associated selection uses this same proof: MapIterator's
    // Error: From[CallbackError] holds when both sides are Never.
    let registerFromInterface state interfaceId =
        state.FromInterfaceId <- Some interfaceId

    let registerNeverType state typeId = state.NeverType <- Some typeId

    let registerCopyProof state proof = state.CopyProof <- Some proof

    let neverType state = state.NeverType

    let associatedSlot state slot = state.Slots[slot]

    type ConstructorFailure =
        | InvalidConstructorApplication of string
        | UnavailableConstructorTemplate

    // A constructor parameter may remain symbolic. Only an actual constructor
    // fills holes; another parameter is reusable only at the same arity. The
    // caller performs the resulting ordinary application request, preserving its
    // normalizing demand boundary and source diagnostic classification.
    let applyConstructor catalog builtins substitution (parameter: SemanticGenericParameter) arguments =
        match Map.tryFind parameter.TypeId substitution with
        | None -> Ok None
        | Some replacement ->
            match SemanticTypeCatalog.tryConstructor catalog replacement with
            | Some constructor ->
                match
                    Hkt.apply arguments constructor,
                    SemanticTypeCatalog.tryTemplate catalog builtins constructor.TemplateTypeId
                with
                | Ok completed, Some template -> Ok(Some(template, completed))
                | Error message, _ -> Error(InvalidConstructorApplication message)
                | _, None -> Error UnavailableConstructorTemplate
            | None ->
                match SemanticTypeCatalog.tryParameter catalog replacement with
                | Some({ Kind = ConstructorKind arity } as parameter) when arity = arguments.Length ->
                    Ok(Some(ParameterTemplate parameter, arguments))
                | _ -> Ok None

    type ShapeMatch =
        | Members of (TypeId * TypeId) list
        | CallableMembers of
            parameters: (TypeId * TypeId) list *
            result: (TypeId * TypeId) *
            failure: (TypeId * TypeId) list

    let sameCallableShape (left: CallableContract) (right: CallableContract) =
        left.UnsafeCallerObligation = right.UnsafeCallerObligation
        && left.Scoped = right.Scoped
        && left.Escaping = right.Escaping
        && left.MustDrop = right.MustDrop
        && left.NoAlloc = right.NoAlloc
        && left.NonBlocking = right.NonBlocking
        && left.Effects = right.Effects
        && left.Blocking = right.Blocking
        && left.NoPanic = right.NoPanic
        && left.NoTrap = right.NoTrap
        && left.Invocation = right.Invocation
        && left.ParameterModes = right.ParameterModes
        && left.ParameterTypes.Length = right.ParameterTypes.Length
        && left.FailureType.IsSome = right.FailureType.IsSome
        && left.Execution = right.Execution
        && left.Relations = right.Relations
        && left.AccessSummary = right.AccessSummary

    // A failure set is unordered, so its members are never zipped. Members written
    // identically on both sides match by identity; the one remaining type parameter
    // of the expected set takes the remaining found members (their canonical set,
    // which must already exist). Anything else, including a parameter that nothing
    // remains for, is no unique shape and leaves inference to explicit arguments.
    let private failureSetShape catalog (expectedMembers: TypeId list) found =
        let foundMembers =
            SemanticTypeCatalog.tryFailureSet catalog found |> Option.defaultValue [ found ]

        let shared = Set.intersect (Set.ofList expectedMembers) (Set.ofList foundMembers)
        let remainingExpected = expectedMembers |> List.filter (shared.Contains >> not)
        let remainingFound = foundMembers |> List.filter (shared.Contains >> not)

        match remainingExpected, remainingFound with
        | [], [] -> Some(Members [])
        | [ parameter ], _ :: _ when
            (match SemanticTypeCatalog.tryParameter catalog parameter with
             | Some { Kind = ConcreteTypeKind } -> true
             | _ -> false)
            ->
            match remainingFound with
            | [ single ] -> Some(Members [ parameter, single ])
            | several ->
                SemanticTypeCatalog.tryFailureSetByShape catalog several
                |> Option.map (fun set -> Members [ parameter, set ])
        | _ -> None

    // Every arm needs a shape on the expected side; `plainShape` below lists them and must
    // change with this function (PERF-IDENTITY-001 T4.11(c): the plain-target skip).
    let matchShape catalog expected found =
        // A const-argument recipe consisting solely of a parameter is that
        // parameter's matching edge. Keep its published catalog identity intact.
        let scalarType id =
            match SemanticTypeCatalog.tryConstantArgument catalog id with
            | Some argument -> Some argument.Term.ValueType
            | None ->
                match SemanticTypeCatalog.tryParameter catalog id with
                | Some { Kind = ConstKind valueType } -> Some valueType
                | _ -> None

        let parameter id =
            SemanticTypeCatalog.tryConstantArgument catalog id
            |> Option.bind (fun argument ->
                match argument.Term.Expression with
                | ScalarParameter parameter when scalarType parameter = Some argument.Term.ValueType ->
                    Some(parameter, argument.Term.ValueType)
                | _ -> None)

        match parameter expected, parameter found with
        | Some(parameter, valueType), _ when scalarType found = Some valueType -> Some(Members [ parameter, found ])
        | _, Some(parameter, valueType) when scalarType expected = Some valueType ->
            Some(Members [ expected, parameter ])
        | _ ->
            match
                SemanticTypeCatalog.tryConstructor catalog expected, SemanticTypeCatalog.tryConstructor catalog found
            with
            | Some left, Some right when
                left.TemplateTypeId = right.TemplateTypeId
                && left.Arguments.Length = right.Arguments.Length
                ->
                let pairs = List.zip left.Arguments right.Arguments

                if
                    pairs
                    |> List.forall (function
                        | None, None
                        | Some _, Some _ -> true
                        | _ -> false)
                then
                    pairs
                    |> List.choose (function
                        | Some left, Some right -> Some(left, right)
                        | _ -> None)
                    |> Members
                    |> Some
                else
                    None
            | _ ->
                match
                    SemanticTypeCatalog.tryApplicationById catalog expected,
                    SemanticTypeCatalog.tryApplicationById catalog found
                with
                | Some left, Some right when
                    left.TemplateTypeId = right.TemplateTypeId
                    && left.Arguments.Length = right.Arguments.Length
                    ->
                    Some(Members(List.zip left.Arguments right.Arguments))
                | _ ->
                    match
                        SemanticTypeCatalog.tryCallable catalog expected, SemanticTypeCatalog.tryCallable catalog found
                    with
                    | Some left, Some right when sameCallableShape left right ->
                        Some(
                            CallableMembers(
                                List.zip left.ParameterTypes right.ParameterTypes,
                                (left.ResultType, right.ResultType),
                                List.zip (left.FailureType |> Option.toList) (right.FailureType |> Option.toList)
                            )
                        )
                    | _ ->
                        match
                            SemanticTypeCatalog.tryTuple catalog expected, SemanticTypeCatalog.tryTuple catalog found
                        with
                        | Some left, Some right when left.Length = right.Length -> Some(Members(List.zip left right))
                        | _ ->
                            match
                                SemanticTypeCatalog.tryFixedArray catalog expected,
                                SemanticTypeCatalog.tryFixedArray catalog found
                            with
                            | Some left, Some right when left.Length = right.Length ->
                                Some(Members [ left.ElementTypeId, right.ElementTypeId ])
                            | _ ->
                                match SemanticTypeCatalog.tryFailureSet catalog expected with
                                | Some expectedMembers -> failureSetShape catalog expectedMembers found
                                | None -> None

    /// Whether `matchShape catalog typeId found` is None for every `found`: the type is no
    /// constant parameter recipe or constant-kinded parameter, constructor, application,
    /// callable, tuple, fixed array or failure set (each arm of matchShape needs one of these
    /// on the expected side). Read at each use, so a later catalog registration is seen.
    let internal plainShape catalog typeId =
        (SemanticTypeCatalog.tryConstantArgument catalog typeId).IsNone
        && (match SemanticTypeCatalog.tryParameter catalog typeId with
            | Some { Kind = ConstKind _ } -> false
            | _ -> true)
        && (SemanticTypeCatalog.tryConstructor catalog typeId).IsNone
        && (SemanticTypeCatalog.tryApplicationById catalog typeId).IsNone
        && (SemanticTypeCatalog.tryCallable catalog typeId).IsNone
        && (SemanticTypeCatalog.tryTuple catalog typeId).IsNone
        && (SemanticTypeCatalog.tryFixedArray catalog typeId).IsNone
        && (SemanticTypeCatalog.tryFailureSet catalog typeId).IsNone

    type Failure =
        | AllocatorTypeArgument
        | ConstructorApplicationFailure of ConstructorFailure
        | RecursiveAssociatedType of slot: TypeId
        | ConstantNormalizationFailure of identity: TypeId * problem: Diagnostic

    type Outcome<'Value> =
        { Value: 'Value
          Context: SemanticContext
          Failures: Failure list }

    type private Run =
        { State: State
          mutable Context: SemanticContext
          Failures: ResizeArray<Failure>
          ConstantBudget: ConstantEvaluationBudget
          ActiveConstants: HashSet<AssociatedConstantSelection> }

    let applicationTemplate state builtins (application: SemanticTypeCatalog.Application) =
        if state.Slots.ContainsKey application.TemplateTypeId then
            AssociatedTemplate application.TemplateTypeId
        else
            SemanticTypeCatalog.tryTemplate state.Catalog builtins application.TemplateTypeId
            |> Option.defaultValue (AssociatedTemplate application.TemplateTypeId)

    // Source matching visits the target first and callable parameters before the
    // result. Reconstruction retains its original stack root order/result-first
    // callable order and cumulative work limit; partial bindings are source-only.
    let private matchHead state (rule: ConformanceRule) subject (arguments: TypeId list) =
        if rule.Arguments.Length <> arguments.Length then
            None
        else
            let children expected found =
                matchShape state.Catalog expected found
                |> Option.map (function
                    | Members pairs -> pairs
                    | CallableMembers(parameters, result, failure) ->
                        if state.Reconstruction.IsSome then
                            result :: parameters @ failure
                        else
                            parameters @ [ result ] @ failure)

            let charge () =
                match state.Reconstruction with
                | None -> ()
                | Some reconstruction ->
                    reconstruction.MatchWork <- reconstruction.MatchWork + 1

                    if reconstruction.MatchWork > 1048576 then
                        invalidOp "BND001 source-free conformance matching exceeds the admitted work budget"

            let pairs = List.zip (rule.Target :: rule.Arguments) (subject :: arguments)

            SemanticTypeGraph.tryMatchPairs
                charge
                (rule.Parameters |> List.map _.TypeId |> Set.ofList)
                children
                (if state.Reconstruction.IsSome then
                     pairs
                 else
                     List.rev pairs)
            |> Option.filter (fun bindings ->
                state.Reconstruction.IsNone
                || rule.Parameters
                   |> List.forall (fun parameter -> bindings.ContainsKey parameter.TypeId))

    // Source matching pops the target pair first: a target that is no rule parameter and has
    // a plain shape matches only itself, so matchHead is None for any other subject. Skipped
    // only without a reconstruction, whose MatchWork charges every visited pair.
    let private targetExcludes state (rule: ConformanceRule) subject =
        state.Reconstruction.IsNone
        && rule.Target <> subject
        && not (rule.Parameters |> List.exists (fun parameter -> parameter.TypeId = rule.Target))
        && plainShape state.Catalog rule.Target

    // The rules matchHead can match, in the scan's order (the first origin's rules, then the
    // second's): the origin lists filtered by interface, less the targets that exclude the
    // subject (PERF-IDENTITY-001 T4.11(c)). Candidates and order are the full scan's.
    let private interfaceCandidates state first second interfaceId subject =
        Seq.append (interfaceRules state first interfaceId) (interfaceRules state second interfaceId)
        |> Seq.filter (fun id -> not (targetExcludes state state.Rules[id] subject))

    type SubstitutionShape =
        | TupleShape
        | FailureSetShape
        | CallableShape of CallableContract
        | FixedArrayShape of SemanticFixedArray
        | ConstantShape of SemanticConstantArgument
        | ApplicationShape of SemanticTypeCatalog.Application

    // Catalog recipes are already finite and typed. Collect each parameter once;
    // arithmetic and substitution validation remain in Meta at the finish demand.
    let private constantParameters (term: ScalarConstantTerm) =
        let pending = Stack<ScalarConstantTerm>()
        let parameters = HashSet<TypeId>()
        let ordered = ResizeArray<TypeId>()
        pending.Push term

        while pending.Count > 0 do
            match pending.Pop().Expression with
            | ScalarValue _ -> ()
            | ScalarParameter id ->
                if parameters.Add id then
                    ordered.Add id
            | ScalarAssociatedConstant selection ->
                for id in selection.Subject :: selection.Arguments do
                    if parameters.Add id then
                        ordered.Add id
            | ScalarUnary(_, nested) -> pending.Push nested
            | ScalarBinary(left, _, right) ->
                pending.Push right
                pending.Push left

        ordered |> Seq.toList

    type private SubstitutionFrame =
        { TypeId: TypeId
          Shape: SubstitutionShape
          mutable Remaining: TypeId list
          Values: ResizeArray<TypeId> }

    type SubstitutionCursor =
        private
            { Active: HashSet<TypeId>
              Frames: Stack<SubstitutionFrame>
              Resolved: Dictionary<TypeId, TypeId>
              mutable Next: TypeId option
              mutable Result: TypeId }

    type SubstitutionStep =
        | SubstitutionFinished of TypeId
        | SubstitutionDemand of TypeId * SubstitutionShape * TypeId list

    let beginSubstitution root =
        { Active = HashSet()
          Frames = Stack()
          Resolved = Dictionary()
          Next = Some root
          Result = root }

    // The shared walk yields a completed semantic shape before its representation
    // is interned. Wire adapters honor pre-existing key reservations before ID
    // allocation; source and represented imports finish through this module.
    // Frames retain per-edge source results; reconstruction preserves its per-run
    // memo and active-cycle behavior. No callback is retained.
    let advanceSubstitution state cursor substitution completed =
        let catalog = state.Catalog
        let frames = cursor.Frames
        let resolved = cursor.Resolved
        let active = cursor.Active
        let mutable demand = None

        let deliver value =
            if frames.Count = 0 then
                cursor.Result <- value
            else
                frames.Peek().Values.Add value

        let complete value =
            let frame = frames.Pop()

            if state.Reconstruction.IsSome then
                resolved[frame.TypeId] <- value

            active.Remove frame.TypeId |> ignore
            deliver value

        completed |> Option.iter complete

        while demand.IsNone && (cursor.Next.IsSome || frames.Count > 0) do
            match cursor.Next with
            | Some typeId ->
                cursor.Next <- None

                match Map.tryFind typeId substitution with
                | Some replacement ->
                    if state.Reconstruction.IsSome then
                        resolved[typeId] <- replacement

                    deliver replacement
                | None when resolved.ContainsKey typeId -> deliver resolved[typeId]
                | None when active.Contains typeId ->
                    if state.Reconstruction.IsSome then
                        resolved[typeId] <- typeId

                    deliver typeId
                | None ->
                    let shape =
                        match
                            SemanticTypeCatalog.tryTuple catalog typeId,
                            SemanticTypeCatalog.tryCallable catalog typeId,
                            SemanticTypeCatalog.tryApplicationById catalog typeId
                        with
                        | Some elements, _, _ when state.Reconstruction.IsNone -> Some(TupleShape, elements)
                        | _, Some contract, _ ->
                            Some(
                                CallableShape contract,
                                contract.ParameterTypes
                                @ [ contract.ResultType ]
                                @ (contract.FailureType |> Option.toList)
                            )
                        | _, _, Some application -> Some(ApplicationShape application, application.Arguments)
                        | _ when SemanticTypeCatalog.tryFailureSet catalog typeId |> Option.isSome ->
                            Some(FailureSetShape, (SemanticTypeCatalog.tryFailureSet catalog typeId).Value)
                        | _ ->
                            match SemanticTypeCatalog.tryConstantArgument catalog typeId with
                            | Some argument -> Some(ConstantShape argument, constantParameters argument.Term)
                            | None ->
                                SemanticTypeCatalog.tryFixedArray catalog typeId
                                |> Option.map (fun array ->
                                    FixedArrayShape array,
                                    array.ElementTypeId :: ConstantExtent.dependencies array.Length)

                    match shape with
                    | None ->
                        if state.Reconstruction.IsSome then
                            resolved[typeId] <- typeId

                        deliver typeId
                    | Some(shape, children) ->
                        active.Add typeId |> ignore

                        frames.Push
                            { TypeId = typeId
                              Shape = shape
                              Remaining = children
                              Values = ResizeArray() }
            | None ->
                let frame = frames.Peek()

                match frame.Remaining with
                | child :: rest ->
                    frame.Remaining <- rest
                    cursor.Next <- Some child
                | [] ->
                    match resolved.TryGetValue frame.TypeId with
                    | true, value -> complete value
                    | _ -> demand <- Some(SubstitutionDemand(frame.TypeId, frame.Shape, frame.Values |> Seq.toList))

        demand |> Option.defaultValue (SubstitutionFinished cursor.Result)

    let rec private substituteIn run substitution root =
        let catalog = run.State.Catalog
        let builtins = SemanticContext.builtins run.Context
        let cursor = beginSubstitution root

        let finish typeId shape values =

            match shape with
            | FailureSetShape ->
                let before = SemanticTypeCatalog.failureSetDefinitions catalog |> Seq.length

                let result, context =
                    SemanticTypeCatalog.requestFailureSet catalog run.Context run.State.NeverType values

                run.Context <- context

                match run.State.Reconstruction with
                | Some reconstruction ->
                    SemanticTypeCatalog.failureSetDefinitions catalog
                    |> Seq.skip before
                    |> Seq.iter (FailureSetInstance >> reconstruction.Products.Add)
                | None -> ()

                result
            | TupleShape ->
                let result, context = SemanticTypeCatalog.requestTuple catalog run.Context values
                run.Context <- context
                result
            | CallableShape contract ->
                let parameters, results = List.splitAt contract.ParameterTypes.Length values

                let contract =
                    { contract with
                        ParameterTypes = parameters
                        ResultType = results.Head
                        FailureType =
                            let substituted =
                                if contract.FailureType.IsSome then
                                    Some results.Tail.Head
                                else
                                    None

                            // `fails Never` is uninhabited; intern it as no edge so
                            // an infallible Map callback matches CallbackError = Never.
                            match substituted, run.State.NeverType with
                            | Some source, Some neverId when source = neverId -> None
                            | _ -> substituted }

                let contract =
                    SemanticTypeCatalog.completedCallable catalog (SemanticContext.builtins run.Context) contract

                let existing =
                    SemanticTypeCatalog.tryCallableByShape catalog (SemanticContext.builtins run.Context) contract

                let result, context =
                    SemanticTypeCatalog.requestCallable catalog run.Context contract

                run.Context <- context

                match run.State.Reconstruction, existing with
                | Some reconstruction, None -> reconstruction.Products.Add(CallableInstance(typeId, result, contract))
                | _ -> ()

                result
            | ConstantShape argument ->
                let builtins = SemanticContext.builtins run.Context
                let parameters = constantParameters argument.Term
                let substitution = List.zip parameters values |> Map.ofList
                let before = SemanticTypeCatalog.constantArgumentCount catalog

                match
                    normalizeScalarIn run substitution argument.Term
                    |> Result.bind (fun normalized ->
                        SemanticTypeCatalog.requestConstantArgumentUnlocated
                            catalog
                            run.Context
                            run.ConstantBudget
                            builtins
                            Map.empty
                            normalized)
                with
                | Ok(identity, context) ->
                    run.Context <- context

                    match run.State.Reconstruction with
                    | Some reconstruction when SemanticTypeCatalog.constantArgumentCount catalog > before ->
                        reconstruction.Products.Add(
                            ConstantArgumentInstance((SemanticTypeCatalog.tryConstantArgument catalog identity).Value)
                        )
                    | _ -> ()

                    identity
                | Error problem ->
                    run.Failures.Add(ConstantNormalizationFailure(typeId, problem))
                    typeId
            | FixedArrayShape array ->
                let length =
                    match array.Length with
                    | KnownExtent _ -> array.Length
                    | DependentExtent _ ->
                        match
                            SemanticTypeCatalog.constantExtent
                                catalog
                                (SemanticContext.builtins run.Context)
                                values.Tail.Head
                        with
                        | Some extent -> extent
                        | None ->
                            run.Failures.Add(
                                ConstantNormalizationFailure(
                                    typeId,
                                    { Id = "SEM282"
                                      Category = Semantic
                                      Stage = "const-evaluation"
                                      FileId = None
                                      Range = None
                                      Message = "array extent substitution is not an exact usize constant"
                                      Related = []
                                      Fixes = []
                                      Notes = [] }
                                )
                            )

                            array.Length

                let existing = SemanticTypeCatalog.tryFixedArrayByShape catalog values.Head length

                let result, context =
                    SemanticTypeCatalog.requestFixedArray catalog run.Context values.Head length

                run.Context <- context

                match run.State.Reconstruction, existing with
                | Some reconstruction, None ->
                    reconstruction.Products.Add(
                        FixedArrayInstance
                            { TypeId = result
                              ElementTypeId = values.Head
                              Length = length }
                    )
                | _ -> ()

                result
            | ApplicationShape application when run.State.Reconstruction.IsSome ->
                completeRepresentationIn run run.State.Reconstruction.Value application values
            | ApplicationShape application ->
                let template = applicationTemplate run.State builtins application

                match template with
                | ParameterTemplate parameter ->
                    match applyConstructor catalog builtins substitution parameter values with
                    | Ok(Some(template, arguments)) -> requestApplicationIn run template arguments
                    | Ok None -> typeId
                    | Error problem ->
                        run.Failures.Add(ConstructorApplicationFailure problem)
                        typeId
                | AssociatedTemplate _ -> requestApplicationIn run template values
                | _ ->
                    match SemanticTypeCatalog.tryApplication catalog application.TemplateTypeId values with
                    | Some existing -> existing
                    | None -> requestApplicationIn run template values

        let mutable step = advanceSubstitution run.State cursor substitution None
        let mutable result = None

        while result.IsNone do
            match step with
            | SubstitutionFinished value -> result <- Some value
            | SubstitutionDemand(typeId, shape, values) ->
                let value = finish typeId shape values
                step <- advanceSubstitution run.State cursor substitution (Some value)

        result.Value

    // Scalar selection shares this run's context, budget and exact conformance
    // matcher. The resolver is a local call argument, never retained in metadata.
    and private normalizeScalarIn run substitution term =
        let firstFailure = run.Failures.Count
        let catalog = run.State.Catalog
        let builtins = SemanticContext.builtins run.Context

        let problem id message =
            { Id = id
              Category = Semantic
              Stage = "const-evaluation"
              FileId = None
              Range = None
              Message = message
              Related = []
              Fixes = []
              Notes = [] }

        let dependencies = constantParameters term

        let rebased =
            // Keep caller bindings needed by parameters introduced through recipe rows.
            dependencies
            |> List.fold (fun bindings id -> Map.add id (substituteIn run substitution id) bindings) substitution

        let constants =
            SemanticTypeCatalog.constantArguments catalog
            |> Seq.map (fun argument -> argument.TypeId, argument.Term)
            |> Map.ofSeq

        let dependent (selection: AssociatedConstantSelection) =
            let pending = Stack<TypeId>(selection.Subject :: selection.Arguments)
            let visited = HashSet<TypeId>()
            let mutable symbolic = false

            while pending.Count > 0 && run.ConstantBudget.Remaining >= 0 do
                let id = pending.Pop()
                Meta.visitConstantWork run.ConstantBudget

                if visited.Add id then
                    match SemanticTypeCatalog.tryParameter catalog id with
                    | Some _ -> symbolic <- true
                    | None ->
                        let children =
                            match SemanticTypeCatalog.tryApplicationById catalog id with
                            | Some application -> application.Arguments
                            | None ->
                                match SemanticTypeCatalog.tryFixedArray catalog id with
                                | Some array -> array.ElementTypeId :: ConstantExtent.dependencies array.Length
                                | None ->
                                    match SemanticTypeCatalog.tryConstantArgument catalog id with
                                    | Some argument -> constantParameters argument.Term
                                    | None ->
                                        match SemanticTypeCatalog.tryCallable catalog id with
                                        | Some contract ->
                                            contract.ParameterTypes
                                            @ [ contract.ResultType ]
                                            @ Option.toList contract.FailureType
                                        | None ->
                                            match SemanticTypeCatalog.tryConstructor catalog id with
                                            | Some constructor ->
                                                constructor.Arguments |> List.choose (fun value -> value)
                                            | None ->
                                                match SemanticTypeCatalog.tryTuple catalog id with
                                                | Some elements -> elements
                                                | None -> []

                        children |> List.iter pending.Push

            if run.ConstantBudget.Remaining < 0 then
                Error(problem "SEM324" "associated selection exceeds its finite work limit")
            else
                Ok symbolic

        let resolve valueType selection =
            (if SemanticTypeCatalog.validAssociatedConstantSelection catalog selection valueType then
                 dependent selection
             else
                 Error(problem "SEM282" "associated constant selection has an invalid interface member signature"))
            |> Result.bind (fun symbolic ->
                if symbolic then
                    Ok None
                elif run.ActiveConstants.Count >= 128 then
                    Error(problem "SEM324" "associated constant ancestry exceeds its finite depth limit")
                elif not (run.ActiveConstants.Add selection) then
                    Error(problem "SEM325" "cyclic associated constant selection")
                else
                    try
                        let candidates =
                            interfaceCandidates
                                run.State
                                ImportedRule
                                DeclaredRule
                                selection.Interface
                                selection.Subject
                            |> Seq.choose (fun id ->
                                let rule = run.State.Rules[id]

                                matchHead run.State rule selection.Subject selection.Arguments
                                |> Option.filter (fun bindings -> provesIn run [] bindings rule.Prerequisites)
                                |> Option.map (fun bindings -> id, (rule, bindings)))
                            |> Map.ofSeq

                        match
                            Specialization.selectMostSpecific
                                (fun id -> candidates |> Map.tryFind id |> Option.bind (fun (rule, _) -> rule.Parent))
                                (candidates |> Map.keys |> Seq.toList)
                        with
                        | None -> Error(problem "SEM326" "associated constant selection is missing or ambiguous")
                        | Some selected ->
                            let _, bindings = candidates[selected]

                            match run.State.AssociatedConstants.TryGetValue selected with
                            | false, _ ->
                                Error(problem "SEM322" "selected associated constant recipes are not complete")
                            | true, values ->
                                match values |> List.tryFind (fst >> (=) selection.Name) with
                                | None ->
                                    Error(
                                        problem "SEM097" "selected conformance does not define the associated constant"
                                    )
                                | Some(_, value) ->
                                    // A supplied value cannot conceal an invalid declared
                                    // default at this exact concrete interface application.
                                    let checkedDefault =
                                        match run.State.AssociatedConstantDefaults.TryGetValue selection.Interface with
                                        | true, defaults ->
                                            match defaults |> List.tryFind (fst >> (=) selection.Name) with
                                            | Some(_, defaultValue) ->
                                                let head = run.State.Interfaces[selection.Interface]

                                                let arguments =
                                                    List.zip head.Parameters selection.Arguments
                                                    |> List.map (fun (parameter, argument) ->
                                                        parameter.TypeId, argument)
                                                    |> Map.ofList
                                                    |> Map.add head.SelfTypeId selection.Subject

                                                normalizeScalarIn run arguments defaultValue
                                                |> Result.bind (fun normalized ->
                                                    match normalized.Expression with
                                                    | ScalarValue _ -> Ok()
                                                    | _ ->
                                                        Error(
                                                            problem
                                                                "SEM322"
                                                                "concrete associated default retains unresolved dependencies"
                                                        ))
                                            | None -> Ok()
                                        | _ -> Ok()

                                    checkedDefault
                                    |> Result.bind (fun () -> normalizeScalarIn run bindings value)
                                    |> Result.bind (fun normalized ->
                                        match normalized.Expression with
                                        | ScalarValue _ -> Ok(Some normalized)
                                        | _ ->
                                            Error(
                                                problem
                                                    "SEM322"
                                                    "concrete associated constant retains unresolved dependencies"
                                            ))
                    finally
                        run.ActiveConstants.Remove selection |> ignore)

        if run.Failures.Count > firstFailure then
            Error(problem "SEM322" "associated constant operands failed type normalization")
        else
            Meta.substituteConstantTermIds run.ConstantBudget builtins constants rebased term
            |> Result.bind (
                Meta.normalizeConstantTermWithSelection
                    run.ConstantBudget
                    builtins
                    None
                    Buk.SourceSyntax.SyntheticOrigin.range
                    resolve
                    Map.empty
            )

    and private closeRepresentationIn run reconstruction typeId templateId (arguments: TypeId list) =
        match Map.tryFind templateId reconstruction.Templates with
        | Some template when
            template.Parameters.Length = arguments.Length
            && reconstruction.ClosedFields.Add typeId
            ->
            let substitution =
                List.zip template.Parameters arguments
                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                |> Map.ofList

            (template.Definition.Fields
             @ (template.Definition.Cases |> List.collect _.Fields))
            |> List.iter (fun field -> substituteIn run substitution field.Type |> ignore)
        | _ -> ()

    and private completeRepresentationIn run reconstruction (application: SemanticTypeCatalog.Application) arguments =
        let catalog = run.State.Catalog
        // A represented demand normalizes first. Its field closure runs before
        // the next sibling, including cache hits, so type discovery order survives.
        match normalizeAssociatedIn run application.TemplateTypeId arguments with
        | Some replacement -> replacement
        | None ->
            match SemanticTypeCatalog.tryApplication catalog application.TemplateTypeId arguments with
            | Some replacement ->
                (SemanticTypeCatalog.layers catalog).ReadDerived("representation", [ IdentityClaim.ofType replacement ])

                closeRepresentationIn run reconstruction replacement application.TemplateTypeId arguments
                replacement
            | None when arguments = application.Arguments -> application.TypeId
            | None ->
                let source =
                    SemanticTypeCatalog.tryRepresentation catalog application.TypeId
                    |> Option.defaultWith (fun () -> invalidOp "represented application has no field/case recipe")

                let replacement, context =
                    SemanticTypeCatalog.requestApplication catalog run.Context application.TemplateTypeId arguments

                run.Context <- context

                let fields =
                    source.FieldIds
                    |> List.map (fun (template, _) ->
                        let field, context = SemanticContext.addField run.Context
                        run.Context <- context
                        template, field)

                let cases =
                    source.CaseIds
                    |> List.map (fun (template, _) ->
                        let caseId, context = SemanticContext.addCase run.Context
                        run.Context <- context
                        template, caseId)

                // The represented members are one keyed entry of the demanding body's frame.
                (SemanticTypeCatalog.layers catalog)
                    .Created(
                        DerivedKey("representation", [ IdentityClaim.ofType replacement ]),
                        (fields |> List.map (snd >> IdentityClaim.ofField))
                        @ (cases |> List.map (snd >> IdentityClaim.ofCase))
                    )

                let generated =
                    { TypeId = replacement
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = arguments
                      FieldIds = fields
                      CaseIds = cases
                      Concrete = arguments |> List.forall (isConcrete reconstruction) }

                SemanticTypeCatalog.registerRepresentation catalog generated
                reconstruction.Products.Add(ApplicationInstance generated)
                closeRepresentationIn run reconstruction replacement application.TemplateTypeId arguments
                replacement

    and private requestApplicationIn run template arguments =
        let catalog = run.State.Catalog
        let builtins = SemanticContext.builtins run.Context
        let templateId = SemanticTypeCatalog.templateId builtins template

        if List.contains builtins.Allocator arguments then
            run.Failures.Add AllocatorTypeArgument

        let normalized =
            match template with
            | AssociatedTemplate slot -> normalizeAssociatedIn run slot arguments
            | _ -> None

        match normalized with
        | Some typeId -> typeId
        | None ->
            let typeId, context =
                SemanticTypeCatalog.requestApplication catalog run.Context templateId arguments

            run.Context <- context
            typeId

    and private normalizeAssociatedIn run slot arguments =
        let state = run.State

        match state.AssociatedReady, state.Slots.TryGetValue slot, arguments with
        | true, (true, owner), subject :: interfaceArguments when
            state.Reconstruction.IsSome
            || owner.Parameters.Length = interfaceArguments.Length
            ->
            if not (state.ActiveAssociated.Add(slot, arguments)) then
                run.Failures.Add(RecursiveAssociatedType slot)
                None
            else
                try
                    let candidates =
                        interfaceCandidates state ImportedRule DeclaredRule owner.InterfaceId subject
                        |> Seq.choose (fun id ->
                            let rule = state.Rules[id]

                            match rule.AssociatedTypes with
                            | Some types ->
                                matchHead state rule subject interfaceArguments
                                |> Option.filter (fun bindings -> provesIn run [] bindings rule.Prerequisites)
                                |> Option.bind (fun bindings ->
                                    if state.Reconstruction.IsSome || types.Length = owner.BindingCount then
                                        let binding = types |> List.tryFind (fst >> (=) owner.Name) |> Option.map snd

                                        if state.Reconstruction.IsSome || binding.IsSome then
                                            Some(id, (bindings, binding, rule.Parent))
                                        else
                                            None
                                    else
                                        None)
                            | _ -> None)
                        |> Map.ofSeq

                    Specialization.selectMostSpecific
                        (fun id -> candidates |> Map.tryFind id |> Option.bind (fun (_, _, parent) -> parent))
                        (candidates |> Map.keys |> Seq.toList)
                    |> Option.bind (fun id -> Map.tryFind id candidates)
                    |> Option.bind (fun (bindings, typeId, _) -> typeId |> Option.map (substituteIn run bindings))
                finally
                    state.ActiveAssociated.Remove(slot, arguments) |> ignore
        | _ -> None

    and private expandIn run constraints =
        Specialization.expandPrerequisites
            (fun (constraint': SemanticConstraint) ->
                match run.State.Interfaces.TryGetValue constraint'.InterfaceId with
                | true, interface' when interface'.Parameters.Length = constraint'.Arguments.Length ->
                    let substitution =
                        List.zip interface'.Parameters constraint'.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList
                        |> Map.add interface'.SelfTypeId constraint'.Subject

                    interface'.Prerequisites
                    |> List.map (fun prerequisite ->
                        { prerequisite with
                            Subject = substituteIn run substitution prerequisite.Subject
                            Arguments = prerequisite.Arguments |> List.map (substituteIn run substitution) })
                | _ -> [])
            constraints

    and private provesIn run availableConstraints bindings constraints =
        let requirements bindings (values: SemanticConstraint list) =
            values
            |> List.map (fun value ->
                substituteIn run bindings value.Subject,
                value.InterfaceId,
                value.Arguments |> List.map (substituteIn run bindings))

        let expanded = expandIn run availableConstraints

        let available requirement =
            let fromHolds =
                match requirement, run.State.FromInterfaceId, run.State.NeverType with
                | (subject, interfaceId, [ source ]), Some fromId, neverType when interfaceId = fromId ->
                    subject = source || neverType = Some source
                | _ -> false

            let predicateHolds =
                match requirement with
                | subject, interfaceId, [] ->
                    match BuiltinPredicateIdentity.tryInterface interfaceId with
                    | Some BuiltinPredicateIdentity.Copy ->
                        GenericBounds.provesCopy expanded subject
                        || (run.State.CopyProof
                            |> Option.exists (fun proof -> proof availableConstraints subject))
                    // A permission (decision BF-G3): every subject satisfies it.
                    | Some BuiltinPredicateIdentity.MustDrop -> true
                    | None -> false
                | _ -> false

            fromHolds
            || predicateHolds
            || (expanded
                |> Seq.exists (fun value -> (value.Subject, value.InterfaceId, value.Arguments) = requirement))

        let candidates (subject, interfaceId, arguments) =
            interfaceCandidates run.State DeclaredRule ImportedRule interfaceId subject
            |> Seq.choose (fun id ->
                let rule = run.State.Rules[id]

                matchHead run.State rule subject arguments
                |> Option.map (fun bindings -> id, rule.Parent, requirements bindings rule.Prerequisites))
            |> Seq.toList

        Specialization.provesPrerequisites available candidates (requirements bindings constraints)

    let private runWithBudget state context budget operation =
        let execution =
            { State = state
              Context = context
              Failures = ResizeArray()
              ConstantBudget = budget
              ActiveConstants = HashSet() }

        let value = operation execution

        { Value = value
          Context = execution.Context
          Failures = execution.Failures |> Seq.toList }

    let private run state context operation =
        runWithBudget state context (Meta.constantBudget ()) operation

    let substitute state context substitution typeId =
        run state context (fun execution -> substituteIn execution substitution typeId)

    // Source-required const consumers use this result before catalog publication.
    // Errors remain explicit; the returned context includes only completed demands.
    let normalizeConstantWithBudget state context budget substitution term =
        runWithBudget state context budget (fun execution -> normalizeScalarIn execution substitution term)

    let normalizeConstant state context substitution term =
        normalizeConstantWithBudget state context (Meta.constantBudget ()) substitution term

    let requestApplication state context template arguments =
        run state context (fun execution -> requestApplicationIn execution template arguments)

    let expandConstraints state context constraints =
        run state context (fun execution -> expandIn execution constraints)

    let provesPrerequisitesWithBudget state context budget available bindings constraints =
        runWithBudget state context budget (fun execution -> provesIn execution available bindings constraints)

    let provesPrerequisites state context available bindings constraints =
        provesPrerequisitesWithBudget state context (Meta.constantBudget ()) available bindings constraints

    let matchConformanceWithConstraints state context available conformanceId subject arguments =
        run state context (fun execution ->
            let rule = state.Rules[conformanceId]

            matchHead state rule subject arguments
            |> Option.filter (fun bindings -> provesIn execution available bindings rule.Prerequisites))

    let matchConformance state context conformanceId subject arguments =
        matchConformanceWithConstraints state context [] conformanceId subject arguments

    // Directional source matching permits partial bindings and visits the target
    // before interface arguments. The shared graph matcher pops its roots in
    // reverse, so its input stack is reversed at this boundary.
    let matchPattern
        catalog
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
            let children expected found =
                matchShape catalog expected found
                |> Option.map (function
                    | Members pairs -> pairs
                    | CallableMembers(parameters, result, failure) -> parameters @ [ result ] @ failure)

            SemanticTypeGraph.tryMatchPairs
                ignore
                (parameters |> List.map _.TypeId |> Set.ofList)
                children
                (List.zip (target :: arguments) (subject :: interfaceArguments) |> List.rev)

    // Symmetric overlap binds variables from both heads and rejects occurs cycles.
    // Preserve constructor-hole and callable child order: each successful child
    // can extend the bindings for the next child.
    // Source imports seed both indexes; normalization adopts generated applications
    // before returning to the driver. These read-only walks therefore use the
    // shared catalog without starting declaration demands or allocating identities.
    let headsOverlap
        catalog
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

                let rec occurs visiting needle value =
                    let value = resolve Set.empty value

                    if value = needle then
                        true
                    elif Set.contains value visiting then
                        false
                    else
                        let visiting = Set.add value visiting

                        match SemanticTypeCatalog.tryConstructor catalog value with
                        | Some constructor ->
                            constructor.Arguments
                            |> List.choose (fun value -> value)
                            |> List.exists (occurs visiting needle)
                        | None ->
                            match SemanticTypeCatalog.tryApplicationById catalog value with
                            | Some application -> application.Arguments |> List.exists (occurs visiting needle)
                            | None ->
                                match SemanticTypeCatalog.tryCallable catalog value with
                                | Some callable ->
                                    (callable.ResultType :: (callable.FailureType |> Option.toList)
                                     @ callable.ParameterTypes)
                                    |> List.exists (occurs visiting needle)
                                | None ->
                                    match SemanticTypeCatalog.tryTuple catalog value with
                                    | Some elements -> elements |> List.exists (occurs visiting needle)
                                    | None ->
                                        match SemanticTypeCatalog.tryFixedArray catalog value with
                                        | Some array -> occurs visiting needle array.ElementTypeId
                                        | None -> false

                let left = resolve Set.empty left
                let right = resolve Set.empty right

                if left = right || Set.contains (left, right) visiting then
                    Some bindings
                elif variables.Contains left then
                    if occurs Set.empty left right then
                        None
                    else
                        Some(Map.add left right bindings)
                elif variables.Contains right then
                    if occurs Set.empty right left then
                        None
                    else
                        Some(Map.add right left bindings)
                else
                    let visiting = Set.add (left, right) visiting

                    match
                        SemanticTypeCatalog.tryConstructor catalog left,
                        SemanticTypeCatalog.tryConstructor catalog right
                    with
                    | Some left, Some right when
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
                    | _ ->
                        match
                            SemanticTypeCatalog.tryApplicationById catalog left,
                            SemanticTypeCatalog.tryApplicationById catalog right
                        with
                        | Some left, Some right when
                            left.TemplateTypeId = right.TemplateTypeId
                            && left.Arguments.Length = right.Arguments.Length
                            ->
                            List.zip left.Arguments right.Arguments
                            |> List.fold
                                (fun state (left, right) ->
                                    state |> Option.bind (fun current -> unify visiting current left right))
                                (Some bindings)
                        | _ ->
                            match
                                SemanticTypeCatalog.tryCallable catalog left,
                                SemanticTypeCatalog.tryCallable catalog right
                            with
                            | Some left, Some right when sameCallableShape left right ->
                                List.zip left.ParameterTypes right.ParameterTypes
                                |> List.fold
                                    (fun state (left, right) ->
                                        state |> Option.bind (fun current -> unify visiting current left right))
                                    (Some bindings)
                                |> Option.bind (fun current -> unify visiting current left.ResultType right.ResultType)
                                |> Option.bind (fun current ->
                                    match left.FailureType, right.FailureType with
                                    | None, None -> Some current
                                    | Some left, Some right -> unify visiting current left right
                                    | _ -> None)
                            | _ ->
                                match
                                    SemanticTypeCatalog.tryTuple catalog left,
                                    SemanticTypeCatalog.tryTuple catalog right
                                with
                                | Some left, Some right when left.Length = right.Length ->
                                    List.zip left right
                                    |> List.fold
                                        (fun state (left, right) ->
                                            state |> Option.bind (fun current -> unify visiting current left right))
                                        (Some bindings)
                                | _ ->
                                    match
                                        SemanticTypeCatalog.tryFixedArray catalog left,
                                        SemanticTypeCatalog.tryFixedArray catalog right
                                    with
                                    | Some left, Some right when left.Length = right.Length ->
                                        unify visiting bindings left.ElementTypeId right.ElementTypeId
                                    | _ -> None

            unify Set.empty Map.empty leftTarget rightTarget
            |> Option.bind (fun initial ->
                List.zip leftArguments rightArguments
                |> List.fold
                    (fun state (left, right) ->
                        state |> Option.bind (fun current -> unify Set.empty current left right))
                    (Some initial))
            |> Option.isSome
