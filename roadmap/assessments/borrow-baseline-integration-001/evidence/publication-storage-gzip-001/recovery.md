# Oracle gzip transport and offline evidence recovery

This isolated package implements the owner's BR36 four-artifact representation
choice. The original Oracle source head remains
`c00aee7275ff13c7e6694911c4e8982a4d905496`, tree
`8d44331ca0e6f61b0c9b5ef380bb9c0ef05dda39`, above base
`f542889c50698bcf42873b74bb2dd5ba39918eeb`.

[The manifest](compressed-transport-manifest.json) binds the new head/tree,
54-row original/gzip map, both bundles, all four logical/delivered paths and
original image identities. [The transformation proof](transform-proof.json)
records exact metadata, ordered parents, non-target leaf entries and unaffected
directory objects for every commit. [The logical evidence proof](logical-evidence-proof.json)
records every one of the 2,199 original evidence files and unchanged historical
JSON source identities. [The reachable size proof](reachable-size-proof.json)
covers the complete reachable graph, including base history and standard LFS
pointer candidates. These are storage observations; existing compiler/runtime
observations retain their original source, image, driver, policy and result IDs.

The isolated `transport/` and ordinary `fresh-clone/` checkouts contain the
candidate. The clone used `--no-local` and has no object alternates. The transport
script and its actual output are retained as [transport.py](transport.py),
[transport-run.log](transport-run.log) and
[transport-command-result.json](transport-command-result.json). The original
archive and the prior LFS map/proofs/failed-upload record remain intact. No
compiler, native image, harness, measurement, LFS service or remote reference
was operated during this storage task.

## Materialize an original image with standard tools

Each manifest `llvm` row maps one original `libLLVM.dll` evidence path to its
`libLLVM.dll.gz` delivery. All four deliveries contain the same complete payload.
Use a new empty recovery directory outside the checkout, copy one delivered
gzip there, and use Python's standard gzip module:

```powershell
Copy-Item -LiteralPath <delivered-libLLVM.dll.gz> -Destination <empty-recovery-directory>/libLLVM.dll.gz
python -m gzip -d <empty-recovery-directory>/libLLVM.dll.gz
Get-Item -LiteralPath <empty-recovery-directory>/libLLVM.dll | Select-Object Length
Get-FileHash -LiteralPath <empty-recovery-directory>/libLLVM.dll -Algorithm SHA256
git hash-object --no-filters <empty-recovery-directory>/libLLVM.dll
```

Replace angle-bracket placeholders with explicitly chosen paths. Do not use
PowerShell text redirection for DLL bytes. The expected fully materialized
length is **108,977,152**, SHA256 is
`1369ddbef3d965397138e892953d3b34053bd70a95d7c03ddbbda77f33199cf1`,
and raw Git blob is `e128d4d8b627dd2f3f3fff835b41473765183463`.
The delivered gzip is **34,983,189** bytes, SHA256
`9926f6be099dba7ab517dfaf8fdb4d4b57465b9374dd622fc582793674ea668f`.
The task actually streamed and verified full standard decompression of every
delivered path; it also compared their raw bytes against the original Git blob
while checking all 2,199 logical files. Recovery never executes these historical
images and adds no production loader, decompression path or codec.

## Recover either history locally

Both bundles exclude earlier base history. Use a separate recovery repository
that already contains the exact prerequisite, verify bundle SHA256/length against
the manifest, and then inspect it with standard Git:

```powershell
git cat-file -e "f542889c50698bcf42873b74bb2dd5ba39918eeb^{commit}"
git bundle verify <original-history-c00aee72.bundle>
git bundle list-heads <original-history-c00aee72.bundle>
git bundle verify <oracle-gzip-publication.bundle>
git bundle list-heads <oracle-gzip-publication.bundle>
```

The preserved original bundle is **49,998,969** bytes, SHA256
`c0abd53fd369f0c576dda8c8dbb0ff97a1036f33af8c100117e7bf33953fbe30`.
Its sole advertised original head is c00aee72; the compressed bundle's exact
head, advertised branch and SHA256 are in the manifest. The CSV gives a complete
one-to-one mapping of all 54 original commits. Unchanged commits before the first
LLVM evidence entry retain their original IDs. Historical source IDs inside
evidence are not rewritten to mapped commits.

Keep original raw-image recovery history separate from publication ancestry.
The candidate's reachable graph excludes the oversized raw image and the former
LFS pointer. The original archive is itself an ordinary Git-sized recovery
artifact; its packed internal history does not become reachable Git ancestry.

## Review boundary

This is READY for the existing independent tooling reviewer. INT remains at its
pre-transport head/tree with the same index bytes. Independent tooling review
and explicit coordinator adoption GO remain required before a no-ff integration.
No remote delivery, integration, receipt, final Tier-C review or Sprint completion
is claimed. The previous LFS upload remains failed, and authoritative Sprint 1
measurements/readiness still require actual PR78 landing and the remaining gates.
