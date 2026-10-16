"""REPAIRS member census update (BORROW-PRECISION-001 T4.2; rulings BP-R77, BP-R133, BP-R137, BP-R141, BP-R148).

Run from the worktree root:
    python roadmap/assessments/borrow-precision-001/members/repairs-census.py ffe430cce

1. Re-pins every census sourceFiles hash and every case pin whose file changed since the base, via the
   borrow-matrix census projection (`tools/borrow-matrix.ps1 census`), never by hand. A drifted file must
   be in `git diff --name-only <base>`; an observation of an old input moves to historicalObservations.
2. Adjudicates the rows this member owns (R1 rr15b/rr15d, R2 g10b2 in-block, R3 BP-R22 plus-chain,
   R4 generic-slot-return disagreement) and adds the carried residual of R4's neighbour.
Rows stay `open` until the member review (gap `member-review-pending`). Idempotent.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-precision-001/members/repairs.md'
TRIGGER = 'BORROW-PRECISION-001 REPAIRS (BORROW-PRECISION-REPAIRS-001)'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []

# 1. Re-pin.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed:
        current = sha(case['path'])
        if case['sourceSha256'] != current or case['inputSha256'] != current:
            case['sourceSha256'] = case['inputSha256'] = current
            report.append('method ' + case['id'])

library_changed = any(path.startswith('lib/') for path in changed)
projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (library_changed or case['path'] in changed
                                                                or any(path.startswith(case['path'].rstrip('/') + '/')
                                                                       for path in changed))})
os.makedirs('.buk/repairs-census', exist_ok=True)
with open('.buk/repairs-census/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
projected = {}
if projected_paths:
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                    + ' -CensusPaths .buk/repairs-census/census-paths.json'
                    + ' -Output .buk/repairs-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/repairs-census/census-projection.json', encoding='utf-8-sig') as handle:
        projection = json.load(handle)
    projected = {case['id']: case for case in projection['cases']}
    if census['libraryInputSha256'] != projection['libraryInputSha256']:
        assert library_changed, 'unexplained library identity drift'
        census['libraryInputSha256'] = projection['libraryInputSha256']
        report.append('library identity')
for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations']
                         if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')

# 2. Adjudications.
rows = {row['id']: row for row in census['rows']}


def adjudicate(key, verdict, reason, refs=None, twins=None, impact='none'):
    row = rows[key]
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {'verdict': verdict, 'reason': reason + ' Record: ' + RECORD + '. Earlier reason: ' + earlier,
                        'trigger': TRIGGER, 'stdImpact': impact}
    row['openGaps'] = ['member-review-pending']
    row['owner'] = TRIGGER
    row['partition'] = 'programme-owned'
    for ref in refs or []:
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    for twin in twins or []:
        if all(existing['caseId'] != twin['caseId'] for existing in row['unsafeTwinRefs']):
            row['unsafeTwinRefs'].append(twin)
    report.append('adjudicated ' + key)


def rows_for(tail):
    return [key for key in rows if key.endswith(tail) and key.split('/', 1)[0] in
            ('live-matrix-mark', 'qualification-residual', 'qualification-historical')]


RG = 'tests/corpus/run/borrow-fix-g2b2/'
FG = 'tests/corpus/fail/borrow-fix-g2b2/'
R1 = ("R1 (RR-15, REPAIR inside today's associated-relation contract): MirSummaryScheduler.copyForwarded reads a "
      'Change input whose template type is a bare type parameter, reached only through bounds whose exact '
      'conformances lend nothing exclusively at their associated relations, as a shared item source; the '
      'materialized body is checked against that reading. rr15b and rr15d run 42 natively and in an oracle '
      'build, in Production and shadow-assert, and source-free (BorrowRelationNativeTests).')
for tail in ['g2b2/rr15b-generic-iterator-pull.buk', 'g2b2/rr15d-generic-iterator-first-item.buk']:
    name = tail.split('/')[1]
    for key in rows_for(tail):
        adjudicate(key, 'REPAIR', R1, refs=[RG + name],
                   twins=[{'caseId': FG + 'rr15b-change-cursor-while-item.buk', 'mechanism': 'R1',
                           'distinction': 'the cursor changed while the shared item is live (SEM202)', 'reviewed': False},
                          {'caseId': FG + 'rr15d-write-before-read.buk', 'mechanism': 'R1',
                           'distinction': 'the array the item views written before the read (SEM202)', 'reviewed': False}],
                   impact='generic iterator adapters over borrowed items (Pull, FirstItem) are accepted')

RB = 'tests/corpus/run/borrow-fix-g10b2/'
FB = 'tests/corpus/fail/borrow-fix-g10b2/'
R2 = ('R2 reclassified (BP-R148): a correct rejection, not a false one. `out = Mk()` can panic while `out` holds '
      "the List retained from the scratch region; Panic is a controlled cleanup exit, so the caller's cleanup "
      'drops it through the freed scratch allocator (storesLocalAllocation reaches only that Panic exit). The '
      'matrix verdict is now reject SEM351; the panic-free forms (in-block-nopanic-valid, read-before-valid) run '
      '42 natively and in an oracle build on ffe430cce already; one-branch and loop twins stay SEM351. No '
      'compiler change.')
for key in rows_for('g10b2/g10b2-overwritten-in-block-valid.buk'):
    adjudicate(key, 'unresolved', R2,
               refs=[RB + 'g10b2-overwritten-in-block-nopanic-valid.buk', RB + 'g10b2-overwritten-read-before-valid.buk'],
               twins=[{'caseId': FB + 'g10b2-overwritten-one-branch-escapes.buk', 'mechanism': 'R2',
                       'distinction': 'overwrite on one branch only (SEM351)', 'reviewed': False},
                      {'caseId': FB + 'g10b2-overwritten-in-loop-escapes.buk', 'mechanism': 'R2',
                       'distinction': 'overwrite in a possibly-skipped loop (SEM351)', 'reviewed': False}])

RP = 'tests/corpus/run/borrow-precision/'
FP = 'tests/corpus/fail/borrow-precision/'
R3_KEY = 'integration-observation/BP-R22/plus-chain-view-recursion-SEM351'
R3_REASON = os.environ.get('REPAIRS_R3_REASON', '')
if R3_REASON:
    adjudicate(R3_KEY, 'REPAIR', R3_REASON)

R4 = ('R4 (BP-R137, REPAIR inside today\'s contract): BorrowExports.scanLocalBacking read a BackedBy source whose '
      'argument lends nothing (an owner moved into the call, `P(take l, a)`) as callee-local storage; that backing '
      'travels with the moved value and the scratch exits check it. g4-direct-wrap and g1 run 42 natively and in '
      'an oracle build in both modes (g1 passes shadow-assert after the EXITS T2.12b merge).')
R4_KEY = 'internal/generic-slot-return-instantiated-disagreement'
if R4_KEY in rows:
    adjudicate(R4_KEY, 'REPAIR', R4, refs=[RP + 'r4-slot-described-take-transfer-scratch-use.buk',
                                           RP + 'r4-direct-wrap-take-transfer-beside-view.buk'],
               twins=[{'caseId': FP + 'r4-direct-wrap-result-views-take-parameter.buk', 'mechanism': 'R4',
                       'distinction': "the result views Wrap's Take parameter (SEM351)", 'reviewed': False}])
else:
    report.append('absent on this branch: ' + R4_KEY + ' (RELATIONS adds it; R4 evidence is in ' + RECORD + ')')

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
