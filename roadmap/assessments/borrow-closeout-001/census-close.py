"""BORROW-CLOSEOUT-001 CENSUS-TRIAGE: close the census rows whose defect no longer reproduces (BP-R168).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/census-close.py

Input: roadmap/assessments/borrow-closeout-001/triage.json (the executed classification of every applicable
row: class, the executed cases and the observed outcome, written from the oracle-build matrix snapshot,
the ordinary native runs and the test-method TRX named in evidence/README.md).

For each row classified FIXED, following the member closure convention (TOTAL-MIR, RELATIONS, PLACES):
- the executed cases become caseRefs (new case entries take identity and header from the ledger's own
  projection owner, `tools/borrow-matrix.ps1 census`);
- the mechanism becomes REPAIR (a row already NEW keeps NEW) with the observed outcome and the evidence
  path in its reason, trigger `BORROW-CLOSEOUT-001 CENSUS-TRIAGE`;
- openGaps become the one gap `current-execution-in-ledger`, plus every gap the ledger keeps by rule
  (`missing-pin:*` of an absent historical pin, `variant:*` of a required variant without a case);
- status stays `open` (an `adjudicated` row needs a ledger observation anchor, recorded at S3).
Rows of any other class are not touched. The provisional accounting is recomputed. Idempotent.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
TRIAGE = 'roadmap/assessments/borrow-closeout-001/triage.json'
TRIGGER = 'BORROW-CLOSEOUT-001 CENSUS-TRIAGE'

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
with open(TRIAGE, encoding='utf-8') as handle:
    triage = json.load(handle)
evidence = triage['evidence']
rows = {row['id']: row for row in census['rows']}
case_ids = {case['id'] for case in census['cases']}
report = []

fixed = [entry for entry in triage['rows'] if entry['class'] == 'FIXED']

# A census-pinned path must be selected by a ledger affinity rule (BorrowBaselineLedgerTests); a new case
# outside every rule is cited in the reason only, never pinned.
import re
with open('development/test-affinity.json', encoding='utf-8') as handle:
    affinity = json.load(handle)
LEDGER_PATTERNS = [rule['pattern'] for rule in affinity['rules']
                   if 'Category=BorrowBaselineLedger' in (rule.get('filters') or [])]


def selectable(path):
    return any(re.search(pattern, path) for pattern in LEDGER_PATTERNS)


# New case entries for executed files the census does not list yet.
wanted = sorted({path for entry in fixed for path in entry['cases']
                 if path not in case_ids and os.path.isfile(path)
                 and not path.startswith('tests/borrow-matrix/') and selectable(path)})  # matrix membership is the ledger's own re-derivation
if wanted:
    os.makedirs('.buk/census', exist_ok=True)
    with open('.buk/census/closeout-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(wanted, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths .buk/census/closeout-paths.json '
                    '-Output .buk/census/closeout-projection.json'], check=True, capture_output=True)
    with open('.buk/census/closeout-projection.json', encoding='utf-8-sig') as handle:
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

for entry in fixed:
    row = rows[entry['id']]
    twins = {twin['caseId'] for twin in row['unsafeTwinRefs']}
    for path in entry['cases']:
        if path in case_ids and path not in row['caseRefs'] and path not in twins:
            row['caseRefs'].append(path)
    verdict = 'NEW' if row['mechanism']['verdict'] == 'NEW' else 'REPAIR'
    reason = ('Executed on the final integration tree ' + evidence['tree'] + ' (commit ' + evidence['commit'] + '): '
              + entry['observed'] + ' Evidence: ' + entry['evidence'] + '.')
    previous = row['mechanism'].get('reason', '')
    if previous and verdict == row['mechanism']['verdict'] and not previous.startswith('Executed on the final'):
        reason += ' Earlier reason: ' + previous
    elif previous.startswith('Executed on the final') and ' Earlier reason: ' in previous:
        reason += ' Earlier reason: ' + previous.split(' Earlier reason: ', 1)[1]
    row['mechanism'] = {'verdict': verdict, 'reason': reason, 'trigger': TRIGGER,
                        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    kept = [gap for gap in row['openGaps'] if gap.startswith('missing-pin:')]
    variants = ['variant:' + variant['id'] for variant in row.get('requiredVariants', []) if not variant['caseRefs']]
    row['openGaps'] = ['current-execution-in-ledger'] + kept + [gap for gap in variants if gap not in kept]
    report.append('closed ' + entry['id'])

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
print(len(fixed), 'FIXED rows applied')
