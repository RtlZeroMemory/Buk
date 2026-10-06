# BORROW-USE-CONSTRUCTION-001 evidence

Implemented in this PR; not landed. The original nested-use program executes
42, the original match-use program executes 142, and the wildcard active-use
escape receives located SEM120 with explicit `take` advice. HIR004 and HIR047
remain independent malformed-input checks.

Base: `50b2396920a1473db36e40fa15c11174cfd71b37` (PR57).
Executed/reviewed implementation: `a935cbe85707ee76079a0a50e244b5eb0818e8b1`,
tree `12d41fac431248eeb347f3eb716b6505437bac03`, tracked content digest
`581827fd25c08e41c923e7771127df6cb18dfe1bb5a2f21afb9b7fb02760debf`.
Reports and this documentary assembly follow execution. Source/test hashes in
[evidence.json](evidence.json) bind the original executed inputs. A subsequent
publication correction removes trailing blank lines from 22 fixtures and one
portable review report; [whitespace carry-over](whitespace-carry-over.json) maps
the exact old/new hashes and preserves the raw original bytes. Compiler and F#
test bytes remain identical. The normalized fixtures were not executed.
The record distinguishes raw working hashes from exact Git publication hashes;
qualification uses `normalizedPublicationSha256` for the post-merge fixtures.
Existing repository line-ending attributes remain unchanged.

## Owning repair

BodyBinding routes a raw armed `use` local in an ordinary match-arm result
through the existing storage-transfer rule. BoundFlow's sole retained-result
classifier composes fresh acquisition, ignores observing match controls and
proven Copy components, and reads the existing ClaimCount operation fact.
Its former parallel top-level Use classifier was removed.

HirExpressionVerification independently composes fresh results through
aggregates, arrays, match results and non-retiring transfer wrappers, using the
existing Copy-bound context. Subjects and guards still undergo their own
admission. A wrapper around a raw resource alias does not establish freshness.
Acquisition ordering, registration, explicit disarm and cleanup identities use
their existing owners. No new primitive, implicit disarm or cleanup route was
introduced. Both touched architecture ratchets shrink (13 to 10 and 9 to 8).

## Observable matrix

| Case | Exact base | Repaired outcome and native observation |
| --- | --- | --- |
| Original nested construction | HIR004 internal | 42; Outer/Handle trace 1212, count 4 |
| Original match initializer, true | HIR004 internal | 142; Handle trace 2, count 1 |
| False branch | HIR004 internal | 107; Handle trace 2, count 1 |
| Initializer typed failure | HIR004 internal | 107; prior Handle alone, trace 2/count 1 |
| Observed owner/scalar/guard | SEM171 false rejection | 142; prior and returned Handle, trace 22/count 2 |
| Copy field and fresh Retain claim | SEM171 false rejection | 142; trace 22/count 2 |
| Original wildcard and nested active-use returns | HIR047 internal | SEM120 at raw owner, with take advice |
| Direct active-use return | Already SEM120 | Preserved rejection |
| Consuming-call arm and consuming binding pattern | Already 42 | Preserved acceptance |
| Generic source package | HIR004 internal | 149; both branches and Shared/Weak liveness |
| Same generic published artifact | Producer HIR004 internal | Consumer 149 after producer-source removal |

There are nine distinct newly admitted source cases, two internal-to-source
rejections, three unchanged assigned neighbors, and one additional generic
artifact execution mode. Original qualification copies duplicate the original
three verdicts and are counted separately in the whole comparison.

The ten native counter rows check the original program result and actual
Handle/Outer cleanup bodies. Normal/failure/Panic cases require exactly one
Shared allocation and reclaim, reject foreign/double free, and check cleanup
order/count plus preserved liveness checks. Panic is observed at final reclaim
after trace 2/count 1. Trap requires fatal termination without the exact Handle
cleanup marker; no Trap reclamation guarantee is claimed. The pool is not
poisoned after free, so this is the stated count/order/liveness proof, not an
exhaustive use-after-free audit. Artifact149 is a genuine source-free consumer
and liveness proof; it has no direct native counter instrumentation.

Two malformed-HIR freshness rows replace admitted product/match results with
raw owners and require HIR004. A third removes checked consuming passes/disarms
from match arms and requires HIR047. These preserve independent rejection.

## Executed checks

| Final check | Actual result |
| --- | --- |
| Build | Passed |
| Combined corpus, borrow smoke, changed owners, architecture/fact-producer gates | 5,800 passed, zero failed/skipped; exact filter in [final-filter.txt](final-filter.txt) |
| Strict store | 3,048: 2,950 ok, 57 unsupported, 41 marked known failures; no other class |
| Format | Passed |
| Whole snapshot | 3,235: 3,101 ok, 60 unsupported, 41 known failures, 25 false rejections, 7 wrong diagnostics, 1 internal |
| Published artifact | Consumer stage, sourceUnavailable and consumerImportReached true, exit 149 |
| Truth, locks, scalars | Passed; truth checks structure, not evidence sufficiency |
| Source architecture and self-test | Passed; 46 rejection controls |
| Publication whitespace | 22 fixture endings and one portable report ending normalized; default complete base-to-final-head diff check required before READY |

Historical raw and bounded whitespace results remain preserved as executed
history. The final publication removes only trailing blank lines, keeping the
normal final newline, and uses the default diff check without a whitespace
override. The carry-over record preserves original fixture/report hashes and
bytes; it does not rewrite snapshots or claim a run on normalized fixtures.
Native execution is Windows host evidence. No full suite, generated triples,
S3 receipt or whole-core qualification was run or claimed.

## Exact comparisons and provenance

[Comparison summary](comparison-summary.json) and [complete comparison files](comparisons/)
preserve before/after verdict hashes, exact scope hashes, reviewed dispositions
and every refusal. Derivatives select exact IDs from saved snapshots and retain
the original compiler/driver/input metadata. They are not new executions.

| Qualified scope | Cases | Changes | Result |
| --- | --- | --- | --- |
| Unchanged historical store | 3,033 | 0 | Passed |
| First assigned supplement | 10 | 7 | Passed |
| Observed subjects/guards supplement | 3 | 3 | Passed |
| Copy-field supplement | 1 | 1 | Passed |
| Exact new-header G6a supplement | 1 | 1 | Passed |
| Published-artifact supplement | 1 | 1 | Passed |
| Original whole scope | 3,221 | Original 3 | Refused, 35 problem lines |

The whole refusal is explicit: 33 unchanged historical records (25 false
rejections, seven wrong diagnostics, i18 internal) plus two input/scope refusal
lines for one G6a oracle migration. There is no unexplained new failure, lost
acceptance or additional historical verdict change.

The G6a catch-handler program remains rejected. Catch handlers are match arms;
the raw armed `a` requires ordinary explicit transfer, so SEM120 at the operand
precedes SEM171 at the Use initializer. Only matrix/corpus oracles change;
the body hash remains
`72df124ba119a14f5222310101e554ff990ea70222988427c8cad05160cc12a3`.
[Oracle migration](oracle-migration.json) preserves old/new raw input hashes,
runner digests and exact-base supplement results. The old whole baseline was
not relabeled or joined with new metadata.

The own preserved base compiler digest is
`db74002374bae31608ffc73ca13ab3305839b649ef6845ec62840465caf8404e`;
the final compiler digest is
`59468f2127e0afea9981702dfd21f84f7a5e34284f83e0b1c2b215dd8a2849cb`.
Runner, generator, artifact driver and Std inputs are unchanged. Qualification's
compiler identity differed, so its saved snapshot was used only as reference;
this slice executed its own exact base (historical3218 plus original3).
[Original provenance](../../../tests/borrow-matrix/use-construction/provenance.json)
distinguishes executed raw-file hashes from the runner's package input digest.
Those historical provenance values remain unchanged; current normalized
fixture hashes are recorded separately in the whitespace carry-over mapping.

[Whole verdicts](whole-verdicts.jsonl) retain every final case record without
truncation. [Original scope](whole-base-inputs.json) preserves the original3221
manifest. [Execution identity](execution-identity.json), [evidence.json](evidence.json)
and [review attestation](review.json) bind the saved results and standard/report
hashes. Portable text copies use UTF-8 LF; evidence.json records both their
portable hashes and the original raw file hashes. Comparison-internal hashes
refer to the original raw inputs, preserved without normalization. Full raw
snapshots/logs/binaries remain under
`F:/Buk-worktrees/borrow-use-construction-001/.buk/reviews/borrow-use-construction-001/`;
ladder logs remain in the adjacent scratch directory. This portable assembly
does not relabel the reviewed implementation as the later documentary tree.

## Reviews, failed history and remaining owners

Three independent GPT-6.1 Sol XHIGH reviewers clear their bounded surfaces:
[semantics](review-semantics.md), [architecture](review-architecture.md), and
[outcomes](review-testing.md). Each independently checks specification alignment,
maintainability and test adequacy, applying exact F#, Buk and Std standards.
Confirmed subject/Copy/claim classification findings were repaired at the owner.
The initial missing-header finding was rejected with the original header bytes;
[its original report](review-semantics-initial.md) remains preserved.

Earlier failed focused runs remain evidence history, including unsupported
`=> take h`/`match take h` probes, missing fixture authority/Option, and a type
annotation error. Supported consuming-call/binding-pattern neighbors replace
the unsupported exploratory spellings. The first combined run failed three
tests (two stale tightening ratchets and G6a's old diagnostic oracle), one store
diagnostic and a format-tool access violation. The corrected final execution
above is the passing evidence; failed logs were not discarded.

An optional attempt to classify the first saved store refused a compiler-path
identity mismatch caused by a trailing directory separator. Both records used
the in-process engine. No saved result was changed; this tools/borrow-matrix.ps1
path-normalization follow-up is outside this compiler slice. Fresh required
store/snapshot comparisons are unaffected.

Historical33 and i18/no-Std CMP001 remain BORROW-QUALIFICATION-001's preserved
inventory/layout work. LNK006 remains CALLABLE-THUNK-LINK-001. After merge,
qualification must rebuild the final compiler, refresh its bounded evidence and
perform its single final full-suite/generated-triples pass. It must retain the
old exact-base snapshots, original33 plus original3 provenance and the explicit
G6a oracle migration, without asserting the old compiler ran this repair.
