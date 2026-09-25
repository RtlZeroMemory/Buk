# ASYNC-WAITABLES-001: D: real waiters, channels and timers

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-SCOPES-001; STD-SYS-001; STD-PLATFORM-001; STD-TIME-001; Std.Sync native mutex/condition/atomic evidence qualified in STD-PLATFORM-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Shared bounded waiter machinery for runtime Mutex/Semaphore/Signal/Channel, retained signal cohorts and one settled-deadline heap node per task.

## Scope and owners

FIFO grant/claim, cancel before/after commit, poison, channel payload disposition, signal cohort pool/cursor, shielding and minimum unsettled deadlines. Declares and implements the grant-kind `Semaphore.BeginAcquire` and `ManualResetSignal.BeginWait`, with one retained source settlement gate for each claim/grant record (machinery section 6).

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Full/empty channel over arbitrarily many turns without extra frames; FIFO no bypass; permit handoff cancellation; MustDrop payload counts; Set/Reset delayed waiters, concurrent setters, last-waiter free while broadcaster paused; sole ungranted waiter cancels, its cohort is reused by another signal, then Set/register on the original signal; Select retargets a linked signal/semaphore/channel waiter while the source publishes; a grant is one source-gate transition, so an operation handed to another task, a Direct Abandon (returning the permit in the same transition) and Select classification all see Granted or ungranted, never a half-delivered unit; clock ties, shielded expiry once, timer removal before frame reuse.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

### Follow-up self-review acceptance cases

Implement the explicit WithDeadline surface and always-suspending Shield,
including already-due committed Direct actions, already-cancelled Shield
entry, mandatory FrameBudget exit, nested shield masks, first
reason retention, root Cancelled mapping, inherited child deadlines and wrong
domain rejection. A due timer does not choose timeout before an already-granted
permit/message scan. Unclaimed Select losers retain their source link and FIFO
position; Abandon still disposes owned inputs. Keep signal cohort membership
rights through observation/withdrawal.

## Std use and adoption list

Delete recursive retries/poll loops and duplicate runtime mutex algorithms. Reuse temporal and Sync owners; preserve DeadlineOutcome and SendUntil ownership.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
