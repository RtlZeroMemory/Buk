"""BORROW-CLOSEOUT-002 C10: content anchors for the census's Markdown pins (ruling CO-R10).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/census-anchor-repin.py           # report
    python roadmap/assessments/borrow-closeout-002/census-anchor-repin.py --apply   # write

A Markdown entry of roadmap/assessments/borrow-baseline-001/census.json `sourceFiles` is pinned by
content, not by its whole bytes: `anchors` lists, per line the census cites verbatim in that file
(a row's sourceRecord `historicalRow` at `sourceLine`), the SHA-256 of the line's UTF-8 text without
its line terminator and the line number. The line number is advisory: `truth` and
BorrowBaselineLedgerTests locate an anchor by its hash anywhere in the file, so an edit elsewhere in
a pinned document never breaks the ledger, while an edit of a cited line fails both.

The script (1) migrates a whole-file Markdown pin ({path, sha256}) to anchors, (2) relocates every
citing row: its `historicalRow` must still be one whole line of the file (the nearest occurrence to
the old `sourceLine` wins) and its `sourceLine` is refreshed, and (3) rewrites each Markdown
entry's anchors from the citing rows. A cited line that changed or vanished stops the script
before anything is written: restore the line or re-adjudicate the row; the script never rewrites a
historical quotation. Non-Markdown pins (sha256) are left as they are. Idempotent: a second
--apply prints no change.
"""
import hashlib
import json
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'


def line_hash(text):
    return hashlib.sha256(text.encode('utf-8')).hexdigest()


def read_lines(path):
    with open(path, encoding='utf-8-sig', newline='') as handle:
        return [line.rstrip('\r') for line in handle.read().split('\n')]


def main(apply):
    with open(CENSUS, encoding='utf-8', newline='') as handle:
        raw = handle.read()
    census = json.loads(raw)
    markdown = [source for source in census['sourceFiles'] if source['path'].endswith('.md')]
    citing = {source['path']: [] for source in markdown}
    for row in census['rows']:
        record = row.get('sourceRecord') or {}
        if record.get('sourcePath') in citing and 'sourceLine' in record:
            citing[record['sourcePath']].append(record)

    problems, changes = [], []
    for source in markdown:
        path = source['path']
        lines = read_lines(path)
        anchors = {}
        for record in citing[path]:
            cited = record.get('historicalRow', '')
            found = [index + 1 for index, line in enumerate(lines) if line == cited]
            if not cited or not found:
                problems.append(f"{path}:{record['sourceLine']} ({record['sourceKey']}): the cited line changed or vanished")
                continue
            line = min(found, key=lambda number: (abs(number - record['sourceLine']), number))
            if line != record['sourceLine']:
                changes.append(f"{record['sourceKey']}: sourceLine {record['sourceLine']} -> {line}")
                record['sourceLine'] = line
            anchors.setdefault(line_hash(cited), line)
        pinned = [{'line': line, 'sha256': sha} for sha, line in sorted(anchors.items(), key=lambda item: (item[1], item[0]))]
        if 'sha256' in source or source.get('anchors') != pinned:
            changes.append(f"{path}: {len(pinned)} anchors" + (' (migrated from a whole-file pin)' if 'sha256' in source else ''))
            source.pop('sha256', None)
            source['anchors'] = pinned

    for problem in problems:
        print('REFUSED ' + problem)
    if problems:
        return 1
    for change in changes:
        print(('APPLIED ' if apply else 'WOULD ') + change)
    if not changes:
        print('no change')
    if apply and changes:
        with open(CENSUS, 'w', encoding='utf-8', newline='') as handle:
            handle.write(json.dumps(census, indent=2, ensure_ascii=False) + '\n')
    return 0


if __name__ == '__main__':
    sys.exit(main('--apply' in sys.argv[1:]))
