# Std rewrite source profile (staged)

**Status:** ratified with the [Std rewrite plan](stdlib-rewrite-plan.md)
(decision SR26, ratified by the owner on 15 October 2026). This is staged text, not yet a standard. It is moved
verbatim into a "Std rewrite source profile" section of the
[Std code standards](../development/buk-stdlib-code-standards.md) by
[STD-REWRITE-OWNERS-001](slices/STD-REWRITE-OWNERS-001.md), the first slice of
the plan, and binds from then on (coordinator ruling BP-R67, 15 October 2026:
the code standards are not docs-profile paths, so the cementing slice stages
the text here). In the text below, "the sections above" means the sections of
the Std code standards that precede it there.

This profile applies to every `.buk` file that a Std rewrite slice writes or
changes, and to every later Std change. It sharpens the sections above; it
does not relax them.
- Each sprint's reviewers apply it line by line within their surface.
- Each violation is a finding. The writer either fixes it or records the
  concrete semantic reason the rule does not apply.
- "The compiler made me" is not a reason. Repair the owner instead.
- Size numbers below are review prompts, not lint thresholds.

### Language forms

- **Final forms.** Write the forms of the plan's language baseline:
  - value `if` and value-block tails, instead of helper functions, flags
    assigned in branches, or a `match` over `bool` (or one `is` test) whose
    only job is choosing a value. An exhaustive `match` over an enum or union
    stays the partitioning form;
  - `_ = expression;` for a discarded value that is proven free of obligations;
  - `try` on every propagated failure edge, including fallible insertion that
    hands back a `Rejected` owner (SR31);
  - failure sets (`A | B`), instead of wrapper unions;
  - pattern alternatives;
  - target-typed `.Case`;
  - inferred closure capture and parameter modes where one principal result
    exists; an explicit list or mode stays only as a deliberate pin;
  - name-first declarations, default parameter values and named payloads;
  - text constants for protocol text or text reused with one meaning.
- **Rejected forms.** These are findings:
  - `Ignore()` helpers and `let ignored` bindings;
  - relay locals that only carry an expected type;
  - forwarding `catch`;
  - nested `match` pyramids where `is`, a value `if` or a failure set
    expresses the same thing;
  - a `bool` returned only to satisfy an arm's type.
- **Iteration.** Use `for` over Kernel iterators and adapters, and `Collect`
  to materialize. Call `Next` by hand only when the algorithm needs residual
  or state control.

### Structure and size

- **Modules.** One concern per module. Root modules hold only canonical
  declarations and the members of declared types. Algorithms live in named
  core modules (for example `Spans`, `Bytes`, `Text`, `Hashing`, `Storage`,
  `RawTable`, `BTree`), never in grab-bag helper modules. The list is
  illustrative; each sprint spec names its own.
- **Thin generic shells** (SB15). A generic function whose loop performs no
  operation of its type parameters other than size, move or bulk copy
  delegates that loop to a non-generic core. A generic body over 20 formatter
  lines states in review why its loop needs the type parameters.
- **Function size.** A body over 60 formatter lines, or nested deeper than
  four levels, needs a review reason. A named algorithm core that carries its
  performance comment is exempt: its structure follows its cited reference.
  Split by meaning, never mechanically.
- **Target code.** Target-specific code exists only in the Sys ABI base, the
  `.Native` modules of `Std.Sys` and `Std.Sys.Host`, and the Std.Runtime
  backend modules the async sprint plan names. Every other package is shared
  code with no target branches and no per-target files.
- **Forwarding.** An owner reaches the view algorithms through the Kernel
  forwarding interfaces (`TextSource`, `SpanSource`, `MutableSpanSource`;
  SR32); their default members are the one sanctioned forward. Any other
  member, helper, alias, adapter or wrapper type that only renames or forwards
  is a finding (code standard 19).

### Performance

- **Algorithms once, on views.** An algorithm is written once over
  `Span`/`MutableSpan`/`StringView` and reached from owners through the
  forwarding interfaces.
- **Named algorithms.** Each algorithm core in its sprint's performance table
  names its algorithm, reference and complexity beside its declaration, and
  has its MEAS row (plan section 10).
- **Bulk primitives.** Copy and move of contiguous data, fill, and comparison
  of byte-comparable data use the bulk primitives (SR10). An element loop for
  any of them is a finding.
- **Allocation.**
  - A container never allocates its own storage per element. Elements that
    are owners are the caller's data model.
  - Reserve once, from SizeHint, a known count or a measured bound.
  - Grow geometrically.
  - Never call `Reserve(1)` in a loop; fallible insertion propagates with
    `try`.
- **Scanning.** Byte and text scanning goes through the Kernel cores
  (`IndexOf`, UTF-8, Two-Way). No per-byte Option-returning accessor inside a
  loop.
- **Bounds checks.** A hot loop iterates through an iterator, or by index with
  a bound the optimizer can prove. Unchecked access follows SR10: the reason
  names the proved bound, and a recorded benchmark shows the checked form is
  slower.
- **Copies.** No copy of a large value merely to observe it; borrow a view.

### Safety

- **Unsafe placement.** Unsafe code lives only in modules that the package
  manifest lists under `[unsafe] modules`, each with its invariant family.
  Each sprint spec gives the initial list for its packages, for example:
  - Kernel: Spans, Bytes, Text, Hashing, Cells, Atomics and the view
    declarations;
  - Memory: Storage, Allocators, Collections.RawTable, Collections.BTree and
    the Shared and Pool cores;
  - Sync: the lock core; Thread: the start record;
  - every `.Native` module and the ABI base.

  Std lint fails on unsafe code elsewhere and reports counts per module.
- **Unsafe reasons.** Every unsafe reason names the invariant it relies on
  (bounds, initialization, alignment, aliasing, lifetime, or a foreign
  guarantee) and where that invariant is established.
- **Safe signatures.** No raw pointer or native handle appears in any safe Std
  signature. Raw accessors are `unsafe AsPtr`/`AsMutPtr`, and the runtime's
  handle accessor is `unsafe AsNativeHandle` (SR24, SR33).

### API

- **Charter rules.**
  - One public name per operation. An operation with the meaning of a charter
    canonical verb uses that verb; other operations use a domain verb.
    Unpositioned insertion is `Add`; `Insert` is positional.
  - `in:` for new ownership, Option for absence, and small failure domains,
    composed as failure sets where needed (SR21).
  - A taken owner is returned on failure (`Rejected[T, E]` for fallible
    insertion, or a documented domain outcome), or its contract names its
    discharge through a captured policy.
  - No public field on a resource, guard or scope type.
  - The conventions of SR33 and SR39: `IsEmpty()` beside every `Count()`;
    `ByteLength()` for byte quantities; `Try*` only for a non-blocking variant
    of a blocking or suspending operation (the `TryFrom` protocol keeps its
    name); `IndexOf` for an element, `Find` for a subsequence, `Position` for
    an iterator item.
- **Construction** (SR39). An owner's `Create(…, in storage)` never allocates
  and never fails, so ordinary construction needs no `try`. A value
  constructor that validates may fail but never allocates; a constructor that
  allocates is named for it (`Allocate`, `From*`). A growable owner adds
  `WithCapacity(capacity, …, in storage) fails AllocError`. Node-based owners
  have only `Create`.
- **Naming doctrine** (SR39). The verb states the semantics; nothing else
  varies it.

  | Family | Rule | Examples |
  | --- | --- | --- |
  | Construction | `Create` builds a value from parts; `WithCapacity` reserves; `From*` converts another representation (the target owns it); `Of[T]` derives from a type | `List.Create(in:)`, `List.WithCapacity(n, in:)`, `Instant.FromUnix(seconds, nanoseconds)`, `Layout.Of[T]()` |
  | Acquisition | a domain verb that names the OS action | `Files.OpenRead`, `TcpStream.Connect`, `TcpListener.Bind`, `Command.Spawn`, `Termination.Install` |
  | Process singletons | `Current()`; console streams `Standard()`, `StandardError()` | `Args.Current()`, `Output.Standard()` |
  | Access | `Get(key or index)` and `GetMut` return Option; `[i]` is the panicking place on contiguous owners; properties are nouns without `Get` | `map.Get(word)`, `list[i]`, `file.Metadata()` |
  | Views | `As*` is free, borrows and cannot fail | `AsView`, `AsSpan`, `AsPath`, `AsOsText`, `AsText` |
  | Conversions | `To*` builds a new value that may allocate (`in:`) or validate (`fails`); `Into*` consumes `self` | `ToOwned(in:)`, `ToText() fails Utf8Error`, `IntoIter`, `IntoInner` |
  | Insertion | `Add` is unpositioned; `Insert(index, …)` is positional; `AddFirst` for the front end; `Set(key, value)` stores and returns what it displaced | `list.Add`, `deque.AddFirst`, `map.Set` |
  | Removal | `Remove(index)` panics past Count; `Remove(key)` returns an Option; `Pop` is the natural end only; `PopFirst`/`PopLast` name an end; `RemoveWhere` filters in place | `list.Remove(i)`, `map.Remove(k)`, `heap.Pop()` |
  | Iteration | `Iter` (shared), `Mut` (exclusive), `IntoIter` (consuming); `Keys`, `Values`, `ValuesMut` | `for x in take list` calls `IntoIter` |
  | Lifecycle | `Close` releases an OS resource; `Release` ends a loan, lock or count; `Finish` completes fallibly and returns the result; `Abandon` discards incomplete work; `Build` finishes a builder | `file.Close()`, `guard.Release()`, `writer.Finish()` |
  | Policies | a captured policy parameter is `discharge` (maps: `keyDischarge`, `valueDischarge`) | `Create[D](…, using discharge: D)` |
  | Abbreviations | none in public names except `IO`, `Ptr` and established protocol names | `ByteLength`, not `Len` |
- **Places and sources** (SR35, SR36, SR38).
  - A member that lends an element returns a `View` or `MutView`. Callers write
    through it with `op=`, `Set` or `Replace`, and Std never adds a `Get`/`Set`
    pair where a token suffices.
  - A contiguous owner conforms to `SpanSource`/`MutableSpanSource`, so it
    indexes and slices without a named accessor.
  - An API that only reads a borrowed path, OS string, text or span takes the
    matching source (`PathSource`, `OsTextSource`, `TextSource`,
    `SpanSource[E]`), as a thin inline shell over a non-generic core. Literals
    and owners pass with no conversion call.
  - Anything that allocates, validates, copies or loses information stays a
    named call with `in:`, `fails` or `Lossy`.
- **Payload-generic types** (SR29, SR33).
  - A type generic over a payload declares `requires T: MustDrop` once, at type
    level (OPAQUE-BOUNDS-001), so read-only members admit obligation-carrying
    payloads.
  - An owner that stores a Discharge policy takes it generically:
    `Create[D](…, using discharge: D) requires D: Discharge[T]`.
  - Every member that stores a value states its retention fact
    (`backed_by(self, value)` or `backed_by(result, value)`).
- **API shape.** Each sprint shows one paved call site per new public type,
  reviewed against the source-ergonomics questions. In particular:
  - a same-domain fallible insertion propagates with `try`, without a catch;
  - a storage-only value needs no `use`; a type is MustDrop only for a
    semantic resource or a captured payload obligation (SR18);
  - a literal path or argument needs no conversion call at all (SR38);
  - formatting reaches every sink through `Print` and `$"…"` (SR17).
- **Documentation.** Every export has a doc comment with an example that
  `bukc test` builds and runs as a doc-test. The comment states ownership,
  failure, allocation and blocking behavior when they are not obvious from the
  signature.
- **Signature tables.** Each milestone's first deliverable is its public
  signature table, reviewed before its implementation.
- **Projection.** Public facts are deliberate. Do not export an implementation
  constant, helper or representation only to satisfy a check.

### Tests

- **Every export.** `@test` unit tests cover the behavioral, negative and
  boundary cases of every export.
- **Algorithms and containers.**
  - Algorithms have differential or exhaustive tests against a reference.
  - Containers have model tests with recorded seeds.
  - Generic owners have cases with MustDrop elements as well as Copy ones.
- **Allocation.** Allocating paths have FailingAllocator and CountingAllocator
  rows.
- **Platforms.** Platform behavior has Platform-tagged native tests on both
  lanes.
- **Regressions.** Each repaired defect gets a failing-before regression.

### Additional review questions

- Is there a shorter correct form in the language baseline?
- Does each algorithm core use its named algorithm and the bulk primitives?
- Is every unsafe invariant stated, minimal and placed in a listed module?
- Would an engineer copying this code learn the right Buk?
