# PERF-IDENTITY-001 member FRONT2: completion matrix

Member FRONT2 (generation 3, phase 2): T4.7 (c) dependency recording, (d) replay of body
products across requests; T4.9 host retention and memory plateau.
- Branch `slice/perf-identity-001-front2`, base `11252dda` (PHASE1 BASELINE; rebased once before generation 3, R99/R103). Tier C. Review surface: query families and replay exactness
  across requests, host retention.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| C1 | T4.7(c) `Body` product records observed dependencies; generic (stable key x product kind, R73 b) | measured-short | R93 stage 1 accepted; content-addressed Internal Body keys bind complete declaration/import environment; T1 scripts match fresh | Fine-grained lookup answers/signature fan-out carried in C3; stage-1 exactness is not a second replay approach |
| C2 | Structural interned-shape reads are key references re-interned on replay, not dependencies (R67 ii) | done | BodyReplay unchanged, range/local-shift sweeps; generic request-order comparator within 29/29 (`0ffa152472ad41a4a9d9738d0bc2021b`) | Spelled overlay entries map through canonical commit; frozen IDs are bound by the exact layer fingerprint |
| D1 | T4.7(d) unchanged bodies replay through `replayCommit` (+ store write log), not rebound | done | R103 accepted exact write log; g3 BodyReplay7 and BodyReuse19 within 29/29; comparator includes wrong-rejection/acceptance programs | Typed StoreMutation, consequent entry writes, Reported log, mutable-record copy memo, declaration references and current constant budget retained |
| D2 | `Body` is a driver query (Internal, QC1) on the retained executor | done | BodyReuse counters show actual hits across requests; Query tests62 within valid65/65; C1 key grammar | NativeBuild supplies the workspace executor; ordinary bodies schedule iteratively |
| D3 | Per-body HIR lowering and verification (R46) | carried | R104; `badd9382` 50k retained private edit: `sf-hir-lower` 235 ms + `sf-hir-verify` 538 ms, N=1 indicative | REPAIR of the existing HIR query granularity; later owner PERF-PARALLEL-001, front-end query/HIR owner. No wrong-code acceptance deferred |
| D4 | Unsupported replay shapes recompute through the same binder, counted | measured-short | Generic-instance fact edit: 3 demands, 2 binds, 1 replay; temporary trace proved Handle sharing refusal (removed) | One extra unchanged body recomputes versus the ideal two replays; no parity/output/work/capacity difference. Fine-grained sharing translation belongs to PERF-PARALLEL-001 |
| D5 | Counter `bodies-bound` (R10, §10.5) | done | BodyReuse one-body private/generic edits and request-order cases bind exactly1; comparator helper captures counters before the next request | Counters distinguish demands, binds and replay hits |
| D6 | Acceptance: one-body private edit of the 50k program through the host binds 1 body | open | | |
| D7 | R11: work and capacity replay identical fresh, incremental, CLI, host; mirWork unchanged | open | | |
| K1 | Carried (a): replayed shared-entry locals interleave exactly (cursor per touch) | done | BodyReplay local-shift sweep and canonical generic-request-order comparator; 29/29 | Entry touches carry allocation cursors; replay interleaves them before the body's own locals |
| K2 | Carried (b): lazy recording; price the phase-1 bind overhead | measured-short | R103 predecessor measurement: replay ~0.045 ms/body, bind ~0.40 ms/body, keep ~0.09 ms/body (indicative corpus average); 50k sf-bind 4,674→1,306 ms, N=1 | Write logs, copying, range encoding and claim walk run only where a product is retained. Phase-1 touch recording remains; body/shape scheduling owner PERF-PARALLEL-001 |
| K3 | Carried (c): F6 dispositions: range keys, body-local inference facts, keyed lazy declaration writes | done | R103 exact replay accepted; BodyReplay package-state/range/local-shift oracles and T1 cross-body facts, 29/29 | BodyReuse.encode/decode is the R94-a relativization owner; no parallel position mapping |
| K4 | Carried (d): `requireClaimed` without unconditional rebuilding, fail-closed kept | done | Claim walk now runs only while LogWrites keeps a product; BodyReplay state/range oracles and unsupported-value negative test, 29/29 | BND002/BND003 retained; one-shot path avoids the walk, replay rejects unmapped claims |
| K5 | Carried (e): claim completeness with imports | done | R104 permits full IncrementalParity Std pins as the oracle; BodyReuse cross-body facts exercise Std.Kernel and Std.Runtime with retained products, full diagnostics/output/work/capacity parity | Final IncrementalParity pins additionally cover Std.Memory, Std.IO, async, interpolation and published generic consumers. BND003 remains enabled for every kept product; the no-import re-commit corpus oracle is unchanged |
| I1 | R49/C4: driver `ImportLayer()` as the `LayerTable` bottom layer | carried | R104; `badd9382` 50k retained edit `sf-import-prepare` 9 ms, cold 1,528 ms, N=1 indicative (whole preparation upper bound, not isolated wiring cost) | REPAIR of the existing frozen-layer boundary; PERF-PARALLEL-001 driver/layer owner. Current exact environment fingerprint and post-header frontier stay authoritative |
| I2 | R44: bare-`fails` rounds split per SCC only with SEM413 set and site unchanged; else one node, cost recorded | done | `BodyReuseParityTests` bare-fails fact edit matches fresh (SEM127); current global node measured 0.1415 ms on that edit, N=1 indicative | R93 Q4: keep one global `HeaderBodyScc`; `binder-header-body-scc` measures it, ordinary-body reuse changes no SEM413 behavior |
| I3 | R34/R83: requested applications replay in canonical request order | done | g3 `replayed generic requests retain their canonical order across bodies`, within 29/29 (`0ffa152472ad41a4a9d9738d0bc2021b`): two generic requesters, two argument types, early and late requester edits bind 1/replay 3, native bytes/work equal fresh | Existing commit/touch sequence retained; no request-order change |
| I4 | R79: no data-dependent recursion of Internal queries; thousands-of-bodies chain test | done | BodyReuse `a call chain thousands of bodies deep replays without nesting queries`, within29/29: depth3,000, edit binds1/replays3,001 | One canonical loop, no recursive body query chain |
| H1 | T4.9: host retains products per workspace (LRU, ceiling, self-restart; R30 context) | done | R110 HostRetention3 + Query62 =65/65 (`ccb52f90e28b4aa28325e70f527b037c`); subsequent29/29 includes bounded cached generations | Explicit cached-root signal; one ordinary generation + current reaches; failure releases. Host ceiling/restart unchanged |
| H2 | Session own-product keys bind snapshot, complete authority scope and verification policy | implemented-unverified | R112/H2-SCOPE1; failing-before same-snapshot regressions0/2 (`352a652a2d2a4f23994556d33440906d`); repaired physical117/117 invalidated by concurrent docs edits (`a43dc5992f75440d94caa93843824383`) | Shared query helper uses existing DriverKey.hash and ImportScope; frozen READY re-run must supply clearance |
| H3 | R74: replay under identical current request limits, with regression | done | BodyReuse large-to-small limit test, 29/29; typed workspace key includes the complete QueryLimits record and measurement mode (R111) | Smaller limit gets a distinct executor and the clean capacity crossing |
| H4 | Plateau: `HostTests.fs` (Slice=driver), 50 edit/revert cycles, ≤ 5% heap growth after cycle 10 | done | g3 R110 HostRetention + QueryTests 65/65; TRX `ccb52f90e28b4aa28325e70f527b037c` | Four-body workload: all 50 edits bind 1/replay 3, 19 retained entries per ordinary edit; cycle-10 heap 115,289,144 bytes, later peak 115,444,208 (+0.1345%); 50k plateau remains the separate GT4 obligation |
| T1 | Comparator with reuse active: every T4.7 edit script, fact scripts as incremental steps | done | g3 BodyReuse19 + BodyReplay7 + HostRetention3 = 29/29 (`0ffa152472ad41a4a9d9738d0bc2021b`); four AUDIT T4.7 scripts + body edit + ten FRONT fact pairs + reverts | Only the spec one-body private edit requires bind=1. Instance-argument edit binds 2/replays 1: unchanged Handle fails its current sharing check; exact recomputation, comparator diagnostics/output/work/capacity parity kept |
| E1 | Identical outputs; full-diagnostics comparison vs base; corpus; suites; architecture; PerfParity | open | | |
| P1 | Indicative host A/B: 50k and bsum private edits (`-ViaHost`, heavy.ps1) | open | | |
| C3 | Stage-2 fine-grained dependencies and signature-edit fan-out | carried | R93/R104; current fixture header edit recomputes all4 bodies, private/generic edit binds1 | REPAIR of Body validity/read-answer granularity, PERF-PARALLEL-001 front-end query owner; exact stage1 remains |
| Q3 | Explain-borrow on the retained workspace executor | carried | R104/R17, with MIRQ stage5; 50k front-end upper bound at badd9382: bind1,306 + HIR235/538 ms, N=1 indicative | REPAIR of semantic request lifecycle; PERF-PARALLEL-001 MIRQ/driver owner; no second explanation route |
| R97 | Nested request accounting, limits and candidate-only retention isolation | done | Query nested isolation within65/65; cached-root candidate sweep within29/29 | API owned here; INT wires candidate calls on the combined tree |
| X1 | KILL watch (spec T4.7) | done | Approach1 = typed write log + canonical replayCommit; all comparator steps and replay oracles remain exact (29/29). No approach2 started | Sharing/unsupported misses use ordinary binding; no wrong-code acceptance deferred |

## Generation 3 scope and pending evidence

R104's lean finish carries the following priced work to PERF-PARALLEL-001:
- **Fine-grained dependencies/signature fan-out:** stage 1 is exact; a declaration/header
  edit invalidates the layer and recomputes all ordinary bodies. REPAIR of the existing Body
  validity owner, not a new binder or reuse route. Current fixture has four bodies versus
  one for its private/generic body edit; final 50k phase evidence supplies the broader cost.
- **Q3 explain-borrow workspace executor:** carried with MIRQ stage 5 (R104/R17), REPAIR of
  the existing semantic request lifecycle. Current explanation pays a separate front-end
  compilation; its upper-bound front-end cost on the 50k edit at `badd9382` is bind 1,306 ms
  + HIR lower 235 ms + HIR verify 538 ms (N=1 indicative). MIRQ/driver owns the later repair.

No second replay approach was started: the write log and canonical commit still implement
approach 1. Unsupported sharing recomputes through the same binder; parity never permits a
wrong acceptance/rejection or changed work/capacity. The original design note below records
the accepted plan; the dispositions above and these carried prices distinguish implementation
from that plan. R97 candidate wiring is integration-owned; FRONT2 supplies `Nested` and its
accounting/retention isolation tests.

Frozen code checkpoint: `check` passes (architecture gate33/33, TRX `a6bee795d01240918eac61558613901c`). Check also caught inherited raw ID constructors in BinderNodes; typed rehydration now belongs to IdentityClaim with all-domain positive/negative coverage.

READY remains pending: R112 same-snapshot authority/policy repair and its failing-before
regressions; final source cleanup/format; all IncrementalParity pins and scale; BodyReuseScale
at the final code commit; corpus; semantic/projection/binder/query/driver suites; architecture,
PerfParity and FactProducerGate; full-diagnostics comparison to `11252dda` in the detached
FRONT2 experiment; grants + numeric-policy; R111 harness-test -WithCompiler; candidate-only
ViaHost indication after the coordinator releases R13; check, commit, push and identity.
Historical host A/B is not executed under R109; the combined-tree indication and 50k memory
plateau remain INT/GT4 obligations.

## Design note

1. **Body query and key.** `Body:<pkg>/<declaration key>@<hash>`, Internal (QC1), evaluated by
   `BinderNodes.ordinaryBodies` (iterative, canonical order; R79) on the driver's executor through a
   `BodyQueries` input of the binder entry (Query.fs is below the binder). Hash = body text (exact
   characters of the declaration span) + parser and compiler identity + the **layer fingerprint**
   (Design 2) + the **sharing signature**: for each shared entry of the previous product (peeked by
   declaration key), whether the current target already holds it. Equal signature ⇒ the bind sees
   the same hits and misses ⇒ the executor's own trace replay is exact (R11, inference work and
   capacity latch included), with no per-entry work splitting. Product fingerprint = key identity.
   `BodyProduct` adds `Spellings` (shared entry → key, precomputed at capture), `Writes`,
   `Diagnostics`, `Start` (declaration offset). Miss ⇒ fresh bind, `bodies-bound` +1.
2. **Dependencies (R73 b: `Dependency = { Key: StableKey; Kind; Answer: ContentHash }`).** Stage 1
   (exact by construction): one dependency on the declaration layer: fingerprint of every
   declaration's header-level syntax (position-free), constant initializers, every bare-`fails`
   body (HeaderBodyScc inputs: its rounds consume identities), plus the ImportLayer identity
   (DRIVER `ImportScope`/imports identity) and binder route flags. Equal ⇒ the frozen import and
   declaration layers are identical including dense IDs (deterministic), so frozen identities
   need no translation. Stage 2 (Q1): the listed lookups (names ±, members, imports, conformances,
   buckets, constants, selected generic bodies) recorded at the read API with stable answers and
   frozen identities spelled by stable keys, translated on replay: a signature edit costs its fan-out.
3. **Replay = commit.** Hit ⇒ `replayCommit` (target = scope's committed spellings) maps overlay
   identities; the frame's **store write log** (new: every `LayerMap/LayerSet/LayerList` write in a
   body frame recorded as data `{ Store; Op; Key; Value }`, attributed to the innermost open entry,
   each store registered with a translator `IdentityMapping × rangeDelta`; a write to an
   unregistered store fails closed BND005) is re-applied: body writes always, an entry's writes only
   when the entry is allocated (not held), in product order (R34/R83 order kept). Entries are
   re-registered in `LayerScope` so later fresh bodies touch them. `BoundRewrite` gains a `Range`
   field: ranges inside the declaration shift by `start - product.Start`; a product naming a range
   outside its declaration keys `Start` absolutely (unsupported shape, counted). K1: `Referenced`
   records the frame's local/cleanup cursor; replay interleaves new entries' ordinals there.
4. **HIR (R46).** `HirBody:<pkg>/<decl key>@<Body key, replay map digest, lowering inputs digest>`
   (callee effects, unsafe sites, function key); non-identity map ⇒ re-lower, else rebase ranges
   (total HIR range rewriter). Per-body verifier checks cached with it; program checks stay whole.
5. **Host retention (T4.9, R30).** `LibraryMemo` gains `Workspaces`: an LRU (capacity 4) of
   `WorkspaceKey = { manifest path; loader profile; QueryLimits; measure }` → retained build
   executor, enabled by `CompileHost.serve` (and the comparator's retained context); one-shot CLI
   and `create` retain nothing (K2: no spellings/write log recorded then). `buildRootMeasured` checks
   the executor out (concurrent use gets a fresh one), `BeginRequest` (now also resets counters
   and phase records), and after a completed request sweeps entries not demanded by it (new
   `QueryExecutor.RetainCurrent()`), so only the last snapshot's products stay; an outer failure
   (cancellation, capacity, infrastructure) drops the workspace entry. Heap ceiling and
   self-restart unchanged (HOST1). R74 (option b): limits are in `WorkspaceKey`, an executor's
   limits are immutable, so a product replays only under identical limits; regression: captured
   at a large `MaxInferenceWork`, a smaller one crosses exactly as a clean compile. H2: session
   keys `Diagnostics`, `ObjectFile`, `PackageInterface`, `Manifest`, `SemanticExplanation` gain
   `@<snapshot identity + ImportScope>` (regression: one executor, two snapshots).
6. **Carried.** K3 first (prerequisites of reuse). K4: BND003 runs where a product is kept (and
   under Paranoid); replay's translation throws BND003 on any unmapped identity, so fail-closed
   holds where replay exists. I1: the binder entry takes `ImportLayer`; `LayerScope.Freeze`
   records import and declaration frontiers. I2: keep one global node (Q4); record its per-edit
   cost. Plateau: in-process retaining context, small no-Std program, compacting gen-2 GC per
   cycle, non-parallel collection; retained entry count constant from cycle 2.
7. **Tests.** New `BodyReplayTests.fs` (Slice=semantics): corpus-wide two-request replay oracle
   incl. Std-importing programs (every body replayed; BoundModule and store fingerprints equal
   fresh); cross-request R67 iii (earlier body stops creating a shape a later body reads); K1
   interleave; range-shift oracle (reflection: every range moved by the delta); write-log
   totality. New `BodyReuseParityTests.fs` (IncrementalParity API): body edit (`bodies-bound` 1),
   signature edit, import-shadowing declaration, constant value, generic body consumed by an
   instance, revert, FRONT's binder-facts pairs, an R34 multi-error program; 5,000-body chain
   (R79); R74. `HostTests.fs`: plateau, LRU eviction, failure drops retention, session keys.
   Scale pin with `bodies-bound` = 1 through heavy.ps1. **KILL:** approach 1 = write log +
   `replayCommit`; approach 2 = re-executing recorded interning requests for shared entries (write
   log for owned entries only). Two inexact ⇒ stop, keep host executor retention (whole-package
   reuse), report data; module gate ≤ 8 s.
