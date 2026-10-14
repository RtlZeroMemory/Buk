# INT-C2 Step 3.4 native: per package, the defined external symbols of the base single object
# versus the union over the head's partition objects (support + buckets), with llvm-nm.
# Expected under CS-NATIVE2: base set == head set minus the shared `__buk_helper_*` support
# helpers (module-private in the single object, cross-object symbols in the partition set);
# every head symbol defined exactly once across the set; undefined references that no object of
# the set defines are compared the same way.
import subprocess, json, re, collections
from pathlib import Path

root = Path('F:/Buk-worktrees/perf-parallel-001/.buk/int-c2')
NM = 'C:/Program Files/LLVM/bin/llvm-nm.exe'

def nm(path, flags):
    out = subprocess.run([NM, *flags, '--format=just-symbols', str(path)], capture_output=True, text=True, check=True).stdout
    return [s for s in out.split() if s]

def family(directory):
    groups = collections.defaultdict(list)
    for p in directory.glob('out~*.obj'):
        name = re.sub(r'\.(bucket-\d{3}|support)\.obj$|\.obj$', '', p.name[4:])
        groups[name].append(p)
    return groups

result, problems = {}, []
for case in sorted(p.name for p in (root / 'llvm-base').iterdir()):
    b, h = family(root / 'llvm-base' / case), family(root / 'llvm-head' / case)
    if set(b) != set(h):
        problems.append((case, 'package set', sorted(set(b) ^ set(h))))
    # Private LLVM definitions get no COFF symbol, so the base object cannot list them; the base
    # module text names them (`define private` / private globals).
    rawb = (root / 'llvm-base' / case / 'raw.ll').read_text(encoding='utf-8')
    private = set(re.findall(r'^define private [^@]*@([-\w.$]+)\(', rawb, re.M)) | set(re.findall(r'^@([-\w.$]+) = private ', rawb, re.M))
    for pkg in sorted(set(b) & set(h)):
        bdef = set(); hdef = collections.Counter(); bund = set(); hund = set(); blocal = set()
        for p in b[pkg]:
            bdef |= set(nm(p, ['--defined-only', '--extern-only'])); bund |= set(nm(p, ['--undefined-only'])); blocal |= set(nm(p, ['--defined-only'])) | private
        for p in h[pkg]:
            hdef.update(nm(p, ['--defined-only', '--extern-only'])); hund |= set(nm(p, ['--undefined-only']))
        # MSVC floating-point constant pools (`__real@`/`__xmm@`) are selectany COMDAT symbols that
        # every object needing them carries; the linker keeps one.
        dup = sorted(s for s, n in hdef.items() if n > 1 and not s.startswith(('__buk_lit_', '__real@', '__xmm@', '__ymm@')))
        hset = set(hdef)
        helpers = {s for s in hset if s.startswith('__buk_helper_')}
        bhelpers = {s for s in bdef if s.startswith('__buk_helper_')}
        added_all = hset - bdef - helpers
        madeExternal = added_all & blocal
        added = added_all - blocal
        removed = bdef - hset - bhelpers
        hext = hund - hset
        bext = bund - bdef
        row = {'objects': len(h[pkg]), 'baseDefined': len(bdef), 'headDefined': len(hset), 'headHelpers': len(helpers), 'madeExternal': len(madeExternal),
               'baseHelpers': len(bhelpers), 'addedNonHelper': sorted(added), 'removedNonHelper': sorted(removed),
               'duplicateDefinitions': dup,
               'externalRefsAdded': sorted(hext - bext), 'externalRefsRemoved': sorted(bext - hext)}
        result[f'{case}/{pkg}'] = row
        if added or removed or dup or row['externalRefsAdded'] or row['externalRefsRemoved']:
            problems.append((f'{case}/{pkg}', {k: v[:5] for k, v in row.items() if isinstance(v, list) and v}))
(root / 'obj-compare.json').write_text(json.dumps({'rows': result, 'problems': problems}, indent=1))
print(len(result), 'package object sets;', len(problems), 'with differences')
for p in problems[:20]: print(p)
