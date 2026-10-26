# Common brief: Zaken review-and-fix cycle (read in full before you start)

You are one of several **design writers** working on the Zaken language proposal. Each writer owns a disjoint set of
files and runs in parallel with the others. The coordinator (Claude, the design owner) routes requests between you,
merges decisions, commits, and keeps the architecture. Fable advises the coordinator.

## Where things are

- Worktree: `F:\Buk-worktrees\zaken-proposal-002`. Every proposal file is under `zaken/proposal-002/`; below, paths
  are relative to that directory.
- **The backlog:** `F:\zaken-claude-fix-prompt.txt`. It is an independent review by "Muse Wonder", rated 5.5/10,
  with items X-*, R1-*..R15-*, M-*, OD-*. Read the protocol section, Section 0, Section 17 and **your items** in
  full. The target is at least 8/10 on every dimension, with the evidence the backlog names.
- Earlier review findings still open:
  - `reviews/round3-semantics.md`: P2 F8–F16 and the P3s;
  - `reviews/round3-consistency.md`: the P2s and P3s (the P1s are already fixed);
  - `reviews/ffi-amendments.md`: A1–A17.
- **Owner amendments of 2026-10-26** (binding):
  - **Metaprogramming:** as powerful as Jai, more powerful than Zig's comptime, far beyond Rust's macros, and easy
    to use and reason about.
  - **Stack:** stack allocation is as first-class as heap allocation. A program with no heap allocation must be
    fully functional and high-performance.
- **Buk**, the predecessor and reference, is at `F:\Buk` (commit `3cf422e1c`). Cite it as a path plus line.

## Binding decisions (read the rows in `17-open-questions.md` §17.5)

| Decision | Status | Subject |
| --- | --- | --- |
| D-92 | owner-ratified | C-family postfix arrays |
| D-93 | owner-ratified | Allocator totality |
| D-94 | owner-ratified | Optimization-first |
| D-95 | owner-ratified | Metaprogramming headline |
| D-96 | owner-ratified | Stack as first-class as heap |
| D-97 to D-100 | provisional, implement them | OD-1 to OD-4 |
| D-101 | decided | Authority order |
| D-102 | decided | Append-only record |
| D-103 | decided | Array grammar details |
| D-104 | decided | Allocator handle classes |
| D-105 | decided | Container allocator type parameter and default type arguments |
| D-106 | decided | Collectors |

Do not reopen them. If one turns out to be unworkable, write that up as a request to the coordinator, with a proof.

**Authority order (D-101):** decision record > design/ > chapters > research/ > deck. Fix a contradiction in the
losing document. If the losing document is not yours, file a request (below).

**The owner's fixed choices** are in the backlog's "Owner fixed choices": no lifetime annotations; no GC; a Rust
compiler; non-Rust syntax with `() =>` lambdas; build speed and runtime speed as equal top priorities; budgets of 36
keywords, 25 intrinsics, 20 lang items and at most 30 view rules. **Central principle: declared at the boundary,
inferred inside.** Never fix a finding by inferring a boundary fact from a body.

## Protocol

1. **Verify before you amend.** Open every cited `file:line` yourself, because lines drift. If the review is wrong,
   say so with a counter-quote.
2. **Amend the design, not just the prose.** "Fixed" means the normative text decides the case (a rule row, a
   design section with IDs, a decision) and a worked example shows it. A caveat paragraph is not a fix for a
   blocker.
3. **Every counterexample becomes a corpus case.** Every Zaken code block in your files must start with a marker
   line:
   - `// corpus: accept`
   - `// corpus: reject ZKnnnn` (one or more comma-separated codes)
   - `// corpus: parse` (for fragments: parse only)

   Tag Zaken blocks ```` ```zaken ````. Tag every other block with its language: `go`, `rust`, `zig`, `c`, `buk`,
   `toml`, `text`, `json`. If you reject a finding, its program becomes an `accept` case with your reasoning in a
   comment.
4. **Respell arrays in your files (D-92, D-103).**
   - Every Zaken `[]T`, `[N]T`, `[K]change T`, `[*]T`, `[*:0]T`, `[4]u8{…}` and so on becomes the postfix form.
   - Foreign snippets (Go, Zig, Rust, Buk quotes) stay byte-identical.
   - If an inline-code foreign quote trips the checker, add a line `your-file-suffix: exact substring` to
     `tools/respell-allowlist.d/<writer>.txt`. That file is yours alone.
   - Semantics do not change.
5. **Decisions.** You have a D-ID range (in §17.5). Write new rows **only** to `.wave/decisions/<writer>.md`, as
   table rows `| D-nnn | Decision | Status | Verified at |`. Status is `decided`, or `owner ratification required`
   if a budget or owner choice is affected. Never edit `17-open-questions.md`; the coordinator merges. You may cite
   your new D-IDs in your files right away.
6. **Disposition matrix.** Write one row per backlog item you own to `.wave/matrix/<writer>.md`:
   `| ID | Disposition | Where changed | Evidence | Gate if deferred |`.
   - Dispositions: `Accepted-fixed`, `Accepted-modified`, `Rejected-with-evidence`, `Deferred-with-gate`.
   - A rejection quotes the refuting text.
   - A deferral names the milestone gate that will catch it.
   - New holes you find get `NEW-<writer>-n` rows, which you fix or disposition.
7. **Requests to other writers.** When a fix needs a change in a file you do not own, append it to
   `.wave/requests/<writer>.md`: the target file and section, the exact change, and why. Do not edit other writers'
   files; the coordinator routes requests. Until a request lands, write your own text so it is correct either way,
   or cite the request.
8. **IDs.** Define `INV-/REQ-/DEL-/FAIL-<PREFIX>-n` exactly once, in your own documents. Never reference an
   undefined ID. Keep requirements executable: a requirement that cannot fail gets rewritten as a gate or deleted.
9. **Self-check before you report.**
   - Run `python tools/zaken_check.py --quiet` from `zaken/proposal-002/`.
   - Your files must show no errors. The exceptions are links to documents another writer is creating
     (design/16-memory-control.md) and your own D-IDs that are not merged yet.
   - Run it with `--strict` to see marker and inline-spelling warnings for your files, and fix them.
10. **Budgets and honesty.**
    - No keyword, intrinsic or lang-item growth, and no view rule beyond 30, unless a D-row says "owner
      ratification required". Prefer deleting and simplifying.
    - Every performance number is labelled D (derived), E (estimated) or U (unanchored), and is a target, never a
      measurement.
    - No soundness claims. Name the milestone gate that produces the evidence.

## Working rules

- **Edit tools.** Use the Write and Edit tools. Never use shell heredocs to write files with backslashes. A hook
  reformats `.md` files after each write, so re-read (or grep) before an Edit.
- **Forbidden commands.** No `rm` or other deletes, no `git commit`, `git push` or `git stash`, no harness commands.
  The coordinator commits.
- **Medium-effort helpers.** You may launch read-only Explore or general-purpose helpers at medium effort to search
  the codebase. Do the design thinking yourself.
- **Style.** Match the documents: plain, normative English; IDs; tables; worked examples. Delete superseded text
  rather than layering caveats. Keep each file at most about 1,500 lines; split a design document only with a
  request.
- **Context budget.** Stop at roughly 550K tokens of context. Report what is done, what is partial, and the exact
  remaining items; the coordinator will continue it with a successor.

## Final message (at most about 1,200 words)

1. The items in your scope and the disposition of each (the matrix file holds the detail).
2. Your new D-IDs, with one line each.
3. The requests you filed, with their targets.
4. The self-check result (paste the summary lines).
5. Anything partial or not done.
6. Your three least-confident fixes.
