"""BORROW-FINAL-INTEGRATION-001: three-way merge of the census ledger during a member merge.

Run from the integration worktree root while `git merge` reports a conflict in
roadmap/assessments/borrow-baseline-001/census.json:

    python roadmap/assessments/borrow-final-integration-001/census-merge.py           # report
    python roadmap/assessments/borrow-final-integration-001/census-merge.py --apply   # write

It reads the three index stages (1 base, 2 ours = the integration branch, 3 theirs = the member)
and merges by identity, never by text:

- sourceFiles by path, cases, rows and evidenceAnchors by id; dict members by key; scalars as
  values. A side that left an entry as the base had it yields to the other side's change; an
  entry only one side added is kept (ours first, in our order, then theirs in theirs).
- A content pin (any key ending in `Sha256` or `sha256`) changed on both sides is taken from
  ours: the integrated re-pin (borrow-core-001/integration-census-repin.py, ruling BP-R77)
  re-derives every pin from the merged tree afterwards, so no merged pin is trusted.
- provisionalAccounting is derived: it is recomputed from the merged rows and cases with the
  rules BorrowBaselineLedgerTests checks (the soundness integration's census-integration.py
  step 4), never merged.
- Any other field changed differently on both sides (an adjudication, a disposition, a count)
  is a real conflict: it is printed, nothing is written, and the integration writer resolves
  it at its owner. Deleting an entry the other side changed is a real conflict too.
- `--take-theirs <row id>` (repeatable) resolves the real conflicts inside that one row by taking the
  member's value; each is printed as RESOLVED. The writer then records the row's adjudication with a
  recorded script (for example bp-r231-census.py), never by hand.

Idempotent on its own output; writes the same JSON shape the ledger uses (indent 2, UTF-8,
trailing newline).
"""
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
KEYS = {'sourceFiles': 'path', 'cases': 'id', 'rows': 'id', 'evidenceAnchors': 'id'}
apply = '--apply' in sys.argv[1:]
take_theirs = [sys.argv[i + 1] for i, arg in enumerate(sys.argv) if arg == '--take-theirs']
conflicts = []
resolved = []


def stage(n):
    text = subprocess.run(['git', 'show', f':{n}:{CENSUS}'], capture_output=True, check=True,
                          encoding='utf-8').stdout
    return json.loads(text)


def is_pin(key):
    return key.lower().endswith('sha256')


def merge_value(path, base, ours, theirs, pin=False):
    if ours == theirs:
        return ours
    if ours == base:
        return theirs
    if theirs == base:
        return ours
    if isinstance(ours, dict) and isinstance(theirs, dict):
        return merge_dict(path, base if isinstance(base, dict) else {}, ours, theirs)
    if pin:
        return ours
    if any(path.startswith(f'census.rows[{row}].') for row in take_theirs):
        resolved.append(path)
        return theirs
    conflicts.append((path, base, ours, theirs))
    return ours


MISSING = object()


def merge_dict(path, base, ours, theirs):
    out = {}
    for key in list(ours.keys()) + [k for k in theirs.keys() if k not in ours]:
        b, o, t = base.get(key, MISSING), ours.get(key, MISSING), theirs.get(key, MISSING)
        sub = f'{path}.{key}'
        if path == 'census' and key == 'provisionalAccounting':
            out[key] = o if o is not MISSING else t
            continue
        if key in KEYS and all(isinstance(v, list) for v in (o, t)):
            out[key] = merge_list(sub, KEYS[key], b if b is not MISSING else [], o, t)
            continue
        if o is MISSING or t is MISSING:
            present = t if o is MISSING else o
            if b is MISSING or b == present:
                if b is MISSING:
                    out[key] = present
                continue  # one side deleted an unchanged member
            conflicts.append((sub, b, None if o is MISSING else o, None if t is MISSING else t))
            out[key] = present
            continue
        out[key] = merge_value(sub, None if b is MISSING else b, o, t, is_pin(key))
    return out


def merge_list(path, ident, base, ours, theirs):
    index = lambda items: {item[ident]: item for item in items}
    b, o, t = index(base), index(ours), index(theirs)
    result = []
    for key in [item[ident] for item in ours] + [item[ident] for item in theirs if item[ident] not in o]:
        sub = f'{path}[{key}]'
        bo, oo, to = b.get(key), o.get(key), t.get(key)
        if oo is not None and to is not None:
            result.append(merge_dict(sub, bo or {}, oo, to))
        else:
            present = oo if oo is not None else to
            if bo is None:
                result.append(present)  # added by one side
            elif bo != present:
                conflicts.append((sub, 'deleted by one side', present, None))
                result.append(present)
            # else: deleted by one side, unchanged by the other: stays deleted
    return result


merged = merge_dict('census', stage(1), stage(2), stage(3))
accounting = merged['provisionalAccounting']
accounting['sourceRows'] = len(merged['rows'])
accounting['canonicalCases'] = len(merged['cases'])
open_rows = [row for row in merged['rows']
             if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for row in merged['rows'] if row['applicability']['state'] == 'non-census')
kinds = {}
for row in merged['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for row in merged['rows'] if row['partition'] == partition)
if conflicts:
    for path, base, ours, theirs in conflicts:
        print(f'CONFLICT {path}\n  base:   {json.dumps(base)[:300]}\n  ours:   {json.dumps(ours)[:300]}\n'
              f'  theirs: {json.dumps(theirs)[:300]}')
    print(f'{len(conflicts)} real conflict(s); nothing written')
    sys.exit(1)
for path in resolved:
    print(f'RESOLVED {path} (theirs, --take-theirs)')
print('census merges by identity with no real conflict'
      + ('; written' if apply else ' (report only; --apply writes)'))
if apply:
    with open(CENSUS, 'w', encoding='utf-8', newline='') as handle:
        handle.write(json.dumps(merged, indent=2, ensure_ascii=False) + '\n')
