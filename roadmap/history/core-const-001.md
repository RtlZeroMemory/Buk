# CORE-CONST-001 — ordinary constant admission

## Current checkpoint — 2026-09-09

S01's implementation and focused checks now cover the remaining bounded const
surface and full ordinary checked indexing. The [acceptance inventory](s01-const-index-acceptance.md)
records exact positions, owners and evidence qualifications. Independent review
and the terminal publication gate determine completion; the history below is
retained as the earlier published checkpoint.

Published through `52634454`: module/local, nominal and uniform generic-owner
scalar constants; associated scalar initializers; ordinary repeat-count
normalization; compiler-qualified numeric-policy inventory/report/strict routes
and receipt enforcement. The subsequent [output-input integrity repair](core-const-output-protection.md)
is published at `bc23236` and [associated lexical-scope repair](core-const-initializer-scope.md)
at `510e3fce`. The latter terminal gate passed 1,935 tests, 120 HIR, 217 MIR,
30 LLVM, zero skips and native exit 42. The whole-Std report still has 518
numeric violations and incomplete target qualifications; strict migration is open.

[Current reconciliation](strategic-reconciliation-52634454.md) supplied the two
confirmed defects repaired above. The native-handle repair is also published;
the [bounded index admission repair](core-index-admission.md) published at
9966a177. Named fixed-array extents, SmallList capacities and genuine declaration
completion published at b53f2ebc. After the completed refactor, S01 in the
[scoped product queue](post-refactor-slices.md) finishes remaining const arguments,
associated selection, dependent defaults/values and other required static positions,
then full ordinary indexing. General Meta remains separate. Do not rewrite the published evaluator or
policy checker, or claim all const work complete from their bounded evidence.

The sections below retain the original slice missions and chronological evidence.
Their earlier "planned", "unfinished" and pending-review statements describe
those checkpoints, not the current publication state.

## First bounded prerequisite: module scalar constants

Base: published `1a895abf` releases Windows child handles; startup argument
ownership remains unfinished under [CORE-PROCESS-001](core-process-001.md).
New Std counts/status values require named constants, so this prerequisite is
pulled forward under the [modernization plan](../stdlib-modernization-plan.md).
It does not complete CORE-CONST-001 or the numeric-policy gate.

Mission: module `const Name [: Type] = expression;` declarations, including
exported values, bind through the existing expression owner, evaluate finite
checked scalar arithmetic/Boolean expressions and named dependencies, and work
in ordinary source and source-deleted consumers. Exact types are the currently
admitted i32/i64/u8/u16/u32/usize/bool subset. Ordinary default literal typing,
short-circuit semantics and target widths remain unchanged.

Owners: [grammar](../../language/grammar.md), [types](../../language/types.md), and
[ordinary const semantics](../../language/metaprogramming.md); existing Syntax,
Binding, semantic context, HIR, projection/import/API hash and backend owners.
The first real finite evaluator occupies the existing planned Meta owner and
consumes typed BoundExpression. There is no new parser, runtime wrapper function,
public synthetic declaration, alternate binder or general meta execution claim.
Existing associated primitive defaults must normalize through the same evaluator;
their broader expression admission is later work. Projection must gain coherent
i64 constants as well as module declaration/import representation.

Initializer binding has isolated module scope: no function locals, parameters,
receiver, generic assumptions, cleanup, storage or unsafe capability inheritance.
Any internal IDs come from SemanticContext. Dependencies use declaration-owned
in-progress/completed states; cycles and exceeded finite work limits produce
owning-phase diagnostics, never partial successful artifacts.

Binary acceptance includes signed minima/maxima, unsigned underflow, declared-
width overflow, divide/remainder by zero, signed minimum divided by negative one,
Boolean typing/short circuit, forward references, cycles, duplicate names,
function/local name interactions, import visibility, malformed projected values,
source-free values/API invalidation and a native result computed independently
from named values. Constant-only libraries need no fake executable body.
Runtime-dependent/effectful/unsupported initializers reject rather than silently
becoming runtime code. Focused tests precede implementation; preserve failed
results and valid neighbors.

Selected S3: `semantic-generics-interfaces`, with source-free/native/projection,
semantic consistency, architecture, evidence and Buk-source ergonomics review.
Root alone writes/runs tests; at least three independent read-only reviewers
apply both source standards and F# standards. Settle any generated consumer
locks before S3. No tracked mutation during S3; publish only its emitted receipt.

Local/inherent constants, all static positions (arrays/repeats/attributes/defaults/
const generics), ordinary function execution, full numeric-policy enforcement and
entire Std modernization remain open. After this prerequisite, resume startup
argv without adding literal debt; later CORE-CONST-001 work extends this same
owner rather than replacing it.

## Implemented prerequisite and retained evidence

The module parser, isolated shared-expression binder entry, typed Meta evaluator,
HIR library admission, projection-9 constant declaration/i64 codec, import
rehydration and public API comparison now form one vertical path. Initializers
do not become registered/emitted wrapper functions. Private dependencies normalize
into exported values. Imported constants share declaration conflict checks with
local constants, including functions, nominal types, aliases and interfaces.
Successful and failed dependency results are cached; module Unit values reject.

Focused Windows evidence (all zero skips):

- Initial scalar parser regression: `.buk/test-results/cd9c42ab89244bec9b8b7759a3299a5d`.
- Constant-only library initially rejected HIR005: `.buk/test-results/f563c6d05dc24469a1209191a731b552`.
- Interface collision reproduced as incorrectly admitted in
  `.buk/test-results/0b45b3274dde4096b72c66afe8fcc2a6`. The proposed `()` Unit
  reproducer rejected in syntax, so it is not evidence of Unit admission.
- Review found exponential failed-dependency rebinding. The repair caches failure
  results; a 31-declaration doubled dependency graph now rejects SEM015 finitely.
- Expanded projection/core run: 84 passed in
  `.buk/test-results/598388d36e874968b4a73687b59db0a9`.
- Final focused matrix: 37 passed in
  `.buk/test-results/448d25c1a6454156afcd9538ca303a08`, including all admitted widths,
  checked arithmetic, both Boolean short circuits, name isolation/conflicts,
  dependency and typed-expression depth/work bounds, eight hostile metadata cases,
  i64 boundary round-trip/API invalidation, and Windows native source-present and
  source-deleted execution. The native consumer independently checks four values
  and returns 42; private imports reject at binding SEM015.

Diagnostic-assertion failures are retained in `54f06273a0384ffe8818fad27d901a52`
and `552e83f99c6e48c489507f1a53f555e6` under `.buk/test-results`: existing BKI201
non-callable/constructor checks and binding SEM015 owned those rejections before
the asserted later checks. Assertions were corrected after inspecting the owners.
An affected build was invalidated when documentation changed during its input
check; the unchanged-input rerun produced the 84-pass result above. No receipt
was issued for any failed check.

The module prerequisite was published as `1f11e494`. This evidence adds only
`CORECONST001.module-scalars-windows` to ordinary-core capability evidence;
general meta execution remains deferred. Source deletion occurs in the same
compiler process; fresh-process trust and Linux execution are not claimed.

## Active extension: local scalar constants

The module prerequisite is published as `1f11e494`; startup and scoped interface
implication are now published as `d502cb8a` and `1a7efff2`. The next finite slice
admits `const Name [: Type] = expression;` within ordinary statement blocks.
Reuse ConstantSyntax, the ordinary expression binder and Meta evaluator. Local
references normalize to typed scalar expressions without runtime local IDs,
capture authority, cleanup or wrapper bodies.

Visibility is sequential within the lexical block. Earlier local/module/imported
constants may supply values; ordinary runtime parameters or locals cannot become
constant values. Preserve active-local duplicate-name policy, allow a local name
to shadow a module constant, and restore scope at blocks, branches, loops and
closure bodies. Closure parameters retain runtime-name precedence. Explicit empty
capture lists do not exclude compile-time constants.

Acceptance covers checked widths/arithmetic and short circuit, declaration-order
visibility, runtime-dependent/effectful refusal, duplicate names and lexical exits,
closure parameter separation and constant use without captures, finite evaluation
budgets, and source-deleted generic function execution with an independent native
value oracle. Canonical source fixes must retain syntax/bound-statement alignment
when a constant declaration emits no runtime statement.

The selected profile remains semantic-generics-interfaces. Root alone edits/tests;
three independent standards-aware reviews precede one S3 on each settled candidate.
Inherent constants, named dimensions/static positions, numeric-policy enforcement
and whole-Std migration remain subsequent obligations, not delivered by this slice.
## Local scalar implementation evidence

Local declarations use the shared ConstantSyntax parser and scalar Meta evaluator.
Binding owns sequential block visibility and a shared 65,536-step function budget;
no runtime statement, local ID or capture is allocated for a successful constant.
An erased declaration preserves the pending immediate owning-closure discharge
until the next runtime statement or block end. CanonicalFixes skips erased syntax
when pairing statements. Short-circuit evaluation emits no skipped runtime read
or call, while existing ownership-join checks still reject an inconsistent Take.

Windows focused evidence, zero skips:

- Initial local syntax rejection SYN019: `.buk/test-results/553f3acda057447a9cc6a412c50d8deb`.
- Initial shared scalar regression matrix: 9 passed in
  `.buk/test-results/3251387859a549328d0e770fdeae9814`.
- Scope/dependency/budget matrix: 24 passed in
  `.buk/test-results/63d64115690d4fcf83c95bdbcb6f81f6`.
- Closure-discharge and short-circuit neighbors: 5 passed in
  `.buk/test-results/793b3d178abc4ee6a3b17f3ddac6ec3c`.
- Expanded matrix initially had 33 passes and one fixture failure SEM007 in
  `.buk/test-results/a9e823edfd1d42bb8948c1da3f4407e8`: the preliminary library
  shape assertion incorrectly applied executable-entry policy to module Numbers.
  It now uses ordinary module binding; the actual package/native/source-deleted
  test passed in `.buk/test-results/c2d4f3e9dc114be98261f938bb88a0b2`.
- Settled focused constant and canonical-fix matrix: 73 passed in
  `.buk/test-results/7780443d220e47ec8ebfc2c1e4276171`. The source-deleted consumer
  instantiates the published generic body with i32 after its source-present Bool
  instantiation; both execute and return the independent expected value 42.
  The canonical-fix test applies CAN005, recompiles and executes the result.

Three independent settled reviews and terminal S3 remain pending. The finite
capability addition is `CORECONST001.local-scalars-windows`. Source deletion is
within the same compiler process; fresh-process trust and Linux execution are
not claimed. The full CORE-CONST-001 outcome and entire Std migration remain open.

## Published local scalar checkpoint and next owner extension

Local scalars published as `6d4d65db8c818256f641da04139bb351eb34cc9b`, verified
at origin/main after three independent clear reviews. The selected S3 passed
1663 full tests (`37638941`), 110 HIR (`b03b549d`), 207 MIR (`a80d22ef`),
30 LLVM (`2bdabd02`), zero skips, native exit 42 and final diff-check.

The next finite mission admits scalar constants inside nongeneric nominal type
bodies, through ConstantSyntax, ordinary isolated initializer binding and Meta.
Use explicit semantic owner identity for selection and the existing projection
constant route for transport. Struct/view struct, enum/union and opaque owners
share this road. Module-private visibility is the default; export follows the
existing inherent-member convention and requires a public owner. Values may
refer to module constants and qualified inherent constants, with the existing
checked arithmetic, dependency cache, cycle and work/depth limits. Runtime names
retain precedence. An alias resolves the same semantic owner; equal member names
on distinct types must never collide. Keep associated interface requirements
separate from inherent ownership. Generic-owner dependent constants and associated
expression admission remain later obligations of CORE-CONST-001.

Acceptance: native exact values for each owner family and aliases; qualified
forward dependencies and cycle/overflow refusal; member namespace conflicts;
private imports refuse; exported values survive source deletion and private
normalization; altered public values change the API identity; malformed projected
owners refuse at import. Generic owners reject explicitly in this finite slice.
No textual dotted-name ownership, synthetic conformance or runtime wrapper.
Selected profile remains semantic-generics-interfaces with projection/native and
three independent semantic, architecture, evidence and source-ergonomics reviews.

Inherent focused evidence is in progress. Initial syntax rejection is retained in
`8c8301fd4d1a46d189919d0e17bc9ff7`; the alias/two-owner native test then passed
in `aa52470115684c0b8ef49aee468c472d`. The expanded source/native/source-deleted
matrix passed 28/28 in `9c4a4082c45049538bf374d6d622bc8e`.

`953f4ebebd464850bfae721c6dcc769f` passed 34 and failed two fixture prerequisites:
flags enums retain their existing SEM067 refusal, and the runtime-shadow fixture
used assignment punctuation in a product initializer. After correcting syntax,
`869d676539f944aca9ab00f03d68dd2c` exposed SEM056: the empty-case type-name path
ignored an active runtime local. The repair excludes active runtime/local-constant
names in the sibling known-type member/call selections. The affected shadowing
and rejection run passed 12/12 in `c1ee0cc2738e4331bcebc8667a2acf4d`.
All six new projection checks passed in the retained 34-pass run: owner/name,
missing/interface/generic owner refusal and unchanged/changed public API identity.
No failed run grants terminal or publication authority.

The targeted sibling review identified bracket-receiver type selection and the
interface-static call fallbacks. They now share `unshadowedName` with constant
and known-type selection. Both indexed receiver native checks passed in
`6bdd0953903e4d779a02af7301bdfab9`; its remaining failure was an empty product
fixture syntax. The corrected explicit generic value-call fixture reached SEM031
in `14a9a524cf774c8fbccaf277f86a3683`: that spelling is outside the existing
runtime receiver-call admission. The finite acceptance pairs supported inferred
native execution with explicit SEM031 refusal in the presence of a same-named
static method; both passed in `6bc2071eb39145d3af7504590f4b88cc`. This slice
repairs name precedence without claiming new explicit value-call admission.
The independent targeted reviewer confirmed both remaining precedence findings
resolved; this does not replace settled candidate review.

The complete focused constant/precedence/canonical matrix passed 104/104, zero
skips, in `888d73f9361e4dc5a81211e3a233e0a7`. Capability evidence adds only
`CORECONST001.inherent-scalars-windows` to ordinary-core. Three independent settled
reviews, terminal semantic-generics-interfaces S3 and receipt publication remain
pending. Generic-owner constants, associated expression admission, static positions,
numeric policy and full Std migration remain open; no Linux or fresh-process
qualification is claimed by these Windows same-process source-deleted checks.

The first inherent terminal candidate failed the mandatory formatter check before
build/test execution: Binding.fs, Projection.fs and Syntax.fs needed formatting.
No receipt was issued. The repository formatter then formatted those three source
files and the three changed test files, leaving all other source unchanged.
The corrected identity requires three actual affected rereviews and a fresh S3;
prior focused evidence is unchanged semantically, not terminal publication authority.

The corrected terminal run has recorded passing TRX for 1694 full tests
(`180f32d39f5e4028ace98cb3abe7799e`), 110 HIR
(`3326e7c9801c4f888eaa95ba6d2d7ee1`), 207 MIR
(`90b91a0e8cc5496aa82679bc53eac360`) and 30 LLVM
(`ee234664d6594759a3c50c0d9816f31e`), all zero skips. After the goal continuation,
the execution handle was missing and no corresponding validation process or
receipt remained. Its final native/diff/receipt completion is unproven; this is
an incomplete terminal run, not publication authority. The cause is not established.
Preserve these results and the reviewed candidate; refresh review for this evidence
record and run a fresh S3 with durable terminal output before publication.

## Published inherent checkpoint and associated scalar expressions

The reconciled inherent candidate published as
`e73212a2e70bb1749058257d7d5cf1a73dcffede`. Its successful receipt binds content
`c09b202d6e51117107ec1b4257c8e2f2f895e3e2ce10ea3fbba7cd5ad7d1d048` and tree
`0dfa5e45b68afeed5b944d79977711200cc94f3c`. The durable terminal log records
1694 full tests, 110 HIR, 207 MIR, 30 LLVM, zero skips, native exit 42 and
final diff-check. The failed and incomplete candidates above remain historical.

Next finite mission: interface scalar defaults and explicitly supplied conformance
values accept ordinary checked expressions and named module/inherent dependencies
through the existing isolated body binder and Meta evaluator. Delete the primitive
syntax binder. Interface signatures retain explicit pending-default state until
ordinary binding services exist; no unresolved default becomes a required slot.
Complete defaults before ordinary bodies and final conformance publication.

Acceptance checks exact normalized interface/conformance values, defaults,
overrides, missing values, substituted required-slot types, checked widths,
short-circuit typing, runtime/effectful refusals, cycles and finite budgets.
Projection/API and source-deleted consumers must preserve those metadata values.
Native callable dispatch is a preservation check, not evidence of runtime
associated-constant selection. That selection, dependent generic defaults,
generic inherent constants, named dimensions/static positions, numeric policy
and the entire Std migration remain unfinished.

The existing SemanticModel interface shape carries separate pending/completed
constant states; Binding owns completion and Meta remains the only evaluator.
No syntax or runtime representation is added. This slice selects
semantic-generics-interfaces with semantic, architecture/projection,
evidence/harness and Buk-source ergonomics review by three independent reviewers.

Associated focused normalization, source-deleted metadata transport and API identity
passed 34/34, zero skips, in `3883b92067f34922936b2dc506d02c33`. The expanded
regression run `b99fb23e0e5b447fabc4d7e8b1e63a3d` aborted with stack overflow after
72 recorded passes; the existing dependency-depth test reproduced that failure in
`31abee41647f4fc284879a2b01596c77`. These are failures, not successful runs.

Moving the shared initializer outside the large recursive group passed the original
depth rejection and two staging checks in `9b82a3f07b00485788cbf788b234601d`.
The expanded exact 128-success/129-refusal matrix exposed the remaining stack width
on typed arithmetic chains in `ab2b9360fabb493c8e113c42ccf97d21`. Packing the
existing ordinary-body services alone was insufficient: that candidate aborted in
`593c609d46aa441798c054bee5940ee8`. Binding now carries its existing real services
in one private per-invocation record and its mutable body facts in one per-body
record. Their callbacks, scope, SemanticContext ID allocation order and closure
save/restore semantics remain the same; unused name lookup was deleted. This removes lifted service/state
arguments from recursive expression edges without changing the 128-level dependency
limit, evaluator, dependency cache or initializer authority.

Independent inspection also found unsupported Unit metadata admitted by projection
and HIR despite scalar source admission. The targeted reproduction
`2d67ae238b0148d1b3498413b6952c3f` passed two and failed three checks. Associated
HIR/MIR/projection constant validation now agrees on the admitted integer/Boolean
domain. Source-deleted tests assert each exact target/interface/slot/type/value;
their executable exit 42 separately preserves ordinary generic dispatch.

The combined repaired matrix passed 43/43, zero skips, in
`42908210c2bb440faf05f101f8796705`: exact dependency boundaries with aliases and
typed arithmetic, default staging, scalar expressions, malformed metadata, API
identity and Windows same-process source-deleted transport. Build/format fixture
failures and all stack failures remain in the ignored associated-slice log directory.
The broader constant/checked-arithmetic/nominal-conformance regression matrix passed
208/208, zero skips, in `0a5dc09846a14213a6fd7e475e4c5d7d`. Three settled independent
reviews, the selected S3 and receipt publication remain pending. Full CORE-CONST-001
and Std modernization remain open under the acceptance above.

The first associated terminal candidate, content `37ac2fff`, stopped at Markdown
reference integrity before any build or test: the saved semantic reviewer report
used an absolute Windows link to its identity JSON, which the repository link gate
resolves relative to the report. The report link was corrected without changing
the reviewer's findings. The failed log and original report/attestation snapshots
are retained under the ignored associated-slice directory. This evidence record
and report-format correction require targeted rereview and a fresh S3; the failed
candidate issued no receipt and grants no publication authority.

## Published associated checkpoint and repeat-count expressions

The corrected associated candidate published as
`6d8f18f82b9af3dba2e4de4b297bc87e31891cfc`, verified at origin/main. Its
semantic-generics-interfaces receipt binds content `00b1cf5e` and tree `eb225ed5`.
All required gates passed: 1736 full tests (`1f4d8a174c414463b2cc264b3e9121a1`),
114 HIR, 211 MIR, 30 LLVM, zero skips, native exit 42 and final diff-check.
Three independent reports cleared the final candidate; the reference-integrity
failure above remains historical and grants no authority.

Next finite mission: fixed-array repeat counts use ordinary lexical expression
binding with expected `usize`, followed by Meta normalization. Reuse the existing
per-body constant budget and BoundFixedArrayRepeat; no parser, evaluator, type or
projection representation is added. Module/inherent and earlier local scalar
dependencies retain scope, runtime-name precedence, checked widths and finite
limits. The runtime element is evaluated once even for zero, and must be Copy.
Expected dimension mismatches remain distinct from count typing/evaluation errors.

The focused source/native/projection matrix initially passed 24 and failed one
test's expected diagnostic in `f3a2343cbca54e96a02b254f40160239`: mixed integer and
Boolean operands correctly report existing SEM014, not the fixture's SEM019.
After correcting that expectation, the 28-check matrix passed with zero skips in
`4799c6c4d4654dbca7da042804ae4a2e`. It includes exact normalization, runtime and
scope refusals, checked arithmetic, shared work budget, Copy and dimension checks,
zero/nonzero single element evaluation, normalized generic capsule identity and
same-process Windows source-deleted fresh instantiation. Final capsule assertions,
regression evidence, three settled reviews, selected S3 and publication are pending.

The completed capsule assertions and existing array/arithmetic regressions passed
215/215, zero skips, in `d2a52c95ac5b4670a6ee1c8ccb9f40bc`. Closure scope,
parameter precedence and direct negative-count checks expanded the focused matrix
to 31 passing checks in `539317416d904276860b0270a5064545`. The consumer-side
import extension then passed 30 and failed one fixture in
`b2650ddecdad48818eeafe1d45056616`: its explicit source-free selected-declaration
list omitted the imported Capacity. Adding that real exported declaration to the
fixture's selection passed all 31, zero skips, in
`e09f534951ad42499a199d1e41bedfc8`. This also checks imported usize normalization
with expected u8 elements; private initializer dependencies need no source.
Three settled reviews, selected S3 and publication remain pending.

Named extents in fields/signatures/aliases and nested generic arguments need a real
declaration/signature/constant completion boundary before their ordinary typing
services exist. Nominal owner identity must remain separate from completed shape
so a type can use its own inherent capacity without a false cycle. Earlier local
constants also need their real lexical context in local type annotations. These
positions, SmallList/const arguments, generic and associated-value breadth, numeric
policy and the entire Std modernization remain unfinished; repeat-count admission
does not complete CORE-CONST-001.

## Published repeat checkpoint and uniform generic-owner constants

Repeat-count normalization published as
`6dddbf43aa64bfa3f777eff9a7ec6806ccd887db`, verified at origin/main. Its selected
semantic-generics-interfaces receipt binds content `f2c9130b`, tree `33f4c0e0`:
1767 full tests (`0f86991070f14757a98900cbaaf6a418`), 120 HIR, 217 MIR, 30 LLVM,
zero skips, native exit 42 and every required gate including final diff-check.
Three independent reviews cleared that candidate. This is bounded repeat
admission, not completion of named type extents or CORE-CONST-001.

Next finite mission: generic nominal owners admit a scalar constant whose value
is independent of the owner's arguments. Bind once with the declaration's
abstract lexical parameters through the existing isolated binder and Meta; keep
the same owner/member cache, dependency limits and SemanticConstant. Resolve
valid owner applications and aliases through ordinary argument assignment and
kind checks before selecting the declaration owner. No per-application constant,
first-instance value, alternate evaluator or projection schema is introduced.

The single type resolver now gives lexical parameters precedence over module
aliases, preserving their meaning in annotations, aliases and ordinary function
signatures as well as initializers. Projection accepts authenticated generic
nominal owners while retaining concrete scalar type/value validation. Dependent
generic values still reject; abstract T must not silently become a same-named
module alias or nominal constant owner.

The initial focused run `5b6573d393964619abe9681b4cab7215` passed 18 and failed one
expected-diagnostic assertion: abstract `T.Value` with a same-named nominal type
reaches existing SEM055, not the fixture's SEM015. Correcting the expectation and
expanding owner families, aliases, kinds, scope, cycles and visibility passed
43/43, zero skips, in `d6f43fa268b449558c42db00b06e0325`. Projection/API and
source-deleted fresh owner/function instantiation then passed 46/46 in
`554f49657e0c4d089db93a163fd74385`. The initial sibling regression passed 241/241
in `5bbcc66031314c449ce1a8579017bb22`, and the focused constructor-kind and
skipped-generic-call matrix passed 37/37 in `640ed407a5e14a0689ccd26da47cc339`.
Source-deleted evidence is Windows same-process; no Linux or fresh-process
qualification follows from these checks.

Further inspection found that the per-body known nominal-name map still selected
nominal call branches before constrained generic interface dispatch. Skipped
enum/static-call negatives rejected correctly but disagreed with two fixture
diagnostics (`8574189815cc49fea179e9000a7bbb4b`: four passed, two failed). The
actual valid-call reproduction `79b00b1e29174ecfa677e3e76c0dfcbd` passed both
unshadowed calls and failed both same-named-module-type calls: SEM055 for ordinary
static dispatch and SEM039 for explicit generic method dispatch. The shared
service construction now removes lexical parameter names from that nominal map;
all four membership guards keep the existing lexical resolver and dispatch paths.
No global type identity changes or abstract entries are added.

The repaired generic-owner, static-dispatch and higher-kinded matrix passed 59/59,
zero skips, in `eaea4f72e06440beb9a437636da6c481`, including 43 exact new
generic-owner/sibling evidence cases. The final arithmetic, semantic, higher-kinded
and generic-owner regression passed 264/264, zero skips, in
`f703c96fdb9542aaa68673b7ea167531`. Both shadowed native dispatch forms return 42;
unsupported skipped abstract-member/call cases retain ordinary binding refusals.
Three settled independent reviews, the selected S3 and publication remain pending.

The real declaration-completion prerequisite for named type extents remains open,
as do dependent generic/associated values, SmallList/const arguments and other
static positions, compiler-backed numeric policy and the entire Std migration.

## Published generic-owner checkpoint and numeric-policy implementation

Uniform generic-owner scalars and lexical type-parameter precedence published as
`d2b9a230fa054e93e36ad7d5763cb1f73d830132`, verified at origin/main. Its
semantic-generics-interfaces receipt binds content `454a928b`, tree `27b16746`:
1809 full tests, 120 HIR, 217 MIR, 30 LLVM, zero skips, native exit 42 and all
required gates. Three independent reports cleared the settled candidate.

The current finite mission implements compiler-backed numeric policy without
migrating Std or admitting named type extents. `SyntaxTree` retains genuine named
initializer value ranges; `NumericPolicy` classifies the canonical lexer tokens.
The service requires actual library-graph compilation before those ranges can
contribute to a compliant report. Invalid syntax, constant evaluation, imports,
authority or uncovered sources cannot yield strict success. The existing
dependency compiler, evaluator, projection and target owners remain singular.

Physical inventory includes all manifests, source roots, target variants, ignored
generated files and orphan Buk files. Report inputs bind actual target snapshots,
native resources and authenticated authority outcomes. Target-specific grants
use the existing explicit authority owner; the checker grants nothing. Report
mode records debt; strict mode requires complete qualified coverage and zero
diagnostics. The harness stores actual generation evidence and checks freshness
before receipt issuance, publication and after commit hooks. Final modernization
must activate the permanent strict profile gates described in
[validation policy](../../development/validation-policy.md).

The focused Windows matrix passed 72/72, zero skips, in
`c08e8a300c864fbdb22c057406baca1c`. It covers original token locations, malformed
recovery, real imports and both compilation targets, ordinary constant failures,
inventory ownership/links/bytes/depth/cancellation, cumulative MIR/import budgets,
target grants, report shape/output safety and native-header freshness. A real
child compiler preserves DPAPI authority across an unrelated environment-key
change. Its Linux HMAC branch is present but has no execution qualification from
this Windows run. Earlier test fixture syntax, typing and diagnostic expectation
failures remain retained in `.buk/reviews/core-const-001-numeric-policy/`; none
authorizes publication. Three settled reviews and terminal S3 remain pending.

The executed interim whole-Std report discovered 19 manifests and 30 sources,
with 518 literal violations and 38 package/target checks: four passed and 34
retained compilation diagnostics, predominantly missing current authority. It
is explicitly noncompliant. Input verification of that report passed. These are
current compilation/report observations, not semantic naming review, a migration
batch, native target execution or completed CORE-CONST-001. Named type extents,
SmallList/const arguments and remaining static-value positions stay open before
the entire implemented Stdlib can satisfy final modernization acceptance.

The final focused Windows matrix passed 203/203 in
`4ad44cb7bf774d0ba39823f3ecfabb18`: 85 numeric-policy, 95 FFI and 23 query checks.
Another 131 projection, package and source-syntax checks passed in
`a66b7569b3a54c04b9cf60b36beb8e57`. Both have zero skips. The policy matrix includes
complete native-value shape rejection, retained empty native declarations, typed
order/group/repetition positives and a 49-package shared invalid dependency graph.
The same 85 numeric-policy checks passed on Linux, zero skips, in
`3461f73dc1e64936920ec500d010f8c4`. This executes the child-process HMAC key-change
refusal and restoration control; source/manifest/snapshot/grant bytes remain
unchanged while authenticated authority changes. It does not establish general
source-free trust closure or native execution of every Std package.

The compiler-backed harness fixture passed actual report-mode generation,
receipt issuance, ignored-source addition by a post-commit hook, remote-base
preservation and retry of the exact local commit. The durable log is
`.buk/reviews/core-const-001-numeric-policy/harness-compiler-tests-final.log`.
Earlier attempts retain two build-input drift refusals from concurrent strategic
documentation edits, a missing fixture hook directory, and a fixture timeout
overload compilation error. No such attempt is terminal evidence. The strategic
task's 19 independently reviewed document hashes were checked unchanged before
complete-tree settlement. The selected S3 receipt owns terminal validation and
publication; these focused results do not complete the remaining const outcome.
