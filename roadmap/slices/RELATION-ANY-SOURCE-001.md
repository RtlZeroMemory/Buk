# RELATION-ANY-SOURCE-001: "any of these sources" results and one default reading for bodyless boundaries

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, relation algebra, projection) |
| Depends on | MEMORY-SAFETY-001 (its CALLABLE-BORROW-CONTRACT-001 and IFACE-BORROW-RESULT-001 items own the callable and interface relation contracts this slice extends, and MS-C1's SEM357) |
| Unblocks | callables and interface methods that return a borrow from one of several sources; fewer annotations on interface methods and callable types |
| Decisions | RE1 and EL1 (ratified by the owner, 2026-09-26; EL1 amends OD3), EL1a (orchestrator), MS-C1, OD2b, OD3, OC3, OG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A function, callable type or interface method whose result is backed by one
of several sources can say so, as Rust does with one lifetime shared by
several inputs. Bodies infer it. Bodyless boundaries (interface methods
without a body, and callable types) share one default reading that removes
most annotations. An annotation is required only where no sound reading
exists, or where the only sound reading would imply an exclusive contract
over several sources (a deliberate policy, as in Rust, not an unsoundness).

## Why now

MEMORY-SAFETY-001 made an unannotated callable contract that returns a
writable view from either of two `change` sources a user error (MS-C1,
SEM357). The right fix for such code is an annotation, but today:
- the finite relation presentations can name only one exclusive source, and
  two `.ExclusiveFrom` facts are an exact claim that the result is backed by
  both;
- OD3 requires relation annotations on every bodyless interface method whose
  result can borrow, even when `self` is the only possible source.

The owner ruled on 26 September 2026 that annotations must be minimized.
Under RE1, MS-C1's rationale ("no sound alternative-source expression")
becomes a policy choice (rule 3 below), and the MS-C1 row is updated when
this slice lands.

## Design (ratified)

### RE1: a result backed by any one of several sources

- One presentation lists the possible sources of a result as an upper bound.
- Spelling: settle it against the presentation set in
  [borrowing](../../language/borrowing.md#design-cemented-normal-relation-presentations),
  and record the choice. The recommended spelling is a source list on the
  existing presentations, `.SharedFrom(left, right)` and
  `.ExclusiveFrom(left, right)`, meaning "backed by one of these". It adds no
  new names. The list form applies to all four borrow presentations
  (`.SharedFrom`, `.ExclusiveFrom`, `.SharedUntilChange`,
  `.ExclusiveUntilChange`), each keeping its own invalidation meaning for
  every listed source; `.RetainedBy` stays single-owner.
- Callee side: every return path's actual backing is within the listed set,
  and different paths may use different sources.
- Caller side: every listed source is loaned with the stated authority (for
  exclusive, no other access) until the result's last use.
- It applies to functions, callable types, interface slots, generics and
  `.bki`, with source-free parity.
- Refinement: a contract naming fewer sources, or weaker authority for the
  same result type, refines one naming more or stronger. For example,
  `.SharedFrom(left)` refines `.ExclusiveFrom(left, right)` for a read-only
  result type, because callers of the wider contract lock more than needed.
  The reverse is rejected.
- Bodies infer the form. It is normally written only at bodyless boundaries;
  a deliberate pin on a body-bearing export stays allowed, as borrowing.md's
  "Public contract stability" already provides.
- **Atom level:** `ExclusiveBorrow(place, source)` takes a single source
  today (borrowing.md, the atom algebra), so RE1 needs an exclusive
  upper-bound source set at the atom level, not only a presentation. Check
  whether the existing finite source sets of `SharedBorrow` and `BackedBy`
  already mean "may depend on". If they do, the shared half of RE1 is a new
  presentation only; if not, extend it the same way. State the result.

### EL1: one default reading for bodyless boundaries

This covers interface methods without a body and callable types, and amends
OD3. **Sources** are the parameters that can be borrow sources plus, for a
callable type, its environment by invocation mode:
- a Look invocation gives a shared environment source;
- a Change invocation gives an exclusive environment source;
- a `take` invocation gives none, because the call destroys the environment
  (callables.md).

**Exclusive-capable sources** are:
- `change` parameters;
- directly held write tokens passed by Look (OD2b);
- the environment of a Change invocation.

The rules apply **to each borrowed path of the result separately**: the
result itself, each field, each sum payload and each nested callable result
(borrowing.md's relation algebra ranges over these paths; callables.md keeps
every nested result path as a dependency). A writable path follows rules 1
and 3 over the exclusive-capable sources. A read-only path follows rule 2
over all sources. The result's contract is the union of its paths' readings.
For example, `Pair { w: MutableSpan[u8], r: Span[u8] }` returned from
`(change a: A, b: B)` reads as `w` exclusive from `a` and `r` shared from any
of `a` and `b`, so `b` stays loaned while `r` lives.

1. **One sound source: implied.**
   - `func Tail(self): Span[u8]` borrows from `self`.
   - `func Next(change self): MutView[T]` is exclusive from `self`.
   - A writable path with exactly one exclusive-capable source is exclusive
     from it. Read-only sources don't count for that writable path, but they
     still back the result's read-only paths through rule 2.
2. **A read-only path with several sources: implied "any of them" (RE1)**,
   with shared authority on every source, including a `change` source (EL1a,
   decided by the orchestrator: sound and conservative, and it minimizes
   annotations). Annotate to narrow it.
3. **A writable path with two or more exclusive-capable sources: an
   annotation is required.** The diagnostic is SEM357 at the call or
   coercion, or the OD3 declaration diagnostic for an interface slot. This is
   policy, not unsoundness: "exclusive from any of them" would be sound under
   RE1, but implying it would silently lock several mutable inputs through a
   public contract. Rust's rule that a method's result borrows from `self`
   when other borrowed parameters exist is deliberately not adopted.

**Out of EL1's scope:**
- Associated `relation` descriptors (the Iterator lending contract) keep
  their own rules.
- Foreign/extern bodyless declarations keep their treaty rules.
- A future interior-mutability type (CELL-001) must state how it lends. A
  Look, non-token source never backs a writable path by default.

### Annotation minimization (owner requirement)

- **Callable adoption.** An unannotated callable type initialized from a
  known body adopts that body's inferred contract when the result is
  unambiguous. A known body is a named function or a closure literal (the
  closure-literal case is part of EL1a), for
  example `let pick: func(change A, change B): MutableSpan[u8] = Pick;`.
  SEM357 remains only for values whose origin is unknown, such as callable
  parameters. A mutable callable local is not adopted (decision RE6, amended
  at landing): a call through it needs a reading.
- **Diagnostic hints.** SEM357 and the OD3 declaration diagnostic list the
  concrete fixing annotations (from `left`, from `right`, from either) as
  hints, including the body-inferred candidate. They are never applied
  automatically (OD3), and they are the input for the future LSP (DIAG-003
  item 26).

## Amended canonical text (the implementing slice updates these owners)

- **`language/borrowing.md`:**
  - the "no source algebra" sentence (the design-cemented presentations);
  - the single-source `ExclusiveBorrow` atom;
  - "Bodyless/interface/foreign declarations must provide sufficient facts"
    (the relation rules), which now applies only where EL1 gives no reading.
- **`language/callables.md`:**
  - "There is no unconditional SharedFrom(all Look parameters) default. An
    ambiguous bodyless boundary states its finite contract.";
  - the whole caller-reading paragraph for incomplete contracts ("A caller
    cannot read missing facts as independence either. …" through "…and a
    bodyless declaration still states its contract."), including "a Change
    argument yields an exclusive dependency" and "not a default added to it".
    EL1, EL1a and callable adoption replace it; missing facts are still never
    read as independence.
- **`language/generics-interfaces.md`:** interface slot contracts under EL1.
- **The compiler docs:** `compiler/borrow-solver.md`,
  `compiler/projection-interface.md` and `compiler/diagnostics.md`.
- **The MS-C1 decision row:** its rationale becomes rule 3's policy.

## Scope

- The relation presentation and atom, normalization, the solver's
  upper-bound reading, refinement, HIR and MIR verification, and projection
  (`.bki` encoding, verification and contract identity).
- EL1 as one owner used by interface slots and callable types, replacing the
  separate interface rejection path and the callable reading with one rule
  (greenfield).
- Callable adoption and diagnostic hints (DIAG-003 item 26).
- Migration (SB7): remove the annotations EL1 makes redundant in `lib/`,
  `dogfood/` and `tests/`; keep annotations that deliberately narrow a
  contract.
- Before implementing, compare MS-C1's landed behavior with EL1 case by case.
  Any shape MS-C1 admits that EL1 would reject (for example a Change
  invocation with one `change` argument and a writable result: two
  exclusive-capable sources) goes to the orchestrator for a ruling before it
  changes.

## Acceptance

- **RE1 positive:**
  - A callable type and an interface method stating "either `left` or
    `right`", exclusive and shared. A body returning from either on different
    paths builds.
  - At the call, both sources stay loaned until the result's last use: any
    access to either before then is rejected, and access after it is
    admitted.
  - Native and source-free, including a generic caller through a bound.
- **RE1 negative:** a body returning a source outside the listed set is
  rejected at the return, with a located diagnostic.
- **Refinement:**
  - `from left` coerces to `from left or right`, and the reverse is rejected.
  - A conformance member that always returns from `self` satisfies a slot
    that says `self` or `other`.
  - A legitimately wider pin on a body-bearing export is admitted.
- **Normalization:**
  - A one-element list equals the existing single-source presentation in
    normalized identity.
  - Source order and duplicates normalize to one identity.
  - A list naming a source that can't lend (a `take` parameter, or a Copy
    scalar by value) is rejected.
- **EL1:**
  - `func Tail(self): Span[u8]` without an annotation builds, and callers
    treat the result as borrowing `self`.
  - A composite result `Pair { w: MutableSpan[u8], r: Span[u8] }` from
    `(change a, b)` reads `w` exclusive from `a` and `r` shared from `a` or
    `b`. Changing or consuming `b` while `r` is live is rejected, and doing so
    after `r`'s last use is admitted, from source and source-free.
  - A read-only result with two sources, including a mixed `change` and Look
    pair, is implied "any of them" with shared loans.
  - A writable result with one exclusive-capable source plus Look sources is
    implied exclusive from that source.
  - A writable result with two exclusive-capable sources stays SEM357 or the
    OD3 diagnostic, with hints naming each fix.
  - The same holds for callable types and interface slots.
  - An associated `relation` descriptor (Iterator lending) is unchanged by
    EL1, and an extern bodyless declaration with a borrowing result still
    needs its treaty facts.
- **Presentations:** each of the four borrow presentations accepts a source
  list with its own invalidation meaning. Cross-authority refinement
  (`.SharedFrom(left)` against `.ExclusiveFrom(left, right)` for a read-only
  result type) is admitted, and the reverse is rejected.
- **Callable environment:**
  - A capturing closure coerced to an unannotated callable type, for both a
    Look invocation and a Change invocation, follows EL1 with the environment
    counted as above.
  - A `take` invocation's result can't borrow the environment.
- **Implied equals explicit:** for interface slots and declarations, an
  implied reading and the equivalent explicit annotation produce the same
  `.bki` contract identity. Migrating away redundant slot annotations therefore
  changes no contract identity, and the one-element spelling is unchanged on
  Std. Callable types are read at their use (RE3, amended): an implied callable
  spelling and the explicit one coerce both ways, from source and source-free,
  and through a generic after substitution, but they stay distinct types, and
  they don't match in invariant positions such as `List[...]`, which is pinned by a
  test. [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md) owns
  callable-type identity.
- **Callable adoption:**
  - `let pick: func(change A, change B): MutableSpan[u8] = Pick;` builds when
    `Pick`'s inferred contract is unambiguous.
  - A callable parameter of that type stays SEM357.
  - A mutable callable local is not adopted (RE6):
    `fail/relations/el1-callable-mutable-local-not-adopted`.
- **Hostile `.bki`:**
  - A forged narrowed source set, whose actual backing is outside the
    published set, is refused. A caller trusting it would release a loan too
    early.
  - A widened or narrowed set with an unchanged contract identity is refused.
- **Failure paths (OG1):** a borrowed result reached through a typed-failure
  path and across a Panic edge keeps every listed source loaned or releases
  it exactly as the contract says.

## Flagship use

Remove bsum's redundant relation annotations, if any, once EL1 lands.

## Landing notes

- RE1 spelling and atom: RE2. EL1 readings: RE3 (amended). Interface slots store
  their reading; callable types are read at use by the same owner
  (`BodylessReading` over `BorrowClassifier`), and coercions compare completed
  readings. Callable-type identity is owned by
  [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md).
- MS-C1 compared with EL1: RE4. The one shape MS-C1 admitted that EL1
  rejects was unsound and was corrected in MEMORY-SAFETY-001 first.
- A directly held write token passed by Look backs a writable path as
  `ExclusiveBorrow(path, [t])` (orchestrator ruling; MEMORY-SAFETY-001 owns the
  type-aware validation).
- Callable adoption is sound but conservative: an immutable local initialized
  from a known body calls without SEM357, and the call loans every
  exclusive-capable source of a path without a reading. A mutable callable local
  is not adopted.
- New located diagnostics: SEM358 (a return outside a stated relation) and
  SEM359 (a function coerced to a callable type it does not refine). SEM355 and
  SEM357 carry the fixing annotations as `hint:` notes.
- Rebased onto MEMORY-SAFETY-001 as landed (MS3: item 10 dropped, the
  change-argument access-summary repair moved to MEMORY-SAFETY-002). Two cell
  families were rewritten, with their meaning unchanged:
  - `run/relations/el1-look-token-exclusive` observes the writable result and
    the token through unsafe pointer writes and reads the owner afterwards;
    `fail/relations/el1-look-token-exclusive-conflict` reads the token through
    `AsSpan().Count()` while the result lives. Neither uses span index reads or
    writes (VIEW-WRITE-001).
  - `fail/relations/shared-any-source-method-change-conflict` and
    `fail/relations/el1-composite-method-change-conflict` call a `change self`
    method that assigns the whole field. The element-write variant is the
    access-summary gap that MEMORY-SAFETY-002 owns.
- Review round 1 (tier C) fixes: the binder and slot classifier read a type's
  own fields and sum cases, as HIR and MIR do (a union payload in a slot result
  crashed with HIR022); a callable type that states a shared borrow of a writable result path
  admits no value, closing a refinement hole that predates RE1 (RE5); mutable
  callable locals are not adopted (RE6, owned next by
  [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md)). Deferred, all
  pre-existing or failing closed: [RELATION-ANY-SOURCE-002](RELATION-ANY-SOURCE-002.md).
- Review round 2 was not clear. Under W4 the slice landed without the round-2
  opaque classification (withdrawn; the opaque arm is as reviewed in round 1),
  and the open items moved to [RELATION-ANY-SOURCE-002](RELATION-ANY-SOURCE-002.md):
  the EL1 reading of opaque results, the RE5 closure and generic routes that
  still fail as verifier errors, multi-field union payloads through callable
  types, and the forged-set test's assertions. Adoption docs now state that an
  adopted call loans every exclusive-capable source of a path without a
  reading.
