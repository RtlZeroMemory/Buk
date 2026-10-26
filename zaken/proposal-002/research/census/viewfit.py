"""Classify every lifetime-bearing *struct* by whether it fits a Zaken `view struct`
(fields = views + Copy data only, 04-memory.md section 4.5) as written.

Field classes:
  view      : starts with & / *, or mentions a non-static lifetime, or a known pointer/iterator wrapper
  copy      : every identifier is a primitive, a std Copy type, or a type that derives Copy in the same codebase
  ownheap   : a known heap/shared owner (Vec, String, Box, HashMap, Arc, Rc, ...) with no view inside
  viewcoll  : an owning container whose element type is a view (Vec<&'a T>, Vec<Item<'a>>)
  generic   : a bare type parameter (unknown kind)
  owned     : anything else (non-Copy user/library type, approximate)
"""
import json, re, collections, sys
names = ['core', 'alloc', 'std', 'syn', 'clap', 'ripgrep', 'axum', 'typst', 'bevy']
PRIM = set('u8 u16 u32 u64 u128 usize i8 i16 i32 i64 i128 isize f32 f64 bool char str Option Ordering Instant Duration TypeId PhantomData Cell NonZeroUsize NonZeroU32 NonZeroU64 NonZero Wrapping Span Range Tick NonNull Layout RawHandle RawFd RawSocket ValidRawFd ValidRawSocket WSABUF Ciovec Iovec UNICODE_STRING c wasi Entity ComponentId ArchetypeId TableId TableRow ArchetypeRow Location FileId Abs Size Point Em Ratio Rel Dir Axes Sides Fr Scalar Vec2 Vec3 Vec4 Mat4 Quat UVec2 IVec2 Color Hash128 Utf8Chunk ManuallyDrop MaybeUninit Self'.split())
HEAP = re.compile(r"\b(Vec|String|Box|HashMap|HashSet|BTreeMap|BTreeSet|VecDeque|BinaryHeap|SmallVec|EcoString|EcoVec|Arc|Rc|IndexMap|IndexSet|PathBuf|OsString|BytesMut|Bytes|FxHashMap|FxHashSet|RefCell|Mutex|RwLock|Sender|Receiver|Deduplicator|ArrayVec|TokenStream)\b")
VIEWWRAP = re.compile(r"^(\*|NonNull<|(crate::|std::|core::)?(slice::|btree_map::)?Iter<|Moo<|Local<|LazyLock)")
LT = re.compile(r"'(?!static)[a-z_]\w*\b(?!')|&")
def fclass(ft, tparams, copy_names):
    t = ft.strip()
    if VIEWWRAP.search(t):
        return 'view'
    has_lt = bool(LT.search(t))
    if HEAP.search(t) and not t.startswith('&'):
        return 'viewcoll' if has_lt else 'ownheap'
    if has_lt or t.startswith('&'):
        return 'view'
    if t in tparams:
        return 'generic'
    ids = re.findall(r"[A-Za-z_]\w*", t)
    ids = [i for i in ids if i not in ('static', 'dyn', 'mut', 'const', 'crate', 'super', 'std', 'core', 'alloc', 'fmt', 'sync', 'atomic', 'num', 'ptr', 'marker', 'cell', 'ops')]
    if all(i in PRIM or i in copy_names or i.startswith('Atomic') or (len(i) <= 2 and i[:1].isupper()) for i in ids):
        return 'copy'
    return 'owned'

def tparams_of(gen):
    g = gen.strip()[1:-1] if gen.strip().startswith('<') else ''
    out = []
    for q in g.split(','):
        q = q.strip()
        if q and not q.startswith("'") and not q.startswith('const'):
            out.append(q.split(':')[0].split('=')[0].strip())
    return out

rows = []; byrole = collections.defaultdict(collections.Counter); examples = collections.defaultdict(list)
tot = collections.Counter()
for n in names:
    d = json.load(open(f'r_{n}.json'))
    ex = d['examples']; copy_names = set(ex['copy_names'])
    gens = {(e[0], e[1]): e[3] for e in ex['lt1_sample'] + ex['lt2p']}
    c = collections.Counter()
    for e in ex['allt']:
        path, line, name, nlt, role, fields, kind = e
        if kind != 'struct':
            continue
        tp = tparams_of(gens.get((path, line), ''))
        cls = [fclass(f, tp, copy_names) for f in (fields or [])]
        if 'ownheap' in cls:
            v = 'needs split (owns data)'; c['heap-owner'] += 1
        elif 'owned' in cls:
            v = 'needs split (owns data)'; c['other-owned-only'] += 1
        elif 'viewcoll' in cls:
            v = 'container of views'
        elif 'generic' in cls:
            v = 'generic field'
        else:
            v = 'fits view struct'
        c[v] += 1; byrole[role][v] += 1
        if v == 'needs split (owns data)':
            bad = [f for f, k in zip(fields, cls) if k in ('ownheap', 'owned')][:3]
            examples[n].append((name, nlt, role, bad))
    rows.append((n, c)); tot.update(c)
cols = ['fits view struct', 'generic field', 'container of views', 'needs split (owns data)']
print('| Codebase | lt structs | ' + ' | '.join(cols) + ' | split % | of which heap owner | of which other owned only |')
print('|---' * (len(cols) + 5) + '|')
for n, c in rows + [('total', tot)]:
    L = sum(c.values())
    L = sum(c[k] for k in cols)
    print(f'| {n} | {L} | ' + ' | '.join(str(c[k]) for k in cols) + f" | {100.0*c['needs split (owns data)']/L:.1f}% | {c['heap-owner']} | {c['other-owned-only']} |")
print()
print('| Role | lt structs | fits | generic | container of views | needs split | split % |')
print('|---|---|---|---|---|---|---|')
for r in sorted(byrole, key=lambda r: -sum(byrole[r].values())):
    c = byrole[r]; L = sum(c.values())
    print(f'| {r} | {L} | ' + ' | '.join(str(c[k]) for k in cols) + f" | {100.0*c['needs split (owns data)']/L:.0f}% |")
if '-v' in sys.argv:
    for n, l in examples.items():
        print('==', n, len(l))
        for x in l: print('  ', x)
