"""BORROW-CLOSEOUT-001 CLOSEOUT-B: census re-pin and the rows CLOSEOUT-B closes or records (BP-R77, BP-R168).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/closeout-b-census.py <base>

<base> is the FINAL-INT head CLOSEOUT-B merged last; every census-pinned file this branch changed since it is
re-pinned (source files and test-method cases; file-case pins are the integration re-pin's,
borrow-core-001/integration-census-repin.py). Idempotent: rows that exist are updated, rows another branch has
not added yet are created, so the script runs again unchanged on the integrated tree.

Closure convention (CLOSEOUT-A's): the executed cases become caseRefs (new case entries take identity and header
from the ledger's own projection owner, `tools/borrow-matrix.ps1 census`); unsafe twins become unsafeTwinRefs;
the mechanism keeps REPAIR or NEW with the observed outcome and the evidence path, trigger
`BORROW-CLOSEOUT-001 CLOSEOUT-B`; openGaps become `current-execution-in-ledger` plus the gaps the ledger keeps by
rule; status stays `open` (`adjudicated` needs the S3 observation anchor).
"""
import hashlib
import json
import os
import re
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EVIDENCE = 'roadmap/assessments/borrow-closeout-001/closeout-b-evidence.md'
TRIGGER = 'BORROW-CLOSEOUT-001 CLOSEOUT-B'
base = sys.argv[1]

R = 'tests/corpus/run/borrow-closeout/'
F = 'tests/corpus/fail/borrow-closeout/'
P = 'roadmap/assessments/borrow-closeout-001/probes/'
C = 'roadmap/assessments/borrow-core-001/probes/'

# id -> (cases, unsafe twins, observed outcome)
CLOSED = {
    'soundness/template-open-item-backing-production': (
        [R + 'open-element-template-storage.buk', R + 'collect-storage-claims.buk'],
        [F + 'open-element-template-scratch-escape.buk', F + 'collect-scratch-claims-escape.buk',
         P + 'p17-scratch-shared-retain-collect-wrong-code.buk', P + 'p17-scratch-shared-retain-collect-count-wrong-code.buk'],
        'BP-R196 (b): a template whose result owns elements of an open type (`List[I.Item]`, MirFacts.'
        'ownsOpenTemplateType) is inferred with values of its open types carrying what an application substitutes '
        '(MirRelationInference.inferFrom openSource), so Std.Kernel.CollectIntoList states backed_by(result, '
        'iterator, storage); a call retention of a Change source joins as backing only (CRS1, as BorrowIssue.'
        'retentionKeeps reads it). A user Collect-like template over a scratch-backed iterator was accepted wrong '
        'code with the rule off (native 42, oracle build 125) and is the located SEM351 in Production and '
        'shadow-assert; Std Collect over scratch claims is SEM351; the p17u/p17w and both p17 wrong-code probes are '
        'SEM351 in both modes; the storage twins run 42 natively and in an oracle build in both modes.'),
    'false-rejection/shared-retain-read-as-receiver-backed': (
        [R + 'shared-retain-claim-past-receiver.buk', P + 'shared-retain-receiver-backing-sem351.buk'],
        [F + 'shared-retain-claim-scratch-escape.buk'],
        'a retained Shared claim returned past its receiver local runs 42 natively and in an oracle build in both '
        'verification modes on FINAL-INT 6765b2112 and on CLOSEOUT-B (SEM351 on main 6560eba58): a no-view result '
        'backed by a local source keeps the backing the source carries, not a loan of its place (BorrowIssue.'
        'resultSourceBacking, v11). The scratch-backed twin stays SEM351.'),
}


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
case_ids = {case['id'] for case in census['cases']}
report = []

changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True, check=True).stdout.split())
for source in census['sourceFiles']:
    if source['path'] in changed and os.path.isfile(source['path']) and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        case['inputSha256'] = case['sourceSha256'] = sha(case['path'])
        report.append('test-method ' + case['id'])

with open('development/test-affinity.json', encoding='utf-8') as handle:
    affinity = json.load(handle)
patterns = [rule['pattern'] for rule in affinity['rules'] if 'Category=BorrowBaselineLedger' in (rule.get('filters') or [])]
wanted = sorted({path for cases, twins, _ in CLOSED.values() for path in cases + twins
                 if path not in case_ids and os.path.exists(path) and any(re.search(p, path) for p in patterns)})
if wanted:
    os.makedirs('.buk/census', exist_ok=True)
    with open('.buk/census/closeout-b-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(wanted, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths .buk/census/closeout-b-paths.json '
                    '-Output .buk/census/closeout-b-projection.json'], check=True, capture_output=True)
    with open('.buk/census/closeout-b-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in wanted:
        entry = projected[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        kind = 'file' if os.path.isfile(path) else entry['kind']
        census['cases'].append({'id': path, 'kind': kind, 'path': path, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'],
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                       + ' -Output .buk/borrow-baseline-001/replay',
                                'route': 'source', 'execution': None})
        case_ids.add(path)
        report.append('case ' + path)

for key, (cases, twins, observed) in CLOSED.items():
    if key not in rows:
        report.append('absent row ' + key)
        continue
    row = rows[key]
    for path in cases:
        if path in case_ids and path not in row['caseRefs']:
            row['caseRefs'].append(path)
    # A case the row already lists is no twin of itself (the ledger's self-twin rule).
    row['unsafeTwinRefs'] = [twin for twin in row['unsafeTwinRefs'] if twin['caseId'] not in row['caseRefs']]
    known = {twin['caseId'] for twin in row['unsafeTwinRefs']}
    for twin in row['unsafeTwinRefs']:
        if twin['caseId'] in twins:
            twin['mechanism'] = row['owner']
    for path in twins:
        if path in case_ids and path not in known and path not in row['caseRefs']:
            row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': row['owner'],
                                          'distinction': 'the unsafe twin of the row repair; stays rejected',
                                          'reviewed': False})
    for variant in row.get('requiredVariants', []):
        if not variant['caseRefs']:
            variant['caseRefs'] = [path for path in cases if path in case_ids]
            if variant['caseRefs']:
                variant['status'] = 'covered'
    verdict = 'NEW' if row['mechanism']['verdict'] == 'NEW' else 'REPAIR'
    reason = 'Executed by CLOSEOUT-B: ' + observed + ' Evidence: ' + EVIDENCE + '.'
    previous = row['mechanism'].get('reason', '')
    if previous and not previous.startswith('Executed by CLOSEOUT-B'):
        reason += ' Earlier reason: ' + previous
    elif ' Earlier reason: ' in previous:
        reason += ' Earlier reason: ' + previous.split(' Earlier reason: ', 1)[1]
    row['mechanism'] = {'verdict': verdict, 'reason': reason, 'trigger': TRIGGER,
                        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    kept = [gap for gap in row['openGaps'] if gap.startswith('missing-pin:')]
    variants = ['variant:' + variant['id'] for variant in row.get('requiredVariants', []) if not variant['caseRefs']]
    row['openGaps'] = ['current-execution-in-ledger'] + kept + [gap for gap in variants if gap not in kept]
    report.append('closed ' + key)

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
print('\n'.join(report) if report else 'no change')
