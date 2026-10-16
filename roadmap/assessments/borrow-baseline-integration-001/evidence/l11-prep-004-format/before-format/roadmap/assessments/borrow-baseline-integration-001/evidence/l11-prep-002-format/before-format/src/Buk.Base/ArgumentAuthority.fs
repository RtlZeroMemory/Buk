// What this file is:
// ArgumentAuthority is the one definition of conflicting call authority (SEM125): the
// rule over the facts one call's arguments contribute.
// What it does:
// Given one call's argument facts in evaluation order and the layer's place overlap, it
// returns the first conflicting pair of facts, or none.
// Why and how:
// The rule lives below HIR and MIR (BORROW-OWNERS-002, compiler/borrow-solver.md
// "Argument authority below HIR and MIR"): MIR's BorrowArguments reports it as SEM125,
// and MIR033 and HIR027 (on imported capsule HIR) check it as invariants. It is generic
// over the layer's place type, like BodylessReading, so each layer supplies only its
// place facts and its overlap predicate.
namespace Buk.Base

/// The authority one argument fact holds over its place for the call.
type ArgumentAuthorityKind =
    /// A Change pass, or a write token lent by Look (OD2b): reserved until call entry.
    | ExclusiveAuthority
    /// A place the callee may borrow: a Look of a non-Copy value, or of a Copy value it
    /// receives by address.
    | SharedAuthority
    /// A Copy value read into a copy before the call: a Look the callee receives by
    /// value, or a non-retiring Take.
    | SharedCopyReadAuthority
    /// A retiring Take.
    | MovedAuthority

/// One fact of one argument. A created fact is a borrow the argument's value creates or
/// already carries (a view, a borrowing call's result, a closure capture under BA2, a
/// loan held in a local) rather than a place the call lends; a carried fact is a created
/// one the value held before the call. A transient fact is a pass nested inside the
/// argument's evaluation, which ends before the call.
type ArgumentAuthorityFact<'place> =
    { Place: 'place
      Authority: ArgumentAuthorityKind
      Created: bool
      Carried: bool
      Transient: bool
      Argument: int }

[<RequireQualifiedAccess>]
module ArgumentAuthority =
    /// Classifies the authority lent by a pass using the phase's type and ABI facts.
    let lent writeToken isCopy byAddress mode retires =
        match mode with
        | Change -> ExclusiveAuthority
        | Look when writeToken -> ExclusiveAuthority
        | Look when byAddress || not isCopy -> SharedAuthority
        | Look -> SharedCopyReadAuthority
        | Take when not retires && isCopy -> SharedCopyReadAuthority
        | Take -> MovedAuthority

    let private writes authority =
        match authority with
        | ExclusiveAuthority
        | MovedAuthority -> true
        | SharedAuthority
        | SharedCopyReadAuthority -> false

    /// Whether an earlier and a later fact over overlapping places conflict.
    /// Rule 1 (reservation): an earlier Exclusive meets any later fact but a Copy read, an
    /// earlier Moved meets everything, and a later Exclusive or Moved meets any earlier
    /// fact but a Copy read. A transient later fact meets an earlier Exclusive only when it
    /// writes itself: a nested shared read during a Change reservation stays legal
    /// (`x.Grow(Len(x))`). Rule 2 (BA2): a created fact meets any overlapping fact when
    /// either writes, except an earlier Copy read, whose copy was taken before the borrow
    /// was created. One argument's own facts are one value's authority: its lent place
    /// never meets the borrows it creates or carries, while two borrows it creates still
    /// meet each other. Two carried loans never meet: they were live together before the
    /// call, which the borrow solver already admitted.
    let conflicts (earlier: ArgumentAuthorityFact<'place>) (later: ArgumentAuthorityFact<'place>) =
        let reservation =
            match earlier.Authority with
            | MovedAuthority -> true
            | ExclusiveAuthority when not later.Transient -> later.Authority <> SharedCopyReadAuthority
            | ExclusiveAuthority
            | SharedAuthority -> writes later.Authority
            | SharedCopyReadAuthority -> false

        let created =
            (earlier.Created || later.Created)
            && (writes earlier.Authority || writes later.Authority)
            && earlier.Authority <> SharedCopyReadAuthority

        if earlier.Carried && later.Carried then
            false
        elif earlier.Argument = later.Argument then
            earlier.Created && later.Created && created
        else
            reservation || created

    /// The first conflicting pair (earlier, later) of one call's facts, in evaluation
    /// order. A transient fact is checked against the earlier non-transient facts only and
    /// is not kept for later ones.
    let firstConflict (overlaps: 'place -> 'place -> bool) (facts: ArgumentAuthorityFact<'place> list) =
        let rec scan (kept: ArgumentAuthorityFact<'place> list) remaining =
            match remaining with
            | [] -> None
            | (later: ArgumentAuthorityFact<'place>) :: rest ->
                match
                    kept
                    |> List.tryFindBack (fun earlier -> overlaps earlier.Place later.Place && conflicts earlier later)
                with
                | Some earlier -> Some(earlier, later)
                | None when later.Transient -> scan kept rest
                | None -> scan (later :: kept) rest

        scan [] facts
