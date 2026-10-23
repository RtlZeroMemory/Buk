"""BORROW-CLOSEOUT-002 (CO-INT, T5.6): the exit-gate gap list of gates 1-3, derived from the live census.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/gap-list.py

Reads `roadmap/assessments/borrow-baseline-001/census.json` (never writes it) and writes `gap-list.json` and
`gap-list.md` beside this script. Scope, with the executor's view (BP-R90, BP-R168): every open applicable
soundness row (gate 1) and internal-error row (gate 2), whatever its partition, and every open programme-owned
false-rejection row (gate 3). Residual false-rejection rows are the residual register, not gate-3 gaps.

Each open gap of a row maps to the action that closes it, in one of five groups:
  A  pin an existing case and execute it (the executor alone writes `adjudicated`);
  B  write a twin, variant or headed case, then execute it;
  C  needs a reviewed argument (safety argument, reviewed unsafe twins, reviewed contract repair);
  D  owned by a BORROW-CLOSEOUT-002 member (C1-C11), closed by its merge;
  E  unreachable or obsolete, closed by a written argument.
Beside the listed `openGaps`, the ledger's structural closure rules add `structural:` gaps (a BP-R32 reviewed contract
repair, reviewed twins, a false-rejection safety argument). A row's group is the hardest of its gaps (E, D, C, B, A in
that order of precedence), unless OVERRIDES names it.
"""
import json
import os

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
HERE = os.path.dirname(os.path.abspath(__file__))

# Row overrides: (group, member or None, reason). Each one is a reading of the row's own record.
OVERRIDES = {
    'precision/replace-result-upper-bound-includes-replacing-value': (
        'D', 'C1', 'still rejects (SEM351): a Replace result read as the container backing is the EB(C) row of C1'),
    'false-rejection/slot-box-option-open-item-sem351': (
        'D', 'C2', 'sprint spec C2 names slot-box-option-open-item-sem351 (boxopt-storage)'),
    'backlog/IE-29': ('E', None, 'historical id with no description, case or reproduction: re-derive or close obsolete'),
    'backlog/IE-30': ('E', None, 'historical id with no description, case or reproduction: re-derive or close obsolete'),
    'backlog/IE-32': ('E', None, 'historical id with no description, case or reproduction: re-derive or close obsolete'),
}

PRECEDENCE = {'E': 5, 'D': 4, 'C': 3, 'B': 2, 'A': 1}

# The ledger's structural closure rules (BorrowBaselineLedgerTests), which hold beyond a row's listed gaps:
# sprintOneOpenSoundness keys close only through a reviewed contract repair (BP-R32); an adjudicated row's twins are
# reviewed; an adjudicated false-rejection row has a safety argument.
SPRINT_ONE = ('claim/C33/', 'fallible-join/a/', 'claim/C06/', 'integration-observation/BP-R32/',
              'integration-observation/BP-R45/', 'integration-observation/BP-R61/',
              'integration-observation/BP-R49/closure-token-scratch-escape',
              'integration-observation/BP-R28/consumer-generic-step-ABI002',
              'integration-observation/BP-R28/closure-capture-scratch-escape',
              'integration-observation/BP-R28/stated-contract-look-input-escape',
              'integration-observation/BP-R28/failure-payload-scratch-escape',
              'member-observation/SOLVER/raw/C06-coincident', 'claim/C05/T2b')


def structural_gaps(row, listed):
    extra = []
    key = row['id']
    if any(key.startswith(prefix) for prefix in SPRINT_ONE) and not row.get('contractRepair') and             not any(gap.startswith('contract-repair') for gap in listed):
        extra.append(('structural:contract-repair', 'C',
                      'BP-R32 Sprint-1 contract row: closes only through a reviewed contract repair'))
    twins = row.get('unsafeTwinRefs') or []
    if twins and not all(twin.get('reviewed') for twin in twins) and 'unsafe-twin' not in listed:
        extra.append(('structural:twin-review', 'C', 'adjudication needs every pinned twin reviewed'))
    argument = row.get('contractArgument') or {}
    if row['censusKind'] == 'false-rejection' and not (argument.get('text') and argument.get('path')) and             'safety-argument' not in listed:
        extra.append(('structural:safety-argument', 'C', 'adjudication needs a safety argument'))
    return extra


def gap_action(gap, row):
    """Return (group, action) for one open gap of a row."""
    twins = row.get('unsafeTwinRefs') or []
    if gap.startswith('repair-owner-') or gap == 'carried-BORROW-CLOSEOUT-002' or gap.startswith('nested-token'):
        return 'D', 'closed by the owning member\'s merge and its executed anchors'
    if gap in ('current-execution-in-ledger',):
        return 'A', 'test-method references: execute in the pre-check full suite and record the TRX observation'
    if gap in ('current-execution', 'integration-executed-observation'):
        return 'A', 'execute the existing references on the integrated tree (re-triage executor)'
    if gap.startswith('retriage-') and gap.endswith('-executed-not-judged-fixed'):
        return 'B', ('executed but not judgeable: give the reference a verdict header (or the located '
                     'diagnostic it now reports, with a reviewed reason) and re-execute')
    if gap.startswith('retriage-') and gap.endswith('-still-reproduces'):
        return 'D', 'the defect still reproduces: needs its owning repair'
    if gap == 'unsafe-twin':
        if twins and all(not twin.get('reviewed') for twin in twins):
            return 'C', 'review the %d pinned unsafe twin(s) (reviewer batch), then mark them reviewed' % len(twins)
        if twins:
            return 'C', 'review the remaining unreviewed unsafe twin(s)'
        return 'B', 'write the unsafe twin(s) as corpus cases, execute them, then have them reviewed'
    if gap == 'safety-argument':
        return 'C', 'write the safety argument (contractArgument) for reviewer acceptance'
    if gap in ('contract-repair', 'contract-repair-review-pending', 'contract-unsound-in-sprint-1'):
        return 'C', 'reviewed contract repair (BP-R32: slice spec plus hash-pinned review evidence)'
    if gap == 'member-review-pending':
        return 'C', 'the member review the row waits for'
    if gap.startswith('repair-in-progress-'):
        return 'C', 'stale owner label (the member landed): re-adjudicate against the executed cases with an argument'
    if gap.startswith('owning-repair') or gap == 'owning-mechanism-adjudication':
        return 'C', 'state which landed repair closes it (argument) or route it to a member'
    if gap.startswith('missing-pin:'):
        return 'B', 'the pinned probe lived under an ignored .buk path and is gone: commit a headed case for it'
    if gap == 'missing-executable-pin':
        return 'B', 'no committed case: write the reproduction as a headed case and execute it'
    if gap.startswith('variant:'):
        return 'B', 'give variant %s an executed headed case (or name an existing one)' % gap[len('variant:'):]
    if gap in ('historical-applicability', 'current-applicability'):
        return 'E', 're-derive the historical row or close it obsolete with an argument'
    if gap in ('complete-reproduction-route-and-current-stage', 'sibling-and-source-free-boundaries') or \
            gap.startswith('sibling-probes-'):
        return 'B', 'write the named sibling/boundary probes as headed cases and execute them'
    return 'C', 'unrecognized gap: needs a written reading'


def observed(row):
    seen = {}
    for observation in row.get('observations') or []:
        outcome = observation.get('outcome')
        ids = ','.join(observation.get('diagnosticIds') or [])
        exit_code = observation.get('exitCode')
        text = outcome + ((' ' + ids) if ids else '') + ((' exit %s' % exit_code) if exit_code is not None else '')
        seen[observation['caseId']] = text
    return seen


def main():
    with open(os.path.join(os.getcwd(), CENSUS), encoding='utf-8') as handle:
        census = json.load(handle)
    entries = []
    for row in census['rows']:
        kind = row['censusKind']
        if row['status'] != 'open' or row['applicability']['state'] == 'non-census':
            continue
        if kind == 'soundness':
            gate = 1
        elif kind == 'internal-error':
            gate = 2
        elif kind == 'false-rejection' and row['partition'] == 'programme-owned':
            gate = 3
        else:
            continue
        gaps = [{'gap': gap, 'group': group, 'action': action}
                for gap in row['openGaps'] for group, action in [gap_action(gap, row)]]
        gaps += [{'gap': gap, 'group': group, 'action': action}
                 for gap, group, action in structural_gaps(row, row['openGaps'])]
        member = None
        reason = None
        if row['id'] in OVERRIDES:
            group, member, reason = OVERRIDES[row['id']]
        else:
            group = max((gap['group'] for gap in gaps), key=PRECEDENCE.get, default='C')
            owner = row['owner'] or ''
            if 'BORROW-CLOSEOUT-002 C' in owner:
                member = owner.split('BORROW-CLOSEOUT-002 ')[1].split(' ')[0]
                # A member's merged row whose only gaps are executions (A) waits for the re-triage executor, not
                # for its member.
                if group != 'A':
                    group = 'D'
        twins = row.get('unsafeTwinRefs') or []
        entries.append({
            'id': row['id'], 'gate': gate, 'kind': kind, 'partition': row['partition'], 'owner': row['owner'],
            'verdict': row['mechanism']['verdict'], 'group': group, 'member': member, 'override': reason,
            'caseRefs': len(row['caseRefs']), 'twins': len(twins),
            'reviewedTwins': sum(1 for twin in twins if twin.get('reviewed')),
            'hasSafetyArgument': bool(row.get('contractArgument') and row['contractArgument'].get('text')),
            'gaps': gaps, 'observed': observed(row)})
    entries.sort(key=lambda entry: (entry['group'], entry['gate'], entry['id']))
    counts = {}
    for entry in entries:
        key = entry['group']
        counts.setdefault(key, {'total': 0, 'gate1': 0, 'gate2': 0, 'gate3': 0})
        counts[key]['total'] += 1
        counts[key]['gate%d' % entry['gate']] += 1
    result = {'census': CENSUS, 'scope': 'open applicable soundness and internal-error rows; open programme-owned '
                                         'false-rejection rows', 'counts': counts, 'rows': entries}
    with open(os.path.join(HERE, 'gap-list.json'), 'w', encoding='utf-8', newline='\n') as handle:
        json.dump(result, handle, indent=2, ensure_ascii=False)
        handle.write('\n')

    names = {'A': 'pin an existing case and execute', 'B': 'write a twin, variant or headed case, then execute',
             'C': 'needs a reviewed argument', 'D': 'owned by a member (C1-C11)',
             'E': 'unreachable or obsolete, with an argument'}
    lines = ['# BORROW-CLOSEOUT-002: exit-gate gap list (gates 1-3)', '',
             'Generated by [gap-list.py](gap-list.py) from the live census; the JSON twin is',
             '[gap-list.json](gap-list.json). Do not edit by hand: rerun the script after each census change.', '',
             'Scope: every open applicable soundness row (gate 1) and internal-error row (gate 2), in any',
             'partition, and every open programme-owned false-rejection row (gate 3). A row\'s group is the hardest',
             'of its gaps (E, D, C, B, A), unless the script\'s override table names it with a reason.', '',
             '| Group | Meaning | Rows | Gate 1 | Gate 2 | Gate 3 |', '| --- | --- | --- | --- | --- | --- |']
    for group in 'ABCDE':
        count = counts.get(group, {'total': 0, 'gate1': 0, 'gate2': 0, 'gate3': 0})
        lines.append('| %s | %s | %d | %d | %d | %d |' % (group, names[group], count['total'], count['gate1'],
                                                         count['gate2'], count['gate3']))
    lines.append('| all | | %d | %d | %d | %d |' % (
        len(entries), sum(1 for e in entries if e['gate'] == 1), sum(1 for e in entries if e['gate'] == 2),
        sum(1 for e in entries if e['gate'] == 3)))
    for group in 'ABCDE':
        rows = [entry for entry in entries if entry['group'] == group]
        if not rows:
            continue
        lines += ['', '## Group %s: %s' % (group, names[group]), '',
                  '| Row | Gate | Partition | Twins (reviewed) | Gaps and closing actions | Last executed |',
                  '| --- | --- | --- | --- | --- | --- |']
        for entry in rows:
            gaps = '; '.join('`%s` (%s): %s' % (gap['gap'], gap['group'], gap['action']) for gap in entry['gaps'])
            if entry['override']:
                gaps = ('**%s%s**; ' % (entry['override'], (' (' + entry['member'] + ')') if entry['member'] else '')
                        + gaps)
            elif entry['member']:
                gaps = '**%s**; ' % entry['member'] + gaps
            seen = '; '.join('%s: %s' % (os.path.basename(case), text) for case, text in entry['observed'].items())
            lines.append('| `%s` | %d | %s | %d (%d) | %s | %s |' % (
                entry['id'], entry['gate'], entry['partition'], entry['twins'], entry['reviewedTwins'],
                gaps.replace('|', '\\|'), (seen or '-').replace('|', '\\|')))
    with open(os.path.join(HERE, 'gap-list.md'), 'w', encoding='utf-8', newline='\n') as handle:
        handle.write('\n'.join(lines) + '\n')
    print(json.dumps(counts, sort_keys=True))


main()
