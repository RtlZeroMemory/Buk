"""Record the completed storage candidate's graph and review handoff."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
from datetime import datetime, timezone

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT.parents[2]
REPO = ROOT / "transport"
ENV = dict(os.environ, GIT_OPTIONAL_LOCKS="0")
for name in ("GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"):
    ENV.pop(name, None)


def sha(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for part in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(part)
    return digest.hexdigest()


def git(repo, *args):
    run = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, env=ENV)
    if run.returncode:
        raise RuntimeError(run.stderr.decode("utf-8", "replace"))
    return run.stdout.decode("utf-8").strip()


manifest = json.loads((ROOT / "compressed-transport-manifest.json").read_text(encoding="utf-8"))
execution = json.loads((ROOT / "transport-command-result.json").read_text(encoding="utf-8-sig"))
if execution["exitCode"] != 0 or sys.flags.optimize:
    raise RuntimeError("completed, unoptimized successful storage verification required")
rows = [tuple(row.split(",")) for row in (ROOT / manifest["mapPath"]).read_text(encoding="ascii").splitlines()]
old_domain = set(git(SOURCE, "rev-list", manifest["originalHead"], "^" + manifest["base"]).splitlines())
new_domain = set(git(REPO, "rev-list", manifest["compressedHead"], "^" + manifest["base"]).splitlines())
if len(rows) != 54 or old_domain != {old for old, new in rows} or new_domain != {new for old, new in rows} or len(old_domain) != 54 or len(new_domain) != 54:
    raise RuntimeError("map must exactly cover both complete 54-commit ranges")
if git(SOURCE, "rev-parse", "HEAD") != manifest["unchangedInt"]["head"] or git(SOURCE, "rev-parse", "HEAD^{tree}") != manifest["unchangedInt"]["tree"]:
    raise RuntimeError("INT source identity drift")
index = Path(git(SOURCE, "rev-parse", "--git-path", "index"))
if not index.is_absolute():
    index = SOURCE / index
if sha(index) != manifest["unchangedInt"]["indexSha256"]:
    raise RuntimeError("INT index drift")
for repo in (SOURCE, REPO, ROOT / "fresh-clone"):
    if git(repo, "status", "--porcelain"):
        raise RuntimeError("source, transport and fresh clone must all remain clean")
for name in ("original-history-c00aee72.bundle", "oracle-gzip-publication.bundle"):
    run = subprocess.run(["git", "-C", str(SOURCE), "bundle", "verify", str(ROOT / name)], capture_output=True, env=ENV)
    (ROOT / (name + ".verify.stdout.log")).write_bytes(run.stdout)
    (ROOT / (name + ".verify.stderr.log")).write_bytes(run.stderr)
    if run.returncode != 0:
        raise RuntimeError("bundle verification failure: " + name)
logical = json.loads((ROOT / "logical-evidence-proof.json").read_text(encoding="utf-8"))
size = json.loads((ROOT / "reachable-size-proof.json").read_text(encoding="utf-8"))
names = ["transport.py", "prepare-ready.py", "recovery.md", "transport-run.log", "transport-command-result.json", "compressed-transport-manifest.json", "oracle-original-gzip-object-map.csv", "transform-proof.json", "reachable-size-proof.json", "logical-evidence-proof.json", "original-history-c00aee72.bundle", "oracle-gzip-publication.bundle", "prepared-libLLVM.dll.gz", "original-history-c00aee72.bundle.verify.stdout.log", "original-history-c00aee72.bundle.verify.stderr.log", "oracle-gzip-publication.bundle.verify.stdout.log", "oracle-gzip-publication.bundle.verify.stderr.log"]
record = dict(
    phase="READY for existing independent tooling delta; INT unadopted",
    recordedUtc=datetime.now(timezone.utc).isoformat(),
    originalHead=manifest["originalHead"], originalTree=manifest["originalTree"], base=manifest["base"],
    candidateHead=manifest["compressedHead"], candidateTree=manifest["compressedTree"], branch=manifest["branch"],
    commitMap=dict(rows=54, exactOriginalDomain=True, exactCompressedDomain=True, unchangedPairs=sum(old == new for old, new in rows), rewrittenPairs=sum(old != new for old, new in rows), sha256=manifest["mapSha256"]),
    actualStorageRun=execution,
    allLogicalEvidence=dict(count=logical["artifactCount"], exactOriginalBytes=True, unchangedHistoricalJsonIdentityFields=logical["unchangedHistoricalIdentityFieldCount"]),
    gzip=dict(deliveredPaths=4, uniquePayloads=1, bytes=34983189, sha256="9926f6be099dba7ab517dfaf8fdb4d4b57465b9374dd622fc582793674ea668f", fullyMaterializedEach=True, originalBytes=108977152, originalSha256="1369ddbef3d965397138e892953d3b34053bd70a95d7c03ddbbda77f33199cf1", originalBlob="e128d4d8b627dd2f3f3fff835b41473765183463"),
    reachableSize=size,
    compressedBundle=manifest["compressedBundle"],
    originalBundle=manifest["originalBundle"],
    unchangedInt=manifest["unchangedInt"],
    existingCustodyArtifacts=manifest["existingCustodyArtifacts"],
    tools=dict(git=git(SOURCE, "--version"), python=sys.version, pythonOptimization=sys.flags.optimize),
    artifacts=[dict(path=name, bytes=(ROOT / name).stat().st_size, sha256=sha(ROOT / name)) for name in names],
    pending=["Independent tooling storage delta", "Explicit coordinator INT adoption GO", "Actual PR78 landing and remaining authoritative Sprint1 gates"],
    compilerOrHarnessExecution=False, remoteAction=False, originalExecutionFieldsRepinned=False,
    independentReviewClaim=False, adopted=False, finalClearance=False)
(ROOT / "READY.json").write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8", newline="\n")
print(json.dumps(dict(phase=record["phase"], head=record["candidateHead"], tree=record["candidateTree"], unchangedPairs=record["commitMap"]["unchangedPairs"], rewrittenPairs=record["commitMap"]["rewrittenPairs"], logicalEvidence=record["allLogicalEvidence"]["count"], historicalIdentityFields=record["allLogicalEvidence"]["unchangedHistoricalJsonIdentityFields"], compressedBundle=record["compressedBundle"], readySha256=sha(ROOT / "READY.json")), sort_keys=True))
