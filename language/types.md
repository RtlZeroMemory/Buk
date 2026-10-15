# Buk Type System

This document owns type categories, value semantics, products, sums, opaque
types, numeric rules, arrays, and defaults. Native fixed-array semantics are
owned in detail by [arrays](arrays.md).

The implemented module/local/inherent scalar-constant subset uses ordinary literal inference or an
explicit ordinary integer, bool or Rune annotation. Evaluation checks each integer
operation at its bound width, including unsigned underflow and signed minimum
divided by negative one; it does not widen intermediates to avoid overflow.
The [compile-time owner](metaprogramming.md) records current admission limits.

Buk is nominal by default and has no null, inheritance, universal object type,
implicit allocation, implicit dynamic dispatch, or broad implicit conversion.

The family table includes designed targets; the implemented subset is listed below.

| Family | Types |
| --- | --- |
| Signed integers | i8, i16, i32, i64, i128 |
| Unsigned integers | u8, u16, u32, u64, u128 |
| Index/length | usize |
| Target-width signed integer | isize |
| Floating point | f32, f64 |
| Other | bool, Rune |

`u8` is the ordinary safe unsigned exactly-8-bit, one-byte integer type. It is
not a character, Rune, text type, or automatically `C.UChar`. `usize` is the
ordinary safe unsigned machine-address-width size/count/index/layout-byte type;
it is 64 bits on the current admitted 64-bit targets. Matching width does not
make it an address, and safe integer/address conversions do not exist.
`usize.From(u8Value)` is exact, pure, noalloc, and infallible. Both otherwise
follow the ordinary numeric literal, comparison, conversion, and arithmetic
rules below.

Exact numeric `From` shares the consuming nominal [From protocol](failure.md).
Proven-Copy scalar arguments keep ordinary unmarked call ergonomics; explicit
`take` still retires a binding. Checked `TryFrom` borrows its scalar source and
fails with `NumericConversionError.OutOfRange`. Primitive and constrained calls
select the same nominal conversion identity: inside a generic body,
`u64.From(take value)` with `value: T` selects the in-scope bound
`u64: From[T]` (and `u8.TryFrom(value)` the bound `u8: TryFrom[T]`); without
such a bound the call is rejected, because the scalar conversion needs a
concrete integer source. Two such bounds on one scalar are two bounded
candidates for the same slot and the call is ambiguous. `Truncate` is the explicit
destination-width operation and is never considered by `From` or `TryFrom`.

The implemented ordinary integer set is i8, i16, i32, i64, isize, u8, u16,
u32, u64 and usize. isize and usize have the target pointer width, which is 64
bits on every admitted target.

Exact `From` exists only where the conversion is exact on every target. For
this rule isize and usize count as any width from 32 to 64 bits, so the same
program is valid on every target:

- a signed source converts exactly into a signed type at least as wide;
- an unsigned source converts exactly into a wider signed type, or into an
  unsigned type at least as wide;
- concretely: i8→i16/i32/i64/isize, i16→i32/i64/isize, i32→i64/isize,
  isize→i64, u8→every wider integer (signed or unsigned, including isize and
  usize), u16→i32/i64/isize/u32/u64/usize, u32→i64/u64/usize and usize→u64.

Every other distinct ordered pair, including u64→usize, i64→isize and
isize↔usize, has `TryFrom`. Every distinct ordered pair admits explicit
`Truncate`, which keeps the value modulo 2^width of the destination. No
conversion chain or best-common-type search is performed.

The exact native bridges pair an integer with the C scalar of the same width
and signedness on every admitted target, in both directions:

- i8↔C.SChar, u8↔C.UChar;
- i16↔C.Short, u16↔C.UShort;
- i32↔C.Int, u32↔C.UInt;
- i64↔C.LongLong, u64↔C.ULongLong;
- isize↔C.SSize, usize↔C.Size.

C.Char, C.Long, C.ULong and C.WChar vary by target and have no bridge. Native
signed error sentinels are interpreted before conversion.

Rune is one Unicode scalar value: at most U+10FFFF and never a surrogate. Its
representation is the u32 scalar value. Runes compare by that value and have
no arithmetic or bit operations. `u32.From(rune)` is exact. `Rune.TryFrom(u32)`
fails with `NumericConversionError.OutOfRange` outside the scalar values.
`Rune.FromTrustedScalar(u32)` is the unsafe trusted representation cast behind
that check; its caller vouches for the scalar value inside a reasoned unsafe
block.

`f32` and `f64` are IEEE-754 binary32 and binary64. Decimal literals require a
fraction or exponent and may contain digit separators. They round directly at
their contextually selected width using nearest-even; an unconstrained float
literal defaults to f64 after available concrete context propagates. Typed
values do not change width implicitly. A finite literal whose correctly rounded
value at its width is infinite is rejected at the literal (SEM006); a literal
below the smallest subnormal rounds to the nearest subnormal or to zero as
ordinary IEEE rounding (decision FB6).

Arithmetic `+ - * / %` is IEEE arithmetic with nearest-even rounding and no
overflow Panic. `%` is fmod-style remainder (truncated quotient), with the sign
of its finite dividend. Overflow yields signed infinity; invalid operations
yield NaN. Ordinary multiply followed by add retains two roundings. `MulAdd`
is fused with one rounding. Arithmetic promises no NaN sign or payload stability.
Comparisons are ordered IEEE predicates, except `!=`, which is true when either
operand is NaN. Both zero signs compare equal. Floats implement neither Eq nor
Ord. `Float.TotalCompare` compares same-width representations by IEEE totalOrder,
distinguishing zero signs, NaN signs, signaling/quiet state and payloads.

`ToBits` and `FromBits` preserve every representation bit, with u32 for f32 and
u64 for f64. `Abs` clears the sign bit, including on zero, infinity and NaN.
`Sqrt` preserves negative zero, yields positive infinity for positive infinity,
and NaN for negative nonzero inputs or NaN. `Round` rounds halfway away from
zero. `Floor`, `Ceil` and `Trunc` round toward negative infinity, positive
infinity and zero respectively; they preserve zero signs and pass through
infinities and NaNs. No operation specifies a resulting NaN payload.
`Min`/`Max` return the number when exactly one operand is NaN, NaN when both are
NaN, and negative/positive zero respectively when both operands compare zero.

Integer-to-float `From` exists only when every source value is exactly
representable by the destination significand. Otherwise `RoundFrom` explicitly
rounds nearest-even. f32-to-f64 `From` is exact; f64-to-f32 `RoundFrom` rounds
nearest-even and overflow yields signed infinity. Widening and narrowing
preserve signed zero. Integer `TryFrom` accepts only finite, integral,
in-range float values and otherwise fails with NumericConversionError.OutOfRange.
No integer conversion implicitly rounds a fractional value.

Float constants admit literals, references to admitted float constants and sign
negation through the same exact typed representation path as runtime literals.
Arithmetic, math and conversion folding outside this subset are rejected at
their source expression; host arithmetic does not establish runtime bit parity.

Unconstrained integer literals default to i32. The accepted
[expression-local defaulting amendment](inference.md#delayed-integer-defaulting--separate-semantic-amendment)
defers that default until available concrete context has propagated. Existing
typed values and named constants never retype at a use. This timing change adds
no widening or float admission.
Non-literal conversion is explicit. Checked integer arithmetic panics on overflow;
wrapping, saturating, truncating, and unchecked behavior use named operations.
Float types do not implement total-order Ord.

## Products and views

Struct is the nominal owning product. View struct is a nominal non-owning
product whose backing is the union of its fields. Owning fields does not prove
independence from external backing: admitted aggregates and containers retain
the backing of borrowed fields/elements, including through opaque wrappers.
Do not add `view` merely to conceal an owned field or to make a Clone appear
independent. [Duplication and surviving backing](borrowing.md#duplication-and-surviving-backing)
owns the contract; authenticated internal backing has its separate lifecycle proof.

    export struct User
    {
        Id: UserId;
        Name: String;
        Retries: usize = 3;
    }

    export view struct SplitView[T]
    {
        Left: Span[T];
        Right: Span[T];
    }

Defaults are compile-time-known, effect-free, and noalloc. They cannot create
a resource or capability. `take original with { ... }` consumes and retires the
source, transfers every unchanged field, and applies ordinary obligation rules
to each replacement. Product update never clones implicitly. Replacements are
evaluated in source order. Those written before the first replacement of a
non-Copy field are evaluated while the source is still whole: they may read it
(never move out of it), and an exit there leaves the source to its ordinary
cleanup. From the first non-Copy replacement on, the source has been taken
apart: a replacement there cannot read the source (SEM118), and a transfer
there cannot be followed by an operation that can exit (SEM173). The old value of a replaced non-Copy field is retired as
an assignment retires it, so a field whose old value needs an explicit
disposition (a MustDrop or `Shared` value) cannot be replaced (SEM118). A
with-update of an owner with its own exact `@cleanup` must keep one field
through which the cleanup obligation transfers to the result: some field stays
unchanged, at most one unchanged field is non-Copy, and every replacement is
Copy; any other with-update of it (replacing every field, moving several fields,
or replacing a non-Copy field) is rejected (SEM118).
BA14's complete-product update remains the intended source-order contract;
BF-G3B4 records these implemented destructure/rebuild restrictions. An update
binding form that lifts them is future work. Exact semantic cleanup, automatic
StorageReclaim and a generic MustDrop permission are separate obligations; none
of them substitutes for the others.
Product fields inherit the containing declaration's visibility. Thus the fields,
construction, and destructuring of `export struct User` and `export view struct
SplitView` are public. Mixed public/private fields are absent; an abstraction
boundary uses `opaque` plus module-owned constructors/views.

The compiler-known Foundation identities `View[T]` and `MutView[T]` are the
single exception to ordinary source-declared view products: their source
declarations have no fabricable fields, their one-address payload is hidden
InternalAbi, and only compiler/trusted-Std authenticated place operations may
construct them. This exception does not authorize another hidden view-struct
family.

`View[T]` is Copy and grants shared observation. `MutView[T]` and
`MutableSpan[T]` are MoveOnly exclusive tokens: assignment transfers the token,
and Change passing reborrows it. Look passing of a directly held write token
lends exclusive authority over its referent without permitting replacement or
consumption of the token. Look access through a containing value grants only a
shared downgrade; forwarding it cannot restore write authority.
None transfers ownership of the viewed T. Union case replacement is an
exclusive strong update resolving the old payload's loans and obligations;
see [borrowing](borrowing.md#discriminant-sensitive-places-and-strong-updates).

Tuples are local structural values and do not promise a stable foreign ABI.
Fixed inline arrays use the dedicated structural type `[T; N]`, where N is a
compile-time `usize`; there is no `Array[T,N]` nominal/generic compatibility
type. Runtime-length owned arrays use `OwnedArray[T]` and capture storage.
SmallList[T,N] is inline fixed-capacity runtime-count storage; List[T] is the
growable contiguous owner. See [arrays](arrays.md) and
[Std collections](../std/collections.md).

## Sums and identity

Enum is a tag-only nominal sum. Flags enum has an explicit unsigned
representation and permits combined bits. Union is a checked tagged sum with
payloads. Cases inherit the containing sum's visibility. Open/closed evolution
is owned by [evolution.md](evolution.md).

Option[T] and Result[T,E] are ordinary data. Never is uninhabited and joins
into any expected result position without adding general tail expressions.

Opaque introduces distinct nominal identity over a representation. Construction
and extraction remain module-owned. Representation equality creates no
implicit conversion.

Copy is a compiler-known structural property, never an interface or derive.
It is forbidden when fields carry MoveOnly, MustDrop, capability, or unique
identity obligations. Generic code states that it copies a value of a type
parameter with the bound `requires T: Copy` (combined as `requires T: Ord +
Copy`). In bound position `Copy` is the builtin predicate
`buk.builtin/predicate/Copy`, supplied by the prelude: nothing conforms to it
and nothing derives it. Satisfaction is structural and checked from the
signature wherever the bound applies, with a located diagnostic (SEM095);
without the bound a type parameter is never Copy. Clone is explicit duplication with visible storage and
failure. Native-array Copy/MoveOnly/MustDrop facts account for the normalized
length and element facts; zero-length arrays carry no initialized element
obligation.

`@move_only` is the single explicit opt-out for a structurally copyable type
that models unique identity. `@must_drop` states a root obligation; both facts
propagate structurally.

Eq, Hash, and Ord are nominal interfaces. User products and payload sums require
explicit conformances or derives rather than structural satisfaction. The
accepted [finite-enum amendment](#finite-scalar-enums) adds compiler-known
nominal Eq/Hash for enums; it is not implemented by this documentation change:

```buk
export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; }
export interface Hash requires Self: Eq
{ func Hash(self, state: HashState): HashState [pure, noalloc]; }
export interface Ord requires Self: Eq
{ func Compare(self, other: Self): Ordering [pure, noalloc]; }
```

`==` uses `Eq`; `!=` is its negation. Relational operators derive from the one
`Ord.Compare`. `Compare(a,b) == .Equal` iff `a == b`, and equal values hash
equally. Primitive floats retain IEEE comparison syntax but implement neither
generic Eq nor Ord; total comparison uses `Float.TotalCompare` or a deliberate
wrapper. Opaque types never forward these semantics automatically.

`Clone` independently duplicates owned data in one explicit or lexical
destination while preserving any copied external views' backing; it does not
promise that the entire result is independent. It may fail only through allocation, and is Direct with no
IO, FFI, process, network, or shared-retain behavior. Resources use named
domain duplication. See [ownership](ownership.md) and
[derivation](derivation.md).

```buk
export interface Clone
{
    func Clone(self, in storage: Allocator): Self fails AllocError;
}

export interface ToOwned
{
    type Owned;
    func ToOwned(self, in storage: Allocator): Self.Owned fails AllocError;
}
```

These allocation-aware protocols live with Allocator in Std.Memory; their
semantic identities are compiler-known and prelude-visible. Calls use
`.Clone(in: arena)` and `.ToOwned(in: arena)`.

For equivalent initial HashState values, equal inputs produce equivalent final
states. HashState is Kernel-owned opaque `i32` policy. Compiler-known
`HashState.Seed(bits: u32)` and `state.Mix(bits: u32)` admit that policy and
promise no serialized hash or iteration order. A local opaque named HashState
does not receive those operations. Resource/capability owners do not derive value semantics from
native representation; domains expose a stable logical key or named identity
comparison, and explicit Eq must remain valid for the value's lifetime.

Values frozen from compilation satisfy a structural stage-stability predicate.
Resources, MustDrop values, pointers, allocator identity, semantic handles,
runtime callables, and compiler-private IDs are not stage-stable; diagnostics
name the blocking field path.

Default layout is compiler-owned. Explicit representation, such as @repr(C),
states ABI intent but not ownership, initialization, or safety. Native
`[T; N]` default layout is inline compiler-cohort InternalAbi; supported C fixed
array layout is a separate explicit CAbiSafe decision.

String/StringView carry valid UTF-8; String is immutable. Their Eq/Hash/Ord are
ordinal UTF-8 byte identity/order, never normalization, folding, or locale.
Rune is one scalar. Simd[T,N] identity is logical element/lane count, not a
physical register; only coherent compiler-known scalar lane domains qualify.

Raw C untagged unions are explicitly unsafe represented storage, distinct from
Buk tagged unions. The CAbiSafe predicate recursively admits only exact C
scalars/pointers/function pointers/fixed arrays and explicitly represented
aggregates. Open C enums default to transparent integer wrappers; foreign bool
representations remain exact until safe conversion.

Temporal values are nominal: Instant, LocalDate, LocalTime, LocalDateTime,
Offset, OffsetDateTime, ZonedDateTime, Duration, and Period have no implicit
conversion among semantic families. LocalDateTime becomes timeline-resolved
only through explicit AtOffset or TimeZone.Map. Period has structural Eq/Hash
but no Ord; OffsetDateTime/ZonedDateTime timeline ordering is explicit through
their Instant.

## Recursive types

A type may own values of its own type, directly or through other types, only
through separately allocated storage:

```buk
struct Node { Value: i32; Next: Option[Box[Node]]; }
struct Tree { Label: i32; Children: List[Tree]; }
union Expr { Literal(i64), Add(Box[Expr], Box[Expr]), Call(List[Expr]) }
@derive(Eq, Ord) union Chain[T] { Nil, Cons(T, Box[Chain[T]]) }
```

**Edges.** The type graph has two kinds of edge:
- a *storage edge* is the payload edge of a separately allocated storage owner:
  `Box[T]`, `List[T]` and `OwnedArray[T]`;
- an *inline edge* is every other containment: struct fields, union case
  payload fields, tuple elements, the representation of an opaque type, and the
  element of `[T; N]` and of `SmallList[T, N]` whatever the extent (nonzero,
  zero or dependent). `SmallList` never spills to separate storage, so it is
  never a storage edge, and a zero extent still counts as an edge.

**Membership.** A type is *storage-recursive* when it is a member of a strongly
connected component of the type graph that contains at least one storage edge.
Membership is the rule: a type that only reaches such a component, such as
`struct App { Count: i32; Root: Tree; }` or a `@must_drop` holder of a `Tree`,
is ordinary and follows the ordinary rules. Mutual recursion
(`Forest { Trees: List[Tree] }` with `Tree { Sub: Option[Box[Forest]] }`),
recursion through fixed arrays and `SmallList` of storage owners
(`[Option[Box[Node]]; 2]`, `SmallList[Box[Node], 4]`), through an opaque
wrapper of a collection, and generic recursion are all legal, subject to the
two rules below. Recursion through `Shared[T]` or `Weak[T]` claims is not
storage recursion; claims are MustDrop roots released explicitly.

**Inline-only cycles (SEM044).** A component whose cycles consist of inline
edges alone has no finite size: `struct Node { Items: [Node; 2]; }`,
`struct Node { Items: SmallList[Node, 0]; }` and `opaque Bad: Node;` with
`struct Node { B: Bad; }` are SEM044 at each member declaration. Types that
only reach the component are not reported again. The message names the inline
member and suggests `Box`, `List` or `OwnedArray` for it.

**Recursive storage is obligation-free (SEM150).** No member of a
storage-recursive component may reach an obligation root, following inline and
storage edges alike, so a `List[Handle]` field is a root path. The roots are:
- a `@must_drop` type, or one that owns an exact `@cleanup`;
- a `Shared[T]` or `Weak[T]` claim;
- an erased interface owner, whose reclaim would run a stored discharge;
- a `must_drop` callable member, whose environment may own an obligation
  (decisions CE2 and CE10);
- a MustDrop-permitted type parameter, in the generic function positions that
  [generics](generics-interfaces.md) names;
- a missing definition or an exhausted walk, which fail closed.

A cycle back edge contributes nothing, and the declaration's own type
parameters are unbounded, not roots; a concrete application such as
`Tree[Handle]` is checked where it is requested. The non-owning `Allocator`
capability is not a root. An unmarked callable member, repeatable or consuming
(`func take`), is a storage leaf, not a root: its environment is obligation-free
(decision CE1), and the node's reclaim reclaims the storage that environment
owns through the callable's cleanup word, exactly once (a Take invocation
consumes it first). The reclaim of a callable member's environment recurses
natively once per nesting level (one callable whose environment holds a node
whose callable member holds another), so that depth is bounded by the native
stack rather than by the recursive-storage stack model
([RECURSIVE-RESOURCE-001](../roadmap/slices/RECURSIVE-RESOURCE-001.md) owns a
constant-stack reclaim through callable environments). SEM150 is reported at each declaration whose own member introduces a root,
naming the member and the path to the root, and at each source syntax that
requests an obligation-carrying concrete application. Written type syntax
requests each application at the syntax that names it, so
`Option[Box[Tree[Handle]]]` is one report, at `Tree`. An inferred type, such as
the tuple result of a generic call, requests every application it contains, at
the expression whose type it is. Reports are ordered by the package source path,
then the source offset. A
resource held by a recursive structure lives in a non-recursive owner, for
example a `List[File]` indexed from the nodes, or in a holder that only reaches
the recursive part.

**Recursive types need a finite value (SEM417).** A storage-recursive
declaration that safe Buk cannot construct is SEM417:
`struct Node { Next: Box[Node]; }`, `struct Pair { Items: [Box[Pair]; 2]; }` and
`struct Stream[T] { Head: T; Tail: Box[Stream[T]]; }` have no finite value. The
inhabitation rules apply at declarations, with the declaration's own type
parameters assumed inhabited:
- a struct or tuple is inhabited when every member is; a union when some case
  has every payload inhabited (a case without payload counts);
- `Box[T]`, `Shared[T]` and `Weak[T]` are inhabited exactly when `T` is, and
  so is `[T; N]` with a nonzero or dependent `N`;
- `List`, `OwnedArray`, `SmallList` and `[T; 0]` are always inhabited;
- `Never` and zero-case unions are uninhabited; every other type is inhabited.

SEM417 is reported only when the cycle itself is the cause (the least fixed
point of these rules marks a member uninhabited and the greatest fixed point
marks it inhabited), once per component, at its first member declaration by
package source path and source offset. A member that is uninhabited for a reason
outside the cycle, such as a `Never` field, keeps its ordinary meaning.
Applications are not rechecked after instantiation, so `Tree[Never]` is not
reported. The message names the cycle's members and suggests
`Option[Box[...]]` or a collection.

**Precedence.** SEM044 suppresses SEM150 and SEM417 for the same component.
SEM150 and SEM417 are independent: a component that is both obligation-carrying
and uninhabited gets both, each at its own location. A growing application that
GR1 rejects with SEM080 is not also reported as an inline cycle.

**Generic recursion.** Generic recursive types are checked at their
declarations and at their concrete applications. A type whose members
instantiate one of its own templates with strictly growing arguments, directly
or through mutually recursive templates, is SEM080 under GR1
([generics](generics-interfaces.md)).

Recursive owners are ordinary owners: moves, `IntoInner`, assignment over an
occupied place, `Replace`, views, patterns and every exit follow the ordinary
ownership and borrowing rules. Their StorageReclaim is specified in
[ownership](ownership.md#storagereclaim-of-recursive-owners) and its native
stack model in [memory](memory-allocation.md#recursive-storage-and-the-native-stack).

## Inherent scalar constants

Struct/view-struct, enum/union and opaque bodies may own ordinary
`const Name [: Type] = expression;` declarations. A member is module-private
unless exported; an exported member requires an exported nominal owner. Select
it as `Type.Name`, including through a type alias or imported type. Identity is
the resolved nominal owner and member name, so distinct owners may reuse names.
Constants share the member namespace with fields, cases and methods. Runtime
locals and local constants retain name precedence over nominal type spellings.

Initializers use the module scalar dependency/evaluation owner and may reference
module values and qualified inherent values. Forward references and checked
arithmetic work; cycles, effects, unsupported widths and finite-limit excess
reject. Values normalize into uses, including public/source-free bodies, without
exposing private dependencies. Exported values use the existing authenticated
owner/member projection key. Generic owners retain one typed scalar recipe per
declaration, selected through a valid type application or alias. Initializers bind
with the owner's abstract lexical parameters, which shadow module type names and
aliases. Each application substitutes its own exact arguments before evaluation;
it cannot reuse the first application's value. Const parameters have exact usize
kind. The [S01 inventory](../roadmap/history/s01-const-index-acceptance.md) records dependent
values, associated defaults and required extents. S15 admits flags enums under
CORE-BITS-001; inherent Cases/Count occupy this same member namespace.

## Text constants

Module and inherent constants admit `const Name: StringView = "literal";`.
The annotation is required and the initializer is exactly one string literal,
with the ordinary escape set. References, calls, concatenation, conditionals
and other initializers are rejected. Local StringView constants and
interface/conformance associated text constants remain outside this scope.

The bytes have static backing, with no relation to local or parameter storage.
Uses normalize to the same literal in concrete and generic bodies. A generic
nominal owner may declare an invariant text constant; every valid application
or alias selects that same value. Visibility and authenticated owner/member
identity follow ordinary constants; an exported inherent constant requires an
exported owner.

Exported values are part of PublicContractHash. Private text reached only by
an exported generic body is embedded in its capsule without exposing the
private declaration: editing it changes the capsule/body identity and consumer
specializations, while leaving the public contract hash unchanged. A private
literal reached by no exported body affects neither public contract nor capsule.

## Integer operations amendment

[2026-09-14 assessment](../roadmap/history/fable-design-reassessment-2026-09-14.md#p1--real-omission-materially-underestimated-implementation),
CORE-BITS-001. These operations apply to every implemented ordinary integer.
isize has target pointer width and signed range. i128/u128 are accepted later
width targets, requiring their own ABI/constant/conversion/native
qualification. The implementation-width inventory above remains authoritative.

Integer `& | ^ ~ << >>` and their compound assignments are fixed built-ins;
`%=` completes ordinary arithmetic assignment. Shift RHS is u32. A count at
least the value width Panics before any native shift; negative counts reject.
Left shift discards shifted-out bits, signed right shift sign-fills, and unsigned
right shift zero-fills. All obey existing source-order snapshot and cleanup law.

Flags support `& | ^ ~`, not shifts. Complement is restricted to the union of
declared bits; Empty is zero, All is that union, Has(mask) tests all mask bits
(including true for Empty), and IsEmpty tests zero. Raw conversion rejects
unknown bits. Ordinary enums gain none of these operators.

Named integer operations are inherent, Direct, pure and noalloc:
WrappingAdd/Sub/Mul use modular width; WrappingNeg is signed modular negation.
SaturatingAdd/Sub/Mul clamp to the type's minimum/maximum. CheckedAdd/Sub/Mul
return Option[Self] on representability; CheckedDiv returns None for zero or
signed-minimum / negative-one overflow; CheckedShl returns None for an invalid
count and otherwise uses the same bit-discarding shift. LeadingZeros,
TrailingZeros and PopCount return u32, with zero's zero-count equal to width.
RotateLeft/Right take u32 counts modulo width. ByteSwap and exact-width
To/FromLittleEndianBytes and BigEndianBytes use [u8; width / eight]; byte order
is explicit and independent of host endianness. No failure/heap wrapper is added.

A sealed Integer interface may expose only the exact operations needed by the
range consumer through ordinary nominal conformance. Do not add a speculative
complete numeric trait hierarchy. Finite width/operator/constant matrices,
oversized-count Panic cleanup and source-free/native parity gate publication.

## Finite scalar enums

CORE-ENUM-001, paired with CORE-BITS-001;
[N1/N7 assessment](../roadmap/history/claude-follow-up-reassessment-2026-09-14.md)
records corrections and acceptance. A tag-only enum intrinsically satisfies
nominal Eq and Hash with one compiler-known conformance per type. Equality is
case identity; hashing obeys HashState's seed/policy contract, not a stable
serialized tag hash. Explicit/derived replacement Eq/Hash conformances conflict;
opaque wrappers and payload unions gain no automatic forwarding or conformance.

`enum Name: IntType { ... }` fixes an admitted integer representation. Case
discriminants are constant expressions or sequential successors (initial zero);
duplicates, unrepresentable values and successor overflow diagnose. Explicit
source numbers still follow first-party named-constant policy. Without a
representation clause the physical layout is compiler-owned and integer
conversion is unavailable. It does not become stable through declaration order.

For explicit representation, the exact representation type's From is infallible
on a valid enum; Name.TryFrom validates membership, including holes. Extend the
existing NumericConversionError with InvalidDiscriminant and UndeclaredBits
for enum/flags conversion, preserving OutOfRange for numeric range failures.
These remain the existing nominal From/TryFrom protocols. The added error cases
require an atomic public-contract/exhaustive-use migration with the enum lane.

Every admitted enum exposes inherent Count: usize and Cases: [Self; N] in
declaration order. Count is an ordinary inherent unsigned constant. Cases is
the bounded declaration-order table reconstructed from projected case rows at
use; it occupies the member namespace but is not a scalar constant recipe.
Conflicting members diagnose. Cases may require static table storage, but no
per-use heap allocation. Case/order/representation
changes participate in projection and API diff. Ord remains explicit: derived
Ord uses numeric discriminants when represented and declaration order otherwise.
Derive admission remains at the Meta/derive gate; scalar support does not require
implementing general derives early.

Explicit representation and @repr(C) prove layout intent only. Foreign ingress
uses the exact raw ABI integer and checked admission before a safe closed enum
exists, including nested aggregate fields; invalid native tags never reach a
safe match. Open foreign enums remain integer wrappers. FFI qualification must
prove the actual target ABI rather than infer it from spelling.

## Flags values and admission

CORE-BITS-001 requires an explicit unsigned representation and the invariant
`value & ~All == 0`. Distinct power-of-two declarations define atomic bits.
Zero/multi-bit composite constants may name only combinations of those atoms;
they introduce no extra bits. Distinct composite names may share the same
admitted combination; uniqueness applies to atoms and ordinary enum cases, not
to equal-bit aliases. Cases contains atoms once in declaration order;
Count is their number, not the number of representable combinations. Matching
must cover combinations as well as atoms; Cases is not an exhaustiveness proof.

Empty is zero; All is the union of atoms. `& | ^` preserve the domain and `~`
is masked by All. Has(mask) means all requested bits, so Has(Empty) is true.
Bits() returns the exact unsigned representation. TryFrom rejects undeclared
bits with NumericConversionError.UndeclaredBits; FromBitsTruncate explicitly
discards them. There are no implicit conversions or shifts. Eq/Hash are
intrinsic nominal conformances; ordinary Ord derivation is not granted to flags.

Raw FFI input is an integer until validation; annotation alone cannot mint a
flags value. Integer serialization, when its library/derive lands, uses Bits
and checked TryFrom, never truncation by default. Generated member names follow
ordinary collision checks. Atomic/composite declaration order, zero-bit sets,
all-bits masks, duplicate atoms, unknown bits and source-free/native validation
belong to the same acceptance as operators.
