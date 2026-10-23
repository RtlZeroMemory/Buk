"""BORROW-CLOSEOUT-002 (CO-INT setup): assign the four C11 internal-error rows to member C11, by script.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/c11-census.py

Decision CLOSEOUT-NEXT3 (owner, 23 October 2026) makes BORROW-CLOSEOUT-002 member C11 the owner of the four
pre-existing, fail-closed internal errors the programme found outside its own code (BP-R257 (c)). Each row moves
from the `unassigned` partition to `programme-owned` (a REPAIR row cannot be a residual), its owner names C11 and
its absorbed stub, and its trigger records the decision. Status, gaps, cases and observations are unchanged: the
rows stay open until C11's executed anchors close them. The provisional accounting is recomputed as the
integration census scripts do. Reads and writes the committed LF bytes; idempotent.
"""
import json

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
DECISION = 'CLOSEOUT-NEXT3 (owner, 23 October 2026): BORROW-CLOSEOUT-002 member C11'
ROWS = {
    'internal-error/binder-parallel-replay-duplicate-type':
        'BORROW-CLOSEOUT-002 C11 (BINDER-PARALLEL-REPLAY-001)',
    'internal-error/closure-env-associated-constraint-HIR023':
        'BORROW-CLOSEOUT-002 C11 (CLOSURE-ENV-CONSTRAINTS-001)',
    'internal-error/opaque-mutview-take-store-MIR056':
        'BORROW-CLOSEOUT-002 C11 (OPAQUE-VIEW-TAKE-STORE-001)',
    'internal-error/gi02-match-move-out-of-look-MIR032':
        'BORROW-CLOSEOUT-002 C11 (MATCH-BORROWED-MOVE-OUT-001)',
}

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []

found = set()
for row in census['rows']:
    owner = ROWS.get(row['id'])
    if owner is None:
        continue
    found.add(row['id'])
    if row['censusKind'] != 'internal-error' or row['mechanism']['verdict'] != 'REPAIR':
        raise SystemExit('unexpected row shape ' + row['id'])
    changed = False
    if row['partition'] != 'programme-owned':
        row['partition'] = 'programme-owned'
        changed = True
    if row['owner'] != owner:
        row['owner'] = owner
        changed = True
    trigger = row['mechanism']['trigger']
    if DECISION not in trigger:
        row['mechanism']['trigger'] = trigger + '; ' + DECISION
        changed = True
    if changed:
        report.append('assigned ' + row['id'] + ' -> ' + owner)

missing = sorted(set(ROWS) - found)
if missing:
    raise SystemExit('missing rows: ' + ', '.join(missing))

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
