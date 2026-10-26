@AGENTS.md
@CONTEXT.md

# Claude Code notes for Buk

- **Skills.**
  - `.claude/skills/buk-slice` runs the slice lifecycle.
  - `.claude/skills/buk-review` produces tiered review reports.
  - `.claude/skills/buk-corpus` writes corpus tests.
  - `.claude/skills/buk-debug` triages compiler failures.
  - `.claude/skills/buk-stdlib` covers Std source work; it mirrors
    `.agents/skills/buk-stdlib`.
- **Reviewers.** Use the `buk-reviewer` subagent (`.claude/agents/buk-reviewer.md`)
  for independent reviews. Give each reviewer a distinct surface, the frozen
  candidate identity (`pwsh ./tools/buk.ps1 identity`) and the changed paths.
  Reviewers never edit tracked files. Record their real model in the report.
- **Review tiers (RT1).** A/B need one final reviewer, without mandatory
  preliminary review. C needs three distinct reviewers and distinct attestation
  `surface` fields. Use the computed floor; coordinators may raise it.
- **Model.** Development and reviews run on Opus 5.5 at medium effort (decision W5).
- **Parallel work.** One slice per worktree (`pwsh ./tools/buk.ps1 slice-start`).
  Subagents may explore and review in parallel; only the slice writer edits
  tracked files and runs harness commands that mutate state.
- **Orchestration.** Coordinators follow
  [development/orchestration.md](development/orchestration.md). Its default for
  interdependent PRs is one integration branch, ending in one final review, one
  S3 and one landing. Claude Code mechanics:
  - Run writers and reviewers as background subagents. Writers report through
    SendMessage events (`QUESTION`, `BLOCKED`, `IMPLEMENTED`, `READY`,
    `ROTATED`).
  - Continue a writer, or recheck with the same reviewer, by resuming it with
    SendMessage. Its context is kept. Keep a registry of the current writer per
    worktree, and never message a retired writer: that resumes it.
  - Measure each subagent's context from the usage records in its transcript.
    Rotate it at about 650k tokens, never past about 750k, with a lean handoff
    for the successor.
  - Save reviewer reports verbatim from their final messages under the slice's
    ignored `.buk/reviews/<id>/`.
  - With owner approval, a critical-path writer may run at a higher effort
    through its own agent definition. Reviewers stay at medium.
- **Shell.** Windows host. The harness is PowerShell 7 (`pwsh`). Bash (Git Bash)
  is fine for read-only inspection.
- **Long commands.** A full suite takes about 37–38 compute-minutes at full
  power (measured; the corpus runs in sixteen parallel shards, the
  borrow-matrix sample in four), and S3 the same plus its locked rebuild.
  Run them in the background without `DOTNET_PROCESSOR_COUNT=1` and without
  any external processor cap, and continue other work. Don't poll. S3 order:
  `grants`, then `validate` (which performs the one locked full rebuild).
- **Commits.** End commit messages with the attribution line required by the
  session. Never force-push `main` or anyone else's branch; after rebasing your
  own `slice/<id>` branch, update its remote copy with
  `git push --force-with-lease` (the command `land` prints). Never skip hooks.
