# BORROW-EVIDENCE-001 evidence

Implemented in this PR: genuine published-artifact matrix execution, enforced
unexpected verdicts and exact comparison evidence, the finite missing generator
forms, and per-build native grant request isolation. Public language semantics,
Std production source, compiler authority checks and architecture ratchets are
unchanged. The only compiler production addition is the service facade to the
canonical linker finder.

## Execution identity and comparison scope

Base: `57c69dd8975c842788823fd19bf70d53260432e1`. Frozen candidate:
`c1883d5551bbce402862e892cfbbaf051a5ff21d`; tree `873bf7d991e0515b93703509b4645f79bbdf513e`.
All tracked files, including reports, stayed frozen during compiler/test runs.
Subsequent commits contain assessment/review/status text; execution metadata
continues to identify the actual executed candidate.

[evidence.json](evidence.json) records the complete eight-assembly compiler
identities, engine binaries, runner/generator/driver/library hashes, source and
standard hashes, and raw receipt paths/hashes. Raw evidence is retained under
`F:/Buk-worktrees/borrow-evidence-001/.buk/reviews/borrow-evidence-001/` and the
named test-artifact/test-results roots.

The old 3,149-record v1 baseline is historical analysis only: its missing
original engine/input metadata cannot be recovered by relabeling it. The fresh
3,169-record v2 baseline uses all eight preserved base compiler DLLs in an
isolated copy of the corrected engine. Its actual engine and scratch runner
hashes are captured. `compiler.commit` binds preserved compiler provenance to
the base; `runnerCheckoutCommit` separately identifies the candidate checkout.
The store baseline is an exact unchanged-record subset of that fresh execution,
with parent snapshot hash/provenance. Generated and artifact cases have exact
base supplements. The base artifact driver is the preserved pre-facade source,
with valid PATH discovery and its actual source hash; production has one
canonical finder. Different tool/engine/R2R identities remain explicit and do
not masquerade as language changes.

| Scope/check | Actual result |
| --- | --- |
| Restored candidate Release build and ReadyToRun publication | exit 0 |
| Combined whole corpus, borrow smoke, architecture/fact-producer, linker and tooling tests | 5,550/5,550 passed; zero skipped |
| Whole store | 2,985: 2,887 ok, 57 unsupported, 41 known failures; unexpected classes zero |
| Strict exact store comparison | passed: 2,985 exact inputs, zero differences |
| Whole store plus three historical probe directories | 3,169: 3,033 ok, 60 unsupported, 41 known failures, 3 internal errors, 25 false rejections, 7 wrong diagnostics |
| Whole observational comparison | passed: 3,169 exact inputs, zero differences; `qualification:false` |
| Strict whole qualification | refused: all 32 historical false-rejection/wrong-diagnostic records remain blocked |
| Finite generator forms | 162 ok: 117 accept, 45 reject; 54 bases and 108 twins; 12 explicit exclusions |
| Strict finite comparison | passed: 162 exact inputs, zero differences |
| Published artifacts, CLI and in-process | 8 equal: 3 consumer accepts 43, 3 consumer rejections, 1 producer rejection, named LNK006 |
| Strict artifact comparison | passed: 8 exact inputs, zero differences |
| Exact native Box/List plus nine historical roots, Jobs 8 | 11 accepted 42; eight individually reviewed tool-error-to-ok changes |
| Strict exact native-root comparison | passed: 11 exact inputs, 8 approved tool changes, zero problems |
| Format, truth, architecture, ten locks and scalar generation | passed |

No full suite, qualification triples, ordinary S3 receipt or whole-core
qualification is claimed. The narrower store/finite/artifact/grant passes clear
only their declared exact scopes. Whole qualification remains uncleared.
[comparison-whole.json](comparison-whole.json) preserves the refusal;
[historical-probe-owners.json](historical-probe-owners.json) preserves every
original oracle, class, diagnostic, input hash and concrete follow-up owner.

Commands use `pwsh ./tools/buk.ps1`: `build`, `test -Filter` with the
[final filter](final-filter.txt), `format -Check`, `truth`, `locks`, `scalars`
and the architecture profile step. The expressly authorized matrix tool runs
and compares exact scopes with `-Qualification -ScopeManifest`, and exact
reviewed dispositions where needed. The local ladder now delegates to that
one comparison owner and verifies the actual report's baseline/candidate hashes.
[ladder.patch](ladder.patch) records the authorized external wrapper repair.
Missing baseline, missing candidate and real omission wrong code each give
exit 1; a complete unchanged scoped control gives exit 0. Missing/stale/malformed
proof, IDs, mode/input changes, compiler/engine replacement and changed plan
judge are covered by passing compiler-free command tests.

## Observable artifact and generator contracts

The shared F# driver builds a scratch producer through the normal service,
authenticates publication, copies required BKI/dependency objects, then removes
only the verified scratch `lib`, `app` and `out` paths. The consumer has published
artifacts and its own source, with no producer manifest, source resolver or
cache fallback. It reaches `compilePublishedPackageSourceFree` after removal;
source removal/import flags, input/object/artifact hashes and codegen identity
are recorded. Accepted generic-carried, callable and view programs read distinct
inputs as 43. Consumer overlap, escape and missing-bound controls preserve
located consumer diagnostics; failed producer SEM351 retains producer stage.
The two-package callable collision remains CALLABLE-THUNK-LINK-001/LNK006.
Source-present dependency coverage is accurately named `source-path`.

The finite rule model adds field/element stores, surviving is-bindings, owner
Take, nested mid-argument access, scratch List growth and a helper receiving
ThreadScope. Accepted neighbors observe payload 42, permitted write 7, scratch
growth/count/indexed contents, and two scope events where used. Parameter-mediated
store helpers exercise supported retention. Exclusive element/is-bind cells,
direct newly created local view stores (SEM351), helper child retention (BA8
SEM351), broader escape/async/failure and deferred precision are explicitly
excluded. No cleanup/free instrumentation claim is made for new generated forms.
Fixed tests add split-source reborrow and second spellings of H02/H03/H13/H16/
H18/H19/H21/H22/H23/H24. Seeds and bounded selections remain deterministic.

## Ten finite omission controls and grant changes

[omission-statuses.json](omission-statuses.json) records all ten statuses.
Four reused narrow controls passed in the final TRX: exact missing/Change-as-Look
access summaries (m1), HIR086/MIR direct Look-holder downgrade and Change neighbors
(m4), the complete lent-authority reservation table (m5), and partial field/element
store downgrades with Change neighbors (store). Six actual one-fact compiler
omissions were built and restored sequentially. m2/m3/m6 and argument-window
accept 7; Take accepts 42 despite its rejection oracle. All five are `wrong-code`
and strict comparison exits 1. These omissions survive compiler admission but
are caught by the independent outcome oracle. Early child reservation completion
reaches exact MIR061 conflicting imported boundary relation: independent boundary
admission catches it, and qualification refuses the internal-error record. This
is no child-runtime claim. No source omission remains in production.

Earlier raw omission `results.json` text saying "survived" describes admission
alone and is superseded by these outcome/boundary statuses; raw records remain
unchanged. The child anchor's first CRLF attempt failed before its compiler run;
the corrected child-only invocation and its receipts are retained. Initial
focused tooling tests were 4/5 because the wrong-request fixture used invalid
package kind; the corrected final batch above passed. The first base replay
artifact path was invalid before artifact execution, followed by a valid eight-
case supplement. None of these attempts is presented as passing evidence.

Both engines now grant only that build's actual PRJ032 requests; the memo keyed
by package kind/header dependencies is deleted. No global Jobs reduction or
extra grant is introduced. Fake empty-dependency roots are checked in both
orders; the real wrong-request test still gets the exact InfrastructureFailure.
Old exact Box/List runs reproduce a second-root wrong grant in both orders;
the old nine-root run has five wrong-root tool errors. Those native source
copies lack matrix headers and correctly preserve `no-verdict` for acceptance.
A separate eleven-root base supplement adds independently fixed accept-42
headers before execution: three ok and eight wrong-root tool errors under
Jobs 8. Its final exact counterpart accepts all eleven with payload/event/cleanup
assertions from the original programs. The eight changed records and reasons
are in [comparison-grants.json](comparison-grants.json) and
[grant-dispositions.json](grant-dispositions.json). They repair tool request
identity; they do not authorize new compiler acceptance semantics.

## Independent reviews and remaining owners

Three independent GPT-6.1 Sol xhigh reviewers checked specification alignment,
strategic maintainability and test adequacy: [semantics](review-semantics.md),
[architecture](review-architecture.md), [outcomes](review-testing.md).
All three report no unresolved confirmed implementation/evidence blockers within their surfaces. The eight changed grant dispositions were individually approved before strict comparison; its resulting receipt is complete and passed.

Unchanged ce01/i01 HIR027 remain with BORROW-DIAGNOSTICS-001 or a necessary narrow
admission repair; i18/no-Std CMP001 remains with BORROW-QUALIFICATION-001. The
three exact residual dispositions do not mean repair/validation. LNK006 remains
explicitly marked under CALLABLE-THUNK-LINK-001.

The 32 historical disagreements have seven owner groups: nested cleanup (1),
deferred failure relations (2), local place/store/token precision (7),
generic/call/argument/affine precision (7), VIEW-WRITE-001 API surface (5), probe
source modernization (2), diagnostic/current-contract reconciliation (8).
Their original expected acceptance is not ratified by this tooling PR. This
includes stale Range/conversion fixtures and current MustDrop/retention/defer/
retirement contracts; reconciliation must preserve settled semantics. Failure
relations, generic Send, associated-item precision, nested storage and public
mixed-authority opaque algebra remain deferred. Ordinary S3 restoration is a
separate closeout policy decision.
