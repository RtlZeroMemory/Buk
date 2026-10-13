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

Native/BKI/work/diagnostic and full-field fresh oracles remain complete in the
owning suites. Logs, raw TRXs and complete census are under `.buk/front5-g7`.
No timing gain, 50k/deep-source qualification, per-body verified reuse, whole H1-H4,
heap repair, T5.2, golden consolidation, member READY or S3 clearance is claimed.
