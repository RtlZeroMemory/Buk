import json, collections
names = ['core', 'alloc', 'std', 'syn', 'clap', 'ripgrep', 'axum', 'typst', 'bevy']
S = {n: json.load(open(f'r_{n}.json'))['summary'] for n in names}
def pct(a, b): return f'{100.0*a/b:.1f}%' if b else '-'
print('| Codebase | LOC | structs | enums | types | with lifetime | % | 1 lt | 2+ lt | 2+ % of all types | phantom-lt | &mut-holding |')
print('|---|---|---|---|---|---|---|---|---|---|---|---|')
tot = collections.Counter()
for n in names:
    s = S[n]; T = s['structs'] + s['enums'] + s['unions']
    for k in ['loc', 'structs', 'enums', 'unions', 'with_lt', 'lt1', 'lt2p', 'lt_phantom', 'lt_with_mut_ref']: tot[k] += s[k]
    print(f"| {n} | {s['loc']} | {s['structs']} | {s['enums']} | {T} | {s['with_lt']} | {pct(s['with_lt'],T)} | {s['lt1']} | {s['lt2p']} | {pct(s['lt2p'],T)} | {s['lt_phantom']} | {s['lt_with_mut_ref']} |")
T = tot['structs'] + tot['enums'] + tot['unions']
print(f"| total | {tot['loc']} | {tot['structs']} | {tot['enums']} | {T} | {tot['with_lt']} | {pct(tot['with_lt'],T)} | {tot['lt1']} | {tot['lt2p']} | {pct(tot['lt2p'],T)} | {tot['lt_phantom']} | {tot['lt_with_mut_ref']} |")
print()
roles = sorted(set(r for n in names for r in S[n]['roles']))
print('| Role | ' + ' | '.join(names) + ' | total |')
print('|---' * (len(names) + 2) + '|')
for r in roles:
    vals = [S[n]['roles'].get(r, 0) for n in names]
    print(f"| {r} | " + ' | '.join(str(v) for v in vals) + f" | {sum(vals)} |")
print()
print('roles of 2+ lifetime types:')
for n in names: print(n, S[n]['roles_2p'])
print()
keys = ['static_str_fields', 'static_slice_fields', 'static_other_fields', 'static_typearg_fields', 'structs_with_static_ref', 'rc_shared', 'weak', 'rawptr_owned', 'nonnull_owned', 'dynfn_owned', 'dynfn_borrowing', 'rawptr_in_lt']
print('| Metric | ' + ' | '.join(names) + ' | total |')
print('|---' * (len(names) + 2) + '|')
for k in keys + ['selfref']:
    vals = [S[n][k] if k != 'selfref' else sum(S[n][k].values()) for n in names]
    print(f"| {k} | " + ' | '.join(str(v) for v in vals) + f" | {sum(vals)} |")
print()
keys = ['fns', 'fns_ret_borrow', 'methods_ret_borrow', 'methods_ret_from_other', 'free_ret_borrow', 'free_ret_noref_input', 'free_ret_one_ref', 'elide_fail_union', 'elide_fail_single', 'elide_fail_other', 'tuple_multi_lt']
print('| Metric | ' + ' | '.join(names) + ' | total |')
print('|---' * (len(names) + 2) + '|')
for k in keys:
    vals = [S[n][k] for n in names]
    print(f"| {k} | " + ' | '.join(str(v) for v in vals) + f" | {sum(vals)} |")
for n in names:
    print(n, 'selfref', S[n]['selfref'])
print()
print('| Codebase | lt structs | pure view | generic-param field | mixed (owns heap/Arc/Instant) | mixed % | 2+lt | 2+lt with outlives bound | 2+lt mixed |')
print('|---|---|---|---|---|---|---|---|---|')
tot = collections.Counter()
for n in names:
    s = S[n]; L = s['lt_struct_pure'] + s['lt_struct_generic_only'] + s['lt_struct_mixed']
    for k in ['lt_struct_pure','lt_struct_generic_only','lt_struct_mixed','lt2p','lt2p_bounded','lt2p_mixed']: tot[k]+=s[k]
    print(f"| {n} | {L} | {s['lt_struct_pure']} | {s['lt_struct_generic_only']} | {s['lt_struct_mixed']} | {pct(s['lt_struct_mixed'], L)} | {s['lt2p']} | {s['lt2p_bounded']} | {s['lt2p_mixed']} |")
L = tot['lt_struct_pure'] + tot['lt_struct_generic_only'] + tot['lt_struct_mixed']
print(f"| total | {L} | {tot['lt_struct_pure']} | {tot['lt_struct_generic_only']} | {tot['lt_struct_mixed']} | {pct(tot['lt_struct_mixed'], L)} | {tot['lt2p']} | {tot['lt2p_bounded']} | {tot['lt2p_mixed']} |")
print()
mr = collections.Counter(); sr = collections.Counter()
for n in names:
    mr.update(S[n]['mixed_by_role']); sr.update(S[n]['struct_by_role'])
print('| Role (structs only) | lt structs | mixed | mixed % |')
print('|---|---|---|---|')
for r in sorted(sr, key=lambda r: -sr[r]):
    print(f"| {r} | {sr[r]} | {mr[r]} | {pct(mr[r], sr[r])} |")
