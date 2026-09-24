# CORE-PROCESS-001 — process and startup ownership

This outcome retains both acceptance groups from
[REC-6BF-02/03](strategic-reconciliation-6bf09679.md). Neither group alone closes
the outcome. [The roadmap](../roadmap.md) owns subsequent work.

## First bounded slice: Windows child-handle release

Mission: a successful or cached Wait does not discharge the Windows process
handle. ChildProcess cleanup must close that handle exactly once, including
after Wait failure and when the caller never waits. Cached Wait must preserve
the saved exit code without another native wait. The Windows
[CloseHandle contract](https://learn.microsoft.com/en-us/windows/win32/api/handleapi/nf-handleapi-closehandle)
and [wait contract](https://learn.microsoft.com/en-us/windows/win32/sync/wait-functions)
distinguish process completion from handle release.

The existing native spawn/structured-argument test and published
CORE-BORROW-002 (`873d01ad`) provide prerequisites. Owners remain
[Platform process semantics](../../std/platform-io.md), `Std.Platform.ChildProcess`
and the existing `Std.Sys.Process` target implementations. Linux Wait reaps its
pid; Linux fallback cleanup must therefore keep its existing uncompleted-child
condition. Windows retains a closeable handle after completion.

Before changing production source, a finite native regression was added using the
existing native manifest interception route. Bounded real children return 42.
Independent native markers/counts must check eight creations/eight successful
process-handle closes, no duplicate close, cached wait call count and unchanged
process handle count. Exercise normal repeated Wait, injected wait failure and
cleanup before Wait. Reconstruct a consumer after source deletion. Selected
terminal profile: `stdlib-core`, with native/FFI/projection review and existing
conditional lanes. Root alone edits/runs tests; three independent read-only
reviews apply both Buk standards and the F# standard.

This slice adds no numeric production use and does not certify existing Std
numeric debt. No output capture API, shell parsing, process orchestration,
Runtime, generic typed-failing Main or Linux execution is claimed.

## Startup-argument group

The group requires a startup owner, borrowed allocation-free Args.Current,
explicit storage-owned snapshots, native code-unit/byte preservation, startup
acquisition failure and local-owner escape rejection. The implementation and
focused target evidence are recorded below. Module scalar constants were pulled
forward as a published prerequisite; the remaining constant admission and entire
Std numeric migration stay open. Child-handle publication alone does not close
CORE-PROCESS-001.

## Child-release implementation and focused evidence

Windows `ChildProcess.Close(take self)` now unconditionally calls its existing
`CloseProcess` owner. Wait still caches the exit code; Linux retains its guard
because its successful wait reaps the pid. No new production state, numeric use,
API, allocation or cleanup failure policy was introduced.

`NativeExecutionTests.Windows ChildProcess releases handles independently of wait completion`
executes wait, injected-failure and abandon cases, each source-present and rebuilt
from published bundles after deleting consumer/probe source. Every execution
first launches and drains one direct native warm-up child using a copied command
buffer, closes both native handles, emits `[Q]`, then captures the handle-count
baseline. Eight subsequent Buk-owned children require eight successful closes,
no duplicate, no outstanding handle, unchanged native handle count, exact exit
42 and `[K]`. Normal/cached Wait yields eight `[W][P]` pairs; native error 1234
yields eight `[F][P]` pairs; omitted Wait yields eight `[P]`. Probe-side bounded
real waits in the latter cases do not count as Buk Wait calls. Parent execution
has a 30-second timeout; child draining uses bounded native waits. The archive
is deliberately first in the existing root manifest native order so it resolves
intercepted symbols before Kernel32 imports; source-free relinking supplies the
same object explicitly.

Original focused failures are retained under `.buk/test-results`: `0fed07c5`
(empty extern-only HIR), `18ca644c` (private extern admission), `c560b28e`
(native import ordering), `76ef9a14` and `531fd6a2` (real missing closes, plus
79/85 pre-first-spawn versus final handle-count mismatch in valid controls).
A diagnostic interpolation build failure was corrected without a test claim.
After warm-up, `6c27bffc` passed failure/abandon source-present/source-deleted
controls and rejected original successful Wait with eight waits and zero closes.
This isolates the measured lifetime; the six initial extra handles are not
attributed to a particular native subsystem.

With the production fix and reviewed warm-up buffer/marker corrections,
`7458153425d24726a1e0f829c169a579` passed all three theory cases, zero skips
(Windows x64; six executions and 48 measured child lifetimes, plus six warm-up
children). S3 and publication still require the settled review attestation and
emitted receipt. Same-process compiler publication and native Windows execution
are the evidence scope; no fresh-process compiler or Linux execution is claimed.
The startup-argument group above remains the next unfinished CORE-PROCESS-001
work, not a completed outcome or an accepted unsafe workaround.

The first child-release S3 candidate failed its final identity check: the full
suite refreshed tracked Rift/Weave locks for the new Platform source hash.
`a18b7a7682304dd4b88e17596095fdc1` passed 1,500 tests; HIR `34e54a33`
passed 106, MIR `f93fb6b5` passed 162, LLVM `d29720c1` passed 30, and native
exit was 42; all had zero skips. These successes did not authorize publication:
no receipt was issued. The corrected candidate includes both generated consumer
lock updates, receives targeted independent rereview and requires a fresh S3.

## Active startup-argument slice

Prerequisites are published: child release `1a895abf` passed its corrected
1,500-test S3; module scalar constants `1f11e494` passed 1,537 tests, 106 HIR,
162 MIR and 30 LLVM checks plus native exit 42, all zero skips. The latter
supplies meaningful named numeric roles for this Std change. Neither publication
alone completes the process outcome.

Mission: initialize one native argv backing before Main. Windows acquires
CommandLineToArgvW storage once and releases it once after normal or controlled
Panic completion; acquisition failure exits explicitly before Main. Linux uses
the entry argc/argv vector and preserves its original bytes. The ABI owner plans
startup inputs, acquisition, failure and release; LLVM emits that plan. Library
objects access the executable's backing and do not create a second startup owner.

The authenticated primitive route supplies count and indexed native spans through
existing trusted authority, semantic contracts, HIR/MIR, projection and ABI owners.
It must reject lookalikes and forged shapes; it may not recognize a user function
name or raw type layout as privilege. Native spans preserve their trailing NUL
for Environment/process FFI while public code-unit counts exclude it.

Args.Current is allocation-free and needs no storage, failure catch or use.
Args.Get/GetPath borrow startup-owned data. Args.ToOwned(in: storage) explicitly
copies native units into an ordinary StorageReclaim owner; its returned views
carry owner-backed Span provenance and cannot escape a local snapshot. Retire
per-call Windows acquisition/cleanup and Linux proc-file/capacity copying; update
all affected consumers. Other pre-existing Std numeric debt remains scheduled.

Finite acceptance: two Current acquisitions plus a view returned after the local
Args value dies; empty/repeated/native non-ASCII arguments and exact terminators;
Windows unpaired UTF-16 and POSIX invalid UTF-8 preservation; independent native
one-acquire/one-free markers, failure-before-Main and controlled-Panic cleanup;
owned snapshot independence and local-snapshot escape rejection; authentic and
hostile source/HIR/MIR/projection contracts; source-deleted native consumers.
Both target sources must compile; native execution qualifications stay explicit.
No lazy cache, implicit snapshot, Runtime startup redesign, typed-failing Main,
output capture or shell parser is in this slice.

Selected S3 is stdlib-core with triggered startup/ABI/FFI/projection/native lanes.
Root writes/tests, three independent read-only reviewers cover semantic lifetime,
architecture, evidence and source ergonomics. Resolve affected Rift/Weave locks
before final review/S3; publish only the exact reviewed receipt. This group is
active; implementation and focused acceptance are present, while settled
independent review, S3 and publication remain the terminal gate.

## Startup implementation and prerequisite repairs

The ABI owner plans one argument count/vector, native length operation and
target acquisition. The backend emits startup before Main and the planned
Windows release on normal/controlled-Panic exits. Invalid acquisition exits 102;
indexed access checks bounds and a null element before scanning. Count evaluates
its Unit operand. Libraries reference the executable's backing. The former
per-call Windows owner and Linux proc-file copying route are deleted.

The two exact trusted roles are registered as `process-arguments`. Binding,
HIR, SemanticGeneric/CodegenReady MIR, projection and ABI validate their shapes.
Projection 10 / generic IR 5 is the single current cohort. Windows requires
Span[u16], Linux Span[u8]; the native span includes NUL. Args is a count-bearing
borrowed value. OwnedArgs contains flat native units plus ranges, uses ordinary
StorageReclaim, and requires storage only for its explicit snapshot operation.
New numeric roles use named constants; existing unrelated Std numeric debt is
not certified by this slice. Rift, Weave and test consumers use `let` for Current.

This source exposed required repairs in the existing borrow owners:

- Raw pointer returns retain span backing through offset, nullable and
  reinterpret operations. Descriptor Count reads do not read borrowed backing,
  but evaluated helper calls and raw reads retain their access obligations.
- OwnedArray initializer results carry shared pointer payload origins. Element
  extraction retains the original byte owner independently of the pointer-array
  allocation. Mutable aliases use the graph's reaching stores; supported helper
  returns use normalized relations. Unknown/mutated origins and incompatible
  pointer reinterpretation refuse with MIR061, never empty-success provenance.
- StablePointer uses the existing mutable-pointer loan rules. Releasing its
  array while the table pointer remains live is rejected; copying an element
  pointer and then releasing only the pointer array is admitted.
- Element-address recovery and original-source forwarding cache repeated graph
  paths and enforce existing depth/work bounds. Forwarding caches only complete
  results and checks ancestor dependencies. A 24-level repeated-alias graph
  reaches codegen in about one second; the deep graph refuses deterministically.
- Non-borrow-carrying scalar calls contribute no result-backing facts. A direct
  authenticated foreign call with no result relations has independent raw output
  facts, matching HIR's native-handle behavior. Explicit result relations still
  map normally; raw-view reconstruction still requires separate provenance.

## Focused startup evidence

Evidence is under `.buk/test-results`; failed candidates remain there. The
Windows native suite checks repeated Current, views returned after local Args,
snapshot copying and local-snapshot escape refusal. The independent interception
probe executes normal, controlled Panic, null acquisition and negative count,
each source-present and rebuilt after consumer/probe source deletion. It checks
one acquisition, exact Main-entry/free markers, UTF-16 units 65/55296/955, an
empty argument and snapshot independence after native backing mutation.

The four Windows interception cases passed in `4d6b93e2`, then failed at
MIR062 function 9 in `866a10a7` while prerequisite borrow inference was changing.
After the repairs, focused run `d76b1e78` executes all four successfully with
zero skips, including each source-deleted consumer. This supersedes that failed
native candidate; the earlier pass alone did not qualify the repaired compiler.

The first terminal candidate failed in `1373c5c0`: 1,423 of 1,575 tests passed,
with 152 failures. Its review and identity remain under the ignored
`core-process-001-startup/failed-candidate` review directory. That run grants no
publication authority. Typed-stage traces identified missing intrinsic
StringView relation seeding, copied native-pointer backing being mistaken for
access authority, and stable array-handle transfers being mistaken for backing
relocation. A remaining repeated-Current consumer also still used `use`.

The repaired HIR/MIR inference distinguishes backing-only results from access
origins and retains their upstream lifetime through helper calls. OwnedArray
results materialize into immediate immutable storage; removing or delaying that
store rejects in MIR, including record-wrapped results. Transferred array owners
retain an exact allocation identity across aggregates and Shared claims. Release
and replacement still invalidate live pointers. Shared release checks use the
original live claims and subtract all discharges at the point; they do not mint
extra ownership claims. A repeated allocation site cannot supply this identity:
the typed backedge mutation admitted in `567f7a0d` now rejects with MIR061.

Returning an owner-plus-pointer product without an authenticated internal result
dependency remains conservatively rejected. Source-level nested array allocation
still has its SEM151 edge-cleanup restriction; the rejected loop probes do not
qualify general allocation-generation support. Binding discovery now visits all
admitted composite expression and statement forms before generating collection
cleanup headers. Native nested Unsafe, closure and AwaitFor checks cover that
repair without weakening canonical Iterator authority.

Windows entry completion now invokes its ABI-planned `ExitProcess` after argument
cleanup. Returning from the entry thread alone did not terminate a process with
a surviving native worker. Run `6c661a7c` passes all five interception cases,
including that worker, source-present and after consumer/probe source deletion.
The same run passes the pointer-transform and forged-ABI neighbors. The process
termination behavior follows the native
[ExitProcess contract](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-exitprocess).

Run `9757d466` passes 38 checks with zero skips: Runtime regressions, all 13
stable-owner scenarios including conditional replacement and the typed backedge,
and both nested closure/AwaitFor native cases. The seven direct Shared-release
solver cases passed within `c2a9a81b`; that run as a whole failed its then-invalid
AwaitFor fixture and is not a successful terminal result. The fixture's canonical
Kernel setup is corrected in the later passing run.

The next S3 candidate, `25a7c6a0`, was aborted after a compiler stall; its partial
TRX records 1,496 passes and 107 failures, not a completed validation. Of those
failures, 106 stopped at the same authenticated retained-thread-start result:
raw-pointer reachability exposed a missing MIR fact rule. Retained startup now
forwards the moved work's source facts conservatively to its result, covering
returned rejected work without treating allocator service as borrowed backing.
Unknown origins, Take/Send checks and primitive authentication remain intact;
this does not generalize to structured scoped callbacks or foreign calls.

The remaining failure was an outdated malformed-MIR fixture: removing the fresh
array materialization left an alias reading an uninitialized local. Its mutation
now removes that local chain and still requires the original MIR046 disposition
rejection. The saved process dump and stacks identify the stall in the existing
28-level copy-only diamond: stable-owner path enumeration traversed irrelevant
types exponentially. It now uses the existing semantic type-reachability owner
to prune those types, with a function-wide bound on visits and constructed path
prefixes. Copy-only diamonds succeed; array-bearing diamonds exceeding the bound
refuse with MIR061. No partial path enumeration grants admission.

Corrected run `320bf184` passes all 113 checks with zero skips: the complete
RuntimeScope test class and the five disposition/diamond checks. Earlier
`c034bccf` passed the three disposition cases but still failed thread startup;
`a00846fc` passed both diamond cases. These focused results supersede their
specific failures, while a fresh reviewed S3 remains mandatory for publication.

Host run `d2b65b03` passed 147 of 148 checks; the sole failure was exact identity
registry coverage. Corrected registry run `c15f55bd` passed all six checks.
After the native-handle repair, `50e7b7bc` passed all 138 FFI/memory/borrow checks,
including startup authority and operation mutations, crossed target admission,
raw reconstruction/treaty cases and alias/depth cases. Projection round-trip and
exact malformed-callable rejection passed in `6c9d67b1`; forged ABI fields passed
in `cf82e082` while that earlier projection fixture still lacked its span layout.

Linux Docker initially failed externally and later recovered without a new
compiler route. Run `49e511dd` failed three native consumers at the independent
opaque native-handle inference mismatch; host fixture `a04981c9` reproduced it.
After repair, `37142802` passed all four Linux tests, zero skips, on image
`sha256:127b8c8043080d7ba32f01ec8c50c16d89a5586c1cb8562154e78ccebc405e31`.
They execute borrowed Current and owned snapshot programs, reject local snapshot
escape, and launch native argv containing empty/repeated arguments and bytes
255/192/175/128. The latter is also linked and executed from published interfaces
after deleting consumer source. The harness then successfully restores the host
packages, compiler and authority grant.

After the terminal-candidate repairs, Linux run `98dafd2a` again passes all four
startup checks with zero skips on the same immutable image. Host restore, build
and authority regeneration also complete successfully. This refresh qualifies
the repaired compiler for those finite Linux consumers only.

Repeated-alias stress initially stalled during MIR instantiation and was stopped;
the preserved phase trace locates that boundary. `3807e39c` passes the repaired
24-level case. The prior StablePointer release case reached codegen incorrectly
in `8ace85e7`; `caf52460` passes all eleven then-current extraction cases after
repair. These failures are not successful validation receipts.

Native consumer execution is Windows x64 and Linux x64. Published-interface
compilation is performed by the test process; no separate fresh-process compiler
qualification, generic typed-failing Main, output capture, shell parsing or
Runtime redesign is claimed. The terminal S3 receipt, not these focused runs,
authorizes publication and closure of the composite outcome.

Publication: startup commit d502cb8ae4f19221e7a0f19e773a9630239f5c31 was verified at origin/main after all three independent reviewers cleared the exact candidate. The successful stdlib-core S3 executed 1609 tests, 108 HIR checks, 205 MIR checks and 30 LLVM checks with zero skips, plus native exit 42. Full-suite TRX is 0a4fd87b3c8e46f28f7e4e92f835e425; the ignored receipt binds the reviewed tree and remaining reports. The earlier failed and aborted candidates remain historical failures. Together with child-handle commit 1a895abf, both finite CORE-PROCESS-001 acceptance groups are published.
