# Requests from writer `concurrency` (W2)

Each request names the target file and section, the exact change and the reason. The coordinator routes them.
Until a request lands, my files cite it, and design/10 §7.12 is the normative lowering (D-101: design wins over
chapters; the decision rows D-130–D-145 win over both).

## R-C1 → `compiler`: design/05-mir.md §7.9, §4.8.3, §4.8.5, INV-MIR-10 (collect-all and scope-state order)

Reason: D-130 (R4-1) moves the claim of a scope's failure from the child to the parent's join, and D-135 (R4-7)
deletes SCOPE-ORDER. design/10 §7.12 now specifies the lowering; 05 §7.9 must match it.

1. Replace the lowering block of §7.9 with:

   ```text
   scope { body }           lowers to

     StorageLive(_s: ScopeState)
     _s = Call Scope.Enter()                    // lang item; cannot fail
     StorageLive(_ff: ?Es); _ff = none          // claim slot; written only by the parent, inside Join and Leave
     [Task scope { state: _s }]
       body…                                    // spawns: _t = Spawn(id) with the environment built in the parent
       // normal end, value v computed into a temporary:
       drops of locals declared inside the scope (inner to outer)
       Call Scope.Join(take _s, &_ff)           // masked; waits for every child; claims (10 §7.12.2)
       if _ff is .Some(e) { fail take e }
     [/Task scope]
     // return, break and continue edges leaving the Task scope:
     drops of locals declared inside the scope, then Call Scope.Leave(take _s, &_ff)   // cancels, waits, claims
     then: if _ff is .Some(e) { fail take e }, else the exit continues with the outer drop tree
     // a failure edge e leaving the Task scope:
     drops of locals declared inside the scope (cause Failure), then Drop(_s, cause)    // cancels, waits, drops outcomes
     then: fail e
   ```

2. Replace the paragraph **"The first-failure slot `_ff`."** with:
   "**The claim slot `_ff`.** A child never claims and never cancels anything: its thunk stores its outcome in its
   task record. `Scope.Join` (normal end) and `Scope.Leave` (`return`, `break`, `continue`) wait for the children
   and claim the first unconsumed failure in spawn order into `_ff` through the spawn site's glue; the failure edge's
   `Drop(_s)` claims nothing, and the body's error wins. Only the parent writes `_ff`, so no cross-task write exists
   (D-130; the runtime side and the glue are [10-runtime](10-runtime.md) §7.12)."
3. Replace the paragraph **"Lowering rule SCOPE-ORDER (INV-MIR-10)."** with:
   "**Scope state order (INV-MIR-10, D-135).** `_s` is an ordinary local in reverse declaration order. It is declared
   first in the scope, so on every exit its join, `Leave` or cancelling drop follows the drops of every local declared
   inside the scope and precedes the drops of everything declared outside it. Children borrow only owners declared
   outside the scope (R27), so no inner local needs to outlive the join, and a lock guard or `defer` inside the scope
   body runs before the join."
   And the INV-MIR-10 row: "On every exit from a task scope, `_s` is joined (normal end), left (`return`, `break`,
   `continue`) or dropped (failure) at its reverse-declaration position: after the drops of the scope's inner locals,
   before the drops of everything declared outside it."
4. **Spawn.** Add after "evaluates `args` in the parent by their declared modes": "left to right in written order
   (D-290)". Replace "creates a **shared loan of `_s`** held by `_t`" sentence's tail "(07 §7.2)" with "(07 §7.2;
   `Task` is `@local`, D-132)".
5. Replace "`Scope.Join`'s failure edge carries it" (the scope's error set paragraph) with "`Scope.Join` and
   `Scope.Leave` cannot fail; the claimed error is raised by the `fail take e` that follows them".
6. §4.8.3, the `Spawn` row: operands `env, scope state` (delete `&_ff (first-failure slot, §7.9)`); add "the spawn
   site's glue `__glue_j` (10 §7.12.1)" to the lowering column.
7. §4.8.5, the `Scope` row: "type with `Enter`, `Spawn`, `SpawnOwned`, `Join`, `Leave`" (delete `ClaimFailure`,
   `CountLateFailure`); "Used by: lowering of `scope`, `spawn`, `s.Spawn` and the claim slot (§7.9)".

## R-C2 → `compiler`: design/09-codegen.md (contracts C9 and C10)

Reason: R11-4 (D-144) and ffi-amendments A5/A13 (D-145).
1. In the section that lowers `TraceRecord` (05 §7.8): "CG emits, per trace site, `p = ThreadSlot.GetTraceRing()`;
   `c = load u32 [p + 0]`; `store u64 [p + 8 + 8·c] = return address`; `store u32 [p + 0] = (c + 1) & 31`, against
   `rt.TraceRing` layout version 1 ([10-runtime](10-runtime.md) §4, C9), and emits the data symbol
   `zaken_trace_ring_version` = 1. A CG test compares these offsets with `zaken_sema::layout` of `rt.TraceRing`
   (INV-RT-15)."
2. §7.11: "Every Zaken `extern "C"` function body gets the C10 prologue and epilogue: when the thread slot's worker
   word is set, increment the FFI counter and the task's `callbackDepth` on entry, and the reverse on exit
   (INV-FFI-11); when it is null, nothing ([10-runtime](10-runtime.md) C10)." (This is A13's last bullet, now with
   the `callbackDepth` half.)

## R-T1 → `types`: design/03-resolve-interfaces.md §4.4, computation item 4 (conditional `@shareable`)

Reason: R4-3 (D-132). Today `@shareable("reason")` "overrides to non-local", which sets `local = Const(false)` and
erases the argument contribution, so `List[Cell[int]]` is `Shareable` (a data race). Replace item 4 with:

"4. **`local`.** Computed as "any field is `local`", with `Cell`, `RefCell`, `Shared`, `Weak` and raw pointers
`local` by their declarations. A field whose type mentions a type parameter contributes that parameter, so the
scheme is `local = ConstOrAnyArg(own, params)`: an instance is `local` when the type's own fields make it so or when
any of those arguments is `local`. Exported types **declare** `@local`; the check is computed ⊑ declared (declaring
`@local` on a type that computes non-local is allowed, to reserve the right). An exported type that computes `local`
without declaring it is an error with a fix. `@shareable("reason")` overrides only the type's **own** contribution:
the scheme becomes `local = AnyArg(params)`, never `Const(false)`. It counts as `unsafe` code for `[unsafe] allow`
(09 §9.6). Example (D-132): `List` declares `@shareable("the buffer pointer is owned uniquely")`, so
`instance_props(List[int]).local = false` and `instance_props(List[Cell[int]]).local = true`."

Also add both instances as S3 props test cases next to the existing props tests.

## R-T2 → `types`: design/04-types-hir.md §7.6 item 16 and §7.7 / C6

Reason: R4-4 (D-133) relies on written function types being non-`local`; R4-3 (D-132) bounds `Task`.
1. §7.7, after "`local` iff any captured type is `local`": "A function type written in a signature (`(A) => R`,
   `change (A) => R`, `take (A) => R`) is non-`local`, so a `local` lambda never coerces to a parameter of that type
   (R24, ZK0132). `task.Blocking`, `task.WithStack` and `task.Enter` rely on this as their crossing rule (D-133)."
2. §7.6 item 16, the `spawn` bullet: append "The instance `Task[T, E]` must satisfy `T: Shareable` and
   `E: Owned + Shareable` (D-132): spawning a function that returns a `local` value is a bound error at the spawn
   site." And correct the last bullet (round-3 semantics P3): "Which places a child may borrow is BCK's R27 (D-69);
   `Shareable` of captures is `analysis::tasks` (07-analyses)."
3. **Open question for `types` (NEW-concurrency-3):** may a `change (A) => R` parameter accept a non-mutating lambda
   (a coercion `(A) => R` → `change (A) => R`, sound because exclusive call access is stronger)? If yes, `task.Within`
   and `WithinOrFail` will take `f: change () => T fails E`, so a deadline block can write into a captured buffer
   (`task.Within(d, () => conn.Read(change buf))`, today rejected). Until then they keep `() => T fails E`.

## R-Y1 → `syntax`: design/02-syntax.md, patterns

Reason: ZK0419 (R3-5) requires naming a `Cancelled` case before a wildcard, and a set can have two members with a
`Cancelled` case (`io.IoError | net.HttpError`). 05 §5.3 writes the member-qualified case pattern
`net.HttpError.Cancelled =>`. State in the pattern grammar: "a case pattern may be qualified by its enum type
(`T.Case`, `T.Case(…)`); in a `catch` arm over a set, an unqualified `.Case` that more than one member has is an
ambiguity error with a fix that qualifies it."

## R-Y2 → `syntax`/tooling: 13-agent-tooling.md and design/11 (ZAB)

Reason: NEW-RS05-5. 07 §7.11 rejects report 05's experiment 4.6 (an `await` vs stackful A/B) because Zaken builds no
model-C prototype, and points to the agent benchmark instead. Please make sure ZAB has a concurrency task family
(fan-out with `WaitAll`, a channel pipeline, an accept loop with a scope handle, a timeout with `Within`) and reports
first-compile success for it.

## R-M1 → `memory`: design/06-borrowck.md R27 and §7.7

Reason: D-135 (R4-7) and D-132. In R27 replace "The scope holds the child's loans until its join, which precedes the
block's drops on every exit." with "The scope holds the child's loans until its join. The scope state is an ordinary
local in reverse declaration order, so the join precedes the drops of every place declared outside the `scope`
expression (D-135)." Append: "`Task[T, E]` and the `Scope` handle are `@local` (D-132), so neither may be in a spawn's
environment (ZK0143); a child that needs children opens a nested `scope`." Note for round-3 F11: `Task[T: Shareable]`
admits view results, so `Wait` may return a view whose dependency is the spawned call's (the F11 fix stays yours).

## R-M2 → `memory`: 04-memory.md lines 23, 49, 56 (R3-4)

Reason: R3-4. "Owners drop their values on every exit" (:23), "inserts drops for every owned value on every exit"
(:49) and "every exit runs the same destructors" (:56) become "every non-panic exit", with one sentence after :56:
"A panic runs no cleanup at all ([05-errors](05-errors.md) §5.15)."

## R-M3 → `memory`: 04-memory.md §4.2, the `FileWriter` example (R3-3)

Reason: D-139. As written, `FileWriter.Create(path)` truncates the destination, so the comment "on failure here, Drop
runs: no flush, no partial commit" is false for the file: abandonment is destructive. Make the example the safe class:

```zaken
// corpus: accept
@must_finish
export struct FileWriter {
    file: os.File                        // a temporary file beside the destination
    tempPath: String
    destPath: String
    buffer: List[byte]

    // The meaningful, fallible close. Callers must reach it on the success path.
    export func Finish(take self) fails io.IoError {
        try self.file.WriteAll(self.buffer.Items())
        try self.file.Sync()
        try fs.Rename(self.tempPath, self.destPath)      // the commit: the destination changes only here
    }
}

// Abandonment: runs on error exits and cancellation. Cannot fail. Masked, so ZK0419 does not apply (07-analyses §7.4).
extend FileWriter: Drop {
    func Drop(take self) { _ = attempt fs.Remove(self.tempPath) }   // the destination was never touched
}
```

and the comment in `Save`: "on failure here, Drop runs: no flush, and the destination is untouched (the safe class,
05 §5.16)". Std's real type is `fs.AtomicFile` (R-S3).

## R-S1 → `std`: design/16-memory-control.md, the allocator roster

Reason: D-96, D-141. Add this roster row (exact signature):

- **`task.ScratchFrame`** (`std/task`; [10-runtime](10-runtime.md) §7.17).
  - Signatures: `export func Scratch(): ScratchFrame`; `@local export struct ScratchFrame { … }`;
    `extend ScratchFrame: mem.Allocator, Drop`.
  - Class: **borrowed** (D-104). `in: frame` passes a view of the frame, so a container over it is a view kind and
    cannot outlive the frame.
  - Thread-safety: `@local`, one task.
  - Reset and free: LIFO frames over the task's scratch region. Dropping a frame resets the region to its mark.
    Freeing is a no-op except for the most recent allocation. An allocation through a frame that is not the innermost
    open one goes to a spill chunk owned by that frame (page allocator). Out-of-order frame drops abort.
  - Alignment: any power of two up to 4096.
  - Failure: past the reserve (default 1 MiB, `SpawnOptions.scratchReserve`; `Main` 64 MiB) growth aborts (05 §5.7);
    `TryAlloc` fails with `mem.AllocError`.
  - Cost: bump, limit compare, depth compare: ≤ 8 instructions (D); REQ-RT-14.
  - Use: per-task temporaries; it replaces `alloca` and VLAs (D-96).
  - Not available under `--runtime none`; freestanding code uses `mem.Bump` over a caller buffer.

## R-S2 → `std`: design/12-std.md §4.4 row 2 (`std/task`), §3.4 L18, §4.4 row 3

Reason: D-130–D-134, D-141, D-143, D-145.
1. Row 2 (`std/task` public): "`Scope` handles (`@local`), `Task` (`@local`; `Wait(take self): T fails E`),
   `WaitAll`, `WithStack`, `Check`, `Shield()` (a guard), `Within`, `WithinOrFail`, `Blocking`, `Scratch`, `Enter`,
   `PinToThread`, `Local` (`Set(…, in alloc)`); `Mutex`, `RwLock`, `Channel` (`Bounded`, `Rendezvous`, `Unbounded`)
   with `Sender`/`Receiver`, `Select`, `WaitGroup`; the runtime itself ([10-runtime](10-runtime.md)). Signatures and
   the channel and `Select` semantics are normative in 10 §3.1 and §7.5."
2. §3.4, L18 `Scope`: members `Enter`, `Spawn`, `SpawnOwned`, `Join`, `Leave` (delete `ClaimFailure` and
   `CountLateFailure`).
3. Row 3 (`std/ffi`): "`task.Enter` for foreign threads" → "foreign threads enter through `task.Enter` (defined in
   `std/task`, 10 C10)".
4. `Mutex[T]`, `RwLock[T]` and `AtomicShared[T]` are declared with `T: Owned + Shareable` (D-132).
5. Every `@must_finish` Std type's documentation states its abandonment class (D-139): `io.BufWriter` lossy,
   `os.Child` lossy.

## R-S3 → `std`: design/12-std.md §4.4 `std/fs` and `std/os` (safe writer, OS locks, `OnPanic`)

Reason: D-136, D-139 (R3-3, R3-4, NEW-RS05-1).
1. Add to `std/fs`:

   ```zaken
   // corpus: parse
   @must_finish export struct AtomicFile {                        // safe class (05 §5.16)
       export func Create(path: str, in alloc): AtomicFile fails io.IoError
       export func Finish(take self) fails io.IoError            // sync, then rename over `path`
   }
   extend AtomicFile: io.Writer, Drop                              // Drop removes the temporary file
   ```

   The temporary file is created in the destination's directory and named with the process id and a random suffix,
   so a later `Create` in that directory removes temporaries left by dead processes (a panic runs no `Drop`).
2. `fs.File.Lock(change self) fails io.IoError` and `Unlock`, using OS locks (`flock`/`fcntl`, `LockFileEx`), which
   the kernel releases when the process ends.
3. `fs.File.Create` keeps its truncating meaning, and any must-finish writer built on it is documented as
   destructive (D-139).
4. Add to `std/os`: `export func OnPanic(take hook: (str) => void)`. It registers the process-wide hook once; a
   second call panics. The hook must not park or lock: a park inside it ends the process with 101 (10 §7.16).

## R-F1 → `ffi`: design/15-ffi-unsafe.md §7.10 (contract C10)

Reason: A5 (D-145) and D-93. Contract C10 is now defined in [10-runtime](10-runtime.md) §3.3. In §7.10:
1. Replace "it allocates a `TaskHeader` and `TaskRecord` from `mem.Heap`. They give the trace ring (C9), the
   cancellation flag and the scope stack, and they live on the foreign thread's own stack, whose guard is the OS's" with
   "it builds a slotless task (10 §7.9, C11): a `TaskHeader` and `TaskRecord` in `Enter`'s own frame on the foreign
   thread's stack, whose guard is the OS's. They give the trace ring (C9), the cancellation flag and the frame stack.
   Nothing is allocated from `mem.Heap`, which D-93 makes unreachable from here."
2. "Contract C10 (amendment A5 to 10-runtime §3.3, Tier 3)" → "Contract C10 ([10-runtime](10-runtime.md) §3.3,
   Tier 3)"; keep the case analysis as the FFI-side explanation.

## R-X1 → `test`: design/13-testing.md §3.3, §5 (TEST-L4, TEST-L5) and O-1

Reason: round-3 consistency F8 and D-130/D-131/D-138.
1. TEST-L5 axes (the §5 row): operation adds `Send`, `Select`, `WaitAll`, `Check`; catch shape adds `attempt`; mask
   context "`Shield`" → "`Shield` guard"; trigger: replace "sibling failure" with "scope failure exit; `Leave` by
   `return`/`break`; `Within` deadline (including over a masked join); explicit `Cancel` of the waited task". Under
   collect-all a sibling's failure is not a cancellation (D-130).
2. TEST-L4 "exit (TEST)": values "normal, child failure consumed, child failure unconsumed, early exit (`return`,
   `break`), parent cancellation, explicit `Cancel`" (accepted in 07-analyses §10).
3. Close O-1 (13:649): "Closed. 07-analyses §10 names `lattice/expect-errors.toml`, `expect-moves.toml` and
   `expect-tasks.toml` and accepts the route (L2) and exit (L4) axes; 10-runtime §10 names `lattice/expect-cancel.toml`
   and accepts the L5 axes except the sibling-failure trigger, which collect-all replaces."

## R-P1 → `process`: design/14-process.md §4.4 (owner table and tiers)

Reason: round-3 consistency F8, and C10/C11. Add the rows: `lattice/expect-errors.toml`, `lattice/expect-moves.toml`
(ANL), `lattice/expect-tasks.toml` (ANL with BCK) and `lattice/expect-cancel.toml` (RT with ANL). The Tier 3 entry
for the runtime contracts reads "C1–C11 of 10-runtime §3.3", and `std/task/rt/scratch.zk`, `slotless.zk`,
`abort.zk` and `trace.zk` are Tier 3 with the rest of `std/task`.

## R-D1 → coordinator (README, 14, 18, 12, 16)

Reason: R3-4 (D-136), R9-6, NEW-RS05-2.
1. README.md:67: "Destructors on every exit, plus `@must_finish`" → "Destructors on every non-panic exit, plus
   `@must_finish`".
2. 14-comparison.md:305: "Drops run on every exit; nothing to prove" → "Drops run on every non-panic exit; nothing
   to prove"; :337: "Destructors on every exit" → "Destructors on every non-panic exit".
3. 18-buk-heritage-and-guarantees.md row 45 (Panic versus Trap): "`panic` aborts; nothing unwinds anywhere" →
   "`panic` aborts and runs no cleanup; nothing unwinds anywhere (05 §5.15, D-136)". Consider a ch.18 loss row:
   "Buk's Panic ran cleanup; Zaken's runs none. Mitigation: OS locks, safe writers, `OnPanic`."
4. 12-performance.md, the accepted-cost table: cite [design/10-runtime](design/10-runtime.md) §7.15 for the task
   costs and for the runtime-checked alternatives (`RefCell`, `Pool`/`Handle`, `Mutex`, `AtomicShared`) that price
   D-Q1's fallback (R9-6).
5. 16-roadmap.md Phase 1: the runtime prototype also measures foreign stack depth (sqlite3, zlib, libcurl) and the
   Linux mappings per task (07 §7.11, DEL-RT-M1-6).

## R-D2 → coordinator: design direction 5 (R4-4), "a catalogued operation", is met by the signature instead

Reason: the brief's direction 5 asks that `task.Blocking` become a catalogued operation with `Spawn`'s crossing rule.
D-133 meets the crossing rule without a catalog row. Proof that a row is not workable within the budgets:
1. A catalog row applies to a MIR operation. A call of `task.Blocking` is an ordinary `Call`; for lowering to emit a
   dedicated operation instead, the callee must be recognised, which needs a lang item or an intrinsic. Both budgets
   are full (20/20, 25/25; D-74).
2. A member of the existing `Scope` lang item (members are not budgeted) does not help: the crossing check must run
   at the user's call, where the lambda is created. A Std wrapper `task.Blocking(f)` that forwards `f` to a
   `Scope.Blocking` row would run the check inside the wrapper, on the parameter's written type, which is already
   non-`local`. Recognising the Std name `task.Blocking` in lowering would be a special-cased name, which INV-ANL-12
   and the greenfield rule forbid.
3. The signature already gives the check at the user's call: the parameter `f: () => T fails E` is a written,
   non-`local` function type, and R24 forbids coercing a `local` lambda to it (ZK0132). Its decomposition (captures,
   and the referents of captured views) is the same as ZK0143's. `T` and `E` are bounded `Owned + Shareable`.
Requested: confirm D-133 as the disposition of direction 5. If a catalogued operation is still wanted, it needs a
twenty-first lang item, which is an owner-ratification budget change.
