# C33 recheck round 4: surface 2, precision and semantics

**Verdict: clear.** r1 is now accepted, r3b and r4 stay SEM329 with honest census rows, no other verdict moved in the borrow-matrix store, and the reworded comments describe what the code does. I found nothing new.

| Field | Value |
| --- | --- |
| Reviewer | REV-C33-PRECISION, `claude-opus-5-5 (medium)`, buk-reviewer |
| Candidate | final `53b7f2695`, code `660541788`, tree `4b8d836b2664074743fc591b802770adf97c12fe` |
| Scope | `git diff 372d2d24d 53b7f2695`: commits `76cefd930`, `6bf205a55`, `53b7f2695` |
| Base | round 3's `372d2d24d` |
| Lenses | spec-alignment, strategic-maintainability, test-adequacy, correctness, architecture, buk-source-ergonomics |

- **Standards (SHA256, unchanged since round 1):**
  - `buk-code-standards.md`: `2f4cdfb579f6d8d721ee6e39f950d5ad37aa6e684b848a54d8ccbfbdd5b04a23`
  - `buk-stdlib-code-standards.md`: `af0fc14b4e73b30fa99e3a0ce3ec06529fd25376d64abbd892caeeb2921b309b`
  - `fsharp-code-standards.md`: `d1ae30f00eaa7c0d63a7a4f3ded8e582b62a0fdc3ab0fc5aade14b85a0fef03d`
- **Builds:** both trees were built with `NuGetAudit=false` on the build command only (interim rule BP-R19), with private caches. The matrix snapshots ran through `heavy.ps1`.
- **S3 hold:** the probe run had already started when the hold arrived; it finished within about a minute. Nothing heavy started after the hold.

## Status of my earlier findings

| Finding | Status | Evidence |
| --- | --- | --- |
| R3 P2-2: `ReferentBacking` without a check of the source token's payload type (r1) | **Fixed at the owner** (BP-R79) | `BorrowIssue.fs` `keeps` now requires `capacity value |> snd`. A token holder with no capacity still fails closed. r1 was SEM329 on base and is accepted with exit 42 on the candidate. It is pinned as `token-int-referent-read-valid`, which ran 42 under the oracle in the matrix. |
| R3 P2-2: the container buffer's backing is not separated from its contents' backing (r3b) | **Disposed by ruling BP-R82** | r3b is SEM329 on both compilers. It is pinned as `token-buffer-unstored`, with census row `residual/token-referent-buffer-backing`, routed to BORROW-PRECISION-001. The row is honest: it says a backing loan names the region, not the allocation, so splitting the two needs a new per-allocation fact. |
| R3 P3-2: r4 read only through a token | **Fixed** | r4 is SEM329 on both compilers, pinned as `token-referent-unstored`. The row `residual/token-allocator-or-look-claim-retained` now covers it, with u1 as its unsafe twin. |
| R3 P2-2: record says "contents" but the code also retains the container's backing | **Fixed** | Comments at `BorrowIssue.fs:657-664`, `BorrowForwarding.fs:583-585` and `BorrowModel.fs:485-490` now say "its referent place … (its container's and its contents')". That matches the code: `keeps` gates on the capacity of both referents, and `forward` passes every backing loan of the viewed aliases. |

## Evidence

**Borrow-matrix store, base against candidate** (`borrow-matrix.ps1 snapshot -Path tests/borrow-matrix`):
- Base had 3,147 cases and the candidate 3,150.
- Across the 3,147 common cases there were 0 changes in verdict, exit code, diagnostic ID, position or class, and 0 text changes.
- The three new mirrors are all `ok`:
  - `token-buffer-unstored`: SEM329 at 29:5
  - `token-referent-unstored`: SEM329 at 28:5
  - `token-int-referent-read-valid`: accepted, 42
- Candidate classes: ok 3077, unsupported 56, known-failure 10, wrong-diagnostic 5, internal-error 2.

**Probes on both compilers** (accepted cases ran under the matrix's oracle):

| Probe | Base | Candidate | Note |
| --- | --- | --- | --- |
| r1 (`MutView[i32]` beside `MutView[Resource]`) | SEM329 | **42** | the fixed case |
| r1e (`MutableSpan[i32]`, new variant) | SEM329 | **42** | |
| r1f (a `Pair{i32,i32}` referent, new variant) | SEM329 | **42** | |
| r1c, r1d (controls) | 42 | 42 | |
| q1, q2 | 42 | 42 | |
| q4, q5 | SEM329 | SEM329 | residual |
| r3b, r4 | SEM329 | SEM329 | residual |

**Not run on my surface:** the trial tree with TV-1 and TV-13. That tree belongs to REV-C33-SOUND.

## Leftovers (owner rule: nothing deleted)
- Worktrees from this round:
  - `F:/Buk-worktrees/rev-c33-precision-4` (candidate `53b7f2695`)
  - `F:/Buk-worktrees/rev-c33-precision-4base` (base `372d2d24d`)
- Earlier rounds' worktrees (`rev-c33-precision-1`, `-base`, `-2`, `-2base`, `-3`, `-3base`) were removed at the end of those rounds, before the owner rule was issued.
- Scratch files are all under `F:/Buk/.buk/product-workers/c33/reviewers/rev-c33-precision/`: probe folders (`probes`, `r2probes`, `r2probes-b`, `r3probes`, `r4probes`), snapshot folders, private caches (`c*`), logs, and the helper scripts `cmp.py`, `run2.sh`, `run3.sh` and `run4.sh`.

Final identity addendum: treeIdentity 4b8d836b2664074743fc591b802770adf97c12fe
