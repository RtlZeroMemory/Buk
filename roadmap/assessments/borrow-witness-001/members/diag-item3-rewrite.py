"""DIAG-003 item 3 (BP-R100): the test side of the root-failure shape.

Run from the worktree root:
    python roadmap/assessments/borrow-witness-001/members/diag-item3-rewrite.py

A diagnostic that names a file now arrives in PackageDiagnostics(sources, diagnostics) with the
sources of its package; UserDiagnostics are file-less. The re-read helpers
(Service.rootDiagnosticSource, Service.rootDiagnosticSourceFor) are deleted. This script:

1. adds `Helpers.userDiagnostics` and its active patterns `Helpers.Diagnosed` (diagnostics) and
   `Helpers.DiagnosedIn` (sources, diagnostics) to tests/Buk.Tests/TestHelpers.fs. They accept
   only the new shape: PackageDiagnostics, or UserDiagnostics whose diagnostics name no file. A
   located diagnostic in UserDiagnostics is the old shape and matches neither;
2. rewrites every match arm (a line starting with `|`) over `UserDiagnostics` or
   `Buk.Compiler.UserDiagnostics` to `Helpers.Diagnosed`, or to `Helpers.DiagnosedIn(sources, ..)`
   when the arm re-read the root sources, deleting the re-read;
3. collapses the or-pattern twin `| Error(PackageDiagnostics(_, x))` beside a rewritten
   `| Error(Helpers.Diagnosed x)` (the helper already accepts it);
4. applies the fixed per-file edits listed in EDITS (renderers that took a root-source thunk, and
   unit sites of the pre-localization renderer MirSourceDiagnostics.failure, which localize its result).

Constructions of UserDiagnostics (expressions) are left alone. Idempotent: a second run changes
nothing. Integration writers re-run it after each merge to migrate sites other members added.
"""
import glob
import re

TESTS = 'tests/Buk.Tests/'
HELPERS = TESTS + 'TestHelpers.fs'
ANCHOR = 'module internal Helpers =\n'
HELPER_TEXT = '''module internal Helpers =
    /// The diagnostics of a compiler failure in the shape DIAG-003 item 3 fixes (BP-R100): a
    /// diagnostic that names a file arrives in PackageDiagnostics with its package's sources, and
    /// UserDiagnostics are file-less. The old shape (a located diagnostic in UserDiagnostics,
    /// re-read from the manifest) matches nothing. Test match sites go through this helper.
    let userDiagnostics failure =
        match failure with
        | Buk.Compiler.PackageDiagnostics(sources, diagnostics) -> Some(sources, diagnostics)
        | Buk.Compiler.UserDiagnostics diagnostics when
            diagnostics |> List.forall (fun (diagnostic: Buk.Semantics.Diagnostic) -> diagnostic.FileId.IsNone)
            ->
            Some([], diagnostics)
        | _ -> None

    /// A failure's sources and diagnostics, in the shape `userDiagnostics` accepts.
    let (|DiagnosedIn|_|) failure = userDiagnostics failure

    /// A failure's diagnostics, in the shape `userDiagnostics` accepts.
    let (|Diagnosed|_|) failure = userDiagnostics failure |> Option.map snd

'''

EDITS = {
    'BorrowBaselineContractTests.fs': [
        ('Program.failureDocument (fun () -> Service.rootDiagnosticSource manifest) failure',
         'Program.failureDocument failure')],
    'BorrowMatrixToolTests.fs': [
        ('    let private rootSource manifest () = Service.rootDiagnosticSource manifest\n\n', ''),
        ('Program.failureLines directory (rootSource manifest) failure', 'Program.failureLines directory failure'),
        ('Program.failureDocument (rootSource manifest) failure', 'Program.failureDocument failure')],
    'IncrementalParity.fs': [
        ('            let rootSource () =\n                Service.rootDiagnosticSourceFor request pin.Manifest\n\n', ''),
        ('Program.failureDocument rootSource failure', 'Program.failureDocument failure'),
        ('Program.failureLines request.WorkingDirectory rootSource failure',
         'Program.failureLines request.WorkingDirectory failure')],
    'CorpusTests.fs': [
        ('            let sources () = Service.rootDiagnosticSource manifest\n\n', '')],
    'FfiTests.fs': [
        ('                    match MirSourceDiagnostics.failure (Helpers.source source) generic rejection with\n',
         '                    let sourceText = Helpers.source source\n\n'
         '                    match\n'
         '                        MirSourceDiagnostics.failure sourceText generic rejection\n'
         '                        |> CompilerFailure.localize (PackageSources.single "" "main.buk" sourceText)\n'
         '                    with\n')],
    'FactPlanTests.fs': [
        ('                        MirSourceDiagnostics.failure (PackageSources.text session.Snapshot.Sources) generic rejection\n'
         '                    with',
         '                        MirSourceDiagnostics.failure (PackageSources.text session.Snapshot.Sources) generic rejection\n'
         '                        |> CompilerFailure.localize session.Snapshot.Sources\n'
         '                    with')],
}

ARM = re.compile(r'(Buk\.Compiler\.)?UserDiagnostics\b')
REREAD = re.compile(r'Service\.rootDiagnosticSource \w+|\bsources \(\)')
REREAD_ARM = re.compile(r'(Buk\.Compiler\.)?UserDiagnostics\b|Helpers\.Diagnosed\b')


def indent(line):
    return len(line) - len(line.lstrip(' '))


def arm_end(lines, start):
    """The index after the arm that starts at `start` (its body is deeper than its `|`)."""
    level = indent(lines[start])
    index = start + 1
    while index < len(lines):
        line = lines[index]
        if line.strip() and indent(line) <= level:
            break
        index += 1
    return index


def rewrite(text):
    lines = text.split('\n')
    index = 0
    while index < len(lines):
        line = lines[index]
        stripped = line.lstrip(' ')
        if stripped.startswith('|') and REREAD_ARM.search(line):
            end = arm_end(lines, index)
            body = lines[index + 1:end]
            rereads = any(REREAD.search(entry) for entry in body)
            if rereads:
                line = re.sub(r'((Buk\.Compiler\.)?UserDiagnostics|Helpers\.Diagnosed) (\[[^\]]*\]|\w+)',
                              r'Helpers.DiagnosedIn(sources, \3)', line)
                kept = []
                for entry in body:
                    if re.fullmatch(r'\s*let sources = (Service\.rootDiagnosticSource \w+|sources \(\))', entry):
                        continue
                    entry = re.sub(r'Service\.rootDiagnosticSource \w+', 'sources', entry)
                    entry = entry.replace('(sources ())', 'sources')
                    kept.append(entry)
                lines[index + 1:end] = kept
            else:
                # Only the pattern: an arm's result expression may construct a failure.
                pattern, arrow, result = line.partition(' -> ')
                line = ARM.sub('Helpers.Diagnosed', pattern) + arrow + result
            lines[index] = line
        index += 1
    # Or-pattern twins: `Helpers.Diagnosed x` already accepts PackageDiagnostics(_, x).
    result = []
    for line in lines:
        twin = re.fullmatch(r'(\s*)\| Error\(PackageDiagnostics\(_, (\w+)\)\)(.*)', line)
        if twin and result:
            previous = re.fullmatch(r'(\s*)\| Error\(Helpers\.Diagnosed (\w+)\)(.*)', result[-1])
            if previous and previous.group(1) == twin.group(1) and previous.group(2) == twin.group(2) \
                    and previous.group(3) == '':
                result[-1] = previous.group(1) + '| Error(Helpers.Diagnosed ' + twin.group(2) + ')' + twin.group(3)
                continue
        result.append(line)
    # A renderer that names both shapes in one or-pattern it cannot collapse (a total match over
    # every failure, or a tuple) treats any failure's diagnostics alike and asserts no shape: it
    # keeps the union case, which keeps the match total.
    for index in range(len(result) - 1):
        line = result[index]
        named = re.search(r'Helpers\.Diagnosed (\w+)', line)
        if named and ' -> ' not in line and 'PackageDiagnostics(_, ' + named.group(1) + ')' in result[index + 1]:
            result[index] = line.replace('Helpers.Diagnosed', 'UserDiagnostics')
    return '\n'.join(result)


def main():
    with open(HELPERS, encoding='utf-8', newline='') as handle:
        helpers = handle.read()
    if 'let userDiagnostics failure' not in helpers:
        assert helpers.count(ANCHOR) == 1
        helpers = helpers.replace(ANCHOR, HELPER_TEXT)
        with open(HELPERS, 'w', encoding='utf-8', newline='') as handle:
            handle.write(helpers)
    changed = []
    for path in sorted(glob.glob(TESTS + '*.fs')):
        if path.replace('\\', '/').endswith('TestHelpers.fs'):
            continue
        with open(path, encoding='utf-8', newline='') as handle:
            text = handle.read()
        new = text
        for old, replacement in EDITS.get(path.replace('\\', '/').split('/')[-1], []):
            new = new.replace(old, replacement)
        new = rewrite(new)
        if new != text:
            with open(path, 'w', encoding='utf-8', newline='') as handle:
                handle.write(new)
            changed.append(path)
    print('\n'.join(changed))


main()
