# Buk metaprogramming

This document owns the accepted Meta V2 language contract: ordinary functions,
`const`, `$` and `quote`, reflection, staged generics, attached generation,
quoted closures and declared build actions. Generated code obeys ordinary Buk
ownership, failure, execution and visibility. There is no second source language
or public compiler IR.

The [delivery plan](../roadmap/meta-architecture-freeze.md) separates Era 2 core,
Era 3 inspection/transforms and Era 4 build integration. This is accepted design,
not a claim that the examples execute today. Implemented behavior and evidence
remain in the [language ledger](../status/language-capabilities.json).

## Current implementation

Current implementation: module `const Name [: Type] = expression;` and exported
module constants admit ordinary integer, bool and Rune values, checked integer
arithmetic, Rune comparisons, Boolean operations and named constant dependencies. Binding uses isolated module
scope; Meta evaluates the typed expression with a shared 65,536-step budget and
128-level evaluation/dependency limits. Failed dependencies are cached as well as
successful values. Cycles, overflow and unsupported operations reject compilation.
Projected constants contain their normalized type/value, so importing one requires
neither its initializer source nor a runtime callable. Local scalar constants use
the same parser, scalar
domain and evaluator, with a shared 65,536-step budget per function binding and the
same 128-level expression limit. Local visibility is sequential and lexical; active
runtime/local-constant names cannot be redeclared, while module constants can be
shadowed. Blocks and closure bodies restore outer constant scope. Closure parameters
retain runtime-name precedence. Values normalize without runtime locals, captures,
cleanup or callable wrappers, including in generic bodies and explicit empty-capture
closures. An erased constant neither discharges nor interrupts a pending immediate
runtime ownership obligation.

Evaluated runtime reads/calls remain unsupported. Short-circuit evaluation can skip
runtime reads/calls without emitting them, but ordinary source typing and ownership
join checks still apply; the existing SEM169 resource-join refusal is retained.
Inherent constants share module scalar evaluation and dependency caching;
their semantic owner/name pair remains distinct from module names. Qualified
references and type aliases select the same owner. The existing authenticated
owner/member key transports normalized exported values without initializer source.
Generic owners retain one typed scalar recipe in their declaration's lexical
parameter context. Each owner application substitutes its exact arguments before
evaluation; no first concrete application chooses later values. Parameters shadow
module aliases and nominal names. Const parameters and arguments have exact
`usize` kind; they are not runtime types.
Interface scalar defaults and explicitly supplied conformance values now use the
same ordinary isolated binder and Meta evaluator, including named module/inherent
dependencies, exact substituted required-slot types and checked scalar expressions.
Pending defaults complete before ordinary bodies and final conformances; an invalid
default rejects even when overridden. Projection and source-deleted import retain
the scalar recipes and substituted types. Qualified associated selection uses the
exact conformance head; constrained `T.Value` uses the owning declaration's
prerequisites. Dependent defaults are checked after substitution before an override
is accepted. HIR, MIR and projection independently require the same signature and
prerequisite evidence, including values used only in a signature.
Fixed-array repeat counts use ordinary lexical expression binding with expected
`usize`, then the same evaluator and per-body work budget as local constants.
Named module/inherent and earlier local dependencies normalize into the existing
array type and repeat node. Other integer widths do not implicitly become `usize`.
The element remains one runtime expression, evaluated once even for zero count;
Copy is required for every repeat. Named fixed-array type extents and SmallList
capacities now use the published declaration-completion and ordinary const path,
including source-deleted consumers. Fixed-array extents/repeats and SmallList
capacities retain typed dependent extents until exact substitution supplies their
layout. C packing operands use the same evaluator followed by the existing packing
restrictions. The [S01 inventory](../roadmap/history/s01-const-index-acceptance.md) names the
admitted positions and evidence qualifications. Ordinary function execution and
the remaining general Meta facilities below are not implemented by this admission.

The accepted [local inference amendment](inference.md#delayed-integer-defaulting--separate-semantic-amendment)
resolves numeric operand widths before required-const evaluation. The same Meta
owner checks every intermediate at that bound width; it cannot compute wider
and cast, reinterpret an already typed const, or use a separate literal evaluator.
This is scheduled CORE-INFERENCE-002 behavior, not additional admission claimed
by the current implementation summary above.

## `const`: decide it now

`const` requests compile-time work. It has three families: bindings, static
control, and evaluation statements. Static-control bodies are residual program
code; the keyword does not automatically execute their runtime statements.

```rust
const Keywords = Meta.Freeze(try SplitLines(KeywordText, in: Meta.Scratch)); // bind
const if Meta.Contract(T).IsCopy() { … }        // choose code
const match Meta.Kind(T) { … }                  // choose code by pattern
const for field in Meta.Fields(T) { … }         // repeat code
const fail KeyError.NotHashable(K);              // evaluate: stop with an error
const try Rules.NoHeapInInterrupts(Meta.Module()); // evaluate: run a check
```

- `const X = e;` binds a compile-time value, as today.
- `const if`, `const match` and `const for` decide control at compile time. The
  condition, subject or sequence is evaluated now; the body is program code,
  elaborated once for the selected arm or once per item. Its statements run at
  runtime unless they are `const` themselves. The keyword selects code; it does not change the execution stage of
  residual statements.
- `const e;` evaluates any other expression now, for its failure or warnings.
  `const fail e;` is that form applied to Buk's ordinary `fail` expression: it
  reports `e` as a compile error when this point is elaborated.

`[const N: T]` remains a compile-time value parameter, extended from `usize`
to the structural constant domain in [Stages and values](#stages-and-values). Runtime-embeddable constants and
generic identity values are deliberately not synonymous.

## `$`: put it here

`$( )` evaluates at compile time and inserts the result where it stands. The
position decides what is inserted.

```rust
let tag: $(StorageFor(LargestTag)) = 0;        // a type
try output.Field(field.Name, value.$(field));  // a member: an ordinary place
$(ProtocolCode);                               // declarations, at module level
match shape { $(arms); }                        // match arms
```

`$F(args)` is the call form. `$F(a + b)` means `$(F(quote (a + b)))` when that
parameter of `F` has type `Code`; a parameter of any other type receives the
compile-time value of its argument.

```rust
$Assert(total == expected);                 // total == expected arrives as Code
type MessageTag = $StorageFor(LargestTag);  // LargestTag arrives as a value
```

The same insertion form serves macros, computed types and generated items.
The format expression `$"…"` is distinct and unchanged.

## `quote`: code as a value

```rust
quote { conform $(target) to Eq { … } }   // declarations, members or statements
quote (left + right)                      // one expression
quote |user| user.Age >= minimumAge       // a closure that also carries its code
```

Names in a quote resolve where the quote is written. The generator's own values
enter only through `$( )`. In a `match` over `Code`, a quote is a pattern, and
an ordinary arm condition narrows it:

```rust
match code
{
    quote ($(left) and $(right)) => …,
    quote ($(row).$(column)) if row.IsParameter() => …,
    _ => fail .Unsupported(code),
}
```

This is the primary decomposition surface. A small library still supplies
traversal, categories and semantic queries; avoiding a public AST union does
not eliminate the need to specify those operations ([Quotes and hygiene](#quotes-and-hygiene)).

## `Meta`: the compiler’s answers

`Meta` is an ordinary Std module.

- **Asking about a type.** The queries are `Meta.Fields(T)`, `Meta.Cases(T)`,
  `Meta.Methods(T)`, `Meta.Kind(T)`, `Meta.Name(T)`, `Meta.Contract(T)` (Copy,
  MoveOnly, MustDrop, crossing, allocation…), `Meta.Implements(T, I)`,
  `Meta.Has[M](T)` and `Meta.Metadata[M](T)`.
  - A type name where a `Type` is expected is that type, so these are ordinary
    calls.
  - They are free functions, so they never collide with a type's own static
    members.
- **Handles.** `Decl`, `Field`, `Case`, `Func` and `Param` have plain
  properties (`field.Name`, `field.Type`) and queries
  (`field.Has[Json.Skip]()`, `function.Contract()`, `function.Body()`,
  `target.Head()`).
- **Asking about the program.**
  - `Meta.Module()` and `Meta.Package()` are the module and package where the
    call is written. An imported module's name where a `Module` is expected is
    that module.
  - `Meta.Declarations(m)`, `Meta.Types(m)` and `Meta.Functions(m)` give
    complete sets. `Meta.Sources(m)` gives only the source declarations.
  - `.With[M]()` filters by metadata.
- **Inputs.**
  - `Meta.Text(path)` and `Meta.Bytes(path)` read files under the package's
    declared input roots.
  - The manifest's features and profile appear as typed constants of a
    compiler-generated module (`Features.Tracing`).
  - `Meta.Target()` gives target facts.
  - A parameter whose default is `Meta.Caller()` receives its immediate
    invocation's logical source location. Wrappers forward it explicitly;
    expansion traces retain both invocation and generator origins. Absolute
    host paths are not portable input values.
- **Code.** `Code`, `Name`, `Name.Fresh` and `Quoted[Sig]`. `code.Walk()`
  yields sub-code values that are inspected with quote patterns; there is no
  node type per construct. The other operations are `code.Rewrite(…)`,
  `code.Type()`, `code.Target()`, `code.Text()` and `code.Origin()`.
- **Storage and output.**
  - `Meta.Scratch` is the compile-time allocator.
  - `Meta.Freeze` turns owned compile-time text and lists into static data.
  - `Meta.Warn` and `Meta.Note` report to the user.

## Six rules that make it predictable

1. **Values flow; entities splice.** A compile-time value used in program code
   becomes a constant only after the materialization check ([Stages and values](#stages-and-values)), so
   `field.Name` just works. A program entity (type, member, function, code) enters program text
   through `$`: `value.$(field)`, `$(field.Type)`. The one shortcut is a type
   argument in `[ ]`, which is already a compile-time list and takes any
   compile-time-known `Type` expression (`input.Field[field.Type]`).
2. **Compile-time-only is an inferred fact.** A function is compile-time-only
   in three cases:
   - its signature mentions a compile-time-only type (`Type`, `Code`, a handle);
   - it is such an intrinsic;
   - its body calls one outside a `const` position.

   The fact is inferred and projected. Such calls require compile-time-known
   arguments; they never pull a runtime variable into the evaluator. Their
   results may remain compile-time values; only a result crossing into runtime
   code must pass materialization. Static controls and splices are phase
   boundaries, so a runtime serializer using `const for` stays a runtime
   function. An ordinary `Allocator` parameter remains stage-neutral, so the
   same allocating helper runs at runtime with runtime storage and at compile
   time with explicitly supplied `Meta.Scratch`. It is that particular
   capability value/use which cannot cross to runtime, not the Allocator type.
   There is no source marker and no `IsCompileTime()`.
3. **Generated code is ordinary code.** It is bound, checked, inferred and
   projected like handwritten code, and it can mint no facts.
4. **Complete answers wait; source headers do not.** Enumeration waits for
   declaration producers. Shape waits for member producers. A derive head
   reserves a candidate, not proof of a conformance. Body checks wait for final
   bodies; they are not declaration producers. Queries form a dependency graph,
   and a real cycle reports its chain ([Generation order](#generation-order)).
5. **Handles carry the access of the place that made them.** `@derive` hands
   its generator the target with the target module's access; a generic function
   sees what its own module may see.
6. **No ambient authority.** The only outside inputs are declared input files,
   features, the profile and target facts, and every read is recorded. Tools,
   environment variables and network access belong to declared build actions.

## Learning order

```text
Use a library:          @derive(Eq, Serialize), $Assert(…), ordinary calls
Write reflective code:  const + Meta queries + value.$(field)
Generate code:          quote + $ + @derive and $F(…)
Take code apart:        quote patterns, @transform, quoted closures
Drive the build:        build.buk
```

Most programmers stop at the first two lines.

## Stages and values

**Execution and residual code are different.** An ordinary function called by
a const initializer executes normally in the evaluator, including ordinary
loops, mutation, failure and cleanup. In a runtime body, `const for` evaluates
its sequence now and emits a runtime body per element. It does not execute those
bodies now. Compile-time-only inference stops at these boundaries ([Six rules that make it predictable](#six-rules-that-make-it-predictable)).

For example, `output.Field(field.Name, value.$(field))` materializes the name
and resolves the member at compile time; the call and `value` stay runtime.
Only the smallest required compile-time expression is evaluated. A runtime
operand where a compile-time value is required is an error, not automatic
partial evaluation of the surrounding function.

There are three value domains, with no new source keywords:

| Domain | Admitted values | Where they may go |
| --- | --- | --- |
| Compile-time values | Ordinary evaluator values, plus `Type`, `Code`, handles and request storage | Other compile-time operations; handles retain authority and origins |
| Runtime constants | Compiler-proved Copy values whose entire reachable representation is initialized and portable; read-only static text/spans recursively satisfying this rule | Residual constants and projected constant data |
| Structural const arguments | Integers, bool, Rune, finite enums, and recursively structural arrays, tuples, records, unions and immutable text/spans | `[const N: T]` and stable generic identity |

Copy is necessary for materialization, not sufficient. Reject raw/native
addresses, mutable references, scratch pointers, resources, allocator identities,
and records that hide any of these. Views must point into immutable promoted
data or already admitted static data. A `@move_only` value never becomes a
reusable runtime constant. `Type` remains a distinct type argument kind; code,
authority-bearing handles and allocator capabilities are not structural const
arguments. `Record[MessageColumns]` therefore compares schema contents, never
the address or allocation identity of a span.

Structural equality is compiler-owned and typed: nominal type identity, case
identity, field order and recursively normalized values. It invokes no user
`Eq`/`Hash`, ignores padding, source locations and storage addresses, and uses
the same canonical encoding in-process and source-free. Aliases normalize as
ordinary types do. Floating-point const arguments are outside the initial domain;
their NaN and signed-zero identity needs a separate decision. Opaque values,
runtime-identity values and cyclic constant-key graphs are also excluded from
the initial structural domain; immutable sequence keys encode their length and
contents, including the selected content of a subspan. Symbolic terms
compare structurally after the finite normalizer; no general equivalence solver
is promised. Materialized static data has no stable address-identity promise.

**Freeze promotes a graph, not just its top-level buffer.** Its public mappings
are `String -> StringView` and `List[T]` / `OwnedArray[T] -> Span[T]`, with
materializable Copy `T`. It consumes its input through ordinary Take rules.
Promotion validates every reachable view, preserves valid offsets/aliasing,
copies request-backed immutable referents into compiler-owned static data, and
rejects dangling, mutable or unsupported referents. This matters for a list of
names sliced from scratch text. It is not enough to copy the list's outer buffer.
User types do not silently change representation: design them from Copy fields
and views. Budget exhaustion remains a compiler diagnostic, not hidden runtime
allocation or a catchable allocation failure.

**Storage.** `Meta.Scratch` is the named allocator capability for one root
evaluation request. Nested calls share that root's budgets and storage lifetime.
An allocation still supplies `in:` explicitly; helpers receive ordinary allocator
parameters. No runtime allocation acquires a default allocator. `Meta.Fields`,
code construction and reflection use compiler-owned immutable storage accounted
to the same budgets. Thus a derive needs no *user allocator*, but its compiler
memory and work are neither free nor unbounded. `Code` or a lifted handle list
retained after a request must own/rehome its compiler data and retain its checked
capabilities; it cannot retain pointers into reclaimed scratch.

**Execution limits.** Arithmetic uses the compilation target's widths and
semantics. The evaluator rejects executed clocks, randomness, arbitrary IO, FFI,
threads, suspension and native-host addresses. Ordinary typed failures are
catchable inside the evaluated program. An uncaught failure or Panic becomes a
diagnostic with the request trace. Work/memory/output/depth limits and
cancellation terminate evaluation outside Buk's catchable failure system.
Unsupported code in an untaken execution branch is not executed; ordinary
typing still applies except in explicitly unselected static-control regions.
No unsafe operation bypasses evaluator memory checks.

## Static control

- **`const if`** elaborates only the selected arm; the other arm must parse and
  nothing more. An ordinary `if` with a constant condition is still fully
  checked.
- **`const match`** matches a compile-time value and must be exhaustive, as
  usual.
- **`const for`** iterates a finite compile-time sequence (any Iterator the
  evaluator runs) and elaborates its body once per item, each in its own
  lexical scope.
  - In a statement loop, runtime `break` leaves the whole residual sequence;
    `continue` moves to the next instance. Every crossed iteration scope runs
    ordinary cleanup. All compile-time iterations are still elaborated: a
    runtime exit cannot hide an invalid later expansion. These control targets belong to the residual sequence, not to
    an implementation-specific unrolling loop.
  - List-position loops cannot contain runtime control transfers. When the
    enclosing function itself executes at compile time, ordinary runtime
    statements execute there under the same control and cleanup meanings.
  - Iteration, query work and generated item counts share finite budgets.
- **List positions.** In declarations, members, cases, match arms,
  struct-literal fields, arguments and parameters, the bodies contribute that
  list's items.
- **`const e;`** evaluates `e` now. Its value must be Unit, or Never for
  `fail`.
- **Late checking reaches the enclosing construct.** When static control
  depends on a generic parameter, the construct around it is checked late too.
  A `match` with generated arms is checked for exhaustiveness per instance, and
  a struct literal with generated fields for completeness ([staged generics](#staged-generics)).

## Insertion

`$(e)` evaluates `e` at the assigned compile-time stage and inserts one of:

| Position | Result required |
| --- | --- |
| Type | `Type`, or Code containing exactly one type |
| Member / case path | Authorized field, case, method or capture handle |
| Declared identifier / deliberate name reference | `Name` |
| Expression | Expression Code; function/parameter identity; materializable constant |
| Item list | Matching-category Code or a finite sequence of it |

All other combinations diagnose at the splice. A field initializer label may
use a Field handle, and constructor access still applies. A parameter identity
is usable only in the function that owns it. There is no implicit string-to-name
or string-to-code conversion. `Name(text)` validates one identifier and its
namespace use; it cannot introduce punctuation, a path or arbitrary source.

**Compile-time lifting inside quotes.** In a generated compile-time expression,
`$(v)` may embed an immutable `Type`, handle or handle sequence for later
compile-time use. Its stage and capability travel with it. This is distinct
from emitting a runtime constant and cannot smuggle a handle into runtime data.
Persistent Code validates/re-homes the lifted graph ([Stages and values](#stages-and-values)).

**Macro calls.** `$F(args)` resolves F and its parameter types before inspecting
the arguments. A parameter whose normalized type is exactly `Code` receives a
parsed code fragment with caller lexical/control bindings. Other parameters
receive evaluated compile-time values. A generic parameter cannot be inferred
to Code by trying both modes: specify it or use `F(quote (...))`. There is no
overload probing. Explicit `try` is required if F can fail, inside the outer
splice, for example `$(try Generate(schema))`; `$F` itself adds no implicit
failure conversion or runtime catch.

Code arguments capture the caller's already available lexical locals,
generic environment and control bindings. They do not demand completion of
the containing function that is currently being expanded.
Code arguments must parse. They need not typecheck before insertion unless the
generator asks a semantic query; unused code is not secretly evaluated. The
final inserted program is always checked. There is no token-tree grammar.
An expression supplies one expression, a block supplies a statement/body
fragment, and list fragments retain their category. Quote parsing uses Buk's
existing item grammars. A function declaration is one declaration fragment that
can be admitted at a legal module or member position; this does not require two
parses. An empty fragment can fill any empty item list. Otherwise the syntax
and its known insertion category must determine one parse; an ambiguous stored
fragment is rejected rather than guessed by trying binders.

A code argument may be inserted zero or several times: duplication duplicates
evaluation and may fail ownership checks. Once-only macros must deliberately
preserve evaluation order, place category and cleanup. The result affects only
the insertion site; it cannot mutate the surrounding syntax through a handle.

## Quotes and hygiene

**Names.** Free names in a quote resolve at its definition, except explicit
splices and the quote's own binders. Definition-site imports resolve while the
generator is checked; generated-dependent member lookup waits for its types.
Each insertion freshens its declared locals and remaps their internal uses.
Reusing the *same uninserted Code value* in inspection and insertion preserves
its declaration identities; a second insertion of nominal declarations into
the same scope conflicts under ordinary duplicate-name rules. A fresh local
is not permission to silently rename a public API.

Handles splice identities, never text. `Name("Customer")` deliberately
declares that spelling or resolves it at the insertion site. `Name.Fresh` makes
one fresh symbol shared by the generator's intended references. Neither form
adds access authority. Reflection/transforms of existing code preserve its
bindings rather than re-resolving names where the transformer lives.

**Control.** Code arguments retain the semantic targets of `return`, `break`
and `continue`, and the original failure/handler structure of `fail` and `try`.
Inserted code cannot accidentally return from a macro's helper or break a
macro-added loop. A target moved out of reach, including through a new closure,
is an error. New enclosing failure handlers do not silently intercept an
already-bound fragment's exits. Normal cleanup for every crossed scope still
runs. This is a deliberate macro-control rule, not ordinary textual paste.

A quote that declares a function binds control inside that function. A *body
fragment* with a bare `return` has a checked insertion-role target; it is bound
to the function whose body is supplied. It never means return from the generator
executing the quote. A naked break fragment without an internal loop or an
existing caller loop identity is invalid. `function.Body()` keeps the identity
of its owning function; putting it in a different function requires an explicit
supported rebinding operation, not ordinary splicing. The initial API offers
no arbitrary control-target rebinding.

**Lexical stages.** Every quote introduces a later stage. Its local binders,
including binders in residual `const for`, belong to that later stage. A splice
is assigned by its resolved non-global free variables:

1. All belong to the executing generator: evaluate now.
2. All belong to one later quoted stage: retain the splice for that stage,
   where its operands must be compile-time-known.
3. They span stages: diagnose; lift the earlier value explicitly in its own
   splice before combining it with later values.

Global declarations are stage-neutral; a splice with no non-global free
variables runs at the current generator stage. Ordinary local `let` values
inside the *executing generator* are known there; a quoted runtime local is
not known at its later compile time. Nested quotes repeat the same rule and
never search for a stage at which an expression happens to succeed. Renaming
does not change stages because the rule uses resolved binder identities.
`bukc expand` displays retained splices and their stages.

For `DeriveEq`, `$(head)` runs now, whereas `$(field)` belongs to the generated
static loop. A later expression combining `field` and an earlier `head` needs
an explicit earlier-stage lift, rather than an implicit capture. This is a real
learning cost; the M3 acceptance tests must demonstrate clear mixed-stage errors.

**One Code type, two available views.** Code always has a grammar category,
bindings and origins. Syntax matching can inspect parsed code without checking
its operand types. `code.Type()`, `code.Target()`, contracts and typed matching
facts demand the ordinary binder in the recorded context. If the necessary
type context is unavailable, the query diagnoses or waits on a known dependency;
it does not try candidate output contexts. There is no catchable "would compile"
query. Checked function bodies and quoted closures already have that context.

**Quote patterns.** Patterns match source-level constructs, not optimized MIR.
Ignore trivia and redundant parentheses, not casts, `try`, `await`, `take`,
short-circuit behavior or evaluation order. A hole captures one same-category
Code fragment; ordinary list patterns handle sequences. Repeated hole names
are invalid rather than implicit semantic equality tests. Binders introduced
by a pattern alpha-match binders in the subject; free name references compare
resolved identity. Unsupported syntax reaches an explicit fallback.

An operator between holes matches the source operator for any operand types;
this alone proves no algebraic law or pure behavior. A named call pattern
compares the resolved function identity. A member spelling on a hole is only
a structural filter; use its resolved member identity for semantic translation.
The SQL translator must check the actual operations, types and contracts, not
assume that every method named `Contains` means SQL membership.

`Walk` visits the original tree once in lexical preorder, including nested
syntax. `Rewrite` is a single bottom-up traversal of that original tree;
replacements are not recursively visited, preventing accidental rewrite loops.
Replacement category and binder-scope compatibility are checked; all changed
semantic facts are invalidated and recomputed. Body authority is checked before
either operation traverses a body. Pattern/traversal APIs are still a public
compatibility surface, albeit much smaller than exporting the compiler AST.

**Code-to-Code composition.** Before insertion, a declaration Code value may
be checked in its fixed destination context against its own declarations,
source headers and imports. It cannot import facts from a future sibling
generator. Inspection and insertion of that value share stable declaration
identities. `Registry(Protocol)` therefore refers to Protocol's declarations;
it does not regenerate an unrelated nominal copy. The owning splice/attribute
supplies this context to its evaluation. Code created without a unique
destination can still be constructed or syntax-matched, but destination-sensitive
queries diagnose until supplied through an owned insertion request. There is
no implicit caller-module search or automatic publication of inspected Code.

## Reflection and access

- **Visibility.** Reflection obeys ordinary visibility and authority at the
  place a handle was made.
  - A library generic sees the fields of an ordinary `export struct`, because
    they are public.
  - On a sealed aggregate it sees the fields with the same Look-only authority
    as direct access: reading works, while construction and `change` do not.
  - `Meta.Fields(T)` on an opaque type from outside its module diagnoses; it
    never returns a partial list.
- **Attached generators.** `@derive` and `@transform` pass their target with
  the target module's access. Their output is elaborated in that module, so
  `self.$(field)` on a hidden field works there.
- **Handed handles.** A generator handed a `Module` or `Package` handle gets
  what that handle allows. Nothing is ambient: `Meta.Package()` inside a
  library names the library's package.
- **Authority is attenuating.** A target handle grants only the access
  delegated for that target and output role, not a whole package, foreign
  bodies, unsafe grants or platform capabilities. `target.Head()` and derived
  handles retain this authority; copying, lifting or projecting a handle cannot
  increase it. Generated private-helper references require authenticated quote
  provenance and a closed dependency; `Name` never bypasses visibility.
- **Identity references and imports.** An authorized handle from an explicit
  module/package index is already a resolved identity. Splicing it rechecks
  access at the destination and does not need or introduce a textual import.
  Current-package indexes can supply internal identities; another module's
  private declarations and a dependency's internal declarations remain
  inaccessible. Ordinary textual names and `Name` splices still obey lexical
  import rules. A handle is not a means of broadening that lookup scope.
- **Identity.** Equal types with different access are equal types, and caches
  key on access. Generic type equality is not an authority token.
- **Recording.** Every read is recorded, including negative ones (an empty
  field list, a false `Implements`), for invalidation and for
  `bukc explain meta`.

## Staged generics

A generic function whose static control or `$` depends on its type parameters
is **staged**. Its staged extents follow these rules:

- **Extent.** Typing outside staged extents happens once, at the definition.
  A staged extent is the smallest enclosing construct whose check depends on a
  region: the statement for a statement region, the `match` for generated
  arms, the struct literal for generated fields. Flow and ownership (definite
  assignment, reachability, moves and loans) are verified per instance, as MIR
  already does.
- **Contract.** A staged function's public contract (failure, execution,
  effects, allocation) is fixed at the definition: declared, or conservatively
  inferred from ordinary code, declared bounds and the full contracts of
  statically resolved callees inside delayed extents. Joining those known
  ceilings does not require executing an unknown branch or iterating an unknown
  field list. An unresolved dependent call supplies no proof of a narrower bound.
  - No fact is inferred absent merely because dependent code has not expanded.
    Derive a conservative contract from declared bounds, or require an explicit
    contract where the model cannot express one. The first instantiation never
    fixes a later caller's failure/effect/relations contract.
  - Each expansion must fit that contract; an expansion that exceeds it is an
    instantiation error. Relations, backing, crossing, caller obligations and
    interface requirements participate alongside effects and failure.
  - A call in a region still spells `try` and `await` where the instance needs
    them.
- **Signatures and conformances.** Declared type/const expressions in signatures
  normalize under the ordinary generic type rules. Runtime values cannot select
  a signature, and delayed body expansion cannot rewrite its binders, parameter
  modes/types, result or failure type. A universal generic conformance requires
  a symbolic proof under its declared prerequisites; successful concrete
  instances do not establish it. A body that cannot justify its required
  universal contract is rejected or given an explicit narrower requirement.
- **Symbolic expansion.** A region expands as soon as its inputs are known,
  even symbolically: `Meta.Fields(Box[T])` is known before `T` is.
  - Generator MIR may manipulate rigid types as opaque `Type` handles and
    enumerate a symbolically known shape. This does not execute arbitrary
    unknown values of T or provide their layout.
  - An operation needing a concrete type, interface implementation or layout
    leaves the staged extent deferred until substitution. The initial design
    does not partially execute arbitrary MIR across an unknown branch.
- **Unknown is not false.** A query that cannot be answered yet waits. It never
  returns a provisional false.
- **What may select code.** Staged code may branch on facts that belong to the
  type's own declaration: kind, fields, cases, metadata, Copy and resource
  categories, and generic arguments. Their transitive semantic dependencies,
  including field types, are recorded; API diff reports relevant contract
  changes even when the outer declaration's text is unchanged. Conformance questions are narrower:
  - Whether a type implements an interface may stop compilation:
    `const if not Meta.Implements(K, Hash) { const fail … }`.
  - It selects between behaviors only within the owning package's closed
    conformance world for an unexported interface. This is the closed-interface rule; hiding a name alone does not
    establish that rule. Completion must prove that no dependent package can contribute a
    visible conformance. Otherwise require a bound or fail; do not branch on
    provisional absence. No later-package override or open specialization is
    introduced.
- **No SFINAE.** An instantiation failure is reported at the application, with
  a trace into the region. It never selects an alternative: Buk has no
  overloading and no "does this compile" query.
- **Projection.** The obligations, and the facts that selected branches, are
  inferred facts. They are projected into `.bki`, shown by `bukc explain` and
  reported by API diff, like every other inferred contract fact in Buk.

## Generation order

There are no repeated "keep generating until nothing changes" rounds. Each
generation invocation has one identity and one immutable output. New explicit
invocations contained in output become graph nodes, subject to cycle and output
budgets. The following dependencies make scheduling irrelevant:

1. **Headers are seeds.** Index source names, generic binders, imports,
   attribute paths and declared derive candidates before demanding bodies.
   `Meta.Sources(m)` enumerates these headers. A complete field/type shape is
   not a seed when it depends on member splices, constants or generated names;
   asking for it waits for those producers.
2. **Completion is per fact.** Declaration enumeration waits for declaration
   producers, shape for member producers, conformance selection for coherent
   applicable heads and their checked requirements. Known disjoint derive
   heads do not block an unrelated conformance query; unknown-output module
   producers may conservatively block it. This distinction is needed for a
   Debug derive to ask about an already declared field type's Eq. Body/contract
   queries wait
   for the relevant final transformed bodies and ordinary inference. A check
   or transform cannot add declarations, so it never blocks header enumeration
   just because it queries that enumeration. Dependencies already imported are
   completed under the same contract.
3. **An actual dependency cycle diagnoses.** A module generator cannot ask for
   the completed declaration set that includes its own output. It can read
   source headers, another completed module, or an explicit Code value such as
   `const Protocol = Generate(...); $(Protocol); $(Registry(Protocol));`.
   Conservative completion barriers may reject a cycle; they never answer with
   a partial set or use source order as a tie-breaker.

For lookup of a name absent from source headers, demand the finite set of
producers that may add declarations to that module, excluding no producer by
guessing its output. If this leads back to the requesting producer, report a
cycle. A *separate derive* can read a source type whose field type a module
generator creates when that generator does not depend on the derive.

**A derive candidate is not a conformance witness.** `@derive(Eq)` reserves
`Target: Eq` early so recursive signatures and candidate indexing are possible.
An unapplied interface family reserves a producer, as specified under
[attached generators](#attached-generators), rather than a wildcard witness.
Before `Meta.Implements` returns true, the generated head and prerequisites
must be completed and ordinary obligations must be satisfied. A failing derive
invalidates compilation; no result relying on it is committed or cached as
successful. Ordinary recursive method calls use their checked signatures;
they do not recursively execute the generator. Asking the evaluator to prove
its own pending conformance remains a cycle, not a special true answer.

**Final checks do not produce declarations.** Module-level `const Unit`
checks run against completed declarations and final bodies; a helper that emits
Code only returns a value until an explicit splice consumes it. A transform
sees its target's previous body and may read completed facts of other functions.
If it needs its own final contract, or mutually dependent transformed contracts,
report that dependency cycle. It cannot repeatedly transform until its own
analysis becomes satisfied.

Module generators may emit ordinary conformances under the existing coherence
rules. A query must include every package allowed to own a candidate (the type
and interface owners), including negative dependencies. Generic derive
requirements are produced once symbolically, never inferred from the first
concrete caller. Ordering of enumeration is module path, source declaration
anchor, then generator output position. Thread scheduling and incidental query
order affect neither identities nor semantics.

## Attached generators

**Derives.** `@derive(I(options))` resolves the interface declaration's single
`@Meta.DerivedBy` default through ordinary names. A direct generator
`@derive(G(options))` declares its interface using `@Meta.Derives(I)`; there is
no package scan for competing defaults. Without that metadata, G produces
companions only and reserves no conformance. Options are typed compile-time
values. The generator receives an authorized `Decl` and returns declarations.

A selector records interface declaration identity and constructor arity, plus
exact arguments when applied. A nongeneric or fully applied selector reserves
its exact candidate head. An unapplied family selector such as `From` reserves
one finite producer for this target and that interface family, not witnesses
for every `From[S]`. Queries for an application of that family demand the
producer once, then select among its finite exact emitted heads and checked
requirements using ordinary coherence. The generator does not search arbitrary
S values; for From they come from the target's eligible unary payload cases.
Duplicate normalized sources reject. No repeated expansion, provisional truth
or universal wildcard conformance results. Admission checks the target and
selected interface (including exact arguments for an applied selector) on every
emitted conformance. Family reservations and exact heads survive projection.

Output goes beside the target and may include private helpers or new companion
types. It cannot modify the target's fields, representation, visibility,
resource category or existing methods, inject state, reopen another type or
publish in another package. Member splices inside a type's authored body are
the explicit way to compute its members. `Derive.Conformance` is a library
helper for fieldwise derivation, not a solver that guesses arbitrary requirements.

**Transforms.** A transform receives an authorized `Func` and returns exactly
one body fragment. The compiler owns insertion into the original function.
This makes the header immutable by construction, but verification is still
essential: no change to receiver/parameter identity or mode, generics,
requirements, result/failure types, explicit contracts, interface-slot identity
or visibility can be smuggled in through Code. The body is re-bound in that
header, then ownership, cleanup, relations, effects, failure and execution are
recomputed. Derived facts are never copied as certificates. Callers, interface
conformance and `.bki` projection consume the final facts.

A bodyless function uses the same mechanism, except that `Body()` is unavailable
until a provider supplies a body. It still has an explicit header and any
required public relation/effect ceilings. This is not an alternate body for an
external symbol or an interface requirement: a declaration kind permitting a
generated definition must be selected, and two providers conflict. Subsequent
transforms may wrap that supplied body. No implicit `try`, `await`, Take,
allocator or resource disposal is added.

**Module attachment is a finite snapshot.** Module `@derive` targets the
module's completed top-level types before module-derived companion output.
Module `@transform` targets completed runtime function declarations and methods,
after declaration/derive generation, excluding compile-time-only generator
functions. It never descends into closure bodies as extra targets. Function
attributes run first, then module attributes, each in written order; a provider
must precede a transform asking for a body. Each invocation runs once. Attributes
in generated declarations are explicit new requests, not grounds to rescan a
module-wide attachment over its own output. Duplicate conformances/providers
diagnose, including overlap between local and module derive requests.

Generator execution dependencies must be ready before the generator runs.
Self-transforming a generator or its dependency so that evaluation needs the
result of that same transform is a dependency cycle. Keeping meta tools in
their own module is the ordinary, simple way to avoid it.

## Quoted closures

- **Binding.** `quote |x| body` binds exactly like an ordinary closure, with
  principal parameter and capture inference, but its value keeps its own
  per-site type.
- **`Quoted[Sig]`.** That type conforms to the compiler-known sealed interface
  `Quoted[Sig]`. Only verified quotation admission can mint this conformance.
  The interface provides invocation and the compile-time associated constant
  `Code`: the body plus its capture slots. A forged conformance or serialized
  handle is rejected, not trusted because its spelling matches.
- **Inference.** A fresh quoted closure takes one uniquely determined
  `Quoted[Sig]` bound as its expected contract, after other arguments resolve
  the ordinary type constraints. Conflicting or still-unknown contracts require
  an annotation. There is no conformance search to guess a parameter type.
- **Identity.** The quoted type includes its stable lexical site and enclosing
  generic substitution, not capture values. Different bodies with the same
  callable signature remain distinct; repeated execution of one site shares
  translation but binds each instance's current captures. Taking a quoted
  closure transfers its environment, not ownership of its borrowed referents.
  An escaping Query must prove its ordinary backing relations; use an explicit
  copy/take capture when a borrowed local cannot outlive it.
- **Captures.** A capture reflects as a place in the closure's environment.
  Access through it is the lesser of the base's authority and the capture's
  mode, so `predicate.$(capture)` through a Look parameter only reads.
- **Everything else** is the closure's own: storage, moves and backing.

## Authority, inputs and determinism

- **Inputs.** The evaluator is pure. Its inputs are:
  - values and handles;
  - files under declared input roots (`meta.inputs` in the manifest);
  - features and the profile;
  - target facts, which make the result target-specific.
- **Files belong to their own build.** The source location of the intrinsic
  input read determines its package, not the generator's caller. Logical paths
  are canonicalized and confined, including symlink escapes; directory queries
  record membership as well as bytes. Files are readable only while their own
  package compiles. A dependency's compile-time code, run during a consumer's
  build, cannot read the dependency's files; it uses constants frozen when the
  dependency was built. This keeps source-free parity.
- **Outside the package root.** Other files, tools, environment variables and
  network access belong to the build script's `Build` capability, with
  hermetic enforcement or an explicit opt-out that drops shared-cache claims
  ([build actions](#build-actions)).
- **What does not exist.** There is no compile-time mutable global state and no
  text-to-code insertion. Registries are queries, and code is quoted.

## Diagnostics and tooling

- **Reporting.** A generator reports through typed failure. Handles inside the
  error value become related source locations. `Meta.Warn` and `Meta.Note`
  record messages.
- **Failures in generated code.** The diagnostic leads with the user's site
  (`@derive`, `$`, or the instantiation), then the generator frame and quote,
  then the semantic fact.
- **`bukc expand`.** It shows:
  - generated declarations;
  - unrolled regions, with the values that selected them;
  - macro results;
  - each transform's before and after.

  The compiler never reparses its own rendering.

## Source-free and incremental

Exported ordinary functions need portable compile-time companions, using the
same versioned verified-body owner as generic capsules, plus their deduplicated
private execution closure. Unsupported runtime operations can exist in those
bodies; executing one under const authority diagnoses. Companions load on demand,
not all at package import. Absence, corruption or schema incompatibility is an
explicit diagnostic, never a fallback to dependency source or native execution.

Staged generics additionally carry unresolved staged Code, generic binders and
their obligation/contract data. Consumers authenticate origins, identities,
scope and authority and recheck generated code as they do capsules. A companion
permits execution, not public body inspection. Owned-source reflection, an
explicit transform attachment and an explicitly quoted closure are the entry
points for body inspection; importing a library is not consent to inspect it.

All inputs used by meta are dependency facts: executed body/companion versions,
types, positive and negative queries, access context, target/profile/features,
logical caller locations, file bytes and relevant directory membership. Record
them from M1 even before persistent reuse. Cache keys cannot use only a public
signature, and equal Type identity does not imply equal reflection authority.
Cached failures and diagnostics invalidate under the same dependencies.

Output equality cuts off dependents only when admitted semantics, projected
contracts and origin/diagnostic dependencies agree. Displayed text alone is not
an identity. Limits are checked on cached results too; a successful warm build
cannot evade a stricter work/output budget. Cold, warm and source-deleted builds
must agree on output, failure and authority, not just generated source text.

## Typed metadata

`@attribute(targets: [...])` marks an ordinary nongeneric struct as a metadata
payload. The target set is nonempty and consists of compiler-known declaration
categories. Fields and their defaults use ordinary constant semantics. For example:

```rust
@attribute(targets: [.Field])
export struct FieldPolicy
{
    Rename: Option[StringView] = .None;
    Ignore: bool = false;
}
```

Application evaluates a fully defaulted, stage-stable value of that exact nominal
type. Here stage-stable means an immutable, closed compile-time payload graph;
it is not synonymous with runtime-materializable data or structural const keys.
Authenticated Type/interface-constructor/Func identities may occur in metadata,
including the identity fields of `Meta.DerivedBy` and `Meta.Derives`. Names in
those fields resolve to declarations, not native function addresses. Projection
encodes stable identity, schema and attenuated authority, and the consumer
revalidates them. Scratch pointers, live mutable state, resources and forged
handles remain forbidden. Metadata attachment grants no additional access.
Unknown or duplicate field arguments, missing required fields, wrong types,
unstable values and wrong attachment targets diagnose. One exact metadata type
may occur at most once per target; use an explicit list-valued payload for
multiplicity. Metadata does not allocate runtime storage, emit a reflection
table or invoke a generator by itself.

`Meta.Has[M](target)` and `Meta.Metadata[M](target)` (and corresponding handle
methods) read typed payloads, never tokens. Presence, absence and each observed
value are exact query dependencies. Structural attributes such as `repr`,
`derive`, `transform`, `cleanup`, `must_drop` and link attributes remain a closed
compiler-owned set. Their spelling cannot be imitated to gain authority.

## Build actions

An optional `build.buk` executes ordinary Buk with an explicit `Build` capability
to declare a finite action DAG. `Build.Run` declares a tool action and returns an
artifact handle, not bytes from an immediately executed process. `Build.Provide`
binds an action output to a later compilation's declared input root. Generators,
transforms and checks target named compilation units through this same graph.
There is no imperative compiler `Check` / `Recheck` / `Emit` loop or hidden
generator fixed point. An action cannot consume its own downstream output.

Actions name tool identity/version, declared files, environment and network
policy, target, outputs and resource limits. Hermetic/shared-cache claims require
real host confinement, including child processes and filesystem escapes; recording
inputs alone is insufficient. A deliberate owner opt-out marks an action
nonhermetic and disables shared-cache claims. Tool failure fails the build.
Logical output names are confined and collision-checked; only complete outputs
publish atomically. Ordinary Meta evaluation cannot spawn tools or acquire this
capability implicitly. See [compiler architecture](../compiler/meta-evaluation.md)
and [delivery](../roadmap/meta-architecture-freeze.md).

## Provider vocabulary evolution

Provider libraries own their versioned operation mappings and runtime plan
formats. Quoted Code remains a Buk contract: matching a construct does not prove
its meaning is representable by another execution engine. A provider upgrade
must retain exact operation/capture/failure meaning for admitted inputs or issue
an explicit incompatibility diagnostic. Its schema, implementation, observed
semantic facts and target are translation dependencies; formatting is not.
Test every admitted family against independent native evaluation, including
negative/boundary values. No new provider extends a closed compiler IR schema or
gains body/unsafe access merely by registering its name.
