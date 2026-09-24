# Strategic reconciliation at 6bf09679

**Date:** 2026-09-07. **Scope:** review of the five publications after bbfa2ad7,
consolidated documentation and the next five implementation outcomes. No compiler
or Std repair is implemented by this checkpoint. The roadmap owns live order.

The original five-outcome scope below is historical acceptance, retained intact.
The owner subsequently extended execution through the compiler/source work and
entire Stdlib migration in [the modernization plan](../stdlib-modernization-plan.md).
Use the live roadmap and saved goal for the current stop condition.

## Judgment and verified delivery

The previous repairs are real, and their bounded acceptance is substantially
stronger. Keep the compiler and language design. The remaining problem is the
interaction between independently valid contracts, plus unfinished native
ownership. Another general rewrite would not address those specific defects.
Finish the repairs below and deliver usable streaming IO within the same program.

Root fetched and checked a clean checkout at
`6bf09679e2b99e35f12d5683a14446f079d96afe`, matching origin/main. Three independent
read-only reviewers inspected ownership/borrow flow, closure/generic proof and
native APIs/source ergonomics. Root ran the finite package probes below.

| Publication | Completed boundary | Recorded full-suite passes |
| --- | --- | ---: |
| `a4c695bf` | Previous strategic documentation | foundation only |
| `b4976dc` | Branch-local MustDrop obligations and returned Thread work | 1353 |
| `26140de7` | Whole Change-store borrow retention | 1385 |
| `0ea71e27` | Closure admission/context and generic body discovery | 1423 |
| `6bf09679` | Generic inherent conformance identities and scoped prerequisites | 1455 |

All five retained receipts, 15 independent-review report references and 16 TRX
reports passed root hash/integrity checks. Recorded counts agree with individual
test outcomes, with zero failed/skipped tests. This verifies retained evidence,
not the completeness of every earlier judgment. The restored baseline's tree
`0003168d1a27facbc0f2a0397f2d20eef754ee18` and content digest match the last receipt.
The final profile is **semantic-panic-trap**, with 106 HIR, 156 MIR, 30 LLVM
checks and native smoke exit 42. Counts describe whole suites, not new tests.

Final full-suite TRX:
`.buk/test-results/231af00747a54b178dd59b5e1a55dcce/k3nig_NULLPTRXDE_2026-09-07_16_46_30_net10.0.trx`,
SHA-256 `773801a3244dd97d74db7173b575d466426bf3408dfc1507e68599e0c181803a`.
Local audit artifacts live under `.buk/reviews/strategy-6bf09679/`. They are
ignored evidence, not a second capability ledger or portable artifact contract.

Root reran the previous reproduction sources. Unconsumed owning match payloads
now reject with SEM170; retired captures with SEM117; duplicate closure names
with SEM011. The contextual expression failure, block control and qualified
control all package. Whole receiver retention rejects with MIR061. The latter
still has verification/infrastructure classification, rather than a source
diagnostic. That limitation is retained, not counted as repaired UX.

The shared HIR collectors use the canonical child traversal, including callable
arguments and use initializers. Current source-deleted consumers pass in retained
tests; the historical downstream effect of each omitted child was never proved.
The old MustDrop and plain whole-store defects must not be scheduled again.

## Findings and reproduction limits

### REC-6BF-01 — P1: a borrowed return can mask a separate retaining store

Use current Std.IO source with `module Std.IO;` replaced by `module Main;`, then
append this complete consumer:

```rust
view struct Input {
    Span[u8] Saved;
    usize Count;
    func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {
        let borrowed = buffer.AsSpan();
        let echoed = Save(change self, borrowed);
        let observed = echoed.Count();
        return 0;
    }
}
conform Input to Reader { type Error = i32; }
func Save(change Input destination, Span[u8] borrowed): Span[u8] {
    destination = Input { Saved: borrowed, Count: 1 };
    return borrowed;
}
export func Main(): i32 {
    var kept: [u8; 1] = [1];
    var target: [u8; 1] = [2];
    let saved = kept.AsSpan();
    var input = Input { Saved: saved, Count: 0 };
    var buffer = target.AsMutableSpan();
    ReadUpTo(change input, change buffer) catch { _ => 99, };
    if input.Saved.Count() == 1 and input.Count == 1 { return 42; }
    return 0;
}
```

Actual: **packages successfully**. Returning the borrowed span is not permission
to retain it in `Input`; Reader's destination remains call-only. The controls
where Save returns Unit, with either a field or whole store, both reject with
MIR061 borrowed-argument forwarding. This confirms a different interaction from
the already repaired plain whole-store case.

`Mir.fs:4299–4313` excludes calls with any borrowed result from the forwarding
guard. `borrowsResult` at 3006 proves a ResultRoot relationship, not absence of
retention into other roots. Reaching-store recovery at 3503 and result recovery
at 3592 can lose incoming view-parameter origins when there is no local defining
store. Preserve the origin and check each mutated destination independently.
Reuse the existing boundary-place/parameter machinery; no second effect system.

Evidence: `helper_span_echo`, `helper_span_whole`, `helper_span_field` under the
local review directory. These establish compilation/link/archive admission or
rejection, not native execution or an observed dangling-memory access.

### REC-6BF-02 — P1: Windows argument views escape freed backing

```rust
module Main;
import Std.Platform.{Args, OsStringView};
func First(in: Allocator storage): OsStringView fails AllocError {
    use arguments = Args.Current();
    return match arguments.Get(0) {
        .None => panic,
        .Some(value) => value,
    };
}
func Run(in: Allocator storage): i32 fails AllocError {
    let value = First();
    if value.CodeUnitCount() > 0 { return 42; }
    return 0;
}
export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }
```

Actual: **packages successfully** with the ordinary Platform dependency and
explicit resolved Std FFI authority. Windows `Args.Close` delegates to
`NativeArguments.Close`, which calls LocalFree on its CommandLineToArgvW backing
(`Std.Sys.Arguments/windows.buk:22–29`). The returned NativeTextView is an ordinary
opaque pointer/count value (34–46), without the owner-backed view relationship.
`First` therefore exposes a view whose local backing is released on return.

This is the previously recorded Windows provenance/startup gap, now exercised by
a concrete escaping consumer; it is not attributed to the five new commits.
No native dangling read was executed. The count-only program is sufficient to
test admission but does not read the released string bytes.

The frozen fix is [startup-owned borrowed Args.Current](../../std/platform-io.md),
not an implicit owned snapshot, a permanent leak or ceremonial caller cleanup.
Linux's current one-read `/proc/self/cmdline` path also silently produces an empty
list on read error or saturation; reconcile that existing acquisition contract
when replacing startup ownership, without claiming Linux execution from source.

### REC-6BF-03 — P2: successful Windows Wait skips handle release

`Std.Platform/windows.buk:256–272` caches the exit code and sets Completed after
Wait succeeds, then Close calls CloseProcess only when Completed is false.
`Std.Sys.Process/windows.buk:109–131` waits and retrieves the code but does not
close the handle; its separate CloseProcess is the CloseHandle route. Thus
successful Wait has no release path. Linux waitpid reaping does not justify the
same Windows condition.

This is a source-traced native resource leak, not a newly measured handle-count
regression or an identified introducing commit. Preserve repeatable cached Wait
while releasing the handle exactly once. A repeated spawn/wait handle-count
fixture belongs in the implementation slice.

### REC-6BF-04 — P2: declared interface prerequisites are not consistently usable

```rust
module Main;
interface Gate {}
interface Strong requires Self: Gate {}
interface Ready {}
struct Wrap[T] { T Value; }
conform[T] Wrap[T] to Ready requires T: Gate;
func Need[R](): i32 requires R: Ready { return 42; }
func Bridge[T](): i32 requires T: Strong { return Need[Wrap[T]](); }
export func Main(): i32 { return 42; }
```

Actual: SEM095 plus derivative SEM030. Adding redundant `, T: Gate` to Bridge
makes the package succeed. Strong's declared contract already guarantees Gate;
conformance validation itself requires that fact (`Binding.fs:19602–19626`).
This is finite nominal implication, not structural inheritance or broader
conditional syntax.

The shared proof at `Binding.fs:14071–14122` matches available assumptions exactly
and searches nominal conformances without expanding prerequisites of those
assumptions. Extend the existing proof with exact substitution and scope; keep
checks before application-cache reuse. Evidence: `interface_prerequisite` and
`interface_prerequisite_control`. Neither probe claims native generic dispatch.

All minimal non-Platform probes use a Main executable manifest with version
0.1.0, root src and entry src/main.buk, then `pwsh ./tools/buk.ps1 resolve` and
`package -Manifest ... -Output ...`. The Args probe additionally uses the
existing Platform authority package set from TestHelpers through `ffi-authorize`.
No test source or production file was altered to run these probes.

## Next five outcomes and acceptance

The following defines this checkpoint's five substantive outcomes. The live
[roadmap](../roadmap.md) selects order and completion; this is their rationale and
finite acceptance, not another task database. Documentation publication is a
prerequisite handoff and does not count as one of the five implementation slices.

### 1. CORE-BORROW-002 — independent returned and stored backing

Fix REC-6BF-01 through existing MIR borrow facts, reaching origins and boundary
verification. No public API, general retaining-forwarding admission or new IR
family. Prove whole/field stores, a conditional retaining branch, aliases and
aggregate carriers, separate returned/stored sources, ordinary/invoke calls and
failure after mutation. Include one admitted generic/conformance instance and
selected nested carrier through source-deleted reconstruction.

A pure echo must remain valid; independent receiver/scalar changes must remain
valid. Returned loans end at their real last use. Mutate a valid pure-echo MIR
body to retain a borrow while preserving its valid result relation: SemanticGeneric
and CodegenReady must reject, including a stale narrow access summary. Invalid
cases reject before execution; native positives prove values and parent reuse.
Profile: **semantic-panic-trap**, with actual borrow/projection/native coverage.

### 2. CORE-PROCESS-001 — startup argument ownership and child-handle lifetime

Close REC-6BF-02 and REC-6BF-03 through Std.Sys.Arguments, Std.Platform, Sys.Process
and the existing executable startup/entry/link routes where required. Establish
one startup owner before ordinary Buk code; `Args.Current()` borrows it without
per-call allocation or `use`. Explicit `Args.ToOwned(in: storage)` detaches a
snapshot. Do not introduce a global lazy cache or leak each acquired argv block.

Preserve native code units/bytes and structured ArgNative. Empty strings, repeated
acquisition, Unicode/native non-text inputs and caller scope exit have exact
tests. Startup acquisition failure must be an explicit startup failure rather
than fabricated empty arguments. Owned snapshots survive independently and use
storage reclamation, not semantic-resource ceremony. Test invalid local-owner
view escape separately from the now-valid startup-backed First composition.

Windows repeated spawn/Wait/cleanup must release each handle once; repeated Wait
still returns its cached exit code. Cover wait failure and cleanup before wait.
Use bounded child processes and independent release markers/handle counts.
Reconcile both target source contracts; execute each advertised target through
its admitted harness lane. Windows evidence cannot stand in for Linux.
Exclude output capture, shell parsing, Runtime and generic typed-failing Main.
Profile: **stdlib-core**, with triggered startup/FFI/projection/native checks.

### 3. CORE-GENERICS-002 — scoped implication of declared prerequisites

Fix REC-6BF-04 in the shared existing proof owner and its authenticated consumers.
Keep current conditional-conformance shape restrictions. Direct and transitive
interface prerequisites require exact Self/argument substitution. Cycles cannot
manufacture unrelated evidence; sibling declarations and cached applications
cannot lend assumptions. Retain nominal ambiguity/contract checks and meaningful
HIR/MIR mutations. Execute a concrete conditional adapter from source and after
source deletion. Do not add redundant source constraints or forwarding methods
as the repair. Profile: **semantic-generics-interfaces**; include ownership,
projection and native lanes actually triggered by the selected workload.

### 4. CORE-IO-002 — byte Writer and WriteAll with a real output sink

Deliver the existing accepted small Writer abstraction and shared WriteAll in
Std.IO, with an exact conformance on the existing Platform Output owner and Sys
byte-output route. Output.Write(StringView) and WriteBytes return Unit today;
they are not already the count-returning byte Writer contract. Explicit nominal
conformance may bridge the distinct semantics without a public OutputWriter
wrapper or a second text-output family. Verify same-name conformance coexistence
through the current binder rather than inventing an overload workaround.

Use scripted sinks with exact chunk sizes and independent byte/call oracles.
Empty WriteAll succeeds without a Write; zero progress on nonempty input is a
typed no-progress failure; a count above the offered length is invariant Panic.
Preserve the original associated error payload and its Copy/MoveOnly/MustDrop
ownership, including later failure after a written prefix. No exact failed-call
byte count is fabricated. Failure does not roll back output. Test call-only
backing, controlled cleanup, generic/source-deleted consumers and actual stdout
bytes/failure. No hidden buffer, allocation or mandatory callback wrapper.
Profile: **stdlib-core**. File creation/durability is not claimed here.

### 5. CORE-IO-003 — bounded streaming Copy and file-to-output acceptance

Compose Reader and Writer with a caller-owned MutableSpan buffer in Std.IO.
Return the exact successful byte total; preserve reader/writer error identity,
ownership and failing-side distinction on failure. Empty scratch fails before
IO. A positive short read is progress; drain each successful chunk through
WriteAll before requesting another. Zero from a nonempty Read ends copying.
Do not require ReadExact or fill the entire buffer before emitting progress.

Proposed public shape, to be reconciled with the canonical IO owner on entry:

```rust
export func Copy[R, W](change R input, change W output,
    change MutableSpan[u8] buffer): usize fails CopyError[R.Error, W.Error]
    requires R: Reader, W: Writer;
```

The error envelope exists to distinguish the failing side and transfer its
original payload; ordinary same-domain calls still propagate without forwarding
catches. Define empty-buffer failure and inherited WriteAll progress failure in
that one envelope. No invented reliable byte count after a failed native call.

Test asymmetric chunk sizes, multiple buffers, empty input, sentinel preservation,
late read/write failure, overcounts, total-count arithmetic and exact error/
resource disposition. Use an existing File reader and Output.Standard to prove
real binary file-to-stdout behavior, plus a published-package consumer. Startup
argument ownership from slice 2 supplies safe path views. No writable-file API
is assumed: OpenWrite/OpenAppend and consuming Finish remain later work.
Profile: **stdlib-core**, including product black-box and source-deleted checks.

## Following work, ergonomics and harness discipline

Next after these five: lossless Path/OsString constructors and allocation-free
AsView, then native writable files with consuming fallible Finish and file-to-file
Copy; minimal Map/Filter/MapError and inferred List Collect when its relevant
closure/resource prerequisites hold. Full Iterator/resource materialization,
fresh-process artifact/trust/upgrade, query bounds, Runtime/Once/Channel/Beacon
and Linux qualification remain explicit obligations. Human restricted-if evidence
is still required before syntax admission.

Generic cleanup itself already works for bounded generic owners. The current
File adapter's CloseReader helper reflects a nested-field transfer limitation;
do not relabel it as total absence of generic cleanup or add recursive disposal.
Repair that precise source-ergonomics boundary when a chosen owning composition
needs it. No unconfirmed specialization hypothesis becomes a new prerequisite.

Keep three independent read-only reviewers, root-only edits/tests and exact
receipt publication. The useful additional review question is whether an
authorized result masks a different destination or resource obligation. Check
return and mutation together, and completion and release separately. Native
success is not cleanup evidence. Add no new harness framework or policy bypass.

The old saved goal still described already-published repairs as next, despite its
live-state rule. The revised goal makes the live five-row queue authoritative,
keeps start-up context short, and stops after all five named outcomes are published.
No executor task is launched by this reconciliation.
