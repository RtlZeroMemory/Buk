import re, collections, sys
t = open(sys.argv[1]).read().split('== corpus-run')[1].split('\n{')[0]
cur = None
own = collections.Counter(); dirs = collections.Counter(); nviewf = collections.Counter(); multi = collections.Counter()
recs = []
for l in t.split('\n'):
    m = re.match(r'(VIEW|OWNED) (\w+) (\w+) (\S+):(\d+) fields=(\d+)', l)
    if m:
        cur = [m.group(1), m.group(4), [], m.group(3)]; recs.append(cur); continue
    if l.startswith('    ') and cur:
        cur[2].append(l.strip())
for r in recs:
    p = r[1].replace('\\', '/')
    d = p.split('/run/')[1].split('/')[0]
    dirs[(d, r[0])] += 1
    nviewf[(r[0], min(len(r[2]), 3))] += 1
    for f in r[2]:
        ty = f.split(':', 2)[2]
        m = re.search(r'\b(Span|MutableSpan|View|MutView|StringView|OsStringView|CStr)\b', ty)
        own[(r[0], m.group(1))] += 1
print('by dir', sorted(dirs.items(), key=lambda x: -x[1])[:40])
print('by type', sorted(own.items(), key=lambda x: -x[1]))
print('n view fields', sorted(nviewf.items()))
