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

Phase 6 async, Phase 7 FFI, and Phase 8+ capabilities are alpha requirements
only when explicitly included in the advertised alpha product. HKT, general
meta, Shared/Weak, advanced concurrency, Smart FFI generation, full target
matrix, TZDB/globalization, SIMD, parallel plans, LTO, and PGO are not blockers
for a useful core alpha and must be reported as designed but not implemented.
Bombaster is later systems stress dogfood and is not an alpha blocker.

The report states exact supported surface and target, Rift dogfood result,
performance/size baseline, validation receipt, blockers, and nonclaims. It may
not upgrade `implemented` to `validated` without executable evidence.
