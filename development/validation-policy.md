# Validation Policy

This document owns validation stages, conditional lanes, receipts, evidence
reuse and stopping. Use cheap checks while editing, one root profile on the
settled candidate, and never rerun unchanged evidence for confidence. The
harness (`pwsh ./tools/buk.ps1 help`) implements every rule marked as checked.

## Stages

- **S0, edit loop.** `build` (the verified Release build: reuse, changed
  projects only, or a full rebuild when the graph, restore, toolchain or outputs
  changed), `test -Affected`, focused `test -Filter` runs and corpus cases,
  `format`. Normal builds treat F# warning 1182 as an error. F# formatting uses
  the pinned repository-local Fantomas; editors define no second formatting
  truth.
- **S1, checkpoint.** `check` before review: truth (with Markdown links and
  test-affinity coverage), `format -Check`, the incremental build,
  architecture, tracked-lock currency and `git diff --check`. It runs
  no tests; the affected tests come from `test -Affected`.
- **S2, conditional lanes.** Only the lanes the change triggers (below).
- **S3, terminal.** `validate` runs exactly one selected root profile once
  known findings are repaired, the tiered review is admitted and truth is
  reconciled. It is the only stage that forces a locked restore and full
  Release rebuild (`build -Full` does the same by hand), so S3 is `grants`, then
  `validate`, with no separate rebuild before it (deterministic builds keep the
  grants valid, HS3). Its checks that neither
  build nor read test evidence (truth, the harness self-test, architecture, numeric policy, lock check, diff check)
  run concurrently with the full suite and may only verify, never rebuild, the
  build. The receipt follows that run. A slice branch then lands with `land`
  (verified fast-forward of `origin/main`); the main-checkout route uses
  `publish`. CI and nightly jobs consume the same profiles and receipts.

## S3 slot and grants

A full suite needs most of the machine, so `validate` of a profile with a
`release-build`, `tests` or `linux-native` step holds the clone's **S3 slot**
for the whole run. The slot lives in the Git common directory, which every
worktree of the clone shares.

- The slot is an exclusive operating-system handle on `buk-s3-slot.lock`, held
  by the validating process. It is never a file that some other command
  deletes.
- `buk-s3-slot.json` records the holder: owner, process ID and start time, a
  random token, machine and worktree. `buk-s3-slot.log` records every wait,
  acquisition and release.
- Only the holding process releases the slot, and only with its current token.
  Releasing an earlier slot object again cannot touch a later holder.
- The slot is stale exactly when its holder process has exited: the operating
  system then drops the handle. Wall-clock age never frees it.
- A waiting `validate` names the holder and waits up to `-WaitMinutes`
  (default 240; 0 refuses at once). `slot` prints the current holder.
- Separate clones on one machine are not serialized. Use one clone with
  worktrees per machine.
- The slot follows the `validate` process, not its children.
- On Windows, a validation holding the slot binds itself and every process it
  starts to a kill-on-close job, so killing `validate` also stops its suite.
  A `land -Rebase` binds itself the same way before it continues. The job
  also ends every descendant when the validation exits normally, so a bound
  validation disables MSBuild node reuse and starts no shared build server
  that other lanes could pick up.
- Elsewhere, and for a `linux-native` container, stopping a validation means
  stopping its whole process tree. Otherwise an orphaned suite keeps running
  after the slot is free.
- The holder record is informational. A reader holding it open never fails an
  acquisition or a release; the harness logs the skipped record update
  instead.

`grants` restores the resolved-authority grants that native builds of
Std-dependent graphs need:
- Without arguments it runs the strict numeric policy over `lib`. It passes
  only for a compliant report with exit 0; a missing or malformed report, or
  a non-compliant one that names no grant, fails.
- With `-Manifest <buk.toml>` it builds that program the way its build checks
  authority, `bukc build --locked <buk.toml> --out <temporary directory>` with
  JSON diagnostics (the directory is removed; a stale lock fails as PRJ023 or
  PRJ024 and is never rewritten). It passes only when that build succeeds.
  Only two compiler outcomes are admitted: exit 0 with no output on stderr,
  or exit 1 with one `buk.cli-diagnostics.v1` document listing diagnostics.
  Anything else fails: another exit code, no document, a malformed or
  truncated one, or a failure other than `diagnostics`. So does a diagnostic
  other than PRJ032, after the grants of the same pass are issued. Each
  failure names the first diagnostic (ID, file, line, column and message)
  or the output. It writes no tracked file: `--locked` verifies the lock
  without rewriting it. A program edited since its lock was written therefore
  fails with PRJ024 until it is re-locked (`locks -Apply`), and the message
  says so; the route applies to programs with a committed lock, not to `lib/`
  packages. A full native build is heavier than `facts check`
  was (bsum takes about half a minute per pass today); the compilation
  cache of COMPILER-CACHE-001 makes repeated passes cheap.
- It executes the PRJ032 `bukc authority grant` commands the result names and
  repeats, at most three grant passes, until none remains.
- It admits only the exact printed command form (`bukc authority grant
  [--target <triple>] <manifest> <package>...`, round-tripping token for
  token), whose manifest is a tracked `buk.toml` of the repository. It never
  passes the text to a shell.
- Granting is an explicit act. `validate` never grants.
- S3 requires deterministic builds. A grant binds the compiler assemblies'
  identity, so the S3 rebuild must reproduce the granted build byte for byte.
  For this reason F# parallel compilation is off (decision HS3).
  Compiler builds query no source control, so the assemblies embed neither
  the revision nor SourceLink, and `PathMap` maps the checkout root to a fixed
  root in every PDB path: equal compiler sources reproduce the granted build at
  any commit and in any checkout, and grants issued before `validate` survive
  its rebuild (decisions HS4, HS5, HS6).

Profiles live in `development/agent-workflow-profiles.json`: `docs` for a
candidate whose every changed path is docs-eligible ([docs profile](#docs-profile));
`foundation` for documentation, roadmap, status and harness work that changes
no compiler behavior; `stdlib-core` and `semantic-generics-interfaces` (both strict numeric
policy) and `advanced-concurrency` (adds the Linux lane) for compiler and Std
work. Every profile that builds and tests also runs `harness-self-test`,
concurrently with the suite like the other checks that neither build nor produce
test evidence, so a red harness self-test cannot reach `main` through a compiler
or Std slice (main once carried one for six days because `stdlib-core` did not
run it) and adds no serial time.
Select the profile whose steps cover the change; do not weaken a profile
to hide a failing step. `validate`, `publish` and `land` refuse a profile
without the `release-build` and `tests` steps when any changed path is a
non-Markdown file under `src/`, `tests/`, `lib/` or `dogfood/`, or any
`Directory.Build.*`, `Directory.Packages.props` or `packages.lock.json`, or the
root `global.json`, `Buk.sln` or `NuGet.Config`, or
`status/compiler-primitives.json` (a test reads it), or the borrow-baseline
census `roadmap/assessments/borrow-baseline-001/census.json` or any path it pins
by whole-file hash at the base (a `sourceFiles` entry with `sha256`: the ledger
tests read those bytes). Compiler refactors therefore
use a profile that builds and tests; code-standard prose with no executable
change uses `foundation`. A profile that neither builds and tests nor runs the
harness self-test (`docs`) is refused unless every changed path is
docs-eligible. Do not rerun the compiler suite merely to re-establish the
published baseline.

The census pins a Markdown source by content, not by its bytes (ruling CO-R10):
its `sourceFiles` entry lists `anchors`, the SHA-256 of each line the census
cites verbatim (a row's `historicalRow`) with an advisory line number. `truth`
checks without a build that every anchor still resolves somewhere in the
candidate's bytes, and the ledger tests check the same and that anchors and
citations agree. An edit elsewhere in a pinned document therefore stays
docs-eligible; an edit of a cited line fails `truth` until the line is restored
or its rows are re-adjudicated and re-pinned with
`roadmap/assessments/borrow-closeout-002/census-anchor-repin.py`, which also
refreshes the line numbers. Census producers hash committed bytes only:
`tools/borrow-matrix.ps1 census` and the ledger refuse an input whose working
bytes differ from what git stores for it (for example a CRLF working copy of an
LF blob), so a pin never holds only in the checkout that took it.

A census case pin and every retained replay observation key on the case's own
files and the Std packages it uses (its `deps` closure; the whole `lib/` tree when
the closure cannot be read exactly; ruling CO-R14,
[census contract](../roadmap/assessments/borrow-baseline-001/census-contract.md)).
A Std edit therefore re-pins and re-captures only the cases whose closure it
touches, and the staleness gate stays per observation: a stale or forged
observation is still refused.

### Docs profile

A documentation-only candidate validates with `validate -Profile docs`. The
profile runs exactly `truth` (ledgers, lane tables, agent guides, links and
anchors, and test-affinity coverage, which every profile runs as part of
`truth`) and `diff-check`: no doctor, build, tests, harness self-test or
numeric policy, and it takes no S3 slot. Its receipt is an ordinary receipt of
profile `docs`, which `land`, `land -Rebase` and `publish` accept. Reviews are
unchanged: the computed tier still applies. Canonical language/Std documents
and controlling workflow/review/validation/testing/standard policies stay C;
ordinary eligible documents are A. Profile eligibility does not lower a tier.

`validate`, `land` and `publish` refuse the `docs` profile unless every changed
path against the candidate base is **docs-eligible**: Markdown that no build,
test or gate reads except `truth`. A rename or deletion counts at both of its
paths. Eligibility is re-checked against the base each time a receipt is
admitted, so `land -Rebase` re-checks it against the rebased base and the list
then published there, and reruns `truth` and `diff-check` on the rebased tree.

The eligible paths are the block below, in the same format as the inert-path
list and read the same way: from the candidate base on `origin/main`, so a
candidate's own edit takes effect only after it lands, and `truth` rejects a
missing, duplicated or malformed block. The harness adds a floor that the list
cannot lift: only `.md` paths, never this file, and nothing under `status/`,
`tools/`, `src/`, `tests/`, `lib/`, `dogfood/`, `.claude/` or `.agents/`
(compared ignoring case). The list excludes the three code standards, which
review attestations hash; `roadmap/roadmap.md` and `CONTEXT.md` are eligible
because `truth` is the gate that parses them. No test or compiler code reads a
listed document; a change that makes one a test or harness input must exclude
it here in the same slice.

```buk-docs-paths
+ ^roadmap/.+\.md$
+ ^development/[^/]+\.md$
- ^development/(buk-code-standards|buk-stdlib-code-standards|fsharp-code-standards|validation-policy)\.md$
+ ^language/.+\.md$
+ ^std/.+\.md$
+ ^compiler/.+\.md$
+ ^CONTEXT\.md$
+ ^README\.md$
+ ^AI\.md$
+ ^AGENTS\.md$
```

The Linux lane runs over a committed copy of the candidate under
`.buk/linux-lane/`, never the host checkout. It moves its TRX evidence into
`.buk/test-results` and re-verifies the host build afterwards.

Measurement and qualification (optimization profiles, compile-time and runtime
corpora, Linux lanes, fuzzing) run as the nightly job, not as publication slices
(decision P6). A slice that changes performance-relevant code reports the
relevant measurements from the nightly baseline and its own focused runs.

Generated test output is disposable. `clean` lists stale `.buk/test-artifacts`,
`artifacts/tests`, unreferenced `.buk/test-results` and leftover
`.buk/linux-lane` directories, and `clean -Apply` deletes them without
following links. The test helpers prune their own
artifacts older than `BUK_TEST_ARTIFACT_RETENTION_HOURS` (default 24).

## Build and test evidence

The Release build stamp (`.buk/build/release.json`) hashes the admitted project
graph, explicit and discovered compile inputs, shared build/restore
definitions, restore assets, reference assemblies,
every Release output byte and the toolchain. Unsupported MSBuild imports,
targets, conditions, wildcards and response files are refused. Every project,
explicit MSBuild item and existing shared or restore input
(`Directory.Build.*`, `Directory.Packages.props`, `packages.lock.json`,
`global.json`, and a `NuGet.Config` on any project's ancestor chain) must be a
tracked or unignored file; a Git-ignored input is refused. MSBuild's
automatic imports are refused like a response file: a `<project>.user` file,
and any `obj/<project file>.*.props|targets` other than NuGet's generated
`.nuget.g.props|targets` (which are hashed as restore outputs). Content and
output bytes, never timestamps, authorize reuse. Changed project inputs rebuild
that project, and dependents rebuild when its reference assembly changed.
Failed or interrupted builds issue no stamp. `test` and compiler/native
execution verify the current stamp.

`build` produces IL assemblies. `build -UserCompiler` additionally publishes an
immutable ReadyToRun image under `.buk/compiler/`; user-facing commands and CLI
tests select that image automatically, while in-process tests load IL. The SDK
owns crossgen; the publisher reuses an assembly only after its exact IL bytes,
complete outgoing public reference and implementation-image catalog, pinned
crossgen/runtime packs and publish
definitions match. A no-op image must retain its exact complete output file set.
Both native x64 RIDs share committed package locks; the Linux lane restores in
locked mode. R2R publication has not yet executed on Linux; until
[COMPILE-SCALE-003](../roadmap/slices/COMPILE-SCALE-003.md) qualifies it, a Linux
lane failure inside the publisher is that known gap, not evidence about the slice
under test. The crossgen and runtime packs are pinned by `BukRuntimePackVersion`
(`Directory.Build.props`): publication fails closed when the SDK resolves a crossgen or
runtime pack of any other version, or none. The host is self-contained on that runtime
pack and starts through its apphost; an image whose runtimeconfig names a shared framework
or another runtime version is refused. Every restore also checks that each project's
restored runtime-family packs (runtime, apphost, Crossgen2, ILCompiler, ILLink) are exactly
the pin. Publication
is serialized and never unlinks older images that may still serve running
commands; `clean` removes images older than its retention except the one
`ready-to-run.json` names. The image manifest is separate from the Release
build stamp; publishing fails if either build inputs or publisher facts change.
`test` supplies the selected image's absolute `bukc-host` apphost through
`BUK_COMPILER_PATH`. The image also carries the NativeAOT client `bukc` (the
user command, decision HOST1) and a byte-identical copy of the
`ready-to-run.json` pointer, whose bytes name the image's compile-host pipe;
harness-internal invocations run `bukc-host` directly.

**One root per invocation.** A harness process works only on the worktree
that contains its own `tools/buk.ps1`, and runs only from inside that
worktree. It refuses to start when Git places the current directory in any
other worktree, or in none. Worktrees nest inside other checkouts
(`.claude/worktrees/`), so Git decides this, never a path prefix. Hand-offs
to another harness process run the target worktree's own `tools/buk.ps1`
from inside that worktree: the `land -Rebase` continuation, the train
continuation and concurrent profile steps. Every stamped output lies under
the root. A symbolic link or junction anywhere under `src/` or `tests/`
refuses the build facts, so matching digests can never reuse or test
another tree's bytes. A future shared build cache must be content-addressed
and verified byte for byte against this root's stamp before use.

Every test run gets a fresh results directory. Missing or malformed TRX, zero
executed tests, failed/aborted/timed-out results, or counters that disagree with
the individual outcomes fail the run. A run that selected tests fails when it
leaves no results file. Every test in the TRX must come from this worktree's
test assembly: each `UnitTest` storage path is its Release test assembly (full
path, compared ignoring case, since the TRX logger lowercases it). The Linux
lane's assembly is the container copy's. The recorded evidence names that
assembly. Receipt verification recomputes it and re-reads every TRX against
it, so evidence from another tree is refused. The candidate, the build inputs and the
test outputs are checked again after execution; drift refuses the evidence.
Compile-only acceptance cannot replace execution, and an exit code alone never
relabels a failure as success.

**The verification policy of the `tests` step.** The compiler verifies
SemanticGeneric in Production and trusts the admitted transforms after it
(decision VC1). The `tests` step of every building profile therefore runs the
full suite with `BUK_VERIFY=shadow-assert` (decision CORPUS1): every in-process
and subprocess compilation takes Production's route and also runs, fresh, the
checks Production skips (the Specialized, Primitive and CodegenReady
verifiers, result-contracts (MIR090, SemanticGeneric station), P6
re-derivation, VC1-R, and the Instantiated verifier; Production
keeps, at Specialized, the functions Selectable at SemanticGeneric that resolved
Suspending, VC1 as amended by ruling R70). A rejection only those
checks make fails the test that compiled it with `CompilerInvariantFailure`
`shadow-assert: <records>`, whatever that test expected, so S3 refuses a
Production-only unsoundness. Inner-loop runs use the process's own setting
(Production when unset); `test -Filter <f> -VerifyShadow <out.json>` records the
same findings without failing (`BUK_VERIFY=shadow`); its raw per-process record
directories under `.buk/verify-shadow` are generated output that `clean`
collects. The harness self-test pins that the `tests` step runs the full suite
through this routing and restores the caller's setting.

**The borrow-matrix sample.** Every full suite, and so the `tests` step of every
building profile, runs the four shard classes `BorrowMatrixSampleShard0Tests`
to `BorrowMatrixSampleShard3Tests` of one bounded, deterministic
sample of the borrow matrix
([BORROW-MATRIX-001](../roadmap/slices/BORROW-MATRIX-001.md) part 2): the
pairwise set of a fixed seed, 100 programs of the full product seeded by the
base commit, every stored known-hole program and every hand-written
regression of the store. It fails on an internal error (a case whose compile
exceeds the case limit is one), wrong code, a case it could not judge or a
stale known-failure mark. One plan, written once per test process, gives every
case exactly one shard; each shard builds and classifies its cases, and a
failed or missing shard fails the `tests` step. The sample's worker count
comes from the machine's real logical CPU count (`NUMBER_OF_PROCESSORS` on
Windows, `nproc` elsewhere), not from .NET's processor count, which
`DOTNET_PROCESSOR_COUNT` overrides; the shards share those workers.
`validate` and the train set
`BUK_BORROW_MATRIX_BASE` to the candidate's base identity, so the receipt's
base reproduces the sample ([format and commands](../tests/borrow-matrix/README.md#the-s3-sample)).
The rest of the matrix runs on demand only; there is no scheduled run.

## Receipts

The ignored `buk.validation-receipt.v3` JSON under `.buk/receipts/<profile>/`
binds the candidate identity (base commit, tracked-content digest, Git tree
including modes and deletions), the exact profile definition and its step
results, the recorded commands, TRX report hashes and counts, numeric-policy
evidence, the toolchain, and the admitted review with the hashes of the
attestation, reports and pre-review. Unignored additions are candidate inputs;
generated ignored files are outside it and carry their own hashes. Linux
evidence names its immutable container image and toolchain.

A receipt is reusable only while tracked content, toolchain, profile definition
and the recorded evidence files are unchanged. `land` and `publish` re-verify
all of it: exact passing steps, unchanged profile and toolchain, intact TRX and
numeric-policy evidence (re-verified with the current compiler), the re-admitted
review, and executed evidence for every new truth claim. Receipts of earlier
schemas cannot be published.

## Tracked locks

Tests, measurements and validation never write tracked files.
- The dogfood tests build private copies of `lib/` and the package, laid out
  as in the repository.
- The `native-run` step builds its tracked fixture with `--locked`.
- `bukc measure native` never writes a lock.

Every tracked `buk.lock` must equal the graph its manifest resolves to.
- The read-only `bukc resolve --locked <buk.toml>` checks one lock.
- `locks` checks every tracked lock, and `locks -Apply` regenerates the stale
  ones.
- `check` and the building profiles' concurrent `lock-check` step run the same
  verification. They report a compiler failure that is not a missing or stale
  lock (PRJ023/PRJ024) as itself.

Tracked locks record the host target and toolchain, including the linker's
identity, so they are verifiable only on the host that recorded them: the S3
host. The dogfood tests therefore never depend on them, and the Linux lane
never checks them. LOCK-PORTABLE-001 owns moving host facts out of tracked
locks.

A change to a Std package's source changes the identity that every dependent
lock records, so such a slice regenerates the locks (`locks -Apply`) in the
same candidate. Library packages under `lib/` commit no lock, because only a
build root reads its lock (decision HH1). Their locks are ignored, and
`lock-check` refuses a tracked one.

## Numeric policy

Std profiles run `numeric-policy` over the whole `lib` tree in `strict` mode:
zero violations, no file diagnostics, complete coverage and passing target
qualifications are required. Integer literals 0, 1 and 2 are exempt (decision
D5). The receipt binds exactly one generation command, the report hash, its
inventory identity, mode and result. Publication rejects removal or downgrade
of any profile that was strict at the candidate's base, whichever profile the
candidate selects. This machine gate complements, and cannot replace, the
source/API inventory and ergonomics review or infer native execution from
compilation. `harness-test -WithCompiler` additionally runs a real
numeric-policy profile, receipt and publication against a current build.

## Settled review and publication

Tiered review is the only admitted review mode: one final reviewer for A/B,
or three distinct reviewers on distinct surfaces for C. Preliminary review is
optional; supplied evidence remains hash-bound. The minimum tier comes from
the complete changed paths and exact source facts for mixed owners. The
[review policy](slice-review-policy.md#attestation-format) lists every check
the harness applies to the attestation and the `buk-review` skill has the
template. Copy the `identity` values into it after the candidate settles.

Each review entry must contain the exact lenses `spec-alignment`,
`strategic-maintainability` and `test-adequacy`; other reviewers cannot cover a
missing individual check. The report supplies the
[test scenario matrix](testing-strategy.md#required-scenario-matrix), canonical
clauses, material assumption/decision evidence, the shared repair owner and the
justification for any special handling, per
[workflow](agent-workflow.md#specification-alignment-and-strategic-fixes). The
harness enforces recorded coverage, not the truth of judgment: consolidation
must verify reports. Absent, incomplete or stale reports are never clearance,
and every known confirmed finding needs repair or evidence-backed rejection
before attestation.

`truth` checks structure and consistency; an evidence string alone proves no
test ran. It also keeps the lane bookkeeping in one shape: every lane appears
once in the roadmap lane table. `status/project-state.json` `nextGoal` and the
`CONTEXT.md` lane table must both name each lane's first roadmap slice, so a
slice that changes a lane's order or lands updates all three. The harness compares the capability ledgers and project feature
states with the base commit. Every new `implemented`/`validated` state or new
evidence ID requires one `evidenceClaims` entry in the attestation:

```json
{"path": "status/language-capabilities.json", "id": "lang.panic-trap", "claim": "evidence:COREEXPR001.reservation-panic", "tests": ["<exact passing TRX testName>"]}
```

State claims use `state:implemented` or `state:validated`; project feature IDs
use their feature keys. Each named test must pass in that S3. `identity` lists
the candidate's new claims (`truthClaims`), and `validate` refuses, before its
run and before taking the S3 slot, a claim without exactly one mapping that
names tests. The attestation
records meaning, native execution versus compilation, target breadth, owner
changes and claims honestly: a matching test name cannot establish those facts.
Unchanged historical evidence is not re-certified by a docs/harness receipt.
The protocol assumes trusted repository tools and honest reports; it cannot
cryptographically prove independent judgment.

Exactly one S3 means one terminal run per settled candidate, not one attempt
regardless of failure. A failed S3 emits no receipt: fix the cause, settle the
changed candidate, then run its S3. Do not repeat unchanged successful runs or
push after a failure.

`check` and the `diff-check` step reject whitespace errors in the worktree,
in the index and in the committed work since `merge-base(HEAD, origin/main)`,
on any branch. Without `refs/remotes/origin/main`, only the worktree and the
index are checked, with a warning.

`land` requires a clean named slice branch whose merge-base with freshly
fetched `origin/main` is the receipt base and equals `origin/main`, the exact
receipt tree and content, and the receipt checks above. It pushes the branch
ref and then fast-forwards `main`, never forcing `main`, and confirms the
remote tip. `land` and `publish` print why they accepted a receipt; a refusal
names the rule that failed.

### Rebase carry-over

If `origin/main` advanced, `land -Rebase` rebases the slice onto it and
decides what carries over.

1. **Refusals leave everything unchanged.** A rebase conflict aborts the
   rebase. A carry-over check that fails after the rebase resets the branch
   to its original commit. The rebase never moves another branch
   (`--no-update-refs`).
2. **The rebased tree's harness finishes the landing.** Once the rebase
   succeeds, the rebasing process runs nothing more. A fresh `land -Rebase`
   process of the rebased tree builds the receipt, reruns what must rerun,
   verifies and pushes. An upstream gate change therefore applies to the
   landing. If that continuation fails (for example a failing rerun), the
   branch stays rebased and the message names the pre-rebase commit.
   `land -Rebase` with the same receipt resumes from the rebased branch.
   `git reset --hard <pre-rebase commit>` undoes the rebase. `land -Rebase`
   requires a passing receipt and linear slice history: a merge commit
   between `origin/main` and HEAD is refused.
3. **Review carry-over.** A review binds to the slice's **patch identity**:
   the SHA-256 of the raw base-to-tree diff (every changed path with its old
   and new mode and blob, without rename detection). The attestation binds
   the base and the tree, so it already determines the patch identity;
   `identity` prints it. The review carries over to the rebased candidate
   when all of the following hold:
   - the reviewed base is an ancestor of the new base;
   - no upstream path since the reviewed base collides with a slice path
     (equal ignoring case, or a directory prefix of it);
   - the rebased candidate has the same patch identity;
   - the attestation, reports, pre-review and standards hashes are unchanged.

   Otherwise the slice needs a manual rebase, new reports naming the new
   identity, and a new `validate`.
4. **Evidence carry-over.** The evidence carries over when every path that
   differs between the tree the evidence ran on and the rebased tree is inert
   under the list below, read from `origin/main`. `land` then reruns only the
   profile's `truth`, `architecture` and `diff-check` steps on the rebased
   tree and reuses every other step's recorded evidence. Otherwise `land`
   reruns the full profile on the rebased tree with the carried review,
   holding the S3 slot when the profile has a building step. Semantic
   interactions between disjoint code changes are real, and only tests catch
   them.
5. **Receipts.** The receipt of a rebased candidate records a `carryOver`
   entry naming:
   - the review rule, the reviewed identity and the patch identity;
   - the evidence rule (`inert-upstream` or `rerun`) and the identity the
     evidence ran on.

   Under `inert-upstream`, every step is marked either `carried` or
   `carry-over-rerun`. Under `rerun`, every step is fresh. A chain of rebases
   always compares against the original reviewed identity and the original
   evidence tree.
6. **The branch copy.** After `-Rebase`, `land` replaces the remote copy of
   the slice branch only when that copy is an earlier version of this slice
   (its tree is the receipt's or the reviewed tree). It uses
   `--force-with-lease`, pinned to exactly that remote commit, so another
   writer's push is never overwritten. `land` then fast-forwards `main`
   without force.

**Inert paths** are documents that no build, test or gate reads. They are
listed in the block below, which the harness reads from `origin/main`: a
candidate's own edit takes effect only after it lands. Each line is `+` (an
include) or `-` (an exclude) followed by an anchored .NET regular
expression. A path is inert when an include matches it (case-sensitive) and no
exclude does (ignoring case, so a case variant of an excluded file, which a
case-insensitive checkout writes over that file, stays excluded).

The harness adds a floor that the list cannot lift: only `.md` paths can be
inert, and this file never is. `truth` rejects a missing, duplicated or
malformed block. This file is a review-tier C path because it owns this gate
input.

```buk-inert-paths
+ ^roadmap/.+\.md$
+ ^development/[^/]+\.md$
- ^development/(buk-code-standards|buk-stdlib-code-standards|fsharp-code-standards|validation-policy)\.md$
+ ^CONTEXT\.md$
+ ^README\.md$
```

`publish` (main-checkout route) requires local `main` at the receipt base, or
the exact single-child commit previously created from that receipt for a retry;
a retry accepts only a single-parent commit whose parent is the receipt base.
Both routes require ordinary index tracking (no assume-unchanged/skip-worktree),
no unfinished Git operation and one identical origin fetch/push URL; aliases and
multiple destinations must be reconciled explicitly. `publish` checks the
remote base, the staged and committed tree, pushes the commit without force and
checks the remote tip. A failed push preserves the commit for a retry with the
same receipt.

### Merge train

The merge train lands several reviewed slices with one full S3 on their
combined tree. It never lands first and validates later: `main` moves only
after the combined tree passed.

- **Queue.** `train-enqueue -Profile <profile> -ReviewReport <review.json>`, run
  on a clean slice branch, queues the candidate. The queue lives in the Git
  common directory (`buk-train/`), shared by every worktree of the clone. An
  entry binds the branch, its head, the candidate identity, the patch identity,
  the declared profile and a snapshot of the admitted attestation, reports and
  pre-review (files under `.buk/reviews/`). The train re-admits that snapshot,
  not the live files: to withdraw a queued slice, run `train-leave`. Enqueue
  requires:
  - an admitted tiered review for the declared profile;
  - a declared profile that builds and tests (a code member) or `docs` (a
    docs member, whose every path must be docs-eligible);
  - no solo path (below) and linear history;
  - the entry gate: `check` for a code member, `truth` and `diff-check` for a
    docs member.

  Keep the branch where it is until the slice lands; a moved branch is ejected.
  Its remote copy may be absent or any earlier version of the queued head;
  enqueue refuses any other remote copy.
  `train-leave` removes an entry (it warns when a running train has already read
  the queue), and `train-status` lists the queue and the recent ejections.
- **Solo paths.** A slice that changes `tools/`, the profiles, this file, the
  three code standards that review attestations hash, or a shared build or
  restore definition lands solo with `validate` and `land`. The build and
  restore paths are a path-based superset of the inputs the build stamp hashes:
  any `Directory.Build.*`, `Directory.Packages.*`, `Directory.Solution.*`,
  `NuGet.Config` or `packages.lock.json` at any depth, and the root `*.props`,
  `*.targets`, `global.json`, `Buk.sln` and `.config/dotnet-tools.json`. The
  harness refuses a solo member at entry, in the train and in the receipt
  (matched ignoring case). A train therefore always runs the harness of
  `origin/main`.
- **Composition.** The train's profile is the declared profile of the oldest
  queued code member; a code member that declares another full profile waits
  for a later train, and an entry declaring neither `docs` nor a full profile is
  ejected. Docs members ride a train with at least one code member. The
  train refuses a queue with only docs members: a docs-only slice lands alone
  with `validate -Profile docs`.
- **Run.** One train runs at a time per clone. `train` holds the train lock
  (`buk-train/train.lock`, an exclusive operating-system handle) for its whole
  life, so a second `train` refuses before it touches anything. It binds its
  process tree first, so stopping `train` stops the whole run; the train
  worktree runs a train only for that process (a token in
  `buk-train/train.owner` and the child's environment), never one typed inside
  it. It prepares the
  train worktree (`Buk-worktrees/.train`, a name no slice can take; detached at
  the freshly fetched `origin/main`, leftover cherry-pick state cleared) and
  hands the run to a fresh harness process there, which holds the S3 slot for
  the rest of the run:
  1. It checks that `origin/main` did not move since the preparation, checks out
     `train/stack` at `origin/main` and takes the queue in order.
  2. For each member it checks that the branch is still at the queued head and
     its remote copy is absent or an earlier version of it, that the recorded
     identity and patch identity match Git, and that the review snapshot is
     unchanged; it re-admits the review for the reviewed identity. Then it
     cherry-picks the member's commits, preserving them, and proves the review
     carry-over at that position: no path changed between the member's reviewed
     base and the stack below it (upstream or an earlier member) collides with
     the member's paths, and the member's patch identity holds relative to the
     stack below it.
  3. A member that fails any check is **ejected** at once: it leaves the queue,
     and the reason is recorded under `buk-train/ejected/` (and in the receipt
     when the train lands). It needs the cause fixed (a rebase and new reviews
     when its tree changes) and a new `train-enqueue`.
  4. It issues the combined tree's Std authority grants for a profile with a
     `numeric-policy` step (decision HT5; running `train` is the explicit act of
     granting that `validate` never performs) and records them in the receipt.
  5. It runs the full profile once on the combined tree, then checks every
     member's truth claims at its own stack position against that run.
  6. On success it writes the train receipt under `.buk/receipts/train/` and
     lands in one atomic push: every member's branch copy moves to its stack
     commit by a lease pinned to the remote copy checked in step 2 (or is created
     when there was none), and `main` fast-forwards to the stack top. The remote
     applies all of it or nothing. Landed entries leave the queue.
- **Red.** A failing S3 (or an unexecuted truth claim) moves neither `main`,
  nor a branch copy, nor the queue; only the members already ejected in step 3
  stay ejected. The train stays blocked until the operator reads the combined
  evidence and a member leaves (`train-leave`) or is fixed and enqueued again.
  There is no automatic attribution, ejection on red or flake quarantine yet;
  [HARNESS-TRAIN-002](../roadmap/slices/HARNESS-TRAIN-002.md) owns them.
- **Train receipts** (`buk.train-receipt.v1`) record the profile and its steps,
  the base, the combined tree and stack top, every member (position, branch,
  queued head, checked remote copy, reviewed identity, patch identity, stack
  base, commits, stack commit and tree, admitted review), the ejections, the
  grants, the S3 evidence, the toolchain and basic metrics (members, full runs,
  ejections, queue time).
- **Landing a train receipt** re-verifies the exact stack from Git objects: the
  steps and toolchain; each member at its position with a distinct slice branch
  (never `main`), its commits exactly the range above the member below it (so no
  commit is unlisted and no listed member is empty), its recorded tree the tree
  of its stack commit, its remote copy an earlier version of its queued head,
  its review carry-over proof, path coverage, no solo path, its unchanged review
  and its truth claims; the last member's commit is the stack top, whose tree is
  the combined tree; the test and numeric-policy evidence. It requires
  `origin/main` at the receipt base; if `main` advanced during the run, nothing
  lands and the queue is kept. `land -Receipt <train receipt>` from the train
  worktree, holding the train lock and the S3 slot, retries the same stack (a
  copy already at its stack commit is left out of the atomic push); a train
  receipt is never rebased.

## Conditional lanes

For repository-owned Buk source, Std, Runtime, dogfood, generated Buk, examples
or public Buk API work, [Buk source code standards](buk-code-standards.md) are
a required policy input and the tiered review covers the Buk-source ergonomics
lens. That check is semantic and is not replaced by regex style policing. The
lane looks for avoidable ceremony: forwarding `catch`, per-function error
wrappers, Result as universal failure, Operation as the default async wrapper,
unnecessary relation annotations/cloning/erasure, allocator plumbing, misuse of
`use`, detached work, hidden allocation or dispatch, and advanced features used
without a unique semantic need. Std/Runtime must provide the paved
low-ceremony surface even where a lower layer uses a power-road primitive. A
ceremony finding is confirmed when an existing paved composition preserves the
same semantics with less exposed mechanism; rejecting it needs a concrete
semantic reason.

Other lanes run only when triggered: truth/docs, borrow soundness,
projection/import/API diff, ABI/native, LLVM, benchmark, async/runtime,
unsafe/FFI, package graph, query invalidation, fuzz/negative-path and platform.

- **Meta/derive** changes trigger evaluator equivalence, stage stability,
  authority, dynamic invalidation, hygiene, expansion cycles, cross-package
  executables, artifact conflicts, generated-source maps, derive-imitability
  evidence, and proof that generated Buk follows the handwritten source
  standards.
- **Unsafe/FFI** changes trigger reason/trust, treaty/bindgen/meta,
  resource/borrow, callback/completion, projection/header, target C-ABI,
  bidirectional Clang-oracle, LLVM/native-library and one-backend lanes as
  applicable. A call convention or target is supported only with matching
  classifier and cross-language evidence. Safe first-party wrappers must not
  leak raw status/null/sentinel, Operation, allocation or pointer machinery into
  the paved surface without a unique capability reason.
- **SIMD/text** changes trigger scalar-equivalence, SIMD memory safety,
  target/ISA, UTF-8, Unicode iterator/data, builder ownership/backing, native
  path/C-string, ordinal/ASCII/Unicode comparison, formatting direct-sink,
  explicit globalization/ambient-state, query cutoff, MIR/proof/LLVM and
  fresh-reader lanes. Performance claims require hardware-exercised benchmarks.
- **Temporal/concurrency** changes trigger TMV concept/DST/TZDB/clock/Period
  lanes; crossing, Mutex, async synchronization, lock-order, atomic,
  native-thread, Polonius, data-race, parallelism and fresh-reader lanes. Target
  atomics and native threading require platform execution. Timeout and
  cancellation tests use fake monotonic time. Public contract changes verify
  `.bki`, API diff, incremental cutoff, HIR/MIR/CodegenReady, LLVM order and
  explain parity.

## Failure, recovery and handoff

After two similar failures, stop repeating, classify the stage, trace the
producer/consumer facts, change the hypothesis or run a bounded read-only
investigation, then run only the smallest invalidated check. The writer fixes
confirmed findings with focused checks, then runs S3 once.

Review prompts follow the
[Neutral Subagent Review Language Policy](review-language-policy.md): name the
exact compiler invariant, phase, malformed input, ownership failure,
performance bound or source-ergonomics question being checked. Neutral wording
changes no acceptance requirement; malformed inputs, forged phase data, negative
ownership cases and verifier mutation tests remain required where the contract
makes them relevant.

Handoff reports the profile, commands and results, receipt identity, triggered
lanes, reused evidence, blockers and nonclaims, diff-check status, and for
Buk-source work the ergonomics result plus any retained power-road mechanisms
with their reason.

## Documentation gate boundary

`truth` checks local Markdown file and heading destinations and fenced-block
structure over tracked and unignored files; its self-tests inject missing and
corrupted targets. A passing link check does not establish correct prose or
valid Buk examples. Documentation migrations additionally review the
prose-preservation boundary in
[agent workflow](agent-workflow.md#specification-preserving-documentation-changes).

The parser-backed admitted/rejected/future example corpus is a separate
delivery obligation of
[formatter/source services](../roadmap/tooling-product-plan.md#documentation-example-qualification).
Until implemented and qualified, it is planned work, not an implied S3 check.
Documentation-only reconciliation uses the `docs` profile when every changed
path is docs-eligible and `foundation` otherwise; `foundation` includes the
harness self-tests that a change to the checker itself needs. Do not rerun an unchanged
compiler tower solely for prose restoration.
