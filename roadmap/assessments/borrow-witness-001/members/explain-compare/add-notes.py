# BP-R128: adds the `#explain-borrow` note to the three re-captured perf-parity goldens, after
# their existing `#` notes (idempotent; the capture keeps notes). Run from the worktree root.
import json
NOTE = ('EXPLAIN-BORROW-QUERY-001 (BP-R128): the conflict half of these rows hashes the build\'s '
        'SemanticGeneric rejections with their work (MirAdmission.semanticGenericRejectionsWithWork, '
        'explain borrow\'s one producer) instead of the deleted borrowConflictsWithWork re-solve; '
        're-captured by roadmap/assessments/borrow-witness-001/members/explain-compare/capture.ps1 '
        'after the per-case comparison in that folder (0 admission moves). Admission halves unchanged.')
for name in ['t3-7', 't4-11d', 't4-5']:
    path = f'tests/fixtures/perf-parity/{name}.json'
    raw = open(path, encoding='utf-8').read()
    data = json.loads(raw)
    if '#explain-borrow' in data:
        continue
    out, placed = {}, False
    items = list(data.items())
    last_note = max([i for i, (k, _) in enumerate(items) if k.startswith('#')], default=-1)
    if last_note < 0:
        out['#explain-borrow'] = NOTE
    for i, (k, v) in enumerate(items):
        out[k] = v
        if i == last_note:
            out['#explain-borrow'] = NOTE
    open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(out, indent=2, ensure_ascii=False) + '\n')
    print('noted', path)
