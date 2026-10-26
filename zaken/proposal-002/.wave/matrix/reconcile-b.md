# Disposition matrix: writer `reconcile-b`

"Verified" means another writer had already applied the request and this pass checked the text against it.

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| REQ-compiler-C-1 | Accepted-fixed (verified) | design/06 §3, §4.2 | `SigReader`, `PropsReader`, `MirBody`, `Range`, `CaseIdx`, `LambdaId`, `LoanClass` present (06:85-89, 242, 281) | — |
| REQ-compiler-C-2 | Accepted-fixed | design/07 §3.1, §3.3, §7.2 | `Loc` → `Location`, `ErrSetId` → `ErrorSetId`; elaboration "rebuilds the body through the `BodyBuilder` (05 §7.1)", citing 05 §7.5.1 | — |
| REQ-compiler-C-9 | Accepted-fixed (verified) | design/12 §3.4 | eight MIR/CG lang items, `PanicKind` order and the `Allocate`/`Remap` freshness obligation at 12:261-266 | — |
| REQ-compiler-C-10 | Accepted-fixed | design/15 §4.3, §7.10.5, §7.12 | `ptr.FromAddr[T](a)` returns `?*T` (D-204); the CG prologue (09 §7.16) increments the counter and `callbackDepth`, matching 09:1009 and 10 C10; Zaken ThinLTO in `release` (D-192) | — |
| REQ-compiler-C-12 | Accepted-fixed (verified) | design/16 §4.1, §6.2 | `Bump.Over`/`Bump.Reserve` (16 §4.1); "`in` argument: 0 words for a zero-size allocator" (16 §6.2) | — |
| REQ-memory-RQ-M7 | Accepted-fixed | design/07 §7.1.4, §7.3, INV-ANL-5, §12 | Destructured `self` only in `T`'s own module; an outside `take self` runs `Drop` and a must-finish `T` is ZK0420 at its end (D-117) | — |
| REQ-memory-RQ-M8 | Accepted-fixed | design/12 §4.3 (`List.GetCopy`, `Map.GetCopy`), design/16 §4.1 (`RefView`/`RefChange` with `Value`/`ValueMut`), design/12 §4.4 row 2 (Mutex/RwLock guards) | D-116 shape: private view fields, no `like(self)` member; `ScratchArena` comment already gone | — |
| REQ-memory-RQ-M9 | Accepted-modified | 07 §7.3 pattern 6 | The mutex now guards `struct Count { n: u64 }`: `g.ValueMut().n += 1` and `return g.Value().n`, because design/04 §7.2 has no `view T` → `T` coercion, while member access derefs through a view (design/04 §7.3) | — |
| REQ-types-memory | Accepted-fixed | design/06 R5, R7, R26, ZK0114 row, §3 `DepSpec` | R5/R26 per D-292 and R7's "carries both entries" were already in; this pass added ZK0114's producer "SIG only for a bodiless item" (D-167); no prefix array spelling remains in R1–R25 | — |
| REQ-types-meta | Accepted-fixed | design/08 §7.8, §7.9, §7.11 | two taint bits with layout as Target, `Shape`/`Layout` records were in; §7.11 now states `Decls()` order per 03 §4.3 | — |
| REQ-types-std | Accepted-fixed | design/12 §4.3, §9 | `List` declares `@shareable("the buffer pointer is owned uniquely")` (D-159); per-container `Map`/`Filter`/`AndThen`/`OrElse` on `Option`, `Result`, `List` only, ≈ 400 lines (E) (D-100) | — |
| REQ-types-concurrency | Accepted-fixed (verified) | design/10 §3.1 | `Task[T: Shareable, E: Owned + Shareable]` at 10:104 | — |
| REQ-ffi-ffi-2 | Accepted-fixed | design/10 §3.3 C10 | cost sentence and "no new thread-slot word" added; C10 at M4 is DEL-RT-M4-6 (D-293) | — |
| REQ-ffi-ffi-3 | Accepted-fixed (verified) | design/12 §4.4 | `std/ffi` contents mirror 15 §4.6 (12:786-802) | — |
| REQ-ffi-ffi-7 | Accepted-fixed (verified) | 04 §4.10 | memory matrix row A16 | — |
| REQ-std-RQ-std-11 | Accepted-modified | design/06 R26 | The memory writer's R26 already states the classes by `Stored` (D-104, D-212); added "names are examples; no rule names an allocator type (INV-MEM-2)", scope column `in`, `mem.Allocator`, `Arena.New`, lattice `backing=allocator class`, owner "RT and Std (abort)" | — |
| REQ-std-RQ-std-12 | Accepted-fixed (verified) | design/06 R5 | "An untyped or generic `in alloc` (D-210) is a source only through rule G …" | — |
| REQ-std-RQ-std-13 | Accepted-modified | design/06 H9b, 04 §4.11 H9b | ZK0126 (the view borrows a local), not ZK0125: ZK0125 is "not covered by the dependency", and a local's loan can never be covered (06 ZK0126 row). Escape into an owned place is ZK0110/ZK0113 | — |
| REQ-std-RQ-std-14 | Accepted-fixed (verified) | 04 §4.6 | typed slot, classes table, no `AllocHandle`, no `AllocError`/`Try…` | — |
| REQ-std-RQ-std-15 | Accepted-fixed (verified) | 04 §4.7 | "Counted allocator handle" row | — |
| REQ-std-RQ-std-24 | Accepted-fixed | design/10 §3.1 L20, §3.3 C8 | `Start[E: Error, R: mem.Allocator](kind, name, take root: R, body: (str[], view R) => int fails E)`; entry thunk `.zaken/gen/entry.zk` builds `mem.Heap.Over(mem.Page.Os())` or `mem.Never{}`; test thunks pass a fresh `mem.Test` | — |
| REQ-std-RQ-std-25 | Accepted-fixed (verified) | design/10 §7.11 | table from the runtime slab; values from `Local.Set`'s `in alloc` | — |
| REQ-std-RQ-std-26 | Accepted-fixed (verified) | design/10 §7.18 | allocation-source table | — |
| REQ-std-RQ-std-27 | Accepted-fixed | design/10 §7.17 | "`TryAlloc` fails with `mem.AllocError`" → "the frame's `Failure` is `Never`" | — |
| REQ-std-RQ-std-28 | Accepted-modified | design/10 §7.5 | `Channel[T, A: mem.Allocator + Shareable = mem.Heap]`, `Sender[T, A]`, `Receiver[T, A]`; `Bounded … fails A.Failure`; `Unbounded` exhaustion per `A.Failure` returns the value (`OutOfMemory(v)` in `SendError`/`OfferError`) (D-321) | — |
| REQ-std-RQ-std-29 | Accepted-fixed | 05 §5.7, §5.14 | D-211 model: abort class (no `try`), reporting class `mem.OutOfMemory` through the same APIs; bsum note reworded | — |
| REQ-std-RQ-std-30 | Accepted-fixed | design/15 §7.13 U7, INV-FFI-19; 20 §20.4 U7 list | `@trusted("reason") extend T: mem.Allocator` is U7; obligation 16 §3.1; listed by the audit | — |
| REQ-std-RQ-std-31 | Accepted-fixed | design/15 §7.6; design/16 §7.7 | the audit reads `FnAttrs.malloc` per imported function in the raw module's `.zki`, a fixed platform list and `free` facts; no new `bind.toml` key | — |
| REQ-std-RQ-std-36 | Accepted-fixed | design/08 §7.9; design/12 I23, §3.5 | op table published: 48 selectors; I23 48 exact; total 139 (D-320) | — |
| REQ-std-RQ-std-37 | Accepted-fixed | design/08 §4, §7.3 | `meta.Arena` static class, `Failure = Never`, exhaustion is the byte budget; per-call `HeapOp` blocks (INV-MEM-9); `Page.Os()` refused (ZK0620) | — |
| REQ-std-RQ-std-44 | Accepted-fixed | design/08 §7.3, §7.9; design/16 INV-MEM-1 | as RQ-std-37; INV-MEM-1 no longer lets compile-time evaluation build a heap (D-214) | — |
| REQ-meta-RQ-meta-7 | Accepted-fixed (verified) | design/12 §3.2, §3.3, §4.4, DEL-STD-M4-5 | attributes, compile-time-only types, I23 wording, `std/meta` list, `eq.Skip`/`debug.Skip` in `std/core/eq` and `std/core/debug` | — |
| REQ-concurrency-R-M1 | Accepted-fixed (verified) | design/06 R27 | D-135 text and `@local` `Task`/`Scope` | — |
| REQ-concurrency-R-M2 | Accepted-fixed (verified) | 04 §4.1, §4.2 | "non-panic exit" | — |
| REQ-concurrency-R-M3 | Accepted-fixed (verified) | 04 §4.2 | safe-class `FileWriter`; 05 §5.16's back-reference now cites 04 §4.2 | — |
| REQ-concurrency-R-S1 | Accepted-fixed (verified) | design/16 §4.2 roster row `task.ScratchFrame` | borrowed, `Failure = Never`, "No `TryAlloc` (D-211)" | — |
| REQ-concurrency-R-S2 | Accepted-fixed | design/12 §3.4 L18, §4.4 rows 2 and 3 | already in; added the D-116 guards to row 2; 10 §3.1's back-reference cites 12 §4.4 | — |
| REQ-concurrency-R-S3 | Accepted-fixed (verified) | design/12 §4.4 `std/fs`, `std/os` | `AtomicFile`, `File.Lock`, `OnPanic` | — |
| REQ-concurrency-R-F1 | Accepted-fixed (verified) | design/15 §7.10.5 | slotless task in `Enter`'s frame; no `mem.Heap` | — |
| X-D168 (NEW-concurrency-3) | Accepted-fixed | design/10 §3.1 `Within`/`WithinOrFail`; 07 §7.5; 06 R24; 04 §4.5 | `f: change () => T fails E`; a non-mutating lambda coerces (D-168) | — |
| X-noalloc (task item 2) | Accepted-fixed (verified) | design/12 §3.2, §4.3; design/16 §3.7, §7.6; design/07 | D-164/D-215 agree across 12 and 16 (`Drop.Drop` not `@noalloc`, `Release` `@noalloc`, ZK0171/ZK0172/ZK0263); design/07 states nothing about the facts, which is correct: the check is S4/TYP, not ANL | — |
| X-stale-requests (task item 4) | Accepted-fixed | 04 §4.5, §4.6; 15 §15.1; 06 R24; 16 §6.2; 10 §3.1; 15 §4.6; 05 §5.16 | "(request …)" phrases whose request had landed now cite the landed text (02 §4.4 `FuncType`, 05 §7.13 RP-1–RP-8, 09 §7.3, 12-performance §12.7, 12 §4.4, 04 §4.2); 06 §7.11.1's ZK0117/ZK0133 registration request stays (design/11 has only the block row) | — |
| NEW-reconcile-b-1 | Accepted-fixed | design/16 INV-MEM-1 | It let "compile-time evaluation" build `Heap` values, contradicting D-214 ("Compile-time evaluation reaches no heap") | — |
| NEW-reconcile-b-2 | Accepted-fixed | design/10 §7.5, §7.6 | `TrySend`/`TryRecv` broke 12 §4.2's "no `Try` twins" (D-211); renamed `Offer`/`Poll` (D-321) | — |
| NEW-reconcile-b-3 | Accepted-fixed | 04 §4.3 (R2-5), 04 §4.9 C3, design/06 MW1, NR1, NR3, NR8, 15 §15.1 | corpus programs called undeclared `Use`/`Print`; they now declare a sink or call `io.Print` (12 §4.3); the 15 map fragment is a function over `Map[String, int]` | — |
| NEW-reconcile-b-4 | Accepted-fixed | 04 §4.6 A1/A4 example | the comment named `List[str, mem.Borrowed[…]]`; under IN-3 the untyped slot's instance is `mem.Aborting[mem.Borrowed[mem.FixedBuffer]]` | — |
| NEW-reconcile-b-5 | Deferred-with-gate | 05 §5.x, 07 §7.3 examples | accept programs still call domain helpers (`FetchUser`, `ParseInt`, `Crawl`, …) without stubs | M1 corpus extraction: the extractor needs a per-block stub prelude or the blocks become `parse` |
| NEW-reconcile-b-6 | Request | design/05 §4.1 `SelfParam` comment | "destructured: `take self` method declared on Self's type" should add "in its own module" (D-117) | `.wave/requests/reconcile-b.md` |
