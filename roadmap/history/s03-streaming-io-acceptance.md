# S03 — Synchronous byte streaming acceptance

CORE-IO-002 and CORE-IO-003 implement Writer, WriteAll and caller-buffer Copy
under the [S03 scope](post-refactor-slices.md). The API contracts are owned by
[platform IO](../../std/platform-io.md). Publication requires three independent
reports and the matching terminal stdlib-core receipt; this inventory is not
a receipt.

## Implementation

Std.IO owns the byte-count Writer interface and shared progress loops. Std.Platform
Output explicitly conforms with ConsoleError while retaining its nominal text
and byte methods. Both Sys.Console targets check progress before offset
arithmetic and preserve their existing completion-or-failure contract. IO has
no Platform dependency, allocator, hidden buffer or alternate wrapper family.

WriteAll advances a safe Span suffix after each positive short write. Copy uses
the caller's nonempty buffer, drains each initialized prefix before another read,
and checks its total. Side-specific error cases own the original payload;
failure does not invent a partial count or undo already visible progress.

Reproduced compiler prerequisites remain in their existing semantic owners:

- Span.Suffix carries the same backing through binding, HIR, generic projection,
  MIR and checked LLVM lowering. Bounds are checked before typed pointer
  arithmetic. MIR snapshots the receiver before a mutating argument. Prefix and
  Suffix descriptor writeback recover their actual origin, permitting narrowing
  of one's own incoming view without permitting foreign backing retention.
- Literal `while true` matches binding's terminal-loop rule; an inner loop's
  break does not manufacture an outer exit. Other Boolean conditions retain
  their existing conservative effect paths.
- Ordinary verified calls can combine a call-only byte view with separately
  borrowed receiver state. Independent storage and failure provenance checks
  reject retained incoming backing. Unsafe/foreign boundaries retain conservative
  admission. Failure provenance is recovered at the actual exit through payload
  construction and reaching stores.
- Exported generic adapters retain imported interface declarations as associated
  slot-kind authority, excluding those public identities from private capsule
  declarations. Local private interfaces stay private. The duplicate-identity
  verifier remains strict.

## Executable acceptance

The checked-in tests below bind each requirement to finite independent oracles.
The terminal receipt owns the final run counts and review hashes.

| Requirement | Test and oracle |
| --- | --- |
| Short operations, drain-before-read, EOF and total | NativeIoTests `S03 Copy drains binary chunks before next read`: independently supplied binary fixture, exact stdout bytes and stderr R/W traces across unequal read/write/buffer lengths and empty source |
| Empty buffer, zero write, overcounts, later failure | The same matrix checks no IO for invalid capacity, typed NoProgress, invariant Panic, and the exact visible output prefix before reader/writer failure; buffer capacity and surrounding sentinels are checked on success and typed failure |
| Real File-to-Output and generic artifact relay | `S03 File Copy Output preserves binary bytes and nominal text coexistence`: exported generic Transfer adapter, exact text/binary/text output, source-present then deleted adapter/application source and published-bundle compilation |
| Owned error identity and cleanup | `WriteAll and Copy preserve owned failure payloads after progress`: Copy/MoveOnly/MustDrop payloads, reader/writer side identity, native close count/code, Panic during recovery and armed-guard cleanup on read/write overcounts and seeded total overflow; source/native and published-bundle paths |
| Native failure and empty write | `Output Writer reports invalid stdout and empty WriteAll never invokes its writer`: invalid native stdout, exact ConsoleError.WriteFailed and native call counter |
| Checked total | `S03 Copy checked total panics in a bounded initial total mutation`: the production Copy body with only its initial accumulator seeded at usize maximum; one byte exercises overflow without an impossible-size fixture |
| Suffix and evaluation order | `S03 shared suffix checks bounds and element stride`, `Span suffix snapshots receiver before an argument replaces its descriptor`: empty/full/out-of-range suffixes, i32 element stride and receiver snapshot |
| Lifetime and origin | BorrowRelationNativeTests `Span suffix retains backing until its last use`, BorrowRelationTests `Span partitions preserve incoming descriptor origin at Change writeback`, BorrowRelationNativeTests `Writer bytes cannot survive the call in receiver storage`, BorrowRelationTests `Writer failure payload cannot retain call only offered bytes`: positive scalar/self-origin controls and foreign/local/branch/snapshot/retained failure negatives |
| Independent phase rejection | `S03 suffix HIR rejects forged index and result identities`, `S03 suffix MIR rejects forged checked identities and unchecked evaluation`: malformed typed nodes reject independently of binding |
| Published retention rejection | `S03 Writer retention rejection agrees through published capsules`: scalar mutation succeeds; field/whole receiver, helper/closure and direct/Prefix/Suffix failure backing retention reject in both source-present and published-bundle compilation |
| Loop reachability | `S03 constant loop reachability preserves exit ownership`: true/false conditions, return, inner break and outer break |
| Both source targets | `S03 streaming sources qualify on both admitted targets`: exact source/manifest copies of the streaming dependency graph, target-specific authority, and successful IO/Platform/Sys.Console qualifications for both admitted targets |

Native execution is Windows x86-64. Published-bundle compiler calls run in the
same test process after source removal; the resulting native consumer is a new
OS process. This does not establish fresh-process compiler distribution or Linux
native execution. The isolated streaming inventory qualifies both existing
source target routes within the unchanged aggregate work limit. Authority is
local to that fixture; whole-Std report mode retains its separate inventory and
remaining unqualified packages. Target qualification is distinct from execution.
The seeded-total fixture keeps its modified IO body local in both compilation
paths; it does not claim to overflow the unmodified published accumulator.

## Preserved limits

Writer implementations must report honest progress and preserve call-only
backing. Change alone does not prove native byte contents. Output native failure
can follow partial output without exposing a known count. Copy does not flush,
commit, finalize, or allocate a buffer. Writable files and file-to-file copying
remain later product work.

Existing Linux signed-count and Windows conversion representation boundaries
remain pending the scheduled numeric breadth work. Touched IO and Sys.Console
numeric values use meaningful named constants; this does not complete the
whole-Std strict migration assigned to S08. Runtime obligations and the
restricted-if human evidence gate remain unchanged.

The next fresh worker is S04, CORE-CONFORMANCE-001 then CORE-NUMERIC-001 A.
The S03 worker publishes this slice, sends its verified handoff and stops.
