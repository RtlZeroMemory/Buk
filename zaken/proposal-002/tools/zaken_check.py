#!/usr/bin/env python3
"""Zaken design checker: X-1 (IDs, decisions, links), X-4 (budget recount), X-7 (array spellings), X-3 markers.

Usage: python zaken_check.py [--root DIR] [--strict] [--quiet]
  --root    directory holding the design documents (default: this file's parent's parent)
  --strict  also fail on inline-code prefix array spellings and on Zaken code blocks without a corpus marker
Exit code 0 when no errors. Output is plain text; counts are newline-based and reproducible.
"""
import argparse, os, re, sys

ID_DEF = re.compile(r'^\|\s*\**((?:INV|REQ|DEL|FAIL)-[A-Z0-9]+-[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*)\**(?:\s*\([^)|]*\))?\s*\|')
ID_REF = re.compile(r'(?<![\w-])((?:INV|REQ|DEL|FAIL)-[A-Z0-9]+-[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*)(?![\w*])')
D_DEF = re.compile(r'^\|\s*\**(D-Q\d+|D-\d+)\**\s*\|')
D_REF = re.compile(r'(?<![\w-])(D-Q\d+|D-\d+)(?![\w-])')
LINK = re.compile(r'\[[^\]\n]*\]\(([^)\s]+)\)')
FENCE = re.compile(r'^(\s*)```+\s*([A-Za-z0-9_+-]*)')
# a bracket group at the start of a type, followed by a type: []T  [N]T  [K]change T  [*]T  [*:0]T  [16][16]u8
PREFIX_ARRAY = re.compile(r'(?<![\w\])>.\'"])\[(?:\d+|[A-Z_][A-Za-z0-9_]*|_|\*(?::0)?)?\](?=\s?(?:[A-Za-z_?*(\[]))')
CORPUS_MARK = re.compile(r'^\s*//\s*corpus:\s*(accept|parse|reject\s+ZK\d{4}(?:\s*,\s*ZK\d{4})*)\b')
ZAKEN_LANGS = {'zaken', 'zk'}
BUDGETS = {'reserved keywords': 36, 'intrinsic identities': 25, 'lang-item identities': 20, 'view rules': 30}


def md_files(root):
    for d, dirs, files in os.walk(root):
        dirs[:] = [x for x in dirs if not x.startswith('.') and x not in ('node_modules', 'target')]
        for f in files:
            if f.endswith('.md'):
                yield os.path.join(d, f)


def read(p):
    with open(p, encoding='utf-8') as fh:
        return fh.read()


def split_blocks(text):
    """Yield (kind, lang, start_line, lines) where kind is 'code' or 'prose'."""
    lines = text.split('\n')
    i, buf, start = 0, [], 1
    while i < len(lines):
        m = FENCE.match(lines[i])
        if m:
            if buf:
                yield ('prose', '', start, buf)
            lang, body, s = m.group(2).lower(), [], i + 2
            i += 1
            while i < len(lines) and not lines[i].strip().startswith('```'):
                body.append(lines[i])
                i += 1
            yield ('code', lang, s, body)
            i += 1
            buf, start = [], i + 1
            continue
        buf.append(lines[i])
        i += 1
    if buf:
        yield ('prose', '', start, buf)


def load_allowlist(root):
    """Allowlist lines are `path-suffix: substring` (or `*: substring`) in tools/respell-allowlist.txt and
    tools/respell-allowlist.d/*.txt; each marks a foreign or historical quote that keeps a prefix spelling."""
    d = os.path.join(root, 'tools', 'respell-allowlist.d')
    paths = [os.path.join(root, 'tools', 'respell-allowlist.txt')]
    if os.path.isdir(d):
        paths += [os.path.join(d, f) for f in sorted(os.listdir(d)) if f.endswith('.txt')]
    out = []
    for p in (x for x in paths if os.path.exists(x)):
        for l in read(p).split('\n'):
            l = l.strip()
            if l and not l.startswith('#') and ':' in l:  # `file:` alone allowlists the whole file
                f, sub = l.split(':', 1)
                out.append((f.strip().replace('\\', '/'), sub.strip()))
    return out


def allowed(rel, line, allow):
    return any((f == '*' or rel.endswith(f)) and sub in line for f, sub in allow)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--root', default=os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    ap.add_argument('--strict', action='store_true')
    ap.add_argument('--quiet', action='store_true')
    a = ap.parse_args()
    root = os.path.abspath(a.root)
    errors, warns = [], []
    files = sorted(md_files(root))
    texts = {p: read(p) for p in files}

    def rel(p):
        return os.path.relpath(p, root).replace('\\', '/')

    allow = load_allowlist(root)

    # ---- X-1: IDs defined once; references resolve
    defs = {}
    for p, t in texts.items():
        for n, l in enumerate(t.split('\n'), 1):
            m = ID_DEF.match(l)
            if m:
                defs.setdefault(m.group(1), []).append(f'{rel(p)}:{n}')
    for k, v in defs.items():
        if len(v) > 1:
            errors.append(f'X-1 duplicate definition {k}: {", ".join(v)}')
    refs = {}
    for p, t in texts.items():
        for n, l in enumerate(t.split('\n'), 1):
            dm = ID_DEF.match(l)
            for m in ID_REF.finditer(l):
                if dm and m.start(1) == l.find(dm.group(1)):
                    continue
                refs.setdefault(m.group(1), []).append(f'{rel(p)}:{n}')
    for k, v in sorted(refs.items()):
        if k not in defs:
            more = f' (+{len(v) - 1})' if len(v) > 1 else ''
            errors.append(f'X-1 undefined ID {k} referenced at {v[0]}{more}')
    unref = [k for k in defs if k not in refs]

    # ---- X-1: decision IDs
    rec = [p for p in files if os.path.basename(p) in ('17-open-questions.md', 'decision-record.md')]
    ddefs = {}
    for p in rec:
        for n, l in enumerate(texts[p].split('\n'), 1):
            m = D_DEF.match(l)
            if m:
                ddefs.setdefault(m.group(1), []).append(f'{rel(p)}:{n}')
    for k, v in ddefs.items():
        if len(v) > 1:
            errors.append(f'X-1 duplicate decision {k}: {", ".join(v)}')
    for p, t in texts.items():
        if '/research/' in '/' + rel(p):
            continue  # research/ quotes Buk's own D-numbered decisions
        for n, l in enumerate(t.split('\n'), 1):
            for m in D_REF.finditer(l):
                if rec and m.group(1) not in ddefs:
                    errors.append(f'X-1 undefined decision {m.group(1)} at {rel(p)}:{n}')

    # ---- X-1: relative links resolve (prose only; code spans and blocks are not links)
    for p, t in texts.items():
        prose = [(s + k, l) for kind, _, s, body in split_blocks(t) if kind == 'prose' for k, l in enumerate(body)]
        for n, l in prose:
            l = re.sub(r'`[^`\n]*`', '', l)
            for m in LINK.finditer(l):
                tgt = m.group(1)
                if re.match(r'^[a-z]+:', tgt) or tgt.startswith('#'):
                    continue
                path = tgt.split('#', 1)[0]
                if path and not os.path.exists(os.path.normpath(os.path.join(os.path.dirname(p), path))):
                    errors.append(f'X-1 broken link {tgt} at {rel(p)}:{n}')

    # ---- X-7 / X-3: Zaken code blocks and inline spans
    zblocks, unmarked, inline_hits = 0, [], []
    for p, t in texts.items():
        r = rel(p)
        for kind, lang, s, body in split_blocks(t):
            if kind == 'code' and lang in ZAKEN_LANGS:
                zblocks += 1
                first = next((x for x in body if x.strip()), '')
                if not CORPUS_MARK.match(first):
                    unmarked.append(f'{r}:{s}')
                for k, l in enumerate(body):
                    code = l.split('//', 1)[0]
                    if PREFIX_ARRAY.search(code) and not allowed(r, l, allow):
                        errors.append(f'X-7 prefix array spelling in Zaken code at {r}:{s + k}: {l.strip()[:90]}')
            elif kind == 'prose':
                for k, l in enumerate(body):
                    for span in re.findall(r'`([^`\n]+)`', l):
                        if PREFIX_ARRAY.search(span) and not allowed(r, l, allow):
                            inline_hits.append(f'{r}:{s + k}: `{span[:60]}`')
    html = [os.path.join(d, f) for d, _, fs in os.walk(root) for f in fs if f.endswith('.html')]
    for p in html:
        t = read(p)
        r = rel(p)
        for m in re.finditer(r'<code data-lang="zaken">(.*?)</code>', t, flags=re.S):
            body = re.sub(r'<[^>]+>', '', m.group(1)).replace('&lt;', '<').replace('&gt;', '>').replace('&amp;', '&')
            ln = t.count('\n', 0, m.start()) + 1
            for k, l in enumerate(body.split('\n')):
                if PREFIX_ARRAY.search(l.split('//', 1)[0]) and not allowed(r, l, allow):
                    errors.append(f'X-7 prefix array spelling in deck Zaken code at {r}:{ln + k}: {l.strip()[:90]}')
    (errors if a.strict else warns).extend(f'X-7 prefix array spelling in inline code at {h}' for h in inline_hits)
    (errors if a.strict else warns).extend(f'X-3 Zaken block without corpus marker at {u}' for u in unmarked)

    # ---- X-4: budget recount
    counts = {}

    def doc(suffix):
        return next((p for p in files if p.replace('\\', '/').endswith(suffix)), None)

    syn, std, bck = doc('design/02-syntax.md'), doc('design/12-std.md'), doc('design/06-borrowck.md')
    if syn:
        counts['reserved keywords'] = len(set(re.findall(r'\bKw([A-Z][A-Za-z]+)\b', texts[syn])))
    if std:
        counts['intrinsic identities'] = len(set(re.findall(r'^\| (I\d+) \|', texts[std], flags=re.M)))
        counts['lang-item identities'] = len(set(re.findall(r'^\| (L\d+) \|', texts[std], flags=re.M)))
    if bck:
        counts['view rules'] = len(set(re.findall(r'^\| (R\d+) \| \*\*', texts[bck], flags=re.M)))
    for k, v in counts.items():
        if v > BUDGETS[k]:
            errors.append(f'X-4 budget exceeded: {k} {v} > {BUDGETS[k]}')

    # ---- report
    print(f'zaken_check: {len(files)} Markdown files, {len(html)} HTML files under {root}')
    print(f'  IDs defined: {len(defs)}; referenced: {len(refs)}; defined but never referenced: {len(unref)}')
    print(f'  decisions defined: {len(ddefs)}')
    print(f'  Zaken code blocks: {zblocks}; without corpus marker: {len(unmarked)}; '
          f'inline prefix spellings: {len(inline_hits)}')
    print('  budgets: ' + '; '.join(f'{k} {v}/{BUDGETS[k]}' for k, v in counts.items()))
    if not a.quiet:
        for w in warns:
            print('  warn: ' + w)
    for e in errors:
        print('  ERROR: ' + e)
    print(f'zaken_check: {len(errors)} error(s), {len(warns)} warning(s)')
    return 1 if errors else 0


if __name__ == '__main__':
    sys.exit(main())
