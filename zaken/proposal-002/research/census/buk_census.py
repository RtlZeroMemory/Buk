"""Census of Buk struct/enum declarations whose fields hold view-kind types."""
import os, re, sys, json

VIEW_RE = re.compile(r'\b(Span|MutableSpan|View|MutView|StringView|OsStringView|Utf8View|TextView|CStr)\b(\[|\b)')
DECL_RE = re.compile(r'^\s*(?:@\w+(?:\([^)]*\))?\s+)*(?:(?:export|internal)\s+)?(view\s+)?(struct|enum|resource)\s+(\w+)')
FIELD_RE = re.compile(r'^\s*(?:(?:export|internal)\s+)?([A-Z]\w*)\s*:\s*([^;=]+?)\s*;')

def strip_comment(l):
    i = l.find('//')
    return l if i < 0 else l[:i]

def scan(path):
    out = []
    try:
        lines = open(path, encoding='utf-8', errors='replace').read().split('\n')
    except Exception:
        return out
    i = 0
    n = len(lines)
    while i < n:
        m = DECL_RE.match(strip_comment(lines[i]))
        if not m:
            i += 1
            continue
        is_view = bool(m.group(1))
        kind = m.group(2)
        name = m.group(3)
        start = i
        # collect body by brace matching
        depth = 0
        seen = False
        body = []
        j = i
        while j < n:
            l = strip_comment(lines[j])
            for ch in l:
                if ch == '{':
                    depth += 1; seen = True
                elif ch == '}':
                    depth -= 1
            body.append((j, l))
            if seen and depth <= 0:
                break
            if not seen and j > i + 3:
                break
            j += 1
        # fields at depth 1
        fields = []
        d = 0
        for (ln, l) in body:
            # handle single-line struct X { A: T; B: U; }
            if ln == start and '{' in l:
                inner = l[l.index('{')+1:]
                if '}' in inner:
                    inner = inner[:inner.rindex('}')]
                for part in inner.split(';'):
                    fm = re.match(r'\s*(?:export\s+|internal\s+)?([A-Z]\w*)\s*:\s*(.+)', part)
                    if fm:
                        fields.append((ln+1, fm.group(1), fm.group(2).strip()))
                d += l.count('{') - l.count('}')
                continue
            if d == 1:
                fm = FIELD_RE.match(l)
                if fm and 'func' not in l:
                    fields.append((ln+1, fm.group(1), fm.group(2).strip()))
                elif kind == 'enum':
                    # enum case payloads Case(T) or Case { A: T }
                    if VIEW_RE.search(l) and 'func' not in l:
                        fields.append((ln+1, '<case>', l.strip()))
            d += l.count('{') - l.count('}')
        viewfields = [f for f in fields if VIEW_RE.search(f[2]) and not f[2].lstrip().startswith('func')]
        out.append(dict(path=path, line=start+1, kind=kind, view=is_view, name=name,
                        nfields=len(fields), viewfields=viewfields))
        i = j + 1 if seen else i + 1
    return out

def walk(roots):
    res = []
    for r in roots:
        for dp, dn, fn in os.walk(r):
            for f in fn:
                if f.endswith('.buk'):
                    res += scan(os.path.join(dp, f))
    return res

if __name__ == '__main__':
    groups = {
        'lib': [r'F:\Buk\lib'],
        'dogfood': [r'F:\Buk\dogfood'],
        'showcase': [r'F:\Buk\showcase'],
        'corpus-run': [r'F:\Buk\tests\corpus\run'],
    }
    summary = {}
    for g, roots in groups.items():
        decls = walk(roots)
        withv = [d for d in decls if d['viewfields']]
        summary[g] = dict(decls=len(decls),
                          structs=sum(1 for d in decls if d['kind'] in ('struct','resource')),
                          enums=sum(1 for d in decls if d['kind']=='enum'),
                          view_decls=sum(1 for d in decls if d['view']),
                          with_view_fields=len(withv),
                          with_view_fields_view=sum(1 for d in withv if d['view']),
                          with_view_fields_owned=sum(1 for d in withv if not d['view']))
        if g != 'corpus-run' or '-v' in sys.argv:
            print(f'== {g}')
            for d in withv:
                tag = 'VIEW' if d['view'] else 'OWNED'
                print(f"{tag} {d['kind']} {d['name']} {d['path']}:{d['line']} fields={d['nfields']}")
                for f in d['viewfields']:
                    print(f"    {f[0]}: {f[1]}: {f[2]}")
    print(json.dumps(summary, indent=1))
