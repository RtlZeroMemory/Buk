# Adversarial review: findings and dispositions

Three independent reviewers (Claude Opus 5.5, read-only reviewer agents at
medium effort) attacked the proposal at commit `74068c361`, each on a separate
surface. **All three blocked it.** The fixes are in the later commits of this
branch. This file records what each review found and what was done, so the
owner can check that nothing was quietly dropped.

| Surface | Verdict | P1 | P2 | P3 |
| --- | --- | ---: | ---: | ---: |
| Semantics: memory model, types, errors, concurrency safety | blocked | 8 | 16 | 5 |
| Build speed, invalidation, compiler architecture, process, roadmap | blocked | 5 | 15 | 8 |
| Syntax, agent usability, consistency, honesty of claims | blocked | 3 | ≈14 | 5 |

The pattern matters more than the counts. The **in-body** model held up:
loan sets carried by values, NLL case #3, field-sensitive places, structured
scopes. Every serious finding was at a **boundary**. Examples:
- what a returned view depends on;
- what a callee may write into a `change` parameter;
- which type properties cross a module;
- which facts an interface hash must cover.

That is where Buk's cost came from too. It is why the Phase 1 gate
(prototype, generated lattice, dynamic oracle) comes before any compiler code
([16-roadmap](16-roadmap.md)).

## Semantics review: P1 findings (all fixed)

| # | Finding | Counterexample (short) | Disposition |
| --- | --- | --- | --- |
| S-F1 | "Kind decides `from(self)`" duplicated exclusive views out of `change` fields of a view struct | `w.Get()` twice returns two live `change []byte` views of one buffer | **Fixed.** Inherit applies only to shared views taken from shared fields or parameters; anything through `change` reborrows ([04](04-memory.md) §4.3 "Which mode") |
| S-F2 | `List[str]` methods got inherit semantics, so `list.Get(0)` then `list.Clear()` dangled | — | **Fixed.** Owned generic instances borrow `self`. Loans are transitive. (§4.3, §4.4) |
| S-F3 | No rule for writes into `change` parameters (`dst.Push(s)`); `Cell[str]` smuggling | `Stash(change list, tmp.AsStr())`, then drop `tmp` | **Fixed** with rules W1 (callee), W2 (caller) and W3 (`Cell` etc. need `T: Owned`) (§4.3). Later refined by N5: only `Cell` and `RefCell` admit views (D-28). |
| S-F4 | E5 ("take is never a source") broke `ToList(take self)` and generic `Wrap[T]` | `Wrap[str]` result with no sources | **Fixed.** A `take` parameter is never *borrowed* but is inherited from. Rule G propagates sources through type parameters. (§4.3) |
| S-F5 | Look parameters passed by value let a view of the callee's frame escape | Copy struct `B.Bytes()` | **Fixed.** A parameter that can be a dependency is passed by reference, decided from the signature (§4.3) |
| S-F6 | Allocator handles: uncounted copies, arena state outliving its arena, non-atomic counts across tasks | — | **Fixed.** `in` passes an allocator view; containers store counted handles with atomic counts; arena state lives in its first page, owned by the count; stored allocators use `AllocHandle` (§4.6) |
| S-F7 | Arena graphs as `change T` views could not work (one live allocation, or aliasing) | — | **Fixed.** `arena.New(look self)` returns `view T`; mutation goes through `Cell` fields (§4.6) |
| S-F8 | Scope borrow region underspecified (locals inside the scope, nested spawns) | — | **Fixed.** Children borrow only places owned outside the scope expression; the join comes before the block's drops; `spawn` in a lambda refers to that lambda's scope ([07](07-concurrency.md) §7.2) |

**Semantics P2 and P3:** all applied. These covered:
- Copy-ness of views;
- no moves out through a borrow;
- the kind of lambdas is the union of their captures' kinds;
- results of calls through function values;
- drop-check (`may_dangle` kept inside Std);
- `Drop` and `take self` interaction;
- cancellation masked in drops; `defer` is `fails Never`;
- examples that broke ZK0419;
- `Scope` handles accept `fails Never` lambdas;
- `Task` is a view of its scope;
- kinds and `local` declared on exported types, with bounds `T: Owned` and `T: Shareable`;
- escaping generics need `T: Owned`;
- must-finish values cannot be generic arguments;
- static views with `from()`;
- `any I` is a view;
- `fails` admits only owned types;
- tuple results and lazy adapters listed as losses;
- the new hard cases H16–H23 and lattice axes ([04](04-memory.md) §4.11, §4.13).

## Build-speed review: P1 findings (all fixed)

| # | Finding | Disposition |
| --- | --- | --- |
| B-F1 | `local`, needs-drop and kind derived from private fields were missing from `api`, so adding a private `Cell` field left stale accepted code | **Fixed.** Kind and `local` are declared on exported types; needs-drop and must-finish are hashed into each type's `api` entry. Scenario E5 split into E5a and E5b ([09](09-modules-build.md) §9.4, [12](12-performance.md) §12.6) |
| B-F2 | A body was keyed by items it *names*, not items it *reads*: aliases, conformance lookups, types reached through results | **Fixed.** Read-set keys, per-(type, interface) conformance entries (present or absent), alias hash includes its target ([11](11-compiler.md) §11.6) |
| B-F3 | The "signatures only" pass needs compile-time evaluation, which can cycle within a module | **Fixed.** Evaluations needed by signatures, field types, `requires` or generation may call only upstream modules (the proc-macro-crate rule); they are evaluated on demand and counted ([11](11-compiler.md) §11.2, [08](08-metaprogramming.md)) |
| B-F4 | T7 ≤ 100 ms depended on in-place binary patching that nothing scheduled, with no PE/COFF precedent; "byte-identical daemon output" was contradictory | **Fixed.** Relinking is the 1.0 path; T7 ≤ 500 ms by relinking; patching is post-1.0 (D-Q25); daemon equivalence means same behaviour and same objects |
| B-F5 | No phase gated the headline build-speed targets | **Fixed.** Invariants are gated from Phase 2; T1–T3 at 2b, T4/T7/T8/T14 at Phase 3, T6/T9 at Phase 4, the rest at Phase 5. A miss means a fix or a written redesign, never a carry ([16](16-roadmap.md) §16.2) |

**Build-speed P2 and P3:** applied.
- **T4 and the backend.** T4 is re-derived as an assumption about backend
  speed; the backend becomes a measured Phase 3 question.
- **Target table.** Targets are labelled derived, extrapolated or unanchored;
  dropped editor targets restored; daemon memory corrected to 100K lines.
- **Gating.** Work-count *invariants* replace exact goldens.
- **Positions.** Positions are kept out of keys; line tables are separate.
- **One incremental graph.** One persisted query graph; the CLI is a cold daemon.
- **Compile time.** Comptime runs Std's trusted `unsafe` on an emulated heap,
  re-sized at 15–25K lines.
- **Oracle.** Oracle independence via concrete provenance on pre-elaboration
  MIR, with the catalog's rows checked against observed accesses.
- **Formatting and generics.** Format strings lowered to one non-generic call.
- **Instances.** Instances placed by hash, as COMDAT.
- **Splices and interface sections.**
  - `Decls()` excludes splice outputs.
  - The `inline` and `comptime` sections now have a closure rule and
    per-item hashes.
- **Taint.** Target and option values are tainted.
- **Roadmap and process.**
  - Phase 2 split into 2a and 2b; minimal compile-time features moved to 2a
    and basic derive to 3.
  - Q3 and the annotation census moved to Phase 0. Both are now done:
    directory modules (D-Q3) and the census ([19](19-borrowing-impact.md)).
  - The ZAB load is reduced to smoke runs per phase.
  - Wall-time budgets are warnings outside their gates.
  - Test layers must mature for three phases before they can be retired.
  - Harness code is capped.
  - Facts are enforced by Rust privacy.
  - The catalog is generated from a data file.
  - The `cargo check` measurement runs on a 50K-line synthetic crate. Rust is
    now the owner's decision (D-Q5), so this is an M0 budget check, not a
    language choice.
  - Native actions hash their toolchain.

## Syntax and honesty review: P1 findings (all fixed)

| # | Finding | Disposition |
| --- | --- | --- |
| H-P1-1 | The newline rule broke leading-dot method chains (`.ToList()` on its own line parsed as an enum case) | **Fixed.** A line beginning with `.` continues the previous one. `.Case` shorthand is limited to typed positions and to match/catch arms ([03](03-language.md) §3.2). Later amended by D-65: `.Case` parses at any operand position and type checking reports a missing expected type; a leading `?.` also continues. |
| H-P1-2 | The `MapIterator` overengineering example used a stale September signature; current `kernel.buk:249` has three parameters and a failure set | **Fixed.** Relabelled as historical, with the current line cited ([01](01-buk-assessment.md) §1.4, [14](14-comparison.md) §14.4) |
| H-P1-3 | The README said the whole fresh implementation costs less than Buk's next borrow sprint | **Fixed.** The claim now covers only Phases 0–1, which is what the roadmap supports |

**Syntax P2 and P3:** applied.
- **Lexing and the grammar appendix.**
  - Terminators complete (`!`, literals).
  - String escapes fixed in the first program.
  - Fallible function types parenthesized.
  - Go's struct-literal-in-header rule.
  - A grammar and precedence appendix ([03](03-language.md) §3.14).
- **Spellings.**
  - The roles of `change` narrowed, with one canonical slice spelling.
  - `$` reduced to interpolation and one splice form.
  - The keyword count corrected to 36, the vocabulary ratio corrected, and the
    Rust-looking choices owned in §3.12.
- **Example consistency.**
  - Examples fixed for ZK0419 and the discard rule (R7).
  - One `io.IoError`.
  - `io.Print` defined; `$"…"` defined as a checked, lazy value.
  - Iterator unified.
  - `view enum` declared.
  - camelCase fields, `none` as the absent value, and the Std names `Items` and
    `MapEach`.
- **Agent tooling.**
  - Exported functions no longer return private types.
  - AF-L4's compile-time exemption, AF-L6's real measure, and AF-L7
    foreign-idiom diagnostics, where Allman braces get their own diagnostic
    and fix.
- **Citations.** Citation drift corrected.

**Claims the syntax reviewer verified as correct** (more than 12):
- the 58 keywords, 259K lines of F#, and 9,167 lines of Std in 39 files;
- the fact lists in `kernel.buk`;
- `ownership.md` 21-24 and 173-194;
- `AI.md:75`;
- `runtime.buk:405-409`;
- `BodyBinding.fs`'s 13,340 lines and its spelling dispatch;
- the audit's 22 defects and its 11/11/0 finder split;
- the ledger rows for HKT, specialization and SEM174;
- the external figures traced to the research reports.

## What was not changed, and why

- **`take (x) => …` stays** as the owned-lambda spelling, matching the owned
  function type `take (A) => R`. The reviewer preferred removing it. It stays
  because a lambda whose body only reads a capture still needs a way to own
  it. Decision D-Q27 keeps the spelling.
- **`Drop`, `Box`, `Cell` and `match … =>` keep their familiar names.**
  §3.12 now says why. C# switch expressions use `=>` as well.
- **No delta re-review has re-attacked every fix.** Only the rewritten memory
  rules were re-checked, by the same semantics reviewer; its verdict is
  recorded below. The remaining fixes are reviewed only by their authors, and
  the owner's review is the next independent read.

## Delta re-check of the memory rules

The semantics reviewer re-attacked the rewritten §4.3–4.6 at `0966444f2`.
**Verdict: still blocked, but close.**

**The original eight findings:**
- F1, F2, F4, F5 and F6 are fixed.
- F3 and F7 were partly fixed.
- F8 (the scope region) waited on chapter 07, which has since been updated.

**New holes created by the new rules.** Each was fixed with a local, signature-level amendment:

| # | Severity | Finding | Fix applied |
| --- | --- | --- | --- |
| N1 | P1 | W2 propagated only view-kind arguments, and changed the argument value instead of the place behind it | W2 acts on the places behind the `change` argument; owned look arguments contribute borrows ([04](04-memory.md) §4.3) |
| N2 | P1 | Untyped write-back made every `Write(buf)` freeze `buf` for the writer's lifetime, which broke the basic I/O loop | **Type-directed write-back**: a view may flow into a `change` parameter only if that parameter's declared type mentions the view's type or a type parameter it instantiates |
| N3 | P1 | Lambdas that mutate a capture had Copy types (a data race); `local` captures were invisible in the type | `change (A) => R` (move-only, Rust's `FnMut`); `local` function types |
| N4 | P1 | Rule F let a view of an owned capture outlive its lambda | Rule F also borrows the function value |
| N5 | P1 | W3 forbade `Cell[?view Node]`, so arena graphs could not be expressed | Only `Cell` and `RefCell` (single-task, `local`) admit a view-kind `T`, with a coverage check at each store; `Mutex`, `RwLock`, `Shared`, `AtomicShared` and `Channel` require `T: Owned` (D-28, D-50, D-71; [design/06](design/06-borrowck.md) R13) |
| N6 | P1 | A Copy `any I` could dispatch `change` methods through two aliases | `view any I` (Copy, look methods only) and `change any I` (move-only) |
| N7 | P2 | Arena drops could read freed neighbours | Arena `T` may not have a user `Drop` |
| N8 | P2 | The must-finish ban removed `?T` and `Result` | Both propagate must-finish structurally; `match take` discharges it |
| N9 | P2 | `[N]T` had no kind | `[N]T` has the kind of `T`; scalar receivers returning views count as sources |
| N10–N12 | P3 | A view's own loan conflicted with access through it; the order of rules G and E1–E4; whether function fields count as shared | Wording fixed |

**No third round was run.** The count went from 8 P1 to 6 new P1, and every
new one was in territory the first draft had not ruled on: function values,
dynamic values and interior mutability. That is the signal the proposal's own
process rule 5 describes ([11-compiler](11-compiler.md) §11.10): when the same
class keeps producing defects, stop fixing routes by hand. For a borrow model,
the remedy is the one Phase 1 already requires. Write the per-construct rule
table, then let a generated lattice and an independent dynamic oracle attack
it mechanically. Two human review rounds do not establish soundness, and this
proposal does not claim it.

**Rule budget.** To keep the view model from growing into Buk's relation
algebra, the Phase 1 semantics table has a hard budget of **30 numbered rules**
for kinds, boundaries, write-back, bodies, drops, lambdas and dynamic values.
It now holds 27 ([design/06-borrowck](design/06-borrowck.md) §4.1). If Phase 1
needs more than 30, the gate fails. The fallback is fixed by D-Q1: a rule found
unsound is replaced by rejecting the pattern and providing a runtime-checked
Std alternative (handles, `RefCell`), never by an inferred boundary fact. The
model is not allowed to grow silently.

## Round 3

Two more independent reviewers ran on the finished set. Their reports are reproduced in [reviews/](reviews/).

**Semantics, round 3** ([reviews/round3-semantics.md](reviews/round3-semantics.md)), covering the final rule table
R1–R27 and chapter 04.
- **Verdict:** blocked. It found 7 P1, 9 P2 and 9 P3.
- **All seven P1s are fixed by D-90**, and the rule count stays at 27:

  | Finding | Fix |
  | --- | --- |
  | F1. Conformance does not constrain dependencies, modes or W1 flows | R6 plus the SIG conformance check; new code ZK0116 |
  | F2. Moving a capture out of a lambda | R24: only a spawn body may do it |
  | F3. Copy lambdas with owned or `change` captures | R2 |
  | F4. A `Cell` store covered by its owner's own loan | R13: the store adds its loans to the receiver's holders |
  | F5. `@may_dangle` with dropping type arguments | R23 |
  | F6. The `Owned` bound on `Arena.New` | R26, D-54, design/12 |
  | F7. The SIG mode producer diverges from R9 | design/03 restates R9 exactly |

- **The P2s (F8–F16) and P3s are open.** They are listed in the report, and they go to the reconciliation pass
  together with the lattice cells the report names.

**Consistency and implementability** ([reviews/round3-consistency.md](reviews/round3-consistency.md)), covering the
chapters, the decision record and design/00–14.
- **Verdict:** not ready. It found 6 P1, 12 P2 and about 20 P3, all mechanical.
- **All six P1s are fixed:**

  | Finding | Fix |
  | --- | --- |
  | F1. ZK0417 and ZK0421 have two reporters | S4 records them; `HirStmt::ImplicitDiscard` |
  | F2. ZK0123 | Retired; R21 is reported as ZK0151 |
  | F3. ZK0422 and ZK0423 | ZK0422 is reported by TYP; ZK0423 is registered for `musfinish` (D-87) |
  | F4. `Atomic` was declared twice | `AtomicShared`; `AtomicValue` becomes `Atomic` in design/10 |
  | F5. Layout milestone and owner | Layout at M2 under RES as DEL-RES-M2-7; owner table completed |
  | F6. `mono` had two owners | Owned by 09 |

  The fix for F5 also brought the codegen review tiers (P2 F15) into the owner table.
- **The remaining P2s and P3s are open**, for the reconciliation pass.

**FFI and unsafe code.** The new chapter 20 and design/15 were written at the owner's request (D-77–D-85). Their
review is part of the external review that follows.

**Next.** An external review by Muse Wonder ([reviews/muse-wonder-review-prompt.md](reviews/muse-wonder-review-prompt.md))
comes next. Then one reconciliation pass will:
- apply its accepted amendments and every open round-3 finding;
- re-check the 14-process matrix against every DEL table.

A final review and cementing follow that pass, and M0 starts after them. The M1 gate (Zaken-0, the generated lattice
and the dynamic oracle) remains the mechanical check of the memory model.
