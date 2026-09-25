# ASYNC-WINDOWS-001: F: Windows IOCP vertical

| Field | Value |
| --- | --- |
| Lane | M (Era 3; compiler owners coordinated for A0/A1/B) |
| Minimum review tier | C |
| Depends on | ASYNC-WORKERS-001 |
| Decisions | AT1; existing SB6/SB8/SB11/SB15 |
| Profile | advanced-concurrency (add exact target/provider lanes before support claims) |
| Status | queued; accepted design, implementation not started by the design freeze |

## Goal

Windows socket and explicit file/stdio adapters with stable request cores, IOCP publication and registration retirement.

## Scope and owners

Packet/issuing/control rights, zero-byte stream readiness, completion writes/accept/connect/datagrams, offloaded overlapped file submission and transactional pool admission.

The unique contract is [runtime machinery](../../std/runtime-machinery.md),
with [Runtime](../../std/runtime-async.md), [async execution](../../language/async-execution.md),
[Foundation](../../std/foundation-api.md), [MIR](../../compiler/mir.md) and
[projection](../../compiler/projection-interface.md) as relevant canonical owners.
[The plan](../async-threading-machinery-proposal-plan.md) fixes sequencing.

## Acceptance and tests

Immediate success plus packet exactly once; pending; no-packet failure; packet-before-return; CancelIoEx success/not-found versus original completion; stale handle/batch; probe errors once; partial read/write; empty/truncated UDP; pool full returns buffer; borrowed frame versus owned op drain; source-free/native x64 and each newly claimed triple.

Apply the machinery section-18 matrix: positive, negative, boundary, race,
cleanup and source-free evidence. Record exact tests/targets and remaining
limitations. Models require A0 mutation sensitivity; native execution cannot
be replaced by compilation. Do not advance ledgers from design text.

## Std use and adoption list

Use Sys.Windows ABI and safe Platform handles; no ambient error reconstruction or completion suppression. Add exact API submit-result tables to maintained tests.

## Publication

One writer, one production owner per mechanism, required tier-C independent
reviews and matching S3 receipt through buk.ps1. Update the language/Std ledgers,
architecture and primitive inventory only for facts this slice implements and
tests. An upstream compiler prerequisite is repaired at its owner before the
dependent Std export, never bypassed with an intrinsic or verifier exception.
