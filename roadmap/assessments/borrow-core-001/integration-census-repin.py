"""BORROW-CORE-001 integration census re-pin (ruling BP-R77).

Run from the integration worktree root, after every member is merged and every member's own
census script has already run on its branch (their adjudications arrive through the merges):

    python roadmap/assessments/borrow-core-001/integration-census-repin.py <base>           # report
    python roadmap/assessments/borrow-core-001/integration-census-repin.py <base> --apply   # write

<base> is the integration branch's main base (6383be76b). The script re-derives every content pin
of roadmap/assessments/borrow-baseline-001/census.json from the integrated tree, with the same
rules BorrowBaselineLedgerTests checks:

1. sourceFiles[].sha256: the file's bytes (a content-anchored Markdown pin is left to
   roadmap/assessments/borrow-closeout-002/census-anchor-repin.py, ruling CO-R10).
2. test-method cases: inputSha256 = sourceSha256 = the test file's bytes. Each re-pinned case
   prints its method-body identity against <base> (identical, changed, new or gone), so a changed
   body that no member adjudicated is visible in the record.
3. file / package / source-path cases and libraryInputSha256: the compiler-free projection of
   `tools/borrow-matrix.ps1 census` (the ledger test's own owner of these pins), over the same
   path set the ledger test passes.
4. rows[].historicalPins: a present file by its bytes; a present package directory by its main.buk
   and the exact inventory of its files.

Every drifted pin must be explained: its path (or, for a projection pin, its case path or lib/)
must differ from <base> (`git diff --name-only <base>`). An unexplained drift stops the script
before anything is written. Observations, rows' adjudications, evidence anchors and compiler,
assembly or driver identities are never written. Idempotent: a second --apply prints no change.
"""
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]
apply = '--apply' in sys.argv[2:]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


def method_body(text, method):
    if text is None:
        return None
    # A qualified name is Buk.Tests.<Class>.<method>; a variant display name is the method alone
    # and may itself contain dots (C10).
    qualified = method.startswith('Buk.Tests.') and method.count('.') >= 3
    name = method if '``' in method else '``' + (method.split('.', 3)[3] if qualified else method) + '``'
    start = text.find('member _.' + name)
    if start < 0:
        # BORROW-CLOSEOUT-002 C10: a Theory case names its variant as the display name with its
        # argument list, "<method> (<arguments>)"; the declaration is the method alone. A method
        # that is truly gone still reads as gone.
        variant = re.fullmatch(r'(.*\S) \([^()]*\)', method)
        return method_body(text, variant.group(1)) if variant else None
    following = re.compile(r'\n    (member |\[<|// )').search(text, start + 1)
    return text[start:following.start() if following else len(text)]


changed = set(git('diff', '--name-only', base).split())
lib_changed = any(path.startswith('lib/') for path in changed)
# CO-R14: the projection owner keys each case on its Std closure; a change of that owner's scheme
# re-keys every input pin, so it explains an input drift as a lib/ change does.
scheme_changed = 'tools/borrow-matrix.ps1' in changed


def explained(path):
    path = path.replace('\\', '/').rstrip('/')
    return path in changed or any(item.startswith(path + '/') for item in changed)


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report, unexplained = [], []

# 1. Source files.
for source in census['sourceFiles']:
    if 'anchors' in source:
        # CO-R10: a Markdown pin is content-anchored; census-anchor-repin.py owns it.
        continue
    current = sha(source['path'])
    if source['sha256'] != current:
        (report if explained(source['path']) else unexplained).append('source ' + source['path'])
        source['sha256'] = current

# 2. Test-method cases.
for case in census['cases']:
    if case['kind'] != 'test-method':
        continue
    current = sha(case['path'])
    if case['sourceSha256'] == current and case['inputSha256'] == current:
        continue
    method = case.get('method') or (case.get('header') or {}).get('method') or case['variant']
    try:
        before_text = git('show', base + ':' + case['path'])
    except subprocess.CalledProcessError:
        before_text = None
    before = method_body(before_text, method)
    with open(case['path'], encoding='utf-8') as handle:
        after = method_body(handle.read(), method)
    identity = ('body identical' if before is not None and before == after else
                'new method' if before is None and after is not None else
                'method gone' if after is None else 'body changed')
    line = 'method ' + case['id'] + ' (' + identity + ')'
    (report if explained(case['path']) else unexplained).append(line)
    case['sourceSha256'] = case['inputSha256'] = current

# 3. Projection pins (the ledger test's own owner: borrow-matrix.ps1 census).
projected = [case for case in census['cases'] if case['kind'] != 'test-method']
scratch = tempfile.mkdtemp(prefix='core-int-census-', dir=os.path.join('.buk'))
paths_file = os.path.join(scratch, 'paths.json')
output = os.path.join(scratch, 'projection.json')
with open(paths_file, 'w', encoding='utf-8') as handle:
    json.dump([case['path'] for case in projected], handle)
subprocess.run(['pwsh', '-NoProfile', '-File', 'tools/borrow-matrix.ps1', 'census', '-Path', 'tests/borrow-matrix',
                '-CensusPaths', paths_file, '-Output', output], check=True)
with open(output, encoding='utf-8-sig') as handle:
    projection = json.load(handle)
actual = {case['id']: case for case in projection['cases']}
if census['libraryInputSha256'] != projection['libraryInputSha256']:
    (report if lib_changed else unexplained).append('libraryInputSha256')
    census['libraryInputSha256'] = projection['libraryInputSha256']
for case in projected:
    pin = actual.get(case['id'])
    if pin is None:
        unexplained.append('missing projection ' + case['id'])
        continue
    drift = [name for name in ('inputSha256', 'sourceSha256', 'header') if case[name] != pin[name]]
    if not drift:
        continue
    # inputSha256 folds in the library hash, so a lib/ change alone explains an input drift.
    reason = explained(case['path']) or (drift == ['inputSha256'] and (lib_changed or scheme_changed))
    (report if reason else unexplained).append('case ' + case['id'] + ' (' + ', '.join(drift) + ')')
    for name in drift:
        case[name] = pin[name]

# 4. Historical pins.
for row in census['rows']:
    for pin in row.get('historicalPins') or []:
        path = pin['path']
        if os.path.isfile(path):
            current = sha(path)
            if pin.get('sourceSha256') != current:
                (report if explained(path) else unexplained).append('historical ' + path)
                pin['sourceSha256'] = current
        elif os.path.isdir(path):
            files = {}
            for folder, _, names in os.walk(path):
                for name in names:
                    full = os.path.join(folder, name)
                    files[os.path.relpath(full, path).replace('\\', '/')] = sha(full)
            main = files.get('main.buk')
            if pin.get('sourceSha256') != main or (pin.get('packageFiles') or {}) != files:
                (report if explained(path) else unexplained).append('historical package ' + path)
                pin['sourceSha256'] = main
                pin['packageFiles'] = dict(sorted(files.items()))

print('\n'.join(report) if report else 'no change')
if unexplained:
    print('UNEXPLAINED DRIFT (nothing written):\n' + '\n'.join(unexplained))
    sys.exit(1)
if apply and report:
    with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
        json.dump(census, handle, indent=2, ensure_ascii=False)
        handle.write('\n')
    print('written ' + CENSUS)
