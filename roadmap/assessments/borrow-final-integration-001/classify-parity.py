"""BORROW-FINAL-INTEGRATION-001: classify every moved perf-parity golden of the BP-R150 re-capture (ruling BP-R258).

Usage (from the integration worktree root, after two dump runs of `.buk/fi8-dump.ps1`, one on the base
worktree at landed main 6560eba58 plus the BP-R258 hook, one on this tree):

    python roadmap/assessments/borrow-final-integration-001/classify-parity.py \
        --base F:/Buk-worktrees/fi8-base/.buk/pr --final .buk/pr --out .buk/pr/classification.json

Inputs: `render/` (ParityRender, BUK_PARITY_RENDER: the exact texts DenseParity t3-7, PathologyParity
t4-11d and MirRenumbering t4-5 hash; the t4-5 rank text of a sealed body also stands for its t1-4, t3-2,
t3-3, t1-6, t1-5, t3-fp1 and sealed-phase rows) and `cap/` (BUK_PARITY_CAPTURE of NativeOutput T1.11,
InterfaceRequest T1.7, SourceParse T4.2, ImportFacts T2.1 and WireClosure T3.13).

Every difference gets tags; each tag is class A (identity only: IDs, order, digests, cohort strings,
identity names, decided schema metadata) or class B (semantic: verdict, diagnostic code/order/location,
diagnostic text, admission, plan or body shape, relation facts, work counts) and an attribution. A
difference no rule explains is UNATTRIBUTED and the script exits 1: that row goes to the coordinator
before any golden is written. Limits are stated per tag (`note`).
"""
import argparse
import base64
import collections
import difflib
import json
import os
import re
import struct
import sys
import threading

# ---------------------------------------------------------------- attribution table
ATTR = {
    'parameter-roles': ('A', 'sealed ParameterRoles authority field added to every body (BP-R170, CLOSEOUT-TRUST 937c568b3)'),
    'numbering': ('A', 'FunctionId/LocalId/BlockId/TypeId/FieldId renumbering, map/list order and 64-hex digests '
                       '(AsyncAbiDigest carries ProjectionCohort relation-3: FN2, RELATIONS)'),
    'source-map-points': ('A', 'source map gains the block-statement points of blocks without one '
                               '(PLANNED-SITE-ORIGIN-001, WITNESS DIAG 284cea5fb); diagnostics locations are '
                               'checked by the t3-7/t4-11d/T2.1/T3.13 rows'),
    'diag-merge-points': ('A', 'source points/blocks added past index 0 (or removed) per function, body unchanged: '
                               'absent at e09f8c042 and present at the DIAG merge 22169c0cc (render-at-merge, '
                               'BP-R259b): the match subject located at its expression (DIAG-INLINE-ORIGIN-001 item 4, '
                               '5a00448ef) and operand temporaries at their own expression (BP-R108, WITNESS 030ab1d71)'),
    'cleanup-relabel': ('A', 'identity (BP-R259c as amended): a generated Std function (runtime scope Finish / '
                             'completer Await of a type application) renumbers its one CleanupId one-to-one (4->3, '
                             '1->2); cleanup_relabel checks body.Functions equal per StableKey up to that bijection and '
                             'CleanupAuthority equal modulo CleanupIds; suspend and register counts unchanged. '
                             'Render-at-merge bisect: absent at e34522f9f, present at the RELATIONS merge ab54437ab '
                             '(9f8b73189); the 13 cases run 13/13 native and in an oracle build, headers unchanged since '
                             'main'),
    'places-merge-points': ('B', 'source points/blocks of the element-place body (for-field-forward-neighbors '
                                 'Indexed: blocks 5 and 9 lose the copy temporary instructions): absent at '
                                 '6d7992173, present at the PLACES merge 130c8f4ca (9b4bf321f, BP-R248/BP-R243; '
                                 'render-at-merge BP-R259d); follows the element-place body move'),
    'closure-failure-fixes': ('B', 'T3.13 closure failure text gains the Diagnostic.Fixes field (WITNESS T3.4 '
                                   '54fcf9e63, BP-R99); nothing else moved'),
    'collect-backed-self': ('B', 'Relations: Iterator.Collect result backed_by(result, storage, self) reaches the '
                                 'Collect instances (CRS1, RESIDUALS b864212c5, kernel.buk:242)'),
    'element-place': ('B', 'body: a Look pass of a fixed-array indexed element lends the element place, no copy '
                           'temporary (BP-R248/BP-R243, PLACES 9b4bf321f, merge 58 130c8f4ca)'),
    'pinned-file-moved': ('B', 'pinned case fail/borrow-precision/call-result-span-of-indexed-element-field moved to '
                               'run/ (now accepted, BP-R248, PLACES 9b4bf321f): re-key the pin'),
    'spawn-capacity-shared': ('B', 'Relations of the Std.Runtime Scope.Spawn[T,W](change self, take work) instances: '
                                   'result.Capacity.capture0 ExclusiveBorrow -> SharedBorrow (ruling BP-R269, MERGE 74 '
                                   'FINAL-FIX-7 3d3af8186, BP-R264a): Scope.Spawn is a @trusted stub whose body only traps '
                                   '(no return exit), so resultBound gives it the plain conservative signature reading, the '
                                   'bodyless boundary reading (EL1); sound (writes stay rejected, the work cannot run after '
                                   'Spawn returns; rev-fix-36). Bisect: green at c3a8dbc60, moved at 123513466; verdicts '
                                   'unchanged (matrix snapshot cand5 0 moves, corpus green)'),
    'dense-work-fix5': ('B', 'work 23475 -> 23639 (+164), verdict, codes and order unchanged (asserted per row): '
                             'MERGE 76 FINAL-FIX-5 0a26e5c67 (BP-R236h/i/j: the open-typed-parameter gate and the '
                             'instance-filter conversion add template inference work; bisect: green at 84e4999c7)'),
    'dense-producer-work': ('B', 'work count moved, verdict, codes and order unchanged (asserted per row): the row '
                                 'hashes the build SemanticGeneric rejections (semanticGenericRejectionsWithWork, '
                                 'EXPLAIN-BORROW-QUERY-001, BP-R128) where main hashed borrowConflictsWithWork, plus '
                                 'the BP-R109 solver charge (ruling BP-R259a)'),
    'dense-work-zero': ('B', 'work count went to 0, verdict and codes unchanged: explained per row in KNOWN_WORK_ZERO '
                             '(ruling BP-R259a)'),
    'dense-text': ('B', 'diagnostic/conflict text moved, ids and verdict unchanged (WITNESS T3.1-T3.5 030ab1d71 '
                        'witnesses in rendering; DIAG block-statement locations 1c2ae58a5; failureText BP-R210)'),
    'dense-wrapper': ('A', 'failure wrapper only (PackageDiagnostics with source identity, BP-R210/BP-R100)'),
    'diag-one-per-borrow': ('B', 'diagnostic count: one report per borrow (WITNESS DIAG 1c2ae58a5)'),
    'diag-fr04': ('B', 'SEM351 -> SEM202 (RESIDUALS FR-04 BP-R221 f8ebbd84f; corpus pin moved with it)'),
    'llvm-identity': ('A', 'LLVM text differs only in 64-hex identity names (__buk_async_abi_<digest>: FN2 cohort)'),
    'object-follows-llvm': ('A', 'object/executable moved with an identity-only LLVM text of the same case'),
    'object-exe-equal': ('A', 'object moved while every executable of the case is byte-equal (linked code and data '
                              'unchanged)'),
    'object-sections-equal': ('A', 'COFF section bytes equal after 64-hex normalization (symbol/string table order)'),
    'bki-cohort': ('A', '.bki payload: cohort projection-20|relation-2 -> projection-21|relation-3 and the hashes it '
                        'feeds (FN2 RELATIONS, .bki format step f6996d853)'),
    'bki-rwlock-create-backed': ('B', 'Std.Sync RwLock[T].Create (type application 20ec3a73) relations owned|o -> '
                                      'BackedBy(o/Created <- p0), BackedBy(o/NotCreated/Value <- p0): the BP-R236g '
                                      'Std contract move of CLOSEOUT-B-W5 FIXED-4 c2694f939 (merge 63; more facts, '
                                      'fail-closed). Mutex[T].Create publishes no relations in base or final: '
                                      'NativeMutexStorage { Handle: i64 } carries no own facts, so the BP-R236 part-1 '
                                      'gate (result carries own facts by the base catalog) is off; '
                                      'NativeRwLockStorage holds a heap MutPtr, hence owned|o'),
    'bki-once-getorinit-init': ('B', 'Std.Sync Once[T].GetOrInit (type application accfe4cd) relations backed|o|r, '
                                     'shared|o|r -> backed|o|r,p0, shared|o|r,p0: the result also names init (BP-R257e, '
                                     'FINAL-ICE MirRelationInference R236g(a) input-borrow retention sources; more facts, '
                                     'fail-closed)'),
    'bki-collect-relations': ('B', '.bki relations of Iterator.Collect and its default/conformance capsules '
                                   '(CRS1, RESIDUALS b864212c5)'),
    'selection-identity': ('A', 'T2.1 selection / T3.13 closure text (BUK_PARITY_RENDER, BP-R259f) equal after 64-hex '
                                'normalization: the same declarations, type applications, conformances and order; '
                                'the relation and capsule contents behind the moved hashes are classified by the '
                                'same case\'s .bki payload rows'),
    'hash-only': ('A', 'hash of selection/closure keys and capsule hashes; capsule hashes carry the cohort; '
                       'not field-verified (no text in the capture)'),
    'diag-text-header-stable': ('B', 'diagnostic text moved; code and primary location unchanged (corpus header '
                                     'untouched since main); text not captured (WITNESS T3 030ab1d71 rendering)'),
    'source-added': ('A', 'package-space tree added by a new corpus package (WITNESS 030ab1d71, JOINS b3d49440c)'),
    'source-kernel': ('B', 'lib/Std.Kernel tree: kernel.buk Collect contract edit (CRS1, RESIDUALS b864212c5)'),
}
EXIT = [2]
# BP-R259a: every dense row whose work count went to 0, with why the producer charges nothing there.
KNOWN_WORK_ZERO = {
    'fail/borrow-diagnostics/contract-generic-retention.buk':
        '746 -> 0: the build rejects at P6 refinement (MirAdmission.verifyRefinement, MIR062 "a contract does not '
        'refine its stated contract", CallableRelationNotRefined) inside verifyScopedRejections before '
        'MirVerification.verifyScopedWithStructures, the only step that charges checkWork; '
        'refinementViolations takes no work counter. Main charged 746 for borrowConflictsWithWork, which ran the '
        'borrow solver and found no conflict (conflicts []). Admission SEM359 in both.',
    'fail/borrow-fix-g2b1/wc07-nongeneric-control.buk':
        '148 -> 0: the same P6 refinement rejection (MIR062, ConformanceRelationNotRefined) before the charged '
        'per-function verification; main charged 148 for a solver run with no conflict (conflicts []). '
        'Admission SEM356 in both.',
}
KNOWN_BODY = {'t1-4/run/memory-safety/for-field-forward-neighbors.buk': 'element-place'}
KNOWN_WORK = {'fail/borrow-fix-g10b2b/g10b2b-readline-scratch-outer-reader-escapes.buk': 'dense-work-fix5'}
# Tags that may explain a row moved since the previous final dump (--prev, FINAL-INT-12 pre-check on eb2f40fee).
NEW_SINCE_PREV = {'spawn-capacity-shared', 'dense-work-fix5'}
KNOWN_DIAG_IDS = {
    'fail/borrow-aliases/two-live-closures.buk': 'diag-one-per-borrow',
    'fail/borrow-fix-g4b2b5/g4b2b5-whole-alias-union-holder.buk': 'diag-one-per-borrow',
    'fail/memory-safety/carried-loan-look-list-element-stored.buk': 'diag-fr04',
}
COLLECT_LIBS_RELATIONS = {'std_Buk.Std.Kernel.bki', 'std_Buk.Std.Platform.bki'}

HEX = re.compile(r'^"[0-9a-f]{64}"$')
REF = re.compile(r'^(F|L|raw)\d+$')
IDNUM = {'BlockId', 'TypeId', 'FieldId', 'Index', 'Start', 'Length', 'Origins', 'Id', 'InterfaceId', 'SlotId',
         'MirSuspendPoint', 'MirRegisterCleanup', 'MirRunCleanups', 'Cancellations', 'InvokeCancellation'}


# ---------------------------------------------------------------- rank text (MirRenumbering.render)
class Node:
    __slots__ = ('type', 'kids')

    def __init__(self, type_):
        self.type = type_
        self.kids = []


def parse(text):
    i, n, stack, root = 0, len(text), [], None

    def attach(value):
        nonlocal root
        if not stack:
            root = value
        else:
            stack[-1][0].kids.append((stack[-1][1], value))

    while i < n:
        if stack:
            if text[i] == ')':
                stack.pop()
                i += 1
                if stack:
                    if text[i] != ';':
                        raise ValueError(f'expected ; at {i}')
                    i += 1
                continue
            eq = text.index('=', i)
            stack[-1] = (stack[-1][0], text[i:eq])
            i = eq + 1
        if text[i] == '"':
            j = text.index('"', i + 1)
            while j + 1 < n and text[j + 1] not in ';)':
                j = text.index('"', j + 1)
            value, i = text[i:j + 1], j + 1
        else:
            k = i
            while k < n and text[k] not in '();':
                k += 1
            if k < n and text[k] == '(':
                node = Node(text[i:k])
                attach(node)
                stack.append((node, None))
                i = k + 1
                continue
            value, i = text[i:k], k
        attach(value)
        if stack:
            if text[i] != ';':
                raise ValueError(f'expected ; after leaf at {i}')
            i += 1
    return root


def serialize(v):
    if isinstance(v, Node):
        return v.type + '(' + ''.join(f'{k}={serialize(x)};' for k, x in v.kids) + ')'
    return v


def norm(v, name='', top=False):
    if isinstance(v, Node):
        kids = tuple((k, norm(c, k if k else name)) for k, c in v.kids)
        if v.type.startswith(('FSharpMap', 'FSharpSet')) or (top and v.type.startswith('FSharpList')):
            kids = tuple(sorted(kids, key=repr))
        return (v.type, kids)
    if REF.match(v):
        return REF.match(v).group(1)
    if HEX.match(v):
        return '"hex"'
    if v.isdigit() and name in IDNUM:
        return '#'
    return v


def top_fields(root):
    out = {}
    for label, (_, part) in zip(('authority', 'body'), root.kids):
        for k, c in part.kids:
            out[f'{label}.{k}'] = c
    return out


def point_key(c):
    """A source point or source block row without FunctionIds and source offsets (block, index, length kept)."""
    text = serialize(c)
    text = re.sub(r'\bF\d+', 'F', text)
    return re.sub(r'Start=\d+;', 'Start=#;', text)


def points_added_only(a, b):
    """Base rows are a sub-multiset of the final rows, and every added source point is at index 0."""
    ca = collections.Counter(point_key(c) for _, c in a.kids)
    cb = collections.Counter(point_key(c) for _, c in b.kids)
    if ca - cb:
        return False
    return all('Index=0;' in key for key in (cb - ca) if key.startswith('MirSourcePoint('))


def function_tags(fa, fb):
    """Tags for a differing body.Functions: Relations BackedBy additions only, or None."""
    ma = collections.Counter(repr(norm(c)) for _, c in fa.kids)
    mb = collections.Counter(repr(norm(c)) for _, c in fb.kids)
    gone, new = ma - mb, mb - ma
    if sum(gone.values()) != sum(new.values()):
        return None

    def strip(r):
        return re.sub(r"\('Relations', \('RelationDescriptor', \(.*?\)\)\), \('AccessSummary'", "R", r)

    if collections.Counter(strip(x) for x in gone.elements()) != collections.Counter(strip(x) for x in new.elements()):
        return None
    for x in new.elements():
        if 'BackedBy' not in x:
            return None
    return 'collect-backed-self'


FKEY = re.compile(r'key=(F\d+);value=FunctionKey\(Declaration=StableKey\(StableKey="([^"]*)";\);Arguments=')


def function_names(text):
    """FunctionId -> its StableKey (declaration plus argument text, FunctionIds normalized) from the rank text."""
    out = {}
    for m in FKEY.finditer(text):
        j = text.find('=KeyValuePair`2(key=', m.end())
        out[m.group(1)] = m.group(2) + ' ' + re.sub(r'\bF\d+', 'F', text[m.end():j if j > 0 else m.end() + 400])[:160]
    return out


def points_by_function(node, names):
    d = collections.defaultdict(collections.Counter)
    for _, c in node.kids:
        m = re.search(r'\b(F\d+)', serialize(c))
        d[names.get(m.group(1), m.group(1))][point_key(c)] += 1
    return d


def deltas_at(a, b, m, na, nb, nm):
    """Every point/block row the final added (past index 0) or removed, per function by StableKey, is already
    added or removed in the intermediate render m."""
    pa, pb, pm = points_by_function(a, na), points_by_function(b, nb), points_by_function(m, nm)
    for fn in set(pa) | set(pb):
        rem, add = pa[fn] - pb[fn], pb[fn] - pa[fn]
        add = collections.Counter({x: n for x, n in add.items()
                                   if not (x.startswith('MirSourcePoint(') and 'Index=0;' in x)})
        if add - pm[fn] or rem - (pa[fn] - pm[fn]):
            return False
    return True


CLEANUP = re.compile(r'CleanupId\(CleanupId=(\d+);')


SPAWN_CAPACITY = re.compile(r'(=)ExclusiveBorrow\(ExclusiveBorrow=(BoundaryPlace\(Root=BoundaryRoot\([^()]*\);Path=FSharpList`1\(="Capacity";'
                            r'[^()]*\);\);)ExclusiveBorrow=')


def spawn_capacity_shared(fa, fb):
    """BP-R264a (MERGE 74): the base functions with each Scope.Spawn instance's result.Capacity borrow read as
    SharedBorrow, when that rewrite changes something and the rest of body.Functions is then equal or a
    cleanup relabel; otherwise None."""
    base = Node(fa.type)
    changed = False
    for label, c in fa.kids:
        text = serialize(c)
        if '/member/Spawn";' in text:
            new = SPAWN_CAPACITY.sub(lambda m: m.group(1) + 'SharedBorrow(SharedBorrow=' + m.group(2) + 'SharedBorrow=', text)
            if new != text:
                changed, c = True, parse(new)
        base.kids.append((label, c))
    if not changed:
        return None
    if repr(norm(base)) == repr(norm(fb)):
        return ['spawn-capacity-shared']
    return ['spawn-capacity-shared', 'cleanup-relabel'] if cleanup_relabel(base, fb) else None


def cleanup_relabel(fa, fb):
    """body.Functions equal per function (StableKey) up to a one-to-one CleanupId renaming inside the function."""
    def by_key(node):
        out = {}
        for _, c in node.kids:
            text = repr(norm(c))
            m = re.search(r'StableKey="([^"]*)"', serialize(c))
            out.setdefault(m.group(1) if m else text[:80], []).append(serialize(c))
        return out
    ka, kb = by_key(fa), by_key(fb)
    if set(ka) != set(kb):
        return False
    moved = False
    for k in ka:
        for x, y in zip(sorted(ka[k]), sorted(kb[k])):
            if x == y:
                continue
            if repr(norm(parse(CLEANUP.sub('CleanupId(CleanupId=0;', x)))) !=                     repr(norm(parse(CLEANUP.sub('CleanupId(CleanupId=0;', y)))):
                return False
            ix, iy = CLEANUP.findall(x), CLEANUP.findall(y)
            if len(ix) != len(iy) or len(set(zip(ix, iy))) != len(set(ix)) or len(set(ix)) != len(set(iy)):
                return False
            moved = True
    return moved


def load_dir(d):
    out = {}
    if os.path.isdir(d):
        for f in os.listdir(d):
            j = json.load(open(os.path.join(d, f), encoding='utf-8'))
            out[j['key']] = j
    return out


def classify_mir(base, final, mids=()):
    b, f = load_dir(os.path.join(base, 'render', 't4-5')), load_dir(os.path.join(final, 'render', 't4-5'))
    mids = [(tag, load_dir(os.path.join(d, 'render', 't4-5'))) for tag, d in mids]
    rows = {}
    for k in sorted(set(b) | set(f)):
        tags = set()
        if k not in b or k not in f or f[k]['hash'] == 'missing' or b[k]['hash'] == 'missing':
            tags.add('pinned-file-moved' if 'call-result-span-of-indexed-element-field' in k else 'UNATTRIBUTED:key')
        elif k.startswith('t3-7/'):
            tags.add('see-dense')
        elif b[k]['text'] != f[k]['text']:
            xa, xb = top_fields(parse(b[k]['text'])), top_fields(parse(f[k]['text']))
            for name in sorted(set(xa) | set(xb)):
                if name not in xa:
                    tags.add('parameter-roles' if name == 'authority.ParameterRoles' else f'UNATTRIBUTED:added {name}')
                    continue
                if name not in xb:
                    tags.add(f'UNATTRIBUTED:removed {name}')
                    continue
                if serialize(xa[name]) == serialize(xb[name]):
                    continue
                if norm(xa[name], top=True) == norm(xb[name], top=True):
                    tags.add('numbering')
                elif name.endswith(('.SourcePoints', '.SourceBlocks')):
                    if points_added_only(xa[name], xb[name]):
                        tags.add('source-map-points')
                        continue
                    # BP-R259b/d: the first intermediate render (first-parent merge) holding every delta names it.
                    na, nb = function_names(b[k]['text']), function_names(f[k]['text'])
                    for tag, m in mids:
                        if k in m and m[k]['hash'] != 'missing':
                            xm = top_fields(parse(m[k]['text']))
                            if name in xm and deltas_at(xa[name], xb[name], xm[name], na, nb,
                                                        function_names(m[k]['text'])):
                                tags.add(tag)
                                break
                    else:
                        tags.add(f'UNATTRIBUTED:{name}')
                elif name == 'body.SourceMapProof':
                    tags.add('source-map-points')  # the proof restates SourcePoints/SourceBlocks (checked above)
                elif name == 'body.Functions':
                    tag = KNOWN_BODY.get(k) or function_tags(xa[name], xb[name]) or                         ('cleanup-relabel' if cleanup_relabel(xa[name], xb[name]) else None)
                    if not tag and spawn_capacity_shared(xa[name], xb[name]):
                        tags.update(spawn_capacity_shared(xa[name], xb[name]))
                        continue
                    tags.add(tag or 'UNATTRIBUTED:body.Functions')
                elif name == 'authority.CleanupAuthority' and                         norm(parse(CLEANUP.sub('CleanupId(CleanupId=0;', serialize(xa[name]))), top=True) ==                         norm(parse(CLEANUP.sub('CleanupId(CleanupId=0;', serialize(xb[name]))), top=True):
                    tags.add('cleanup-relabel')
                else:
                    tags.add(f'UNATTRIBUTED:{name}')
        rows[k] = sorted(tags)
    return rows


# ---------------------------------------------------------------- dense / pathology texts
def dnorm(t):
    t = re.sub(r'^PackageDiagnostics \[\(SourceFileId \d+,\s*ContentHash "[0-9a-f]+"\)'
               r'(;\s*\(SourceFileId \d+,\s*ContentHash "[0-9a-f]+"\))*\]\s*', '', t, flags=re.S)
    return re.sub(r'\s+', ' ', re.sub(r'^UserDiagnostics\s*', '', t)).strip()


def dparts(text):
    adm, _, rest = text.partition('\n--\n')
    m = re.search(r'\nwork=(\d+)$', rest)
    return dnorm(adm), dnorm(rest[:m.start()] if m else rest), (int(m.group(1)) if m else None)


def ids(t):
    return re.findall(r'Id = "([A-Z]+\d+)"', t)


def classify_dense(base, final, group):
    b, f = load_dir(os.path.join(base, 'render', group)), load_dir(os.path.join(final, 'render', group))
    rows = {}
    for k in sorted(set(b) | set(f)):
        if k not in f or f[k]['hash'] == 'missing':
            rows[k] = ['pinned-file-moved' if 'call-result-span-of-indexed-element-field' in k else 'UNATTRIBUTED:key']
            continue
        if k not in b:
            rows[k] = ['pinned-file-moved' if 'call-result-span-of-indexed-element-field' in k else 'UNATTRIBUTED:key']
            continue
        if b[k]['text'] == f[k]['text']:
            rows[k] = []
            continue
        pa, pb = dparts(b[k]['text']), dparts(f[k]['text'])
        tags = set()
        if pa[0].startswith('ok') != pb[0].startswith('ok'):
            tags.add('UNATTRIBUTED:verdict')
        for x, y in ((pa[0], pb[0]), (pa[1], pb[1])):
            if x != y:
                tags.add(KNOWN_DIAG_IDS.get(k, 'UNATTRIBUTED:diagnostic ids') if ids(x) != ids(y) else 'dense-text')
        if pa[2] != pb[2]:
            if pb[2] == 0:
                tags.add('dense-work-zero' if k in KNOWN_WORK_ZERO else 'UNATTRIBUTED:work->0')
            else:
                tags.add('dense-producer-work')
                if k in KNOWN_WORK:
                    tags.add(KNOWN_WORK[k])
        rows[k] = sorted(tags) or ['dense-wrapper']
    return rows


# ---------------------------------------------------------------- captures
def bki_entries(data):
    n, i, out = struct.unpack_from('<i', data, 8)[0], 12, {}
    for _ in range(n):
        ln = struct.unpack_from('<H', data, i)[0]
        name = data[i + 2:i + 2 + ln].decode()
        i += 2 + ln
        off, size = struct.unpack_from('<q', data, i)[0], struct.unpack_from('<i', data, i + 8)[0]
        i += 12 + 64
        out[name] = data[off:off + size]
    return out


B64 = re.compile(r'^[A-Za-z0-9+/]{4,}=*$')
HX64 = re.compile(r'[0-9a-f]{64}')
COHORT = re.compile(r'projection-2[01]\|generic-ir-9\|relation-[23]')


def unfold(t, depth=0):
    if depth < 4 and len(t) % 4 == 0 and B64.match(t):
        try:
            s = base64.b64decode(t).decode('utf-8')
            if all(c.isprintable() or c in '\n\t' for c in s):
                return '{' + unfold_all(s, depth + 1) + '}'
        except Exception:
            pass
    return t


def unfold_all(t, depth=0):
    for sep in '\n\t|,:':
        if sep in t:
            return sep.join(unfold_all(x, depth) for x in t.split(sep))
    return unfold(t, depth)


def bki_rows(data):
    out = collections.Counter()
    for name, d in bki_entries(data).items():
        sec = re.sub(r'/[0-9a-f]{64}$', '/#', name)
        for line in d.decode('utf-8').split('\n'):
            if line and not (sec == 'manifest' and line.startswith(('signature\t', 'authority\t'))):
                out[(sec, COHORT.sub('COHORT', HX64.sub('H', unfold_all(line))))] += 1
    return out


def classify_bki(path_a, path_b, name):
    ra, rb = bki_rows(open(path_a, 'rb').read()), bki_rows(open(path_b, 'rb').read())
    rem, add = ra - rb, rb - ra
    if not rem and not add:
        return ['bki-cohort']
    secs = {s for s, _ in rem} | {s for s, _ in add}
    sync_rows = {('manifest', 'section	{relations/H}	H'), ('relations/#', 'backed|o/Q3JlYXRlZA==|p0'),
                 ('relations/#', 'backed|o/Tm90Q3JlYXRlZA==/VmFsdWU=|p0')}
    if name == 'std_Buk.Std.Sync.bki' and not rem and set(add) == sync_rows and sum(add.values()) == 3:
        return ['bki-cohort', 'bki-rwlock-create-backed']
    # After FINAL-ICE (BP-R257e): Once[T].GetOrInit's receiver-backed result also names init (p0).
    once_rem = {('relations/#', 'backed|o|r'), ('relations/#', 'shared|o|r')}
    once_add = {('relations/#', 'backed|o|r,p0'), ('relations/#', 'shared|o|r,p0')}
    if name == 'std_Buk.Std.Sync.bki' and set(rem) == once_rem and sum(rem.values()) == 2 and             set(add) == sync_rows | once_add and sum(add.values()) == 5:
        return ['bki-cohort', 'bki-rwlock-create-backed', 'bki-once-getorinit-init']
    if name in COLLECT_LIBS_RELATIONS and all('Iterator' in l or 'Collect' in l or s in ('relations/#', 'manifest')
                                              for s, l in list(rem) + list(add)):
        return ['bki-cohort', 'bki-collect-relations']
    return ['bki-cohort', 'UNATTRIBUTED:bki ' + ','.join(sorted(secs)) + ' ' +
            '; '.join(l[:160] for _, l in list(add)[:2])]


def coff_sections(data):
    nsec, ptr_sym = struct.unpack_from('<H', data, 2)[0], struct.unpack_from('<I', data, 8)[0]
    opt = struct.unpack_from('<H', data, 16)[0]
    out = []
    for s in range(nsec):
        h = 20 + opt + 40 * s
        name = data[h:h + 8].rstrip(b'\0')
        size, ptr = struct.unpack_from('<II', data, h + 16)
        nrel = struct.unpack_from('<H', data, h + 32)[0]
        out.append((name, HX64.sub('H', data[ptr:ptr + size].decode('latin-1')) if ptr else '', nrel))
    return out


def classify_captures(base, final):
    res = {}
    cb, cf = os.path.join(base, 'cap'), os.path.join(final, 'cap')
    # LLVM texts (NativeOutput T1.11)
    llvm = {}
    for f in sorted(os.listdir(os.path.join(cb, 'native'))):
        if f.endswith('.ll'):
            a = open(os.path.join(cb, 'native', f), encoding='utf-8').read()
            b = open(os.path.join(cf, 'native', f), encoding='utf-8').read()
            same = a == b
            hexonly = HX64.sub('H', a) == HX64.sub('H', b)
            llvm[f] = [] if same else (['llvm-identity'] if hexonly else ['UNATTRIBUTED:llvm'])
    res['T1.11 llvm'] = llvm
    # Std/probe file copies (InterfaceRequest T1.7)
    files = {}
    fb, ff = os.path.join(cb, 'iface', 'files'), os.path.join(cf, 'iface', 'files')
    for f in sorted(os.listdir(fb)):
        a, b = open(os.path.join(fb, f), 'rb').read(), open(os.path.join(ff, f), 'rb').read()
        if a == b:
            files[f] = []
        elif f.endswith('.bki'):
            files[f] = classify_bki(os.path.join(fb, f), os.path.join(ff, f), f)
        elif f.endswith('.obj'):
            files[f] = ['object-sections-equal'] if coff_sections(a) == coff_sections(b) else ['UNATTRIBUTED:obj']
        else:
            files[f] = ['UNATTRIBUTED:file']
    res['T1.7 files'] = files
    std_obj = {}
    for f, t in files.items():
        if f.endswith('.obj'):
            import hashlib
            std_obj[hashlib.sha256(open(os.path.join(ff, f), 'rb').read()).hexdigest()] = t
    bki_by_lib = {f[4:-4]: t for f, t in files.items() if f.startswith('std_') and f.endswith('.bki')}
    # hash rows (NativeOutput, ImportFacts, WireClosure)
    render_rows = {}
    for g in ('t2-1', 't3-13'):
        rb, rf = load_dir(os.path.join(base, 'render', g)), load_dir(os.path.join(final, 'render', g))
        for k in set(rb) & set(rf):
            ta, tb = rb[k]['text'], rf[k]['text']
            na, nb = HX64.sub('H', ta), HX64.sub('H', tb)
            render_rows[k] = ([] if ta == tb else ['selection-identity'] if na == nb
                              else ['closure-failure-fixes'] if ta.startswith('failure ') and
                              re.sub(r'\n\s*Fixes = \[\]', '', nb) == na else ['UNATTRIBUTED:selection text'])
    for c, label in (('native', 'T1.11'), ('import', 'T2.1'), ('wire', 'T3.13')):
        rows = {}
        for f in sorted(os.listdir(os.path.join(cb, c))):
            if not f.endswith('.json') or f.endswith('.t4-6.json'):
                continue
            a = json.load(open(os.path.join(cb, c, f)))
            b = json.load(open(os.path.join(cf, c, f)))
            case_exe_equal = all(a[k] == b.get(k) for k in a if k.endswith('.exe'))
            has_exe = any(k.endswith('.exe') for k in a)
            stem = f[:-len('.json')]
            ll_tags = set(t for n, t2 in llvm.items() if n.startswith(stem + '.') for t in t2)
            for k in sorted(set(a) | set(b)):
                if a.get(k) == b.get(k):
                    rows[k] = []
                    continue
                kind = k.rsplit('/', 1)[-1]
                if k not in a or k not in b:
                    rows[k] = ['UNATTRIBUTED:key']
                elif kind.endswith('.bki#payload'):
                    lib = kind[:-len('.bki#payload')]
                    rows[k] = bki_by_lib.get(lib, ['UNATTRIBUTED:bki payload without copy'])
                elif kind.endswith(('.obj', '.exe')):
                    if b[k] in std_obj:
                        rows[k] = std_obj[b[k]]
                    elif ll_tags and all(t == 'llvm-identity' for t in ll_tags):
                        rows[k] = ['object-follows-llvm']
                    elif has_exe and case_exe_equal and kind.endswith('.obj'):
                        rows[k] = ['object-exe-equal']
                    else:
                        rows[k] = ['UNATTRIBUTED:object without exe or LLVM evidence']
                elif kind.endswith('.ll'):
                    rows[k] = llvm.get(stem + '.' + kind, ['UNATTRIBUTED:llvm'])
                elif kind in ('selection', 'closure'):
                    rows[k] = render_rows.get(k, ['UNATTRIBUTED:selection without render'])
                elif kind == 'diagnostics':
                    rows[k] = ['diag-text-header-stable']
                else:
                    rows[k] = [f'UNATTRIBUTED:{kind}']
        res[f'{label} rows'] = rows
    # SourceParse T4.2
    a = json.load(open(os.path.join(cb, 'parse', 't4-2.json')))
    b = json.load(open(os.path.join(cf, 'parse', 't4-2.json')))
    parse_rows = {}
    for k in sorted(set(a) | set(b)):
        if a.get(k) == b.get(k):
            continue
        if k not in a:
            parse_rows[k] = ['source-added']
        elif k == 'lib/Std.Kernel':
            parse_rows[k] = ['source-kernel']
        else:
            parse_rows[k] = ['UNATTRIBUTED:tree']
    res['T4.2 trees'] = parse_rows
    return res


def since_prev(prev, final, group, rows):
    """Rows whose render moved since the previous final dump need a NEW_SINCE_PREV tag (attributed to a merge after
    the last re-capture); t4-5 rows of t3-7 cases are judged by the dense row."""
    p, f = load_dir(os.path.join(prev, 'render', group)), load_dir(os.path.join(final, 'render', group))
    for k in sorted(set(p) & set(f)):
        if p[k]['text'] != f[k]['text'] and not k.startswith('t3-7/') and not NEW_SINCE_PREV & set(rows.get(k, [])):
            rows[k] = sorted(set(rows.get(k, [])) | {'UNATTRIBUTED:moved since the previous final dump'})


# ---------------------------------------------------------------- report
CLASS_OF_GROUP = {'t1-4': 'PrimitiveParity t1-4', 't3-2': 'DeferPlanParity t3-2', 't3-3': 'ReclaimPlanParity t3-3',
                  't1-6': 'SpecializationResidual t1-6', 't1-5': 'MaterializationParity t1-5',
                  'sealed-phase': 'SealedShape sealed-phase'}


def summarize(name, rows):
    moved = {k: t for k, t in rows.items() if t}
    counts = collections.Counter(t for tags in moved.values() for t in tags)
    classes = collections.Counter()
    for tags in moved.values():
        cls = {ATTR.get(t, ('?', ''))[0] for t in tags if t != 'see-dense'}
        classes['B' if 'B' in cls else ('?' if '?' in cls else 'A')] += 1
    row_class = {k: ('B' if 'B' in c else ('?' if '?' in c else 'A'))
                 for k, c in ((k, {ATTR.get(t, ('?', ''))[0] for t in tags if t != 'see-dense'}) for k, tags in moved.items())}
    return {'rows': len(rows), 'moved': len(moved), 'movedRows': row_class, 'rowClass': dict(classes), 'tags': dict(counts),
            'semantic': {k: t for k, t in moved.items() if any(ATTR.get(x, ('?',))[0] != 'A' and x != 'see-dense'
                                                                for x in t)}}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--base', required=True)
    ap.add_argument('--final', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--mid', action='append', default=[],
                    help='<tag>=<dump dir> of an intermediate first-parent merge render, in chain order (BP-R259b/d)')
    ap.add_argument('--prev', help='the previous final dump (the last re-capture): every render row that moved '
                    'since it needs a NEW_SINCE_PREV tag')
    args = ap.parse_args()
    mir = classify_mir(args.base, args.final, [tuple(x.split('=', 1)) for x in args.mid])
    dense = {g: classify_dense(args.base, args.final, g) for g in ('t3-7', 't4-11d')}
    if args.prev:
        since_prev(args.prev, args.final, 't4-5', mir)
        for g, rows in dense.items():
            since_prev(args.prev, args.final, g, rows)
    report = {}
    for g, label in CLASS_OF_GROUP.items():
        report[label] = summarize(label, {k: t for k, t in mir.items() if k.startswith(g + '/')})
    report['MirRenumbering t4-5 (all rows)'] = summarize('t4-5', mir)
    for g in ('t3-7', 't4-11d'):
        report[f'Dense/Pathology {g}'] = summarize(g, dense[g])
    for label, rows in classify_captures(args.base, args.final).items():
        report[label] = summarize(label, rows)
    json.dump({'attribution': ATTR, 'classes': report}, open(args.out, 'w', encoding='utf-8'), indent=1)
    unattributed = 0
    for label, s in report.items():
        print(f"{label}: rows {s['rows']}, moved {s['moved']}, by class {s['rowClass']}")
        for t, n in sorted(s['tags'].items(), key=lambda x: -x[1]):
            cls = ATTR.get(t, ('?', 'UNATTRIBUTED'))[0] if not t.startswith('UNATTRIBUTED') else '?'
            print(f'    {n:4} [{cls}] {t}')
            if cls == '?' and t != 'see-dense':
                unattributed += n
    print(f'UNATTRIBUTED tags: {unattributed}')
    EXIT[0] = 1 if unattributed else 0


if __name__ == '__main__':
    sys.setrecursionlimit(200000)
    threading.stack_size(256 * 1024 * 1024 - 4096)
    worker = threading.Thread(target=main)
    worker.start()
    worker.join()
    sys.exit(EXIT[0])
