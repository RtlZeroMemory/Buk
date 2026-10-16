# STD-CORE-001: Sprint 1, Kernel core

| Field | Value |
| --- | --- |
| Lane | S. The compiler owners each milestone names belong to lanes L1 (`src/Buk.SourceSyntax`, `src/Buk.Project`), G (binder, projection), L2 (scalars, derives) and C (backend, startup, test runner); the writer rebases on whichever readiness writer holds those paths (plan §4). |
| Sprint | 1 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | Entry gate E0 (BORROW-QUALIFY-001), E0b (STD-REWRITE-OWNERS-001) and E1–E6 (plan §4). Readiness rows by milestone: **M1** TEXT-DEBUG-001; MODULE-ALIAS-001 (the paved `import Std.Testing;` spelling); PATTERN-ALTERNATIVE-001 (landed). **M2** STD-LINT-001; DEFAULT-SELF-REPR-001 → OPAQUE-RESULT-001; DECL-VIEWS-001. **M3** SEALED-INTERFACE-001; OPAQUE-BOUNDS-001 (RangeIter); PANIC-REPORT-001; ERROR-COMPOSE-001 (landed); NAMED-PAYLOAD-001 (named union payloads, which E2 did not deliver). **M4** DEFAULT-WITNESS-IDENTITY-001 → IFACE-GENERIC-DEFAULT-001; GENERIC-EFFECT-001; GENERIC-PANIC-EDGE-001; INLINE-CAPSULE-001; CONST-TABLE-001; RELATION-SOURCE-001; STD-HARNESS-001 (benchmarks); EXEC-ERGO-001 (landed, PR70). **M5** DERIVE-002 (DERIVE-001's Eq, Hash and Ord landed in ERA1); VIEW-PLACES-001 (destructuring through views). |
| Unblocks | STD-MEMORY-001 (Sprint 2). ASYNC-FRAMES-001 after M3 (`FetchSub` and the Kernel atomics; SR28). ASYNC-SCOPES-001 (Kernel iterators and failure sets; plan §6). The `@test` suites of every later sprint after M1. STD-COLLECTIONS-001 takes `Key` from M3 through Sprint 2. TEST-POINTS-001 after M1 (`bukc test`). INTERP-002 after M4 (the TextWriter defaults and integer text). |
| Decisions | SR1, SR2, SR3, SR4, SR8, SR10, SR13, SR14, SR15, SR16, SR17, SR19, SR25, SR26, SR27, SR32, SR33, SR34; SB1, SB2, SB5, SB7, SB8, SB9, SB15; SK2; IT1–IT10; OD6, OD7, OD8; M10; GC4; BF-G3; MS-VW1; D5; P3; W4 |
| Profile | advanced-concurrency |
| Status | proposed |

## Goal

Std.Kernel reaches its final shape, and every later sprint writes its tests in
Buk.
- **M1.** `bukc test` runs `@test` functions and doc examples from test
  overlays. Std.Testing gives Expect, a typed `TestError` and a property core.
- **M2.** The view API is Kernel source over trusted cores, with the bulk
  primitives. Kernel owns its prelude; the implicit dependency arrives with
  DECL-VIEWS-001.
- **M3.** Option/Result members, Kernel functions, atomics, Range, hashing and
  lookup keys are Kernel declarations. Their compiler twins are deleted.
- **M4.** Span, byte and text algorithms, the UTF-8/UTF-16/WTF-8 cores and
  integer text are named algorithms with evidence. Owners reach them through
  forwarding interfaces.
- **M5.** The Iterator protocol is complete with opaque adapters, terminals and
  `SizeHint`, and `for` classifies its source by conformance.

Every milestone is a landable boundary. The sprint absorbs ITER-TERMINAL-001,
ITER-ADAPT-001, HASH-001, STD-MINMAX-001, TEST-001, ATOMIC-SUB-001 (its
`Decrement` is dropped, SR4), the integer half of PARSE-001 and
STD-FOUNDATION-POLISH-001 (SR15; `AppendFormat`, which INTERP-001 landed, is replaced by `Print` under SR17 in INTERP-002); the
Acceptance section maps their rows.

## Entry criteria

**Program entry** (plan §4). E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) have landed, and E1–E6 have landed, including ASYNC-PROTOCOL-001
M1, so `advanced-concurrency` runs both lanes with strict numeric policy. The
E2 items this sprint uses are value `if` and value blocks, `_ =`, `{}` arms,
fallible `Main`, `try` markers, pattern alternatives, execution ergonomics,
default parameter values and named union payloads. An item the expanded
SYNTAX-ERGO-001 does not deliver is the readiness row named in the header.

**Readiness rows by milestone.** A milestone that can run without a row never
waits for it. If a row is late when its milestone begins, the sprint lands its
finished milestones at the previous boundary (plan §4).

| Milestone | Rows | What the milestone takes from them |
| --- | --- | --- |
| M1 | TEXT-DEBUG-001 [S]; PATTERN-ALTERNATIVE-001 [L2] (landed) | `Debug` and OD7 escaping for failure rendering and Expect messages; pattern alternatives, part of the final idiom that the sprint's first Buk code must use (SR26) |
| M2 | STD-LINT-001 [H]; DEFAULT-SELF-REPR-001 → OPAQUE-RESULT-001 [G]; DECL-VIEWS-001 [G] | the lint ratchet with Kernel and Testing exemption lists and `bukc fix`; opaque results on members of generic types; `@builtin_representation`, the declaration-keyed projected member table, the five view declarations carrying today's members, and compiler identities for literals and slices |
| M3 | SEALED-INTERFACE-001 [L2]; PANIC-REPORT-001 [C]; ERROR-COMPOSE-001 [L2] (landed); NAMED-PAYLOAD-001 [L1] | exported sealed interfaces and generator-emitted head specializations; `panic "reason"`, `StaticText`, `SourceLocation` and descriptors; failure sets; named payloads of the compare-exchange results |
| M4 | DEFAULT-WITNESS-IDENTITY-001 → IFACE-GENERIC-DEFAULT-001 [G]; GENERIC-EFFECT-001 [G]; GENERIC-PANIC-EDGE-001 [C]; INLINE-CAPSULE-001 [G]; CONST-TABLE-001 [L1] (digit-pair and prefilter rank tables); RELATION-SOURCE-001 [C]; STD-HARNESS-001 [H]; EXEC-ERGO-001 [L1] (landed, PR70) | Kernel-owned and method-generic default members; `noalloc` through generic writers; safe generic element writes; inlinable small Kernel functions in `.bki`; relation facts stated in source; `bench/std` with pinned baselines; Direct iterator calls without `await` |
| M5 | DERIVE-002 [L2] (Eq, Hash and Ord through the landed DERIVE-001) | derived Debug, beside the landed Eq, Hash and Ord, for Kernel unions and test fixtures |

**Entry probes.** Each probe runs on the base before its milestone's first
production edit. A failing probe stops that milestone, with the exact blocker
recorded (plan §7.1); the other milestones proceed if they do not need it.

| ID | Milestone | Probe |
| --- | --- | --- |
| P1 | M1 | `Debug` of every Kernel scalar and of StringView writes OD7 text through a generic `W: TextWriter` (TEXT-DEBUG-001). |
| P2 | M1 | A thread-root containment returns its Panicked outcome for a panicking body and runs that body's cleanup; the test-containment primitive generalizes this boundary. |
| P3 | M2 | Every view member binds through the member table or Kernel source, from source and source-free (DECL-VIEWS-001). The probe also lists any view spelling arm still in `StorageBinding.fs`, `BodyBinding.fs` or `PlaceBinding.fs` (searched by the view kinds `SpanType`, `MutableSpanType`, `ViewType`, `MutViewType` and the `builtins.StringView` member arms); M2 deletes those by match arm, and the container and `Join` arms they sit among stay until STD-MEMORY-001. |
| P4 | M2 | A member of a generic Kernel type returning `opaque Iterator[Item = View[T]]` builds, runs and projects source-free (OPAQUE-RESULT-001). |
| P5 | M2 | A child conformance `conform Span[u8] to Eq` specializing `conform[T] Span[T] to Eq` in the same module is selected for `Span[u8]`, from source and source-free (`lang.specialization`). |
| P6 | M2 | On the S3 Windows host, `CompilationHost.stackProbeLibraryPaths` finds the MSVC `libcmt.lib`/`libvcruntime.lib` pair; the paths are recorded. |
| P7 | M2 | STD-LINT-001's exemption lists name this sprint as the owner of every existing Kernel and Testing violation. |
| P8 | M3 | An exported sealed interface whose conformances are generated in its declaring module bounds a dependent's generic and rejects a dependent's conformance (SEALED-INTERFACE-001). |
| P9 | M3 | `panic "reason"` prints `panic: reason at file:line:column`; a `StaticText` parameter rejects a runtime string (PANIC-REPORT-001). |
| P10 | M3 | A union with named payloads (`Exchanged { Previous: T }`) constructs, matches and projects source-free; two failure types form a set (ERROR-COMPOSE-001). |
| P11 | M3 | Kernel declares `conform[A, B] (A, B) to Eq requires A: Eq, B: Eq`, and a dependent uses it source-free. If it fails, the tuple conformances wait for the repair at their owner and the rest of M3 proceeds. |
| P12 | M3 | The O2 IR of `for i in 0..n { total += i; }` and of `for x in span { total += x; }` is recorded as the baseline of STR gates S3 and S4. |
| P13 | M3 | A receiverless interface member called through a type parameter (`T.Zero()`) binds and runs source-free. |
| P14 | M4 | A default member on `TextWriter` builds in a three-package graph (DEFAULT-WITNESS-IDENTITY-001); an overriding member of a method-generic default dispatches through a bound (IFACE-GENERIC-DEFAULT-001); a `noalloc` caller of `value.Display(change writer)` builds (GENERIC-EFFECT-001); a generic element write behaves as GENERIC-PANIC-EDGE-001's chosen option states. |
| P15 | M4 | A small non-generic exported function called from another package is inlined at O2 (INLINE-CAPSULE-001). |
| P16 | M4 | A user iterator over a raw-pointer-backed buffer states `.StableShared` in source and gets the same borrow diagnostics as a span iterator (RELATION-SOURCE-001). |
| P17 | M4 | `bench/std` builds the pinned Rust and C baselines on both lanes (STD-HARNESS-001). |
| P18 | M4 | An interface default member with a `requires` clause on the interface's type parameter (`SpanSource[T].Sort requires T: Ord`) is admitted and dispatches. |
| P19 | M5 | `opaque PeekableIterator[Item = T, Error = E]`, a sub-interface constraining its parent's associated items, is admitted as a result (OPAQUE-RESULT-001); a default member constrained by `requires Self: Iterator[Item = View[T]]` (as `Copied` is) is admitted and dispatches. |
| P20 | M5 | A `change self` member call on a fresh temporary iterator (`values.Iter().Any(...)`) is admitted. |

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: M5 `Collect` and the adapters (BO1, BO2, BO6); the view and span members (BO7, BO10); view-holding iterators and cursors (BO8); Option and Result combinators and generic element writes (BO9).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO10 | Disjoint-sibling writes through authenticated DisjointLoans facts (FN7); coincident-use liveness; call-result origins in loops | BORROW-BASELINE-001 and BORROW-CORE-001 | Not optional. |
| BO1 | Scratch and allocation backing cannot escape through Change inputs (BA8; C33, SCRATCH-CLAIM-CONTAINER-ESCAPE-001; SEM351, SEM356) | BORROW-CORE-001 | Not optional (soundness). `Collect` over a claim-retaining iterator stays rejected; such an iterator declares a non-independent ItemRelation. |
| BO2 | The proposed Change-input retention source for allocation backing | owner row pending in the borrow programme; its implementing slice is named when decided | BO1's rule applies, and the consuming milestone records the exclusion in its acceptance. |
| BO6 | Generic forwarding of associated item relations (RR15) | BORROW-PRECISION-001 T4.2 (REPAIR or NEW) | Adapters and iterators over borrowed items stay within the qualified scope; NEW rows keep their design gate. |
| BO7 | `prior_backed_by(result, slot)` for Replace (FN2, REPLACE-RESULT-BACKING-001) | BORROW-PRECISION-001 | The Replace result keeps today's conservative backing. |
| BO8 | Field-store loans (FIELD-STORE-LOAN-001) | BORROW-PRECISION-001 | A view-holding struct, iterator or cursor is built whole, never by storing a view into a field of a local holder. |
| BO9 | BORROW-PRECISION-SURVIVORS-001, EMPTY-CASE-EVIDENCE-001, PARTIAL-MOVE-RECLAIM-001, GENERIC-PANIC-EDGE-001 | BORROW-PRECISION-001 | The milestone uses the qualified shapes and records the blocker; never a Std workaround (plan §13). |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

**Payload permission (BF-G3; OPAQUE-BOUNDS-001).** Every payload-generic
Kernel type (the views, `Option`, `Result`, `Reversed`, `Bound`) declares
`requires T: MustDrop` at type level, so every member and generic conformance
admits obligation-carrying payloads. Struct, view struct and union
declarations already take the clause; OPAQUE-BOUNDS-001 extends it to
`opaque` (M3's RangeIter needs it). Method-level parameters that
carry payloads (Map's result, Fold's accumulator, Collect's target) carry the
permission too. Acceptance includes MustDrop rows for read-only members:
`Span[File].Count()`, `Option[File].Map`, `MutableSpan[File].Swap(0, 1)`,
`Collect` into `List[File]`.

Every milestone's first deliverable is its signature table (SR33), reviewed at
the pre-review or at the start of the milestone's review. Signatures below are
Buk. Unless a row says otherwise, members that take no callback are `noalloc`,
and members that take a callback inherit its facts (GE1). Every member that
returns a view, or an iterator of views, carries the relation of its source:
`backed_by(result, self)` for a view receiver and `borrows(result, self)` for an
owner reached through a forwarding interface.

### M1. Test substrate

Owners:
- `src/Buk.SourceSyntax`: doc comments and the `test` attribute vocabulary.
- `src/Buk.Project` (`Project.fs`): the `[test]` section and its lock entries.
- `src/Buk.Semantics`: `@test` admission (`DeclarationContracts.fs`) and
  overlay visibility (`ModuleScope.fs`).
- `src/Buk.Compiler`: the `bukc test` driver beside `bukc build`, the overlay
  build and doc-test extraction.
- `src/Buk.Codegen` and `src/Buk.Backend.Llvm`: the runner entry, the
  containment primitive and the report sink, beside `LlvmStartup.fs`.
- `lib/Std.Testing`.
- `tests/Buk.Tests` (`CorpusTests.fs`, a new `StdPackageTests.fs`),
  `tests/corpus/README.md` and `development/test-affinity.json`.

**Signature table.**

```buk
// Test functions, in a test module of the package's overlay. E may be a
// spelled type, a failure set, or bare `fails`; it may also be absent.
@test internal func Name() fails E;
@test internal func Name(in storage: Allocator) fails E;
```

```toml
[test]
root = "test"          # every .buk file under it is a test module of the overlay

[test.dependencies]
testing = { path = "../Std.Testing", version = "0.1.0" }
```

```buk
/// Doc comments are `///` lines directly above a declaration.
/// A fenced `buk` block is a doc test; `buk no_run` builds without running.
///
/// ```buk
/// try Expect.Equal(5, "hello".ByteLength());
/// ```
export func ByteLength(self): usize;
```

```text
bukc test <buk.toml> [--filter <text>] [--isolate] [--timeout <seconds>] [--json <path>] [--locked]
```

```buk
module Std.Testing;   // package Buk.Std.Testing, Kernel tier; depends only on Kernel

export struct Expect  // carrier of the paved spelling Expect.* (SR33); no fields, no values
{
    export func True(condition: bool) fails TestError;
    export func False(condition: bool) fails TestError;
    export func Equal[T](expected: T, actual: T) fails TestError requires T: Eq + Debug;
    export func NotEqual[T](unexpected: T, actual: T) fails TestError requires T: Eq + Debug;
    export func Some[T](take value: Option[T]): T fails TestError requires T: MustDrop;
    export func None[T](value: Option[T]) fails TestError requires T: Debug;
    export func Ok[T, E](take value: Result[T, E]): T fails TestError requires T: MustDrop, E: Debug;
    export func Err[T, E](take value: Result[T, E]): E fails TestError requires E: MustDrop, T: Debug;
    export func Fail(message: StringView): Never fails TestError;
    // Runs body inside the test-containment primitive (test overlays only, SR25);
    // returns its PanicReport, or fails when body returns normally.
    export func Panics(must_drop func take body()): PanicReport fails TestError;
}

export opaque TestError   // inline text of TestMessageCapacity bytes
{
    export func Create(message: StringView): TestError;
    export func Message(self): StringView [borrows(result, self)];
    export func IsTruncated(self): bool;
}
conform TestError to Debug;

// A strategy: a value that generates T from a recorded choice sequence. Strategies,
// not type conformances, so Std.Testing (Kernel tier) can generate Memory and
// collection types through their Kernel protocols (STD-DATA-001 M5 adds breadth).
export interface Arbitrary[T]
{
    func Generate(self, change choices: Choices, size: usize, in storage: Allocator): T
        fails AllocError;
}

export opaque Choices      // the recorded choice sequence over an internal SplitMix64
{
    export func NextU64(change self): u64;
    export func Below(change self, bound: u64): u64;     // unbiased; panics on zero
}

export func ForAll[G, T](
    strategy: G,
    seed: u64,
    cases: usize,
    func change property(T) fails TestError,
    in storage: Allocator,
) fails TestError | AllocError
    requires G: Arbitrary[T], T: Debug;
```

Paved call site:

```buk
module Std.Kernel.Tests.Text;

import Std.Testing.{Expect, TestError};

@test
internal func ByteLengthCountsBytes() fails TestError
{
    try Expect.Equal(2, "é".ByteLength());
}
```

**Design.**

1. **`@test` admission** (SR25). A compiler-known structural attribute on a
   module-level function in a test module.
   - Admitted forms: no parameters, or one `in storage: Allocator`; a Unit
     result; an absent, spelled, set or bare `fails`. Each member of the
     failure type conforms to `Debug`.
   - Visibility is `internal` or `export`. A private `@test` is a diagnostic:
     the generated runner must call the function, and this is already the
     final rule of `std/testing.md`, so META-DISCOVERY-001 changes nothing for
     authors.
   - SR25 admits bare `fails` on a `@test` function although it is `internal`
     (IT4 otherwise keeps bare `fails` private): the runner is its only caller
     and renders the inferred set member by member.
   - Each misuse has its own diagnostic ID: outside a test module; private;
     generic; Suspending (suspending tests wait for a runtime test scope in the
     async sprints); a parameter other than one `in storage`; a non-Unit
     result; a failure member without `Debug`.
   - In this sprint the runner passes the System capability to an
     `in storage` test, unchecked. STD-MEMORY-001 M1 wraps it in a
     CountingAllocator and checks the balance after the test returns (SR25).
2. **Test overlays** (SR25).
   - The overlay is an artifact of the same package identity, compiled after
     the package. Test modules see the package's `internal` declarations, not
     its private ones.
   - The overlay is not a node of the package graph. Its dependencies are the
     package's dependencies plus `[test.dependencies]`. So Kernel's tests
     depend on Std.Testing, which depends on Kernel, with one Kernel identity
     and no cycle.
   - The package's `.bki` is the same with and without a `[test]` section. No
     dependent can import a test module or reach a test dependency.
   - `buk.lock` locks the test closure under its own key. `bukc build --locked`
     ignores it and `bukc test --locked` verifies it. `pwsh ./tools/buk.ps1
     grants` covers each `lib/` package's test closure.
   - An executable package's overlay compiles its modules without the entry's
     startup; `Main` is an ordinary function there.
   - Std lint gains a rule once STD-LINT-001 is present (M2 at the latest): a
     `lib/` or `dogfood/` package never names Std.Testing in `[dependencies]`
     (testing.md: test-target only).
3. **The runner.** `bukc test` builds one runner executable per package.
   - The runner is generated in the overlay. It lists every `@test` function
     in canonical order: module path (ordinal), then declaration order; doc
     tests follow, by declaration. Test identity is
     `<module path>.<function name>`, and `<declaration path>#example<k>` for
     doc tests. `--filter` keeps the tests whose identity contains the text.
   - Each test runs through the compiler-owned `test-containment` primitive (a
     new inventory entry). It calls the test, runs controlled cleanup on a
     Panic, and returns an outcome: pass, typed failure, or Panic.
   - A typed failure is rendered through the member's `Debug` into the report
     through the compiler-owned report sink (a `TextWriter` over the report
     channel, bounded by `TestReportMessageCapacity`, with a truncation mark).
   - The runner reads the platform monotonic counter around each call and
     reports nanoseconds. This is runner machinery, not a Std clock.
   - Once PANIC-REPORT-001 has landed (M3 at the latest), a Panic outcome
     carries `PanicReport.Reason()` and `Location()`.
   - The report location of a typed failure is the test's identity and
     declaration site until PANIC-LOCATION-001 gives Expect `@caller_location`
     (SR16).
4. **Driver, timeouts and isolation.**
   - The driver passes `--report <path>` to the runner, which appends a start
     record and an outcome record per test. Test output passes through to the
     console.
   - The driver enforces the per-test timeout (`--timeout`; default
     `DefaultTestTimeoutSeconds`). In the default shared mode, an abnormal
     runner exit or a timeout is attributed to the test whose start record has
     no outcome. The driver then relaunches the runner after that test, so one
     crash costs one test.
   - `--isolate` runs one child process per test. Attribution:
     - `trap`: STATUS_ILLEGAL_INSTRUCTION on Windows, SIGILL on Linux (Buk Trap
       lowers to `llvm.trap`);
     - `abort`: fast-fail (STATUS_STACK_BUFFER_OVERRUN) or SIGABRT;
     - `stack-overflow`: STATUS_STACK_OVERFLOW on Windows; on Linux, the
       runner's alternate-stack SIGSEGV/SIGBUS handler records it when the
       fault address lies in the guard page (Rust's handler);
     - `timeout`: the driver killed the child;
     - `crash`: any other abnormal exit, with its code or signal.
   - Exit status: 0 when every selected test passes, 1 otherwise, 2 when the
     build fails.
5. **Doc tests.**
   - Each fenced `buk` block in the `///` comment of an exported declaration
     becomes a generated test whose body is the block, with bare `fails`.
     Leading `import` lines are hoisted.
   - A doc test resolves names as a dependent does: it sees the package's
     exports, and the exports of the documented declaration's module are
     imported for it. It never sees `internal` or private names. When the test
     dependencies include Std.Testing, `Expect` and `TestError` are imported
     too, so an example reads `try Expect.Equal(…)` without an import line.
   - `buk no_run` blocks build and do not run.
   - STD-LINT-001's export-documentation rule counts the same `///` comments.
6. **Report** `buk.test-report.v1` (`--json <path>`): `schema`, `package`,
   `target`, `identity` (the package build identity), `mode` (`shared` or
   `isolate`), and `tests`. Each test has `id`, `kind` (`unit` or `doc`),
   `outcome` (`pass`, `fail`, `panic`, `trap`, `abort`, `stack-overflow`,
   `crash`, `timeout`, `not-run`), `durationNanoseconds`, `message` and
   `messageTruncated` for a failure or Panic, `location`, and `exit` for an
   abnormal exit. A `summary` counts each outcome.
7. **Std.Testing internals.**
   - `TestError` holds `TestMessageCapacity` (512) bytes inline. A longer
     message is cut at the last rune boundary that leaves room for the
     `TruncationMarker` text, and `IsTruncated()` reports it.
   - Expect builds messages through an internal `TextWriter` over that buffer
     (`Error = Never`). `Equal` writes `expected <Debug>, found <Debug>`.
   - Some, Ok and Err pass their payload on and declare the `MustDrop`
     permission, so obligation-bearing payloads are admitted (BF-G3). The
     discarded half of Ok and Err must be obligation-free.
   - `TestError` has no location member yet. No Std code can know an
     expectation's call site before PANIC-LOCATION-001, and the runner must
     locate failures of any type, so the report record carries the location
     (the test identity, SR16). PANIC-LOCATION-001 adds
     `Location(self): Option[SourceLocation]` to the opaque type, additively.
   - The buffer becomes text through `StringView.FromTrustedUtf8`, because it
     only ever holds whole UTF-8 pieces. Std.Testing's manifest lists that
     module under `[unsafe] modules`.
   - `Choices` records every draw over an internal SplitMix64 (Steele, Lea and
     Flood 2014) with named constants. `Below(bound)` rejects draws below
     `bound.WrappingNeg() % bound`, then reduces by `%`; it needs no wide
     multiply.
   - `ForAll` runs `cases` cases; the size grows with the case index up to
     `MaxArbitrarySize`. On the first failure it shrinks the recorded choice
     sequence (shorter sequences, then smaller draws, as Hypothesis does) and
     regenerates, keeping each candidate that still fails, and stops after
     `MaxShrinkSteps`. No type writes a Shrink member. The final `TestError`
     names the seed, the case index and the Debug text of the smallest failing
     value, so a fixed seed replays it.
   - Core strategies: every integer (boundary values 0, ±1, MIN and MAX drawn
     with extra weight), `bool`, `Rune` (biased to ASCII), tuples of arity 2
     and 3, `[T; N]` and `Option[T]`. STD-DATA-001 M5 adds the breadth
     (collections through their Kernel `FromIterator`, text, floats).
   - `Expect.Panics` uses the same containment as the runner, so expected-panic
     rows are ordinary unit tests.
   - IteratorLaws arrives in M5. There is no Std.Random dependency.
8. **Harness and corpus.**
   - A new xUnit class `StdPackageTests` has one case per `lib/` package with
     a `[test]` root. Each case runs `bukc test --json` and fails on any
     outcome other than `pass`. Its cases are sharded like the corpus, so S3
     receipts name them. Its test-affinity rule maps `lib/**` to it.
     `NativeDogfoodTests` runs bsum's suite the same way.
   - The corpus gains `// corpus: test`. The case file is the only test module
     of an empty library package. `// deps:` lines go to `[dependencies]`,
     and a new `// test-deps:` key goes to `[test.dependencies]`.
     `// expect-test: <test name> <outcome>` lists every test exactly once;
     the outcome is `pass`, `fail`, `panic`, `trap` or `timeout`, and
     `panic "<reason>"` once PANIC-REPORT-001 has landed. `CorpusHeaderTests`
     covers the new keys.

**Compiler work.** The `test` attribute in the structural vocabulary; doc
comment attachment in the syntax tree; `@test` admission and its diagnostics
in `DeclarationContracts.fs`; overlay visibility in `ModuleScope.fs`; the
`[test]` section and lock key in `Project.fs`; overlay builds, doc-test
extraction and the driver in `src/Buk.Compiler`, beside `bukc build` (it does
not collide with the existing `bukc facts test`); the runner entry,
`test-containment` and the report sink in the backend, beside `LlvmStartup.fs`.
New F# files enter the fsproj order and `status/compiler-architecture.json`.

**Deletes.** `lib/Std.Testing/src/testing.buk`'s `TestError { NotEqual }`,
`ExpectEqual(i32, i32)` and `Expect(bool)`. Their one F# user, the Testing half
of `NativeStdTests` "Std Json and Testing compile and execute through public
packages", becomes a corpus `test` case.

**Migration.** None in bulk; the single user above migrates by hand.

**Landable.** Yes. The new Std.Testing replaces the old one. `bukc test` is the
only runner of Buk unit tests, and S3 runs it through `StdPackageTests` on
both lanes.

### M2. Kernel views in Buk, the bulk primitives and preludes

Owners: `lib/Std.Kernel` (root module, generated `Std.Kernel.Scalars`,
`Std.Kernel.Text`, new `Std.Kernel.Spans`); `tools/generate-scalars.ps1`;
`src/Buk.Semantics` (member table rows, `@prelude` admission and resolution,
`TypeSyntaxBinding.fs`, `BindingModel.fs`, `Builtins.fs`); `src/Buk.Mir` and
`src/Buk.Backend.Llvm` (bulk lowering, the unaligned read); `src/Buk.Compiler`
(`DependencyImports.fs`, `FfiBindgen.fs`); `status/compiler-primitives.json`.

**Entry state** (DECL-VIEWS-001). StringView, `Span[T]`, `MutableSpan[T]`,
`View[T]` and `MutView[T]` are Kernel root declarations with
`@builtin_representation`. Today's members are trusted cores bound through the
declaration-keyed projected member table, or Kernel source. The binder's view
spelling arms are gone, and the Text free helpers are StringView members. The
view iteration members return opaque iterators (OPAQUE-RESULT-001). M2 keeps
those signatures and adds or changes only the rows below.

**Signature table** (added or changed in M2).

```buk
module Std.Kernel;   // root (SK2)

@prelude
@builtin_representation(string_view)
export view struct StringView
{
    export func IsEmpty(self): bool;
    export func IsRuneBoundary(self, index: usize): bool;
    export func SliceBytes(self, start: usize, end: usize): StringView fails TextBoundaryError;
}

@prelude
@builtin_representation(span)
export view struct Span[T] requires T: MustDrop
{
    export unsafe func AsPtr(self): Ptr[T];                                  // core (SR33 spelling)
    export func IsEmpty(self): bool;
    export func SplitAt(self, index: usize): (Span[T], Span[T]);            // panics when index > Count
}

@prelude
@move_only
@builtin_representation(mutable_span)
export view struct MutableSpan[T] requires T: MustDrop
{
    export unsafe func AsPtr(self): Ptr[T];                                  // core
    export unsafe func AsMutPtr(change self): MutPtr[T];                     // core
    export func IsEmpty(self): bool;
    export func CopyFrom(change self, source: Span[T]) requires T: Copy;     // core: memcpy
    export func CopyWithin(change self, source: Range[usize], destination: usize) requires T: Copy;   // core: memmove
    export func Fill(change self, value: T) requires T: Copy;                // core: memset or a store loop
}

@prelude
@builtin_representation(view)
export view struct View[T] requires T: MustDrop
{
    export unsafe func AsPtr(self): Ptr[T];                                  // core
}

@prelude
@move_only
@builtin_representation(mut_view)
export view struct MutView[T] requires T: MustDrop
{
    export unsafe func AsMutPtr(change self): MutPtr[T];                     // core
}

@prelude export union Option[T] requires T: MustDrop { None, Some(T) }
@prelude export union Result[T, E] requires T: MustDrop, E: MustDrop { Ok(T), Err(E) }
@prelude export union Never { }

module Std.Kernel.Text;
export struct TextBoundaryError { Kind: TextBoundaryErrorKind; Index: usize; }
export enum TextBoundaryErrorKind { OutOfRange, NotRuneBoundary }
conform StringView to Eq;     // from DECL-VIEWS-001 (`==` replaced TextEquals); M2 moves it onto EqualBytes
conform StringView to Ord;    // new: bytes, through CompareBytes

module Std.Kernel.Scalars;   // generated; each parent and its children share one module
conform[T] Span[T] to Eq requires T: Eq;      // element loop
conform[T] Span[T] to Ord requires T: Ord;    // lexicographic element loop
conform Span[X] to Eq;    // bcmp, for X in the ten integer widths, bool and Rune
conform Span[X] to Ord;   // memcmp, for X in u8 and bool only

// The compiler-owned raw-pointer family gains (T an integer scalar):
//   unsafe Ptr[T].ReadUnaligned(): T  and  unsafe MutPtr[T].ReadUnaligned(): T
```

Paved call sites:

```buk
module Main;   // a package with no [dependencies]: Kernel is implicit

func Overwrite(change target: MutableSpan[u8], source: Span[u8])
{
    target.CopyFrom(source);   // one memcpy; a count mismatch panics
}

export func Main(): i32
{
    let text: StringView = "hello";
    return if text.AsBytes() == "hello".AsBytes() { 42 } else { 1 };
}
```

**Design.**

1. **Members in Buk.** `IsEmpty`, `SplitAt` (two narrowings), `IsRuneBoundary`
   (true for the end index and for the index of a byte outside 0x80–0xBF; false
   past the end) and `SliceBytes` are Kernel source over the cores. `SliceBytes` fails `OutOfRange` when
   `start > end` or `end > ByteLength()`, and `NotRuneBoundary` with the first
   offending index. If DECL-VIEWS-001 kept the `AsPointer` spelling, M2
   renames the view accessors to `unsafe AsPtr`/`AsMutPtr` (SR33). The
   container accessors follow in STD-MEMORY-001.
2. **Bulk primitives** (SR10). Trusted cores, each one row of the member table
   with an inventory entry:
   - `CopyFrom` lowers to `llvm.memcpy` of `Count × size(T)` bytes. The borrow
     law makes the regions disjoint. A count mismatch panics.
   - `CopyWithin` checks `source.Start <= source.End <= Count` and
     `destination + (source.End - source.Start) <= Count`, then lowers to
     `llvm.memmove`. A bad range panics.
   - `Fill` lowers to `llvm.memset` for the one-byte types (`u8`, `i8`,
     `bool`), and for a wider integer whose value is a byte splat, decided on
     the integer value (constant-folded for a constant). Every other type uses a
     store loop. The check never inspects the bytes of an aggregate, whose
     padding is uninitialized (technical 14).
   - Zero-length calls perform no access; `llvm.mem*` with length zero is
     defined for the dangling non-null pointer of an empty span.
   - Panic reasons are attached in M3, when PANIC-REPORT-001 is present.
3. **Byte comparison** (SR10, technical 1). Two internal trusted cores do the
   byte work. `EqualBytes` lowers to `bcmp` where the target library has it
   (glibc) and to `memcmp(...) == 0` otherwise (the MSVC CRT has no `bcmp`).
   `CompareBytes` lowers to `memcmp`.
   - `Equals` takes the byte path for spans of every integer width, `bool` and
     `Rune`, whose equality is bitwise.
   - `Compare` takes the byte path only for `u8` and `bool`, whose order is
     unsigned byte order. Every other element type compares element by
     element; no wider or signed type ever uses memcmp ordering.
   - StringView `Eq` and `Ord` are its bytes through the same cores.
   - The byte paths are child conformances of the generic element-loop parents.
     Specialization is module-sealed (`language/generics-interfaces.md`), so
     the generator emits each parent with its children.
   - If probe P5 fails, the span comparison conformances, parents and children,
     move to M3, where SEALED-INTERFACE-001 supplies generator-emitted
     specializations. StringView `Eq` and `Ord` still land here. No element
     loop ever compares bytes.
4. **Unaligned reads.** The SWAR cores of M4 and the hash byte path of M3 need
   an 8-byte load at any offset. The raw-pointer family gains
   `ReadUnaligned()` for integer scalars, which lowers to an `align 1` load.
   It is a compiler-owned pointer operation with an inventory entry; SR10's
   unchecked access needs no primitive and gets none. Every SWAR core assumes
   a little-endian target, as every admitted target is.
5. **Windows CRT providers** (SR10, F4). `CompilationHost.stackProbeLibraryPaths`
   links `libcmt.lib`/`libvcruntime.lib` of the discovered MSVC toolset, and
   `CompilationHost.compilerRuntimePath` adds the clang builtins. NAT tests
   build and run, on both lanes, a dynamic-length `CopyFrom` (a `memcpy`
   libcall) and a function with a 64 KiB frame (`__chkstk` on Windows; Linux
   needs no probe symbol). The `_fltused` test belongs to STD-TEXT-001 M4.
6. **The implicit Kernel** is DECL-VIEWS-001's (Scope 8, SR8). M2 relies on
   it: every package, `lib/Std.IO` included, sees Kernel without a manifest
   change, and M1's test overlays inherit it.
7. **Preludes** (SR8, M10, OD8).
   - `@prelude` is a compiler-known structural attribute, admitted on an
     exported declaration of any module of an authenticated Std package. A
     user package, a non-exported declaration or an unauthenticated package is
     a diagnostic.
   - The prelude set projects in `.bki`. A package's prelude is the union of
     the sets of its direct dependencies, declared or implicit; it is never
     transitive.
   - Resolution order stays M10: the module's own declarations, then imports,
     then the prelude. A local or imported name shadows a prelude name. A
     proven-redundant explicit import of a prelude name is OD8's canonical-fix
     warning.
   - Kernel's prelude: `Option`, `Result`, `Never`, `Ordering`, `StringView`,
     `Span`, `MutableSpan`, `View`, `MutView`, `Range`, `RangeInclusive` (SR37:
     `for i in 0..count` and a comparator's `Ordering` need no import). SR8's `Allocator` and `AllocError` join
     it when ALLOC-PROTOCOL-001 declares them in Kernel (STD-MEMORY-001 M1).
     The membership principle is SR8's: the names that ordinary signatures use
     in most programs (API A14). GC4's `Copy` and BF-G3's `MustDrop`
     predicates stay compiler builtins in bound position.
8. **The global builtin-name route** shrinks to the language's own types: the
   scalars, `Unit`, `C.*`, the raw-pointer family, `Out`, `OutPtr` and
   `Uninit`. Each Std-declared name leaves it in the milestone where its
   declaration moves: the five views here, `Atomic` in M3, `Allocator` and
   `AllocError` in STD-MEMORY-001 M1, and the containers in their
   STD-MEMORY-001 milestones. `DisjointIndexError` keeps its authentication:
   `GetDisjointMut` fails with it (F29).

**Compiler work.**
- Member-table rows and lowering: the three bulk cores, the two byte
  comparison cores (`EqualBytes`, `CompareBytes`) and `ReadUnaligned`
  (`LlvmPrimitives.fs`, with MIR operators, verifier and loan rows).
- `@prelude` admission in `DeclarationContracts.fs`; the prelude set in
  projection; dependency prelude lookup in `ModuleScope.fs` and
  `DependencyImports.fs`.
- Re-key every consumer of the legacy protocol keys to the authenticated Kernel
  identities (`AuthenticatedProtocolIdentity`, `AuthenticatedTypeIdentity`):
  `Builtins.fs`, `DependencyImports.fs`, `FfiBindgen.fs`,
  `SourceFreeCompilation.fs`, `MirContracts.fs`, `MirVerification.fs`,
  `BodyBinding.fs`, `DeclarationCompletion.fs`, `DeclarationContracts.fs`,
  `FunctionApplications.fs`, `InterfaceBinding.fs`, `TypeDefinitions.fs`,
  `HirCallContracts.fs`, `HirTypes.fs` and `ProjectionDeclarations.fs`.
- The generator emits the span comparison parents with their children (`Eq`
  for every integer width, `bool` and `Rune`; `Ord` for `u8` and `bool`);
  `truth` keeps checking freshness (SB5).

**Deletes.**
- `DependencyImports.compilerKnown`, the hard-coded Option/Never prelude list,
  which the `@prelude` sets replace.
- The source-name resolution of the five view spellings through
  `BuiltinTypeIdentity.tryParse` in `TypeSyntaxBinding.fs`, and their
  reservation in `BindingModel.reservedTypeName`. The representation tags stay
  compiler-owned. Tests that pin the reservation become shadowing cases.
- The `BuiltinProtocolIdentity` cases `Iterator`, `From`, `Result`, `Never`,
  `Rejected` and `Option` with their `buk.protocol/*` keys and inventory rows.
  `Allocator` and `allocatorInterfaceId` stay for ALLOC-PROTOCOL-001.
- Any view spelling arm that probe P3 found, by match arm, and any view member
  DECL-VIEWS-001 kept only because a caller still used it, with that caller
  migrated.

**Migration.**
- A type-directed `bukc fix` canonical fix renames view `AsPointer()` calls to
  `AsPtr()` if DECL-VIEWS-001 kept the old spelling. About 740 corpus lines
  call `AsPointer()` on some receiver; almost all already sit inside reasoned
  unsafe blocks. The compiler names every view call site outside one, and they
  are fixed by hand. If they are more than a handful, the rename splits into its
  own milestone (plan §13).
- A checked-in script removes the explicit `kernel = …` entries from `lib/` and
  `dogfood/` manifests, so Std shows the paved form.
- Corpus headers need no change. The 2,789 headers that list `Std.Kernel`
  remain valid. About 215 cases without a `deps` header use view or container
  names (203 views, 19 containers): the views now come through the implicit
  Kernel's prelude, and the containers keep their global names until
  STD-MEMORY-001. These cases are M2's regression set.

**Landable.** Yes. The views have one owner: the Kernel declarations and their
member table. The prelude has one owner: `@prelude`. The legacy protocol keys
are gone.

### M3. Values, atomics, Range, hashing and keys

Owners: `lib/Std.Kernel` (root, which holds the user-facing functions and value
types under SR37, `Std.Hashing`, generated `Std.Kernel.Scalars`);
`tools/generate-scalars.ps1`; `lib/Std.Sync` and `lib/Std.Runtime` (call sites
only, SR28); `src/Buk.Semantics` (`Builtins.fs`, `AtomicBinding.fs`,
`AtomicSemantics.fs`, `FiniteScalarBinding.fs`, `SemanticModel.fs`,
`RangeBinding.fs`, `RangeIdentity.fs`, `BodyBinding.fs`, `StorageBinding.fs`,
`DeclarationCompletion.fs`, `Meta.fs`); `src/Buk.Mir`;
`src/Buk.Backend.Llvm` (`LlvmAtomics.fs`, `LlvmPrimitives.fs`,
`LlvmTerminators.fs`); projection (`ProjectionGenericBody.fs`,
`ProjectionRehydration.fs`).

**Signature table.**

```buk
module Std.Kernel;   // root: authenticated declarations stay here (SK2, SR4)

@prelude export union Option[T] requires T: MustDrop
{
    None,
    Some(T),
    export func IsSome(self): bool;
    export func IsNone(self): bool;
    export func Map[U, E](take self, must_drop func take transform(take T): U fails E): Option[U] fails E;
    export func AndThen[U, E](take self, must_drop func take next(take T): Option[U] fails E): Option[U] fails E;
    export func UnwrapOr(self, fallback: T): T requires T: Copy;
    export func UnwrapOrElse[E](take self, must_drop func take fallback(): T fails E): T fails E;
    export func Expect(take self, reason: StaticText): T;
    export func Take(change self): Option[T];
}

@prelude export union Result[T, E] requires T: MustDrop, E: MustDrop
{
    Ok(T),
    Err(E),
    export func IsOk(self): bool;
    export func IsErr(self): bool;
    export func Map[U, F](take self, must_drop func take transform(take T): U fails F): Result[U, E] fails F;
    export func MapError[G, F](take self, must_drop func take transform(take E): G fails F): Result[T, G] fails F;
    export func Expect(take self, reason: StaticText): T;
}

export enum Ordering
{
    Less,
    Equal,
    Greater,
    export func Reversed(self): Ordering;
    export func Then(self, other: Ordering): Ordering;                        // self unless Equal (SR39)
    export func ThenWith[E](self, func compare(): Ordering fails E): Ordering fails E;   // evaluated only on Equal
}

export struct WideProduct[T] { High: T; Low: T; }
// scalar member for u32, u64 and usize (a new IntegerNamedOperation, F33):
//   func MultiplyWide(self, other: Self): WideProduct[Self]

export enum LoadOrder { Relaxed, Acquire, SeqCst }
export enum StoreOrder { Relaxed, Release, SeqCst }
export enum RmwOrder { Relaxed, Acquire, Release, AcqRel, SeqCst }
export enum CompareFailureOrder { Relaxed, Acquire, SeqCst }
export union CompareExchange[T] { Exchanged { Previous: T }, Mismatch { Current: T } }
export union WeakCompareExchange[T]
{
    Exchanged { Previous: T },
    Mismatch { Current: T },
    Spurious { Current: T },
}
export sealed interface AtomicValue { }                       // sealed spelling per SEALED-INTERFACE-001
export sealed interface AtomicInteger requires Self: AtomicValue { }

@move_only
@builtin_representation(atomic)
export struct Atomic[T] requires T: AtomicValue
{
    export func Create(value: T): Atomic[T];
    export func Load(self, order: LoadOrder): T;
    export func Store(self, value: T, order: StoreOrder);
    export func Exchange(self, value: T, order: RmwOrder): T;
    export func FetchAdd(self, value: T, order: RmwOrder): T requires T: AtomicInteger;
    export func FetchSub(self, value: T, order: RmwOrder): T requires T: AtomicInteger;
    export func FetchAnd(self, value: T, order: RmwOrder): T requires T: AtomicInteger;
    export func FetchOr(self, value: T, order: RmwOrder): T requires T: AtomicInteger;
    export func FetchXor(self, value: T, order: RmwOrder): T requires T: AtomicInteger;
    export func CompareExchange(self, expected: T, desired: T,
        success: RmwOrder, failure: CompareFailureOrder): CompareExchange[T];
    export func CompareExchangeWeak(self, expected: T, desired: T,
        success: RmwOrder, failure: CompareFailureOrder): WeakCompareExchange[T];
}
export func SpinHint();

export struct Range[T]                                         // authenticated shape unchanged
{
    Start: T;
    End: T;
    export func IsEmpty(self): bool requires T: Ord;
    export func Contains(self, value: T): bool requires T: Ord;
    export func CountChecked(self): Option[usize] requires T: Step;   // replaces TryLength (SR15)
    export func Iter(self): RangeIter[T] requires T: Step;
    export func Reversed(self): RangeIter[T] requires T: Step;        // replaces Rev (SR34)
    export func StepBy(self, stride: usize): RangeIter[T] requires T: Step;
}
export struct RangeInclusive[T]                                // the same six members as Range
{
    Start: T;
    Last: T;
}

export opaque RangeIter[T] requires T: Step                    // no longer authenticated
{
    export func Reversed(take self): RangeIter[T];
    export func StepBy(take self, stride: usize): RangeIter[T];
}
conform[T] RangeIter[T] to Iterator requires T: Step;          // Item = T, Error = Never, .Independent

export interface Hasher
{
    func WriteU64(change self, value: u64);
    func WriteBytes(change self, bytes: Span[u8]);
    func Finish(take self): u64;
}
export interface Hash requires Self: Eq
{
    func Hash[H](self, change hasher: H) requires H: Hasher;
}
export interface Key requires Self: Eq
{
    type Lookup;
    func EqualsLookup(self, key: Self.Lookup): bool;
}
export interface HashKey requires Self: Key + Hash
{
    func HashLookup[H](key: Self.Lookup, change hasher: H) requires H: Hasher;
}
export interface OrderedKey requires Self: Key + Ord
{
    func CompareLookup(self, key: Self.Lookup): Ordering;
}

// Ord gains default members (SR39); the free Min, Max and Clamp are deleted:
//   func Min(take self, take other: Self): Self;                   // self on ties
//   func Max(take self, take other: Self): Self;                   // other on ties
//   func Clamp(take self, take low: Self, take high: Self): Self;  // panics when low > high
module Std.Kernel;   // root (SR37)
export func Swap[T](change left: T, change right: T) requires T: MustDrop;  // trusted place core
export func Replace[T](change place: T, take value: T): T requires T: MustDrop;     // Buk over Swap

module Std.Kernel;   // root (SR37)
export struct Reversed[T] requires T: MustDrop { Value: T; }   // Ord reversed; Eq and Hash forward
export union SearchResult { Found(usize), Missing(usize) }
export union Bound[T] requires T: MustDrop { Included(T), Excluded(T), Unbounded }

module Std.Hashing;
export opaque HashSeed                         // Copy
{
    export func Fixed(value: u64): HashSeed;
    export func HashOf[T](self, value: T): u64 requires T: Hash;
}
export opaque DefaultHasher                    // Copy
{
    export func Create(seed: HashSeed): DefaultHasher;
}
conform DefaultHasher to Hasher;

// The sealed interfaces below are declared in the Kernel root; their scalar
// conformances are generated into Std.Kernel.Scalars (SEALED-INTERFACE-001 G1).
export sealed interface Step requires Self: Ord + Copy
{
    func StepsTo(self, end: Self): Option[usize];        // for end >= self; None above usize
    func ForwardChecked(self, count: usize): Option[Self];
    func BackwardChecked(self, count: usize): Option[Self];
}
export sealed interface Integer requires Self: Step + Hash
{
    func Zero(): Self;
    func CheckedAdd(self, other: Self): Option[Self];
    // M4 adds Parse and ParseRadix.
}
export sealed interface IntegerRange[T] requires T: Integer
{
    func InclusiveBounds(self): Option[(T, T)];          // None when the range is empty
}
// Kernel conforms Range[T] and RangeInclusive[T] to IntegerRange[T] for every
// Integer T; Std.Random's NextInRange (STD-DATA-001 M4) is its first consumer.
// Generated conformances: Step and Integer for the ten integer widths; Hash, Key,
// HashKey and OrderedKey for every integer, bool and Rune; Hash for Span[T] (the
// parent and the Span[u8] child); Eq, Ord, Hash, Key, HashKey and OrderedKey for
// tuples of arity 2 to 4 (behind probe P11).

module Std.Kernel.Text;
conform StringView to Hash;
conform StringView to Key;          // Lookup = StringView
conform StringView to HashKey;
conform StringView to OrderedKey;

// Views forward observation to their payload (SR39): a View item compares and
// hashes like the value it views. DisplayFormat and Debug follow in M4.
conform[T] View[T] to Eq requires T: Eq;
conform[T] View[T] to Ord requires T: Ord;
conform[T] View[T] to Hash requires T: Hash;
```

Paved call sites:

```buk
let widest = widths.Lines.Max(DecimalWidth(total.Lines));
let config = cached.Take().Expect(ConfigPrimed);          // ConfigPrimed is a text constant
for index in (0..count).Reversed() { Visit(index); }
let previous = permits.FetchSub(1, .AcqRel);
let digest = HashSeed.Fixed(TestSeed).HashOf(("ab", 3));
```

**Design.**

1. **Values** (SR15). The SR15 receivers are exact. Map, AndThen and Take pass
   the payload on, so they admit MustDrop payloads. `UnwrapOr` is Copy-only.
   `Result.Expect` discards an `Err` payload, which must therefore be
   obligation-free. `Option.Replace` is not added: Kernel `Replace` covers it
   (SR15, API B6). Members sit in their declarations in the root module,
   because inherent members are declared only inside their type.
   - `Min` returns `left` on `Equal` and `Max` returns `right`, so the pair
     returns both values. The bound is `Ord`, as SR15 states.
     STD-MINMAX-001's `Ord + Copy` form is superseded, and its Copy-bound fail
     case becomes the MustDrop-permission fail case.
   - `Swap` is one trusted core (`buk.trusted/place-swap`): no source form moves
     out of a Change place. `Replace` is Buk:
     `var slot = take value; Swap(change place, change slot); return take slot;`.
   - `Reversed[T]`, `SearchResult` and `Bound[T]` are SR15's new types. Their
     Eq and Hash are derived through the landed DERIVE-001, and Debug once
     DERIVE-002 has landed, M5 at the latest; `Reversed[T]`'s `Ord` is
     written by hand. Option and Result already derive Eq and Ord (RS9, landed
     in ERA1) and get Hash and Debug the same way, and Ordering gets Ord and Debug (its
     Eq and Hash are intrinsic). Std does not hand-write derivable
     conformances (TEXT-DEBUG-001's policy).
2. **Panic reasons** (SR16). Every Kernel panic site carries a static reason
   named as a text constant: `Expect` (the caller's reason), the `CopyFrom`
   count mismatch, `CopyWithin` and `SplitAt` ranges, `StepBy(0)`, `Clamp`
   with `low > high`, `Choices.Below(0)`, and from M4 on `ParseRadix` with
   a radix outside 2–36, an empty `Split` separator and `Sum` overflow. Bounds,
   overflow and division panics carry PANIC-REPORT-001's built-in reasons.
3. **Atomics** (SR4, SK2).
   - The family moves into the Kernel root, where authenticated declarations
     live. `AtomicValue` and `AtomicInteger` are created here; they exist only
     in Foundation today (F8). Their conformances are intrinsic: `bool` and
     every integer width are lock-free on every admitted target, so the
     operations are nonblocking and need no Thread capability (API B16).
   - Foundation's `IsAlwaysLockFree` is not declared: under SR4 it would always
     be true.
   - `FetchSub`, `FetchAnd`, `FetchOr` and `FetchXor` lower to `atomicrmw sub`,
     `and`, `or` and `xor`, wrapping like `FetchAdd`, for integers only.
     ATOMIC-SUB-001's `Decrement` is dropped (SR4).
   - `AtomicSemantics` keeps the valid order and strength pairs.
   - `SpinHint()` lowers to `pause` on x86-64 (`yield` when ARM64 is
     admitted).
   - Fate of the compiler identities:
     - the `buk.builtin/Atomic` identity is replaced by the Kernel declaration
       with `@builtin_representation(atomic)`, in the builtin-declared class
       and keyed as DECL-VIEWS-001 keys the views;
     - the `Atomic` spelling leaves the `BuiltinTypeIdentity` name route and
       its reservation; the representation tag stays compiler-owned, as for
       the views;
     - `AtomicBinding.prepare`'s spelling match is deleted, and the member
       table binds each bodyless member to its `AtomicOperation`;
     - order-literal authentication (`AtomicBinding.orderValue`,
       `AtomicSemantics.authenticateCases`) stays, re-keyed;
     - SEM302 names `Std.Kernel`.
4. **`MultiplyWide`** (SR10, F33). A new `IntegerNamedOperation`
   (`IntegerMultiplyWide`, encoded `multiply-wide`) for `u32`, `u64` and
   `usize`. It zero-extends both operands to the double width, multiplies, and
   splits the product into `WideProduct { High, Low }`.
5. **Range in Buk.**
   - `Step` and `Integer` are sealed; the generator emits their conformances for
     the ten integer widths. Range endpoints of any other type keep `IsEmpty`
     and `Contains` through `Ord`.
   - `RangeIter[T]` keeps its name. Its hidden state is the next value, the
     last value, the stride, the direction and an exhausted flag. Advancing
     measures the remaining distance with `StepsTo` and moves with
     `ForwardChecked`/`BackwardChecked`, so no endpoint arithmetic overflows.
   - An inclusive range ending at the type maximum stops before an increment
     would overflow. A reversed empty range never decrements a minimum.
     `StepBy(0)` panics. Signed domains never take negative strides.
   - Reversing a stepped iterator yields the stepped sequence in reverse; its
     first value is `Start + stride × ⌊(count − 1)/stride⌋`, computed through
     `StepsTo`. Stepping a reversed iterator steps the reversed sequence.
   - `CountChecked` is `None` only when the count exceeds `usize` (a full
     inclusive 64-bit range).
   - Slice classification is unchanged.
   - STR gate S3: `for i in 0..n` keeps today's O2 loop shape.
6. **The first half of the `for` re-key.** Deleting the range route removes the
   syntactic range test from the `for` classification
   (`RangeBinding.isIteratorSyntax`). Spelling cannot replace it:
   `(0..n).Reversed()` has no recognizable form. M3 therefore binds the `for`
   source before classifying it, and advances any source whose type conforms
   to Iterator directly. So `for i in 0..n` calls `Range.Iter()`, and
   `for i in (0..n).Reversed()` advances the `RangeIter`. The remaining
   spelling and builtin-kind rules stay until M5 completes the re-key.
7. **Hashing** (SR13).
   - `Hash[H]` and every `Hasher` slot are `noalloc`. `Finish` consumes the
     hasher (API B8).
   - Generated conformances: every integer hashes its two's-complement bits
     widened to 64 bits (sign-extended for signed widths) with one `WriteU64`;
     `bool` and `Rune` hash their numeric value the same way.
   - StringView hashes its byte length with `WriteU64`, then its bytes with
     `WriteBytes`, so `("ab", "c")` and `("a", "bc")` write different
     sequences.
   - `Span[T]` hashes its count, then each element; the `Span[u8]` child
     conformance hashes the count, then one `WriteBytes`.
   - Tuples of arity 2 to 4 hash their elements in order (generated, behind
     probe P11).
   - Tag-only enums hash their discriminant through the method-generic
     synthesizer (F22).
8. **`DefaultHasher`** follows foldhash's quality variant (technical 39 wording):
   `Fold(x, y)` is `high ^ low` of `x.MultiplyWide(y)`; integer writes fill a
   128-bit sponge absorbed by one `Fold(low ^ accumulator, high ^ k0)`; a byte
   write rotates the accumulator right by the length, then consumes 16 bytes
   per fold (short input as overlapping edge reads, long input in independent
   lanes); `Finish` absorbs the remaining sponge and applies one extra fold.
   - The sponge is two `u64` words and a bit count, because Buk has no `u128`.
     `WriteU64` fills the low word, then the high word, and a third write
     folds.
   - Per-hasher keys are derived from the seed by folding it with fixed nonzero
     constants; the raw seed is never a multiplier (technical 15). So
     `HashSeed.Fixed(0)` does not collapse integer hashes.
   - The constants are foldhash's π-digit constants, named by role in
     `Std.Hashing` (D5).
   - Overlapping edge reads use `ReadUnaligned`. Long input uses four lanes of
     16 bytes, as foldhash does.
   - `HashSeed.Fixed(value)` follows foldhash's fixed state.
     `HashSeed.Fresh()`, ProcessSeed folded with FreshIdentity, arrives in
     STD-COLLECTIONS-001 M1, over the cells of STD-MEMORY-001 M3 (SR11, SR13).
   - The threat model is SR13's: per-map seeds defeat precomputed collision
     sets, not adaptive attackers. Iteration order is never a contract.
9. **Keys** (SR27).
   - `Key` holds the query type and `EqualsLookup`; `HashKey` adds
     `HashLookup` and `OrderedKey` adds `CompareLookup` (SR27), so an ordered
     key need not be hashable.
   - The generator emits `Key`, `HashKey` and `OrderedKey` for every integer,
     `bool` and `Rune` with `Lookup = Self`; StringView conforms with
     `Lookup = StringView`.
   - Tuples of arity 2 to 4 use `Lookup = (A.Lookup, B.Lookup, …)`, comparing
     and hashing component by component.
   - Tag-only enums, which have intrinsic Eq and Hash, get an intrinsic `Key`
     with `Lookup = Self` from the same synthesizer.
   - The law is stated in `language/types.md`: for `k: K` and `q: K.Lookup`,
     `k.EqualsLookup(q)` implies that `k.Hash(change h)` and
     `K.HashLookup(q, change h)` write the same sequence, and that
     `k.CompareLookup(q)` agrees with `Compare` on the corresponding keys.
10. **Derive synthesizers.** DERIVE-001 landed in ERA1, so its `Hash` derive
    targets today's `HashState` surface. M3 is the sole owner of moving that
    synthesizer to `Hash[H]` (F22) and of adding `@derive(Key)`, because M3
    deletes `HashState` and keeping it for a later slice would be a parallel
    route (coordinator ruling BP-R71). The derive sets `Lookup = Self` and
    implements `EqualsLookup` through `Eq`; it also gives `HashKey` (through
    `Hash`) when the type has Hash and `OrderedKey` (through `Ord`) when it has
    Ord (SR27). DERIVE-002 covers only Debug and Clone.

**Compiler work.**
- `Builtins.fs`:
  - `AuthenticatedTypeIdentity` re-keys the six order and result rows from
    `("Buk.Std.Sync", "Std.Sync")` to `("Buk.Std.Kernel", "Std.Kernel")`;
  - `AuthenticatedTypeShape` cases gain payload field names, so the
    compare-exchange shapes check `Previous` and `Current`;
  - the `HashStateType` and `RangeIterType` rows and shapes are deleted, and a
    `WideProductType` row is added;
  - `AuthenticatedProtocolIdentity` adds `Hasher`, `Key`, `HashKey`, `OrderedKey`,
    `AtomicValue` and `AtomicInteger`.
- Atomics: `AtomicSemantics.fs` gains the four operations; `LlvmAtomics.fs`
  lowers them; HIR and MIR verification and projection rehydration admit them
  (ATOMIC-SUB-001's design notes).
- `IntegerMultiplyWide` in `SemanticModel.fs`, `FiniteScalarBinding.fs`,
  `Meta.fs` and `LlvmPrimitives.fs`.
- The `SpinHint` and place-swap cores.
- Hashing: the enum `Hash` synthesizer in `DeclarationCompletion.fs` and its
  `FiniteScalarBinding.fs` mixing become the method-generic synthesizer; the
  intrinsic enum `Key`; the derive synthesizers of design item 10.
- The `for` classification change of design item 6.

**Deletes.**
- Hashing: `HashState` (`lib/Std.Kernel/src/kernel.buk`); the
  `IntegerHashSeed` and `IntegerHashMix` named operations with their binder
  arms, MIR operators, verifier rows, projection encodings and the mixer
  lowering in `LlvmPrimitives.fs`.
- Range: `RangeBinding.tryUnaryMethod`, `tryContains`, `tryStepBy`, `query`,
  `containsBool`, `stepBy`, `isRangeValueOrIteratorSyntax` and
  `isIteratorSyntax`; `RangeIdentity.tryIterShape` and `IterShape`; the
  operators `BoundRangeIsEmpty`, `BoundRangeTryLength`, `BoundRangeIter`,
  `BoundRangeIterNext`, `BoundRangeIterRev`, `BoundRangeContains`,
  `BoundRangeIterStepBy`, their HIR twins and `MirRangeIsEmpty`,
  `MirRangeTryLength`, `MirRangeIter`, `MirRangeIterNext`, `MirRangeIterRev`,
  `MirRangeContains`, `MirRangeIterStepBy`, with their loan, effect and
  verification rows, projection encodings and lowering; `writesRangeIterCursor`
  in `BodyBinding.fs`. Slice classification (`topLevelRangeOperator`,
  `exclusiveSliceSource`, `slice`, `partition`, `classifyBracketItem`,
  `isSliceSyntax`) stays. Deletion goes by match arm, never by line range
  (F28).
- `RangeTests.fs` cases that pin the deleted operators. Its behavior cases move
  to Kernel `@test` suites or corpus cases first.
- Atomics: the atomic vocabulary in `lib/Std.Sync/src/sync.buk`; the three
  usize-maximum constants of `lib/Std.Runtime/src/runtime.buk`
  (`ClaimedPermitDelta`, `ReleasedSenderDelta`, `DequeuedItemDelta`) and their
  five `FetchAdd` decrements.
- `Min(i32, i32)` and `Max(i32, i32)` in `Std.Kernel.Functions`.

**Migration.** A checked-in script, reviewers can rerun:
- `import Std.Sync.{LoadOrder, …}` becomes `import Std.Kernel.{…}`, and `Atomic`
  is imported where `Atomic[` appears (57 corpus files, Std.Sync, Std.Runtime
  and 9 test and fixture files);
- a corpus `deps` entry for `Std.Sync` is dropped when atomics were its only use;
- a type-directed `bukc fix` rewrites positional `Exchanged(x)`/`Mismatch(x)`
  patterns as named payloads (2 files).
The five runtime decrements become `FetchSub` with named constants, by hand;
runtime behavior does not change (SR28). `Rev` and `TryLength` have no callers
outside `RangeTests.fs`.

**Landable.** Yes. Atomics, Range and hashing each have one owner in Kernel, and
their compiler routes are deleted. If STR gate S3 fails, the Range part stops
(see Exit) and M3 lands without it.

**Clone and ToOwned move into Kernel** (plan §2). Today `export interface
Clone` and `export interface ToOwned` are declared in `Std.Memory`
(`lib/Std.Memory/src/memory.buk`). M3 declares both in the `Std.Kernel` root
with the same members, re-points every conformance (and DERIVE-002's Clone
derive, if it has landed; otherwise DERIVE-002's Clone half targets the Kernel
declaration) to the Kernel declarations, and deletes the
`Std.Memory` declarations in the same milestone; Kernel's `AllocError` and
`Allocator` already make them expressible there. Callers migrate through the
M3 script (imports only). No alias stays in Std.Memory.

### M4. Algorithms and text kernels

Owners: `lib/Std.Kernel` (root members as thin shells; core modules
`Std.Kernel.Spans`, `Std.Kernel.Bytes`, `Std.Kernel.Text`, `Std.Kernel.Numbers`;
`Std.Kernel.Format`; new `Std.Kernel.Sources`); `tools/generate-scalars.ps1`;
`src/Buk.Semantics`, `src/Buk.Mir` and `src/Buk.Backend.Llvm` (deleting the
span-iteration route); `bench/std` programs (STD-HARNESS-001's tree);
`lib/Std.Memory` (the free `WriteRune` callers).

**Signature table.**

```buk
module Std.Kernel;   // root members are thin shells over the core modules

export view struct Span[T] requires T: MustDrop
{
    export func Contains(self, value: T): bool requires T: Eq;
    export func IndexOf(self, value: T): Option[usize] requires T: Eq;
    export func LastIndexOf(self, value: T): Option[usize] requires T: Eq;
    export func IndexOfAny[const K: usize](self, values: [T; K]): Option[usize] requires T: Eq;
    export func CountOf(self, value: T): usize requires T: Eq;
    export func StartsWith(self, prefix: Span[T]): bool requires T: Eq;
    export func EndsWith(self, suffix: Span[T]): bool requires T: Eq;
    export func Find(self, needle: Span[T]): Option[usize] requires T: Ord;
    export func FindLast(self, needle: Span[T]): Option[usize] requires T: Ord;
    export func BinarySearch(self, target: T): SearchResult requires T: Ord;
    export func BinarySearchBy[E](self, func change compare(T): Ordering fails E): SearchResult fails E;
    export func BinarySearchByKey[K, E](self, key: K, func change extract(T): K fails E): SearchResult fails E
        requires K: Ord + Copy;
    export func Reversed(self): opaque Iterator[Item = View[T]];
}

export view struct MutableSpan[T] requires T: MustDrop
{
    export func Sort(change self) requires T: Ord;
    export func SortBy[E](change self, func change compare(T, T): Ordering fails E) fails E;
    export func SortByKey[K, E](change self, func change extract(T): K fails E) fails E requires K: Ord + Copy;
    export func Reverse(change self);
    export func RotateLeft(change self, count: usize);   // panics when count > Count
    export func RotateRight(change self, count: usize);
    export func Swap(change self, first: usize, second: usize);
}

export view struct StringView
{
    export func FromBytes(bytes: Span[u8]): StringView fails Utf8Error [backed_by(result, bytes)];
    export func StartsWith(self, prefix: StringView): bool;     // exists from DECL-VIEWS-001; moves onto the byte cores
    export func EndsWith(self, suffix: StringView): bool;
    export func Contains(self, needle: StringView): bool;       // exists from DECL-VIEWS-001; moves onto Two-Way
    export func Find(self, needle: StringView): Option[usize];
    export func FindLast(self, needle: StringView): Option[usize];
    export func Split(self, separator: StringView): opaque Iterator[Item = StringView];   // empty separator panics
    export func SplitOnce(self, separator: StringView): Option[(StringView, StringView)];
    export func SplitOnceLast(self, separator: StringView): Option[(StringView, StringView)];
    export func SplitWhitespace(self): opaque Iterator[Item = StringView];        // runs of the Trim White_Space set; no empty pieces
    export func SplitAsciiWhitespace(self): opaque Iterator[Item = StringView];   // runs of space, \t, \n, \v, \f, \r
    export func SplitWhere[E](self, func change separator(rune: Rune): bool fails E)
        : opaque Iterator[Item = StringView, Error = E];                          // each matching rune separates
    export func Lines(self): opaque Iterator[Item = StringView];
    export func Trim(self): StringView;
    export func TrimStart(self): StringView;
    export func TrimEnd(self): StringView;
    export func TrimAscii(self): StringView;                                       // the SplitAsciiWhitespace set
    export func StripPrefix(self, prefix: StringView): Option[StringView];
    export func StripSuffix(self, suffix: StringView): Option[StringView];
    export func Runes(self): opaque Iterator[Item = Rune];
    export func RuneIndices(self): opaque Iterator[Item = (usize, Rune)];
    export func RuneCount(self): usize;
    export func Utf16UnitCount(self): usize;
    export func EncodeUtf16(self, change into: MutableSpan[u16]): usize fails CapacityError;
}

module Std.Kernel.Text;   // exported caller-buffer cores for Sys and Platform (measure, then fill)
export struct Utf8Error { Kind: Utf8ErrorKind; Index: usize; }   // Index: length of the valid prefix
export enum Utf8ErrorKind { InvalidSequence, Truncated }
export struct Utf16Error { Index: usize; }                        // index of the unpaired surrogate
export struct Wtf8Error { Index: usize; }
export func Utf8ByteLengthOfUtf16(units: Span[u16]): usize fails Utf16Error;
export func DecodeUtf16(units: Span[u16], change into: MutableSpan[u8]): StringView
    fails Utf16Error | CapacityError [borrows(result, into)];
export func Wtf8ByteLength(units: Span[u16]): usize;
export func EncodeWtf8(units: Span[u16], change into: MutableSpan[u8]): usize fails CapacityError;
export func Utf16UnitCountOfWtf8(bytes: Span[u8]): usize fails Wtf8Error;
export func DecodeWtf8(bytes: Span[u8], change into: MutableSpan[u16]): usize fails Wtf8Error | CapacityError;

module Std.Kernel.Scalars;   // generated: Integer gains, for the ten widths
//   func Parse(text: StringView): Self fails NumberParseError;
//   func ParseRadix(text: StringView, radix: u32): Self fails NumberParseError;   // radix 2–36, else panic
// and DisplayFormat conformances become thin shells over Std.Kernel.Numbers.

module Std.Kernel;   // root: the protocol generic code parses through (SR39)
export interface Parse
{
    type Error;
    func Parse(text: StringView): Self fails Self.Error;
}
// Every integer width conforms with Error = NumberParseError (generated); f32 and
// f64 follow in STD-TEXT-001 M4. `u16.Parse(field)` keeps its static spelling.

module Std.Kernel.Numbers;
export struct NumberParseError { Kind: NumberParseErrorKind; Index: usize; }
export enum NumberParseErrorKind { Empty, InvalidDigit, OutOfRange }
// Float parsing (STD-TEXT-001 M4) uses the same kinds: Empty for no digits,
// InvalidDigit at the first byte that cannot continue the grammar (ByteLength
// for a truncated number); floats never report OutOfRange.

module Std.Kernel.Format;
export interface TextWriter
{
    type Error;
    func Write(change self, text: StringView) fails Self.Error;
    func WriteRune(change self, rune: Rune) fails Self.Error;        // default: one Write of the encoded rune
    func WriteLine(change self, text: StringView) fails Self.Error;  // default: Write, then the line feed
}
// Hex and Binary stay, rewritten over the radix core, until STD-TEXT-001 M3 (SR17, SR34).
conform[T] View[T] to DisplayFormat requires T: DisplayFormat;   // SR39: views format as their payload
conform[T] View[T] to Debug requires T: Debug;
conform[T] View[T] to TextSource requires T: TextSource;      // String.Join(names.Iter(), ", ", in:)

module Std.Kernel.Sources;   // SR32
export interface TextSource
{
    func AsView(self): StringView [borrows(result, self)];
    // defaults: StartsWith, EndsWith, Contains, Find, FindLast, Split, SplitOnce, SplitOnceLast,
    // SplitWhitespace, SplitAsciiWhitespace, SplitWhere, Lines, Trim, TrimStart, TrimEnd,
    // TrimAscii, StripPrefix, StripSuffix, Runes, RuneIndices, RuneCount, IsRuneBoundary,
    // SliceBytes, Utf16UnitCount and EncodeUtf16, each forwarding to self.AsView()
}
export interface SpanSource[T]
{
    func AsSpan(self): Span[T] [borrows(result, self)];
    // defaults: Contains, IndexOf, LastIndexOf, IndexOfAny, CountOf, StartsWith, EndsWith, Find,
    // FindLast, BinarySearch, BinarySearchBy, BinarySearchByKey and Reversed, with the view's bounds
}
export interface MutableSpanSource[T]       // no SpanSource requirement: a Deque is mutable-contiguous only on demand
{
    func AsMutableSpan(change self): MutableSpan[T] [borrows(result, self)];
    // defaults: Sort, SortBy, SortByKey, Reverse, RotateLeft, RotateRight, Swap, Fill, CopyFrom, CopyWithin
}
conform[T] MutableSpan[T] to MutableSpanSource[T];   // a plain span passes where an owner does
conform[T] MutableSpan[T] to SpanSource[T];   // MutableSpan reaches the read algorithms through the defaults
conform[T, const N: usize] [T; N] to SpanSource[T];          // SR38: an array literal passes where a span source is taken
conform[T, const N: usize] [T; N] to MutableSpanSource[T];
conform StringView to TextSource;                              // so a TextSource parameter takes a literal
```

Paved call sites:

```buk
scores.Sort();                                      // a MutableSpan, or any MutableSpanSource owner
let slot = names.BinarySearch(wanted);
for line in text.Lines() { try Report(line); }
let port = try u16.Parse(field);
let name = try StringView.FromBytes(bytes);
try output.WriteLine("done");
```

**Design.** The algorithm cores live in the named core modules and are written
once over views (SR26). Root members and forwarding defaults are thin shells.
Element-moving cores use unsafe pointer operations and do not wait for
GENERIC-PANIC-EDGE-001. That row admits the safe generic element writes the
shells and the forwarding defaults use. Unchecked element access inside a core
is ordinary unsafe Buk over the pointer family: its reason names the proved
bound, and the core's MEAS row records the cost of the checked form (SR10).

1. **Unstable sort**: pdqsort (Peters 2021), following plan §10 and technical
   38 and 4.
   - A whole-input run check runs first: an input that is already sorted, or
     strictly descending, is finished in O(n), the latter by one `Reverse`
     (ipnsort, Rust 1.81).
   - Insertion sort at or below `SmallSortThreshold` (20).
   - Median-of-three pivots, and the ninther above `NintherThreshold` (128).
   - Partition-left when the element before the range is not less than the
     pivot: the elements equal to the pivot go left and are skipped, so many
     equal keys sort in linear time.
   - A partition is unbalanced when either side holds fewer than n/8 elements.
     After each unbalanced partition, a few elements at fixed positions of each
     side are swapped (pattern breaking). After more than ⌊log2 n⌋ unbalanced
     partitions, that range is heapsorted.
   - Partial insertion sort (at most `PartialInsertionLimit`, 8, moves) when a
     balanced partition moved nothing.
   - Comparators are `func(T, T): Ordering`. Every algorithm that holds an
     element outside the span (an insertion hole) keeps a cleanup guard that
     writes it back, so a comparator Panic or typed failure leaves every
     element initialized exactly once. A comparator that is not a strict weak
     order never causes an out-of-bounds access: no scan relies on a sentinel,
     and the result is an unspecified permutation (technical 4).
   - `SortByKey` requires `K: Ord + Copy`; borrowed keys wait for callable
     result relations (API B4).
   - `Sort` is generic, because its loop compares `T`; SB15 exempts loops that
     need their type parameters. There is no stable sort in Kernel: it
     allocates (SB2). `SortStable`, `SortStableBy` and `SortStableByKey` land
     with List in STD-MEMORY-001 M5.
   - O(n log n) worst case; O(1) extra space apart from the bounded recursion.
2. **Binary search.** Branchless lower bound (Khuong and Morin 2017). With
   `precedes(i)` meaning that element i compares `Less` than the target:
   `base = 0; size = n; while size > 1 { half = size / 2; base = if
   precedes(base + half) { base + half } else { base }; size -= half; }`. The
   lower bound is `base + 1` when `n > 0` and `precedes(base)`, else `base`.
   One comparison at the lower bound then gives `Found(lower)` for the first
   equal element, or `Missing(lower)`, the insertion index that keeps the
   order. That is about ⌈log2 n⌉ + 2 comparisons, with no data-dependent
   branch in the loop.
3. **Byte kernels** (`Std.Kernel.Bytes`). The Span search members call through
   an internal interface, `ElementScan`. Its parent conformance
   `conform[T] Span[T] to ElementScan requires T: Eq` runs the element loops of
   `Std.Kernel.Spans`; its generated children for `Span[u8]`, `Span[i8]` and
   `Span[bool]` run the byte kernels below. Parent and children share the
   generated module (module-sealed specialization).
   - `IndexOf(byte)`: an eight-byte SWAR has-zero-byte test on
     `word ^ broadcast(byte)`; its lowest flagged byte (trailing zeros,
     little-endian) is the first match (technical 2).
   - `CountOf(byte)` takes the popcount of the carry-free exact mask
     `~(((v & 0x7F7F7F7F7F7F7F7F) + 0x7F7F7F7F7F7F7F7F) | v | 0x7F7F7F7F7F7F7F7F)`,
     because the has-zero-byte test can also flag a byte equal to `byte ^ 1`
     directly above a true match (technical 2). There is never a
     `Count(byte)` overload (API B2).
   - `LastIndexOf` scans backward with the exact zero-byte mask (the
     has-zero-byte test's false positives lie above a true match, where a
     backward scan looks first); `IndexOfAny`'s reverse form does the same
     (technical 3).
   - `IndexOfAny` ORs the has-zero masks of up to three bytes, which is exact
     for the first match; more than three bytes use a 256-bit membership table.
   - `Find` runs Two-Way (Crochemore and Perrin 1991) with its critical
     factorization: the later split of the two maximal-suffix computations
     (one per order), the period, and the memory of the periodic case.
   - For bytes, `Find` is prefiltered by `IndexOf` of the needle's rarest byte
     (by a fixed byte-frequency rank, as the Rust `memchr` crate does), with
     Two-Way's memory reset after every prefilter skip and the prefilter
     disabled when it stops skipping (technical 60). A one-byte needle is
     `IndexOf`. O(n + m) time, O(1) space.
   - `FindLast` runs Two-Way on the reversed needle with its own critical
     factorization (technical 3).
   - `Find` and `FindLast` need `T: Ord`, because the factorization compares
     elements.
   - Word loads use `ReadUnaligned`, and tails use overlapping loads.
   - Every constant is named (D5).
4. **Rearranging.** `Reverse` swaps from both ends. `RotateLeft` and
   `RotateRight` use three reversals (O(n) moves, O(1) space). `Swap` panics
   when an index is out of bounds and does nothing when the indices are equal.
5. **UTF-8** (`Std.Kernel.Text`).
   - `FromBytes` skips ASCII eight bytes at a time (`(word & 0x8080808080808080)
     == 0`), then validates each sequence against the Unicode Table 3-7 ranges
     through a lead-byte class table.
   - It fails `InvalidSequence` or, for an incomplete sequence at the end of
     input, `Truncated`. `Index` is the length of the longest valid prefix.
     The error takes SR19's `{ Kind, Index }` shape.
   - `RuneCount` subtracts the count of continuation bytes, by SWAR popcount of
     `w & ~(w << 1) & 0x8080808080808080`.
   - `Runes` and `RuneIndices` decode trusted UTF-8 and are Direct with
     `Error = Never`; offsets are bytes.
   - One Kernel encoder replaces `RuneText` in `Std.Kernel.Format`.
6. **Transcoding** (technical 5 wording). UTF-8 ↔ UTF-16 round-trips every
   scalar, and UTF-16 → UTF-8 rejects every unpaired surrogate with its index.
   WTF-8 ↔ UTF-16 round-trips every scalar and every unpaired surrogate, and a
   surrogate pair always becomes one 4-byte sequence, never two 3-byte ones.
   - `DecodeWtf8` rejects an encoded lead surrogate followed directly by an
     encoded trail surrogate as ill-formed WTF-8.
   - The join rule for later OsString concatenation, which STD-PLATFORM-002
     implements, is: a trailing encoded lead surrogate and a leading encoded
     trail surrogate merge into one 4-byte sequence.
   - Every function measures first or fills a caller buffer, and fails
     `CapacityError` without writing when the buffer is too small (SR6).
7. **StringView members.**
   - `StartsWith`, `EndsWith` and `Contains` use the byte cores. `Find` and
     `FindLast` return byte offsets.
   - `Split` yields the pieces between separators, including empty pieces at
     the edges. An empty separator panics.
   - `Lines` ends a line at LF and removes a CR directly before it; a final
     line without LF is yielded; a trailing LF adds no empty line; a lone CR is
     content.
   - `Trim`, `TrimStart` and `TrimEnd` remove the 25 Unicode `White_Space`
     scalars, held as one named table: U+0009–U+000D, U+0020, U+0085, U+00A0,
     U+1680, U+2000–U+200A, U+2028, U+2029, U+202F, U+205F and U+3000.
   - Graphemes and every other data-dependent operation belong to Std.Unicode
     (SR7, STD-TEXT-001).
8. **The view iterators move into Kernel source** (RELATION-SOURCE-001).
   - The implementers of `Span.Iter`, `MutableSpan.Iter`, `MutableSpan.Mut`
     and `Span.Reversed` live in `Std.Kernel.Spans`; those of `Split`,
     `Lines`, `Runes` and `RuneIndices` in `Std.Kernel.Text`. All are
     `internal`.
   - Their relations are stated in source: `.StableShared` for shared items,
     `.ExclusiveLend` for `Mut` until CORE-ITER-PARTITION-001 admits
     `.ExclusivePartition`, and `.Independent` for runes.
   - The signatures do not change: they were opaque from M2 (IT6).
   - STR gate S4: `for x in span` keeps today's O2 loop shape.
9. **Integer text** (SR19; `Std.Kernel.Numbers`).
   - Formatting: one non-generic `u64` core and one `i64` core. The `i64` core
     formats the magnitude through the `u64` core, using a wrapping negation for
     the minimum. Digits are written backward from a 200-byte `DigitPairs`
     table into a fixed buffer. A `u64` value is split at 10^8 into `u32`
     chunks, which are formatted with `u32` arithmetic.
   - The result is an internal `IntegerText` value with `Text(self):
     StringView`. This closes TEXT-DEBUG-001's adoption item: the cores no
     longer fill a caller's buffer.
   - Hex and Binary use one radix core.
   - Parsing: the grammar is an optional `+` or `-`, then one or more ASCII
     digits (SR19). No whitespace, underscores or prefixes are accepted;
     leading zeros are.
   - On an unsigned type, a `-` sign fails `InvalidDigit` at index 0, as in
     Rust, and `-0` is not an unsigned spelling. The owner ratified this grammar
     choice with SR19 on 15 October 2026.
   - `Empty` is reported when there are no digits; its `Index` is where digits
     were expected (0 for `""`, 1 for `"+"`). `InvalidDigit` gives the index of
     the offending byte, and `OutOfRange` the index of the digit whose
     accumulation overflowed.
   - Decimal runs use the SWAR eight-digit path: an eight-digit check, then the
     three-step multiply-add conversion (Lemire's
     `parse_eight_digits_unrolled`). Leading zeros are skipped. The magnitude
     accumulates in `u64`, unchecked for the first 19 significant digits and
     checked (`CheckedMul`, `CheckedAdd`) from the 20th on; the sign applies
     afterwards. Every type checks its own range during the scan, so
     `OutOfRange` reports the index of the first digit at which the value left
     that range, for narrow types too.
   - `ParseRadix` accepts digits `0–9` and `a–z` in either case for radix 2 to
     36, and panics outside that range.
   - The generated `DisplayFormat` conformances of every width are thin shells
     over these cores; the ten hand-written ones are deleted.
   - `PanicReport` and `SourceLocation` (PANIC-REPORT-001) gain DisplayFormat
     and Debug here: the `<reason> at <file>:<line>:<column>` form and the
     location alone.
10. **TextWriter defaults** (SR17; DEFAULT-WITNESS-IDENTITY-001,
    GENERIC-EFFECT-001).
    - `TextWriter` keeps one required member. `WriteRune` and `WriteLine` are
      defaults.
    - Inherent members of the same name are conformance overrides, for example
      Platform `Output.WriteLine`.
    - The free `WriteRune` is deleted. `Print` and `PrintLine` arrive with
      INTERP-002 (before STD-TEXT-001 M3).
    - A `noalloc` body may call `value.Display(change writer)` for every Kernel
      conformance.
11. **Forwarding interfaces** (SR32).
    - The default members forward to the one view algorithm with its relation
      facts (RELATION-SOURCE-001); the method-generic ones need
      IFACE-GENERIC-DEFAULT-001.
    - `MutableSpan[T]` conforms to `SpanSource[T]`, so its read algorithms are
      the Span algorithms.
    - Owners adopt the interfaces in their sprints (adoption list): String, the
      builders, OsString and Path conform to `TextSource`; List, OwnedArray,
      SmallList and Deque conform to the span forms.
    - This sprint proves the interfaces with test owner types.
12. **Inlining** (INLINE-CAPSULE-001). The small non-generic Kernel functions in
    the STR table ship inlinable bodies in `.bki`, so callers in other
    packages make no external call.
13. **Unsafe core modules** (SR26). `Std.Kernel`'s manifest lists under
    `[unsafe] modules`:
    - the root (the view and Atomic declarations and their unsafe members);
    - `Std.Kernel.Spans` (sort holes, element moves, the span iterators);
    - `Std.Kernel.Bytes` (word loads);
    - `Std.Kernel.Text` (trusted UTF-8 construction, transcoding);
    - `Std.Kernel.Numbers` (digit text as trusted UTF-8);
    - `Std.Hashing` (edge reads).

    The profile's example module `Atomics` is the root here (SR4, SK2).
    `Std.Cells` joins the list with RAWCELL-001 in STD-MEMORY-001 M1.
    `Std.Kernel.Format` keeps a ratchet exemption for its trusted digit text
    until this milestone moves the integer and rune cores out of it. Std lint
    rejects unsafe code anywhere else, and every unsafe block's reason names
    its invariant and where it is established.

**Compiler work.** Delete the span-iteration route once the Kernel
implementers state their relations in source: `BoundSpanIter`,
`BoundMutableSpanIter`, `BoundMutableSpanMut`, `BoundSpanNext`,
`BoundMutableSpanNext`, `MirSpanIter`, `MirMutableSpanIter`, `MirMutableSpanMut`,
`MirSpanNext`, `MirMutableSpanNext`, their member-table rows and their loan,
effect and verification rows, projection encodings and lowering. The remaining
view cores are untouched. The generator emits the `Integer` parse members, the
Display shells and the byte-kernel head specializations.

**Deletes.**
- The free `WriteRune` and `RuneText`, `UnsignedText` and `SignedText` in
  `Std.Kernel.Format`; the ten hand-written integer `DisplayFormat`
  conformances.
- The span-iteration operators and rows above, and tests that pin them.
- Kernel's own byte-by-byte loops in `Std.Kernel.Text` (`TextMatchesAt`, if
  DECL-VIEWS-001 kept it as the core of the new members).

**Migration.** A `bukc fix` canonical fix rewrites `WriteRune(change w, r)` as
`w.WriteRune(r)` in `lib/`, `dogfood/` and `tests/`. No other call site changes:
the new members are additions.

**Landable.** Yes. Each algorithm has one owner (its core module); the view
iterators have one owner (Kernel source); integer text has one owner (the
`Numbers` cores). If STR gate S4 fails, the iterator move stops (see Exit) and
the rest of M4 lands.

### M5. The complete Iterator

Owners: `lib/Std.Kernel` (root: `Iterator`, `PeekableIterator`,
`FromIterator`, the adapter implementers); `lib/Std.Memory` (List's
`FromIterator` conformance); `lib/Std.Testing` (IteratorLaws);
`src/Buk.Semantics` (`BodyBinding.fs` `for` classification,
`StorageBinding.forStatements`, the fixed-array iteration members);
`language/iteration.md`.

**Signature table.**

```buk
module Std.Kernel;

export interface Iterator
{
    type Item;
    type Error = Never;
    relation ItemRelation = .Independent;
    func Next(change self): Option[Self.Item] fails Self.Error suspends
        [applies(Self.ItemRelation, result.Some, self)];
    func SizeHint(self): (usize, Option[usize]) { return (0, .None); }

    // Adapters (SR14): take self, opaque results, fused (IT9).
    func Map[U, E](take self, take transform: (func change(take Self.Item): U fails E))
        : opaque Iterator[Item = U, Error = Self.Error | E];
    func Filter[E, D](take self, take keep: (func change(Self.Item): bool fails E), using discharge: D)
        : opaque Iterator[Item = Self.Item, Error = Self.Error | E] requires D: Discharge[Self.Item];
    func FilterMap[U, E](take self, take transform: (func change(take Self.Item): Option[U] fails E))
        : opaque Iterator[Item = U, Error = Self.Error | E];
    func FlatMap[J, E](take self, take expand: (func change(take Self.Item): J fails E))
        : opaque Iterator[Item = J.Item, Error = Self.Error | E | J.Error] requires J: Iterator;
    func MapError[F](take self, take convert: (func change(take Self.Error): F))
        : opaque Iterator[Item = Self.Item, Error = F];
    func Take(take self, count: usize): opaque Iterator[Item = Self.Item, Error = Self.Error];
    func Skip[D](take self, count: usize, using discharge: D)
        : opaque Iterator[Item = Self.Item, Error = Self.Error] requires D: Discharge[Self.Item];
    func TakeWhile[E, D](take self, take keep: (func change(Self.Item): bool fails E), using discharge: D)
        : opaque Iterator[Item = Self.Item, Error = Self.Error | E] requires D: Discharge[Self.Item];
    func SkipWhile[E, D](take self, take skip: (func change(Self.Item): bool fails E), using discharge: D)
        : opaque Iterator[Item = Self.Item, Error = Self.Error | E] requires D: Discharge[Self.Item];
    func Enumerate(take self): opaque Iterator[Item = (usize, Self.Item), Error = Self.Error];
    func Zip[J, D](take self, take other: J, using discharge: D)
        : opaque Iterator[Item = (Self.Item, J.Item), Error = Self.Error | J.Error]
        requires J: Iterator, D: Discharge[Self.Item];
    func Chain[J](take self, take next: J): opaque Iterator[Item = Self.Item, Error = Self.Error | J.Error]
        requires J: Iterator[Item = Self.Item];
    func Inspect[E](take self, take observe: (func change(Self.Item) fails E))
        : opaque Iterator[Item = Self.Item, Error = Self.Error | E];
    func Scan[S, U, E](take self, take initial: S, take step: (func change(change S, take Self.Item): Option[U] fails E))
        : opaque Iterator[Item = U, Error = Self.Error | E];
    func Copied[T](take self): opaque Iterator[Item = T, Error = Self.Error]
        requires Self: Iterator[Item = View[T]], T: Copy;
    func Peekable(take self): opaque PeekableIterator[Item = Self.Item, Error = Self.Error];

    // Terminals (SR14, IT7). Complete traversals take self; early exits leave the residual with the caller.
    func Fold[A, E](take self, take initial: A, func change accumulate(take A, take Self.Item): A fails E)
        : A fails Self.Error | E;
    func Reduce[E](take self, func change combine(take Self.Item, take Self.Item): Self.Item fails E)
        : Option[Self.Item] fails Self.Error | E;
    func ForEach[E](take self, func change action(take Self.Item) fails E) fails Self.Error | E;
    func Count[D](take self, using discharge: D): usize fails Self.Error requires D: Discharge[Self.Item];
    func Last[D](take self, using discharge: D): Option[Self.Item] fails Self.Error
        requires D: Discharge[Self.Item];
    // A bound on Self.Item alone cannot be written (generics-interfaces.md), so the
    // item is named through a type parameter bound by equality.
    func Min[T, D](take self, using discharge: D): Option[T] fails Self.Error
        requires Self: Iterator[Item = T], T: Ord, D: Discharge[T];
    func Max[T, D](take self, using discharge: D): Option[T] fails Self.Error
        requires Self: Iterator[Item = T], T: Ord, D: Discharge[T];
    func MinBy[E, D](take self, func change compare(Self.Item, Self.Item): Ordering fails E, using discharge: D)
        : Option[Self.Item] fails Self.Error | E requires D: Discharge[Self.Item];
    func MaxBy[E, D](take self, func change compare(Self.Item, Self.Item): Ordering fails E, using discharge: D)
        : Option[Self.Item] fails Self.Error | E requires D: Discharge[Self.Item];
    func Sum[T](take self): T fails Self.Error requires Self: Iterator[Item = T], T: Summable;   // integer overflow panics
    func Find[E, D](change self, func change matches(Self.Item): bool fails E, using discharge: D)
        : Option[Self.Item] fails Self.Error | E requires D: Discharge[Self.Item];
    func Position[E, D](change self, func change matches(Self.Item): bool fails E, using discharge: D)
        : Option[usize] fails Self.Error | E requires D: Discharge[Self.Item];
    func Any[E, D](change self, func change matches(Self.Item): bool fails E, using discharge: D)
        : bool fails Self.Error | E requires D: Discharge[Self.Item];
    func All[E, D](change self, func change matches(Self.Item): bool fails E, using discharge: D)
        : bool fails Self.Error | E requires D: Discharge[Self.Item];
    func Collect[C, D](take self, in storage: Allocator, using discharge: D)
        : C fails Self.Error | AllocError requires C: FromIterator[Self.Item], D: Discharge[Self.Item];
    // C may be written with holes: Collect[List[_]], Collect[HashMap[_, _]] (design item 5)
}

export interface PeekableIterator requires Self: Iterator
{
    func Peek(change self): Option[View[Self.Item]] fails Self.Error [borrows(result, self)];
}

export interface FromIterator[T]      // STD-COLLECT-001's builder, with a capacity hint
{
    func StartCollect[D](capacity: usize, in storage: Allocator, using discharge: D): Self fails AllocError
        requires D: Discharge[T];
    func ReserveNext(change self) fails AllocError;
    func AddNext(change self, take item: T);
}

module Std.Testing;
export func CheckIteratorLaws[I, E, D](func change create(): I fails E, using discharge: D)
    fails TestError | E requires I: Iterator, D: Discharge[I.Item];
```

Paved call sites:

```buk
let total = rows.Iter().Map(|row| row.Bytes).Sum();
let firstLong = words.Iter().Find(|word| word.ByteLength() > LongWordBytes);
let ids: List[UserId] = try users.Iter().Filter(|user| user.Active).Map(|user| user.Id).Collect(in: arena);
let rows = try counts.IntoIter().Collect[List[_]](in: arena);      // element type from the items
for (index, line) in text.Lines().Enumerate() { try Report(index, line); }
```

**Design.**

1. **Contract.**
   - Fused iteration (IT9): after `None` or a failure, every later `Next`
     returns `None`. Every Kernel source and adapter guarantees it, and
     `language/iteration.md` states it in place of its "does not promise fused
     exhaustion" sentence.
   - Failures compose as sets (IT1–IT5); `MapError` is the only adapter-level
     mapping.
   - Transform and accumulate callbacks receive items by Take; predicates
     observe them (IT10).
   - Adapters and terminals are Direct when their sources and callbacks are
     Direct (D2, EXEC-ERGO-001).
2. **Adapters.**
   - Implementers are private structs in the root module beside the protocol
     (SK2).
   - Each adapter that discards an item disposes of it through its `using
     discharge` policy. For an obligation-free item the binder supplies the
     zero-state witness, so call sites stay plain (`@default_noop`).
   - Relations: Filter, Take, Skip, TakeWhile, SkipWhile, Chain, Inspect,
     Peekable and Copied forward the source relation. Map, FilterMap, FlatMap
     and Scan compose their callback's result relation. Enumerate and Zip pair
     their items. FlatMap rejects an inner iterator that borrows a movable outer
     item (`language/iteration.md`).
   - Forwarding a source's associated item relation through a generic adapter
     is RR15, owned by BORROW-PRECISION-001 T4.2. If BORROW-QUALIFY-001's
     assessment does not qualify it, adapters over borrowed items are limited
     to the qualified shapes, each excluded shape is an open census row with
     its design gate, and no adapter-specific relation is written in Std
     (plan §4).
   - `Peekable` buffers at most one item. `Peek` lends it until the next change
     of the iterator.
   - `Copied` turns `View[T]` items into `T` for `T: Copy`, so
     `scores.Iter().Copied().Max()` types (API B12).
   - `Zip` stops at the shorter source and discards the unmatched item of the
     first.
   - `Chain` never advances its second source after the first fails.
3. **SizeHint.**
   - Every Kernel source returns an exact hint where it can: spans and fixed
     arrays `(n, Some(n))`; ranges when `CountChecked` fits; runes
     `((bytes + 3) / 4, Some(bytes))`; split pieces `(1, Some(bytes + 1))`
     before exhaustion.
   - Adapters derive theirs. Map, Inspect, Enumerate, Copied and MapError keep
     the source's hint. Take caps it at its count; Skip subtracts, saturating.
     Zip takes the minimum. Chain adds, saturating the lower bound, with no
     upper bound on overflow. Peekable adds the buffered item. Filter,
     FilterMap, TakeWhile, SkipWhile, FlatMap and Scan return `(0, upper)` or
     `(0, None)`.
   - The law `lower ≤ remaining ≤ upper` holds at every step.
4. **Terminals.**
   - Complete traversals consume the iterator (`take self`). The exhausted
     iterator is disposed of through STD-COLLECT-001's verified mechanism
     (OD6): nothing for an obligation-free source, its `@cleanup`, or a
     rejection that names the missing disposition.
   - `Find`, `Position`, `Any` and `All` take `change self`, so the caller
     keeps the residual iterator (ITER-TERMINAL-001's "return the residual"
     option).
   - Discarded items go through the policy.
   - `Sum` panics with its reason on integer overflow. Its bound is the
     exported sealed `Summable`, declared here and conformed by every integer
     width; STD-TEXT-001 M4 adds the f32 and f64 conformances.
5. **Collect reserves once.** `Collect` passes `SizeHint().0` to
   `StartCollect(capacity, …)`. List's conformance in Std.Memory reserves that
   much once, and `ReserveNext` grows only past it. STD-COLLECT-001's OD6
   matrix is unchanged. `Collect` and `StartCollect` put `in storage` before
   `using`, the SR33 order. The allocation-count row needs CountingAllocator and
   belongs to STD-MEMORY-001 M1. Here a test destination records the capacity
   and every growth.

   **Hole targets** (SR14). The target may be written as a constructor
   application with holes: `Collect[List[_]]`, `Collect[HashMap[_, _]]`,
   `Collect[HashMap[String, _]]`. The binder fills the holes by matching the
   named type's one `FromIterator` conformance head against
   `FromIterator[Self.Item]`: `conform[T] List[T] to FromIterator[T]` gives
   `T = Self.Item`, and a map's `FromIterator[(K, V)]` takes K and V from the
   pair item. The rule is general for an explicit argument whose parameter is
   bounded by an interface application, and Collect is its first consumer. It
   reads only the named declaration and searches no other type. A named type
   with no such conformance, with more than one, or whose head does not match
   is a located diagnostic naming the target and the item type. An expected
   type (`let ids: List[UserId] = ….Collect(in: arena)`) still selects the
   target, and no universal `_` is added.
6. **The `for` re-key** (SR14, F9). `for pattern in source` classifies the
   source by its type, never by spelling or builtin kind:
   - a source whose type conforms to Iterator is advanced directly;
   - a `take x` source calls `x.IntoIter()`, and the loop binds the iterator
     with `use` exactly when the `IntoIter` result type is MustDrop;
   - any other source calls `x.Iter()`;
   - a source with neither an Iterator conformance nor an `Iter` member is a
     diagnostic that names both.

   The `for` expansion itself stays compiler-owned (plan §2). This works
   unchanged for today's builtin containers, whose `Iter` and `IntoIter` still
   bind through their binder arms until STD-MEMORY-001.
7. **Fixed arrays.** The compiler-owned `[T; N]` members `Iter` and `Mut` return
   the Kernel span iterators, `AsSpan().Iter()` and `AsMutableSpan().Mut()`
   (`language/arrays.md` keeps the surface compiler-owned; F7). `IntoIter`
   stays until STD-MEMORY-001 M6.
8. **IteratorLaws** (`CheckIteratorLaws`). The function calls `create()`
   twice.
   - The first pass counts the items and records any failure index.
   - The second pass checks the hint law at every step, equal items and
     outcome, fusedness after `None` (three more `Next` calls) and after a
     failure.
   - It allocates nothing.
   - Residual disposal is checked per adapter by unit tests with counted
     MustDrop items.
   - Every Kernel source and adapter runs the laws.

**Compiler work.**
- Replace the classification in the `ForStatement` arm of `BodyBinding.fs`
  (`alreadyIterator`, the builtin-kind `consumingMustDrop`) and pass its result
  to `StorageBinding.forStatements`.
- Route fixed-array `Iter` and `Mut` to the Kernel members.
- Delete the fixed-array iteration operators if any remain.
- Hole targets (design item 5): explicit generic-argument binding applies a
  hole-carrying constructor application (`Hkt.fs`) to the arguments that the
  named type's one conformance head yields under the existing structural
  matcher of `language/inference.md`. The solved argument is what HIR and
  projection carry, so source-free callers see a concrete type. This is
  single-consumer compiler work under SR2's rule.

**Deletes.**
- `MapIterator`, `FilterIterator`, `MapErrorIterator`, `InvokeMapTransform`,
  `InvokeFilterPredicate` and `InvokeMapErrorConvert` in
  `lib/Std.Kernel/src/kernel.buk`.
- The syntactic `for` classification above.
- `IteratorTests.fs` cases that pin the named adapter structs.
- The hand fold in the fixture
  `tests/fixtures/native-spine/s18-o2/iterator-filter-map-fold` becomes `Fold`.

**Migration.** Adapter and terminal names are unchanged. The few type mentions
of the named adapter structs become inferred opaque types. A `bukc fix` canonical
fix updates `FromIterator` implementers to the new `StartCollect` signature
(List in Std.Memory and the corpus destinations) and reorders any explicit
`Collect` arguments to the SR33 order.

**Landable.** Yes. The protocol has one owner, and the `for` classification has
one owner.

## Out of scope

- Owned containers, allocators, `RawStorage`, inline `Uninit`, `[T; N].IntoIter`,
  stable sort, CountingAllocator and FailingAllocator, ProcessSeed and
  FreshIdentity: STD-MEMORY-001. `HashSeed.Fresh()`: STD-COLLECTIONS-001 M1.
- String, the builders, Std.IO protocols and `Utf8Writer`, Unicode data, `Ascii`,
  format specs, interpolation and `Print`, floats (float `Sum`, `Parse` and
  Display), `Expect.Approx`: STD-TEXT-001, over the landed FLOAT-001 and with INTERP-002.
- HashMap, OrderedMap and the other collections: STD-COLLECTIONS-001.
- Golden and Bench (Std.Testing.Host): STD-DATA-001. Suspending tests: the async
  sprints' runtime test scope.
- `@caller_location` (PANIC-LOCATION-001); `PanicReport.Resume` (ASYNC-SCOPES-001).
- Generator-bodied adapters (CORE-GENERATOR-001); `.ExclusivePartition` for
  `Mut` (CORE-ITER-PARTITION-001); `Chunks`, `Windows` and `PartitionPoint`.
- The duplicate transcoders in `Std.Platform` (`AppendTextAsUtf16`) and the
  `MultiByteToWideChar` use in `Std.Sys.Console`: STD-PLATFORM-002 replaces them
  with the M4 cores.
- SIMD. SWAR cores keep a shape that a SIMD specialization can replace.

## Acceptance

Absorbed acceptance maps as follows; it is input and never lowers this list
(plan §11):

| Absorbed spec | Its rows | Covered by |
| --- | --- | --- |
| TEST-001 | discovery; failure message and location; Panic containment; `--filter`; invalid signature | 1, 2, 4, 8 (the location is the test identity until PANIC-LOCATION-001) |
| ITER-TERMINAL-001 | terminal tables; failure sets; Fold with MustDrop; Direct terminals; Sum overflow; empty Min/Max/Last; early exit; Sort; BinarySearch | 29, 30, 39 (sort stability moves with stable sort to STD-MEMORY-001 M5) |
| ITER-ADAPT-001 | adapter tables; Peekable; failure sets; fused; Result items; Take callbacks; Direct; early exit; source-free opaque | 38, 41 |
| HASH-001 | equal values hash equally; stable in a process; seed policy; 1 KiB measurement | 25, MEAS row ME6 |
| STD-MINMAX-001 | widths, ties, extremes and a Copy Ord struct; the Copy-bound fail case, replaced by the MustDrop-permission fail case (SR15); source-free `usize` | 20 |
| ATOMIC-SUB-001 | `FetchSub` with wrap at every width (`Decrement` dropped, SR4); no add-of-maximum decrement; runtime behavior unchanged; `bool` rejected; source-free | 22 |
| PARSE-001 (integer half) | every width boundary; malformed input with the exact error and index | 34 |
| STD-FOUNDATION-POLISH-001 | `SplitAt`; ownership-correct Option helpers (the `Create` default goes to STD-MEMORY-001 M4; `AppendFormat` is dropped by SR17) | 11, 19 |

1. [M1] `bukc test` builds the overlay and runner and runs every `@test` in
   canonical order. It exits 0 when every selected test passes and 1
   otherwise. `--filter` keeps tests by identity substring. The report lists
   each selected test exactly once.
2. [M1] Each `@test` misuse is rejected with its own diagnostic: outside a test
   module, private, generic, Suspending, a parameter other than one
   `in storage`, a non-Unit result, a failure member without `Debug`. Every
   admitted form runs: no `fails`, bare `fails`, a spelled type, a set, and
   `in storage`.
3. [M1] Test modules see `internal` declarations and not private ones. A
   dependent cannot import a test module or reach a test dependency. The
   package's `.bki` is byte-identical with and without `[test]`. Kernel's
   overlay uses Std.Testing with one Kernel identity: a Kernel `Eq`
   conformance is the one `Expect.Equal` dispatches to.
4. [M1] A Panic in one test is reported as `panic`, and later tests run. A
   typed failure is rendered through the `Debug` of its set member. An
   `in storage` test receives the System capability.
5. [M1] With `--isolate`, trap, abort, stack overflow and timeout are each
   attributed to the right test on both lanes. In shared mode the driver
   attributes the in-flight test and resumes after it.
6. [M1] Each fenced `buk` block of a doc comment runs as a DOC test. `no_run`
   blocks build only. A doc test that names an `internal` declaration is
   rejected. A failing doc example fails `bukc test`.
7. [M1] `--json` writes a `buk.test-report.v1` that validates against its schema
   and carries durations. Once PANIC-REPORT-001 has landed, Panic outcomes
   carry the reason and location.
8. [M1] Each Expect member passes and fails as specified. Failure messages
   contain the Debug text of both values. Text beyond `TestMessageCapacity` is
   truncated at a rune boundary with the marker, and `IsTruncated()` reports
   it. `Some`, `Ok` and `Err` return their payload, including a MustDrop
   payload, without a leak.
9. [M1] `ForAll` replays identical cases for a seed, and `Expect.Panics`
   returns the report of a panicking body and fails for a returning one. A failing property reports
   its seed, case index and shrunk counterexample, which is minimal for the
   integer and array fixtures. `Choices.Below` is unbiased by exhaustive
   check over bounds 1–16, and panics on 0.
10. [M1] The corpus `test` mode accepts its headers and runs a case of every
    outcome. `CorpusHeaderTests` rejects malformed `expect-test` and
    `test-deps` lines. `ExpectEqual` and `Expect(bool)` are gone, and their F#
    user is migrated. `StdPackageTests` fails on a seeded failing `@test` (HAR).
11. [M2] Every member in the M2 table exists with its signature and works
    source-free. `IsEmpty`, `SplitAt`, `IsRuneBoundary` and `SliceBytes` meet
    their tables: empty, boundaries, every index of a mixed 1–4 byte text, and
    the out-of-range and non-boundary errors with exact indices.
12. [M2] `CopyFrom`, `CopyWithin` and `Fill` emit `llvm.memcpy`,
    `llvm.memmove` and `llvm.memset`, and no element loop (STR S1). A count
    mismatch and bad ranges panic. Zero length performs no access.
    `CopyWithin` copies overlapping regions correctly in both directions.
    `Fill` on a struct with padding emits a store loop (STR S2).
13. [M2] Span `Equals` for every integer width, `bool` and `Rune`, and
    StringView `Eq`, call `bcmp` (`memcmp == 0` on Windows). `Span[u8]` and
    `Span[bool]` `Compare` and StringView `Ord` call `memcmp`. For `i8`, `u16`,
    `i32`, `u32`, `u64` and `Rune`, `Compare` equals the element loop on random
    and boundary spans and never calls `memcmp` (DIF, IR check).
14. [M2] `ReadUnaligned` emits `align 1` loads. Reads at offsets 0–7 of a buffer
    equal the byte-assembled value.
15. [M2] A dynamic-length `CopyFrom` and a function with a 64 KiB frame build
    and run on both lanes (NAT).
16. [M2] A package with no dependencies uses the five views and string
    literals, without a grant. An explicit Kernel dependency that resolves to
    the toolchain Kernel builds; any other Kernel is rejected. Kernel has no
    self-dependency. `lib/Std.IO` builds without a manifest change.
17. [M2] `@prelude` publishes to direct, declared or implicit, dependents only.
    A user package, a non-exported declaration and an unauthenticated package
    are rejected (hostile, source and projection). A local or imported `Span`
    shadows the prelude. A redundant prelude import warns with OD8's fix. A
    user `Count` method is never selected for a view receiver.
18. [M2] The five view names resolve only through the prelude. Neither
    `DependencyImports.compilerKnown` nor the six `buk.protocol/*` keys remain
    (stale-reference search). The full suite passes, including the roughly 215
    header-less view and container cases.
19. [M3] Option and Result members meet their tables. `Take` leaves `None`.
    `UnwrapOr` rejects a non-Copy payload at compile time. `Expect` panics with
    its static reason. Map, AndThen, Take and Expect carry MustDrop payloads
    without leaks or double discharge.
20. [M3] `Min` and `Max` return `left` and `right` on ties for `i8`, `u8`,
    `i32`, `i64`, `usize`, `Rune` and a user Ord struct, including the extremes
    of every signed width. `Clamp` panics with its reason when `low > high`.
    `Swap` and `Replace` move MustDrop values without retiring any. A MustDrop
    argument to `Min` without the permission is rejected at the call (COR
    fail). A source-free consumer instantiates `Min[usize]`.
21. [M3] `Reversed[T]` orders in reverse and `Ordering.Reversed()` swaps Less
    and Greater. `SearchResult` and `Bound` are declared with their cases.
22. [M3] The Kernel root declares the atomic family, and Std.Sync declares none
    of it. `FetchSub`, `FetchAnd`, `FetchOr` and `FetchXor` return the previous
    value at every integer width, including wrap at the minimum and maximum. On
    `bool` they are rejected. Every invalid order or strength pair is rejected.
    Compare-exchange results match by named payload. `SpinHint` emits `pause`.
    The runtime's decrements use `FetchSub` and its tests pass unchanged. A
    two-thread `FetchSub` counter ends at zero. A source-free consumer uses the
    family.
23. [M3] `MultiplyWide` equals a 32-bit-limb schoolbook model for `u32`, `u64`
    and `usize`, including the maximum values (DIF).
24. [M3] `IsEmpty`, `Contains`, `CountChecked`, `Iter`, `Reversed` and `StepBy`,
    in every composition order, equal a model over every `u8` and `i8` start
    and end, inclusive and exclusive, with strides 1–4 (EXH). This includes
    empty ranges, single values, full-width ranges, inclusive ranges ending at
    the maximum, reversed empty ranges, `StepBy(0)` panicking, and
    `CountChecked` of a full inclusive `u64` range being `None`. `for i in 0..n`
    keeps the baseline loop shape (STR S3). No RangeIter authentication and no
    range operator remain.
25. [M3] Equal values hash equally for every conformance (PROP).
    `("ab", "c")` and `("a", "bc")` differ. `DefaultHasher` equals pinned
    foldhash vectors for `write_u64` and `write` sequences under fixed seeds
    (DIF). `HashSeed.Fixed(0)` gives zero full collisions over the integers
    0–2^20 and over every string of one to three ASCII letters. Results are
    stable within a process. `HashState` and its `Seed`/`Mix` route are gone,
    and the enum synthesizer hashes through `Hasher`.
26. [M3] Integers, `bool`, `Rune`, StringView, tuples and tag-only enums conform
    to `Key` and `HashKey` (and `OrderedKey` where ordered). The Hash law across
    `K` and `K.Lookup` holds (PROP). `@derive(Key)` synthesizes Key, plus
    HashKey and OrderedKey where the type has Hash or Ord, and rejects a type
    without Eq (M3's derive).
27. [M3] Every Kernel panic site listed in M3 design item 2 prints its static
    reason (corpus `test` outcomes `panic "<reason>"`).
28. [M3] Tuples of arity 2 to 4 have Eq, Ord, Hash, Key, HashKey and OrderedKey when
    probe P11 passes. Otherwise the blocker is recorded, and the tuple rows
    land with the repair at their owner.
29. [M4] `Sort`, `SortBy` and `SortByKey` equal a reference order on random,
    sorted, reversed, sawtooth, organ-pipe and few-unique inputs (DIF and
    PROP; sizes 0–10^5 in S3, 10^6 as a qualification run).
    - An inconsistent comparator yields a permutation with no out-of-bounds
      access.
    - A comparator failure propagates and leaves every element exactly once.
    - A comparator that panics at each position, for n up to 64, leaves every
      element exactly once (MustDrop counters).
    - An adversarial input reaches the heapsort fallback.
30. [M4] `BinarySearch`, `BinarySearchBy` and `BinarySearchByKey` return the
    first equal index or the insertion index for every length 0–64 and every
    target (EXH).
31. [M4] `IndexOf`, `LastIndexOf`, `IndexOfAny` (1 to 4 values), `CountOf`,
    `Find` and `FindLast` equal naive oracles.
    - Coverage: lengths 0–64, every alignment and needle position (EXH), random
      inputs (PROP), and periodic needles that exercise Two-Way's memory.
    - `CountOf` counts exactly when a byte equal to `value ^ 1` sits directly
      above a match.
32. [M4] `FromBytes` accepts exactly the Table 3-7 sequences: every 1–3 byte
    sequence (EXH), a fixed sample of 4-byte sequences in S3 with the full sweep
    as a qualification run, and the Markus Kuhn stress vectors. Its error kind
    and index are exact. `RuneCount`, `Runes` and `RuneIndices` agree (PROP).
    The transcoders meet M4 design item 6 for every scalar and every lone
    surrogate (EXH).
33. [M4] The StringView members pass their matrix: empty input, separators at the
    edges, CRLF and lone CR, multi-byte separators and scalars, an empty
    separator panicking, and all 25 `White_Space` scalars.
34. [M4] Integer text.
    - Display equals the reference for every `u16` and `i16` (EXH) and for
      random 64-bit values (DIF against a repeated-division model).
    - `Parse(Display(x)) == x` (PROP).
    - Every malformed form fails with its exact kind and index (table).
    - `ParseRadix` covers radix 2, 8, 10, 16 and 36 at their boundaries.
    - Overflow fails at the boundary of every width. Unsigned `-` fails.
35. [M4] Every first-party writer has `WriteRune` and `WriteLine`, and the free
    `WriteRune` is gone. A `noalloc` body calls `value.Display(change writer)`
    for every Kernel conformance.
36. [M4] A test owner conforming to the three forwarding interfaces reaches
    every forwarded member without `AsView()` or `AsSpan()`, from source and
    source-free. Mutating the owner while a forwarded view is live is rejected.
37. [M4] The view iterators are Kernel source with their relations stated in
    source. The span-iteration operators and rows are gone. The view borrow
    corpus passes unchanged, and `for x in span` keeps the baseline loop shape
    (STR S4).
38. [M5] Each adapter passes its table: empty, one, many, early exit; `Zip` of
    unequal lengths; `Take(0)`; `Skip` past the end; `Chain` never advancing its
    second source after the first fails.
    - Each adapter is fused after `None` and after a failure.
    - Failure sets compose without From pairs.
    - Map, FilterMap and Fold take MustDrop items without leaks.
    - Predicates observe their items.
    - `Peek` lends the buffered item.
    - `Copied` makes `Max` type over a span of integers.
    - A per-item `Result` pipeline keeps going past a bad item.
39. [M5] Each terminal passes its table. `Sum` panics with its reason on
    overflow. `Min`, `Max` and `Last` of an empty iterator are `None`. Discarding
    terminals dispose of items exactly once (MustDrop counters). Early-exit
    terminals leave the residual usable. A Direct source needs no `await`.
40. [M5] Every Kernel source and adapter passes `CheckIteratorLaws`, and the
    hint law holds at every step.
41. [M5] Opaque adapter results project source-free with the same item, error,
    relation and execution. No named adapter struct appears in the public API.
42. [M5] `Collect` from an exact-size source calls `StartCollect` once with the
    exact lower bound and grows nothing (a test destination). `Collect[List[_]]`
    over `u64` items yields `List[u64]`; `Collect[HashMap[_, _]]` over
    `(String, u32)` pairs yields `HashMap[String, u32]`;
    `Collect[HashMap[String, _]]` fills only the value; a target without a
    matching `FromIterator` conformance is rejected naming the target and the
    item type; the same calls bind source-free.
43. [M5] `for` classifies iterator sources, Look iterables, `take` iterables
    (`use` exactly when the `IntoIter` result is MustDrop), ranges, fixed
    arrays and user types. A source with neither form is rejected naming both.
    The syntactic classification is gone.
44. [M5] Fixed-array `Iter` and `Mut` return the Kernel span iterators.
45. [all] Every export of Std.Kernel and Std.Testing has a doc comment whose
    example runs as a DOC test. Std lint passes on both packages with their
    exemption entries removed.
46. [all] At every landing:
    - session imports are recorded before and after, below 85% of the limit
      (SB15);
    - bsum warm, Std cold and suite times are recorded, and S3 growth above
      10% is reported with its cause;
    - both lanes pass the full suite, including every new `@test`.
47. [all] The stale-reference searches of the Greenfield section find nothing.
48. [all] Each milestone's bsum change lands with identical outputs on the bsum
    native tests.
49. [M5] `Collect` over a claim-retaining iterator (its items keep a Change
    input's allocation backing, BA8) is rejected (SEM351 or SEM356) unless the
    iterator declares a non-independent ItemRelation. The proposed Change-input
    retention source for allocation backing (owner row pending in the borrow
    programme) would re-admit it; until it lands this exclusion is part of the
    contract, documented on `Collect` (plan §4).
50. [M3] `Clone` and `ToOwned` are declared once, in the `Std.Kernel` root;
    `Std.Memory` declares neither (structural test), and every existing
    conformance and derived Clone resolves to the Kernel declarations.

## Test plan

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | UNIT | [M1] runner: pass, typed failure, set failure, Panic, filter, canonical order, resume after a crash (xUnit for the driver) | both |
| T2 | COR | [M1] fail cases: each `@test` misuse diagnostic | both |
| T3 | COR, SF | [M1] overlay visibility; `.bki` identity with and without `[test]`; Kernel overlay with Std.Testing | both |
| T4 | ISO | [M1] `--isolate` attribution of trap, abort, stack overflow and timeout | both |
| T5 | DOC | [M1] doc tests: run, `no_run`, internal-name rejection, failing example | both |
| T6 | UNIT | [M1] report schema validation and durations | both |
| T7 | UNIT | [M1] Expect table, message text, truncation, MustDrop payloads | both |
| T8 | PROP, EXH | [M1] `ForAll` replay and choice-sequence shrinking; `Below` unbiased over bounds 1–16; `Expect.Panics` | both |
| T9 | COR, HAR | [M1] `test`-mode cases of every outcome; header rules; `StdPackageTests` refusing a seeded failure (HAR) | both (HAR: Windows) |
| T10 | UNIT, SF | [M2] new view members and their tables; source-free use | both |
| T11 | STR, UNIT | [M2] bulk primitive IR; panics; zero length; overlap in both directions; padded Fill | both |
| T12 | DIF, STR | [M2] byte comparison paths; element-loop `Compare` for wider and signed types | both |
| T13 | UNIT | [M2] `ReadUnaligned` at every offset | both |
| T14 | NAT | [M2] dynamic `memcpy` and a 64 KiB frame | both |
| T15 | — | moved to DECL-VIEWS-001 (acceptance 8, the implicit Kernel) | — |
| T16 | COR, SF | [M2] `@prelude` hostile fail cases; shadowing; redundant import warning; name hijack | both |
| T17 | UNIT | [M2–M5] stale-reference searches for every deleted route | Windows |
| T18 | UNIT, COR | [M3] Option and Result tables; non-Copy `UnwrapOr` rejected (fail case); MustDrop payloads | both |
| T19 | UNIT, COR, SF | [M3] Min/Max/Clamp/Swap/Replace; the MustDrop-permission fail case; source-free `Min` | both |
| T20 | UNIT, COR | [M3] atomics per width and order; invalid pairs (fail cases); named payloads; two-thread counter; `SpinHint` IR | both |
| T21 | DIF | [M3] `MultiplyWide` against the limb model | both |
| T22 | EXH, STR | [M3] Range model over `u8`/`i8` and strides 1–4; STR S3 | both |
| T23 | PROP, DIF, UNIT | [M3] hash equality law; boundary pairs; foldhash vectors; collision counts | both |
| T24 | PROP, COR | [M3] Key, HashKey and OrderedKey conformances; the Hash law across Lookup; the derive | both |
| T25 | COR | [M3] `test`-mode cases for every Kernel panic reason | both |
| T26 | DIF, PROP | [M4] sort shapes and random seeds, sizes 0–10^5 (S3 sample; 10^6 is a recorded qualification run) | both |
| T27 | UNIT, PROP | [M4] inconsistent comparator; comparator failure; Panic at every position for n up to 64; heapsort fallback | both |
| T28 | EXH | [M4] binary search over lengths 0–64 and every target | both |
| T29 | EXH, PROP | [M4] byte search over lengths 0–64, every alignment and needle position; periodic needles; `CountOf` `b ^ 1` vector | both |
| T30 | EXH | [M4] UTF-8 validation: every 1–3 byte sequence and a fixed 4-byte sample with the Kuhn vectors (S3 sample; the full 4-byte sweep is a recorded qualification run) | both |
| T31 | EXH | [M4] transcoding of every scalar and lone surrogate; the pair rule | both |
| T32 | UNIT | [M4] StringView member matrix | both |
| T33 | EXH, DIF, PROP | [M4] integer Display and Parse: every `u16`/`i16`; random 64-bit values; round trip | both |
| T34 | UNIT | [M4] Parse error table; radix boundaries; width overflow | both |
| T35 | COR | [M4] TextWriter defaults; `noalloc` formatting through generic writers | both |
| T36 | COR, SF | [M4] forwarding interfaces over test owners; live-view mutation rejected (fail case) | both |
| T37 | COR, STR | [M4] view iterator relations in source; the view borrow fail corpus; STR S4 | both |
| T38 | STR | [M4] SWAR, sort and integer-text core loops (STR S5–S7); inlining (S8) | both |
| T39 | UNIT, COR | [M5] adapter tables, fusedness, failure sets, Take callbacks, Peek, Copied, Result items | both |
| T40 | UNIT, COR | [M5] terminal tables; Sum overflow; MustDrop disposal; early-exit residual; no `await` for Direct sources | both |
| T41 | UNIT | [M5] `CheckIteratorLaws` over every Kernel source and adapter | both |
| T42 | SF | [M5] opaque adapters, Kernel conformances and Key through `.bki` only; hostile summaries rejected | both |
| T43 | STR | [M5] Collect capacity hint through a test destination (S9); adapter chain loop shape (S10) | both |
| T44 | COR | [M5] `for` classification matrix, with the neither-form fail case; fixed-array iteration | both |
| T45 | LINT, DOC | [all] Std lint on Kernel and Testing with exemptions removed; numeric policy (D5); every export's doc test | both |
| T46 | MEAS | [M4 on] the rows of Performance evidence | Windows, Linux |
| T47 | COR, SF | [M5] Collect hole targets: `List[_]`, `HashMap[_, _]`, partial `HashMap[String, _]`; mismatch fail cases; source-free (42) | both |
| T48 | COR | [M5] Collect over a claim-retaining iterator: the fail case, and the run case with a non-independent ItemRelation (49) | both |
| T49 | COR, SF | [M3] Clone and ToOwned in Kernel: one declaration each, conformances and a derived Clone resolve to it, source-free (50) | both |

UNIT and DOC rows live in `lib/Std.Kernel/test/` and `lib/Std.Testing/test/`
and run through `StdPackageTests`. COR rows live under
`tests/corpus/{run,fail,check,test}/std/kernel/` and `.../std/testing/`
(plan §8); compiler-only rows are xUnit tests with their test-affinity rules.

There are no FI rows in this sprint. FailingAllocator and CountingAllocator
arrive in STD-MEMORY-001 M1, which also owns the allocation-count row of
`Collect`. Comparator panics are fault cases written as UNIT and PROP rows.

## Review surfaces

1. **Compiler and harness substrate.** The `@test` attribute, doc comments,
   overlays, locks, the driver, runner, containment and report sink;
   `StdPackageTests` and the corpus `test` mode. `@prelude`. The deleted global names and protocol keys. The bulk
   cores, `ReadUnaligned`, `MultiplyWide`, `SpinHint` and place-swap lowering.
   The atomic re-keying and member-table rows; the deleted Range, HashState and
   span-iteration routes; the enum and derive synthesizers; the `for`
   classification. Projection identity, and the identity and ledger delta. It
   checks spec alignment with SR4, SR8, SR10, SR14, SR25 and plan §2; strategic
   maintainability (one owner per mechanism at every boundary, deletion by
   symbol, no parallel route); and test adequacy (hostile evidence for every new
   identity, the compiler rows of the test plan).
2. **Kernel and Testing API and semantics.** Every signature table, receiver,
   ownership mode, failure set, relation fact and MustDrop admission. The
   contracts of Expect, TestError, Arbitrary, Option, Result, the Kernel
   functions, atomics, Range, Step, Integer, Hasher, Key and the forwarding
   interfaces; TextWriter defaults; the Iterator contract, adapters and
   terminals. The paved call sites. It applies the Std code standards and the
   source profile line by line, with the Buk-source ergonomics lens. It checks
   spec alignment with SR13–SR17, SR19, SR27, SR32–SR34 and IT1–IT10; strategic
   maintainability (one name per operation, thin shells, the module layout);
   and test adequacy of the behavior, negative and boundary tables.
3. **Algorithms, performance and evidence.** pdqsort, binary search, the SWAR
   kernels, Two-Way, UTF-8, UTF-16 and WTF-8 cores, integer text, foldhash and
   Range stepping, each against its cited reference. Every unsafe invariant and
   its placement in a listed module. The STR gates and MEAS rows; the EXH, DIF
   and PROP matrix and its qualification split; source-free parity. It checks
   spec alignment with plan §10 and the technical wording this spec adopts;
   strategic maintainability (cores replaceable by SIMD, constants named, cited
   references followed); and test adequacy of the oracle matrix.

## Greenfield

**Adds.**
- The test substrate: `@test`, doc comments, overlays, `bukc test`, the
  containment primitive and report sink; Std.Testing's new API.
- `@prelude`; the bulk cores; `ReadUnaligned`;
  `MultiplyWide`; `SpinHint`; the place-swap core.
- The Kernel atomic family; `Step`, `Integer`, `Hasher`, `Key`, `HashKey`, `OrderedKey`;
  `DefaultHasher` and `HashSeed`; `WideProduct`, `Reversed[T]`, `SearchResult`
  and `Bound[T]`.
- The core modules `Spans`, `Bytes`, `Text`, `Numbers`, `Hashing`, `Values` and
  `Sources`.
- The complete Iterator, `PeekableIterator` and `CheckIteratorLaws`.

**Deletes** (by symbol).
- Std:
  - the old `Std.Testing` API;
  - `HashState`;
  - `Min(i32, i32)` and `Max(i32, i32)`;
  - the atomic vocabulary of `Std.Sync`;
  - the runtime delta constants;
  - the free `WriteRune`, `RuneText`, `UnsignedText` and `SignedText`;
  - the ten hand-written integer Display conformances;
  - `MapIterator`, `FilterIterator`, `MapErrorIterator` and the `Invoke*`
    trampolines;
  - bsum's `Larger[T]`.
- Compiler:
  - `DependencyImports.compilerKnown`;
  - the view spellings in `BuiltinTypeIdentity` name resolution and
    `BindingModel.reservedTypeName`;
  - six `BuiltinProtocolIdentity` cases;
  - `Atomic` as a builtin source name; its identity becomes the Kernel
    declaration's, keyed as DECL-VIEWS-001 keys the views;
  - `AtomicBinding.prepare`'s spelling match;
  - `HashStateType` and `RangeIterType`;
  - `IntegerHashSeed` and `IntegerHashMix`;
  - the Range route of M3;
  - the span-iteration route of M4;
  - the syntactic `for` classification;
  - the tests that pin these routes (`RangeTests.fs`, `IteratorTests.fs` and
    the reservation cases), after their behavior cases move to `@test` suites
    or the corpus.

**Stale references that must reach zero** (outside history and decision
records):

```text
HashState  IntegerHashSeed  IntegerHashMix  HashStateType  RangeIterType  tryIterShape
BoundRangeIsEmpty  BoundRangeTryLength  BoundRangeIter  BoundRangeContains  BoundRangeIterStepBy
MirRangeIsEmpty  MirRangeTryLength  MirRangeIter  MirRangeContains  MirRangeIterStepBy
"TryLength"  "Rev"  writesRangeIterCursor  isRangeValueOrIteratorSyntax
BoundSpanIter  BoundMutableSpanIter  BoundMutableSpanMut  BoundSpanNext  BoundMutableSpanNext
MirSpanIter  MirMutableSpanIter  MirMutableSpanMut  MirSpanNext  MirMutableSpanNext
buk.protocol/Iterator  buk.protocol/From  buk.protocol/Result  buk.protocol/Never  buk.protocol/Rejected  buk.protocol/Option
BuiltinProtocolIdentity.Option  BuiltinProtocolIdentity.Never  BuiltinProtocolIdentity.Iterator
DependencyImports.compilerKnown
"Buk.Std.Sync", "Std.Sync", "LoadOrder"   (and the five sibling rows)
MapIterator  FilterIterator  MapErrorIterator  InvokeMapTransform  InvokeFilterPredicate  InvokeMapErrorConvert
ExpectEqual  ClaimedPermitDelta  ReleasedSenderDelta  DequeuedItemDelta  Larger[
func Min(left: i32  func WriteRune[W](change writer  UnsignedText(  SignedText(  RuneText(
alreadyIterator
```

## Identity and ledger delta

| Milestone | Identity, role or row | Change | Evidence |
| --- | --- | --- | --- |
| M1 | `buk.trusted/test-containment` (family `test-runner`) | added, irreducible (plan §2) | forged call rejected in HIR, MIR and projection; T1, T4 |
| M1 | `buk.trusted/test-report-sink` | added, irreducible | forged use outside a runner rejected; T6 |
| M1 | `buk.trusted/test-discovery` (the generated runner list) | added, bootstrap-temporary; removal trigger META-DISCOVERY-001 | ordinary-lookalike denial: `@test` outside a test module (T2); forged runner entry rejected |
| M2 | `@prelude` admission | semantic admission for authenticated Std packages | T16 hostile rows |
| M2 | `buk.protocol/{Iterator, From, Result, Never, Rejected, Option}` | deleted from the `protocols` family | T17 |
| M2 | `buk.trusted/span-copy`, `span-move`, `span-fill`, `bytes-compare`, `bytes-equal` (new family `bulk-memory`) | added, irreducible | forged member-table entries rejected source-free; T11, T12 |
| M2 | raw-pointer `ReadUnaligned` | added to the `ffi-types` family's operations | T13 |
| M2 | StringView, Span, MutableSpan, View, MutView | builtin-declared class (DECL-VIEWS-001) confirmed; source-name route deleted | T16, T17 |
| M3 | `buk.builtin/Atomic` | replaced by `Buk.Std.Kernel/Std.Kernel/type/Atomic`, builtin-declared | hostile `@builtin_representation(atomic)` outside Kernel; T20 |
| M3 | `atomic-support-types` (six rows) | re-keyed from `Buk.Std.Sync/Std.Sync` to `Buk.Std.Kernel/Std.Kernel` | T20 |
| M3 | `AtomicValue`, `AtomicInteger`, `Hasher`, `Key`, `HashKey`, `OrderedKey` | added to `protocols` (authenticated) | a dependent's conformance to a sealed one rejected; T20, T24 |
| M3 | `WideProduct` | added to `semantic-support-types` | T21 |
| M3 | `HashState`, `RangeIter` authentication | deleted from `semantic-support-types` | T17 |
| M3 | `buk.trusted/spin-hint`, `buk.trusted/place-swap` | added, irreducible | T20, T19 |
| M3 | scalar operations | `IntegerMultiplyWide` added; `IntegerHashSeed` and `IntegerHashMix` deleted | T21, T17 |
| M3 | enum `Hash` and `Key` synthesis; `@derive(Hash, Key)` | re-targeted to `Hasher` (F22); the Key derive added | T23, T24 |
| M4 | span-iteration operators and loan rows | deleted | T17, T37 |
| M5 | `for` classification | re-keyed to conformance | T44 |

Ledgers (`status/*.json`); states change only with the passing tests the receipt
names:
- `std.testing`: designed-implement-later → implemented [M1] (T1–T9). The
  remaining blockers are the CountingAllocator check (STD-MEMORY-001 M1) and
  Golden and Bench (STD-DATA-001).
- `std.kernel`: stays validated. Its SB2 blocker is cleared (E5), and evidence
  is added per milestone.
- `std.foundation-conveniences`: → implementation-active [M3] (T10, T18). The
  `Create` default remains with STD-MEMORY-001 M4.
- `std.hash`: → implemented [M3] (T23, T24); hash maps are STD-COLLECTIONS-001.
- `std.parse`: → implementation-active [M4] (T33, T34); the float half is
  STD-TEXT-001 M4.
- `std.text-output`: stays implemented; its noalloc, WriteRune and Debug
  blockers are cleared [M4] (T35).
- `std.structural-range-literals`: stays validated; the Linux claim is added
  [M3] (T22).
- New `std.kernel-algorithms` → implemented [M4] (T26–T34). New
  `std.kernel-iterators` → implemented [M5] (T39–T44).
- `std.generator-iterator-adapters`: blocker text names the M5 adapters [M5].
- `lang`: new `lang.test-overlays` → implemented [M1]; new
  `lang.dependency-preludes` → implemented [M2]; evidence updates to
  `lang.range-values-slices` [M3], `lang.finite-scalar-enums` [M3] and
  `lang.complete-integers` [M3].
- `status/compiler-primitives.json` per the table above, including the views
  and `Atomic` no longer marked permanent (F30).
- `status/compiler-architecture.json`: every new F# file.

## Performance evidence

**STR gates** (deterministic; a failure stops its part, see Exit):

| ID | Milestone | Gate |
| --- | --- | --- |
| S1 | M2 | `CopyFrom`, `CopyWithin` and one-byte or splat `Fill` emit their `llvm.mem*` intrinsic; byte `Equals`/`Compare` emit one `bcmp`/`memcmp` call; no element loop |
| S2 | M2 | `Fill` of a padded struct is a store loop and never inspects bytes |
| S3 | M3 | `for i in 0..n` at O2 matches the P12 baseline: no call, one induction variable, the same branch count per iteration and the same vectorization of a sum loop |
| S4 | M4 | `for x in span` at O2 matches the P12 baseline after the iterator implementers move into Kernel source |
| S5 | M4 | SWAR cores: one unaligned 8-byte load per word iteration and no per-byte bounds check in the word loop |
| S6 | M4 | sort partition and insertion loops: no bounds check and no call except the comparator |
| S7 | M4 | integer Display and Parse digit loops: no call, no allocation |
| S8 | M4 | a consumer's O2 IR has no call to the small inlinable Kernel functions (`DefaultHasher.WriteU64`, `WriteBytes` for inputs of 16 bytes or fewer, the `Span[u8]` search shells, `IsRuneBoundary`) |
| S9 | M5 | `Collect` from an exact-size source: one `StartCollect` with the exact lower bound, no growing `ReserveNext` |
| S10 | M5 | `span.Iter().Map(…).Filter(…).Sum()` compiles to one loop without calls |

**MEAS rows** (STD-HARNESS-001's pinned baselines; recorded from M4 on, never
gates; both lanes):

| ID | Component | Baseline |
| --- | --- | --- |
| ME1 | `Sort`, `SortBy` on the six shapes and random `u64`, sizes 10^2–10^6 | Rust `sort_unstable` (ipnsort since 1.81) |
| ME2 | `BinarySearch`, ns per lookup at sizes 10^3–10^7 | none (plan §10) |
| ME3 | `IndexOf`, `LastIndexOf`, `CountOf`, `IndexOfAny`, `Find`, `FindLast` | glibc `memchr`, `memrchr` and `memmem` on Linux; STD-HARNESS-001's pinned equivalent on Windows; a gap to AVX2 is expected until SIMD (technical 66) |
| ME4 | `FromBytes` on ASCII, mixed Latin, CJK and emoji corpora | Rust `str::from_utf8` |
| ME5 | integer Display and Parse at every width | Rust `itoa`, `str::parse` |
| ME6 | `DefaultHasher` on `u64` keys, 16-byte and 1 KiB buffers (HASH-001's row); avalanche bias on random `u64` and 32-byte keys | foldhash; SipHash-1-3 for context |
| ME7 | the Range and span loops; an adapter pipeline against a hand loop | none (sanity) |

Each landing also records bsum warm and Std cold build times, the S3 suite
time, and numeric-policy session imports before and after (plan §7.5, §13).
M1 adds `StdPackageTests` and M2 makes every corpus case load Kernel, so both
report their suite-time change.

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass. The gate is mandatory at every
milestone landing of this sprint: it rewrites Std.Kernel, which was 84.4% of
the baseline `mirWork`.

**`mirWork` forecast** (plan §7.5, ruling BP-R70). M1 records a per-package
`mirWork` projection for the eight sprints, from the M1 measurement and each
sprint's planned packages and instantiations, as a landing artifact. A measured
or projected total above 75% of `MaxMirWork` triggers the lane C performance
follow-ups early; the 85% stop rule is unchanged.

## Flagship use

Each milestone lands one `dogfood/bsum` change, with identical outputs on the
bsum native tests (P3):
- **M1.** bsum gains `[test] root = "test"`. Its `@test` suites cover
  `Bsum.Aggregate` (`Combine`, the scanner across CRLF, lone CR, quotes, blank
  lines and chunk boundaries) and `Bsum.Cli.Parse` (option classification,
  conflicting modes).
- **M2.** bsum's manifest drops its explicit Kernel dependency. `HeadingWidth`
  drops its `let` relay if a member on a literal now binds (PAIN-POINTS #17).
- **M3.** `Larger[T]` is deleted, and `Widest` calls Kernel `Max`
  (PAIN-POINTS #23 resolved).
- **M4.** `Feed` skips content runs with `IndexOfAny` (LF and CR, plus the
  delimiter, plus the quote in CSV mode) instead of one call per byte;
  PAIN-POINTS #9 shrinks. `DecimalWidth`'s hand digit loop becomes a
  byte-counting `TextWriter` over `Display`, so the width and the printed
  digits come from one formatter.
- **M5.** `WriteTable` computes the totals and widths with `Fold` over
  `rows.Iter()` instead of a hand loop.

Integer parsing reaches bsum with numeric options once arguments convert to
text (STD-PLATFORM-002 M2; PAIN-POINTS #5 and #11).

## Adoption list

**Stand-ins this sprint creates** (each with the slice that removes it):
- The test identity standing in for the call-site location of a typed failure:
  PANIC-LOCATION-001 (`@caller_location` on Expect and an additive
  `TestError.Location`).
- The unchecked System capability passed to `in storage` tests:
  STD-MEMORY-001 M1 (CountingAllocator check).
- `Hex` and `Binary` rewritten over the radix core: STD-TEXT-001 M3 (`x`/`b`
  specs, SR17).
- The forwarding interfaces with no first-party owner yet: STD-MEMORY-001 (List,
  OwnedArray, SmallList, Deque) and STD-TEXT-001 M1 (String, the builders);
  OsString and Path in STD-PLATFORM-002.
- `.ExclusiveLend` for `Mut`: CORE-ITER-PARTITION-001.
- Manual adapter implementers: CORE-GENERATOR-001.
- `@test` discovery: META-DISCOVERY-001.
- The duplicate transcoders in `Std.Platform` and `Std.Sys.Console`, and
  Std.Memory's `TrustedUtf8View`: STD-PLATFORM-002, and STD-MEMORY-001 M5 with
  STD-TEXT-001 M1.

**Stand-ins this sprint removes:**
- bsum's `Larger[T]` (M3).
- The free `WriteRune`: DEFAULT-WITNESS-IDENTITY-001's adoption item (M4).
- TEXT-DEBUG-001's caller-buffer formatting cores (M4).
- Std.Runtime's add-of-maximum decrements: ATOMIC-SUB-001 (M3).
- The old Std.Testing (M1).
- The named adapter structs (M5).
- The hand fold of the `iterator-filter-map-fold` fixture (M5).
- First-party local helpers that duplicate an SR15 member. M3's migration
  script lists each one and replaces it.

## Exit and stop conditions

- **Landable boundaries.** After M1, M2, M3, M4 and M5. Each landing is a full
  slice: tier C on the three surfaces, an S3 receipt and `land -Rebase`, with
  one owner per mechanism.
- **W4.** Two final review rounds, or twelve hours, per milestone. A milestone
  that has not cleared by then does not land: the finished milestones land, and
  the open one moves to a follow-up spec with the same entry rows.
- **Late rows.** If a readiness row has not landed, its milestone does not start
  and the finished milestones land (plan §4).
- **Stop rules.**
  - **Range parity.** If STR gate S3 fails, stop Range in M3 and record the
    missing inlining or range fact. The compiler route stays the one owner,
    and Range moves to a follow-up. Never keep both.
  - **Span iteration parity.** If STR gate S4 fails, the iterator move of M4
    stops the same way.
  - **Source-free trusted members.** If a trusted member's loan facts cannot
    travel source-free, stop M2 and record the projection blocker at
    DECL-VIEWS-001. Never keep a binder route.
  - **Session imports.** Above 85% of the import limit, stop the sprint
    (plan §13).
  - **Compiler gaps.** A compiler gap is repaired at its owner, by pulling a
    readiness row forward, never shimmed in Std. After two similar failures,
    trace the facts and change the hypothesis.
  - **Migrations.** A migration that cannot be mechanical splits its
    milestone (plan §13).
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- **Std owners.**
  - `std/foundation-api.md`: views; Option, Result and Ordering members;
    atomics in Kernel; `Hasher`, `Key`, `HashKey`, `OrderedKey`, `DefaultHasher`;
    Range members; Iterator; TextWriter defaults; `MultiplyWide`; the polish
    section closed; `Comparator[T]` removed, because `SortBy` takes
    `func(T, T): Ordering` (SR27, plan §11).
  - `std/package-architecture.md`: Kernel modules and unsafe modules;
    preludes; Std.Testing in the Kernel tier, test only; Std.Sync without
    atomics.
  - `std/collections.md`: span algorithms; the search vocabulary rule (API B3);
    `Key` and `Lookup`; the Collect hint; forwarding interfaces.
  - `std/text-unicode.md`: the StringView member set; the error shapes;
    transcoding.
  - `std/formatting.md`: the integer text algorithm; TextWriter defaults; Hex
    and Binary until STD-TEXT-001.
  - `std/testing.md`: the Era 1 substrate.
  - `std/synchronization.md`: atomics move to Kernel; lock-free and
    nonblocking; no Thread capability (SR4).
- **Language owners.**
  - `language/iteration.md`: the fused contract, SizeHint, the adapter and
    terminal sets, Copied, Peekable, the `for` classification, Range
    `Reversed`, Collect hole targets.
  - `language/inference.md`: hole-carrying explicit arguments for
    interface-bounded parameters (SR14).
  - `language/arrays.md`: Range members `CountChecked` and `Reversed`;
    fixed-array iteration results.
  - `language/types.md`: Hash, Hasher, the Key law, `MultiplyWide`, intrinsic
    enum Hash and Key.
  - `language/syntax.md`: `@test`, `@prelude`, doc comments.
  - `language/modules-packages.md`: dependency-scoped preludes, test
    overlays.
- **Development.**
  - `development/testing-strategy.md`: UNIT and DOC through `bukc test`.
  - `development/validation-policy.md`: `StdPackageTests` in S3.
  - `development/test-affinity.json`: new rules.
  - `tests/corpus/README.md`: test mode.
  - `compiler/diagnostics.md`: the new IDs.
  - `compiler/projection-interface.md`: prelude sets.
- **Roadmap.**
  - The absorbed specs get their header lines: TEST-001, ITER-TERMINAL-001,
    ITER-ADAPT-001, HASH-001, STD-MINMAX-001, ATOMIC-SUB-001, PARSE-001.
  - `dogfood/bsum/PAIN-POINTS.md`: #23 resolved; #9 and #17 updated.
- **Status.** `status/compiler-primitives.json`,
  `status/compiler-architecture.json`, `status/stdlib-capabilities.json` and
  `status/language-capabilities.json`, per the delta above.
