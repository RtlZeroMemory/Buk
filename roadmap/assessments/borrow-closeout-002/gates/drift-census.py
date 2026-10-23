"""BORROW-CLOSEOUT-002 (CO-INT, T5.6, ruling CO-R20): re-point the "executed, not judged" gate-1/2 rows, by script.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/drift-census.py [--apply]

CO-R20 (a): a historical probe that no longer reaches the borrow check (front-end drift: an API, syntax or type
change, or a missing deps header) or that now gives a different located diagnostic is not edited. It moves from the
row's executed references to its `historicalPins` (present, hash-bound, never executed evidence), and a committed
headed copy that reaches the check, "reconstructed from" the probe, becomes the executing reference, beside its valid
neighbour (the same program without the unsafe step, run 42 natively and in an oracle build). A rejection closes a
soundness row only when it is a located borrow/ownership diagnostic at the unsafe step. CO-R20 (b): the existing
unsafe fail pins of a soundness row become its case references. Test-method references execute in the full suite.
The executed gap `retriage-6b12fb819-executed-not-judged-fixed` is replaced by the execution gap the re-triage
executor closes. Dry run unless --apply. Idempotent.
"""
import argparse
import hashlib
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
NOT_JUDGED = 'retriage-6b12fb819-executed-not-judged-fixed'
B = 'roadmap/assessments/borrow-backlog-2026-09-probes/'
R = 'roadmap/assessments/borrow-qualification-001/reconciled/'
G = 'tests/corpus/%s/borrow-closeout-gates/%s.buk'
ORACLE = 'test/tests/Buk.Tests/RuntimeOracleTests.fs#'
DRIFT = 'front-end drift: the historical probe no longer reaches the borrow check (CO-R20); superseded by '
LOCATED = 'the historical probe now reports a different located diagnostic at the unsafe step (CO-R20); superseded by '

# row id -> {'historical': {path: reason}, 'refs': [...], 'variants': {variant: (old, new)}}
PLAN = {
    'backlog/WC-03': {
        'historical': {B + 'w05-thread-scope-take-capture-callable.buk':
                       DRIFT + 'gates-wc03-w05-thread-scope-inner-env-capture (SEM019: Discard needs a must_drop '
                               'callable; Scope needs try)'},
        'refs': [G % ('fail', 'gates-wc03-w05-thread-scope-inner-env-capture'),
                 G % ('run', 'gates-wc03-w05-direct-capture-valid')]},
    'backlog/WC-08': {
        'historical': {B + 'fx01-scope-child-body-local-look.buk': DRIFT + 'g1b-fx01-body-local-look-capture (SEM019)',
                       B + 'fx02-scope-child-body-local-change.buk': DRIFT + 'g1b-fx02-body-local-change-capture '
                                                                             '(SEM019)'},
        'refs': []},
    'backlog/WC-09': {
        'historical': {B + 'fx03-generic-box-mustdrop.buk':
                       LOCATED + 'gates-wc09-fx03-unbounded-box-mustdrop (SEM095 at the application instead of '
                                 'SEM166 in the body; the bounded neighbour keeps SEM166)'},
        'refs': [G % ('fail', 'gates-wc09-fx03-unbounded-box-mustdrop'),
                 G % ('fail', 'gates-wc09-fx03-bounded-box-mustdrop'), G % ('run', 'gates-wc09-fx03-plain-box-valid')]},
    'backlog/WC-10': {
        'historical': {B + 'fx05-scope-body-write-span-after.buk':
                       DRIFT + 'g1a-scope-body-change-capture-view-live-after-scope (SEM416: Scope needs try)'},
        'refs': []},
    'backlog/WC-11': {
        'historical': {B + 'fx06-scope-child-body-view-body-write.buk':
                       DRIFT + 'g1a-scope-child-body-view-body-write-no-later-use (SEM019)',
                       B + 'fx07-scope-two-children-same-root.buk':
                       DRIFT + 'g1a-scope-two-children-look-then-change-same-root (SEM019)'},
        'refs': []},
    'backlog/IE-20': {
        'historical': {B + 'ra02b-generic-shared-on-writable.buk':
                       LOCATED + R + 'ra02b-generic-shared-on-writable.buk (the callable relation type mismatch '
                                     'SEM019 at the argument, the reconciled oracle)'},
        'refs': [R + 'ra02b-generic-shared-on-writable.buk']},
    'internal/RELATION-ANY-SOURCE-002': {
        'historical': {B + 'ra02b-generic-shared-on-writable.buk':
                       LOCATED + R + 'ra02b-generic-shared-on-writable.buk (SEM019 at the argument)'},
        'refs': [],
        'variants': {'ra02b-original': (B + 'ra02b-generic-shared-on-writable.buk',
                                        R + 'ra02b-generic-shared-on-writable.buk')}},
    'backlog/IE-24': {
        'historical': {B + 'i19-owned-list-func-direct-arg.buk':
                       DRIFT + 'gates-ie24-i19-owned-list-func-direct-arg-valid (SEM416: Create needs try)'},
        'refs': [G % ('run', 'gates-ie24-i19-owned-list-func-direct-arg-valid')]},
    'fallible-join/a/p-let': {
        'historical': {'roadmap/assessments/borrow-baseline-001/fallible-probes/join-a-p-let.buk':
                       LOCATED + 'gates-join-a-p-let-second-owner (SEM149 beside SEM174, both at the binding)'},
        'refs': [G % ('fail', 'gates-join-a-p-let-second-owner'), G % ('run', 'gates-join-a-p-let-eat-valid')]},
    'soundness/era1-n9-list-token-for-take': {
        'historical': {'roadmap/assessments/era1-integration-001/std-rewrite-regressions/n9-list-token-for-take.buk':
                       DRIFT + 'gates-n9-list-token-for-take (no deps header: SEM206)'},
        'refs': [G % ('fail', 'gates-n9-list-token-for-take'), G % ('run', 'gates-n9-list-token-outer-backing-valid')]},
    'claim/C33/c1': {
        'historical': {'tests/fixtures/runtime-oracle/c1.buk': 'a RuntimeOracleTests fixture, not a standalone case '
                                                               '(SEM211 alone); executed by its test method'},
        'refs': [ORACLE + 'C33 original probes are rejected at compile time/case=c1']},
    'claim/C33/c3': {
        'historical': {'tests/fixtures/runtime-oracle/c3.buk': 'a RuntimeOracleTests fixture, not a standalone case '
                                                               '(SEM211 alone); executed by its test method'},
        'refs': [ORACLE + 'C33 original probes are rejected at compile time/case=c3']},
    'claim/C33/read-through-control': {
        'historical': {'tests/fixtures/runtime-oracle/c1-read.buk': 'a RuntimeOracleTests fixture, not a standalone '
                                                                    'case (SEM211 alone); executed by its test method'},
        'refs': [ORACLE + 'C33 read through escaped scratch claim authentic paired control']},
}

# The BORROW-BASELINE replay collection (BorrowBaselineReplayTests: the twenty-five assessment sources) requires each of
# its records to stay linked from a row's caseRefs, so such a probe keeps its reference beside the headed copy; it is
# not judged as the executing reference (the copy is), and its replay outcome stays pinned by the replay test.
REPLAY_LINKED = {'roadmap/assessments/borrow-baseline-001/fallible-probes/join-a-p-let.buk'}

# CO-R20 (b): soundness rows whose executed refs were valid controls only; their unsafe pins join the references
# (and leave unsafeTwinRefs: a reference is never its own row's twin).
PIN_TWINS = ['soundness/closure-take-capture-scratch-backing', 'soundness/token-aggregate-sibling-allocation-backing',
             'soundness/template-open-field-beside-allocation', 'soundness/look-indexed-element-copy-dangling-stack',
             'soundness/look-indexed-element-store-sink', 'soundness/template-open-item-backing-production']


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    with open(CENSUS, encoding='utf-8') as handle:
        census = json.load(handle)
    rows = {row['id']: row for row in census['rows']}
    cases = {case['id']: case for case in census['cases']}
    report = []
    for row_id in PIN_TWINS:
        row = rows[row_id]
        PLAN.setdefault(row_id, {'historical': {}, 'refs': []})['refs'] = [
            twin['caseId'] for twin in row['unsafeTwinRefs'] if twin['caseId'] not in row['caseRefs']]

    wanted = sorted({ref for plan in PLAN.values() for ref in plan['refs'] if ref not in cases})
    for ref in [ref for ref in wanted if ref.startswith('test/')]:
        path, name = ref[len('test/'):].split('#', 1)
        assert os.path.isfile(path), path
        cls = os.path.basename(path)[:-3]
        cases[ref] = {'id': ref, 'kind': 'test-method', 'path': path,
                      'variant': name.replace('/', ' (', 1) + ')' if '/' in name else name,
                      'inputSha256': sha(path), 'sourceSha256': sha(path), 'header': None,
                      'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~' + cls + '.'
                                             + name.split('/')[0] + '"', 'route': 'source', 'execution': None}
        census['cases'].append(cases[ref])
        report.append('test case ' + ref)
    files = [ref for ref in wanted if not ref.startswith('test/')]
    if files:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/drift-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(files, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command', 'pwsh ./tools/borrow-matrix.ps1 census -Path ' + files[0]
                        + ' -CensusPaths .buk/census/drift-paths.json -Output .buk/census/drift-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/drift-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in files:
            entry = projected[path]
            assert not (entry['header'] or {}).get('problems'), (path, entry['header'])
            matrix = os.path.isdir(path) or path.startswith('tests/borrow-matrix') or path.startswith('roadmap/')
            cases[path] = {'id': path, 'kind': 'source-path' if os.path.isdir(path) else 'file', 'path': path,
                           'variant': 'retained', 'inputSha256': entry['inputSha256'],
                           'sourceSha256': entry['sourceSha256'], 'header': entry['header'],
                           'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                   + ' -Output .buk/census/replay') if matrix else
                                                  ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                                   + os.path.basename(path)[:-4][:50] + '"'),
                           'route': 'source', 'execution': None}
            census['cases'].append(cases[path])
            report.append('case ' + path)

    for row_id, plan in PLAN.items():
        row = rows[row_id]
        changed = False
        for path, reason in plan['historical'].items():
            if path in REPLAY_LINKED:
                if path not in row['caseRefs']:
                    row['caseRefs'].insert(0, path)
                    changed = True
                kept = [pin for pin in row['historicalPins'] if pin['path'] != path]
                if len(kept) != len(row['historicalPins']):
                    row['historicalPins'] = kept
                    changed = True
                continue
            if path in row['caseRefs']:
                row['caseRefs'].remove(path)
                changed = True
            if not any(pin['path'] == path for pin in row['historicalPins']):
                row['historicalPins'].append({'path': path, 'present': True, 'sourceSha256': sha(path),
                                              'reason': reason})
                changed = True
        for ref in plan['refs']:
            if ref not in row['caseRefs']:
                row['caseRefs'].append(ref)
                changed = True
        if row_id in PIN_TWINS:
            twins = [twin for twin in row['unsafeTwinRefs'] if twin['caseId'] not in row['caseRefs']]
            if len(twins) != len(row['unsafeTwinRefs']):
                row['unsafeTwinRefs'] = twins
                changed = True
        for vid, (old, new) in plan.get('variants', {}).items():
            variant = [v for v in row['requiredVariants'] if v['id'] == vid][0]
            if old in variant['caseRefs']:
                variant['caseRefs'] = [new if ref == old else ref for ref in variant['caseRefs']]
                changed = True
        if NOT_JUDGED in row['openGaps']:
            gap = 'current-execution-in-ledger' if all(ref.startswith('test/') for ref in plan['refs']) and \
                plan['refs'] else 'current-execution'
            row['openGaps'] = [g for g in row['openGaps'] if g != NOT_JUDGED]
            if gap not in row['openGaps']:
                row['openGaps'].append(gap)
            changed = True
        note = ' CLOSEOUT-002 gate re-pointing (CO-R20): historical probes kept as historicalPins; executing references ' \
               'are the headed copies, their valid neighbours and the unsafe pins.'
        if changed and note not in row['mechanism']['reason']:
            row['mechanism']['reason'] = row['mechanism']['reason'] + note
        if changed:
            report.append('row ' + row_id)
    census['provisionalAccounting']['canonicalCases'] = len(census['cases'])
    print('\n'.join(report) or 'no change')
    if args.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
