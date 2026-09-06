# CORE-CLOSURE-001 bounded implementation slices

The [closure freeze](principal-closure-authority-inference-freeze.md) owns the full
acceptance matrix. This lane is entered after explanation acceptance publication
`cb523f8d`. Each complete behavior receives its own review, S3 and publication.

## Contextual parameters and pinned capture sets — published `08b01bc8`

Source syntax now preserves omitted capture lists versus explicit empty/nonempty
lists, and omitted parameter modifiers versus explicit Change/Take. The existing
`Binding.bindRepeatedCallback` adopts the expected source-facing parameter mode
only when omitted; explicit modes remain constraints. Normalized parameter modes
stay unchanged, including OwnedArray's source-facing Look/normalized Take index.

The same free-variable walk infers Look only for omitted lists. An explicit list
rejects every residual free variable, including one required through a nested
closure. Listed captures retain their existing binding IDs, authority, retirement,
cleanup and backing transitions. No inferred state enters HIR/MIR or projection.

Native acceptance exposed an inherited generic-only callable target-overlay
fallback of 16 bytes, while ABI planning and LLVM use 24. The fallback and concrete
planning now share `ValueLayout.callable`; BKI503 remains the consumer gate.
C function pointers retain their separate eight-byte layout.

The initial corrected focused run passed 17 tests, zero skips, clean Release
in `.buk/test-results/ed373a61a38840c7b36cab355f3c8a99`. It covers syntax omission,
contextual Look/Change/Take, explicit mismatch, valid and rejected pinned/nested
capture sets, equal normalized HIR/MIR, hostile capture-mode mutation, native
Drain/OwnedArray, and generic callable execution after producer/app source deletion.
The generic value in this fixture is i32; it is not non-Copy resource-transfer
evidence. The settled affected run passed 106 tests, zero skips, clean Release
in `.buk/test-results/526d2e22bf2845f898ec61699b79219e`, including existing callable
and concurrency suites and the authenticated callable-overlay neighbor: 16-byte
contracts reject with BKI503 at the exact callable key, while 24-byte contracts
produce object code. Three independent read-only reviews and targeted rereviews
found no remaining confirmed defect. Terminal `semantic-panic-trap` S3 passed
993 tests, zero skips, 62 HIR / 89 MIR / 30 LLVM checks and native exit 42;
the matching receipt published `08b01bc8c17a454174fed154d4465ef92fad4f95`.

Principal Change/Take inference, projected-place and nested demand, capture-time
resource retirement/cleanup, explicit Copy snapshots, real inference explanations,
and the full concurrency/escape matrix remain subsequent work in this lane.
No automatic removal of deliberately pinned source lists is introduced. Runtime,
fresh-process distribution and Linux obligations remain open.

## Principal Change capture — current candidate

The existing free-variable demand walk now emits Look or Change captures for
omitted lists. Change follows ordinary argument authority, projected field roots,
mutable collection operations and both scoped-spawn receivers. Nested capture
arguments propagate their normalized authority outward. Explicit lists remain
constraints; immutable roots and incompatible invocation kinds still reject.
Retiring Take remains deferred. Bare proven-Copy passing to a Take parameter is
observation at capture time, not an inferred owning snapshot.

Acceptance covers original scalar/field/collection backing after invocation,
mixed nested Change/Look captures, Drain and ascending/zero-count OwnedArray
initializers, contextual ThreadScope mutation and overlapping-child rejection,
and a genuinely captured scope receiver with explicit/inferred Change and pinned
Look neighbors. Direct normalized HIR/MIR dumps agree; the nested case checks
exact capture-to-parameter references and modes, then HIR/MIR admission and native
backing, because local-ID allocation order differs between source spellings.

A generic `Mutate[T]` constrained by a nominal Setter captures `value` by Change;
the consumer observes its original Cell storage after source-present and
producer/app-source-deleted execution. Public contract hashes agree across
explicit/inferred source. This remains same-process Windows evidence, not
fresh-process distribution or non-Copy resource-transfer acceptance.

The corrected targeted run passed seven tests with zero skips in
`.buk/test-results/6ba49affa4de406991075778fc19f842`. The broader affected run passed 123 tests, zero skips, in `.buk/test-results/ebedf199d52c49f39f17e69897e26368`. After strengthening the mixed-capture result assertion, all four native backing cases passed in `.buk/test-results/e65d5d294ec54faeb1268f5cefab2adb`, zero skips. Three independent read-only reviews and targeted rereviews are clear;
terminal S3 and publication remain pending.

Scoped callable composition remains an explicit unfinished acceptance obligation:
capturing a scoped callable parameter in another closure currently produces
SEM299, including immediate higher-order invocation. The durable-storage gate was
not weakened to admit it. A finite reproducer is a generic function taking
`change T value` and `func action(change T): i32`, then invoking a nested closure
whose body is `action(change value)`. The generated environment's scoped-field
classification and actual escape/backing proof need one-owner repair before
claiming that composition. Principal Take, resource cleanup, Copy snapshots,
inference explanations and the full freeze matrix remain open.
