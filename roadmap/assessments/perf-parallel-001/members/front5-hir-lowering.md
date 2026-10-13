# FRONT5 final-bound HIR lowering products

13 October 2026 (Asia/Tbilisi). Generation 7 implements the raw lowering facet
of H1 under S5-R66. Per-body verification, actual verifier reads/effects and
admitted body products remain open. Every returned program still runs the
original full `HirVerification` preparation, global checks and eager body checks.

`HirLowering.lowerWithReuse` and the facade/driver forwarding use the same
`lowerCore` and nested raw body producer as ordinary lowering. Preparation is
gated on the existing retained executor and follows final binder/entry facts.
One immutable shared catalog is prepared before body demands. The query kind is
`HirLowered:<FunctionKeys.text(actual owner)>@<complete input hash>`; the existing
binder `Body:` declaration-prefix oracle stays unchanged.

The input binds the complete normalized final `BoundFunction`, its complete
reference fingerprint, actual declaring-module/function-key answers and the
existing driver environment. Actual unsafe-call/function-address/callable reads
are recorded at the original expression walker, including absent reasons and
source-order last-reason precedence. Output and read fingerprints bind complete
normalized values and their reference fingerprints. `Query.Evaluate.current`
resolves every output/read identity and range and checks current unsafe answers
before work replay. Unsupported scopes/origins refuse through the same fresh
producer; failed output capture is transient. No work budget is reset or copied.

The raw producer maps existing Bound declarations and allocates no local or
cleanup identities. Both input and output therefore use that final explicit
BoundFunction scope. Constructing independent Bound and HIR scopes was incorrect
for this seam: the walkers visit parameters in different orders. The correction
changes neither walker nor the catalog's declaration rules. Actual parameter,
return, fail/try/catch, match/is, generated closure and consuming-defer cases
prove complete current output. This confers no opaque admission authority.

Executed evidence, tracked inputs frozen through harness and wrapper completion:

- Initial build failed only at a new fixture's incorrectly nested `SourceBodies`
  field. The failure is preserved; the actual owner is `Modules.SourceBodies`.
- Initial focus: 3/7, TRX `a4832e1ffd10420b87e8614f96a84b4b`. Per-request
  counters require `ResetStatistics`; the declaration-scope mismatch also caused
  an unnecessary fresh lowering. Exact corrected focus: 7/7, no skips,
  TRX `722bf21c87754c95860c20f6389121c3`.
- Expanded proof: 220/221, TRX `ce8e9d16bb8c404aab2a3c10e0214b24`.
  All 11 new lowering facts passed. The sole failure identified the provisional
  HIR query name entering the binder's exact prefix surface; S5-R66 repairs the
  producer name, preserving that original assertion.
- Current owning proof: 549/549, no skips, TRX
  `0151467de0a4489280e37c33a968e33a`; the heavy wrapper fully completed.
  Actual source-class census includes BindingHir 73, BodyReplay 13, BodyReuse 23,
  CompilationDriver 21, CompileHost 18, Host 3, Query 92, FunctionKeyParity 21,
  native symbols 5, ImportFacts 48, SemanticFoundation 134, verifier 17,
  call summaries 9, catalog 19, walker 7, MIR numbering 7, producer gate 28
  and the then-current lowering 11. Dotted subgroups are included in their
  owning source class, rather than misreported as independent totals.
- Final implicit-role focus: 15/15, no skips, TRX
  `d6e2f08b58e34dedb4ccd36e49cbf173`. Independent fresh binds and full HIR
  fingerprints pass; identical requests replay every supported body, earlier
  private edits lower one/replay two, and shifted Function/Body/Local frontiers
  replay both bodies. Callee meaning, final module answers, unsafe changes,
  missing-origin refusal and canceled release/recovery remain covered.
- Actual ordinary binding produces empty source-body/coordinate maps; ordinary
  lowering and unretained supplied inputs produce zero HIR queries, records
  and counters, with complete raw output and verification parity.
- Fresh private grants prepared 20 Std packages. Strict Production numeric
  policy passes: 39 sources, zero violations, MIR work 5,344,379 and distinct
  work 1,019,595. Report SHA-256
  `aef63215ddb1d160445fc889fddf48733f8b1435cd93cd15916538924190c0f1`.
- Owning check passes truth, links, format, verified build, architecture, locks,
  scalars and diff, with 33/33 architecture rows and zero skips, TRX
  `d2db50f3009f4b3bacf58f2cee0b0bea`. Records receive a final frozen check
  before the clean checkpoint and coordinator-ordered rebase.

The one coordinator-authorized BUDGET rebase is complete, onto exact integration
`9e1dd3f8b76c31df3b7d66932a3a6ec544fee1fb`. Clean pushed source checkpoint
`0d94274cb9af9d053b79fb148cbdd87e2e6fc136` / tree
`fde9526d4654a1e1e7be7f9f491155d8aac5a28d` became
`56b55b09e3825bc993df1a303b2c5d4d8063316e` / tree
`c554881c7234c45790e5025d861b1c6e31e6a3be`, without conflicts. Raw lowering,
facade and new body-test blobs are unchanged. The driver's upstream changes are
the approved worker/job transport, Run guards and emission arguments; its own
HIR forwarding remains intact.

The first post-rebase build exposed one older fixture's newly Result-returning
session factory (three FS0039 uses). The standard `Helpers.get` unwrap migrates
that single call without changing assertions; the failed build is preserved.
Exact frozen post-rebase qualification then passes 267/267, no skips, TRX
`d9f22ea95bcd440baea5d4d1a6fd5a99` (HIR body 15, catalog 19, walker 7,
verifier 17, summaries 9, BodyReplay 13, BodyReuse 23, driver 21, key parity 21,
Query 92, work recorder 2 and producer gate 28). Fresh private grants again
prepare 20 packages; strict Production numeric remains zero violations,
MIR work 5,344,379 and distinct 1,019,595, report SHA-256
`d073845702325ab490100cfb2fe690fc09fc198eddba4c7e604866915f7e2136`.
Post-rebase check passes all gates, with 33/33 architecture rows, TRX
`cf874da3c9b340868f14912241fa685f`. The full heavy bundle returned and released
its slot before these records changed. Final records receive their own check.

Native/BKI/work/diagnostic and full-field fresh oracles remain complete in the
owning suites. Logs, raw TRXs and complete census are under `.buk/front5-g7`.
No timing gain, 50k/deep-source qualification, per-body verified reuse, whole H1-H4,
heap repair, T5.2, golden consolidation, member READY or S3 clearance is claimed.
