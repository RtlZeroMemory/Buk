# INT-C2 Step 3.4 native: entity-level comparison of base (2d5e2a3bb, single module) and head
# (combined tree, linked partition modules) LLVM texts for every inspected NativeOutputParity case.
# Entities: define blocks, global/declare/type/attribute/metadata/comdat lines. Matching ignores
# order; a base symbol maps to a head symbol when their entities have equal shapes (all @names
# erased) and the mapping is consistent; linkage/visibility keywords are recorded separately.
import re, sys, json, collections
from pathlib import Path

root = Path('F:/Buk-worktrees/perf-parallel-001/.buk/int-c2')
LINKAGE = r'\b(private|internal|linkonce_odr|weak_odr|dso_local|hidden|external) '
SYM = re.compile(r'@("(?:[^"\\]|\\.)*"|[-\w.$]+)')

def entities(text):
    out, block = [], None
    for line in text.split('\n'):
        # `; preds =` is a printer comment in use-list order, not code.
        line = re.sub(r'\s+; preds = .*$', '', line)
        if block is not None:
            block.append(line)
            if line == '}':
                out.append('\n'.join(block)); block = None
            continue
        s = line.strip()
        if not s or s.startswith(';') or s.startswith('source_filename') or s.startswith('target '):
            continue
        if line.startswith('define '):
            block = [line]
            if line.endswith('}'):
                out.append(line); block = None
            continue
        out.append(line)
    return out

def defined(e):
    m = re.match(r'^(?:define [^@]*|declare [^@]*)@("(?:[^"\\]|\\.)*"|[-\w.$]+)\(', e)
    if m: return m.group(1)
    m = re.match(r'^@("(?:[^"\\]|\\.)*"|[-\w.$]+) = ', e)
    if m: return m.group(1)
    m = re.match(r'^\$([-\w.$]+) = comdat', e)
    if m: return '$' + m.group(1)
    return None

def strip_linkage(e):
    head, _, rest = e.partition('\n')
    h2 = re.sub(LINKAGE, '', head)
    h2 = re.sub(r'\b(unnamed_addr|local_unnamed_addr) ', '', h2)
    h2 = re.sub(r',? comdat(?:\(\$[^)]*\))?', '', h2)
    return h2 + ('\n' + rest if rest else ''), h2 != head

def shape(e):
    return SYM.sub('@_', e)

TYPEDEF = re.compile(r'^(%[\w.]+) = type (.*)$', re.M)
TYPEREF = re.compile(r'%[A-Za-z_][\w.]*')
def structural(text):
    """Every named struct type replaced by its expanded structure (LLVM's linker merges
    structurally equal types and suffixes clashing names; neither is a code change)."""
    defs = {m.group(1): m.group(2) for m in TYPEDEF.finditer(text)}
    memo = {}
    def expand(name, depth=0):
        if name in memo: return memo[name]
        assert depth < 64, name
        body = TYPEREF.sub(lambda m: expand(m.group(0), depth + 1) if m.group(0) in defs else m.group(0), defs[name])
        memo[name] = body
        return body
    text = TYPEDEF.sub('', text)
    return TYPEREF.sub(lambda m: expand(m.group(0)) if m.group(0) in defs else m.group(0), text)
def drop_unused_declares(ents):
    refs = collections.Counter()
    for e in ents:
        if not e.startswith('declare '):
            for m in SYM.finditer(e): refs[m.group(1)] += 1
    return [e for e in ents if not (e.startswith('declare ') and refs[defined(e)] == 0)]
def compare(base_text, head_text):
    base_text, head_text = structural(base_text), structural(head_text)
    type_conflicts, type_head_only = [], []
    b = [strip_linkage(e) for e in drop_unused_declares(entities(base_text))]
    h = [strip_linkage(e) for e in drop_unused_declares(entities(head_text))]
    bdef = [x for x in b if not x[0].startswith('$')]
    hdef = [x for x in h if not x[0].startswith('$')]
    # Seed mapping: identical names map to themselves.
    bnames = {defined(e) for e, _ in bdef} - {None}
    hnames = {defined(e) for e, _ in hdef} - {None}
    mapping = {n: n for n in bnames & hnames}
    hshapes = collections.defaultdict(list)
    for e, _ in hdef: hshapes[shape(e)].append(e)
    # Unique-shape matches give renames for names not present on both sides.
    for e, _ in bdef:
        n = defined(e)
        if n is None or n in mapping: continue
        cands = [x for x in hshapes.get(shape(e), []) if defined(x) not in mapping.values()]
        if len(cands) == 1: mapping[n] = defined(cands[0])
    # Iteratively refine ambiguous renames by applying the known mapping to references.
    def rename(e):
        return SYM.sub(lambda m: '@' + mapping.get(m.group(1), m.group(1)), e)
    for _ in range(5):
        hset = collections.Counter(e for e, _ in hdef)
        changed = False
        for e, _ in bdef:
            n = defined(e)
            if n is None or n in mapping: continue
            r = rename(e)
            cands = [x for x in hset if shape(x) == shape(r) and defined(x) not in mapping.values()]
            # prefer a candidate equal except its own name
            exact = [x for x in cands if SYM.sub(lambda m: '@' + (n if m.group(1) == defined(x) else m.group(1)), x) == r]
            pick = exact if len(exact) == 1 else (cands if len(cands) == 1 else [])
            if pick: mapping[n] = defined(pick[0]); changed = True
        if not changed: break
    hcount = collections.Counter(e for e, _ in hdef)
    bcount = collections.Counter(rename(e) for e, _ in bdef)
    base_only = list((bcount - hcount).elements())
    head_only = list((hcount - bcount).elements())
    linkage_changed = sum(1 for _, c in bdef if c)
    renamed = {k: v for k, v in mapping.items() if k != v}
    return {'renames': renamed, 'injective': len(set(renamed.values())) == len(renamed), 'typeConflicts': type_conflicts, 'typeHeadOnly': type_head_only, 'baseEntities': len(bdef), 'headEntities': len(hdef), 'renamed': len(renamed),
            'renamePatterns': sorted(collections.Counter(re.sub(r'[0-9a-f]{16,}', 'H', v) for v in renamed.values()).items()),
            'baseLinkageStripped': linkage_changed, 'headLinkageStripped': sum(1 for _, c in hdef if c),
            'baseOnly': base_only, 'headOnly': head_only}

result = {}
for case in sorted(p.name for p in (root / 'llvm-base').iterdir()):
    for name in ['raw.ll', 'optimized.ll']:
        bt = (root / 'llvm-base' / case / name).read_text(encoding='utf-8')
        ht = (root / 'llvm-head' / case / name).read_text(encoding='utf-8')
        result[f'{case}/{name}'] = compare(bt, ht)
summary = {k: {x: (len(v[x]) if isinstance(v[x], list) and x in ('baseOnly', 'headOnly') else v[x]) for x in v} for k, v in result.items()}
(root / 'llvm-compare.json').write_text(json.dumps(result, indent=1))
for k, v in summary.items():
    print(k, v['baseEntities'], v['headEntities'], 'ren', v['renamed'], 'onlyB', v['baseOnly'], 'onlyH', v['headOnly'])
