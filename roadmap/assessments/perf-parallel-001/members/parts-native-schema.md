# Settled native object schema, S5-R13/S5-R17

S5-R17 accepts this exact seam for PARTS/FRONT5/MIR5 before native schema source
edits. Generation2 implements the source schema as WIP; executed native and
cache proof remains open. PARTS owns ordered
sets, backend/driver/staging consumers and authenticated store wire migration;
FRONT5 owns immutable payload backing/interning and retention lifecycle; MIR5
owns request Work/Shares and R101 capture/replay/dedup. Existing capacities,
authority brackets, physical-hit policy, failure and parent backing stay fixed.

## Managed types and ownership

Propose `Buk.Codegen.NativeObjects` after Codegen admission and before
EmissionPlan, with a hidden ordered-set representation. Reuse the existing
`Buk.Base.ImmutableBytes` payload owner (`Primitives.fs`): ofArray freezes once,
AsSpan exposes read-only access, and ToArray gives a consumer's mutable copy.

```fsharp
type NativeObjectSet     // opaque canonical immutable list of bindings

type CleanupWorkOperation = { TypeKey: string } // original charged occurrence
type CleanupOwnerWork = { Owner: string; Operations: CleanupWorkOperation list }
type CleanupWorkReceipt = CleanupOwnerWork list

type NativePartitionObject =
    { PartitionKey: string
      CodegenIdentity: ContentHash
      ImageIdentity: ContentHash
      Image: ImmutableBytes
      CleanupWork: CleanupWorkReceipt }
```

Partition keys are `support`, then `bucket-000` through the selected count minus
one in numeric order. The first count is always at least one; support does not
enter the function count. ImageIdentity is the emitted bytes' SHA-256;
CodegenIdentity is separate and binds all consumed physical inputs. Cleanup
receipts belong to bindings, not to payload identity: two policies can produce
equal bytes without equal work or authority. Operation type keys come from the
existing stable type-key owner; any additional context necessary to identify
the actual charge must be added here before sealing the contract.

Exact proposed module API:

```fsharp
NativeObjects.createSet : NativePartitionObject list -> Result<NativeObjectSet,string>
NativeObjects.entries : NativeObjectSet -> NativePartitionObject list
```

ImmutableBytes.ofArray seals owned bytes once; FRONT5 fixes the measured
interning/lifecycle mechanics. No accessor returns a retained mutable array or
mutable array of bindings. Stream.Write(image.AsSpan()) materializes without
copying or handing retained storage to a caller; ToArray is used only where a
consumer requires mutable bytes. createSet verifies unique keys, canonical order
and image hashes; it grants no Codegen or cleanup admission. Backend returns the
set only after EmissionPlan's complete merge/check. No second byte wrapper.

FRONT5 may reuse sealed payload instances by content identity across live
products, using a bounded or live-product-owned index. It must not attach
request work, shares, authority, semantic backing or unbounded history to that
pool. Products64/Workspaces4, LRU behavior and failure cleanup stay unchanged.

## Consumer field migration

- BackendArtifact: replace ObjectBytes with `Objects: NativeObjectSet`; retain
  explicit inspection texts/counts. Every inspection must describe the complete
  ordered plan; preserve valid LLVM inspection output rather than concatenating
  incompatible modules into a file that pretends to be one LLVM module.
- LibraryProduct: keep `Bundle: byte array`, replace Object with
  `Objects: NativeObjectSet`. Private PackageProduct similarly retains Receipt
  and Objects; immutable payload sharing is FRONT5's mechanism.
- Compiled-library/build artifacts: replace ObjectPath with
  `ObjectPaths: string list`, ordered by set membership; NativeBuild uses these
  paths for link leases and write-if-changed staging. Public byte-returning
  consumers receive their own copy or migrate to explicit ordered objects.
- Work/Shares remain per compilation product and target-qualified until MIR5's
  R101 proof/ruling. A payload hit cannot substitute another product's work.

## Authenticated storage

Add store role Partition. Its receipt binds PartitionKey, CodegenIdentity and
the full immutable CleanupWorkReceipt, authenticated with the payload bytes.
Partition keys also bind compiler identity, toolchain leases and plan policy;
jobs and paths do not enter them. Library/executable receipts replace the
historical single payload pairing with an ordered list of partition cache-key
and payload-identity references. Link receipts retain their existing meaning.
Missing/older/unverifiable partition work or mismatched payloads cause a
miss/refusal; no fabricated zero receipt. All tentative new partition objects
wait for the global cleanup check before any store/product/output publication.

Follow the store owner's style for exact wire case/field names and version;
implement one schema with no compatibility reader. EmissionPlan enforces the
complete expected set and original global budget before any publication. Owner
keys identify stable content definitions; add actual-charge context if TypeKey
alone cannot distinguish a charge. INT reconciles regions and proves exact
physical-hit/work/output/cleanup parity. This seam does not claim R125 sharing
or heap acceptance until the original census/probe runs.
