// What this file is:
// The one definition of the OD2b shared downgrade: whether a write token (a MutView or
// a MutableSpan) was reached through shared access to a containing value.
// What it does:
// Closes a body's downgraded locals over its stores and answers the reach of any value,
// through a layer's view of its values (a step) and of its locals (a holder).
// Why and how:
// A directly held token lends exclusive authority; a token read through a Look
// parameter, an immutable local or a View or Span is a shared downgrade that no alias,
// generic, callable or `.bki` can undo (language/borrowing.md, OD2b). MIR
// (BorrowTokenReach) and HIR (HirTokenReach) adapt their values to one step view, so
// both verifiers decide the downgrade by this algorithm (BORROW-OWNERS-003, D-1).

namespace Buk.Base

/// The shared access a downgraded token was reached through.
[<RequireQualifiedAccess>]
type SharedTokenSource =
    | LookParameter
    | ImmutableLocal
    | SharedView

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
    /// A `var`, a write token itself, a Change or Take parameter, or a compiler temporary
    /// (which still carries the reach of what it stores).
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

type TokenReachStore<'Local, 'Value> =
    {
        Local: 'Local
        Value: 'Value
        /// A retiring transfer moves the value out of its subject: an owned immutable
        /// holder gives it away with full authority (the other shared sources still
        /// downgrade). Binding a pattern alone is not retirement evidence.
        Moves: bool
    }

type TokenReachBody<'Local, 'Value when 'Local: comparison> =
    { Holder: 'Local -> TokenHolder
      Stores: TokenReachStore<'Local, 'Value> list
      Step: 'Value -> ReachStep<'Local, 'Value> }

type TokenReachFacts<'Local when 'Local: comparison> =
    { Downgraded: Map<'Local, SharedTokenSource> }

[<RequireQualifiedAccess>]
module TokenReach =
    let rec private reachWith
        (body: TokenReachBody<'Local, 'Value>)
        (downgraded: Map<'Local, SharedTokenSource>)
        moves
        (value: 'Value)
        =
        match body.Step value with
        | ReachStep.Local local ->
            match Map.tryFind local downgraded with
            | Some source -> TokenReach.Shared source
            | None ->
                match body.Holder local with
                | TokenHolder.LookHolder -> TokenReach.Shared SharedTokenSource.LookParameter
                | TokenHolder.ImmutableHolder when not moves -> TokenReach.Shared SharedTokenSource.ImmutableLocal
                | TokenHolder.ImmutableHolder
                | TokenHolder.UniqueHolder -> TokenReach.Direct
        | ReachStep.Through inner -> reachWith body downgraded moves inner
        | ReachStep.RetiringTransfer inner -> reachWith body downgraded true inner
        | ReachStep.Join values ->
            values
            |> List.map (reachWith body downgraded moves)
            |> List.tryFind (fun reach -> reach <> TokenReach.Direct)
            |> Option.defaultValue TokenReach.Direct
        | ReachStep.SharedViewRead -> TokenReach.Shared SharedTokenSource.SharedView
        | ReachStep.Fresh -> TokenReach.Direct

    /// The downgraded locals: a local that stores a shared value is shared, any number
    /// of hops, flow-insensitively (a later owned store does not clear it: fail-closed).
    let solve (body: TokenReachBody<'Local, 'Value>) : TokenReachFacts<'Local> =
        let mutable downgraded = Map.empty
        let mutable changed = true

        while changed do
            changed <- false

            for store in body.Stores do
                if not (downgraded.ContainsKey store.Local) then
                    match reachWith body downgraded store.Moves store.Value with
                    | TokenReach.Shared source ->
                        downgraded <- Map.add store.Local source downgraded
                        changed <- true
                    | TokenReach.Direct -> ()

        { Downgraded = downgraded }

    /// The reach of a value read in place (a pass, a capture, a split or a store through it).
    let reach (body: TokenReachBody<'Local, 'Value>) (facts: TokenReachFacts<'Local>) (value: 'Value) =
        reachWith body facts.Downgraded false value
