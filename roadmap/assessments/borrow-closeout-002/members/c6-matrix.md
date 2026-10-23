# C6 completion matrix (BORROW-CLOSEOUT-002-C6-001)

Census rows are reported here; CO-INT applies census changes by script (CO-R4..CO-R8). State: A, C, D implemented
(C6-1, heads 1afbfc07e..f7d3f45dd); B open (successor C6-2). Executed results below are focused corpus runs on the
branch build (Production mode); the shadow-assert focused run, BP-R233 reruns and the matrix sample are E1-E3.

| Item | Census row | Disposition | Regression (failed before) | Unsafe twins | Executed result | State |
| --- | --- | --- | --- | --- | --- | --- |
| A | `false-rejection/BB2/partial-move-reclaim` | closed: admitted (CLOSEOUT-C6-SPLIT1) | `run/partial-move/field-take-{both-spellings,nested,exits,failure-edge,panic-edge,sibling-scope-owner,false-edge-whole,tuple,var-owner}`, `run/recursive-storage/is-take-field-storage-sibling` (was the fail pin), `OwnershipPrecisionTests` imported struct source + source-free | `fail/partial-move/*` (14: SEM422 whole take/read/return/change, moved field, second split, join; SEM123+SEM422 loop; SEM155 defer; SEM207 @cleanup, Change, Look; SEM124 use-armed; SEM117 closure capture); `fail/control/fallible-take-discard-field` SEM174 unchanged | run cells 42 native and under `BUK_RUNTIME_ORACLE=poison-quarantine-v1` (panic edge 101); recursive-storage 155/155, control 112/112, memory-safety 2707/2709 (the 2 = moved pins below) | implemented |
| A-moved | (no census row) BA10 pins `fail/memory-safety/g4br-c1-two-owner-fields-is-take`, `fail/memory-safety/g4b-n4-tuple-field-take`; CALLABLE-ENV-DROP-001 pin `fail/callable-env-drop/invoke-field-sibling` | rejected -> accepted (sound: the remaining field gets its own owner) | moved to `run/partial-move/{ba10-two-owner-fields-is-take,ba10-tuple-field-take,callable-field-sibling}` | - | 42 native + oracle | implemented |
| B1 | `false-rejection/BB1/fallible-take-sound-false-rejections` (+ rev-gates-3 `bb1-u4-generic-keep`) | open | - | - | - | open (C6-2) |
| B2 | (same row: ChangeLocalConsume, ThunkIntoResultCallee) | open | - | - | - | open (C6-2) |
| B3 | `false-rejection/keep3-aggregate-token-retention-sem174` + BP-R61 pin (ruling Q1) | open | - | - | - | open (C6-2) |
| C1 | `false-rejection/generic-use-policy-discharged-list-SEM164` | re-verdict: SEM164 gone; now SEM165 exactly as `use` of a bare open T; admission = NEW (instantiation-dependent cleanup registration), carried as `residual/generic-use-open-obligation-cleanup-SEM165` (record below) | `fail/generic-policy-list/use-take-generic-list` (SEM165), twin `use-take-generic-bare-value` (SEM165 + SEM170) | concrete twins unchanged | SEM165 both | implemented (reclassified) |
| C2 | `diagnostic/generic-return-take-list-without-visible-take-SEM120` | closed: SEM120 (+ SEM170) like the concrete twin (CLOSEOUT-C6-LIST1) | `fail/generic-policy-list/return-generic-list-without-take` (accepted before) | `fail/generic-policy-list/return-concrete-list-without-take`; valid twin `run/generic-policy-list/return-take-generic-list`; `unconsumed-generic-take-list` SEM170 | as pinned; Std builds (grants PASS) | implemented |
| C3 | rev-final-s2 r2 N3 (SEM170 advice) | closed: advice offers `use` only for a registrable type | `OwnershipPrecisionTests` advice test | - | 2/2 | implemented |
| D | `false-rejection/free-function-generic-cleanup-lend-SEM095` | closed for the field form; the nested probe is a correct rejection (Cell[Cell[T]] needs Cell[T]: Lend; concrete twin SEM095 too) | `run/generic-cleanup/free-function-cleanup-lend-field` | `fail/generic-cleanup/free-function-cleanup-lend-{field-temp (SEM351), nest (SEM095), nest-temp (SEM095), missing-bound (SEM095)}` | generic-cleanup 6/6, generics 130/130, interfaces 38/38, memory-safety, callable-env-drop 354/355 (the 1 = moved pin), binder-facts, text, derive-container pass | implemented |
| E1 | - | focused selection once under `BUK_VERIFY=shadow-assert` | | | | open |
| E2 | - | BP-R233 rerun: OWNERSHIP, BF-G3, FALLIBLE-TAKE probe sets + axes | | | | open |
| E3 | - | borrow-matrix sample (heavy) once before READY | | | | open |
| E4 | - | `pwsh ./tools/buk.ps1 check` | | | | open |

Docs in branch: `language/ownership.md` (added section; census-pinned, CO-R22: no cited line edited; BorrowBaselineLedger
hash failures on it are expected in-branch, resolved by CO-R10 at merge), decision rows CLOSEOUT-C6-SPLIT1 and
CLOSEOUT-C6-LIST1, `designs/c6-generic-list-visible-transfer.md`, RS A21 text, `lang.recursive-storage` limitation
removed, `PARTIAL-MOVE-RECLAIM-001` status.

Output change to attribute (BP-R263 re-pin rule; NOT re-pinned in this branch, CO-INT re-pins): `ImportFactsTests` T2.1
goldens of `run/borrow-fix-g1c/generic-consume-outcome`, `run/borrow-fix-g1c2/thread-scope-send-failure` and
`run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write` differ only in `Buk.Std.Kernel.bki#payload` (objects identical).
Bisected to item C (`bindOrdinaryTransferInto` reading `transferIsMustDrop`; with that one line reverted the cases pass).
**Kernel function: the default template `Iterator.Collect` (`lib/Std.Kernel/src/kernel.buk:238`), statement
`return try await CollectIntoList[Self, D](change self, discharge: discharge, in: storage);`.** Its result type
`List[Self.Item]` has a MustDrop-scope payload (a default template's associated type, BF-G3). Before C the binder read the
returned call value as policy-discharged (not MustDrop) and bound it as the plain call; after C it reads it as the concrete
MustDrop twin does and wraps it in `BoundTransfer(false, None, call)` (the `else` branch of `bindOrdinaryTransferInto`,
operand neither a name nor a member), so the capsule body of `Collect` in the `.bki` payload changes. Every other List
transfer in Std.Kernel is unchanged (`CollectIntoList`'s `return take items;` takes the explicit-take name path in both
readings; the `List[T]` Eq/Hash/Ord conformances only read). Classification: **intended** (CLOSEOUT-C6-LIST1: a source
transfer reads the value's own MustDrop classification; the concrete twin already binds a returned MustDrop call result
this way). Representation only: no verdict, diagnostic, object or executable changes (objects identical in all three cases).
Re-pin list for CO-INT: `tests/fixtures/perf-parity/t2-1.json` rows of the three cases above (and any other T2.1 row whose
graph includes Std.Kernel's payload hash), attributed to CLOSEOUT-C6-LIST1.

Residual record (carried NEW), key `residual/generic-use-open-obligation-cleanup-SEM165` (successor of census row
`false-rejection/generic-use-policy-discharged-list-SEM164`, member C6):
- Program: `use x = take a;` of a generic Take `List[T]` with `T` in MustDrop scope (and of a bare open `T`) is SEM165,
  while the concrete `List[Resource]` twin runs 42. Fail-closed false rejection; no accepted wrong code.
- Reason: `use` registers the type's exact `@cleanup` at the binding. An open-obligation value has none: the list's
  discharge (`DischargeRemaining`) exists only for a MustDrop payload, and a bare `T`'s cleanup is unknown until
  instantiation. Admitting it needs an instantiation-dependent cleanup registration (a cleanup slot resolved per
  instance, checked by HIR/MIR cleanup verification and projected in capsules), which no producer has today.
- Verdict: **NEW** (not a REPAIR: no existing mechanism computes a per-instance registered cleanup; the binder fix C
  only made the classification one rule). Admitted dispositions meanwhile: the visible transfers (`return take a;`,
  a store, a Take call), pinned by `run/generic-policy-list/return-take-generic-list`.
- Std-rewrite impact: generic Std code (containers, iterator adapters, resource helpers over `T: MustDrop`) cannot
  scope a generic MustDrop-payload container or open value with `use`; it disposes of it by a visible transfer or by
  a concrete instantiation's `use`. STD-REWRITE-OWNERS-001 should design generic resource scoping on transfer, not on
  generic `use`, until this NEW mechanism lands.

Other executed results: oracle `run/partial-move` 12/12, `run/generic-policy-list` 3/3, `run/generic-cleanup` 1/1,
`is-take-field-storage-sibling` 1/1; native generics 130/130, borrow-closeout 206/206, borrow-fix-g5 44/44, control 112/112,
borrow-fix-g1c* 85/88 (the 3 parity goldens above); `OwnershipPrecisionTests` 2/2; grants PASS.
