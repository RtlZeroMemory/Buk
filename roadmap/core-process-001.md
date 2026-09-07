# CORE-PROCESS-001 — process and startup ownership

This outcome retains both acceptance groups from
[REC-6BF-02/03](strategic-reconciliation-6bf09679.md). Neither group alone closes
the outcome. [The roadmap](roadmap.md) owns subsequent work.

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
[Platform process semantics](../std/platform-io.md), `Std.Platform.ChildProcess`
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

## Remaining startup-argument group

The startup owner, borrowed allocation-free Args.Current, explicit storage-owned
snapshot, native code-unit/byte preservation, startup acquisition failure and
local-owner escape rejection remain unfinished. Both target source contracts
must be reconciled; actual execution is reported separately. If named constants
needed by that repair lack admission, pull forward a complete minimal
CORE-CONST-001 prerequisite, then resume this group. Do not add new literal debt
or count the child-handle publication as completion of CORE-PROCESS-001.

## Child-release implementation and focused evidence

Windows `ChildProcess.Close(take self)` now unconditionally calls its existing
`CloseProcess` owner. Wait still caches the exit code; Linux retains its guard
because its successful wait reaps the pid. No new production state, numeric use,
API, allocation or cleanup failure policy was introduced.

`NativeTests.Windows ChildProcess releases handles independently of wait completion`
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
