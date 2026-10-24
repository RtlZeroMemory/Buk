# BORROW-CLOSEOUT-002 C10b completion matrix (harness and evidence, part 2)

Writers C10b-1 (Claude) and C10b-2 (Muse, from `f0df0526f`), branch
`slice/borrow-closeout-002-c10b-001`, base `3cf422e1c`, MERGE-BASE integration `854a229e9`
(contains C10 part 1, `1a34f459a`). Head at READY: the matrix commit on `963d78160`
(CO-R123 `4239a441f`, bki control patch refresh `963d78160`). Rulings applied: CO-R15,
CO-R16(b), CO-R56, CO-R57, CO-R64 (extension point only), CO-R80 (GO; exits covered;
Production identity over exes, objects and LLVM text in both build modes; forged Disjoint
only if exact; SEM075 forms), CO-R90 (.bki section comparison), CO-R103, CO-R104, CO-R121,
CO-R123. No member review (CO-R57): this record is part of final review surface 3
(integration/harness). Probe and run paths below are under the worktree's ignored
`.buk/c10b/`; committed evidence records are in `members/c10b-evidence/`. Fresh final
evidence was re-executed by C10b-2 on `4239a441f`/`963d78160` (sequence `final5.ps1`, log
`final5.log`); the stop-killed earlier sequence's partial results were not reused.

| Item | Disposition | Owning change | Evidence |
| --- | --- | --- | --- |
| 1a OwnedArray initializer seeds (CO-R16 b) | done | `tools/generate-borrow-matrix.ps1` family `elemprovarray`: the `elemprov` shapes with an OwnedArray container whose initializer callback allocates each element (W picks the callback's and the array's allocators, U the exchange direction, X the context); C1's `u-oa-*` / `v-oa-*` probes | all 24 family cases under the oracle (`borrow-matrix.ps1 run`, in-process, `famrun/`): 24 `ok`; valid W=read/other accepted 42 (8) or SEM123 in loop contexts (8); unsafe W=write rejected SEM329 (4) / SEM123 (4); no wrong-code |
| 1b recorded soaks | done (C10b-1, `af86804de`; no rerun needed, CO-R121) | `fuzz -Target borrow-program -Seed 1 -Cases 500 -Seconds 5400`; `fuzz -Target bki-relation -Seed 1 -Cases 20000 -Seconds 1800` (budgets of the 2026-10-17 records) | both `clean`, findings []: `c10b-evidence/soak-borrow-program-fuzz-record.json` (500 completed), `c10b-evidence/soak-bki-relation-fuzz-record.json` (20000 completed) and `soak-bki-relation-genuine-twin.json` (genuine/exchange/reclaim twins, problems []) |
| 1c fuzz controls rerun | done (fresh, C10b-2) | `tests/fuzz/controls/controls.json`; bki patch refreshed at `963d78160` (context drifted with the FR1 merge; same admission removed at `BoundaryRelations.fs:460`) | all three controls in scope detected: `stack-copy-local` (record `control-stack-copy-local-20261024-095903`), `borrow-program-exclusive-write` (wrong-code at case 268; control matrix 91 wrong-code + 5 twin-mismatch at both job widths, production `ok 1257` at both), `bki-relation-boundary-admission` (admitted-invalid at case 0; production clean, twins problems []); records under `c10b-evidence/control-*-fuzz-record.json` |
| 2 stack-lifetime oracle | done | `LlvmStorage.poisonDeadFrames`, called by `LlvmModule.withModuleCore` after the pass pipeline in oracle builds only (`LlvmStorage.oracleEnabled`) | see "Stack-lifetime oracle" |
| 3 BKI253 extension | done (Disjoint: named reason) | `MirSummaryScheduler.capsuleFactArms` (result, retention, failure) + `capsuleContractProblem` | see "BKI253" |
| 4 FUZZ L2 Reclaimed | done (C10-1) | `FuzzBki.reclaimTwinWith`, `FuzzTests.ReclaimTwin` (also in the bki-relation soak) | passed in C10b-1's focused selection and re-exercised by the bki soak/controls above (`reclaimCounts` in the records; genuine native+oracle runs) |
| 5 `fails A \| B [noalloc]` (SEM075) | done | `Syntax.liftFailureSetEffects` (declarations and callable types) | see "Failure-set effect lists" |
| 6 package-dir census cases | done | `tools/borrow-matrix.ps1` `Get-CaseLibraryPackages` | see "Census package cases" |
| 7 blame-hang timeouts (CO-R103, CO-R123) | done | `tools/buk.ps1` `Get-TestHangTimeout` | see "Hang timeouts" |

## Stack-lifetime oracle (item 2; the T5.6 named limit "heap-only oracle")

Invariant: in an oracle build every stack slot that survives optimization and whose address
escapes its in-place uses holds 0xDB from the moment its frame dies. A dangling stack view
needs an escaped address (CO-R121), so escaping slots are exactly the reachable set; a slot
only loaded and stored in place cannot be read after its frame dies. Mechanism: after the
pass pipeline, for every defined function, a volatile `llvm.memset` of each escaping
entry-block alloca without lifetime markers before every `ret`, and of each escaping object
at every `llvm.lifetime.end` (the inliner's marker for an inlined callee's slots; such a
slot is not poisoned again at `ret`, which would extend its live range). The markers stay
(CO-R104), so stack colouring and Production frame sizes stay. History: a first version
removed the markers and poisoned every slot; the oracle corpus slice then overflowed
`run/recursive-storage/derive-mutual-depth-800.buk` (0xC00000FD; it passes 890 levels on
the 1 MiB main thread in Production); keeping the markers alone still overflowed, and an
`llvm-objdump` frame comparison (`frames.py`) showed the fills themselves growing frames
by 8-16 bytes (up to 128) per function; poisoning only escaping slots, marked slots only
at their lifetime end, runs it 42 again in both profiles. Exits covered (CO-R80): every
function exit the backend emits is a `ret` (success and typed-failure returns alike; async
step functions and thunks return through `ret`); traps and process exits end with
`unreachable` after a call that does not return, so no frame outlives them; the backend
emits no unwind paths (no invoke/landingpad/cleanuppad). Named limits: a stack slot the
code generator reuses after a lifetime end may overwrite its poison, and a dangling read
is then detected only if the reused value diverges; a view of a block-scoped local read
later in the same, not inlined, function is not poisoned (no scope-end marker exists
before inlining) — intra-frame stale reads are not oracle-detected and need discriminating
value witnesses (CO-R135/CO-R144); a read is detected only by value divergence (no
violation line), as for the heap oracle.

- Production byte identity (fresh on `4239a441f`; `identity.ps1`, `compare.py`,
  `bki_sections.py`; `id-base5` vs `id-new5`): the pre-change compiler (a copy of the
  MERGE-BASE build) against the candidate, 35 corpus run cases (`cases.txt`: the BP-R248
  witnesses, async/runtime, closures, threads, scratch, failure, two-module packages) x
  profiles {default, baseline}: 70/70 executables, 704/704 objects and 70/70 rendered
  LLVM modules byte-equal. The 186 `.bki` files differ only in the `manifest` section and
  the archive header's section hashes; every payload section (declarations, relations,
  generics, conformances, modules, opaque, fixed, type, targets, native) is
  byte-identical: the signing authority is per run, not a determinism defect (CO-R90,
  CO-R103).
- Seeded defect (control `stack-copy-local`, `tests/fuzz/controls/stack-copy-local.patch`:
  the BP-R248 repair and its root cause reverted): detected fresh on `4239a441f`
  (`c10b-evidence/control-stack-copy-local-fuzz-record.json`). Witness table
  (`wit-control5-*`, `wit-candidate5-*`): the no-clobber probe and the three committed
  witnesses exit under the control image natively 42 / 31 / 7 / 7 and under the oracle
  -606348325 (0xDBDBDBDB) / 31 / 31 / 31; the candidate exits 42 for all four in both
  modes, no oracle violation.
- Quiet on the corpus: `test -Filter "Category=Corpus&DisplayName~run/"` under
  `BUK_VERIFY=shadow-assert` (every corpus case builds under the runtime oracle):
  2804/2804 passed. TRX `.buk/test-results/b35154b46b3545de8206e76c8077a259/`
  (counted with `trx-summary`: tests=2804, Passed 2804).
- Production test: `RuntimeOracleTests` "StackLifetime oracle poisons dead frames and
  exposes the control image's dangling stack span" (oracle text has the 0xDB memset;
  Production text has none; both modes run 42 without a violation; under
  `BUK_ORACLE_CONTROL_EXPECTED=1` the oracle exit must differ from 42). Passed fresh in
  TRX `.buk/test-results/cc1e12ead5ab4f75858d8c07f3e3f6de/` (with the 3
  DisjointTrustBoundaryTests, 4/4).

## BKI253 (item 3)

Invariant: one reading of an imported capsule template's shipped body must be covered,
kind by kind, by its published contract. `capsuleFactArms` is the single extension point
(CO-R64: C6's TakeRetention arm goes there): `result` (as before), `retention`
(`backed_by(<Change input>, ...)`), `failure` (FR1 inner relations, compared only with
published failure facts, BP-R244a). Forged `Disjoint`: not re-derivable exactly (inference
never produces a Disjoint; only the borrow solve authenticates one through distinct
exclusive loans), so it stays with MIR061 (`BorrowExports.authenticateReturn`) at the
consumer's verification of the capsule body; recorded in `compiler/trusted-base.md`.
Regressions (fail before, C10b-1): `CapsuleContractTrustTests` "a re-signed capsule
contract that drops a non-result fact fails closed while its twin runs": retention cell
consumer/violation SEM351/SEM351 -> BKI253/BKI253, failure cell SEM358/SEM202 ->
BKI253/BKI253; the genuine twins still run 42 natively and in an oracle build, their
violations stay SEM202; the result-fact cells unchanged. Passed fresh on `963d78160`
(TRX `.buk/test-results/c440439c78464bf49f23a611c22c634c/`, CapsuleContractTrustTests
4/4, shadow-assert).

## Failure-set effect lists (item 5)

`fails A | B [noalloc]` parsed the effect list as type arguments of the set's last member
(SEM075). `Syntax.liftFailureSetEffects` splits an effect-only list off the last member,
in declarations and in callable types, exactly as after a single failure type. Pins (all
fail on the pre-change compiler with SEM075, `pins-base/`):
`run/failure-set-effects/effect-list-after-failure-set.buk` (functions and a callable
type alias, `fails A [noalloc]` and `fails A | B [noalloc]`, 42);
`fail/failure-set-effects/effect-list-after-failure-set-enforced.buk` (the list is
enforced: SEM309); `fail/failure-set-effects/malformed-effect-list-after-failure-set.buk`
(a list that is not all effects stays type arguments: SEM075, unchanged).

## Census package cases (item 6)

A package-directory case's manifest declares no dependencies; the runner appends its
entry header's `deps`. `Get-CaseLibraryPackages` now gives it that closure (a manifest
with its own `[dependencies]` or target sources still falls back to the whole tree).
Evidence: `BorrowBaselineLedgerTests` "case pins change only with their own Std closure"
extended with a two-module package case (closure [Std.Kernel, Std.Memory]; a Std.Memory
edit moves its pin, a Std.IO edit does not).

## Hang timeouts (item 7; CO-R103, CO-R123)

One owner, `tools/buk.ps1` `Get-TestHangTimeout`: an ordinary run keeps 20m; a fuzz soak
gets max(20m, its seconds budget + 10m) (CO-R103; the bki twin phase took ~19 min of the
old fixed 20m on a quiet machine); a selection that may include a long-running category
gets that category's minutes (CO-R123: `$script:LongRunningTestCategories`,
BorrowMatrixSample = 90m — its shards are single tests that ran 34-35 min under load).
A selection "may include" a category when it is a full suite, has no filter, names the
category, or is negated (`!=`/`!~`); a soak budget still wins above the category floor.
`Invoke-Tests` computes its default from its filter and `-FullSuite`, so every profile
step is covered; `Invoke-FuzzTests` passes its filter with the soak budget (image route
included). Self-tests: `Test-FuzzCommand` cases for both rules, and the
`Test-TestEvidenceFixture` stub refuses any run whose `--blame-hang-timeout` is not the
owner's value for its filter, exercised with a `Category=BorrowMatrixSample` run.

Seeded-defect method (the pattern C12 reuses; scripts under the worktree's `.buk/c10b/`):
re-introduce the defect with a scripted exact edit, observe the guard fail, revert with
the inverse edit, observe the pass; never reuse a partial run. CO-R123 (fresh, C10b-2):
`harness-test` PASS (`ht2.log`); seeded (`seed-hang2.py seed`: `Invoke-Tests` default back
to fixed 20m) -> FAIL "test run without its hang timeout: ... --blame-hang-timeout 20m
--filter Category=BorrowMatrixSample" (`ht-seeded2.log`); reverted -> PASS (`ht3.log`).
CO-R103 (C10b-1): seeded (Invoke-FuzzTests not passing the soak timeout) -> FAIL "a 1800 s
soak ran with hang timeout , not 40m" (`ht-seeded.log`); reverted -> PASS (`ht.log`).
Stack oracle: the `stack-copy-local` control patch above. BKI253: the re-signed capsule
twins above (fail before with the consumer diagnostics). `pwsh ./tools/buk.ps1 check` PASS
on `963d78160` (`check5.log`).

## Focused evidence (BUK_VERIFY=shadow-assert)

C10b-1 selection (TRX `.buk/test-results/1c5e6fbcb2fb4faea70c96cbd4dc6d49/`): 459 executed,
401 passed, 58 failed, all attributed, none in my owners' behaviour:
- 31 BorrowBaselineLedgerTests: "method input drift" of census test-method pins whose files
  this branch edits (`TrustBoundaryTests.fs`, `RuntimeOracleTests.fs`; whole-file
  `sourceSha256` pins): CO-INT's `integration-census-repin.py` re-pins them after the merge.
- 27 ImportFactsTests T2.1 (24 corpus, 3 dogfood): `Buk.Std.Kernel.bki#payload` differs
  from the t2-1 golden; the Kernel payload sections are byte-identical between the
  pre-change and the candidate compiler (above), so the golden drift predates this branch
  (MERGE-BASE): CO-INT's golden re-key.
Fresh targeted runs on `963d78160` (C10b-2): CapsuleContractTrustTests 4/4 and
StackLifetime + DisjointTrustBoundaryTests 4/4 (TRXs above); oracle corpus run slice
2804/2804 (TRX above).

## Records for CO-INT
- Census rows: `residual/bki253-extension-non-result-facts`: retention and FR1 failure
  facts REPAIRED (BKI253 arms; cells above); Disjoint carried with the named reason
  (MIR061 at the consumer; not re-derivable). T5.6 named limit "heap-only oracle":
  replaced by the stack-lifetime oracle with the limits above. Package-directory corpus
  cases get closure keys: their `inputSha256` changes at the next census projection
  (observations stay admitted through `wholeInputSha256`).
- Re-pin after merge: the test-method pins of `TrustBoundaryTests.fs` and
  `RuntimeOracleTests.fs`.
- Qualification record line 53 (FN7 residual) still says BKI253 covers result facts only.
- `fuzz -Control` under Git Bash: put `C:\Windows\System32` first in PATH (`/usr/bin/tar`
  parses `F:` as a host).
