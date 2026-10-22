"""BORROW-FINAL-INTEGRATION-001 fix round (FINAL-INT-10): census rows ruled by the coordinator.

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/fixround-census.py [--apply]

- rev-final-s3 r2 N4: residual/joins-class-d-retention-into-token-referent gains its pinned valid forms (SEM351
  today, joins-gate.md "Valid forms"); false-rejection/BB1/fallible-take-sound-false-rejections becomes a residual
  of BORROW-CLOSEOUT-002 C6; the register's BP-R255 entry gets its row.
- rev-final-s3 r2 N5: a residual row for the BKI253 extension (C10), its two executed TrustBoundaryTests cells
  pinned as test-method cases and the two unexecuted kinds named.
- BP-R261a/b: the C6 SEM164 and SEM120 rows become NEW residuals.
Never sets `adjudicated` (the re-triage executor alone does, BP-R90). Idempotent; dry run without --apply.
"""
import argparse
import hashlib
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
CARRIED = 'carried-BORROW-CLOSEOUT-002'
TB = 'tests/Buk.Tests/TrustBoundaryTests.fs'
TB_METHOD = 'a re-signed capsule contract that drops a non-result fact fails closed while its twin runs'


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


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

    def carry(row_id, owner, reason, trigger, verdict='NEW'):
        row = rows[row_id]
        row['partition'] = 'residual'
        row['owner'] = owner
        old = row['mechanism'].get('reason') or ''
        if reason not in old:
            row['mechanism']['reason'] = (reason + ' Earlier reason: ' + old) if old else reason
        row['mechanism']['verdict'] = verdict
        row['mechanism']['trigger'] = trigger
        row['mechanism']['stdImpact'] = row['mechanism'].get('stdImpact') or 'none'
        row['openGaps'] = [CARRIED]
        for twin in row['unsafeTwinRefs']:
            twin['mechanism'] = owner
        report.append('carried ' + row_id)

    def new_row(row_id, kind, owner, refs, reason, trigger, description):
        if row_id in rows:
            return rows[row_id]
        row = {
            'id': row_id, 'sourceKey': row_id,
            'sourceRecord': {'sourceKey': row_id, 'sourcePath': RECORD, 'historicalDescription': description,
                             'historicalTree': None, 'historicalDiagnosticIds': []},
            'censusKind': kind, 'rowKind': 'production', 'caseRefs': list(refs), 'historicalPins': [],
            'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'residual', 'owner': owner,
            'mechanism': {'verdict': 'NEW', 'reason': reason, 'trigger': trigger, 'stdImpact': 'none'},
            'status': 'open', 'openGaps': [CARRIED], 'observations': [], 'shrinkage': None,
            'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                                 'baseCommit': head, 'sourceChanges': True, 'baseTree': tree},
            'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [row_id],
                              'reason': 'Carried residual added by the BORROW-FINAL-INTEGRATION-001 fix round.',
                              'reviewEvidence': None},
            'historicalObservations': []}
        census['rows'].append(row)
        rows[row_id] = row
        report.append('added ' + row_id)
        return row

    # N4 (a): class D valid forms (SEM351 today; joins-gate.md "Valid forms, SEM351 today").
    joins = rows['residual/joins-class-d-retention-into-token-referent']
    for ref in ['tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-nested-token-outer.buk',
                'tests/corpus/fail/memory-safety/scratch-claim-container-token-nested-token-referent-outer.buk',
                'tests/corpus/fail/memory-safety/scratch-claim-container-token-nested-token-other-input-outer.buk']:
        assert ref in cases, ref
        if ref not in joins['caseRefs']:
            joins['caseRefs'].append(ref)
            report.append('joins ref ' + ref)

    # N4 (b): BB1 general owner-location analysis, NEW, carried to C6.
    carry('false-rejection/BB1/fallible-take-sound-false-rejections',
          'BORROW-CLOSEOUT-002 C6 (PARTIAL-MOVE-RECLAIM-001, BB1 general disposition tracking)',
          'Carried to BORROW-CLOSEOUT-002 C6 (rev-final-s3 r2 N4): the ten sound shapes need the general '
          'owner-location analysis (TakeConsumption summary, projected, HIR049/MIR057 refusing a forged Consumed), a '
          'NEW mechanism; they stay SEM174 (fail-closed). Record: ' + RECORD + '.',
          'BORROW-FINAL-INTEGRATION-001 fix round (rev-final-s3 r2 N4, BP-R242)')

    # N4 (c) (diagnostic/bp-r245-collect-view-items-write-published-unlocated) is not carried: FINAL-FIX-4 ace009db4
    # restores the in-process consumer's locations (DIAG BP-R100 rewrite of BorrowMatrixArtifact.fs), so the
    # re-triage executor closes it on an anchored observation.

    # N4 (d): the register's BP-R255 entry.
    r255 = ['tests/corpus/fail/borrow-closeout/replace-span-payload-' + n + '.buk'
            for n in ('explicit-contract', 'put-before', 'stored-before', 'token-write-before')]
    for ref in r255:
        assert ref in cases, ref
    new_row('diagnostic/bp-r255-replace-span-payload-escape-wording', 'diagnostic-stage',
            'BORROW-CLOSEOUT-002 C9 (BORROW-DIAG-REPORT-SPANS-001)', r255,
            'BP-R255: four replace-span-payload pins report SEM351 "escapes through this return" where the '
            'stated-contract SEM358 named the missing fact. The verdicts are right; diagnostic quality only, carried '
            'under BP-R221 to BORROW-CLOSEOUT-002 C9. Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (rev-final-s3 r2 N4, BP-R255)',
            'Diagnostic register entry BP-R255 (borrow-qualify-001 README).')

    # N5: the BKI253 extension (C10): two executed cells, two unexecuted kinds.
    refs = []
    for kind in ('retention', 'failure'):
        cid = 'test/' + TB + '#' + TB_METHOD + '/kind=' + kind
        if cid not in cases:
            case = {'id': cid, 'kind': 'test-method', 'path': TB, 'variant': TB_METHOD + ' (kind=' + kind + ')',
                    'inputSha256': sha(TB), 'sourceSha256': sha(TB), 'header': None,
                    'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~'
                                           'CapsuleContractTrustTests.a re-signed capsule contract that drops"',
                    'route': 'native', 'execution': None}
            census['cases'].append(case)
            cases[cid] = case
            report.append('case ' + cid)
        refs.append(cid)
    new_row('residual/bki253-extension-non-result-facts', 'diagnostic-stage',
            'BORROW-CLOSEOUT-002 C10 (BKI253 extension, BP-R244)', refs,
            'FN7, BP-R244: BKI253 cross-checks a capsule contract against its body for result facts only. A '
            're-signed contract that drops a retention atom or an FR1 failure fact still fails closed, as the '
            "consumer's own diagnostic (retention SEM351, failure SEM358; violations SEM351 and SEM202), executed by "
            'TrustBoundaryTests "' + TB_METHOD + '" (both cells pinned here). Not executed: a forged Disjoint on a '
            'capsule (authenticateReturn forgedDisjoint, MIR061 by code reading) and a deferred-template contract '
            '(BORROW-CLOSEOUT-002 C2). Extending BKI253 so each is refused as the producer\'s diagnostic is NEW '
            '(owner decision 9). Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (rev-final-s3 r2 N5)',
            'T5.6 named limit FN7 and BORROW-CLOSEOUT-002 C10.')

    # BP-R261a/b: one new classification rule for a generic policy-discharged List[T] (C6 design item).
    rule = ('BP-R261{0}: NEW. BF-G3 ruling A reads a generic List[T] with T in MustDrop scope as policy-discharged '
            '(not MustDrop), so `use` (SEM164) and the MustDrop visible-take rule (SEM120) do not apply to it by the '
            "contract's own reading; admitting or aligning them needs one new classification rule (BORROW-CLOSEOUT-002 "
            'C6 design item). ')
    carry('false-rejection/generic-use-policy-discharged-list-SEM164',
          'BORROW-CLOSEOUT-002 C6 (generic policy-discharged List classification, BP-R261a)',
          rule.format('a') + 'Since BP-R257g such a Take parameter is discharged only by transfer, and SEM170\'s '
          'suspension advice suggests the refused `use` (rev-final-s2 r2 N3). Record: ' + RECORD + '.',
          'BP-R261a (BORROW-FINAL-INTEGRATION-001 fix round)')
    carry('diagnostic/generic-return-take-list-without-visible-take-SEM120',
          'BORROW-CLOSEOUT-002 C6 (generic policy-discharged List classification, BP-R261b)',
          rule.format('b') + 'The transfer is sound: `return a;` runs 42 natively and in an oracle build; the '
          'concrete @must_drop twin is SEM170 + SEM120 and a concrete List[i32] needs no visible take (FINAL-INT-10 '
          'probe, both modes). Record: ' + RECORD + '.',
          'BP-R261b (BORROW-FINAL-INTEGRATION-001 fix round)')


    # Coordinator order (FINAL-FIX-5): an accepted-unsound generic interface retention of an open-typed input, and
    # its MIR062 sibling on a valid program. Never carried (soundness and BP-R257 (b) rows).
    tw = ['tests/corpus/fail/memory-safety/generic-interface-retention-open-input-escape.buk',
          'tests/corpus/run/memory-safety/generic-interface-retention-open-input-storage-valid.buk',
          'roadmap/assessments/borrow-final-integration-001/probes/tw-a-opaque-views-sv.buk']
    wanted = [path for path in tw if path not in cases]
    if wanted:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/fixround-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/fixround-paths.json -Output .buk/census/fixround-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/fixround-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not entry['header']['problems'], (path, entry['header']['problems'])
            command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~' + path.split('/', 2)[2][:50]
                       + '"') if path.startswith('tests/corpus/') else (
                'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output .buk/borrow-baseline-001/replay')
            census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'], 'reproductionCommand': command, 'route': 'source',
                                    'execution': None})
            cases[path] = census['cases'][-1]
            report.append('case ' + path)
    owner = 'BORROW-FINAL-FIX-005 (BP-R236 open-typed provenance gate)'
    row = new_row('soundness/generic-interface-retention-open-input-escape', 'soundness', owner, [tw[0]],
                  "A generic Build[T: Lend] writes value into out through the interface slot's stated "
                  'backed_by(out, self) and returns out; from a scratch region the list holds a Shared claim of temp: '
                  "native 42, oracle 125 violation, both modes, main 6560eba58 and f25c87075 alike; BP-R236 part 1's "
                  "gate tests the result type for an open type, but an open-typed input's backing reaches the "
                  'non-open result through a retention. Pin expects SEM329 once fixed (red until then). Never '
                  'carried. Record: ' + RECORD + '.',
                  'BORROW-FINAL-INTEGRATION-001 fix round (FINAL-FIX-5)',
                  'Coordinator order: FINAL-FIX probe tw-b-shared-claims.')
    row['partition'] = 'programme-owned'
    row['mechanism']['verdict'] = 'REPAIR'
    row['openGaps'] = ['accepted-unsound']
    if not row['unsafeTwinRefs']:
        row['unsafeTwinRefs'] = []
    if tw[1] not in row['caseRefs']:
        row['caseRefs'].append(tw[1])
    row = new_row('internal-error/generic-opaque-views-retention-MIR062', 'internal-error', owner, [tw[2]],
                  'MIR062 "invalid inferred relation summary" on a valid program (an opaque List[StringView] of views '
                  'retained through a generic body), the internal-error sibling of '
                  'soundness/generic-interface-retention-open-input-escape: BP-R257 (b), fixed before the landing. '
                  'Probe (never a corpus pin, BP-R129): ' + tw[2] + '. Record: ' + RECORD + '.',
                  'BORROW-FINAL-INTEGRATION-001 fix round (FINAL-FIX-5, BP-R257 (b))',
                  'Coordinator order: FINAL-FIX probe tw-a-opaque-views-sv.')
    row['partition'] = 'programme-owned'
    row['mechanism']['verdict'] = 'REPAIR'
    row['openGaps'] = ['repair-owner-FINAL-FIX-5']
    row['sourceRecord']['historicalDiagnosticIds'] = ['MIR062']

    # FINAL-INT-11: rev-final-s1 r1 extras (BP-R265 F2/F3/F5), the BP-R263b FfiTests C2 cell and the a9 MIR062.
    s1 = {
        'ba11': ['tests/corpus/fail/borrow-precision/ba11-fr-' + n + '.buk'
                 for n in ('generic-write', 'concrete-write', 'generic-scratch', 'concrete-scratch', 'generic-return',
                           'concrete-return')],
        'ba11sf': 'tests/borrow-matrix/g10r2/sf-ba11-from-view-carrier-write',
        'r254': 'tests/corpus/fail/memory-safety/bp-r254-fixed-array-span-inferred-scratch.buk',
        'i01': 'tests/corpus/fail/memory-safety/field-of-call-result-retention-escape.buk',
        'twb': ['tests/corpus/fail/memory-safety/generic-interface-retention-open-input-nested-helper.buk',
                'tests/corpus/fail/memory-safety/generic-interface-retention-open-input-forward-generic.buk'],
        'a9': 'roadmap/assessments/borrow-final-integration-001/probes/a9-span-retention-generic.buk',
    }
    wanted = [p for p in s1['ba11'] + [s1['ba11sf'], s1['r254'], s1['i01']] + s1['twb'] + [s1['a9']]
              if p not in cases]
    if wanted:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/fixround-s1-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/fixround-s1-paths.json -Output .buk/census/fixround-s1-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/fixround-s1-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not entry['header']['problems'], (path, entry['header']['problems'])
            command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~' + path.split('/', 2)[2][:50]
                       + '"') if path.startswith('tests/corpus/') else (
                'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output .buk/borrow-baseline-001/replay')
            census['cases'].append({'id': path, 'kind': entry['kind'], 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'], 'reproductionCommand': command, 'route': 'source',
                                    'execution': None})
            cases[path] = census['cases'][-1]
            report.append('case ' + path)

    def twin(row_id, case_id, distinction):
        row = rows[row_id]
        if all(t['caseId'] != case_id for t in row['unsafeTwinRefs']):
            row['unsafeTwinRefs'].append({'caseId': case_id, 'mechanism': row['owner'], 'distinction': distinction,
                                          'reviewed': False})
            report.append('twin ' + row_id + ' <- ' + case_id)

    # (a) BA11 fail twins: main 6560eba58 refuses the From conformance itself (SEM356); the candidate admits the
    # transfer and locates each misuse at the consumer (a fail-closed relaxation under BA11, T4.1).
    ba11 = 'precision/BA11-unnamed-neighbor/g10r-generic-from-take-t-span-write'
    for path in s1['ba11']:
        kind = path.rsplit('-', 1)[1][:-4]
        twin(ba11, path,
             {'write': 'the From result keeps the transferred view\'s loan: the source write is SEM202',
              'scratch': 'the From result stored past its scratch region is SEM202 + SEM329',
              'return': 'the From result returned past its local source is SEM351'}[kind]
             + (' (generic Conv[T])' if '-generic-' in path else ' (concrete High.From)'))
    twin(ba11, s1['ba11sf'],
         'the imported generic Conv[High] keeps the loan across packages: SEM202 at the consumer in both library modes')
    # (b) BP-R254: the inferred-retention fixed-array twin.
    twin('false-rejection/bp-r254-generic-member-scalar-retention-SEM356', s1['r254'],
         'a fixed array of a scratch span stored by inference into a Change Frontier field outlives its region '
         '(SEM202, SEM329 at the block)')
    # (c) BP-R265: the field-of-call-result escape (soundness, never carried), red until FINAL-FIX-6.
    row = new_row('soundness/field-of-call-result-retention-escape', 'soundness',
                  'BORROW-FINAL-FIX-006 (BP-R265, projection chain of a stored call result)', [s1['i01']],
                  'BP-R256 incomplete (rev-final-s1 r1 F1): a field or projection of a borrowing call result stored '
                  'straight into a Change input (`l.AddReserved(Pk(a.AsSpan()).X)`) keeps a view of the callee '
                  'frame\'s local past it: native 7, oracle 7 (no violation report; the read sees a clobbered frame), '
                  'both modes, main 6560eba58 and f25c87075 alike. Pin expects SEM351 once fixed (red until then). '
                  'Never carried. Record: ' + RECORD + '.',
                  'BORROW-FINAL-INTEGRATION-001 fix round (BP-R265, FINAL-FIX-6)',
                  'rev-final-s1 r1 F1 probe i01-field-of-call-result.')
    row['partition'] = 'programme-owned'
    row['mechanism']['verdict'] = 'REPAIR'
    row['openGaps'] = ['accepted-unsound']
    # The tw-b row gains the a4 (nested helper) and a7 (forwarding generic) routes (BP-R265 F2), red until FINAL-FIX-5.
    twb = rows['soundness/generic-interface-retention-open-input-escape']
    for path in s1['twb']:
        if path not in twb['caseRefs']:
            twb['caseRefs'].append(path)
            report.append('tw-b ref ' + path)
    row = new_row('internal-error/generic-span-retention-MIR062', 'internal-error',
                  'BORROW-FINAL-FIX-005 (BP-R236 open-typed provenance gate)', [s1['a9']],
                  'MIR062 "invalid inferred relation summary" (rev-final-s1 r1 F2 a9): a view-struct Src lent through '
                  'the generic Build[T: Lend] slot backed_by(out, self) returns a scratch-backed span out of its region; '
                  'the program is unsafe, so the expected outcome is a located rejection. Candidate and main 6560eba58 '
                  'alike: BP-R257 (b) (a borrow/template-inference owner), fixed before the landing. Probe (never a '
                  'corpus pin, BP-R129): ' + s1['a9'] + '. Record: ' + RECORD + '.',
                  'BORROW-FINAL-INTEGRATION-001 fix round (FINAL-FIX-5, BP-R257 (b), BP-R265 F2)',
                  'rev-final-s1 r1 F2 probe a9-span-retention-generic.')
    row['partition'] = 'programme-owned'
    row['mechanism']['verdict'] = 'REPAIR'
    row['openGaps'] = ['repair-owner-FINAL-FIX-5']
    row['sourceRecord']['historicalDiagnosticIds'] = ['MIR062']
    # BP-R263b: the FfiTests cross-package generic Replace cell joins the C2 row as a test-method case.
    ffi = 'tests/Buk.Tests/FfiTests.fs'
    ffi_method = 'generic Replace frees one old owner in-package and is SEM358 across packages'
    cid = 'test/' + ffi + '#' + ffi_method
    if cid not in cases:
        census['cases'].append({'id': cid, 'kind': 'test-method', 'path': ffi, 'variant': ffi_method,
                                'inputSha256': sha(ffi), 'sourceSha256': sha(ffi), 'header': None,
                                'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~'
                                                       'FfiTests.generic Replace frees one old owner"',
                                'route': 'native', 'execution': None})
        cases[cid] = census['cases'][-1]
        report.append('case ' + cid)
    c2 = rows['false-rejection/source-free-undescribed-template-own-backing']
    if cid not in c2['caseRefs']:
        c2['caseRefs'].append(cid)
        note = (' BP-R263b: the cross-package source build of an imported SwapSlot[T] (`slot.Replace(take next)`) '
                'is SEM358 at the instantiating call (main accepts it); FfiTests pins it, and its in-package cell '
                'still runs and frees one old owner, from source and source-free.')
        c2['mechanism']['reason'] = c2['mechanism']['reason'] + note
        report.append('C2 ref ' + cid)

    # MERGE 70 (FINAL-FIX-3, BP-R264): the never-returning mixed Change+Look false rejection and its seven pins, and
    # the NEW budget-exhaustion residual (BORROW-CLOSEOUT-002 C4b area).
    nr = 'tests/corpus/{0}/relations/never-returns-mixed-{1}.buk'
    nr_run = [nr.format('run', n) for n in ('retention-valid', 'retention-failure-valid', 'retention-method-valid')]
    nr_fail = [nr.format('fail', n) for n in ('retention-kept-write', 'retention-callee-local', 'local-store',
                                               'change-origin-store')]
    wanted = [p for p in nr_run + nr_fail if p not in cases]
    if wanted:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/fixround-ff3-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/fixround-ff3-paths.json -Output .buk/census/fixround-ff3-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/fixround-ff3-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not entry['header']['problems'], (path, entry['header']['problems'])
            census['cases'].append({'id': path, 'kind': entry['kind'], 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'],
                                    'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&'
                                                           'DisplayName~' + path.split('/', 2)[2][:50] + '"',
                                    'route': 'source', 'execution': None})
            cases[path] = census['cases'][-1]
            report.append('case ' + path)
    se = 'tests/Buk.Tests/SemanticExplanationTests.fs'
    se_method = 'returned borrow does not authorize a separate parameter store'
    se_cid = 'test/' + se + '#' + se_method + '/shape=failure,retain=False'
    if se_cid not in cases:
        census['cases'].append({'id': se_cid, 'kind': 'test-method', 'path': se,
                                'variant': se_method + ' (shape: "failure", retain: False)',
                                'inputSha256': sha(se), 'sourceSha256': sha(se), 'header': None,
                                'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~'
                                                       'SemanticExplanationTests.returned borrow does not authorize"',
                                'route': 'native', 'execution': None})
        cases[se_cid] = census['cases'][-1]
        report.append('case ' + se_cid)
    row = new_row('false-rejection/never-returning-mixed-change-look-ceiling-SEM351', 'false-rejection',
                  'BORROW-FINAL-FIX-003 (BP-R264, MirSummaryScheduler no-return ceiling)', [se_cid] + nr_run,
                  'BP-R264 (final pre-check, SemanticExplanation failure cell): a never-returning fallible body with a '
                  'mixed Change+Look signature that stores a Look parameter under a published backed_by was SEM351 at '
                  'its fail exit, because the no-return ceiling (BP-R220a) is built by bodyBound, which refuses the '
                  'mixed pair. FINAL-FIX-3 8db3f96da publishes the plain conservative reading for a never-returning '
                  'body and keeps its retention and failure facts (Std contract diff 0 over 1176 subjects). Unsafe '
                  'twins stay rejected. Record: ' + RECORD + '.',
                  'BORROW-FINAL-INTEGRATION-001 fix round (BP-R263, BP-R264, MERGE 70)',
                  'Final pre-check red SemanticExplanationTests failure cell (FINAL-FIX-3).')
    row['partition'] = 'programme-owned'
    row['mechanism']['verdict'] = 'REPAIR'
    row['openGaps'] = ['fixed-by-FINAL-FIX-3-pending-re-triage']
    for path, distinction in zip(nr_fail, (
            'the published retention keeps the array of the argument borrowed in the holder: a write while the '
            'holder is live is SEM202 at the caller',
            'a caller hands the retaining body a view of its own local: SEM351, the Change input outlives it',
            'the body stores a view of its own frame local into the Change input: SEM351',
            'the stored view comes from another Change input, which no retention admits: SEM351')):
        if all(t['caseId'] != path for t in row['unsafeTwinRefs']):
            row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': row['owner'],
                                          'distinction': distinction, 'reviewed': False})
            report.append('twin ' + path)
    new_row('residual/budget-ceiling-mixed-change-look-drops-contract', 'false-rejection',
            'BORROW-CLOSEOUT-002 C4b (one plain reading for every ceiling)', [],
            'NEW (BP-R264 follow-up): the budget-exhaustion ceiling still drops the whole contract for a mixed '
            'Change+Look signature and holds no retention, so an exhausted retaining body is always rejected at its '
            'store (fail-closed). The repair is one rule, always the plain reading, as FINAL-FIX-3 now does for '
            'no-return bodies. Evidence: roadmap/assessments/borrow-final-integration-001/evidence/m70/'
            'budget-probe.log (FINAL-FIX-3 probe, budget 8: Save versus Plain readings). Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (MERGE 70, coordinator order)',
            'FINAL-FIX-3 budget probe (BP-R264).')

    # BP-R268 (bisect attributions of the final pre-check reds): SharedWeak precision row (C1) and the ThreadScope
    # diagnostic row (C9), each with its test-method case.
    def test_case(path, method, variant, command):
        cid = 'test/' + path + '#' + method + ('/' + variant if variant else '')
        if cid not in cases:
            census['cases'].append({'id': cid, 'kind': 'test-method', 'path': path,
                                    'variant': method + (' (' + variant + ')' if variant else ''),
                                    'inputSha256': sha(path), 'sourceSha256': sha(path), 'header': None,
                                    'reproductionCommand': command, 'route': 'native', 'execution': None})
            cases[cid] = census['cases'][-1]
            report.append('case ' + cid)
        return cid

    sw = test_case('tests/Buk.Tests/SharedWeakTests.fs', 'storage destination backing survives List reserve', None,
                   'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~SharedWeakTests.storage destination backing"')
    new_row('precision/collect-into-list-template-iterator-backing', 'false-rejection',
            'BORROW-CLOSEOUT-002 C1 (BORROW-ELEMENT-BACKING-001, element backing EB(C))', [sw],
            'NEW (BP-R268): since the CLOSEOUT-B merge c989e1308 (BP-R196 open-element template backing, CRS1 '
            'backing-only call retentions) the generic Std.Kernel CollectIntoList[I, D] template publishes '
            'BackedBy(result, iterator, storage) where it published BackedBy(result, storage): an open I.Item may '
            'carry the iterator\'s backing, so the template reading is coarser (sound); a concrete application narrows '
            'it again (CRS1). Keeping the template exact needs per-element backing (EB(C)). SharedWeakTests is '
            're-pinned to the coarser contract. Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (BP-R268, bisect c989e1308)',
            'Final pre-check red SharedWeakTests (bisect attribution).')
    ts = 'tests/Buk.Tests/ThreadScopeNativeTests.fs'
    tsc = 'tests/Buk.Tests/ThreadScopeCaptureNativeTests.fs'
    ts_method = 'Thread Scope accepts SplitAtMut siblings'
    ts_cmd = 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~ThreadScope&FullyQualifiedName~SplitAtMut siblings"'
    ts_refs = [test_case(ts, ts_method, 'pinned=True,conflict=' + c + ',block=True', ts_cmd)
               for c in ('parent-write', 'same-half')]
    ts_refs += [test_case(tsc, ts_method, 'pinned=False,conflict=' + c + ',block=True', ts_cmd)
                for c in ('parent-write', 'same-half')]
    new_row('diagnostic/thread-scope-spawn-loan-origin-unnamed', 'diagnostic-stage',
            'BORROW-CLOSEOUT-002 C9 (BORROW-DIAG-REPORT-SPANS-001)', ts_refs,
            'BP-R268: the four Thread Scope SplitAtMut conflict cells stay a located SEM202, but no longer name "the '
            'borrow taken by the call to \'Spawn\'": WITNESS over the FN4 solver (818ad7bf6) drops the loan origin, '
            'since FN4 removed LoanIssue.Origin. Restore the call-origin name from the FN4 loan facts. Diagnostic '
            'quality only (the verdict is right); carried under BP-R221. Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (BP-R268, bisect 818ad7bf6)',
            'Final pre-check reds ThreadScopeNativeTests / ThreadScopeCaptureNativeTests (bisect attribution).')

    # MERGE 72 (FINAL-FIX, BP-R262c): the landing-order precision row, the pre-existing MIR056 (BP-R257 (c)) and the
    # tw-r2 precision row (C2).
    pr = 'roadmap/assessments/borrow-final-integration-001/probes/'
    m56 = [pr + n for n in ('mir056-opaque-mutview-take-store-valid.buk',
                            'mir056-tw-r1-opaque-mutview-interface-valid.buk',
                            'mir056-tw-r1-opaque-mutview-interface-scratch.buk')]
    tw2 = pr + 'tw-r2-opaque-struct-mutview-valid.buk'
    wanted = [p for p in m56 + [tw2] if p not in cases]
    if wanted:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/fixround-m72-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/fixround-m72-paths.json -Output .buk/census/fixround-m72-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/fixround-m72-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not entry['header']['problems'], (path, entry['header']['problems'])
            census['cases'].append({'id': path, 'kind': entry['kind'], 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'],
                                    'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                           + ' -Output .buk/borrow-baseline-001/replay',
                                    'route': 'source', 'execution': None})
            cases[path] = census['cases'][-1]
            report.append('case ' + path)
    sm = ['tests/corpus/run/memory-safety/carried-loan-std-stringmap-add-failure-payload.buk',
          'tests/corpus/run/memory-safety/fr1-generic-failure-payload-kept-valid.buk']
    for path in sm:
        assert path in cases, path
    new_row('precision/fail-exit-moved-take-input-landing-order', 'false-rejection',
            'BORROW-CLOSEOUT-002 C4b (one derived-write landing per entry)', sm,
            'NEW (MERGE 72, FINAL-FIX BP-R262c): the fail-exit inference landing of a moved Take input is '
            'order-dependent: when several derived-write joins replay one entry at the empty prefix, `key` at '
            'StringMap[Span[u8]].Add lands at the root [] or at Value.Key depending on the join order. FINAL-FIX\'s '
            'intermediate input filter (065636748) surfaced it as SEM358 on these two valid cases; the final '
            'BP-R262c rule does not reach it (both pass), but the landing itself is not canonical. Repair: one '
            'landing per entry, independent of join order. Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (MERGE 72, FINAL-FIX)',
            'FINAL-FIX record: StringMap[Span[u8]].Add fail-exit landing.')
    row = new_row('internal-error/opaque-mutview-take-store-MIR056', 'internal-error',
                  'lane L2 OPAQUE-VIEW-TAKE-STORE-001 (lowering of a store through a taken opaque view)', m56,
                  'Pre-existing outside the programme (BP-R257 (c), BP-R257f): a Take parameter of an opaque over '
                  'MutView[Pair] that stores through its view (`s.Value.B = take t`, directly or through an interface '
                  'method) is MIR056 "invalid storage transfer placement" at the function, on landed main 6560eba58 '
                  '(cb3-bisect) and on the candidate, both modes; the opaque-free twin runs 42 natively and in an '
                  'oracle build. The refusing check MirCleanupVerification.invalidTransferPlacement is byte-unchanged '
                  'in 6560eba58..HEAD, and no programme hunk of MirLowering.fs touches opaque, transfer or retirement '
                  'lowering. Fail-closed (the scratch twin is MIR056 too), no wrong-code twin. Follow-up: '
                  'roadmap/slices/OPAQUE-VIEW-TAKE-STORE-001.md. Record: ' + RECORD + '.',
                  'BP-R257 (c) (FINAL-FIX tw-r1, MERGE 72)',
                  'FINAL-FIX probe tw-r1-opaque-mutview and its storage twin.')
    row['partition'] = 'unassigned'
    row['mechanism']['verdict'] = 'REPAIR'
    row['openGaps'] = ['repair-owner-OPAQUE-VIEW-TAKE-STORE-001']
    row['sourceRecord']['historicalDiagnosticIds'] = ['MIR056']
    new_row('precision/opaque-holder-mutview-take-slot-SEM351', 'false-rejection',
            'BORROW-CLOSEOUT-002 C2 (BORROW-TEMPLATE-DEFERRED-PATHS-001)', [tw2],
            'NEW (MERGE 72, FINAL-FIX tw-r2): an opaque over Holder { M: MutView[Pair] } passed by take into an '
            'interface slot whose implementation stores a storage-backed Box through s.Value.M is SEM351 at the '
            'callee ("the caller cannot retain into that token\'s referent"): sound and fail-closed, on main '
            '6560eba58 and on the candidate. Admitting it needs a retention target at a token path inside an opaque '
            'Take input (a stated boundary fact). Record: ' + RECORD + '.',
            'BORROW-FINAL-INTEGRATION-001 fix round (MERGE 72, FINAL-FIX)',
            'FINAL-FIX probe tw-r2-opaque-struct-mutview.')

    # rev-fix-1 r1 F3 (FINAL-FIX member review): four more opaque-over-MutView shapes join the MIR056 row.
    rf = [pr + 'mir056-revfix1-' + n + sv + '.buk'
          for n in ('f2-opaque-direct', 'f5-generic-opaque-direct', 'f6-inline-opaque', 'f7-inline-generic-opaque')
          for sv in ('-sv', '')]
    wanted = [p for p in rf if p not in cases]
    if wanted:
        with open('.buk/census/fixround-rf1-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/fixround-rf1-paths.json -Output .buk/census/fixround-rf1-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/fixround-rf1-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not entry['header']['problems'], (path, entry['header']['problems'])
            census['cases'].append({'id': path, 'kind': entry['kind'], 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'],
                                    'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                           + ' -Output .buk/borrow-baseline-001/replay',
                                    'route': 'source', 'execution': None})
            cases[path] = census['cases'][-1]
            report.append('case ' + path)
    m56row = rows['internal-error/opaque-mutview-take-store-MIR056']
    for path in rf:
        if path not in m56row['caseRefs']:
            m56row['caseRefs'].append(path)
            report.append('MIR056 ref ' + path)
    note = (' rev-fix-1 r1 F3: the same MIR056 for field stores through an opaque over MutView[Pair] (f2), a generic '
            'opaque G[T]: T at MutView (f5), an inline opaque W { M: MutView[Pair]; } (f6) and an inline generic '
            'opaque (f7), scratch and storage twins alike, on main and the candidate.')
    if note not in m56row['mechanism']['reason']:
        m56row['mechanism']['reason'] += note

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
