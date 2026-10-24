# Borrow matrix programs

The program store and case format of the borrow matrix
([BORROW-MATRIX-001](../../roadmap/slices/BORROW-MATRIX-001.md)). The whole
matrix is a measurement tool, run on demand by hand (part 1); the corpus run
compiles none of its programs. The S3 gate runs one bounded, deterministic
sample of it (part 2, [below](#the-s3-sample)). In the test suite:
- `BorrowMatrixToolTests` (`Category=BorrowMatrix`): generator determinism,
  the sample and triples selections, the runner's compiler-free self-test and
  this store's headers;
- `BorrowMatrixSnapshotEngineTests` and `BorrowMatrixArtifactEngineTests`
  (`Category=BorrowMatrix`): the agreement of the in-process and command-line
  engines;
- `BorrowMatrixSampleShard0Tests` to `BorrowMatrixSampleShard3Tests`
  (`Category=BorrowMatrixSample`): the S3 sample, one class per shard.

- `audit/`: the 518 programs of the [borrow audit](../../roadmap/assessments/borrow-audit-2026-09.md)
  (sections 2, 6 and 7), staged here until the slice that owns each hole turns
  it into a corpus case:
  - `p0/` and `b1/` to `b10/`: the 213 hand-written probes;
  - `sf1/` and `sf2/`: the 18 source-free (two-package) probes;
  - `mall/`: the 287 programs of the audit's matrix prototype.
- `t1/`: programs this slice found outside the audit (today one: a closure
  literal in both a library and its consumer). CALLABLE-THUNK-LINK-001 executed
  native42 on the candidate and removed its original LNK006 `known-failure`
  mark. Landed OOS-01 disposition still requires the same case on main.
- `m6/`: the 34 programs of [CALL-ACCESS-002](../../roadmap/slices/CALL-ACCESS-002.md)
  (slice M6), found by M2's review outside the audit: a Change pass of a field
  of an array element (`i1-`), a write through a write token held by Look
  (`i2-`, BR-80) and by-value Look arguments read by the caller (`i3-`).
- `m7/`: the programs of [CARRIED-LOAN-CONTAINERS-001](../../roadmap/slices/CARRIED-LOAN-CONTAINERS-001.md)
  (no audit hole): Box, Shared and Weak payloads (`i1-*`), values retained by
  Change inputs and container mutators (`i2-*`), and the `using`-witness closure
  of `Channel.Create` (`i3-*`). Run them with `-Path tests/borrow-matrix/m7`.
- `m8/`: the programs of [WRITE-TOKEN-FORWARD-001](../../roadmap/slices/WRITE-TOKEN-FORWARD-001.md)
  (slice M8), found by M6's review: a Look write token forwarded through a
  generic `T` or an associated type (`g-`, `a-`), a closure that captures a
  write token and forwards it by Look (`c-`), and their source-free copies
  (`sf-`). Run them with `-Path tests/borrow-matrix/m8`.
- Every directory beside `audit/` holds hand-written regressions: the S3
  sample runs all of them ([below](#the-s3-sample)), so a new one needs no
  registration.
- `o3/`: the source-free programs of [BORROW-OWNERS-003](../../roadmap/slices/BORROW-OWNERS-003.md)
  (BR-81 through `.bki`): a library generic, callable or closure that forwards a
  directly held token or a Change container's token keeps its write (`sf1`,
  `sf3`, `sf4`), and one that reaches the token through a Look container is
  SEM202 (`sf2`, `sf5`). Run them with `-Path tests/borrow-matrix/o3`.
- `closeout-c/`: the source-free pairs of BORROW-CLOSEOUT-001 CLOSEOUT-C (the
  callee write fact for token referents, census rows
  `residual/token-allocator-or-look-claim-retained` and
  `residual/token-referent-buffer-backing`): a library callee that never writes
  its token keeps nothing in the caller's referent (`-valid`), one that writes it
  keeps the stored claim there (SEM329). Run them in both library modes.
- `bp-r245/`: `Iterator.Collect` over a Change iterator that holds a view (ruling
  BP-R245, CRS1's caller-side narrowing): a view-free collected list keeps no loan
  of what the iterator views (`accept 42`), collected views do (SEM202), and a
  claim the iterator holds keeps its scratch backing (SEM351). Run them in both
  library modes.
- `fr04/`: FR-04 (ruling BP-R221) source-free pair: a published `Copy` that
  stores the elements of a Look list of views into a Change list keeps each
  element's dependencies, so a write to the viewed array while the list lives is
  SEM202 and the valid twin runs 42. Run them in both library modes.
- `closeout-c4/`: decision BA16b (BORROW-CLOSEOUT-002 C4) source-free pairs: a reborrow of a
  write-token local returned by a library helper (Look `View`, Change `Head`, Look `Front`)
  keeps reading the old referent after the local is overwritten and written (`-valid`, 42);
  writing the old referent while the reborrow lives is SEM202. Run them in both library modes.
- `bp-r265/`: ruling BP-R265 source-free pair: a library callee that stores a field of a
  borrowing call result over its own local array into the caller's Change list is SEM351
  (`sf-field-of-call`); the same field over the caller's span runs 42 (`-valid`). Run them
  in both library modes.
- `bp-r264/`: rulings BP-R264 and BP-R264a source-free pairs: a library body that never
  returns stores its Look input into the caller's Change holder (`Save`, and the generic
  `SaveG[T]`); the published retention admits the store (`-valid`, 42) and keeps the array
  borrowed in the holder, so a write while the holder is live is SEM202 (`-kept-write`).
  Run them in both library modes.
- `closeout-c11/`: BORROW-CLOSEOUT-002 C11 source-free case: a library generic returning
  `it.Next()` of the List it takes runs 42 (`sf-first-g-valid`; the exit evaluates the value
  before reclaiming the iterator). Run it in both library modes.
- `c1/`: BORROW-CLOSEOUT-002 C1 soundness F-1c source-free pair: a library generic `OaInitG[T]` whose
  OwnedArray initializer returns a step of its Change list publishes its result backed by that list and its
  storage, so a caller's temp element kept past the region is SEM329 (`sf-oainit-g`); the storage twin runs 42
  (`-valid`). Run them in both library modes.
  The `c1/r3f2-*` cases pin rev-c1-3's F2 escape across a published boundary: a library `First(take vs)` that
  moves an element out of a Take List (`r3f2-sf-u-first-take`: the frame view a caller put into `vs` and stored
  into a Change slot is SEM351 at the caller; the Look-parameter twin runs 42). Run them in both library modes.
- `c4b/`: BORROW-CLOSEOUT-002 C4b soundness defect #13 source-free pair: a library `Copy` that stores its
  Look input into its Change list `src` by `AddReserved`, then copies `src`'s elements into `l`, publishes `l`
  retaining that input, so a caller write while `l` lives is SEM202 (`sf-mutator-store`); reading `l` first runs 42
  (`-valid`). Run them in both library modes.
- `holes.json`: the audit's holes H-01 to H-26 with their severity, owning spec
  and story slice, so a run can report by hole and by slice.

Generated programs are never stored here: `tools/generate-borrow-matrix.ps1`
writes them into the run directory.

Carrier expectations for Take, identity functions and generic forwarding assume
BA1: moving a descriptor transfers the value and preserves its backing loans.
H-22/H-23 are snapshot-only probes, excluded from the supported S3 sample. The
current generator manifest also records its other named exclusions; a skipped
family is a limitation, not execution evidence. Historical hole/classifier rows
retain their dated status until their individual owning slice closes them.

## Running

Build first (`pwsh ./tools/buk.ps1 build`), then:

```powershell
pwsh ./tools/borrow-matrix.ps1 run                              # the 518 audit programs
pwsh ./tools/borrow-matrix.ps1 run -Filter M2                    # one story slice's holes (or -Filter H-06, or a path)
pwsh ./tools/borrow-matrix.ps1 run -Selection pairs -Twins       # the generated pairwise set with its twins
pwsh ./tools/borrow-matrix.ps1 run -Selection triples -Twins     # the broad run: C x K x W with every twin (about 5,900 cases)
pwsh ./tools/borrow-matrix.ps1 run -Selection slice:C=split,U=after   # a fix's acceptance slice
pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/corpus/fail/memory-safety -Output .buk/snap-before
pwsh ./tools/borrow-matrix.ps1 snapshot -Path <new cases> -Bukc <base>\bukc-host.exe -Output .buk/snap-base  # a copied base compiler
pwsh ./tools/borrow-matrix.ps1 compare -Baseline .buk/snap-before/snapshot.json -Output .buk/snap-after/snapshot.json
pwsh ./tools/borrow-matrix.ps1 selftest                         # no compiler needed
pwsh ./tools/buk.ps1 test -Filter "Category=BorrowMatrixSample" # the S3 sample, in-process
```

Every run is on demand: there is no scheduled or CI run. The whole matrix is
the audit store (`run`), the pairwise set with its twins and the broad
`triples -Twins` run; `-Selection full` (about 96,000 combinations) is for a
deliberate measurement only.

**Two engines, one judge.** `run` and `snapshot` build in-process by default:
they write `plan.json` (the cases, the case limit and `-Jobs`) into the run
directory and start this checkout's test assembly on it (`dotnet test
--filter Category=BorrowMatrixEngine` with `BUK_BORROW_MATRIX_RUN` naming the
run directory; its output is `engine.log`). `BorrowMatrixEngineRunTests` runs
each case's bukc commands (grant, build, explain borrow) through the owners
`bukc` dispatches them to, renders their output as `bukc` does, and reads it as
the command-line worker reads `bukc`'s, so both engines record the same
outcome. With `-Bukc <path>` the cases build through that compiler's command
line in worker processes: the route for a compiler other than the checkout's
build, such as the copied base compiler with which a writer snapshots new
cases (it has no test assembly). Both engines read a compiler's output by the
same rules into the same outcome record (`BorrowMatrixSnapshotEngineTests`
checks it with the real compiler, `BorrowMatrixArtifactEngineTests` with a fake
one that fails, faults and hangs); the runner
alone classifies the outcomes. In-process compiles run on threads with bukc's
command stack (`Program.CommandStackBytes`), so a compile that overflows the
stack from the command line overflows in-process too (it ends the engine and
fails the run). A case costs about seven seconds of thread time from the command
line (a bukc process start, JIT and Std.Kernel's re-verification) and about
two in-process (the compiler's own per-case work: the authority grant, the
dependency resolution and the build); see [the measurements](#engine-measurements).

A snapshot records, per case, the outcome, the exit code and every diagnostic's
ID, position, message, related spans and notes, and for an accepted case under
a `memory-safety` directory the text of `bukc explain borrow` (today bukc
explains only programs without source dependencies; for the others the
snapshot records its SVC007 refusal). `compare` exits 1 when a case differs.

A run writes `results.json` and `report.md` into its directory (default
`.buk/borrow-matrix/<timestamp>`) and defaults to exit 1 for an internal error,
wrong code, a tool error, stale mark, false rejection, wrong diagnostic, twin
mismatch or missing verdict. `-FailOn` can select measurement classes; qualification
comparison always enforces its complete evidence policy. `-Jobs` sets the workers (default
half the logical CPUs, at least 1 and at most 8; the count comes from the
operating system, `NUMBER_OF_PROCESSORS` on Windows and `nproc` elsewhere, so
`DOTNET_PROCESSOR_COUNT` does not lower it): parallel compiles in-process, which reuse
libraries through the compiler's in-memory memo and attach no persistent cache,
or worker processes on the command line, each with its own compiler cache under
`.buk/borrow-matrix/cache`. Neither engine touches the user's cache.

Selections of the generator: `pairs` (all-pairs over the six dimensions C, K,
W, X, U and B), `triples` (the full C × K × W product, the other three
pairwise), `full`, `sample:<n>` (n distinct admissible rows drawn from the
full product) and `slice:<dim>=<value>[,<dim>=<value>...]` (the product with
those values fixed). `-Twins` adds each case's metamorphic and source-free
twins.
Every selection is a pure function of `-Seed`; `matrix.json` in the programs
directory records the seed, the generator revision, every case and every
skipped combination with its reason, and the dimensions the model does not
cover yet. `evidence` is the bounded new-form selection: 54 base cases and
108 block/parenthesized twins. It covers parameter-mediated field and element
stores, surviving is-bindings, owner Take, mid-argument reservations, a scratch
List view and a helper receiving a Thread Scope. Its 12 excluded exclusive
element-store/is-binding cells and other limitations have explicit reasons.

`-LibraryMode source-path` is the default for two-file cases. It builds a normal
path dependency with producer source present. `-LibraryMode published-artifact`
uses the shared F# execution driver in both engines: build a scratch producer,
copy authenticated BKI and dependency objects, delete the verified scratch
`lib`, `app` and `out` directories, then admit the consumer through
`compilePublishedPackageSourceFree`. The consumer has no package manifest or
source resolver. `execution` records producer/consumer source hashes, artifact
hashes, direct-import flags, producer codegen identity, consumer object hash,
stage, source removal and import reach. Producer failures remain producer-stage
results. `// expect-stage: producer` explicitly selects that oracle; consumer
is the artifact default. The callable LNK006 case remains named separately.

Snapshots use `buk.borrow-verdict-snapshot.v2`. Input identity covers case bytes
and the complete shared library tree (a conservative superset of resolved
dependencies); the complete compiler assembly set, actual engine binary,
runner/generator and driver sources have separate identities, captured before
execution. Reclassification refuses changed compiler, engine, input or tool
bytes; it cannot bind old outcomes to a rebuilt compiler at the same path.
This keeps tool changes distinct from compiler verdict changes.
`inputs.json` fixes the requested IDs, hashes and modes. New cases require an
exact-input baseline supplement. Snapshot capture records failures for diagnosis;
capture alone is never qualification clearance.

```powershell
pwsh ./tools/borrow-matrix.ps1 run -Selection evidence -Twins -WriteSnapshot -Output .buk/evidence
pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix/evidence/artifacts -LibraryMode published-artifact -Output .buk/artifacts
pwsh ./tools/borrow-matrix.ps1 compare -Qualification -Baseline .buk/before/snapshot.json -Output .buk/after/snapshot.json -ScopeManifest .buk/after/inputs.json -Dispositions .buk/reviewed-dispositions.json
```

Qualification comparison reuses the canonical judge, requires every scoped ID
on both sides with equal inputs/mode/oracle, and checks twins and artifact proof.
Missing/invalid snapshots, missing comparison scope, unexpected classes and
unreviewed differences fail the command. `buk.borrow-dispositions.v1` names an
exact case, before/after evidence SHA256, reason and reviewer/owner; stale or
unused entries fail. An unchanged historical internal can have an exact residual
owner disposition. Newly introduced internal errors and unmarked wrong code
cannot clear. Marks and unsupported records retain their distinct classes.
Evidence hashes cover observable verdicts, diagnostics, stage and classification;
compiler/runner identity and non-repeatable signature bytes remain explicit
metadata rather than being mistaken for language changes.

`evidence/omissions.json` names ten finite intended-fact controls (the six
original omission targets plus Take, store, argument window and child reservation)
with exact reused admission/rule tests and the six source omissions in
`tools/check-borrow-omissions.ps1`. Selftest rejects synthetic exit 7 for each;
the script builds each selected omission sequentially, preserves its actual
outcome and qualification command result, and restores source between builds.
An omission admitted by the compiler can still be caught by the independent
outcome oracle; these are distinct evidence claims. Run the script under the
heavy gate, then rebuild the restored candidate before final checks.
RR-38 and the ten requested
single-pin second spellings are in `evidence/`. The direct-local-field-store
SEM351 control stays explicitly outside the parameter-mediated model.

## The S3 sample

The sample runs in every full suite, so in the `tests` step of every building
S3 profile (`stdlib-core` among them), and alone with
`test -Filter "Category=BorrowMatrixSample"`. It is one plan in four shards,
the test classes `BorrowMatrixSampleShard0Tests` to
`BorrowMatrixSampleShard3Tests`, which xUnit runs as parallel collections. It
holds, deterministically:
- the pairwise set of seed 1 (184 cases today), so every pair of dimension
  values is checked on every landing;
- a sample of 100 distinct programs of the full product (`sample:100`) whose
  seed is the base commit's first eight hexadecimal digits without the sign
  bit, so successive landings check different programs;
- the fixed core, so a fixed hole or a fixed bug cannot silently reopen:
  - every program of this store with a `hole:` directive (133 today);
  - every hand-written regression: each program outside `audit/` (`m6/`,
    `m7/`, `m8/`, `t1/` and any directory added beside them; 131
    today), whether or not it names a hole.

A case that fails for a known reason outside the sample's concern carries a
`known-failure` mark ([case format](#case-format)): it is reported as
`known-failure` and does not fail the sample while its outcome still has the
marked class and diagnostic ID. When the case starts passing or fails
differently, it becomes `stale-known-failure`, which fails the sample until
the mark is updated or removed.

**The case limit.** Each case's compile (its grants, its build and, for a
snapshot, `bukc explain borrow`) must finish within `$CaseSeconds` of
`tools/borrow-matrix.ps1`, which the plan passes to the in-process engine as
`caseSeconds`. It is 360 s, about eleven times the slowest compile measured on
2026-09-27 (8 workers on 16 hardware threads, the machine loaded by other
lanes): 15.4 s in-process over the whole sample, and 32.6 s from the command
line over the hand-written regressions with a cold worker cache. A compile
over the limit is an `internal-error` whose failure reads `timed out after N
s`, so a hanging or looping compiler fails that one case and never holds the
run:
- from the command line the runner kills the bukc process with its process
  tree, by its PID;
- in-process the engine cannot stop the compile (.NET cannot abort a thread
  and the compiler takes no cancellation); it abandons the compile's
  background thread, which runs on until it ends or the test host exits, and
  judges the next case.

After three compiles timed out (`$StopAfterTimeouts`, the plan's
`stopAfterTimeouts`), an engine (each command-line worker, or the in-process
engine as a whole) builds no further case; the rest are tool errors that say
why. A compiler that hangs on every case so costs at most three case limits
(about one in-process, where the workers time out together), not one per
case.

The run of an accepted program has its own limit (60 s in both engines); a
program that does not exit in time is wrong code.
The report and the test output name the slowest compile beside the limit.

`borrow-matrix.ps1 plan -Output <new directory>` writes the cases and
`plan.json` (the base commit, the seed, the generator and runner revisions,
the worker count, every selection and case, and each case's shard). The first
shard test to start writes the plan, once per test process; the others wait
for it. The plan step checks that the plan holds every hand-written
regression, that there is one test class per shard, and that the shards are
non-empty, disjoint and together the plan; a failure there fails every shard.
The plan gives the shards round-robin to twin groups in plan order (a twin
shares its base case's shard, so each twin comparison stays within one shard).
Each shard test builds and runs its cases in-process, as the corpus runner
does (about two seconds of thread time per case against seven from the
command line), with the workers that all shards share: at most the plan's
`jobs` cases build at once, and timed-out compiles in any shard count toward
`stopAfterTimeouts`. It writes each outcome in this runner's worker format;
`borrow-matrix.ps1 classify -Output <directory> -Shard <n>` then classifies
that shard's cases, writes `shard-<n>/results.json` and `shard-<n>/report.md`
(with the compiler identity: a digest of every compiler assembly; without
`-Shard`, `classify` judges every case and writes into the run directory) and
exits 1 on an **internal error, wrong code, a
tool error, stale known-failure mark, false rejection, wrong diagnostic,
twin mismatch or missing verdict** (a case without a readable outcome is a
tool error). Known failures and explicitly unsupported cases stay visible in
the declared scope. Each shard test prints the plan and its counts
into its output, which the S3 test evidence (TRX) keeps. A failed or missing
shard is a failed test, so the `tests` step fails.

The base commit is `BUK_BORROW_MATRIX_BASE` when set (`validate` and the train
set it to the candidate's base identity, which the receipt records, and the
Linux lane passes it into its container), otherwise
the merge base of `HEAD` and `origin/main`. To reproduce the sample of a
receipt:

```powershell
$env:BUK_BORROW_MATRIX_BASE = '<the receipt baseIdentity>'
pwsh ./tools/buk.ps1 test -Filter "Category=BorrowMatrixSample"
```

Measured on 8 October 2026 on this machine (16 hardware threads, other lanes
active): 3,005 cases built and run in about 240 s by four shards sharing 8
in-process workers; about four and a half minutes for the four shard tests
alone (HARNESS-S3-SPEED-001).

### Engine measurements

Measured on 2 October 2026 on this machine (16 hardware threads) with one
compiler build for both engines, while other lanes kept the machine at 100%
load (so the absolute times are pessimistic; the ratio is the point):

| Run | Cases | Command line (`-Bukc`) | In-process |
| --- | ---: | ---: | ---: |
| `snapshot` of the ladder scope (the store, the three probe sets of the borrow assessments, corpus `memory-safety`), 8 jobs | 3,534 | 50.1 min | 16.5 min |
| `run` of the store, 8 jobs | 1,779 | 16.2 min | 9.5 min |
| `run` of the store, 12 jobs | 1,779 | | 7.7 min |

The two snapshots compare equal (`compare`: all 3,534 cases), and the store
runs give every case the same class in both engines (1,779 cases, 0 differ).
A Std-dependent case takes about 2.4 s in-process even with one job, and a
case without dependencies about 1.2 s; that time is the compiler's per-case
work, not the engine's.

## Case format

A case is a `.buk` file (built as the entry `src/main.buk` of an executable
package), or a directory holding `main.buk` and `lib.buk`: `lib.buk` is module
`Lib` of a separate library package. Execution uses the selected source-path
or published-artifact mode. The header is the comment block before the first code
line:

```text
// deps: Std.Kernel, Std.Runtime              lib/ packages of main (and of Lib)
// expect-verdict: reject SEM202|SEM125       rejected, and every diagnostic ID is in the set
// expect-verdict: accept 42                  builds, runs and exits 42
// expect-verdict: reject SEM202 or accept 42 either (only for a program that is safe either way)
// expect-verdict: unmodeled accept 42        a generated case outside the model: a located rejection, or an oracle-clean run that exits 42
// expect-verdict: unsupported <reason>       outside the oracle: only "no internal error" applies
// hole: H-01, H-04                           the audit holes the case belongs to
// known-failure: false-rejection SEM202 <reason>  a known false rejection or wrong diagnostic, with its diagnostic ID
// matrix: C=split K=direct W=write X=plain U=after B=same   generated coordinates
// twin: m-split-direct-write-plain-after-same.buk block      a rewrite of that case
// expect-stage: producer                    artifact producer rejection (default consumer)
```

A `known-failure` mark names a false rejection or wrong diagnostic that the
case shows today. Wrong code and internal errors cannot be marked. It matches an outcome of its class
whose diagnostics or failure text name its diagnostic ID; any other outcome,
a pass included, is `stale-known-failure`.

A comment whose text starts with a lowercase `key:` must be one of these keys
(the corpus keys `corpus`, `expect-exit`, `expect-stdout` and `expect-error`
are ignored, so corpus files can be snapshotted); other comments are free text.
The audit's own expectation text is kept as `// Audit expectation: …`.

## Classes

| Class | Meaning |
| --- | --- |
| `ok` | the outcome meets the expected verdict |
| `wrong-code` | accepted although it must be rejected, or ran to another exit code (P1) |
| `false-rejection` | rejected although it must build (P3) |
| `wrong-diagnostic` | rejected with an ID outside the expected set (a misleading diagnostic, or a program invalid for another reason) |
| `internal-error` | bukc exit 2, 3, 4, 5 or 64, `internal compiler error` or `infrastructure:` text, a diagnostic of category `Infrastructure` or `Invariant`, or a failed build that lists no diagnostic, whatever the expectation (P2) |
| `twin-mismatch` | a metamorphic or source-free twin whose verdict (accepted with its exit code, or rejected) differs from its base case's |
| `unsupported` | the case states no verdict the oracle can check; the reason is in its header |
| `no-verdict` | the case has no `expect-verdict` (a corpus file in a snapshot) |
| `tool-error` | the runner could not build the case (an invalid header, a failed grant) |
| `known-failure` | the case has a `known-failure` mark and still fails with its class and diagnostic ID; reported, not gated |
| `stale-known-failure` | the case has a `known-failure` mark and passes or fails differently: update or remove the mark (gated) |

An expected exit code does not prove memory safety: an accepted program can
read freed memory and still return the expected byte (H-08 did). Compile
rejection stays the oracle for invalid programs.

## The model

`tools/generate-borrow-matrix.ps1` states the verdict model of the audit's
section 6.3 in its header: reject with SEM202 exactly when the access overlaps
the loan and the carrier is used afterwards, SEM125 for a call's own argument
conflict, exit 42 otherwise, and `either` only for a Count-only method whose
precision decides. The eight metamorphic rewrites (let-bind, reorder, block,
closure, generic, helper, library, parenthesize) each state the precondition
that keeps them an equivalence. A `library` twin crosses the package boundary
in the selected LibraryMode: the default `source-path` retains dependency
source; `published-artifact` removes it and authenticates the consumer import.

RR45's `C=gcall,K=idfn` construction `IdS(Call(lambda))` and its available
twins are admitted by [CALLABLE-RESULT-BACKING-001](../../roadmap/slices/CALLABLE-RESULT-BACKING-001.md).
The original RR45 and two failed qualification pair inputs are pinned in
`tests/borrow-matrix/callable-result-backing/`: read-before-write executes42;
live overlap reports the intended located SEM202. The bounded closeout restores
the twelve C/K/W access cells and available twins; all other exclusions retain
their reasons, including midarg and two-package closure LNK006.
Qualification's original3,000-case failed S3 and narrowed-domain reconciliation
remain historical evidence; this slice obtains its own strict S3 receipt.
