# LINK-RECEIPT-LINUX-001: completed-link receipts for Linux link plans

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (link plan verification and store receipts; the harness computes the floor from the changed paths) |
| Depends on | PERF-PRODUCTS-001 landed |
| Unblocks | the Linux no-op (an unchanged Linux build still relinks) |
| Decisions | XR1, LK1b (decided); ruling R17 of PERF-PRODUCTS-001 |
| Profile | stdlib-core |
| Status | queued (follow-up carried by PERF-PRODUCTS-001, ruling R17; stub) |

## Goal

An unchanged Linux build skips the linker as an unchanged Windows build does.
PERF-PRODUCTS-001 T2.5 applies the completed-link receipt (XR1) only to closed
link plans (`LinkPlan.closed`): every file the linker reads is an explicit,
leased plan input. Only the msvc plan with `/nodefaultlib` is closed today.
The Linux clang driver also reads implicit inputs that no plan verification or
lease observes: `ld`, the crt objects, libc and its linker scripts, and driver
variables such as `LIBRARY_PATH`, `COMPILER_PATH` and `GCC_EXEC_PREFIX`. So
Linux always relinks
([incremental compilation](../../compiler/incremental-compilation.md),
[sprint record](../assessments/perf-products-001/README.md)).

## Options to price first

1. Link with an explicit closed plan: invoke `ld` (or `ld.lld`) directly with
   every crt object, library and script named and leased, and remove the
   driver's implicit search. One verified plan, like the msvc route.
2. Lease the driver's implicit inputs: ask the driver for its resolved command
   (`-###`), lease every file it names and bind the driver variables in the
   receipt key. This keeps two sources of truth (driver and plan), so the
   recommendation is option 1 unless pricing shows a blocker.

## Acceptance

- `LinkPlan.closed` holds for the Linux plan. An unchanged Linux bsum build is
  served by its receipt in the Linux lane, and a changed implicit input
  (replaced crt object, libc script or driver variable) relinks.
- The executable bytes equal a fresh link.
- The Linux lane's failures equal the base set.

## Out of scope

The receipt itself (T2.5) and the Windows plan.
