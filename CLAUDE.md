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
- **Shell.** Windows host. The harness is PowerShell 7 (`pwsh`). Bash (Git Bash)
  is fine for read-only inspection.
- **Long commands.** A full suite takes about 25–30 min (12 xUnit threads;
  the corpus runs in sixteen parallel shards) and S3 a little longer; run them in
  the background and continue other work. Don't poll.
- **Commits.** End commit messages with the attribution line required by the
  session. Never force-push `main` or anyone else's branch; after rebasing your
  own `slice/<id>` branch, update its remote copy with
  `git push --force-with-lease` (the command `land` prints). Never skip hooks.
