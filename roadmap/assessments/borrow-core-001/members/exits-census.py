"""EXITS census re-pin and adjudication (BORROW-CORE-001 T2.8-T2.11; rulings BP-R77, BP-R94).

Run from the worktree root: python roadmap/assessments/borrow-core-001/members/exits-census.py ffe430cce
1. Re-pins the sha256 of every census sourceFiles entry, and the inputSha256/sourceSha256 of every
   test-method case, whose file this branch changed since <base>. A test-method file is re-pinned only
   when its diff is pure insertion, so every existing method body is byte-identical (printed as the
   method-body identity). No observation and no compiler, assembly or driver identity is written.
2. Records the T2.10 cannot-target proof on claim/C20/place-cleanup-summary: the reason, the
   contract argument and the pins; the affirmative-pipeline-facts gap is closed by the executed MIR
   pin. The row stays open for the integration's executed observation (current-execution).
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


def pure_insertion(path):
    hunks = [line for line in git('diff', '-U0', base, '--', path).splitlines() if line.startswith('@@')]
    return all(hunk.split(' ')[1].endswith(',0') for hunk in hunks)


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

for case in census['cases']:
    path = case.get('path')
    if case.get('kind') != 'test-method' or path not in changed:
        continue
    assert pure_insertion(path), 'not a pure insertion: ' + path
    digest = sha(path)
    if case['inputSha256'] != digest or case['sourceSha256'] != digest:
        case['inputSha256'] = digest
        case['sourceSha256'] = digest
        report.append('case %s (method body identical: pure insertion in %s)' % (case['id'], path))

PROOF = (
    'Cannot-target proof (BORROW-CORE-001 T2.10, EXITS). Place cleanups have one producer, the canonical '
    'rollback origins of a suspending invoke (MirTransforms): the place a retiring Take pass of that invoke '
    'moves, which is a MoveAccess in the body and an AccessTake in the summary, so every loan of it conflicts '
    'at the invoke; effects through views the moved value carries are authorized by the loans it carries. A '
    'Look parameter place cannot be moved (SEM207) and a Change parameter moved out at a suspension is '
    'rejected (GC4, SEM207), so no place cleanup is rooted in a Look or Change parameter. A structured child '
    'cannot be live at a cancel edge: Std.Thread Scope bodies are non-suspending callables (lib/Std.Thread '
    'Scope signature). Pinned by BorrowBaselineProductionTests "cancellation place cleanups target only places '
    'their invoke moves" and tests/corpus/*/borrow-core-exits/c20-*. No witness exists, so no planned '
    'cancellation points are grafted. Earlier reason: Pre-rejected CE5 does not settle non-thunk place-cleanup '
    'summary production reach.')

for row in census['rows']:
    if row['id'] != 'claim/C20/place-cleanup-summary':
        continue
    if row['mechanism']['reason'] != PROOF:
        row['mechanism']['reason'] = PROOF
        row['mechanism']['trigger'] = 'BORROW-CORE-001 T2.10'
        row['mechanism']['stdImpact'] = 'none'
        row['contractArgument'] = {
            'path': 'compiler/borrow-solver.md',
            'section': 'Cancellation place cleanups (C20)',
            'text': 'Place cleanups target only places their own invoke moves with a retiring Take pass; no '
                    'Look or Change parameter place, and no place a live structured child holds.'}
        row['openGaps'] = [gap for gap in row['openGaps']
                           if gap != 'solver-promoted-pin-and-affirmative-pipeline-facts']
        report.append('adjudicated reason ' + row['id'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')

print('\n'.join(report) if report else 'no change')
