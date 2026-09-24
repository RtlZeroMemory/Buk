# Strategic reconciliation — 2026-09-07

## Inspected checkpoint and conclusion

The checkout and freshly checked `origin/main` are
`bbfa2ad7540dfce9259dfd5e6cbdb01becc75d43`. This review covers the 21-publication
handoff ending there. It is a code review and planning checkpoint, not a compiler
repair or a claim that the full accepted language is implemented.

The direction still makes sense: dependable compiler contracts, then useful
native data processing, distribution, bounded execution and runtime breadth.
The implementation has moved substantially toward ordinary source: contextual
closures, inferred authority, associated errors and shared read algorithms now
have executable evidence. A compiler restart or new language design is not
justified. Two newly reproduced ownership/borrow admission gaps require a repair
slice before extending IO. The previous baseline/resource/explanation acceptance
queue is complete and must not be replayed.

Three independent read-only reviewers inspected compiler/closure semantics,
IO/source ergonomics and runtime/ownership/harness boundaries. Root reproduced
the finite cases below through the repository command entry point. This audit
does not establish the introducing commit of each defect.

## Publication evidence

The local handoff ledger `.buk/program-publication-summary.json` contains all 21
records. Root checked the referenced receipts, review-attestation hashes, all
63 reviewer-report hashes and all 76 TRX hashes, counters and individual outcomes.
Every receipt records success and three distinct reviewer identities; every
recorded test run passed with zero skips. These integrity checks establish what
the retained evidence says, not the independence or completeness of every prior
judgment. The restored inspected baseline, before this documentation checkpoint's
edits, matched the final receipt's tree/content identities.

| Commit | Delivered boundary | Full-suite passes |
| --- | --- | ---: |
| `116b0dbc` | Prior strategic documentation | foundation only |
| `b7a07098` | Three recorded baseline failures repaired | 962 |
| `38fba5ee` | Guarded clean synchronization | foundation only |
| `652be5f9` | Resource initializer authentication and tuple reclaim | 972 |
| `cb523f8d` | Canonical explanation causes and repair accounting | 977 |
| `08b01bc8` | Contextual closure parameters and capture-set pinning | 993 |
| `ea9eb770` | Principal Change captures | 1010 |
| `a88784f5` | Principal Take and borrowed-owner preservation | 1044 |
| `2c79f674` | Explicit Copy capture snapshots | 1059 |
| `1ef4e121` | Source-linked closure authority explanations | 1065 |
| `c5b08419` | Observed binary-closure binder frame failure | 1067 |
| `5507937f` | Generic scoped callable context | 1086 |
| `11744970` | Thread Copy crossing/recovery and parser progress | 1109 |
| `6987426e` | Disjoint scoped inferred Change writes | 1114 |
| `08f03cc4` | Nested Take and parameter explanations | 1118 |
| `80253e4e` | Expected-contract block callbacks and controlled exits | 1164 |
| `796c8924` | Direct Thread block result inference | 1198 |
| `b1991708` | Rift direct fixed Boolean report | 1201 |
| `dd62ff92` | Constrained associated types/errors | 1237 |
| `9c3be17f` | Reader, ReadUpTo, short-read composition, borrow carriers | 1267 |
| `bbfa2ad7` | ReadExact owned errors, Copy tuples, outgoing obligations | 1289 |

Counts are whole-suite passes at successive checkpoints, not tests newly added
by each slice. The final `stdlib-core` receipt additionally records 97 HIR,
136 MIR, 30 LLVM checks and native smoke exit 42. Its full-suite report is
`.buk/test-results/df5867c95903480ea0b4016263322376/k3nig_NULLPTRXDE_2026-09-07_09_44_59_net10.0.trx`
with SHA-256 `24fbc4bdd05547b6e8fb4efc935d4efd6dc25668a460d57fae6203e27cbfc434`.
The root audit summary is `.buk/reviews/strategic-2026-09-07/evidence-audit.json`.
Ignored files are local evidence; the sources/results below make the findings
reproducible without relying on those files being distributed.

The earlier `c16057a` waiver and failing 945-test run remain historical facts.
They do not describe the present baseline, grant future waivers or invalidate
the later successful receipts. Conversely, 1,289 passing tests did not cover
the new interactions below.

## Findings at bbfa2ad7

### REC-0701 — P1: a MustDrop match payload can lose its obligation

This complete source resolves and packages successfully:

```rust
module Main;
@must_drop struct R {
    i32 Value;
    @cleanup func Close(take self) { return; }
}
union Wrap { Have(R), None }
export func Main(): i32 {
    return match Wrap.Have(R { Value: 42 }) {
        .Have(value) => 0,
        .None => 0,
    };
}
```

Expected: reject the unconsumed `value`. The [ownership law](../../language/ownership.md)
requires transfer, explicit consume, an obligation carrier or `use`; merely
binding a payload is not disposition. Binding permits complete payload extraction
at `Binding.fs:1261–1278`, but removes match-arm locals at 8207 without requiring
their disposition. MIR's join at `Mir.fs:15098–15118` checks differing Box/List ownership
then intersects availability; its final MustDrop check at 16383–16403 cannot
recover a branch-local obligation already discarded.

The Thread fixture `Thread inferred block capture cleans once on each controlled
exit` in `RuntimeScopeTests.fs:279` has the same concern: `.NotStarted(failure) => 0`
does not dispose of returned Work. Its successful-start execution does not prove
the rejection path. The plain probe establishes incorrect source admission and
verification, not an observed native leak or a forced Thread-start failure.

### REC-0702 — P1: whole Change receiver replacement bypasses borrow retention checks

Append this source to current `lib/Std.IO/src/io.buk`, replacing its module with
`module Main;`:

```rust
view struct Input {
    Span[u8] Saved;
    usize Count;
    func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {
        self = Input { Saved: buffer.AsSpan(), Count: 1 };
        return 0;
    }
}
conform Input to Reader { type Error = i32; }
export func Main(): i32 {
    var kept: [u8; 1] = [1];
    var target: [u8; 1] = [2];
    let saved = kept.AsSpan();
    var input = Input { Saved: saved, Count: 0 };
    var buffer = target.AsMutableSpan();
    ReadUpTo(change input, change buffer) catch { _ => 99, };
    if input.Saved.Count() == 1 and input.Count == 1 { return 42; }
    return 0;
}
```

This also packages successfully. Adding the same assignment as a single
`receiver-replacement` row to the existing test `Reader destination cannot be
retained in mutable field storage` produces **13 executed, 12 passed, 1 failed,
zero skipped**: the new row reaches `Reader retained its call-only destination`.
The 12 existing field/aggregate/alias/scalar cases still pass. The temporary
test edit was restored byte-for-byte; no compiler or test-source repair is
included in this documentation checkpoint.

`Mir.fs:4200–4222` checks field stores, while whole receiver replacement reaches
the ordinary assignment path (`Binding.fs:9091`). Result relation inference at
`Mir.fs:2199–2213` cannot expose this retention through the scalar `usize` result.
The [Reader contract](../../std/platform-io.md) forbids retaining call-only backing.
This is a compiler boundary gap, not a defect in ReadUpTo's fill loop. The probe
establishes admission; no dangling-memory execution is claimed.

Focused report: `.buk/test-results/1a726089a5404affabed209f9f029d5f/`.
Root command: `pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~Reader destination cannot be retained in mutable field storage'`.

### REC-0703 — P2: retired explicit captures become infrastructure failures

```rust
module Main;
func Drop(take i32 value) { return; }
func Apply(func action(): i32): i32 { return action(); }
export func Main(): i32 {
    let x = 42;
    Drop(take x);
    return Apply([copy x] || x);
}
```

Expected: a source diagnostic at capture construction. Actual: package fails
with compiler exit 2, `ConsumerVerification "HIR027 use of retired local"`.
The verifier limits the impact; this is not successful execution of a retired
value. Explicit capture lookup (`Binding.fs:1585–1618`) skips availability and
constructs an available inner binding at 1663–1670. Repair the shared capture
admission path; retain independent HIR rejection.

### REC-0704 — P2: equivalent closure bodies disagree about failure context

```rust
module Main;
union E { Bad }
func With(func action(): i32 fails E): i32 fails E { return action(); }
export func Main(): i32 {
    return With(|| fail .Bad) catch { .Bad => 42, };
}
```

Actual: SEM055 (missing expected sum type), with derivative SEM030. Both controls
package: `With(|| { fail .Bad; })` and `With(|| fail E.Bad)`. Expression callback
binding changes `ambientFailureType` but inherits outer `captureFailure` at
`Binding.fs:1741`; block binding resets it at 1800. FailExpression at 4773 exposes
the difference. Expected callable context should govern both bodies regardless
of an enclosing catch. This directly increases writing and diagnosis burden.

### REC-0705 — P3: duplicate closure parameters silently overwrite a binding

```rust
module Main;
func Apply(func action(i32, i32): i32): i32 { return action(1, 42); }
export func Main(): i32 { return Apply(|x, x| x); }
```

Actual: packages successfully. `Binding.fs:1713–1727` overwrites `locals[name]`;
the earlier collision check concerns captures versus parameters. Ordinary
parameters already use `addLocal` and reject duplicates with SEM011. This is
inconsistent implementation admission, not a new closure-specific prose rule
or a request for different shadowing semantics. No native result is claimed.

### REC-0706 — static traversal omission; package impact still needs a reproducer

`Hir.bodyTypes`, `bodyClosureFields`, `bodyCallTargets` and `bodyInterfaceCalls`
hand-enumerate expressions around `Hir.fs:12229–12400` and omit `HirCallableCall`.
`bodyCallTargets` also omits `HirUse` initializers. Package preparation consumes
these facts in `Service.fs:4354–4361`. The missing child enumeration is directly
visible; no source-free build failure or miscompile has been reproduced here.
Test a generic call inside a callable argument and a resource initializer before
claiming impact. Reuse `HirExpression.children`, preserving each collector's
node-specific facts; do not create another traversal framework.

For the package probes, use a minimal executable manifest with package name
Main, version 0.1.0, root src and entry src/main.buk, then the existing `resolve`
and `package -Manifest ... -Output ...` routes. Package success establishes
compile/link/archive admission, not program execution.

## Next big lane: CORE-SAFETY-001

**Mission:** preserve resource obligations and borrowed backing across ordinary
control exits and caller-visible Change stores. Fix REC-0701 and REC-0702 before
IO write/copy expansion. Publish branch-local disposition first, then whole
Change-store retention, with independent review and validation at each boundary.
These have distinct root causes; do not batch two unfinished fixes into a single
candidate. The roadmap alone owns priority.

**Owners:** current Binding ownership admission, HIR verification where the
source contract is represented, MIR ownership flow and borrow carriers/escape
checks; existing Semantic/MemoryBorrow/MirVerifier/RuntimeScope/Native tests.
No new package, IR family, lifetime syntax, destructor policy or Reader wrapper.

**Implementation order and binary acceptance:**

1. Reproduce the selected input before edits and inspect sibling producers/consumers.
   Record why source diagnostics and independent verified-IR rejection each
   belong at their actual phase.
2. Check every outgoing owned obligation before branch-local state disappears.
   Do not union availability sets: that would make a local available on paths
   where it never existed. Reject unused owning match payloads and analogous
   reachable branch/loop/catch exits; preserve legal consume/return/use/transfer,
   all-divergent arms and Copy payloads. Mutated MIR must not orphan an owner.
3. In that first publication, repair newly exposed first-party returned-Work handling without blanket
   discard or hidden cleanup. Force Thread start/allocation rejection through
   existing finite native fixtures and assert explicit recovery/disposition and
   exactly-once cleanup. Keep successful-start and pre-entry rejection neighbors.
4. In the second publication, apply the existing borrowed-carrier escape rule
   to whole Change receiver and parameter replacement, including direct/nested/
   aliased carriers and failure exits. Preserve independent receiver replacement,
   scalar updates and local holders whose loans end before parent reuse. Test a
   retained view used after target scope or a conflicting Change; reject before
   native execution.
5. In each publication prove source and published-capsule parity for touched
   generic/borrowed
   contracts, malformed HIR/MIR rejection, and native positive cleanup/value
   traces. Reuse the existing source-free harness; do not call same-process
   coverage fresh-process qualification. No Linux claim without Linux execution.

**Review and validation:** one writer and at least three independent read-only
reports collectively covering semantic consistency/ownership, architecture,
evidence and Buk-source ergonomics. Assign one lens to inspect an equivalent
storage/control spelling not used by the implementation tests. Root runs checks.
Select `semantic-panic-trap` for this ownership/Panic repair, with actual relevant
BorrowCore, projection, Thread/native cases in its tests; inspect conditional
requirements before settlement. One terminal S3 per settled candidate, then
receipt-bound commit/non-force push and remote verification. A failed probe is
never a passing receipt. No broad rewrite, Once implementation, Writer API or
full closure-freeze closure is required for this slice.

## Following slices and strategic limits

- **CORE-CLOSURE-001 repair increment:** fix retired capture admission, callback
  failure-context isolation and duplicate names; reproduce and repair the HIR
  collector omission in the same callable-projection boundary when confirmed.
  Require explicit/inferred and expression/block source/native/projection
  neighbors. Keep the full freeze matrix and pre-entry transport open.
- **Generic conformance normalization:** the documented SEM100 inherent-member
  owner-argument limitation still conflicts with concise generic conformance.
  Use a real generic Reader/Writer adapter as the acceptance workload. Normalize
  exact owner arguments once and preserve distinct instantiations, associated
  slots and contract equality; no forwarding wrapper or name-based fallback.
  Do not repeat the associated-type implementation already published in dd62ff92.
- **CORE-IO-001 write/copy increment:** Writer, WriteAll and caller-buffer Copy
  form the next substantial product behavior. Cover positive short writes, zero
  progress, empty buffers, oversized counts, asymmetric read/write chunks,
  partial output and exact owned error/cleanup behavior. Preserve the original
  reader/writer associated error payload and ownership, distinguish the failing
  side, and do not invent an exact failure byte count. Empty WriteAll input
  succeeds without calling Write; zero progress on nonempty input terminates
  with a typed no-progress failure; an oversized reported count enters invariant
  Panic. Copy with an empty work buffer fails before IO rather than treating it
  as EOF or allocating hidden scratch. These are acceptance choices for the
  pending algorithm, not implemented APIs. Retain
  the accepted explicit finalization and borrowed-buffer contracts. A bounded
  caller buffer suffices; do not add buffering abstractions without a consumer.
- **Path/startup and materialization:** reconcile lossless Path/OsString owner
  AsView and borrowed Args.Current before multiplying OpenOwned-style APIs.
  This may proceed independently of generic IO when its actual prerequisites
  hold. Copy Iterator adapters/Collect follow relevant closure evidence;
  resource/lending materialization follows its complete ownership matrix.

Runtime/Once retry after Panic, Channel's frozen surface, Beacon, fresh-process
artifact/trust/upgrade, broader query bounds, Linux and human qualification all
remain unfinished. The allocator-returning helper suggested during review was
not admitted, so the proposed Thread storage-expression ordering bug is not
confirmed and is not queued as a reproduced fix. ReadUpTo/ReadExact loop and
error-translation logic showed no new confirmed algorithm defect. Qualified
ReadExact constructors are not declared avoidable ceremony without an equivalent
admitted spelling.

The harness does not need another framework. Keep its identity/receipt gates;
improve test selection with an equivalent-spelling check and actual rejected
work/partial-effect cases. The concrete documentation fault was the saved goal
still directing a new executor to repair the already-published baseline. This
checkpoint makes it select from live roadmap/state instead. It saves a revised
goal and does not launch execution.
