# IFACE-BORROW-RESULT-001: interface methods whose result borrows

| Field | Value |
| --- | --- |
| Lane | C (inside MEMORY-SAFETY-001) |
| Minimum review tier | C (boundary relation contracts, HIR interface metadata, projection) |
| Depends on | none |
| Unblocks | Std and user interfaces with view-returning methods (`Span[u8]`, `StringView`), across packages and through bounds |
| Decisions | OD3 (owner ruling, 2026-09-25, amendment 3), OG1, DG1 (never an internal error on a user program), P1 (correctness first) |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 8); lands only as part of it.

## Goal

An interface method whose result can carry a borrow either has the relation
facts that the language requires of an interface boundary, and then it builds
and runs through every call route, or it lacks them, and then the declaration
gets one located user diagnostic. It never gives an internal compiler error or
an infrastructure failure, in the declaring package or in any consumer.

## Why now

A CAPSULE-PRIVATE-DISPATCH-001 reviewer found it, and VIEW-SELF-COPY-001 filed
the same symptom as DIAG-003 item 22. It fails on `origin/main` (93049ae) and
earlier, on 742d44c and 14adb14. This is a correctness bug under DG1, not
diagnostic wording. It sits in MEMORY-SAFETY-001's M5 because it has the same
owner as SPLIT-RELATION-001: an exported or interface boundary relation contract
that HIR cannot classify.

## Problem and regressions

[Borrowing](../../language/borrowing.md#boundary-relation-algebra) says:
"Bodyless/interface/foreign declarations must provide sufficient facts." The
normal presentation is `[relation result = .SharedFrom(self)]`
([borrowing](../../language/borrowing.md#design-cemented-normal-relation-presentations)).

Probed on 25 September 2026 with the landed compiler (tree 93049ae):

1. **Missing facts, one package.** This program fails with
   `infrastructure: ConsumerVerification "HIR022 invalid interface or
   conformance identity: unclassified interface metadata"`
   (`src/Buk.Semantics/Hir/HirCallContracts.fs`, the `None, None` fallback near
   line 3724). It must instead report one user diagnostic at `Tail` in the
   interface that names the missing result relation and suggests the relation
   annotations that would be valid (here `[relation result = .SharedFrom(self)]`).
   The suggestion is text for the author: the compiler does not choose a
   borrow source and does not insert one (OD3).

   ```buk
   module Main;

   interface Tailed
   {
       func Tail(self): Span[u8];
   }

   struct Buffer
   {
       Bytes: [u8; 8];
   }

   conform Buffer to Tailed
   {
       func Tail(self): Span[u8] { return self.Bytes.AsSpan(); }
   }

   func Through[T](value: T): usize requires T: Tailed
   {
       return value.Tail().Count();
   }

   export func Main(): i32
   {
       let buffer = Buffer { Bytes: [7; 8] };
       if Through(buffer) != 8 { return 2; }
       return 42;
   }
   ```

2. **Missing facts, library and consumer.** The library declares the same
   `export interface Tailed`, `export struct Buffer`, the conformance and an
   unrelated `export func Measure(value: i32): i32 { return value; }`. A
   consumer that imports only `Lib.{Measure}` fails with
   `infrastructure: HIR022 invalid interface or conformance identity:
   unclassified interface metadata`. The reviewer saw the same result with a
   private interface, and with a `Span` borrowed from another parameter
   (`func Pick(self, pair: Pair): Span[u8]`). It builds when the method returns
   `usize`. The expected result is the user diagnostic of case 1 in the
   library's own build. A consumer must never be the first to find it.

3. **With facts (the valid program).** With
   `func Tail(self): Span[u8] [relation result = .SharedFrom(self)];` in the
   library, a consumer that calls `buffer.Tail()` directly and through a
   bounded generic (`Through[T]` above) builds and exits 42 on the source path.
   This slice pins that result as a regression on both paths and adds the
   routes that were not probed.

## Scope

- Trace why an interface slot whose result type can borrow, declared without
  relation facts, gets past binding and projection and then reaches the HIR
  interface-metadata check unclassified. Repair it at its owner: the binder's
  boundary-fact requirement for interface slots, and the projection of slot
  relation metadata. Do not relax the HIR check. First make its fallback name
  the field that failed to classify.
- Decided by the owner on 25 September 2026 (OD3, option (a) with
  amendment 3):
  - Missing or insufficient facts on a bodyless interface slot whose result can
    carry a borrow are rejected at the declaration, with one located user
    diagnostic in the declaring package. Insufficient means the stated facts do
    not describe where the result's borrow comes from with the authority it
    needs (for example a slot returning `MutableSpan[u8]` that states only a
    shared source, or a relation that names a parameter that cannot be a
    borrow source).
  - The diagnostic suggests relation annotations: it lists the borrow-capable
    sources of the slot (`self` and each Look or Change parameter that can be a
    borrow source) with the normal presentation for each. It carries no
    machine-applicable fix, and no canonical-fix tool inserts a source. The
    compiler never guesses a public borrow source and never adds one
    automatically, in the declaring package or in a consumer.
  - Conformance refinement is checked with the existing refinement owner
    ([borrowing](../../language/borrowing.md#refinement-and-joins)): a member
    whose inferred or stated contract does not refine the slot's (an extra
    backing source, a stronger authority, a missing guarantee) is rejected at
    the member with a user diagnostic.
- Slots with facts work through direct calls, bounded generic calls, `erased`
  interface values and capsules, from source and source-free.

## Out of scope

- Inferring interface-slot relations from conformances. The language requires
  stated facts, and changing that is a language decision.
- Diagnostic wording beyond the new diagnostic itself (DIAG-003).

## Triage note: SEM105 on members of an imported type

The same review reported `SEM105 type has no constrained interface method
'Tail'` for `holder.Tail()` on an imported `struct Holder[T]`. The probe on
93049ae shows that this is not a lookup or borrow defect.
- Members written `export func Count(self): i32` and
  `export func Tail(self): Span[T]` on an exported `Holder[T]` (and on a
  non-generic struct) are callable from a consumer and exit 42.
- Without `export` on the member, both a borrowing and a non-borrowing member
  give SEM105. Members are module-private unless exported, so rejecting the
  call is correct.

The misleading wording (it does not say the member is not exported) is
DIAG-003 item 24. Nothing of it belongs here.

## Acceptance

- Case 1 and case 2 each report exactly one located user diagnostic at the
  interface slot, exit 1, and no `infrastructure:` or `internal compiler error`
  text (corpus `fail` for case 1; a package test for case 2). The diagnostic
  lists the suggested annotations, and `bukc facts` reports no
  machine-applicable fix for it (a test asserts the absence).
- Insufficient facts are rejected at the slot too: a slot returning
  `MutableSpan[u8]` from `change self` that states only
  `.SharedFrom(self)`, and a slot whose relation names a scalar parameter
  (corpus `fail`).
- A private interface and a slot whose result borrows another parameter
  without facts give the same diagnostic (corpus `fail`).
- Case 3 exits 42 on the source and source-free paths (package tests)
  through each of these routes:
  - a direct call;
  - a bounded generic call;
  - an `erased Tailed` value;
  - a call from inside an imported generic's capsule.

  It also exits 42 with the interface, the conformance and the caller in three
  different packages.
- The result is a loan of its source on every route. A write to, `take` of or
  `change` of `buffer` while a `tail` obtained from it is still live is SEM202.
  Test this on the same four routes, from source and source-free (corpus
  `fail` for the direct and bounded routes, and package tests for the rest). A
  fix that projects the facts but loses them at one call site must fail here.
- A slot that borrows from a non-receiver parameter
  (`[relation result = .SharedFrom(pair)]`) behaves the same.
- Conformance refinement (corpus `fail`, and a package test with the
  interface and the conformance in different packages):
  - a member that returns a view of something the slot does not name is
    rejected at the member;
  - a member that returns an exclusive borrow where the slot promises a shared
    one, or adds a backing source the slot does not name, is rejected at the
    member;
  - a member that uses fewer sources than the slot names builds (a member may
    be narrower than its slot).
- A slot returning a non-borrowing type (`usize`) is unchanged.
- DIAG-003 item 22 now points here.

## Tests

Corpus cases under MEMORY-SAFETY-001's shared directory
(`tests/corpus/{run,fail}/memory-safety/`). Package tests for the
cross-package and source-free routes.

## Documents and ledgers to update

`language/borrowing.md` (the interface rule is stated as accepted design by
OWNER-RULINGS-001; confirm it matches what landed),
`compiler/projection-interface.md` (slot relation metadata),
`status/language-capabilities.json` (`lang.borrow-core`,
`lang.generics-static-interfaces` blockers).

## Adoption list

None.

## Flagship use

None directly.
