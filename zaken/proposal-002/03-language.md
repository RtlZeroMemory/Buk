# 3. The language

This chapter is the Zaken language reference in compact form. It is the text
that the complexity budget in [02-philosophy](02-philosophy.md) §2.4 measures,
so it stays short. The deep chapters ([04-memory](04-memory.md),
[05-errors](05-errors.md), [06-types](06-types.md),
[07-concurrency](07-concurrency.md), [08-metaprogramming](08-metaprogramming.md),
[09-modules-build](09-modules-build.md)) give the rationale, the rejected
alternatives and the hard cases.

**Status of every code block in this chapter: Zaken proposal.** Nothing here is
implemented.

## 3.1 A first program

A word-frequency tool. It reads a file and prints the ten most common words.

```zaken
// Zaken proposal
import std/fs
import std/io
import std/text

export func Main(args: []str, in alloc): int fails fs.IoError {
    if args.Len() != 2 {
        io.Err.Print("usage: wordfreq FILE
")
        return 2
    }
    let content = try fs.ReadText(args[1])            // String, owned, uses alloc
    var counts = Map[String, int].New()               // owned keys
    for word in text.Words(content) {                 // each word is a view into content
        counts.Update(text.Lower(word), 0, (n) => n + 1)
    }
    var top = counts.Entries().ToList()
    top.SortBy((e) => -e.value)
    for e in top.Take(10) {
        io.Out.Print($"{e.value,7} {e.key}
")
    }
    return 0
}
```

What the reader already knows from this example:
- Allocation is visible. `Main` declares `in alloc`, and everything below it
  that allocates uses the same allocator without saying so.
- Failure propagation is visible: `try` marks the one call that can leave
  `Main` early.
- Borrowing is invisible. Each `word` is a view into `content`, and the
  compiler checks that `content` outlives it.
- Error sets are structural: `Main` fails with `fs.IoError` directly, with no
  wrapper enum.
- There are no lifetime annotations, no `await`, no semicolons and no `&`.
- Lambdas use `(n) => n + 1`, as in C#.

## 3.2 Lexical structure

- Source files are UTF-8 and end in `.zk`.
- Comments: `//` to end of line, and `///` for documentation. There are no block comments.
- **No semicolons.** A newline ends a statement when the line ends in an identifier, a literal, `)`, `]`, `}`, `return`, `break` or `continue` (the Go rule). An opening brace must therefore stay on the line of its statement. The formatter enforces one style ([03 §3.12](#312-why-the-syntax-looks-like-this)).
- An explicit `;` separates two statements, fields or enum cases on one line. The formatter rewrites it as a newline.
- **Reserved keywords (35):** `import export func struct enum interface extend type const let var if else match for in break continue return defer try catch fail fails change take unsafe extern scope spawn is and or not`.
- **Contextual words**, reserved only where they appear: `view` (before `struct`, and in the single-value view type `view T`), `from` and `like` (after a result type), `requires` (after a signature, for compile-time predicates), `any` (in types), `test` (at top level), `as` (in imports).
- **Predeclared names**, not keywords: `true false none self Self void int` and the scalar type names.
- **Naming convention**, enforced by the formatter's lint:
  - `PascalCase` for types, functions, methods, constants and enum cases;
  - `camelCase` for locals, parameters and fields.

## 3.3 Declarations

```zaken
import std/fs                      // qualified use: fs.ReadText
import std/json as j               // alias
import acme.dev/geo                // a dependency, by package path

const MaxLine = 4096               // untyped constant
const Greeting: str = "hello"

export struct Point {              // exported type
    export x: f64                  // exported fields; others are module-private
    export y: f64
}

export struct Counter {
    count: int                     // private field

    export func Inc(change self) { self.count += 1 }
    export func Value(self): int { return self.count }
}

export enum Shape {
    Circle(radius: f64)
    Rect(width: f64, height: f64)
    Empty
}

type Grid = [16][16]u8             // alias

export func Area(s: Shape): f64 {
    return match s {
        .Circle(r) => 3.14159 * r * r
        .Rect(w, h) => w * h
        .Empty => 0
    }
}
```

- **Declaration shape.** `func Name(parameter: Type, …): Result fails Errors { … }`.
  Names come before types everywhere.
- **Visibility.** Two levels: module-private (the default) and `export`. A
  module is a directory ([09-modules-build](09-modules-build.md)).
- **Order.** Declarations may appear in any order and in any file of the module.
- **Methods** are declared inside the type body. They can also be added in
  another file of the same module with `extend T { … }`.
- **Receivers** state their mode: `self`, `change self` or `take self`. Calls
  through a receiver need no marker.

## 3.4 Values, types and literals

| Kind | Types | Notes |
| --- | --- | --- |
| Integers | `i8 i16 i32 i64 u8 u16 u32 u64`, `int` (= `i64`), `byte` (= `u8`) | Lengths and indices are `int`. Arithmetic traps on overflow in every build; `+%` wraps, `+\|` saturates. |
| Floats | `f32 f64` | IEEE 754 |
| Other scalars | `bool`, `rune` | `rune` is a Unicode scalar value |
| Fixed arrays | `[N]T` | Value type; `[4]u8{1, 2, 3, 4}`, `[4096]u8{}` (zeroed) |
| Views | `[]T`, `str`, `view T`, `change T` | Non-owning: a slice, text, one value read-only, one value exclusive; see §3.6 |
| Optional | `?T` | Sugar for `Option[T]`; `none`; `a ?? b`; `a?.b`; `a!` unwraps or panics |
| Tuples | `(A, B)` | Structural |
| Functions | `(A, B) => R`, `(A) => R fails E` | One spelling for every function value |
| Structs, enums | nominal | Enums carry payloads; `match` is exhaustive |
| Interfaces | `any I` for a dynamically dispatched value | Explicit cost, explicit spelling |
| Text | `str` (UTF-8 view), `String` (owned, Std) | String literals are `str` with static storage |

- **Conversions are explicit.** `i32(x)` checks the value and traps if it does
  not fit; `x.Truncate[u8]()` truncates. There is no implicit numeric widening.
  An integer literal takes the type its context requires and defaults to `int`.
- **No null.** Absence is `?T`.
- **Copy.** Scalars, fixed arrays of Copy values and structs that
  `@derive(Copy)` are Copy. Everything else moves.

## 3.5 Bindings, ownership and the three modes

```zaken
let a = 1                 // immutable binding
var b = List[int].New()   // mutable binding (List.New uses the forwarded allocator)
b.Push(a)                 // receiver mode `change self` declared on Push
let c = take b            // ownership moves; b is no longer usable
```

Every parameter has one of three **modes**:

| Mode | Declared | At the call | Meaning |
| --- | --- | --- | --- |
| look (default) | `x: T` | `F(x)` | Read-only access for the duration of the call |
| change | `change x: T` | `F(change x)` | Exclusive read-write access for the call |
| take | `take x: T` | `F(take x)` | Ownership moves to the callee |

Rules:
1. Moving a named non-Copy value requires `take`. A `return` of a local and a
   temporary (`F(List.New())`) move without a marker.
2. A Copy value passed to `take` is copied. `take` never "retires" a Copy value.
3. `change` and `take` are the only call-site markers. Look is unmarked because
   it is the common case and changes nothing.
4. A value is dropped (its destructor runs) when its owner goes out of scope on
   any exit: normal, `return`, failure or cancellation. A panic aborts the
   process and runs nothing.
5. The `change` prefix also creates an exclusive view of a place: `let part =
   change buf[0..n]`.

## 3.6 Views and borrowing

A **view** is a value that refers to storage owned by something else. Views
are `[]T`, `str`, `view T` (one value, read-only), `change T` (one value,
exclusive), `view struct` types, closures that capture borrows, and instances of
generic types that hold any of these (such as `List[str]`). These types are the
**view kinds**. `list.Get(i)` returns `?view T`; `list.GetMut(i)` returns
`?change T`.

```zaken
view struct Tokens {                 // a view struct holds views and Copy data only
    src: str
    pos: int

    export func Next(change self): ?str {    // result defaults to from(self):
        ...                                  // for a view struct, it inherits self's source
    }
}

export func Scan(src: str): Tokens { return Tokens{src: src, pos: 0} }   // depends on src

export func Longer(a: str, b: str): str from(a, b) {   // two candidates: must be declared
    return if a.Len() >= b.Len() { a } else { b }
}
```

The rules (the full model is in [04-memory](04-memory.md)):
1. **Inside a body, the compiler infers everything.** Each view value carries
   the set of places it borrows. A place cannot be changed, moved or dropped
   while a live view borrows it. Two exclusive views of overlapping places
   cannot be live at once.
2. **At a boundary, the dependency is declared or defaulted from the signature
   alone.** A view result depends on:
   - `self`, for methods;
   - otherwise the single `change` parameter, for a changeable view;
   - otherwise the single parameter that can hold storage.

   Otherwise `from(a, b)` is required, and the compiler offers the exact set as
   a fix. A view never depends on a `take` parameter. The body is checked
   against the dependency.
3. **One dependency set per view value.** A view struct has no lifetime
   parameters; all its fields share one source set.
4. **Views live only in views.** An owned struct cannot contain a view-kind
   field. A view cannot be stored in a global, returned beyond its source,
   captured by an escaping closure or sent to another task outside a `scope`.
5. **Kind decides meaning.** `from(self)` on a view struct means "whatever
   `self` views". On an owned type it means "borrows `self`". A view-struct
   method can return views of what the struct views, never of the struct's own
   fields.
6. **One call, disjoint results.** Several views returned by one call
   (`SplitAt`) are disjoint from each other. They conflict only with their
   sources.
7. **Look downgrades.** A `change` view reached through a look access is
   read-only.

When a structure needs references the rules cannot express (graphs, parent
links, caches), Std provides `Pool[T]` with generational `Handle[T]`, `Arena`,
`Shared[T]`, `Weak[T]`, `Cell[T]` and `Mutex[T]` ([10-stdlib](10-stdlib.md)).

## 3.7 Control flow

```zaken
if x > 0 and not done { … } else if x == 0 { … } else { … }

let label = if ok { "pass" } else { "fail" }      // if is an expression

for item in items { … }                // any Iterator or Cursor
for i in 0..n { … }                    // half-open range
for i, item in items.Indexed() { … }
for cond { … }                         // while-loop
for { … }                              // infinite loop

match value {
    .Some(v) if v > 10 => Big(v)       // guard
    .Some(v) => Small(v)
    .None => Nothing()
}

if result is .Ok(v) { Use(v) }         // single-pattern test with binding
let port = config.Port ?? 8080
```

- `match` is exhaustive. Arms are separated by newlines. A pattern may be a
  case with bindings, a literal, a range (`1..=9`), `_`, or alternatives (`.A |
  .B`).
- The mode of a match is the mode of its scrutinee: `match x` binds views,
  `match change x` binds changeable views, `match take x` moves the payloads.
- `break`, `continue` and `return` behave as in C-family languages.
- `defer Expr` runs `Expr` when the enclosing block exits by any path except a
  panic.

## 3.8 Errors

```zaken
export enum ConfigError {
    Missing(key: String)
    Invalid(key: String, cause: ParseError)
}

export func Load(path: str, in alloc): Config fails ConfigError | fs.IoError {
    let text = try fs.ReadText(path)                   // propagates fs.IoError
    let port = ParsePort(text) catch e => fail .Invalid(key: "port", cause: e)
    return Config{port: port}
}

let config = Load("app.toml") catch {
    .Missing(key) => Config.Default()
    e: fs.IoError => { io.Err.Print($"cannot read config: {e}\n"); return 1 }
    e => fail e                                        // re-fail anything else
}

let outcome = attempt Load(path)                       // Result[Config, ConfigError | fs.IoError]
```

- `fails E` lists every error a function can produce. `E` may be a set `A | B`
  of error types. Sets are flattened, unordered and checked for exhaustiveness
  by `catch`. Every function writes its set; nothing is inferred
  ([05-errors](05-errors.md) §5.3).
- `try call` propagates a failure unchanged. It is required on every
  propagating call, so every early exit is visible.
- `call catch { arms }` handles a failure. `call catch e => expr` is the
  one-arm form. `fail value` raises.
- `attempt call` converts the outcome to a `Result[T, E]` value, for storing or
  passing failures as data.
- **Panic is for bugs.** Bounds, overflow, `assert` and `panic(msg)` abort the
  process with a message and a stack trace. Nothing catches a panic.
- **Cancellation** arrives as a `Cancelled` case, which every blocking
  operation's error type includes (`IoError.Cancelled`). It is level-triggered,
  so a swallowed cancellation fails again at the next blocking call
  ([05-errors](05-errors.md) §5.8).
- **Out of memory** while a container grows aborts. Code that must survive it
  calls explicit `Try…` APIs that fail with `AllocError`.

## 3.9 Functions, closures and generics

```zaken
let double = (x: int) => x * 2                     // a function value
let add: (int, int) => int = (a, b) => a + b
names.SortBy((n) => n.Len())
let total = orders.Sum((o) => o.price)

func Apply[T, R, E](items: []T, f: (T) => R fails E, in alloc): List[R] fails E {
    var out = List[R].WithCapacity(items.Len())
    for x in items { out.Push(try f(x)) }
    return out
}

export func Max[T: Ordered](a: T, b: T): T { return if a >= b { a } else { b } }
```

- **Lambdas** are `(params) => expr` or `(params) => { block }`. Parameter
  types are inferred from context when possible.
- **Capture is inferred from use.** A captured Copy value is copied unless the
  lambda mutates it. Another captured value is borrowed (look), borrowed with
  `change` if the body changes it, or moved if the body writes `take x`. A
  lambda that borrows anything is a view value.
- **`take (x) => …` moves every capture into the lambda** (Rust's `move`). Use it to make an owned, storable lambda from captures the body only reads.
- **Escaping.**
  - A function-typed **parameter** accepts view lambdas, which may not escape.
  - Function types in **fields, results and type arguments** are owned, so only
    lambdas that copy or take their captures fit there.
  - A parameter that stores a function declares `take f: (T) => R`.
- **Generics** use square brackets: `[T: Bound]` and `[const N: int]`. Bodies
  are checked once against their bounds ([06-types](06-types.md)). There is no
  overloading.

## 3.10 Interfaces

```zaken
export interface Writer {
    func Write(change self, bytes: []u8): int fails IoError
    func WriteAll(change self, bytes: []u8) fails IoError {       // default method
        var rest = bytes
        for rest.Len() > 0 { rest = rest[try self.Write(rest)..] }
    }
}

extend File: Writer {
    func Write(change self, bytes: []u8): int fails IoError { … }
}

func Report[W: Writer](change out: W, lines: []str) fails IoError { … }   // static dispatch
func Log(change out: any Writer, line: str) fails IoError { … }           // dynamic dispatch

@derive(Eq, Hash, Debug)
export struct UserId { value: u64 }
```

- Conformance is explicit, through `extend T: I { … }` or `@derive(I)`.
- A conformance lives in the package that defines `T` or the one that defines
  `I` (the orphan rule, applied per package so that splitting a package into
  modules costs nothing).
- Interfaces may declare methods, associated types (`type Item`), associated
  constants, static functions and default methods.

## 3.11 Concurrency

```zaken
let (user, posts) = try scope {               // a scope is an expression
    let u = spawn FetchUser(id)               // a child task; may borrow from outside the scope
    let p = spawn FetchPosts(id)
    (try u.Wait(), try p.Wait())
}                                             // all children have finished here

scope s {
    for conn in listener.Accept() {
        s.Spawn(() => Serve(take conn))       // through a handle: owned captures only
    }
}
```

- There is no `async` and no `await`. Any function may block. Tasks are
  lightweight and run on a scheduler in Std.
- `spawn` exists only inside a `scope`. A scope does not end until every child
  has finished. The first child failure cancels the other children and becomes
  the scope's failure.
- A scope handle passed to another function accepts only lambdas that own
  their captures.
- Types that are not thread-safe are inferred `local` and cannot cross into
  another task. Examples are `Cell[T]`, `Shared[T]` and raw pointers
  ([07-concurrency](07-concurrency.md) §7.6).
- Channels (`Channel[T]`), `Mutex[T]`, `Select` and timeouts are Std types.

## 3.12 Why the syntax looks like this

| Choice | Reason | Rejected alternative |
| --- | --- | --- |
| No semicolons; brace on the statement's line | Go's newline rule needs no grammar tricks and gives one canonical layout. Allman braces would require semicolons or a newline-sensitive grammar, and they cost one line in six of vertical space. | Allman braces with semicolons (Buk) |
| `func Name(x: T): R` | Name-first declarations scan left to right. Shared with Buk, TypeScript, Kotlin and Swift. | C-style `R Name(T x)`; Rust's `fn name(x: T) -> R` |
| `(x) => e` for every function value and type | One spelling for lambdas and function types, familiar from C# and TypeScript | Rust/Zig/Buk `\|x\| e`; separate `func(...)` type syntax |
| `export` | A visible, greppable word that leaves naming free | Go's capitalization rule (conflicts with PascalCase methods); Rust's `pub fn` |
| `[T]` generics, `[N]T` arrays, `[]T` slices | Go and Zig spellings with one meaning per position. Fact lists and capture lists, Buk's other bracket uses, are gone. | `<T>` (comparison ambiguity) |
| `and` / `or` / `not` | Readable, and kept from Buk | `&&` / `\|\|` / `!` |
| `$"…{x}…"` interpolation | C# spelling; typed formatting with no allocation until a `String` is requested | `format!` macros |
| `??` and `?.` | C# spellings for optional values | `if let` chains |
| PascalCase types and functions, camelCase values | C# convention; separates kinds at a glance | snake_case |

## 3.13 What is deliberately absent

Lifetimes and lifetime parameters, references in owned structs, `async`/`await`,
exceptions and unwinding, implicit numeric conversions, null, overloading,
inheritance, higher-kinded types, specialization, user macros over tokens,
global type inference, private error-set inference, warnings (a diagnostic is an
error or nothing), and textual includes. Each absence is argued in the chapter
that owns the topic.
