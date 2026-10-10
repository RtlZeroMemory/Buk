# PERF-VERIFY-001 member MEAS: completion matrix

Member MEAS of the Sprint 3 integration wave (T3.16, then T3.15). Branch
`slice/perf-verify-001-meas`, base `efbff990`. Spec:
[PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md) T3.15, T3.16; binding
rulings: [plan §10.1, §10.4](../../../compiler-performance-plan.md) and the
coordinator journal rulings R1, R2, R14, R15. Tier: A (measurement tool) and B
(client); the sprint is C. Time numbers are indicative: seven writers share one
8-core machine (R1, R2).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, written before any build)

### T3.16(a) host measurement route (`tools/compile-scale.ps1`, `tools/generate-scale.ps1`)

Mechanism found at `efbff990`: each round uses a fresh private store and key,
but the warmed host keeps content-keyed products in memory
(`LibraryCompilationMemo.obtainProduct`: `library-cache-hit`,
`executable-cache-hit`). Every round repeats one edit, so after round 0 an edit
is a memory hit: the Sprint 2 gate run `perf-s2/gate-s2/scale-host-50k` shows
`edit` r0 with `executable-cache-miss`, `executable-store-miss` and
`compile-consumer`, `sf-bind`, `sf-hir-lower`, `sf-mir-lower`, `llvm-emit` (32.3 s),
and `edit` r1 with only `executable-cache-hit` and `library-cache-hit` (0.56 s).
The host oracle `exeHits + exeMisses = 1` accepts that. A memory hit replays
request-work charges (`Query.ReplayWork`), not timing spans, so the compile spans
are a sound proof of real work. The `dependency-warm` oracle requires root
compile spans, which the host serves from memory, so bsum fails it.

Design:
1. **Per-round edits (one recipe, every route).** An edit's content is a pure
   function of (seed, round): `Get-EditTag $Round $Width` encodes
   `(Seed + Round) mod 26^Width` in lowercase letters, so rounds 0..20 are
   pairwise distinct for any width ≥ 1. The recipes keep their kind and size:
   - bsum private: the heading `"bytes"` becomes `"o" + tag(4)` (was `"octet"`);
     the runtime oracle expects that word, so the run proves which round's
     executable ran.
   - bsum/Weave public: `export func PerfPublicProbe<Tag>(): i32 { return 0; }`
     appended to Std.Kernel (a new Kernel interface each round).
   - Rift private: `"equal"` becomes `"s" + tag(3)`; Rift public:
     `ReadUpTo` becomes `ReadAtMost<Tag>` in Std.IO and its consumers.
   - Weave private: the separator `" "` becomes `tag(1) + " "` (was `", "`).
   - std (Kernel private, behaviour-preserving, interface unchanged): the
     PlanPadding comparison flip stays and its body gains a round constant,
     `padding = width - length + K - K;` with `K = 1 + (Seed + Round) mod 1000`,
     so the edited body itself differs semantically per round (a comment-only
     difference would be defeated by future body-level reuse, PERF-IDENTITY-001
     T4.10). Fallback if the run copy refuses it: a round comment, recorded.
   - Generated program (scale, Buk and Rust): `generate-scale.ps1` gains
     `-Edits <n>` and writes `edit/<k>/<path>` with leaf constant `+ d_k`, where
     `d_1 < d_2 < ...` are the first deltas whose totals differ from the base and
     from each other (deterministic skip); `scale.json` schema
     `buk.compile-scale-program.v2` lists `edits[]` (replacement, expected stdout,
     expected exit). Round r uses edit r (`-Edits = Repeat + 1`).
   - Program objects carry per-round variants (`privateFiles[r]`,
     `publicFiles[r]`, oracle words), `Set-ProgramSource -Round`, and the frozen
     inputs key `base` / `<state>-r<round>`; session edits read the round's
     variant directory.
2. **Host-aware oracle table.** `Get-ScenarioPremise` (one table, every route):
   `warm-process` = cold, dependency-warm, prepared (memory hits accepted;
   dependency-warm requires root compile spans only when the root executable
   missed); `unchanged` = warm, unchanged, missing-output (executable hit
   required, as today); `edit` = edit, private-edit, public-dependent,
   std-private-edit (must compile: root edits require no executable memory or
   store hit, one executable store miss and the root compile spans; the std edit
   requires exactly Kernel missing, `Assert-CacheSplit` as today, plus the
   dependency compile spans `sf-bind`, `sf-mir-lower`, `llvm-emit`). The checks
   move from `Measure-BukNative` into one function `Assert-ScenarioWork`.
3. **Edit identity proof.** Each edit sample records `editIdentity` (SHA-256
   over the round variant's changed files); after the rounds the run fails unless
   every (program, compiler, edit scenario) has pairwise distinct identities
   across all rounds including the warm-up. The route record (`host <pipe>` per
   sample, R56) and the discarded round 0 stay.
4. **Self-test** (`Test-HostEditRoute`, called by `Invoke-SelfTest`; kept apart
   from the pathology region DENSE edits): distinct per-round content and oracle
   words for every dogfood recipe and the generated program (with
   `-RepositoryRoot`), the premise table pinned as text, acceptance of memory hits
   for cold/dependency-warm/prepared, rejection of a memory-hit edit row
   (`executable-cache-hit` on `edit`, no compile spans on `private-edit`, Kernel
   memory hit on `std-private-edit`), and rejection of a repeated edit identity.
5. `harness-test -WithCompiler` (`Test-ScaleWorkloads`, the real 1k `-ViaHost`
   run) additionally asserts the edit row compiled and its identities differ
   between rounds 0 and 1.

Not mine: the `BUK_LLVM_VERIFY_EACH` entry of the recorded-environment list
(POLICY) and the pathology generator (DENSE).

### T3.16(b) SGC1 (`src/Buk.Client`)

Default (pending the coordinator's A/B ruling with `GO`): the one effective
environment of R47 splits in two. `ClientRoute.useServerGcUnlessSet` (which
mutated the client's own process environment before the snapshot) is deleted.
The request/one-shot environment is the client's environment less its control
variables; the host-start environment is that plus `DOTNET_gcServer=1` unless
the name is set (platform comparer), computed by one pure function
`ClientRoute.hostStartEnvironment` and passed explicitly to `HostLaunch.start`
(Windows: an explicit sorted UTF-16 block with `CREATE_UNICODE_ENVIRONMENT`;
Linux: `ProcessStartInfo.Environment` replaced by it, for the `setsid` and the
direct start). Receipt key: the compiler never reads `DOTNET_*` (no reference
under `src/` outside `Buk.Client`); the link receipt key hashes the request's
environment less `LINK`/`_LINK_` (`NativeBuild.linkerRequest`), and the
host-start-only variable never enters a request, so both routes still key
equally (one-time key change against Sprint 2, where both carried
`DOTNET_gcServer=1`: stale receipts miss once and relink). Tests:
`the host request and the one-shot child see the same environment` (no
`DOTNET_gcServer` unless preset), a new in-process test of
`hostStartEnvironment` (absent adds `1`, preset `0` kept, other names
untouched), and the real `HostLaunch` test (host `1`, one-shot fallback child
empty: fails before the change). `scale`: `Get-EffectiveGcMode` client =
workstation, host = server (host start, SGC1), direct = workstation; route
policy text. Docs: `compiler/incremental-compilation.md` client paragraph, file
headers, `status/compiler-architecture.json` client row; SGC1 decision-log row
with the coordinator's wording. If the ruling re-adopts, the client is unchanged
and only the record is written.

### T3.15 Linux lane

After T3.16: `linux-test -Slice native` and one run with
`-Filter "Slice=client|Category=CompileHost|Category=RequestInputs|Category=LinkReceipt|Category=StoreIndex|Category=LibraryCache|Category=PreparedStd"`
(one container build each; counts per filter from the TRX by trait), one at a
time, in the background, timed. On a failure: the same filter at `efbff990` in a
throwaway detached worktree `F:/Buk-worktrees/perf-s3-meas-exp` for the base
set; failures outside it fixed at their PERF-PRODUCTS-001 owner with a
regression, or a bug-slice stub. `bukc prepare` and `grants` in the container:
covered by `Category=PreparedStd` if those tests run them; otherwise QUESTION
(the lane issues a fixed grant list, `Invoke-LinuxLane`).

### Risks

- Per-round recipes change every route's fixtures (one recipe, greenfield);
  historical one-shot rows used "octet"/", "/"same": same kind and size, so the
  rows stay comparable; baseline-compiler pairing compares the same round's
  content.
- The 50k program's distinct deltas: generator throws only if no deltas exist
  (deterministic skip), checked at the parent for sizes 1000 and 50000, seed 1.
- Docker runs are heavy (container `build -Full`); one at a time.

## Completion matrix

| ID | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| A.1 | T3.16(a) per-round distinct private and public edits for bsum (and Rift, Weave) | open | | |
| A.2 | T3.16(a) per-round distinct edit for the generated 50k program (Buk and Rust) | open | | `generate-scale.ps1 -Edits` |
| A.3 | T3.16(a) per-round distinct Std.Kernel private edit for `std` | open | | |
| A.4 | Host-aware oracles: memory hits accepted for cold, dependency-warm, prepared | open | | |
| A.5 | Edit rows require real work; a memory-hit edit row fails the run | open | | |
| A.6 | Route record per sample and discarded warm-up round kept | open | | |
| A.7 | `-SelfTest` pins per-round distinct edits, the oracle table, memory-hit edit rejection | open | | |
| A.8 | Real run `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 2 -OrdinaryBuilds -SkipRust -ViaHost`: every edit row compiled, per-round edit identities distinct | open | | indicative (R2); gate rows 1a–1d are the coordinator's after landing |
| A.9 | `harness-test` and `harness-test -WithCompiler` (real 1k `-ViaHost`) | open | | |
| B.1 | SGC1 A/B outcome (coordinator ruling with GO) | open | | |
| B.2 | Client: host start keeps server GC; one-shot child and forwarded request do not | open | | default unless re-adopted |
| B.3 | Receipt key unaffected: `DOTNET_gcServer` is no compiler request input; verified in `BuildRequest`/link receipt key | open | | grep at `efbff990`: no `DOTNET_` read under `src/` outside `Buk.Client`; `NativeBuild.linkerRequest` hashes the request environment |
| B.4 | Client tests updated and new (`Slice=client`) | open | | |
| B.5 | `scale` GC labels (`Get-EffectiveGcMode`) and route policy | open | | |
| B.6 | SGC1 decision-log row, docs (`compiler/incremental-compilation.md`, architecture row) | open | | wording from the coordinator |
| C.1 | `linux-test -Slice native` | open | | after T3.16 (R14) |
| C.2 | Linux classes: `Slice=client`, `Category=CompileHost`, `RequestInputs`, `LinkReceipt`, `StoreIndex`, `LibraryCache`, `PreparedStd` | open | | counts per filter |
| C.3 | Base set at `efbff990` (only if C.1/C.2 fail) | open | | |
| C.4 | Fixes outside the base set at their owners with regressions, or bug-slice stubs | open | | |
| C.5 | `bukc prepare` and `grants` in the container | open | | |
| D.1 | `Slice=architecture` | open | | |
| D.2 | `check` | open | | |
| D.3 | Experiment worktrees removed; no host process left running | open | | |
