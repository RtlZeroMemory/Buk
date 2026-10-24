// What this file is:
// BinderNodes, the binder's explicit cross-body nodes (PERF-IDENTITY-001 T4.7).
// What it does:
// Names each step of package binding in which one body's result reaches another function as
// a node with explicit inputs and a product: header-affecting bare-`fails` inference, one
// ordinary body, the commit of body products, default-noop witnesses, the application
// closure, the post-body recursive-storage check and the function-fact solvers.
// Why and how:
// Binding.bindModuleCore demands the nodes in the canonical order (header order for bodies,
// demand order for applications, decision R34). A binding that keeps body products across
// requests (FRONT2, T4.7 d) demands each ordinary body as the Internal query `Body` (ruling R93):
// an unchanged body whose sharing of keyed entries is unchanged replays its kept product through
// the same commit (`replayCommit`) plus its logged store writes, translated into this binding;
// any other body binds again (counter `bodies-bound`).
// A node's diagnostics are its own contiguous slice of the package list, so a later phase can
// attribute them to the node (a fact node's caller diagnostics never belong to a body).
namespace Buk.Semantics

open System.Collections.Generic
open System.Threading
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal BinderNodes =
    open BindingModel

    // Each IT4 inference round adds at least one member to some inferred set;
    // a group that still grows after this many rounds is rejected (SEM413).
    [<Literal>]
    let private InferredFailureRoundLimit = 64

    /// One ordinary body bound against the declaration layer: its function, the thunks it
    /// generated, the identity frontier it reached and its touch sequence (R67): every keyed
    /// overlay entry it created or read past the declaration layer, in order. `Before` and
    /// `After` bound the identities its frame allocated; its own locals and cleanups are the
    /// unclaimed ones in that range (body ordinals).
    type BodyProduct =
        { Header: FunctionHeader
          Function: BoundFunction
          Thunks: (BoundFunction * SemanticGenericParameter list * FunctionHeader) list
          Context: SemanticContext
          Touches: OverlayEvent array
          Before: SemanticContext
          After: SemanticContext }

    let private bodyOrdinal domain =
        domain = LocalDomain || domain = CleanupDomain

    /// Every identity a touch sequence claims, through every entry it created or read.
    let touchClaims (touches: OverlayEvent array) =
        let claims = HashSet<IdentityClaim>()
        let visited = HashSet<OverlayEntry>(HashIdentity.Reference)

        let rec walk (entry: OverlayEntry) =
            if visited.Add entry then
                for event in entry.Events do
                    match event with
                    | Claimed claim -> claims.Add claim |> ignore
                    | Created child
                    | Referenced child -> walk child
                    | Wrote _ -> ()

        for event in touches do
            match event with
            | Created entry
            | Referenced entry -> walk entry
            | Claimed claim -> claims.Add claim |> ignore
            | Wrote _ -> ()

        claims

    /// Fails closed (BND003) when a product's function or thunks name an overlay identity
    /// (past the frozen `frontier`) that its touch closure does not claim, its own locals and
    /// cleanups excepted: a replay could not map that identity (R67 i, R83).
    let private requireClaimed (frontier: SemanticContext) (product: BodyProduct) =
        let claims = touchClaims product.Touches

        let check (claim: IdentityClaim) =
            let overlay = claim.Value >= SemanticContext.next claim.Domain frontier

            let ownOrdinal =
                bodyOrdinal claim.Domain
                && claim.Value >= SemanticContext.next claim.Domain product.Before
                && claim.Value < SemanticContext.next claim.Domain product.After

            if overlay && not ownOrdinal && not (claims.Contains claim) then
                invalidOp
                    $"BND003 body '{product.Header.Name}' names {IdentityClaim.domainName claim.Domain} {claim.Value} that its touch sequence does not claim"

        let seen (claimOf: 'T -> IdentityClaim) (value: 'T) =
            check (claimOf value)
            value

        let mapping: IdentityMapping =
            { Type = seen IdentityClaim.ofType
              Field = seen IdentityClaim.ofField
              Case = seen IdentityClaim.ofCase
              Function = seen IdentityClaim.ofFunction
              Body = seen IdentityClaim.ofBody
              Local = seen IdentityClaim.ofLocal
              Cleanup = seen IdentityClaim.ofCleanup
              Interface = seen IdentityClaim.ofInterface
              Conformance = seen IdentityClaim.ofConformance
              Range = id }

        for function' in product.Function :: (product.Thunks |> List.map (fun (thunk, _, _) -> thunk)) do
            BoundRewrite.function' mapping function' |> ignore

    /// The functions and templates bodies contribute, in commit order.
    type BoundBodies =
        { Functions: ResizeArray<BoundFunction>
          Templates: ResizeArray<SemanticFunctionTemplate>
          SyntheticHeaders: ResizeArray<FunctionHeader> }

    /// The diagnostics a node appended to the package list.
    type NodeDiagnostics = { First: int; Count: int }

    let private sliceSince (errors: ResizeArray<Diagnostic>) first =
        { First = first
          Count = errors.Count - first }

    // Preparation returns before execution so recursive constant demand does not retain the
    // body-construction frame of the caller.
    let private runPrepared prepare header =
        let run = prepare header
        run ()

    /// The finite-scalar members synthesized so far: they are complete functions, not bodies.
    let synthesizedFunctions (state: DeclarationCompletion.State) =
        state.FiniteScalarFunctions
        |> Seq.map (fun function' -> function'.FunctionId)
        |> Set.ofSeq

    let createBodies () =
        { Functions = ResizeArray()
          Templates = ResizeArray()
          SyntheticHeaders = ResizeArray() }

    /// The worker-private module over the current declaration layer (T5.2): every layered
    /// store is its `LayerScope.Fork` counterpart at the same locator, every plain owner
    /// is its owner's fork seeded with the canonical contents (constant depths, active
    /// chains, containment and crossing caches and cumulative work included), mutable
    /// drafts are cloned by their owners, and the initializer producer and the
    /// normalization Copy predicate are the same producers rebound to the private module.
    /// Diagnostics start empty and the allocation cursor starts at the canonical cursor;
    /// the canonical merge owns both from there. A snapshot is taken only between nodes,
    /// never inside an active constant schedule.
    let forkModule (checkWork: unit -> unit) (moduleState: BodyBinding.ModuleState) =
        let state = moduleState.Declaration

        if state.ConstantScheduling then
            invalidOp "BND008 a body snapshot cannot fork an active constant schedule"

        let layers = state.Layers.Fork()
        let catalog = SemanticTypeCatalog.fork layers state.TypeCatalog
        let scope = ModuleScope.fork layers state.Scope

        let declaration: DeclarationCompletion.State =
            { state with
                CheckInferenceWork = checkWork
                Layers = layers
                NormalizationSites =
                    System.Collections.Generic.Stack<DeclarationCompletion.NormalizationSite>(
                        state.NormalizationSites |> Seq.rev
                    )
                TypeApplicationOrigins = layers.Forked state.TypeApplicationOrigins
                FunctionApplicationOrigins = layers.Forked state.FunctionApplicationOrigins
                TypeGrowth = InstantiationGrowth.fork layers state.TypeGrowth
                GrowingApplications = layers.Forked state.GrowingApplications
                Scope = scope
                Names = DeclarationIndex.forkNames scope state.Names
                Errors = ResizeArray<Diagnostic>()
                Headers = ResizeArray(state.Headers)
                ConstantDeclarations = DeclarationIndex.forkConstantSources state.ConstantDeclarations
                ConstantState = ConstantBinding.fork layers state.ConstantState
                ConstantScheduling = false
                ConstantPending = Stack()
                ConstantQueued = HashSet()
                ConstantWaiting = Dictionary()
                SourceApplications = DeclarationIndex.forkApplications layers state.SourceApplications
                SourceTemplates = DeclarationIndex.forkTemplates layers state.SourceTemplates
                TypeCatalog = catalog
                Normalization = TypeNormalization.fork layers catalog state.Normalization
                TypeSyntax = TypeSyntaxBinding.fork layers state.TypeSyntax
                FunctionApplications = FunctionApplications.fork layers state.FunctionApplications
                ApplicationDefinitions = TypeDefinitions.forkApplications layers state.ApplicationDefinitions
                TypeDefinitions = TypeDefinitions.fork layers state.TypeDefinitions
                FunctionSignatures = FunctionSignatures.fork layers state.FunctionSignatures
                ExternCompletions = FunctionSignatures.forkExtern layers state.ExternCompletions
                TypeContainment = TypeDefinitions.forkContainment state.TypeContainment
                CollectionCleanupHeaders = layers.Forked state.CollectionCleanupHeaders
                CollectionCleanupFunctions = layers.Forked state.CollectionCleanupFunctions
                OwnedConstantNames = HashSet(state.OwnedConstantNames)
                FiniteScalarFunctions = layers.Forked state.FiniteScalarFunctions
                SyntheticTypes = layers.Forked state.SyntheticTypes
                InterfaceCompletions = InterfaceBinding.fork state.InterfaceCompletions
                BoundaryContracts = DeclarationContracts.forkBoundaries layers state.BoundaryContracts
                ConformanceDeclarations = ConformanceDeclarations.fork layers state.ConformanceDeclarations
                CrossingState = Concurrency.forkCrossingState state.CrossingState }

        let forked: BodyBinding.ModuleState =
            { Declaration = declaration
              CompletedCleanupHeaders = DeclarationContracts.forkCleanupIndex moduleState.CompletedCleanupHeaders
              AuthenticatedProtocols = moduleState.AuthenticatedProtocols
              OwnedConstantNames = declaration.OwnedConstantNames
              CanonicalFixCandidates = layers.Forked moduleState.CanonicalFixCandidates
              ClosureAuthorityFacts = layers.Forked moduleState.ClosureAuthorityFacts
              ExpressionInferenceFacts = layers.Forked moduleState.ExpressionInferenceFacts
              UnsafeOperations = layers.Forked moduleState.UnsafeOperations
              PatternCallChecks = layers.Forked moduleState.PatternCallChecks
              SyntheticTypeTemplates = layers.Forked moduleState.SyntheticTypeTemplates
              SuspensionHolds = layers.Forked moduleState.SuspensionHolds
              CancellationEdges = layers.Forked moduleState.CancellationEdges
              GeneratedFunctions = layers.Forked moduleState.GeneratedFunctions
              GeneratedEnvironments = layers.Forked moduleState.GeneratedEnvironments
              GenerativeSites = layers.Forked moduleState.GenerativeSites }

        // The same prepared initializer producer, rebound to the private module (the sole
        // reverse edge from declaration completion into bodies), and the same structural
        // Copy predicate over the private declaration state.
        let rec bindInitializer (request: InitializerRequest) : InitializerBindingResult =
            let run = BodyBinding.prepareInitializer forked bindInitializer request
            run ()

        TypeNormalization.registerCopyProof
            declaration.Normalization
            (DeclarationCompletion.isStructurallyCopy declaration bindInitializer)

        forked, bindInitializer

    /// Node `HeaderBodyScc` (R44: one node over every private bare-`fails` body). Each round
    /// rebinds every inferred body under the current provisional contracts in a discarded
    /// frame; members only accumulate, so the rounds reach a fixed point for recursive and
    /// mutually recursive groups. The product is the rewritten headers and SEM413.
    let headerFailures (moduleState: BodyBinding.ModuleState) bindInitializer =
        let state = moduleState.Declaration
        let headers = state.Headers
        let errors = state.Errors
        let first = errors.Count

        let inferredFailures =
            headers
            |> Seq.filter (fun header -> header.Syntax.InferredFailure.IsSome)
            |> Seq.map _.FunctionId
            |> Seq.toList

        if not inferredFailures.IsEmpty then
            let catalog = state.TypeCatalog
            let rejected = HashSet<FunctionId>()
            let mutable changed = true
            let mutable rounds = 0

            while changed && rounds < InferredFailureRoundLimit do
                changed <- false
                rounds <- rounds + 1

                for functionId in inferredFailures do
                    if not (rejected.Contains functionId) then
                        let index = headers.FindIndex(fun header -> header.FunctionId = functionId)
                        let header = headers[index]

                        // Each inference bind is speculative: its frame is discarded, so no
                        // application, closure environment, draft or origin it created survives
                        // (R45). Identities it allocated stay consumed, never reused.
                        match
                            state.Layers.Speculate(fun () ->
                                BodyBinding.inferFailureMembers moduleState bindInitializer header)
                        with
                        | Error _ -> rejected.Add functionId |> ignore
                        | Ok(members, next) ->
                            state.Context <- SemanticContext.merge state.Context next

                            let previous =
                                header.FailureType
                                |> Option.map (fun failure ->
                                    SemanticTypeCatalog.tryFailureSet catalog failure
                                    |> Option.defaultValue [ failure ])
                                |> Option.defaultValue []

                            let failure =
                                match List.distinct (previous @ members) with
                                | [] -> None
                                | values -> Some(DeclarationCompletion.requestFailureSet state values)

                            if failure <> header.FailureType then
                                changed <- true
                                let updated = { header with FailureType = failure }
                                headers[index] <- updated
                                FunctionSignatures.replaceInferredFailure state.FunctionSignatures updated

            if changed then
                for functionId in inferredFailures do
                    let header = headers.Find(fun header -> header.FunctionId = functionId)

                    header.Syntax.InferredFailure
                    |> Option.iter (fun range ->
                        errors.Add(
                            diagnostic
                                "SEM413"
                                state.Tree
                                range
                                $"bare 'fails' inference of '{header.Name}' does not reach a fixed point within {InferredFailureRoundLimit} rounds"
                        ))

        sliceSince errors first

    /// Node `Body(declaration key)`: one ordinary body bound against the declaration layer.
    /// Retained products and the explicit re-commit observer capture its touch sequence;
    /// ordinary requests need neither replay metadata nor its BND002/BND003 claim walks.
    /// Speculative store journals remain independent of this commit-only capture.
    let body capture (moduleState: BodyBinding.ModuleState) bindInitializer (header: FunctionHeader) =
        let state = moduleState.Declaration
        let before = state.Context

        if capture then
            state.Layers.BeginBody()

        let bound =
            try
                runPrepared (BodyBinding.prepareFunction moduleState bindInitializer) header
            with _ ->
                if capture then
                    state.Layers.AbandonBody()

                reraise ()

        match bound with
        | Ok(FunctionBodyBinding function', thunks, next) ->
            let after = SemanticContext.merge state.Context next

            let product =
                { Header = header
                  Function = function'
                  Thunks = thunks
                  Context = next
                  Touches =
                    if capture then
                        state.Layers.EndBody(before, after)
                    else
                        [||]
                  Before = before
                  After = after }

            // Only a kept product is ever replayed, so only a kept product must prove that its
            // touch closure claims every overlay identity it names (K4: no claim walk otherwise).
            if state.Layers.LogWrites then
                state.Layers.Frontier
                |> Option.iter (fun frontier -> requireClaimed frontier product)

            Ok product
        | Ok(ConstantInitializerBinding _, _, _) ->
            if capture then
                state.Layers.AbandonBody()

            invalidOp "function binding returned a constant initializer"
        | Error problems ->
            if capture then
                state.Layers.AbandonBody()

            Error problems

    /// Commits one body product: its function or template, its thunks and its identities.
    let commit (state: DeclarationCompletion.State) (bodies: BoundBodies) (product: BodyProduct) =
        let header = product.Header

        if header.GenericParameters.IsEmpty then
            bodies.Functions.Add product.Function
        else
            bodies.Templates.Add
                { Function = product.Function
                  Parameters = header.GenericParameters
                  GenerativeParameter = header.GenerativeParameter
                  Constraints = header.Constraints }

        for thunk, parameters, thunkHeader in product.Thunks do
            bodies.SyntheticHeaders.Add thunkHeader

            if parameters.IsEmpty then
                bodies.Functions.Add thunk
            else
                bodies.Templates.Add
                    { Function = thunk
                      Parameters = parameters
                      GenerativeParameter = None
                      Constraints = thunkHeader.Constraints }

        state.Context <- SemanticContext.merge state.Context product.Context

    /// The target of a replay commit (R67): the snapshot's allocation cursor and every shared
    /// keyed entry already assigned in it, by spelled key, with its own identities there.
    type CommitTarget =
        { mutable Cursor: SemanticContext
          Assigned: Dictionary<string, IdentityClaim list> }

    let commitTarget cursor =
        { Cursor = cursor
          Assigned = Dictionary() }

    let private ownClaims (entry: OverlayEntry) =
        entry.Events
        |> Seq.choose (function
            | Claimed claim -> Some claim
            | Created _
            | Referenced _
            | Wrote _ -> None)
        |> Seq.toList

    /// Commits one body product into a target through its touch sequence. A shared entry the
    /// target already holds maps onto its identities there; every other entry receives fresh
    /// identities from the target's cursor at its touch, in the product's order. Locals and
    /// cleanups are body ordinals: the body's own and those of its new entries are allocated
    /// last, in the product's order. A fresh bind is this commit at the frontier it bound
    /// against, so the map is then the identity; a shifted target shifts every identity.
    /// `spell` names a shared entry in the product's own snapshot (None: owned, never shared).
    /// Returns the product-to-target identity map.
    let replayCommit (target: CommitTarget) (spell: OverlayEntry -> string option) (product: BodyProduct) =
        let map = Dictionary<IdentityClaim, IdentityClaim>()
        let visited = HashSet<OverlayEntry>(HashIdentity.Reference)
        let ordinals = ResizeArray<IdentityClaim>()
        let assignedLater = ResizeArray<string * IdentityClaim list>()

        let allocate (claim: IdentityClaim) =
            let fresh, next = SemanticContext.allocate claim.Domain target.Cursor
            target.Cursor <- next
            map[claim] <- fresh

        // `held`: the entry is reached from an entry the target already holds. Everything
        // such an entry's creation created or read is the target's own as well, so it must
        // be held too: an unheld entry there would receive identities nothing backs (DET-F2).
        let rec ensure (held: bool) (entry: OverlayEntry) =
            if visited.Add entry then
                let key = spell entry

                let assigned =
                    key
                    |> Option.bind (fun key ->
                        match target.Assigned.TryGetValue key with
                        | true, claims -> Some claims
                        | _ -> None)

                match assigned with
                | Some claims ->
                    let own = ownClaims entry

                    if
                        own.Length <> claims.Length
                        || List.exists2
                            (fun (source: IdentityClaim) target -> source.Domain <> target.Domain)
                            own
                            claims
                    then
                        invalidOp "BND003 a replayed overlay entry does not match the entry its key names"

                    List.iter2 (fun source target -> map[source] <- target) own claims

                    for event in entry.Events do
                        match event with
                        | Created child
                        | Referenced child -> ensure true child
                        | Claimed _
                        | Wrote _ -> ()
                | None when held ->
                    invalidOp "BND003 an overlay entry under an entry the target holds is not held by the target"
                | None ->
                    for event in entry.Events do
                        match event with
                        | Claimed claim when bodyOrdinal claim.Domain -> ordinals.Add claim
                        | Claimed claim -> allocate claim
                        | Created child
                        | Referenced child -> ensure false child
                        | Wrote _ -> ()

                    key |> Option.iter (fun key -> assignedLater.Add((key, ownClaims entry)))

        for event in product.Touches do
            match event with
            | Created entry
            | Referenced entry -> ensure false entry
            | Claimed _ -> invalidOp "BND003 a body touch sequence claims an identity outside an entry"
            | Wrote _ -> ()

        for domain in [ LocalDomain; CleanupDomain ] do
            for value = SemanticContext.next domain product.Before to SemanticContext.next domain product.After - 1 do
                let claim = { Domain = domain; Value = value }

                if not (map.ContainsKey claim) then
                    ordinals.Add claim

        for claim in ordinals |> Seq.distinct |> Seq.sortBy (fun claim -> claim.Domain, claim.Value) do
            allocate claim

        for key, claims in assignedLater do
            target.Assigned[key] <- claims |> List.map (fun claim -> map[claim])

        map

    /// Spells the shared entries of one product in its own snapshot: a shape by its structural
    /// content key (`stableTypeKey`), a derived entry by its role and spelled subjects. An
    /// identity of the frozen declaration layer spells as itself (both sides of a commit share
    /// one declaration layer); an overlay identity spells as the entry that claims it. Owned
    /// entries name the owned types inside a shape by role and ordinal within the body.
    let spellEntries (catalog: SemanticTypeCatalog.Catalog) (frontier: SemanticContext) (product: BodyProduct) =
        let owners = Dictionary<IdentityClaim, OverlayEntry * int>()
        let owned = Dictionary<OverlayEntry, string>(HashIdentity.Reference)
        let ordinals = Dictionary<string, int>()
        let visited = HashSet<OverlayEntry>(HashIdentity.Reference)

        let rec walk (entry: OverlayEntry) =
            if visited.Add entry then
                match entry.Key with
                | OwnedKey role ->
                    let ordinal =
                        match ordinals.TryGetValue role with
                        | true, value -> value
                        | _ -> 0

                    ordinals[role] <- ordinal + 1
                    owned[entry] <- $"owned/{role}/{ordinal}"
                | ShapeKey
                | DerivedKey _ -> ()

                // An owned type is named by its claim ordinal within the entry, so logged writes
                // between claims never change a spelling.
                let mutable claimIndex = 0

                for event in entry.Events do
                    match event with
                    | Claimed claim ->
                        owners[claim] <- (entry, claimIndex)
                        claimIndex <- claimIndex + 1
                    | Created child
                    | Referenced child -> walk child
                    | Wrote _ -> ()

        for event in product.Touches do
            match event with
            | Created entry
            | Referenced entry -> walk entry
            | Claimed _
            | Wrote _ -> ()

        let ownedTypes =
            owners
            |> Seq.choose (fun pair ->
                let entry, index = pair.Value

                match owned.TryGetValue entry with
                | true, name when pair.Key.Domain = TypeDomain ->
                    StableKey.create $"{name}/{index}"
                    |> Result.toOption
                    |> Option.map (fun key -> IdentityClaim.typeId pair.Key, key)
                | _ -> None)
            |> Map.ofSeq

        let spelled = Dictionary<OverlayEntry, string>(HashIdentity.Reference)

        let rec spellClaim (claim: IdentityClaim) =
            if claim.Value < SemanticContext.next claim.Domain frontier then
                $"{IdentityClaim.domainName claim.Domain}#{claim.Value}"
            else
                match owners.TryGetValue claim with
                | true, (entry, index) -> $"{spellEntry entry}#{index}"
                | _ -> invalidOp "BND003 an overlay identity no keyed entry of the product claims"

        and spellEntry (entry: OverlayEntry) =
            match spelled.TryGetValue entry with
            | true, value -> value
            | _ ->
                let value =
                    match entry.Key with
                    | OwnedKey _ -> owned[entry]
                    | ShapeKey ->
                        match ownClaims entry with
                        | primary :: _ ->
                            "shape:"
                            + StableKey.value (
                                SemanticTypeCatalog.stableTypeKeyWith catalog ownedTypes (IdentityClaim.typeId primary)
                            )
                        | [] -> invalidOp "BND003 a shape entry claims no type"
                    | DerivedKey(role, subjects) ->
                        role + "(" + (subjects |> List.map spellClaim |> String.concat ",") + ")"

                spelled[entry] <- value
                value

        fun (entry: OverlayEntry) ->
            match entry.Key with
            | OwnedKey _ -> None
            | ShapeKey
            | DerivedKey _ -> Some(spellEntry entry)

    /// A body product kept across requests (FRONT2, T4.7 d): the product with every source
    /// position encoded (`BodyReuse.encode`) and its created entries copied with encoded writes,
    /// the spelled key of every shared entry it reaches, the entries it created, and why it cannot
    /// be replayed, if it cannot. Dense identities stay those of the binding that bound it.
    type KeptBody =
        {
            Product: BodyProduct
            Spelled: Dictionary<OverlayEntry, string>
            Created: HashSet<OverlayEntry>
            /// The declaration-layer objects the product holds by reference, by function identity.
            Declared: Dictionary<obj, FunctionId>
            /// Actual ordered constant visits/spends on the original module budget. Current
            /// refuses an exhausted trace; replay charges through that same budget owner.
            ConstantWork: ConstantWorkReceipt
            Refused: string option
        }

    /// The `Body` query's product: a kept body, or a rejected one (never replayed; a rejected body
    /// binds again on every request so its diagnostics and partial writes are fresh).
    type BodyOutcome =
        | KeptBody of KeptBody
        | RejectedBody of Diagnostic list

    let private translateWrite (value: obj -> obj) (write: LayerWrite) =
        let rec locator =
            function
            | ChildStore(parent, key) -> ChildStore(locator parent, value key)
            | other -> other

        match write with
        | MapAdd(store, key, item) -> MapAdd(locator store, value key, value item)
        | MapSet(store, key, item) -> MapSet(locator store, value key, value item)
        | MapRemove(store, key) -> MapRemove(locator store, value key)
        | MapOffer(store, key, item) -> MapOffer(locator store, value key, value item)
        | MapClear store -> MapClear(locator store)
        | SetAdd(store, item) -> SetAdd(locator store, value item)
        | SetRemove(store, item) -> SetRemove(locator store, value item)
        | ListAdd(store, item) -> ListAdd(locator store, value item)
        | ListAddRange(store, items) -> ListAddRange(locator store, Array.map value items)
        | ListSet(store, index, item) -> ListSet(locator store, index, value item)
        | ListClear store -> ListClear(locator store)
        | MapMutated(store, key, item, mutation) -> MapMutated(locator store, value key, value item, mutation)

    let private writeStore =
        function
        | MapAdd(store, _, _)
        | MapSet(store, _, _)
        | MapRemove(store, _)
        | MapOffer(store, _, _)
        | MapClear store
        | SetAdd(store, _)
        | SetRemove(store, _)
        | ListAdd(store, _)
        | ListAddRange(store, _)
        | ListSet(store, _, _)
        | ListClear store
        | MapMutated(store, _, _, _) -> store

    // Copies the entries a product created, mapping their claims and keys and their logged
    // writes; an entry it only read is kept as it is (`existing` names its counterpart).
    // A created entry the target already `held` is a read there: a bind at the target's
    // position would have touched the held entry, never created it, so it becomes a
    // reference to its counterpart and nothing of it is copied (INT-3). A read of an entry
    // the product itself creates (a later entry's creation reading it) names that entry's
    // copy, whatever the walk order: the target registers the copies only after the walk,
    // so `existing` cannot resolve them, and the product must hold one object per entry or
    // its spelling and sharing would name a foreign identity (INT-3b).
    let private copyCreated
        (claim: IdentityClaim -> IdentityClaim)
        (write: LayerWrite -> LayerWrite)
        (existing: OverlayEntry -> OverlayEntry)
        (held: OverlayEntry -> bool)
        (touches: OverlayEvent array)
        =
        let creations = HashSet<OverlayEntry>(HashIdentity.Reference)

        let rec collect (entry: OverlayEntry) =
            if not (held entry) && creations.Add entry then
                for event in entry.Events do
                    match event with
                    | Created child -> collect child
                    | Referenced _
                    | Claimed _
                    | Wrote _ -> ()

        for event in touches do
            match event with
            | Created entry -> collect entry
            | Referenced _
            | Claimed _
            | Wrote _ -> ()

        let copies = Dictionary<OverlayEntry, OverlayEntry>(HashIdentity.Reference)

        let rec copy (entry: OverlayEntry) =
            match copies.TryGetValue entry with
            | true, value -> value
            | _ ->
                let key =
                    match entry.Key with
                    | DerivedKey(role, subjects) -> DerivedKey(role, List.map claim subjects)
                    | other -> other

                let target = OverlayEntry key
                copies[entry] <- target

                for event in entry.Events do
                    target.Events.Add(event' event)

                target

        and event' =
            function
            | Claimed value -> Claimed(claim value)
            | Created child when held child -> Referenced(existing child)
            | Created child -> Created(copy child)
            | Referenced child when creations.Contains child -> Referenced(copy child)
            | Referenced child -> Referenced(existing child)
            | Wrote value -> Wrote(write value)

        let events = touches |> Array.map event'
        events, copies

    /// The function headers of the frozen declaration layer and the imports, by identity, and each
    /// header and its syntax by object. A kept value naming one of these objects (a template's header
    /// or syntax inside an applied header) holds it by reference and records its identity, and a
    /// replay resolves it to this binding's header of that identity (equal by the layer
    /// fingerprint), never to a translated copy: the syntax spans the template's own body, which
    /// is no input of the product.
    type DeclaredLayer =
        { Headers: Dictionary<FunctionId, FunctionHeader>
          Objects: Dictionary<obj, FunctionId> }

    let declaredLayer (state: DeclarationCompletion.State) =
        let frontier = state.Layers.Frontier.Value
        let headers = Dictionary<FunctionId, FunctionHeader>()
        let objects = Dictionary<obj, FunctionId>(HashIdentity.Reference)

        for header in
            Seq.concat
                [ state.Headers :> seq<_>
                  state.ImportedHeaders
                  state.ImportedTemplateHeaders ] do
            if
                FunctionId.value header.FunctionId < SemanticContext.next FunctionDomain frontier
                && headers.TryAdd(header.FunctionId, header)
            then
                objects.TryAdd(box header, header.FunctionId) |> ignore
                objects.TryAdd(box header.Syntax, header.FunctionId) |> ignore

        { Headers = headers; Objects = objects }

    // Keeping holds a declared object by reference and records its identity in `declared`.
    let private keepingReferences (layer: DeclaredLayer) (declared: Dictionary<obj, FunctionId>) =
        let keep (value: obj) : obj option =
            match layer.Objects.TryGetValue value with
            | true, functionId ->
                declared[value] <- functionId
                Some value
            | _ -> None

        readOnlyDict [ typeof<FunctionHeader>, keep; typeof<FunctionSyntax>, keep ]

    // Replaying resolves a recorded object to this binding's header (or its syntax).
    let private replayingReferences (layer: DeclaredLayer) (declared: Dictionary<obj, FunctionId>) =
        let resolve (value: obj) =
            match declared.TryGetValue value with
            | true, functionId ->
                match layer.Headers.TryGetValue functionId with
                | true, header -> Some header
                | _ -> invalidOp $"BND006 a replayed value names declaration function {functionId} this binding lacks"
            | _ -> None

        readOnlyDict
            [ typeof<FunctionHeader>, (fun value -> resolve value |> Option.map box)
              typeof<FunctionSyntax>, (fun value -> resolve value |> Option.map (fun header -> box header.Syntax)) ]

    /// Keeps a freshly bound product: positions encoded against this binding's spans, created
    /// entries copied with encoded writes, shared entries spelled.
    let keep
        (state: DeclarationCompletion.State)
        (layer: DeclaredLayer)
        (spans: BodyReuse.Spans)
        (own: (int * int) option)
        (product: BodyProduct)
        (constantWork: ConstantWorkReceipt)
        =
        let frontier = state.Layers.Frontier.Value
        let mutable refused = state.Layers.Unreplayable

        let range (value: TextRange) =
            let encoded position =
                match BodyReuse.encode spans own position with
                | Some encoded -> encoded
                | None ->
                    if refused.IsNone then
                        refused <- Some "a position inside another body"

                    position

            { Start = encoded value.Start
              Length = encoded (value.Start + value.Length) }

        let mapping =
            { BoundRewrite.identity with
                Range = range }

        let declared = Dictionary<obj, FunctionId>(HashIdentity.Reference)

        let translation =
            ValueTranslation.create mapping state.Layers (keepingReferences layer declared)

        let value = ValueRewrite.value translation

        state.Layers.Detached(fun () ->
            let touches, copies =
                copyCreated id (translateWrite value) id (fun _ -> false) product.Touches

            let fn = BoundRewrite.function' mapping product.Function

            let encoded =
                { product with
                    Function = fn
                    Thunks = product.Thunks |> List.map (fun thunk -> unbox (value (box thunk)))
                    Touches = touches }

            let spelled = Dictionary<OverlayEntry, string>(HashIdentity.Reference)

            // Spelling memoizes stable type keys in the catalog; that cache is published with the
            // module, so keeping a product must not fill it: the spelling runs in a discarded frame.
            state.Layers.Speculate(fun () ->
                let spell = spellEntries state.TypeCatalog frontier encoded
                let visited = HashSet<OverlayEntry>(HashIdentity.Reference)

                let rec walk (entry: OverlayEntry) =
                    if visited.Add entry then
                        spell entry |> Option.iter (fun key -> spelled[entry] <- key)

                        for event in entry.Events do
                            match event with
                            | Created child
                            | Referenced child -> walk child
                            | Claimed _
                            | Wrote _ -> ()

                for event in touches do
                    match event with
                    | Created entry
                    | Referenced entry -> walk entry
                    | Claimed _
                    | Wrote _ -> ())

            { Product = encoded
              Spelled = spelled
              Created = HashSet(copies.Values, HashIdentity.Reference)
              Declared = declared
              ConstantWork = constantWork
              Refused = refused })

    /// Registers the shared entries a freshly bound product created in the commit target, so a
    /// later replayed product maps onto them (their identities are this binding's own).
    let registerCreated (target: CommitTarget) (kept: KeptBody) =
        for KeyValue(entry, key) in kept.Spelled do
            if kept.Created.Contains entry then
                target.Assigned[key] <- ownClaims entry

    /// Spells a product's shared entries and collects the entries it created, in its own
    /// snapshot. Spelling memoizes stable keys in the catalog, so it runs in a discarded
    /// frame (as in `keep`); the created set follows only creation edges of the touch
    /// sequence, exactly the entries a replay would copy.
    let private spellProduct (state: DeclarationCompletion.State) (product: BodyProduct) =
        let frontier = state.Layers.Frontier.Value
        let spelled = Dictionary<OverlayEntry, string>(HashIdentity.Reference)
        let created = HashSet<OverlayEntry>(HashIdentity.Reference)

        state.Layers.Speculate(fun () ->
            let spell = spellEntries state.TypeCatalog frontier product
            let visited = HashSet<OverlayEntry>(HashIdentity.Reference)

            let rec walk (entry: OverlayEntry) =
                if visited.Add entry then
                    spell entry |> Option.iter (fun key -> spelled[entry] <- key)

                    for event in entry.Events do
                        match event with
                        | Created child
                        | Referenced child -> walk child
                        | Claimed _
                        | Wrote _ -> ()

            let rec createdWalk (entry: OverlayEntry) =
                if created.Add entry then
                    for event in entry.Events do
                        match event with
                        | Created child -> createdWalk child
                        | Referenced _
                        | Claimed _
                        | Wrote _ -> ()

            for event in product.Touches do
                match event with
                | Created entry ->
                    createdWalk entry
                    walk entry
                | Referenced entry -> walk entry
                | Claimed _
                | Wrote _ -> ())

        spelled, created

    /// `registerCreated` for a product spelled in place (a fresh canonical bind beside
    /// merged worker products): its created shared entries become the merge targets of
    /// later products, at this binding's own identities.
    let private registerFresh
        (target: CommitTarget)
        (spelled: Dictionary<OverlayEntry, string>, created: HashSet<OverlayEntry>)
        =
        for KeyValue(entry, key) in spelled do
            if created.Contains entry then
                target.Assigned[key] <- ownClaims entry

    /// Whether a kept product's sharing matches the target: every shared entry it created is new
    /// to the target and every one it read is held there. An owned entry it read (another body's)
    /// cannot be mapped, so it refuses.
    let sharingHolds (target: CommitTarget) (kept: KeptBody) =
        let visited = HashSet<OverlayEntry>(HashIdentity.Reference)

        let rec holds (entry: OverlayEntry) =
            if not (visited.Add entry) then
                true
            else
                let created = kept.Created.Contains entry

                let matches =
                    match kept.Spelled.TryGetValue entry with
                    | true, key -> target.Assigned.ContainsKey key <> created
                    | _ -> created

                matches
                && entry.Events
                   |> Seq.forall (function
                       | Created child
                       | Referenced child -> holds child
                       | Claimed _
                       | Wrote _ -> true)

        kept.Product.Touches
        |> Array.forall (function
            | Created entry
            | Referenced entry -> holds entry
            | Claimed _
            | Wrote _ -> true)

    /// Commits one captured product into this binding through the one replay core:
    /// `replayCommit` maps its overlay identities onto the target (declaration-layer
    /// identities are the binding's own), its logged writes are applied in their original
    /// order, its created entries are registered for later bodies, and its values are
    /// rewritten through the identity map and `range`. `skipWrites` names the created
    /// entries the target already holds: a fresh bind at this position would only have
    /// read them, so their creation writes are not applied and the returned product
    /// references them instead of creating them. Returns the product in this binding's
    /// identities, as a fresh bind would have produced it, its touch writes included, so
    /// the product kept from a merge replays in a later request exactly as the serial
    /// bind's would (INT-3).
    let private replayCore
        (range: TextRange -> TextRange)
        (skipWrites: OverlayEntry -> bool)
        (references: System.Collections.Generic.IReadOnlyDictionary<System.Type, obj -> obj option>)
        (state: DeclarationCompletion.State)
        (target: CommitTarget)
        (header: FunctionHeader)
        (product: BodyProduct)
        (spelled: Dictionary<OverlayEntry, string>)
        =
        let frontier = state.Layers.Frontier.Value
        let before = state.Context
        target.Cursor <- before

        let spell (entry: OverlayEntry) =
            match spelled.TryGetValue entry with
            | true, key -> Some key
            | _ -> None

        let map = replayCommit target spell product
        state.Context <- SemanticContext.merge state.Context target.Cursor

        let claim (value: IdentityClaim) =
            if value.Value < SemanticContext.next value.Domain frontier then
                value
            else
                match map.TryGetValue value with
                | true, mapped -> mapped
                | _ ->
                    invalidOp
                        $"BND003 replayed body '{header.Name}' names {IdentityClaim.domainName value.Domain} {value.Value} its commit does not map"

        let through read create value = value |> read |> claim |> create

        let mapping: IdentityMapping =
            { Type = through IdentityClaim.ofType IdentityClaim.typeId
              Field = through IdentityClaim.ofField IdentityClaim.fieldId
              Case = through IdentityClaim.ofCase IdentityClaim.caseId
              Function = through IdentityClaim.ofFunction IdentityClaim.functionId
              Body = through IdentityClaim.ofBody IdentityClaim.bodyId
              Local = through IdentityClaim.ofLocal IdentityClaim.localId
              Cleanup = through IdentityClaim.ofCleanup IdentityClaim.cleanupId
              Interface = through IdentityClaim.ofInterface IdentityClaim.interfaceId
              Conformance = through IdentityClaim.ofConformance IdentityClaim.conformanceId
              Range = range }

        let translation = ValueTranslation.create mapping state.Layers references

        let value = ValueRewrite.value translation

        state.Layers.Detached(fun () ->
            // A held entry (and everything its creation created) is the target's own: the
            // product only reads it, so none of its creation writes replay.
            let rec applyEntry (entry: OverlayEntry) =
                if not (skipWrites entry) then
                    for event in entry.Events do
                        match event with
                        | Wrote write -> state.Layers.Resolve(writeStore write, value).Replay(write, value)
                        | Created child -> applyEntry child
                        | Referenced _
                        | Claimed _ -> ()

            for event in product.Touches do
                match event with
                | Wrote write -> state.Layers.Resolve(writeStore write, value).Replay(write, value)
                | Created entry -> applyEntry entry
                | Referenced _
                | Claimed _ -> ()

            let existing (entry: OverlayEntry) =
                let found =
                    match entry.PrimaryClaim, entry.Key with
                    | Some primary, _ -> state.Layers.TryEntry(claim primary)
                    | _, DerivedKey(role, subjects) -> state.Layers.TryDerived(role, List.map claim subjects)
                    | _ -> None

                match found with
                | Some counterpart -> counterpart
                | None ->
                    invalidOp
                        $"BND003 replayed body '{header.Name}' reads an overlay entry ({entry.Key}) this binding does not hold"

            let touches, copies =
                copyCreated claim (translateWrite value) existing skipWrites product.Touches

            for copy in copies.Values do
                state.Layers.Adopt copy

            let thunks =
                product.Thunks
                |> List.map (fun thunk ->
                    unbox<BoundFunction * SemanticGenericParameter list * FunctionHeader> (value (box thunk)))

            { Header = header
              Function = BoundRewrite.function' mapping product.Function
              Thunks = thunks
              Context = target.Cursor
              Touches = touches
              Before = before
              After = state.Context })

    /// Replays a kept product into this binding (T4.7 d): the replay core with its
    /// positions decoded against this binding's spans and its recorded declaration-layer
    /// objects resolved to this binding's headers. Sharing was checked current, so no
    /// creation write is skipped.
    let replay
        (state: DeclarationCompletion.State)
        (layer: DeclaredLayer)
        (target: CommitTarget)
        (spans: BodyReuse.Spans)
        (own: (int * int) option)
        (header: FunctionHeader)
        (kept: KeptBody)
        =
        let range (value: TextRange) =
            let start = BodyReuse.decode spans own value.Start
            let finish = BodyReuse.decode spans own value.Length

            { Start = start
              Length = finish - start }

        replayCore
            range
            (fun _ -> false)
            (replayingReferences layer kept.Declared)
            state
            target
            header
            kept.Product
            kept.Spelled

    /// One worker's private attempt at one ordinary body (T5.2): the outcome it bound
    /// against its forked declaration snapshot (absent when the attempt was incomplete or
    /// failed), its shared entries spelled in that snapshot, the constant work it
    /// captured on its private budget, the inference work it recorded, the diagnostics
    /// it appended to its private error list, and why the canonical merge must refuse it,
    /// if it must. The fork itself is discarded once the merge has decided.
    type private BodyTask =
        { Outcome: Result<BodyProduct, Diagnostic list> option
          Spelled: Dictionary<OverlayEntry, string>
          ConstantWork: ConstantWorkReceipt option
          Charges: WorkCharge list
          Errors: Diagnostic list
          Refused: string option }

    /// Binds one ordinary body on a worker-private fork of the frozen declaration layer,
    /// under a private work capture. An incomplete or failed attempt is a task the merge
    /// refuses, never a partial result; cancellation propagates as in a serial bind.
    let private bodyTask
        (execution: BodyExecutionInputs)
        (moduleState: BodyBinding.ModuleState)
        (header: FunctionHeader)
        : BodyTask =
        let capture = execution.WorkerWork()

        let attempt () =
            let forked, bindInitializer = forkModule capture.Check moduleState
            let privateState = forked.Declaration
            privateState.Layers.LogWrites <- true
            let headers = privateState.Headers.Count
            let budget = ConstantBinding.budget privateState.ConstantState

            let result, constantWork =
                Meta.captureConstantWork budget (fun () -> body true forked bindInitializer header)

            // A synthesized header lives only in the fork's copied header list, which no
            // touch sequence captures: its body binds fresh through the canonical owner.
            let refused =
                if privateState.Headers.Count <> headers then
                    Some "synthesized headers"
                else
                    privateState.Layers.Unreplayable

            let spelled =
                match result with
                | Ok product when refused.IsNone -> fst (spellProduct privateState product)
                | _ -> Dictionary<OverlayEntry, string>(HashIdentity.Reference)

            { Outcome = Some result
              Spelled = spelled
              ConstantWork = Some constantWork
              Charges = capture.Charges()
              Errors = List.ofSeq privateState.Errors
              Refused = refused }

        let refused reason =
            { Outcome = None
              Spelled = Dictionary<OverlayEntry, string>(HashIdentity.Reference)
              ConstantWork = None
              Charges = capture.Charges()
              Errors = []
              Refused = Some reason }

        try
            attempt ()
        with
        | :? System.OperationCanceledException -> reraise ()
        | BodyWorkIncomplete -> refused "worker work incomplete"
        | error -> refused $"worker failure: {error.Message}"

    /// Merges one worker task into the canonical binding, on the canonical caller, in
    /// header order. A refused, incomplete, failed or no-longer-current task merges
    /// nothing: its body binds fresh through the same serial owner. An accepted task
    /// replays its recorded work first (a capacity crossing raises exactly as the serial
    /// bind's work check would, before any of its writes are applied), then its constant
    /// work against the canonical budget, then its writes through the replay core,
    /// skipping the creation writes of entries the target already holds. Returns the
    /// merged product in canonical identities and its canonical constant-work receipt.
    let private mergeTask
        (execution: BodyExecutionInputs)
        (state: DeclarationCompletion.State)
        (layer: DeclaredLayer)
        (target: CommitTarget)
        (task: BodyTask)
        : (BodyProduct * ConstantWorkReceipt) option =
        match task.Outcome, task.ConstantWork with
        | Some(Ok product), Some receipt when task.Refused.IsNone ->
            let budget = ConstantBinding.budget state.ConstantState

            if not (Meta.constantWorkCurrent budget receipt) then
                None
            else
                execution.ReplayWork task.Charges

                let merged, constantWork =
                    Meta.captureConstantWork budget (fun () ->
                        if not (Meta.tryReplayConstantWork budget receipt) then
                            invalidOp "BND007 a merged body's constant budget was checked current"

                        let assignedBefore = HashSet<string>(target.Assigned.Keys)

                        let skipWrites (entry: OverlayEntry) =
                            match task.Spelled.TryGetValue entry with
                            | true, key -> assignedBefore.Contains key
                            | _ -> false

                        replayCore
                            id
                            skipWrites
                            (keepingReferences layer (Dictionary<obj, FunctionId>(HashIdentity.Reference)))
                            state
                            target
                            product.Header
                            product
                            task.Spelled)

                state.Errors.AddRange task.Errors
                Some(merged, constantWork)
        | _ -> None

    /// The inputs of the `Body` family in one binding (stage 1 of the dependency rule, R93).
    type private ReuseFrame =
        { Inputs: BodyReuseInputs
          Execution: BodyExecutionInputs
          Tasks: Map<FunctionId, BodyTask>
          Spans: BodyReuse.Spans
          Lexemes: Lexeme array
          Layer: string
          Target: CommitTarget
          Declared: DeclaredLayer }

    // Header completion has registered the canonical type/interface keys and conformance
    // heads. Supply those facts to FunctionKeys, the same declaration rule HIR/projection use.
    let private stableKeys package (state: DeclarationCompletion.State) (headers: FunctionHeader list) =
        let byId =
            headers |> List.map (fun header -> header.FunctionId, header) |> Map.ofList

        let conformances =
            ConformanceDeclarations.drafts state.ConformanceDeclarations
            |> Seq.map (fun draft -> draft.ConformanceId, draft)
            |> Map.ofSeq

        let resolvers: FunctionKeyResolvers<string> =
            { ModulePrefix = fun identity -> package + "/" + state.ModuleAt byId[identity].Syntax.Range
              TypeKey = fun identity -> Ok(SemanticTypeCatalog.stableTypeKey state.TypeCatalog identity)
              ConformanceKey =
                fun identity ->
                    Map.tryFind identity conformances
                    |> Option.map (fun draft ->
                        Ok(
                            SemanticTypeCatalog.conformanceKey
                                state.TypeCatalog
                                (package + "/" + state.ModuleAt draft.Syntax.Range)
                                draft.Interface.InterfaceId
                                draft.TargetTypeId
                                draft.InterfaceArguments
                                draft.Parameters
                        ))
              InterfaceKey = fun identity -> Some(SemanticTypeCatalog.stableInterfaceKey state.TypeCatalog identity)
              Invariant = id }

        let interfaces = InterfaceBinding.drafts state.InterfaceCompletions |> Seq.toList

        // Type-key reads may offer derived structural keys to the catalog. Header identity
        // is observational: discard those memo offers before any body captures/replays writes.
        state.Layers.Speculate(fun () ->
            headers
            |> List.map (fun header ->
                let key =
                    FunctionKeys.headerPath resolvers interfaces header
                    |> Result.defaultWith invalidOp

                header, key))

    // One body through the `Body` family: replayed when its kept product is current, otherwise
    // bound (and kept). Returns the product or the body's diagnostics.
    let private demandBody
        (moduleState: BodyBinding.ModuleState)
        bindInitializer
        (frame: ReuseFrame)
        (replayable: bool)
        (header: FunctionHeader, stableKey: string)
        =
        let state = moduleState.Declaration

        let own =
            BodyReuse.span frame.Lexemes header.Syntax
            |> Option.filter (BodyReuse.holds frame.Spans)

        let text =
            match own with
            | Some span -> BodyReuse.bodyHash frame.Lexemes span
            | None -> "generated"

        let key = QueryKey.create<BodyOutcome> (BodyReuse.key stableKey text frame.Layer)

        let current =
            function
            | KeptBody kept ->
                let reason =
                    if not replayable then
                        Some "after-failure"
                    elif kept.Refused.IsSome then
                        kept.Refused
                    elif
                        not (Meta.constantWorkCurrent (ConstantBinding.budget state.ConstantState) kept.ConstantWork)
                    then
                        Some "constant budget"
                    elif not (sharingHolds frame.Target kept) then
                        Some "sharing"
                    else
                        None

                reason.IsNone
            | RejectedBody _ -> false

        let mutable bound = false

        let compute () : Result<BodyOutcome, unit> * BodyProduct option =
            bound <- true
            frame.Inputs.Queries.Count "bodies-bound"
            frame.Target.Cursor <- state.Context

            let budget = ConstantBinding.budget state.ConstantState

            // A worker's private precompute of this body feeds the compute (T5.2): the
            // merge decides on this canonical caller, inside the same query evaluation,
            // so its replayed work charges this query's trace exactly as a fresh bind's
            // checks would. A refused task falls back to the same fresh owner below.
            // After an earlier body failed, its partial writes are unregistered and a
            // merge could replay into them, so the merge refuses with replay itself.
            let merged =
                if replayable then
                    frame.Tasks
                    |> Map.tryFind header.FunctionId
                    |> Option.bind (mergeTask frame.Execution state frame.Declared frame.Target)
                else
                    None

            let result, constantWork =
                match merged with
                | Some(product, constantWork) -> Ok product, constantWork
                | None ->
                    let result, constantWork =
                        Meta.captureConstantWork budget (fun () -> body true moduleState bindInitializer header)

                    result, constantWork

            match result with
            | Ok product ->
                let kept = keep state frame.Declared frame.Spans own product constantWork

                registerCreated frame.Target kept
                frame.Target.Cursor <- state.Context
                Ok(KeptBody kept), Some product
            | Error problems -> Ok(RejectedBody problems), None

        let mutable fresh = None
        frame.Inputs.Queries.Count "bodies-demanded"

        let outcome =
            frame.Inputs.Queries.Evaluate(
                key,
                frame.Inputs.Cancellation,
                (fun () ->
                    let result, product = compute ()
                    fresh <- product
                    result),
                (fun _ -> ContentHash.ofString (QueryKey.value key)),
                QueryAccounting.Internal,
                current = current
            )

        match outcome with
        | Ok(KeptBody kept) when not bound ->
            frame.Inputs.Queries.Count "bodies-replayed"

            if not (Meta.tryReplayConstantWork (ConstantBinding.budget state.ConstantState) kept.ConstantWork) then
                invalidOp "BND007 a replayed body's constant budget was checked current"

            Ok(replay state frame.Declared frame.Target frame.Spans own header kept)
        | Ok(KeptBody _) -> Ok fresh.Value
        | Ok(RejectedBody problems) -> Error problems
        | Error QueryError.Cancelled -> raise (System.OperationCanceledException frame.Inputs.Cancellation)
        | Error(QueryError.Capacity capacity) -> QueryWork.raiseCapacity capacity
        | Error(QueryError.Cycle cycle) -> invalidOp $"""BND007 body query cycle: {String.concat " -> " cycle}"""
        | Error(QueryError.Failed _) -> invalidOp "BND007 a body query failed outside its product"

    /// Demands `Body` for every ordinary source header in header order and commits each product
    /// in that order. Finite-scalar members synthesized before header inference and externs
    /// have no source body. With `reuse`, each body is the Internal query `Body` on the driver's
    /// retained executor (R93): its key binds the body text and the declaration-layer fingerprint,
    /// and a kept product is current only while its sharing holds and no earlier body of this
    /// binding failed (a failed body's partial writes are unrecorded). When the execution's
    /// width allows it, every body first binds privately on a worker fork of the frozen
    /// declaration layer (T5.2); the canonical caller merges or refuses each task in header
    /// order, so committed products, diagnostics, work and capacity are the serial bind's.
    let ordinaryBodies
        (moduleState: BodyBinding.ModuleState)
        bindInitializer
        (execution: BodyExecutionInputs)
        (reuse: BodyReuseInputs option)
        (observe: (DeclarationCompletion.State -> BodyProduct -> unit) option)
        (synthesized: Set<FunctionId>)
        (bodies: BoundBodies)
        =
        let state = moduleState.Declaration
        let errors = state.Errors
        let first = errors.Count
        // Node `DeclarationLayer(package)`: headers, conformances, constants and the bare-`fails`
        // rounds are complete; bodies allocate from this frontier.
        state.Layers.Freeze state.Context

        let headers =
            state.Headers
            |> Seq.filter (fun header ->
                not (synthesized.Contains header.FunctionId)
                && (header.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "extern")
                    |> not))
            |> Seq.toList

        // Workers run only at a real width over real fan-out. The re-commit observer's
        // route supplies a serial execution, so its products stay a serial bind's own;
        // an observer at width reads the committed canonical (merged) products.
        let concurrent = execution.Jobs > 1 && headers.Length > 1

        let privateTasks () =
            let inputs = Array.ofList headers

            execution.Workers.Map(
                execution.Jobs,
                execution.Cancellation,
                inputs,
                fun header -> bodyTask execution moduleState header
            )
            |> Array.zip inputs
            |> Array.map (fun (header, task) -> header.FunctionId, task)
            |> Map.ofArray

        match reuse |> Option.filter (fun inputs -> inputs.Queries.Retained) with
        | None ->
            if concurrent then
                let target = commitTarget state.Context
                let layer = declaredLayer state
                let tasks = privateTasks ()

                // A failed body's partial canonical writes are unregistered, so no later
                // worker product may merge (its private copies of those creations would
                // replay into entries the target cannot name): it binds fresh, exactly
                // as retained replay refuses after a failure.
                let mutable failed = false

                for header in headers do
                    let merged =
                        if failed then
                            None
                        else
                            tasks |> Map.find header.FunctionId |> mergeTask execution state layer target

                    match merged with
                    | Some(product, _) ->
                        commit state bodies product
                        observe |> Option.iter (fun observer -> observer state product)
                    | None ->
                        match body true moduleState bindInitializer header with
                        | Ok product ->
                            commit state bodies product
                            observe |> Option.iter (fun observer -> observer state product)
                            registerFresh target (spellProduct state product)
                            target.Cursor <- state.Context
                        | Error problems ->
                            failed <- true
                            errors.AddRange problems
            else
                for header in headers do
                    match body observe.IsSome moduleState bindInitializer header with
                    | Ok product ->
                        commit state bodies product
                        observe |> Option.iter (fun observer -> observer state product)
                    | Error problems -> errors.AddRange problems
        | Some inputs ->
            let lexemes = BodyReuse.lexemes state.Tree

            // A bare-`fails` body is an input of the declaration layer (its inference rounds), so
            // its text stays in the layer fingerprint and it holds no span.
            let spans =
                headers
                |> List.filter (fun header -> header.Syntax.InferredFailure.IsNone)
                |> List.choose (fun header -> BodyReuse.span lexemes header.Syntax)
                |> BodyReuse.spans

            let keyed = stableKeys inputs.Package state headers

            let frame =
                { Inputs = inputs
                  Execution = execution
                  Tasks = if concurrent then privateTasks () else Map.empty
                  Spans = spans
                  Lexemes = lexemes
                  Layer = BodyReuse.layerFingerprint lexemes state.Tree spans inputs.Environment
                  Target = commitTarget state.Context
                  Declared = declaredLayer state }

            let mutable replayable = true
            state.Layers.LogWrites <- true

            try
                for keyed in keyed do
                    match demandBody moduleState bindInitializer frame replayable keyed with
                    | Ok product ->
                        commit state bodies product
                        observe |> Option.iter (fun observer -> observer state product)
                    | Error problems ->
                        replayable <- false
                        errors.AddRange problems
            finally
                state.Layers.LogWrites <- false

        sliceSince errors first

    /// Node `DefaultWitnesses(package)`: the generated default-noop implementations. They are
    /// allocated after every body has committed, so a private witness never collides with a
    /// body identity.
    let defaultWitnesses (state: DeclarationCompletion.State) (bodies: BoundBodies) =
        for KeyValue(conformanceId, (method', payload)) in
            ConformanceDeclarations.defaults state.ConformanceDeclarations do
            let functionId, next = SemanticContext.addFunction state.Context
            state.Context <- next
            let bodyId, next = SemanticContext.addBody state.Context
            state.Context <- next
            let parameterLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next
            let resultLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next

            // A `must_drop` callable payload is a MustDrop parameter: the witness disposes of
            // it through its environment cleanup (CE5).
            let callableDisposal =
                match SemanticTypeCatalog.tryCallable state.TypeCatalog payload with
                | Some contract when contract.MustDrop ->
                    let cleanupId, next = SemanticContext.addCleanup state.Context
                    state.Context <- next
                    let heldLocal, next = SemanticContext.addLocal state.Context
                    state.Context <- next
                    Some(cleanupId, heldLocal)
                | _ -> None

            bodies.Functions.Add(
                ConformanceBinding.defaultNoopImplementation
                    state.Builtins.Unit
                    conformanceId
                    method'
                    payload
                    functionId
                    bodyId
                    parameterLocal
                    resultLocal
                    callableDisposal
            )

            ConformanceDeclarations.registerDefaultBinding
                state.ConformanceDeclarations
                conformanceId
                method'
                functionId

    /// Node `Conformances(package)`: default witnesses now exist; complete the conformances
    /// that waited for them, then check the whole set once.
    let conformances
        (state: DeclarationCompletion.State)
        bindInitializer
        authenticatedProtocols
        canonicalFixCandidates
        resolvedAssociatedTypes
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        =
        DeclarationCompletion.fulfillConformances
            state
            bindInitializer
            authenticatedProtocols
            canonicalFixCandidates
            resolvedAssociatedTypes
            semanticInterfacesById

        DeclarationCompletion.checkConformanceContracts state semanticInterfacesById

    /// Node `ApplicationClosure(package)`: the interface call dependencies of every concrete
    /// body, then the dependencies of every function application in canonical request order
    /// (the drafts list grows while it drains, R34), then fresh local identities for each
    /// application of a source template.
    let applicationClosure
        (state: DeclarationCompletion.State)
        bindInitializer
        (functions: ResizeArray<BoundFunction>)
        (dependencyBodies: Map<FunctionId, ExecutionBodyDependencies>)
        (templatesByFunctionId: Map<FunctionId, BoundFunction>)
        templateHeadersByFunctionId
        semanticInterfacesById
        semanticConformances
        =
        let applications = state.FunctionApplications

        for function' in Seq.toList functions do
            DeclarationCompletion.completeInterfaceCallDependencies
                state
                bindInitializer
                function'.FunctionId
                None
                function'.Origin
                Map.empty
                []
                function'.Body.Statements
                semanticInterfacesById
                semanticConformances

        let mutable index = 0

        while index < FunctionApplications.count applications do
            let caller = FunctionApplications.item applications index

            if caller.Arguments.Length = caller.Template.GenericParameters.Length then
                match Map.tryFind caller.Template.FunctionId dependencyBodies with
                | None -> ()
                | Some dependencies ->
                    DeclarationCompletion.completeFunctionApplicationDependencies
                        state
                        bindInitializer
                        caller
                        dependencies
                        (Map.tryFind caller.Template.FunctionId templatesByFunctionId)
                        templateHeadersByFunctionId
                        semanticInterfacesById
                        semanticConformances

            index <- index + 1

    /// Fresh local identities for each application of a source template, in draft order.
    let applicationLocals (state: DeclarationCompletion.State) (templatesByFunctionId: Map<FunctionId, BoundFunction>) =
        for application in FunctionApplications.drafts state.FunctionApplications do
            match Map.tryFind application.Template.FunctionId templatesByFunctionId with
            | None -> ()
            | Some template ->
                let locals = FunctionApplications.localIds template

                application.LocalIds <-
                    locals
                    |> List.map (fun local ->
                        let replacement, next = SemanticContext.addLocal state.Context
                        state.Context <- next
                        local, replacement)

    let rec private placeRead (expression: BoundExpression) =
        match expression.Kind with
        | BoundLocal _ -> true
        | BoundField(inner, _) -> placeRead inner
        | BoundPass(_, mode, _, _, inner) when mode <> Take -> placeRead inner
        | _ -> false

    /// Node `RecursiveStorage(package)`: RS2 after body binding. One walk over each body finds
    /// the Box constructions and the arguments of each awaited call (amendment K42): the
    /// caller's frame holds them until the callee starts, so a cancellation at that suspension
    /// reclaims them; an `await for` step's call holds the loop's iterator. A place read lends
    /// its binding, whose availability the binder records. An owned operand evaluated before an
    /// await in an enclosing call or construction is already SEM173 or SEM166. The product is
    /// the recursive-storage problems, then the cancellation edges they do not supersede (one
    /// report per suspension point, decision EI-CANCEL-MUSTDROP).
    let recursiveStorage
        (errors: ResizeArray<Diagnostic>)
        (bodies: seq<BoundFunction>)
        (suspensionHolds: seq<TypeId * string * TextRange>)
        (cancellationEdges: seq<Diagnostic>)
        (problemsOf: (TypeId * TextRange) list -> (TypeId * string * TextRange) list -> Diagnostic list)
        =
        let first = errors.Count
        let boxConstructions = ResizeArray<TypeId * TextRange>()
        let argumentHolds = ResizeArray<TypeId * string * TextRange>()

        for function' in bodies do
            let pending =
                Stack<BoundExpression>(function'.Body.Statements |> List.collect BoundFlow.statementExpressions)

            while pending.Count > 0 do
                let expression = pending.Pop()

                match expression.Kind with
                | BoundBoxCreate(payload, _, _) when not (SyntheticOrigin.isSynthetic expression.Origin) ->
                    boxConstructions.Add((payload, expression.Origin))
                | BoundAwait(site, operand) ->
                    for argument in BoundFlow.expressionChildren operand do
                        match site with
                        | AwaitForProtocol _ ->
                            argumentHolds.Add((argument.Type, "the 'await for' iterator", expression.Origin))
                        | ExplicitAwait when not (placeRead argument) ->
                            argumentHolds.Add((argument.Type, "an argument of the awaited call", expression.Origin))
                        | ExplicitAwait -> ()
                | _ -> ()

                for child in BoundFlow.expressionChildren expression do
                    pending.Push child

        let recursiveProblems =
            problemsOf (List.ofSeq boxConstructions) (List.ofSeq suspensionHolds @ List.ofSeq argumentHolds)

        errors.AddRange recursiveProblems

        let recursiveSites = recursiveProblems |> List.choose _.Range |> Set.ofList

        cancellationEdges
        |> Seq.filter (fun problem -> problem.Range |> Option.forall (recursiveSites.Contains >> not))
        |> errors.AddRange

        sliceSince errors first

    /// The inputs of the function-fact nodes: the committed functions and templates, the
    /// function-application drafts and the declaration facts they read.
    type FactInputs =
        { State: DeclarationCompletion.State
          Functions: BoundFunction list
          Templates: SemanticFunctionTemplate list
          Headers: seq<FunctionHeader>
          Interfaces: SemanticInterface list
          InterfacesById: Map<InterfaceId, SemanticInterface>
          Conformances: seq<SemanticConformance>
          Imports: ImportedFunction list
          ImportedTemplates: ImportedGenericFunction list
          ImportedBodies: Map<FunctionId, ExecutionBodyDependencies>
          Definitions: Map<TypeId, SemanticTypeDefinition>
          FixedArrays: seq<SemanticFixedArray>
          GenerativeFacts: TypeDefinitions.GenerativeFacts
          PatternCallChecks: seq<FunctionId * Diagnostic>
          CanonicalFixCandidates: LayerList<CanonicalFixCandidate> }

    /// The function-fact nodes' product: every function and template with its published
    /// facts, and the interfaces with their method contracts.
    type FactProduct =
        { Functions: BoundFunction list
          Templates: SemanticFunctionTemplate list
          Interfaces: SemanticInterface list
          Diagnostics: NodeDiagnostics }

    /// Nodes `Exits`, `Effects`, `Take` and `Execution` over the package's call graph, in that
    /// order: exits (panic, trap, infallible) feed pattern calls and effects; effects feed the
    /// noalloc ceilings; Take feeds publication, generative dispositions and interfaces; the
    /// execution summaries come last over the finalized functions.
    let functionFacts (inputs: FactInputs) =
        let state = inputs.State
        let errors = state.Errors
        let tree = state.Tree
        let first = errors.Count
        let applications = state.FunctionApplications
        let allBoundFunctions = inputs.Functions @ (inputs.Templates |> List.map _.Function)

        let functionsById =
            allBoundFunctions
            |> Seq.map (fun function' -> function'.FunctionId, function')
            |> Map.ofSeq

        let applicationTemplatesById =
            FunctionApplications.drafts applications
            |> Seq.map (fun application -> application.FunctionId, application.Template.FunctionId)
            |> Map.ofSeq

        let summaryFunctionIds, summaryDependents =
            FunctionSummaries.dependencies functionsById applicationTemplatesById

        let cleanupSummary =
            FunctionSummaries.createCleanup
                functionsById
                applicationTemplatesById
                (FunctionApplications.interfaces applications
                 |> Seq.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                 |> Map.ofSeq)
                inputs.Interfaces
                inputs.Imports
                inputs.ImportedTemplates

        // EL1 seal (CALLABLE-IDENTITY-EL1-001, K4a): every callable identity is keyed by its
        // completed reading; a provisional spelling key that survived reconciliation would
        // split one type, so fail closed.
        if not (SemanticTypeCatalog.unsettledCallables state.TypeCatalog state.Builtins).IsEmpty then
            invalidOp "EL1 callable identity seal found a provisional callable identity"

        let effectSummary = FunctionSummaries.createEffects cleanupSummary state.TypeCatalog

        FunctionSummaries.solveExits effectSummary summaryFunctionIds summaryDependents
        FunctionSummaries.validatePatternCalls effectSummary errors inputs.PatternCallChecks
        FunctionSummaries.solveEffects effectSummary summaryFunctionIds summaryDependents

        let exitCeilings =
            FunctionSummaries.validateEffects
                effectSummary
                tree
                errors
                inputs.Headers
                allBoundFunctions
                inputs.Conformances
                inputs.InterfacesById

        FunctionSummaries.validateNoAllocCeilings
            effectSummary
            tree
            errors
            exitCeilings
            allBoundFunctions
            inputs.Conformances
            inputs.InterfacesById

        let summaryCopyBound =
            FunctionSummaries.summaryCopyBounds inputs.Templates inputs.Conformances

        // Take retention summaries first (C6 B2): the disposition walk reads them at each call.
        let retentionCopy =
            FunctionSummaries.dispositionCopyUnder state.Builtins inputs.Definitions inputs.FixedArrays summaryCopyBound

        let retentions =
            TakeRetentions.compute
                { Functions = allBoundFunctions
                  Imported = FunctionSummaries.retentionImports effectSummary
                  Template = FunctionSummaries.applicationTemplate effectSummary
                  Copy = retentionCopy
                  WriteAuthority =
                    OwnershipObligations.carriesWriteAuthority
                        (OwnershipObligations.isCopyScalar state.Builtins)
                        (TypeDefinitions.writeAuthorityShape inputs.Definitions inputs.FixedArrays)
                  FailureHolds = FunctionSummaries.failureHolds effectSummary retentionCopy }

        let analyses, summaries =
            FunctionSummaries.analyzeTake
                effectSummary
                state
                inputs.Definitions
                inputs.FixedArrays
                summaryCopyBound
                allBoundFunctions
                inputs.Conformances
                retentions

        let publication: FunctionSummaries.PublicationInputs =
            { Effects = effectSummary
              Tree = tree
              Errors = errors
              Builtins = state.Builtins
              Definitions = inputs.Definitions
              Arrays = inputs.FixedArrays
              CopyBound = summaryCopyBound
              Ceilings = exitCeilings
              Analyses = analyses
              Summaries = summaries
              Retentions = retentions }

        let finalizeFunction = FunctionSummaries.finalizeFunction publication
        let effectFinalizedFunctions = inputs.Functions |> List.map finalizeFunction

        let effectFinalizedTemplates =
            inputs.Templates
            |> List.map (fun template ->
                { template with
                    Function = finalizeFunction template.Function })

        FunctionSummaries.validateGenerativeDispositions tree errors inputs.GenerativeFacts effectFinalizedTemplates

        let finalizedFunctions, finalizedTemplates =
            ExecutionBinding.finalize
                { Tree = tree
                  Errors = errors
                  Catalog = state.TypeCatalog
                  Headers = inputs.Headers
                  Applications = FunctionApplications.drafts applications
                  SelectedCalls = FunctionApplications.executionCalls applications
                  SubstituteType =
                    fun substitution typeId -> DeclarationCompletion.substituteType state substitution typeId
                  CanonicalFixCandidates = inputs.CanonicalFixCandidates
                  FunctionsById = functionsById
                  Imports = inputs.Imports
                  ImportedTemplates = inputs.ImportedTemplates
                  ImportedBodies = inputs.ImportedBodies
                  Interfaces = inputs.Interfaces
                  InterfacesById = inputs.InterfacesById
                  Conformances = inputs.Conformances }
                effectFinalizedFunctions
                effectFinalizedTemplates

        let finalizedInterfaces =
            FunctionSummaries.finalizeInterfaces publication inputs.Interfaces inputs.Conformances

        { Functions = finalizedFunctions
          Templates = finalizedTemplates
          Interfaces = finalizedInterfaces
          Diagnostics = sliceSince errors first }
