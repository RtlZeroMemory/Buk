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
// corpus: accept
// Zaken proposal
import std/fs
import std/io
import std/text

export func Main(args: str[], in alloc): int fails io.IoError {
    if args.Len() != 2 {
        io.PrintErr("usage: wordfreq FILE\n")
        return 2
    }
    let content = try fs.ReadText(args[1])            // String, owned, uses alloc
    var counts = Map[String, int].New()               // owned keys
    for word in text.Words(content) {                 // each word is a view into content
        counts.Update(text.Lower(word), 0, (n) => n + 1)
    }
    var top = counts.Items().ToList()
    top.SortBy((e) => -e.value)
    for e in top.First(10) {
        io.Print($"{e.value,7} {e.key}\n")            // io.Print panics if stdout fails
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
- Error sets are structural: `Main` fails with `io.IoError` (the one I/O error
  type, owned by `std/io` and reused by `fs` and `net`) directly, with no
  wrapper enum.
- There are no lifetime annotations, no `await`, no semicolons and no `&`.
- Lambdas use `(n) => n + 1`, as in C#.

## 3.2 Lexical structure

- Source files are UTF-8 and end in `.zk`.
- Comments: `//` to end of line, and `///` for documentation. There are no block comments.
- **No semicolons.** A newline ends a statement when the line ends in an
  identifier, a literal (including the closing quote of a string or rune
  literal), `)`, `]`, `}`, postfix `!`, `return`, `break` or `continue` (the Go
  rule). An opening brace must therefore stay on the line of its statement. The
  formatter enforces one style ([03 §3.12](#312-why-the-syntax-looks-like-this)).
- **Continuation.** A line that ends in a binary operator, `,`, `(`, `[`, `{`,
  `.`, `=` or `=>` continues on the next line. A line that **begins** with `.`
  or `?.` continues the previous line, so method chains break before the dot, as in
  Swift and Kotlin. Leading binary operators are not allowed: the operator ends
  the previous line instead.
- **Enum-case shorthand** `.Case` parses at any operand position; type checking
  reports it where no expected type is known (patterns, `=`, `==`, arguments,
  `return`, `fail`, `??` and the like supply one).
  Inside the braces of a `match` or `catch`, each line starts a new arm, so an
  arm that begins with `.Case` is an arm, not a continuation.
- **String literals** cannot contain raw line breaks; `\n` is the escape.
  Multi-line text uses `"""…"""` raw strings.
- An explicit `;` separates two statements, fields or enum cases on one line. The formatter rewrites it as a newline.
- **Reserved keywords (36):** `import export func struct enum interface extend type const let var if else match for in break continue return defer try catch fail fails attempt change take unsafe extern scope spawn is and or not quote`.
- **Contextual words**, reserved only where they appear: `view` (before `struct` and `enum`, and in the single-value view type `view T`), `from` and `like` (after a result type), `requires` (after a signature, for compile-time predicates), `any` (in types), `test` (at top level), `as` (in imports), `static` (before `func` in an interface, and as a type prefix: `static str`), `with` (in `p with { … }`), `result` (in `requires result: Bound`), `captures` (after an `extern` signature, such as `captures errno`) and `local` (before a function type: `local take (A) => R`).
- **Predeclared names**, not keywords: `true false none self Self void int Never` and the scalar type names.
- **Keyword accounting (D-256).** 36 reserved keywords; 52 meaningful spellings: the 36, the 12 contextual words above, and the 4 predeclared names the parser treats specially (`true`, `false`, `none`, `self`). design/02 §4.1 is the counted source.
- **Naming convention**, enforced by `zaken check` as an error with a
  machine-applicable rename (there are no warnings):
  - `PascalCase` for types, functions, methods, constants and enum cases;
  - `camelCase` for locals, parameters and fields.
  - Exempt: generated raw FFI modules (header import's raw layer and `std/os/*` raw files) keep C's names, so `raw.read(fd, buf, n)` matches the header (A8, [design/15](design/15-ffi-unsafe.md) §4.5). Their safe layers follow the convention.

## 3.3 Declarations

```zaken
// corpus: parse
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

type Grid = u8[16][16]             // alias: 16 rows of 16 bytes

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
- **Constructed declarations.** `struct Name = $(e)` and `enum Name = $(e)`
  build a type's members from a compile-time value (D-171,
  [08](08-metaprogramming.md)); `quote` has five forms: `quote (e)`,
  `quote { items }`, `quote struct { members }`, `quote enum { cases }` and
  `quote match { arms }` (D-172). No keyword is added.

## 3.4 Values, types and literals

| Kind | Types | Notes |
| --- | --- | --- |
| Integers | `i8 i16 i32 i64 u8 u16 u32 u64`, `int` (= `i64`), `byte` (= `u8`), `usize isize` (for FFI) | Lengths and indices are `int`. Arithmetic traps on overflow in every build; `+%` wraps, `+\|` saturates. |
| Floats | `f32 f64` | IEEE 754 |
| Other scalars | `bool`, `rune` | `rune` is a Unicode scalar value |
| Fixed arrays | `T[N]` | Value type; `u8[4]{1, 2, 3, 4}`, `u8[4096]{}` (zeroed), `u8[_]{1, 2, 3}` (length from the literal). `u8[4][16]` is 4 rows of 16 bytes and `x[i]` is a row (§3.14) |
| Views | `T[]`, `str`, `view T`, `change T`, `change T[]` | Non-owning: a read-only slice, text, one value read-only, one value exclusive, an exclusive slice; see §3.6. `change T` and `change T[]` appear as types only in fields and results; a parameter uses the mode form `change buf: T[]`, and the formatter rewrites `buf: change T[]` in a parameter to it. |
| Optional | `?T` | Sugar for `Option[T]`; `none`; `a ?? b`; `a?.b`; `a!` unwraps or panics |
| Tuples | `(A, B)` | Structural |
| Ranges | `Range[T]` (builtin) | `0..n` (half-open), `0..=n` (inclusive); used by `for` and slicing |
| Functions | `(A, B) => R`, `(A) => R fails E`, `change (A) => R`, `take (A) => R`, `local take (A) => R` | One spelling for every function value; `change` marks a lambda that mutates a capture, `take` an owned one, `local` one that may hold `local` captures (D-253, §3.9). A fallible function type in result or field position is parenthesized: `func Make(): ((int) => int fails ParseError)`. C function pointers are `extern "C" (A) => R`. |
| Structs, enums | nominal | Enums carry payloads; `match` is exhaustive |
| Interfaces | `view any I`, `change any I`, `Box[any I]` | Dynamic dispatch, explicit cost (§3.10) |
| Text | `str` (UTF-8 view), `static str`, `String` (owned, Std) | String literals are `static str`; in a position that expects `fmt.Text` a literal is typed `fmt.Text`, and where `ffi.CStr` or `ffi.WStr` is expected it is typed as that, NUL-terminated at compile time (A3) |
| C interop | `c_char`, `c_schar`, `c_uchar`, `c_short`, `c_ushort`, `c_int`, `c_uint`, `c_long`, `c_ulong`, `c_longlong`, `c_ulonglong`, `c_wchar`; `*T`, `*change T`, `T[*]`, `change T[*]`, `T[*:0]`, `?*T` | The C scalars are distinct builtin types, not aliases: `c_long` is 32 bits on Windows and 64 on Linux, and converting needs `i64(x)` (A1). Raw pointers are read and written only in `unsafe` ([20-ffi-unsafe](20-ffi-unsafe.md)) |

- **Conversions are explicit.** `i32(x)` checks the value and traps if it does
  not fit; `x.Truncate[u8]()` truncates. There is no implicit numeric widening.
  An integer literal takes the type its context requires and defaults to `int`.
- **No null.** Absence is `?T`.
- **Copy.** Scalars, fixed arrays of Copy values and structs that
  `@derive(Copy)` are Copy, and so are the shared views (§3.6). A generic
  instance is Copy only if the generic and all its arguments are Copy, so
  `List[str]` moves. Everything else moves.

## 3.5 Bindings, ownership and the three modes

```zaken
// corpus: parse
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
6. `take p with { field: value }` consumes `p` and returns it with the named
   fields replaced; a Copy struct writes `p with { … }`.

## 3.6 Views and borrowing

A **view** is a value that refers to storage owned by something else. Views
are `T[]`, `str`, `view T` (one value, read-only), `change T` (one value,
exclusive), `view struct` types, closures that capture borrows, and instances of
generic types that hold any of these (such as `List[str]`). These types are the
**view kinds**. `list.Get(i)` returns `?view T`; `list.GetMut(i)` returns
`?change T`.

```zaken
// corpus: parse
export view struct Tokens {          // a view struct holds views, Copy data and owned fields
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

The rules summarize the rule table R1–R27 in
[design/06-borrowck](design/06-borrowck.md) §4.1, which is normative; the
rationale is in [04-memory](04-memory.md).
1. **Kinds are declared** (R1). Every type is scalar, owned or view. Only a
   `view struct` or `view enum` may hold view fields. It may also own other
   fields, which drop with it. All its views share one dependency set.
2. **Static views** (R3). Literals, `const` items and `embed` results are
   `static str`, `static T[]` or `static view T`. Nothing else converts to them.
   They are Copy and count as owned, so an owned struct may hold one.
3. **Containment** (R4). A view lives only in locals, parameters, other views,
   `Cell`/`RefCell` and scope children. It never enters an owned struct, a
   global, a `take` function value or a `T: Owned` position (`Mutex`, `RwLock`,
   `Shared`, `AtomicShared`, `Channel`, `Box[any I]`, error payloads).
4. **Copy-ness** (R2). `str`, `T[]`, `view T`, `view any I` and `(A) => R` are
   Copy. A view struct is Copy only if every field is Copy and every view is
   shared. `change` views, `change` functions and owned non-Copy fields make a
   type move-only. A generic instance is Copy only if the generic and all its
   arguments are Copy.
5. **Inside a body, the compiler infers everything** (R14–R18). Each view
   carries the places it borrows. A place cannot be changed, moved or dropped
   while a live view borrows it, and two overlapping exclusive views are never
   live at once. Liveness is non-lexical. A `change` argument's loan starts
   at the call, after every argument is evaluated (D-290, §3.14), so
   `list.Push(list.Len())` is accepted.
6. **At a boundary, the dependency is declared or defaulted from the signature
   alone** (R5, R6). Sources are view parameters, owned parameters passed by
   look or `change`, and function parameters; never the `in` allocator, and a
   `take` parameter only in inherit mode. A view result depends on `self` for
   methods (E1), else on the single `change` parameter for a changeable view
   (E2), else on the single source (E3). Otherwise `from(a, b)` is required,
   with the exact set as a fix; `from()` means static. The body is checked
   against it (R22).
7. **Generic results and function values** (R7, R8). A result that mentions
   `T` also inherits from every argument whose type mentions `T`:
   `Wrap[T](take x: T): Box[T]` with `T = str` depends on what `x` viewed. A
   call through a function value depends on every source-capable argument,
   each in its own mode, and borrows the function value.
8. **Borrow or inherit** (R9). A dependency inherits the argument's sources
   only for a view-kind `take` parameter, under rule G or F, or for a shared
   view source and a result with no `change` view. Otherwise it borrows. In a
   view struct that owns non-Copy fields, `from(self)` borrows; a method that
   returns only views of its view fields writes `like(self)` to inherit.
9. **Writes into `change` parameters are typed** (R11–R13). A view flows into a
   `change` parameter only if the parameter's type mentions its type, and the
   caller's place absorbs it. Only `Cell` and `RefCell` may hold views; each
   store must be covered by the cell's own loans.
10. **Exclusive views** (R19, R20). `change` views are move-only and are
    reborrowed when passed. Only Std `unsafe` code returns several disjoint
    ones from one call (`SplitAt`). A `change` view reached through look access
    is read-only.
11. **No moving out through a borrow; drops** (R21, R23). Use `Replace`, `Swap`
    or `Take`. A user `Drop` on a view kind uses its views. A `take self`
    method may destructure `self` (`let {a, b} = take self`) without running
    `Drop`.
12. **Lambdas and `any I`** (R24, R25) follow §3.9 and §3.10.

When a structure needs references the rules cannot express (graphs, parent
links, caches), Std provides `Pool[T]` with generational `Handle[T]`, `Arena`,
`Shared[T]`, `Weak[T]`, `Cell[T]` and `Mutex[T]` ([10-stdlib](10-stdlib.md)).

## 3.7 Control flow

```zaken
// corpus: parse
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
    none => Nothing()                  // `none` is the absent pattern
}

if result is .Ok(v) { Use(v) }         // single-pattern test with binding
let port = config.port ?? 8080
```

- `match` is exhaustive. Arms are separated by newlines. A pattern may be a
  case with bindings, a literal, a range (`1..=9`), `_`, alternatives (`.A |
  .B`), or struct fields (`let {a, b} = take x`).
- The mode of a match is the mode of its scrutinee: `match x` binds views,
  `match change x` binds changeable views, `match take x` moves the payloads.
- `break`, `continue` and `return` behave as in C-family languages.
- `defer Expr` runs `Expr` when the enclosing block exits by any path except a
  panic.

## 3.8 Errors

```zaken
// corpus: parse
export enum ConfigError {
    Missing(key: String)
    Invalid(key: String, cause: ParseError)
}

export func Load(path: str, in alloc): Config fails ConfigError | io.IoError {
    let text = try fs.ReadText(path)                   // propagates io.IoError
    let port = ParsePort(text) catch e => fail .Invalid(key: "port", cause: e)
    return Config{port: port}
}

let config = Load("app.toml") catch {
    .Missing(key) => Config.Default()
    .Cancelled => return 130
    e: io.IoError => { io.PrintErr($"cannot read config: {e}\n"); return 1 }
    e => fail e                                        // re-fail anything else
}

let outcome = attempt Load(path)                       // Result[Config, ConfigError | io.IoError]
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
  operation's error type includes (`io.IoError.Cancelled`). It is level-triggered,
  so a swallowed cancellation fails again at the next blocking call
  ([05-errors](05-errors.md) §5.8).
- **Out of memory** while a container grows aborts. Code that must survive it
  uses an allocator whose `Failure` is `mem.OutOfMemory` (`FixedBuffer`,
  `FallibleHeap`); the same APIs then report it (D-211).
- **Printing.** `io.Print(text)` and `io.PrintErr(text)` write to stdout and
  stderr and panic if the write fails, like Rust's `println!`. `io.Out.Write…`
  is the fallible form. Both take `fmt.Text`: a string literal there is typed
  `fmt.Text`, so `io.Print("hi\n")` needs no conversion. `$"…"` is a value of
  type `fmt.Text`, a lazy formatter that allocates nothing; its holes (`{expr}`, `{expr,7}`, `{x:.2}`) are checked
  at compile time ([08-metaprogramming](08-metaprogramming.md) §8.6a).

## 3.9 Functions, closures and generics

```zaken
// corpus: parse
let double = (x: int) => x * 2                     // a function value
let add: (int, int) => int = (a, b) => a + b
names.SortBy((n) => n.Len())
let total = orders.Sum((o) => o.price)

func MapEach[T, R, E](items: T[], f: (T) => R fails E, in alloc): List[R] fails E {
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
- **Function types.**
  - `(A) => R` may hold borrows: it is a view kind, and a parameter of this
    type accepts only non-mutating lambdas, which may not escape.
  - A lambda that mutates a capture has type `change (A) => R`: it is
    move-only, is called with `change` access, and needs a parameter of that
    type.
  - `take (A) => R` is the owned function type. Only lambdas whose captures are
    all owned fit it, and in 1.0 they may not mutate their captures (a counter
    uses `Cell`). Up to 4 words of captures are stored inline; a larger
    environment is boxed in the forwarded allocator, so creating one needs
    `in alloc` in scope.
  - Storing a callback (in a field, a `List` or a task) needs `take (A) => R`
    ([04-memory](04-memory.md) §4.5).
- **Generics** use square brackets: `[T: Bound]` and `[const N: int]`. Bodies
  are checked once against their bounds ([06-types](06-types.md)). There is no
  overloading.

## 3.10 Interfaces

```zaken
// corpus: parse
export interface Writer {
    func Write(change self, bytes: u8[]): int fails io.IoError
    func WriteAll(change self, bytes: u8[]) fails io.IoError {       // default method
        var rest = bytes
        for rest.Len() > 0 { rest = rest[try self.Write(rest)..] }
    }
}

extend File: Writer {
    func Write(change self, bytes: u8[]): int fails io.IoError { … }
}

func Report[W: Writer](change out: W, lines: str[]) fails io.IoError { … }   // static dispatch
func Log(change out: any Writer, line: str) fails io.IoError { … }           // dynamic dispatch

@derive(Eq, Hash, Debug)
export struct UserId { value: u64 }
```

- Conformance is explicit, through `extend T: I { … }` or `@derive(I)`.
- A conformance lives in the package that defines `T` or the one that defines
  `I` (the orphan rule, applied per package so that splitting a package into
  modules costs nothing).
- Interfaces may declare methods, associated types (`type Item`), associated
  constants, static functions and default methods.
- When two interfaces give a type methods of the same name, the call is
  written `I.M(x, …)`.
- `any I` is a view: bare `any I` means `view any I` (look methods only),
  except as a `change` parameter, which is `change any I`. `Box[any I]` is the
  owned form.
- A generic conformance names its bounds on `extend`: `extend[T: Eq] Box[T]: Eq
  { … }` ([06-types](06-types.md) §6.2).

## 3.11 Concurrency

```zaken
// corpus: parse
let (user, posts) = try scope {               // a scope is an expression
    let u = spawn FetchUser(id)               // a child task; may borrow from outside the scope
    let p = spawn FetchPosts(id)
    (try u.Wait(), try p.Wait())
}                                             // all children have finished here

scope s {
    for conn in listener.Accept() {
        s.Spawn(() => Serve(take conn) catch {    // through a handle: owned captures,
            .Cancelled => {}                      // and errors handled inside the child
            e => log.Warn($"connection: {e}")
        })
    }
}
```

- There is no `async` and no `await`. Any function may block. Tasks are
  lightweight and run on a scheduler in Std.
- `spawn` exists only inside a `scope`. A scope does not end until every child
  has finished. The first child failure cancels the other children and becomes
  the scope's failure.
- A child may borrow only places whose owner is declared outside the `scope`
  expression; everything else is moved in. The join happens before the block's
  own drops on every exit. A `spawn` inside a lambda refers to the scope that
  encloses that lambda.
- A scope handle has type `Scope`. `s.Spawn(f)` accepts only `take` lambdas
  (the owned type `take () => void`, `fails Never`): every capture is owned,
  and the child handles its own errors.
- `Task[T, E]` is a view of its scope and cannot escape it.
- Types that are not thread-safe are `local` and cannot cross into another
  task. Examples are `Cell[T]`, `Shared[T]` and raw pointers. Exported types
  declare `@local`; private types have it computed. Values that cross need
  `T: Shareable` ([07-concurrency](07-concurrency.md) §7.6).
- Channels (`Channel[T]`), `Mutex[T]`, `Select` and timeouts are Std types.

## 3.12 Why the syntax looks like this

| Choice | Reason | Rejected alternative |
| --- | --- | --- |
| No semicolons; brace on the statement's line | Go's newline rule needs no grammar tricks and gives one canonical layout. Allman braces would require semicolons or a newline-sensitive grammar, and they cost one line in six of vertical space. Allman input gets a dedicated diagnostic and fix ([13-agent-tooling](13-agent-tooling.md) AF-L7). | Allman braces with semicolons (Buk) |
| `func Name(x: T): R` | Name-first declarations scan left to right. Shared with Buk, TypeScript, Kotlin and Swift. | C-style `R Name(T x)`; Rust's `fn name(x: T) -> R` |
| `(x) => e` for every function value and type | One spelling for lambdas and function types, familiar from C# and TypeScript | Rust/Zig/Buk `\|x\| e`; separate `func(...)` type syntax |
| `export` | A visible, greppable word that leaves naming free | Go's capitalization rule (conflicts with PascalCase methods); Rust's `pub fn` |
| `[T]` generics; postfix `T[N]` arrays and `T[]` slices | The owner's choice (D-92): the C-family spelling of C, C#, Java and Swift readers, as a postfix **type** operator (declarations stay `buf: u8[4096]`). One rule fixes every composition: dimensions bind tighter than `?`, `*`, `change`, `view` and `static`, and apply outermost first, so `u8[4][16]` indexes as `x[i][j]`; a generic name's first bracket group is its argument list (D-103, design/02 §4.4.1). Fact lists and capture lists, Buk's other bracket uses, are gone. | `<T>` (comparison ambiguity); the Go/Zig prefix spelling (removed; ZK0050 rewrites it); C declarators `int x[4]` |
| `and` / `or` / `not` | Readable, and kept from Buk | `&&` / `\|\|` / `!` |
| `$"…{x}…"` interpolation | C# spelling; typed formatting with no allocation until a `String` is requested | `format!` macros |
| `??` and `?.` | C# spellings for optional values | `if let` chains |
| PascalCase types and functions, camelCase values | C# convention; separates kinds at a glance | snake_case |
| `take (x) => …` for an owned lambda | Moves every capture, and matches the owned function type `take (A) => R` it produces, so one word means "owned" in both places | Rust's `move \|x\|`; a separate keyword |
| `match … { .X => … }` | C# switch expressions also use `=>`, so the arm arrow is the lambda arrow; one arrow in the language | `case X:` blocks; `->` |
| `..` and `..=` ranges | Half-open by default, with an explicit inclusive form; one spelling each | `...` (ambiguous with variadics); `range(a, b)` |
| `Drop`, `Box`, `Cell` in Std | Familiar names for familiar concepts; a new name would only add a translation step | Invented names |

## 3.13 What is deliberately absent

Lifetimes and lifetime parameters, references in owned structs, `async`/`await`,
exceptions and unwinding, implicit numeric conversions, null, overloading,
default parameter values,
inheritance, higher-kinded types, specialization, user macros over tokens,
global type inference, private error-set inference, warnings (a diagnostic is an
error or nothing), and textual includes. Each absence is argued in the chapter
that owns the topic.

Absent from the grammar ([design/02](design/02-syntax.md) §4.4): non-ASCII
identifiers (identifiers are ASCII letters, digits and `_`); tuple field
access `t.0` (destructure with `let (a, b) = t`); labelled `break` and
`continue`; `while`, `loop` and `switch` (`for` and `match` cover them); block
comments; `++`/`--` and unary `+`; variadic functions; C declarators
(`buf[4]: u8`); and the prefix array spellings `[N]T` and `[]T` (D-92).

## 3.14 Grammar appendix

Operator precedence, highest first. Binary operators of one row associate
left to right; comparisons do not chain.

| Level | Operators |
| --- | --- |
| 1 | postfix `.` `()` `[]` `!` `?.` |
| 2 | prefix `-` `not` `try` `attempt` `take` `change` `spawn` |
| 3 | `*` `/` `%` |
| 4 | `+` `-` `+%` `+\|` |
| 5 | `<<` `>>` |
| 6 | `&` |
| 7 | `^` |
| 8 | `\|` |
| 9 | `..` `..=` |
| 10 | `==` `!=` `<` `<=` `>` `>=`, `is` Pattern |
| 11 | `and` |
| 12 | `or` |
| 13 | `??` |
| 14 | postfix `catch` handler |

In types, the dimensions `[N]`, `[]`, `[*]` and `[*:0]` bind tighter than
the prefix operators `?`, `*`, `view`, `change`, `static` and `any`, and a run
of dimensions applies outermost first (D-103): `?u8[4]` is an optional array,
`(?u8)[4]` an array of optionals, `u8[4][16]` four rows of sixteen. The
composition table is design/02 §4.4.1.

**Evaluation order (D-290).** Left to right everywhere: the receiver, then
the arguments in written order, then the call; operands, literal elements and
struct-literal fields in written order. A `change` argument's loan activates
at the call, after all arguments. Assignment evaluates the right-hand side
before the place's final projection.

The full grammar is in [design/02-syntax](design/02-syntax.md).

- **Named arguments.** `name: value` after the positional arguments, as in
  `b.CompileC(files, flags: ["-O2"])`. Names only reorder: there are no
  default parameter values, and optional settings use an options struct with
  `with` updates.
- **List literals.** `[1, 2, 3]` infers a fixed array (`int[3]`), or is
  converted where a `List` is expected. `[` at an operand position always
  starts a list literal.
- **Block values.** A block used as an expression (an `if` or `match` arm, a
  `scope`) yields its last expression. Function bodies need `return`.
- **Assignment is a statement.** A lambda body that assigns uses braces:
  `() => { x = 1 }`.
- **Literal methods.** An integer literal followed by `.Ident` is a method
  call: `2.Seconds()`.
- **FFI types.** The C scalars, `usize`, `isize`, raw pointers (`*T`, `T[*]`,
  `T[*:0]`), C function pointers (`extern "C" (A) => R`), `unsafe func`,
  `extern "C" func` (with or without a body) and `extern "C" var` are
  specified in [20-ffi-unsafe](20-ffi-unsafe.md); their grammar is in
  design/02 §4.4 (D-252). Raw pointers are dereferenced only in `unsafe` code.
- **`fails` binds loosest in a function type.** A fallible function type in
  result or field position is parenthesized:
  `func Make(): ((int) => int fails ParseError)`.
- **No struct literal in a header.** As in Go, an unparenthesized struct
  literal cannot appear in an `if`, `for` or `match` header:
  `if p == (Point{x: 0, y: 0}) { … }`.
- **Newlines and `.Case`** follow §3.2.
- **Attributes** are `@name` or `@name(…)` and are never keywords. The
  language's attributes (`@derive`, `@must_finish`, `@local`, `@noalloc`,
  `@no_panic`, `@trusted("reason")`, the FFI layout attributes and others)
  are listed in design/02 §4.4.
