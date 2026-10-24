"""BORROW-CLOSEOUT-002 (CO-INT, rulings CO-R20(a), CO-R74, CO-R76): the fallible-join/a rows' missing pins, by script.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/fj-census.py [--apply]

The eight rows pinned `.buk/product-workers/final-s3-r3/p-*` (an ignored path, gone). The probes were recovered from the
main checkout archive; their copies and executed results are in `evidence/fallible-join-a-historical/README.md`.
  - p-struct, p-tuple: the headed copy (SEM174, located) and its valid neighbour become executing references; the
    missing-pin gap closes and the row waits for the re-triage executor (`current-execution`).
  - p-assign, p-let, p-letty, p-nested, p-var: today's language refuses the historical shape before ownership analysis
    (SEM144, SEM149), so the historical row cannot reproduce: the missing-pin gap becomes `historical-applicability`
    (gap class E) with that argument, for the reviewer batch.
  - p-match: accepted correctly (native and oracle 42); its published failure set over-approximates, recorded as the new
    row precision/fallible-join-disposition-set-includes-non-failure-path (CO-R76, owner C6, open; the probe stays
    unpinned as a run case until C6's fix).
Dry run unless --apply. Idempotent. Run merge-census.py's repins and the ledger after.
"""
import argparse
import hashlib
import importlib.util
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EVID = 'roadmap/assessments/borrow-closeout-002/gates/evidence/fallible-join-a-historical/'
G = 'tests/corpus/%s/borrow-closeout-gates/%s.buk'
MISSING = 'missing-pin:.buk/product-workers/final-s3-r3/'

PINNED = {name: [G % ('fail', 'gates-join-a-%s-historical' % name), G % ('run', 'gates-join-a-%s-eat-valid' % name)]
          for name in ('p-struct', 'p-tuple')}
OBSOLETE = {'p-assign': 'SEM144: `List[i32].Create(0)` needs a storage destination (`in: storage`), which `Mixed` has none of',
            'p-let': 'SEM149: `let x = l;` would make a second owner of a local\'s storage',
            'p-letty': 'SEM149: `let x: List[i32] = l;` would make a second owner of a local\'s storage',
            'p-nested': 'SEM149: `let x = l;` (in the nested branch) would make a second owner of a local\'s storage',
            'p-var': 'SEM149: `var x = l;` would make a second owner of a local\'s storage'}
NEW_ROW = 'precision/fallible-join-disposition-set-includes-non-failure-path'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    spec = importlib.util.spec_from_file_location('merge_census', 'roadmap/assessments/borrow-closeout-002/merge-census.py')
    with open(CENSUS, encoding='utf-8') as handle:
        census = json.load(handle)
    rows = {row['id']: row for row in census['rows']}
    cases = {case['id'] for case in census['cases']}
    report = []
    wanted = sorted({ref for refs in PINNED.values() for ref in refs if ref not in cases})
    if wanted:
        os.makedirs('.buk/census', exist_ok=True)
        listing, output = '.buk/census/fj-paths.json', '.buk/census/fj-projection.json'
        with open(listing, 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command', 'pwsh ./tools/borrow-matrix.ps1 census -Path ' + wanted[0]
                        + ' -CensusPaths ' + listing + ' -Output ' + output], check=True, capture_output=True)
        with open(output, encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not (entry['header'] or {}).get('problems'), (path, entry['header'])
            census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'],
                                    'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                                           + os.path.basename(path)[:-4][:50] + '"',
                                    'route': 'source', 'execution': None})
            report.append('case ' + path)
    for name in ['p-assign', 'p-let', 'p-letty', 'p-match', 'p-nested', 'p-struct', 'p-tuple', 'p-var']:
        row = rows['fallible-join/a/' + name]
        # The absent pin becomes the recovered copy (a present pin is content-bound, BorrowBaselineLedgerTests).
        old = '.buk/product-workers/final-s3-r3/' + name
        copy = EVID + name + '.buk'
        for pin in row['historicalPins']:
            if pin['path'] == old:
                with open(copy, 'rb') as handle:
                    digest = hashlib.sha256(handle.read()).hexdigest()
                pin.update({'path': copy, 'present': True, 'sourceSha256': digest,
                            'reason': 'recovered copy of the absent historical pin ' + old + '/src/main.buk (main checkout '
                                      'archive, LF; ' + EVID + 'README.md)'})
                report.append('pin fallible-join/a/%s -> %s' % (name, copy))
        gap = MISSING + name
        if gap not in row['openGaps']:
            continue
        row['openGaps'] = [g for g in row['openGaps'] if g != gap]
        if name in PINNED:
            for ref in PINNED[name]:
                if ref not in row['caseRefs']:
                    row['caseRefs'].append(ref)
            new_gap = 'current-execution'
            note = ('CO-R20(a)/CO-R74: the historical probe was recovered (' + EVID + name + '.buk, README) and is pinned '
                    'as ' + PINNED[name][0] + ' (SEM174 located at the Take parameter, shadow-assert native build on '
                    '854a229e9) beside its valid neighbour ' + PINNED[name][1] + ' (42 native and oracle).')
        elif name == 'p-match':
            new_gap = 'current-execution'
            note = ('CO-R74/CO-R76: the historical probe was recovered (' + EVID + 'p-match.buk, README): accepted correctly '
                    '(native 42, oracle 42, `_ = l;` reclaims the owner before the failure point); its published failure '
                    'set Committed(Eat)|Reclaimed(application) over-approximates, row ' + NEW_ROW + '.')
        else:
            new_gap = 'historical-applicability'
            note = ('CO-R74 language-obsolete argument (gap class E): the recovered historical probe (' + EVID + name
                    + '.buk, README) is refused before ownership analysis by today\'s language (' + OBSOLETE[name]
                    + '), so the historical shape cannot be written and the row cannot reproduce; the class stays '
                    'covered by the SEM174 pins of its siblings.')
        if new_gap not in row['openGaps']:
            row['openGaps'].append(new_gap)
        row['mechanism']['reason'] += ' ' + note
        report.append('row fallible-join/a/%s: %s -> %s' % (name, gap, new_gap))
    if NEW_ROW not in rows:
        module = importlib.util.module_from_spec(spec)
        source = open('roadmap/assessments/borrow-closeout-002/merge-census.py', encoding='utf-8').read()
        exec(compile(source.replace('\nmain()\n', '\n'), 'merge-census.py', 'exec'), module.__dict__)
        census['rows'].append(module.member_open_row(
            NEW_ROW, 'diagnostic-stage', EVID + 'README.md',
            'CO-R76 (fallible-join/a p-match, ' + EVID + 'p-match.buk): `match v { 0 => { Eat(take l); return 0; }, _ => '
            '{ _ = l; }, }; return try FA(v);` is accepted correctly (native 42, oracle 42) but publishes '
            '`fallible-take-dispositions: parameter[1]=Committed(Eat)|Reclaimed(application)`; Committed(Eat) belongs to the '
            'v == 0 path, which has no failure edge.',
            'The published disposition set lists the dispositions that reach failure edges only (here Reclaimed). Not '
            'soundness: every member means consumed and consumers handle all members; a fact-accuracy precision defect. '
            'With B2 (residual/BB1/take-consumption-summary) in C6\'s failure-disposition publication queue; p-match is '
            'pinned with a fact-text check after the fix.',
            'BORROW-CLOSEOUT-002 CO-INT gate work (CO-R76)', 'BORROW-CLOSEOUT-002 C6'))
        report.append('added row ' + NEW_ROW)
        accounting = census['provisionalAccounting']
        accounting['sourceRows'] = len(census['rows'])
        kinds = {}
        for row in census['rows']:
            kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
        accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0)
                                                   for kind in accounting['candidateSourceRowsByKind']}
        for partition in accounting['partitionCounts']:
            accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)
    census['provisionalAccounting']['canonicalCases'] = len(census['cases'])
    open_rows = [row for row in census['rows']
                 if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
    census['provisionalAccounting']['applicableOpenSourceRows'] = len(open_rows)
    census['provisionalAccounting']['linkedOpenObligationIds'] = len(
        {link for row in open_rows for link in row['applicability']['censusRefs']})
    print('\n'.join(report) or 'no change')
    if args.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
