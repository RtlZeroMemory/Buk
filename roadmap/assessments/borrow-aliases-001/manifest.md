# Borrowed alias repair manifest

Invariant: forwarding a loan never creates transferable descriptor ownership,
upgrades shared-holder authority, shortens backing, or erases an owner's duty.

| Existing matrix case | Base | Required |
| --- | --- | --- |
| small1/arm-change-mutview-field-return | MIR032 | execute 42, result loan survives call |
| small1/arm-change-view-struct-token-let | MIR032 | execute 42, borrowed join |
| small1/arm-owned-mutspan-field-let | MIR032 | execute 42, holder remains usable |
| cleanup/c03-var-holder-is-token-let-alias-look | MIR032 | execute 42, borrowed let alias |
| cleanup/u02-take-holder-is-token-let-alias-look | MIR032 | execute 42, untaken binding stays borrowed |
| cleanup/u03-var-holder-is-token-var-alias-look | MIR032 | execute 42, var grants no descriptor ownership |
| defer-alias/defer-let-wrap-token-field | HIR004 | located SEM202, immutable-holder downgrade |

The built base reproduced all seven in `.buk/reviews/borrow-aliases-001/base-seven`.
The preserved base compiler and new 3063-case snapshot are under that review
root. #48's reviewed and merged trees both equal
`30b8408094d28c8e4a43b5f2291d01f85ba30773`, but fresh assembly hashes differ;
its historical snapshot is therefore not relabelled or reused.

Fact loss: PatternBinding marks untaken held-token bindings borrowed, but HIR's
collector loses write-token classification when lowering has only authenticated builtin applications, and does not seed owned field holders or classify result locals
of borrowed match arms. MIR then upgrades implicit local handoffs to retiring
transfers. MIR's independent classifier sees the original loan and rejects them.
Ordinary immutable-root assignment admits any MutView boundary while capture
inference correctly requires Change on a containing root; the malformed capture
then reaches HIR. Reuse the direct-token classification for source admission.

Producer/consumer trace: source patterns and arm results -> canonical HIR fixed
point -> MIR stores/returns/passes -> independent ownership admission and loan
solve -> result relations/caller conflicts -> cleanup/reclaim. Contextual Copy
bounds and invocation-local caching remain inputs to the same fact owner.

All live join arms must agree on borrowed versus owning disposition. Diverging
arms yield no result. Genuine owned handoffs still retire their source; explicit
invalid borrowed transfers remain rejected by both independent phase checks.

Exclusions are those in the slice spec. In particular no new primitive, borrow
analysis, field-precise capture, demand-sensitive BA10 rule or verifier exemption.
