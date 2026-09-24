# Strategic reconciliation at 52634454

**Inspected:** 2026-09-08, clean `main` and fetched `origin/main` at
`526344542471df63b00ac434035d8f6071f4281c`.
**Purpose:** review the published implementation, preserve accepted design,
schedule repairs and save the next autonomous execution handoff. This document
does not implement or certify the repairs below.

**Subsequent owner follow-up:** [the live roadmap](../roadmap.md) now groups the
remaining program into five broader slices, keeping these four repairs first
and moving full INDEX immediately after CONST. The historical next-five view
below is superseded by that grouping; all recorded evidence and repair acceptance
remain unchanged. The fifth broad slice includes entire-Std integration.

## Assessment

The compiler-first sequence still makes sense. Ordinary constants now have a
substantial shared implementation, and the numeric-policy command qualifies
real library graphs and participates in publication receipts. Neither outcome
finishes named static positions or the implemented Stdlib migration.

Four defects were reproduced. Repair the existing boundaries before expanding
them: safe native handle destruction, numeric-policy output protection,
associated-constant lexical scope, and fixed-array index admission. Then finish
constants, Writer/WriteAll, caller-buffer Copy and ordinary index expressions.
The accepted conformance, consuming From and callable-context amendments remain
prerequisites for final Std clearance. They are planned implementation, not bugs
in the newly published numeric-policy slice.

The architecture needs these focused owner repairs, not a second compiler path
or a broad rewrite justified by test count. No new short-read algorithm defect
was found in ReadUpTo/ReadExact. Their evidence still does not establish late
owned-error transport after prior IO progress.

## Published evidence and new checks

The recent sequence is lexical constants (`6d4d65db`), nominal constants
(`e73212a2`), associated initializers (`6d8f18f8`), repeat counts (`6dddbf43`),
uniform generic-owner scalars (`d2b9a230`) and compiler-qualified numeric policy
with receipt enforcement (`52634454`). Earlier returned/store, startup/process
and scoped implication checkpoints remain published; do not replay them.

The retained terminal receipt for the current tree is:

```text
.buk/receipts/semantic-generics-interfaces/d2b9a230fa054e93e36ad7d5763cb1f73d830132-1018cef1a47763b14cae6f7f681fd554b3a7f7c1c50e1002b1004ef9b550509b.json
content: 1018cef1a47763b14cae6f7f681fd554b3a7f7c1c50e1002b1004ef9b550509b
tree:    3e0bdec9d581aae7a01eb495cc208ee49831328c
```

Its recorded results are 1,894 full-suite tests, 120 HIR, 217 MIR, 30 LLVM,
zero skips and the native spine exit 42. Root rehashed all four referenced TRX
files, the numeric-policy report, the attestation and its three reviewer reports;
all matched. These are retained publication results, not a new full-suite run.

Root additionally ran:

```powershell
pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~NumericPolicyTests|FullyQualifiedName~CheckedArithmeticTests'
```

All **331 tests passed**, zero skips. The TRX is under
`.buk/test-results/34a7f791efce451a84d929fc9ac75ac5/`.
Passing existing tests did not cover the four reproduced cases below.

Three independent read-only searches covered constant semantics/projection,
numeric-policy/receipts/input handling, and native/IO contracts and scheduling.
Root alone ran probes. Initial reports and the later docs-candidate reviews are
under `.buk/reviews/reconciliation-52634454/`; distinguish investigation reports
with open implementation findings from clearance of this documentation candidate.

The current whole-Std report contains **19 manifests, 30 sources, 518 numeric
violations and 38 target qualifications**. Five qualifications pass; 33 fail,
primarily on authority admission. Report mode deliberately records this debt.
It is not strict compliance, a completed migration or general Linux execution.
The previous slice's focused Linux policy and cross-process authority checks
remain bounded evidence recorded in [CORE-CONST-001](core-const-001.md).

## REC-5263-01 — P1: native close functions destroy borrowed handles

`lib/Std.Sys.Files/src/windows.buk` and `src/linux.buk` export safe CloseFile and
CloseFind functions whose handle parameter has Look authority. CloseProcess in
the two Std.Sys.Process variants has the same shape. Linux CloseFind calls
closedir, freeing the native directory object. The original Buk owner remains
usable because no ownership transition occurred.

The following ordinary safe consumer is admitted:

```rust
module Consumer;
import Std.Sys.Files.{NativeFindHandle, CloseFind};

export func Probe(NativeFindHandle handle): bool {
    CloseFind(handle);
    return CloseFind(handle);
}
```

Root copied the exact Sys.Files manifest and both target sources into an ignored
fixture, obtained real consumer-graph grants with the harness ffi-authorize
route, and compiled the consumer for both targets using numeric-policy graph
qualification. Both consumer qualifications passed. The independently audited
raw package lacks its own grant and fails separately; that does not negate the
admitted consumer graph. No duplicate native close was executed.

Evidence: `.buk/reconciliation-52634454/sys-close-report.json`. Admission is
confirmed; the freed-directory/reused-descriptor consequences follow from the
native calls and are not claimed as an executed crash. Describing Sys as an
internal layer does not prevent an authorized ordinary consumer from importing
its exported safe wrappers.

**Repair: CORE-NATIVE-HANDLE-001, before further IO.** Audit all destructive
File/Find/Process wrappers and every production/test consumer. Safe public
destruction must consume the exact MoveOnly owner; borrowed operations must not
destroy it. A low-level in-place destructor used from a resource's Change-only
cleanup boundary must require explicit unsafe authority and a precise invalidation
contract, following the existing synchronization pattern where appropriate.
Do not merely add Take at a call site that still owns only a borrow. Preserve
normal File/Directory/Process ergonomics and exact disposal of failed acquisition
or completed children. No native handle registry or parallel wrapper family.

Acceptance: source rejection of destruction through Look, duplicate consuming
close and use after close; positive ordinary owning close and owner cleanup;
success/failure/Panic traces with exactly one disposition; Windows and Linux
source coverage, real native execution where available, and source-free contract
parity. Exercise valid native state only. Recheck source/native authority and
FFI/projection consumers. Select stdlib-core with the triggered native/FFI lanes.

## REC-5263-02 — P2: a report can overwrite a dependency input

`src/Buk.Compiler/Service.fs` retains out-of-inventory dependencies as failed
numeric-policy qualifications. Report output protection checks the physical
inventory and authority inputs, but misses source/manifests/native inputs from
those externally resolved dependencies. File.Move can therefore replace one
with the report, including when strict mode subsequently exits unsuccessfully.

Minimal fixture, entirely disposable:

```text
collision/audit/library/buk.toml: dependency outside = { path = "../../outside" }
collision/audit/library/src/main.buk:
    module Consumer; import Outside.{Answer};
    export func Read(): i32 { return Answer; }
collision/outside/buk.toml: ordinary library with root = "src"
collision/outside/src/main.buk:
    module Outside; export const Answer = 42;
```

```powershell
pwsh ./tools/buk.ps1 numeric-policy -SourceRoot <collision/audit> -Output <collision/outside/src/main.buk>
# Repeat on a restored disposable fixture with -Strict.
```

Root reproduced source replacement with JSON in **both modes**: report exits 0,
strict exits 1 after replacement. The source's original SHA256 was
`7286a702fb38acf0b2c479c952faaf74fd26c618785d8420416fe724f5db8696`.
Artifacts remain under `.buk/reconciliation-52634454/collision/`.
This requires selecting a colliding output; the ordinary default output was not
observed to damage files. No false-clean report was established.

**Repair: first CORE-CONST-001 repair checkpoint.** Reuse the existing resolved
graph/input owner to protect every consumed source, manifest, native resource
and authority input, including failed/unqualified dependency paths. Inspect
generation, report writing and verification callers together. Reject before
replacement; preserve input bytes. No second manifest/Buk parser or silent
inventory expansion that changes the policy's audited scope.

Acceptance: report/strict external source and manifest collisions, reachable
native-resource collisions, valid noncolliding output, and failed graph/load
neighbors; exact input hashes stay unchanged. Extend existing NumericPolicyTests
and the real compiler harness fixture when its receipt behavior is affected.
Use semantic-generics-interfaces with harness/input-integrity review.

## REC-5263-03 — P2: associated initializer scope can resolve the wrong owner

The isolated initializer calls in `src/Buk.Semantics/Binding.fs` near 19848 and
20530 pass an empty generic context. A module nominal can capture the spelling
of the interface's Self or a conformance's lexical parameter:

```rust
module Probe;
struct Self { const Value = 42; }
interface Policy { const Value: i32 = Self.Value; }
```

```rust
module Probe;
struct T { const Value = 42; }
interface Policy { const Value: i32; }
struct Owner[T] {}
conform[T] Owner[T] to Policy { const Value: i32 = T.Value; }
```

Both compile on both target qualifications. Removing the colliding nominal
makes the initializer fail SEM015 (unknown Self/T). Uniform nondependent defaults
and conformance values pass. Generic-interface versions of these probes reject
SEM108 even for a uniform value; they are not evidence of an admitted generic
interface defect. Reports: `.buk/reconciliation-52634454/probes-report.json` and
`neighbors-report.json`.

[Generic name resolution](../../language/generics-interfaces.md) already requires
lexical parameter precedence, including initializers. Deferred dependent-value
evaluation cannot justify selecting an unrelated concrete nominal.

**Repair: CORE-CONST-001, before further static positions.** Preserve the real
interface Self/conformance generic identities in the existing isolated binding
context. Unsupported dependent values must reject coherently until their
accepted semantics are implemented. Keep module uniform values valid and do not
add a second evaluator or capture runtime/unsafe/cleanup context.

Acceptance: both collisions and aliases, absence-of-collision neighbors, uniform
positive defaults, exact slot typing, normalized metadata and source-deleted
consumer parity. No nominal name may change the meaning of an abstract reference.
Use semantic-generics-interfaces with projection and scope/cache review.

## REC-5263-04 — P2: array-index admission leaks verifier failures

Binding's direct-array branches near 8605 and 8653 use bindExpected but do not
require the resulting index type to be usize. HIR rejects the constructed node
with HIR058, which the service reports as an infrastructure failure.

```rust
module Probe;
export func Read(): i32 {
    let values = [42];
    let index: bool = false;
    return values[index];
}
```

Root reproduced HIR058 for this input, an i32 index on a fixed-array field and
`Make()[0]` where Make returns a fixed array. The last case also exposes the
receiver-place mismatch: binding accepts a value expression that HIR expects
to be a place. A local usize index on a local array passes. These results hold
for both target qualifications in `probes-report.json`; they are compilation
evidence, not native tests.

**Repair: early CORE-INDEX-001 prerequisite, before new const/index consumers.**
Enforce the source type/place contract in the existing producer and preserve
the independent verifier. A forbidden source shape needs a source diagnostic;
an allowed array-valued receiver needs coherent single-evaluation materialization
and cleanup, not a user-facing internal-invariant error. Do not accept the shape
and remove HIR validation to make it pass. Ordinary expression-index expansion
remains the later complete CORE-INDEX-001 outcome.

Acceptance: named bool/i32/typed-const indices, local/field/rvalue receivers,
valid usize neighbors, receiver/index exactly-once order, checked bounds and
cleanup where evaluated. No infrastructure error for these finite source cases.
Use semantic-panic-trap with HIR/MIR/native evidence as applicable.

## Next five substantive outcomes and the remaining program

1. **Restore existing boundary contracts.** Publish the native-handle repair
   first, then const report/scope repairs and index admission. Split these by
   their existing semantic owners and review profiles; do not call a collection
   of unrelated edits one settled feature or count extra commits as products.
2. **Finish CORE-CONST-001's required ordinary static positions.** Named fixed
   extents need declaration completion; a type's own capacity must not create a
   false nominal-identity cycle. Reuse Meta for SmallList/const arguments,
   associated selection, defaults and other required static positions. Enumerate
   the actual remaining grammar/Std uses and cover source-free/target semantics.
   The policy checker is implemented and gets repaired, not rewritten. General
   meta execution remains outside this bounded milestone.
3. **CORE-IO-002: Writer/WriteAll and the real Output sink.** Short writes,
   no-call empty input, typed zero-progress failure, overcount Panic, exact bytes
   and partial effects. Explicit Output-to-Writer conformance can reuse WriteBytes
   and report the offered length on success. Preserve Output.Write text behavior;
   no OutputWriter adapter type or dependency on every default-body feature.
4. **CORE-IO-003: caller-buffer Copy.** Drain each successful read chunk before
   another Read; do not use ReadUpTo/ReadExact to postpone writes. Reject an empty
   work buffer before either side runs. Preserve failure side even if error types
   are equal, partial output, exact success count and checked accumulation.
   Prove actual File-to-Output binary data, including NUL/0xff, with raw bytes.
5. **Finish CORE-INDEX-001 ordinary expressions.** Complete both existing index
   routes, evaluation order, places, bounds and cleanup. Reuse the earlier repair
   evidence without claiming that producer guards alone completed expressions.

Writer and Copy acceptance must include late MoveOnly/MustDrop errors after
earlier progress, with one final disposition and independent byte/call oracles.
The current ReadExact owned-error fixture fails on its first call; earlier late
Copy-error tests do not prove this owned interaction. Source deletion in the same
compiler process remains separate from fresh-process distribution qualification.
Side-specific Copy catches are semantically necessary when both error types are
equal, so consuming From need not delay the independent IO outcomes.

After these outcomes continue in the accepted order: **CORE-CONFORMANCE-001 →
CORE-NUMERIC-001 consuming From/implicit eligibility, then numeric matrix →
CORE-CLOSURE-002 direct Discharge/context → CORE-STORAGE-001 → CORE-SCRATCH-001 →
STD-MODERN-001**. The five outcomes above are a near-term view, not a new stop
limit on the owner's already extended entire-Std goal.

Full Std modernization rediscovers every manifest/source root/target/generated
production source. It replaces numeric literals only with meaningful semantic
constants, including zero and one; no digit catalogs, suppressions or hidden
runtime workarounds. Review public source and APIs for all other source standards
as well. Finish all per-file/API dispositions, migrate consumers, switch both
applicable numeric-policy profile modes to strict and pass the final integration
S3 with complete qualifying coverage. Authority-limited entries are unfinished,
not a reason to bypass authentication or claim compliance from token counts.

## Reconciliation boundaries

The roadmap, project blockers, const checkpoint, grammar admission summary,
compiler owner summary and [saved executor goal](../autonomous-product-execution-goal.md)
are reconciled together. No capability is promoted by this documentation work.
Existing publication evidence stays historical, and all four repairs remain open
until their own reviewed implementation and executable evidence are published.

Native paths/writable-file Finish, Iterator error-target experimentation,
owned/advanced erasure, fresh-process artifact/trust and full Runtime/Channel/
Beacon keep their accepted later consumer gates. The restricted-if human
evidence gate remains intact. Missing unrelated future breadth does not block
an eligible authorized slice.
