# CORE-IO-001 — sequential direct IO acceptance

This inventory follows the roadmap's independently eligible sequential product
lane and product-plan task 2.2. Its first slice is the explicitly frozen Rift
Boolean-output composition; it does not claim the whole IO or path lane.

## Rift direct report — current candidate

Rift writes its fixed report through existing Output.Write, WriteBoolean and Write.
It no longer creates an owned Json Document or accepts storage solely for reporting.
The redundant WriteReport helper and Json dependency are removed; the package lock
was regenerated through the repository resolver. Json itself remains available for
its distinct owned-materialization behavior. Rift's source-free package inventory
and authenticated dependency list match the smaller graph.

Successful bytes remain exactly `{"equal":true}\n` or `{"equal":false}\n`, with
exit codes 0 and 1. Each sink failure still propagates through the existing
ConsoleError-to-RiftError conversion. The product entry's operational-failure policy
is unchanged. Streaming preserves the previous lack of atomic-output guarantees;
no new general serialization family, buffer or dependency was added.

Three native probes read the actual product source and replace only its entry to
call the private Report through a noalloc boundary. This establishes the transitive
compiler allocation ceiling for that call, not a measurement of unrelated process
startup allocations. True and false compare raw stdout bytes and exact exit codes.
The failure probe successfully closes only its own child-process stdout, then
requires the exact Console.WriteFailed branch; setup failure, unexpected success
and other failures cannot produce its expected result. It proves first-write
failure propagation, not every partial-write position or an atomic report.

The existing file/directory black-box corpus and same-process published-bundle
source-free compilation fixture remain. That source-free fixture compiles; it is
not a fresh-process native consumer run. The native probe contains a Linux close
branch, but current evidence is Windows execution only.

Initial four checks failed (`db4c2bff93f34ce797d7034786d528dd`): the temporary raw-FFI
probe lacked its explicit authenticated authority, and the product fixture still
requested Memory after removing its last dependency path. The probe now declares
its Main raw-FFI scope and obtains authority through the existing service owner;
the product grant list matches resolved dependencies. Review also replaced decoded
stdout comparison with raw byte comparison. All four repaired checks passed with
zero skips and clean Release (`60cbe72b5af44789aadb932a38548d28`). Independent final
review, identity reconciliation and terminal stdlib-core S3 remain required.

## Remaining work

Shared short-read/write algorithms, bounded buffers and partial-output failures
remain task 2.2 work. Path/OsString constructors, allocation-free owner-backed
AsView and retirement of OpenOwned remain task 2.1 work. In particular,
Args.Current's frozen startup-owned borrow cannot be replaced by an implicit owned
snapshot; explicit Args.ToOwned owns that cost. Current Windows native argument
views lack the required provenance evidence, and the existing target implementations
still need reconciliation with that startup contract.

Iterator materialization, source-free distribution, bounded queries, closure
acceptance, runtime/Once and Linux obligations remain open in their existing owners.