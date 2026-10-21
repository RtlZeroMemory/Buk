# BORROW-WITNESS-001 WITNESS (T3.2): re-pin the Sprint-1 diagnostic snapshot goldens from the
# newest attributed capture (`test -Filter Category=BorrowBaselineCapture` with
# BUK_KEEP_TEST_ARTIFACTS=1), which compares fresh, fresh and retained captures itself.
# Run from the worktree root. Prints the copied files.
import glob, os, shutil, json
root = 'roadmap/assessments/borrow-baseline-contracts-001/diagnostics'
for case in json.load(open(os.path.join(root, 'fixtures.json')))['cases']:
    runs = sorted(glob.glob(f".buk/test-artifacts/borrow-baseline-contract-{case['id']}-*"), key=os.path.getmtime)
    runs = [r for r in runs if os.path.basename(r)[len('borrow-baseline-contract-' + case['id']) + 1:].isalnum()]
    newest = runs[-1]
    for name in ['human.txt', 'cli.json', 'service.json']:
        shutil.copyfile(os.path.join(newest, name), os.path.join(root, f"{case['id']}.{name}"))
        print(newest, '->', f"{case['id']}.{name}")
