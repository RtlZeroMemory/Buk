# Runtime oracle provisional assessment

Member [BORROW-BASELINE-ORACLE-001](../../slices/BORROW-BASELINE-ORACLE-001.md)
of BORROW-BASELINE-001. Base: `f542889c50698bcf42873b74bb2dd5ba39918eeb`.
Current status: IMPLEMENTED, failed first focused run retained; no READY or final clearance.

The production owner remains `src/Buk.Backend.Llvm/LlvmStorage.fs`. Oracle mode
allocates a retained physical block with metadata outside usable bytes, two front
guards and an end guard. Reclaim atomically retires and poisons every usable byte;
metadata is published through one process list. Native libraries declare the
same helpers, and the executable defines them. No quarantined block is returned
to the OS. Existing user outstanding-count increment/decrement and `storage_leaked`
remain independent of physical quarantine. An exit sweep verifies guards and every
retired payload; a violation emits the exact reserved stderr marker and exits 125
through the target's process error/exit ABI on Windows. Poison-observing read controls produce actual changed output, not synthetic
reports. Read detection is bounded: unused, self-compared or eliminated reads can
escape observation.

Scratch keeps its admitted capacity, alignment padding and monotonic cursor.
Oracle mode reserves an actual retained parent and obtains usable physical child
payloads from the same owner. Physical child replacement preserves the parent
identity; shrink/same-size resize moves without increasing the semantic cursor.
Region end retires live descendants then its reservation. New lexical entry
gets fresh physical backing. Local context pointers are cleared after end and
unentered slots start null; function terminals end only local reservations after
payload evaluation. Caller-owned allocator contexts are never entered in that
function's local Scratch table. Trap does not become a normal cleanup exit.

[Activation contract](activation-contract.md) names the single request/policy/cache
seam and the staged shared-consumer adoption. [Completion matrix](completion-matrix.md)
contains the full scenario and research obligations. Initial observations use the
CENSUS `buk.borrow-baseline-census.v1` provisional shape, binding source, tree,
compiler, test assembly, driver, policy, native objects and complete outputs.
Actual suite time/memory, compile-host/cache adoption after PR78, final reviews and
S3 remain dependency(PERF-PARALLEL-001).

Region acceptance remains QUESTION: same-owner native evidence must pass and final
INT review must accept its bounded reservation/end proof. There is no Arena API
implementation or source-run claim in this member.

O09's provider/context injection is a REPAIR of missing test evidence against the
existing captured-capability authentication invariant, not a NEW mechanism. Its
producer experiment places the actual caller capability in a local fixed array,
passes only its bounded mutable span pointer through ordinary
`Reinterpret[C.Void]` to an audited native function, then calls ordinary
`Box.Create(in: capabilities[0])`. The native function corrupts provider=0,
context=0, a wrong-ABI table, or a valid-ABI table with no operation. It neither
allocates nor redirects storage. LlvmStorage's existing
`authenticatedAllocatorProvider` and `allocatorOperation` remain the owners.
Source admission, actual indirect guard reach and paired trap outcomes are
unresolved until execution; a missing fixture or a source assertion supplies no
unproducible conclusion. Invalid nonzero context pointers retain their prior
unsafe ABI behavior; this member does not create stronger authentication semantics.

The first L2 focus on source commit `2e4654327295546ace3440da150daae310ae5a6e`
and actual tree `90bb53f74090a874e1ef92e976ea59cbba85cae5` counted 50 TRX rows:
44 passed, six failed, none skipped. Before/after source, loaded compiler, test
assembly, driver, native tool and harness hashes matched. The
[retained authentic evidence](evidence/L2-001/index.json) includes the original
TRX, logs, executed driver bytes, 59 native observations and the actual emitted
reservation owner for region evidence. These bytes remain on their original
tuple when later fixtures are repaired.

Five failures occurred at the native manifest owner before source admission:
the fixture wrote `kind = "object"`, while `Buk.Project.Project.parseKind`
admits `object-file`. Four were O09 variants; one was the c1 read-through
fixture. They provide no producible/unproducible finding about the source route.
The sixth failed an authored assumed42 assertion: original c3 compiled and its
ordinary process exited `-1073741819` (`0xC0000005`), without the oracle marker.
Its oracle sibling was aborted by that assertion. The exact c3 reconstruction
retains the canonical g10b loop and the slice's scratch/outer-list escape recipe;
constant `return 42` does not prevent normal escaped Shared cleanup from reading
dead backing. The successor repair completes both observations, preserves their
exact stdout/stderr/exit, and classifies constant-return/non-detection, observed
access violation, exact marker plus exit125, or unresolved. The original probes
have no assumed42 or access-violation golden; T1.4 requires recording whatever
they show. A marker with a different exit fails marker coherence. The separate
c1 read-through control still requires its exact ordinary baseline and caught
oracle outcome. C33 semantics are unchanged.

L5 preparation is compiler-free and unexecuted. Its bounded selection has fourteen
expected TRX rows: four repaired captured-capability fixtures, the repaired c1
read-through control, both original c1/c3 observations, three payload/guard writes,
one stale resize write, two duplicate/unknown retirements, and one region-end
test. The last seven rows tighten historical exit-only assertions to the exact
standalone violation marker plus exit125. Source/native fixtures additionally
record main/dependency/native object bytes; emitted objects must carry the captured
mode's anchor. Original L2 observations and authentic files remain unchanged.
L5's first authorized focus built with zero warnings/errors and attempted exactly
14 rows: nine passed, five failed, none skipped. Its
[retained authentic evidence](evidence/L5-001/index.json) binds source commit
`0f88818cd7d5028297e80d0e3221d1c42cc20d0f` and actual tree
`67bf697d88d92dfac908f6854bf096ffb5042f43`; all before/after identities matched.
All five repaired native-manifest fixtures then stopped at PRJ032: the native
manifest insertion changed the resolved graph, but the helper refreshed authority
only for `test`, omitting `Buk.Std.Kernel`. Exact failed source/manifest/native
inputs are retained; no source or native guard reach is claimed. The owning
fixture helper now refreshes both named grants against its complete graph.

The affected five-row [L5-002 replay](evidence/L5-002/index.json) built with zero
warnings/errors and attempted exactly five rows: none passed, five failed, none
skipped. It binds source commit `194adf24e07dcffb9cc0332adf9eebddb7ba142b` and
actual tree `c3b45eb6cf549746620b189e7d63e5858a6a4c51`; all identities matched.
The authority repair cleared PRJ032. Four capability fixtures now fail settled
SEM207 at the actual emitted `[storage]` array element: Allocator is a borrowed,
non-Copy erased capability, so this authored transport is invalid. c1-read now
fails SYN004 at its actual emitted `import` after the extern declaration; canonical
`@must_drop` is valid and unchanged. Exact emitted sources, manifests, native
fixtures and diagnostic/TRX bytes are retained. These attempts establish neither
guard reach nor general unproducibility. Subsequent construction uses existing
legal source transport or the actual emitted owner, and never weakens these
admissions. Further execution needs a separate host lease.

Original c1 recorded ordinary42/non-detection and oracle125 with the exact marker;
original c3 recorded ordinary C0000005 and oracle125 with the exact marker. Both
paired observations and classifications are retained without an outcome golden.
All seven tightened canary rows passed with the exact marker/exit pair. These
observations do not clear C33 or replace the separately required controls.

The distinct H08 faulty image and fresh normal-image restoration require a
separate later lease; no complete-control or READY claim is made here.

Executed successful evidence includes raw free/read 42 versus221, native same-owner
region/end 42 and ended creator221, region stale-write125 with the exact marker,
clean expected125 without marker versus a stale-write125 collision, moving resize,
Scratch exit/capacity/alignment, Shared/Weak closure balance, and actual prepared
dependency/source-deleted consumer anchors plus mixed-mode link refusal. Original
c1 recorded ordinary42 and oracle125 with marker. H08's ordinary image retained
SEM202; the separate faulty compiler control remains unexecuted. All results are
provisional, and mandatory region acceptance and post-performance refresh remain
explicit questions.
