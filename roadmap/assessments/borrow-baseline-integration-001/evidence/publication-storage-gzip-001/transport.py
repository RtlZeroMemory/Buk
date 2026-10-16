"""Four-path historical evidence transport; no compiler or runtime operation."""
import gzip
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from datetime import datetime, timezone

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT.parents[2]
REPO = ROOT / "transport"
FRESH = ROOT / "fresh-clone"
BASE = "f542889c50698bcf42873b74bb2dd5ba39918eeb"
ORIGINAL = "c00aee7275ff13c7e6694911c4e8982a4d905496"
ORIGINAL_TREE = "8d44331ca0e6f61b0c9b5ef380bb9c0ef05dda39"
BRANCH = "codex/borrow-baseline-oracle-gzip-publication-001"
RAW_BLOB = "e128d4d8b627dd2f3f3fff835b41473765183463"
RAW_SHA = "1369ddbef3d965397138e892953d3b34053bd70a95d7c03ddbbda77f33199cf1"
RAW_SIZE = 108977152
GZIP_SHA = "9926f6be099dba7ab517dfaf8fdb4d4b57465b9374dd622fc582793674ea668f"
GZIP_SIZE = 34983189
LIMIT = 104857600
PREPARED = Path("C:/Users/k3nig/.codex/worktrees/ae84/Buk/.buk/orchestration/2026-10-13/borrow-baseline-001/execution/publication-storage/libLLVM-authentic-e128d4d8.gz")
ASSESSMENT = SOURCE / "roadmap/assessments/borrow-baseline-integration-001"
BUNDLE = ASSESSMENT / "evidence/publication-storage-001/oracle-original-history-c00aee72.bundle"
BUNDLE_SHA = "c0abd53fd369f0c576dda8c8dbb0ff97a1036f33af8c100117e7bf33953fbe30"
TARGETS = {
    f"roadmap/assessments/borrow-baseline-oracle-001/evidence/{name}/images/libLLVM.dll".encode()
    for name in ("originals-byte-witness-001", "boundaries-byte-witness-001", "boundaries-byte-witness-002", "boundaries-byte-witness-003")
}
ENV = dict(os.environ)
for name in ("GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"):
    ENV.pop(name, None)


def emit(**values):
    print(json.dumps(values, sort_keys=True), flush=True)


def save(name, value):
    (ROOT / name).write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def git(repo, *args, data=None, env=None):
    result = subprocess.run(["git", "-C", str(repo), *args], input=data, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env or ENV)
    if result.returncode:
        raise RuntimeError(f"git {args!r}: exit {result.returncode}: {result.stderr.decode('utf-8', 'replace')}")
    return result.stdout


def oid(repo, *args, **kwargs):
    return git(repo, *args, **kwargs).decode("ascii").strip()


def file_sha(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def git_blob_hash(data):
    return hashlib.sha1(f"blob {len(data)}\0".encode() + data).hexdigest()


def tree(repo, commit, include_trees=False):
    result = {}
    options = ["ls-tree", "-r", "-z"]
    if include_trees:
        options.append("-t")
    for row in git(repo, *options, commit).split(b"\0"):
        if row:
            header, path = row.split(b"\t", 1)
            mode, kind, object_id = header.split(b" ")
            assert path not in result
            result[path] = (mode, kind, object_id.decode("ascii"))
    return result


def clean_commit_body(raw):
    header, message = raw.split(b"\n\n", 1)
    retained = b"\n".join(line for line in header.split(b"\n") if not line.startswith((b"tree ", b"parent ")))
    return retained + b"\n\n" + message


def parents(raw):
    return [line[7:].decode("ascii") for line in raw.split(b"\n\n", 1)[0].split(b"\n") if line.startswith(b"parent ")]


def decompress_hash(path):
    digest = hashlib.sha256()
    blob = hashlib.sha1(f"blob {RAW_SIZE}\0".encode())
    count = 0
    with gzip.open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            count += len(chunk)
            assert count <= RAW_SIZE, "gzip materializes beyond approved raw size"
            digest.update(chunk)
            blob.update(chunk)
    assert (count, digest.hexdigest(), blob.hexdigest()) == (RAW_SIZE, RAW_SHA, RAW_BLOB)
    return dict(bytes=count, sha256=digest.hexdigest(), rawGitBlob=blob.hexdigest())


def inspect_json_identities(path, data, output):
    # Metadata custody only; these original fields are never reclassified as new execution.
    if not path.endswith(b".json"):
        return
    try:
        document = json.loads(data.decode("utf-8-sig"))
    except (ValueError, UnicodeError):
        return

    def visit(node, at):
        if isinstance(node, dict):
            for name, value in node.items():
                if isinstance(value, str) and re.fullmatch(r"[0-9a-f]{40}", value) and (name in {"commit", "sourceCommit", "tree", "sourceTree", "frozenSourceCommit", "frozenSourceTree", "checkedCommit", "checkedTree", "auditedCommit", "auditedActualTree"} or name.endswith(("SourceCommit", "SourceTree"))):
                    output.append(dict(logicalPath=path.decode(), jsonLocation=at + "/" + name, field=name, originalValue=value))
                visit(value, at + "/" + name)
        elif isinstance(node, list):
            for number, value in enumerate(node):
                visit(value, at + "/" + str(number))
    visit(document, "")


def main():
    assert SOURCE == Path("C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-integration-001"), SOURCE
    assert not REPO.exists() and not FRESH.exists(), "isolated destinations must be fresh"
    int_head = oid(SOURCE, "rev-parse", "HEAD")
    int_tree = oid(SOURCE, "rev-parse", "HEAD^{tree}")
    int_index = Path(oid(SOURCE, "rev-parse", "--git-path", "index"))
    if not int_index.is_absolute():
        int_index = SOURCE / int_index
    index_sha = file_sha(int_index)
    assert not git(SOURCE, "status", "--porcelain")
    custody_manifest = ASSESSMENT / "publication-storage-001-manifest.json"
    custody = json.loads(custody_manifest.read_text(encoding="utf-8-sig"))["artifacts"]
    for row in custody:
        retained = SOURCE / row["retainedPath"]
        assert retained.stat().st_size == row["bytes"] and file_sha(retained) == row["sha256"]
    original_lfs_tree = oid(SOURCE, "rev-parse", "19759963c1d3189ea3e4e03ee0ade9801386def1^{tree}")
    assert original_lfs_tree == "b19b652c30abc124c6a3304c03b4c0017f7bc49b"
    assert oid(SOURCE, "rev-parse", ORIGINAL + "^{tree}") == ORIGINAL_TREE
    assert PREPARED.stat().st_size == GZIP_SIZE and file_sha(PREPARED) == GZIP_SHA
    assert BUNDLE.stat().st_size == 49998969 and file_sha(BUNDLE) == BUNDLE_SHA
    bundle_verify = subprocess.run(["git", "-C", str(SOURCE), "bundle", "verify", str(BUNDLE)], capture_output=True, env=ENV)
    assert bundle_verify.returncode == 0
    bundle_heads = git(SOURCE, "bundle", "list-heads", str(BUNDLE)).decode().splitlines()
    assert bundle_heads == [ORIGINAL + " refs/heads/slice/borrow-baseline-oracle-001"]
    bundle_output = (bundle_verify.stdout + bundle_verify.stderr).decode("utf-8", "replace")
    assert BASE in bundle_output
    shutil.copyfile(BUNDLE, ROOT / "original-history-c00aee72.bundle")
    assert file_sha(ROOT / "original-history-c00aee72.bundle") == BUNDLE_SHA
    shutil.copyfile(PREPARED, ROOT / "prepared-libLLVM.dll.gz")
    emit(phase="input identities and original bundle verified", sourceHead=int_head, bytes=GZIP_SIZE)

    git(ROOT, "init", str(REPO))
    git(REPO, "config", "core.longpaths", "true")
    git(REPO, "fetch", "--no-tags", "--no-write-fetch-head", str(SOURCE), BASE + ":refs/heads/" + BRANCH)
    git(REPO, "symbolic-ref", "HEAD", "refs/heads/" + BRANCH)
    assert oid(REPO, "rev-parse", "HEAD") == BASE
    known = {line.split(b" ", 1)[0].decode() for line in git(REPO, "rev-list", "--objects", BASE).splitlines()}
    assert RAW_BLOB not in known
    compressed_blob = oid(REPO, "hash-object", "-w", "--no-filters", str(ROOT / "prepared-libLLVM.dll.gz"))
    known.add(compressed_blob)
    original_commits = git(SOURCE, "rev-list", "--reverse", "--topo-order", ORIGINAL, "^" + BASE).decode().splitlines()
    assert len(original_commits) == 54
    mapping = {}
    proofs = []
    imports = 0
    index_env = dict(ENV, GIT_INDEX_FILE=str(REPO / ".git" / "compressed-transport-index"))
    for number, original in enumerate(original_commits, 1):
        original_raw = git(SOURCE, "cat-file", "commit", original)
        entries = tree(SOURCE, original)
        complete_entries = tree(SOURCE, original, include_trees=True)
        directories = {path: entry for path, entry in complete_entries.items() if entry[1] == b"tree"}
        for directory, entry in directories.items():
            assert entry[0] == b"040000"
            assert any(path.startswith(directory + b"/") for path in entries), "empty trees must be preserved by a separate explicit transform"
        expected = dict(entries)
        replaced = []
        for path in sorted(TARGETS):
            if path in entries:
                mode, kind, object_id = entries[path]
                assert (mode, kind, object_id) == (b"100644", b"blob", RAW_BLOB)
                assert path + b".gz" not in entries
                expected.pop(path)
                expected[path + b".gz"] = (mode, kind, compressed_blob)
                replaced.append(path.decode())
        for path, (mode, kind, object_id) in expected.items():
            assert object_id != RAW_BLOB, (original, path)
            if object_id not in known:
                assert kind == b"blob", (path, kind)
                data = git(SOURCE, "cat-file", "blob", object_id)
                assert len(data) <= LIMIT
                written = oid(REPO, "hash-object", "-w", "-t", "blob", "--stdin", data=data)
                assert written == object_id
                known.add(written)
                imports += 1
        git(REPO, "read-tree", "--empty", env=index_env)
        index_rows = b"".join(mode + b" " + object_id.encode() + b"\t" + path + b"\0" for path, (mode, kind, object_id) in sorted(expected.items()))
        git(REPO, "update-index", "-z", "--index-info", data=index_rows, env=index_env)
        new_tree = oid(REPO, "write-tree", env=index_env)
        header, message = original_raw.split(b"\n\n", 1)
        transformed = []
        for line in header.split(b"\n"):
            if line.startswith(b"tree "):
                transformed.append(b"tree " + new_tree.encode())
            elif line.startswith(b"parent "):
                old_parent = line[7:].decode()
                new_parent = mapping.get(old_parent, old_parent)
                if old_parent not in mapping:
                    assert old_parent not in original_commits, "parent must precede child"
                    assert oid(REPO, "cat-file", "-t", old_parent) == "commit"
                transformed.append(b"parent " + new_parent.encode())
            else:
                transformed.append(line)
        new_raw = b"\n".join(transformed) + b"\n\n" + message
        assert clean_commit_body(new_raw) == clean_commit_body(original_raw)
        new_commit = oid(REPO, "hash-object", "-w", "-t", "commit", "--stdin", data=new_raw)
        assert new_commit not in mapping.values()
        mapping[original] = new_commit
        assert tree(REPO, new_commit) == expected
        complete_new = tree(REPO, new_commit, include_trees=True)
        new_directories = {path: entry for path, entry in complete_new.items() if entry[1] == b"tree"}
        assert directories.keys() == new_directories.keys()
        changed_ancestors = {directory for directory in directories if any(path.encode().startswith(directory + b"/") for path in replaced)}
        for directory, entry in directories.items():
            assert new_directories[directory][:2] == entry[:2]
            if directory not in changed_ancestors:
                assert new_directories[directory] == entry
        assert parents(new_raw) == [mapping.get(parent, parent) for parent in parents(original_raw)]
        actual_changed = {path for path in set(entries) | set(expected) if entries.get(path) != expected.get(path)}
        assert actual_changed == {path for logical in replaced for path in (logical.encode(), logical.encode() + b".gz")}
        proofs.append(dict(original=original, compressed=new_commit, originalTree=oid(SOURCE, "rev-parse", original + "^{tree}"), compressedTree=new_tree, originalParents=parents(original_raw), compressedParents=parents(new_raw), metadataExact=True, nonTargetEntriesExact=True, directoryCount=len(directories), changedAncestorDirectoryCount=len(changed_ancestors), unaffectedDirectoryObjectsExact=True, replacedLogicalPaths=replaced))
        emit(phase="mapped commit", number=number, total=54, replacements=len(replaced), original=original, compressed=new_commit)
    head = mapping[ORIGINAL]
    git(REPO, "update-ref", "refs/heads/" + BRANCH, head, BASE)
    assert len(set(mapping.values())) == 54
    (ROOT / "oracle-original-gzip-object-map.csv").write_text("".join(f"{old},{new}\n" for old, new in mapping.items()), encoding="ascii", newline="\n")
    save("transform-proof.json", dict(originalHead=ORIGINAL, originalTree=ORIGINAL_TREE, base=BASE, compressedHead=head, compressedTree=oid(REPO, "rev-parse", head + "^{tree}"), commitCount=54, commits=proofs, importedNonTargetBlobCount=imports, gzipBlob=compressed_blob, newExecution=False))

    objects = {line.split(b" ", 1)[0] for line in git(REPO, "rev-list", "--objects", head).splitlines()}
    assert RAW_BLOB.encode() not in objects
    assert b"1dd580b28ca3c90f24839d5adc903da8612cf9fd" not in objects
    batch = git(REPO, "cat-file", "--batch-check=%(objectname) %(objecttype) %(objectsize)", data=b"\n".join(sorted(objects)) + b"\n")
    sizes = [line.split() for line in batch.splitlines()]
    blobs = [(name.decode(), int(size)) for name, kind, size in sizes if kind == b"blob"]
    assert not [(name, size) for name, size in blobs if size > LIMIT]
    small_blobs = [name for name, size in blobs if size <= 1024]
    small_data = git(REPO, "cat-file", "--batch", data="".join(name + "\n" for name in small_blobs).encode())
    position = 0
    pointer_blobs = []
    for expected_name in small_blobs:
        end = small_data.index(b"\n", position)
        name, kind, size = small_data[position:end].split()
        assert name.decode() == expected_name and kind == b"blob"
        position = end + 1
        data = small_data[position:position + int(size)]
        position += int(size)
        assert small_data[position:position + 1] == b"\n"
        position += 1
        if data.startswith(b"version https://git-lfs.github.com/spec/v1\n"):
            pointer_blobs.append(expected_name)
    assert position == len(small_data) and not pointer_blobs
    save("reachable-size-proof.json", dict(reachableObjectCount=len(objects), reachableBlobCount=len(blobs), largestBlob=max(blobs, key=lambda row: row[1]), limit=LIMIT, oversize=[],rawOriginalBlobReachable=False,lfsPointerReachable=False, allStandardLfsPointerCandidatesScanned=len(small_blobs), pointerBlobs=pointer_blobs))
    emit(phase="complete mapped history and reachable size preflight", head=head, blobs=len(blobs))
    transport_bundle = ROOT / "oracle-gzip-publication.bundle"
    git(REPO, "bundle", "create", str(transport_bundle), BRANCH, "^" + BASE)
    verify = subprocess.run(["git", "-C", str(SOURCE), "bundle", "verify", str(transport_bundle)], capture_output=True, env=ENV)
    assert verify.returncode == 0 and BASE.encode() in verify.stdout + verify.stderr
    new_bundle_heads = git(SOURCE, "bundle", "list-heads", str(transport_bundle)).decode().splitlines()
    assert new_bundle_heads == [head + " refs/heads/" + BRANCH]
    assert transport_bundle.stat().st_size <= LIMIT
    # This is a newly initialized isolated repository with no pre-existing user files.
    assert REPO.resolve().parent == ROOT.resolve() and SOURCE.resolve() != REPO.resolve()
    git(REPO, "reset", "--hard", head)
    assert not git(REPO, "status", "--porcelain")
    git(ROOT, "-c", "core.longpaths=true", "clone", "--no-local", "--single-branch", "--branch", BRANCH, str(REPO), str(FRESH))
    assert oid(FRESH, "rev-parse", "HEAD") == head
    assert not (FRESH / ".git" / "objects" / "info" / "alternates").exists()
    assert not git(FRESH, "status", "--porcelain")
    delivered = []
    for path in sorted(TARGETS):
        logical = path.decode()
        physical = FRESH / (logical + ".gz")
        assert not (FRESH / logical).exists()
        assert physical.stat().st_size == GZIP_SIZE and file_sha(physical) == GZIP_SHA
        materialized = decompress_hash(physical)
        delivered.append(dict(logicalPath=logical, deliveredPath=logical + ".gz", gzipSha256=GZIP_SHA, gzipBytes=GZIP_SIZE, gzipGitBlob=compressed_blob, originalRawSha256=RAW_SHA, originalRawBytes=RAW_SIZE, originalRawGitBlob=RAW_BLOB, standardGzipMaterialization=materialized))
        emit(phase="fresh-clone gzip fully materialized", path=logical, rawBytes=materialized["bytes"])
    attributes = git(FRESH, "check-attr", "filter", "text", "diff", "merge", "--", *[row["deliveredPath"] for row in delivered]).decode().splitlines()
    for row in delivered:
        assert row["deliveredPath"] + ": filter: unspecified" in attributes
        assert row["deliveredPath"] + ": text: unset" in attributes
    original_tip = tree(SOURCE, ORIGINAL)
    proof = json.loads((ASSESSMENT / "evidence/publication-storage-001/oracle-lfs-c00aee72-transport-verification.json").read_text(encoding="utf-8-sig"))
    records = proof["artifacts"]
    assert len(records) == len({row["path"] for row in records}) == 2199
    artifacts = []
    identities = []
    for row in records:
        path = row["path"].encode()
        assert original_tip[path][2] == row["originalRawBlob"]
        if path in TARGETS:
            raw = gzip.decompress((FRESH / (row["path"] + ".gz")).read_bytes())
            delivery = row["path"] + ".gz"
        else:
            raw = (FRESH / row["path"]).read_bytes()
            delivery = row["path"]
        assert hashlib.sha256(raw).hexdigest() == row["sha256"]
        assert git_blob_hash(raw) == row["originalRawBlob"]
        original_data = git(SOURCE, "cat-file", "blob", row["originalRawBlob"])
        assert raw == original_data
        inspect_json_identities(path, original_data, identities)
        artifacts.append(dict(logicalPath=row["path"], deliveredPath=delivery, originalSha256=row["sha256"], originalRawBlob=row["originalRawBlob"], materializedBytes=len(raw), exactOriginalBytes=True))
    assert not git(FRESH, "status", "--porcelain")
    assert oid(SOURCE, "rev-parse", "HEAD") == int_head
    assert oid(SOURCE, "rev-parse", "HEAD^{tree}") == int_tree
    assert file_sha(int_index) == index_sha and not git(SOURCE, "status", "--porcelain")
    for row in custody:
        retained = SOURCE / row["retainedPath"]
        assert retained.stat().st_size == row["bytes"] and file_sha(retained) == row["sha256"]
    assert oid(SOURCE, "rev-parse", "19759963c1d3189ea3e4e03ee0ade9801386def1^{tree}") == original_lfs_tree
    assert not git(REPO, "status", "--porcelain")
    save("logical-evidence-proof.json", dict(originalHead=ORIGINAL, compressedHead=head, artifactCount=2199, failures=[], artifacts=artifacts, unchangedHistoricalIdentityFieldCount=len(identities), originalHistoricalIdentityFields=identities, newExecution=False))
    manifest = dict(phase="READY for independent tooling storage review; INT unadopted", originalHead=ORIGINAL, originalTree=ORIGINAL_TREE, base=BASE, compressedHead=head, compressedTree=oid(REPO, "rev-parse", head + "^{tree}"), branch=BRANCH, commitCount=54, mapPath="oracle-original-gzip-object-map.csv", mapSha256=file_sha(ROOT / "oracle-original-gzip-object-map.csv"), originalBundle=dict(path="original-history-c00aee72.bundle",sha256=BUNDLE_SHA,bytes=49998969,heads=bundle_heads,prerequisite=BASE,verifyExit=0), targetCount=4, uniquePayloadCount=1, llvm=delivered, proofs=[dict(path=name,sha256=file_sha(ROOT / name)) for name in ("transform-proof.json","reachable-size-proof.json","logical-evidence-proof.json")], freshClone=dict(ordinaryGit=True,noLocalHardlinksOrAlternates=True,head=head,clean=True,deliveredFilesVerified=4,allLogicalEvidenceVerified=2199,effectiveAttributes=attributes,remoteDeliveryClaim=False), unchangedInt=dict(head=int_head,tree=int_tree,indexSha256=index_sha,clean=True), existingLfsHistoryAndOriginalsPreserved=True,sourceRuntimeCompilerFieldsRepinned=False,adopted=False,newExecution=False,remoteAction=False)
    save("compressed-transport-manifest.json", manifest)
    manifest["createdUtc"] = datetime.now(timezone.utc).isoformat()
    manifest["script"] = dict(path="transport.py", sha256=file_sha(ROOT / "transport.py"))
    manifest["compressedBundle"] = dict(path=transport_bundle.name, bytes=transport_bundle.stat().st_size, sha256=file_sha(transport_bundle), heads=new_bundle_heads, prerequisite=BASE, verifyExit=0)
    manifest["transportRepository"] = dict(head=head, tree=manifest["compressedTree"], clean=True)
    manifest["existingCustodyArtifacts"] = [dict(path=row["retainedPath"], sha256=row["sha256"], bytes=row["bytes"], unchanged=True) for row in custody]
    save("compressed-transport-manifest.json", manifest)
    emit(phase="READY", head=head, tree=manifest["compressedTree"], commits=54, logicalEvidence=2199, gzipSha256=GZIP_SHA, mapSha256=manifest["mapSha256"], intUnchanged=True)


if __name__ == "__main__":
    try:
        main()
    except BaseException as error:
        save("failure.json", dict(type=type(error).__name__, message=str(error), newExecution=False))
        emit(phase="FAILED", error=str(error))
        raise
