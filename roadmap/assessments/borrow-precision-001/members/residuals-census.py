"""RESIDUALS member census update (BORROW-PRECISION-001; rulings BP-R77, BP-R94, BP-R101, BP-R117).

Run from the worktree root:
    python roadmap/assessments/borrow-precision-001/members/residuals-census.py ffe430cce

1. Renames the CB1 census keys to CRS1 in one place (decision CRS1, BP-R101): row ids, source keys,
   census references, owners, gaps and texts (historical source records keep their wording under the
   renamed key).
2. Moves the case pins of the cells CRS1 flips from fail/ to run/ (observations on the old input move
   to historicalObservations through the re-pin below).
3. Re-pins every census sourceFiles hash and every case pin whose file changed since the base, via
   the borrow-matrix census projection (`tools/borrow-matrix.ps1 census`), never by hand. A drifted
   file must be in `git diff --name-only <base>`.
4. Adjudicates the rows this member's tasks own (CRS1 rows, v11). contractRepair (with the member
   review evidence) is added after the member review.
5. Recomputes the accounting counters.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-precision-001/members/residuals.md'
TRIGGER = 'BORROW-PRECISION-001 RESIDUALS (Sprint 4), decision CRS1'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []


# 1. CB1 -> CRS1, everywhere but the historical source records.
def rename_text(value):
    if isinstance(value, str):
        return value.replace('owner-decision-CB1', 'decision-CRS1').replace('CB1', 'CRS1')
    if isinstance(value, list):
        return [rename_text(item) for item in value]
    if isinstance(value, dict):
        return {key: (item if key == 'sourceRecord' else rename_text(item)) for key, item in value.items()}
    return value


for index, row in enumerate(census['rows']):
    renamed = rename_text(row)
    if renamed != row:
        census['rows'][index] = renamed
        report.append('renamed ' + row['id'] + (' -> ' + renamed['id'] if renamed['id'] != row['id'] else ''))
rows = {row['id']: row for row in census['rows']}
cases = {case['id']: case for case in census['cases']}

# 2. Moved pins.
MS = 'tests/corpus/fail/memory-safety/'
RS = 'tests/corpus/run/memory-safety/'
MOVED = {
    MS + 'g10b-collect-shared-claim-change-helper.buk': RS + 'g10b-collect-shared-claim-valid.buk',
    MS + 'g10b-loop-shared-claim-change-helper.buk': RS + 'g10b-loop-shared-claim-valid.buk',
    MS + 'g3c-default-collect-claim-change-helper.buk': RS + 'g3c-default-collect-fail-path-closes.buk',
    MS + 'claim-change-to-change-store.buk': RS + 'claim-change-to-change-store-valid.buk',
    MS + 'collect-claim-retaining-resources-discharge.buk': RS + 'collect-claim-retaining-resources-discharge.buk',
    'tests/corpus/fail/relations/confref-collect-forwarded-item-field-change-helper.buk':
        'tests/corpus/run/relations/confref-collect-forwarded-item-field.buk'}


def rename(value):
    return MOVED.get(value, value)


for old, new in MOVED.items():
    case = cases.get(old)
    if case is None:
        continue
    case['id'] = case['path'] = new
    case['reproductionCommand'] = case['reproductionCommand'].replace(
        old.rsplit('/', 1)[1][:-4], new.rsplit('/', 1)[1][:-4])
    cases[new] = cases.pop(old)
    report.append('moved case ' + old + ' -> ' + new)
for row in census['rows']:
    row['caseRefs'] = [rename(ref) for ref in row['caseRefs']]
    for twin in row['unsafeTwinRefs']:
        twin['caseId'] = rename(twin['caseId'])
    for variant in row.get('requiredVariants', []):
        variant['caseRefs'] = [rename(ref) for ref in variant['caseRefs']]
    for observation in row['observations'] + row.get('historicalObservations', []):
        observation['caseId'] = rename(observation['caseId'])

# 3a. Source files.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

# 3b. Test-method cases keep their method identity; a changed file is re-pinned.
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed:
        current = sha(case['path'])
        if case['sourceSha256'] != current or case['inputSha256'] != current:
            case['sourceSha256'] = case['inputSha256'] = current
            report.append('method ' + case['id'])

# 3c. File and package cases through the borrow-matrix census projection.
# A library change (CRS1's Std.Kernel Collect contract) drifts every file and package case: each
# case input hashes the library input (borrow-matrix.ps1 Get-LibraryInputHash), so then every such
# case is re-projected and the census library identity re-pinned (BP-R149).
renamed_new = set(MOVED.values())
library_changed = any(path.startswith('lib/') for path in changed)
projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (library_changed or case['path'] in changed
                                                                or case['path'] in renamed_new
                                                                or any(path.startswith(case['path'].rstrip('/') + '/')
                                                                       for path in changed))})
os.makedirs('.buk/residuals-census', exist_ok=True)
with open('.buk/residuals-census/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
if projected_paths:
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                    + ' -CensusPaths .buk/residuals-census/census-paths.json'
                    + ' -Output .buk/residuals-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/residuals-census/census-projection.json', encoding='utf-8-sig') as handle:
        projection = json.load(handle)
    projected = {case['id']: case for case in projection['cases']}
    if census['libraryInputSha256'] != projection['libraryInputSha256']:
        assert library_changed, 'unexplained library identity drift'
        census['libraryInputSha256'] = projection['libraryInputSha256']
        report.append('library identity')
else:
    projected = {}
for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations'] if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')


# 4. Adjudications.
def adjudicate(key, verdict, reason, flipped, gaps, owner=None, partition=None, refs=None, twins=None, impact='none'):
    row = rows[key]
    text = reason + ' Flipped pins: ' + (', '.join(flipped) if flipped else 'none') + '. Record: ' + RECORD + '.'
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {'verdict': verdict, 'reason': text + ' Earlier reason: ' + earlier,
                        'trigger': TRIGGER, 'stdImpact': impact}
    row['openGaps'] = gaps
    if owner is not None:
        row['owner'] = owner
    if partition is not None:
        row['partition'] = partition
    for ref in refs or []:
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    for twin in twins or []:
        if all(existing['caseId'] != twin['caseId'] for existing in row['unsafeTwinRefs']):
            row['unsafeTwinRefs'].append(twin)
    report.append('adjudicated ' + key)


FM = 'tests/corpus/fail/memory-safety/'
CRS1_REASON = (
    'Decision CRS1 (ratified, BP-R101; NEW at the contract level, REPAIR-sized in code): a Change input that is '
    'not a write token is a retention source for its allocation backing only (BoundarySignature.isRetentionSource, '
    'RetainedDependencies.AllocationBacking at the caller, BorrowForwarding.retainedBacking in the callee, '
    'MirRelationInference inferring it), and Std.Kernel Iterator.Collect states [backed_by(result, storage, self)]. '
    'The flipped pins run 42 (g3c 41: one item discharged on the failure path) natively and under '
    'poison-quarantine-v1, in both verification modes; the unsafe twins (c1, c3, the change-shared, closure, '
    'callable, generic, Box, interface and async-carrier variants) stay SEM351 where the scratch-backed value '
    'leaves its region in the caller; the importer refuses a Change-source backed_by naming a write token, the '
    'target or a path (BKI223, ProjectionHostileTests).')
for key in ['residual/CRS1/g10b-collect-shared-claim-change-helper', 'residual/CRS1/g10b-loop-shared-claim-change-helper',
            'residual/CRS1/g3c-default-collect-claim-change-helper',
            'residual/CRS1/confref-collect-forwarded-item-field-change-helper',
            'residual/CRS1/claim-change-to-change-store']:
    adjudicate(key, 'NEW', CRS1_REASON, [ref for ref in rows[key]['caseRefs'] if '/run/' in ref],
               ['contract-repair-review-pending'], owner=TRIGGER, partition='programme-owned',
               twins=[{'caseId': FM + 'crs1-collect-async-carrier-scratch.buk', 'mechanism': 'decision CRS1',
                       'distinction': 'async carrier: the iterator held across an await, the Shared in a scratch '
                                      'region, the collected List returned out of it (SEM351 at the region exit)',
                       'reviewed': False}],
               refs=[RS + 'crs1-collect-async-carrier-valid.buk'],
               impact='Collect over claim-retaining iterators is accepted again')

# 2026-10-17 (BP-R205 follow-up, coordinator order): the BP-R28 MIR032 probe is accepted through CRS1 (sound by
# decision; Main never calls Move), aligned with FINAL-INT's BorrowBaselineLedgerTests wording. Executed on this branch
# with .buk/res/probe-run.sh: accepted, native 42 and 42 in a poison-quarantine-v1 build without a violation; its
# scratch-backed neighbours c2 and q1 stay SEM351.
adjudicate('integration-observation/BP-R28/move-replace-slot-MIR032', 'NEW',
           'Accepted through CRS1 (sound by decision; Main never calls Move), noted 2026-10-17: the T2.12c Replace '
           "result keeps its referent's allocation backing, so Move is a Change-to-Change backing store, which CRS1 "
           'admits as a retention source for allocation backing; MIR032 is not reached. Accepted, native 42 and 42 in '
           'a poison-quarantine-v1 build; the scratch-backed neighbours stay SEM351.', [],
           ['contract-repair-review-pending'], owner=TRIGGER, partition='programme-owned')
# Its scratch-backed neighbours (c2, q1) are already this row's case pins, so no twin entry (the ledger refuses a
# twin that is also a pin).
BP_R28_ROW = rows['integration-observation/BP-R28/move-replace-slot-MIR032']
BP_R28_ROW['unsafeTwinRefs'] = [twin for twin in BP_R28_ROW['unsafeTwinRefs']
                                if twin['caseId'] not in BP_R28_ROW['caseRefs']]

adjudicate('precision/v11-call-result-backing-loan', 'REPAIR',
           "v11 (CRS1's required narrowing, inside today's contract): the caller-side backing loan of a non-transfer "
           'BackedBy result source that holds no view is the backing the source carries (each carrier loan, and a '
           'backing loan of each parameter its allocation backing recovers to), not a loan of the source place '
           '(BorrowIssue, sourceBacking), including a local allocation-backed owner (and a claim retained from one), '
           'whose carried backing the result keeps. Landed after EXITS T2.12b (MERGE-BASE 728524c42; BP-R111 a13 is '
           'SEM358).',
           [RS + 'v11-call-result-backing-valid.buk', RS + 'v11-call-result-backing-local-valid.buk'],
           ['contract-repair-review-pending'],
           refs=[RS + 'v11-call-result-backing-valid.buk', RS + 'v11-call-result-backing-local-valid.buk'],
           twins=[{'caseId': FM + 'v11-call-result-backing-scratch.buk', 'mechanism': 'v11',
                   'distinction': "the caller's outer List keeps a result backed by a scratch-backed Shared past "
                                  'the region (SEM329)', 'reviewed': False}])

# T4.2 verdicts (BP-R133): every row reproduced on ffe430cce and on this branch with
# .buk/res/probe-run.sh (summarized in RECORD).
def rows_for(tail):
    return [key for key in rows if key.endswith(tail) and (key.startswith('live-matrix-mark/')
                                                          or key.startswith('qualification-residual/')
                                                          or key.startswith('qualification-historical/'))]


REPAIRS = 'BORROW-PRECISION-001 REPAIRS (BORROW-PRECISION-REPAIRS-001)'
for tail, why in [
        ('g2b2/rr15b-generic-iterator-pull.buk', 'RR-15b'), ('g2b2/rr15d-generic-iterator-first-item.buk', 'RR-15d')]:
    for key in rows_for(tail):
        adjudicate(key, 'REPAIR',
                   why + ": SEM202 on base and branch. Inside the existing associated-relation contract: the "
                   "specialization's materialized relation reads the Change iterator's field as an exclusive item "
                   'source instead of the stated or forwarded ItemRelation. Repair in progress: '
                   'BORROW-PRECISION-REPAIRS-001 (BP-R133).', [], ['repair-in-progress-BORROW-PRECISION-REPAIRS-001'],
                   owner=REPAIRS, partition='programme-owned',
                   impact='generic iterator adapters over borrowed items; high for the Std rewrite')
for key in rows_for('g10b2/g10b2-overwritten-in-block-valid.buk'):
    adjudicate(key, 'REPAIR',
               'SEM351 on base and branch: storesLocalAllocation is flow-insensitive; the overwrite inside the scratch '
               'block kills the scratch-backed store (body-local, no contract change). Unsafe twin '
               'g10b2-overwritten-after-block-escapes. Repair in progress: BORROW-PRECISION-REPAIRS-001 (BP-R133).',
               [], ['repair-in-progress-BORROW-PRECISION-REPAIRS-001'], owner=REPAIRS, partition='programme-owned',
               impact='scratch reuse in loops')
FR1_OWNER = 'BORROW-PRECISION-001 RESIDUALS, decision FR1 (BP-R184)'
RR = 'tests/corpus/run/relations/'
FR = 'tests/corpus/fail/relations/'
FR1_REASON = (
    'Decision FR1 (ratified, BP-R184): the typed failure payload is the second exit value with its own relation '
    'facts (FailureRelation of an Owned, SharedBorrow, ExclusiveBorrow or BackedBy atom). Bodies infer them at their '
    'fail exits (MirRelationInference FailureExit), stated contracts spell `failure`, the export check authenticates '
    'each fail exit against them (BorrowExports), and a caller reads them for an invoke failure value '
    '(BorrowCalls.resolvedCall, BorrowRecovery.resultCall), which then carries the argument loans. The cell runs 42 '
    'natively and in an oracle build in both library modes; unsafe twins stay rejected.')
FR1_TWINS = [
    {'caseId': FR + 'fr1-failure-transfer-caught-write.buk', 'mechanism': FR1_OWNER,
     'distinction': 'the caught span is read after the source array is written (SEM202)', 'reviewed': False},
    {'caseId': 'tests/borrow-matrix/g2b3/sf-fr1-failure-transfer', 'mechanism': FR1_OWNER,
     'distinction': 'source-free: the imported failure transfer keeps the array loaned (SEM202)', 'reviewed': False}]
# BP-R205: g4b2d-guards/consumer-failure-token-reject (SEM351, the pre-FR1 rule "no loan follows a failure") is the
# FR-03 class FR1 admits: it moves to run (consumer-failure-token-lent, native and oracle 9; its result twin is accepted
# on base). The guard-consumer rule now applies to the caught failure value; five located twins pin it.
G4 = 'tests/corpus/fail/memory-safety/fr1-g4b2d-guard-consumer-failure-'
FR1_G4B2D_REFS = ['tests/corpus/run/memory-safety/g4b2d-guard-consumer-failure-token-lent.buk',
                  'tests/borrow-matrix/g4b2d-guards/consumer-failure-token-lent.buk']
FR1_TWINS += [
    {'caseId': G4 + tail + '.buk', 'mechanism': FR1_OWNER, 'distinction': text, 'reviewed': False}
    for tail, text in [
        ('token-live', 'the caught token is used after its source c.Span is written (SEM202)'),
        ('frame-escape', 'a caught token lent from a frame-local array is failed out of its frame (SEM351)'),
        ('return-escape', 'a caught token lent from a frame-local array is returned out of its frame (SEM351)'),
        ('forwarded-live', 'a caught token forwarded through a result is used after its holder is written (SEM202)'),
        ('stored-live', 'a caught token stored into an outer local is used after c.Span is written (SEM202)')]]
# Generic applications complete their failure contracts as their result contracts (P3c, 2026-10-18): fr03-c04
# (StringMap[Span[u8]].Add) runs 42; carried-loan-std-stringmap-add-failure-payload moves to run (42).
FR1_G4B2D_REFS += ['tests/corpus/run/memory-safety/carried-loan-std-stringmap-add-failure-payload.buk',
                   'tests/corpus/run/memory-safety/fr1-generic-failure-payload-kept-valid.buk']
FR1_TWINS += [
    {'caseId': 'tests/corpus/fail/memory-safety/fr1-generic-failure-payload-kept-' + tail + '.buk',
     'mechanism': FR1_OWNER, 'distinction': text, 'reviewed': False}
    for tail, text in [
        ('write', "StringMap.Add's caught rejected view is kept while its source array is written (SEM202)"),
        ('scope', "StringMap.Add's caught rejected view is kept past its source array's block (SEM202)")]]
for tail in ['g2b3/fr03-failure-payload-take.buk', 'g2b3/fr03-c04-p51-stringmap-failure-payload.buk']:
    for key in rows_for(tail):
        adjudicate(key, 'NEW', FR1_REASON, ['tests/borrow-matrix/' + tail], ['contract-repair-review-pending'],
                   owner=FR1_OWNER, partition='programme-owned',
                   refs=[RR + 'fr1-failure-transfer-caught-valid.buk', RR + 'fr1-stated-failure-borrow-valid.buk',
                         'tests/borrow-matrix/g2b3/sf-fr1-failure-transfer-valid'] + FR1_G4B2D_REFS,
                   twins=FR1_TWINS,
                   impact='failure payloads that carry a borrow of an argument, for example a parse error holding an '
                          'input view')
IE40_OWNER = 'callable failure facts (NEW mechanism after FR1; failure facts on callable types)'
IE40_REASON = (
    'Still SEM351 at the closure (unchanged). FR1 gives functions failure facts, but a callable type states none: '
    'its callers (here the trusted Std.Thread.Scope) assume an owned failure payload, so a closure failing with a view '
    'of its captures cannot publish that fact (RelationDescriptor.satisfies refuses it, and closure bodies infer no '
    'failure fact). Stating `backed_by(result, body)` on Scope was tried and is refused for the valid program (the '
    'scoped body environment cannot be retained by the outcome, SEM351), and without it the unsafe twin '
    '(events kept across a write of the captured array) would be accepted. Admitting IE-40 needs failure facts on '
    'callable types (a public contract extension), a NEW mechanism; the cell stays rejected (sound).')
for key in rows_for('g1c/ie40-scope-fail-span-read-after.buk'):
    adjudicate(key, 'NEW', IE40_REASON, [], ['new-mechanism-callable-failure-facts'], owner=IE40_OWNER,
               partition='residual', impact='Scope and spawn bodies failing with a view of their captures')
adjudicate('backlog/FR-03', 'NEW', FR1_REASON, [], ['contract-repair-review-pending'], owner=FR1_OWNER,
           refs=['tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk'])
adjudicate('backlog/IE-40', 'NEW', IE40_REASON, [], ['new-mechanism-callable-failure-facts'], owner=IE40_OWNER,
           refs=['tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk'])
# rev-residuals-1 r1 (BP-R209, 2026-10-18): P1-1 a stated failure contract is a ceiling over the fail exits (SEM358);
# P2-1 `try` propagation of a borrowed failure payload is inferred through the invoke failure value.
R1_REFS = [RR + 'fr1-stated-failure-heap-valid.buk', RR + 'fr1-try-propagated-valid.buk',
           RR + 'fr1-try-propagated-struct-valid.buk', RR + 'fr1-stated-failure-try-valid.buk',
           RR + 'fr1-stated-failure-set-valid.buk', RR + 'fr1-stated-failure-two-exits-valid.buk',
           RR + 'fr1-stated-result-and-failure-try-valid.buk']
R1_TWINS = [
    {'caseId': FR + tail, 'mechanism': FR1_OWNER, 'distinction': text, 'reviewed': False}
    for tail, text in [
        ('fr1-stated-failure-wrong-source.buk', 'a fail outside the stated failure source (SEM358 at the fail)'),
        ('fr1-stated-failure-wrong-source-heap.buk',
         'the heap form: a caught view of a freed local List, formerly accepted (oracle 221), now SEM358'),
        ('fr1-try-propagated-kept-write.buk', 'a payload propagated by try is kept past a write of its array (SEM202)'),
        ('fr1-stated-failure-generic-wrong-source.buk', 'a generic template fails outside its stated failure source (SEM358)'),
        ('fr1-stated-failure-try-wrong-source.buk', 'a try propagates a payload outside the stated failure source (SEM358)'),
        ('fr1-stated-failure-set-wrong-source.buk', 'a failure-set member fails outside the stated failure source (SEM358)'),
        ('fr1-stated-failure-second-exit-wrong-source.buk', 'the second of two fail exits lies outside the stated source (SEM358)'),
        ('fr1-stated-failure-member-wrong-source.buk', 'a member function fails outside its stated failure source (SEM358)'),
        ('fr1-stated-result-only-try-payload.buk', 'a result-only stated contract propagates a borrowed payload by try (SEM358, BP-R228)'),
        ('fr1-stated-result-only-try-payload-scratch.buk', 'the scratch form, formerly oracle 221 (SEM358, BP-R228)'),
        ('fr1-stated-result-only-try-payload-heap.buk', 'the heap form through a helper, briefly MIR062 (SEM358, BP-R228)'),
        ('fr1-stated-result-only-fail-call-payload.buk', 'a result-only stated contract fails with a call result borrowing s (SEM358, BP-R228)'),
        ('fr1-stated-result-only-fail-call-payload-scratch.buk', 'the scratch form, formerly oracle 221 on f1cee3880 too (SEM358)'),
        ('fr1-stated-result-only-fail-local.buk', 'a result-only stated contract fails with a view of its own local (SEM351, BP-R233)'),
        ('fr1-stated-result-only-try-local.buk', 'try of a payload backed by its own local (SEM351, BP-R233)'),
        ('fr1-stated-result-only-fail-call-local.buk', 'fail with a call result borrowing its own local (SEM351, BP-R233)'),
        ('fr1-stated-result-only-try-generic-local.buk', 'try through a generic callee with its own local (SEM351, BP-R233)'),
        ('fr1-stated-result-only-try-scratch.buk', 'try of an inner scratch List, formerly oracle 221 at 99b2ece2f (SEM351, BP-R233)'),
        ('never-returns-local-view-failure-explicit.buk', 'explicit never-returning body fails with its own local (SEM351, BP-R233)')]] + [
    {'caseId': 'tests/borrow-matrix/g2b3/sf-fr1-stated-failure-write', 'mechanism': FR1_OWNER,
     'distinction': 'source-free: the imported stated failure contract keeps the array loaned (SEM202)',
     'reviewed': False}] + [
    {'caseId': 'tests/borrow-matrix/g2b3/' + case, 'mechanism': FR1_OWNER, 'distinction': text, 'reviewed': False}
    for case, text in [
        ('sf-fr1-stated-failure-wrong-source', 'source-free: a library failing outside its stated failure source is not published (SEM358, producer)'),
        ('sf-fr1-stated-failure-try-wrong-source', 'source-free: a library try-propagating outside its stated failure source is not published (SEM358, producer)')]]
for tail in ['g2b3/fr03-failure-payload-take.buk', 'g2b3/fr03-c04-p51-stringmap-failure-payload.buk']:
    for key in rows_for(tail):
        adjudicate(key, 'NEW', FR1_REASON, ['tests/borrow-matrix/' + tail], ['contract-repair-review-pending'],
                   refs=R1_REFS, twins=R1_TWINS)
QUEUE = 'plan-disposition/Precision queue: '
SF_V11 = 'tests/borrow-matrix/g10b/sf-v11-call-result-backing'
adjudicate(QUEUE + 'scalar nested-argument over-retention (f09/FR08)', 'REPAIR',
           'Already repaired before this sprint: the f09 probe (roadmap/assessments/borrow-qualification-001/reconciled/'
           'f09-carried-loan-consumed-by-nested-call.buk) builds and runs 42 natively and under poison-quarantine-v1 '
           'on ffe430cce and on this branch; its reconciled reject header is stale.', [], ['closure-at-integration'])
adjudicate(QUEUE + 'indexed element/token alias (i13/FR25)', 'REPAIR',
           'Already repaired (BORROW-PRECISION-CLOSEOUT-001 group 4): run/relations/g2a-bl-i13-field-of-elem-asspan '
           'and the reconciled i13 probe run 42 natively and under the oracle.',
           ['tests/corpus/run/relations/g2a-bl-i13-field-of-elem-asspan.buk'], ['closure-at-integration'])
adjudicate(QUEUE + 'overwritten-carrier/reassignment survivors (rr23/PP-04)', 'NEW',
           'rr23 (reconciled/rr23-token-var-reassigned-old-reborrow.buk) is SEM202 on base and branch: BA16 keeps the '
           'conservative token-move rule; precision needs a ratified change with full dependency transfer.', [],
           ['new-mechanism-BA16-follow-up'], owner='BA16 follow-up decision row (design-gated)', partition='residual')
adjudicate('integration-observation/BP-R22/plus-chain-view-recursion-SEM351', 'REPAIR',
           'SEM351 on base and branch while the split form runs 42: temporary liveness inside one expression. Repair in '
           'progress: BORROW-PRECISION-REPAIRS-001 (BP-R133).', [], ['repair-in-progress-BORROW-PRECISION-REPAIRS-001'],
           owner=REPAIRS)
adjudicate('integration-observation/BP-R22/owned-method-result-return-SEM351', 'REPAIR',
           'v11 local form: the backing-only result of source.One() keeps the backing the local owners carry (and of '
           'a claim retained from one), not a loan of the local place; the probe runs 42 natively and under '
           'poison-quarantine-v1; the scratch twin stays SEM351.',
           [RS + 'v11-call-result-backing-local-valid.buk'], ['contract-repair-review-pending'],
           refs=[RS + 'v11-call-result-backing-local-valid.buk', SF_V11 + '-valid'],
           twins=[{'caseId': FM + 'v11-call-result-backing-local-scratch.buk', 'mechanism': 'v11',
                   'distinction': 'the local Shared lives in a scratch region; the result leaves it (SEM351)',
                   'reviewed': False},
                  {'caseId': SF_V11, 'mechanism': 'v11',
                   'distinction': 'source-free: the imported One result leaves the scratch region of its Shared '
                                  '(SEM351, both library modes)', 'reviewed': False}])
adjudicate('integration-observation/BP-R53/x-field-loop-view-SEM351', 'REPAIR',
           'Same class as the BP-R115 x-field cell (rejectEscapingStores before the solve); re-owned to PLACES '
           '(FIELD-STORE-LOAN-001) by BP-R133.', [], ['owning-repair-PLACES'],
           owner='BORROW-PRECISION-001 PLACES (FIELD-STORE-LOAN-001)')
# The token residual rows (j1/j2/x11/x8/n1/n3-n5, r3b, q4/q5/r4) belong to CLOSEOUT-C (BP-R173); not touched here.

# BP-R147: the fail-closed BKI201 internal error a source-free v11 probe found (base and branch).
BKI201 = 'internal-error/cleanup-export-without-must-drop-BKI201'
BKI201_PROBE = 'roadmap/assessments/borrow-precision-001/members/probes/bki201-cleanup-export-without-must-drop'
BKI201_OWNER = 'CLOSEOUT-TRUST (BP-R184; same defect as integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201)'
if BKI201 not in rows:
    row = {
        'id': BKI201, 'sourceKey': BKI201,
        'sourceRecord': {'sourceKey': BKI201, 'sourcePath': RECORD,
                         'historicalDescription': 'A library exporting the @cleanup method of a struct without '
                                                  '@must_drop: the source-free main build fails with bukc exit 2, '
                                                  'infrastructure VerificationFailed "BKI201 invalid callable '
                                                  'contract", in both library modes, on 6383be76b and on this branch.',
                         'historicalTree': None, 'historicalDiagnosticIds': ['BKI201']},
        'censusKind': 'internal-error', 'rowKind': 'internal-error',
        'caseRefs': [BKI201_PROBE], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': BKI201_OWNER,
        'mechanism': {'verdict': 'REPAIR',
                      'reason': 'Fails closed (no wrong code): the interface verifier refuses the projected cleanup '
                                'contract of an exported cleanup method of a non-must_drop struct; the repair is in '
                                "the cleanup contract projection, inside today's contract (BP-R147, BP-R141). Not "
                                'pinned as a fail case (BP-R129). Record: ' + RECORD + '.',
                      'trigger': 'BP-R147', 'stdImpact': 'exported cleanup methods of non-must_drop library types'},
        'status': 'open', 'openGaps': ['repair-owner-CLOSEOUT-TRUST'], 'observations': [],
        'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', base).strip(), 'sourceChanges': True,
                             'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [BKI201],
                          'reason': 'Fail-closed internal error carried to its follow-up slice (BP-R147).',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[BKI201] = row
    report.append('added row ' + BKI201)
if rows[BKI201]['owner'] != BKI201_OWNER:
    rows[BKI201]['owner'] = BKI201_OWNER
    rows[BKI201]['openGaps'] = ['repair-owner-CLOSEOUT-TRUST']
    report.append('owner ' + BKI201)

# BP-R220/BP-R220a (2026-10-21): a body with no return exit whose result needs a contract published an empty
# descriptor (undescribed): its callers with borrowed arguments hit MIR061 and its forwarders MIR062 (internal errors,
# on ffe430cce too). Repaired at the producer: MirSummaryScheduler.inferContract publishes the ceiling for it.
NRET = 'internal-error/never-returning-result-contract-MIR062'
NRET_REFS = [RR + 'never-returns-owned-failure-try-valid.buk', RR + 'never-returns-borrowed-arguments-valid.buk',
             RR + 'never-returns-view-failure-try-valid.buk', RR + 'never-returns-trap-only-valid.buk',
             RR + 'never-returns-stated-result-valid.buk', 'tests/borrow-matrix/g2b3/sf-never-returns-valid']
NRET_TWINS = [
    {'caseId': FR + 'never-returns-local-view-failure.buk', 'mechanism': TRIGGER,
     'distinction': 'a never-returning body fails with a view of its own local (SEM351 at the fail)', 'reviewed': False},
    {'caseId': FR + 'never-returns-view-failure-try-kept-write.buk', 'mechanism': TRIGGER,
     'distinction': 'the payload propagated by try from a never-returning callee is kept past a write (SEM202)',
     'reviewed': False},
    {'caseId': 'tests/borrow-matrix/g2b3/sf-never-returns-write', 'mechanism': TRIGGER,
     'distinction': 'source-free: the imported failure fact keeps the array loaned (SEM202)', 'reviewed': False}]
if NRET not in rows:
    row = {
        'id': NRET, 'sourceKey': NRET,
        'sourceRecord': {'sourceKey': NRET, 'sourcePath': RECORD,
                         'historicalDescription': 'A function with a view result that never returns (every path '
                                                  'fails or traps): a forwarder `return try Fl(s)` was MIR062 '
                                                  '"relation contract was not produced" and a caller passing '
                                                  'borrowed locals was MIR061, on ffe430cce and on this branch '
                                                  '(rev-residuals-1 f1, BP-R220).',
                         'historicalTree': None, 'historicalDiagnosticIds': ['MIR062', 'MIR061']},
        'censusKind': 'internal-error', 'rowKind': 'internal-error',
        'caseRefs': NRET_REFS, 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': NRET_TWINS,
        'partition': 'programme-owned', 'owner': TRIGGER,
        'mechanism': {'verdict': 'REPAIR',
                      'reason': 'BP-R220a: a body with no return exit publishes the ceiling (the conservative '
                                'signature reading, as at budget exhaustion), which holds vacuously; an empty '
                                'descriptor is indistinguishable from an undescribed result and would have to be '
                                'trusted from a .bki, while a forged ceiling weakens nothing. Failure facts still '
                                'come from the fail exits (FR1). The pins run 42 natively and in oracle builds; the '
                                'twins stay rejected. Record: ' + RECORD + '.',
                      'trigger': 'BP-R220', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['contract-repair-review-pending'], 'observations': [],
        'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', base).strip(), 'sourceChanges': True,
                             'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [NRET],
                          'reason': 'Repaired on this branch (BP-R220); pending member review.',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[NRET] = row
    report.append('added row ' + NRET)

# FR-04 (BP-R221, 2026-10-21): an element read through a span iterator (or a span parameter) keeps what the element
# keeps (BorrowRecovery.iteratorStorage, recoverPayloadRead), and an input's selected element type decides its backing
# (BorrowForwarding.incomingDependencies), so the copied views are retained into the Change list and the caller sees
# the loan of the viewed array. REPAIR inside today's contract (no new atom).
FM_ = 'tests/corpus/fail/memory-safety/'
RM_ = 'tests/corpus/run/memory-safety/'
FR04_REASON = ('REPAIR (BP-R221): an element read through a span iterator over a Look list or span keeps what the '
               'element keeps, not the input storage; Copy retains it into the Change list and the caller keeps the '
               'loan of `a` (located SEM202 at the write). Valid twins 42 natively and in oracle builds; twins where '
               'the array dies first or a callee stores its own local stay rejected.')
adjudicate('backlog/FR-04', 'REPAIR', FR04_REASON,
           [FM_ + 'carried-loan-look-list-element-stored.buk', FM_ + 'carried-loan-look-view-of-views-element-stored.buk'],
           ['contract-repair-review-pending'], owner=TRIGGER, partition='programme-owned',
           refs=[RM_ + 'carried-loan-look-list-element-stored-valid.buk',
                 RM_ + 'carried-loan-look-list-element-stored-valid-src-dropped.buk',
                 RM_ + 'carried-loan-look-view-of-views-element-stored-valid.buk',
                 RM_ + 'carried-loan-look-list-element-stored-outer-list-valid.buk',
                 RM_ + 'carried-loan-look-list-element-stored-generic-valid.buk',
                 'tests/borrow-matrix/fr04/sf-copy-elements-valid',
                 FM_ + 'carried-loan-look-list-element-stored.buk', FM_ + 'carried-loan-look-view-of-views-element-stored.buk'],
           twins=[{'caseId': FM_ + 'carried-loan-look-list-element-stored-scope.buk', 'mechanism': TRIGGER,
                   'distinction': 'the viewed array ends while the Change list holds the copied view (SEM202)', 'reviewed': False},
                  {'caseId': FM_ + 'carried-loan-look-list-element-stored-callee-local.buk', 'mechanism': TRIGGER,
                   'distinction': 'a callee copies views of its own local array into its Change list (SEM351)', 'reviewed': False},
                  {'caseId': FM_ + 'carried-loan-look-list-own-storage-stored.buk', 'mechanism': TRIGGER,
                   'distinction': "a view of the Look list's own storage stored into the Change list (SEM351)", 'reviewed': False},
                  {'caseId': FM_ + 'carried-loan-look-list-element-stored-outer-list.buk', 'mechanism': TRIGGER,
                   'distinction': 'the Change list is moved into an outer list that outlives the viewed array (SEM202)', 'reviewed': False},
                  {'caseId': FM_ + 'carried-loan-look-list-element-stored-mutable-view-after.buk', 'mechanism': TRIGGER,
                   'distinction': 'a writable view of the array is written while the list holds the copied view (SEM202)', 'reviewed': False},
                  {'caseId': FM_ + 'carried-loan-look-list-element-stored-generic.buk', 'mechanism': TRIGGER,
                   'distinction': 'the copy goes through a generic CopyAll[T] instantiated at Span[u8] (SEM202)', 'reviewed': False},
                  {'caseId': 'tests/borrow-matrix/fr04/sf-copy-elements', 'mechanism': TRIGGER,
                   'distinction': 'the copy is a published library function (source-free, both library modes; SEM202)', 'reviewed': False}])

# An unsafe twin is never one of its row's own case references (the ledger's self-twin rule).
_fr04 = rows['backlog/FR-04']
_fr04['caseRefs'] = [ref for ref in _fr04['caseRefs']
                     if ref not in {twin['caseId'] for twin in _fr04.get('unsafeTwinRefs', [])}]

# BP-R252 (rev-residuals-2 r6 P1-1, 2026-10-21): FR-04 resolved an element read of a parameter's storage to the
# parameter's entry dependencies even after the body wrote into those elements (Set, index store), also through the
# GetChecked arm without an iterator. BorrowRecovery.parameterElementsWritten (recoverPayloadRead) now leaves the read
# unresolved whenever a write into the parameter's elements exists in the body (fail closed). FINAL-INT pinned the
# first three cases under the same row id (integration-soundness-census.py); the row is updated there and created
# with that shape here.
R252 = 'soundness/fr04-element-read-after-in-body-write'
R252_REFS = [FM_ + 'carried-loan-look-list-element-stored-set-before-iter-scratch.buk',
             FM_ + 'carried-loan-look-list-element-stored-index-store-before-iter.buk',
             FM_ + 'carried-loan-look-list-element-stored-set-before-iter.buk',
             FM_ + 'carried-loan-look-list-element-stored-set-before-getchecked.buk',
             FM_ + 'carried-loan-look-list-element-stored-set-before-mutable-span-iter.buk']
if R252 not in rows:
    row = {
        'id': R252, 'sourceKey': R252,
        'sourceRecord': {'sourceKey': R252,
                         'sourcePath': 'roadmap/assessments/borrow-final-integration-001/integration-record.md',
                         'historicalDescription': 'rev-residuals-2 r6 P1-1 (2026-10-21): FR-04 (1a266cfee) resolves a '
                                                  "span element read to the span parameter's entry dependencies even "
                                                  'after the body wrote into those elements (Set, index store): n6c2 '
                                                  'reads freed scratch (oracle build 221), n6g/n6h/n6c native 1. Base '
                                                  '97be3c294 rejects each SEM351 in Copy.',
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM351']},
        'censusKind': 'soundness', 'rowKind': 'production',
        'caseRefs': [], 'historicalPins': [],
        'contractArgument': {'path': 'language/borrowing.md', 'section': 'Boundary relations',
                             'text': 'A generic template published result relations cover every value its result can '
                                     'hold, including values of its open types.'},
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': 'BORROW-PRECISION-001 RESIDUALS',
        'mechanism': {'verdict': 'REPAIR', 'reason': 'Accepted wrong code introduced inside the programme by FR-04.',
                      'trigger': 'BORROW-FINAL-INTEGRATION-001 coordinator soundness order 2026-10-21 (BP-R252)',
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['accepted-unsound'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', base).strip(), 'sourceChanges': True,
                             'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'soundness', 'censusRefs': [R252],
                          'reason': 'Coordinator soundness order (2026-10-21); owned by BORROW-PRECISION-001 RESIDUALS.',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[R252] = row
    report.append('added row ' + R252)
R252_REASON = ('REPAIR (BP-R252): an element read of a parameter\'s storage keeps the parameter\'s carried (entry) '
               'dependencies only when the body writes nothing into that storage\'s elements (no write through a '
               'token derived from it: index store, token Set/Replace/Swap, GetMutChecked token, MutView or '
               'MutableSpan passed to a call; no Change pass of it; read flow-insensitively, so loop back edges '
               'count); otherwise the read is unresolved and fails closed (BorrowRecovery.parameterElementsWritten '
               'in recoverPayloadRead, over BP-R211\'s derivedWriteSites). All five pins are SEM351 in Copy, located '
               'as on base 97be3c294 (13:40, 14:29, 14:29, 14:65, 14:40); the FR-04 valid twins stay 42.')
adjudicate(R252, 'REPAIR', R252_REASON, [], ['contract-repair-review-pending'], owner=TRIGGER,
           partition='programme-owned', refs=R252_REFS)

# BP-R254 (2026-10-21, Weave dogfood; FINAL-INT bisect to the CRS1 merge 39704c52e): CRS1's RetentionHolders took
# every argument of a non-concrete type application with no definition as a symbolic type, builtin Copy scalars and
# fixed arrays included, so a generic member storing a u8 into its Change input inferred a retention of the u8 (SEM356
# at the conformance). MirSummaryScheduler.symbolicTypes now excludes them (plain data; a fixed array holds what its
# element holds).
R254 = 'false-rejection/bp-r254-generic-member-scalar-retention-SEM356'
R254_REFS = [RM_ + 'bp-r254-generic-member-stores-scalar.buk', RM_ + 'bp-r254-generic-member-stores-span-valid.buk']
R254_TWINS = [{'caseId': FM_ + 'bp-r254-generic-member-stores-span-scratch.buk', 'mechanism': TRIGGER,
               'distinction': 'the stored value is a Span of a scratch-backed buffer: the stated retention keeps it '
                              'past the block (SEM202, SEM329 at the block)', 'reviewed': False}]
if R254 not in rows:
    row = {
        'id': R254, 'sourceKey': R254,
        'sourceRecord': {'sourceKey': R254, 'sourcePath': RECORD,
                         'historicalDescription': "Weave dogfood false rejection (FINAL-INT bisect to 39704c52e, the "
                                                  "CRS1 merge): a generic Frontier[T, P] member Push(change frontier, "
                                                  "value: u8) storing the u8 into frontier.Items[i].Value was SEM356 "
                                                  "'retains frontier, value beyond the retention permitted'; main "
                                                  "and 01150ae4b build it.",
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM356']},
        'censusKind': 'false-rejection', 'rowKind': 'production',
        'caseRefs': [], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': TRIGGER,
        'mechanism': {'verdict': 'REPAIR', 'reason': 'BP-R254.', 'trigger': 'BP-R254', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['contract-repair-review-pending'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', base).strip(), 'sourceChanges': True,
                             'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'false-rejection', 'censusRefs': [R254],
                          'reason': 'Repaired on this branch (BP-R254); pending member review.',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[R254] = row
    report.append('added row ' + R254)
adjudicate(R254, 'REPAIR',
           'REPAIR (BP-R254): a builtin Copy scalar (or a fixed array) argument of a non-concrete type application is '
           'no symbolic type, so CRS1/v11 retention inference (RetentionHolders, MirSummaryScheduler.symbolicTypes) '
           'never names a stored u8; a stored value that can carry a borrow keeps its retention (the Span twin). '
           'The w1 probe runs 42 natively and in an oracle build; grants -Manifest dogfood/Weave/buk.toml passes.',
           [RM_ + 'bp-r254-generic-member-stores-scalar.buk'], ['contract-repair-review-pending'], owner=TRIGGER,
           partition='programme-owned', refs=R254_REFS, twins=R254_TWINS)

# A twin's mechanism names its row's owner (the ledger's twin rule); the owners above changed.
# A renamed row's source record keeps its historical description under the new key (source identity).
for row in census['rows']:
    if row['sourceRecord']['sourceKey'] != row['id'] and row['id'].startswith('residual/CRS1/'):
        row['sourceRecord']['sourceKey'] = row['id']
        report.append('source key ' + row['id'])
for row in census['rows']:
    for twin in row['unsafeTwinRefs']:
        if twin['mechanism'] != row['owner']:
            twin['mechanism'] = row['owner']
            report.append('twin mechanism ' + row['id'])

# New cases (this member's pins, twins and probes), through the borrow-matrix census projection.
known = {case['id'] for case in census['cases']}
wanted = sorted({ref for row in census['rows'] for ref in row['caseRefs']}
                | {twin['caseId'] for row in census['rows'] for twin in row['unsafeTwinRefs']})
new_paths = [path for path in wanted if path not in known and os.path.exists(path)
             and (path.startswith('tests/') or path.startswith('roadmap/'))]
if new_paths:
    with open('.buk/residuals-census/new-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths .buk/residuals-census/new-paths.json'
                    + ' -Output .buk/residuals-census/new-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/residuals-census/new-projection.json', encoding='utf-8-sig') as handle:
        fresh_cases = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = fresh_cases[path]
        if fresh['kind'] == 'file' and path.startswith('tests/corpus/'):
            command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                       + os.path.basename(path)[:-4][:30] + '"')
        else:
            command = 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output .buk/residuals-census/replay'
        census['cases'].append({
            'id': path, 'kind': fresh['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': command, 'route': 'source', 'execution': None})
        report.append('new case ' + path)

# 5. Accounting.
accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [row for row in census['rows'] if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for row in census['rows'] if row['applicability']['state'] == 'non-census')
kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
print('\n'.join(report))
