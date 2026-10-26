# Std rewrite plan

**Cemented on origin/main by [STD-REWRITE-PLAN-001](slices/STD-REWRITE-PLAN-001.md)
at the owner's request of 15 October 2026; implementation has not started.**
This is draft v3 of 7 October 2026, reconciled on 15 October 2026 with
everything that landed since: the ERA1 integration (`8c1767cb`), the compiler
performance programme (PERF-REDUNDANT-001 to PERF-PARALLEL-001) and the
accepted [Final Borrow Checker plan](borrow-final-plan.md) (FN1–FN7). Draft v2
folded in the findings of five independent verifier agents (spec alignment and
facts; an adversarial review; algorithms and OS APIs; compiler feasibility; API
design); v3 added SR35–SR39.

**Start condition (owner, 15 October 2026, FN1; 22 October 2026, CLOSEOUT-NEXT2; FOUNDATION-8 as amended, owner-decided 2026-10-26).**
No code slice of this plan starts before [BORROW-FOUNDATION-001](slices/BORROW-FOUNDATION-001.md)'s qualification T (its §6: no known wrong-code/ICE, gates G10-G14, generator green, Shadow MIR090 zero untriaged, authentic S3, supported-scope statement). The documents slice E0b is serialized after that sprint's Stage 0. §4 lists the readiness rows each sprint needs and the
borrow-programme sprint each one depends on.

Design changes are the decisions
[SR1–SR39](../development/decision-log.md#2026-10-07-std-rewrite-program-std-rewrite-plan-001-ratified).
Cementing fixed this plan as the programme's schedule. The owner then approved
the whole plan on 15 October 2026 ("I approve all std plans"; coordinator
ruling BP-R76, recorded by
[STD-REWRITE-RATIFY-001](slices/STD-REWRITE-RATIFY-001.md)), so SR1–SR39 are
ratified; the rewrite's code starts at qualification T (§4, FOUNDATION-8 as amended). The existing owners
keep their meaning until an entry's implementing slice lands. A sprint's M1
does not start until every SR entry it implements is ratified; that gate is
met for SR1–SR39. A later amendment of an SR entry still needs ratification
before the M1 of the sprint that implements it, and one that fixes public
semantics needs explicit owner ratification, with no 48-hour default.

Normative owners:
- [Std charter](../std/charter.md), [package architecture](../std/package-architecture.md),
  [Foundation](../std/foundation-api.md) and the Std topic owners in `std/`;
- [Buk source code standards](../development/buk-code-standards.md) and
  [Std code standards](../development/buk-stdlib-code-standards.md), including
  the new Std rewrite source profile, staged in [std-rewrite-source-profile.md](std-rewrite-source-profile.md) until STD-REWRITE-OWNERS-001 moves it into the Std code standards;
- the [async sprint plan](async-sprint-plan.md) for Std.Runtime.

This plan owns:
- the readiness phase and its schedule;
- the sprints' order, entry gates and definition of done;
- the test taxonomy, platform lanes and performance bar;
- what happens to each absorbed spec and renamed API.

Each sprint and readiness spec owns its milestones, technical design, numbered
acceptance and test plan.

## 1. Why a rewrite

The September design (charter, Foundation, topic owners, SB1–SB15) is mostly
kept; SR1–SR39 adjust it where it does not fit the implementation or leaves a
gap. The implementation is not kept. A survey of `lib/` and `src/` at
`4972dbcc` found the following.

**Most of Std is compiler code.**
- List, OwnedArray, Box, SmallList, Shared, Weak, the views, Range, the System
  allocator, hashing and the leak check live in the binder, MIR and LLVM IR.
- Their methods are resolved by spelling in about 2,500 lines of binder tables:
  StorageBinding, BodyBinding, PlaceBinding, RangeBinding and AtomicBinding.
- About 45 of 69 `MirUnaryOperator` cases, about 16 of 44 `MirBinaryOperator`
  cases and six storage terminators exist only for them. RAWSTORAGE-001
  measured 11–19 files touched per intrinsic.
- Builtin names are global, and the `for` loop is expanded by builtin kind.

**What Std owns is small and not production quality.** It is 7,940 lines in
20 packages, 1,081 of them generated scalar conformances. The problems include:
- `StringMap` is a linear scan.
- Text, bytes, OsString and LineReader copy byte by byte, because nothing
  emits memcpy.
- There are three UTF-8 decoders.
- `Hash` has no conformances, and Kernel `Collect` allocates.
- JSON is a toy, and Testing is 19 lines.

**The OS layer is duplicated and inconsistent.**
- 94 `extern`s are exported from nine of the ten Sys packages: 44 from the
  five packages STD-SYSTEM-001 replaces (Scheduling, Sync.Mutex, Sync.RwLock,
  Threading, Time) and 50 from the five STD-PLATFORM-002 replaces (Console,
  Environment, Files and Process; Arguments exports none).
- GetLastError is declared six times, with HANDLE spelled as `i64` in one
  package and a pointer in another.
- Platform is two target files with no shared source and with behavior
  differences: on Linux, `ChildProcess.Close` blocks in `waitpid`, and the two
  targets normalize the wall clock differently.
- The Windows Mutex takes a kernel-mutex syscall per lock, and guards expose
  public fields.

**Runtime is a polling simulation.** The async sprints own its replacement.

**Landed since the survey** (reconciled 15 October 2026). These change inputs
of the plan, not its shape:
- **ERA1 (`8c1767cb`).**
  - [DERIVE-001](slices/DERIVE-001.md) landed `@derive(From, Eq, Hash, Ord)`
    over today's `HashState` (row `lang.derive`). The Debug and Clone derives
    are the new readiness slice [DERIVE-002](slices/DERIVE-002.md);
    STD-CORE-001 M3 moves the Hash derive to Hasher.
  - [FLOAT-001](slices/FLOAT-001.md) landed `f32`/`f64`, including the exact
    `ToBits`/`FromBits` conversions the float-text algorithms need.
  - [INTERP-001](slices/INTERP-001.md) landed typed `$"…"` under decisions
    IB1–IB3: `WriteFormat`/`AppendFormat` sinks over the `FormatValue`,
    `FormatPair` and `FormatSpecValue` products, and `String.Format`. SR17's
    FormatSource and `Print` design is now a migration of that surface, the
    new readiness slice [INTERP-002](slices/INTERP-002.md).
  - [ERROR-COMPOSE-001](slices/ERROR-COMPOSE-001.md),
    [TRY-MARKER-001](slices/TRY-MARKER-001.md) and
    [EXEC-ERGO-001](slices/EXEC-ERGO-001.md) landed failure sets, the
    visible `try` marker and Direct calls without `await`; the
    [SYNTAX-ERGO-001](slices/SYNTAX-ERGO-001.md) bundle landed value `if`,
    value blocks, `{}` arms, `_ =`, fallible `Main`, text constants, the
    prelude `Result` and pattern alternatives.
  - [RECURSIVE-STORAGE-001](slices/RECURSIVE-STORAGE-001.md) made recursive
    types through `Box`, `List` and `OwnedArray` legal (RS1) with structurally
    recursive derives (RS5, depth evidenced to 800 levels), and Kernel
    `Option`/`Result` derive `Eq` and `Ord` (RS9). Std code may rely on both.
    Iterative traversal and constant-stack derives (RECURSIVE-TRAVERSAL-001)
    and recursive storage with cleanup obligations (RECURSIVE-RESOURCE-001)
    remain unimplemented; a Std owner that needs either waits for that slice
    (§13).
  - [CALLABLE-ENV-DROP-001](slices/CALLABLE-ENV-DROP-001.md) landed callable
    environment reclaim and the `must_drop` callable contract component (CE2).
    Every Std one-shot (`func take`) callback parameter is
    `must_drop func take` (CE7, whose amendment of AT4 the owner ratified on
    15 October 2026). `must_drop` concerns the environment's obligations (CE2),
    not how often the callback runs: a callee that may skip it (Option and
    Result combinators, `GetOrInsertWith`, `Once.GetOrInit`,
    `CacheCell.GetOrInit`) still cleans it up. Every sprint and readiness spec
    writes them that way; repeatable callbacks (`func`, `func change`) stay
    unmarked.
  - Container-only defects found in ERA1 are superseded by this rewrite under
    the owner's applicability rule of 9 October 2026, and the rewrite carries
    them as must-pass regressions (§7.4).
- **Compiler performance programme** (Sprints 1–5, through PR #78). Std is
  prepared into the library store by `grants` (`bukc prepare`), the compile
  host `bukc-host` and its client `bukc` serve warm builds, MIR is verified once
  at SemanticGeneric (Paranoid and Shadow for tests and S3), and native code is
  emitted per stable partition. The strict numeric policy's `mirWork` was
  5,344,379 of `MaxMirWork` 10,000,000 at GT5 (it was 9,655,514 at the
  programme's baseline, 84.4% of it Std.Kernel's pipeline). The
  performance plan's risk K5 asks this plan for a `mirWork` gate (§7.5).
- **Final Borrow Checker plan** (accepted 13 October 2026, FN1–FN7). It owns
  the checker this rewrite builds on; §4 lists what each Std sprint needs
  from it. FN4 (BORROW-CORE-001 T2.5) deletes the production-dead
  backing, region, mark and rewind solver inputs before E0, which the old Arena
  design expected to delete itself; it keeps `GenerationBoundLoan` and the
  `ResetAccess`/`RewindAccess` kinds. STD-MEMORY-001 M3 starts from that tree
  and owns only the Arena-specific remainder.

The plan rewrites each tier once and deletes its compiler twin in the same
milestone. Each Windows/Linux pair becomes shared code over one Sys layer.
Every hot path gets a named algorithm with evidence.

## 2. End state

```text
Std.Kernel        language vocabulary, views, atomics, cells, protocols, iterators, span/byte/text
  |               algorithms, integer text, hashing core, Key (an implicit dependency of every package)
Std.IO            Reader/Writer, caller-buffer algorithms, Utf8Writer, IoError (Kernel tier)
Std.Testing       Expect, IteratorLaws, Arbitrary core, test allocators (test overlays only)
  |
Std.Sys.Win32 | Std.Sys.Posix   exact C declarations, error channels, per-target layouts
Std.Sys           core concerns: Memory, Entropy, Errors, Threads, Wait, Clock, NativeLock, System
Std.Sys.Host      host concerns: Files, Directories, Console, Process, Environment, Arguments,
  |               Net, Signals
Std.Time, Std.Random             temporal values and clocks; entropy and generators
  |
Std.Memory, Std.Unicode,         allocators, owned storage, collections, owned text,
Std.Serialization, Std.Json      formatting materialization; Unicode data; serialization
  |
Std.IO.Buffered, Std.Sync,       buffering; blocking locks; native threads; paths, files,
Std.Thread, Std.Platform         processes, console, sockets, termination
  |
Std.Runtime                      async runtime (async sprint plan)
  |
Std.Testing.Host                 Golden, Bench (test overlays only)
```

The SB3 rules are unchanged:
- a package depends only on its own tier or earlier tiers;
- no re-exports;
- exported `extern`s exist only in the ABI base.

SR4–SR7 move atomics into Kernel, put Std.IO in the Kernel tier, put Time and
Random below Memory, split Sys into a core and a host package over one ABI
base, and add Std.Unicode.

The graph above shows packages. The module paths users import name concepts,
one level under `Std` (SR37). A package may declare any module path
(`language/modules-packages.md`), so the two maps are independent:

| Module | Package | Holds |
| --- | --- | --- |
| `Std.Kernel` and its concern modules `Std.Kernel.Text`, `.Scalars`, `.Numbers`, `.Format`, `.Sources` | Kernel | the authenticated vocabulary, mostly reached through the prelude: Option, Result, Never, Ordering, the views, ranges, Iterator and the protocols (Eq, Ord, Hash, Key, Clone, ToOwned, From, TryFrom, DisplayFormat, Debug, TextWriter, FormatSource, Parse), `Swap`, `Replace` |
| `Std.Atomics`, `Std.Hashing`, `Std.Cells` | Kernel | Atomic and orders; HashSeed, Hasher, DefaultHasher; RawCell, MutCell, CacheCell |
| `Std.IO` | IO | Reader, Writer, IoError, IoErrorKind, NativeErrorCode, ByteReader, ByteWriter, ByteOrder, `Copy` |
| `Std.Testing` (with `.Generate`), `Std.Testing.Host` (with `.Golden`, `.Bench`) | Testing, Testing.Host | Expect, TestError, ForAll, Generate, test allocators; Golden, Bench |
| `Std.Memory` | Memory | System, Arena, FixedStorage, Layout, Allocation, AllocatorProvider, Box, Shared, Weak |
| `Std.Memory.Storage` | Memory | the unsafe element operations (RawStorage stays in the `Std.Memory` root, SB14) |
| `Std.Collections` | Memory | List, OwnedArray, SmallList, HashMap, HashSet, OrderedMap, OrderedSet, Deque, PriorityQueue, BitSet, Pool, Handle, the span `SortStable` forms |
| `Std.Text`, `Std.Bytes` | Memory | String, StringBuilder, Ascii; ByteBuilder, OwnedBytes |
| `Std.Unicode`, `Std.Time`, `Std.Random`, `Std.Serialization`, `Std.Json`, `Std.Sync`, `Std.Thread`, `Std.IO.Buffered` | their packages | as named |
| `Std.Files`, `Std.Paths`, `Std.Console`, `Std.Process`, `Std.Environment`, `Std.Net`, `Std.Errors`, `Std.Ffi` | Platform | file functions and handles; paths and OS strings; console streams and terminal; Command, Args, Termination; environment; sockets; system messages; CString |
| `Std.Runtime`; `Std.Sys`, `Std.Sys.Win32`, `Std.Sys.Posix`, `Std.Sys.Host` | Runtime; Sys packages | async runtime; the OS layer |

The preludes are Kernel's (Option, Result, Never, Ordering, StringView, Span,
MutableSpan, View, MutView, Range, RangeInclusive, Allocator, AllocError) and
Memory's (List, String). `import Std.Files;` binds `Files` (MODULE-ALIAS-001).

**Stays in the compiler** (SB13's permanent substrate, SR9–SR11, SR29):
- **Scalars and fixed arrays.**
  - Scalars and their intrinsic operations, including the integer, endian,
    enum and flags members.
  - `[T; N]`, including its member surface (language/arrays.md keeps it
    compiler-owned).
- **Views and raw memory.**
  - View/MutView and the machine-address primitive.
  - The views' representations and trusted cores: `FromRaw`,
    `FromTrustedUtf8`, `AsBytes`, `Count`, `AsPtr`, and the narrowing,
    `SplitAtMut` and `GetDisjointMut` loan-minting cores.
  - The raw-pointer family (including unaligned reads for SWAR cores) and
    Out/OutPtr; inline `Uninit`; atomics; the place swap under Kernel `Swap`.
  - The bulk memory primitives, `MultiplyWide` and `SpinHint`.
- **Allocation.**
  - The Allocator capability and its adapter thunks; `in:` forwarding.
  - StorageReclaim, `RawStorage`, `Layout.Of` and Scratch.
- **Process and ownership facts.**
  - The process-global cells (ProcessSeed, FreshIdentity, the termination
    request).
  - RawCell with address-sensitive passing; obligation carriers and
    conditional cleanup; exit-aware cleanup.
  - The crossing roles.
  - `Copy`/`MustDrop` and the authenticated Kernel identities.
- **Language and runtime machinery.**
  - The `for` expansion and process entry.
  - Arguments, exit, Panic descriptors and Trap.
  - Suspension, frames and host entry.
  - Closures and erased dispatch.
  - Thread trampolines and structured joins.
  - The test runner's containment and test-point primitives; `@test`
    discovery until META-DISCOVERY-001.
  - The benchmark optimization barrier behind `Observe` (STD-DATA-001 M5).

**Leaves the compiler:**
- the binder spelling tables for views, containers and Range;
- the global builtin-name route for Std types (scalar, `C.*` and pointer
  spellings stay) and the legacy `buk.protocol/*` duplicates;
- every container, Range and hashing intrinsic with its MIR, verifier,
  projection and loan-table rows;
- the System provider IR and the leak counter;
- container cleanup synthesis;
- `SmallListIterator` and RangeIter authentication;
- `HashState.Seed`/`Mix`;
- the seven bootstrap-temporary lock roles.

STD-QUALIFY-001 reports the counts before and after (the SB9 substrate budget).

## 3. Sprints and readiness slices

**Sprints.** A sprint is planned, specified and reviewed as one unit, as in the
[async plan](async-sprint-plan.md#1-what-a-sprint-is). It lands as one slice,
or as several at the boundaries its spec marks landable (W4: two final review
rounds; twelve hours per milestone). Each landing is a full slice: tier-C
review on the spec's three surfaces, an S3 receipt and `land -Rebase`.
- A pre-review after M1 is required by SR1 (generalizing AT8). The coordinator
  and the final reviewers check that it happened; the harness does not
  enforce it (its `preReview` evidence is optional and hash-bound only when
  supplied).
- A landable boundary leaves one owner per mechanism. No new route sits beside
  the route it replaces, with one bounded exception (SR1): a predecessor
  package that a later milestone of the same program deletes may stay
  *frozen* (no new importer, no new export, its remaining importers named and
  checked by a structural test) until that milestone replaces its last
  consumer.
- Every milestone's first deliverable is its public signature table (SR33),
  reviewed at the pre-review or at the start of the milestone's review.
- No gate is suspended; this is not a relaxed process.

**Readiness slices.** These are ordinary slices, mostly compiler work, that
land before the sprint milestone consuming them. Keeping them separate keeps
each compiler mechanism under its own design gate and review, and keeps
sprints reviewable. Where a design gate in this plan, a sprint spec or a
readiness spec names a recommended default, the recommended defaults are
approved by the owner (2026-10-15); deviating needs a recorded decision.

**Required sections.** Every sprint spec has these sections:
- entry criteria;
- milestones with technical design and code owners;
- out of scope;
- numbered acceptance;
- a typed test plan;
- review surfaces;
- greenfield (adds and deletes);
- an identity and ledger delta;
- performance evidence;
- flagship use (P3);
- adoption list (SB8);
- exit and stop conditions;
- documents and ledgers.

## 4. Entry gate and the readiness phase

**Program entry** (hard). E0 (as completed by BORROW-FOUNDATION-001 through qualification T) comes before any code slice of this plan. E0b is the plan's first slice: documents only, serialized after Stage 0, before any readiness row or sprint. E1–E6 come before STD-CORE-001.

**Ratification** (owner, 15 October 2026; ruling BP-R76). SR1–SR39 are
ratified, so no sprint waits on a ratification of them: once qualification T lands the rewrite starts straight up with R0 of the schedule (E0b, STD-REWRITE-OWNERS-001, is already landed by then). A later amendment of an SR entry is ratified before the M1
of the sprint that implements it. Every design gate that names a recommended
default has that default approved by the owner (2026-10-15); deviating needs a
recorded decision. The stub gates with no default (DEFAULT-PARAM-001,
NAMED-PAYLOAD-001, CLOSURE-ASSIGN-001 and CORE-CLONE-BACKING-001) are settled
by their readiness slices under the coordinator's delegation.

| ID | Item | Gives the rewrite | State (15 October 2026; E0 and E0b 23 October) |
| --- | --- | --- | --- |
| E0 | [BORROW-QUALIFY-001](slices/BORROW-QUALIFY-001.md), the last sprint of the [Final Borrow Checker plan](borrow-final-plan.md) | the qualified checker; its assessment states which borrow facilities the rewrite relies on are qualified (place lending, views as places, owner indexing, generic iterator item relations) | code landed at `819d2461c` (PR #85) with every exit gate of its [dated record](assessments/borrow-qualify-001/README.md) open; no qualification claimed; the start condition also waits for [BORROW-CLOSEOUT-002](slices/BORROW-CLOSEOUT-002.md) (CLOSEOUT-NEXT2) |
| E0b | [STD-REWRITE-OWNERS-001](slices/STD-REWRITE-OWNERS-001.md), the first slice of this plan (documents; serialized after BORROW-FOUNDATION-001's Stage 0, FOUNDATION-8 as amended) | the ratified SR text (SR1–SR39, owner, 15 October 2026) applied to the design owners (`std/`, `language/`); the review policy's sprint rules; the async spec edits of §6; the design ledgers; the Buk Stdlib skills; the [staged source profile](std-rewrite-source-profile.md) moved into the Std code standards | queued (stub) |
| E1 | [MEMORY-SAFETY-003](slices/MEMORY-SAFETY-003.md) (including [VIEW-WRITE-001](slices/VIEW-WRITE-001.md)) and [EDGE-RECLAIM-001](slices/EDGE-RECLAIM-001.md) | span element writes; struct-held storage owners admitted (the SEM151 part) | landed (PR66; EDGE-RECLAIM-001's SEM151 part in PR69); BORROW-BASELINE-001 T1.9 records MEMORY-SAFETY-003's receipt truth |
| E2 | [SYNTAX-ERGO-001](slices/SYNTAX-ERGO-001.md) as expanded by the owner and Astra (it folds in [TRY-MARKER-001](slices/TRY-MARKER-001.md) and the Era 1 syntax ergonomics) | the final source idiom (below) | landed in ERA1 except three items, which are now readiness rows (below) |
| E3 | [TEXT-CONST-001](slices/TEXT-CONST-001.md) with [PRELUDE-RESULT-001](slices/PRELUDE-RESULT-001.md) | text constants; Result in the prelude | landed (PR67) |
| E4 | [BKI-ENCODING-001](slices/BKI-ENCODING-001.md), then [UNSAFE-CAPSULE-CALL-001](slices/UNSAFE-CAPSULE-CALL-001.md) | the artifact encoding before generic growth; unsafe generic calls through capsules | queued |
| E5 | [GENERIC-IFACE-001](slices/GENERIC-IFACE-001.md), then [STD-COLLECT-001](slices/STD-COLLECT-001.md) | parameterized interfaces; `FromIterator`; Kernel no longer names List | queued |
| E6 | [ASYNC-PROTOCOL-001](slices/ASYNC-PROTOCOL-001.md) M1 | both validation lanes for Std (SR3) | queued |

**E2 items the rewrite requires** (SR2): value `if` and value blocks, `_ =`,
`{}` arms, fallible `Main`, `try` markers, pattern alternatives, execution
ergonomics (`await` only where suspension is possible, EXEC-ERGO-001's
contract), default parameter values, named union payloads, and assignment as a
closure expression body (`|n| count += n`, which the grammar admits and the
parser rejects today). A default is a
Direct, infallible, non-allocating expression evaluated in the caller at each
call, so `seed: HashSeed = HashSeed.Fresh()` gives every map its own seed. An item that the expanded SYNTAX-ERGO-001 does not deliver
becomes a readiness row before its first consumer:

| Item | Owner | First consumer | State (15 October 2026) |
| --- | --- | --- | --- |
| pattern alternatives | [PATTERN-ALTERNATIVE-001](slices/PATTERN-ALTERNATIVE-001.md) | STD-CORE-001 M1 | landed (PR67) |
| failure sets | [ERROR-COMPOSE-001](slices/ERROR-COMPOSE-001.md) | STD-CORE-001 M3 (`Expect`), M5 (adapters) | landed (PR70) |
| execution ergonomics | [EXEC-ERGO-001](slices/EXEC-ERGO-001.md) | STD-CORE-001 M4 (Direct iterator calls without `await`) | landed (PR70) |
| default parameter values | [DEFAULT-PARAM-001](slices/DEFAULT-PARAM-001.md) (new L1 readiness slice; ERA1 did not deliver it) | STD-COLLECTIONS-001 M1 (`HashMap.Create(seed = HashSeed.Fresh(), …)`); STD-MEMORY-001 M4; STD-SYSTEM-001 M4 | queued |
| named union payloads | [NAMED-PAYLOAD-001](slices/NAMED-PAYLOAD-001.md) (new L1 readiness slice; ERA1 did not deliver it) | STD-CORE-001 M3 (compare-exchange results) | queued |
| assignment as a closure expression body | [CLOSURE-ASSIGN-001](slices/CLOSURE-ASSIGN-001.md) (new L1 readiness slice; ERA1 did not deliver it) | STD-SYSTEM-001 M3 (`counter.WithLock(\|count\| count += 1)`) | queued |

**Readiness slices** (each lands before the milestone in "Needed by"; lane in
brackets):

| Slice | Needed by | Scope |
| --- | --- | --- |
| [TEXT-DEBUG-001](slices/TEXT-DEBUG-001.md) [S] | STD-CORE-001 M1 | `Debug` and OD7 escaping |
| [STD-LINT-001](slices/STD-LINT-001.md) [H] | STD-CORE-001 M2 | Std lint as a ratchet: rules, per-sprint exemption lists, `bukc fix` idiom gate, API diff, export coverage |
| [DEFAULT-SELF-REPR-001](slices/DEFAULT-SELF-REPR-001.md) → [OPAQUE-RESULT-001](slices/OPAQUE-RESULT-001.md) [G] | STD-CORE-001 M2 | `opaque Iterator[Item = …]` results on members of generic types (view iteration members) |
| [MODULE-ALIAS-001](slices/MODULE-ALIAS-001.md) (new) [L1] | STD-PLATFORM-002 M3 (`Files.…`); STD-DATA-001 M2 (`Json.…`); every earlier `import Std.X;` example | `import Std.Files;` binds `Files` for a module of a dependency package (SR37) |
| [VIEW-PLACES-001](slices/VIEW-PLACES-001.md) (new) [C] | STD-CORE-001 M5; STD-SYSTEM-001 M3; STD-COLLECTIONS-001 M1 | compound assignment through a write token (`count += 1`), field and element compound paths, destructuring through views, referent-first member calls through views (SR35) |
| [OWNER-INDEX-001](slices/OWNER-INDEX-001.md) (new) [G] | STD-MEMORY-001 M4 (then M5 and M6); STD-TEXT-001 M1 | `x[i]`, `x[a..b]` and their writes on `SpanSource`/`MutableSpanSource` owners, lowered to the span place (SR36) |
| [OPAQUE-BOUNDS-001](slices/OPAQUE-BOUNDS-001.md) (new) [L1] | STD-CORE-001 M3 (RangeIter); RAWCELL-001; every Std owner from STD-MEMORY-001 on | `requires` on `opaque` declarations, which struct, view struct and union declarations already take, merged into every member and conformance, so payload-generic Std owners state the BF-G3 permission once |
| [DECL-VIEWS-001](slices/DECL-VIEWS-001.md) [G] | STD-CORE-001 M2 | `@builtin_representation`; Kernel declares the views; a declaration-keyed, projected member table; literal and slice typing keep compiler identities regardless of imports; the implicit Kernel dependency (SR8's first bullet) |
| [SEALED-INTERFACE-001](slices/SEALED-INTERFACE-001.md) (new) [L2] | STD-CORE-001 M3 | exported sealed interfaces (`Step`, `Integer`, `AtomicValue`, `AtomicInteger`, `IntegerRange[T]`, and `Summable` in M5); specialization authority checked at binding as at signing, so the generated byte-path specializations are admitted |
| [PANIC-REPORT-001](slices/PANIC-REPORT-001.md) (new) [C] | STD-CORE-001 M3 | Panic reasons, `StaticText`, descriptors, startup printing |
| [DEFAULT-WITNESS-IDENTITY-001](slices/DEFAULT-WITNESS-IDENTITY-001.md) → [IFACE-GENERIC-DEFAULT-001](slices/IFACE-GENERIC-DEFAULT-001.md) [G] | STD-CORE-001 M4 | Kernel-owned and method-generic default members (TextWriter, the forwarding interfaces, Iterator) |
| [GENERIC-EFFECT-001](slices/GENERIC-EFFECT-001.md) [G] | STD-CORE-001 M4 | `noalloc` through generic writers |
| [GENERIC-PANIC-EDGE-001](slices/GENERIC-PANIC-EDGE-001.md) [C] (a member of BORROW-PRECISION-001, so it lands before E0 unless that sprint ejects it) | STD-CORE-001 M4 | generic `Set` and element writes in safe code (MS-VW1, BF-G3); algorithm cores that move elements through unsafe pointer operations do not wait for it |
| [INLINE-CAPSULE-001](slices/INLINE-CAPSULE-001.md) (new) [G] | STD-CORE-001 M4 | small non-generic functions ship inlinable bodies in `.bki`, so Kernel hot paths called from other packages are not external calls. It is not LTO, which stays parked. |
| [CONST-TABLE-001](slices/CONST-TABLE-001.md) (new) [L1] | STD-CORE-001 M4 | literal constant tables of scalars in read-only data, with static-backed views: digit pairs, prefilter ranks, Unicode and float tables |
| [RELATION-SOURCE-001](slices/RELATION-SOURCE-001.md) [C] | STD-CORE-001 M4 | builtin relation facts in source. Acceptance is re-scoped to a raw-pointer-backed type. |
| [STD-HARNESS-001](slices/STD-HARNESS-001.md) (new) [H] | STD-CORE-001 M4 (benchmarks); STD-PLATFORM-002 M1 (lanes) | `bench/` with pinned Rust and C baselines; a non-root Linux lane on a digest-pinned image; ConPTY and IPv6 probes |
| [DERIVE-002](slices/DERIVE-002.md) (new; DERIVE-001 landed From, Eq, Hash and Ord in ERA1) [L2] | STD-CORE-001 M5 | derived Debug and Clone (the Clone half after CORE-CLONE-BACKING-001). STD-CORE-001 M3 is the sole owner of moving DERIVE-001's Hash synthesizer to the Hasher protocol and of the `Key` and `OrderedKey` derives, because it deletes `HashState` (ruling BP-R71) |
| [CORE-CLONE-BACKING-001](slices/CORE-CLONE-BACKING-001.md) (new stub) [C] | DERIVE-002's Clone half | the Clone backing rule of `language/derivation.md`, a prerequisite of Clone derivation |
| [ALLOC-PROTOCOL-001](slices/ALLOC-PROTOCOL-001.md) [G] | STD-MEMORY-001 M1 | `AllocatorProvider`; the capability built from adapter thunks; the extended provider table (SR9) |
| [RAWCELL-001](slices/RAWCELL-001.md) (new) [C] | STD-MEMORY-001 M1 | RawCell; address-sensitive passing; `synchronized-owner`; MutCell and CacheCell |
| [ABI-INTEXT-001](slices/ABI-INTEXT-001.md) [L2], [FFI-SYMBOL-LINK-001](slices/FFI-SYMBOL-LINK-001.md) [C] | STD-MEMORY-001 M1 (the first ABI-base work) | narrow-scalar extension; local and imported extern agreement |
| [OWNER-FACTS-001](slices/OWNER-FACTS-001.md) (new) [C] | STD-MEMORY-001 M1 (capability fields in user types), M2 (carriers) | obligation carriers; conditional `@cleanup` and the storage release of raw owners; capability fields and crossing; `unique-owner` and `shared-refcount` roles |
| [REJECTED-PROPAGATION-001](slices/REJECTED-PROPAGATION-001.md) (new) [L2] | STD-MEMORY-001 M4 | `Rejected[T, E]` converts to `E` for obligation-free T (SR31) |
| [GENERIC-SEND-BOUND-001](slices/GENERIC-SEND-BOUND-001.md) [G] | STD-MEMORY-001 M7 | `requires T: Send` for Shared and the crossing roles; a `Share` bound for generic Shared crossing is an open question |
| [FFI-VARIADIC-001](slices/FFI-VARIADIC-001.md) (new) [C] | STD-SYSTEM-001 M1 | exact variadic C calls: `syscall` (futex), `openat`, `ioctl`, `fcntl` |
| [TEST-POINTS-001](slices/TEST-POINTS-001.md) (new) [C] | STD-SYSTEM-001 M1 | compiler test points and the `runtime-test` build option, which ASYNC-FRAMES-001 reuses |
| ASYNC-PROTOCOL-001 M2–M5 (ASYNC-PROTOCOL-002 when M1 lands alone) [M] | STD-SYSTEM-001 M3 | the model explorer, on which STD-SYSTEM-001 M3 writes the Std lock, Once and Condition models |
| [EXIT-CLEANUP-001](slices/EXIT-CLEANUP-001.md) (new) [C] | STD-SYSTEM-001 M3 | exit-aware cleanup |
| [PLACE-LOAN-001](slices/PLACE-LOAN-001.md) (new) [C] | STD-TEXT-001 M1 (the Utf8Writer step) | `MutView.Of(change place)` and `View.Of(place)`: lending a whole place with its loan |
| [INTERP-002](slices/INTERP-002.md) (new; INTERP-001 landed `$"…"` under IB1–IB3 in ERA1) [L2] | STD-TEXT-001 M3 | SR17 over the landed interpolation: FormatSource, FormatSpec checking, FormatWith, Print; `WriteFormat`, `AppendFormat` and the `FormatValue` products are replaced, not kept beside it |
| [FORMAT-001](slices/FORMAT-001.md), then [DOC-LINT-001](slices/DOC-LINT-001.md) [H] | STD-QUALIFY-001 M4 | formatter parser; checked documentation |

**Borrow-programme dependencies.** Under E0, every sprint of the
[Final Borrow Checker plan](borrow-final-plan.md) has landed before any slice
here starts, so no Std slice waits on a running borrow sprint. Three things can
still be missing at E0: a member that its sprint ejected (OR5), an owner-only
decision that was not ratified, or a facility that the qualification does not
cover. The table gives each borrow outcome the rewrite relies on, with its
owning sprint, its Std consumers and the rule a consumer follows if it is
missing. On 15 October 2026 none of these outcomes is on origin/main. Each
outcome has an ID (BO1–BO12) that the sprint specs' borrow-outcome tables use
unchanged.

| ID | Borrow outcome | Owner in the programme | Std consumers | If it is missing at E0 |
| --- | --- | --- | --- | --- |
| BO1 | Scratch and allocation backing cannot escape through Change inputs (BA8; C33, SCRATCH-CLAIM-CONTAINER-ESCAPE-001; SEM351, SEM356) | BORROW-CORE-001 (Sprint 2), soundness row | STD-MEMORY-001 (Arena- and Scratch-backed values, builders); STD-CORE-001 M5 (`Collect`, adapters); STD-COLLECTIONS-001 (Collect targets) | Not optional, because wrong code is never deferred. `Collect` over a claim-retaining iterator stays rejected, and such an iterator declares a non-independent ItemRelation. |
| BO2 | The proposed Change-input retention source for allocation backing | Owner row pending in the borrow programme. Its implementing slice is named when it is decided. | STD-CORE-001 M5 and STD-COLLECTIONS-001 (`Collect` and `Extend` over claim-retaining iterators) | The rule of the row above applies, and the consuming milestone records the exclusion in its acceptance. |
| BO3 | Write-token retention at calls: each MutView argument's referent conservatively retains every other argument | BORROW-CORE-001 (its C33 work, SCRATCH-CLAIM-CONTAINER-ESCAPE-001) | VIEW-PLACES-001, PLACE-LOAN-001, OWNER-INDEX-001; STD-TEXT-001 M1 (Utf8Writer); STD-SYSTEM-001 M3 (`WithLock` over tokens); every MutView token API | The rule itself is conservative and sound: a scratch-backed value is never written through a token into longer-lived storage. `slot.Replace(take next)` with heap values stays valid. |
| BO4 | One total disposition join for fallible Take | BORROW-CORE-001 (its fallible-join disposition work) | STD-MEMORY-001 (`Box.Create`, `Shared.Create` and List insertion failing `Rejected[T, AllocError]`); REJECTED-PROPAGATION-001; STD-COLLECTIONS-001 (fallible insertion) | Not optional, because it removes false Committed facts. |
| BO5 | Sound fallible-Take shapes re-admitted by FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` disposition (its owner row prepared by BORROW-BASELINE-001 T1.10): ThenCommit, FailViaLocal, ChangeParam, UseCleanup, StoreThenReturn, Keep hand-back, ChangeLocalConsume, ThunkIntoResultCallee and mutable-alias retention | BORROW-PRECISION-001 (Sprint 4), owner-only decision | The consumers of the row above | Std code avoids these shapes. A milestone that cannot avoid one is blocked on FALLIBLE-TAKE-RECLAIM-001 and records the blocker (§7.1). |
| BO6 | Generic forwarding of associated item relations (qualification residual RR15) | BORROW-PRECISION-001 T4.2 (REPAIR or NEW) | STD-CORE-001 M5 (iterator adapters over borrowed items); the iterators of STD-COLLECTIONS-001 and STD-TEXT-001 | Adapters over borrowed items stay within the qualified scope. NEW rows keep their design gate. |
| BO7 | `prior_backed_by(result, slot)` for Replace (FN2, REPLACE-RESULT-BACKING-001) | BORROW-PRECISION-001 | Kernel `MutView.Replace` (STD-CORE-001); `Replace(index, take value)` on owners (SR36, OWNER-INDEX-001); VIEW-PLACES-001 | The Replace result keeps today's conservative backing. |
| BO8 | Field-store loans (FIELD-STORE-LOAN-001) | BORROW-PRECISION-001 | View-holding structs, iterators and cursors (STD-CORE-001 M2 on; STD-TEXT-001; STD-DATA-001's JSON reader) | Such a struct is built whole, never by storing a view into a field of a local holder. |
| BO9 | BORROW-PRECISION-SURVIVORS-001 (generic wrappers that return parts, `Items(arr[i].L)`), EMPTY-CASE-EVIDENCE-001, PARTIAL-MOVE-RECLAIM-001, GENERIC-PANIC-EDGE-001 | BORROW-PRECISION-001 | Option and Result combinators (STD-CORE-001 M3); container accessors (STD-MEMORY-001); tree and node code (STD-COLLECTIONS-001 OrderedMap); generic element writes (STD-CORE-001 M4) | The milestone uses the qualified shapes and records the blocker. It never adds a Std workaround (§13). |
| BO10 | Disjoint-sibling writes through authenticated DisjointLoans facts (FN7); coincident-use liveness; call-result origins in loops | BORROW-BASELINE-001 and BORROW-CORE-001 | `SplitAtMut`, `GetDisjointMut` and chunk iterators (STD-CORE-001) | No fallback: not optional. |
| BO11 | The qualified scope. BORROW-QUALIFY-001's assessment says, for each facility this plan relies on, whether it is qualified: place lending, views as places, owner indexing, generic iterator item relations and relation facts in source | BORROW-QUALIFY-001 | Every readiness row of §4. RELATION-SOURCE-001, VIEW-PLACES-001, PLACE-LOAN-001 and OWNER-INDEX-001 are Std-rewrite work built on the qualified checker (borrow plan §7). | A facility outside the qualified scope is built by its readiness slice, under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Every milestone that designs around "the checker rejects this" | The milestone cites the census row, or adds one. |

**Readiness per sprint.** A sprint's M1 starts when E0, E0b, the E1–E6 items
it needs and the rows below have landed. A later milestone waits only for its
own rows (the "Needed by" column above).

| Sprint | Readiness rows before M1 | Rows before later milestones | Borrow outcomes it relies on (owning borrow sprint) |
| --- | --- | --- | --- |
| 1 STD-CORE-001 | TEXT-DEBUG-001, MODULE-ALIAS-001 and the other M1 rows of its spec; STD-LINT-001 (scheduled before M1, first used by M2) | M2: DEFAULT-SELF-REPR-001 → OPAQUE-RESULT-001, DECL-VIEWS-001. M3: OPAQUE-BOUNDS-001, SEALED-INTERFACE-001, PANIC-REPORT-001, NAMED-PAYLOAD-001. M4: DEFAULT-WITNESS-IDENTITY-001 → IFACE-GENERIC-DEFAULT-001, GENERIC-EFFECT-001, GENERIC-PANIC-EDGE-001, INLINE-CAPSULE-001, CONST-TABLE-001, RELATION-SOURCE-001, STD-HARNESS-001. M5: VIEW-PLACES-001, DERIVE-002 | DisjointLoans (1, 2); scratch backing and the proposed Change-input retention source for `Collect` (2); RR15, FN2, field-store loans and the survivors (4) |
| 2 STD-MEMORY-001 | ALLOC-PROTOCOL-001, RAWCELL-001, ABI-INTEXT-001, FFI-SYMBOL-LINK-001, OWNER-FACTS-001 | M4: OWNER-INDEX-001, REJECTED-PROPAGATION-001, DEFAULT-PARAM-001. M7: GENERIC-SEND-BOUND-001 | Scratch backing and the disposition join (2); FALLIBLE-TAKE-RECLAIM-001, FN2 and the survivors (4) |
| 3 STD-SYSTEM-001 | FFI-VARIADIC-001, TEST-POINTS-001 | M3: EXIT-CLEANUP-001, CLOSURE-ASSIGN-001, VIEW-PLACES-001, ASYNC-PROTOCOL-001 M2–M5. M4: DEFAULT-PARAM-001 | Write-token retention (2) |
| 4 STD-TEXT-001 | PLACE-LOAN-001 (or M1 lands at its fallback); OWNER-INDEX-001 | M2: CONST-TABLE-001. M3: INTERP-002 and DERIVE-002's Debug derive | Write-token retention (2); field-store loans and RR15 (4) |
| 5 STD-COLLECTIONS-001 | DERIVE-002, DEFAULT-PARAM-001, VIEW-PLACES-001 | — | Scratch backing and the proposed Change-input retention source (2); FALLIBLE-TAKE-RECLAIM-001, RR15 and PARTIAL-MOVE-RECLAIM-001 (4) |
| 6 STD-PLATFORM-002 | STD-HARNESS-001 (lanes) | M3: MODULE-ALIAS-001 | The disposition join (2); FALLIBLE-TAKE-RECLAIM-001 for fallible handle construction (4) |
| 7 STD-DATA-001 | PLACE-LOAN-001 | M2: MODULE-ALIAS-001 | Field-store loans (4) |
| 8 STD-QUALIFY-001 | FORMAT-001 → DOC-LINT-001 | — | The whole qualified scope (5) |

**Readiness bundles** (coordinator ruling BP-R70). The readiness phase runs
as integration-branch bundles under `development/orchestration.md`, not as
separate landings. Each bundle has one integration branch, one final review on
the members' surfaces, one S3 and one landing; each member spec keeps its own
acceptance. A bundle lands before the first milestone that needs any of its
members.

| Bundle | Members (in merge order) | Lands before | Why these belong together |
| --- | --- | --- | --- |
| (e) language surface | TEXT-DEBUG-001, SEALED-INTERFACE-001, PANIC-REPORT-001, DEFAULT-PARAM-001, NAMED-PAYLOAD-001 | STD-CORE-001 M1 | small language and Kernel-vocabulary items with early consumers; PANIC-REPORT-001 moves here from the system bundle because STD-CORE-001 M3, RAWCELL-001 and TEST-POINTS-001 build on it |
| (a) generics and views | DEFAULT-SELF-REPR-001 → OPAQUE-RESULT-001, DEFAULT-WITNESS-IDENTITY-001 → IFACE-GENERIC-DEFAULT-001, GENERIC-EFFECT-001, OPAQUE-BOUNDS-001, MODULE-ALIAS-001, DECL-VIEWS-001, INLINE-CAPSULE-001, CONST-TABLE-001 | STD-CORE-001 M1 (MODULE-ALIAS-001) | lane G and L1 generic and declaration machinery sharing the binder and projection owners |
| (b) views and places | RELATION-SOURCE-001, VIEW-PLACES-001 (after DECL-VIEWS-001, so after bundle (a)), PLACE-LOAN-001, CLOSURE-ASSIGN-001 (its test bodies assign through write tokens) | STD-CORE-001 M4 (RELATION-SOURCE-001) | the borrow-adjacent place and relation work over the declaration-keyed member table |
| (c) owner facts | RAWCELL-001, ALLOC-PROTOCOL-001 and OWNER-FACTS-001 (one candidate, see below), ABI-INTEXT-001, FFI-SYMBOL-LINK-001, REJECTED-PROPAGATION-001, GENERIC-SEND-BOUND-001, OWNER-INDEX-001 | STD-MEMORY-001 M1 | ownership, allocation and crossing facts; OWNER-INDEX-001 joins because it needs STD-CORE-001 M4 and is first used by STD-MEMORY-001 M4 |
| (d) system | FFI-VARIADIC-001 → TEST-POINTS-001, EXIT-CLEANUP-001 | STD-SYSTEM-001 M1 | test-point, variadic-call and cleanup-exit machinery; it follows bundle (c) (FFI-VARIADIC-001 needs ABI-INTEXT-001 and FFI-SYMBOL-LINK-001, EXIT-CLEANUP-001 extends OWNER-FACTS-001) and STD-CORE-001 (TEST-POINTS-001 needs `bukc test`) |
| (f) derives | CORE-CLONE-BACKING-001, DERIVE-002 | STD-CORE-001 M5 (Debug); DERIVE-002's Clone half waits for CORE-CLONE-BACKING-001 inside the bundle | derivation. If CORE-CLONE-BACKING-001's design gate has not converged when the bundle is ready, the bundle lands DERIVE-002's Debug half without its Clone half (W4, OR5), and the Clone half follows with CORE-CLONE-BACKING-001 |

The writer of each bundle adjusts membership where a dependency requires it
and records the change. Solo landings remain where the merge-train rule
requires them or no bundle fits: STD-LINT-001 and STD-HARNESS-001 (they edit
`tools/`), INTERP-002 (after STD-CORE-001 M4, before STD-TEXT-001 M3), and
FORMAT-001 → DOC-LINT-001.

**ALLOC-PROTOCOL-001 and OWNER-FACTS-001 land as one candidate** (ruling
BP-R70, inside bundle (c)). No state of origin/main admits user allocator
providers without the provider backing loan and the `ShareRequired` crossing
demand. Their combined acceptance includes two COR fail cases: a List backed by
a user provider escaping the provider's scope, and a List whose provider is not
Share crossing into a thread.

**Real size.** The phase is 38 readiness slices (35 in the §4 table, of which
GENERIC-PANIC-EDGE-001 lands inside the borrow programme, plus DEFAULT-PARAM-001,
NAMED-PAYLOAD-001 and CLOSURE-ASSIGN-001), E0b, the five
E4–E6 slices and async Sprint 1's M2–M5: about 44 slices. Bundled, they are
about 16 landings.

**Schedule.** One machine runs at most two writers. All compiler work of the
rewrite, the entry items E4–E6 included, runs after E0 (the owner's start
condition; one machine).

| Phase | Writer A | Writer B |
| --- | --- | --- |
| R0 | STD-REWRITE-OWNERS-001 (E0b, lane S, docs and ledgers), then E4: BKI-ENCODING-001 → UNSAFE-CAPSULE-CALL-001 (lane G, one bundle), then E5: GENERIC-IFACE-001 (lane G) → STD-COLLECT-001 (lane S), one bundle | E6: ASYNC-PROTOCOL-001 M1 (lane M; it lands solo because it edits `tools/`), then bundle (e) |
| R1 | bundle (a) | STD-LINT-001, then STD-HARNESS-001 |
| S1 | STD-CORE-001 (M1 after E4–E6, (a), (e) and STD-LINT-001; later milestones wait for their rows) | bundle (b) (before M4), then bundle (f) (before M5), then bundle (c) (after M4) |
| S2 | STD-MEMORY-001 | bundle (d), then INTERP-002 |
| S3 | STD-SYSTEM-001 | ASYNC-PROTOCOL-001 M2–M5, if not already landed (the explorer lands before STD-SYSTEM-001 M3) |
| S4 | STD-TEXT-001 | ASYNC-FRAMES-001 (async 2) |
| S5 | STD-COLLECTIONS-001 | ASYNC-SCOPES-001 (async 3) |
| S6 | STD-PLATFORM-002 | ASYNC-WAITABLES-001 (async 4) |
| S7 | STD-DATA-001 | ASYNC-WORKERS-001 (async 5) |
| S8 | STD-QUALIFY-001 (FORMAT-001 → DOC-LINT-001 first), then async 7 | async 6, then async 8 (async 6 and 7 may run in parallel, as the async plan allows) |

**Lanes.** The Std sprints are lane S and the async sprints lane M (SR1), so the
eight Std sprints run one after another. Two exceptions are recorded rather
than hidden:
- SR1's path-sharing rule: during the program, a lane S sprint may edit the
  compiler paths of lanes L1, G, L2 and C, and the named lane M paths
  (`lib/Std.Runtime` call sites; the Std models under
  `tests/Buk.Tests/AsyncModels`), while a readiness writer of that lane runs;
  the later lander rebases.
- AT8 lets async Sprints 6 and 7 run in parallel (phase S8).

An owner-granted W3 exception could also run STD-SYSTEM-001 and STD-TEXT-001
side by side (their paths are disjoint apart from documents). It would need a
third writer in phase S3 unless async Sprint 1's M2–M5 has already landed.

**Readiness timing.** Each bundle starts once E0 and E0b and the entry items
it depends on have landed. The E2 fallback rows (the table above:
DEFAULT-PARAM-001 and NAMED-PAYLOAD-001) are members of bundle (e);
CLOSURE-ASSIGN-001 is a member of bundle (b).
- For the program, the lane M paths the rewrite edits pass to lane S:
  `lib/Std.Sys*`, `lib/Std.Platform`, `lib/Std.IO*`, `lib/Std.Sync`,
  `lib/Std.Thread`, `std/platform-io.md`, `std/native-threading.md`,
  `std/synchronization.md` and `std/temporal.md`.
- Lane M keeps `lib/Std.Runtime` and `std/runtime-async.md`. The async backends
  may still add declarations to the Sys ABI base (§6).
- Readiness slices keep their own lanes and run as writer B only while no other
  writer holds that lane.
- Where two writers touch one file, the later lander rebases.

**When a row is late.** If a readiness row has not landed when its milestone
begins, the sprint lands its finished milestones at the previous landable
boundary instead of waiting (W4). A milestone that can run without a row
never waits for it.

## 5. The eight sprints

| # | Slice | Scope | Hard predecessors |
| --- | --- | --- | --- |
| 1 | [STD-CORE-001](slices/STD-CORE-001.md) | **Kernel core.** Test substrate; Kernel views in Buk with the bulk primitives and the Kernel preludes; Option/Result members, atomics, Range, Hasher, `Key`; span and byte algorithms, UTF-8/16 and WTF-8 cores, integer text, StringView members, forwarding interfaces; the complete Iterator and the `for` re-key | E0, E0b, E1–E6; R1 rows by milestone |
| 2 | [STD-MEMORY-001](slices/STD-MEMORY-001.md) | **Owned storage in Buk.** Allocator protocol adoption, Layout, Allocation, the Sys ABI base and Std.Sys core (Memory, Entropy, Errors), the IoError types, System, the leak-check build, test allocators; RawStorage and inline Uninit; Arena, FixedStorage, Pool, the process cells; then one landable milestone per family: Box and OwnedArray, List (with String, the builders and stable sort), SmallList with fixed-array IntoIter, Shared and Weak | 1; ALLOC-PROTOCOL-001; RAWCELL-001; ABI-INTEXT-001; FFI-SYMBOL-LINK-001; OWNER-FACTS-001; REJECTED-PROPAGATION-001; GENERIC-SEND-BOUND-001 |
| 3 | [STD-SYSTEM-001](slices/STD-SYSTEM-001.md) | **OS substrate and native concurrency.** Sys Threads, Wait, Clock, NativeLock and System; Std.Time core; Std.Sync (inline locks, Condition, AT4); Std.Thread; Runtime call-site migration | 2; FFI-VARIADIC-001; TEST-POINTS-001; EXIT-CLEANUP-001; ASYNC-PROTOCOL-001 M2–M5 |
| 4 | [STD-TEXT-001](slices/STD-TEXT-001.md) | **Text and number text.** Owned text and bytes with one sink vocabulary, Std.IO protocols and Utf8Writer; Std.Unicode; formatting breadth over INTERP-002; float text over the landed FLOAT-001 | 2; INTERP-002; PLACE-LOAN-001 (M1's Utf8Writer step) |
| 5 | [STD-COLLECTIONS-001](slices/STD-COLLECTIONS-001.md) | **Hashing and collections.** HashMap and HashSet; OrderedMap and OrderedSet; Deque, PriorityQueue, BitSet; Collect targets, Clone, Debug; StringMap deleted | 2; DERIVE-002 |
| 6 | [STD-PLATFORM-002](slices/STD-PLATFORM-002.md) | **Platform and IO.** Std.Sys.Host; the process contract; IO buffering; native text and paths; files and directories; process, environment and termination; console and terminal; networking | 3; 4; STD-HARNESS-001 (lanes) |
| 7 | [STD-DATA-001](slices/STD-DATA-001.md) | **Data.** Std.Serialization; JSON; civil time and ISO; Std.Random; testing breadth | 4; 5; 6 |
| 8 | [STD-QUALIFY-001](slices/STD-QUALIFY-001.md) | **Integration and audit.** Flagship completion; parity; the performance report; checked documentation; ledgers; adoption and greenfield audit | 1–7; FORMAT-001; DOC-LINT-001 |

```text
Std:    E0 → E0b, E1–E6 → 1 → 2 → {3, 4, 5}    {3, 4} → 6    {4, 5, 6} → 7    {1..7} → 8
Async:  E6 = async 1 M1; async 1 M2–M5 during phase S3, before Std 3 M3
        Std 1 M3 + Std 2 + Std 3 M1–M2 + TEST-POINTS-001 → async 2 → async 3
        async 3 + Std 3 M3 → async 4
        async 4 + Std 3 M4 + Std 6 M3 → async 5 → {async 6, async 7} (each also Std 6 M6) → async 8
```

Sprint 5 depends only on Sprint 2 and DERIVE-002:
- its entropy comes through the ProcessSeed cell (SR11, Std 2 M3);
- its Debug conformances are written against Kernel Debug;
- `Key` comes from Sprint 1.

Its order among Sprints 3–5 is free; the schedule runs it after Sprint 4,
beside async Sprint 3.

## 6. Integration with the async runtime

The runtime is built on production Std (SR28):

| Async sprint | Takes from Std | Replaces |
| --- | --- | --- |
| 2 ASYNC-FRAMES-001 | `FetchSub` and atomics (Std 1 M3); allocators and RawStorage (Std 2); Sys Threads, Wait, Clock and NativeLock, and the Time core (Std 3 M1–M2); test points (TEST-POINTS-001) | ATOMIC-SUB-001; the `runtime-test` mechanism it no longer builds alone |
| 3 ASYNC-SCOPES-001 | Kernel iterators (Std 1); failure sets (E2 or ERROR-COMPOSE-001); containers (Std 2) | — |
| 4 ASYNC-WAITABLES-001 | Time core, Deadline and DeadlineOutcome (Std 3 M2); qualified Std.Sync with AT4 (Std 3 M3) | STD-TIME-001, STD-PLATFORM-001 |
| 5 ASYNC-WORKERS-001 | native Thread evidence (Std 3 M4); Platform files (Std 6 M3) | STD-PLATFORM-001 |
| 6, 7 ASYNC-WINDOWS-001, ASYNC-LINUX-001 | Platform sockets and `AsNativeHandle` (Std 6 M6); the Sys ABI base | — |
| 8 STD-RUNTIME-001 | final Std for Beacon (Std 8 is not a predecessor) | — |

Rules:
- **Ownership.** Std.Runtime remains owned by the async sprints. A Std slice
  migrates its call sites without changing runtime behavior, including:
  - the move from the raw NativeMutex to `Std.Sys.NativeLock` (Std 3 M1);
  - the AT4 `func take` signatures of the current Runtime mutex (Std 3 M3);
  - the removal of the SB6a BlockingExecutor export (Std 3 M4).
- **LeafLock.** ASYNC-FRAMES-001's LeafLock stays as accepted (SRW on Windows,
  a nonrecursive pthread mutex on Linux), built on `Std.Sys.NativeLock`.
  Std.Sync's futex locks are a separate payload-owner mechanism.
- **One-shot callbacks.** Every Std one-shot (`func take`) callback parameter
  is `must_drop func take` (CE2, CE7; CE7's amendment of AT4 is ratified by
  the owner, 15 October 2026); repeatable callbacks stay unmarked. Runtime `Scope.Spawn` stays unmarked until
  ASYNC-SCOPES-001's `ChildWork[T, E]` (K44).
- **Sys declarations.** The async backends add their own Sys declarations
  (doorbells, IOCP, epoll, io_uring) under SR6's rules.
- **Runtime mutex.** Its start failure carries `AllocError` (SR20). The
  owner-application slice STD-REWRITE-OWNERS-001 applies SR20's text to `std/runtime-async.md` and adds the
  item to ASYNC-WAITABLES-001 M2, which implements it.
- **PanicReport.** PANIC-REPORT-001 changes PanicReport's representation, which
  RuntimePlan pins; ASYNC-FRAMES-001 and ASYNC-SCOPES-001 build on the new
  descriptor, and `Resume` stays with ASYNC-SCOPES-001.
- **Spec edits.** STD-REWRITE-OWNERS-001 makes exactly SR28's edits:
  - the "Depends on" and Unblocks rows and the entry criteria of the async
    specs, ASYNC-SCOPES-001 included, and their stale absorbed-spec
    references;
  - the async plan's §2 table and STD-PLATFORM-001 paragraph;
  - the test-point text that TEST-POINTS-001 takes over (ASYNC-FRAMES-001
    M3.6, the async plan §4 shared-infrastructure bullet, "Test builds"
    paragraph and FI row, ASYNC-PROTOCOL-001 M5's probe owner);
  - ASYNC-WAITABLES-001 M2 gains the Runtime mutex's `AllocError` start
    failure (SR20);
  - ASYNC-WORKERS-001 adds BlockingExecutor fresh, because STD-SYSTEM-001 M4
    deletes the SB6a placeholder (its M2 and Greenfield text). Checked on
    15 October 2026: the placeholder (`Runtime.Blocking`, `BlockingExecutor`,
    `BlockingSubmit` in `lib/Std.Runtime/src/runtime.buk`) has no consumer in
    `lib/`, `dogfood/` or `tests/`, and no async spec before async 5 uses it,
    so the gap between Std 3 M4 and async 5 breaks nothing. If a consumer
    appears before Std 3 M4, the deletion moves to async 5.

  Nothing else in them changes.

## 7. Definition of done (every sprint)

1. **Entry.**
   - Every hard predecessor and readiness row has landed, and the entry probes
     pass on the base.
   - A missing capability stops the affected milestone before any production
     edit, with the exact blocker recorded.
2. **One owner.**
   - The replaced Std code and its compiler twin are deleted in the same
     milestone: binder cases, operators, verifier and loan rows, projection
     encodings, lowering, tests pinning old behavior, and ledger rows.
     Deletion goes by match arm and symbol, never by line range.
   - Every caller in `lib/`, `dogfood/` and `tests/` migrates through a `bukc
     fix` canonical fix or a checked-in mechanical script that reviewers can
     rerun, `// deps` corpus headers included. Corpus files are never
     hand-edited in bulk.
   - No shim, compatibility path, special-case intrinsic or weaker verifier is
     added. A new primitive has an irreducible reason, an inventory entry and
     hostile verifier evidence.
3. **Code.** Every changed `.buk` file follows the
   [Std rewrite source profile](std-rewrite-source-profile.md) (in the Std code standards once STD-REWRITE-OWNERS-001 lands).
   Reviewers apply it line by line within their surface.
4. **Tests** (taxonomy in §8).
   - Every export has `@test` coverage of its behavioral, negative and boundary
     cases, and its doc example runs as a doc-test.
   - Language-visible contracts get corpus cases.
   - Algorithms get differential or exhaustive tests; containers get model
     tests.
   - Allocating paths get FailingAllocator and CountingAllocator rows (from
     Std 2 M1).
   - A generic owner gets acceptance cases with MustDrop elements as well as
     Copy ones (BF-G3).
   - Each repaired defect gets a failing-before regression.
   - Each new F# test file gets its `development/test-affinity.json` rule.
   - **Must-pass regressions (applicability rule, 9 October 2026).** A defect
     reachable only through the compiler-owned container intrinsics is
     superseded by this rewrite, which carries it as a must-pass regression.
     The milestone that deletes a container's compiler twin turns each program
     in [`std-rewrite-regressions/`](assessments/era1-integration-001/std-rewrite-regressions/README.md)
     that uses the container into a corpus case with the stated outcome:
     - C6 (`arr[i].L.AsSpan()` through a List field): builds and runs 42;
     - C6's soundness twin (the span kept live while the List grows): SEM202;
     - C8 (`SmallList.Set` with a call-result value): builds and runs 42;
     - n9 (a token stored with `List.AddReserved`, consumed by `for x in take`):
       SEM202. n9 is wrong code: BORROW-CORE-001 owns n9 if the soundness
       integration's triage still reproduces it (ruling of 15 October; borrow
       plan §7 wrong-code exception); the Std rewrite carries it as a
       must-pass regression either way.

     C6, its twin and C8 fail closed with internal errors today. Any later
     container-only defect follows the same rule; a wrong-code or unsound
     acceptance never does (borrow plan §7).
5. **Gates and measurement** (SR3).
   - Gates are test outcomes, IR shape of named hot loops, and allocation and
     syscall counts.
   - MEAS wall-clock rows are recorded against the baselines and read by the
     owner, never used as gates.
   - Each sprint also records compile time and suite time, measured as the
     performance programme measures them (decisions GT1–GT5): bsum unchanged
     and one-body edit through the compile host, the CLI first build with
     prepared Std (`grants` prepares `lib/*` into the store), and Std cold
     from an empty store. S3 growth above 10% over the sprint's base is
     reported to the owner with its cause.
   - **`mirWork` gate** (performance plan risk K5, decision MW1). Each landing
     runs the strict numeric policy three times; `mirWork` must be equal in
     all three, and the per-package own and replayed table is recorded. A
     landing whose `mirWork` exceeds 85% of `MaxMirWork` stops the sprint
     until the owner decides; the budget is never raised to pass (§13).
   - **`mirWork` forecast** (ruling BP-R70). STD-CORE-001 M1 records a
     per-package `mirWork` projection for the eight sprints. Crossing 75% of
     `MaxMirWork`, measured or projected, triggers the lane C performance
     follow-ups early; the 85% stop rule is unchanged.
6. **Platforms.** `advanced-concurrency` runs both lanes. Platform-tagged tests
   never skip silently.
7. **Review.**
   - Tier C on three surfaces, with a pre-review after M1.
   - Both source standards are acknowledged by path and hash.
   - The Buk-source ergonomics lens covers every surface that touches `.buk`.
8. **Evidence.** Ledger states change only with passing tests named in the
   receipt. The identity and ledger delta table is reconciled.
9. **Documents.**
   - Owners are updated for every observable change.
   - Every export has a doc comment with a doc-tested example.
   - A contract gap goes to its owner with a `proposed` decision; public
     semantics wait for owner ratification.
10. **Flagship and adoption.** Each landing lands a flagship use (P3) or records
    why its milestone has none and which landing carries the use (SR1), and
    closes or transfers its adoption-list entries (SB8).
11. **Stop.**
    - After two similar failures, trace the facts and change the hypothesis.
    - A compiler gap is repaired at its owner (pull its readiness row forward),
      never shimmed in Std.

## 8. Test taxonomy

| Code | Type | Mechanism | Lanes |
| --- | --- | --- | --- |
| UNIT | Buk unit test | `@test` in the package's `[test]` overlay, run by `bukc test` (SR25); compiler parts in xUnit | both |
| DOC | Doc-test | doc-comment examples built and run by `bukc test` | both |
| COR | Corpus | `tests/corpus/{run,fail,check,test}/std/<package>/<topic>-*.buk` with exact headers | both |
| DIF | Differential | the same inputs through the new code and a reference: the deleted builtin during migration, glibc, a vendored oracle or published vectors, or a model | both |
| EXH | Exhaustive | every value of a small domain. S3 runs a fixed sample; the full sweep is a recorded manual qualification run | both |
| PROP | Property | Std.Testing's Arbitrary core with recorded seeds and replay (Std 1 on); breadth from Std 7 | both |
| FI | Fault injection | FailingAllocator for allocation; TEST-POINTS-001 seams for OS calls and interleavings | both |
| NAT | Native platform | real OS behavior, `Platform` trait | its platform |
| ISO | Process isolation | child processes for Panic and exit status, streams and process tests | both |
| SF | Source-free parity | the same program against source and `.bki`-only dependencies; hostile summaries reject | both |
| STR | Structural | IR shape of named hot loops; CountingAllocator counts; syscall counts through test points | both |
| MOD | Model | async Sprint 1's explorer for lock, Once and Condition protocols, with mutations | both |
| MEAS | Measurement | `bench/std/` programs measured by `bukc measure native` with recorded repetitions against STD-HARNESS-001's pinned baselines; recorded, never a gate | Windows, Linux |
| LINT | Mechanical gate | Std lint (ratchet), numeric policy, DOC-LINT | both |
| HAR | Harness self-test | a seeded defect that a new gate must refuse | Windows |

## 9. Platform lanes and target structure

| Platform | Lane | Status |
| --- | --- | --- |
| Windows x64 (`x86_64-pc-windows-msvc`), Windows 10 1809 / Server 2019 or later (designed: the S3 host runs a later build, so the minimum is not evidenced) | S3 host | admitted |
| Linux x64 (`x86_64-unknown-linux-gnu`), glibc 2.34 or later (the oldest symbol versions the lane's binaries bind; the lane records the highest) | container image pinned by digest, non-root user (STD-HARNESS-001) | admitted once ASYNC-PROTOCOL-001 M1 is green |
| Darwin arm64 and x86_64; Linux and Windows ARM64 | none | unadmitted; the compiler supports neither target |

Shared code and target files:
- **Where target code lives.** Target-specific code exists only in the ABI base
  and the `.Native` modules of `Std.Sys` and `Std.Sys.Host` (SR6), plus the
  Std.Runtime backend modules the async plan names. Everything else is shared.
- **Darwin.** Darwin admission adds layout and mapping modules, not a redesign.
  The specs name its mappings: kqueue for the runtime,
  `os_sync_wait_on_address` (macOS 14.4+), `mach_absolute_time`, `__error`,
  `posix_spawn`, and no `getrandom`, `statx`, `accept4` or `pipe2`.
- **Unsupported behavior.** A behavior a target cannot provide is a typed
  failure plus a decision entry, never a silent difference (SB4).
- **Lane facts.** The Linux lane records:
  - kernel release and glibc version;
  - whether IPv6 loopback works (an unavailable feature asserts its documented
    typed failure);
  - the image digest.

  Console tests on Windows run under a ConPTY fixture.

## 10. Performance bar

Each component uses the named algorithm. Its MEAS row compares against the
baseline at O2 on both lanes; the deterministic proxies in §7.5 are the gates.

| Component | Algorithm | Baseline |
| --- | --- | --- |
| Unstable sort | pdqsort: whole-input run check first, insertion sort ≤ 20, median-of-three and ninther pivots, partition-left on an equal pivot, pattern breaking after an unbalanced (< n/8) split, heapsort after ⌊log2 n⌋ unbalanced splits; panic-safe hole guards, no sentinel scans | Rust `sort_unstable` (ipnsort) |
| Stable sort | natural runs extended to 32, powersort merge policy, buffer ≤ ⌈n/2⌉ from `in:` (Std.Memory) | Rust `slice::sort` (driftsort) |
| Binary search | branchless lower bound | — |
| Byte search | SWAR `IndexOf` (exact forward mask); exact carry-free masks for `CountOf` and reverse scans; Two-Way with a rarest-byte prefilter and memory reset after skips | glibc `memchr`/`memmem` (AVX2: a gap is expected until SIMD) |
| UTF-8 | eight-byte ASCII skip, then Table 3-7 range validation | Rust `str::from_utf8` |
| Integer text | backward two-digit table; u64 split at 10^8 into u32 chunks; SWAR eight-digit parse | Rust `itoa`, `str::parse` |
| Float text | Ryu shortest digits; Dragon4 exact digits; Clinger, then Eisel–Lemire (w and w+1), then big-decimal parsing | `ryu`, `fast-float`, glibc `printf`/`strtod` |
| Hashing | foldhash, followed exactly (sponge, seeded derived keys, lanes) | foldhash; SipHash-1-3 for context |
| HashMap | SwissTable (hashbrown byte encoding), SWAR eight-wide groups, triangular probing, 7/8 load, the windowed erase rule, a non-generic core with a panic-safe rehash guard | hashbrown, Abseil `flat_hash_map` |
| OrderedMap | B-tree with capacity 11 by measurement; search before split; upward splits with a reservation first | Rust `BTreeMap` |
| Deque, PriorityQueue | power-of-two ring; binary heap with bottom-up sift, O(n) heapify | Rust `VecDeque`, `BinaryHeap` |
| List | max(2·capacity, required), minimum 8/4/1; in-place Resize; bulk append by memcpy | Rust `Vec` |
| Arena | chunked bump allocation, geometric chunks, a large-object path | `bumpalo` |
| System | OS heap | C `malloc` |
| Mutex, RwLock, Once, Condition | three-state futex/WaitOnAddress mutex (bounded spin, 0→1 retry); writer-preferring futex RwLock; Once with a waiters bit; futex Condition | Rust `std::sync` |
| Shared/Weak | Relaxed increment; Release decrement plus an Acquire load by the last owner; upgrade by compare-exchange from nonzero with Acquire | Rust `Arc` |
| Civil dates | Neri–Schneider over a stated `LocalDate` year range | — |
| Unicode | multi-stage tables; UAX #15 quick check; UAX #29 state machine | ICU4X, `unicode-segmentation` |
| JSON | validating pull parser, SWAR string scanning, numbers kept as text until asked | `serde_json` |
| Random | xoshiro256**, Lemire bounded integers | Rust `rand` (`SmallRng` is xoshiro256++) |

## 11. Absorbed specs and renamed APIs

| Spec | Disposition |
| --- | --- |
| ITER-TERMINAL-001, ITER-ADAPT-001, HASH-001, STD-MINMAX-001, TEST-001, ATOMIC-SUB-001 (`FetchSub`; `Decrement` dropped), PARSE-001 (integer half) | absorbed by STD-CORE-001 |
| RAWSTORAGE-001, DECL-CONTAINERS-001, SYSTEM-ALLOC-001, ARENA-001, MIGRATE-HEAP-001, MIGRATE-HEAP-002, STD-SYS-001 (ABI base, memory, entropy, errors) | absorbed by STD-MEMORY-001. MIGRATE-HEAP-001's parity rests on deterministic proxies and STD-HARNESS-001, not NIGHTLY-001. |
| STD-SYS-001 (threads, sync, time, scheduling), STD-TIME-001, STD-PLATFORM-001 (Sync, Thread, AT4, BlockingExecutor export) | absorbed by STD-SYSTEM-001 |
| STRING-001, UNICODE-001, BYTES-001, PARSE-001 (float half) | absorbed by STD-TEXT-001 |
| HASHMAP-001, QUEUE-001 (`Queue` dropped) | absorbed by STD-COLLECTIONS-001 |
| STD-PLATFORM-001 (Platform, fd 0–2), NATIVE-TEXT-001, FILE-ERROR-KIND-001, STD-SYS-001 (files, console, process, environment, arguments) | absorbed by STD-PLATFORM-002 |
| JSON-001 (including union tagging, defaults, short writes and truncation) | absorbed by STD-DATA-001 |
| CELL-001 | absorbed by RAWCELL-001 |
| STD-FOUNDATION-POLISH-001 (a Foundation design name with no spec file) | absorbed by STD-CORE-001 M3 (SR15); `AppendFormat`, which INTERP-001 landed, is replaced by `Print` (SR17, INTERP-002) |
| DECL-VIEWS-001, ALLOC-PROTOCOL-001, STD-LINT-001, RELATION-SOURCE-001 | remain readiness slices, with the scope changes their rows in §4 describe |
| DERIVE-001, FLOAT-001, INTERP-001 | landed in ERA1 with their own decisions (D-2026-10-07-13, IB1–IB3); their specs stay as landed. The v3 scope additions moved to DERIVE-002 (Debug, Clone) and INTERP-002 (SR17); FLOAT-001's `ToBits`/`FromBits` landed with it |
| TEXT-DEBUG-001, ERROR-COMPOSE-001, OPAQUE-RESULT-001, DEFAULT-WITNESS-IDENTITY-001, DEFAULT-SELF-REPR-001 (its lane-order clause after ALLOC-PROTOCOL-001 is removed), IFACE-GENERIC-DEFAULT-001, GENERIC-EFFECT-001, GENERIC-PANIC-EDGE-001, GENERIC-SEND-BOUND-001, EDGE-RECLAIM-001, ABI-INTEXT-001, FFI-SYMBOL-LINK-001, FORMAT-001, DOC-LINT-001 | readiness rows; their header rows (consumers, Profile) are updated |
| META-JSON-001, META-DISCOVERY-001, META-DERIVE-001, CORE-GENERATOR-001, CORE-ERASURE-001 | Era 2 or later owners of the interim derive, discovery and adapter bodies and of CallableBox. There is no public API change. |
| async specs | only the edits §6 lists (SR28) |

An absorbed spec keeps its file with a header line naming the sprint and
milestone that owns its scope. Its acceptance rows become inputs to that
sprint's acceptance; they never lower it.

Era moves recorded by STD-REWRITE-OWNERS-001:
- Pool and fixed allocators move from Era 4 into Std 2.
- STD-TIME-001 and JSON-001 move from Era 2 into Std 3 and Std 7.
- ATOMIC-SUB-001 moves from Era 3 into Std 1.

**Renames and deletions** (SR34; the v3 rows at the end of the table come from SR35–SR39). A name not listed keeps its spelling.

| Old | New |
| --- | --- |
| Range `Rev`, `TryLength` | `Reversed`, `CountChecked` |
| `Hex(v)`, `Binary(v)` | `{v:x}`, `{v:b}` (and `{v:o}`) |
| `StringBuilder.Append`, `AppendRune`, `AppendFormat`; `ByteBuilder.Append`, `AppendByte`, `AppendText` | `Write`, `WriteRune`, `Print`; `Write`, `WriteByte`, text through `AsText()` |
| `Output.WriteFormat`, `ErrorOutput.WriteFormat` (landed by INTERP-001, IB1); the `FormatValue`, `FormatPair` and `FormatSpecValue` products | `Print` and `PrintLine` on every TextWriter; one anonymous FormatSource type per `$"…"` (INTERP-002, SR17) |
| builder `Abandon` | deleted (storage-only) |
| `WriteRune` (free function) | `TextWriter.WriteRune` |
| `ReadUpTo`, `ReadExact`, `WriteAll` (free functions in Std.IO) | Reader and Writer default members |
| `TextEquals`, `TextStartsWith`, `TextContains` | StringView members, reached from owners through TextSource |
| `String.ToOwned(view)`, `Path.ToOwned(view)`, `OsString.ToOwned(view)` | `view.ToOwned(in:)` |
| `OwnedArray.FromSpan` | `span.ToOwned(in:)` |
| `CString.ToOwned(text, in)`, `NativePathArg.Copy(path, in)` | `CString.FromText`, `NativePathArg.FromPath` |
| `Path.FromText` failing `PathFromTextError` | deleted; a path parameter takes any PathSource, `AsPath()` is free, and `ToOwned(in:)` copies (SR38) |
| `FileErrorKind`, `InputError`, `ConsoleError`, `ProcessError`, `FileError` | `IoError` and `IoErrorKind` |
| `Directory.Open`/`Next`, `JoinEntry` | `Files.Entries`, `PathBuilder` |
| `Process.Command(...)`, `ProcessCommand.ArgNative`, `ChildProcess.Close` | `Command.Create(program).Args(…).Spawn(in:)` or `.Run(in:)`; cleanup never blocks |
| `Mutex.Create(..., in storage)`, `MutexCreate`, `RwLockCreate`, `LockCreateError`, guard `Value` | `Mutex.Create(take value)`; guard `Get`/`GetMut` |
| `Arena.Mark`, `Rewind`, `Child`, `Allocator()` | deleted; nested `Arena.Create(in: arena)`; Arena conforms directly |
| `StringMap` | `HashMap[String, V]` |
| `Deadline.Earliest` | `a.Min(b)` (Ord member) |
| `Comparator[T]`, `Formatter[T]` | deleted; `func(T, T): Ordering`; `FormatWith` |
| Platform and Runtime `MonotonicNow`, `MonotonicTicksPerSecond`, `MonotonicRate`, `DeadlineReached`, `Runtime.Deadline(ticks)`; Platform's `Instant`, `Duration` | Std.Time: `SystemMonotonicClock`, `Runtime.Monotonic()`, `Deadline` members |
| `Runtime.Blocking`, `BlockingExecutor`, `BlockingSubmit` (the SB6a placeholder) | deleted; ASYNC-WORKERS-001 adds BlockingExecutor fresh |
| `MutexStartFailure`, `RwLockStartFailure` | deleted (locks cannot fail to start) |
| the ten per-concern packages `Std.Sys.Files`, `Console`, `Process`, `Environment`, `Arguments`, `Scheduling`, `Sync.Mutex`, `Sync.RwLock`, `Threading`, `Time` | modules of `Std.Sys` and `Std.Sys.Host` over the ABI base |
| `NativeTextView`; `ReadTextError`; `FileError.UnsupportedReparsePoint` | `OsStringView`; the failure set `IoError \| AllocError \| Utf8Error`; an `IoErrorKind` |
| `HashState` | `Hasher` |
| `ExpectEqual`, `Expect(bool)`, `Expect.FloatApprox` | `Expect.Equal`, `Expect.True`, `Expect.Approx` |
| `StringView.Graphemes`, `GraphemeIndices`, `Display.Width` | `Unicode.Graphemes`, `Unicode.GraphemeIndices`, `Unicode.DisplayWidth` |
| `Unicode.Normalize(…, into:)` | `Unicode.Normalized(…)` view; `Unicode.Normalize(…, in:)` |
| `Allocator` (as the protocol) | `AllocatorProvider`; `Allocator` stays the capability |
| `MapIterator`, `FilterIterator`, `MapErrorIterator` | opaque adapter results |
| `OwnedBuffer` | `ByteBuilder` with `SpareCapacity` and `unsafe CommitSpare` |
| `AsPointer` (views, `CStr`, `NativePathArg`) | `unsafe AsPtr` |
| `Output.Standard`, `ErrorOutput.Standard`, `Input.Standard` (selectors) | `Output.Standard()`, `Output.StandardError()` and `Input.Standard()`, MoveOnly owners that keep console state (amends SI2; one Output type, SR39) |
| `ChildProcess.Wait(): i32` | `ChildProcess.Wait(): ExitStatus` |
| `LineError`; LineReader's per-call reader | the failure set `R.Error \| AllocError`; LineReader owns its inner reader (amends SI3) |
| `CodeUnitCount`, `CodeUnit`, `EqualsAscii`; `DirectoryEntry.SameName`, `IsDirectory`, `IsReparsePoint` | deleted; `ByteLength`, view equality, `DirectoryEntry.Kind(): Option[FileKind]` |
| `CStringError.Allocation` | deleted; allocation failure is `AllocError` in the failure set |
| `OwnedArray.FromList`, `OwnedArray.StablePointer` | `List.IntoOwnedArray`; `unsafe AsMutPtr` |
| List and SmallList `Remove(index): Option[T]` | `Remove(index): T` (panics past `Count`); `Pop(): Option[T]` |
| `Box.Create`, `Shared.Create` discharging the payload on failure | fail `Rejected[T, AllocError]` |
| Shared or Weak count overflow (a Panic) | a trap, as Rust's `Arc` aborts |
| **v3 (SR35–SR39)** | |
| `count.Set(count.Get() + 1)` through a `MutView` | `count += 1` (VIEW-PLACES-001) |
| `for (a, b) in items.Iter().Copied()` to destructure | `for (a, b) in items.Iter()`: leaves are views (VIEW-PLACES-001) |
| `list.AsMutableSpan()[i]`, `list.AsSpan()[a..b]` | `list[i]`, `list[a..b]` (OWNER-INDEX-001) |
| `GetChecked`, `GetMutChecked` (views, fixed arrays, List, OwnedArray, SmallList, Deque) | `Get`, `GetMut` |
| `List.Set`, `OwnedArray.Set`, `SmallList.Set` | `list[i] = value`; `Replace(index, take value): T` |
| `Create(capacity: usize = 0, …) fails AllocError` on growable owners and Arena | `Create(…)` (infallible, no allocation) and `WithCapacity(capacity, …) fails AllocError` |
| `HashMap.GetOrInsertWith(key, \|\| (key, value))` for keys equal to their lookup | `GetOrInsert(key, value)`; `GetOrInsertWith` stays for a borrowed probe whose owned key is made on a miss |
| `HashMap.Set(…): SetOutcome[K, V]`, `SetOutcome` | `Set(…): Option[V]` (the old value; the redundant key is discharged) |
| `HashMap.Remove(key): Option[(K, V)]` | `Remove(key): Option[V]`; `RemoveEntry(key): Option[(K, V)]` |
| `HashMap.RemoveWhere(func change remove(key: K, value: V))`, `HashSet.RemoveWhere(remove(value: T))` | `RemoveWhere(func(View[K], View[V]): bool)`, `RemoveWhere(func(View[T]): bool)` |
| Deque `AddFront`, `Pop`, `PopFront` | `AddFirst`, `PopLast`, `PopFirst` |
| `Min(a, b)`, `Max(a, b)`, `Clamp(v, lo, hi)` (free functions) | `a.Min(b)`, `a.Max(b)`, `v.Clamp(lo, hi)` (Ord members) |
| `PathView.FromText`, `PathView.FromOsString`, `OsStringView.FromText` | `AsPath()`, `AsOsText()` on any PathSource/OsTextSource; path and argument parameters take sources directly (SR38) |
| `File.OpenRead`, `File.OpenWrite`, `File.OpenAppend`, `File.Open` | `Files.OpenRead`, `Files.OpenWrite(path, mode)`, `Files.Open(path, options)` |
| `Files.Remove` | `Files.RemoveFile` |
| `ErrorOutput` | `Output.StandardError()` |
| Command `SetCurrentDirectory`, `SetStandardInput`, `SetStandardOutput`, `SetStandardError` | `CurrentDirectory`, `StandardInput`, `StandardOutput`, `StandardError` |
| Buffered `Create` failing `Rejected[R, AllocError]` | disposes of the inner through its policy and fails `AllocError` |
| `ByteBuilder.Count`, `OwnedBytes.Count`, `Datagram.Count` | `ByteLength` |
| `payloadDischarge`, `bodyDischarge` | `discharge` |
| `Offset.CreateSeconds` | `Offset.FromSeconds` |
| module paths `Std.Memory.Collections`, `Std.Memory.Allocators`, `Std.Memory.Text`, `Std.Memory.Sorting`, `Std.Platform.*`, `Std.Kernel.Atomics`, `Std.Kernel.Hashing`, `Std.Kernel.Cells` | `Std.Collections`, `Std.Memory`, `Std.Text`/`Std.Bytes`, `Std.Collections`, `Std.Files`/`Std.Paths`/`Std.Console`/`Std.Process`/`Std.Environment`/`Std.Net`/`Std.Errors`/`Std.Ffi`, `Std.Atomics`, `Std.Hashing`, `Std.Cells` (SR37) |
| `import Std.Json as Json;` | `import Std.Json;` (MODULE-ALIAS-001) |

## 12. Out of scope

- **Later packages and SIMD.**
  - Time zones and TZDB (`Buk.Time.Zones`), globalization and collation
    (`Std.Globalization`): Era 4 optional packages.
  - SIMD (`Simd`, `Mask`) and parallel iteration (`ParallelExecutor`). SWAR
    cores keep a shape that a SIMD specialization can replace.
- **Era 2 and later owners.**
  - Generator-bodied adapters (CORE-GENERATOR-001).
  - Meta derives, serialization derives and test discovery.
  - CallableBox (CORE-ERASURE-001).
  - `@caller_location` (PANIC-LOCATION-001).
  - `ThreadHandle.JoinValue`, which waits for `PanicReport.Resume` (ASYNC-SCOPES-001).
- **Types and targets.**
  - i128/u128 (SCALAR-002, parked); `MultiplyWide` covers the uses.
  - Darwin and ARM64 admission.
- **Std features.**
  - A Buk-native general-purpose allocator; it would only follow a measured
    need.
  - A keyed hasher for adversarial keys, and custom hasher parameters.
  - File locking, memory-mapped files, symlink creation and TLS.
  - Raw terminal mode.
- **Owned elsewhere.** Std.Runtime internals belong to the async sprints.

## 13. Risks and stop rules

- **A compiler gap blocks ordinary Buk.** Stop the milestone, repair the owner
  (pull or add a readiness row) and record it. Never add a Std workaround.
- **The readiness phase is long.** About 44 slices (§4, "Real size"), run as
  about 16 bundled landings, precede or accompany the
  sprints. Each one is either a real gap the verifiers found or an existing
  queued spec. A milestone that can run without its row never waits for it,
  and Sprint 1 starts after the R0 and R1 entries of the schedule (E4–E6,
  bundles (a) and (e), and STD-LINT-001).
- **Corpus churn.**
  - SR8 keeps names stable; signatures change through a mechanical script.
  - About 700 corpus files need dependency or `Main` header changes, and the
    script covers them.
  - A migration that cannot be mechanical splits its milestone.
- **Container parity.** Each family's deletion requires the same O2 IR shape
  for its named hot loops and equal allocation counts. Wall-clock differences
  are reported. A large gap is a finding for the owner.
- **Capsule size and compile time (SB15).** Each sprint records session
  imports, compile times and suite time. Above 85% of the import limit stops
  the sprint.
- **Platform contradiction.** A typed failure plus a decision entry, never a
  silent difference.
- **Recursive owners.** Recursive types are legal (RS1), but derives and
  reclaim recurse on the stack (RS5: evidenced to 800 levels), and recursive
  storage with cleanup obligations is SEM150 until RECURSIVE-RESOURCE-001. A
  Std owner whose depth is data-dependent (OrderedMap nodes, JSON values) uses
  iterative traversal in its own code and documents its depth bound; it never
  relies on a derived Eq, Hash, Ord or Debug for unbounded depth until
  RECURSIVE-TRAVERSAL-001 lands.
- **Ratification.** Resolved: the owner ratified SR1–SR39 and the recommended
  design-gate defaults on 15 October 2026 (§4), so no sprint waits on a
  ratification of them. Only a later amendment needs its own ratification
  before the M1 that implements it.
- **A borrow facility missing at E0.** Follow the "If it is missing at E0"
  column of §4. Never add a Std workaround, and never weaken a verifier.
