# 13. Test strategy

Filled from W5 (layers, lattice, generator sketch, reference model), W4 (which layer would have caught each
defect) and the C12/C10b designs. Implemented by [GENERATOR](../../slices/BORROW-FOUNDATION-GENERATOR-001.md),
[VERIFIERS](../../slices/BORROW-FOUNDATION-VERIFIERS-001.md) and [GATES](../../slices/BORROW-FOUNDATION-GATES-001.md).

## 1. The claim the strategy must make good

After the sprint, every class in the taxonomy ([diagnosis §3](10-diagnosis.md)) is either impossible by
construction (one owner, catalog exhaustiveness) or detected by a gate that runs before a writer reports FIXED and
again in S3. No class relies on an adversarial reviewer to be found. Today: finder counts for the 22 defects are
writers 11, reviewers 11, every test layer 0 (W4 `defects.md`); the two systematic devices that worked, BP-R233
probe-set reruns and a01/a02 twin asymmetry, are reviewer practice, not harness layers (W5).

## 2. Layers and their roles

| Layer | Role in the target strategy | Gate point | Audit evidence of today's gap |
| --- | --- | --- | --- |
| Catalog exhaustiveness and agreement tests (new) | a new IR form or operation without a catalog row, or a type property two layers answer differently, fails | `check` | 88 enumerating functions, 6 consult the classifier; `writeToken` x5, no agreement test (W7) |
| One-owner gate (new) | a second definition of a catalogued judgment fails | `check` | no gate ever tested two producers for one question (W6 D3) |
| Spec-derived generator (new): `escape`, forwarding-chain, callable-contract families | enumerates backing x producer x multiplicity x holder x route x exit x contract state, both library modes, with verdicts derived from the contract and value twins | member FIXED (the member's lattice slice) and S3 (pairwise + seeded draw) | today's matrix: loan overlap on one frame-local backing; 0 of 22 inside its fragment (W5 C3) |
| `wrong-contract` judge (new) | an accepted program whose published contract understates the construction's origins is a failure, judged by `explain borrow` | wherever the generator runs | a01 exits 42 on main with a contract naming only `z` (W3 run) |
| Corpus pins | regression per fixed defect with its unsafe twin; every audit witness pinned (G-6) | inner loop, S3 | all 22 were on main with the corpus green |
| Borrow-matrix store and S3 sample | hand-written regressions and the stored generator cases | S3 | 3,005 cases per 240 s; the ceiling is a cost bound, not coverage |
| MIR090 (C12, extended) | an origin dataflow independent of inference covering return, fail, retention and token-write sinks (second consumer of the one owner for viewed storage); Shadow with S3 as the gate by default, Production only by a later row | every compile in Shadow; S3 | fired unseeded on #15; token writes into viewed storage unimplemented (W5 §6) |
| Seeded-defect suite (new, `Category=SeededDefect`) | every fixed class has a seed that re-introduces it and a named gate that detects it | S3 | C12's seeds are "TO FILL"; C10b's method is the precedent |
| Shadow-assert and Paranoid; `ModeParity` sampled rotation | mode agreement over the generated families, not only 53 pinned cases | S3 | real disagreements (wc-b5, r22) were found only by reviewers (W5) |
| Heap oracle (poison-quarantine) | runtime witness for heap stale reads | accepted probes and generated cells | 11 of 22 visible; 4 stack-silent; 4 value-only (W4) |
| Stack oracle (C10b `poisonDeadFrames`) | cross-frame stale stack reads | generated cells with a cross-frame variant | makes #16/#17 visible (219), leaves #20/#21 silent (W4 run) |
| Value-discriminating witnesses | the frame-local stale read the oracles cannot see (correct 42, stale 1) | every generated cell | the reviewers' `[1; 4]` device, now a rule |
| BP-R233 probe-set reruns | every earlier reviewer set rerun when a check is replaced or relaxed | member FIXED (E-B) | caught `lend-mutate` and the BP-R256 moves; not harness-run today |
| Census ledger, goldens, work-count pins | truth of rows; drift detection; the goldens re-captured per wave, never deferred | S3 | 466 deferred golden reds made every wave run a bisecting exercise (W6) |

## 3. The axis lattice

Routes: same function, helper Look/Change/Take parameter, helper return, generic template, interface slot,
callable value or closure, library (source-path and published-artifact). Backings: frame-local array or struct,
scratch region List/Box, heap Box in storage, closure capture, Change input, Take input, parameter storage through
a projection. Producers of the viewed value: `AsMutableSpan`, partition half, token, `GetMutChecked` payload,
iterator `Next` token, helper-returned token (single-source, `BackedBy`, two-source), struct-field holder,
Option-payload holder, nested token. Multiplicity: one definition, two-path definition (value `if`, `match`,
reassignment, loop). Exits: return, fail, store into a Change input, read after the region ends, move-out,
capture into a returned callable. Contract state: inferred, stated, stated `.Independent`, undescribed callee,
callable type with facts. Modes: native, oracle (heap, stack), Production, shadow-assert, Paranoid. The expected
verdict derives from the contract's §2 rules; a cell the contract does not settle is `unmodeled` and measured.

W5 maps 15 of the 22 defects to cells of the `escape` family (#1, #3, #4, #8, #9, #10, #11, #14, #16-#22), #13 and
#15 to the forwarding-chain family, #6 and #12 to the callable-contract family; #2 (an `IntoIter` reclaim crash)
is a cleanup cell the generator's exit axis `move-out` covers with a run pin. #5 (a Change callee storing into the
caller's field, WC-15) needs a `Change-callee store` producer value, added to the escape family's producer axis; #7
(a described exit beside a template-application exit) is a forwarding-chain cell with a mixed-exit template; until
those cells exist both are covered by G-6's pins only.

## 4. The executable reference model

The term interpreter that derives each generated cell's verdict is the executable reference for the generated
families: a few dozen rules over the term language (origins of a view = origins of the storage it views; a store
through a token adds the stored value's origins to the viewed storage; a call substitutes the callee's stated or
constructed contract; a sink compares reaching origins with the frame and the contract), decidable, sharing no
compiler code; it lives in `tools/generate-borrow-matrix.ps1` as the family's `Get-Expectation`. A MIR-level
reference for arbitrary programs is MIR090 reading the shared viewed-storage map (FOUNDATION-7); `FuzzReference.decide`
stays the solver's reference inside its fragment. The cost is one generator family and the judge; the value is the
only layer that finds an unknown route without a reviewer.

## 5. Gates at member FIXED and in S3

- **FIXED** (sprint spec §5): E-A and E-B green; the member's lattice slice green in both library modes with the
  `wrong-contract` judge; the seeded proof fires; MIR090 zero untriaged alarms on the member head (after X-2);
  BP-R233 sets rerun when a check is replaced or relaxed.
- **S3** (`stdlib-core` profile, shadow-assert): the corpus; the matrix sample with the three families' pairwise
  sets and seeded draws; `Category=SeededDefect`; `Category=ArchitectureGate` (catalog, one-owner, allowlist floors);
  the `ModeParity` sampled rotation; the parity sample; the ledger. The stack-oracle leg runs for the cross-frame
  cells of the sample. Timing is measured once (G-4) and the shard count raised by a decision row if the sample
  exceeds its budget.
- **Qualification** (QUALIFY Q-1): the full families on demand, the full matrix snapshot against the Stage-0 tree
  with every move attributed, the soak, the full parity run.
