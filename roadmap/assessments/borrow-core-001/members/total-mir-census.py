"""TOTAL-MIR census re-pin and adjudications (BP-R77).

Run from the worktree root: python roadmap/assessments/borrow-core-001/members/total-mir-census.py <base>
Re-pins the sha256 of every census sourceFiles entry and test-method case whose file this branch
changed since <base> (a test-method file must differ by pure insertion unless its case is one this
member re-adjudicates), never touching an observation or a compiler, assembly or driver identity.
Then applies the adjudications of the rows TOTAL-MIR's fixes close.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]
READJUDICATED = set()


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def pure_insertion(path):
    diff = subprocess.run(['git', 'diff', '-U0', base, '--', path], capture_output=True, text=True, check=True).stdout
    return all(line.split(' ')[1].endswith(',0') for line in diff.splitlines() if line.startswith('@@'))


changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True,
                             check=True).stdout.split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        assert case['id'] in READJUDICATED or pure_insertion(case['path']), case['id']
        case['sourceSha256'] = case['inputSha256'] = sha(case['path'])
        report.append('method ' + case['id'])

rows = {row['id']: row for row in census['rows']}

N9 = 'soundness/era1-n9-list-token-for-take'
row = rows[N9]
row['mechanism'] = {
    'verdict': 'REPAIR',
    'reason': 'Fixed by BORROW-CORE-001 TOTAL-MIR (N9-1): BorrowViewDefinitions.ofBody records each container element '
              'store (List.AddReserved, SmallList Add and Set) as a definition of the receiver place\'s element places, '
              'and the view walk (BorrowIssue.valueViews) continues from a List or SmallList IntoIter into its source, '
              'so the token moved out by `for x in take xs` views what the stored token views. n9 is SEM202 at the inner '
              'block (12:5) and never builds; the valid twin runs 42 natively and under poison-quarantine-v1. Corpus: '
              'fail/view-write-landing/{list-token-for-take,list-token-iterator-next,smalllist-token-add-for-take,'
              'smalllist-token-set-for-take}-set-outlived (each accepted with native exit 1 on ffe430cce) and the run '
              'valid twins. Pinned by tests/Buk.Tests/BorrowBaselineLedgerTests.fs#soundness integration census probes '
              'retain today\'s outcome (SEM202).',
    'trigger': 'BORROW-CORE-001 TOTAL-MIR',
    'stdImpact': 'none'}
row['openGaps'] = ['current-execution-in-ledger']
report.append('adjudicated ' + N9)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
