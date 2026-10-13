# FRONT5 R125 retained-root census

13 October 2026 (Asia/Tbilisi), frozen code `94b677852d9cbd273591b972a807776a1b762334`,
tree `166db57e96fc0dc7edf57059ff92ba89ba5222bd`. Attribution only; no retention
policy, capacity, work receipt, authority or payload representation was changed.

The original GT4 50k source and all 50 distinct private variants were checked
against their source hashes. The existing `scale` harness generated/authenticated
the identical base fixture, then the original variants were installed in that
owned fixture. The ordinary `grants -Manifest` command initially refused the
ignored manifest; its failure is preserved. Default tracked Std grants and the
scale harness's bounded generated-fixture grant route passed. No grant guard was
bypassed. N=1 scale setup is indicative preparation, not an A/B timing claim.

The ignored friend probe calls the same `NativeBuild.buildWithSessionMeasured`
owner with one memo, 64 physical products and four workspaces. All 50 edits bind
one body/replay 4,215; all edit/revert runtime stdout and exit oracles pass; all
50 reverts have one executable hash. Source is restored on exit. The original
server-GC/LOH CompactOnce/two forced blocking compacting gen-2 collections with
finalizer wait and GetTotalMemory protocol is unchanged. DPC=2 and the heavy
wrapper were used; the owned process exited and slot released at 00:34:18 +04.

| Measurement | Cycle 10 | Cycle 50 | Change |
| --- | ---: | ---: | ---: |
| Compacted managed heap | 350,259,496 | 460,674,512 | +110,415,016 bytes (+31.523775%) |
| Physical product reachable byte arrays | 32,414,125 | 142,423,045 | +110,008,920 bytes |
| Product slots (capacity 64) | 20 | 60 | +40 |
| Work graph reference objects | 43 | 123 | +80 |
| Query graph reference objects | 6,601,778 | 6,601,778 | constant over all cycles |
| Admission/wire/fact/index/layer graph reference objects | 130,174 | 130,174 | constant over all cycles |

The physical byte increase accounts for 99.632209% of measured heap growth.
`LibraryCompilationMemo.retain` keeps a private whole-object array per distinct
successful product; each additional object here contributes 2,750,223 bytes.
The owning repair remains physical payload representation/sharing through the
settled immutable NativeObjectSet schema (S5-R13/R17), with independent work and
authority. This is a REPAIR; bounded warming is unnecessary to explain this run.
No payload interner, capacity reduction, hit-policy change or native schema was
implemented here. The <=5% gate remains failed, and eviction/cancel/failure
matrices remain open.

After the protocol's final sample, separate ordered release measurements give
438,550,944 -> 163,691,616 bytes after workspace release -> 20,853,832 after
physical products plus their work -> 11,429,664 after remaining memo/admission
release. The additional initial compaction drops temporary cycle-end backing;
it does not replace the controlling cycle-50 sample. Shared backing is attributed
according to release order. The graph inspector is diagnostic reflection in
ignored scratch only: exact reachable byte-array lengths/string lengths and
reference counts, overlapping category roots plus union deduplication, runtime
handles/reflection metadata excluded. Reference counts are not object-size
estimates, and no production fingerprint/admission uses this inspection.

Raw files under `.buk/front5-g3/census`: `metadata.json`, `cycles.jsonl`,
`summary.json`, `attribution.json`, `release.json`, `warm.json`,
`run-authenticated.log`, `prepare-authenticated.log`, `tracked-grants.log`,
`scale-setup/results.json`, and exact `Probe.fs`/`Inspect.fs.inc`/scripts.
The expected exit 1 records the heap miss; every compiler/runtime oracle passed.
