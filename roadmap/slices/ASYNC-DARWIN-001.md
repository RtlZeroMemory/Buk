# ASYNC-DARWIN-001: Darwin target admission and kqueue (gated)

| Field | Value |
| --- | --- |
| Lane | M |
| Sprint | not one of the eight; hardware-gated companion of Sprints 6–7 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-WORKERS-001; ASYNC-PROTOCOL-001 (model P8, extended below); a Darwin hardware lane for each claimed architecture; the Darwin target-admission milestone below |
| Unblocks | Darwin claims in STD-RUNTIME-001 |
| Decisions | AT1, AT7; SB6, SB8, SB11, SB15 |
| Profile | advanced-concurrency plus the Darwin lane (cases carry `Platform=darwin`) |
| Status | queued; blocked until a Darwin hardware lane exists |

## Goal

Darwin arm64 and x86_64 as separately evidenced targets:
- EV_CLEAR kqueue socket readiness;
- EVFILT_USER doorbells;
- event-batch retirement;
- `mach_absolute_time` deadlines;
- the explicit Blocking file provider;
- native operations as Select inputs.

Darwin x86_64 and arm64 each need their own executed lane and receipt.

## Entry criteria

- Sprint 5 has landed, and Sprint 1 model P8 is clear.
- A Darwin lane exists for the claimed architecture.

Without hardware the target stays unadmitted, and the other platforms publish
their own claims.

## Milestones and technical design ([machinery §12, §15](../../std/runtime-machinery.md#15-macos-and-native-thread))

1. **M1. Target admission**, per triple. Compiler and Sys owners keep these
   contracts, and this slice coordinates their changes:
   - target identity and data layout;
   - SDK and linker discovery;
   - Mach-O executables and source-free native linking;
   - exact kevent, pthread and mach-time ABI declarations;
   - calling conventions;
   - safe Panic and C-callback boundaries;
   - native Thread and clock smoke tests.
2. **M2. kqueue backend.**
   - First, the P8 model is extended with kqueue association through
     `EV_RECEIPT`: first-filter success with second-filter failure, uncertain
     installation, Close during association and a stale copied event, with one
     mutation per rule. Native backend code starts only when the extension is
     clear.
   - Association adds the read and write filters in one change list with
     `EV_RECEIPT`, one receipt slot per change and a zero timeout.
   - A first-filter success with a second-filter failure, or an uncertain
     installation, is tracked as installed or possibly installed and deleted on
     the event home before reuse.
   - EOF and errors are normalized independently, and EOF follows the bytes
     before it.
   - The doorbell is `EVFILT_USER`.
   - Copied events are retired before reuse.
3. **M3. Select inputs and shutdown**, as in Sprints 6–7.

## Acceptance

1. Each claimed triple passes its target-admission milestone with exact layout
   and linking.
2. Partial-read edges, EOF with buffered bytes, a stale batch, a cancel followed
   by close, interrupted waits and clock rounding behave as specified.
3. A partial or uncertain filter installation is retired, never reused early.
4. Scoped Thread borrows, joins and ThreadLocal cleanup run on the exact thread.
5. Native Select inputs are lossless, and shutdown restores the starting counts.
6. Source-free consumers pass. Each architecture has its own receipt.
7. Close during association retires every installed or possibly installed
   filter before the registration is reused.
8. Native alias rules hold, and every returned buffer carries its initialized
   extent and exact or unknown progress.
9. The extended P8 model is clear, and the mutation of each association rule is
   detected.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | NAT | target-admission smoke tests per triple | pass | Darwin arm64, x86_64 |
| T2 | NAT | readiness, EOF, stale batch, interrupted waits, clock | as specified | Darwin |
| T3 | FI | partial or uncertain filter installation | retired before reuse | Darwin |
| T4 | NAT | Thread borrows, joins and ThreadLocal cleanup | as specified | Darwin |
| T5 | NAT | Select inputs and shutdown counts | as specified | Darwin |
| T6 | SF | source-free consumer | parity | Darwin |
| T7 | FI | Close during association | filters retired before reuse | Darwin |
| T8 | NAT | native aliases; returned buffers with progress | as specified | Darwin |
| T9 | MOD | P8 with kqueue `EV_RECEIPT` association | invariants hold | Windows, Linux |
| T10 | MUT | one mutation per association rule | counterexample found and replayed | Windows, Linux |

## Review surfaces

1. Target admission and ABI.
2. The kqueue protocol and retirement.
3. Evidence per architecture.

## Greenfield

Adds the Darwin targets and the kqueue provider. No "not Windows means Linux"
branch, no guessed `pthread_t` and no Dispatch fallback.

## Evidence

Darwin rows advance only from receipts of their own lanes.

## Exit and stop conditions

- **Landable boundaries.** After M1 (target admission, per triple). M2 and M3
  complete the slice.
- A missing toolchain or hardware lane blocks only that triple. It is recorded
  explicitly and does not hold back other platforms.
