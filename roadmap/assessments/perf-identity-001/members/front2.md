# PERF-IDENTITY-001 member FRONT2: completion matrix

Member FRONT2 (generation 1, phase 2): T4.7 (c) dependency recording, (d) replay of body
products across requests; T4.9 host retention and memory plateau.
- Branch `slice/perf-identity-001-front2`, base `737476b3` (PHASE1 MERGED; rebased onto
  PHASE1 BASELINE at GO, R90). Tier C. Review surface: query families and replay exactness
  across requests, host retention.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| C1 | T4.7(c) `Body` product records observed dependencies; generic (stable key x product kind, R73 b) | open | | Design 2 |
| C2 | Structural interned-shape reads are key references re-interned on replay, not dependencies (R67 ii) | open | | |
| D1 | T4.7(d) unchanged bodies replay through `replayCommit` (+ store write log), not rebound | open | | Design 3 |
| D2 | `Body` is a driver query (Internal, QC1) on the retained executor | open | | Design 1 |
| D3 | Per-body HIR lowering and verification (R46) | open | | Design 4 |
| D4 | Unsupported replay shapes recompute through the same binder, counted | open | | |
| D5 | Counter `bodies-bound` (R10, §10.5) | open | | |
| D6 | Acceptance: one-body private edit of the 50k program through the host binds 1 body | open | | |
| D7 | R11: work and capacity replay identical fresh, incremental, CLI, host; mirWork unchanged | open | | |
| K1 | Carried (a): replayed shared-entry locals interleave exactly (cursor per touch) | open | | |
| K2 | Carried (b): lazy recording; price the phase-1 bind overhead | open | | |
| K3 | Carried (c): F6 dispositions: `TypeSyntax.Resolved` re-keyed (declaration key + body-relative position); `ExpressionInferenceFacts` body-local; post-freeze writes before the freeze or keyed | open | | binding (R83 F6) |
| K4 | Carried (d): `requireClaimed` without the rebuilding walk, fail-closed kept | open | | |
| K5 | Carried (e): corpus-wide re-commit oracle extended to programs with imports | open | | |
| I1 | R49/C4: driver `ImportLayer()` as the `LayerTable` bottom layer | open | | |
| I2 | R44: bare-`fails` rounds split per SCC only with SEM413 set and site unchanged; else one node, cost recorded | open | | recommend one node |
| I3 | R34/R83: requested applications replay in canonical request order | open | | |
| I4 | R79: no data-dependent recursion of Internal queries; thousands-of-bodies chain test | open | | |
| H1 | T4.9: host retains the last successful snapshot's products per workspace (LRU, ceiling, self-restart; R30 context) | open | | Design 5 |
| H2 | Session constant keys keyed by snapshot and authority (DRIVER F5) | open | | |
| H3 | R74: replay under the current request's limits, with regression | open | | option: identical limits |
| H4 | Plateau: `HostTests.fs` (Slice=driver), 50 edit/revert cycles, ≤ 5% heap growth after cycle 10 | open | | |
| T1 | Comparator with reuse active: every T4.7 edit script, fact scripts as incremental steps | open | | |
| E1 | Identical outputs; full-diagnostics comparison vs base; corpus; suites; architecture; PerfParity | open | | |
| P1 | Indicative host A/B: 50k and bsum private edits (`-ViaHost`, heavy.ps1) | open | | |
| X1 | KILL watch (spec T4.7) | open | | Design 7 |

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
