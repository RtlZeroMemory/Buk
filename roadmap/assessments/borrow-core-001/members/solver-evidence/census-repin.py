"""SOLVER census re-pin (BORROW-CORE-001, ruling BP-R77).

Run from the worktree root:  python roadmap/assessments/borrow-core-001/members/solver-evidence/census-repin.py ffe430cce

1. Renames the method of the test-method cases whose test this member renamed (C04, C05: their old
   names stated today's defect, which T2.1/T2.2 remove).
2. Re-pins every census sourceFiles hash that drifted; a drifted file must be in
   `git diff --name-only <base>`.
3. Re-pins every test-method case whose file drifted, printing its method-body identity
   (base body under the old name vs head body).
No observation, compiler, assembly or driver identity is written. Idempotent.
"""
import hashlib, json, re, subprocess, sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RENAMES = {
    "Buk.Tests.BorrowRelationTests.C04 raw duplicate loan with access throws today's exact exception":
        'Buk.Tests.BorrowRelationTests.C04 raw duplicate loan with access is DuplicateLoan and never throws',
    "Buk.Tests.BorrowRelationTests.C05 raw dead alias authorizes write through today's contract gap":
        'Buk.Tests.BorrowRelationTests.C05 raw dead alias authorizes no write through',
}
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


def method_body(text, method):
    name = method.split('.', 3)[3]
    start = text.find('member _.``' + name + '``')
    if start < 0:
        return None
    nxt = re.compile(r'\n    (member |\[<|// )').search(text, start + 1)
    return text[start:nxt.start() if nxt else len(text)]


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []
old_names = {}
for case in census['cases']:
    for holder in [case, case.get('header') or {}]:
        if holder.get('method') in RENAMES:
            old_names[case['id']] = holder['method']
            holder['method'] = RENAMES[holder['method']]
            report.append('rename ' + case['id'])
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])
reverse = {new: old for old, new in RENAMES.items()}
for case in census['cases']:
    if case['kind'] != 'test-method' or case['path'] not in changed:
        continue
    current = sha(case['path'])
    if case['sourceSha256'] == current and case['inputSha256'] == current:
        continue
    method = case.get('method') or (case.get('header') or {}).get('method')
    before = method_body(git('show', base + ':' + case['path']), reverse.get(method, method))
    after = method_body(open(case['path'], encoding='utf-8').read(), method)
    identity = 'body identical' if before is not None and before == after else (
        'new method' if before is None else 'body changed')
    case['sourceSha256'] = case['inputSha256'] = current
    report.append('method ' + case['id'] + ' (' + identity + ')')
with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
