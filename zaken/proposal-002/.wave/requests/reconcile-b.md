# Requests from writer `reconcile-b`

| ID | To | Target file and section | Exact change | Why |
| --- | --- | --- | --- | --- |
| RB-1 | compiler | design/05-mir.md §4.1, `LocalKind::SelfParam` comment (05:336) | "destructured: `take self` method declared on Self's type" → "destructured: `take self` method declared on Self's type in Self's own module (D-117)" | 07 §7.1.4 now marks it only for the own module |
| RB-2 | coordinator | 02-philosophy.md budget row (RQ-std-39) | Use "142" → "139 operation selectors" if RQ-std-39 lands | D-320 publishes I23 at 48 |
| RB-3 | coordinator | tools/zaken_check.py (RQ-std-38) | The recount should expect 139 intrinsic selectors | D-320 |
| RB-4 | coordinator | 17-open-questions.md §17.5 | Merge D-320, D-321 from `.wave/decisions/reconcile-b.md`; D-320 refines D-221's I23 figure (51 E → 48) and total (142 → 139) | D-102 |
