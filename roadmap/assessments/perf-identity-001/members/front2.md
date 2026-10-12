# PERF-IDENTITY-001 member FRONT2: completion matrix

Member FRONT2 (generation 4, phase 2): T4.7 (c) dependency recording, (d) replay of body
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
| D1 | T4.7(d) unchanged bodies replay through `replayCommit` (+ store write log), not rebound | done | Final code `ea69b0f9`: frozen focus 2,418/2,418, BodyReplay 11 and BodyReuse 21; R115 failing-before 0/3, fixed 3/3; corpus replay-price oracle 1/1 | Typed StoreMutation, total translation and canonical commit retained; recursive plans publish atomically and failed construction cannot poison descendants |
| D2 | `Body` is a driver query (Internal, QC1) on the retained executor | done | BodyReuse counters show actual hits across requests; Query tests62 within valid65/65; C1 key grammar | NativeBuild supplies the workspace executor; ordinary bodies schedule iteratively |
| D3 | Per-body HIR lowering and verification (R46) | carried | R104; final `ea69b0f9` 50k retained private edit: `sf-hir-lower`590 ms + `sf-hir-verify`595 ms, N=1 indicative | REPAIR of existing HIR query granularity; PERF-PARALLEL-001 front-end query/HIR owner. No wrong-code acceptance deferred |
| D4 | Unsupported replay shapes recompute through the same binder, counted | measured-short | Generic-instance fact edit: 3 demands, 2 binds, 1 replay; temporary trace proved Handle sharing refusal (removed) | One extra unchanged body recomputes versus the ideal two replays; no parity/output/work/capacity difference. Fine-grained sharing translation belongs to PERF-PARALLEL-001 |
| D5 | Counter `bodies-bound` (R10, §10.5) | done | BodyReuse one-body private/generic edits and request-order cases bind exactly1; comparator helper captures counters before the next request | Counters distinguish demands, binds and replay hits |
| D6 | Acceptance: one-body private edit of the 50k program through the host path binds 1 body | done | Final BodyReuseScale 1/1, TRX `d94e73c59f924135a6fb428fcaaf26d9`: bind=1, replay=4,215 of 4,216 demands; stdout/native bytes/work/capacity equal fresh | In-process retained compile context exercises the host workspace owner; actual client-host timing is separately P1 |
| D7 | R11: work and capacity replay identical fresh, incremental, CLI, host; mirWork unchanged | done | Final frozen focus 2,418/2,418, BodyReuseScale 1/1, candidate ViaHost N=5; refreshed grants then strict numeric-policy: mirWork 5,344,379, distinct 1,019,595,39 sources, 0 violations | `.buk/front2-g4/numeric-final.json`; full diagnostics unchanged from11252dda; no historical host A/B claim |
| K1 | Carried (a): replayed shared-entry locals interleave exactly (cursor per touch) | done | BodyReplay local-shift sweep and canonical generic-request-order comparator; 29/29 | Entry touches carry allocation cursors; replay interleaves them before the body's own locals |
| K2 | Carried (b): lazy recording; price the phase-1 bind overhead | measured-short | Final indicative N=1 corpus pricing: replay0.03741988112 ms/body (6,393 calls), bind0.22622671116 (14,683), keep0.05550726109 (10,935); 50k `sf-bind`4,216→1,276 ms N=1 | Logs, copying, range encoding and claim walk run only for retained products. Current replay cost includes the R115 lock; phase-1 touch recording remains with PERF-PARALLEL-001 body/shape scheduling owner |
| K3 | Carried (c): F6 dispositions: range keys, body-local inference facts, keyed lazy declaration writes | done | R103 exact replay accepted; BodyReplay package-state/range/local-shift oracles and T1 cross-body facts, 29/29 | BodyReuse.encode/decode is the R94-a relativization owner; no parallel position mapping |
| K4 | Carried (d): `requireClaimed` without unconditional rebuilding, fail-closed kept | done | Claim walk runs only while LogWrites keeps a product; final focus includes nine-domain rehydration, unsupported values, malformed-descriptor retries and simultaneous first use | BND002/BND003 retained; R115 repairs incomplete plan publication. Unsupported or incomplete translation fails BND006 |
| K5 | Carried (e): claim completeness with imports | done | R104 permits full IncrementalParity Std pins as the oracle; BodyReuse cross-body facts exercise Std.Kernel and Std.Runtime with retained products, full diagnostics/output/work/capacity parity | Final IncrementalParity pins additionally cover Std.Memory, Std.IO, async, interpolation and published generic consumers. BND003 remains enabled for every kept product; the no-import re-commit corpus oracle is unchanged |
| I1 | R49/C4: frozen whole-closure import layer as the `LayerTable` bottom layer | carried | R104/R114; final `ea69b0f9`50k retained edit `sf-import-prepare`9 ms, initial1,450 ms, N=1 indicative (whole preparation upper bound, not isolated wiring cost) | NEW mechanism, PERF-PARALLEL-001 driver/layer owner. INT494c28fe removed unused ImportLayer type/member; active Imports/DriverImportProduct/ConsumerBinding remains. Member neither wires nor reintroduces the API |
| I2 | R44: bare-`fails` rounds split per SCC only with SEM413 set and site unchanged; else one node, cost recorded | done | `BodyReuseParityTests` bare-fails fact edit matches fresh (SEM127); current global node measured 0.1415 ms on that edit, N=1 indicative | R93 Q4: keep one global `HeaderBodyScc`; `binder-header-body-scc` measures it, ordinary-body reuse changes no SEM413 behavior |
| I3 | R34/R83: requested applications replay in canonical request order | done | g3 `replayed generic requests retain their canonical order across bodies`, within 29/29 (`0ffa152472ad41a4a9d9738d0bc2021b`): two generic requesters, two argument types, early and late requester edits bind 1/replay 3, native bytes/work equal fresh | Existing commit/touch sequence retained; no request-order change |
| I4 | R79: no data-dependent recursion of Internal queries; thousands-of-bodies chain test | done | BodyReuse `a call chain thousands of bodies deep replays without nesting queries`, within29/29: depth3,000, edit binds1/replays3,001 | One canonical loop, no recursive body query chain |
| H1 | T4.9: host retains products per workspace (LRU, ceiling, self-restart; R30 context) | done | R110 HostRetention3 + Query 62 =65/65 (`ccb52f90e28b4aa28325e70f527b037c`); subsequent29/29 includes bounded cached generations | Explicit cached-root signal; one ordinary generation + current reaches; failure releases. Host ceiling/restart unchanged |
| H2 | Session own-product keys bind snapshot, complete authority scope and verification policy | done | R112/H2-SCOPE1; failing-before 0/2 (`352a652a2d2a4f23994556d33440906d`); repaired frozen g3 focus 2,415/2,415 and final `ea69b0f9` focus 2,418/2,418 include authority/policy regressions and valid neighbors | Existing DriverKey.hash, captured ImportScope and policy; earlier physical 117/117 (`a43dc5992f75440d94caa93843824383`) remains INVALID because tracked docs changed during execution |
| H3 | R74: replay under identical current request limits, with regression | done | BodyReuse large-to-small limit test, 29/29; typed workspace key includes the complete QueryLimits record and measurement mode (R111) | Smaller limit gets a distinct executor and the clean capacity crossing |
| H4 | Plateau: `HostTests.fs` (Slice=driver),50 edit/revert cycles,≤5% heap growth after cycle 10 | done | Final frozen focus 2,418/2,418, TRX `4563f849d7f7484a9b5af451559f56b2`; raw `.buk/test-artifacts/host-plateau-aabb8972253a4b46a241dc3ae7359062/host-plateau.csv` | Four-body workload: all 50 edits bind=1/replay=3,19 entries; cycle 10 heap191,873,248 bytes, later peak192,017,376 (+0.0751163%). The separate 50k plateau belongs to GT4 |
| T1 | Comparator with reuse active: every T4.7 edit script, fact scripts as incremental steps | done | Final frozen focus 2,418/2,418 includes BodyReuse 21, BodyReplay 11 and Host 3; four AUDIT T4.7 scripts + body edit + ten FRONT fact pairs + reverts | Only the spec one-body private edit requires bind=1. Instance-argument edit binds2/replays=1: Handle legitimately refuses current sharing; diagnostics/output/work/capacity parity retained |
| E1 | Identical outputs; full-diagnostics comparison vs base; corpus; suites; architecture; PerfParity | done | Final focus 2,418/2,418 (architecture, PerfParity, FactProducerGate 28); owned candidate diagnostics4,824/4,824 (Corpus4,819 + matrix4 + packages1); corpus4,791/matrix3,005/packages23: ZERO differences or missing/extra files vs11252dda; check passed architecture 33/33 | Preserved `.buk/front2-g4/diag/{before,after}.trx`, `comparison.md`, raw dumps/logs. Prior g3 explicit Corpus4,819/4,819 and IncrementalParityScale1/1 remain provenance; final BodyReuseScale 1/1 proves the repaired 50k path |
| P1 | Indicative candidate-only host timing:50k and bsum private edits (`-ViaHost`, heavy.ps1) | done | `ea69b0f9`, N=5 ordinary builds:50k edit median23,186.1837 ms [22,996.2643–23,311.1976], allocation17,220,189,784 bytes; bsum private-edit611.3799 ms [587.3753–664.4399], allocation455,211,480 bytes | Raw `.buk/front2-g4/viahost/results.json`; warm-up discarded, shared machine, phaseSplitExact=false. No SessionEdits/BaselineCompiler, no historical A/B. Own hosts stopped and R13 released; INT/GT4 own combined indication/quiet gates |
| C3 | Stage-2 fine-grained dependencies and signature-edit fan-out | carried | R93/R104; current fixture header edit recomputes all 4 bodies, private/generic edit binds1 | REPAIR of Body validity/read-answer granularity, PERF-PARALLEL-001 front-end query owner; exact stage 1 remains |
| Q3 | Explain-borrow on the retained workspace executor | carried | R104/R17 with MIRQ stage 5; final 50k front-end upper bound: bind=1,276 + HIR590/595 ms, N=1 indicative | REPAIR of semantic request lifecycle; PERF-PARALLEL-001 MIRQ/driver owner; no second explanation route |
| R97 | Nested request accounting, limits and candidate-only retention isolation | done (INT R113/R97) | Old scope11/15 (4fail), canceled-publication0/1; fixed80/80 Query including17 R113 rows and finalowning2,954/2,954. R97 four production regions use WithCandidate, focused499/499 passes actual family hits, work/bytes/diagnostics, equal/fallback limits, changed callee rejection and parent isolation | Existing Query owner REPAIR plus focused green candidate wiring, integration-record sections15/16. Full member focus is2,414 direct names plus4 explicit MIRQ replacements, zero unexplained omissions. No candidate speedup/gate claim |
| R115 | ValueRewrite metadata-plan publication and construction-failure retry | done | Final old-code probes 0/3 (`e61c034983484c6d867e4a6e56d95ee5`), fixed 3/3 (`209e7d4186a44a8e945cb15e6141f0d8`), final focus 2,418/2,418; inventory 75 unique registered CLR store schemas/91 locator-schema pairs after Action negative; replay pricing K2 | One reentrant metadata construction/lookup lock, traversal outside it; missing deferred target BND006, any construction exception clears all plans/dependencies/unsupported entries and preserves failure. Scoped coverage walks requested schema dependencies, including cycles/absent branches |
| X1 | KILL watch (spec T4.7) | done | Approach1 typed write log + canonical replayCommit stays exact: final replay sweeps/comparator,50k bind=1, full diagnostics ZERO deltas. R115 repairs publication within that approach | No approach 2, no wrong-code deferral. Unsupported sharing misses use the ordinary binder; construction failure remains failure, never identity success |

## Completed member evidence and carried work

Final source checkpoint: `ea69b0f92ada0679f2e19c5799f007b6f803b789`, git tree
`174e83be9b7826f25d10c897fd925d3fb7408706`, on the already-rebased member branch.
Generation 4 changes only the accepted ValueRewrite owner, its tests and owning documentation.
The final completion record is docs only. No golden was recaptured.

| Evidence | Actual result and preserved path |
| --- | --- |
| R115 old-code regression probes | 0/3, no skips; `.buk/test-results/e61c034983484c6d867e4a6e56d95ee5/k3nig_NULLPTRXDE_2026-10-12_10_40_41_net10.0.trx` |
| R115 repaired probes | 3/3, no skips; `.buk/test-results/209e7d4186a44a8e945cb15e6141f0d8/k3nig_NULLPTRXDE_2026-10-12_10_43_41_net10.0.trx` |
| Frozen final focus | 2,418/2,418, no skips; `.buk/test-results/4563f849d7f7484a9b5af451559f56b2/k3nig_NULLPTRXDE_2026-10-12_10_45_32_net10.0.trx`; BodyReuse 21, BodyReplay 11, Host 3, Query 62, SourceParse 3, CompilationDriver 21, IncrementalParity 28, FactProducerGate 28 |
| Complete diagnostics | Baseline and candidate each4,824/4,824; `.buk/front2-g4/diag/{before,after}.trx`. Corpus4,791/matrix3,005/packages23:0 changed,0 missing/extra. Raw before `.buk/front2-g3/diag/before`, after `.buk/front2-g4/diag/after`, comparison `.buk/front2-g4/diag/comparison.md` |
| Final replay pricing | 1/1 corpus oracle; `.buk/front2-g4/replay-price.trx`, CSV/summary/patch and `price-instrument.ps1`; N=1 indicative, actual bind/replay/keep spans only. Initial overly broad profiler anchor failed to build; preserved `replay-price-build-failure.log`, corrected in the owned experiment |
| Final 50k body reuse | 1/1, no skips, run once at final source; `.buk/test-results/d94e73c59f924135a6fb428fcaaf26d9/k3nig_NULLPTRXDE_2026-10-12_11_09_06_net10.0.trx`; bind=1/replay=4,215 of 4,216 demands; raw `.buk/test-artifacts/body-reuse-50k-f052cd197c3543ac892e4179c61f2bc2/body-reuse-50k-phases.txt` |
| Grants/numeric | Private refreshed grants pass; `.buk/front2-g4/numeric-final.json`: compliant, 39 sources, 0 violations, mirWork 5,344,379, distinct 1,019,595 |
| Candidate client/host | N=5 per cell, round 0 discarded; `scale -ViaHost -OrdinaryBuilds -Sizes 50000 -Repeat 5 -SkipRust`; default workloads scale/bsum. `.buk/front2-g4/viahost/results.json`, `summary.txt`, log. Initial missing OrdinaryBuilds guard stopped before a host/sample and is preserved in `viahost-route-guard.log` |
| Member check | `.buk/front2-g4/check-code.log`: PASS, architecture 33/33, current 10 locks/scalars, truth/format/build/diff. Final docs receive their own check before READY |

All tracked inputs, including docs, stayed frozen during every run. Both diagnostic TRXs,
raw dumps, helpers and profiler data were preserved in the assigned worktree before the
owned detached experiment was removed; no own compiler/test process remained there.
The client-host run ended with zero own hosts and released R13. Host timing is candidate-only
and indicative on the shared machine; phase groups may overlap (`phaseSplitExact=false`).
Historical host A/B is not executed under R109. GT4 owns the separate quiet-machine 50k/50-cycle
heap and timing gates; the four-body regression is not that gate. R111 harness 71/71 and g3
numeric/focus/corpus/IncrementalParityScale evidence remain valid dated provenance, not invented
new runs. The previously invalid physical 117/117 remains invalid.

R104 carries these priced tasks to PERF-PARALLEL-001:

- D3: whole-package HIR remains590+595 ms on the final retained 50k edit (N=1 indicative),
  a REPAIR of existing HIR query granularity, owned by the front-end query/HIR owner.
- C3: stage 1 validity is exact; a header edit rebinds all 4 fixture bodies instead of the
  private edit's1. Fine lookup-answer/signature fan-out granularity is a REPAIR of Body validity.
- I1/C4: active import preparation costs9 ms on the edit,1,450 ms initially (N=1 indicative,
  whole preparation upper bound). Frozen whole-closure bottom-layer wiring is a NEW mechanism
  for the driver/layer owner; INT removed the dormant API under R114. This member did not wire it.
- Q3/R17: explanation still pays a separate front-end; the final 50k upper bound is
  bind=1,276+HIR590+595 ms (N=1 indicative). REPAIR of the semantic request lifecycle, MIRQ/driver owner.
- D4: generic-instance edit binds2/replays=1 rather than the ideal1/2; one extra unchanged
  Handle body recomputes after a legitimate sharing refusal. Exact parity is retained; the
  front-end sharing/translation owner carries the measured remainder.

The member READY checkpoint left R97/R113 explicitly **integration-only and pending**;
it did not clear that scope. After merging, INT confirmed and repaired the Query budget and
canceled-record producer, then completed the focused R97 production wiring. Sections15/16
of the integration record hold the before/fixed/broad proofs and exact test names. The matrix
above is the final combined-tree disposition; the original member checkpoint remains provenance.
One replay approach remains; no wrong-code acceptance, weaker verifier or budget increase is carried.

Final integration repair R119–R124 completes the retention owner, canonical Body
prefixes, ordinary edit-capacity matrix and failed-workspace accounting. At source
`22e0f2ce`, the exact broader owning selection passes **1,048/1,048**, including
all 152 repair-focus rows and all 3 previously failing StableTypeKeys replay oracles.
Every prior failure remains recorded. These are repairs of implemented scope;
the priced finer-dependency/HIR/import carries above remain unchanged. Exact
commands, native capacity/cleanup matrix and evidence are in
[the final repair record](../integration-record.md#23-final-repair-owning-proof).

## Design note

1. **Body query and key.** `Body:<declaration key>@<input hash>`, Internal (QC1), evaluated by
   `BinderNodes.ordinaryBodies` (iterative, canonical order; R79) on the driver's executor through a
   `BodyQueries` input of the binder entry (Query.fs is below the binder). FunctionKeys owns the
   complete package/module/type/conformance/default prefix at completed headers (R121); the
   existing discarded frame keeps those reads observational (R124). The hash binds body lexemes
   and the complete declaration-layer/import/authority/route fingerprint. A hit separately
   checks the current sharing signature and constant budget. Equal sharing preserves the bind's
   hits/misses and the executor's exact ordered trace replay (R11), with no per-entry work splitting.
   Product fingerprint = key identity.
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
