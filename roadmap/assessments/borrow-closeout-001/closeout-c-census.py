"""BORROW-CLOSEOUT-001 CLOSEOUT-C: close the token-residual census rows its fixes close (BP-R167, BP-R173).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/closeout-c-census.py

For each row in ROWS (the executed evidence is named in its `observed` text; the runs are listed in
closeout-c-record.md):
- the pinned cases the fix moved (a sound fail pin now a run case) are renamed in the census case list,
  their identity and header re-projected by the ledger's own owner (`tools/borrow-matrix.ps1 census`);
- new case files (twins, unsafe pins) become case entries the same way, and every census case file this
  branch edited since its base is re-pinned (BP-R77);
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
    'tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk':
        'tests/corpus/run/control/fallible-take-mutable-alias-aggregate-token-valid.buk',
}
for name in ['aggregate-outer', 'aggregate-self-field-outer', 'aggregate-two-tokens-outer', 'tuple-self-field-outer',
             'tuple-self-field-forward-outer', 'aggregate-claim-sibling-token-outer', 'aggregate-claim-token-input-outer',
             'aggregate-claim-span-input-outer', 'held-token-claim-source-outer', 'aggregate-token-allocator-outer']:
    MOVED[FAIL + 'scratch-claim-container-token-' + name + '.buk'] = RUN + 'scratch-claim-container-token-' + name + '-valid.buk'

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
    'residual/token-inside-aggregate-callee-store': {
        'twins': [],
        'observed': 'i3, j1, j2, x11, x8, n1, n3, n4, n5, z6 and the JOIN Keep3 shape run 42 natively and in a '
                    'poison-quarantine oracle build: the caller retains into the referent of every write token a '
                    'Take argument holds at a plain field path (its other inputs, the other parts of the holder and '
                    'the referent backing of every held token), and the callee admits such a store, or a source read '
                    'through such a token, as through a top-level token when the body never rebinds the path '
                    '(BorrowForwarding.retainedHeldToken). Every unsafe twin stays rejected (SEM329 or SEM351 at '
                    'the caller). Open (NEW, dated 2026-10-17, BP-R194): z1, z2 and z4, a token inside the referent '
                    'of another token (BP-R92). All three reach the outer token through a span over a fixed-array '
                    'element; a sound caller retention must name the tokens that element holds at the call, which '
                    'depends on every write into that storage through any of its aliases (span element writes, '
                    'Set or Replace through other tokens, Change passes), and the view-origin facts name only local '
                    'initializers and field stores. That flow-sensitive alias-write fact is a new mechanism, so the '
                    'callee keeps the BP-R92 fail-closed rule; unsafe twins z1, z2 and z4 stay pinned.',
        'gaps': ['nested-token-referent-retention'],
    },
}

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

# The main miscompile CLOSEOUT-C found and fixed (BP-R196): a sibling part of a Take aggregate stored
# through the token the aggregate holds. Its row is added once, from the template of a soundness row.
HOLDER_ROW = 'soundness/held-token-sibling-part-store'
HOLDER_CASES = [FAIL + 'scratch-claim-container-token-held-sibling-span.buk',
                FAIL + 'scratch-claim-container-token-held-sibling-span-local.buk',
                FAIL + 'scratch-claim-container-token-held-sibling-closure.buk',
                RUN + 'scratch-claim-container-token-held-sibling-span-read-valid.buk',
                RUN + 'scratch-claim-container-token-held-sibling-closure-valid.buk',
                RUN + 'scratch-claim-container-token-held-scalar-field-valid.buk']
if not any(row['id'] == HOLDER_ROW for row in census['rows']):
    template = next(row for row in census['rows'] if row['id'] == 'soundness/slot-described-result-undescribed-take-path')
    row = json.loads(json.dumps(template))
    row.update({'id': HOLDER_ROW, 'sourceKey': HOLDER_ROW, 'caseRefs': HOLDER_CASES, 'unsafeTwinRefs': [],
                'contractArgument': None, 'owner': 'BORROW-CLOSEOUT-001 CLOSEOUT-C', 'observations': [],
                'historicalPins': [], 'status': 'open', 'openGaps': ['current-execution-in-ledger']})
    row['sourceRecord'] = {'sourceKey': HOLDER_ROW,
                           'sourcePath': 'roadmap/assessments/borrow-closeout-001/closeout-c-record.md',
                           'historicalDescription': 'CLOSEOUT-C: accepted wrong code on main 6383be76b (BP-R196).',
                           'historicalTree': None, 'historicalDiagnosticIds': []}
    row['mechanism'] = {'verdict': 'REPAIR', 'trigger': TRIGGER, 'stdImpact': 'none',
                        'reason': 'A view or callable in a sibling part of a Take aggregate, stored through the write '
                                  'token the aggregate holds, was never checked (the callee skipped every source rooted '
                                  'at the target parameter): main 6383be76b accepts a span of a scratch list stored into '
                                  'the outer array (oracle build: exit 0xDDDDDDDE) and a span of a block-local array. '
                                  'BorrowForwarding.ownStoreRoot makes the other parts of the holder ordinary inputs: '
                                  'SEM351 at the callee; valid twins run 42 natively and in an oracle build.'}
    row['sourceInspection'] = dict(row['sourceInspection'], baseCommit='a8c896787')
    census['rows'].append(row)
rows = {row['id']: row for row in census['rows']}
report = []

# Rename moved cases, then project every new path.
for case in census['cases']:
    if case['id'] in MOVED:
        report.append('moved ' + case['id'])
        case['id'] = case['path'] = MOVED[case['id']]
case_ids = {case['id'] for case in census['cases']}
# Every census case file this branch edited is re-pinned too (BP-R77: by the ledger's projection owner).
BASE = 'a8c896787'
edited = subprocess.run(['git', 'diff', '--name-only', BASE, '--', 'tests'], check=True, capture_output=True,
                        text=True).stdout.split()
wanted = sorted(set(MOVED.values()) | set(HOLDER_CASES) | {path for row in ROWS.values() for path, _ in row['twins']}
                | {path for path in edited if path in case_ids and os.path.isfile(path)})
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
    row['openGaps'] = spec.get('gaps', ['current-execution-in-ledger'])
    report.append('closed ' + row_id)

accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [row for row in census['rows'] if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for row in census['rows'] if row['applicability']['state'] == 'non-census')
kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
