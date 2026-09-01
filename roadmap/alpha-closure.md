# Alpha Closure

Alpha is the first coherent useful Buk product, not completion of every
designed capability.

It requires Phases 1–5 on the declared host target: one real
source-to-native pipeline; the semantic and borrow cores; source-free package
projection; Foundation native `[T; N]` fixed arrays, SmallList/OwnedArray/List,
String/views/core collections/platform IO/formatting/JSON/testing; and **Rift**,
the first public-only flagship dogfood application. Every included feature has
diagnostics, focused negative/adversarial evidence, API projection, and no
alternate owner.

The contiguous collection slice must preserve the frozen semantic distinctions:
`[T; N]` is compiler-known inline exact length with canonical `[]` syntax;
SmallList is inline bounded runtime Count with no spill; OwnedArray is separately
owned fixed runtime Count with no growth; List is the growable owner; Span and
MutableSpan are borrowed access. Alpha evidence includes checked indexing,
inline-backing view/relocation enforcement, source-free `[T; N]` element/N
identity, and no hidden recursive resource destruction or System fallback.

Rift is rebuilt from scratch in Buk and must build/test exclusively through
public package, Std, projection, diagnostics, and tooling surfaces. Prior Rift
behavior contracts or black-box corpora may be used as product-level reference,
but prior source is not ported or treated as compiler truth. Alpha dogfood
evidence must include Rift's deterministic executable behavior, invalid-input
handling, package/interface reuse, explicit storage/resource behavior,
black-box/golden results, and recorded language/Std friction.

The query engine, compiler services, formatter, basic LSP, emit/explain,
source maps, deterministic `.bki` import/API diff, hostile-input rejection, and
truthful optimized-versus-unoptimized behavior must work for that product.
Release evidence binds source, compiler, toolchain, target, inputs, and receipt.

## Phase-5 evidence versus the Phase-6 baseline

Phase 5 may close and publish a truthful useful-core-alpha report on the source
surface admitted when STD-001 began. That report is valuable implementation and
dogfood evidence; the post-Phase-5 source reconciliation does not retroactively
make it false.

However, Phase 6 uses a stronger admission baseline. Before Async Core begins,
Phase 5R must migrate and revalidate the same useful core under the final
[Normal-Source Ergonomics](../language/source-ergonomics.md) design.

The post-reconciliation alpha baseline additionally proves:

- allocator-specific lexical `using` is gone from canonical Buk source;
- caller-selected ownership propagation uses the dedicated StorageDestination
  role with explicit first `in:` boundary and one authenticated forwarded path;
- auxiliary allocator domains never become implicit candidates;
- common bodyless relation contracts use normalized finite presentation or exact
  atoms, while body-bearing code omits solver-proven ceremony;
- simple exact custom Iterators are state + body-bearing Next + explicit nominal
  conformance, with inferred associated protocol conclusions where unique;
- principal local generic inference removes only uniquely determined call-site
  arguments and source-free `.bki` consumers select the same instantiation;
- canonical diagnostics/fix-its are semantics-proven and machine-readable;
- Std/Rift have been migrated to Normal Buk with no compatibility source route;
- future Phase-6+ design examples have been reconciled to the final source
  doctrine;
- equivalent pre/post shorthand programs preserve the same semantic HIR/MIR
  truth modulo source presentation/origin metadata;
- compiler performance and Rift black-box behavior have not regressed beyond the
  accepted measured baseline.

The Phase-5 report and Phase-5R receipt are therefore separate artifacts. Phase
5R does not claim new application capability merely because source became
cleaner; it establishes the final source-stable core baseline for subsequent
runtime/FFI/advanced phases.

Phase 6 async, Phase 7 FFI, and Phase 8+ capabilities are alpha requirements
only when explicitly included in the advertised alpha product. HKT, general
meta, Shared/Weak, advanced concurrency, Smart FFI generation, full target
matrix, TZDB/globalization, SIMD, parallel plans, LTO, and PGO are not blockers
for the initial useful core and must be reported as designed but not implemented.
Bombaster is later systems stress dogfood and is not an alpha blocker.

Async Core consumed the Phase-5R Normal-Buk reconciliation receipt. Its language
lowering is implemented, including stackless Suspending state machines, while
Std Async remains implementation-active beyond the bounded single-worker
RuntimeHost. The published Phase-6 receipt validates only its recorded
checkpoint, not the current tree.

Phase 6 admission also consumes the validated pre-Async compiler-hardening
receipt: checked arithmetic/Panic cleanup, authenticated `.bki` provenance,
canonical compiler identities, generic StorageDestination, typed query identity,
and the decomposed current compiler owners. This is an implementation-safety
gate, not Async implementation or an advertised new application capability.

The report states exact supported surface and target, Rift dogfood result,
performance/size baseline, validation receipt, blockers, and nonclaims. It may
not upgrade `implemented` to `validated` without executable evidence.
