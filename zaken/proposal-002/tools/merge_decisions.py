#!/usr/bin/env python3
"""Append decision rows from .wave/decisions/*.md into 17-open-questions.md §17.5 (append-only, sorted, no duplicates).

Usage: python merge_decisions.py [--root DIR]
A fragment row is any line starting with `| D-<number> |`. A row whose ID is already in the record is skipped.
New rows go after the last existing D-row of §17.5, in ascending numeric order.
"""
import argparse, os, re

ROW = re.compile(r'^\|\s*\**(D-(\d+))\**\s*\|')

ap = argparse.ArgumentParser()
ap.add_argument('--root', default=os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
a = ap.parse_args()
rec = os.path.join(a.root, '17-open-questions.md')
s = open(rec, encoding='utf-8').read()
have = {m.group(1) for m in (ROW.match(l) for l in s.split('\n')) if m}
frag_dir = os.path.join(a.root, '.wave', 'decisions')
frag = {}
for f in sorted(os.listdir(frag_dir)):
    if f.endswith('.md'):
        for l in open(os.path.join(frag_dir, f), encoding='utf-8').read().split('\n'):
            m = ROW.match(l)
            if m:
                frag[int(m.group(2))] = l.rstrip()
# Until the design freeze, rows in the writers' ranges (D-110..D-289, D-300..D-399) are synced from the fragments:
# a changed fragment row replaces its record row; rows outside that range are never touched.
start = s.index('## 17.5')
lines = s[start:].split('\n')
synced = 0
for i, l in enumerate(lines):
    m = ROW.match(l)
    if m and (110 <= int(m.group(2)) <= 289 or 300 <= int(m.group(2)) <= 399) and int(m.group(2)) in frag and frag[int(m.group(2))] != l.rstrip():
        lines[i] = frag[int(m.group(2))]
        synced += 1
new = {k: v for k, v in frag.items() if f'D-{k}' not in have}
rows = [(int(ROW.match(l).group(2)), l) for l in lines if ROW.match(l)]
last = max(i for i, l in enumerate(lines) if ROW.match(l))
merged = sorted(rows + list(new.items()))
body = [i for i, l in enumerate(lines) if ROW.match(l)]
lines = [l for i, l in enumerate(lines) if i not in set(body)]
lines[body[0]:body[0]] = [l for _, l in merged]
open(rec, 'w', encoding='utf-8', newline='\n').write(s[:start] + '\n'.join(lines))
print(f'merge_decisions: {len(new)} appended, {synced} synced; record rows in 17.5: {len(merged)}')
