"""BORROW-CORE-001 integration: three-way JSON merge of the census for one member merge.

    python roadmap/assessments/borrow-core-001/integration-census-merge.py <member-commit>

Run while `git merge` stops on roadmap/assessments/borrow-baseline-001/census.json. It merges
base (the merge base of HEAD and the member), ours (HEAD) and theirs (the member) as JSON, not
as text: objects key by key; arrays of objects by `id` (or `path`) (a member's new entries keep
their position after their predecessor in the member's file); other values take the side that
changed. When both sides changed one value differently, a content-hash pin takes HEAD's value
(every pin is re-derived afterwards by integration-census-repin.py, BP-R77), and a
provisional-accounting count takes both deltas (the ledger test re-derives it); any other
disagreement stops the script (a member's deletion of an entry HEAD changed only in its pins
is taken) with its JSON path and writes nothing. Members' rows and
adjudications are therefore kept exactly.
"""
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
HASH_KEYS = {'sha256', 'sourceSha256', 'inputSha256', 'libraryInputSha256'}
member = sys.argv[1]


def show(revision):
    text = subprocess.run(['git', 'show', revision + ':' + CENSUS], capture_output=True, check=True,
                          encoding='utf-8').stdout
    return json.loads(text)


base_commit = subprocess.run(['git', 'merge-base', 'HEAD', member], capture_output=True, check=True,
                             encoding='utf-8').stdout.split()[0]
conflicts = []


def unpinned(value):
    """A value without its content-hash pins (a pin-only change never blocks a deletion)."""
    if isinstance(value, dict):
        return {k: unpinned(v) for k, v in value.items() if k not in HASH_KEYS}
    if isinstance(value, list):
        return [unpinned(v) for v in value]
    return value


def identity(item):
    return item.get('id', item.get('path')) if isinstance(item, dict) else None


def keyed(items):
    return isinstance(items, list) and items and all(identity(x) is not None for x in items)


def merge(path, base, ours, theirs):
    if ours == theirs:
        return ours
    if ours == base:
        return theirs
    if theirs == base:
        return ours
    if isinstance(ours, dict) and isinstance(theirs, dict):
        base = base if isinstance(base, dict) else {}
        result = {}
        for key in list(ours) + [k for k in theirs if k not in ours]:
            if key in ours and key in theirs:
                result[key] = merge(path + '.' + key, base.get(key), ours[key], theirs[key])
            elif key in ours:
                if key in base and ours[key] != base[key]:
                    conflicts.append(path + '.' + key + ' (deleted by member, changed by HEAD)')
                elif key not in base:
                    result[key] = ours[key]
            else:
                if key in base and theirs[key] != base[key]:
                    conflicts.append(path + '.' + key + ' (deleted by HEAD, changed by member)')
                elif key not in base:
                    result[key] = theirs[key]
        return result
    if (keyed(ours) or keyed(theirs)) and isinstance(ours, list) and isinstance(theirs, list):
        base_items = {identity(x): x for x in (base or []) if identity(x) is not None}
        our_items = {identity(x): x for x in ours}
        their_items = {identity(x): x for x in theirs}
        result = []
        for item in ours:
            key = identity(item)
            if key in their_items:
                result.append(merge(path + '[' + key + ']', base_items.get(key), item, their_items[key]))
            elif key in base_items:
                if unpinned(item) != unpinned(base_items[key]):
                    conflicts.append(path + '[' + key + '] (deleted by member, changed by HEAD)')
            else:
                result.append(item)
        # The member's new entries, each after its nearest preceding entry in the member's file.
        previous = None
        for item in theirs:
            key = identity(item)
            if key not in our_items and key not in base_items:
                at = 0 if previous is None else next(
                    (i + 1 for i, x in enumerate(result) if identity(x) == previous), len(result))
                result.insert(at, item)
            if key in our_items or key not in base_items:
                previous = key
        # An entry HEAD deleted that the member changed beyond its pins is a conflict, never a
        # silent drop (core-integration review P3-6; the mirror of the HEAD-side rule above).
        for key, item in their_items.items():
            if key not in our_items and key in base_items and unpinned(item) != unpinned(base_items[key]):
                conflicts.append(path + '[' + key + '] (deleted by HEAD, changed by member)')
        return result
    if path.rsplit('.', 1)[-1] in HASH_KEYS:
        return ours
    # The provisional accounting counts rows; members add distinct rows, so both deltas apply.
    # BorrowBaselineLedgerTests re-derives every count and refuses a wrong sum.
    if path.startswith('$.provisionalAccounting.') and all(isinstance(x, int) for x in (base, ours, theirs)):
        return ours + theirs - base
    conflicts.append(path)
    return ours


merged = merge('$', show(base_commit), show('HEAD'), show(member))
if conflicts:
    print('CONFLICTS (nothing written):\n' + '\n'.join(conflicts))
    sys.exit(1)
with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(merged, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('merged ' + CENSUS + ' against base ' + base_commit[:9])
