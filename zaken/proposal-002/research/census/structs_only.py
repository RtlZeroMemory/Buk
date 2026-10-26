import json
names = ['core', 'alloc', 'std', 'syn', 'clap', 'ripgrep', 'axum', 'typst', 'bevy']
# split counts (structs only by construction) from viewfit.py output: (heap-owner low, total high)
split = {'core': (0, 2), 'alloc': (0, 5), 'std': (5, 10), 'syn': (1, 6), 'clap': (0, 1), 'ripgrep': (1, 8), 'axum': (0, 2), 'typst': (32, 47), 'bevy': (22, 62)}
rely = {'core': 0, 'alloc': 0, 'std': 1, 'syn': 1, 'clap': 1, 'ripgrep': 0, 'axum': 0, 'typst': 3, 'bevy': 2}
selfref = {'typst': 1}
for n in names:
    d = json.load(open(f'r_{n}.json'))
    decls_kind = {}
    s = d['summary']
    stat = d['examples']['static']
    structs = s['structs']
    # kind of the static holders: look up by (path,line) in allt is not possible (owned); re-derive from name heuristics:
    # static entries are recorded with the decl line; count those whose recorded field text has no enum-variant shape
    st_struct = len(set((p, l) for (p, l, nm, ft) in stat if not ('(' in ft and ')' in ft and ',' in ft and not ft.startswith('fn')) and not ft.count('),')))
    st_all = len(set((p, l) for (p, l, nm, ft) in stat))
    err_struct = sum(1 for e in d['examples']['allt'] if e[4] == 'error-with-borrow' and e[6] == 'struct')
    lo = split[n][0] + st_struct + err_struct + rely[n] + selfref.get(n, 0)
    hi = split[n][1] + st_struct + err_struct + rely[n] + selfref.get(n, 0)
    lo2 = split[n][0] + err_struct + rely[n] + selfref.get(n, 0)
    hi2 = split[n][1] + err_struct + rely[n] + selfref.get(n, 0)
    print(f"| {n} | {structs} | {st_struct} of {st_all} | {100*lo/structs:.1f}–{100*hi/structs:.1f}% | {100*lo2/structs:.1f}–{100*hi2/structs:.1f}% |")
