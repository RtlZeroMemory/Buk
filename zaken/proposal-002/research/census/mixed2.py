import json, re, collections
names = ['core', 'alloc', 'std', 'syn', 'clap', 'ripgrep', 'axum', 'typst', 'bevy']
FP = re.compile(r"^(\*|NonNull<|DormantMutRef|(crate::|std::|core::)?(slice::|btree_map::)?Iter<|Option<&|Moo<|Local<|PhantomData|LazyLock)")
LT = re.compile(r"'(?!static)[a-z_]\w*\b(?!')")
print('| Codebase | lt structs | view-only fields | + container of views only | + owns owned data | owns % |')
print('|---|---|---|---|---|---|')
tot = collections.Counter(); byrole = collections.Counter(); byrole_all = collections.Counter()
lists = {}
for n in names:
    d = json.load(open(f'r_{n}.json'))
    s = d['summary']
    L = s['lt_struct_pure'] + s['lt_struct_generic_only'] + s['lt_struct_mixed']
    cov = 0; own = 0
    for e in d['examples']['mixed']:
        path, line, name, nlt, role, fields = e
        real = [f for f in fields if not FP.search(f)]
        if not real:
            continue
        if all(LT.search(f) for f in real):
            cov += 1
        else:
            own += 1; byrole[role] += 1
            lists.setdefault(n, []).append((name, nlt, role, [f for f in real if not LT.search(f)][:3], path.split('\\')[-1] if '\\' in path else path, line))
    for r, c in s['struct_by_role'].items(): byrole_all[r] += c
    pure = L - cov - own
    tot.update(dict(L=L, pure=pure, cov=cov, own=own))
    print(f"| {n} | {L} | {pure} | {cov} | {own} | {100.0*own/L:.1f}% |")
print(f"| total | {tot['L']} | {tot['pure']} | {tot['cov']} | {tot['own']} | {100.0*tot['own']/tot['L']:.1f}% |")
print()
print('| Role | lt structs | owns owned data | % |')
print('|---|---|---|---|')
for r in sorted(byrole_all, key=lambda r: -byrole_all[r]):
    print(f"| {r} | {byrole_all[r]} | {byrole[r]} | {100.0*byrole[r]/byrole_all[r]:.0f}% |")
for n, l in lists.items():
    print('==', n)
    for x in l: print('  ', x)
