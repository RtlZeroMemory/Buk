# 14. Comparison with existing languages

Zaken is a design, not a shipped language. Every row that describes Zaken
below describes intended behaviour. Claims about other languages are dated to
the versions below and marked by basis: **c** cited (the named research
report cites its source, or a Buk path is given) or **r** recalled by the
writer and not yet verified. Recalled claims support no decision (17 §17.4);
each is checked against its source at the M0 documentation review. Where
Zaken is weaker, this chapter says so.

Versions: Rust 1.85 (2025), Zig 0.14–0.15 (2025), Go 1.24 (2025), C# 13 on
.NET 9 (2024), C23, Swift 6.0–6.1 (2024–2025), Hylo's research compiler
(2024), Jai (closed beta, 2025), Buk at `3cf422e1c`.

## 14.1 At a glance

| | Zaken (proposal) | Buk (today) | Rust | Zig | Go | C# | C | Basis |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Memory safety | Static, plus listed runtime checks | Static (22 known wrong-code defects) | Static | Runtime checks in safe build modes | GC plus runtime checks | GC plus runtime checks | None | c: research/04; Buk: research/02 |
| Lifetime annotations | None | None | Yes | n/a | n/a | n/a | n/a | c: research/04 |
| References in structs | Only in `view struct` | Anywhere, with inferred facts | Anywhere, with lifetime parameters | Raw pointers | Pointers (GC) | References (GC) | Raw pointers | c: research/04; r: C#, C |
| Boundary facts | Declared or defaulted from signatures | Inferred from bodies | Declared or elided from signatures | — | — | — | — | c: research/01, research/04 |
| Errors | `fails E` sets, `try`, `catch` | `fails`, `try`, `catch`, `From` | `Result`, `?`, `From` | Error unions, `try`, `errdefer`; no payloads; error-return traces in Debug and ReleaseSafe | `error` values; `return err` is the propagation marker | Exceptions | Return codes | c: research/05; r: the Zig and Go details (NEW-RS05-4) |
| Bugs | Abort, no cleanup | Panic with cleanup, or Trap | Panic, unwinding by default | Safety panic | `panic`/`recover` | Exceptions | Undefined behaviour | c: research/05 |
| Concurrency | Stackful tasks, structured, no colour | Inferred execution classes, `await`; runtime mostly unbuilt | `async`/`await`, executors | Threads stable; the `Io` interface in development (2025) | Goroutines, no colour, unstructured | `async`/`await`, tasks | Threads | c: research/05; r: Zig `Io` status |
| Data-race freedom | Static (`local` + borrows) | Static (six crossing facts, partial) | Static (`Send`/`Sync`) | No | No | No | No | c: research/05 |
| Generics | Checked once, monomorphized | Checked, monomorphized, HKT | Checked (traits), monomorphized | Duck-typed `comptime` | Checked (type sets), dictionaries | Reified | Macros | c: research/06 |
| Metaprogramming | One compile-time language with six declared entry points: `const`, `@derive`, type construction, module splices, collectors and `build.zk` (D-95, D-170; [08](08-metaprogramming.md) §8.14) | Scalar `const`, four derives | Proc macros, `const fn` | `comptime`, reflection | `go generate`, reflection | Source generators, reflection | Preprocessor | c: research/06 |
| Module unit | Directory | File | Crate plus `mod` tree | File | Directory | Assembly and namespace | File | c: research/07 |
| Build speed (design intent) | One-function edit to a runnable binary ≤ 500 ms by relinking (T7, a target) | 10.7 s for a 50K-line private edit | Slow; 55% of survey respondents wait more than 10 s | Fast and improving | Fast | Fast | Fast, but headers blow up | c: research/07, Buk gate records; r: C, C# |
| Keywords | 36 reserved; 52 meaningful spellings (D-256); 41 counted as Buk's lexer counts | 58 reserved | ≈38 | ≈49 | 25 | ≈100+ (with contextual) | 32 (C89) to 44+ (C23) | c: Buk `src/Buk.SourceSyntax/Syntax.fs:805-865`; r: the others |
| Maturity | none | experimental | high | pre-1.0 | high | high | very high | r |

**The closest relatives: Swift and Hylo.** Both reach memory safety without a
tracing GC and without lifetime annotations, and both make parameter modes
visible. They are Zaken's nearest design neighbours.

| | Zaken (proposal) | Swift 6 | Hylo | Basis |
| --- | --- | --- | --- | --- |
| Memory model | Owned values plus inferred borrows; no GC | Value types with copy-on-write; classes under reference counting (ARC); the law of exclusivity, checked statically and at run time | Mutable value semantics: no first-class references | r |
| Parameter modes | Look, `change`, `take` | `borrowing`, `inout`, `consuming` (SE-0377); noncopyable types (`~Copyable`, SE-0390) | `let`, `inout`, `sink`, `set` | r |
| Views in structs | `view struct`, dependency declared or defaulted | Non-escapable types and `Span` with lifetime dependencies (SE-0446, SE-0447; 2024–2025, partly experimental) | None; projections through subscripts (`yield`) | r |
| Errors | Typed sets, `try`, `catch` | `throws`; typed throws (SE-0413) | `throws` | r |
| Concurrency | Stackful tasks, no colour | `async`/`await`, actors, task groups; full data-race checking in the Swift 6 language mode | Not settled | r |
| Maturity | none | high (Apple platforms; Linux and Windows supported) | research prototype | r |

What Zaken takes from them: Hylo's evidence that value semantics plus
parameter modes cover most programs without references (Zaken adds `view`
types for the rest), and Swift's evidence that the dependencies of
non-escapable views can be declared at the boundary. What Zaken does not take:
reference counting as the default for shared objects (Swift), and the absence
of stored views (Hylo).

## 14.2 Where Zaken should be better, where it trades, where it is weaker

**Better, by design:**
- **Than Rust.**
  - No lifetime syntax, anywhere.
  - Signatures without `'a`.
  - Structural error sets, without a wrapper enum and `From` impl for each
    layer.
  - No `async` colour.
  - Builds that are fast by design: per-item interfaces, no crate-wide
    compilation unit, no proc-macro crates and no feature unification.
  - A simpler surface: 36 keywords, no trait-solver puzzles beyond one orphan
    rule.
- **Than Go.**
  - Data-race freedom.
  - Typed, exhaustive errors.
  - Sum types, generics checked at definition, deterministic memory and no GC.
  - Structured concurrency instead of unstructured goroutines.
- **Than Zig.**
  - Memory safety in every build mode.
  - Error payloads.
  - Generics checked at definition rather than at instantiation.
  - A stable 1.0 target before ecosystem growth.
- **Than C#.** Native, with no runtime GC; value semantics by default.
- **Than Buk.**
  - Every fact is declared, so body edits are local.
  - The runtime is buildable.
  - Metaprogramming that is scheduled early.
  - About two-thirds of Buk's reserved words and none of its ≈25 fact spellings.

**Deliberate trades:**
- **Against Rust.** Fewer reference patterns are expressible: no references in
  owned structs and one dependency set per view. Panics abort and cannot be
  recovered. Tasks cost a page each instead of a few hundred bytes.
- **Against Go.** A task helper that spawns through a passed scope handle must
  give up borrowed captures. Go's `go func()` over locals is easier, though it
  can race.
- **Against Zig.**
  - Less raw control: no pointer arithmetic outside `unsafe`.
  - Checked arithmetic by default.
  - `comptime` cannot reflect inside generic bodies.
- **Against Jai.** No message loop over the whole compilation and no string
  insertion. Code generation happens only at the six declared entry points;
  the power comparison is qualified in [08](08-metaprogramming.md) §8.14
  (D-95), not claimed as an unqualified win.
- **Against Buk.** A container that outlives a stack scratch arena is a
  runtime abort, not a compile-time error. Iteration has two protocols instead
  of one.

**Weaker, plainly:**
- **Maturity and ecosystem.** Zaken has none. Every number in this proposal is
  a target.
- **Agent training data.** Zaken has zero. ZAB measures how much compact docs
  and structured diagnostics compensate ([13](13-agent-tooling.md) §13.6).
- **Embedded async.** Zaken has none, while Rust offers it through Embassy
  and Zig plans it through its `Io` interface (2025, r)
  ([07](07-concurrency.md) §7.10).
- **Massive fan-out servers.** A million concurrent tasks favour stackless
  designs.

## 14.3 The same programs in several languages

### A. Load a configuration file with typed errors

```zaken
// corpus: parse
// Zaken proposal
export enum ConfigError {
    Missing(key: String)
    BadPort(text: String)
}

export func Load(path: str, in alloc): Config fails ConfigError | io.IoError {
    let text = try fs.ReadText(path)
    let doc = toml.Parse(text) catch e => fail .Missing(key: e.Key())
    let portText = doc.Get("port") ?? fail .Missing(key: "port")
    let port = u16.Parse(portText) catch _ => fail .BadPort(text: String.From(portText))
    return Config{port: port}
}
```

```rust
// Rust
#[derive(Debug, thiserror::Error)]
pub enum ConfigError {
    #[error("missing {0}")] Missing(String),
    #[error("bad port {0}")] BadPort(String),
    #[error(transparent)] Io(#[from] std::io::Error),
}
pub fn load(path: &Path) -> Result<Config, ConfigError> {
    let text = std::fs::read_to_string(path)?;
    let doc: toml::Table = text.parse().map_err(|e| ConfigError::Missing(e.to_string()))?;
    let port_text = doc.get("port").and_then(|v| v.as_str()).ok_or_else(|| ConfigError::Missing("port".into()))?;
    let port = port_text.parse::<u16>().map_err(|_| ConfigError::BadPort(port_text.into()))?;
    Ok(Config { port })
}
```

```go
// Go
func Load(path string) (Config, error) {
    text, err := os.ReadFile(path)
    if err != nil { return Config{}, err }
    var doc map[string]any
    if err := toml.Unmarshal(text, &doc); err != nil { return Config{}, fmt.Errorf("missing: %w", err) }
    portText, ok := doc["port"].(string)
    if !ok { return Config{}, &MissingError{Key: "port"} }
    port, err := strconv.ParseUint(portText, 10, 16)
    if err != nil { return Config{}, &BadPortError{Text: portText} }
    return Config{Port: uint16(port)}, nil
}
```

```zig
// Zig: concise, but the error carries no payload (which key? which text?)
pub fn load(alloc: std.mem.Allocator, path: []const u8) !Config {
    const text = try std.fs.cwd().readFileAlloc(alloc, path, 1 << 20);
    defer alloc.free(text);
    const doc = try toml.parse(alloc, text);
    const port_text = doc.get("port") orelse return error.Missing;
    const port = std.fmt.parseInt(u16, port_text, 10) catch return error.BadPort;
    return .{ .port = port };
}
```

**Reading:**
- Zaken and Zig mark every exit with `try`, and Go marks every exit with `if err != nil`.
- Rust's `?` is compact but needs a conversion layer.
- Only Zaken and Rust keep typed payloads without boxing them behind an
  interface (Go's `&MissingError{}` is boxed; Zig's error carries no payload).
  Both allocate the `String` in the payload, as Go does.
- Zaken's error set `ConfigError | io.IoError` needs no wrapper variant for the
  I/O error.

### B. A parser that holds a view of its input

```zaken
// corpus: parse
// Zaken proposal — no lifetime syntax; the view struct cannot outlive `src`
export view struct Lexer {
    src: str
    pos: int
    export func Next(change self): ?Token { … }
}
export func Lex(src: str): Lexer { return Lexer{src: src, pos: 0} }   // inherits src's source (E3)
```

```rust
// Rust — the lifetime appears in the type, every impl and every signature
pub struct Lexer<'src> { src: &'src str, pos: usize }
impl<'src> Lexer<'src> {
    pub fn next(&mut self) -> Option<Token<'src>> { … }
}
pub fn lex(src: &str) -> Lexer<'_> { Lexer { src, pos: 0 } }
```

```buk
// Buk — compiles today (tests/corpus/run/borrow-closeout/generic-closure-instance-whole-result.buk:11)
view struct Two[T] { A: Span[u8]; B: Option[T]; }
```

Buk and Zaken both avoid lifetime syntax. Zaken also gives a rule a reader can
apply without the compiler: the lexer is a view of `src`, because that is the
only parameter that can hold storage.

### C. A generic function with a constraint

```zaken
// corpus: parse
// Zaken proposal
export func Largest[T: Ordered](items: T[]): ?view T {
    var best: ?view T = none
    for x in items {
        if best == none or best!.Less(x) { best = x }
    }
    return best
}
```

```rust
// Rust
pub fn largest<T: Ord>(items: &[T]) -> Option<&T> { items.iter().max() }
```

```go
// Go
func Largest[T cmp.Ordered](items []T) (T, bool) { … }
```

```zig
// Zig: duck-typed; an unsupported T fails inside the body at instantiation
pub fn largest(comptime T: type, items: []const T) ?*const T { … }
```

```csharp
// C#
public static T? Largest<T>(IEnumerable<T> items) where T : IComparable<T> { … }
```

### D. Derive serialization

```zaken
// corpus: parse
// Zaken proposal — a generator in Std; the output is a real file in .zaken/gen/
@derive(json.Serialize, json.Deserialize)
export struct User {
    id: u64
    @json.Name("user_name") name: String
    @json.Skip session: ?Token
}
```

```rust
// Rust — serde: a proc-macro crate compiled for the host; expansion invisible without tools
#[derive(Serialize, Deserialize)]
pub struct User {
    id: u64,
    #[serde(rename = "user_name")] name: String,
    #[serde(skip)] session: Option<Token>,
}
```

```go
// Go — struct tags read by run-time reflection
type User struct {
    ID      uint64 `json:"id"`
    Name    string `json:"user_name"`
    Session *Token `json:"-"`
}
```

```csharp
// C# — attributes plus a source generator or run-time reflection
public sealed class User {
    public ulong Id { get; set; }
    [JsonPropertyName("user_name")] public string Name { get; set; } = "";
    [JsonIgnore] public Token? Session { get; set; }
}
```

### E. A resource whose close can fail

```zaken
// corpus: parse
// Zaken proposal — forgetting Finish on the success path is a compile error (ZK0420)
func Save(path: str, data: byte[], in alloc) fails io.IoError {
    var w = try fs.CreateBuffered(path)    // @must_finish
    try w.WriteAll(data)
    try w.Finish()                          // flush + sync + close, fallible
}
```

```rust
// Rust — BufWriter's Drop flushes and silently ignores the error
let mut w = BufWriter::new(File::create(path)?);
w.write_all(data)?;
w.flush()?;            // forget this line: data loss, no warning
```

```go
// Go — the deferred Close error is usually ignored
f, err := os.Create(path)
if err != nil { return err }
defer f.Close()
_, err = f.Write(data)
return err
```

```zig
// Zig — defer runs close; nothing forces a checked flush
const f = try std.fs.cwd().createFile(path, .{});
defer f.close();
try f.writeAll(data);
```

### F. Fan-out and fan-in

[07-concurrency](07-concurrency.md) §7.3 compares Zaken, Go, Rust with tokio,
and Buk.

## 14.4 Buk to Zaken: before and after

| Buk (today or cemented design) | Zaken |
| --- | --- |
| `func Collect[D](change self, using discharge: D, in storage: Allocator): List[Self.Item] fails Self.Error \| AllocError suspends [backed_by(result, storage, self)] requires D: Discharge[Self.Item]` (`kernel.buk:238-243`) | `func ToList(take self, in alloc): List[Item] fails Error`. The list's elements carry whatever they view; heap growth aborts; no discharge policy; no suspension class; no fact list. |
| `@move_only export struct MapIterator[I, Item, CallbackError] requires I: Iterator`, conforming with `type Error = I.Error \| CallbackError` (`kernel.buk:249`; the September analysis recorded a fourth `Error` parameter with two `From` bounds, which ERROR-COMPOSE-001 removed) | `struct MapIter[I: Iterator, U, E]` with `type Error = I.Error \| E`: the same structural failure set, which Zaken keeps |
| `let values = await filtered.Collect(in: storage);` in purely synchronous code (September analysis §2.7, SEM230) | `let values = filtered.ToList()` — no colour |
| `func ViewGeneration(self): Span[u8] [relation result = .SharedFrom(self), generation_bound(result, self)];` (`language/source-ergonomics.md:305-309`) | `func ViewGeneration(self): u8[]`. The view of `self` is the E1 default. A generation check, if needed, is a `Handle`. |
| Five failure dispositions per fallible Take (`language/ownership.md:173-194`) | Drops run on every non-panic exit; nothing to prove |
| `use file = File.OpenWrite(path); …; file.Finish();` on a `@must_drop` type with an `Abandon()` cleanup and a `Released` flag (`lib/Std.Platform/src/windows.buk:576-601`) | `var w = try fs.CreateBuffered(path); …; try w.Finish()`, with `Drop` for abandonment and no flag |
| 58 keywords, 13 attributes, about 25 fact spellings | 36 reserved keywords and 52 meaningful spellings (D-256); 41 when counted as Buk's lexer counts, because Buk also reserves `true`, `false`, `as`, `view` and `requires` (`src/Buk.SourceSyntax/Syntax.fs:805-865`); a few attributes; two dependency spellings (`from`, `like`) |

## 14.5 Relation to the other Zaken proposal (PR #87)

PR #87 (ZAKEN-PROPOSAL-001) is another Zaken proposal, opened earlier the same
day. This proposal was written without reading it. The comparison below was
made afterwards, against PR #87's **committed** tree at `e01e2874b`; its
worktree had uncommitted edits at the time. The two proposals agree on more
than they differ, which is some evidence that the shared conclusions are
robust.

**Where they agree:**
- Keep Look/Change/Take, borrowing without user lifetimes, and a typed `fails`
  edge with `try`.
- Remove higher-kinded types, specialization and token or procedural macros.
- One compile-time language run by an interpreter.
- Structured concurrency with no detached spawn.
- A `.zki` interface file.
- Agent-facing structured diagnostics and a facts or query API.
- A deliberate choice of the compiler's implementation language (here Rust,
  the owner's decision, D-Q5).
- Staged delivery with gates.

**Where they differ:**

| Question | PR #87 (at `e01e2874b`) | This proposal | Why this proposal chose differently |
| --- | --- | --- | --- |
| Surface syntax | `pub fn name(…) -> T`, snake_case, `fn main(rt: Runtime)` | `export func Name(…): T`, PascalCase, `func Main(args, in alloc)` | The brief asks that Zaken not resemble Rust and names `pub fn` explicitly ([03](03-language.md) §3.12) |
| Boundary borrow facts | A view result `of xs`, plus a finite list of about seven boundary facts. Private functions infer; contracts are inserted on promotion to `pub`. | `from(...)` only where no signature default applies; no other boundary facts; no inference for private functions | The largest Buk cost came from inferred and multi-atom boundary facts. This proposal removes the category instead of shrinking it ([04](04-memory.md) §4.3). |
| Concurrency | No colour by **inference**: suspension is an inferred fact spelled in `.zki`, `await` where inference says a call can suspend, stackless state machines | No colour by **construction**: stackful tasks, no `await`, nothing inferred | Inferred execution class is a boundary inference ([07](07-concurrency.md) §7.9) |
| Cleanup | `defer`, `onfail`, `must_drop` obligations, explicit `.free()` calls | Destructors on every non-panic exit, plus `@must_finish` for fallible close, plus `defer` for ad-hoc actions | Fewer manual steps; nothing to forget on the common path ([04](04-memory.md) §4.2) |
| Runtime access | `main(rt: Runtime)` passes the runtime and allocator as a value | `in alloc` forwarding (from Buk); the runtime is started by Std | Keeps Buk's signature-visible allocation without threading a runtime parameter everywhere |
| Compiler language | Zig first, Rust as fallback | Rust (the owner's decision; D-291's fallback is structural, never a language switch); Zig rejected for now | Zig is pre-1.0 with breaking changes, agents have stale Zig data, and the Windows self-hosted backend was not the default as of June 2025 (r, NEW-RS08-6) ([11](11-compiler.md) §11.1) |
| Delivery | Eras E0–E4; Era 1 deliberately small | Phases 0–6 with a semantic-validation gate (Phase 1) before any compiler code | Similar intent; this proposal puts the memory-model prototype and runtime prototype first |

The owner can adopt either proposal, or combine them. The decisions that
matter most when combining are boundary facts (inferred or declared) and
concurrency (stackless with inference, or stackful). Everything else is
compatible.
