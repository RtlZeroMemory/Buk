# 6. The type system

**Decision.** Zaken has a small nominal type system:
- scalars, structs, enums with payloads, tuples, fixed arrays and views;
- optional values, function types and nominal interfaces;
- generics checked once against their interface bounds;
- local type inference;
- explicit conversions.

Zaken omits higher-kinded types, variance, inheritance, overloading,
specialization, global inference and implicit conversions. Each omission has a
replacement or a reason in §6.6. Research basis:
[research/06-ext-meta-types.md](research/06-ext-meta-types.md) §3.

Status: Zaken proposal.

## 6.1 Type constructors (the complete list)

| Constructor | Example | Notes |
| --- | --- | --- |
| Integers | `i8 … i64`, `u8 … u64`, `int` (= `i64`), `byte` | Trap on overflow in every build; `+%` wraps; `+\|` saturates; `x.CheckedAdd(y)` returns `?T` |
| Floats | `f32`, `f64` | IEEE 754; no implicit conversion to or from integers |
| `bool`, `rune` | | `rune` is a Unicode scalar value |
| `void` | | Result type of functions that return nothing; written only in function types |
| `Never` | | The type of `panic(…)` and `fail` expressions; `fails Never` = cannot fail |
| Structs | `struct Point { x: f64; y: f64 }` | Nominal product; fields are private unless marked `export` |
| View structs | `view struct Cursor { … }` | Hold views, Copy data and owned values (D-36, [04-memory](04-memory.md)) |
| Enums | `enum Shape { Circle(r: f64); Empty }` | Nominal sum with named payloads; exhaustive `match` |
| View enums | `view enum Token { Ident(name: str); End }` | An enum whose payloads may hold views; a view kind |
| Tuples | `(int, str)` | Structural; also used to return several values |
| Fixed arrays | `T[N]` | Values; `N` is a literal, a named constant or a constant parameter (D-92, D-155) |
| Views | `T[]`, `str`, `view T`, `change T`, `change T[]` | Read-only slice, UTF-8 text, single read-only value, single exclusive value, exclusive slice. `str`, `T[]` and `view T` are Copy; `change T` and `change T[]` are move-only. The `change` forms appear as types only in fields and results. |
| Optional | `?T` | Sugar for the Std enum `Option[T]`; niche-optimized for views and handles; no null exists |
| Functions | `(A, B) => R fails E`, `take (A) => R` | One spelling for lambdas, function values and parameters. `(A) => R` may hold borrows (a view kind); `take (A) => R` is owned. |
| Generic instances | `List[T]`, `Map[K, V]`, `Pool[T]` | Square brackets |
| Dynamic interface values | `any Writer` | A fat pointer (data, witness table); the only dynamic dispatch. `any I` is a view; the owned form `Box[any I]` requires an owned concrete type. |
| Raw pointers | `*T`, `*change T`, `T[*]`, `change T[*]`, `T[*:0]`, `?*T` | Creating and casting is safe; dereference and arithmetic only in `unsafe` (D-79, D-91) |
| C scalars | `c_int`, `c_long`, `c_char`, … `c_wchar` | Distinct builtin types with per-target layout, not aliases (D-91, A1) |
| Ranges | `Range[T]` | Builtin (`0..n`, D-76) |

Text has two types. `str` is a view of valid UTF-8. `String` is owned, growable
UTF-8 and lives in Std. String literals are `str` with static storage. Byte data
is `byte[]` or `List[byte]`.

## 6.2 Rules

**Nominal by default.** A type conforms to an interface only by an explicit
`extend T: I { … }` or `@derive(I)`. Explicit conformance has three benefits:
- conformance lookup is a cheap, cacheable fact;
- errors name the missing conformance, not a structural mismatch;
- derive is simply "emit a conformance" ([08-metaprogramming](08-metaprogramming.md)).

Only tuples, arrays and views are structural.

**Coherence.** A conformance `T: I` must live in the package that defines `T` or
the package that defines `I`. Overlapping conformances are errors, and nothing
can override one. Blanket conformances (`extend[T: Display] List[T]: Display`)
are allowed in the package that owns the interface or the generic type. A
newtype covers the remaining cases. This is Rust's orphan rule, applied per
package rather than per crate, so splitting a package into modules never forces
code to move.

**Generic conformances** put the type parameters and their bounds on `extend`:
`extend[T: Eq] Box[T]: Eq { … }` makes `Box[T]` conform to `Eq` for every
`T` that does. The body is checked once, against the bound.

**Checked generics.** A generic body may use only:
- operations its bounds provide;
- structural operations every type has: move, look access, `change` access,
  drop.

The body is type-checked once, at its definition. Instantiation substitutes and
generates code; it never produces a new type error (D-157). Bounds, `requires`
and associated-type bounds are checked where a generic is *applied*, against
the arguments there, before any instance exists (Buk's SEM095 distinction,
`F:\Buk\language\generics-interfaces.md:66-73`). The only per-instance work is
the exhaustive table of [design/04](design/04-types-hir.md) §7.4.1: instance
properties, layout and its capacity limit, type-function evaluation, drop glue,
ABI lowering and the instance budget. Nothing else is checked per instance. This is the design of
Carbon and Mojo, and the generics law Buk already states
(`language/generics-interfaces.md`). It is the opposite of Zig and Jai, where
errors appear per instantiation. Checked generics are required by two goals at
once:
- **error quality**, since errors point at the definition or the call;
- **build speed**, since check work is proportional to definitions, not
  instantiations ([12-performance](12-performance.md)).

**Local inference.** Inference works inside bodies only. Function signatures
state every parameter type, the result type, the error set and any view
dependency. Inferred within a body:
- `let` types;
- lambda parameter types, from the expected function type;
- generic arguments at calls;
- integer literal types.

There is no overloading, so inference never searches. Swift's type checker
gives up after a million disjunction attempts because overloads and literals
make inference exponential. Zaken's cannot.

**Explicit conversions.**
- `i32(x)` converts and traps if the value does not fit.
- `x.Truncate[u8]()` and `x.Bits[u32]()` are the explicit lossy forms.
- `f64(i)` converts an integer to a float exactly where possible.

Integer literals adapt to their context and default to `int`. Nothing else is
implicit.

**Integer overflow traps in every build.** Rust panics in debug and wraps in
release, which makes behaviour depend on the build mode. Go wraps silently.
Zaken checks always, as Swift does. The cost is one branch on the overflow
flag, and LLVM removes it where ranges are known. `+%` and `+|` state modular
and saturating intent. Overflow traps in every build; `std/core/unchecked`
offers `unsafe` unchecked arithmetic for audited hot loops (D-Q9 in
[17-open-questions](17-open-questions.md)).

## 6.3 Interfaces

```zaken
// corpus: parse
// Zaken proposal
export interface Hash {
    func Hash(self, change h: Hasher)
}

export interface Ordered: Eq {                       // an interface may require another
    func Compare(self, other: Self): Ordering
    func Less(self, other: Self): bool { return self.Compare(other) == .Less }   // default
}

export interface Number {                            // static members, as in C# generic math
    static func Zero(): Self
    static func Add(a: Self, b: Self): Self
}

export interface Iterator {
    type Item                                        // associated type (unbounded: may be a view)
    type Error = Never                               // associated type with a default
    func Next(change self): ?Item fails Error like(self)
}
```

**Associated-type bounds (D-158).** An interface may bound an associated
type; the binding of every conformance must satisfy it (ZK0222), and generic
code may rely on it. An unbounded projection may be a view, so an owned type
cannot store it (ZK0110 at the definition):

```zaken
// corpus: reject ZK0222
export interface Producer {
    type Item: Owned                              // bounded: generic code may store items
    func Make(change self): Item
}
export struct Stash[P: Producer] { items: List[P.Item] }   // accepted at the definition
struct Words { text: String }
extend Words: Producer {
    type Item = str                               // ZK0222: `str` is a view, not `Owned`
    func Make(change self): str { return "w" }
}
```

An interface may contain:
- methods, with an optional default body;
- static functions;
- associated types and constants;
- required interfaces (`Ordered: Eq`).

`any I` values can be formed only from interfaces that are dyn-compatible: no
`Self` by value and no generic methods. This is the rule Rust uses. Operators
map to Std interfaces (`+` to `Add`, `==` to `Eq`, `<` to `Ordered`, `[]` to
`Index`), so numeric and SIMD types are ordinary library types
([10-stdlib](10-stdlib.md)).

## 6.4 Generics

```zaken
// corpus: parse
// Zaken proposal
export func Sum[T: Number](xs: T[]): T {
    var total = T.Zero()
    for x in xs { total = T.Add(total, x) }
    return total
}

export struct Matrix[const R: int, const C: int] {
    cells: f64[R][C]
    export func Mul[const K: int](self, other: Matrix[C, K]): Matrix[R, K] { … }
}

export func Dot[const N: int](a: f32[N], b: f32[N]): f32 { … }
```

- Generic parameters are **types** (`T`, `T: Bound`, `T: A + B`) or
  **compile-time constants** (`const N: int`).
- Two built-in bounds name kind facts: `T: Owned` (not a view kind) and
  `T: Shareable` (not `local`). `fails E` requires `E: Owned`; values that
  cross tasks require `Shareable` ([07-concurrency](07-concurrency.md) §7.6).
- **Constant parameters (D-155)** have an integer, `bool` or `rune` type. A
  constant argument is a literal, a named constant computable at signature
  time (D-150), or a constant parameter forwarded unchanged (`Matrix[C, K]`).
  No expression over parameters appears in a type: `T[N + M]` is ZK0341. Post-1.0
  extension (needs a new decision): linear arithmetic (`N + M`, `N * 2`) with
  `requires N >= 1` discharged by a difference-constraint procedure, which
  terminates because the fragment is decidable.
- **Default type arguments** (D-105): trailing only, substituted before a type
  is encoded, never used for inference: `List[T, A: Allocator = mem.Heap]`.
- **Termination** (D-156): a generic that instantiates itself with growing
  arguments (`F[T]` calling `F[Wrap[T]]`) is rejected at its definition
  (ZK0340); finite chains of any depth are accepted, and a build budget of
  2^20 instances bounds explosive ones (ZK0801).
- **Type functions** are compile-time functions that return a type constrained
  by an interface. They are the only way computation picks a representation:
  bit-packed `List[bool]`, or SIMD width by target
  ([08-metaprogramming](08-metaprogramming.md) §8.4).
- Release builds monomorphize, and identical instances are deduplicated across
  the whole build. Debug builds may share code between instances with the same
  layout ([12-performance](12-performance.md) §12.3).

## 6.5 How the type system meets the rest of the language

| Feature | Integration |
| --- | --- |
| Memory model | A type's **kind** (scalar, owned or view) is declared structure: `view struct`, `view enum`, the view types, and generic instances whose arguments are view kinds. Kind decides the meaning of `from` and where values may be stored ([04-memory](04-memory.md) §4.3). Kinds are declared on exported types, checked against the fields, computed for private types, and recorded in `.zki`. They are never inferred from bodies. |
| Errors | `fails E` is part of a function type. `E` may be a type parameter with `Never` as its bottom ([05-errors](05-errors.md) §5.5). |
| Concurrency | `local` is a structural type property: a struct is `local` if any field is. Exported types declare it with `@local`, checked against the fields and recorded in `.zki`; private types have it computed from field types, the way Rust computes `Send`. `@shareable` overrides it for `unsafe` wrappers ([07-concurrency](07-concurrency.md) §7.6). |
| Metaprogramming | Types are compile-time values of type `meta.Type` inside compile-time functions. Generic bodies cannot reflect on `T`: they see only `T`'s bounds. Generators can reflect fully, and emit ordinary checked code ([08-metaprogramming](08-metaprogramming.md)). |
| FFI | `@repr(C)` structs, `extern` functions, `*T`, and C-sized integer aliases (`c_int`, `c_long`). |

## 6.6 What is omitted, and why

| Omitted | Why | What replaces it |
| --- | --- | --- |
| Higher-kinded types (Buk `F[_]`), D-100 | Buk validated them, but only 2 corpus programs use them (research/01 §8). They add kind checking and partial-application identities, and they make errors harder to read. **What is inexpressible:** one `Map` over any container constructor (`F[A] → F[B]`); a generic parameter must be a fully applied type. Type construction (D-95) can *generate* a `Map` per container, but that is code generation, not a type-system abstraction. | The `Iterator` protocol does most container-generic work once (`xs.Iter().Map(f).Collect[List[U]](in alloc)`); Std adds direct `Map`/`Filter` only on `Option`, `Result` and `List`, sized in 12-std (R11-1) |
| Specialization and overlapping impls | They break coherence, checked generics and caching | Type functions with a closed choice inside the owning package |
| Variance | There are no lifetimes or subtyping to vary over | — |
| Inheritance and subclassing | Couples layout to dispatch; hurts separate checking | Interfaces with default methods; composition |
| Overloading | Exponential inference and surprising resolution; agents guess wrong overloads | Distinct names (`ParseInt`, `ParseFloat`) |
| Implicit conversions and widening | Hidden truncation and sign bugs | Explicit conversion calls |
| Null | — | `?T` |
| Global (Hindley–Milner) inference | Makes signatures depend on bodies (P3) and checking order-dependent | Local inference |
| Structural interfaces (Go) | Accidental conformance; slower lookup; vaguer errors | Explicit `extend` and `@derive` |
| Generic associated types | Needed in Rust only because of lifetimes | `Cursor` for lending iteration ([04-memory](04-memory.md) §4.5) |
| Opaque result types (Buk `opaque I`, Rust `impl Trait`) | Rust's auto-trait leakage through `impl Trait` is its documented "silent breaking change". A hidden result type invites boundary inference. | A named type, a type alias, or `any I` |
| User-defined operators beyond the Std interfaces | Unreadable code and parsing hazards | The fixed operator set mapped to interfaces |

## 6.7 Examples of common patterns

```zaken
// corpus: parse
// Zaken proposal — a result-like domain type, matched exhaustively
export view enum Token {
    Number(value: f64)
    Ident(name: str)                 // a view: Token is a view kind, declared
    Op(symbol: rune)
    End
}

func Precedence(t: view Token): int {
    return match t {
        .Op('+') | .Op('-') => 1
        .Op('*') | .Op('/') => 2
        _ => 0
    }
}

// Optional chaining and defaults (C# spellings)
let city = user?.address?.city ?? "unknown"

// A generic container with a bound
export struct TopK[T: Ordered] {
    items: List[T]
    k: int
    export func Offer(change self, take x: T) { … }
}

// Dynamic dispatch where heterogeneity is real
export func Render(widgets: (any Widget)[], change out: any Writer) fails io.IoError {
    for w in widgets { try w.Draw(change out) }
}
```

## 6.8 Edge cases

| Case | Behaviour |
| --- | --- |
| A generic needs to copy `T` | Requires `T: Copy`; otherwise it must `take` or clone (`T: Clone`) |
| `Map[K, V]` with `K = str` | The map is a view kind; its keys borrow their sources ([04-memory](04-memory.md) §4.5) |
| Recursive types | Must use indirection (`Box[T]`, `List[T]`, `Handle[T]`); direct recursion is an error with a fix |
| Size of `?T` | Same as `T` for views, handles and non-zero integers (`?NonZero[u32]`); otherwise a tag is added |
| Literal `300` assigned to `u8` | Compile-time error; `u8(300)` traps at run time; `300.Truncate[u8]()` gives 44 |
| Comparing an `f64` with NaN | IEEE semantics: `f64` conforms to `Eq` (`NaN != NaN`, `-0.0 == 0.0`) and `PartialOrdered`, not to `Hash`, `Ordered` or `HashKey` (D-220). `Map[f64, V]` and `Sort` of floats are rejected (ZK0300) with the fix-it `f64.Total()`, which wraps in `TotalF64` (IEEE totalOrder) |
| An omitted allocator argument (D-105, D-210) | `List[int]` in a parameter or field type is `List[int, mem.Heap]`; in the result type of a signature with an `in` slot it is the slot's type; in expression position (`List[int].New(in: fixed)`) it is inferred from the `in` argument, never defaulted. Under `--runtime none` and in Std layers 0–1 there is no default (ZK0174) |
| `T[N + M]`, or `Dot[N * 2]` | Rejected (ZK0341): a constant argument is a literal, a signature-grade constant or a forwarded constant parameter; constant parameters have integer, `bool` or `rune` type (D-155) |
| A generic chain 8,000 functions deep | Accepted, in time linear in its length: termination is structural, not a depth limit. A generic that re-enters itself with strictly larger arguments is ZK0340 at its definition; a build past 2^20 instances is the budget error ZK0801 (D-156) |
| An instantiation that would fail to type-check | Impossible by construction: generic bodies are checked once, and instantiation does only the work of [design/04](design/04-types-hir.md) §7.4.1 (D-157) |
| A field whose type is an unbounded associated projection | ZK0110 in a non-`view` type: an unbounded projection may be a view. Declare `type Item: Owned` in the interface (D-158) |
| `@shareable` on a generic container | Conditional: `List[mem.Cell[int]]` is `local` because its argument is; `List[int]` is not (D-159) |
| A new interface in an import declares a member name a caller already uses | The call may become ambiguous (ZK0330; write `I.M(x, …)`); `zaken api diff` reports the added owner as potentially breaking, with a witness (D-160) |
| An interface method that returns `Self` | Allowed; such an interface is not dyn-compatible |
| A conformance in a third package | Rejected by the orphan rule; use a newtype (D-Q10 in [17-open-questions](17-open-questions.md)). |
