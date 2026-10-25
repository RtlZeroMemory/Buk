# W5: per-defect coverage matrix (the 22 CLOSEOUT-002 soundness defects)

Companion of `w5-testing.md` (C1/C3). Ids follow the sprint's numbering as the journal and the
rulings use them (`F:/Buk/.buk/orchestration/borrow-closeout-002/journal.md`, grepped by id;
`decisions-summary.md`; review reports under `reviews/`). W4's `defects.csv` did not exist when
this was written; #5 and #7 were not located by W5's greps (no journal or ruling line names them
with a construct) and are left to W4. #1 is the unnumbered first find (journal line 71), inferred.

Columns: construct; on main at `3cf422e1c`; who found it and how; the layer that could have
caught it in principle; the layer that did; why the gap. "Cell" means a cell of the spec-derived
escape generator sketched in `w5-testing.md` C3 (axes: backing, producer, multiplicity, holder,
route, exit, library mode). "Gate" is `FactProducerGateTests` with its ratchet allowlist.

| # | Construct (evidence) | Main | Found by | Could catch | Did | Gap |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | OwnedArray in `storage`, initializer allocates elements in `temp`; element Replace-moved into `keep`, read after the region ends; native `0xDDDDDDDD+41` (journal:71, C1 probe `u-oa-storage-init-temp`) | yes | C1 writer, hand probe | cell backing=scratch x producer=initializer x exit=read after region; heap oracle (it diverged) | none | not enumerated: the matrix has one fixed frame-local backing; `scratch` is one creation with `K=direct, W in write/read/other, B=same` only (`tools/generate-borrow-matrix.ps1:300`) |
| 2 | `FirstBox(take l: List[Box[i32]]): Option[Box[i32]] { var it = l.IntoIter(); return it.Next(); }` heap corruption `0xC0000374`, oracle `0xC0000005`; generic twin 42 (journal:84) | yes | C1 writer | cell exit=move-out x producer=IntoIter.Next x element type Box; a corpus run case | none | not enumerated (no exit axis; corpus had no Box-element IntoIter case) |
| 3 | field store into a local `view struct` holder loses its loan when the holder is passed by Look to a call whose result reads the field (helper, self method, identity, rewrap, source-free): accepted, exit 7 (journal:93; since PR85) | yes | rev-gates-1 reviewer r1 | cell holder=struct field x route=helper/source-free | none | partially enumerated: `K=fieldstore` exists but is admissible only with `C in span/mspan, W in write/read/other, B=same` (`generate-borrow-matrix.ps1:301`), so the helper route is skipped by rule |
| 4 | a Change call moves one field's view into another field of the caller's local (`Shift(change h)`: `h.Left = h.Right`), read `h.Left`, write, use: exit 7 (journal:105) | yes | FIX-1 writer | cell holder=struct field x producer=Change callee store | none | not enumerated (same admissibility rule; no callee-store producer) |
| 5 | id not located by W5 (journal/decisions grep); see W4 `defects.csv` | ? | ? | ? | ? | ? |
| 6 | a callable type stating `[backed_by(self, s)]` on `func change(take s)` is accepted, but the caller's retention targets the callable value, never its Change captures; oracle exit 7 (journal:157; CO-R36/R41) | yes | C5 writer | a contract-state axis (stated x callable environment) x retention sink; C12 retention sink in principle | none | no contract-state axis; no callable-environment axis; no retention verifier then |
| 7 | id not located by W5; see W4 | ? | ? | ? | ? | ? |
| 8 | `View2(arr)` returns a view of a Look-passed frame-local `[Span[i32]; 2]` stored into a Change parameter: accepted, crash `0xC0000005` native and oracle (rev-c5-1-r1 F4; CO-R48) | yes | rev-c5-1 reviewer r1 | cell backing=frame local x exit=store into Change input x route=helper; the stack oracle (cross-frame) | none | not enumerated (no "store into Change input" exit) |
| 9 | body-local store through a nested write token `mv.B.Set(take hd)` (MutView over a scratch-local array of `VW{B: w(arr), D: w2(ins)}`, `hd` a Box in temp): native 42, oracle `0xDDDDDDDE` (journal:264-266) | yes | C78 writer (on the integration, then main) | cell backing=scratch x producer=nested token x exit=read after region; heap oracle (it diverged) | none | not enumerated |
| 10 | a view moved out of a local collection's element (`take`, `IntoIter().Next()`, OwnedArray initializer + `GetChecked`, initializer closure) escapes (journal:271; rev-c1-2 F1) | yes | rev-c1-2 reviewer r1 | cell exit=move-out x producer=element | none | not enumerated |
| 11 | a closure body's store through a captured write token of a value borrowing another capture is applied at no invocation; native 3, oracle 3 (journal:274; C4b-1) | yes | C4b writer (confirmed on main) | cell backing=closure capture x producer=captured token | none | not enumerated |
| 12 | a result described through a view path (`BackedBy result.Label <- self.Label`) whose other part comes from an invoked callable `make()` with no stated contract publishes an understated contract (journal:278) | yes | C2 writer (re-verification) | C12 MIR090 (callable without contract = Top at the result sink; design seed `StatedEmptyForUndescribed`) | none then | wrong level: no independent result-contract check existed; the matrix has no callable-contract axis |
| 13 | a Change List parameter receives a value through a mutator (`src.AddReserved(other)`) and its elements are copied into another Change parameter `l`; the contract publishes `l <- src` only (journal:302; C4b) | yes | C4b writer | C12 retention sink (design seed `DropRetention`) | none then | no retention verifier; no "Change-to-Change copy" cell |
| 14 | the RETURN boundary treats a borrow-capable owner as a view: `return arr.AsSpan()` of a frame-local `[Span[i32]; 2]` with no call crashes `0xC0000005` native and oracle (journal:318; rev-c5-1-r2 F2) | yes | rev-c5-1 reviewer r2 | the simplest cell: backing=frame local x exit=return; a corpus fail pin; C12 (FrameLocal origin at the sink) | none | not enumerated: the matrix never returns a view; corpus pins only what someone wrote |
| 15 | exit inference drops a parameter-storage origin reached through a projection when forwarding (`Arr`'s `SharedFrom(param.A)` composed through `Arr2`) (decisions-summary:95; CO-R133) | yes | FIX-1 round (CO-R133, fixed at the producer); MIR090 fired unseeded on its pre-fix witness later (journal:504, 6/6) | C12 MIR090 | C12, after the fact | wrong level at the time: no independent verifier on main; C12 is unmerged |
| 16 | iterator-token element write into a local fixed array unrecorded (`m6-for-mut`: run 1 candidate and base, all modes) (rev-c3-2-r1 F2; CO-R135) | yes (probe `a00-control`: run 1 on main, all four modes) | rev-c3-2 reviewer | cell producer=iterator token x exit=return aggregate x value twin; gate | none | not enumerated; the gate allowlists the scanner's open catch-alls (`FactProducerGateAllowlist.fs:216,223`: `elementRootOf/elementRoots`, 2, `absent` = "an unlisted form answers no fact ... would be missed") |
| 17 | `SplitAtMut` halves not rooted: iterator/checked-token writes through them escape (run 1/47, base too) (rev-c1-4-r1 F1) | yes | rev-c1-4 reviewer | cell producer=SplitAtMut half | none | not enumerated (the matrix's `C=split` exists but only as a loan *creation* for the overlap model) |
| 18 | `GetDisjointMut` tokens not rooted: a temp Box written through one escapes in a returned local array (native 42, oracle `0xDDDDDDDE`) (rev-c1-4-r1 F2) | yes | rev-c1-4 reviewer | cell producer=GetDisjointMut x backing=scratch; heap oracle (it diverged) | none | not enumerated |
| 19 | a call writing through a write-token argument (`SetB(w, take t)`, callee `AccessChange` on param 0) publishes no inference flow, so a returned local never gets `t`'s backing (journal:585-588; probe `b04`: native 42, oracle poison on main) | yes | C1 writer (C1-8 QUESTION) and rev-c1-5 (b04/b13) | cell producer=token argument to a writing callee x backing=scratch; heap oracle (it diverged) | none | not enumerated |
| 20 | a token local with two producers (value `if`/`match`, reassignment, loop) roots at the last store (`Map.ofList`), a write into the other array escapes; twin asymmetry a01 run 1 / a02 SEM351 (rev-c1-5-r1 F1; probe `a01`: run 1 in all four modes on main) | yes | rev-c1-5 reviewer | cell multiplicity=2 x exit=return the other array (the twin pair is the oracle) | none | not enumerated (no multiplicity axis); allowlisted catch-all |
| 21 | tokens held in a constructed struct or Option payload are never rooted (`MirProduct`/`MirSumCase`/`MirFixedArrayValue` fall to `_ -> None`) (rev-c1-5-r1 F2; probe `a07`: run 1 on main) | yes | rev-c1-5 reviewer | cell holder=struct/Option; gate | none | the gate saw this exact catch-all and allowlisted it as `absent` (open) on the ratchet |
| 22 | a helper-returned token roots only through a single-source `ExclusiveBorrow`; `BackedBy` results and two-source results root nowhere, `tokenWriteFlows` drops the write (rev-c1-5-r1 F3; probe `a10`: run 1 on main) | yes | rev-c1-5 reviewer | cell route=helper-returned token x contract form {ExclusiveBorrow, BackedBy, two sources} | none | not enumerated |

## Totals

- Found by reviewers writing adversarial probes: #3, #8, #10, #14, #16, #17, #18, #20, #21, #22
  (10). Found by writers probing their own member: #1, #2, #4, #6, #9, #11, #12, #13, #15, #19 (10).
  Unknown: #5, #7. Found first by a test layer, a generator, a fuzz soak, S3 or a verifier: 0.
  MIR090 (C12, unmerged) reproduced #15 after the fact (journal:504).
- Heap oracle divergence available (the program reads freed heap): #1, #9, #18, #19 (b04), and the
  crashing #2, #8, #14. No generated or pinned program exercised those routes, so the oracle had
  nothing to judge. Frame-local stale reads (#16, #17, #20, #21, #22 witnesses): oracle-blind on main
  and on the integration (probes, both logs).
- Gate (`FactProducerGate`) saw the mechanism of #16/#20/#21 (two open catch-alls in
  `elementRootOf/elementRoots`) and let it through on the ratchet allowlist.
- Post-fix check (run, `probes/W5/run-c1-paranoid.log`): the C1 compiler `11692067a` rejects the
  #16 (a00), #20 (a01), #21 (a07), #22 (a10) witnesses with SEM351 and the #19 route (b04) with
  SEM329, and runs the valid twin v00 at 42. Main under `BUK_VERIFY=paranoid` accepts all five.
- Of the 20 identified: 20 were on `origin/main` before the sprint (reviewers and writers say
  "base too" or "on main" for each), so none is a sprint-introduced regression; every one is an
  escape/backing/retention understatement at a boundary, not an overlap conflict.
