"""RESIDUALS member census update (BORROW-PRECISION-001; rulings BP-R77, BP-R94, BP-R101, BP-R117).

Run from the worktree root:
    python roadmap/assessments/borrow-precision-001/members/residuals-census.py ffe430cce

1. Renames the CB1 census keys to CRS1 in one place (decision CRS1, BP-R101): row ids, source keys,
   census references, owners, gaps and texts (historical source records keep their wording).
2. Moves the case pins of the cells CRS1 flips from fail/ to run/ (observations on the old input move
   to historicalObservations through the re-pin below).
3. Re-pins every census sourceFiles hash and every case pin whose file changed since the base, via
   the borrow-matrix census projection (`tools/borrow-matrix.ps1 census`), never by hand. A drifted
   file must be in `git diff --name-only <base>`.
4. Adjudicates the rows this member's tasks own (CRS1 rows, v11). contractRepair (with the member
   review evidence) is added after the member review.
5. Recomputes the accounting counters.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-precision-001/members/residuals.md'
TRIGGER = 'BORROW-PRECISION-001 RESIDUALS (Sprint 4), decision CRS1'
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


# 1. CB1 -> CRS1, everywhere but the historical source records.
def rename_text(value):
    if isinstance(value, str):
        return value.replace('owner-decision-CB1', 'decision-CRS1').replace('CB1', 'CRS1')
    if isinstance(value, list):
        return [rename_text(item) for item in value]
    if isinstance(value, dict):
        return {key: (item if key == 'sourceRecord' else rename_text(item)) for key, item in value.items()}
    return value


for index, row in enumerate(census['rows']):
    renamed = rename_text(row)
    if renamed != row:
        census['rows'][index] = renamed
        report.append('renamed ' + row['id'] + (' -> ' + renamed['id'] if renamed['id'] != row['id'] else ''))
rows = {row['id']: row for row in census['rows']}
cases = {case['id']: case for case in census['cases']}

# 2. Moved pins.
MS = 'tests/corpus/fail/memory-safety/'
RS = 'tests/corpus/run/memory-safety/'
MOVED = {
    MS + 'g10b-collect-shared-claim-change-helper.buk': RS + 'g10b-collect-shared-claim-valid.buk',
    MS + 'g10b-loop-shared-claim-change-helper.buk': RS + 'g10b-loop-shared-claim-valid.buk',
    MS + 'g3c-default-collect-claim-change-helper.buk': RS + 'g3c-default-collect-fail-path-closes.buk',
    MS + 'claim-change-to-change-store.buk': RS + 'claim-change-to-change-store-valid.buk',
    MS + 'collect-claim-retaining-resources-discharge.buk': RS + 'collect-claim-retaining-resources-discharge.buk',
    'tests/corpus/fail/relations/confref-collect-forwarded-item-field-change-helper.buk':
        'tests/corpus/run/relations/confref-collect-forwarded-item-field.buk'}


def rename(value):
    return MOVED.get(value, value)


for old, new in MOVED.items():
    case = cases.get(old)
    if case is None:
        continue
    case['id'] = case['path'] = new
    case['reproductionCommand'] = case['reproductionCommand'].replace(
        old.rsplit('/', 1)[1][:-4], new.rsplit('/', 1)[1][:-4])
    cases[new] = cases.pop(old)
    report.append('moved case ' + old + ' -> ' + new)
for row in census['rows']:
    row['caseRefs'] = [rename(ref) for ref in row['caseRefs']]
    for twin in row['unsafeTwinRefs']:
        twin['caseId'] = rename(twin['caseId'])
    for variant in row.get('requiredVariants', []):
        variant['caseRefs'] = [rename(ref) for ref in variant['caseRefs']]
    for observation in row['observations'] + row.get('historicalObservations', []):
        observation['caseId'] = rename(observation['caseId'])

# 3a. Source files.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

# 3b. Test-method cases keep their method identity; a changed file is re-pinned.
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed:
        current = sha(case['path'])
        if case['sourceSha256'] != current or case['inputSha256'] != current:
            case['sourceSha256'] = case['inputSha256'] = current
            report.append('method ' + case['id'])

# 3c. File and package cases through the borrow-matrix census projection.
renamed_new = set(MOVED.values())
projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (case['path'] in changed or case['path'] in renamed_new
                                                                or any(path.startswith(case['path'].rstrip('/') + '/')
                                                                       for path in changed))})
os.makedirs('.buk/residuals-census', exist_ok=True)
with open('.buk/residuals-census/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
if projected_paths:
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                    + ' -CensusPaths .buk/residuals-census/census-paths.json'
                    + ' -Output .buk/residuals-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/residuals-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
else:
    projected = {}
for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations'] if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')


# 4. Adjudications.
def adjudicate(key, verdict, reason, flipped, gaps, owner=None, partition=None, refs=None, twins=None, impact='none'):
    row = rows[key]
    text = reason + ' Flipped pins: ' + (', '.join(flipped) if flipped else 'none') + '. Record: ' + RECORD + '.'
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {'verdict': verdict, 'reason': text + ' Earlier reason: ' + earlier,
                        'trigger': TRIGGER, 'stdImpact': impact}
    row['openGaps'] = gaps
    if owner is not None:
        row['owner'] = owner
    if partition is not None:
        row['partition'] = partition
    for ref in refs or []:
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    for twin in twins or []:
        if all(existing['caseId'] != twin['caseId'] for existing in row['unsafeTwinRefs']):
            row['unsafeTwinRefs'].append(twin)
    report.append('adjudicated ' + key)


FM = 'tests/corpus/fail/memory-safety/'
CRS1_REASON = (
    'Decision CRS1 (ratified, BP-R101; NEW at the contract level, REPAIR-sized in code): a Change input that is '
    'not a write token is a retention source for its allocation backing only (BoundarySignature.isRetentionSource, '
    'RetainedDependencies.AllocationBacking at the caller, BorrowForwarding.retainedBacking in the callee, '
    'MirRelationInference inferring it), and Std.Kernel Iterator.Collect states [backed_by(result, storage, self)]. '
    'The flipped pins run 42 (g3c 41: one item discharged on the failure path) natively and under '
    'poison-quarantine-v1, in both verification modes; the unsafe twins (c1, c3, the change-shared, closure, '
    'callable, generic, Box, interface and async-carrier variants) stay SEM351 where the scratch-backed value '
    'leaves its region in the caller; the importer refuses a Change-source backed_by naming a write token, the '
    'target or a path (BKI223, ProjectionHostileTests).')
for key in ['residual/CRS1/g10b-collect-shared-claim-change-helper', 'residual/CRS1/g10b-loop-shared-claim-change-helper',
            'residual/CRS1/g3c-default-collect-claim-change-helper',
            'residual/CRS1/confref-collect-forwarded-item-field-change-helper',
            'residual/CRS1/claim-change-to-change-store']:
    adjudicate(key, 'NEW', CRS1_REASON, [ref for ref in rows[key]['caseRefs'] if '/run/' in ref],
               ['contract-repair-review-pending'], owner=TRIGGER, partition='programme-owned',
               twins=[{'caseId': FM + 'crs1-collect-async-carrier-scratch.buk', 'mechanism': 'decision CRS1',
                       'distinction': 'async carrier: the iterator held across an await, the Shared in a scratch '
                                      'region, the collected List returned out of it (SEM351 at the region exit)',
                       'reviewed': False}],
               refs=[RS + 'crs1-collect-async-carrier-valid.buk'],
               impact='Collect over claim-retaining iterators is accepted again')

adjudicate('precision/v11-call-result-backing-loan', 'REPAIR',
           "v11 (CRS1's required narrowing, inside today's contract): the caller-side backing loan of a non-transfer "
           'BackedBy result source that holds no view is the backing the source carries (each carrier loan, and a '
           'backing loan of each parameter its allocation backing recovers to), not a loan of the source place '
           '(BorrowIssue, sourceBacking). Held until EXITS T2.12b is merged (BP-R101, BP-R111): the Take-transfer '
           'reading relies on the export check that T2.12b repairs.',
           [RS + 'v11-call-result-backing-valid.buk'],
           ['held-until-T2.12b-merge-base', 'contract-repair-review-pending'],
           refs=[RS + 'v11-call-result-backing-valid.buk'],
           twins=[{'caseId': FM + 'v11-call-result-backing-scratch.buk', 'mechanism': 'v11',
                   'distinction': "the caller's outer List keeps a result backed by a scratch-backed Shared past "
                                  'the region (SEM329)', 'reviewed': False}])

# 5. Accounting.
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
print('\n'.join(report))
