# INT-B4 D (M-F3): attributes a traced C11 refusal's sampled thread time to compiler phases.
# Input: a Speedscope JSON (sampled or evented profiles) from `buk.ps1 measure -Trace`. Output: inclusive sampled time per
# named phase marker (a sample counts for a marker when any frame of its stack matches it),
# over all threads, plus the top self frames. Phase markers are matched in priority order to
# also give an exclusive partition (first match from the leaf side wins).
import json, sys, collections, re
path = sys.argv[1]
d = json.load(open(path, encoding='utf-8'))
frames = [f['name'] for f in d['shared']['frames']]
markers = [
  ('Relations.solve (borrow relation solver)', r'Buk\.Mir\.Relations\.solve|Relations\.solve'),
  ('BorrowSolve (relation input / boundary loans)', r'Buk\.Mir\.BorrowSolve\.'),
  ('MirBorrow / boundary verification', r'Buk\.Mir\.MirBorrow\.'),
  ('MirFlowVerification', r'Buk\.Mir\.MirFlowVerification\.'),
  ('MirVerification', r'Buk\.Mir\.MirVerification\.'),
  ('MIR (other)', r'Buk\.Mir\.'),
  ('Semantics / binding', r'Buk\.Semantics\.'),
  ('Codegen / LLVM', r'Buk\.Codegen\.|Buk\.Backend\.'),
  ('GC', r'GC|gc_heap|WKS::|SVR::'),
]
comp = [(n, re.compile(p)) for n, p in markers]
incl = collections.Counter(); excl = collections.Counter(); selfc = collections.Counter(); total = 0.0
def account(names, w):
    global total
    # dotnet-sampled-thread-time marks on-CPU samples with a CPU_TIME leaf; waiting threads
    # (UNMANAGED_CODE_TIME, BLOCKED_TIME) are excluded so the partition is compiler CPU work.
    if not names or names[-1] != 'CPU_TIME': return
    total += w
    hit = set()
    for n, rx in comp:
        if any(rx.search(x) for x in names): hit.add(n)
    for n in hit: incl[n] += w
    chosen = 'other'
    for x in reversed(names[:-1]):
        m = next((n for n, rx in comp if rx.search(x)), None)
        if m: chosen = m; break
    excl[chosen] += w
    if len(names) > 1: selfc[names[-2]] += w
for prof in d['profiles']:
    if prof.get('type') == 'sampled':
        for stack, w in zip(prof['samples'], prof['weights']): account([frames[i] for i in stack], w)
    elif prof.get('type') == 'evented':
        stack = []; last = prof['startValue']
        for ev in prof['events']:
            if stack and ev['at'] > last: account([frames[i] for i in stack], ev['at'] - last)
            last = ev['at']
            if ev['type'] == 'O': stack.append(ev['frame'])
            elif stack: stack.pop()
unit = d['profiles'][0].get('unit', '?')
print(f'total on-CPU {total:.0f} {unit} over {len(d["profiles"])} threads')
print('inclusive:')
for n, _ in markers: print(f'  {n:50s} {incl[n]:12.0f} {100*incl[n]/total:6.1f}%')
print('exclusive (leaf-most marker):')
for n, v in excl.most_common(): print(f'  {n:50s} {v:12.0f} {100*v/total:6.1f}%')
print('top self frames:')
for n, v in selfc.most_common(12): print(f'  {v:12.0f} {100*v/total:6.1f}%  {n[:110]}')
