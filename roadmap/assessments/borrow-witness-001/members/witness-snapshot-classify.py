# BORROW-WITNESS-001 WITNESS (BP-R157, BP-R38): classify every difference between two full
# borrow-matrix snapshots (buk.borrow-verdict-snapshot.v2), base first.
# usage: python witness-snapshot-classify.py <base snapshot.json> <candidate snapshot.json>
# Classes (first that applies): verdict (outcome, run exit or class), count-or-position (the
# multiset of diagnostic (id, position) differs), message, related (spans or labels), notes.
import json, sys, collections

def load(p):
    return {c['id']: c for c in json.load(open(p, encoding='utf-8-sig'))['cases']}

def pos(p):
    return (p or {}).get('path'), (p or {}).get('line'), (p or {}).get('column')

base, cand = load(sys.argv[1]), load(sys.argv[2])
classes = collections.defaultdict(list)
for i in sorted(set(base) | set(cand)):
    if i not in base or i not in cand:
        classes['added' if i in cand else 'removed'].append(i); continue
    b, c = base[i], cand[i]
    if (b['outcome'], b.get('runExit'), b.get('class')) != (c['outcome'], c.get('runExit'), c.get('class')):
        classes['verdict'].append(i); continue
    bd, cd = b.get('diagnostics') or [], c.get('diagnostics') or []
    if json.dumps(bd) == json.dumps(cd) and json.dumps(b.get('explain')) == json.dumps(c.get('explain')):
        continue
    key = lambda ds: sorted((d.get('id'), pos(d.get('position'))) for d in ds)
    if key(bd) != key(cd):
        classes['count-or-position'].append(i); continue
    order = lambda ds: sorted(ds, key=lambda d: (d.get('id'), pos(d.get('position')), d.get('message') or ''))
    bd, cd = order(bd), order(cd)
    kinds = set()
    for x, y in zip(bd, cd):
        if x.get('message') != y.get('message'): kinds.add('message')
        if json.dumps(x.get('related')) != json.dumps(y.get('related')): kinds.add('related')
        if x.get('notes') != y.get('notes'): kinds.add('notes')
    if json.dumps(b.get('explain')) != json.dumps(c.get('explain')): kinds.add('explain')
    classes['text:' + '+'.join(sorted(kinds))].append(i)

print('cases', len(base), len(cand))
for k in sorted(classes):
    print(f'{k}: {len(classes[k])}')
for k in ('verdict', 'count-or-position', 'added', 'removed'):
    for i in classes.get(k, []):
        print(k.upper(), i)
