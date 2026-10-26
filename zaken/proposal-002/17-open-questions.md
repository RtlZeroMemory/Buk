# 17. Decision record

Every question this proposal once left open is now decided. Each decision
states four things:
- the **decision** itself;
- the **reason** for it;
- how it is **verified** during development;
- the **fallback** agreed in advance, used if verification fails.

A fallback never reopens the language design. It changes an implementation, or
replaces a rejected pattern with a checked library alternative. With this
record, the owner's approval of the proposal is enough to start Milestone M0
([16-roadmap](16-roadmap.md), [design/14-process](design/14-process.md)).

Status: decided by the coordinator on 26 October 2026, under the owner's
instruction to finalize; ratified by the owner's approval. The former question
numbers (Q1–Q27) are kept as decision IDs (D-Q1–D-Q27), so older references
still resolve.

## 17.1 Decisions that carry the design

| ID | Decision | Reason | Verified by | Pre-agreed fallback |
| --- | --- | --- | --- | --- |
| D-Q1 | **The view model is the ≤ 30-rule table in [design/06-borrowck](design/06-borrowck.md)** | Declared boundaries; two adversarial rounds closed 16 P1 findings with local rules | M1: the Zaken-0 table, the generated lattice and the dynamic oracle find zero unsound acceptances. M7: a mechanized proof. | A rule found unsound is replaced by rejecting the pattern and providing a runtime-checked Std alternative (handles, `RefCell`). It is **never** replaced by an inferred boundary fact. Needing more than 30 rules fails the gate and forces this fallback. |
| D-Q2 | **Owned structs cannot hold borrowed views; they can hold static views (`static str`)** | The census in [19-borrowing-impact](19-borrowing-impact.md) measured how often real code needs more | ZAB family 1; flagship friction logs | Static views cover the commonest case. Beyond that: `Pool`/`Handle`, indices, owned copies. |
| D-Q3 | **Directory modules** | Go's precedent; files split freely; interface units stay coarse | M2 benchmarks E2/E10 | — (final) |
| D-Q4 | **Stackful tasks: colourless and structured** | Avoids boundary inference and immovable frames ([07](07-concurrency.md) §7.9) | M1 runtime prototype criteria: ≤ 16 KiB per idle task, ≤ 1 µs per switch, Windows guard pages reliable | **An OS-thread-per-task runtime with identical semantics.** Programs do not change. |
| D-Q5 | **The compiler is written in Rust** | Owner decision. Sum types, no GC, Cranelift and LLVM, agent competence | Loop budgets in [design/00-architecture](design/00-architecture.md) | — (owner decision) |
| D-Q6 | **Agent usability does not assume training data** | A compact reference, structured diagnostics and foreign-idiom fixes carry it | ZAB smoke runs per milestone; a full run at M6 | — (no design depends on it; the results steer documentation and diagnostics) |

## 17.2 Decisions that refine the design

| ID | Decision | Reason |
| --- | --- | --- |
| D-Q7 | No in-process panic recovery in 1.0. Isolation is by process: Std's `os.Supervisor` restarts child processes. | Unwinding costs every function; Midori's abandonment model |
| D-Q8 | No catch-all error type in signatures; an application defines one enum | Hidden sets defeat exhaustive `catch` |
| D-Q9 | Arithmetic overflow traps in every build. `+%` and `+\|` wrap and saturate explicitly. `std/core/unchecked` offers `unsafe` unchecked arithmetic for audited hot loops. | One semantics for debug and release |
| D-Q10 | A per-package orphan rule; newtypes otherwise | Coherence stays a cacheable fact of each package |
| D-Q11 | `const if` arms are checked against the interfaces of **every target the package declares support for**. Std ships platform interfaces for all supported targets. | Deterministic on any host |
| D-Q12 | `$"…"` is compiler-checked syntax, lowered to one non-generic call. No variadic generics in 1.0. | Formatting was the only case that needed them |
| D-Q13 | No staging (no reflection inside generic bodies) in 1.0 | Generics checked once; per-declaration caching |
| D-Q14 | No `yield` generators in 1.0. Iterators are structs or `iter.FromFn`. | A coroutine transform or per-generator stacks cost more than they return in 1.0 |
| D-Q15 | Full monomorphization with build-wide deduplication. Layout-shape sharing is a later optimization, not a language feature. | Simplicity; the build gates hold without it |
| D-Q16 | `Map` iterates in **insertion order**, with a random per-process hash seed for DoS resistance | Deterministic programs and tests regardless of the seed |
| D-Q17 | Two iteration protocols: `Iterator` and `Cursor` | Checked generics need items that outlive the next call |
| D-Q18 | One `local` property plus the `Shareable` bound; `@shareable` (with a reason) for `unsafe` wrappers | Replaces Send, Sync and Buk's six crossing facts |
| D-Q19 | An arena-backed container outliving a scratch scope or a `Reset` aborts | P2: a loud runtime check instead of `backed_by` facts |
| D-Q20 | K&R braces, no semicolons. Allman braces get a diagnostic and an automatic fix. | Forced by the newline rule; one canonical layout |
| D-Q21 | The `export` keyword; PascalCase types and functions; camelCase values | Greppable visibility; C# naming |
| D-Q22 | No self-hosting before 1.0. Leaf tools are written in Zaken first. | No training data; Rust stays the reference |
| D-Q23 | `$"…"` builds a lazy `fmt.Text` with no allocation; `String.From(…)` allocates | Formatting is free until a string is needed |
| D-Q24 | `int` is a signed 64-bit integer for lengths and indices; `usize`/`isize` exist only for FFI | No unsigned-underflow bugs in ordinary code |
| D-Q25 | Debug edits relink one object. In-place binary patching is a post-1.0 optimization. | No PE/COFF precedent; T7 ≤ 500 ms holds with relinking |
| D-Q26 | Exported functions write `from(…)` only where E1–E3 do not decide the source. The census measured how often that is. | [19-borrowing-impact](19-borrowing-impact.md) |
| D-Q27 | `take (x) => …` is the owned-lambda spelling, matching the owned function type `take (A) => R` | `take` means "owns" everywhere else |

## 17.3 Additional decisions made while finalizing

| ID | Decision |
| --- | --- |
| D-28 | `Cell` and `RefCell` may hold views (subset-checked); `Mutex`, `RwLock`, `Shared`, `AtomicShared` and `Channel` require `T: Owned` ([04](04-memory.md) §4.3 W3) |
| D-29 | Static views: only literals, `const` items and `embed` results are static; a static view counts as owned for containment |
| D-30 | Kept from Buk: the consuming update `take p with { field: value }`, and `p with { … }` for Copy structs |
| D-31 | One `io.IoError`, owned by `std/io` |
| D-32 | `io.Print` and `io.PrintErr` panic if a write fails (like Rust's `println!`); `io.Out.Write…` is the fallible form |
| D-33 | A scope handle's `Spawn` accepts only `take` lambdas with `fails Never` |
| D-34 | Kind and `local` are declared on exported types; needs-drop and must-finish are computed and hashed into `api` |
| D-35 | A generator, deriver or type function used in a signature must live in an upstream module |
| D-36 | A `view struct` may own non-view fields; views of them borrow the struct (census: removes most compiler-domain rewrites) |
| D-37 | No static mutable views; embedded code uses Std `StaticCell[T]` (once-initialized, hands out one `change T`) |
| D-38 | Std `text.StaticOrString` = owned enum of `static str` or `String` (renamed from `Text` by D-72) (replaces Rust's `Cow<'static, str>` idiom); a borrowed-or-owned view type is `Cow[str]`, a view enum |
| D-39 | A string literal in a position that expects `fmt.Text` is typed as `fmt.Text` (literal typing, like integer literals), so `io.Print("hi\n")` and `io.Print($"…")` both work without overloading or conversions |
| D-40 | No default parameter values in 1.0. Named arguments only reorder. Optional settings use an options struct with `with` updates. |
| D-41 | An ambiguous method call (two interfaces provide the same name) is written `I.M(x, …)` |
| D-42 | An interface with a `@deriver` may have associated types and constants only with defaults, so the signature phase never runs a deriver |
| D-43 | A body sees conformances from its own module and its imports; overlap and the orphan rule are checked per package. Prelude names may be shadowed by a module's own declarations. |
| D-44 | Type-function projections are opaque in body checking, even with concrete arguments. When a type is both `Iterator` and `Cursor`, `for` uses `Iterator`. |
| D-45 | The temporaries of `$"…"` live until the end of the enclosing block, so `let line: fmt.Text = $"…"` is valid |
| D-46 | A package may list `targets = [...]` in `[package]`; the default is the four 1.0 targets. `const if` arms and target files are checked against this list (D-Q11). A value derived from `build.Options` may not appear in any exported signature, constant or layout; one derived from `build.Target` may, only in platform-named modules. |
| D-47 | In a `view struct` that owns non-Copy fields, `from(self)` defaults to **borrow**; a method returning only views of the struct's view fields may opt into inherit with `like(self)` ([design/06-borrowck](design/06-borrowck.md) R1–R2) |
| D-48 | A generic instance is Copy only if the generic type is Copy and all its arguments are Copy (`List[str]` is move-only) |
| D-49 | Rule F depends on every source-capable argument, each in its mode; only borrow-mode sources are passed by reference |
| D-50 | W3's subset check reads "covered by a loan on the same or an enclosing place", so arena nodes (each its own loan on the arena) pass |
| D-51 | A `(A) => R` parameter accepts only non-mutating lambdas; a mutating lambda needs a `change (A) => R` parameter. Owned `take` lambdas may not mutate their captures in 1.0 (counters use `Cell`). |
| D-52 | Two-phase `change` arguments: `list.Push(list.Len())` is accepted; the exclusive loan activates when the call starts ([design/06-borrowck](design/06-borrowck.md)) |
| D-53 | Bare `any I` means `view any I`, except as a `change` parameter; `Box[any I]` is the owned form |
| D-54 | The bound "has no drop glue" (no user `Drop` anywhere in the type and no field that needs dropping; tightened by D-90) is spelled `T: NoDrop`; arena allocation requires it, and does not require `Owned` |
| D-55 | A `const` of a type that needs drop is rejected; Std types offer `static view` forms for constant data |
| D-56 | Layouts are produced in `zaken_sema::layout` (needed by the `.zki` layout section at S3, by compile-time evaluation and by codegen); scope regions are a borrow-checker rule; the operation catalog holds static columns only |
| D-57 | Minimal reflection and `quote` arrive at M4 with basic derive, so `@derive(Eq, Hash, Copy, Debug)` is Std code from the start; M5 adds module splices, json derive and the build program |
| D-58 | Compile-time evaluation runs without full borrow tracking (for speed); the oracle mode runs it in tests. The meta intrinsics `meta_query`, `meta_emit` and `build_declare` count toward the 25-intrinsic budget. |
| D-59 | The cancellation case of an error enum is marked `@cancellation` (stored as `TypeProps.cancel_case`); the compiler never finds it by name |
| D-60 | Interior mutability has one lang item, `mem.Interior[T]`; codegen never marks a pointer to it `noalias` or `readonly` |
| D-61 | An owned `take (A) => R` value stores up to 4 words of captures inline; a larger environment is boxed in the forwarded allocator, so creating one needs `in alloc` in scope |
| D-62 | The whitespace-edit invariant (E1) is per target: on ELF a line shift re-emits no code objects; on PE/COFF and Mach-O, where line tables live in code objects, it re-emits the touched file's partitions |
| D-63 | `analysis::errors` is the only reporter of ZK0416–ZK0419 and ZK0421; body checking records how each call's failure is handled but reports nothing |
| D-64 | A `take self` method may destructure `self` (`let {a, b} = take self`); this does not run `Drop` and is the one permitted way to move fields out of a `Drop` type |
| D-65 | Language-reference amendments from the grammar ([design/02-syntax](design/02-syntax.md)): `with` and `result` are contextual words; `static` is also a type prefix (`static str`); the precedence table includes the prefix forms `try`, `attempt`, `take`, `change`, `spawn` and the `is`/`catch` forms; a line beginning with `?.` continues the previous line, like `.`; `.Case` parses at any operand position and the expected-type check is done by type checking; `let {a, b} = take x` destructuring is a pattern |
| D-66 | Empty or filler `unsafe` reasons are a `zaken check` error (ZK0030), not a formatter rejection, so the formatter stays total |
| D-67 | Semantic hashes are position-free; spans are token-relative, so a whitespace edit inside a body re-checks nothing |
| D-68 | Lint findings use a separate `ZL` code namespace outside the diagnostic budget. JSON columns count UTF-8 bytes, 1-based, with exclusive ends. The optional `origin` field carries generated-code traces. |
| D-69 | Diagnostic code ownership: the analyses own ZK0150–ZK0153 (moves and drops); the borrow checker's drop-check is ZK0129; ZK0141/ZK0142 (task borrow crossings) belong to the borrow checker |
| D-70 | The toolchain command set adds `lint`, `doc`, `affected`, `watch`, `run --interp` and `build --runtime none` to the list in [09-modules-build](09-modules-build.md) §9.9 |
| D-71 | Shared-ownership names: `Shared[T]` (non-atomic count, `local`), `AtomicShared[T]` (atomic count, `Shareable`), `Atomic[T]` (an atomic scalar value) |
| D-72 | The owned static-or-heap string is `text.StaticOrString`; `fmt.Text` remains the lazy formatting value |
| D-73 | Taking the first n items of a sequence is `First(n)`; `Take` always means moving a value out (`opt.Take()`) |
| D-74 | The compiler budgets are full: 25 of 25 intrinsics, 20 of 20 lang items ([design/12-std](design/12-std.md)). Pre-approved fallback: if foldhash or Ryu miss their baseline by more than 10% at M6 without a wide-multiply intrinsic, `MulWide` is added and the intrinsic budget becomes 26 by amendment. |
| D-75 | Two test runs: the full suite (≤ 10 min) for every change, and a milestone-exit deep run (≤ 3 h: full lattice, fuzzing, benchmarks, oracle over everything) |
| D-76 | `task.Within` is a deadline cancel scope on the current task (no child task); `Range[T]` is a builtin type; `Display` lives in `std/core` |
| D-77 | **FFI is a first-class subsystem** ([20-ffi-unsafe](20-ffi-unsafe.md), [design/15-ffi-unsafe](design/15-ffi-unsafe.md)). The toolchain ships clang from the same LLVM release: `zaken cc` compiles C (and `.s` assembly) for `[native]` sources without a system compiler, and the same frontend imports headers. |
| D-78 | Header import produces two generated, readable modules. **Raw**: exact C types, layouts verified against clang's computed sizes and offsets at import time. **Safe**: wrappers generated from ownership facts, giving views from (pointer, length) pairs, owned handles whose `Drop` calls the C free function, `?T` for nullable returns, and error sets from return-code conventions. The facts come from a binding file (`bind.toml`) and from annotations already in headers (Clang nullability attributes, `malloc`/`returns_nonnull`, Windows SAL). |
| D-79 | Raw pointer types: `*T` and `*change T` (single item); `[*]T` and `[*]change T` (many items; arithmetic only in `unsafe`); `[*:0]T` (sentinel-terminated, for C strings); `?*T` nullable with the null niche. C strings convert with `str.FromCStr` (UTF-8 checked) and `String.ToCString(in alloc)`. |
| D-80 | The closed list of unsafe operations: dereferencing a raw pointer, pointer arithmetic, calling an `unsafe func` or `extern` function, reading a union field, accessing a `static var`, bit reinterpretation (`mem.Bits`), and asserting `@shareable` or Std's `may_dangle`. Each `unsafe` block names its reason; `unsafe func` declarations state their preconditions in a `requires` doc block. |
| D-81 | Debug and test builds check unsafe preconditions where they can be checked (null, alignment, sentinel presence, slice-from-raw length within the allocation when known). `zaken test --oracle` runs tests in the interpreter with Tree-Borrows provenance, a built-in Miri that finds undefined behaviour in unsafe Zaken code; foreign calls in that mode go to a libc shim or are reported as unsupported. `zaken build --sanitize=address,thread,undefined` uses LLVM's sanitizers. `zaken audit` lists every unsafe block, extern and `@shareable`. |
| D-82 | Exporting to C: `export extern "C" func` and `@repr(C)` types; `zaken c-header` emits a C header for the exported API; `[package] kind = "staticlib" | "dylib"` builds C-consumable libraries. Zaken panics never unwind into C. |
| D-83 | Callbacks: C function pointers are `extern "C" (A) => R` types. A Zaken `take` lambda becomes a C callback through `ffi.Callback` (a trampoline plus a context pointer). Calls arriving on foreign threads enter the runtime with `task.Enter`. |
| D-84 | Windows bindings in Std (`std/os/windows`) are generated from Microsoft's win32metadata, as windows-rs does, using its SAL annotations for the safe layer. Linux and macOS bindings come from header import of the system SDK. |
| D-85 | Not in 1.0: inline assembly (use `.s`/`.asm` files in `[native]` with `extern` declarations, as Go does), direct C++ import (use C shims), and cross-compiling C dependencies (C uses the host target's SDK). |
| D-86 | A move out of a place reached through a borrow is reported by the moves analysis (ZK0151); the borrow checker does not report it |
| D-87 | A must-finish type used as a generic argument is reported by the type checker (ZK0422: S3 for declarations, S4 for bodies, one pure function); a must-finish value captured by a non-spawn lambda is reported by the analyses (ZK0423) |
| D-88 | `zaken query effects Name` returns the three answers (allocates, blocks, reaches unsafe) together; `allocates`, `blocks` and `unsafe` remain as single queries |
| D-89 | Every remaining "default" in a design document's Open items is adopted as written; the design documents carry no open items at approval |
| D-90 | Round-3 semantics amendments ([review-notes](review-notes.md), Round 3; rule count unchanged at 27): a conformance member must match its interface member's modes, dependency and W1 flows (R6, ZK0116); a function value is Copy only if its captures are Copy and none is a `change` view (R2); only a spawn body may move a capture out (R24); a `Cell`/`RefCell` store adds its loans to the receiver's holders (R13); `@may_dangle` exempts only type arguments whose drop glue uses no loans (R23); arena elements are `NoDrop` (no drop glue) and may be view kinds (R26); the SIG mode producer states R9 exactly. [design/06-borrowck](design/06-borrowck.md) is normative where a chapter's prose lags. |
| D-91 | FFI design choices ([design/15-ffi-unsafe](design/15-ffi-unsafe.md); amendments to other documents are listed in [reviews/ffi-amendments.md](reviews/ffi-amendments.md)). The C scalars (`c_int`, `c_long`, …) are distinct builtin types, not aliases, so `std/ffi` has one interface on every target. Header import is a sandboxed clang bridge that writes a declaration table, followed by a pure `zaken_sema::cimport` over it. Imported structs carry `@c_layout` values from clang, checked by the layout function on every build, and clang's ABI record for each used function is checked against `abi::c`. Creating and casting pointers is safe; only the seven operations U1–U7 are unsafe. An `unsafe func` documents its preconditions in a `/// Requires:` doc section (ZK0700), which replaces D-80's "`requires` doc block". Variadic C functions are called through fixed-arity C shims declared in `bind.toml`. Windows uses only the MSVC ABI, with import libraries generated from win32metadata, so pure Zaken programs link without the Windows SDK. ThinLTO across C and Zaken is an opt-in in 1.0. The FFI adds no keyword, intrinsic or lang item; its diagnostics are ZK0700–ZK0707. A C function that returns a view in a tuple is wrapped as a `view struct`: there is no per-element `from`. |

## 17.4 What remains uncertain, and why it does not block starting

- **Soundness is not proven until M7.** The M1 gate and the oracle running on
  every accepted test program are the defence until then. D-Q1's fallback
  bounds the damage of a hole.
- **Performance targets are targets.** Work-count invariants are gated from M2.
  Wall-time targets are gated at named milestones; a miss requires a written
  redesign, never a carry-over.
- **External facts marked as recalled** in the research reports support none of
  the decisions above.
