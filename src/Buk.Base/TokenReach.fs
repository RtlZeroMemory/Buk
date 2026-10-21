// What this file is:
// The one definition of the OD2b shared downgrade: whether a write token (a MutView or
// a MutableSpan) was reached through shared access to a containing value.
// What it does:
// Closes a body's downgraded locals over its stores and answers the reach of any value,
// through a layer's view of its values (a step) and of its locals (a holder): read in
// place with the flow-insensitive facts (reach), or at a use whose reaching definitions
// the layer knows (reachAt, MIR's per-definition reading). It also
// closes the carriers, the locals that hold a write token the caller still owns, and
// answers whether a value that leaves the function (an escape use) reads one, whether a
// failure value is an aggregate around a token read in place, and whether a store into a
// Change parameter's own storage copies one.
// Why and how:
// A directly held token lends exclusive authority; a token read through a Look
// parameter, an immutable local or a View or Span is a shared downgrade that no alias,
// generic, callable or `.bki` can undo (language/borrowing.md, OD2b). MIR
// (BorrowTokenReach) and HIR (HirTokenReach) adapt their values to one step view, so
// both verifiers decide the downgrade by this algorithm (BORROW-OWNERS-003, D-1). Only
// MIR has reaching definitions: HIR leaves each leaf that reads a reassigned local to MIR
// (reachOmitting, decision TOKEN-REACH-DEFER1) and decides the rest of every write with the
// flow-insensitive reach.

namespace Buk.Base

/// The shared access a downgraded token was reached through.
[<RequireQualifiedAccess>]
type SharedTokenSource =
    | LookParameter
    | ImmutableLocal
    | SharedView
    /// A Change parameter's place. The body writes through it, so it is never a
    /// downgrade; it names where a carrier's token came from: a field or element store
    /// copied it without a loan, and the caller's place still holds it.
    | ChangeParameter
    /// A token read in place out of a held field into an aggregate that a failure value
    /// hands on: the holder keeps the token and no loan follows a failure, so the
    /// aggregate holds a second copy (G4B2C). A Take or Change pass of such an aggregate
    /// lends each token to the call's result and retentions instead (G4B2B3).
    | InPlaceAggregate

[<RequireQualifiedAccess>]
type TokenReach =
    | Direct
    | Shared of SharedTokenSource

/// How a local holds what it stores, for reads through it.
[<RequireQualifiedAccess>]
type TokenHolder =
    /// A Look parameter (a closure's Look capture included) whose type is not a write token.
    | LookHolder
    /// An immutable source local (`let`, `use`, a pattern binding) whose type is not a
    /// write token.
    | ImmutableHolder
    /// A Change parameter whose type is not a write token: the caller's storage, which
    /// the body uses in place with exclusive access.
    | LentHolder
    /// A `var`, a write token itself, a Take parameter, or a compiler temporary (which
    /// still carries the reach of what it stores).
    | UniqueHolder

/// One step of a value toward the place it reads.
[<RequireQualifiedAccess>]
type ReachStep<'Local, 'Value> =
    /// The value of a local.
    | Local of 'Local
    /// A value read through (or derived from) another value: a field, a case payload, a
    /// fixed-array element, a MutView referent, a wrapper, or a token made from a token.
    | Through of 'Value
    /// A value explicitly retired from its subject. This preserves per-component move
    /// authority when an aggregate constructor joins values with different provenance.
    | RetiringTransfer of 'Value
    /// One of several values (a match's arms): shared when any of them is.
    | Join of 'Value list
    /// A read through a View or a Span: a field, an element or the referent.
    | SharedViewRead
    /// A value with no source step here, such as a call result or constant. Aggregate
    /// constructors use Join for their non-Copy components.
    | Fresh

/// A use the shared downgrade decides.
[<RequireQualifiedAccess>]
type TokenUse<'Value> =
    /// Needs write authority from the token the value reads.
    | Write of 'Value
    /// Carries the value, with the tokens it holds, out of the function: a Take pass
    /// gives it away, a Change pass lends its write. The loans of an aggregate argument's
    /// in-place token reads follow the call's result and retentions (G4B2B3).
    | Escape of 'Value
    /// Carries the value out as a failure, with no relation back to the caller (handOff).
    | Fail of 'Value

type TokenReachStore<'Local, 'Value> =
    {
        Local: 'Local
        Value: 'Value
        /// A retiring transfer moves the value out of its subject: an owned immutable
        /// holder gives it away with full authority (the other shared sources still
        /// downgrade). Binding a pattern alone is not retirement evidence.
        Moves: bool
        /// The stored value's type is a write token.
        Token: bool
        /// The store writes a field or an element of its local. Such a store takes no
        /// loan on its source, so a token it copies out of lent storage is a second copy.
        Place: bool
    }

type TokenReachBody<'Local, 'Value when 'Local: comparison> =
    {
        Holder: 'Local -> TokenHolder
        Stores: TokenReachStore<'Local, 'Value> list
        Step: 'Value -> ReachStep<'Local, 'Value>
        /// A write token read in place out of a named field or a case payload of a
        /// local, with no retiring transfer: its holder keeps it.
        HeldToken: 'Value -> bool
    }

type TokenReachFacts<'Local when 'Local: comparison> =
    {
        Downgraded: Map<'Local, SharedTokenSource>
        /// The locals that hold a write token the caller still owns, with the access it
        /// was reached through: they stored one, or a value read from another carrier.
        Carriers: Map<'Local, SharedTokenSource>
        /// The locals bound to a value read in place from a Change parameter's storage
        /// (a `let` of a field, a pattern binding, a temporary).
        LentBindings: Set<'Local>
    }

[<RequireQualifiedAccess>]
module TokenReach =
    /// A token read through a Look parameter, a View or a Span, or copied out of a Change
    /// parameter's place, is borrowed from the caller: no holder of it can leave the
    /// function with write authority. An owned immutable local only withholds the write
    /// while it holds the token.
    let callerBorrowed source =
        match source with
        | SharedTokenSource.LookParameter
        | SharedTokenSource.SharedView
        | SharedTokenSource.ChangeParameter
        | SharedTokenSource.InPlaceAggregate -> true
        | SharedTokenSource.ImmutableLocal -> false

    // A caller-borrowed source outranks an owned immutable local; otherwise the first.
    let private strongest reaches =
        let shared =
            reaches
            |> List.choose (function
                | TokenReach.Shared source -> Some source
                | TokenReach.Direct -> None)

        shared
        |> List.tryFind callerBorrowed
        |> Option.orElse (List.tryHead shared)
        |> Option.map TokenReach.Shared
        |> Option.defaultValue TokenReach.Direct

    // The reach of a value's leaves, with the locals `omitted` names left out: an omitted
    // local contributes neither write authority nor a downgrade (another verifier decides
    // it). None when every leaf the value reads is omitted.
    let rec private reachLeaves
        (omitted: 'Local -> bool)
        (body: TokenReachBody<'Local, 'Value>)
        (downgraded: Map<'Local, SharedTokenSource>)
        moves
        (value: 'Value)
        =
        match body.Step value with
        | ReachStep.Local local when omitted local -> None
        | ReachStep.Local local ->
            match Map.tryFind local downgraded with
            | Some source -> Some(TokenReach.Shared source)
            | None ->
                match body.Holder local with
                | TokenHolder.LookHolder -> Some(TokenReach.Shared SharedTokenSource.LookParameter)
                | TokenHolder.ImmutableHolder when not moves -> Some(TokenReach.Shared SharedTokenSource.ImmutableLocal)
                | TokenHolder.ImmutableHolder
                | TokenHolder.LentHolder
                | TokenHolder.UniqueHolder -> Some TokenReach.Direct
        | ReachStep.Through inner -> reachLeaves omitted body downgraded moves inner
        | ReachStep.RetiringTransfer inner -> reachLeaves omitted body downgraded true inner
        // A join of no values reads nothing shared (Direct); a join whose every leaf is
        // omitted contributes nothing.
        | ReachStep.Join [] -> Some TokenReach.Direct
        | ReachStep.Join values ->
            match values |> List.choose (reachLeaves omitted body downgraded moves) with
            | [] -> None
            | reaches -> Some(strongest reaches)
        | ReachStep.SharedViewRead -> Some(TokenReach.Shared SharedTokenSource.SharedView)
        | ReachStep.Fresh -> Some TokenReach.Direct

    let private reachWith (body: TokenReachBody<'Local, 'Value>) downgraded moves (value: 'Value) =
        match reachLeaves (fun _ -> false) body downgraded moves value with
        | Some reach -> reach
        | None -> invalidOp "a reach that omits no local reads at least one leaf"

    // The source of the first carrier a value reads.
    let rec private carried (body: TokenReachBody<'Local, 'Value>) (carriers: Map<'Local, SharedTokenSource>) value =
        match body.Step value with
        | ReachStep.Local local -> Map.tryFind local carriers
        | ReachStep.Through inner
        | ReachStep.RetiringTransfer inner -> carried body carriers inner
        | ReachStep.Join values -> values |> List.tryPick (carried body carriers)
        | ReachStep.SharedViewRead
        | ReachStep.Fresh -> None

    // A value read in place from a Change parameter's storage, directly or through a
    // local bound to such a read (a `let` of a field, a pattern binding, a temporary).
    let rec private lent (body: TokenReachBody<'Local, 'Value>) bindings value =
        match body.Step value with
        | ReachStep.Local local -> body.Holder local = TokenHolder.LentHolder || Set.contains local bindings
        | ReachStep.Through inner -> lent body bindings inner
        | ReachStep.Join values -> values |> List.exists (lent body bindings)
        | ReachStep.RetiringTransfer _
        | ReachStep.SharedViewRead
        | ReachStep.Fresh -> false

    /// The downgraded locals: a local that stores a shared value is shared, any number
    /// of hops, flow-insensitively (a later owned store does not clear it: fail-closed).
    /// A local keeps its strongest source, so an escape sees a caller-borrowed token
    /// whatever else the local stored.
    let solve (body: TokenReachBody<'Local, 'Value>) : TokenReachFacts<'Local> =
        let mutable downgraded = Map.empty
        let mutable changed = true

        while changed do
            changed <- false

            for store in body.Stores do
                let recorded = Map.tryFind store.Local downgraded

                // A caller-borrowed source replaces a recorded immutable-local one.
                if not (recorded |> Option.exists callerBorrowed) then
                    match reachWith body downgraded store.Moves store.Value with
                    | TokenReach.Shared source when recorded.IsNone || callerBorrowed source ->
                        downgraded <- Map.add store.Local source downgraded
                        changed <- true
                    | TokenReach.Shared _
                    | TokenReach.Direct -> ()

        let lent = lent body
        let mutable bindings = Set.empty
        changed <- true

        while changed do
            changed <- false

            for store in body.Stores do
                if
                    not (store.Place || store.Moves || bindings.Contains store.Local)
                    && lent bindings store.Value
                then
                    bindings <- Set.add store.Local bindings
                    changed <- true

        // A token whose owner the caller remains: one read through shared access to the
        // caller's value, or one a place store copied out of lent storage into storage
        // of the body's own (a store into the Change parameter itself stays inside it).
        // A copy out of lent storage needs no token type of its own: every stored value is
        // non-Copy and this one is not moved, so it is a token or an aggregate built
        // around one (`Holder { Span: c.Span }`, a case payload).
        let borrowedToken (store: TokenReachStore<'Local, 'Value>) =
            let shared =
                if store.Token then
                    match reachWith body downgraded store.Moves store.Value with
                    | TokenReach.Shared source when callerBorrowed source -> Some source
                    | TokenReach.Shared _
                    | TokenReach.Direct -> None
                else
                    None

            shared
            |> Option.orElseWith (fun () ->
                if
                    store.Place
                    && not store.Moves
                    && body.Holder store.Local <> TokenHolder.LentHolder
                    && lent bindings store.Value
                then
                    Some SharedTokenSource.ChangeParameter
                else
                    None)

        let mutable carriers = Map.empty
        changed <- true

        while changed do
            changed <- false

            for store in body.Stores do
                if not (Map.containsKey store.Local carriers) then
                    match
                        borrowedToken store
                        |> Option.orElseWith (fun () -> carried body carriers store.Value)
                    with
                    | Some source ->
                        carriers <- Map.add store.Local source carriers
                        changed <- true
                    | None -> ()

        { Downgraded = downgraded
          Carriers = carriers
          LentBindings = bindings }

    /// Whether a value that leaves the function (a result, a failure value, a Take or a
    /// Change pass) holds a write token the caller still owns, and the access that token
    /// was reached through: the value reads a carrier. It cannot leave with write authority.
    let escape (body: TokenReachBody<'Local, 'Value>) (facts: TokenReachFacts<'Local>) (value: 'Value) =
        carried body facts.Carriers value

    // An aggregate (any depth) with a component that reads a held token in place.
    let rec private aggregateReadsHeldToken (body: TokenReachBody<'Local, 'Value>) value =
        match body.Step value with
        | ReachStep.Join components ->
            components
            |> List.exists (fun component' -> body.HeldToken component' || aggregateReadsHeldToken body component')
        | ReachStep.Local _
        | ReachStep.Through _
        | ReachStep.RetiringTransfer _
        | ReachStep.SharedViewRead
        | ReachStep.Fresh -> false

    /// A failure value, the escape that no boundary relation or loan carries back to the
    /// caller: a carrier, or an aggregate built around a token read in place out of a
    /// held field, whose token would be a second live copy: fail closed (G4B2C). A result
    /// and a Take or Change pass are an `escape` only: the projected relation carries a
    /// result's borrow, and the loan issue lends an aggregate argument's in-place tokens
    /// to the call's result and retentions (G4B2B3).
    let handOff (body: TokenReachBody<'Local, 'Value>) (facts: TokenReachFacts<'Local>) (value: 'Value) =
        escape body facts value
        |> Option.orElseWith (fun () ->
            if aggregateReadsHeldToken body value then
                Some SharedTokenSource.InPlaceAggregate
            else
                None)

    /// Whether a place store into a Change parameter's own storage copies a token the
    /// caller still owns into it (F-B): a value read in place from a Change parameter's
    /// storage (not moved) or one that reads a carrier. The caller would hold the token
    /// twice. The adapter excludes a store that overwrites the place the value reads.
    let lentStore (body: TokenReachBody<'Local, 'Value>) (facts: TokenReachFacts<'Local>) target (value: 'Value) =
        if body.Holder target <> TokenHolder.LentHolder then
            None
        elif lent body facts.LentBindings value then
            Some SharedTokenSource.ChangeParameter
        else
            carried body facts.Carriers value

    // The reach of a use whose own locals are read through the definitions that reach the
    // use (BORROW-PRECISION-SURVIVORS-001): `definitions` gives every value stored in a
    // local on the paths into the use, or None when the paths hold an unknown value (a
    // mutation, a field store, an entry value), which keeps the local's flow-insensitive
    // fact, as does a value that is not one of the local's recorded stores. The
    // definitions' own reads use the flow-insensitive facts. A merge of several
    // definitions keeps the strongest shared source, so a path that may hold a downgraded
    // token stays shared.
    let rec private reachAtUse<'Local, 'Value when 'Local: comparison and 'Value: equality>
        (body: TokenReachBody<'Local, 'Value>)
        (downgraded: Map<'Local, SharedTokenSource>)
        (definitions: 'Local -> 'Value list option)
        moves
        (value: 'Value)
        =
        match body.Step value with
        | ReachStep.Local local when body.Holder local = TokenHolder.UniqueHolder ->
            let recorded stored =
                body.Stores
                |> List.filter (fun store -> store.Local = local && store.Value = stored)

            match definitions local with
            // The reading refines the flow-insensitive fact and never coarsens it: every
            // reaching value must be one of the local's recorded stores. A value the body
            // omits (a Copy store, whose destination storage is fresh) keeps the local's
            // own fact.
            // An empty list is no reading: it keeps the local's fact, never a vacuous Direct.
            | Some values when not values.IsEmpty && values |> List.forall (recorded >> List.isEmpty >> not) ->
                // A definition keeps its own store's retirement evidence (TokenReachStore.Moves).
                let moved stored =
                    moves || recorded stored |> List.exists _.Moves

                values
                |> List.map (fun stored -> reachWith body downgraded (moved stored) stored)
                |> strongest
            | Some _
            | None -> reachWith body downgraded moves value
        | ReachStep.Through inner -> reachAtUse body downgraded definitions moves inner
        | ReachStep.RetiringTransfer inner -> reachAtUse body downgraded definitions true inner
        | ReachStep.Join values -> values |> List.map (reachAtUse body downgraded definitions moves) |> strongest
        | ReachStep.Local _
        | ReachStep.SharedViewRead
        | ReachStep.Fresh -> reachWith body downgraded moves value

    /// The reach of a value read in place at a use whose reaching definitions are known
    /// (`definitions`, see reachAtUse): a `var` that held a direct token keeps its write
    /// authority for the uses its direct value reaches, even when a later store downgrades it.
    let reachAt<'Local, 'Value when 'Local: comparison and 'Value: equality>
        (body: TokenReachBody<'Local, 'Value>)
        (facts: TokenReachFacts<'Local>)
        (definitions: 'Local -> 'Value list option)
        (value: 'Value)
        =
        reachAtUse body facts.Downgraded definitions false value

    /// The reach of a value read in place (a pass, a capture, a split or a store through it).
    let reach (body: TokenReachBody<'Local, 'Value>) (facts: TokenReachFacts<'Local>) (value: 'Value) =
        reachWith body facts.Downgraded false value

    /// The reach of a value read in place with the leaves that read a local `omitted` names
    /// left out (decision TOKEN-REACH-DEFER1: HIR defers a reassigned local to MIR): the
    /// other leaves decide it as `reach` does, so a downgraded sibling leaf stays Shared.
    /// None when every leaf is omitted.
    let reachOmitting
        (omitted: 'Local -> bool)
        (body: TokenReachBody<'Local, 'Value>)
        (facts: TokenReachFacts<'Local>)
        (value: 'Value)
        =
        reachLeaves omitted body facts.Downgraded false value
