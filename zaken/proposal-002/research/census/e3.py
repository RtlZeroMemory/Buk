"""Rust free fns that elide (exactly one reference input, borrow result) but also take
a by-value parameter whose type is not a scalar/Copy/generic/closure. Under Zaken E3,
a by-value owned parameter is passed by look and counts as a source, so these would
need `from(x)` in Zaken although Rust needs no annotation. Approximate."""
import json, re, collections
names = ['core', 'alloc', 'std', 'syn', 'clap', 'ripgrep', 'axum', 'typst', 'bevy']
PRIM = set('u8 u16 u32 u64 u128 usize i8 i16 i32 i64 i128 isize f32 f64 bool char Option Ordering Duration Instant Span Range Self'.split())
tot = collections.Counter()
print('| Codebase | elided one-ref free fns | + by-value non-Copy param (Zaken needs from) | % |')
print('|---|---|---|---|')
samples = []
for n in names:
    d = json.load(open(f'r_{n}.json'))
    ex = d['examples']; copy = set(ex['copy_names'])
    k = 0
    for info in ex['one_ref']:
        path, line, fname, params, ret = info
        extra = False
        for p in [x.strip() for x in re.split(r',(?![^<(\[]*[>)\]])', params) if x.strip()]:
            if ':' not in p:
                continue
            ty = p.split(':', 1)[1].strip()
            if '&' in ty or "'" in ty or ty.startswith('impl') or ty.startswith('dyn') or 'Fn' in ty:
                continue
            ids = re.findall(r'[A-Za-z_]\w*', ty)
            if not ids:
                continue
            if all(i in PRIM or i in copy or len(i) == 1 or i in ('mut',) for i in ids):
                continue
            extra = True
        if extra:
            k += 1
            if len(samples) < 12 and n in ('ripgrep', 'typst', 'bevy', 'core', 'std'):
                samples.append((n, fname, params[:110], ret[:40]))
    tot['a'] += len(ex['one_ref']); tot['b'] += k
    print(f"| {n} | {len(ex['one_ref'])} | {k} | {100.0*k/max(1,len(ex['one_ref'])):.0f}% |")
print(f"| total | {tot['a']} | {tot['b']} | {100.0*tot['b']/tot['a']:.0f}% |")
for s in samples: print(s)
