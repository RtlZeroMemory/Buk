#!/usr/bin/env python3
"""Merge the writers' disposition matrices (.wave/matrix/*.md) into one table for the fix report.

Usage: python merge_matrix.py --matrix-dir DIR --out FILE
Rows are table lines `| ID | Disposition | Where changed | Evidence | Gate |`. Each row gains a Writer column.
Rows sort by backlog order: X, R1..R15 (numeric), M, OD, MIG, F (round 3), A (ffi amendments), REQ, NEW.
"""
import argparse, os, re

ORDER = ['X', 'R', 'M', 'OD', 'MIG', 'F', 'P3', 'OI', 'A', 'REQ', 'RQ', 'NEW']


def key(i):
    m = re.match(r'([A-Z]+[0-9]*?)-?(\d+)?(?:-(\d+))?', i)
    head = re.match(r'[A-Z]+', i).group(0) if re.match(r'[A-Z]+', i) else 'ZZ'
    rank = ORDER.index(head) if head in ORDER else len(ORDER)
    nums = [int(x) for x in re.findall(r'\d+', i)[:3]]
    return (rank, nums, i)


ap = argparse.ArgumentParser()
ap.add_argument('--matrix-dir', required=True)
ap.add_argument('--out', required=True)
a = ap.parse_args()
rows, counts = [], {}
for f in sorted(os.listdir(a.matrix_dir)):
    if not f.endswith('.md'):
        continue
    writer = f[:-3]
    for l in open(os.path.join(a.matrix_dir, f), encoding='utf-8').read().split('\n'):
        if not l.startswith('|') or re.match(r'^\|\s*(ID|-{3})', l):
            continue
        cells = [c.strip() for c in l.strip().strip('|').split('|')]
        if not cells or not cells[0] or cells[0].startswith('---'):
            continue
        rid = re.sub(r'[*`]', '', cells[0])
        disp = cells[1] if len(cells) > 1 else ''
        d = re.sub(r'[*`]', '', disp).split()[0] if disp else ''
        counts[d] = counts.get(d, 0) + 1
        rows.append((key(rid), rid, writer, cells))
rows.sort(key=lambda r: r[0])
out = ['| ID | Writer | Disposition | Where changed | Evidence | Gate if deferred |', '| --- | --- | --- | --- | --- | --- |']
for _, rid, writer, c in rows:
    c = (c + [''] * 5)[:5]
    out.append(f'| {rid} | {writer} | {c[1]} | {c[2]} | {c[3]} | {c[4]} |')
summary = ', '.join(f'{k or "(blank)"} {v}' for k, v in sorted(counts.items(), key=lambda x: -x[1]))
open(a.out, 'w', encoding='utf-8', newline='\n').write(f'{len(rows)} rows. By disposition: {summary}.\n\n' + '\n'.join(out) + '\n')
print(f'merge_matrix: {len(rows)} rows; {summary}')
