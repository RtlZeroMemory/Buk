# FRONT5 final HIR preparation

13 October 2026 (Asia/Tbilisi). FRONT5-g6 stages the final unsafe-call reasons
once in the existing `HirLowering.lower` program preparation. This completes
only H2a; H1-H4 and whole-member readiness remain open.

The previous nested `unsafeCallSites` rebuilt the same dictionary from final
`BoundModule.UnsafeOperations` for every lowered body. The existing program
owner now prepares that table once. The body expression walker, actual site
ranges, selected targets and reason strings remain unchanged. Source-order
assignment still selects the last `UnsafeCall` reason for a repeated range;
other unsafe categories do not enter that table. No source/generated owner,
semantic key, admission budget, program check or product API is replaced.

Executed evidence, with all tracked files frozen until the harness returned:

- Release rebuild and Fantomas pass, zero warnings/errors.
- Initial focus 2/2, no skips, TRX `3f950dd396e848cca762065957a60b2c`.
- Final formatted focus and owning neighbors 137/137, no skips, TRX
  `d792b1569a124ad1973bd38f54628cf6`. Actual classes: BindingHir 73,
  BodyReplay 13, BodyReuse 23, HirCallSummary 9, HirVerifier 17 and
  MirVerifier unsafe cases 2. The harness accepted matching frozen evidence.
- The new one-shot and retained cases first admit the same ordinary, template
  and generated unsafe bodies, then assert actual target/range/reason rows and
  exact last-reason substitution without changing sibling sites. Removing
  final source unsafe evidence rejects at `HIR080`.
- Owning check passes every gate, with 33/33 architecture rows, no skips,
  TRX `21021109659e43ab98f4575d1b5f940f`. The first check caught an
  unformatted new negative case; that failure is preserved. Formatting and
  the exact frozen 137-row selection were repeated before this passing check.

Logs and the harness TRX summary are under `.buk/front5-g6`. This is parity
and preparation evidence. No isolated allocation/wall improvement, retained
HIR admission, corpus/numeric/S3 or whole-member clearance is claimed here.
The pre-HIR N=5 prices and original R125 miss remain controlling until repriced.
