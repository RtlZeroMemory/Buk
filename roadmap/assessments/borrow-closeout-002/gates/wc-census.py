"""BORROW-CLOSEOUT-002 (CO-INT): CO-R20(c) / CO-R79 witness records of the miscompile rows WC-05/12/17/18.

Run from the integration worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/wc-census.py [--apply]

CO-R20(c): a miscompile-of-valid-program row closes when every valid reference meets its header natively and in an
oracle build on the integrated tree AND is a discriminating witness (a recorded failing run on the miscompiling code,
the parent of the fix commit, CO-R79). The executed records are `gates/evidence/wc-witnesses.jsonl` (parents, run in
the scratch worktree) and `gates/evidence/wc-witnesses-head.jsonl` (the integrated tree). A reference that also runs
42 on the parent is a control, named as such: it shows the fixture builds there, not the defect. This script checks
both conditions from the evidence and, for each row that meets them, replaces the executed-not-judged gap by the
witness record in the row's reason; the re-triage executor (BP-R90) still adjudicates (integration-executed-observation).
Dry run unless --apply. Idempotent.
"""
import argparse
import json

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EVIDENCE = 'roadmap/assessments/borrow-closeout-002/gates/evidence/'
GAP = 'retriage-6b12fb819-executed-not-judged-fixed'
EXEC_GAP = 'integration-executed-observation'
ROWS = ('backlog/WC-05', 'backlog/WC-12', 'backlog/WC-17', 'backlog/WC-18')
MARK = 'CO-R20(c) witness record (CO-R79):'


def load(name):
    with open(EVIDENCE + name, encoding='utf-8') as handle:
        return [json.loads(line) for line in handle if line.strip()]


def failing(record):
    """A recorded failing run on the miscompiling code: a wrong exit or crash, or an internal compiler error."""
    if record.get('buildExit') == 0:
        return record.get('runExit') not in (None, 42)
    return any(code.startswith(('MIR', 'HIR')) for code in record.get('diagnostics') or []) \
        and 'internal compiler error' in (record.get('firstLines') or '')


def describe(record):
    if record.get('buildExit') == 0:
        code = record['runExit']
        return 'exit %s' % (hex(code & 0xFFFFFFFF) if code < 0 else code)
    return 'ICE %s' % '/'.join(record.get('diagnostics') or [])


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    parents = load('wc-witnesses.jsonl')
    head = load('wc-witnesses-head.jsonl')
    with open(CENSUS, encoding='utf-8') as handle:
        census = json.load(handle)
    rows = {row['id']: row for row in census['rows']}
    report = []
    for row_id in ROWS:
        row = rows[row_id]
        short = row_id.split('/')[-1]
        valid = list(row['caseRefs'])
        witnesses, controls, missing = [], [], []
        for ref in valid:
            now = [r for r in head if r['row'] == short and r['case'] == ref]
            modes = {r['mode']: r for r in now}
            if not all(m in modes and modes[m]['buildExit'] == 0 and modes[m].get('runExit') == 42
                       for m in ('native', 'oracle')):
                missing.append('%s: not 42 native + oracle on the integrated tree' % ref)
                continue
            # the latest parent records per case (later runs with the case text of the fix commit supersede
            # the earlier ones that failed on an unrelated grant or front-end drift)
            before = [r for r in parents if r['row'] == short and r['case'] == ref]
            bad = [r for r in before if failing(r)]
            if bad:
                witnesses.append('%s (%s at %s)' % (ref.split('/')[-1], ', '.join(sorted({describe(r) for r in bad})),
                                                    bad[-1]['parent']))
            elif any(r.get('buildExit') == 0 and r.get('runExit') == 42 for r in before):
                controls.append('%s (42 at %s: control)' % (ref.split('/')[-1], before[-1]['parent']))
            else:
                missing.append('%s: no recorded run on the parent' % ref)
        head_commit = sorted({r['parent'] for r in head if r['row'] == short})
        if missing or not witnesses:
            report.append('%s stays open: %s' % (row_id, '; '.join(missing) or 'no discriminating witness'))
            continue
        note = ('%s every valid reference runs 42 natively and in oracle builds on the integrated tree (%s); '
                'discriminating witnesses: %s%s. Evidence: %swc-witnesses.jsonl, wc-witnesses-head.jsonl.'
                % (MARK, ', '.join(head_commit), '; '.join(witnesses),
                   ('; controls: ' + '; '.join(controls)) if controls else '', EVIDENCE))
        if MARK not in row['mechanism']['reason']:
            row['mechanism']['reason'] = row['mechanism']['reason'] + ' ' + note
            report.append('reason ' + row_id + ': ' + note)
        if GAP in row['openGaps']:
            row['openGaps'] = [gap for gap in row['openGaps'] if gap != GAP]
            if EXEC_GAP not in row['openGaps']:
                row['openGaps'].append(EXEC_GAP)
            report.append('closed ' + row_id + ' ' + GAP)
    print('\n'.join(report) or 'no change')
    if args.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')
        print('written ' + CENSUS)


if __name__ == '__main__':
    main()
