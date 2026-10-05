# BORROW-TYPED-EDGES-001 repair manifest

Base: `14654d0b5e67caa56f877444ff30302c48983989`; fresh Release build, zero
warnings/errors. Exact compiler digest:
`673f4aa88a560ec458defd812fc3f74dda81af2df4d971d2e297a768bfd78e10`.
The untouched 3,077-input snapshot is retained under
`.buk/reviews/borrow-typed-edges-001/base-snapshot/`. #49's different assembly
digest is prior evidence only. A copied base compiler is retained alongside it.

| Input | Base result | Disagreement and owning repair |
| --- | --- | --- |
| g1c2/match-arm-local-coerced | HIR017 | BodyBinding retypes the join but leaves arm contracts behind; normalize supported refinements through composite result handoffs, checked independently by HIR/MIR. |
| g1c2/match-arm-call-coerced | HIR017 | Same join invariant; retain the producer's declared call signature. |
| g1c2/iface-bounded-result-coerced | HIR024 | HIR interface result equality omits existing supported callable refinement; admit only the complete contract predicate. |
| g1c2/catch-result-coerced | MIR013 invalid local instruction | Catch join storage has the refined type but success/recovery values retain their original types; bind coherent result handoffs and independently check them. |
| g1c2/runtime-scope-struct-failure | HIR058 | Runtime callback uses ambient function failure rather than Scope's concrete error contract; infer live work failures with Scope context and preserve infallible absence. |
| g3c/maperror-handles | MIR034 bb7 to bb9, E2 on both sides | Never normalization orphans only the immediate failure block; downstream conversion edge values survive. Trace normalization/reachability before repairing the producer, preserve reachable edge identity/dominance. |
| Typed Never call in match | SEM064 in both arm orders and borrowed-result sibling on the copied base | PatternBinding terminalRoot recognizes syntax only. Use authenticated Never/BoundFlow facts, preserve calls' declared result and omit nonexistent join payloads. |

Admission controls: MIR callable refinement lacks EffectFacts.within; probe it
with a valid seed and malformed ceiling. Change arguments require bidirectional
slot admission, including field/MutView places. LLVM rebuilding must receive
callable semantic types rather than accept arbitrary same-layout aggregates.

Finite evidence includes both callable selections, success/recovery, Never arm
orders/direct trap/mismatch/borrowed neighbor, Scope real outcomes, MapError
creation/close/conversion/error/end counters, and published generic consumers
with actual source deletion in their own scratch directory.

Exclusions: no new conversion framework, bottom semantics, primitive, Send
bound, failure borrowing, MustDrop/associated-type redesign, RR14, Box changes,
linker symbols, general diagnostic/architecture audit or matrix runner redesign.

Base supplements: `base-supplement-final` contains the ten exact new matrix
inputs (published missing-bound companion currently fails while compiling the
library, before the consumer constraint). `baseline-combined` is explicitly a
view of the 3,077-case base snapshot plus those ten records, not another run.
The nine counter inputs preserve source/native object bytes; dependency paths
are rebased only to resolve the same unchanged Std packages after relocation.
The first copied counter run had invalid relative paths and proves nothing;
`base-counter-supplement` replaces it. Its fallible Scope grant failure is
retained and replaced by the isolated `base-scope-failure-supplement`.

The bounded malformed effect probe ran under the harness with the preserved
base assemblies in an isolated AssemblyLoadContext. Both call-result and field
retypes passed baseline MIR despite a narrowed effect ceiling; the candidate
rejects each. Probe source and the passing one-test receipt are retained in
`.buk/reviews/borrow-typed-edges-001/`; the temporary harness test is removed.
No production reflection or baseline-file restoration was used.

Focused candidate test receipt: 156 executed/passed, zero skipped; includes
corpus twins, callable/result forgery controls, field and MutView Change
write-back controls, per-callback and per-item counters, real Scope failure
payload/child cleanup, and actual source-deleted generic publication.
Final evidence and independent reports are complete; see [the final report](README.md).

Observed excluded boundaries: Scope's current generic W parameter rejects a
closure capturing a MustDrop owner (SEM095); supported cleanup tests create
the resource inside the child. Non-generic library-owned callable adapters can
collide with consumer symbols (LNK006); this slice uses a generic capsule
instantiated in the consumer, leaving the named linker-symbol work excluded.

The formatted review candidate passed 229 native callable/MIR/fact-producer tests.
The final matrix store passed: 2,903 inputs, 2,806 ok, 54 unsupported, 43
retained known failures, zero wrong-code/internal/tool/stale-mark classes.
Independent tests review required a stricter Scope oracle: each parameter now
requires its own Completed or Failed tag, then checks the payload and cleanup.
This test-only correction leaves matrix compiler/source inputs unchanged.

Final exact snapshot: 3,087 cases, compiler
`7f57106bf2d66de505750e43f8d08f97511d3942364746fe039b5afaf037e507`.
The raw compare exits 1 because fourteen intended full records differ:
thirteen newly accepted programs execute 42, and the published missing-bound
consumer now rejects SEM095 after its valid library compiles. All other 3,073
records are identical, with no added/lost IDs or lost acceptance. The semantic
reviewer justifies every change in its report.

All nine exact native-counter sources/objects also execute 42 in isolated
candidate snapshots. The baseline leaves the real-failure MapError control
accepted; the other eight are internal or false rejections at the recorded
owning phase. Corrected Scope source supplements reproduce HIR058 (infallible)
and SEM137/SEM231 (fallible) on the copied base. Dependency-only relocation
errors and parallel grant collisions are retained as unusable attempts;
`candidate-counter-final-*` is the complete isolated replacement evidence.

The original final combined batch passed 5,899/5,900 with one obsolete SEM064 expectation.
The header-only focused replacement passed 1/1 and preserves the separate SEM130
catch rejection. Truth, format, architecture/self-test, locks, scalars and diff
checks passed. Three independent reports have no unresolved findings.
See [final evidence](README.md) and [exact hashes/classifications](evidence.json).
