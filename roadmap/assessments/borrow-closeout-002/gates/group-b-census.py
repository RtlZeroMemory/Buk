"""BORROW-CLOSEOUT-002 (CO-INT, T5.6, ruling CO-R13): pin cases for the gap list's group A/B rows, by script.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/group-b-census.py [--apply]

For each planned row it adds the committed cases that execute it (existing pins it lacked, or the new headed cases
written for the gap list, whose header comment says what they were reconstructed from), assigns a required variant
its executing cases, and closes the gaps those pins answer, citing the case. A closed gap leaves the execution gap
`current-execution`: the re-triage executor (borrow-final-integration-001/retriage-census.py) alone executes the
references on the integrated tree and writes `adjudicated` (BP-R90). New corpus and matrix cases become census cases
through the borrow-matrix census projection (never by hand); test-method cases record the test file's hash. Dry run
unless --apply. Idempotent.
"""
import argparse
import hashlib
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RUN = 'tests/corpus/run/borrow-core/gates-joins-'
FAIL = 'tests/corpus/fail/borrow-core/gates-joins-'
TS = 'tests/corpus/%s/template-suspension/%s.buk'
GP = 'tests/corpus/fail/generics/generic-panic-edge-overwrite-%s.buk'
MIRV = 'test/tests/Buk.Tests/MirVerifierTests.fs#MIR conformance invariant compares an empty slot reading with the ' \
       'Owned carve-out/scenario='
BKI202 = 'test/tests/Buk.Tests/ProjectionFormatTests.fs#projected conformance rejects member allocation backing its ' \
         'slot does not state'
PROBES = 'roadmap/assessments/borrow-precision-001/probes/'

# row id -> {'refs': [...], 'variants': {variant: [refs]}, 'gaps': {gap: citation}}
PLAN = {
    'internal/generic-take-identity-view-struct-MIR061': {
        'refs': [RUN + 'generic-take-identity-view-struct-valid.buk', RUN + 'generic-transfer-mixed-valid.buk'],
        'variants': {'executed-regression': [RUN + 'generic-take-identity-view-struct-valid.buk',
                                             RUN + 'generic-transfer-mixed-valid.buk']},
        'gaps': {'missing-executable-pin': 'headed run cases reconstructed from ' + PROBES
                 + 'generic-take-identity-view-struct-shared.buk and generic-transfer-mixed.buk (run 42 in both '
                 'verification modes and in a poison-quarantine oracle build on 3cf422e1c; no internal error)',
                 'current-execution-in-ledger': 'the row now has committed corpus references'}},
    'internal/look-holder-write-token-forward-MIR027': {
        'refs': [FAIL + 'look-holder-write-token-forward-exclusive.buk',
                 FAIL + 'look-holder-write-token-forward-visible.buk', FAIL + 'opaque-mixed-holder-forward.buk'],
        'variants': {'executed-regression': [FAIL + 'look-holder-write-token-forward-exclusive.buk',
                                             FAIL + 'look-holder-write-token-forward-visible.buk',
                                             FAIL + 'opaque-mixed-holder-forward.buk']},
        'gaps': {'missing-executable-pin': 'headed fail cases reconstructed from ' + PROBES
                 + 'look-holder-write-token-forward-{exclusive,visible}.buk and opaque-mixed-holder-forward.buk (the '
                 'located SEM202 in both verification modes on 3cf422e1c; no internal error)',
                 'current-execution-in-ledger': 'the row now has committed corpus references'}},
    'internal/generic-closure-instance-whole-result-MIR079': {
        'refs': [RUN + 'generic-closure-instance-whole-result-valid.buk'],
        'variants': {'executed-regression': [RUN + 'generic-closure-instance-whole-result-valid.buk']},
        'gaps': {'missing-executable-pin': 'headed run case reconstructed from ' + PROBES
                 + 'generic-closure-instance-whole-result-MIR079.buk (runs 42 in both verification modes and in a '
                 'poison-quarantine oracle build on 3cf422e1c; no internal error)',
                 'current-execution-in-ledger': 'the row now has committed corpus references'}},
    'internal/TEMPLATE-SUSPENSION-FACTS-001': {
        'refs': [TS % ('fail', 'unapplied-independent-guard'), TS % ('fail', 'applied-independent-guard'),
                 TS % ('run', 'unapplied-dependent-guard'), TS % ('fail', 'r5-dependent-await-applied-suspending'),
                 TS % ('run', 'r5-dependent-await-applied-direct'), TS % ('run', 'r5-dependent-await-unapplied')],
        'variants': {'unapplied-independent': [TS % ('fail', 'unapplied-independent-guard')],
                     'applied-independent': [TS % ('fail', 'applied-independent-guard')],
                     'type-dependent-neighbor': [TS % ('run', 'unapplied-dependent-guard')]},
        'gaps': {'missing-executable-pin': 'the member\'s corpus regressions under tests/corpus/*/template-suspension/',
                 'complete-reproduction-route-and-current-stage':
                     'each reference builds through the source route and reports at the template (SEM349) or runs '
                     '42; their headers pin the stage'}},
    'internal/SPAN-INDEX-VIEW-COPY-001': {
        'refs': ['tests/corpus/run/span-index-shared-field-get.buk', 'tests/corpus/run/span-index-shared-field-retain.buk',
                 'tests/corpus/fail/span-index-shared-field-steal.buk'],
        'variants': {'indexed-list-Shared-State-Get-Value': ['tests/corpus/run/span-index-shared-field-get.buk'],
                     'binding-HIR-validity': ['tests/corpus/run/span-index-shared-field-get.buk',
                                              'tests/corpus/run/span-index-shared-field-retain.buk',
                                              'tests/corpus/fail/span-index-shared-field-steal.buk']},
        'gaps': {}},
    'internal/GENERIC-PANIC-EDGE-001': {
        'refs': [GP % 'mutview', GP % 'span', GP % 'place', GP % 'field'],
        'variants': {'Set-span-place-write-disposition': [GP % 'mutview', GP % 'span', GP % 'place', GP % 'field']},
        'gaps': {}},
    'internal/VERIFIER-CONFORMANCE-EMPTY-SLOT-001': {
        'refs': ['tests/borrow-matrix/g10b/g10b-sf-from-take-generic-wrapper',
                 'tests/borrow-matrix/g10b/g10b-sf-from-take-list-u8', 'tests/borrow-matrix/g10r/g10r-sf-from-take-string',
                 MIRV + 'genuine', MIRV + 'owned', MIRV + 'backed', BKI202],
        'variants': {'g10b-generic-wrapper': ['tests/borrow-matrix/g10b/g10b-sf-from-take-generic-wrapper'],
                     'g10b-list-u8': ['tests/borrow-matrix/g10b/g10b-sf-from-take-list-u8'],
                     'g10r-string': ['tests/borrow-matrix/g10r/g10r-sf-from-take-string'],
                     'empty-slot-forgery': [MIRV + 'owned', MIRV + 'backed'],
                     'producer-import-refusal': [BKI202]},
        'gaps': {'missing-executable-pin': 'the three source-free matrix cases the stub names, the MIR verifier '
                                           'tripwire theory and the BKI202 projection test',
                 'complete-reproduction-route-and-current-stage':
                     'the matrix cases build source-free (sf) through the consumer; the tripwire builds the MIR '
                     'conformance by hand past P6 (SemanticGeneric)'}},
    'internal/closure-await-nonsuspends-HIR079': {
        'refs': ['tests/corpus/fail/callable-execution/suspending-closure-direct-slot.buk'],
        'variants': {'located-diagnostic': ['tests/corpus/fail/callable-execution/suspending-closure-direct-slot.buk']},
        'gaps': {'current-execution-in-ledger': 'the row now has a committed corpus reference (TV-14)'}},
    'internal/RELATION-ANY-SOURCE-002': {
        'refs': [],
        'variants': {'ra02b-original': ['roadmap/assessments/borrow-backlog-2026-09-probes/ra02b-generic-shared-on-writable.buk'],
                     'ra02b-reconciled': ['roadmap/assessments/borrow-qualification-001/reconciled/'
                                          'ra02b-generic-shared-on-writable.buk']},
        'gaps': {}},
}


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
    wanted = sorted({ref for plan in PLAN.values() for refs in [plan['refs']] + list(plan['variants'].values())
                     for ref in refs if ref not in cases})
    files = [ref for ref in wanted if not ref.startswith('test/')]
    for ref in wanted:
        if ref.startswith('test/'):
            path, name = ref[len('test/'):].split('#', 1)
            assert os.path.isfile(path), path
            variant = name.replace('/', ' (', 1) + ')' if '/' in name else name
            cls = os.path.basename(path)[:-3]
            cases[ref] = {'id': ref, 'kind': 'test-method', 'path': path, 'variant': variant,
                          'inputSha256': sha(path), 'sourceSha256': sha(path), 'header': None,
                          'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~' + cls + '.'
                                                 + name.split('/')[0] + '"',
                          'route': 'source', 'execution': None}
            census['cases'].append(cases[ref])
            report.append('test case ' + ref)
    if files:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/group-b-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(files, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        'pwsh ./tools/borrow-matrix.ps1 census -Path ' + files[0]
                        + ' -CensusPaths .buk/census/group-b-paths.json -Output .buk/census/group-b-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/group-b-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in files:
            entry = projected[path]
            assert not (entry['header'] or {}).get('problems'), (path, entry['header'])
            directory = os.path.isdir(path)
            cases[path] = {'id': path, 'kind': 'source-path' if directory else 'file', 'path': path,
                           'variant': 'retained', 'inputSha256': entry['inputSha256'],
                           'sourceSha256': entry['sourceSha256'], 'header': entry['header'],
                           'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                   + ' -Output .buk/census/replay') if directory or
                                                  path.startswith('tests/borrow-matrix') else
                                                  ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                                   + os.path.basename(path)[:-4][:50] + '"'),
                           'route': 'source', 'execution': None}
            census['cases'].append(cases[path])
            report.append('case ' + path)
    for row_id, plan in PLAN.items():
        row = rows[row_id]
        for ref in plan['refs']:
            if ref not in row['caseRefs']:
                row['caseRefs'].append(ref)
                report.append('ref ' + row_id + ' ' + ref)
        by_id = {variant['id']: variant for variant in row.get('requiredVariants') or []}
        closed = []
        for vid, refs in plan['variants'].items():
            variant = by_id[vid]
            for ref in refs:
                assert ref in cases, ref
                if ref not in variant['caseRefs']:
                    variant['caseRefs'].append(ref)
                    variant['reason'] = 'Executing cases named by the CLOSEOUT-002 gap list (CO-R13).'
                    report.append('variant ' + row_id + '/' + vid + ' ' + ref)
            if 'variant:' + vid in row['openGaps']:
                closed.append('variant:' + vid)
        closed += [gap for gap in plan['gaps'] if gap in row['openGaps']]
        if closed:
            row['openGaps'] = [gap for gap in row['openGaps'] if gap not in closed] or ['current-execution']
            if 'current-execution' not in row['openGaps'] and 'current-execution-in-ledger' not in row['openGaps']:
                row['openGaps'].append('current-execution')
            cited = [gap + ': ' + plan['gaps'][gap] for gap in closed if gap in plan['gaps']]
            note = ' CLOSEOUT-002 gap list (CO-R13): pinned ' + ', '.join(closed) + (
                ('; ' + '; '.join(cited)) if cited else '') + '.'
            if 'CLOSEOUT-002 gap list (CO-R13)' not in row['mechanism']['reason']:
                row['mechanism']['reason'] = (row['mechanism']['reason'] + note).strip()
            report.append('closed ' + row_id + ' ' + ', '.join(closed))
    census['provisionalAccounting']['canonicalCases'] = len(census['cases'])
    print('\n'.join(report) or 'no change')
    if args.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
