# Handover: the borrow checker, September 2026

For the agent taking over Buk development on 28 September 2026 (GPT
"Astra"). It assumes no earlier conversation. Read [CONTEXT.md](../CONTEXT.md)
and [AGENTS.md](../AGENTS.md) first; this note only adds the borrow state.

## Current state

- **Main**: the commit that landed this note (BORROW-RE-REVIEW-001, docs
  only). The compiler, Std and tests are unchanged since `66aab7b5` (S5, the
  last story-2 slice); `4a212765` added only the close-out documents.
- **Full suite**: 4869/4869 passed on `66aab7b5` (the last full run).
- **Borrow matrix** on `4a212765`:
  - the store, `pwsh ./tools/borrow-matrix.ps1 run -Path tests/borrow-matrix`:
    655 programs, 595 ok, 58 unsupported, 2 marked known failures (WC-19 and
    LNK006), 0 other failures;
  - `-Selection triples -Twins` (5,900) and `-Selection sample:1500 -Seed
    20260928`: 0 wrong code, 0 internal errors, 0 twin mismatches (the only
    non-ok family is RR-45);
  - the Claude re-review probes (62): 30 wrong code, 11 internal errors, 16
    false rejections, 2 wrong diagnostics, 3 ok; the backlog probes (103): 46
    ok, 10 wrong code, 18 false rejections, 28 internal errors, 1 unsupported;
  - the coordinator re-ran 10 Claude P1 probes on `66aab7b5`: all 10 wrong
    code.
- **Verdict** of the two re-reviews: not ready for the strict gates. See the
  [consolidated findings](../roadmap/assessments/borrow-re-review-2026-09-consolidated.md).

## Where to start

[BORROW-FIX-ROUND-001](../roadmap/slices/BORROW-FIX-ROUND-001.md) is the
executable plan: groups G1 to G11, each with findings, files, probes and
acceptance, in five waves:

1. G9 (TokenReach), G4a (binder stores), G10 (MIR moves and owner creation);
2. G11 (argument evaluation), G1a (resumes R2b), G2a (resumes R3), G4b (BA10 ratified);
3. G1b (Spawn retention), G2b (summary scheduler), G5 (materialization);
4. G1c (structured-child codegen), G3 (obligations), G6 (binder/HIR surface);
5. G7 (diagnostics), G8 (scanner, tooling, structure, docs).

Then [BOX-TAKE-PAYLOAD-001](../roadmap/slices/BOX-TAKE-PAYLOAD-001.md), then
the strict harness returns (the roadmap's Delivery order). Start with wave 1;
G9 is the smallest and fixes an S3 regression (RR-03).

## Process and commands

Sprint mode (decisions BA5, BA7; the fix round's guardrail is BA18):
one writer per group slice, one parallel review round (three `buk-reviewer`
surfaces: rules, code, tests), blocking fixes only, a fast-forward push to
`main`. The exact commands, including the guardrail's before/after
`borrow-matrix.ps1 snapshot`/`compare` and the borrow smoke-set filter, are in
the fix-round spec's "Process per group". The two rules that matter most:

- **Guardrail:** any program newly accepted by a slice is listed from the
  snapshot compare and justified by its reviewer. All six sprint regressions
  were newly accepted programs nobody looked at.
- **Every fixed probe becomes a corpus case and a matrix case**; remove a
  `known-failure` mark when its case passes.

After the round: one full suite (`pwsh ./tools/buk.ps1 test`, about 8 minutes,
alone), then every slice returns to the strict flow in CONTEXT.md (`check`,
tiered reviews per
[slice-review-policy.md](slice-review-policy.md), `validate -Profile
stdlib-core` with the review JSON, `land -Rebase -Receipt`).

## Rules that bite

- `pwsh ./tools/buk.ps1 <command>` is the entry point; Windows host,
  PowerShell 7. One worktree per slice (`slice-start`).
- Greenfield: one owner per concern, no shims, no compatibility paths, no
  duplicated algorithm; no new fail-open `| _ ->` arm in a fact producer
  (BA3); no .NET reflection in compiler code (NR1).
- F#: the three-part file header, FS1182 is an error, format with
  `buk.ps1 format`, new files in the `.fsproj` and
  `status/compiler-architecture.json`; a new test file needs a
  `development/test-affinity.json` rule.
- **Heavy runs one at a time** on the machine (corpus, smoke set, matrix,
  test classes): two at once exhausted memory during the sprint.
- Never force-push `main` or another agent's branch; never skip hooks; on a
  rebase, never revert other slices' lines (decision log, borrow-solver.md,
  specs, shared lists: keep both sides).
- Native builds of Std-dependent programs need an authority grant
  (`pwsh ./tools/buk.ps1 grants`); tests grant automatically. Probes use a
  scratch `BUK_CACHE_DIR` and `BUK_CACHE_KEY_DIR`.
- Truth: never claim what did not run; designed is not implemented.

## Owner decisions (all ratified 2026-09-28)

Rows in [decision-log.md](decision-log.md) ("2026-09-28 borrow re-review rulings"). The owner ratified every row with its recommended default:

- BA10 `is`/`match` bindings borrow a non-owned place (PP-15): G4b implements it (wave 2);
- BA11 Take inputs of bodyless slots read as BA1 transfers (PP-13): queued until after the round;
- BA12 templates are checked at the template (the BA9(14) text): G7's hint;
- BA13 a constant in-bounds index is panic-free (B2): queued until after the round;
- BA14 `take p with {…}` moves all remaining non-Copy fields (FR-27): G3 implements it;
- BA15 the async questions (`Abandon` keeps loans; own-local view across
  `await`): G8's pin;
- BA16 and BA17 Astra's precision proposals (let-move of a token;
  field-precise capture): keep the current rules (no work);
- BA18 the round's process and this handover.

Nothing else in the round waits for a ruling.

## Deferred branches

- `slice/relation-ice-001` (R3, head `156237fc`): resume in G2a.
- `slice/scope-spawn-capture-002` (R2b, head `da4dce9b`): resume in G1a.

Their handoffs are copied into
[roadmap/assessments/borrow-deferred-handoffs/](../roadmap/assessments/borrow-deferred-handoffs/);
the fix-round spec's "Deferred branches" says how to resume.

## Local-only artifacts (may not exist on another machine)

- `C:/Users/k3nig/buk-wt/coord/borrow/`: the sprint coordinator's landing log
  (`status.md`, cited by BA9's rows), the machine-wide heavy-run gate
  (`heavy.ps1`), and the original Astra report.
- Scratch evidence under `F:/Buk-worktrees/`: the Claude re-review's ~560
  further programs (`borrow-re-review-001-scratch/`), Astra's evidence
  (`re-review-astra-scratch/astra-20260928-091301/`), the coordinator's
  verification run (`coord-verify-opus-run1/`), and each sprint slice's
  `*-scratch/` directory. The key programs are copied into the repository's
  probe directories.
- Ignored `.buk/reviews/<slice>/` folders (review reports, backlogs,
  handoffs) in each sprint worktree; the two deferred handoffs are copied.
- Authority grants (DPAPI-signed per machine) and compiler caches: reissue
  with `pwsh ./tools/buk.ps1 grants`.
