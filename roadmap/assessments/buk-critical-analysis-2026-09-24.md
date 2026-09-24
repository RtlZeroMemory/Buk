<!-- Assessment snapshot of 7906bc3, written 2026-09-24. It is rationale, not normative truth; decisions it motivated are in development/decision-log.md. -->

# Buk: a critical analysis of the language, compiler, harness and direction

**Snapshot:** `F:\Buk` at `7906bc3` (2026-09-23), analyzed 2026-09-24.

**What I read and measured:**

| Area | Size |
|---|---|
| Design corpus | about 39.5K lines of Markdown |
| F# compiler | 167.6K lines |
| F# tests | 68.2K lines |
| Buk source (Std + dogfood + fixtures) | 7.2K lines |
| PowerShell harness | 3.2K lines |
| Git history | 278 commits over 30 days |

**How:** I read the core documents and code directly, ran four parallel deep audits (compiler, harness, real Buk source, advanced design), took measurements, and ran live `bukc` experiments on isolated copies. The repository was left clean.

> **Conventions.** In this repository copy, Buk code uses `buk` fences (the original delivery used `rust` for highlighting). Each Buk block says whether it is **verbatim** (with `path:line`) or **illustrative**. "Designed" means specified in `language/*.md`. "Implemented" means it compiles today.

---

## 0. Executive verdict

1. **The designed language is genuinely worth building.** I rate it **7.0/10** overall: **9+/10 on semantics** and **5/10 on everyday ergonomics**. Its four best ideas are good enough to publish on their own:
   - lifetime-free lending through **associated relations** on a single Iterator;
   - fallible **`Finish`** kept separate from abandonment-safe `@cleanup`;
   - **single-destination allocator forwarding** (`in storage` / `in:`);
   - **drain-before-release** structured cancellation.
2. **The source surface works against the project's own goal of "minimum reasoning burden":**
   - Failure exits are *invisible*, while `change`, `take` and `await` are mandatory.
   - "Colorless" execution *forces `await` into synchronous code*. I verified this with the compiler: `SEM230 … requires source await` on a fully Direct Map/Filter/Collect.
   - Statement-only `if` breeds `func Ignore() {}` helpers and nested match pyramids.
   - All boilerplate relief (derive) is scheduled for the last era.
3. **The product is far behind the design.**
   - The repository holds **7,210 lines of Buk**, against 167,607 lines of F# compiler.
   - Dogfood totals **512 lines**.
   - **Missing:** floats, `u64`, number formatting and parsing, a hash map, and multi-file packages (**every package is one file**).
   - **Cost and quality:** compiling Rift (177 lines) takes **15 s and allocates 5.9 GB**, and errors print as `file1:6964+6`.
4. **The compiler has excellent types but too much verification and too little use of its query engine.**
   - **24%** of the code re-verifies other code, and HIR is a 44-case clone of the bound tree.
   - The query engine is a façade, and its `%A` fingerprints silently ignore everything past the 100th element.
   - Std is recompiled on every build (78% of build time), because trust keys are created fresh for each process.
   - The standard library lives inside the compiler: 64 MIR intrinsics, some dispatched by spelling. This causes a **confirmed bug** where user methods named `Nullable` or `IsNotNull` are hijacked.
5. **The process is extremely rigorous, and getting slower:**
   - About 7 h per slice under deferred review became **about 24 h per slice** under strict three-review publication.
   - A full S3 validation takes **about 30 minutes**, and S20 needed **28 review rounds**.
   - About **180 GB** of never-collected test artifacts slow every filesystem walk.
   - Each worker must read about **106K tokens** before starting.
   - 6 of the 8 strict-era slices needed follow-up commits after passing review.
6. **Direction.** The semantic core is right. The implementation strategy is wrong in four ways:
   - depth before breadth;
   - Std inside the compiler;
   - verifying everything at every phase;
   - building distribution before there are consumers. The next queue items (D10 and BKI-INFERENCE) serve third-party binary packages, and there are no third parties.
7. **The fix** (§10–§12):
   - Re-order the roadmap around one question: *can Buk write a real program?* The order becomes modules, diagnostics, scalars and floats, text, derive, syntax ergonomics, then **RawStorage → HashMap in Buk**, driven by a growing flagship application.
   - Freeze precision lanes and postpone D10.
   - Move containers out of the compiler behind **one** new primitive.
   - Adopt harness Tiers 0–2, for an estimated **3–4× throughput**.

### Scorecard

| Area | Score | One-line reason |
|---|:-:|---|
| **Final designed language (overall)** | **7.0** | Brilliant semantic engine with a hostile, bureaucratic surface |
| · Vision / novelty / "cool factor" | 9 / 8.5 | Lending without lifetimes, linear resources with fallible Finish, color-polymorphic execution, semantic meta |
| · Safety and cost model | 9.5 | Nothing else specifies ownership on failure edges this precisely |
| · Ordinary-code ergonomics | 5 | Missing value-`if`, `From` boilerplate, `await` leakage, Discharge threading, generic arity |
| · Learnability | 3.5 | The "Level 0" floor is higher than Rust's starting set |
| · Specification quality | 4.5 | Precise sentences, bureaucratic genre, 12+ contradictions, ticket IDs inside normative text |
| Implemented language / Std as a product | **3.0** | Cannot print an int, add doubles, hash a key, or span two files |
| Compiler architecture as designed | **7.5** | Query-driven, phase-typed, verified boundaries |
| Compiler architecture as built | **4.5** | Façade queries, three drivers, verification sprawl, Std in the compiler |
| Compiler performance | **2.5** | 15 s and 5.9 GB for 177 lines; serial; global LLVM lock |
| Diagnostics and tooling UX | **2.0–2.5** | Byte offsets, no types in mismatches, cascades; no formatter or LSP |
| Harness rigor | **9.0** | Receipts, hashes, hostile tests, fail-closed |
| Harness throughput and cost-efficiency | **3.0** | 30-min S3, 52 s edit loop, 28 review rounds, 180 GB of artifacts |
| Roadmap prioritization | **4.0** | Right strategic prose, wrong live queue |

### Table of contents

1. What Buk is trying to be
2. The designed language, feature by feature, with comparisons (Rust, Zig, Swift…)
3. The attack: design flaws, ranked (A1–A12)
4. Rating the final designed language
5. Reality check: implemented Buk today, with live experiments
6. Compiler architecture assessment and restructuring (R1–R10)
7. Tooling assessment
8. Harness and development process
9. Are we going in the right direction?
10. **Roadmap restructuring**: priorities, missing foundations, intrinsic→Std migration, postpone/cut list, design decisions, new queue
11. Harness, dev-cycle and autonomy improvements, with expected speedups
12. The next 30 days
- Appendix: evidence index

---

## 1. What Buk is trying to be

Buk is a native systems language with no garbage collector. It compiles through LLVM and is built by a 168K-line F# compiler. The project describes its goal as:

> **"Minimum total reasoning burden for the capability a program requires"** (`language/source-ergonomics.md:26`)

In practice the design is built from these pillars:

| Pillar | What it means | Closest prior art |
|---|---|---|
| **Look / Change / Take** | Three passing modes. `change` and `take` are **visible at the call site**. | Hylo/Val (`inout`, `sink`), Swift (`borrowing`/`consuming`/`inout &`) |
| **Borrowing without lifetimes** | A solver infers loans inside function bodies. At API boundaries they normalize to a **finite relation algebra**: `borrows`, `backed_by`, `invalidated_by`, … | Rust NLL/Polonius; Swift `@lifetime`/`dependsOn`; Mojo origins |
| **Explicit storage** | `in storage: Allocator` is a single implicit parameter role, forwarded automatically. There is no global allocator, and owners remember the allocator they were created with. | Zig allocators, but less noisy; the opposite of Odin's `context` |
| **Linear resources ≠ memory** | Memory is reclaimed automatically (`StorageReclaim`). Semantic resources are `MustDrop` values and must be passed on, finished, or bound with `use`. A consuming `Finish` can fail. | Austral / Vale "higher RAII"; fixes Rust's "Drop can't fail" |
| **Typed failure as a control edge** | `fails E` is separate from `Result` data. Conversion goes through exactly one `From`. There are no exceptions. `Panic` and `Trap` are separate mechanisms. | Swift typed throws, Zig error sets |
| **"Colorless" execution** | The compiler infers whether a function is Direct, Suspending or Selectable. `await` is explicit. Direct instantiations erase the async machinery. There are no Future types. | Zig's old async, Rust's keyword-generics idea |
| **One Iterator** | A single protocol covers owned, lending, fallible and suspending iteration. | Replaces Rust's `Iterator`, `LendingIterator`, `TryStream` and `Stream` |
| **Projection-first contracts** | Everything public, including *inferred* facts, is projected into a `.bki` interface. API diffs are semantic. | Swift `.swiftinterface`, OCaml `.cmi` |
| **Typed semantic meta** | `quote`/splice over *semantic views* such as ownership, relations and execution. It does not work on token streams. | Scala 3 quotes, C# source generators |
| **Evidence-carrying FFI** | Unsafe blocks require `unsafe "reason"`. FFI permission is granted per build graph. Treaties carry per-fact evidence. | Rust `// SAFETY:` comments, made mandatory and machine-read |

Summed up: it aims for Rust-level safety with Zig-level cost transparency and Swift-level surface friendliness, adds linear resources and inferred effects, removes lifetime syntax, and explains everything through tooling. That is a strong thesis. The rest of this section asks whether the design delivers it.

---

## 2. The designed language, feature by feature, with comparisons

> Buk code is shown in `buk` fences. Each block says whether it is **verbatim from the repo** or **illustrative**. "Designed" means it is specified in `language/*.md` but not necessarily implemented.

### 2.1 Surface syntax at a glance

```buk
// Buk — verbatim, language/syntax.md:70-88 (designed; derive not implemented)
@derive(Eq, Hash)
export struct Point
{
    X: i32;
    Y: i32;

    export func Offset(
        change self,
        dx: i32,
        dy: i32,
    )
    {
        self.X += dx;
        self.Y += dy;
    }
}

let point = Point { X: 40, Y: 2 };
let changed = take point with { X: 41 };   // consuming functional update
```

What stands out:
- The syntax is C-family: braces, required semicolons, `func`, `let`/`var`, and name-first declarations (`x: T`).
- Everything uses PascalCase except locals and parameters. It reads like C#.
- Logical operators are the words `and`, `or` and `not`.
- Generics use square brackets (`List[T]`), and there are no `<>` generics.
- The only value-producing branch is `match`. **`if` is a statement.** There are no tail-expression blocks.
- Consuming update is `take x with { ... }`, a nice touch.

**Bracket overload.** Square brackets have at least **six** meanings. Here they all are in one screenful:

```buk
// Buk — illustrative composition of admitted forms
func Transform[F[_], A, B](value: F[A], func map(item: A): B): F[B]   // generic params + constructor holes
    requires F: Functor;
func Write(change self, bytes: ByteSpan) fails WriteError [uses(Io), noalloc];  // fact list
let magic: [u8; 4] = [0x42, 0x55, 0x4B, 0x21];                                // array type + literal
let items = List[Node].Create(capacity: 64, in: arena);                        // type application
let first = items[0];                                                          // indexing
let job = [take captured] || Run(captured);                                    // capture list
```

The binder resolves "a postfix bracket is generic application *or* indexing" using the resolved base category (`syntax.md:173-177`). That works, but humans parse text before the binder does. Rust's `<>`, `[]`, `#[]` and `move ||` are uglier but less ambiguous.

---

### 2.2 Ownership: Look / Change / Take (the best idea in the language)

```buk
// Buk — verbatim, language/ownership.md:10-15
func Observe(value: T) {}
func Update(change value: T) {}
func Consume(take value: T) {}

Update(change value);
Consume(take value);
```

```rust
// Rust — equivalent
fn observe(value: &T) {}
fn update(value: &mut T) {}
fn consume(value: T) {}

update(&mut value);
consume(value);          // the move is SILENT at the call site
```

```swift
// Swift 5.9+
func update(_ v: inout T) {}
func consume(_ v: consuming T) {}
update(&value)
consume(value)           // also silent
```

**Verdict:** Buk wins here. Every mutation and every transfer is visible where it happens. The Copy rules are also pragmatic: a bare proven-Copy value may satisfy Take without retiring, while an explicit `take` always retires (`ownership.md:17-20`). Receivers carry their mode in the method declaration (`change self`), so `x.Advance()` has no call-site noise. This is Hylo-grade clarity with Rust-grade precision.

---

### 2.3 Borrowing without lifetime syntax

A struct can hold a borrowed view without a lifetime parameter. The solver tracks its backing.

```buk
// Buk — verbatim, language/syntax.md:271-284
export struct Parser
{
    Tokens: Span[Token];
    Position: usize;

    func Peek(self): Token
    {
        return self.Tokens[self.Position];
    }
}
```

```rust
// Rust — the lifetime infects the type and every impl
struct Parser<'src> { tokens: &'src [Token], position: usize }
impl<'src> Parser<'src> {
    fn peek(&self) -> &Token { &self.tokens[self.position] }
}
```

Body-bearing code declares nothing. Bodyless or interface boundaries use one of five presets, or exact atoms when a preset doesn't fit:

```buk
// Buk — verbatim, language/source-ergonomics.md:276-277, 305-309
func View(self): StringView
    [relation result = .SharedFrom(self)];

func ViewGeneration(self): Span[u8]
    [
        relation result = .SharedFrom(self),
        generation_bound(result, self),
    ];
```

**Generic lending without generic associated types (GATs).** The Iterator carries an associated *relation*, not a lifetime-parameterized item type:

```buk
// Buk — verbatim, lib/Std.Kernel/src/kernel.buk:216-223 (implemented)
export interface Iterator
{
    type Item;
    type Error = Never;

    relation ItemRelation = .Independent;
    func Next(change self): Option[Self.Item] fails Self.Error suspends
       [applies(Self.ItemRelation, result.Some, self)];
```

```rust
// Rust — lending requires a separate trait with a GAT, incompatible with Iterator
trait LendingIterator {
    type Item<'a> where Self: 'a;
    fn next<'a>(&'a mut self) -> Option<Self::Item<'a>>;
}
```

**Verdict:** this is genuinely novel and genuinely good. The closed atom set and the backing, invalidation and generation vocabulary go beyond what Rust can express, since arena reset invalidates views *by construction*.

**Costs:**
1. **Inferred bodies make public contracts.** Editing a function body can change a public borrow contract. The planned mitigation is "API diff" tooling, which is only partly built.
2. **The grammar doesn't cover the facts.** The grammar's `fact` production (`grammar.md:262`) cannot parse `[relation result = …]` or `[access change self.Counter]`, which are used across the docs.
3. **Grammar and feature list disagree.** Three documents describe the fact-list vocabulary differently.

---

### 2.4 Storage and allocators: `in:` and forwarding

```buk
// Buk — verbatim, language/source-ergonomics.md:89-99, 125-134
func Parse(
    text: StringView,
    in storage: Allocator,
): Document fails ParseError
{
    let tokens = Tokenize(text);          // storage forwarded implicitly
    return BuildDocument(tokens);         // storage forwarded implicitly
}

let document = Parse(text, in: arena);

func Compile(
    source: Source,
    scratch: Allocator,
    in output: Allocator,
): Artifact fails CompileError
{
    let tokens = Tokenize(source, in: scratch);
    let tree = Parse(tokens, in: scratch);
    return Emit(tree); // forwards output
}
```

```zig
// Zig — the allocator is threaded manually through every call
fn parse(allocator: std.mem.Allocator, text: []const u8) !Document {
    const tokens = try tokenize(allocator, text);
    return buildDocument(allocator, tokens);
}
```

**Verdict:** this is the best allocator story among current systems languages.
- At most one implicit destination is forwarded, it is never inferred from locals or globals, and owners capture it.
- `scratch 8192 as temp { ... }` gives bounded stack arena storage that cannot escape (`memory-allocation.md:73-75`). It is implemented, but only tests use it (zero uses in Std).

**Weakness:** `in: System` shows up in docs as an apparently global value (`ownership.md:181`, `std/collections.md:234`). That contradicts the rules "System is never synthesized" and "no ambient service".

---

### 2.5 Resources: MustDrop, `use`, `@cleanup`, fallible `Finish`

```buk
// Buk — verbatim, language/ownership.md:47-49
use file = File.OpenWrite(path);
file.WriteAll(bytes);
file.Finish();          // consuming, CAN FAIL; forgetting it → @cleanup abandonment runs
```

```rust
// Rust — BufWriter's Drop flushes and silently swallows the error
let mut w = BufWriter::new(File::create(path)?);
w.write_all(bytes)?;
// forgot `w.flush()?` → data-loss bug with no compiler warning
```

```zig
// Zig — defer/errdefer are manual; nothing forces close
const file = try std.fs.cwd().createFile(path, .{});
defer file.close();
try file.writeAll(bytes);
```

Implemented Std shows the other side of the contract. Writing a correct fallible `Finish` looks like this:

```buk
// Buk — verbatim, lib/Std.Platform/src/windows.buk:576-601 (implemented)
export func Finish(take self) fails FileFinishError
{
    use retained = take self;
    let flushError = FlushFile(retained.Value.Handle);
    retained.Value.Released = true;
    let closeError = unsafe "Finish releases the live native writer exactly once"
    {
        CloseFile(change retained.Value.Handle)
    };
    retained.Abandon();
    if flushError != NoNativeError
    {
        if closeError != NoNativeError { fail FileFinishError.FlushAndClose(flushError, closeError); }
        fail FileFinishError.Flush(flushError);
    }
    if closeError != NoNativeError { fail FileFinishError.Close(closeError); }
}

@cleanup export func Abandon(take self)
{
    if not self.Value.Released
    {
        self.Value.Released = true;
        let ignored = unsafe "writer abandonment releases its live native handle once" { CloseFile(change self.Value.Handle) };
    }
}
```

**Verdict:** the semantic model is excellent. It separates memory reclamation from resource finalization, and fallible finalization from abandonment. It also requires a verified disposition (Returned, Transferred, Discharged or Committed) for every taken owner on every failure edge. No mainstream language specifies this.

**Costs:**
1. **The runtime flag the constitution rules out comes back by hand.** The implementation above tracks a `Released` flag.
2. **`let ignored = …` is used to discard a value.**
3. **`Discharge` policies leak into generic APIs.** For example, `Collect(using discharge: D)`, `Select.Two(..., firstDischarge:, secondDischarge:)` and `Spawn`'s `NotStarted(failure) => Discard(take failure.Work)`.

---

### 2.6 Typed failure

```buk
// Buk — verbatim, language/syntax.md:247-259
union LoadError
{
    Read(ReadAllError),
    Parse(ConfigParseError),
}

func Load(path: Path, in storage: Allocator): Config fails LoadError
{
    let bytes = File.ReadAll(path.AsView())
        catch { error => fail .Read(error), };
    return Config.Parse(bytes.AsSpan())
        catch { error => fail .Parse(error), };
}
```

```rust
// Rust
fn load(path: &Path) -> Result<Config, LoadError> {
    let bytes = fs::read(path).map_err(LoadError::Read)?;
    Config::parse(&bytes).map_err(LoadError::Parse)
}
```

```zig
// Zig
fn load(path: []const u8) LoadError!Config {
    const bytes = try readAll(path);
    return try Config.parse(bytes);
}
```

With `From` conformances in place, **propagation is invisible**:

```buk
// Buk — verbatim, tests/fixtures/native-spine/s18-o2/file-read/src/main.buk:27-33
func Run(in storage: Allocator): i32 fails AppError
{
    let path = Path.FromText("records.txt");     // can fail → exits Run. No marker.
    use file = File.OpenRead(Borrow(path));       // can fail → exits Run. No marker.
    var bytes: [u8; 128] = [0; 128];
    var buffer = bytes.AsMutableSpan();
    let first = file.Read(change buffer);         // can fail → exits Run. No marker.
```

**The asymmetry:**

| Visible at call site? | Rust | Swift | Zig | **Buk** |
|---|---|---|---|---|
| Mutation | `&mut` | `&` | `&x` | **`change`** ✅ |
| Move | no | no | n/a | **`take`** ✅ |
| Suspension | `.await` | `await` | (old) `await` | **`await`** ✅ |
| **Failure exit** | `?` | `try` | `try` | **nothing** ❌ |

Buk marks three kinds of effect at the call site and hides the fourth, which is the one that most often causes early exits. The designed "failure-site rendering" service that is meant to compensate is `designed-implement-later` with zero evidence (`status/language-capabilities.json: lang.failure-site-rendering`). This is the single most debatable decision in the language, discussed further in §3.

---

### 2.7 Execution: what "colorless" actually means

- Each function body gets an **inferred** class: Direct, Suspending or Selectable.
- `await` is **mandatory at every possible suspension site** (`async-execution.md:16`).
- A Direct specialization erases all frame and scheduler machinery.
- There are no Future types and no `async` keyword on declarations.

So the design is *color-inferred and color-polymorphic, with mandatory call-site marking*. It is not colorless the way Go or OCaml 5 are. Because the one `Iterator.Next` is declared `suspends`, **generic synchronous code ends up writing `await`**:

```buk
// Buk — verbatim, tests/fixtures/native-spine/s18-o2/iterator-filter-map-fold/src/main.buk:19-40
func Run(in storage: Allocator): i32 fails AllocError
{
    var counter = Counter { Remaining: 5 };
    var mapped = counter.Map(|value| value + 1);
    var filtered = mapped.Filter(|value| value % 2 == 0);
    let values = await filtered.Collect(in: storage);    // purely synchronous pipeline
    ...
}

export func Main(in storage: Allocator): i32
{
    let result = await Run() catch { _ => 0, };          // and it propagates upward
    if result == 12 { return 42; }
    return 0;
}
```

```rust
// Rust — sync iterators never mention async
let values: Vec<i32> = (1..=5).rev().map(|v| v + 1).filter(|v| v % 2 == 0).collect();
```

**Verified with the current compiler.** Deleting the two `await`s gives `SEM230 … call to 'function#101' has Selectable execution and requires source await` for `Collect`, and the same error for `Run`. A synchronous helper becomes "Selectable" because it calls a generic adapter, and every caller up the chain must write `await`. That is function coloring expressed through call-site syntax instead of the type system.

The structured concurrency on top is excellent in *semantics*:
- drain-before-release cancellation;
- `DrainSet` for select losers;
- `Operation[Result[T,E]]` completion data that works with io_uring;
- frames preallocated from `in:` storage.

It is very heavy in *API surface*:

```buk
// Buk — verbatim, language/syntax.md:428-455 (designed; Scope.Spawn is a synchronous scaffold today)
func LoadDashboard[C](runtime: Runtime[C], in storage: Allocator)
    fails AppError
{
    use scope = Scope[AppError].Create(
        runtime.Workers(),
        .FailFast,
        capacity: 2,
        in: storage,
    ) catch { error => fail .Allocation(error), };
    use profile = match scope.Spawn(|| GetProfile())
    {
        .Started(child) => child,
        .Capacity { Work } =>
        {
            PresentProfile(take (await Work()));
            fail .ScopeCapacity;
        },
    };
    // … same again for activity, then Join/Join/Finish/IntoEvents …
```

```rust
// Rust + tokio — hides allocation, capacity and ownership (which Buk refuses to hide)
let (profile, activity) = tokio::try_join!(get_profile(), get_activity())?;
present(profile, activity);
```

The honest reading: Buk handles problems tokio hides, such as a heap allocation per task, unbounded spawns and cancellation-unsafe `select!`. But 30 lines for a two-way fan-out is not "minimum reasoning burden" for the common case. There is no convenience layer over the precise one.

---

### 2.8 Generics, higher-kinded types (HKT), opaque and erased

```buk
// Buk — verbatim, language/generics-interfaces.md:75-86 (HKT validated)
export interface Functor
{
    func Map[A,B](value: Self[A], map: func(A): B): Self[B];
}

conform[E] Result[_,E] to Functor
{
    func Map[A,B](value: Result[A,E], map: func(A): B): Result[B,E]
    {
        ...
    }
}
```

```buk
// Buk — verbatim, language/generics-interfaces.md:118-122
func Write[W](change writer: W)
requires W: Writer;

func Open(): opaque Reader;          // like Rust `impl Reader`
func Adapt(reader: erased Reader);   // like Rust `dyn Reader`, but no implied Box
```

- **Strengths:**
  - The HKT uses clean constructor holes (`F[_]`, `Result[_,E]`).
  - Conformance is nominal (`conform X to I`), with Rust-like coherence.
  - `opaque` and `erased` mirror Swift's `some`/`any`.
  - Inference is expression-local and bidirectional, with no Hindley-Milner and no backtracking.
- **Cost, visible in the implemented Std:** type-parameter explosion.

```buk
// Buk — verbatim, lib/Std.Kernel/src/kernel.buk:263-271, 274-279
func Collect[Error, D](
    change self,
    using discharge: D,
    in storage: Allocator,
): List[Self.Item] fails Error suspends
    requires D: Discharge[Self.Item], Error: From[Self.Error], Error: From[AllocError]
{
    return await CollectIntoList[Self, Error, D](change self, discharge: discharge, in: storage);
}

@move_only export struct MapIterator[I, Item, CallbackError, Error]
    requires I: Iterator
```

A `Map` adapter carries four type parameters and two `From` constraints, because typed failure composes through `From` edges and not through inference.

**Should HKT exist at all?** It is validated, but its only real consumer is Weave's contrived `Frontier[_,P]`. It was built before `f64`.

---

### 2.9 Iteration

```buk
// Buk — verbatim, language/iteration.md:27-30
for user in users { Read(user); }
for user in users.Mut() { user.Enabled = false; }
for file in take files { Consume(take file); }
await for packet in socket.Packets() { Process(packet); }
```

```buk
// Buk — verbatim, language/source-ergonomics.md:344-362 (implemented)
struct Range
{
    Current: i32;
    End: i32;

    func Next(change self): Option[i32]
    {
        if self.Current >= self.End
        {
            return .None;
        }

        let value = self.Current;
        self.Current = self.Current + 1;
        return .Some(value);
    }
}

conform Range to Iterator;   // Item / Error / relation / execution inferred
```

**Verdict:** one protocol for owned, lending, fallible and async iteration is the strongest unification in the design. Rust has four fragmented traits for these cases. The designed generators (`yields`, `yield next`, allocation-free inline frames) would be a major ergonomic win, but they are `designed-foundation-required` with zero evidence.

---

### 2.10 Metaprogramming: designed, 0–5% implemented

```buk
// Buk — verbatim (abridged), language/derivation.md:126-166
export meta func EqLike(
    input: DeriveInput,
): Declarations
{
    let target = input.Target();
    ...
    return Declarations.Of(
        quote
        {
            conform $(target.Type()) to Eq
                requires $(requirements...)
            {
                func Equals(self, other: Self): bool
                {
                    $(comparisons...)
                    return true;
                }
            }
        },
    );
}
```

```buk
// Buk — verbatim, language/metaprogramming.md:298-306 — reflection over *ownership semantics*
let contract = field.Type().Contract();

match contract.Ownership()
{
    .Copy => GenerateCopyPath(field),
    .MoveOnly => GenerateMovePath(field),
    .MustDrop => GenerateResourcePath(field),
}
```

**Verdict:** this is the best-argued subsystem in the corpus. It has:
- one typed evaluator with four authority profiles;
- hygienic quotes;
- incremental builds keyed on exact property reads;
- generated code that gets no extra privilege.

It is also scheduled **last** (Era 4). Meanwhile every error type needs hand-written `From` boilerplate, Kernel hand-writes 7× Eq/Ord, 12× `From` and 17× `TryFrom`, and `HashMap` can't have derived `Hash` keys. The ordering problem is covered in §10.

---

### 2.11 Unsafe and FFI

```buk
// Buk — verbatim, lib/Std.Sys.Files/src/windows.buk (implemented)
@callconv(.WinApi) export extern unsafe func ReadFile(handle: i64, bytes: MutPtr[u8], count: u32, read: Out[u32], overlapped: NullableMutPtr[C.Void]): i32;

export func ReadFileChunk(handle: NativeFileHandle, change buffer: MutableSpan[u8]): NativeReadResult
{
    if buffer.Count() == EmptyByteCount { return NativeReadResult { Count: EmptyByteCount, Error: NoNativeError }; }
    unsafe "the mutable span is exclusively borrowed for the synchronous Windows read"
    {
        var amount = buffer.Count();
        if amount > MaximumReadBytes { amount = MaximumReadBytes; }
        let count = Out[u32].Create();
        if ReadFile(handle.Value, buffer.AsPointer(), u32.Truncate(amount), count, NullableMutPtr[C.Void].Null()) == NativeFalse
        {
            return NativeReadResult { Count: EmptyByteCount, Error: ErrorCode(GetLastError()) };
        }
        return NativeReadResult { Count: usize.From(count.Take()), Error: NoNativeError };
    }
}
```

**Verdict:** strong and pragmatic.
- Every unsafe block needs a reason, and filler reasons such as `"trust me"` are rejected.
- Raw FFI requires permission at the build-graph level (a manifest `[unsafe] raw_ffi = "audited"` section plus a signed grant).
- `Out[T]`, `NullablePtr` and exact `C.*` types keep pointer shapes honest.
- Treaties, which carry evidence per fact, are a good idea for safe-wrapper generation (not yet built).

One real wart: the Windows HANDLE is typed `i64`, and `STD_OUTPUT_HANDLE` is spelled `4294967285` because there is no way to wrap a negative literal into `u32`.

---

### 2.12 Modules, `.bki`, and evolution

- Imports are exact; there are no wildcards.
- Visibility is private by default, then `internal`, then `export`. `sealed` and `opaque` give encapsulation.
- `.bki` is the one semantic interface. Source-free generic consumers are supported through "capsules".
- Evolution is decided by *semantic* diff, and inferred facts (effects, execution, relations, allocation) are public API.

This last point gives semver **ten or more implicit dimensions**, each of which a body edit can silently change. Rust's precedent is auto-trait leakage through `impl Trait` and `Send`/`Sync`. That is Rust's single most complained-about stability hazard, and Buk multiplies it by ten.

---

## 3. The attack: design flaws, ranked

These are ordered by damage to the stated goal, "minimum total reasoning burden".

### A1. Explicit where it's cheap, implicit where it matters: failure edges are unmarked

`change`, `take` and `await` are mandatory at every call site. The failure edge, the one that transfers control *out of the function*, is invisible. In Rift's `CompareFiles`, four calls (two `File.OpenRead`, two `ReadUpTo`) can leave the function on failure, and nothing in the text separates them from the calls that can't. The design's own answer is a tooling service that doesn't exist.

**Fix options:**
- (a) A `try` prefix on the fallible call, as in Swift and Zig. A mechanical rewrite can add it.
- (b) Keep propagation implicit, but make the IDE and `buk explain` rendering a *release gate*.

(a) is cheaper and consistent with the rest of the language.

### A2. "Colorless" leaks `await` into synchronous code

Because the one Iterator protocol is `suspends`, a synchronous `Map/Filter/Collect` needs `await`, and so do its callers (fixture above). Every generic higher-order function will do the same.

**Fix:**
- *Await elision for statically Direct selections.* When the concrete receiver's `Next` is Direct at the call site, `await` is optional. It should arguably be *forbidden*, so that it keeps meaning.
- Or split the protocol's execution ceiling at the adapter level: Direct iterators produce Direct adapters.

The execution class already exists as inferred data, so this is a *binder rule change*, not a new runtime.

### A3. Statement-only `if`, no block values, no discard statement → workaround code

The implemented code base is full of this:

```buk
// Buk — verbatim, lib/Std.Kernel/src/kernel.buk:383-390, 398-402
func CollectAddItem[T](
    change items: List[T],
    take item: T,
): bool
{
    items.AddReserved(take item);
    return true;                           // exists only so a match arm can "do something"
}
...
    return match (await I.Next(change iterator))
    {
        .None => false,
        .Some(item) => CollectAddItem[I.Item](change items, take item),
    };
```

```buk
// Buk — verbatim, dogfood/Rift/src/main.buk:122, 170
func Ignore() {}
...
    ErrorOutput.Standard.Write("rift: operational failure\n") catch { _ => Ignore(), };
```

```buk
// Buk — verbatim, dogfood/Rift/src/main.buk:153-165 — the pyramid
    return match arguments.Get(ModeArgument)
    {
        .None => Usage(),
        .Some(mode) => match arguments.GetPath(LeftArgument)
        {
            .None => Usage(),
            .Some(left) => match arguments.GetPath(RightArgument)
            {
                .None => Usage(),
                .Some(right) => RunMode(mode, left, right),
            },
        },
    };
```

```buk
// Buk — the ADMITTED `is not` form (S14) that Rift was never migrated to
if arguments.Get(ModeArgument) is not .Some(mode) { return Usage(); }
if arguments.GetPath(LeftArgument) is not .Some(left) { return Usage(); }
if arguments.GetPath(RightArgument) is not .Some(right) { return Usage(); }
return RunMode(mode, left, right);
```

```rust
// Rust
let Some(mode) = args.get(1) else { return usage() };
```

- `func Ignore() {}` appears 30 times in tests.
- The "restricted-if" readability *human study* has blocked value-producing `if` for weeks, while the design docs' own flagship examples already use it (`metaprogramming.md:130-142`).

**Fix:**
- Admit `if` as an expression.
- Allow `{}` / `()` as an empty arm.
- Allow `_ = expr;`.
- Allow block-valued match arms (a final `yield value;`, or tail expressions *only in match arms and `if` expressions*).

### A4. The boilerplate economy is backloaded

`@derive(From)` is design-cemented as a **compiler-known derive stage** (`source-ergonomics.md:480-503`), yet it sits behind general Meta (Era 4). Every error union pays about 7 lines per variant:

```buk
// Buk — verbatim, dogfood/Rift/src/main.buk:21-41 (21 lines for a 3-case error)
union RiftError
{
    File(FileError),
    Console(ConsoleError),
    Allocation(AllocError)
}

conform RiftError to From[FileError]
{
    func From(take value: FileError): RiftError { return .File(value); }
}

conform RiftError to From[ConsoleError]
{
    func From(take value: ConsoleError): RiftError { return .Console(value); }
}

conform RiftError to From[AllocError]
{
    func From(take value: AllocError): RiftError { return .Allocation(value); }
}
```

### A5. Generic arity and constraint explosion in the Std

`MapIterator[I, Item, CallbackError, Error] requires I: Iterator, Error: From[I.Error], Error: From[CallbackError]`, and `Collect[Error, D]` with `using discharge: D`. Error-type *unions* (`CallbackError ∪ I.Error`) are pushed onto users through `From` constraints. Rust avoids this by keeping errors as data (`Result` items). Buk needs either:
- error-set inference for adapters (Zig-style inferred error sets, scoped to private and generic code), or
- a standard `Either[E1,E2]` failure composition that the adapters produce automatically.

### A6. `Discharge` threading

`Discharge[T]` is principled, since a container of linear values must know how to dispose of them. But the obligation-free no-op default only covers the easy case. Every API that can *reject* ownership (Spawn, Select, Channel, fallible Add) makes the caller write a disposal path. See E20 in the source survey: every `Spawn` caller needs a `Discard` helper. There is no convenience layer for "just give it back to me as data".

### A7. Inferred public contracts in ten dimensions

This covers effects, allocation, execution, relations, crossing, NoSuspend, `no_panic`, `no_trap`, access summaries and failure eligibility. The doc even states that losing `no_panic` on a `From` is a breaking change (`failure.md:44-47`). Without a finished API-diff tool that runs in CI, this is a semver minefield. It should be a gating tool, not a later nicety.

### A8. Missing basics in the *design priority order*

- `f32`/`f64` are **design-only**: "None of these rules admits float execution" (`types.md:51-56`).
- The implemented integer set is `i32, i64, u8, u16, u32, usize`. There is no `u64` (needed for hashing, file sizes and timestamps) and no `i8`/`i16`.
- There are no character literals: Weave spells `'A'` as `const FirstNodeLetter: u16 = 65`.
- There is no number formatting or parsing. Weave prints node IDs with an 8-way `if` ladder:

```buk
// Buk — verbatim, dogfood/Weave/src/main.buk:210-220
func WriteNode(output: Output, node: usize) fails ConsoleError
{
    if node == usize.From(FirstNodeId) { output.Write("A"); return; }
    if node == usize.From(NodeB) { output.Write("B"); return; }
    if node == usize.From(NodeC) { output.Write("C"); return; }
    ...
    output.Write("H");
}
```

A language with HKT, sealed specialization, Shared/Weak, O3 qualification and a 10-atom borrow algebra *cannot print an integer or add two doubles*. §10 treats this as the central prioritization defect.

### A9. Repository policy passing as language quality

"Every numeric literal use must become a meaningful named constant, with no small-number exemption" (`AI.md`, `buk-stdlib-code-standards.md:29-45`). Weave declares 33 constants in 335 lines, and Std.Platform (Windows) declares 54. It produces:

```buk
// Buk — verbatim, dogfood/Rift/src/main.buk:13-16, dogfood/Weave/src/main.buk:9-10
const FirstComparedByte: usize = 0;
const ComparedByteStride: usize = 1;
const EmptyEntryCount: usize = 0;
const CountedEntry: usize = 1;
const NextFrontierSlot: usize = 1;
const EmptySlot: u8 = 0;
...
count = count + CountedEntry;       // i.e. count += 1
```

This *raises* reasoning burden. Named constants help for domain magic numbers (4096, 0x42), not for 0, 1 and strides.

### A10. The spec reads like a verifier checklist, and "frozen" isn't frozen

- **Overloaded terms.** "Authority" has 4 meanings, "projection" 3, "admission" 2 and "materialize" 3. The 72K-word corpus uses "owner" 477 times, "authority" 165, "discharge" 153 and "authenticated" 82.
- **Bookkeeping inside normative text.** Ticket IDs, slice numbers and dated amendments are interleaved with semantics: `iteration.md` and `generics-interfaces.md` carry 21 each.
- **Contradictions.** The advanced-design audit found 12, including:
  - value-producing `if` used in meta examples;
  - stale type-first spellings in 6 files;
  - `validated` features described as "future" in 4 docs;
  - the fact grammar not covering the facts in use;
  - Buk fenced as `rust` inside the spec.
- **The freeze was amended repeatedly.** `design-freeze.md` declares "the last broad speculative design pass". The design was then amended on 09-08, 09-14 (twice), 09-16 and 09-17.

### A11. The ambient-authority promise isn't kept by the Std

The constitution promises no ambient services, yet `File.OpenRead(path)` needs no capability, and `SystemIo.Open()` mints IO authority from nothing (`foundation-api.md:717`). The fix, `lang.explicit-platform-authority`, is designed-later. Either implement capabilities for IO, or honestly downgrade the promise. I recommend the downgrade (see §10.6).

### A12. The learnability cliff

The "Level 0 Normal Buk" subset still requires:
- Look/Change/Take plus the Copy rules;
- `fails`, `fail`, `catch`, `attempt` and `try`;
- `in:` versus `into:`;
- `use`, `defer`, `@cleanup`, `Finish` versus Abandon, and `Discharge`;
- `await` and possible-suspension rules;
- `View`/`Span`/`StringView` backing;
- `SmallList`, `OwnedArray`, `List` and `[T;N]`;
- `conform`, `requires` and `is not`.

That is more mandatory concepts than baseline Rust, which can *start* with `&`, `&mut`, `?`, `Vec` and `String`. The escalation ladder (Level 0–3, `source-ergonomics.md:540-561`) is a good idea, but Level 0 is too high.

---

## 4. Rating the **final designed language**

The design is scored as if fully implemented, on its idea and on its likely effect on working programmers.

| Dimension | Score | Why |
|---|:-:|---|
| Vision / thesis | **9/10** | Coherent and ambitious: safety, cost transparency and explainability, with no GC, no lifetimes and no exceptions. |
| Semantic rigor and safety model | **9.5/10** | Linear resources, the fallible-Take disposition law, drain-before-release cancellation, backing and generations. Best-in-class *on paper*. |
| Performance and cost transparency | **9/10** | No hidden allocation, dispatch or runtime; storage captured by owners; Direct erasure of async. |
| Expressive power | **8.5/10** | HKT, associated relations, opaque/erased, typed meta. More than a native-tools product needs. |
| Ergonomics of ordinary code | **5/10** | Statement-only `if`, `From` boilerplate until Era 4, `await` leakage, Discharge threading, generic arity. |
| Readability of *someone else's* code | **6/10** | Ownership is superb and `use` is clear; failure exits are invisible; brackets are overloaded. |
| Learnability | **3.5/10** | High mandatory-concept floor; jargon-heavy docs; many near-synonyms. |
| Syntax aesthetics | **6/10** | Clean C#-like core; PascalCase everywhere; bracket overload; long fact lists. |
| Internal consistency of the explicitness doctrine | **5/10** | Marks `change`/`take`/`await`/`unsafe "why"`, but not failure, and not IO authority (yet). |
| Specification quality | **4.5/10** | Precise sentences but a bureaucratic genre; contradictions; roadmap text inside normative docs. |
| Implementability / delivery risk | **3/10** | About 95% designed. The project estimates 55–60% implemented; I estimate 30–35% of the product (§9). Meta is at 0–5% and the runtime at 35–45% after 30 days and 168K lines of compiler. |
| "Cool factor" | **8.5/10** | Lifetime-free lending iterators, linear resources with fallible Finish, color-polymorphic execution, semantic meta. PL people will want to read it. |
| **Overall: final designed language** | **7.0/10** | A brilliant semantic engine behind a hostile, over-bureaucratized surface. Eight targeted changes (§10.6) would make it roughly an 8.5. |

The scale I used:
- **9–10:** would change how the industry builds systems software.
- **7:** a genuinely good design with fixable surface problems.
- **5:** interesting but not compelling against Rust or Zig.

Buk's *core semantics* are at 9. Its *surface and delivery* pull the overall score to 7.

**How cool is it, honestly?** Very, in four specific places:
1. The Iterator plus associated-relation trick (lending without lifetimes).
2. `Finish` versus `@cleanup` (fallible finalization, with abandonment still safe).
3. Allocator forwarding with a single destination role.
4. Drain-before-release structured cancellation.

Each of these would be worth a paper or an RFC in another language. The rest is either solid execution of known ideas (Look/Change/Take, typed failure, sealed specialization) or over-engineering ahead of need (HKT, generative domains, and ten public fact dimensions for a language with no floats yet).

---

## 5. Reality check: what implemented Buk looks like today

| Fact | Number / source |
|---|---|
| Tracked Buk source (all of it) | **7,210 lines in 41 files**. Std is about 4,900 lines per target. |
| Dogfood | **512 lines**: Rift 177, Weave 335 |
| F# compiler | **167,607 lines** (Semantics 90.9K, MIR 40.2K, LLVM backend 14.2K, …) |
| F# tests | **68,219 lines**, about 1,830 Buk programs embedded as F# strings |
| Design markdown (tracked) | **39,467 lines** |
| Ratio of compiler F# to real Buk | **≈ 23 : 1** |
| Integer types implemented | 6 (`i32 i64 u8 u16 u32 usize`); **no floats, no `u64`** |
| Std collections | `List`, `SmallList`, `OwnedArray`, `Span`, `Box` and `StringView` are **compiler builtins**. The only "map" (`StringMap`) is a linear scan over a List. |
| Formatting / parsing | none; `$"…"` interpolation has no compiler support |
| Std.Json | 89 lines: `IsBoolean`, `IsNull`, `BooleanText` |
| Std.Testing | 19 lines: `ExpectEqual(i32, i32)` and `Expect(bool)` |
| Async runtime | at most 1 worker; waiting is lock/check/unlock/yield in a loop; Channel is untested |
| Compile time | Rift **≈11.4 s**, the small iterator-collect corpus program **≈3.6 s** (`perf-dev-001-acceptance.md:49-55`) |
| Human diagnostics | `SEM103 [binding] file1:6964+6: …`: a file *number* and a *byte offset*, with no path, line, column or snippet (`src/Buk.Semantics/Diagnostics.fs:40-53`) |

**Observed directly while writing this analysis.** I ran `bukc` on isolated copies, and the repo was left clean.

1. **A new project that depends on `Std.Kernel` does not build.** It fails with 7 errors *reported inside `Std.Kernel`* ("associated type 'I.Item' cannot be normalized", "generic interface is outside the admitted named-static capability subset"). The build succeeds only after an out-of-band `bukc authority grant buk.toml Buk.Std.Kernel`, which writes a **DPAPI-signed, machine-bound** grant. Nothing in the error text mentions authority. The user-facing failure is that the tool reports your standard library as broken.
2. **`bukc build` inside an existing fixture silently rewrote the tracked `buk.lock`**, changing the profile (`o2`→`release`) and the identities. I reverted it.
3. **`await` really is forced into synchronous code.** Removing `await` from the fully Direct `Counter → Map → Filter → Collect` fixture gives:
   ```
   SEM230 [binding] file1:554+29: call to 'function#101' has Selectable execution and requires source await
   SEM230 [binding] file1:763+5: call to 'Run' has Selectable execution and requires source await
   ```
   The requirement propagates to the caller (`Run`), and the diagnostic leaks an internal id (`function#101`) instead of `Collect`.
4. **Common mistakes produce poor diagnostics.**

   | Probe | Output |
   |---|---|
   | `let value = if flag { 1 } else { 2 };` | **6 cascading syntax errors** (`SYN019 expected expression`, `SYN013 expected ';'` ×4 …). No hint to use `match` |
   | Passing an `i32` to an `i64` parameter | `SEM019 argument 1 to 'Half' has the wrong type`, with **neither type named**, followed by spurious `SEM015 unknown value 'result'` and `SEM030 function 'Main' may not return a value`. The spurious one sorts *first* |
   | Use after `take` | `SEM117 binding 'token' was retired`, followed by the same two cascades |


---

## 6. Compiler architecture assessment

### 6.1 What the pipeline actually is

```
 .buk text
   │  Parser.parseWithCancellation            hand-written recursive descent, AST + flat lexeme array
   ▼                                           (not a lossless CST; any syntax error stops semantics)
 SyntaxTree
   │  Binding.bindPackageModuleWithWork        36K lines: names, types, moves, const eval
   ▼
 Bound tree ──► Hir.lower (786 lines) ──► Hir.verify (~17K lines of HIR verifiers)
   │            HIR ≈ renamed bound tree: BoundExpressionKind and HirExpressionKind have the same 44 cases
   ▼
 MIR<'phase>  SemanticGeneric → Instantiated (monomorphize) → Specialized → Primitive → CodegenReady
   │          phantom-typed, sealed; each phase re-verified (8 full MIR verifications per package,
   │          each running a full borrow solve per function)
   ▼
 Buk.Codegen   layout / ABI / runtime / link plans (verified)
   ▼
 LLVMSharp 20.1.2, in-process  → TryVerify → (optional default<O2>) → object bytes
   ▼
 lld-link / clang via Process.Start  → .exe
```

There are **three hand-sequenced drivers**:
- `CompilerSession`, the query-memoized route used for check, explain and emit;
- `PackageCompilation`;
- `SourceFreeCompilation`.

`bukc build` uses the last two. That breaks the project's own greenfield rule, "one production owner, no parallel routes".

### 6.2 What is genuinely good

1. **Phantom-typed, sealed MIR phases** (`MirBody<'phase>` is private and has a `.fsi`). An unadmitted phase cannot be forged outside the assembly. This is excellent F#.
2. **Strongly typed IDs everywhere** (`PointId`, `LoanId`, `TypeId`… as single-case DUs).
3. **In-process LLVM through the C API**, with IR verification before emission and verified link plans.
4. **A well-built query executor**: cycles, cancellation, budgets, atomic publication, 30 tests. It is simply not *used* as intended (§6.3, C2).
5. **Budgets throughout, failing closed**: the compiler never hangs on hostile input.
6. **An NLL-class borrow checker** with two-phase Change, place sensitivity and witness spans.
7. **A centralized lang-item registry** (`Builtins.fs:185-203`) that validates each item's shape.
8. **Monomorphized generics**, HKT and generic "capsules" through `.bki`, with no dictionary passing and predictable codegen.
9. **Stackless async state machines** with frame liveness analysis, and no LLVM coroutines. That gives full control over the result.
10. **Adversarial test culture**: 2,792 cases, 306 of which build and run native executables.

### 6.3 What is wrong, ranked by damage

**C1. Most of the compiler re-checks work instead of producing it.**

| Bucket | Lines | Share |
|---|---:|---:|
| Binding / typecheck | 38.7K | 23.1% |
| `.bki` produce/consume + source-free | 20.7K | 12.4% |
| **MIR verification** | 17.0K | 10.1% |
| **HIR verification** | 16.9K | 10.1% |
| MIR production | 15.7K | 9.3% |
| LLVM backend | 14.2K | 8.5% |
| Borrow / relations | 10.1K | 6.0% |
| **`.bki` verification** | 6.4K | 3.8% |
| **HIR production** | **1.7K** | **1.0%** |

- **About 40K lines (24%) are pure re-verification.** HIR is 1.7K lines of production against 17K lines of verification of what is essentially a *copy of the bound tree*.
- **Call contracts are solved three times**: `FunctionSummaries`, `HirCallContracts` and `MirCallContracts`.
- **Sealed values are re-verified.** Three of the eight MIR verifications per package check a value that was just verified.
- **The borrow checker runs *inside the MIR verifier*** (`MirFlowVerification.fs:990`).

The last point makes user errors come out wrong. Only the exact string `"MIR061 conflicting imported boundary relation"` is routed back to a user diagnostic (`CompilerSession.fs:338-341`). Everything else, such as a lock guard live across `await`, surfaces as `infrastructure: MIR052 local #N …` with exit code 2 and no source span, and tests lock that behaviour in.

Translation validation is a great idea *at trust boundaries* such as `.bki` import. Applied at every internal phase, and re-deriving facts instead of checking certificates, it roughly doubles the cost of every feature. S14 (`is not` bindings) needed +1,687 compiler lines. This is the main structural reason the slices are slow.

**C2. The query engine is not used as one.**
- There are about 16 **whole-program** keys (`"TypecheckBody:Main"`, `"ObjectFile:Main"`).
- `Invalidate` is **never called in production**, and every session or build gets a fresh executor.
- Native builds bypass the engine and use it as a stopwatch.
- **Fingerprints are unsound.** They are `ContentHash.ofString (sprintf "%A" …)` (`MirAdmission.fs:21,136,139`, `Hir.fs:34`, `CompilerSession.fs:264,279`), and F#'s `%A` prints only the first 100 list elements. Two programs that differ in their 101st function hash identically, and the CodegenReady tamper check uses this hash.
- It is harmless only because incrementality is off. It becomes a miscompilation-class bug the day it is turned on.

**C3. `.bki` is over-engineered for what it currently delivers.**
- Producing and consuming it takes 21K lines, and verifying it another 6.4K.
- It is signed with **RSA-2048 using a key created fresh for each process** (`CompilationHost.fs:53-54`), so no `.bki` can be reused across processes.
- As a result, **every build recompiles all of Std from source**, then serializes, signs, decodes and re-verifies it, all in the same process.
  - On Rift: **11.5 s of a 14.8 s build (78%)**.
  - Rift allocates **5.9 GB of managed memory** to compile 177 lines.
- `kernel.buk` is 20 KB; its `.bki` is **1.2 MB (60×)**.

**C4. God functions.**
- `BodyBinding.prepareDefinition` is **9,164 lines**, with `bindExpressionCore` inside it at 5,180 lines and indentation up to 71 columns.
- 60 functions are 500 lines or longer, and together they hold about 46% of all code.
- This is also why the F# build does not parallelize: the harness measured no difference with `ParallelCompilation` on or off. Serial type-checking of giant files makes a Semantics body edit cost about 35–52 s.

**C5. The standard library lives inside the compiler.**
- `List`, `SmallList`, `OwnedArray`, `Box`, `Shared`, `Weak` and `Span` are builtins.
- `MirUnaryOperator` has 68 cases, and **64 are library intrinsics** (`MirListNext`, `MirSharedRetain`…). They are triplicated across Bound, HIR and MIR (67/67/68 cases), and each intrinsic touches **11–19 files**.
- One Std function, `GetDisjointMut`, is special-cased in **190 references across 37 files**.
- Intrinsics are dispatched **by source spelling before name resolution** (`BodyBinding.fs:4841-4990`). This causes a **confirmed bug**: a user `struct Cell { func Nullable(self): i32 }` called as `cell.Nullable()` fails with `SEM258 Nullable requires a non-null raw pointer`, and `IsNotNull()` fails the same way.

**C6. Diagnostics are prototype-grade.**
- Locations are `file1:6964+6`: a file *number* and a *byte offset*.
- "Wrong type" messages never state the expected or actual type.
- Errors cascade, and a failed `let` never declares its local.
- Internal IDs leak (`function#101`).
- Any syntax error aborts semantic analysis.
- There are about 551 internal `Error "MIR…"` string literals.
- For a language whose constitution promises "explainable compiler decisions", this is the widest gap between promise and product.

**C7. Performance.**
- The compiler is fully serial, with a process-wide LLVM emission lock.
- The default "baseline" profile runs **no LLVM passes**.
- Async resume is a **linear icmp chain over every block** (`LlvmFunctions.fs:246-272`), shipped unoptimized in the default profile.
- Optimized builds run the LLVM verifier after **every** pass (`VerifyEach=1`).
- The linker's stdout and stderr are each read with `ReadToEnd` one after the other, a classic pipe-deadlock pattern (`NativeBuild.fs:191-192`).

**C8. Packages are single-file.** `PRJ015 multiple source files require the Phase-4 module/package graph` (`src/Buk.Project/Project.fs:1640-1645`). A 20K-line flagship application is *impossible* today. For a "Phase 8" project this is the most surprising gap.

**C9. Layering contradicts the docs.** 17 of 20 LLVM backend files open `Buk.Mir` or `Buk.Semantics`, although the architecture doc says "backend cannot import frontend, semantic…".

### 6.4 Compiler scores

| Aspect | Score |
|---|:-:|
| Architecture *as designed* (`compiler/*.md`) | **7.5/10**: query-driven, phase-typed IR, verified boundaries, projection |
| Architecture *as built* | **4.5/10**: façade queries, three drivers, verification sprawl, Std-in-compiler |
| Code quality (F#) | **5/10**: excellent types and IDs, terrible function sizes, spelling dispatch |
| Correctness posture | **7.5/10**: adversarial tests, fail-closed budgets (but unsound fingerprints) |
| Performance (compile) | **2.5/10**: 15 s and 5.9 GB for 177 lines |
| Diagnostics / UX | **2/10** |

### 6.5 Compiler restructuring, ordered by payoff per effort

| # | Change | Why | Payoff |
|---|---|---|---|
| R1 | **A persistent, content-addressed Std artifact cache** (`.bki` + object keyed by source, toolchain and profile hash), with **stable local trust** (a per-toolchain key or a lockfile hash pin instead of an ephemeral RSA key) | 78% of build time is recompiling Std; the ~700 native tests each recompile Std | Rift 15 s → about 3–4 s; much of the native test suite's wall time |
| R2 | **Replace `%A` fingerprints** with explicit structural hashing | Unsound; blocks any real incrementality | Correctness |
| R3 | **Move the borrow check out of the verifier** into a MIR analysis that emits user diagnostics with spans; have verifiers check *certificates* (loan sets, summaries), not re-solve; **verify each sealed phase once**; run the heavy internal verifiers in a `--paranoid` / CI mode, keeping full verification at `.bki` import | Duplicate solving, infrastructure-typed user errors, per-feature cost | Compile time plus usable borrow errors plus cheaper features |
| R4 | **Collapse HIR into the bound tree**, or make HIR a genuinely lowered IR (desugared, explicit temporaries and drops) | Today it is a 44-case clone with 17K lines of re-checks | About −15K lines; one less layer to touch per feature |
| R5 | **Resolve before dispatching intrinsics.** Key them on authenticated identity, never on `.Text = "Nullable"` | Confirmed user-visible bug | Correctness |
| R6 | **One driver, fine-grained queries** (per-function typing, per-function MIR, per-function LLVM), with parallel per-function codegen using thread-local LLVM contexts | Three drivers; serial; global LLVM lock | Real incrementality; multi-core builds; the basis for an LSP |
| R7 | **Split god functions** by expression and statement kind into files with `.fsi` boundaries | 9K-line functions; F# type-checking is serial per file | Maintainability; F# build parallelism (hypothesis; measure) |
| R8 | **A diagnostics subsystem**: path:line:col, source snippet, expected/found types, poisoned-binding cascade suppression, semantics continuing after syntax errors, stable JSON | C6 | Humans, agents and LSP all need it |
| R9 | **Multi-file packages** (module graph) | C8 | Unblocks any real program |
| R10 | **Move containers to Std** (§10.4) | C5 | The compiler *shrinks* as Std grows |

---

## 7. Tooling assessment

| Tool | State |
|---|---|
| `bukc` CLI | Exists, with a surprisingly wide surface: `build`, `resolve`, `package`, `emit hir/mir/llvm/c-header`, `explain ownership/failure/storage/borrow/execution/api`, `facts …`, `ffi bindgen`, `unsafe-map`, `concurrency-map`, `numeric-policy`. **But** arguments are parsed with **50 exact array patterns that list every flag permutation** (`Program.fs:69-139`). |
| Build UX | `bukc build` **rewrites tracked `buk.lock`**. A new project needs an unexplained DPAPI-signed `authority grant` step and fails with misleading errors located inside Std. |
| Diagnostics | See C6. |
| Formatter | Designed (`roadmap/tooling-product-plan.md`), not implemented. |
| LSP | Not implemented; `services-tooling.md:159` says "not a complete LSP adapter". |
| Debug info | Designed (`compiler/debug-information.md`). |
| Package manager | Path dependencies plus a hash-pinned lockfile; no registry (fine for now). |
| Explain / API diff | Partial; the failure-site service that justifies unmarked propagation is *designed-later*. |
| Linux | A Docker lane exists; native Linux is repeatedly "not claimed". |

**Score: 2.5/10.** The *breadth* of compiler-side introspection (`explain`, `facts`, `unsafe-map`) is impressive for a 30-day-old compiler. The *basic* UX a newcomer meets first (errors, formatting, editor, first build) is missing or broken.

---

## 8. Harness and development process

### 8.1 How a slice actually runs

```
Coordinator ──dispatch prompt──► Worker (fresh worktree)
                                   │ reads ~22 mandatory docs (6,803 lines ≈ 106K tokens)
                                   ▼
                                 IMPLEMENT ◄───────────────────────────────┐
                                   │ test -Filter (rebuild ~50 s on any     │
                                   │ Semantics edit; stamp deleted by ANY   │
                                   │ tracked edit, even docs)               │
                                   ▼                                        │
                                 FREEZE identity {base, contentDigest, tree}│
                                   ▼                                        │
                                 3 REVIEWERS (read-only, cannot run tests) ─┘ BLOCKED
                                   │ all CLEAR on final identity      (S20: 28 rounds, ~85 reports)
                                   ▼
                                 TRUTH RECONCILIATION (status/*.json, roadmap, acceptance,
                                   │                   evidenceClaims, attestation hashes)
                                   ▼
                    main writer: reconcile → reviewers re-acknowledge integrated candidate
                                   ▼
                                 S3 validate -Profile stdlib-core   (~30 min; ~11 min outside tests)
                                   │ fail → fix → new identity → re-ack → S3
                                   ▼
                                 PUBLISH: re-verify receipt/TRX/hashes; origin/main == receipt base?
                                   │ no → sync → re-attest → S3 again
                                   ▼
                                 "BUK SLICE PUBLISHED" → next dispatch
```

### 8.2 Where the time goes (measured)

| Sink | Number |
|---|---|
| Clean Release build | 41–62 s (agent measurements) |
| Semantics body edit → focused test | **~52 s** median |
| Test-source edit → focused test | ~19–24 s (the 68K-line test assembly recompiles) |
| Full suite | median **16.7 min**, up from 7.9 min before 11 Sep. **The wall time is one serial xUnit class** (`RuntimeScopeNativeTests`), and one test takes **530–594 s** (`NativeCollectionTests.fs:558`) |
| S3 | **~30 min**, of which ~11 min is non-test work: `git`-unaware repository walks over an **87–92 GB `.buk/`** (105,649 folders) plus **87 GB `artifacts/`** (43,108 folders); the architecture self-test copies `src/` about 46 times |
| `truth` alone | **82.5 s** (a `git ls-files` equivalent takes 0.05 s) |
| Review | S20: 20 + 8 review rounds, ~31 h launch→publish |
| Test-run failure rate | **48%** of 3,756 recorded runs failed (trial-and-patch loop) |
| Slice cycle time | about 7 h per slice during deferred review (S05–S12) vs **about 24 h per slice under strict review (S13–S20)**; product lines per day roughly halved |

### 8.3 Process critique

1. **The process optimizes the evidence of claims, not capability per unit of time.**
   - Every slice produces receipts, attestations, review-hash acknowledgements, evidence-claim mappings and prose ledger updates.
   - `.buk/product-workers` holds **316K lines** of md/json ceremony; S19 alone left 4,001 files.
   - `project-state.json`'s `blockers` field has become a **28-entry, 14 KB prose changelog**.
   - The result is rigorous proof that a small thing is true, repeated about once a day. That is Goodhart's law applied to engineering process.
2. **Reviews don't prevent the defects they're meant to catch.** 6 of the 8 strict-era slices needed follow-up "closure" or "repair" commits *after* three clear reviews plus S3. Reviewers act as the defect *finder* ("BLOCKED" R1→final16 in S20). They cannot run code and must route every hypothesis through the writer's single build queue.
3. **Context cost.** About 106K tokens of mandatory reading per worker, and **92 roadmap files (19.4K lines)**, 21 of them reconciliation, reassessment, correction or handoff documents. The instructions contradict each other: `AI.md:10-12` says reviews are deferred, while the live policy is `strict`.
4. **The single publisher serializes everything.** Publishing requires `origin/main == receipt base`, so each publication invalidates every other candidate's 30-minute S3. Every slice edits the same hot files (`status/*.json`, `roadmap.md`), so conflicts are guaranteed.
5. **Qualification became the work.** S17–S19 and parts of S16/S20 are measurement and qualification publications. COMPILER-PERF-001 is stuck because its scorecard is all-or-nothing, so real wins (warm 5.5 → 2.9 s, test split 21.1 → 11.7 s) cannot merge.
6. **Model and dispatch churn.** Grok → Luna → Sol → Claude, with each change recorded in several documents.

**Scores:** rigor **9/10**, throughput **3/10**, autonomy support **4/10**, cost-efficiency **2.5/10**.

---

## 9. Are we going in the right direction?

**Semantic core: yes.** Look/Change/Take, relation-based borrowing, StorageReclaim versus MustDrop, `Finish` versus cleanup, typed failure, one Iterator and inferred execution are the right bets. Don't reopen them.

**Implementation strategy: partly no.** There are four strategic mistakes:
1. **Depth before breadth.** HKT, sealed specialization, Shared/Weak, O3 qualification and a ten-atom boundary algebra all exist. Floats, `u64`, formatting, a hash map, multi-file packages and readable errors do not.
2. **Std in the compiler.** Six storage types and 64 MIR intrinsics are compiler code. The compiler grows with every library feature.
3. **Verify everything, everywhere.** A quarter of the compiler re-checks the rest, and feature cost roughly doubles.
4. **Distribution before consumers.** The next queue items (D10, BKI-INFERENCE) serve third-party binary packages for an ecosystem with zero third parties.

**Process: no, it is getting worse.** Commits fell from 25–43 per day to 1–5 per day. Slice cycle time went from about 7 h to about 24 h, and the full suite from 7.9 to 16.7 min. Documentation is written about the documentation.

**Honest completion estimate.** The strategic map says "whole vision 55–60%". Given single-file packages, no floats, no formatting or parsing, no hash map, no formatter or LSP, a one-worker polling runtime, 0–5% meta and 512 lines of dogfood, I estimate **about 30–35% of the *product* vision**. The *semantic core* alone is about 75–80%.

**What would make the direction right:**
- the roadmap restructuring in §10;
- the harness program in §11;
- a hard rule that **every week ends with the flagship Buk application doing something it couldn't do the week before**.

---


---

## 10. Roadmap restructuring: priorities, missing foundations, intrinsic migration, what to postpone

### 10.1 What the current queue gets wrong

The live queue (`roadmap/roadmap.md:73-96`, as of 23 September) is:

```
BKI-CONTRACT-001 (strict publication pending)
  → D10 source-free artifact/trust/import, fresh-process qualification
  → BKI-INFERENCE-001 ordinary lending composition + opaque consumer precision
  → generic/static-opaque completion + staged const/Meta/derive
  → generators
  → native sync/Once + explicit platform authority
  → Runtime verticals (Operation/Select/Channel/Beacon)
  → OPT-GEN-002
  → named opaque storage / Pool / Clone derivation
```

Recent history, measured from git (since 10 September: 29 commits in 14 days):

| Slices | What they bought | Did it help anyone write a program? |
|---|---|---|
| S14 | `is not` early exit: +1,801 compiler lines, +1,586 test lines, ~1,100 lines of docs and bookkeeping | Yes, but Rift was never migrated to use it |
| S15 | Represented enums, bit operations, flags | Partly; Std still tests bits with `/` and `%` (source survey, E17) |
| S16 | Ranges and slicing | Yes |
| S17, S18, S19 | LLVM O2 closure, **baseline and O2 measurement qualification**, **O3 and size qualification** | **No.** Four publications spent optimizing and measuring a 512-line dogfood that cannot print an integer |
| S20 | Sealed and opaque aggregates | Marginal (encapsulation polish) |

The next three queue items (BKI-CONTRACT → D10 → BKI-INFERENCE) serve **third-party source-free binary distribution with signer trust and opaque-consumer lending precision**. That feature matters for an ecosystem that has **zero external consumers**.

The following are **absent from the queue:**
- **Multi-file packages.** Every package is one `.buk` file (`PRJ015`, `Project.fs:1640-1645`), which makes a 20K-line flagship impossible.
- Floats; `u64`, `i8`, `i16`.
- Character literals.
- Number formatting and parsing; `$"…"` interpolation.
- A hash map; string operations; common iterator terminals (Fold, Sum, Count).
- A real test framework.
- Human-readable diagnostics.
- A formatter; a Linux native lane.
- The compiler-known `@derive` stage, which is already design-cemented.
- An Arena allocator. Arena is a headline storage family in the design and is **not implemented** (`src/` mentions it only in `Buk.Mir/Relations.fs`).

**Diagnosis:** the roadmap is ordered by *semantic dependency depth* ("finish the precision of what exists"). It should be ordered by *capability to write programs* ("what does the next real program need"). The strategic map says the right thing (`strategic-finishing-map.md:269-276`: "the already-built semantic power becomes fast, predictable and nearly invisible in ordinary native software development"), but the live queue doesn't follow it.

### 10.2 Re-ordering principles

1. **Ordinary-program completeness beats precision.** A slice that lets the flagship program do something new outranks a slice that makes an existing proof tighter. Correctness bugs are the exception.
2. **Pull high fan-out foundations first.** Scalars, text, hashing, derive, diagnostics and the test corpus each unblock dozens of later items.
3. **Consumer-first, the same week.** Every feature slice must land at least one real use in the flagship application in the same publication. The `is not` form went unused in Rift and Std, and that must not recur.
4. **Freeze precision lanes.** BKI inference precision, opaque/lending composition, borrow-finish breadth, HKT and specialization take bug fixes only, until the flagship hits a wall that needs them.
5. **Shrink the compiler's semantic surface.** New library capability is written in Buk. The compiler adds a primitive only when it is genuinely irreducible (see §10.4).
6. **Qualification is CI output, not a slice.** Measurement, profile qualification and "closure evidence" should be automated dashboards, not publications with their own reviews.
7. **Decide language-design questions by owner fiat within a week, not by human-study gates** (restricted-if has been gated since 09-14).

### 10.3 Missing foundations and their dependents

```
 MODULES-001 (multi-file packages) ──────────────────────────────────► FLAGSHIP (prerequisite)
 DIAG-001 (path:line:col, expected/found, no cascades) ───────────────► everything humans/agents touch
                         ┌────────────────────────────────────────────────────────────┐
 SCALAR-001 ───────────► │ u64/i8/i16/isize (+i128/u128), char & byte literals, Rune │
 FLOAT-001  ───────────► │ f32/f64 arithmetic, compare, literals, checked conversions │
                         └───────┬───────────────────────┬──────────────────────┬─────┘
                                 │                       │                      │
                     HASH-001 (64-bit Hasher)   TEXT-001 (Format sink,     PARSE-001 (int/float
                                 │               int/bool→text, $"…")       from text)
                                 ▼                       │                      │
 RAWSTORAGE-001 ──► HASHMAP-001/HashSet ◄── DERIVE-001 (Eq/Hash/Ord/From)       │
        │                        │                       │                      │
        ├──► ARENA-001           ▼                       ▼                      ▼
        ├──► Deque, BTree   JSON (objects) ◄──────── TEST-001 (@test, messages) ◄┘
        └──► migrate Box/OwnedArray/List/Shared/Weak (parity-gated)
                                 │
 SYNTAX-ERGO-001 (if-expr, block arms, `_ =`)  ─┐   EXEC-ERGO-001 (await elision for Direct)
 DIAG-001 (path:line:col + snippet + JSON)     ─┼─► FLAGSHIP (5K → 20K lines of real Buk)
 LIT-001 (file-based .buk test corpus)         ─┘
```

Why each item is foundational:

| Foundation | Unblocks | Cost if delayed |
|---|---|---|
| **Multi-file packages** | Any program over a few hundred lines; the flagship; realistic Std layout | A 20K-line dogfood is impossible; Std files grow into monoliths (`runtime.buk` is 1,241 lines) |
| `u64` | 64-bit hashing, file sizes, timestamps, HANDLEs (typed `i64` today), atomics (Std adds `usize::MAX` to decrement, E17) | Every hash-based structure is built on `HashState` = opaque **i32** |
| `f32`/`f64` | JSON numbers, durations, statistics, any "data-processing tool", which is the stated product focus (`constitution.md:12`) | The product focus is unreachable |
| Formatting / `$"…"` | Program output, test messages, diagnostics from Buk programs, logging | Weave's 8-way `if` ladder to print a node id |
| Compiler-known derive | `From` boilerplate (21 lines per 3-case error), `Eq`/`Hash` keys for HashMap, later JSON | Boilerplate grows with every program; Kernel hand-writes 36 conformance blocks |
| `if` expressions and block-valued arms | All new code | Every line written before the change must be migrated later. The migration cost grows with code volume, so decide *now* |
| RawStorage | Every container except the six compiler builtins | Each new container either grows the compiler or becomes an O(n) hack (`StringMap`) |
| Readable diagnostics | Humans, agents, LSP, `explain` | Every agent iteration spends tokens decoding `file1:6964+6` |
| File-based test corpus | Test authoring without rebuilding a 68K-line F# test assembly | Slower slices forever |

### 10.4 Intrinsic → Std migration plan

`status/compiler-primitives.json` classifies the `storage-types` family as **irreducible** with `removalTrigger: None`, but its own rationale reads: *"The current bootstrap compiler owns exact storage … semantics that ordinary Buk **cannot yet** fully define."* "Cannot yet" is the project's own definition of **bootstrap-temporary**, so the family is misclassified.

Rust implements `Box`, `Vec`, `Rc`/`Arc`/`Weak` and `HashMap` as library code over one allocation interface, raw pointers and `MaybeUninit`. Buk can do the same while keeping its doctrine intact. The key is to introduce exactly **one** compiler-owned reclaim point and compose everything else from it.

**The one new primitive:** `RawStorage[T]` (the name is illustrative). It is a captured-allocator, capacity-sized, **uninitialized** allocation.
- Its compiler-owned `StorageReclaim` frees only the backing. It never touches elements, which already matches `ownership.md:29-34`.
- Unsafe element operations with reasons (`WriteAt`, `ReadAt`, `TakeAt`, `AsSpan(prefix)`) carry relation facts `[relation result = .SharedUntilChange(self)]`.
- The existing `Uninit[T]` FFI identity and partial-initialization law become the element-state vocabulary.

| Current builtin | Decision | When | Prerequisites and notes |
|---|---|---|---|
| `i32 i64 u8 u16 u32 usize bool Unit` (+ new `u64 i8 i16 isize f32 f64 Rune`) | **Keep intrinsic** | — | Truly irreducible |
| `[T; N]` | **Keep** | — | A structural type |
| `View` / `MutView` | **Keep** | — | Place authentication is compiler-owned by design |
| `Span` / `MutableSpan` | **Keep for now** | Revisit in Era 4 | Could become Std `view struct`s over pointer and length once view-struct relation facts are complete. There is no benefit in moving them now |
| `StringView` | **Keep the type** (it is the literal type); **move its methods to Std** | Methods now | Std already implements `TextEquals` and similar as free functions. Make them methods |
| `Allocator` (protocol identity) | **Keep the identity**. Move the `System` implementation to Std over OS FFI (`HeapAlloc`/`malloc`) | Era 1B | RawStorage; clarify `System` as the process-root value handed to `Main` |
| **Arena** (not implemented) | **Write it in Buk** as a Std allocator, never as a builtin | Era 1B | RawStorage plus the existing generation relation atoms |
| `AllocError` | **Move to `Std.Memory` as an authenticated Std type**, following the `Option`/`Result` pattern | Now (small) | The authenticated-identity pattern already exists (`semantic-support-types`) |
| `Box[T]` | **Migrate to Std** over RawStorage with capacity 1 | Era 1B, after HashMap proves RawStorage | Parity suite: all existing Box tests pass unchanged; IR diff at O2 |
| `OwnedArray[T]` | **Migrate to Std** | Era 1B | Partial-initialization obligations expressed with `Uninit` in Buk |
| `List[T]` | **Migrate to Std last** among the heap types | Era 1C | The hottest type. Needs a performance-parity gate at baseline and O2 (bounds-check elision, `AddReserved`), exact reproduction of the `AsSpan`/invalidation relations, and a differential run of the whole suite on old and new. Then delete the builtin (greenfield law) |
| `SmallList` / `SmallListIterator` | **Migrate** once inline `[Uninit[T]; N]` exists | Era 2 | Needs inline uninitialized arrays |
| `Shared` / `Weak` | **Migrate to Std** over RawStorage plus `Atomic` | Era 2 | Keep `Atomic` intrinsic; the control block becomes Buk code |
| `Atomic` + ordering enums | **Keep** | — | Irreducible hardware semantics |
| `Iterator`/`From`/`TryFrom`/`Eq`/`Hash`/`Ord`/`Discharge`/`Option`/`Result`/`Never` | **Keep the "authenticated Std identity" pattern** | — | Already Std-declared; the compiler knows only identities. This is the right pattern and should be the template for everything above |
| `HashState` (opaque i32) | **Replace** with a Std 64-bit `Hasher` interface plus a default hasher written in Buk (SipHash-1-3 or wyhash) | Era 1A | `u64` |
| Trusted runtime bridges (mutex/rwlock acquire and release, scope spawn) | **Delete** as planned | Era 3 | Waiter queues |
| `Std.Thread` Spawn/Join (`@trusted`, bodyless) | **Keep** until the Runtime era | Era 3 | — |

**Why not migrate `List` right now?**
- It is the most performance- and relation-sensitive type, and 2,787 tests depend on its exact semantics.
- It is better to prove RawStorage on *new* containers first (HashMap, Arena, Deque), where there is nothing to regress, and then migrate the old builtins behind a parity harness.
- The payoff is lasting: every future container becomes Buk code, and the ~15 storage-type special cases spread across Binding, HIR, MIR, projection and LLVM shrink toward one primitive.

**Why this matters for the compiler:** each builtin is special-cased in every phase and every verifier. §6 C5 has the numbers:
- 64 of 68 MIR unary operators are library intrinsics, triplicated across Bound, HIR and MIR;
- each intrinsic touches 11–19 files;
- `GetDisjointMut` alone has 190 special-case references in 37 files;
- spelling-based dispatch already hijacks user methods named `Nullable` and `IsNotNull`. Moving containers out is the only structural lever that makes the compiler *smaller* as the language grows.

### 10.5 Postpone, freeze or cut

| Item | Current position | Proposed | Reason |
|---|---|---|---|
| **D10** fresh-process source-free distribution and signer trust | Next after BKI-CONTRACT | **Postpone** to just before the first external release (end of Era 2) | No external consumers exist. Same-process source-deleted tests keep the semantics honest meanwhile |
| **BKI-INFERENCE-001** lending composition and opaque precision | After D10 | **Split.** Pull the *failure-site / contract explanation service* forward into Era 1, because it compensates for invisible failure edges (A1). **Freeze** the lending/opaque precision work until the flagship needs it | Precision without a consumer |
| **BKI-CONTRACT-001** | Integrated, publication pending | **Publish as-is, stop expanding** | Sunk cost; don't widen scope |
| OPT-GEN-002…008, LTO/PGO, SIMD, parallel | Later | **Era 4**, gated on named workloads from the flagship | Already mostly right; enforce it |
| Further "qualification" slices (S17–S19 style) | Recurring | **Stop.** Replace with an automated nightly measurement job that writes a JSON dashboard | Measurement is CI, not product |
| Restricted-if human readability study | Blocking since 09-14 | **Cancel.** The owner decides: admit `if` expressions | See A3 |
| HKT / specialization / generative domains / open sums | Validated or deferred | **Freeze.** No new breadth. Stop using Weave as an HKT showcase | No real consumer |
| CORE-NAMED-OPAQUE-001, Pool/Handle, Clone-backing derive gate | "At their consumers" | **Era 4**, unless the flagship needs them | — |
| Explicit platform authority (ambient-free IO) | Before OS/Runtime IO extension | **Postpone indefinitely** and **amend the constitution** to say "no *hidden* ambient services; OS IO is reachable from Std". Or implement it as a lint-level capability later | A11: the promise is currently false, and enforcing it now would stall Std IO |
| **Generators** (CORE-GENERATOR-001) | After static opaque results | **Move to Era 2**, ahead of Meta | Custom iterators are the second most common boilerplate after error `From`s. Generators need no Meta |
| General Meta / CTFE | Era 4 | **Keep in Era 4**, but carve compiler-known derives out of it now (DERIVE-001) | The derive stage is design-cemented (`source-ergonomics.md:480-503`); user meta can re-implement those derives later and delete the compiler ones |
| Advanced concurrency breadth (multi-worker, Select-N, Supervisor) | Mid-queue | **Era 3, flagship-driven** | 1-worker runtime plus OS threads is enough for native tools |
| **Linux native lane** | Repeatedly "not claimed" | **Pull into Era 1** as a CI lane (a Docker file already exists at `tools/docker/linux-x64.Dockerfile`) | Portability claims and future epoll/io_uring work depend on it |
| CLion/LSP product plan | Designed | **Era 2**: formatter first, then minimal LSP (diagnostics, go-to-definition, hover types) | Needs DIAG-001 first |

### 10.6 Language-design decisions the owner should make this week

These are cheap to decide and get more expensive with every line of Buk written.

| # | Decision | Recommendation |
|---|---|---|
| D1 | Failure edges are invisible (A1) | Adopt a **`try` prefix on fallible calls in Normal Buk**, keeping the implicit `From` conversion. Alternatively, make failure-site rendering a *release gate*. Consistency with `change`/`take`/`await` argues for `try` |
| D2 | `await` leaks into sync code (A2) | **Await elision**: when the selected callee's execution is statically Direct at the call site, `await` is not written (reject it as redundant, mirroring the rule against redundant `suspends`) |
| D3 | Statement-only `if` (A3) | Admit **`if` expressions**, **block-valued match arms** (`=> { …; yield value; }` or tail-in-arm), **`_ = expr;`**, and **empty `{}` arms**. Delete the human-study gate |
| D4 | Derives wait for Meta (A4) | Pull forward **compiler-known `@derive(From, Eq, Hash, Ord)`**, with `Clone` after the backing rule and `Format`/`Debug` after TEXT-001 |
| D5 | The literal policy (A9) | Exempt `0`, `1`, `-1`, `2`, local array sizes and obvious strides. Keep the rule for domain constants. Make the report a warning, not a strict gate |
| D6 | Adapter error composition (A5) | **Inferred error sets for private and generic adapter bodies** (Zig-style), or a standard `Either[E1,E2]` failure produced automatically when two error types meet in an adapter. Removes the `Error: From[…]` constraint pairs |
| D7 | `Main` can't fail | Allow `Main(): i32 fails E` (or `Main() fails E`) with a standard mapping: print the error through `Format`, exit 1. Removes `catch { _ => … }` from every program |
| D8 | The spec as bookkeeping (A10) | Split `language/` into **normative spec (no ticket IDs, no dates, no evidence talk)** and **rationale/history**. Add a glossary with one meaning per term. Add a CI doc-lint that parses every ```` ```buk ```` block through the real parser (already listed as a formatter-lane item; make it a gate) |

### 10.7 The proposed queue

**Lane H: harness and throughput** (parallel, starts immediately; details in §11)

Tier 0 in week 1 (`git ls-files` walks, artifact GC, stamp fix, lock and grant UX, partial perf wins); Tier 1 over weeks 1–4 (suite rebalancing, the shared Std cache, the `.buk` corpus, `-Affected`, ledger generation, `CONTEXT.md`, fuzzing); Tier 2 policy changes in week 3 (risk-tiered and executable reviews, a merge queue, parallel lanes).

**Lane C: compiler restructuring** (parallel with Era 1, one item per slice; §6.5)

| Order | Item | Reason for this position |
|---|---|---|
| C-1 | R2 fingerprints + R5 resolve-before-intrinsic | Correctness bugs; small |
| C-2 | **DIAG-001** (R8): path:line:col, snippets, expected/found types, cascade suppression, semantics after syntax errors, borrow errors routed to user diagnostics | Every later slice and every agent iteration benefits |
| C-3 | **MODULES-001** (R9): multi-file packages and a module graph | Flagship prerequisite |
| C-4 | R1 persistent Std artifact cache with stable local trust | Build 15 s → about 3 s; the native test suite speeds up too |
| C-5 | R3 borrow check out of the verifier; verify each phase once; paranoid mode | Cuts feature cost before Era 1B adds the collection work |
| C-6 | R4 collapse HIR into the bound tree (or make it a real lowering) | About −15K lines |
| C-7 | R6 one driver with per-function queries and parallel codegen | Real incrementality; basis for the LSP |
| C-8 | R7 split god functions along the seams exposed by C-5 and C-6 | Do it after the structure changes, not before |

**Era 1A: "numbers and text"** (about weeks 1–3)

| # | Slice | Depends on | Consumer in the flagship |
|---|---|---|---|
| 1 | Publish **BKI-CONTRACT-001** as-is | — | — |
| 1b | **MODULES-001** and **DIAG-001** (Lane C, C-2/C-3) | — | Flagship skeleton; every error message |
| 2 | **SCALAR-001**: `u64 i8 i16 isize` (+`i128 u128`), From/TryFrom/Truncate tables, `b'A'` and Rune literals, negative-literal wrapping | — | Byte and char handling |
| 3 | **SYNTAX-ERGO-001**: D3 + D7, then migrate Rift, Weave and Std (including `is not`) | owner decision | All code |
| 4 | **DERIVE-001**: compiler-known `From/Eq/Hash/Ord`; delete Kernel boilerplate where possible | — | Error unions |
| 5 | **FLOAT-001**: `f32/f64` arithmetic, compare, literals, checked conversions | SCALAR-001 | Statistics and durations |
| 6 | **TEXT-001**: `Format` sink interface (noalloc), int/bool→text, `Output` writes, typed `$"…"` lowering to sink writes | SCALAR-001 | Every print |
| 7 | **PARSE-001**: integer parsing; float parse and format written in Buk (Ryu / Eisel-Lemire) | FLOAT-001, TEXT-001 | Arguments and config |
| 8 | **EXEC-ERGO-001**: D2 await elision | owner decision | Iterator code |

**Era 1B: "collections"** (about weeks 3–6)

| # | Slice | Depends on |
|---|---|---|
| 9 | **RAWSTORAGE-001**: the one new primitive (§10.4) | — |
| 10 | **HASH-001**: 64-bit `Hasher` in Buk; retire the i32 `HashState` | SCALAR-001 |
| 11 | **HASHMAP-001**: HashMap/HashSet in Buk (Swiss or Robin-Hood), with `Rejected`/`Discharge`; delete `StringMap` | 9, 10, DERIVE-001 |
| 12 | **ARENA-001**: Arena allocator in Buk (reset/generations using the existing relation atoms) | 9 |
| 13 | **STRING-001**: find, split, lines, trim, UTF-8 iteration, `Rune`; StringView methods | TEXT-001 |
| 14 | **ITER-ADAPT-001**: Fold, Sum, Count, Any, All, Enumerate, Zip, Take, Skip, Chain; sort for spans | EXEC-ERGO-001 |
| 15 | **TEST-001**: `@test` discovery, `bukc test`, assertion messages | TEXT-001, LIT-001 |
| 16 | **MIGRATE-HEAP-001**: Box, then OwnedArray, then List to Std, each parity-gated, then delete the builtins | 9, 11 proven |

**Era 1C: the flagship** (continuous from week 2)

Pick one **real** tool that exercises IO, text, collections, errors and some concurrency. Candidates:
- `bgrep`, a ripgrep-lite;
- a `jq`-lite JSON query tool;
- a build-log / CSV analyzer (fits "data-processing tools").

Targets: about **5K lines by week 6** and **20K by the end of Era 2** (the strategic map already asks for 20K–50K; start it now instead of "before Meta"). Every Era-1 slice must ship with a flagship use.

**Era 2: "product core"** (about weeks 6–12)
- Formatter.
- Failure-site / contract `explain` JSON service (D1 support).
- Minimal LSP.
- COMPILER-PERF-001: warm compiler daemon, incremental builds.
- JSON parse and serialize (hand-written first; typed via derive later).
- Process, Environment and Path completion.
- Generators (CORE-GENERATOR-001).
- Linux parity.
- **D10** distribution, just before a first public preview.

**Era 3: runtime and concurrency.** Waiter queues, multi-worker runtime, Operation/Select/Channel, retire the trusted bridges, Beacon. Driven by the flagship's needs.

**Era 4: advanced power.** General Meta/CTFE (re-implementing DERIVE-001 in user meta, then deleting the compiler derives), Smart FFI, named opaque, Pool, open sums, OPT-GEN-002+, SIMD, LTO/PGO, and Span/View migration if still worthwhile.

**What this buys.** After about 6 weeks Buk can write, test and print the output of a real data-processing tool. The present course (D10 → BKI-INFERENCE → Meta staging) reaches that point after Era 4.


---

## 11. Harness, dev cycle and autonomy: improvements with expected speedups

### Tier 0: hours of work, immediate payoff

| # | Change | Evidence | Expected gain |
|---|---|---|---|
| H0.1 | Enumerate with **`git ls-files`** in `truth`, `stale-contracts` and the doc-link checks (`buk.ps1:213-220, 373-375, 409-424`) | truth 82.5 s versus 0.05 s | about −5 min per S3; −80 s per `truth`/`check` |
| H0.2 | **Artifact garbage collection**: delete a test's artifact folder on pass, keep the last N failures, cap `.buk/test-artifacts` and `artifacts/tests`; add a `buk clean` | about 180 GB across roughly 149K folders | Faster filesystem walks, IDE indexing, `rg`/`find` (my own `find` timed out at 120 s) |
| H0.3 | **Don't delete the build stamp on non-build edits** (`buk.ps1:708-713`). Make `build` and S0 incremental; do the full Rebuild only in S3 | Random 60–140 s penalties | S0 about 2.5 min → about 15 s |
| H0.4 | **Stop `bukc build` from mutating tracked locks** (add an `--update-lock` flag). **Name the missing authority grant in the error** | Observed | Removes a newcomer trap |
| H0.5 | Allow **partial wins** in COMPILER-PERF-001 | warm 5.5 → 2.9 s, test split 21.1 → 11.7 s stuck behind an all-or-nothing scorecard | Merge now |

### Tier 1: days of work

| # | Change | Evidence | Expected gain |
|---|---|---|---|
| H1.1 | **Rebalance the suite**: split `RuntimeScopeNativeTests`, turn the 530 s nested-build test into parallel cases, raise threads to 12–16 on a 16-thread / 62 GB host | One class sets the 1,053 s wall time; 5,580 s total CPU | Full suite about 17 → 8–10 min |
| H1.2 | **Content-addressed Std cache shared by all native tests** (R1) | Every native test recompiles Std | Very large; likely halves the native-test wall time |
| H1.3 | **File-based `.buk` test corpus** (lit / rustc-UI style): `tests/corpus/**/*.buk` with `// expect: SEM019 @ 12:5 "expected i64, found i32"`, `// run: exit 42`, `// stdout: …`, discovered at runtime with an `-Accept` golden diff | 68K lines of F# inline strings; adding a test recompiles the test assembly (~20 s) | Adding a test takes about 3 s; agents write Buk instead of F#; the corpus seeds fuzzing |
| H1.4 | **`test -Affected`**: map compiler implementation groups (already in `compiler-architecture.json`) to test traits, then record a per-test owner-coverage map on full runs | 56 manual solo runs of one fixture; 7–10 min checkpoint sweeps | Checkpoints about 1–3 min |
| H1.5 | **Split `Buk.Tests`** into 6–8 projects and build independent projects in one parallel MSBuild call | Test assembly 13.5–16.7 s serial | Test edit about 20 s → about 5–7 s |
| H1.6 | **Slim S3**: run doc, truth, architecture and numeric-policy checks *concurrently* with the suite; cache the architecture self-test keyed on `tools/*.ps1` hashes; fix the MIR test-name ambiguity; cache numeric-policy per `lib/` hash | about 11 min of non-test S3 | Together with H0.1 and H1.1: S3 about 30 → 10–12 min |
| H1.7 | **Generate the ledgers**: `[<Evidence("lang.x","implemented")>]` test attributes, then status JSON built from the S3 TRX; history and blockers built from git and receipts, not prose | 19 of 25 commits touch `status/`; 14 KB prose blockers; hand-mapped evidence claims | −30–60 min per slice; no hot-file conflicts between worktrees |
| H1.8 | **Compact generated `CONTEXT.md`** (≤300 lines): current slice, policy, commands, owners; move dated history to `roadmap/history/`; lint prose against `agent-workflow-profiles.json` | 106K tokens mandatory; contradictions | About −90K tokens per worker; fewer policy misreads |
| H1.9 | **Mutation fuzzing** of admitted HIR, MIR and `.bki` from valid seeds, plus O0-vs-O2 **differential execution** of the corpus | S20 blockers were forged-fact and authority bypasses; fuzzing is mandated by `testing-strategy.md:185-186` but absent | Finds verifier holes before review, so fewer rounds |

### Tier 2: policy and structure (the biggest levers for autonomy)

| # | Change | Why |
|---|---|---|
| H2.1 | **Risk-tiered review.** *Tier A* (docs, test-only, harness performance): 1 reviewer. *Tier B* (Std source, compiler bug fixes): 1 reviewer plus a mandatory mid-slice adversarial pre-review. *Tier C* (new semantics, ABI, `.bki`, unsafe): 3 reviewers. After round 2, only the owner of a finding re-checks the fix | S20: 28 rounds; about 24 h per slice. Estimate −30–50% cycle time |
| H2.2 | **Executable reviews.** Reviewers get a read-only worktree copy and may run focused tests and the fuzzer; findings must come with a failing corpus test | Removes the writer's build queue as the review bottleneck; turns opinions into regressions |
| H2.3 | **A merge queue instead of `origin/main == receipt base`.** A reviewed candidate touching disjoint paths may rebase onto a new base with affected tests plus a batched S3 (for example, nightly), without re-attestation | Stops each publication invalidating every other candidate |
| H2.4 | **Parallel lanes with path-disjoint ownership**: Lane C (compiler), Lane S (Std Buk source, which mostly needs no compiler rebuild once the corpus exists), Lane H (harness), Lane F (flagship dogfood) | Std-in-Buk work (§10.4) is naturally parallel to compiler work |
| H2.5 | **Definition of done = executable plus consumed.** A slice closes when its corpus tests pass *and* the flagship uses the feature. Drop acceptance prose, hand evidence maps and attestation JSON for Tier A/B | Converts ceremony into product |
| H2.6 | **An owner decision log with defaults.** Every design question gets an entry with a proposed default that takes effect after 24–48 h without objection | Removes the multi-week "evidence-gated" stalls (restricted-if since 09-14) |
| H2.7 | **Time boxes and auto-split.** A slice that isn't clear after 2 review rounds or 12 h is split, and the done part publishes | S20: 28 rounds |
| H2.8 | **A nightly bot**: full suite, fuzzing, differential O0/O2, measurement dashboard, Linux lane, artifact GC. Results feed the ledgers automatically | Replaces "qualification slices" |

**Combined expected effect (estimates):**

| Measure | Now | Target |
|---|---|---|
| Edit→test loop | about 52 s | about 20 s (R1 plus H0.3, H1.5, and reference-assembly stability via `.fsi`) |
| Adding a test | about 20 s | about 3 s |
| S3 | about 30 min | about 10–12 min |
| Slice cycle | about 24 h | **about 6–8 h** |
| Weekly throughput | — | about 3–4× current, with rigor unchanged where it matters (Tier C) |

---

## 12. The next 30 days

| Week | Harness | Compiler / language | Std / dogfood |
|---|---|---|---|
| 1 | H0.1–H0.5, H1.1, H1.8; start H1.3 (corpus) | Publish BKI-CONTRACT-001 as-is. **Owner decides D1–D8** (§10.6). R2 (fingerprints), R5 (spelling dispatch bug). DIAG-001: line/col, snippets, expected/found, cascade suppression | Choose the flagship; migrate Rift to `is not`; relax the literal policy |
| 2 | H1.2 / R1 (Std cache), H1.4, H1.7 | **MODULES-001** (multi-file packages), SCALAR-001 (`u64 i8 i16 isize`, char/byte literals) | Flagship skeleton (multi-file) |
| 3 | H1.5, H1.6, H2.1–H2.3 policy change | SYNTAX-ERGO-001 (`if` expressions, block arms, `_ =`, fallible `Main`), DERIVE-001 (`From/Eq/Hash/Ord`) | Delete the `From` boilerplate in Std and dogfood |
| 4 | H1.9 (fuzzing), nightly bot (H2.8) | FLOAT-001, TEXT-001 (`Format` + `$"…"`), EXEC-ERGO-001 (await elision) | Flagship prints real output; RAWSTORAGE-001 design review |

**The test at day 30:** a multi-file Buk program of at least 1,500 lines. It reads a file, parses numbers including floats, aggregates them (a HashMap arrives in week 5–6), prints formatted results, and fails with a readable diagnostic when wrong. It should build in under 5 s, with no hand-written `From` blocks, no `Ignore()` helpers, no `await` in synchronous code, and no `const One = 1`.

---

## Appendix: evidence index

### Repository measurements

| Item | Value | Source |
|---|---|---|
| F# compiler | 167,607 lines in 8 projects (Semantics 90,884; Mir 40,232; Backend.Llvm 14,199; Compiler 9,509; Codegen 6,105; SourceSyntax 3,664; Project 2,008; Base 1,006) | `wc` over `src/**/*.fs(i)` |
| F# tests | 68,219 lines; 1,407 Fact/Theory attributes; about 2,792 cases; 306 native | `tests/Buk.Tests`; latest TRX |
| Tracked Buk | 7,210 lines in 41 files (Std about 6.5K; Rift 177; Weave 335; fixtures 195) | `git ls-files '*.buk'` |
| Tracked Markdown | 39,467 lines; `roadmap/` has 92 files and 19.4K lines | `git ls-files` |
| Ignored artifacts | `.buk/` 92 GB (105,649 test-artifact folders); `artifacts/` 87 GB (43,108 folders) | `du`, `ls` |
| Commits per day | 25–43 (26 Aug–9 Sep peaks) → 1–5 (10–23 Sep) | `git log` |
| Insertions in 10–23 Sep | compiler +40.2K / −7.6K; tests +59.8K / −40.1K; Buk +2.9K; Markdown +9.7K | `git log --numstat` |
| S14 (`is not`) cost | compiler +1,687/−579; tests +1,309; docs and bookkeeping +1,083 | `git show --numstat 384b77f` |
| Capability ledgers | Language: 21 validated, 7 implemented, 2 active, 12 designed. Std: 6 validated, 2 active, 9 designed | `status/*-capabilities.json` |
| Implemented scalars | `i32 i64 u8 u16 u32 usize bool Unit`; no floats, no `u64` | `status/compiler-primitives.json`, `types.md:43-56` |
| Storage builtins | StringView, Allocator, AllocError, Box, View, MutView, Span, MutableSpan, List, SmallList, SmallListIterator, OwnedArray, Shared, Weak, Atomic, all marked "irreducible" | `status/compiler-primitives.json` |
| Build and compile times | Rift about 11.4–17.2 s; iterator corpus about 3.6 s; Semantics edit loop about 52 s; S3 about 30 min; full suite median 16.7 min | `perf-dev-001-acceptance.md`, `compiler-rebuild-performance-plan.md`, receipts, agent measurements |

### Live experiments

All were run on isolated copies under ignored paths, and all were removed afterwards.

| Experiment | Result |
|---|---|
| A new project depending on `Std.Kernel`, plain `bukc build` | 7 errors reported *inside* Std.Kernel (SEM103, SEM108). It builds after `bukc authority grant … Buk.Std.Kernel` (DPAPI-signed) |
| `bukc build` inside a fixture | Rewrote the tracked `buk.lock` (`o2`→`release`, new identities); reverted |
| Remove `await` from the Direct Map/Filter/Collect fixture | `SEM230 call to 'function#101' has Selectable execution and requires source await`, and the same error for the caller `Run` |
| `let value = if flag { 1 } else { 2 };` | 6 cascading SYN errors, with no hint |
| Pass an `i32` to an `i64` parameter | `SEM019 … has the wrong type` with no types named, plus 2 spurious cascades sorted first |
| Use after `take` | `SEM117 binding 'token' was retired` plus 2 cascades |
| User method named `Nullable` / `IsNotNull` (compiler audit) | Hijacked by spelling-based intrinsic dispatch (`SEM258`) |

### Not verified

- What share of compile time the verifiers take.
- The CPU cost of the `%A` fingerprints.
- Whether splitting the god functions actually parallelizes F# type checking. This is a hypothesis; measure it first.
- The review-policy speedup estimates. They are extrapolated from S05–S20 timing, which is confounded by slice size.
