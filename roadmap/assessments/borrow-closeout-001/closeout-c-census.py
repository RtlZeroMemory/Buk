"""BORROW-CLOSEOUT-001 CLOSEOUT-C: close the token-residual census rows its fixes close (BP-R167, BP-R173).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/closeout-c-census.py

For each row in ROWS (the executed evidence is named in its `observed` text; the runs are listed in
closeout-c-record.md):
- the pinned cases the fix moved (a sound fail pin now a run case) are renamed in the census case list,
  their identity and header re-projected by the ledger's own owner (`tools/borrow-matrix.ps1 census`);
- new case files (twins, unsafe pins) become case entries the same way;
- caseRefs and unsafeTwinRefs name the current paths;
- the mechanism keeps its verdict (NEW) with the executed outcome and evidence as its reason, trigger
  `BORROW-CLOSEOUT-001 CLOSEOUT-C`;
- openGaps become `current-execution-in-ledger` (status stays `open`: an `adjudicated` row needs a
  ledger observation anchor, recorded at S3, the census-close convention).
The provisional accounting is recomputed. Idempotent.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
TRIGGER = 'BORROW-CLOSEOUT-001 CLOSEOUT-C'
FAIL = 'tests/corpus/fail/memory-safety/'
RUN = 'tests/corpus/run/memory-safety/'

# Old case path -> new case path (sound fail pins that now run).
MOVED = {
    FAIL + 'scratch-claim-container-token-allocator-unstored.buk': RUN + 'scratch-claim-container-token-allocator-unstored-valid.buk',
    FAIL + 'scratch-claim-container-token-look-unstored.buk': RUN + 'scratch-claim-container-token-look-unstored-valid.buk',
    FAIL + 'scratch-claim-container-token-referent-unstored.buk': RUN + 'scratch-claim-container-token-referent-unstored-valid.buk',
    FAIL + 'scratch-claim-container-token-buffer-unstored.buk': RUN + 'scratch-claim-container-token-buffer-unstored-valid.buk',
}

ROWS = {
    'residual/token-allocator-or-look-claim-retained': {
        'twins': [
            (FAIL + 'scratch-claim-container-token-copy-written.buk',
             'the callee writes its token through a let copy (SEM329)'),
            (FAIL + 'scratch-claim-container-token-forwarded-written.buk',
             'the callee forwards its token by Look to a writer (SEM329)'),
        ],
        'observed': 'q4, q5 and r4 run 42 natively and in a poison-quarantine oracle build, in source-path '
                    'and published-artifact library modes (tests/borrow-matrix/closeout-c sf pairs); the '
                    'caller keeps nothing in the referent of a token its callee cannot write (the applied '
                    'access summary has no Change of it). Unsafe twins u4b, u5b, u1 and the copy and '
                    'forwarded writers stay SEM329.',
    },
    'residual/token-referent-buffer-backing': {
        'twins': [],
        'observed': 'r3b runs 42 natively and in a poison-quarantine oracle build, both library modes: '
                    'Peek2 never writes a, so a keeps nothing. A callee that moves contents into a still '
                    'keeps the whole referent backing (BP-R82); u1 stays SEM329.',
    },
}

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

# Rename moved cases, then project every new path.
for case in census['cases']:
    if case['id'] in MOVED:
        report.append('moved ' + case['id'])
        case['id'] = case['path'] = MOVED[case['id']]
case_ids = {case['id'] for case in census['cases']}
wanted = sorted(set(MOVED.values()) | {path for row in ROWS.values() for path, _ in row['twins']})
for path in wanted:
    assert os.path.isfile(path), path
os.makedirs('.buk/census', exist_ok=True)
with open('.buk/census/closeout-c-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(wanted, handle)
subprocess.run(['pwsh', '-NoProfile', '-Command',
                f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths .buk/census/closeout-c-paths.json '
                '-Output .buk/census/closeout-c-projection.json'], check=True, capture_output=True)
with open('.buk/census/closeout-c-projection.json', encoding='utf-8-sig') as handle:
    projected = {case['id']: case for case in json.load(handle)['cases']}
for path in wanted:
    entry = projected[path]
    assert not entry['header']['problems'], (path, entry['header']['problems'])
    fields = {'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'], 'header': entry['header']}
    existing = [case for case in census['cases'] if case['id'] == path]
    if existing:
        existing[0].update(fields)
    else:
        census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained', **fields,
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                       + ' -Output .buk/borrow-baseline-001/replay',
                                'route': 'source', 'execution': None})
        report.append('case ' + path)

for row in census['rows']:
    row['caseRefs'] = [MOVED.get(ref, ref) for ref in row['caseRefs']]

for row_id, spec in ROWS.items():
    row = rows[row_id]
    known = {twin['caseId'] for twin in row['unsafeTwinRefs']}
    for path, distinction in spec['twins']:
        if path not in known:
            row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': row['owner'], 'distinction': distinction,
                                          'reviewed': False})
    previous = row['mechanism'].get('reason', '')
    if ' Earlier reason: ' in previous and previous.startswith('Executed by CLOSEOUT-C'):
        previous = previous.split(' Earlier reason: ', 1)[1]
    row['mechanism'] = {'verdict': row['mechanism']['verdict'],
                        'reason': 'Executed by CLOSEOUT-C (closeout-c-record.md): ' + spec['observed']
                                  + ' Earlier reason: ' + previous,
                        'trigger': TRIGGER, 'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    row['openGaps'] = ['current-execution-in-ledger']
    report.append('closed ' + row_id)

accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [row for row in census['rows'] if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
