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

Selected terminal S3 and publication remain pending. This evidence adds only
`CORECONST001.module-scalars-windows` to ordinary-core capability evidence;
general meta execution remains deferred. Source deletion occurs in the same
compiler process; fresh-process trust and Linux execution are not claimed.
