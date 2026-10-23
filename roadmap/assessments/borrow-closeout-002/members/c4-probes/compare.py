# C4 scratch: compare two probe result files by (probe, mode); print verdict changes.
import re, sys
def load(p):
    d = {}
    for line in open(p, encoding='utf-8', errors='replace'):
        m = re.match(r'^(\S+) \[(\w)\] (ACCEPT run=\S+|REJECT [A-Z0-9,]*)(?: :: (\S+))?', line)
        if m:
            d[(m.group(1), m.group(2))] = (m.group(3).strip() + ' ' + (m.group(4) or '')).strip()
    return d
a, b = load(sys.argv[1]), load(sys.argv[2])
same = 0
for k in sorted(set(a) | set(b)):
    if k[1] != 'n':
        continue
    if a.get(k) != b.get(k):
        print(f'{k[0]}: {a.get(k)} -> {b.get(k)}')
    else:
        same += 1
print(f'unchanged {same}')
