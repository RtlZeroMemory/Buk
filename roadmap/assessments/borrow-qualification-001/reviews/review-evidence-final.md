# BORROW-QUALIFICATION-001 independent requirement and evidence review

Reviewer: GPT-6.1 Sol, xhigh; agent `/root/review_evidence` (reviewer 3).
Lenses: `spec-alignment`, `strategic-maintainability`, `test-adequacy`,
`correctness`, `buk-source-ergonomics`, `harness`.
Verdict: **clear for the declared finite supported scope**. No unresolved
confirmed in-scope finding. The raw historical whole comparison, original full
suite and original S3 test remain failed records; this verdict does not convert
them into passes or create an S3 receipt.

## Exact candidate and evidence identities

Read-only harness identity obtained with `pwsh ./tools/buk.ps1 identity`:

- HEAD: `6bfda6d528a036fac258e065651db65fbbdf16c7`.
- Base/origin main: `915bc76fc9dcd1ad78703fe5197178ee92ba55c2`.
- `treeIdentity`: `252caf5042058f1f552e3de264823d8298ee9210`.
- `trackedContentDigest`: `1a5f3082499e25a6b7116c756f13c977deeb2450a4b0c4dfb4d2cbf71970f1e8`.
- `patchIdentity`: `fe68c7308954b03a1df719d4b389c7ef1ab2a7e2fe0249c9d490e966d122530a`.
- Branch: `slice/borrow-qualification-001`; tier C; tracked worktree clean.

The one full-suite execution was on
`d4d9fe1a8e46cade5d573d85cdbb3f4c27d5624d`, tree
`187190fd62e7f8c93a95a0d6770c619355106ae6`. The corrected whole run was on
`6495b70d0c5c3396f25953bbaf6140ccda2d231e`; the planned triples and bounded
artifacts used `8de1eca44b57a8c1639d0dafa12d9cbf186f5f6d`, tree
`a3a74b34b39e17166cf1f474e891c0bcfb9a1053`. Their identical eight-assembly
production compiler digest is
`319927f86a726c33defe4ffa6aec8d097c457792bef3691b3278871f57676934`.
There is no production source delta after the full run. The later test pins,
engine metadata producer and generator correction have separate focused
execution evidence, rather than an invented later full-suite identity.

Final `check` ran on documented HEAD
`5af1d897467bb1242f5cd2e317f3e926097c3586`, tree
`b1564af20085f999d3904e0825ab1696f78afb30`. The only subsequent tracked delta
is its actual log/TRX evidence in `evidence.json`; I inspected that exact
20-line delta. Log and TRX hashes match. Truth, format, reused build,
architecture (33/33, no skips), ten locks, scalars and diff checks passed.

## Scope and specification alignment

I read AGENTS/CONTEXT, the slice spec and the exact owner assignment
`F:/Buk-worktrees/coord-20261002/astra-reconciliation-2026-10-05/sol-prompt-08-qualification.md`,
its Sol/orchestrator contracts, the original fix-round requirements, consolidated
findings, current ledgers, applicable canonical language/compiler owners,
source ergonomics, and review/testing/greenfield policies. I checked the final
requirements, manifest, README, debt/history/residual tables and portable
execution evidence against those contracts. Prerequisite assessments are reused
within their original scopes; their whole reviews were not repeated.

| Original objective | Independently checked disposition |
| --- | --- |
| 1. Change replacement cancellation and borrowed-owner cleanup | PR48 owner repair and current tagged native regression cover success/cancellation and final caller ownership. Callee pending-Yield remains MIR-only. |
| 2. Match/cleanup aliases and immutable-holder defer | PR49 exact dispositions and composite correction history retained; direct-token and shared-holder authority stay distinct. |
| 3. Typed callable, Scope outcome, MapError and Never | PR50 typed outcomes and corrected Never evidence retained; fresh MapError native value/control/cleanup assertions pass. Scope capture/linkage exclusions remain explicit. |
| 4. Copy shared-result relations and finite census | PR51 relation, Box/List and artifact results retained. Actual semantic edit fresh/reused parity and native source-edit discriminator remain valid and pass in the current full run. Failure-root and associated-item limits are not closed by these cases. |
| 5. Canonical matrix/artifacts and finite generator forms | PR54 v2 judge/comparator and source-free artifact driver remain unchanged. Final scope has exact inputs, stages, exclusions and before/after dispositions. |
| 6. Independent ownership admission and bounded classifiers | PR55 malformed-owner/availability distinction and Result-to-Option correction retained; CS17/RR33/RR36 close only their named surfaces. |
| 7. Located diagnostics and ce01/i01 admission | PR56 located source refusals and positive/negative neighbors retained. New fingerprint/origin pins reflect existing PR56 metadata; diagnostic guards remain. |
| 8. Canonical reconciliation and supported-core qualification | i18 is repaired through the shared ValueLayout owner. All 33 historical and 68 debt records, final bounded execution and explicit remaining owners are recorded. Workflow restoration is effective on reviewed merge. |

The required Box-element and opaque-admission splits (PR52/53), structural
follow-up (PR57), use-construction (PR58), and aggregate/projection prerequisites
(PR59) have separately identified owners and evidence. Box payload mutation/drop
neighbors and once-only release, reducible source-free opaque admission,
use/return cleanup, nested product/sum success/failure counters and h1 actual
mutation/sibling reclaim substantiate their stated boundaries. SEM410 and the
remaining nested-storage/opaque facilities retain their limitations.

G4B2B, G6 and G8 residues are individually accounted for. The table distinguishes
explicit-storage iterator behavior from opaque associated ItemRelation;
bounded aggregate edges from all possible nested storage; current token/view
precision from the intended future API; and named scanner/ratchet improvements
from total structural refactoring. All 68 verbatim original debt rows remain:
28 CS, 14 DOC, 26 TG. Partial/open work has an owner and next work.

RR40 documentation matches operation-specific access/argument authority and
body-bearing empty access; unavailable contracts still use modes. RR42/BA15
retains loans until genuine pending work drains. Its latent corpus pin contains
a ready loan-carrying value and no pending native work; the raw unpinned
suspending-frame SEM349 restriction remains. Neither pin claims pending-Abandon
runtime implementation.

## Execution and test adequacy

The specification-derived matrix includes valid behavior, live-backing/escape
negatives, empty/nonempty inputs, success/typed failure/cancellation, explicit
cleanup and invalid-state admission. I inspected assertions and actual TRX
results, rather than treating compilation as evidence of effects:

- The explicit-storage borrowed iterator composes Filter/Map/Collect, reads
  distinct 16/26 values, checks two items, sums 42 and permits the caller write
  after the borrow ends. It does not claim an allocation-release counter.
- `NativeCallableTests.MapError preserves item ownership and converts only a
  real failure` tests nonempty success, nonempty failure and empty success.
  Error 17 becomes 22, conversion occurs once only for failure, item counts are
  3/0, and each item identity is emitted and semantically cleaned once.
- `RuntimeCancellationTests.Change replacement has one final caller owner on
  completion and cancellation` checks both frame-slot sizes, release of old
  backing before await, the reached body, after-count 0/1, success result 84 and
  caller value 42. Four allocation tags each exist once, every address releases
  once, and duplicate/unknown release detection remains active.
- The no-Std OwnedArray/StringView and Box controls inspect actual length/bytes,
  include zero/two elements and generic Copy initialization, and retain live
  write SEM202 and escape SEM351 negatives. Their native run oracles and the new
  source-free artifact consumer observe 42.
- PR51's retained relation test changes Choose from left to right; fresh and
  reused answers agree on SEM202 and unchanged rows still reuse. Its separate
  native source-edit test executes changed result 1. Both current full-run TRX
  records pass; the original reuse discriminator remains 1/1.

The full raw TRX has 7,570 executed, 7,566 passed, four failed, zero skipped.
The four failures are preserved: one stale complete-root golden, one synthetic
origin count, the unchanged fake-compiler startup timeout, and S3 engine-directory
metadata refusal. The first two focused corrections preserve all other hashes,
forgery/concurrency and diagnostic-use guards. Engine directory normalization
repairs the producer using `Path.TrimEndingDirectorySeparator`; the strict
consumer is unchanged and a loaded-assembly-path assertion checks the producer.
Focused corrections pass 40/40. The unchanged isolated timeout test passes,
with its load/timing sensitivity retained as a limitation.

Corrected S3 replay actually completed all 3,000 cases, zero timeouts:
2,954 ok, three unsupported, 41 known, one false rejection and one wrong
diagnostic. The two generated nested `IdS(Call(lambda))` disagreements both
reproduce SEM354 on authentic PR59. The owner-authorized generator admission
correction excludes only `C=gcall,K=idfn` before every twin, preserves intended
42/SEM202 and assigns `CALLABLE-RESULT-BACKING-001`. The old failed run and
generator identity remain. Five focused generator checks pass. Canonical
rejudgment of the 2,998 exact retained admitted records uses the same snapshot
on both sides; it is explicitly neither a differential baseline nor a new S3
execution/receipt.

The one planned seed-1 triples/twins run has 6,060 exact unique plan/result IDs:
1,475 bases and 4,585 twins, all ok. Every twin has its planned base, signatures
agree, and no excluded gcall/idfn member is admitted. All unexpected, missing,
no-verdict, timeout and twin-difference classes are zero. Its 1,459 skipped
cases sum correctly from 1,255 excluded base cells and 204 unavailable twins;
12 newly excluded RR45 cells are distinct from the pre-existing midarg
exclusion. Counts are a coverage inventory, not a soundness percentage.

The whole scope actually executes 3,288: 3,155 ok, 60 unsupported, 41 known,
25 false rejections and seven wrong diagnostics. Original 3,248 comparison
retains its 32 oracle disagreements and strict refusal; i18 is its single
reviewed compiler difference. Store 3,064 strict comparison passes unchanged.
New/corrected 40 passes as exact 39+1 scopes, with five reviewed i18/layout
changes and 35 unchanged outcomes. All 33 corrected cases are ok while their
original bodies/oracles/results remain historical. I compared every 66 attached
original/corrected record, all 3,288 portable input identities and all 101
residual IDs/classes to the raw whole snapshot: no discrepancy.

Genuine artifacts execute nine paths: four accepted consumers, three rejected
consumers, one producer rejection and the named LNK006 linker failure. The eight
consumer records have sourceUnavailable/importReached true; producer rejection
has both false. All nine actual execution records and producer/consumer source
hashes match the portable snapshot. The driver captures authenticated BKI and
consumer-object hashes, removes producer source/manifests, then invokes the
existing source-free service. It is same-process authenticated evidence, not a
claim about fresh-process authentication or Linux. The existing passing-case
scratch cleanup removes successful BKI/object files after their hashes are
recorded; I do not claim to have rehashed deleted files. The retained LNK006
kernel/producer BKI and consumer object independently rehash correctly. Strict
artifact comparison passes with one reviewed layout repair.

## Ownership, standards and remaining boundary

The LLVM repair delegates admitted builtin sizes to existing
`Codegen.ValueLayout.tryBuiltin`, preserving nominal LayoutPlan and error
paths. It adds no competing size table, primitive, intrinsic, compatibility
path, known-failure clearance list or weaker verifier. Canonical comparator
SHA-256 is unchanged:
`61e1088725fdc4dc04ea506d08cb062e44cf7ec48a157d3d7b5036339d714aa4`.
The final generator hash is
`bcdaf46239f22ddde76e27431c50c19b450e9f48a65f780de4192cbd6a7dcb1b`.

The copied-base invocation header is not relabelled as its binary source
commit. Authentic original execution records source commit PR59 with
sourceChanges false and eight-assembly digest
`d98de859eaf0a6d00bc2b27d46883822b83c8dbb6833ad6aebe54a8950fc2759`;
the copied eight DLLs match. The historical engine DLL path/hash denotes that
execution, not the current rebuilt DLL. Portable file references and final-check
hashes were inspected with that historical/current distinction.

i18's final comment correction retains separate executed raw SHA
`87c5fbc87a08a5b255413ca37859c0503ff878c304e2fc04ac3acf6a90c42e0d`
and publication SHA
`3cc95d2a1db005b91b810ff98d6e4b5740a132c9cde8a63455c044eb83651c55`.
I verified exact bytes after the first free-text comment line are equal. The
historical table keeps its executed hash and carry-over explicitly maps the
publication bytes; no later source execution is fabricated.

Applied standards (independently read and hashed):

| Standard | SHA-256 | Application |
| --- | --- | --- |
| development/buk-code-standards.md | 2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205 | Applied: explicit authority, backing, storage, cleanup and honest source limitations. |
| development/buk-stdlib-code-standards.md | c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30 | Applied: API/cleanup conventions; no production Std edits or production numeric constants introduced. |
| development/fsharp-code-standards.md | 8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a | Applied: shared owning layout policy, maintainer ownership, dependency direction and unchanged diagnostic/verification guards. |

FR03/failure-root, generic Send, BA11/BA13, associated-item/affine/borrowed-pattern
precision, nested Box storage, opaque iterator completion, stable escaping
closures, Channel, pending Operation containment and broader generic
interface/default/Self/opaque facilities stay explicit. RR45 stays a concrete
precision remainder. LNK006/CALLABLE-THUNK-LINK-001 is the sole scheduled linkage
exception and is outside supported borrow-core clearance. Ordinary development
can rely on this finite supported boundary after reviewed merge; this report
certifies neither the entire type system nor every future cleanup/runtime path.

## Reviewer commands and finding status

Actually run here: read-only `pwsh ./tools/buk.ps1 identity`; `git rev-parse`,
`git status`, `git log`, `git diff`, `git show`; `rg`/`rg --files`; PowerShell
`Get-Content`, JSON/XML parsing, `Get-FileHash`, byte comparison, plan/record set
comparison and count/group validation. I inspected writer TRXs/logs and fixture
assertions. I ran no build, test, matrix execution, new census or additional
seed; no tracked files were edited. Only this untracked review report is written.

No confirmed blocking finding remains within this reviewer surface. Known
failed/limited records above retain their locations, owners and future work;
their retention is required evidence, not acceptance of arbitrary compiler
outputs. I remain available for the final inert report-copy identity delta.
