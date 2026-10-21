"""BORROW-PRECISION-JOINS-001 (JOINS-W4): rr29 census adjudication (rulings BP-R221, BP-R250; by script).

Run from the JOINS worktree root:

    python roadmap/assessments/borrow-precision-001/members/joins-rr29-census.py

The rr29 row (a template Look of an unbounded T before a Change of the same place) is an oracle
correction: owner-ratified BA12 (2026-09-28) supersedes BA9(14) and withdraws PP-16, so the template
is checked at the template and SEM125 without any instance is the contract. No compiler change; the
SEM125 note keeps the `requires T: Copy` hint (CopyLookParameter). The probe's header now expects
reject SEM125; the corpus pins are the Copy-bound neighbour and the concrete i32 twin (run 42) and the
instantiated unbounded template (SEM125 at the template's call). It also re-pins the edited probe and adds
the three corpus pins as census cases, both through the borrow-matrix census projection (never by hand).
Idempotent; changes only this row, those cases and the case count.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
KEY = 'qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr29-template-look-before-change.buk'
TRIGGER = 'BORROW-PRECISION-JOINS-001 BP-R250'
PINS = ['tests/corpus/run/borrow-joins/template-look-before-change-copy-bound.buk',
        'tests/corpus/run/borrow-joins/template-look-before-change-concrete-i32.buk']
TWIN = 'tests/corpus/fail/borrow-joins/template-look-before-change-instantiated.buk'

PROBE = 'roadmap/assessments/borrow-re-review-2026-09-probes/rr29-template-look-before-change.buk'
OWNER = 'BORROW-PRECISION-JOINS-001 (BA12 template checking / ArgumentAuthority)'

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

paths = [PROBE] + PINS + [TWIN]
os.makedirs('.buk/rr29-census', exist_ok=True)
with open('.buk/rr29-census/paths.json', 'w', encoding='utf-8') as handle:
    json.dump(paths, handle)
subprocess.run(['pwsh', '-NoProfile', '-Command',
                'pwsh ./tools/borrow-matrix.ps1 census -Path ' + paths[0]
                + ' -CensusPaths .buk/rr29-census/paths.json -Output .buk/rr29-census/projection.json'],
               check=True, capture_output=True)
with open('.buk/rr29-census/projection.json', encoding='utf-8-sig') as handle:
    fresh = {case['id']: case for case in json.load(handle)['cases']}
cases = {case['id']: case for case in census['cases']}
for path in paths:
    if path in cases:
        case = cases[path]
        if any(case[field] != fresh[path][field] for field in ['inputSha256', 'sourceSha256', 'header']):
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[path][field]
            print('re-pinned ' + path)
    else:
        census['cases'].append({
            'id': path, 'kind': fresh[path]['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': fresh[path]['inputSha256'], 'sourceSha256': fresh[path]['sourceSha256'],
            'header': fresh[path]['header'],
            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                   + os.path.basename(path)[:-4][:30] + '"',
            'route': 'source', 'execution': None})
        print('new case ' + path)
census['provisionalAccounting']['canonicalCases'] = len(census['cases'])
row = next(row for row in census['rows'] if row['id'] == KEY)
if row['mechanism']['trigger'] != TRIGGER:
    previous = row['mechanism']['reason']
    row['mechanism'] = {
        'verdict': 'REPAIR',
        'reason': ('BP-R250 (BP-R221 condition): an oracle correction, a correct rejection by contract. BA12 '
                   '(owner-ratified 2026-09-28) supersedes BA9(14) and withdraws PP-16: an unbounded template must '
                   'satisfy the argument rule before any instance exists, so rr29 is SEM125 at the template. The '
                   'repair is the reclassification: the probe header expects reject SEM125; no compiler change; '
                   'the SEM125 note keeps the `requires T: Copy` hint. The Copy-bound neighbour and the concrete i32 '
                   'twin run 42; the instantiated unbounded template is SEM125 at the template\'s call. '
                   'Executed at JOINS-W4 (Production and BUK_VERIFY=shadow-assert). Earlier reason: ' + previous),
        'trigger': TRIGGER,
        'stdImpact': 'none'}
    row['contractArgument'] = {
        'path': 'language/generics-interfaces.md',
        'section': 'Bounds (BA12)',
        'text': 'BA12 supersedes historical BA9(14): an unbounded template must satisfy borrowing and authority rules before any instance exists.',
        'argument': ('Deferring the Look to instances would put post-instantiation borrow errors in a consumer\'s '
                     'code, which BA12 rules out; the rejection is the stated contract, not a false rejection.')}
    for pin in PINS:
        if pin not in row['caseRefs']:
            row['caseRefs'].append(pin)
    if not any(twin['caseId'] == TWIN for twin in row['unsafeTwinRefs']):
        row['unsafeTwinRefs'].append({'caseId': TWIN, 'mechanism': OWNER,
                                      'distinction': 'the unbounded template instantiated with i32 is still SEM125 at the template', 'reviewed': False})
    row['partition'] = 'programme-owned'
    row['owner'] = OWNER
    row['openGaps'] = ['current-execution-in-ledger']
    print('closed ' + KEY)
else:
    print('unchanged')

counts = census['provisionalAccounting']['partitionCounts']
for partition in counts:
    counts[partition] = sum(1 for each in census['rows'] if each['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
