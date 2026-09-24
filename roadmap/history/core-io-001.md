# CORE-IO-001 — sequential direct IO acceptance

This inventory follows the roadmap's independently eligible sequential product
lane and product-plan task 2.2. Its first slice is the explicitly frozen Rift
Boolean-output composition; it does not claim the whole IO or path lane.

## Current frontier — 2026-09-07

Published through `6bf09679`: Rift direct output, associated errors, Reader,
ReadUpTo, ReadExact and bounded generic inherent conformance/prerequisite support.
The latest semantic-panic-trap checkpoint records 1,455 full-suite passes,
106 HIR / 156 MIR / 30 LLVM checks and native exit 42, zero skips.
[The current reconciliation](strategic-reconciliation-6bf09679.md) verifies the
earlier safety repairs and records a distinct returned-borrow/store interaction,
native process ownership gaps and an implied-interface-prerequisite rejection.
The live roadmap schedules those repairs and CORE-IO-002/003 next.
The extended goal also completes named-constant prerequisites before new numeric
Std uses and the final whole-Std migration in
[the modernization plan](../stdlib-modernization-plan.md). IO need not await full
Scratch/runtime completion; existing caller-owned buffers remain the boundary.

Next product increments: CORE-IO-002 Writer/WriteAll and CORE-IO-003 Copy over
caller-owned buffers, through existing Sys/Platform owners. Exercise asymmetric short reads/writes,
zero progress, empty buffers, oversized counts, partial output, later owned
read/write failures and exact cleanup. Native writable-file finalization follows
these increments. No hidden scratch or buffering abstraction is required.
Bounded generic inherent-member normalization is published; implied assumption
proof remains a separate repair. The roadmap owns live priority.
Path/startup and full artifact/runtime obligations remain separate below.

## Generic inherent conformance owner arguments — published `6bf09679`

The safety repairs published as `b4976dcb` / `26140de7`, and closure admission,
failure context and collector repairs as `0ea71e27`. This slice implements ordinary
generic Reader-adapter conformance with exact owner-argument substitution and
declaration/application identity. The existing owner matcher and function
application cache in Binding remain the producers; HIR/MIR and published generic
reconstruction must consume the resulting mapping through their existing routes.
No forwarding method, signature-only identity rewrite or name-based fallback is
allowed. The recorded SEM100 fixture with `Item = i32` and an i32 inherent result
is a valid limitation case, not an incompatible-contract negative.

| Interaction | Binary acceptance |
| --- | --- |
| Owner parameters | Renamed, swapped, nested and concrete owner arguments preserve exact associated results and distinct instantiations |
| Generic methods and constraints | Method arguments remain separate from mapped owner arguments; unsatisfied/mismatched contracts reject without erasing constraints |
| Reader adapter | Direct Read and constrained ReadUpTo use the same inherent implementation; distinct associated errors and success values are checked separately |
| Application identity and projection | The selected target has its real declaration/application record; source-present and source-deleted generic consumers agree |
| Existing neighbors | Non-generic and explicit-conformance implementations retain their behavior; incompatible results reject; interface default bodies retain the existing SEM109 admission gate |

The selected terminal profile is `semantic-panic-trap`, after three independent
read-only reviews including source ergonomics and projection/phase boundaries.
The focused matrix, including repaired existing neighbors, passes 36 tests with
zero skips. Owner arguments are normalized
through Binding's existing matcher and application cache, including renamed,
swapped, nested and concrete heads and distinct method arguments. Imported
applications keep their allocated identities. Unused conformance recipes remain
authenticated without requiring an unrelated concrete method instance; invoked
recipes require their exact concrete implementation and complete slot contract.

Real Std.IO consumers export Adapter in a separate library, execute, delete both
producer and consumer source files, then compile from published bundles and execute
again. Distinct failures retain payloads 17 and 25. A real one-byte file read
produces byte 42, preserves the second sentinel and reaches EOF. An unused
conditional conformance does not constrain the independent inherent member.
Recursive prerequisite implication has the same scoped proof through publication.
These are Windows executions with same-process compilation, not fresh-process or
Linux artifact qualification.

Conditional conformances admit only generic/constructor heads, direct conformance
parameter subjects and argument-free interfaces. Their prerequisites are carried
through Semantic/HIR/MIR and the authenticated conformance wire record. Callable
requirements are proved from the current declaration's assumptions and nominal
conformances, including recursive implications; sibling assumptions and cached
applications cannot supply missing authority. HIR/MIR mutations reject removed
prerequisites and bare-parameter heads; projection rejects a removed prerequisite
or one attached to the wrong valid parameter. Instantiated MIR rejects wrong
owner arguments, missing exact applications, foreign recipe parameters and
incompatible results. Borrowed Span results over an owned fixed array retain
their inferred backing and reject conflicting whole-owner Change.

The initial S1 run exposed explicit-conformance parameter classification,
generative-domain validation and opaque static-dispatch regressions. The repairs
preserve explicit conformance parameters separately from method parameters,
reuse authenticated domain validation and resolve opaque calls through their
existing static implementer. The focused run includes those existing neighbors
and nested application expansion with and without its required nominal evidence.
Failed S1 evidence remains retained; terminal validation covers the final tree.
The repaired S1 checkpoint passes 1,452 tests without skips. A subsequent
independent mutation reproduced altered unused recipe origins on a concrete
conformance with a generic method. MIR now preserves the exact declaration and
arguments in its existing authority record; missing or different declarations
and changed owner arguments reject even when no interface call executes.

The File fixture's explicit resource owner and CloseReader helper accommodate the
existing nested-field transfer boundary; they do not implement Reader conformance
or establish general generic-adapter cleanup ergonomics. Generic non-view result
relation inference is not expanded. Interface default bodies, broader conditional
shapes and general associated-type completion remain outside this checkpoint.
Earlier failed fixture and implementation runs remain retained. The matching
receipt owns final independent review, terminal counts and publication identity;
the successful counts and verified publication are recorded above.
Writer/WriteAll/Copy, path/startup, full artifact qualification and Runtime remain
subsequent work. That implementation session stopped after verified publication.

## Rift direct report — published b1991708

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
zero skips and clean Release (`60cbe72b5af44789aadb932a38548d28`). Three independent
reviews cleared the repaired candidate. Terminal stdlib-core S3 passed 1,201 tests
with zero skips (`e620992f0f2345dc96ec9e641a2a6d2c`), 75 HIR, 100 MIR and 30 LLVM
checks, plus native exit 42. Publication `b1991708212c48f7b1a35754bd02d2a7bbdc8436`
was verified against origin/main with a clean checkout.

## Associated-error prerequisite — published dd62ff92

The shared Reader contract requires a generic operation to propagate `R.Error`
without a forwarding catch or an alternate callback protocol. Binding previously
rejected that signature with SEM103 and rejected associated method signatures.
The candidate represents a constrained associated projection through the existing
type-application transport: its template is the exact associated slot, and its
arguments are the subject followed by interface arguments. `R.Error` and `S.Error`
therefore remain distinct. No constructor role or runtime layout is manufactured.

Header resolution and constrained method calls use the same interned identity.
Ordinary explicit/default conformance mappings resolve once, in interface
declaration order, and final conformance verification reuses them. Concrete
instantiation selects the exact conformance and substitutes its parameters in
the associated binding. Binding, HIR, MIR and package preparation use their
existing conformance owners. The authenticated Iterator inference exception
remains late; general associated items are not inferred from method bodies.

HIR/MIR require exact slot shape and the relevant subject constraint, reject
runtime definitions, field/case mappings and Concrete projections, and keep
failure-signature and failure-edge checks. Metadata membership is indexed rather
than scanning all constraints for each application. Associated slots cannot be
used as constructors, including serialized constructor-hole metadata. Binding
rejects unresolved recursive defaults, including a cycle inside a zero-length
fixed array; a later associated declaration cannot normalize an earlier default.

Focused checks passed 43/43 with zero skips and clean Release
(`d791efe512ff419c91c294ece16b4476`). Native success and typed failure require
different exits, 42 and 43. A conformance-owned generic implementation with
`Item = T` executes at bool and i32; ordered defaults, exact generic results and
caught failures have native checks. Missing/duplicate/ambiguous mappings and
interchanging two subjects' associated types remain rejected. Twenty HIR/MIR
mutations check metadata shape, runtime storage, constructor holes, relevant
constraints and failure transport; serialized constructor-hole emission is also
rejected.

The ordinary-package and source-deleted consumer each require separate exact
payloads 20 and 22 from two Reader implementations. Producer and application
source files are deleted before compiling supplied consumer bytes from published
metadata, linking and executing. This remains same-process Windows evidence;
fresh-process distribution and Linux execution are not established.

Initial evidence included a sum-only assertion that could miss exchanged
payloads; review required and received separate value assertions. A recursive
default was initially admitted and now has a binding rejection check. A new
generic inherent-member fixture exposed the existing SEM100 limitation: owner
applications use distinct declaration/conformance parameter identities, and
method selection still assumes an unsuitable generic prefix. Its rejection is
recorded at that checkpoint; the bounded owner-argument mapping repair published
later as `6bf09679`, described above.
The canonical concise-conformance contract is unchanged. No forwarding method
or signature-only function-identity rewrite substitutes for that repair.

This is a bounded compiler prerequisite, not shared short-read acceptance or
general associated-type completion. Three independent targeted rereviews cleared
the repairs. Final Release built with zero warnings/errors; all 607 affected
semantic, HIR, MIR and projection checks passed with zero skips
(`9029f1c8bd9849ccab0167f723ee5f85`). Identity reconciliation and terminal
stdlib-core S3 passed 1,237 full-suite tests, 95 HIR, 120 MIR and 30 LLVM
checks with zero skips, plus native exit 42. Publication
`dd62ff92d11dc49b2cb90365bd6012f04f272a51` was verified against origin/main.
Full-suite evidence: `fbacd4760d5a4c0a8a8b902a6c678f5f`.

## Shared fill-or-EOF reads

Std.IO owns Reader and ReadUpTo. Platform File conforms through its existing
single-read operation on both targets. ReadUpTo fills the caller's destination
or reaches EOF; positive short reads advance within that extent. It reuses
MutableSpan.Mut and SplitAtMut, adds no scratch storage or allocator, and
propagates the exact associated error directly. Reader's behavioral contract
forbids retention or replacement of the supplied backing; Change alone does not
prove descriptor equality or an arbitrary implementation's allocation ceiling.

Rift now fills both comparison buffers before comparing counts. The deterministic
native interception fixture gives the two files different 3/7-byte partitions,
proves interception through exact trace markers, checks empty, partial, 256-byte
boundary and multi-buffer inputs, and injects an identified later read failure.
The ordinary file/directory corpus also executes a separately compiled and linked
consumer of published bundles and compares its output and exits.

The safe scripted Reader fixture checks exact bytes and sentinels, no call for an
empty destination, EOF, full reads, later Native(23), and parent reuse after
success/failure. Its late-error case also executes through published Std.IO
metadata. An oversized count requires Panic exit 101 and a nonthrowing cleanup
trace after a fresh parent reborrow with the expected extent. This bounded trace
does not establish arbitrary backing equality. All such native evidence is
Windows and same-process compilation; neither source deletion in these fixtures,
fresh-process distribution, nor Linux execution is claimed.

Retention probes exposed missing MIR loan tracking for direct intrinsic results,
nested aggregates around materialized loans, and selected repeated elements.
The existing createBorrowFacts owner now shares result-path traversal and carrier
selection between compiler-known loan issuance, local propagation and field
escape checks. It preserves field/case/index suffixes, existing SplitAtMut affine
disjointness and raw-pointer provenance checks. Repeated values use a bounded
range carrier rather than enumeration. Scalar observations and independent
selected fields remain admissible.

Source checks cover direct, aggregate, nested, aliased and repeated retention,
independent-field/scalar positives, and parent reborrow last use. MIR mutations
start from admitted bodies, preserve product and tag-proven sum typing, assert
one changed store, and distinguish borrowed from independent selected results.
An invalid transfer-placement neighbor retains its earlier MIR056 gate rather
than bypassing it to reach a borrow diagnostic.

At the ReadUpTo publication (`9c3be17f`), ReadExact was still pending; the next
section records its subsequent publication. WriteAll/Copy, partial output,
path/startup work remain open. The later generic normalization publication is
recorded above.
The ReadUpTo stdlib-core checkpoint passed 1,267 full-suite tests with zero skips;
its independent reviews, exact terminal lanes and identity remain in its receipt.

## Shared exact-read and owned failures — published bbfa2ad7

ReadExact reuses the shared fill operation, succeeds with Unit for a complete
destination, and distinguishes UnexpectedEof(initialized prefix count) from
Reader(original associated error). Empty buffers make no read calls. Partial
writes and reader advancement are not rolled back. The error wrapper transfers
Copy, MoveOnly and MustDrop payloads without adding a cleanup policy. The
algorithm adds no scratch storage and retains the Reader effects plus the
shared invariant Panic for oversized counts.

The executable consumer exposed two compiler producer/accounting defects.
Ordinary Copy tuple binding emitted an unnecessary retiring statement; binding
now consults the existing Copy owner before emitting it, preserving non-Copy
split-view retirement. An outgoing MustDrop failure envelope remained counted
as an unresolved local at Primitive admission. Return and failure now share
the existing checked local handoff, preserving borrowed authority, Change
restoration, unrelated ownership and armed cleanup requirements. Neither repair
changes generic capsule decoding, HIR admission or canonical ownership rules.

The 16-row IO fixture covers full/short reads, partial and immediate EOF, empty
buffers, exact native error 23, oversized-count Panic, sentinels, counts and
parent-view reuse. Two additional native fixtures transport immediate MustDrop
and MoveOnly reader errors through ordinary and same-process published-bundle
compilation. They independently check payload 23, no premature cleanup, and one
explicit MustDrop cleanup versus no MoveOnly cleanup. The test counter is an
authenticated library with its exact native object explicitly linked into the
published consumer. These are Windows executions; source removal, fresh-process
distribution and Linux execution are not established.

Copy tuple tests check original reuse and independent mutable fields, and retain
HIR048 for a forged retirement. Eight borrowed-exit mutations start from admitted
SemanticGeneric bodies: return mutations retain MIR056, failure mutations reach
MIR032. Cleanup fixture baselines reach CodegenReady. Removing only an armed
transfer's disarm rejects at SemanticGeneric with MIR052; removing an unrelated
cleanup rejects at CodegenReady with MIR057. Each mutation asserts one change.

Initial fixture syntax and authority errors were corrected without changing the
language or trust boundaries. The two compiler failures above were reproduced
and repaired. Review corrected mutable-field assertions and the invariant-Panic
effect wording. Focused evidence executed 61 tests, all passed with zero skips
(`cb4b53dcaf4147b299bb7f9abf59e3ca`), including existing fallible-Take, borrowed
authority, tuple-ownership and SplitAtMut neighbors. Three independent reviews
cleared the bounded production behavior and focused evidence. Final identity,
terminal stdlib-core evidence and publication belong to the matching receipt.

## Remaining work

Remaining write/copy algorithms, bounded buffers and partial-output failures
remain task 2.2 work. Path/OsString constructors, allocation-free owner-backed
AsView and retirement of OpenOwned remain task 2.1 work. In particular,
Args.Current's frozen startup-owned borrow cannot be replaced by an implicit owned
snapshot; explicit Args.ToOwned owns that cost. Current Windows native argument
views lack the required provenance evidence, and the existing target implementations
still need reconciliation with that startup contract.

Iterator materialization, source-free distribution, bounded queries, closure
acceptance, runtime/Once and Linux obligations remain open in their existing owners.
