# SIMD

This document owns portable SIMD semantics, scalar auto-vectorization, expert
ISA use, proof requirements, MIR placement, fallback, explainability, and
evidence. Scalar Buk remains the ordinary performance surface.

## Three layers

1. Clear scalar loops remain correct on every target and may vectorize.
2. `Simd[T,N]` and `Mask[N]` provide explicit portable logical vectors.
3. Expert target modules expose guarded AVX2/AVX-512/NEON/Wasm operations.

`Simd[u8,64]` means exactly 64 logical u8 lanes, not a hardware register. It
may lower as one AVX-512 vector, two AVX2 vectors, four NEON vectors, or 64
scalar lanes. Physical width and mask layout never enter portable source-type
or public-contract identity. Concrete `LayoutPlan`, `InternalAbi`, and
`CodegenIdentity` records do include the selected target representation and
calling classification.

Portable lanes are built-in signed/unsigned integers, honest target-width
usize/isize, f32, and f64. Arbitrary structs and general user-defined SIMD
operators are absent. Arrays, spans, and lists remain storage/view/collection
types and gain no arithmetic operators.

The signature-level `SimdLane` constraint is sealed and compiler-known; user
code cannot implement it. Ordinary explicit nominal conformance may bind
an exact inherent member, but cannot make this sealed compiler interface open.

```buk
export func AddInto(
    change MutableSpan[i32] output,
    Span[i32] left,
    Span[i32] right,
) fails BoundsError
{
    if output.Count() != left.Count() or left.Count() != right.Count()
    {
        fail .MismatchedLengths;
    }

    for i in 0..output.Count() { output[i] = left[i] + right[i]; }
}
```

## Lane semantics

Ordinary operators are lane-wise and exactly match scalar semantics. Checked
integer arithmetic remains checked; the lowest failing logical lane determines
failure. Named Wrapping, Saturating, and Checked operations share scalar names
and result shapes. Auto-vectorization initially requires proof that checked
arithmetic cannot fail, so it cannot reorder scalar failure or prior effects.

Floating operations preserve scalar IEEE, NaN, and signed-zero behavior and
never imply fast math. Default floating reductions preserve deterministic
logical-lane order. Reassociated/tree/fast reductions require explicit relaxed
names. Reductions such as ReduceAdd, ReduceMin, ReduceMax, and Dot remain named.

Comparisons return `Mask[N]`. Masks model lane activity, not numeric element
identity, and provide Any, All, Select, and logical mask operations.

## Memory and permutations

Safe Load/Store accept Span/MutableSpan and check or consume proof of N live
elements. They never touch outside the view. Alignment is normally a compiler
fact: lowering selects aligned instructions only when proved and otherwise uses
legal unaligned access.

```buk
let left8 = Simd[i32, 8].Load(left);
let right8 = Simd[i32, 8].Load(right);
let sum = left8 + right8;
sum.Store(into: change output);
```

An expert can establish alignment once without weakening other facts.
`AssumeAligned[A]` requires compile-time `A` to be a positive power-of-two byte
alignment and asserts that the span base address is aligned to `A`. A false
assertion violates the unsafe contract and has undefined behavior. It changes
no extent, initialization, backing, provenance, alias, or loan fact:

```buk
let aligned = unsafe "allocator guarantees 32-byte alignment for this live span"
{
    span.AssumeAligned[32]()
};
```

For partial load, `k = min(N, source.Count())`: lanes `[0,k)` read source and
lanes `[k,N)` receive `fill`. For partial store,
`k = min(N, destination.Count())`: lanes `[0,k)` write their corresponding
destination elements and no other element is touched. No padded/speculative
overread is permitted.

```buk
let tail = Simd[i32, 8].LoadPartial(remaining, fill: 0);
tail.StorePartial(into: change destination);
```

Safe Gather and Scatter validate every participating index. Scatter validates
all indices before its first write; duplicate indices commit in logical lane
order, with the later lane winning. Invalid indices never clamp or partially
mutate. Unchecked indexed operations, if exposed, are reasoned unsafe and
require every participating lane's address to be in bounds and initialized
while preserving backing, provenance, alias, and loan obligations. A false
assertion violates the unsafe contract and has undefined behavior.

Compile-time Shuffle uses const lane indices and rejects invalid indices.
Dynamic permutation has a separate named operation; LLVM shuffle spelling is
not source API.

## Compiler ownership

Iterator/loop fusion preserves canonical ranges, backing, failure, and effects.
Specialized MIR analysis derives iteration range, access bounds, disjointness,
alias/provenance, backing generation, alignment, overflow disposition,
loop-carried dependence absence, lane legality, and target facts. Unknown or
stale facts retain the scalar loop.

```text
Specialized MIR
  -> expose canonical fused loops
  -> range/bounds/dependence/provenance/alignment/overflow facts
  -> vector opportunity and cost plan
  -> Primitive MIR vector/mask/memory/tail operations
  -> refresh proofs and verify CodegenReady
  -> Abi/Layout plans
  -> LLVM machine legalization
```

Primitive MIR includes splat, lane arithmetic/comparison, masks, full/partial
loads/stores, gather/scatter, shuffle/permutation, reductions, and tail control.
Every operation retains logical lanes, arithmetic mode, active extent, consumed
proofs, target requirements, and fallback identity. CodegenReady rejects
absent, stale, contradictory, wrong-generation, or wrong-target proof facts.
LLVM may split/scalarize vectors and perform ordinary optimization; it never
establishes Buk bounds, aliasing, alignment, overflow, or feature legality.

Every pass declares preservation/invalidation of range, bounds, provenance,
alias, alignment, overflow, dependence, lane, and target facts. No hope-based
`noalias`, `inbounds`, nsw/nuw, alignment, or fast-math promise reaches LLVM.

## Targets and expert ISA

Target baseline, permitted-to-emit features, and unavailable features are
build facts. Runtime `Cpu.Features()` is explicit program data, never build-host
ambient input. Portable SIMD always has scalar/multi-register fallback.

Expert ISA calls require either a guaranteed target baseline or a verified
dominating runtime feature guard and an explicit semantically equivalent
fallback:

```buk
if Cpu.Features().Contains(.Avx2) { return HashAvx2(data); }
return HashPortable(data);
```

ISA operations have no hidden fallback. Target-specific code is isolated;
unsupported target/feature combinations diagnose. Inlining, hoisting, and
deduplication cannot move instructions outside their feature region. Public
ISA declarations project requirements through `.bki`. Runtime-observed CPU
values are not cache keys; emitted variants and guard graphs are.

General automatic multiversion syntax is deferred. The
[generated-program plan](../roadmap/generated-program-performance-plan.md)
permits earlier bounded compiler-owned variant experiments for measured
byte/text kernels once their scalar/proof/hardware gates exist. No source
attribute or dispatch syntax is frozen by this change. Retain the admitted
baseline; x86-64-v3/AVX-512 requires explicit deployment policy or guards covering
CPU and required OS state. Wider variants must justify dispatch, code-size and
frequency costs and preserve feature containment through inlining and LTO.

Semantic idioms need exact contracts: memcpy versus memmove depends on overlap;
memset requires a byte-replicable fill; arbitrary Eq with padding, custom logic,
floats or inactive fields is not byte equality. No out-of-view tail read, hidden
allocation, constant-time claim or package/member-name recognition is permitted.
Strict floats disallow unauthorized reassociation/contraction but do not forbid
all order-preserving vector execution. Unknown legality keeps the scalar path.

## Explain and evidence

`buk explain optimization`, MIR/LLVM/ASM emission, CLI, LSP, and tests consume
one plan record. It reports loop, logical lanes, proofs, tail, physical
lowering, required feature/guard, fallback, and blockers such as alias,
overflow, dependence, target, or cost.

Adoption targets include byte equality/search/copy/fill, UTF-8 validation,
ordinal text, ASCII classification, newline/lexer/JSON scans, hashing, and map
control bytes. Each kernel proves scalar equivalence; zero/short/exact/long
tails; bounds/alignment; overflow and float behavior; portable fallback;
hardware-exercised ISA; IR/assembly; allocation/size; and benchmark benefit.
Compiled but unexercised ISA code is not validated support.
