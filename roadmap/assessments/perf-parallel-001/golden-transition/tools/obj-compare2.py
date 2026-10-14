# INT-C2 (REV-LLVM recheck3 F1): llvm-nm base-vs-head symbol comparison for the native golden
# object sets objects.json did not cover: t2-1 (ImportFacts), t3-13 (WireClosure), t1-11 o2 bsum
# and the t1-7 files. Kept test artifacts are matched to their golden case by file hashes (base
# artifacts against the old fixtures at 2d5e2a3bb, head artifacts against the recaptured ones).
import hashlib, json, re, subprocess, collections
from pathlib import Path

wt = Path('F:/Buk-worktrees/perf-parallel-001')
base_art = Path('F:/Buk-worktrees/perf-parallel-001-int-diagbase/.buk/test-artifacts')
head_art = wt / '.buk/test-artifacts'
NM = 'C:/Program Files/LLVM/bin/llvm-nm.exe'

def fixture(rev, name):
    text = subprocess.run(['git', '-C', str(wt), 'show', f'{rev}:tests/fixtures/perf-parity/{name}.json'], capture_output=True, text=True, check=True).stdout
    return {k: v for k, v in json.loads(text).items() if not k.startswith('#')}

def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()

def cases(golden):
    by = collections.defaultdict(dict)
    for k, v in golden.items():
        case, _, name = k.rpartition('/')
        by[case][name.split('#')[0]] = v
    return by

def match(dirs, golden_cases):
    found = {}
    for d in dirs:
        for out in [x for x in [d, *d.rglob('*')] if x.is_dir()]:
            if not any(p.suffix in ('.obj', '.exe') for p in out.iterdir()): continue
            files = {p.name: sha(p) for p in out.iterdir() if p.suffix in ('.obj', '.exe')}
            if not files: continue
            for case, rows in golden_cases.items():
                hits = [f for f in files if rows.get(f) == files[f]]
                if hits and len(hits) == len([f for f in files if f in rows]) and any(f.endswith('.exe') or f.endswith('.obj') for f in hits):
                    if all(f in files for f in rows if f.endswith(('.obj', '.exe'))):
                        found.setdefault(case, out)
    return found

def nm(p, flags):
    return [s for s in subprocess.run([NM, *flags, '--format=just-symbols', str(p)], capture_output=True, text=True, check=True).stdout.split() if s]

def family(out):
    groups = collections.defaultdict(list)
    for p in out.glob('*.obj'):
        groups[re.sub(r'\.(bucket-\d{3}|support)\.obj$|\.obj$', '', p.name)].append(p)
    return groups

# Formerly module-private definitions that a partition set must make object-external: private
# functions (__buk_<pkg8>_<fn64>) and async initializers with their cancel functions.
PRIVATE_FN = re.compile(r'^(__buk_[0-9a-f]{8}_[0-9a-f]{64}|__buk_async_init_[0-9a-f]{64}_[0-9a-f]{64}(_cancel)?)$')
result, problems, unmatched = {}, [], {}
for fam, prefixes in [('t2-1', ['import-facts-parity', 'import-facts-build', 'tracked-Rift', 'tracked-Weave', 'tracked-bsum']), ('t3-13', ['wire-closure-parity']), ('t1-11', ['tracked-bsum'])]:
    old, new = cases(fixture('2d5e2a3bb', fam)), cases(fixture('HEAD', fam))
    if fam == 't1-11':
        old = {k: v for k, v in old.items() if k.startswith('o2/')}; new = {k: v for k, v in new.items() if k.startswith('o2/')}
    bdirs = [d for d in base_art.iterdir() if any(d.name.startswith(p) for p in prefixes)]
    hdirs = [d for d in head_art.iterdir() if any(d.name.startswith(p) for p in prefixes)]
    bm, hm = match(bdirs, old), match(hdirs, new)
    unmatched[fam] = {'baseCases': len(old), 'baseMatched': len(bm), 'headCases': len(new), 'headMatched': len(hm),
                      'notCompared': sorted(set(old) - (set(bm) & set(hm)))}
    for case in sorted(set(bm) & set(hm)):
        B, H = family(bm[case]), family(hm[case])
        for stem in sorted(set(B) | set(H)):
            if stem not in B or stem not in H:
                problems.append((fam, case, stem, 'stem')); continue
            bdef, bund = set(), set()
            for p in B[stem]:
                bdef |= set(nm(p, ['--defined-only', '--extern-only'])); bund |= set(nm(p, ['--undefined-only']))
            hdef, hund = collections.Counter(), set()
            for p in H[stem]:
                hdef.update(nm(p, ['--defined-only', '--extern-only'])); hund |= set(nm(p, ['--undefined-only']))
            hset = set(hdef)
            helpers = {s for s in hset if s.startswith('__buk_helper_')}
            added = hset - bdef - helpers
            privates = {s for s in added if PRIVATE_FN.match(s)}
            other = added - privates
            removed = bdef - hset - {s for s in bdef if s.startswith('__buk_helper_')}
            dups = sorted(s for s, n in hdef.items() if n > 1)
            # Selectany COMDATs every object needing them carries: MSVC constant pools and the
            # content-named literals (__buk_lit_, linkonce_odr).
            pools = [s for s in dups if s.startswith(('__real@', '__xmm@', '__ymm@', '__buk_lit_'))]
            dup_other = [s for s in dups if s not in pools]
            refs = (hund - hset) ^ (bund - bdef)
            row = {'objects': len(H[stem]), 'baseExternal': len(bdef), 'headExternal': len(hset), 'sharedHelpers': len(helpers),
                   'formerlyPrivateFunctions': len(privates), 'otherAdded': sorted(other), 'removed': sorted(removed),
                   'constantPoolComdats': len(pools), 'otherDuplicates': dup_other, 'externalRefsChanged': sorted(refs)}
            result[f'{fam}/{case}/{stem}'] = row
            if other or removed or dup_other or refs:
                problems.append((fam, case, stem, {k: v[:4] for k, v in row.items() if isinstance(v, list) and v}))
out = {'sets': result, 'coverage': unmatched, 'problems': problems,
       'method': 'base artifacts (2d5e2a3bb worktree, kept) and head artifacts matched to golden cases by .obj/.exe hashes; llvm-nm defined-external and undefined symbols per package stem'}
(wt / '.buk/int-c2/objects-extra.json').write_text(json.dumps(out, indent=1))
print(len(result), 'sets;', len(problems), 'problems'); print(json.dumps(unmatched, indent=1)[:2500])
for p in problems[:10]: print(p)

# t1-7 (InterfaceRequest): the capture copies of every hashed file, base and head.
def flat_family(directory):
    groups = collections.defaultdict(list)
    for p in Path(directory).glob('*.obj'):
        groups[re.sub(r'\.(bucket-\d{3}|support)\.obj$|\.obj$', '', p.name)].append(p)
    return groups
B = flat_family(wt / '.buk/int-c2/native-base/interface2/files')
H = flat_family(wt / '.buk/int-c2/native-head/interface2/files')
for stem in sorted(set(B) | set(H)):
    if stem not in B or stem not in H:
        problems.append(('t1-7', stem, 'stem')); continue
    bdef = set().union(*[set(nm(p, ['--defined-only', '--extern-only'])) for p in B[stem]])
    bund = set().union(*[set(nm(p, ['--undefined-only'])) for p in B[stem]])
    hdef = collections.Counter(); hund = set()
    for p in H[stem]:
        hdef.update(nm(p, ['--defined-only', '--extern-only'])); hund |= set(nm(p, ['--undefined-only']))
    hset = set(hdef); helpers = {s for s in hset if s.startswith('__buk_helper_')}
    added = hset - bdef - helpers; privates = {s for s in added if PRIVATE_FN.match(s)}
    removed = bdef - hset - {s for s in bdef if s.startswith('__buk_helper_')}
    dups = [s for s, n in hdef.items() if n > 1 and not s.startswith(('__real@', '__xmm@', '__ymm@', '__buk_lit_'))]
    refs = (hund - hset) ^ (bund - bdef)
    row = {'objects': len(H[stem]), 'baseExternal': len(bdef), 'headExternal': len(hset), 'sharedHelpers': len(helpers),
           'formerlyPrivateFunctions': len(privates), 'otherAdded': sorted(added - privates), 'removed': sorted(removed),
           'otherDuplicates': dups, 'externalRefsChanged': sorted(refs)}
    result[f't1-7/{stem}'] = row
    if row['otherAdded'] or removed or dups or refs:
        problems.append(('t1-7', stem, {k: v[:4] for k, v in row.items() if isinstance(v, list) and v}))
out['sets'] = result; out['problems'] = problems
(wt / '.buk/int-c2/objects-extra.json').write_text(json.dumps(out, indent=1))
print('with t1-7:', len(result), 'sets;', len(problems), 'problems')
