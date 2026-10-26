# Round 3: cross-document consistency and implementability review

Reviewer: Opus 5.5, `buk-reviewer` (read-only, independent; design set only).
Scope: README, chapters 01–19 (not 20), `17-open-questions.md` D-Q1..D-89, `design/00`–`14` (not 15, not the deck).
Disposition: every finding is **open**, to be applied in the reconciliation pass that follows the external review
(see [../review-notes.md](../review-notes.md), "Round 3"). The report is reproduced as delivered.

## P1: contradictions and missing dependencies

**F1. ZK0417 and ZK0421 have two reporters, which violates D-63.**
- Decision: `17:96` says `analysis::errors` is the only reporter of ZK0416–ZK0419 and ZK0421.
- Other side: `design/04-types-hir.md:617` and `:621` put ZK0417 and ZK0421 in the S4 column, and REQ-TYP-5 at
  `:480` tests them in S4.
- The HIR shape follows that wrong side. `HirStmt::Expr` at `04:302` is "type void or Never (R7)" and has no
  `ImplicitDiscard` marker. But `05-mir.md:118-121` requires HIR to carry that marker, and `07:430` builds ZK0421
  from it.
- Fix in 04: drop the codes from the S4 column. Add `ImplicitDiscard` (or `HirStmt::Expr { implicit_discard: bool }`).
  Have S4 only record catch arms.

**F2. ZK0123 contradicts D-86.**
- Decision: `17:119` says a move out through a borrow is reported by moves (ZK0151), not by the borrow checker.
- Other side: `06-borrowck.md:164` (R21, "BCK (ZK0123)"), `06:553` and `11-diagnostics-tooling.md:219` all still
  register ZK0123 under BCK. Meanwhile `07:246` and `07:516` also report the same fact as ZK0151.
- Fix: R21 in 06 cites ANL ZK0151 as its reporter. Mark ZK0123 retired in 11 §4.4.

**F3. ZK0422 has three producers, and ZK0423 is not registered anywhere.**
- Decision: `17:120` (D-87) says S4 reports ZK0422 for must-finish generic arguments, and the analyses report ZK0423
  for a capture by a non-spawn lambda.
- Other side:
  - `07:29`, `:59`, `:390`, `:522` and `:627` give ZK0422 to `musfinish` (bodies, including the capture case) and to
    S3 (declarations).
  - `04:590-592` checks it in S4 but names no code.
  - `04:623` puts all of must-finish in S6.
  - `11:222` lists only "ZK0422 (07)".
- Fix:
  - In 04 §7.5, add a ZK0422 row under S4.
  - In 07, remove ZK0422 and the S3 half from §2, §7 and §12 item 5, and add ZK0423 for the capture rule.
  - In 11 §4.4, register ZK0423 under ANL and note that ZK0422 is allocated in ANL's block but emitted by TYP.

**F4. `std/mem` declares `Atomic[T]` twice.**
- Decision: D-71 (`17:104`) names three distinct types: `Shared[T]`, `AtomicShared[T]` and `Atomic[T]` (an atomic
  scalar).
- Other side:
  - `12-std.md:513` declares `export struct Atomic[T: Owned + Shareable]` (shared ownership).
  - `12:518` declares a second `export struct Atomic[T: AtomicScalar]`. Two exports with one name break INV-STD-1.
  - `12:165` lists "`Atomic`, `Atomic`" as the main users of I5.
  - `12:1090` (O-4) contradicts itself.
  - `10-runtime.md:166-215` uses a fourth name, `AtomicValue[T]`, that no Std document defines.
- Fix: rename `12:513` to `AtomicShared`. Change `AtomicValue` in 10 to `Atomic`. Close O-4.

**F5. The layout function is scheduled at the wrong milestone and under the wrong owner.**
- Planning matrix: `14-process.md:161` gives CG nothing at M2 and lists "ABI and the pure layout function (open item
  O-2 of 12-std)" at M3. O-2 is about lang items, so that citation is wrong too.
- Other side: `09-codegen.md:547` (DEL-CG-M2-2) and `09:546` (DEL-CG-M2-1, `mono`) deliver layout and `mono` at M2.
- M2 consumers that need layout:
  - `03:786` (the `.zki` layout slots, DEL-RES-M2-5);
  - `08:707` (const mode, `meta.SizeOf`);
  - `05:944` (I18 `TypeQuery` at M2).
- Ownership gap: `zaken_sema::layout` (D-56) is missing from the owner table at `14:174`, so under INV-PROC-2 no
  writer may hold it. The same is true of `zaken_sema::props`, `zaken_sema::lang` and `zaken_mir::zki_body`.
- Fix in 14:
  - In §4.3, put layout at M2 under RES, and `mono` at M2.
  - In §4.4, add the four modules to the owner table.
  - In 09, re-home DEL-CG-M2-2 to RES, or have 09 state that CG writes into a sema-owned module.

**F6. `zaken_mir::mono` has two owner documents.**
- `14:176` gives it to 05-mir. `09:47` claims it, and 09 holds all of its deliverables.
- This breaks INV-PROC-2 and `review_floor`. Fix: 14 §4.4 assigns `mono` to 09.

## P2: gaps and conflicts that do not block a milestone exit

**F7. The representation of owned function values is unspecified.**
- `09:261` (layout rule 7) still says "open item 4".
- `09:627-629` contradicts itself: it calls the layout "four words (code pointer, vtable pointer … and four inline
  words)", which adds up to six, and then says "environments larger than two words" are boxed. D-61 says up to 4
  words of captures are inline.
- Fix: state rule 7 in 09 directly: `{code, envVtable, inline: [4]word}`, with any environment larger than 4 words in
  a block from the forwarded allocator. CG at M3 cannot write `abi` without this.

**F8. The L2–L5 lattice expectation tables have no owner.**
- `13-testing.md:155-158` and `:649` name `expect-errors.toml`, `expect-moves.toml`, `expect-tasks.toml` and
  `expect-cancel.toml`, plus the axes TEST adds. No other document names them: not 06 §10.2, not 07 §10, not 10, and
  not the 14 §4.4 owner table (only `lattice/expect.toml` is there).
- D-89 cannot close this, because it adopts only defaults that are written down and none is.
- Fix: 07 §10 and 10 §10 each name their table and accept or reject the axes. 14 §4.4 lists the tables. This blocks
  TEST M3 (L1–L5 on real MIR).

**F9. 05-mir does not specify the `inline`/`comptime` `.zki` payloads.**
- `03:128` and `03:609-611` say the payloads come from `zaken_mir::zki_body`, "defined in 05-mir". 05 has no
  `zki_body` module, no encoding and no deliverable.
- `01:178` and `00:74` put these hashes in the S3 product, but MIR does not exist at S3.
- Fix:
  - 05 adds a `zki_body` subsection: the encoding (reuse the canonical encoding of DEL-MIR-M2-1, plus the closure
    list) and a DEL at M2.
  - 00 §3 and 01 move the `inline`/`comptime` hashes to an S5-after product.

**F10. 09 reopens D-Q15.**
- Decision: D-Q15 and `00:173` make layout-shape sharing a post-1.0 optimization.
- Other side: `09:514-521`, `09:190` (the then-REQ-CG-12, now deleted) and `09:554` ("D-Q15 decision" at M4) plan an M4 prototype, and
  `12-performance.md:63-68` says debug builds "may" share bodies.
- Fix: remove the M4 prototype and the then-REQ-CG-12 from 09. In 12-performance, make the sharing explicitly post-1.0.

**F11. The `MulWide` fallback contradicts D-74.**
- Decision: D-74 adds `MulWide` and raises the intrinsic budget to 26 by amendment.
- Other side: `12-std.md:196-199` and O-6 at `:1092` instead require the amendment to free a slot first (for example
  by merging `AtomicLoad`/`AtomicStore`).
- Fix: 12 adopts D-74's wording.

**F12. Absent conformances.**
- `12-performance.md:80` says there is one `api` entry per conformance, "positive or absent".
- `00:116` and `03:862` (item 7) say only present conformances are stored.
- Fix: 12-performance changes.

**F13. Query milestones disagree.**
- `loans-at` is at M3 in `11:333` and `:625`, at M5 in `06:695` (DEL-BCK-M5-1), and at M6 in `14:158`.
- `can-fail` is at M3 in `11:332` and at M6 in `14:159`.
- Fix: choose M3 (11 owns the queries) and update 06 and 14.

**F14. Work-count gating milestones disagree.**
- 13 (`13:491-497`, the owner) gates E7, E8, E11, E12 and E13 at M5 and E9 at M4.
- `01:665` gates E7–E11 at M4. `08:711` gates E12 at M4. `09:550` gates E7 and E12 at M4.
- `13:479-482` gates object and link counts for E0–E3 at M2, before any codegen exists.
- Fix: 01, 08 and 09 align with 13. 13 says that object and link counts are gated from M4.

**F15. Review tiers disagree.**
- `09:48` puts `zaken_codegen::abi` at 3 reviewers, `09:51` puts `llvm::sys` at 3, and `09:54` puts `rt/*.s` at 3.
- `14:183` lists only "I19–I21 and C1–C5, C9" as Tier 3, and `review_floor` reads 14.
- Fix: 14 §4.4 adds `abi` and `llvm::sys`.

**F16. Intrinsics are scheduled twice.**
- `05:944` delivers I1–I18 and I23 at M2. `05:949` delivers I12 and I13 again at M4. `05:950` delivers `MetaQuery` at
  M5, and minimal reflection at M4.
- Fix: one milestone per row. "Connected to Std" at M4 should be a separate acceptance item, not a second delivery.

**F17. Three targets versus four.**
- `00:40` says four host targets.
- These places say three: `09:37`, `09:48`, `09:405`, `09:544`, `09:551`, `12-std.md:830`, `12-std.md:1005`, and
  `10-runtime.md:263`.
- 09 itself says four classifiers at `:300` and `:548`.
- Fix: 00 wins; update the others.

**F18. Std names and placements drift from the decisions.**
- `12:635-638` declares `export enum Text` and a non-generic `view enum Cow`. D-72 names the type
  `text.StaticOrString`, and D-38 names the view form `Cow[str]`.
- `12:444` lists the iterator adapter `Take`, but D-73 names it `First`.
- `10-stdlib.md:53` puts `Debug` in `fmt`, but `12:368` puts it in `core` (INV-STD-1 allows one owner).
- `12:260` (the layer DAG) has no `test → task` edge, but `std/test` calls `task.Start` (L20).
- Fix: 12 and 10 adopt the decision names and add the missing edge.

## P3: wording and stale open items (closed in substance)

- **Closed but still listed as needing a decision.** D-89 requires zero open items.
  - `10-runtime.md:678-682`: O-1 (applied at `07:341-345`), O-2 (D-76), O-4 (`09:506-512`) and O-5 (`05:817-831`) are
    all done.
  - `12:1087-1093`: O-1 and O-2 are done in `05:515-590` and `04:129-138`; O-3 is done; O-4 and O-7 are settled by
    D-71 and D-72.
  - `13:650` and `14:529` are settled by D-75.
  - `11:665-667` is settled by D-88.
  - `07:627` is settled by D-87 (see F3).
  - `06:926` (OI-9): the text in 03 is already updated.
  - `01:712` still says "if the owner accepts".
  - `09:57`, `:88`, `:238` and `:261` still cite "open item N" as if it were live.
  - `09:473`, `:552` and `:643` still describe an M4 line-table "spike" whose success would amend §7.10. D-62 has
    decided the per-target behaviour; mark the spike as an optional optimization.
- **"Stack-probe metadata" is still called an intrinsic** at `07-concurrency.md:252` and `10-stdlib.md:31`. D-74 and
  `12:190` make it a target constant.
- **Decision ranges are stale.** `14:135` says "D-Q1–D-64", `16-roadmap.md:15` says "D-28–D-70", and `14:453` needs
  the range too. All should read through D-89.
- **The keyword budget is stated as ≤ 40** in `14:394` and `13:522`, with 36 used. That matches `02:129`; consider
  stating "36 (≤ 40)" everywhere.
- **The lang-item example is wrong.** `00:272` lists "`Add`…"; the lang item is `Additive`.
- **Module paths drift.**
  - `00:114` says `sig::props` and `00:116` says `sig::coherence`, but 03 and 14 use `zaken_sema::props` and
    `zaken_sema::coherence`.
  - `05:939` uses the crate module `ir`, but 14 uses `mir`.
  - `09:91` names an `analysis::drops` module that does not exist.
- **HIR/MIR interface names differ.** `05:110` uses `Try`/`Catch(CatchId)`/`Attempt`, but `04:414` uses
  `Propagate`/`Caught(ExprId)`/`Attempted`. `05:72` says `LangItems`, but 12 says `LangItemTable`.
- **Quote milestone.** `04:356` says `Quote` arrives "(M5)", but D-57 says M4.
- **`10-stdlib.md:34` uses `@intrinsic(.AddChecked)`**, but the intrinsic is named `ArithOverflow`.
- **Corpus header syntax** has three spellings: `13:192-194` (`expect-error:`), `06:704` (`// expect: error … @ L:C`),
  and `11-compiler.md:269`.
- **`13-agent-tooling.md:138`** does not list `effects` or `instances` (D-88).
- **`14:3` and `09:3`** say "design for review", but `00:17` says final.
- **`12:1014`** puts L1–L13 in `core`, but L12 `FormatText` is in `fmt`.

## Checked with no finding

- The 36 keywords are identical in `03:78` and `02-syntax.md:165-169`, and the contextual words match.
- The intrinsic list I1–I25 is identical in `05:524-550` and `12:159-185`. The `IntrinsicId` and `LangItem` enums
  count 25 and 20.
- The REQ-MIR-10 subset of seven lang items matches 12 §3.4.
- The diagnostic block budgets sum to 245 (≤ 250).
- The view rules R1–R27 are within the ≤ 30 budget.
- The crate DAG in `00:50`: sema reaches the interpreter only through driver queries (`03:130`, `01:105`), and no
  lower crate names `zaken_interp`.
- Milestone themes M0–M7 match across 00 §9, 14 §4.2 and 16 §16.2.
- The `.zki` section set (`api`, `layout`, `inline`, `comptime`, `tooling`) is consistent across 00, 01, 03,
  09-modules and 18.
- The first-failure slot `_ff` and SCOPE-ORDER in 05 §7.9 match 10 §7.12.

## Limitations

- 15/20 (FFI) and `presentation.html` were not reviewed.
- Chapters 04/05/06/08/09/11/14/15/18/19 were spot-checked for decision drift, not read in full.
- The reference token budget was not counted.

## Verdict

**Not ready.** Development cannot start as specified. F1–F6 would let two writers at M2/M3 produce conflicting
reporters, conflicting names or unowned modules. F8 and the missing ZK0423 registration are open items that D-89
cannot close, because no default is written down for them. Every fix is mechanical once the decision record is
applied. One reconciliation pass, about 30 targeted edits, would bring the set to ready:
- 04, 06, 07 and 11 for the codes;
- 12 for the Std names;
- 14 §4.3/§4.4 for the milestones and owners;
- 09 for rule 7 and D-Q15;
- 05 for `zki_body`;
- 07 and 10 for the L2–L5 tables;
- marking every open-items table closed.

After that pass, the 14 matrix needs a re-check against every DEL table.
