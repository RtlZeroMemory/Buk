# Borrow checker conformance re-review

> **Copied into the repository by BORROW-RE-REVIEW-001 (28 September 2026).**
> This is GPT Astra's cross-model re-review, reproduced as written except for
> its links. Astra's evidence (programs, caches, logs, `reproduce.ps1`,
> `sourcefree-check.fsx`) was local to the reviewing machine, under
> `F:/Buk-worktrees/re-review-astra-scratch/astra-20260928-091301/`, written
> here as `astra-scratch/`; it may not exist on another machine. The key
> programs were copied into
> [borrow-re-review-2026-09-astra-probes/](borrow-re-review-2026-09-astra-probes/)
> (see its README) and the links point there; links to the review worktree's
> repository files are written as plain repository paths. The findings are
> merged with the Claude re-review in
> [borrow-re-review-2026-09-consolidated.md](borrow-re-review-2026-09-consolidated.md).


Reviewed 2026-09-28 at **4a212765e2e0821df50db4f2a8bf9ea2562e6070** in a review worktree (`re-review-astra`). The requested worktree already existed, was clean, and matched origin/main. The harness returned **BUILD reuse**. Compiler assembly digest: **ef2ed9ccf96fee71a72b1831b7e1a46f2487d8d5671fdb2ee8d83fd6477663e3**.

**Most useful new finding: C01.** An unannotated interface default that forwards a borrowed result rejects with SEM356, even when unused. Its annotated counterpart runs to 42. A01 reproduces known WC-10 with a smaller scalar/closure example. B01 expands known IE-04 beyond arrays and identifies the concrete-only Copy check involved. C03 is an additional diagnostic-advice problem; C02 extends the known missing-origin family. No new wrong-code root cause is claimed.

Repository source, tests, ledgers and decisions were not modified. All programs, caches and logs are in the external evidence directory (local evidence directory `astra-scratch/`, not in the repository).

## 1. Differences

The table is ordered A, B, C. Every linked reproducer was compiled. Short programs and controls follow it.

From the review worktree:

~~~powershell
$S = '<astra-scratch>'   # local: F:/Buk-worktrees/re-review-astra-scratch/astra-20260928-091301
$C = '<review worktree>/src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc.exe'
$env:BUK_CACHE_DIR = "$S/repro/cache"
$env:BUK_CACHE_KEY_DIR = "$S/repro/keys"
~~~

reproduce.ps1 (local evidence, not in the repository: `astra-scratch/reproduce.ps1`) recreates the A01/B01/C01 manifests, grants scratch dependencies, runs both emit and build, and executes accepted output. Its results (local evidence, not in the repository: `astra-scratch/repro/results.json`) retain all exit codes.

| ID / status | Minimal program | Command | Observed and expected | Likely file / function | Suggestion |
| --- | --- | --- | --- | --- | --- |
| **A01, P1 — known WC-10**, smaller reproducer | [Inline Change closure beside a live Look closure](borrow-re-review-2026-09-astra-probes/a01-inline-change-closure-beside-look-closure.buk) | & $C emit mir "$S/repro/A01/buk.toml"; & $C build "$S/repro/A01/buk.toml" --out "$S/repro/A01/out"; & "$S/repro/A01/out/repro.exe" | Emit 0, build 0, **native exit 7**. Expected SEM202: the Change capture conflicts with the live Look capture. Storing the writer first rejects. | BorrowAccesses.addCallAccesses (`src/Buk.Mir/BorrowAccesses.fs:842`), BorrowIssue.issueCaptureDependencies (`src/Buk.Mir/BorrowIssue.fs:867`) | Apply argument closure capture accesses against loans already live outside the call. |
| **B01, P2 — expands IE-04**, same likely Copy-bound defect | [Generic record field overwrite](borrow-re-review-2026-09-astra-probes/b01-generic-copy-bound-field-overwrite.buk) | & $C emit mir "$S/repro/B01/buk.toml"; & $C build "$S/repro/B01/buk.toml" --out "$S/repro/B01/out" | Both exit **5: MIR057 invalid field store**. Expected acceptance and exit 42. Concrete setter exits 42; a valid generic Span setter also hits MIR057. | MirFlowVerification.verifyFunction / retirable (`src/Buk.Mir/MirFlowVerification.fs:618`), MirFacts.summaryDispositionCopy (`src/Buk.Mir/MirFacts.fs:1177`) | Use the body's actual Copy evidence for overwrite retirement, rather than the concrete-only Take-failure predicate. |
| **C01, P2 — new false rejection** | [Unused borrowing default method](borrow-re-review-2026-09-astra-probes/c01-unannotated-default-forwards-borrow.buk) | & $C emit mir "$S/repro/C01/buk.toml"; & $C build "$S/repro/C01/buk.toml" --out "$S/repro/C01/out" | Both exit 1, **SEM356 at 4:48**, naming Again. Expected acceptance and exit 42. Used/unused forms reject; explicit relations and a direct-slot control both run to 42. | DeclarationCompletion, interface relation completion (`src/Buk.Semantics/Binding/DeclarationCompletion.fs:2312`), MirSummaryScheduler.refinementViolations / defaults (`src/Buk.Mir/MirSummaryScheduler.fs:1504`) | Give the default slot its inferred/completed result contract before checking its body against that slot. |
| **C02, P3 — additional SEM125 case in known DQ-07/DQ-15 origin family** | [Source-free consumer](borrow-re-review-2026-09-astra-probes/c02-token-twice-source-free/main.buk), [compiled library](borrow-re-review-2026-09-astra-probes/c02-token-twice-source-free/lib.buk) | dotnet fsi "$S/sourcefree-check.fsx" | Correct SEM125, but **Range Start=0, Length=0**, “conflicting call authority in a closure.” The target is named Lib.Forward. Expected an identified template or consumer-instantiation location/name. | MirSourceDiagnostics.ruleDiagnosticsWith (`src/Buk.Compiler/MirSourceDiagnostics.fs:242`), imported template origin propagation through MirMaterialization | Carry template identity and instantiation origin instead of reporting an unnamed closure at offset zero. |
| **C03, P3 — new diagnostic-advice finding** | [Created view](borrow-re-review-2026-09-astra-probes/c03-p23-created-argument.buk), [suggested let-bound rewrite](borrow-re-review-2026-09-astra-probes/c03-p22-carried-argument.buk) | Completed targeted-2 command below | Both correctly reject SEM125. Both advise evaluating an argument in a separate statement. The second program already does that, with the same persistent overlap. Expected advice to end the loan or use disjoint backing. | MirSourceDiagnostics, ArgumentBorrowConflict (`src/Buk.Compiler/MirSourceDiagnostics.fs:273`), BorrowArguments facts | Offer hoisting only when it actually ends a transient access. |
| **C04, P3 — known FR-03 / DQ-07** | [StringMap containing a shared view](borrow-re-review-2026-09-astra-probes/c04-p51-stringmap-failure-payload.buk) | pwsh ./tools/borrow-matrix.ps1 run -Path "$S/probes" -Filter 'p51-' -Jobs 1 -Output "$S/map-min-final" | **SEM351 at 1:1**, “a borrowed value in a closure escapes…”. Expected acceptance: the array outlives insertion, lookup and map destruction. Successful insertion should yield 42. | BorrowExports.authenticateFailure (`src/Buk.Mir/BorrowExports.fs:735`), failure-payload relations | Preserve transferred dependencies in failure payload contracts instead of treating every such payload as an escape. |

C03 was compiled by this completed batch:

~~~powershell
pwsh ./tools/borrow-matrix.ps1 run -Path "$S/probes" -Filter 'p(09|1[0-37]|[23][0-9])-' -Jobs 1 -Output "$S/targeted-2"
~~~

For matrix reruns, choose a new output directory to preserve these logs.

### A01: closure spelling changes admission

~~~buk
module Main;
func Run(func change f()) { f(); }
export func Main(): i32 {
    var x = 42;
    let read: func(): i32 = || x;
    Run(|| { x = 7; });
    return read();
}
~~~

Native exit is **7**: the forbidden mutation is observable. The expected result is compile-time rejection, not a runtime snapshot of x. A Look capture is not a Copy capture.

[The compiled stored-writer twin](borrow-re-review-2026-09-astra-probes/a01-p42-bound-capture-control.buk) replaces the inline argument with:

~~~buk
var write: func change() = || { x = 7; };
Run(change write);
~~~

It rejects with SEM202. The same mismatch occurs with a span rather than a Look closure: [p09](borrow-re-review-2026-09-astra-probes/a01-p09-closure-literal-live-view.buk) exits 7; [p10](borrow-re-review-2026-09-astra-probes/a01-p10-closure-stored-control.buk) rejects.

BA2 requires captures to carry loans independent of spelling; BA9.10 disallows mutation of a live Look capture. Argument-pair checking alone cannot fix A01: Run has only one explicit argument, and the conflicting loan predates the call.

Evidence: direct logs (local evidence, not in the repository: `astra-scratch/repro/A01/`), minimal run (local evidence, not in the repository: `astra-scratch/minimal/results.json`), span run (local evidence, not in the repository: `astra-scratch/targeted-2/results.json`).

### B01: a Copy-bounded overwrite reaches an invariant

~~~buk
module Main;
struct H[T] { V: T; }
func Save[T](change h: H[T], v: T) requires T: Copy { h.V = v; }
export func Main(): i32 {
    var h = H[i32] { V: 0 };
    Save(change h, 42);
    return h.V;
}
~~~

The concrete [p43 control](borrow-re-review-2026-09-astra-probes/b01-p43-field-concrete-control.buk) exits 42. The [fixed-array form p36](borrow-re-review-2026-09-astra-probes/b01-p36-generic-element-store.buk), already covered by IE-04, also gives MIR057. [p44](borrow-re-review-2026-09-astra-probes/b01-p44-safe-generic-retention.buk) stores a Span while keeping its source alive and gives the same invariant. The two-package scalar setter (local evidence, not in the repository: `astra-scratch/sourcefree/sf05-scalar-field/`) fails too.

The source chain supports a common cause: verifyFunction defines dispositionCopy through summaryDispositionCopy; that helper deliberately uses **CopyBounds.concrete**; retirable uses it; MirStoreField rejects an overwrite when retirable fails. This drops the template's T: Copy proof. The recommendation is to separate the overwrite's contextual proof from the Take-failure summary policy, not weaken verification globally.

**Test-adequacy consequence:** the negative generic-retention probe p11 reports its intended SEM202 before this invariant is encountered. Removing the caller's conflicting write gives p44's MIR057. Both positive stores and negative retention cases are necessary; the negative test alone gives misleading confidence.

Evidence: direct failure (local evidence, not in the repository: `astra-scratch/repro/B01/mir.stderr.txt`), field-store results (local evidence, not in the repository: `astra-scratch/field-store-final/results.json`), p44 result (local evidence, not in the repository: `astra-scratch/minimal/results.json`).

### C01: the default body is compared with an uncompleted slot

~~~buk
module Main;
interface Lending {
    func Get(self): Span[i32];
    func Again(self): Span[i32] { return self.Get(); }
}
export func Main(): i32 { return 42; }
~~~

This is p50, reformatted; [the exact compiled source](borrow-re-review-2026-09-astra-probes/c01-unannotated-default-forwards-borrow.buk) puts the two methods on one line. It rejects without any implementer or call. [p47](borrow-re-review-2026-09-astra-probes/c01-p47-default-min.buk) supplies an array-backed implementer and calls Again; it also rejects. [p48](borrow-re-review-2026-09-astra-probes/c01-p48-default-explicit-control.buk) adds explicit .SharedFrom(self) relations and exits 42. [p49](borrow-re-review-2026-09-astra-probes/c01-p49-slot-control.buk) removes Again and calls Get directly; it exits 42.

The borrowing specification (`language/borrowing.md:110`) requires reducible body-bearing summaries to be inferred and forbids treating missing borrowed-result facts as independence. The solver's slot-adoption rule (`compiler/borrow-solver.md:521`) explicitly includes default bodies. DeclarationCompletion only applies EL1 completion when syntax.DeclarationOnly is true. The default's slot stays empty while its separate body acquires a shared result relation; the scheduler compares that body with the empty slot. An annotation supplies the missing relation.

This is distinct from the ledger's generic-default HIR051 effect issue and from generic .Forwarded MIR027. I found no matching program-level item in the supplied backlog/fix-round list. Repair completion/publication while retaining the refinement check.

Evidence: default controls (local evidence, not in the repository: `astra-scratch/defaults/results.json`), exact diagnostic (local evidence, not in the repository: `astra-scratch/repro/C01/mir.stderr.txt`).

### C02 and C03: correct rejections with misleading diagnostics

The source-free test instantiates this declaration with MutableSpan[u8]:

~~~buk
export func Forward[T](x: T, f: func(a: T, b: T): i32): i32 {
    return f(x, x);
}
~~~

The [complete consumer](borrow-re-review-2026-09-astra-probes/c02-token-twice-source-free/main.buk) and [compiled library](borrow-re-review-2026-09-astra-probes/c02-token-twice-source-free/lib.buk) are retained. The library also contains the recursive-return and sequencing controls.

The driver builds the producer in-process, **hides its library source**, and supplies only package identities and .bki paths to Service.compilePublishedSourceFree. It restores the source afterward. The verified log (local evidence, not in the repository: `astra-scratch/sourcefree-verified.log`) records that the library source is absent, the zero-range SEM125, the recursive SEM202, and the accepted sequencing consumer's **native exit 42**. Same-process publication is needed because local projection signing authority is process-scoped.

For C03, the two compiled Main bodies are:

~~~buk
// p23
var a = [42];
return F(a.AsSpan(), change a);

// p22: the suggested rewrite
var a = [42];
let r = a.AsSpan();
return F(r, change a);
~~~

F takes Span[i32] and Change [i32; 1], writes a[0], then reads the span. Both calls must reject. Moving construction to a previous statement leaves the loan live and cannot repair this overlap. The issue is the unconditional advice, not SEM125 or admission.

### C04: safe retention blocked by failure relations

~~~buk
module Main;
import Std.Kernel.{Rejected};
import Std.Memory.Collections.{StringMap};
import Std.Memory.Text.{String};
func Ignore() { }
func First(s: Span[u8]): u8 {
    return match s.GetChecked(0) { .None => 0, .Some(v) => v, };
}
export func Main(in storage: Allocator): i32 {
    let a: [u8; 1] = [42];
    var m = StringMap[Span[u8]].Create(1) catch { _ => trap, };
    m.Add(String.ToOwned("k") catch { _ => trap, }, a.AsSpan())
        catch { _ => Ignore(), };
    let n: u8 = match m.Get("k") { .None => 0, .Some(s) => First(s), };
    return i32.From(n);
}
~~~

This is compiled p51 with formatting expanded. It never changes or destroys the backing while the map can use it. Allocation failure is a separate explicit path. No native result was obtained because SEM351 prevents building. The backlog already identifies the missing failure relation slot.

## 2. Decisions

“Matches” means the current specifications **including BA1–BA9**. Policy costs below are not automatically compiler conformance defects. Every concrete example referenced was compiled.

| # | Judgment and alignment | Ordinary-program cost and executed example |
| --- | --- | --- |
| **1** | **Agree, with a precision cost.** BA9.17 and S1b explicitly choose mode-based summaries, superseding D1's transitive P5 plan. Contracts should not change merely because a private callee becomes more precise. Reading an already published callee access ceiling could also preserve contract stability and remains a useful improvement. | p20 (local evidence, not in the repository: `astra-scratch/probes/p20-access-direct.buk`) borrows h.A, calls Bump which changes only h.N, and exits 42. p21 (local evidence, not in the repository: `astra-scratch/probes/p21-access-forward.buk`) puts that same call behind Forward(change self) and rejects SEM202. This is the known PP-05 tradeoff. |
| **2** | **Agree as an implementation choice**, provided final relations still govern loans. S1a documents conservative argument passing while a local body's relations are unavailable, with snapshots preserving evaluation order. It must not let returned backing outlive a computed argument. | p01 (local evidence, not in the repository: `astra-scratch/probes/p01-sequence-direct.buk`) and p02 (local evidence, not in the repository: `astra-scratch/probes/p02-sequence-closure.buk`) snapshot a Copy array before a later direct/closure mutation and exit 42. p03 (local evidence, not in the repository: `astra-scratch/probes/p03-sequence-reverse.buk`) mutates first and exits 7. The .bki-only sequencing case exits 42. No extra rejection in these controls. |
| **3** | **Agree.** BA2 and BA9.1 make one call's conflicting authorities SEM125 regardless of whether the argument already carries its loan. Syntax should not change this classification. | p22/p23 both give SEM125; generic token-twice p14 also gives SEM125. This changes the diagnostic category, not the validity of a conflicting call. C03 concerns its advice. |
| **4** | **Agree with all-mode rejection; qualify “immutable pattern bindings.”** OD2b/BA9.5 make Look of a directly held token an exclusive loan. A shared downgrade cannot provide that authority just because a particular function only reads. Immutable **non-token holders** are shared; owned tokens moved out by consuming patterns are not automatically downgraded. | p07 (local evidence, not in the repository: `astra-scratch/probes/p07-read-downgraded-token.buk`) rejects Count(h.M) for a let holder, even though Count only reads. p08 (local evidence, not in the repository: `astra-scratch/probes/p08-read-downgraded-direct.buk`) directly reads h.M.Count() and exits 4. Prefer a Span-taking observer for forwarded read access. p52 (local evidence, not in the repository: `astra-scratch/probes/p52-look-token-write.buk`) confirms that a directly held Look token can write through GetMutChecked. |
| **5** | **Disagree as an unconditional permanent rule; it matches BA9.6 today.** Moving a token descriptor need not move its referent. Correctly transferring all restrictions could permit some moves without allowing a conflicting write. That needs an explicit semantic change and complete dependency transfer, not removal of the current move check. | [p16](borrow-re-review-2026-09-astra-probes/d5-p16-let-token-move.buk) takes r = m.AsSpan(), moves m into an otherwise unused n, then only reads r. SEM202 rejects even this physically harmless case. This is a precision proposal, not a current-spec violation. |
| **6** | **Disagree with whole-holder capture as the final granularity; accept the current conservative rule.** Current free-variable inference discovers h for h.M. Field-sensitive capture would avoid unnecessary conflicts without hidden copying, but must be specified consistently; ordinary place sensitivity alone does not promise field capture. | [p04](borrow-re-review-2026-09-astra-probes/d6-p04-capture-whole-holder.buk) captures h.M, changes disjoint h.N, then invokes the closure; SEM202 rejects. This follows the current capture rule. |
| **7** | **Agree.** BA8 infers retention for bodies and gives bodyless slots/callable types no unstated retention. Implementations must be checked against that ceiling. This prevents an ordinary I/O sink from retaining a buffer merely because its type could do so. | Concrete Save rejects later mutation (p12). An unstated callable conversion of Save rejects SEM359 (p25); an unstated interface implementation rejects SEM356 (p34). Retaining APIs need an explicit contract. B01 blocks positive generic field-store coverage; p11's negative result alone is insufficient. |
| **8** | **Agree, with the explicit-Take distinction.** BA1/BA9.13 preserve the computed value's dependencies without treating consumption of a view as consumption of its backing. A **non-retiring** Copy Take is a read; explicit take x still retires x under ownership.md. | p24 (local evidence, not in the repository: `astra-scratch/probes/p24-take-inline-view.buk`) consumes a fresh shared view beside another live shared view and exits 42. p28 (local evidence, not in the repository: `astra-scratch/probes/p28-take-copy.buk`) passes a bare i32 to Take and returns it afterward, exit 42. p29 (local evidence, not in the repository: `astra-scratch/probes/p29-generic-view-return.buk`) confirms a generic view transfer retains its loan. |
| **9** | **Agree.** Callables and BA9.10 require Look to borrow; only explicit copy requests snapshot semantics. Inferring Copy to make sequencing or escape work would change meaning silently. | p06 (local evidence, not in the repository: `astra-scratch/probes/p06-look-capture.buk`) rejects mutation before a Look closure's later call. p05 (local evidence, not in the repository: `astra-scratch/probes/p05-copy-capture.buk`) explicitly copies, permits mutation, and exits 42. p26 (local evidence, not in the repository: `astra-scratch/probes/p26-copy-capture-view.buk`) shows that copied spans still carry backing loans. |
| **10** | **Agree with the transitive obligation; a usable disposal route matters.** Ownership.md distinguishes MustDrop from StorageReclaim. An owner cannot erase its payload's semantic obligation. Shared creation needs a valid cleanup policy, not just backing reclamation. | p27 (local evidence, not in the repository: `astra-scratch/probes/p27-mustdrop-box.buk`) correctly rejects a plain let Box[H] with SEM166. Resource-owning Box use remains difficult until BOX-TAKE-PAYLOAD-001 supplies disposal. Generic Box/Shared obligation bypass WC-09 and broader SEM165 cases were not re-run here. |

The proposed relaxations in 5 and 6 are design judgments only. No decision-log changes were made.

## 3. Areas tested with no difference found

These are bounded observations, not clearance for the component.

| Area | Executed result |
| --- | --- |
| Copy sequencing/local-body passing | p01–p03: native exits 42, 42, 7; .bki-only counterpart 42. |
| Look/copy captures | p05/p06/p26 behave as specified. p18/p19 both reject overlapping token captures at one call. A01 is the separate live-external-loan hole. |
| OD2b | p07/p08 distinguish downgraded forwarding from a direct read; p30 rejects transfer from a Look holder with SEM207; p52 directly writes through a Look token and exits 7. |
| One-call authority | p14 and p22/p23 consistently reject SEM125. Actual source-free token-twice also rejects, with C02's diagnostic defect. |
| Concrete/recursive retention | p12 and p37 reject later changes to retained backing. p25/p34 enforce unstated callable/interface retention limits. B01 limits the generic positive claim. |
| Recursive result relations | p13's mutually recursive functions preserve the returned shared span's loan. The actual .bki-only equivalent also rejects a later source write. |
| Indices and split backing | p31/p32 reject non-affine indexed reads beside an exclusive token; p38 rejects a write to split backing; p39 rejects changing the original borrowed element after the index variable changes. |
| Defer | Corrected p17 rejects a deferred use of a Look write token while its shared view remains live after the defer's block. |
| Box/Shared/Weak/List | q01–q04 reject source mutation through Box return transfer, Shared return transfer, Weak/closure capture and List retention. q05 ends the List/view use before mutation and exits 42. |
| Await | q07 uses an awaited view before changing its source and exits 42; q11 moves the change before the use and rejects SEM202. |
| Scope/join | q08's Thread Scope outer-span capture exits 42; q09's Runtime child Join and Scope Finish also exit 42. These positives do not prove all before-join conflicts. |
| Forwarded relation | q10's concrete Iterator conformance forwards Next's inferred item relation and iterates to exit 42. Generic .Forwarded is not covered. |
| Interface lending | p49's bodyless Get slot runs to 42; p48's explicitly related default runs to 42. Omitting the default relation is C01. |

Evidence: targeted-1 (local evidence, not in the repository: `astra-scratch/targeted-1/results.json`), targeted-2 (local evidence, not in the repository: `astra-scratch/targeted-2/results.json`), targeted-3 (local evidence, not in the repository: `astra-scratch/targeted-3/results.json`), closure pairs (local evidence, not in the repository: `astra-scratch/closures/results.json`), boundary run (local evidence, not in the repository: `astra-scratch/boundaries-run/results.json`), default controls (local evidence, not in the repository: `astra-scratch/defaults/results.json`), Look-token positive (local evidence, not in the repository: `astra-scratch/look-token-positive/results.json`), source-free log (local evidence, not in the repository: `astra-scratch/sourcefree-verified.log`).

Earlier drafting attempts remain in their run logs. p15 used unsupported syntax, p33 requested Copy of a non-Copy callable, and the first p51 called a method directly on a View of a span. These are not borrow-checker findings. Corrected examples were recompiled.

## 4. Anything not checked

- The generated **pairs + twins** run contained 763 cases. It was stopped after **28 completed outcomes** to focus on targeted testing. It is not a passing matrix run. **Triples + twins, the full corpus and the full suite were not run.**
- **Additional harness gap:** the matrix calls main/lib directories “source-free,” but New-CasePackage (`tools/borrow-matrix.ps1:301`) writes an ordinary source-path dependency and Invoke-MatrixCaseSteps (`tools/borrow-matrix.ps1:390`) builds that graph. It does not remove/hide producer source or call the published-only API. Thus the five completed two-package cases do not alone establish .bki-only behavior. The three separate API consumers provide the genuine source-free evidence above. I found no explicit counterpart to this gap in the supplied backlog.
- The source-free generic-retention positive could not reach consumer compilation: publishing its generic setter already hits B01. An initial cross-process projection read hit BKI404 signing-authority mismatch; the final driver follows the repository's same-process publication/read pattern and succeeds. That setup failure is not a borrow defect.
- No forged-projection campaign, recursive-budget exhaustion, arbitrary native-only producer verification, systematic cold/warm comparison or multi-target run was performed.
- Scope coverage is limited to outer captures and an explicit Runtime join. Body-local task captures, every before/after-join conflict, cancellation and task failure payloads were not covered. Known WC-08/WC-11/WC-14 were not independently established.
- No exhaustive SplitAtMut/GetDisjointMut/subview/Mut() matrix, generic associated .Forwarded matrix, or generic MustDrop/cleanup failure-edge matrix was completed. Existing backlog items in those areas are not cleared.
- Every native exit in this report was actually observed. The source-free positive is a linked native consumer, not just a successful MIR/object compilation. Both main and review worktrees remained clean at final inspection.

Priorities: keep WC-10's planned fix; add positive generic record/retention stores to the IE-04 repair; add C01 to default-method contract completion; improve SEM125 origins/advice; retain the planned failure-payload work for C04.
