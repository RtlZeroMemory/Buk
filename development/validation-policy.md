# Validation Policy

This document owns validation stages, conditional lanes, receipts, reuse, and
stopping.

Use cheap checks while editing, one root profile on settled tracked input, and
never rerun unchanged evidence for confidence.

S0 edit loop: formatter, affected project build, focused tests/fixture. F# uses
the pinned repository-local Fantomas 7.0.6 route because the pinned .NET SDK
reports F# projects unsupported by `dotnet format`; editors define no second
formatting truth.

The format lane includes a checked `.fs` input/output fixture and the repository
command remains the single formatter entry point.

For repository-owned Buk source, Std, Runtime, dogfood, generated Buk, examples,
or public Buk API work, [Buk source code standards](buk-code-standards.md) are a
required policy input. S0/S1 editing should use the standard as a design
checklist; terminal publication requires a settled read-only Buk-source
ergonomics review. This review is semantic and must not be replaced by regex
style policing.

S1 checkpoint: affected Release projects, relevant tests, focused architecture/
dependency checks, policy/reference integrity where changed, and git diff
--check.

S2 conditional: only triggered truth/docs, Buk-source ergonomics, borrow
soundness, projection/import/API diff, ABI/native, LLVM, benchmark,
async/runtime, unsafe/FFI, package graph, query invalidation, fuzz/adversarial,
and platform lanes.

The Buk-source ergonomics lane actively attacks avoidable ceremony: forwarding
`catch`, per-function error wrappers, Result-as-universal-failure, Operation as
the default async wrapper, unnecessary relation annotations/cloning/erasure,
allocator plumbing, misuse of `use`, detached work, hidden allocation/dispatch,
and advanced language features used without a unique semantic need. Std/Runtime
must provide the paved low-ceremony surface even when a lower implementation
layer necessarily uses a power-road primitive.

Meta/derive changes trigger evaluator equivalence, stage stability, authority,
dynamic invalidation, hygiene, expansion cycles, cross-package executables,
artifact conflicts, generated-source maps, derive-imitability evidence, and
proof that generated Buk follows the same source standards as handwritten Buk.

S3 terminal: exactly one selected root profile after adversarial review, root
fixes, targeted rereview, and truth reconciliation have settled the tracked
identity. The receipt follows that run; then the writer commits and publishes
by pushing `origin/main`. Bootstrap uses no PR, merge queue, or CI gate. Later CI
must consume these same profiles and receipts rather than becoming another
truth system.

Every implemented terminal profile includes Markdown reference integrity and
stale-contract checks. This makes the canonical Buk-source policy links part of
the validated tracked identity while leaving semantic ergonomics to the
required adversarial review rather than a brittle token linter.

The ignored JSON receipt binds the settled tracked-content digest, base commit,
SDK/toolchain, profile, commands, platform, conditional evidence, timestamps,
and results. Foundation truth settles before S3 and is checked unchanged after;
only ignored receipt bytes are currently outside the digest. A future profile
may permit an exact truth-output set only after declaring and implementing that
digest rule; it may not broadly exclude compiler/test inputs.

A green receipt is reusable only while tracked content, toolchain, platform
requirements, profile definition, and relevant external inputs are unchanged.
Docs-only edits do not invalidate unrelated native evidence unless they change
executable inputs or validation policy.

After two similar failures, stop repetition, classify the stage, trace
producer/consumer typed facts, change hypothesis or invoke bounded read-only
recovery, then run only the smallest invalidated check.

Reviewers inspect independently and do not run broad cold towers. The writer
fixes confirmed findings with focused checks, then runs S3 once. A Buk-source
ceremony finding is confirmed when an existing paved composition preserves the
same semantics with less exposed mechanism; rejecting it requires a concrete
semantic reason.

Handoff reports profile, commands/results, receipt identity, triggered lanes,
reused evidence, blockers/nonclaims, diff-check status, and for Buk-source work
the ergonomics-review result plus retained explicit power-road mechanisms and
why they are necessary.

Unsafe/FFI changes trigger reason/trust, treaty/bindgen/meta, resource/borrow,
callback/completion, projection/header, target C-ABI, bidirectional Clang-oracle,
LLVM/native-library, and one-backend lanes as applicable. A call convention or
target is supported only with matching classifier and cross-language evidence.
Safe first-party wrappers are additionally reviewed against the source standard:
raw status/null/sentinel, Operation, allocation, or pointer machinery must not
leak into the paved surface without a unique capability reason.

SIMD/text changes trigger scalar-equivalence, SIMD memory safety, target/ISA,
UTF-8, Unicode iterator/data, builder ownership/backing, native path/C-string,
ordinal/ASCII/Unicode comparison, formatting direct-sink, explicit
globalization/ambient-state, query cutoff, MIR/proof/LLVM, and fresh-reader
lanes. Performance claims additionally require hardware-exercised benchmarks.

Temporal/concurrency changes additionally trigger TMV concept/DST/TZDB/clock/
Period lanes; crossing, Mutex, async synchronization, lock-order, atomic,
native-thread, Polonius, data-race, parallelism, and fresh-reader lanes. Target
atomics/native threading require platform execution. Timeout/cancellation tests
use fake monotonic time. Public contract changes verify `.bki`, API diff,
incremental cutoff, HIR/MIR/CodegenReady, LLVM order, and explain parity.
