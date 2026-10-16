# Recheck r4: SCRATCH-CLAIM-CONTAINER-ESCAPE-001, surface 1, SOUNDNESS

**Verdict: clear.** On my rebuilt trial tree, none of the round-4 probes against the payload-type test in `keeps` produced an accepted escape, and every round-3 escape is still rejected. Every program that would have been an escape is rejected with SEM351 or by a front-end rule, and every accepted twin exits 42 under the oracle.

- **Candidate:** final `53b7f2695` (code `660541788`), tree `4b8d836b2664074743fc591b802770adf97c12fe`
- **Reviewer:** REV-C33-SOUND, model `claude-opus-5-5 (medium)`
- **Lenses:** spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture, buk-source-ergonomics

**Trial tree:** a detached worktree at `53b7f2695`, plus `git cherry-pick --no-commit 6a2e6038b` (TV-1), plus only TV-13's `freshUseInitializer` `HirViewReplace` hunk from `9ddc93069`. It is uncommitted. `build` and `grants` passed, both with `NuGetAudit=false` set for that command only. Probes ran through `tools/borrow-matrix.ps1 run`, which runs every accepted case under `BUK_RUNTIME_ORACLE=poison-quarantine-v1`, with private caches.

**Scope:** the code delta `git diff 372d2d24d 53b7f2695` (BorrowIssue `keeps`/`sourceBacking`, BorrowForwarding and BorrowModel comments).

## Finding status

| Finding | Status |
| --- | --- |
| r1 F1–F4 | Still fixed: the round-1/2 escapes stay SEM351 in my round-3 rerun (this rerun did not repeat them). |
| r1 F5 (MIR032 and similar) | Census (BP-R28); still present. |
| r3 F-a (MIR070 on the `MutView` field read, x1b-valid) | Still reproduces. It fails closed and the scratch form is SEM351, so it stays a P3 census item for TOTAL-VERIFY. |
| r3 F-b ("outlives 'storage'" text on x1/x1c) | Unchanged; for the anchors surface. |
| Round-3 escape set rerun on this trial tree | x1, x1b, x1c, x2, x3, x4, x5, x6, w1, w1d and o1 are all rejected. The valid twins of x1, x1c, x2, x3, x4, x5 and x6 exit 42 with no oracle marker. The source-free s1/s2 are SEM351 in `published-artifact` mode; s1v/s2v exit 42. |

Two rows in that rerun were misclassified by the matrix because of my probe files, not the compiler:
- The x1/x1c valid copies taken from round 3 still have Reserve(1); they panic with exit 101 and show "wrong-code accepted 101".
- The regenerated copies kept a "reject" header and show "wrong-code accepted 42", with no oracle failure.

## Round-4 probes against the payload-type test in `keeps`

| Shape asked for | Probe | Result |
| --- | --- | --- |
| Opaque type in the referent | o3b: `opaque Wrap: Box[i32]`; a scratch Box is moved out of a `MutableSpan[Wrap]` referent through another token into an outer list | SEM351 at the caller. Valid twin: 42 under the oracle and 42 natively. |
| Opaque type, source-free | sf4/w: library `opaque Wrap`, `MakeWrap` and `Move`; the consumer builds the Wrap in `temp` | SEM351 in both `source-path` and `published-artifact` modes. Valid twin: 42 in both. |
| Generic `T` instantiated with a backing-carrying type | g1: `Cell[T]` with `Move[T]`, instantiated with `Box[i32]` | SEM351. The valid twin hits MIR032 (fail-closed internal error, F5 class). |
| Callable field | o1: `struct Mk { F: func(): Resource }`, called through a token and stored through another token | SEM351 in the callee, as the summary states (a callable reached through a token stays an escape). |
| Allocator field | o2 | Not expressible: SEM148 "Allocator cannot be stored in a user type". |
| Nested token in the referent | n1: `view struct Hd { T: MutView[Box[i32]] }` inside a span | MIR056 (internal error, fails closed) in both the scratch form and its twin. See N-1. |
| Erased interface | not probed | `Box[erased I]` storage could not be written in a bounded probe. In the code, `typesHoldingAny` marks erased interfaces as able to hold anything, so they fail closed. |

Reading the code, the `sourceBacking` gate is sound for the soundness question. It can only withhold ReferentBacking when the source referent's payload is neither of the following:
- in `typesHoldingAny` (a type parameter, an erased interface, or an Allocator holder, or a type containing one);
- callable or allocation-backed.

A payload of that kind cannot hold a value carrying allocation backing. The two edges of that argument behave as expected: a struct holding a callable is not counted as backing-capable, yet its callable stays a callee escape (o1), and an opaque type is counted (o3b, sf4).

## New findings
**N-1 [P3, internal error, fails closed; not in this slice's code].**
- **Input:** `MutableSpan[Hd]` with `view struct Hd { T: MutView[Box[i32]] }`, and `a.Replace(h.T.Replace(take spare))` in `Move`.
- **Result:** bukc exit 5, `MIR056 invalid storage transfer placement`, in both the scratch and valid forms.
- **Proposed disposition:** a census row for TOTAL-VERIFY. Under BP-R73, whoever removes this internal error must keep the scratch form rejected.
- **Program:** `F:/rv1/r10/n1-nested-token.buk`

## Evidence
- Trial-tree build: 0 errors; `grants` PASS.
- New round-4 cases: 10 in source-path mode plus 2 source-free cases in 2 library modes.
  - No wrong code: every scratch form is rejected (SEM351, or SEM148/MIR056 where the program cannot be written).
  - Accepted valid twins: o3b-valid (42 under the oracle and natively) and sf4/wv (42 in both library modes).
- Round-3 set rerun: 22 file cases plus 4 source-free cases, no unsound acceptance.

## Leftovers (nothing deleted, per the owner rule)
- Worktree: `F:/Buk-worktrees/rev-c33-sound-4`. It is detached at `53b7f2695` with the uncommitted TV-1 and TV-13 trial changes; native packages are under its ignored `.buk/nat/`.
- Earlier worktree, still present: `F:/Buk-worktrees/rev-c33-sound-3`.
- Scratch: `F:/rv1`.
  - New this round: `r8`, `r8v`, `r9`, `r10`, `r3set`, `sf4`, the outputs under `o2/` and `build4.log`.
  - Remaining from earlier rounds: `r2`–`r7`, `r7v`, `r7c`, `sf3`, `allprev`.
- Earlier probe copies: `F:/Buk/.buk/product-workers/SCRATCH-CLAIM-CONTAINER-ESCAPE-001/reviewers/rev-c33-sound/` (`probes/`, `probes-r2/`).

Final identity addendum: treeIdentity 4b8d836b2664074743fc591b802770adf97c12fe
