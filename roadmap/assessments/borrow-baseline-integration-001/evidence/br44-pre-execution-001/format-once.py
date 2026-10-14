"""Prepared one-format capture owner. Never executable authority without matching actual ROOT GO."""
from pathlib import Path
import argparse,hashlib,json,os,subprocess
from datetime import datetime,timezone

ROOT=Path('C:/Users/k3nig/.codex/worktrees/ae84/Buk-worktrees/borrow-baseline-integration-001')
COORD=Path('C:/Users/k3nig/.codex/worktrees/ae84/Buk/.buk/orchestration/2026-10-13/borrow-baseline-001/execution')
OWNER='01a13748-509c-7e13-9a48-06b42bb68019'
COMMAND=['pwsh','-NoProfile','-File','./tools/buk.ps1','format']

def main():
    parser=argparse.ArgumentParser(description='One supported formatter only, after actual matching ROOT grant')
    parser.add_argument('--root-go',required=True)
    parser.add_argument('--output',required=True)
    arguments=parser.parse_args()
    env=dict(os.environ,GIT_OPTIONAL_LOCKS='0')
    for key in ('GIT_DIR','GIT_WORK_TREE','GIT_INDEX_FILE'):env.pop(key,None)
    def git(*args):
        run=subprocess.run(['git','-C',str(ROOT),*args],capture_output=True,env=env)
        if run.returncode:raise RuntimeError(run.stdout.decode()+run.stderr.decode())
        return run.stdout
    def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
    head=git('rev-parse','HEAD').decode().strip()
    tree=git('rev-parse','HEAD^{tree}').decode().strip()
    if git('status','--porcelain'):raise RuntimeError('actual clean source required')
    go_path=Path(arguments.root_go).resolve()
    go=json.loads(go_path.read_text(encoding='utf-8-sig'))
    lease_path=COORD/'lease-state.json'
    lease=json.loads(lease_path.read_text(encoding='utf-8-sig'))
    script=Path(__file__).resolve()
    request=ROOT/'roadmap/assessments/borrow-baseline-integration-001/consumer-repairs-001-request.json'
    if go.get('phase')!='ROOT FORMATTER-ONLY GO' or go.get('go') is not True:
        raise RuntimeError('PENDING/UNEXECUTED templates are not ROOT execution authority')
    if go.get('owner')!=OWNER or lease.get('owner')!=OWNER or lease.get('go') is not True or not lease.get('activeLease') or go.get('lease')!=lease['activeLease']:
        raise RuntimeError('matching active actual ROOT formatter-only lease required')
    if go.get('sourceCommit')!=head or go.get('sourceTree')!=tree or go.get('requestSha256')!=sha(request) or go.get('formatterWrapperSha256')!=sha(script):
        raise RuntimeError('exact source/tree/request/used-wrapper grant drift')
    if go.get('command')!=COMMAND or go.get('formatterRuns')!=1 or go.get('buildTestCheckNativeAllowed') is not False:
        raise RuntimeError('grant must authorize exactly one supported formatter and no other stage')
    for key in ('BUK_PERF_PARITY_CAPTURE','BUK_BORROW_BASELINE_PARITY_CAPTURE','BUK_ORACLE_CONTROL_EXPECTED','DOTNET_PROCESSOR_COUNT'):
        if key in env:raise RuntimeError(key+' must be absent')
    output=Path(arguments.output).resolve()
    allowed=(ROOT/'.buk/borrow-baseline-integration').resolve()
    if not output.is_relative_to(allowed) or str(output)!=go.get('outputDirectory'):
        raise RuntimeError('exact granted fresh formatter packet must stay within assigned INT evidence root')
    output.mkdir(parents=True,exist_ok=False)
    def save(name,value):(output/name).write_text(json.dumps(value,indent=2)+'\n',encoding='utf-8',newline='\n')
    (output/'used-format-wrapper.py.snapshot').write_bytes(script.read_bytes())
    (output/'root-go-original.json').write_bytes(go_path.read_bytes())
    (output/'lease-state-before-original.json').write_bytes(lease_path.read_bytes())
    files=[path.decode('utf-8') for path in git('ls-files','-z').split(b'\0') if path and path.decode('utf-8').endswith(('.fs','.fsi'))]
    before={}
    for path in files:
        raw=(ROOT/path).read_bytes()
        before[path]=dict(bytes=len(raw),sha256=hashlib.sha256(raw).hexdigest(),gitBlob=git('rev-parse',head+':'+path).decode().strip())
        target=output/'before-format'/path
        target.parent.mkdir(parents=True,exist_ok=True)
        target.write_bytes(raw)
    save('before-format.json',dict(lease=go['lease'],sourceCommit=head,tree=tree,files=before,command=COMMAND,forbiddenFlagsAbsent=True,buildTestCheckNativeExecuted=False))
    (output/'source-delta-before-format.diff.log').write_bytes(git('diff','--no-ext-diff','--no-textconv','225ac17b7322b2ff55097ea57c91b53d32b9c8b3',head))
    started=datetime.now(timezone.utc).isoformat()
    with (output/'format.stdout.log').open('wb') as stdout,(output/'format.stderr.log').open('wb') as stderr:
        result=subprocess.run(COMMAND,cwd=ROOT,env=env,stdout=stdout,stderr=stderr)
    after={path:dict(bytes=(ROOT/path).stat().st_size,sha256=sha(ROOT/path)) for path in files}
    changed=[path for path in files if before[path]['sha256']!=after[path]['sha256'] or before[path]['bytes']!=after[path]['bytes']]
    for path in changed:
        target=output/'after-format'/path
        target.parent.mkdir(parents=True,exist_ok=True)
        target.write_bytes((ROOT/path).read_bytes())
    (output/'formatter-working-delta.diff.log').write_bytes(git('diff','--no-ext-diff','--no-textconv',head))
    save('format-result.json',dict(lease=go['lease'],sourceCommitBefore=head,treeBefore=tree,headAfter=git('rev-parse','HEAD').decode().strip(),exitCode=result.returncode,formatterRuns=1,startedUtc=started,completedUtc=datetime.now(timezone.utc).isoformat(),arguments=COMMAND,changedFiles=changed,before=before,after=after,stdoutSha256=sha(output/'format.stdout.log'),stderrSha256=sha(output/'format.stderr.log'),buildTestCheckNativeExecuted=False))
    print(json.dumps(dict(phase='FORMAT PASS' if result.returncode==0 else 'FORMAT FAILED STOP',exit=result.returncode,formatterRuns=1,packet=str(output))))
    return result.returncode

if __name__=='__main__':raise SystemExit(main())
