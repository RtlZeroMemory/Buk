"""BORROW-FINAL-INTEGRATION-001 post-merge pre-check (FINAL-INT-12): census rows after the last code merge.

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/postmerge-census.py [--apply]

- The rev-final-fix-5 r1 pins (receiver-only, associated-item and opaque-over-Shared routes, each an escape located
  SEM351 at Make's return with its storage twin) join soundness/generic-interface-retention-open-input-escape.
- C6 false rejection (rev-final-fix-5 r1, pre-existing on main 6560eba58): a free function taking Cell[T] with a
  generic `@cleanup ... requires T: Lend` is SEM095 while its receiver form compiles.
- BP-R269 (rev-fix-36): two NEW rows, C2 "trusted stubs keep their signature bound" and the Std-rewrite note on
  Std.Runtime Scope.Spawn's contract, with the reviewer's probes.
Never sets `adjudicated` (the re-triage executor alone does, BP-R90). Idempotent; dry run without --apply.
"""
import argparse
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
CARRIED = 'carried-BORROW-CLOSEOUT-002'
PROBES = 'roadmap/assessments/borrow-final-integration-001/probes/'
FAIL = 'tests/corpus/fail/memory-safety/generic-interface-retention-'
RUN = 'tests/corpus/run/memory-safety/generic-interface-retention-'
ROUTES = ('receiver-only', 'associated-item', 'opaque-shared')
PINS = [FAIL + r + '-escape.buk' for r in ROUTES] + [RUN + r + '-storage-valid.buk' for r in ROUTES]
SEM095 = [PROBES + 'fi12-cleanup-lend-' + n + '.buk' for n in ('field-temp', 'field-sv', 'nest-temp', 'nest-sv')]
SPAWN = [PROBES + 'fi12-spawn-' + n + '.buk' for n in ('s1-mutspan-change-capture-capacity-read',
                                                       's2-mutspan-change-capture-started-read',
                                                       's3-mutspan-change-capture-valid',
                                                       's4-mutspan-change-capture-capacity-span-read')]
TRIGGER = 'BORROW-FINAL-INTEGRATION-001 post-merge pre-check (FINAL-INT-12)'
GI02 = ['tests/borrow-matrix/audit/b6/gi02-generic-match-move-out-of-look.buk',
        PROBES + 'gi02-concrete-match-move-out-of-look.buk']


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True).stdout.strip()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--apply', action='store_true')
    a = ap.parse_args()
    census = json.load(open(CENSUS, encoding='utf-8'))
    rows = {r['id']: r for r in census['rows']}
    cases = {c['id']: c for c in census['cases']}
    report = []
    head = git('rev-parse', 'HEAD')
    tree = git('rev-parse', 'HEAD^{tree}')

    every = PINS + SEM095 + SPAWN + GI02
    os.makedirs('.buk/census', exist_ok=True)
    with open('.buk/census/postmerge-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(every, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {every[0]} -CensusPaths '
                    '.buk/census/postmerge-paths.json -Output .buk/census/postmerge-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/census/postmerge-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in every:
        entry = projected[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        if path in cases:
            case = cases[path]
            fresh = {'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                     'header': entry['header']}
            if any(case.get(k) != v for k, v in fresh.items()):
                case.update(fresh)
                report.append('re-hashed ' + path)
            continue
        command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~' + path.split('/', 2)[2][:50]
                   + '"') if path.startswith('tests/corpus/') else (
            'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output .buk/borrow-baseline-001/replay')
        census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'], 'reproductionCommand': command, 'route': 'source',
                                'execution': None})
        cases[path] = census['cases'][-1]
        report.append('case ' + path)

    def new_row(row_id, kind, owner, refs, reason, description, ids):
        if row_id in rows:
            row = rows[row_id]
            if row['mechanism']['reason'] != reason:
                row['mechanism']['reason'] = reason
                report.append('updated ' + row_id)
            return row
        row = {
            'id': row_id, 'sourceKey': row_id,
            'sourceRecord': {'sourceKey': row_id, 'sourcePath': RECORD, 'historicalDescription': description,
                             'historicalTree': None, 'historicalDiagnosticIds': ids},
            'censusKind': kind, 'rowKind': 'production', 'caseRefs': list(refs), 'historicalPins': [],
            'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'residual', 'owner': owner,
            'mechanism': {'verdict': 'NEW', 'reason': reason, 'trigger': TRIGGER, 'stdImpact': 'none'},
            'status': 'open', 'openGaps': [CARRIED], 'observations': [], 'shrinkage': None,
            'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                                 'baseCommit': head, 'sourceChanges': True, 'baseTree': tree},
            'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [row_id],
                              'reason': 'Carried residual added by the BORROW-FINAL-INTEGRATION-001 post-merge '
                                        'pre-check.',
                              'reviewEvidence': None},
            'historicalObservations': []}
        census['rows'].append(row)
        rows[row_id] = row
        report.append('added ' + row_id)
        return row

    sound = rows['soundness/generic-interface-retention-open-input-escape']
    for ref in PINS:
        if ref not in sound['caseRefs']:
            sound['caseRefs'].append(ref)
            report.append('ref ' + sound['id'] + ' ' + ref)

    new_row('false-rejection/free-function-generic-cleanup-lend-SEM095', 'false-rejection',
            'BORROW-CLOSEOUT-002 C6 (generic @cleanup instantiation through a free function)', SEM095,
            'rev-final-fix-5 r1 (FINAL-FIX-5 member review, non-blocking): a free function taking Cell[T] whose '
            '@cleanup Close has a generic requires T: Lend is rejected SEM095 "implicit cleanup \'Close\' cannot be '
            'instantiated: type argument does not satisfy interface constraint \'Lend\'" (binding stage), while the '
            'receiver form of the same function compiles. Pre-existing: identical on main 6560eba58 and on the '
            'candidate eb2f40fee (field-* and nest-* probes, scratch and storage forms alike). Fail-closed binder false '
            'rejection, outside the borrow owners. Record: ' + RECORD + '.',
            'rev-final-fix-5 r1: free-function generic cleanup SEM095 (probes field-*, nest-*).', ['SEM095'])
    new_row('residual/trusted-stub-trap-body-plain-reading', 'diagnostic-stage',
            'BORROW-CLOSEOUT-002 C2 (trusted stubs keep their signature bound)', SPAWN[:3],
            'BP-R269 (rev-fix-36): MirSummaryScheduler.hasReturnExit treats a @trusted primitive stub whose source '
            'body only traps (Std.Runtime Scope.Spawn: `trap;`, no MirReturn) as a body without a return exit, so '
            'resultBound gives it the plain conservative signature reading (BP-R264a, MERGE 74 FINAL-FIX-7). Sound: it '
            'is the bodyless boundary reading (EL1) every interface boundary gets, writes stay rejected and the work '
            'cannot run after Spawn returns; it moved Scope.Spawn instances\' result.Capacity.capture0 from '
            'ExclusiveBorrow to SharedBorrow (the BP-R150 tag spawn-capacity-shared). No other Std, corpus or dogfood '
            'function is affected. Fix (C2): a trusted stub keeps its signature bound (the reading a real body would '
            'be held to), not the no-return reading. Record: ' + RECORD + '.',
            'BP-R269: trusted trap-only stubs read as no-return.', [])
    new_row('residual/std-runtime-scope-spawn-contract-revisit', 'diagnostic-stage',
            'BORROW-CLOSEOUT-002 Std-rewrite note (Std.Runtime Scope.Spawn contract)', SPAWN,
            'BP-R269 (rev-fix-36), pre-existing: Std.Runtime Scope.Spawn[T,W](change self, take work) relies on '
            'today\'s Runtime model (a non-suspending child completes inside Spawn; the parent cannot run the work '
            'returned in .Capacity). Under it the reviewer\'s change-capture probes s1-s4 are accepted and sound '
            '(native and oracle agree, no violation). The contract must be revisited by the Std rewrite if children '
            'may suspend or the parent may run the returned work. Note for the Std rewrite plan (BP-R267), not a '
            'compiler defect. Record: ' + RECORD + '.',
            'BP-R269: Scope.Spawn contract revisit (Std rewrite).', [])

    # BP-R257 (c): gi02, the pre-existing MIR032 of a match that moves out of a Look parameter (FINAL-INT-10's item 2
    # finding; stub MATCH-BORROWED-MOVE-OUT-001, lane L2); the row is written at the final re-triage.
    gi02 = GI02
    row = new_row('internal-error/gi02-match-move-out-of-look-MIR032', 'internal-error',
                  'lane L2 MATCH-BORROWED-MOVE-OUT-001 (a match that moves a non-Copy payload out of a Look parameter)',
                  gi02,
                  'Pre-existing outside the programme (BP-R257 (c)): a match arm that moves a non-Copy payload out of '
                  'a Look parameter fails closed with MIR032 "borrowed non-Copy parameter cannot transfer ownership" '
                  '(build exit 5) instead of the located SEM207, generic (audit b6 gi02) and concrete alike, in both '
                  'verification modes, identically on main 6560eba58 and the candidate, in an owner the programme did '
                  'not change; no wrong-code twin. Stub roadmap/slices/MATCH-BORROWED-MOVE-OUT-001.md. Record: '
                  + RECORD + '.',
                  'FINAL-INT-10 PRECHECK item 2: gi02 MIR032 without a census row.', ['MIR032'])
    if row['partition'] != 'unassigned':
        row['partition'] = 'unassigned'
        row['mechanism']['verdict'] = 'REPAIR'
        row['openGaps'] = ['repair-owner-MATCH-BORROWED-MOVE-OUT-001']
        row['mechanism']['trigger'] = 'BP-R257 (c) (FINAL-INT-10 PRECHECK item 2)'
        report.append('unassigned ' + row['id'])

    acc = census['provisionalAccounting']
    acc['sourceRows'] = len(census['rows'])
    acc['canonicalCases'] = len(census['cases'])
    open_rows = [r for r in census['rows'] if r['applicability']['state'] != 'non-census' and r['status'] == 'open']
    acc['applicableOpenSourceRows'] = len(open_rows)
    acc['linkedOpenObligationIds'] = len({x for r in open_rows for x in r['applicability']['censusRefs']})
    kinds = {}
    for r in census['rows']:
        kinds[r['censusKind']] = kinds.get(r['censusKind'], 0) + 1
    acc['candidateSourceRowsByKind'] = {k: kinds.get(k, 0) for k in acc['candidateSourceRowsByKind']}
    for p in acc['partitionCounts']:
        acc['partitionCounts'][p] = sum(1 for r in census['rows'] if r['partition'] == p)
    print('\n'.join(report) or 'no change')
    if a.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
