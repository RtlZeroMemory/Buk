"""CLOSEOUT-TRUST rev-final-s3 fix round census edits (BORROW-CLOSEOUT-001, BP-R244; BP-R77).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/members/trust-census-r2.py <base> <evidence>

1. Re-pins the sha256 of every census sourceFiles entry and test-method case whose file this branch
   changed since <base>; a test-method file must differ from <base> by pure insertion. Never touches an
   observation or a compiler, assembly or driver identity.
2. rev-final-s3 F7: the reason of verifier-gap/allocator-role-relabel cited CLOSEOUT-TRUST TRX that do not
   contain its MirVerifierTests method (they ran the BKI201 TrustBoundaryTests method). That citation is
   replaced by <evidence> (the TRX of this fix round, which run the method and the three F5 cells); the
   integrated-tree citation (BP-R221) is kept. Idempotent.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base, evidence = sys.argv[1], sys.argv[2]
GAP = 'verifier-gap/allocator-role-relabel'
MISCITED = ("passed in Production and under BUK_VERIFY=shadow-assert (TrustBoundaryTests 'an exported cleanup of a "
            "type MustDrop by its fields imports and runs' on CLOSEOUT-TRUST 47a684c62 "
            "(F:/Buk-worktrees/borrow-closeout-trust-001/.buk/test-results/48fa26e5e5674d029239f5e543f74ff3/ "
            "Production, a3579fe02d8946a2bfa02f3bfa683189/ shadow-assert)).")
F5 = ('a parameter role relabelled in either direction, in a template or an application, is refused by the '
      'authority seal')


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
        assert pure_insertion(case['path']), case['id']
        case['sourceSha256'] = case['inputSha256'] = sha(case['path'])
        report.append('method ' + case['id'])

for row in census['rows']:
    if row['id'] != GAP:
        continue
    reason = row['mechanism']['reason']
    if MISCITED in reason:
        row['mechanism']['reason'] = reason.replace(
            MISCITED,
            'passed in Production and under BUK_VERIFY=shadow-assert, with the sibling cells "' + F5 + '" '
            '(an Ordinary parameter relabelled StorageDestination, a template parameter, an application after '
            'instantiation: each MIR063) (rev-final-s3 F5, F7; ' + evidence + ').')
        report.append('row ' + GAP)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
