# BORROW-DIAG-REPORT-SPANS-001: Borrow reports name the retaining token and the conflicting call

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B (diagnostics) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | BP-R211 (derived-write join), BP-R233 (fail-exit checks), BP-R221 (diagnostic-quality rows carried) |
| Status | queued (follow-up stub; diagnostic-quality residuals of BORROW-PRECISION-001 and BORROW-WITNESS-001) |

## Problems

- Since BP-R211 joins element backing through a derived write token at the escaping return, the
  SEM351 report on `scratch-claim-container-token-claim-call` no longer carries the note that the
  value is retained through write token `slot` at the `Move` call. Verdict, code and primary
  location are unchanged (SEM351 at 77:5); the related spans now name only the scratch region and
  the function. `BorrowDiagnosticTests` pins the reduced report.
- `tests/corpus/fail/memory-safety/g4b2b3-fail-change-param-aggregate.buk` reports its SEM202 at
  the whole `Main` declaration (13:1) instead of at the conflicting call `W(e.Span)` on that line.
  Census row `diagnostic/g4b2b3-fail-change-param-aggregate-unlocated`.

## Verdict

REPAIR in the witness owner: the derived-write join records the token and the call that carried
the retention, and a conflict found at a fail-exit check is located at the operation it reads. No
verdict changes, so the rows are diagnostic quality and are carried (BP-R221).

## Acceptance

Both reports regain the token, call and operation spans in both verification modes; DTO and CLI
JSON stay identical; the diagnostic snapshot moves only on the named reports.
