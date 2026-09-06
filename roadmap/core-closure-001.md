# CORE-CLOSURE-001 bounded implementation slices

The [closure freeze](principal-closure-authority-inference-freeze.md) owns the full
acceptance matrix. This lane is entered after explanation acceptance publication
`cb523f8d`. Each complete behavior receives its own review, S3 and publication.

## Contextual parameters and pinned capture sets — current candidate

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
found no remaining confirmed defect. Terminal `semantic-panic-trap` S3 and
publication remain pending.

Principal Change/Take inference, projected-place and nested demand, capture-time
resource retirement/cleanup, explicit Copy snapshots, real inference explanations,
and the full concurrency/escape matrix remain subsequent work in this lane.
No automatic removal of deliberately pinned source lists is introduced. Runtime,
fresh-process distribution and Linux obligations remain open.
