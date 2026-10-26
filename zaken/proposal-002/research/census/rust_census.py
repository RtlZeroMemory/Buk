"""Approximate, regex/brace-based census of Rust type declarations and fn signatures.

Usage: python -I rust_census.py <label> <root> [<root> ...] > out.json
Excludes directories named tests, benches, examples, fuzz, test-data, and files
named tests.rs; skips `#[cfg(test)] mod x { ... }` blocks. Comments are stripped
line-wise (`//`), block comments removed. Results are approximate.
"""
import os, re, sys, json, collections

EXCL_DIRS = {'tests', 'benches', 'examples', 'fuzz', 'test-data', 'testdata', 'ui', 'target', '.git', 'docs'}
LIFETIME = re.compile(r"'([a-z_][a-z0-9_]*)\b(?!')")

def strip_code(src):
    # remove block comments
    src = re.sub(r'/\*.*?\*/', lambda m: '\n' * m.group(0).count('\n'), src, flags=re.S)
    out = []
    for line in src.split('\n'):
        # strip // comment not in string (approximate: count quotes before)
        res = []
        inq = False
        i = 0
        while i < len(line):
            c = line[i]
            if c == '\\' and inq:
                res.append(line[i:i+2]); i += 2; continue
            if c == '"':
                inq = not inq
            if not inq and line.startswith('//', i):
                break
            res.append(c); i += 1
        out.append(''.join(res))
    src = '\n'.join(out)
    # blank string literal contents (keep quotes) to avoid braces in strings
    src = re.sub(r'"(?:\\.|[^"\\])*"', '""', src)
    # char literals containing braces/quotes
    src = re.sub(r"'(\\.|[^'\\\n])'", "'c'", src)
    return src

def skip_cfg_test(src):
    # remove #[cfg(test)] mod name { ... }
    while True:
        m = re.search(r'#\[cfg\(test\)\]\s*(?:#\[[^\]]*\]\s*)*(?:pub(?:\([^)]*\))?\s+)?mod\s+\w+\s*\{', src)
        if not m:
            return src
        i = m.end(); d = 1
        while i < len(src) and d:
            if src[i] == '{': d += 1
            elif src[i] == '}': d -= 1
            i += 1
        src = src[:m.start()] + '\n' * src[m.start():i].count('\n') + src[i:]

def balanced(s, i, open_, close):
    """s[i] == open_; return index after the matching close."""
    d = 0
    while i < len(s):
        c = s[i]
        if c == open_: d += 1
        elif c == close:
            d -= 1
            if d == 0: return i + 1
        i += 1
    return len(s)

def split_top(s, sep=','):
    parts, d, cur = [], 0, []
    for c in s:
        if c in '<([{': d += 1
        elif c in '>)]}': d -= 1
        if c == sep and d == 0:
            parts.append(''.join(cur)); cur = []
        else:
            cur.append(c)
    if ''.join(cur).strip(): parts.append(''.join(cur))
    return parts

DECL = re.compile(r'(?m)^[ \t]*((?:#\[[^\]]*\]\s*)*)(?:pub(?:\s*\([^)]*\))?\s+)?(struct|enum|union)\s+([A-Za-z_]\w*)')
FN = re.compile(r'\bfn\s+([A-Za-z_]\w*)\s*')
IMPL_ITER = re.compile(r'\bimpl\s*(?:<[^{]*?>)?\s*(?:[\w:]*::)?(?:Iterator|DoubleEndedIterator)\s+for\s+([A-Za-z_]\w*)')
IMPL_TRAIT_FOR = re.compile(r'\bimpl\s*(?:<[^{]*?>)?\s*(?:[\w:]*::)?(\w+)(?:<[^{]*?>)?\s+for\s+([A-Za-z_]\w*)')
IMPL_DROP = re.compile(r'\bimpl\s*(?:<[^{]*?>)?\s*(?:[\w:]*::)?Drop\s+for\s+([A-Za-z_]\w*)')

def classify(name, traits, fields_txt, attrs):
    n = name
    t = traits.get(name, set())
    ftxt = ' '.join(fields_txt or [])
    if 'Drop' in t and not ('Iterator' in t):
        return 'guard'
    if re.search(r'(OnDrop|Dropper|Guard$|Guard\b|Poison|SetLen|Rebuild|Backshift|FillGap|Restore|Reset)', n):
        return 'guard'
    if 'Iterator' in t or 'DoubleEndedIterator' in t or re.search(r'(Iter|Iterator|Cursor|Chunks|Windows|Split|Drain|Lines|Chars|Bytes$|Matches|Indices|Keys|Values|Walk|Range|Peek|Tokens|Siblings|Children|Ancestors|Descendants|Entries|Traversal|Navigator)', n):
        return 'iterator/cursor'
    if re.search(r'^(Res|ResMut|Query\w*|Mut|MutUntyped|Ref|InRef|InMut|Entity\w*|\w*Fetch\w*|Commands|Local|NonSend\w*|Single|Populated|Deferred|ParamSet|Gizmos|\w*Spawner|\w*Inserter|\w*Remover|\w*Registrator|\w*Ticks\w*|Extract|On|\w*Trigger|Message\w*|Contiguous\w*|Filtered\w*|RemovedComponents|World\w*|DeferredWorld|Asset\w*|Filtered\w*|Filtered|ComponentEntry|\w*ComponentEntry|Unsafe\w*Cell|Unsafe\w*)$', n):
        return 'ecs-accessor'
    if re.search(r'(Entry|Hole|Dormant|^Immut$|^ValMut$|^Mut$|Handle$)', n):
        return 'entry/handle-into-container'
    if re.search(r'(Phantom|^Ptr$|PtrMut|OwningPtr|MovingPtr|VaList|RawWaker|TaggedOption)', n) or (('*const' in ftxt or '*mut' in ftxt or 'NonNull' in ftxt) and 'PhantomData' in ftxt):
        return 'raw-pointer/phantom-view'
    if re.search(r'(Error|Err$|Diagnostic|Warning|Rejection)', n):
        return 'error-with-borrow'
    if re.search(r'^(Begin|End|Match|Message|SinkMatch|SubMatch|Sunk|CaptureRef|IgnoreMatch\w*|Verdict|Return|Context\w*Record|Prepared\w*|\w*Result)$', n):
        return 'event/result-record'
    if 'Iterator' in t or 'DoubleEndedIterator' in t or re.search(r'(Iter|Iterator|Cursor|Chunks|Windows|Split|Drain|Lines|Chars|Bytes|Matches|Indices|Keys|Values|Walk|Range|Peek|Tokens|Siblings|Children|Ancestors|Descendants|Entries)', n):
        return 'iterator/cursor'
    if 'Drop' in t and re.search(r'(Guard|Lock|Ref|Borrow|Scope|Reset|Restore|Undo)', n):
        return 'guard'
    if re.search(r'(Guard|RefMut|^Ref$|Lock|Permit|Borrow)', n):
        return 'guard'
    if re.search(r'(Error|Err$|Diagnostic|Warning)', n):
        return 'error-with-borrow'
    if re.search(r'(Parser|Lexer|Scanner|Tokeniz|Reader|Input|Stream|Buf|Searcher|Matcher|Finder|Source|Text|Str$|Slice|Span|Path|Name|Token|Cursor|Line|Pattern|Query|Arg|Lit|Raw|Unparsed|Bytes|Data|Value|Node)', n):
        return 'parser/lexer/view-over-input'
    if 'Display' in t or re.search(r'(Builder|Formatter|Display|Debug|Fmt|Format|Writer|Printer|Adapter|Wrapper|Visitor|Folder|Emitter|Serializer|Deserializer|Encoder|Decoder|Helper|Pad|Sink|Renderer|Painter|Sampler|Highlighter|Generator|Mapper|Processor|Notifier|Indented|Usage|AutoHelp|Turbofish|Generics|Lookahead|Delimiters|Parens|Braces|Brackets|Group$)', n):
        return 'builder/formatter/adapter'
    if re.search(r'(Context|Ctx|State|Engine|Session|World|App|Compiler|Env|Scope|Config|Options|Settings|Params|System|Runner|Executor|Commands|Resolver|Checker|Vm|Machine|Tracer|Layout|Locator|Router|Request|Response|Handler|Query|Collector|Composer|Distributor|Work|Simulator|Validator|Registry|Copier|Preparation|Grouping|Imports|Core$)', n):
        return 'context/state'
    if re.search(r'(Item|Child|Elem|Part|Kind|Component|Segment|Expr|Param|Entry|Body|Glyphs|Space|Chain|Regions|Insertions|Spill|Snapshot|Field|Variant|Schema|Info|Desc|Meta|Derive|Enum|Struct|Type|Subgroup|Grouped|Prev|History|Route|Step|AlignedRow|List|Preprocessed)', n):
        return 'ir-node/record-over-input'
    return 'other'

def scan_file(path, acc):
    try:
        raw = open(path, encoding='utf-8', errors='replace').read()
    except Exception:
        return
    src = skip_cfg_test(strip_code(raw))
    linestarts = [0]
    for m in re.finditer('\n', src):
        linestarts.append(m.end())
    import bisect
    def lineno(i):
        return bisect.bisect_right(linestarts, i)
    acc['loc'] += raw.count('\n')
    for m in IMPL_TRAIT_FOR.finditer(src):
        acc['traits'][m.group(2)].add(m.group(1))
    # declarations
    for m in DECL.finditer(src):
        kind, name = m.group(2), m.group(3)
        i = m.end()
        while i < len(src) and src[i] in ' \t\n': i += 1
        gen = ''
        if i < len(src) and src[i] == '<':
            s2 = src.replace('->', '=}', 0)
            j = i; d = 0
            while j < len(src):
                if src[j] == '<': d += 1
                elif src[j] == '>' and src[j-1] != '-':
                    d -= 1
                    if d == 0: j += 1; break
                j += 1
            gen = src[i:j]; i = j
        # find body start
        k = i
        while k < len(src) and src[k] not in '{(;': k += 1
        body = ''
        tuple_ = False
        if k < len(src) and src[k] == '{':
            e = balanced(src, k, '{', '}'); body = src[k+1:e-1]
        elif k < len(src) and src[k] == '(':
            e = balanced(src, k, '(', ')'); body = src[k+1:e-1]; tuple_ = True
        lts = [l for l in LIFETIME.findall(gen) if l != 'static']
        # only lifetime *parameters*: `'a` declared at top level of the generics list
        params = split_top(gen[1:-1]) if gen else []
        lparams = [p.strip().split(':')[0].strip() for p in params if p.strip().startswith("'")]
        nl = len(lparams)
        # fields
        if kind == 'struct':
            if tuple_:
                ftypes = [p.strip() for p in split_top(body)]
            else:
                ftypes = []
                for p in split_top(body):
                    p = re.sub(r'#\[[^\]]*\]', '', p).strip()
                    fm = re.match(r'(?:pub(?:\s*\([^)]*\))?\s+)?(?:r#)?\w+\s*:\s*(.*)$', p, re.S)
                    if fm: ftypes.append(' '.join(fm.group(1).split()))
        else:
            ftypes = [' '.join(body.split())]
        rec = dict(path=path, line=lineno(m.start()), kind=kind, name=name, nlt=nl, lparams=lparams,
                   gen=' '.join(gen.split())[:120])
        acc['decls'].append(rec)
        if re.search(r'derive\([^)]*\bCopy\b', m.group(1) or ''):
            acc['copy_names'].add(name)
        # features in owned (no lifetime param) decls
        if nl == 0:
            for ft in ftypes:
                if re.search(r"&\s*'static\s+(mut\s+)?str\b", ft): acc['static_str'].append((path, rec['line'], name, ft[:100]))
                elif re.search(r"&\s*'static\s+(mut\s+)?\[", ft): acc['static_slice'].append((path, rec['line'], name, ft[:100]))
                elif re.search(r"&\s*'static\b", ft): acc['static_other'].append((path, rec['line'], name, ft[:100]))
                if re.search(r"[<,]\s*'static\b", ft): acc['static_typearg'].append((path, rec['line'], name, ft[:100]))
                if re.search(r'\b(Rc|Arc)\s*<\s*(RefCell|Cell|Mutex|RwLock)', ft) or re.search(r'\bRc\s*<', ft):
                    acc['rc_shared'].append((path, rec['line'], name, ft[:100]))
                if re.search(r'\b(rc|sync)?:*Weak\s*<', ft) or re.search(r'\bWeak\s*<', ft):
                    acc['weak'].append((path, rec['line'], name, ft[:100]))
                if re.search(r'\*\s*(const|mut)\s', ft):
                    acc['rawptr'].append((path, rec['line'], name, ft[:100]))
                if re.search(r'\bNonNull\s*<', ft):
                    acc['nonnull'].append((path, rec['line'], name, ft[:100]))
                if re.search(r'dyn\s+(Fn|FnMut|FnOnce)\b', ft):
                    acc['dynfn_owned'].append((path, rec['line'], name, ft[:100]))
        else:
            rec['role'] = None
            rec['phantom'] = bool(re.search(r"PhantomData\s*<[^>]*'", ' '.join(ftypes)))
            rec['fields'] = [ft[:100] for ft in ftypes][:40]
            tparams = [q.strip().split(':')[0].split('=')[0].strip() for q in params if q.strip() and not q.strip().startswith("'") and not q.strip().startswith('const')]
            OWN = re.compile(r"\b(Vec|String|Box|HashMap|HashSet|BTreeMap|BTreeSet|VecDeque|BinaryHeap|SmallVec|EcoString|EcoVec|Arc|Rc|IndexMap|IndexSet|PathBuf|OsString|Instant|BytesMut|Bytes)\b")
            own_f = []; gen_f = []
            if kind == 'struct':
                for ft in ftypes:
                    t2 = ft.strip()
                    if t2.startswith('&'): continue
                    if OWN.search(t2): own_f.append(t2[:60])
                    elif t2 in tparams or re.fullmatch(r'Option<\s*(\w+)\s*>', t2) and re.fullmatch(r'Option<\s*(\w+)\s*>', t2).group(1) in tparams:
                        gen_f.append(t2[:60])
            rec['own_fields'] = own_f; rec['gen_fields'] = gen_f
            rec['lt_bounded'] = any(q.strip().startswith("'") and ':' in q for q in params)
            rec['has_mut_ref'] = any(re.search(r"&\s*'\w+\s+mut\b", ft) for ft in ftypes)
            for ft in ftypes:
                if re.search(r"dyn\s+(Fn|FnMut|FnOnce)\b[^,]*\+\s*'[a-z_]", ft) or re.search(r"&\s*'[a-z_]\w*\s+(mut\s+)?dyn\s+(Fn|FnMut|FnOnce)", ft):
                    acc['dynfn_borrowing'].append((path, rec['line'], name, ft[:100]))
                if re.search(r'\*\s*(const|mut)\s', ft):
                    acc['rawptr_in_lt'].append((path, rec['line'], name, ft[:100]))
    # self-referential markers
    for pat, key in [(r'\bPhantomPinned\b', 'phantompinned'), (r'\bouroboros\b', 'ouroboros'),
                     (r'\bself_cell\b', 'self_cell'), (r'\byoke\b', 'yoke'), (r'\brental\b', 'rental')]:
        for mm in re.finditer(pat, src):
            acc['selfref'].append((key, path, lineno(mm.start())))
    # functions
    for m in FN.finditer(src):
        i = m.end()
        gen = ''
        if i < len(src) and src[i] == '<':
            j = i; d = 0
            while j < len(src):
                if src[j] == '<': d += 1
                elif src[j] == '>' and src[j-1] != '-':
                    d -= 1
                    if d == 0: j += 1; break
                j += 1
            gen = src[i:j]; i = j
        while i < len(src) and src[i] in ' \t\n': i += 1
        if i >= len(src) or src[i] != '(':
            continue
        e = balanced(src, i, '(', ')')
        params = src[i+1:e-1]
        k = e
        while k < len(src) and src[k] in ' \t\n': k += 1
        ret = ''
        if src.startswith('->', k):
            r = k + 2; d = 0
            while r < len(src):
                c = src[r]
                if c in '<([': d += 1
                elif c in '>)]' and not (c == '>' and src[r-1] == '-'): d -= 1
                elif d <= 0 and (c in '{;' or src.startswith('where', r)): break
                r += 1
            ret = ' '.join(src[k+2:r].split())
        acc['fns'] += 1
        # does return carry a borrow? '&' or a non-static lifetime or '_
        ret_lts = set(l for l in LIFETIME.findall(ret) if l != 'static')
        ret_has_ref = bool(re.search(r"&(?!\s*'static)", ret)) or bool(ret_lts)
        if not ret_has_ref:
            continue
        acc['fns_ret_borrow'] += 1
        if '(' in ret and len(ret_lts - {'_'}) >= 2:
            acc['tuple_multi_lt'].append((path, lineno(m.start()), m.group(1), ret[:100]))
        plist = [p.strip() for p in split_top(params) if p.strip()]
        selfp = [p for p in plist if re.match(r"^(&\s*('\w+\s+)?(mut\s+)?)?(mut\s+)?self\b", p) or re.match(r'^(mut\s+)?self\s*:', p)]
        others = [p for p in plist if p not in selfp]
        def is_ref(p):
            ty = p.split(':', 1)[1] if ':' in p else p
            return bool(re.search(r"&|'[a-z_]\w*\b(?!')", ty.replace("'static", '')))
        refo = [p for p in others if is_ref(p)]
        self_is_ref = any('&' in p or "'" in p for p in selfp)
        declared = [l for l in LIFETIME.findall(gen) if l != 'static']
        info = (path, lineno(m.start()), m.group(1), ' '.join(params.split())[:160], ret[:80])
        if self_is_ref:
            acc['m_ret_borrow'] += 1
            # return tied to a non-self parameter lifetime?
            self_lts = set(LIFETIME.findall(' '.join(selfp)))
            other_lts = set(LIFETIME.findall(' '.join(others)))
            tied_other = ret_lts & other_lts
            if tied_other and not (ret_lts & self_lts) and not ('_' in ret_lts):
                # return depends on a non-self arg (and the lifetime is not also the impl's on self type)
                acc['m_ret_from_other'].append(info)
        else:
            acc['f_ret_borrow'] += 1
            if len(refo) == 0:
                acc['f_ret_noref_input'].append(info)  # 'static or from generic/impl lifetime
            elif len(refo) == 1:
                acc['f_ret_one_ref'] += 1
                acc['f_one_ref_list'].append(info)
            else:
                # 2+ ref inputs and ref output: elision fails (unless output lifetime comes from impl header)
                tied = [p for p in refo if ret_lts & set(LIFETIME.findall(p))]
                if ret_lts and len(tied) >= 2:
                    acc['f_elide_fail_union'].append(info)
                elif ret_lts and len(tied) == 1:
                    acc['f_elide_fail_single'].append(info)
                else:
                    acc['f_elide_fail_other'].append(info)

def walk(roots):
    acc = dict(loc=0, decls=[], traits=collections.defaultdict(set), static_str=[], static_slice=[], static_other=[],
               rc_shared=[], weak=[], rawptr=[], nonnull=[], dynfn_owned=[], dynfn_borrowing=[], rawptr_in_lt=[],
               selfref=[], f_one_ref_list=[], copy_names=set(), static_typearg=[], tuple_multi_lt=[], fns=0, fns_ret_borrow=0, m_ret_borrow=0, m_ret_from_other=[], f_ret_borrow=0,
               f_ret_noref_input=[], f_ret_one_ref=0, f_elide_fail_union=[], f_elide_fail_single=[], f_elide_fail_other=[])
    for root in roots:
        for dp, dn, fn in os.walk(root):
            dn[:] = [d for d in dn if d not in EXCL_DIRS]
            for f in fn:
                if f.endswith('.rs') and f not in ('tests.rs', 'test.rs', 'benches.rs') and not f.endswith('_tests.rs'):
                    scan_file(os.path.join(dp, f), acc)
    for d in acc['decls']:
        if d['nlt'] > 0:
            d['role'] = classify(d['name'], acc['traits'], d.get('fields'), None)
            if d['nlt'] >= 2: d['role2'] = d['role']
    return acc

def summarize(label, acc):
    decls = acc['decls']
    lt = [d for d in decls if d['nlt'] > 0]
    roles = collections.Counter(d['role'] for d in lt)
    roles2 = collections.Counter(d['role'] for d in lt if d['nlt'] >= 2)
    s = dict(label=label, loc=acc['loc'],
             structs=sum(1 for d in decls if d['kind'] == 'struct'),
             enums=sum(1 for d in decls if d['kind'] == 'enum'),
             unions=sum(1 for d in decls if d['kind'] == 'union'),
             with_lt=len(lt), lt1=sum(1 for d in lt if d['nlt'] == 1), lt2p=sum(1 for d in lt if d['nlt'] >= 2),
             struct_with_lt=sum(1 for d in lt if d['kind'] == 'struct'),
             enum_with_lt=sum(1 for d in lt if d['kind'] == 'enum'),
             lt_phantom=sum(1 for d in lt if d.get('phantom')),
             lt_struct_mixed=sum(1 for d in lt if d['kind']=='struct' and d.get('own_fields')),
             lt_struct_generic_only=sum(1 for d in lt if d['kind']=='struct' and not d.get('own_fields') and d.get('gen_fields')),
             lt_struct_pure=sum(1 for d in lt if d['kind']=='struct' and not d.get('own_fields') and not d.get('gen_fields')),
             mixed_by_role=dict(collections.Counter(d['role'] for d in lt if d['kind']=='struct' and d.get('own_fields'))),
             struct_by_role=dict(collections.Counter(d['role'] for d in lt if d['kind']=='struct')),
             lt2p_bounded=sum(1 for d in lt if d['nlt']>=2 and d.get('lt_bounded')),
             lt2p_mixed=sum(1 for d in lt if d['nlt']>=2 and d.get('own_fields')),
             lt_with_mut_ref=sum(1 for d in lt if d.get('has_mut_ref')),
             roles=dict(roles), roles_2p=dict(roles2),
             static_str_fields=len(acc['static_str']), static_slice_fields=len(acc['static_slice']), static_other_fields=len(acc['static_other']),
             static_typearg_fields=len(acc['static_typearg']), tuple_multi_lt=len(acc['tuple_multi_lt']),
             structs_with_static_ref=len(set((p, l) for (p, l, n, f) in acc['static_str'] + acc['static_slice'] + acc['static_other'])),
             rc_shared=len(acc['rc_shared']), weak=len(acc['weak']), rawptr_owned=len(acc['rawptr']), nonnull_owned=len(acc['nonnull']),
             dynfn_owned=len(acc['dynfn_owned']), dynfn_borrowing=len(acc['dynfn_borrowing']), rawptr_in_lt=len(acc['rawptr_in_lt']),
             selfref=collections.Counter(k for k, p, l in acc['selfref']),
             fns=acc['fns'], fns_ret_borrow=acc['fns_ret_borrow'], methods_ret_borrow=acc['m_ret_borrow'],
             methods_ret_from_other=len(acc['m_ret_from_other']), free_ret_borrow=acc['f_ret_borrow'],
             free_ret_noref_input=len(acc['f_ret_noref_input']), free_ret_one_ref=acc['f_ret_one_ref'],
             elide_fail_union=len(acc['f_elide_fail_union']), elide_fail_single=len(acc['f_elide_fail_single']),
             elide_fail_other=len(acc['f_elide_fail_other']))
    ex = dict(lt2p=[(d['path'], d['line'], d['name'], d['gen'], d['role']) for d in lt if d['nlt'] >= 2],
              lt1_sample=[(d['path'], d['line'], d['name'], d['gen'], d['role']) for d in lt if d['nlt'] == 1],
              mixed=[(d['path'], d['line'], d['name'], d['nlt'], d['role'], d.get('own_fields')) for d in lt if d.get('own_fields')],
              allt=[(d['path'], d['line'], d['name'], d['nlt'], d['role'], d.get('fields'), d['kind']) for d in lt],
              copy_names=sorted(acc['copy_names']), one_ref=acc['f_one_ref_list'],
              static=acc['static_str'] + acc['static_slice'] + acc['static_other'], static_typearg=acc['static_typearg'], tuple_multi_lt=acc['tuple_multi_lt'],
              rc=acc['rc_shared'], weak=acc['weak'], rawptr=acc['rawptr'], dynfn_owned=acc['dynfn_owned'],
              dynfn_borrowing=acc['dynfn_borrowing'], selfref=acc['selfref'],
              m_ret_from_other=acc['m_ret_from_other'], elide_union=acc['f_elide_fail_union'],
              elide_single=acc['f_elide_fail_single'], elide_other=acc['f_elide_fail_other'])
    return s, ex

if __name__ == '__main__':
    label = sys.argv[1]; roots = sys.argv[2:]
    acc = walk(roots)
    s, ex = summarize(label, acc)
    json.dump(dict(summary=s, examples=ex), sys.stdout, indent=1, default=list)
