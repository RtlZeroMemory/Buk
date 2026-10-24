"""BORROW-CLOSEOUT-002 C9 IO-1 re-pin (CO-R82 condition 3).

usage: python c9-io1-repin.py <corpus-log> [--apply] [--attribution <out.md>]

Reads the log of one corpus run (`buk.ps1 test -Filter Category=Corpus`), takes every failed case
whose only difference from its header is the position of expected diagnostics (the same codes with
the same counts), and rewrites the positions of its `// expect-error: ID @ ...` lines to the
reported ones (code-only lines stay). Any other failure (a code or count difference, an internal
error, a run case) stops the script with exit 1 before anything is written: a verdict move is
never re-pinned. Without --apply it only lists the moves. --attribution writes one line per moved
header (`case: ID old -> new, IO-1`).
"""
import collections, re, sys

args = sys.argv[1:]
if not args:
    sys.exit(__doc__)
log = args[0]
apply = '--apply' in args
attribution = args[args.index('--attribution') + 1] if '--attribution' in args else None

text = open(log, encoding='utf-8', errors='replace').read()
failed = re.findall(r'^\s+Failed Buk\.Tests\.CorpusTests\d+\.corpus case\(path: "([^"]+)"', text, re.M)
blocks = re.split(r'System\.Exception : ', text)[1:]

DIAG = re.compile(r'^\s+([A-Z]+\d+)(?: @ (\S+?))?(?:: .*)?$')


def parse(block):
    head = block.split('\n', 1)[0]
    m = re.match(r'(\S+\.buk): diagnostics differ from the header', head)
    if not m:
        return None
    path = m.group(1)
    expected, actual, mode = [], [], None
    for line in block.split('\n')[1:]:
        if line.startswith('expected:'):
            mode = expected
            continue
        if line.startswith('actual:'):
            mode = actual
            continue
        if 'Stack Trace' in line or line.strip().startswith('at '):
            break
        if mode is None:
            continue
        d = DIAG.match(line)
        if d:
            mode.append((d.group(1), d.group(2)))
    return path, expected, actual


cases = {}
for block in blocks:
    parsed = parse(block)
    if parsed:
        cases[parsed[0]] = parsed

problems = []
moves = []
for full in failed:
    key = next((k for k in cases if k.startswith(full.rstrip('·').rstrip('"'))), None)
    if key is None:
        problems.append(f'{full}: failed without a header difference (not a position move)')
        continue
    path, expected, actual = cases[key]
    codes_expected = collections.Counter(code for code, _ in expected)
    codes_actual = collections.Counter(code for code, _ in actual)
    if codes_expected != codes_actual:
        problems.append(f'{path}: codes or counts differ {dict(codes_expected)} -> {dict(codes_actual)}')
        continue
    moves.append((path, expected, actual))


def position(value):
    # 'src/main.buk:12:5' or '12:5' -> sortable (file, line, col)
    parts = value.split(':')
    line, col = int(parts[-2]), int(parts[-1])
    file = ':'.join(parts[:-2])
    return (file, line, col)


def header_position(value, main_file):
    file, line, col = position(value)
    return f'{line}:{col}' if file in ('', main_file) else value


if problems:
    print('STOP: not position-only moves:')
    for p in problems:
        print('  ' + p)
    sys.exit(1)

lines_out = []
for path, expected, actual in moves:
    source = 'tests/corpus/' + path
    main_file = 'src/main.buk'
    content = open(source, encoding='utf-8', newline='').read()
    by_code_actual = collections.defaultdict(list)
    for code, pos in actual:
        by_code_actual[code].append(pos)
    header = re.compile(r'^(// expect-error: ([A-Z]+\d+) @ )(\S+)(.*)$', re.M)
    headers = [(m.start(), m.end(), m.group(2), m.group(3)) for m in header.finditer(content)]
    by_code_headers = collections.defaultdict(list)
    for start, end, code, pos in headers:
        by_code_headers[code].append((start, end, pos))
    edits = []
    for code, hs in by_code_headers.items():
        acts = sorted((p for p in by_code_actual[code] if p), key=position)
        hs_sorted = sorted(hs, key=lambda h: position(h[2]))
        if len(acts) < len(hs_sorted):
            print(f'STOP: {path}: {code} has {len(hs_sorted)} positioned headers but {len(acts)} reports')
            sys.exit(1)
        # Positioned headers take the reports not already matched by an unchanged header.
        remaining = list(acts)
        unchanged = []
        for h in hs_sorted:
            cand = header_position(h[2], main_file)
            match = next((a for a in remaining if header_position(a, main_file) == cand), None)
            if match is not None:
                remaining.remove(match)
                unchanged.append(h)
        changed = [h for h in hs_sorted if h not in unchanged]
        for h, a in zip(changed, remaining):
            new = header_position(a, main_file)
            edits.append((h[0], h[1], code, h[2], new))
    edits.sort(reverse=True)
    for start, end, code, old, new in edits:
        m = header.match(content, start)
        content = content[:start] + m.group(1) + new + m.group(4) + content[m.end():]
        lines_out.append(f'- `{path}`: {code} {old} -> {new}, IO-1')
    if apply:
        open(source, 'w', encoding='utf-8', newline='').write(content)

print('\n'.join(lines_out) if lines_out else 'no position moves')
if attribution:
    open(attribution, 'w', encoding='utf-8').write('\n'.join(lines_out) + '\n')
