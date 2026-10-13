# Boundary-control preparation

Status: IMPLEMENTED waiting lease, unformatted and unexecuted. Independent source
consultation at34a03402 identified OSR1/O12 and OSR2/O25 as test-adequacy REPAIR,
with no confirmed production or compiler-verdict defect. The coordinator approved
this bounded construction; existing fixtures, expectations and old packets stay
unchanged. Local READY requires the focused execution/check and the same
independent reviewer's source delta recheck.

Exactly six new TRX rows are requested: three lexical-boundary theory cases
(fallthrough, break, continue), one real logical-leak fact, and two pending-leak
versus balanced-canary theory cases. Expected native observations are11, counted
from the authored source: six paired lexical observations, two paired plain-leak
observations, two paired leak/canary observations and one balanced oracle canary
observation. Actual TRX/records are authoritative; infrastructure, admission and
unresolved outcomes fail rather than relaxing expectations. No unchanged passing
selection is requested.

OSR1 uses the existing sourceWithNative helper and ordinary admitted Shared Cell
Get view, bound before its fixed-array AsSpan/AsPointer/Reinterpret route. Under
explicit audited unsafe authority, a fixture-only native function saves that
payload pointer. Shared.Release runs normally; a volatile live neighbor then
reports byte42 before the inner exit. Scratch reclaim is the existing no-op
cursor-preserving operation. After the
inner lexical fallthrough/break/continue, while Run and its enclosing Scratch
remain active, a second volatile native read reports42 in ordinary mode or221 in
oracle mode. Required output is `live=2a` then `ended=2a`/`ended=dd`; outputs and
exits must agree. The actual emitted activation, Cell/array/Shared type definitions,
end calls, context clear and read-before-terminal-fallback witness are retained.
LLVM text offsets are not described as CFG dominance. The runtime phase pair
isolates actual lexical retirement without a faulty compiler define.

OSR2 reuses the captured System provider/table from that same existing Shared Cell
route. Native code calls the actual allocate/reclaim operations. It never writes
the logical count. After ordinary Shared cleanup, it reads the actual System
context's outstanding field (the emitted `{ptr,i64}` layout) and reports count01
for a genuine retained allocation or count00 for its genuinely reclaimed sibling.
Both ordinary and oracle plain-leak runs must trap103 without the oracle marker.
The collision allocates and reclaims another provider block; only the actual
oracle native source contains its volatile retired-payload write. Ordinary
collision source omits that write entirely and still leaves the real logical
leak. Pending-leak collision must103/no-marker; the balanced oracle counterpart
must125 with the exact reserved marker, proving a real sweep failure is pending.
The existing balanced42 neighbor remains unchanged on its original evidence tuple.
Actual Shared/Cell/array/System type definitions, provider count producer and
startup nonzero branch/trap/sweep witnesses, generated input/manifest, exact
per-mode native source, commands, ordered objects and all native outcomes are
required retention.

Two omission-regression criteria are source-derived proposals, not executed
mutations: deleting only MirStorageDead's oracle hook must break OSR1's post-inner
poison read while function fallback remains; removing logical accounting/nonzero
trap or moving sweep before that trap must break OSR2's count/priority outputs.
No mutant execution, alternate storage owner, count fabrication, new public ABI,
primitive, verification relaxation or compiler verdict change is claimed.

The separate host request is format, commit the actual formatted source/tree,
ordinary incremental build (automatic required initialization allowed, no explicit
Full), exact six-row test wrapper, then guarded check only after a coherent stable
6/6/0/0 result. Every attempted phase retains its own actual tuple/diagnostics.
No full suite, S3, benchmark, processor cap, H08 image, main merge or final
qualification is included. Shared INT consumer adoption and post-performance
region applicability/reviews/measurements/S3 remain distinct dependencies.
