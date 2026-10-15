# Focused precision evidence, 7 October 2026

The initial finite manifest remains under reconciliation. These are actual
focused results, not final slice clearance.

W05 run `97c889a0e6ae4e0db62c027ae7885ca7` executed 64 tests: 51 passed,
13 failed. The distinct-index native corpus case and MIR admission theory
passed, as did the retained MIR matrix. All ten W05 negatives rejected with
SEM125; their failures were obsolete SEM202 diagnostic headers. Their exact
source programs are unchanged and their headers now pin observed SEM125
locations. Earlier run `8a5d80675efc42cfbea1d64c8fba17ec` exposed nine unsafe
acceptances while the selected held-token guard was missing. That intermediate
regression was repaired at canonical indexed-place forwarding and nested reads;
it is not clearance evidence.

The original `g10b2-overwritten-in-block-valid` is invalid under the settled
Panic contract: after storing scratch-backed storage through `Change out`,
the next allocation can Panic before restoring independent backing. Actual
SEM351 is at 10:81. The original program is preserved as a failure corpus case;
the preallocated replacement counterpart performs no panicking operation after
the temporary backing enters `out`.

The original `g2c/capture-view-store-transitive-valid` retains `Carry`'s local
array through a caller-owned Change parameter. Change-to-Change retention is
also forbidden by `language/borrowing.md`. Actual SEM351 is at 12:5. The
original program is preserved as a failure corpus case. The new counterpart
uses a local descriptor for the intermediate replacement and observes distinct
backing values after its callback writes.

At that initial checkpoint, these counterparts and diagnostic migrations still
required their own passing focused evidence. The follow-up records below
supersede individual cells only. Field callback completion, failure cleanup and
full EL1 identity remain incomplete.

## Carrier, claim and cleanup follow-up

Run `4774513ad9f94b5cae1279d7ed33b093` passed 261/261 focused checks at
15:53. This predates the subsequent closure snapshot, claim and native cleanup
work and does not clear those changes.

Run `15721a479a30497da16ba60dde07d73b` passed the four native Box/OwnedArray
consumption cases, covering normal return and failure. Run
`6a5a8787490b40cb8ccc1c73757b0fc8` passed their four real source-free
counterparts, two malformed-CFG recovery regressions and the closure-copy
after-replacement corpus case; its remaining Weak backing failure was repaired
afterward. Metadata assertions compare exact cleanup dispositions in producer,
imported Bound, HIR and retained MIR facts; native counters distinguish semantic
discharge from backing release.

Run `f19a0997d731486fa594b55662169a62` passed 138/139 checks. Every claim
contract row and the native Weak expiry/payload-mutation case passed. Its sole
failure was the new retained-payload negative fixture passing a `View[u8]` to
integer conversion without expected-value adaptation. The corrected fixture
passed separately in `a3fff1e37b4b45b5a29d2bb2d77284f4`. Earlier intermediate
claim runs and failed builds remain recorded as failures, not clearance.

The native expiry case observes `Upgrade` returning `None` after the last strong
claim closes, then reads the original bytes after changing 7 to 42 while the
Weak remains alive. Retain's negative sibling still rejects mutation before its
held payload's final read. Exact contract rows cover immediate/stored claim
operations, authenticated storage destinations, Take helpers and selected owner
fields without untouched siblings. Scalar Downgrade's producer, projected
relation hash and source-free Bound/HIR/MIR contract agree. These are focused
claims only; final consolidated reviews, latest-main integration and S3 remain
pending.

Coordinator decision D-2026-10-07-19 assigns bounded Box Look/Change admission
and its interface/HIR/MIR counterparts to the derives/error-composition writer
in `F:/Buk-worktrees/error-compose-001`. The SEM150 and provenance prerequisites
remain in this slice; the Box-only parameter gates are an assigned dependency,
not a completed claim here.

## Callable catalog checkpoint before main integration

Run `38b0310ddf0b4da6a754913bacf6ddbe` passed 6/6 catalog identity checks at
18:06, with a full Release rebuild reporting zero warnings and errors. The checks
cover recursive nominal declaration order, transitive tuple/array/foreign-pointer/
constructor/application parents and tuple member IDs, distinct backing facts,
unknown and missing readings, singleton contract completion and unchanged import
alias selection. Earlier runs `d905732c71024f77abed9b1ce550f8fe` and
`bc29b05242dd40cb886a77063a43df93` passed 1/3: the test catalog had omitted
published builtin application facts, so the implicit reading correctly remained
undetermined. The catalog now reads those real builtin application facts through
the shared semantic borrowed-view owner.

The catalog completion pass is not yet wired into source/import declaration
barriers. Future recursive generic instances, authoritative associated selection
and constant extents, mutable-body adoption and SB7 migration remain required.
These six checks establish catalog behavior, not full EL1 implementation or slice
clearance. The coordinator released the integration slot after PR66 landed
MEMORY-SAFETY-003 at `5b05b3e56f74cf82538adcd1763d7945bb3edd65`.
