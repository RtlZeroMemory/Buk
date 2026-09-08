# CORE-CONST-001 — ordinary constant admission

## First bounded prerequisite: module scalar constants

Base: published `1a895abf` releases Windows child handles; startup argument
ownership remains unfinished under [CORE-PROCESS-001](core-process-001.md).
New Std counts/status values require named constants, so this prerequisite is
pulled forward under the [modernization plan](stdlib-modernization-plan.md).
It does not complete CORE-CONST-001 or the numeric-policy gate.

Mission: module `const Name [: Type] = expression;` declarations, including
exported values, bind through the existing expression owner, evaluate finite
checked scalar arithmetic/Boolean expressions and named dependencies, and work
in ordinary source and source-deleted consumers. Exact types are the currently
admitted i32/i64/u8/u16/u32/usize/bool subset. Ordinary default literal typing,
short-circuit semantics and target widths remain unchanged.

Owners: [grammar](../language/grammar.md), [types](../language/types.md), and
[ordinary const semantics](../language/metaprogramming.md); existing Syntax,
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
