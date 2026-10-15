# FRONT5 whole-closure import checkpoint

12 October 2026 (Asia/Tbilisi). FRONT5-g2 implements packet item 1 in the
assigned worktree. This is a member checkpoint; HIR products, fine dependencies,
heap repair and parallel binding remain open.

## Owning mechanism

`SourceFreeCompilationHost.prepareConsumerImports` runs the current target
overlay and wire closure before its bounded whole-closure semantic-layer lookup.
The key uses the existing driver authority identity and binds compiler identity,
ordered admitted images/cohorts, target, required keys, authenticated type keys,
resolved names, direct packages and member demand. Unadmitted inputs bypass it.
`LibraryCompilationMemo.Layers` uses the existing `SingleFlightLru` under the
memo's unchanged entry capacity; failures and cancellation publish nothing.

The layer retains prepared immutable declarations/HIR recipes and the imported
structural type-store backing. Current generic capsule handles stay in the
request's wire compilation. A caller-supplied shifted declaration catalog
refuses incompatible backing and recomputes through the same preparation;
dense IDs never enter the key, and the valid prior layer survives the refusal.

`ImportedDeclarations.prepare` builds `BindingImports.TypeLayer` through
`SemanticTypeCatalog.prepareImports`. Binding consumes that actual bottom
backing in its existing catalog. Thirteen imported lookup maps and the ordered
array/constructor lists share immutable backing through `LayerMap`/`LayerList`;
the first declaration/body write detaches the store. Existing registration order,
journals, replay logs and body commit remain the owners. Mutable normalization,
associated-constant budgets, source facts and completion state stay per request.
This does not claim that every declaration-time derived table is shared.

## Executed evidence

- Final focused probes: 12/12, zero skips; TRX
  `1ca6998029ae4a3b8ac9bef7b1882dcb`. Six store mutation/rollback/replay rows
  prove independent backing; six import rows cover fresh parity, observations,
  current handles, compiler/root/selection keys, eviction, concurrent first use,
  target/cohort/closure rejection, cancellation/recovery and shifted refusal/revert.
- Broader selection: 5,320/5,320, zero skips; TRX
  `8b0d362c344b4226b80e3ac9d454faef`. Actual results include 4,791 corpus rows,
  48 ImportFacts rows (33 native golden rows), 22 BodyReuse rows, 13 BodyReplay,
  13 BinderNodes, 92 Query, 3 Host, 18 CompileHost, 32 CapsuleDispatch,
  28 FactProducerGate and the architecture selection. No golden was recaptured.
- Release rebuild: zero warnings/errors. Grants: 39 sources, zero violations,
  20 packages prepared. Durable strict numeric report:
  `.buk/front5-g2/import-numeric.json`, compliant, `mirWork=5,344,379`,
  `distinctMirWork=1,019,595`.
- Raw focus/broad summaries, grants/numeric logs and host-price outputs remain
  under `.buk/front5-g2`. The compiler image is the `1b1740d82bf11082...`
  directory recorded by `.buk/compiler/ready-to-run.json` at this checkpoint.

Initial test-authoring rebuild failures involved a private record update, a
nonexistent statistics member and an ambiguous xUnit map overload; corrected
before the final executions. One initial format attempt had a missing record
brace. No runtime/compiler invariant failure or second replay approach occurred.
`grants` removes its intermediate reports; its printed JSON was unavailable for
copying, so the numeric claim above uses the separate durable report.

## Residual price

The same canonical generator/seed and ordinary `scale -ViaHost -Sizes 50000
-Repeat 1 -OrdinaryBuilds -SkipRust` ran through the two-slot heavy wrapper with
processor count 2 and private stores. Samples are valid and runtime/output
checks passed. These are N=1 candidate indications, not interleaved gains or gates.
Inclusive spans overlap (`phaseSplitExact=false`).

| Program/edit | Wall ms | Import prepare ms | Wire closure ms | Layer hits | Bind ms | HIR lower/verify ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| bsum/private | 672.2520 | 29.8879 | 24.4608 | 1 | 47.5215 | 18.5818 / 22.3973 |
| 50k/private | 21,503.2919 | 85.3369 | 81.1342 | 1 | 1,462.3390 | 315.2767 / 771.3116 |

Neither edit reports a wire-recipe hit. The semantic layer hit is real; fresh
wire closure remains most of the preparation span in this sample. The parent
indications are 38.5648/22.6398 ms for bsum/50k complete preparation, from a
different N=1 run; they do not establish a saving or regression attribution.
50k still binds 1/replays 4,215 of 4,216 demands; bsum still binds all 45.
No jobs, full-diagnostics comparison, heap plateau, M5 or complete-member
clearance is claimed. N>=5 interleaving remains part of final member evidence.
