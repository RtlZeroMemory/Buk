"""BP-R233 rerun of earlier probe sets on the C6 build: compile under shadow-assert, run natively, and for every
accepted probe also build and run under the poison-quarantine oracle. Usage: python r233.py <outlog>"""
import os, re, shutil, subprocess, sys

W = 'F:/Buk-worktrees/borrow-closeout-002-c6-001'
EXE = W + '/src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe'
OUT = W + '/.buk/c6/b/r233'
SETS = [W + '/roadmap/assessments/borrow-baseline-001/fallible-probes', 'F:/Buk-worktrees/rev-gates-3/.buk/rev/probes']
log = open(sys.argv[1], 'w', encoding='utf-8')


def env(oracle):
    e = dict(os.environ)
    e['BUK_CACHE_DIR'] = W + '/.buk/c6/b/cache'
    e['BUK_CACHE_KEY_DIR'] = W + '/.buk/c6/b/cachekey'
    e['BUK_VERIFY'] = 'shadow-assert'
    if oracle:
        e['BUK_RUNTIME_ORACLE'] = 'poison-quarantine-v1'
    else:
        e.pop('BUK_RUNTIME_ORACLE', None)
    return e


def build(pkg, oracle):
    out = pkg + ('/out-oracle' if oracle else '/out')
    r = subprocess.run([EXE, 'build', pkg + '/buk.toml', '--out', out], capture_output=True, text=True, env=env(oracle), timeout=600)
    text = r.stdout + r.stderr
    ids = sorted(set(re.findall(r'\b((?:SEM|HIR|MIR|BKI)\d+)\b', text)))
    ice = 'internal compiler error' in text
    exe = None
    if r.returncode == 0:
        for f in os.listdir(out):
            if f.endswith('.exe'):
                exe = out + '/' + f
    return r.returncode, ids, ice, exe


def run(exe):
    try:
        return subprocess.run([exe], capture_output=True, timeout=120).returncode
    except Exception as ex:
        return 'run-error ' + str(ex)


for base in SETS:
    for name in sorted(os.listdir(base)):
        src = base + '/' + name
        pkg = OUT + '/' + os.path.basename(base) + '-' + name.replace('.buk', '')
        os.makedirs(pkg + '/src', exist_ok=True)
        if os.path.isdir(src):
            files = [f for f in os.listdir(src) if f.endswith('.buk')]
            for f in files:
                shutil.copy(src + '/' + f, pkg + '/src/' + f)
            header = open(src + '/main.buk', encoding='utf-8').read()
        else:
            shutil.copy(src, pkg + '/src/main.buk')
            header = open(src, encoding='utf-8').read()
        deps = re.search(r'// deps: (.*)', header)
        deps = [d.strip() for d in deps.group(1).split(',')] if deps else []
        expect = re.search(r'// expect-verdict: (.*)', header)
        expect = expect.group(1).strip() if expect else '?'
        toml = '[package]\nname = "probe"\nkind = "executable"\nroot = "src"\nentry = "src/main.buk"\n[dependencies]\n'
        for d in deps:
            toml += f'{d.lower().replace(".", "_")} = {{ path = "../../../../../lib/{d}" }}\n'
        open(pkg + '/buk.toml', 'w').write(toml)
        grant = subprocess.run([EXE, 'authority', 'grant', pkg + '/buk.toml'] + ['Buk.' + d for d in deps], capture_output=True, text=True, env=env(False))
        code, ids, ice, exe = build(pkg, False)
        line = f'{os.path.basename(base)}/{name} | expect {expect} | compile {code} {",".join(ids)}{" ICE" if ice else ""}'
        if exe:
            line += f' | native {run(exe)}'
            ocode, oids, oice, oexe = build(pkg, True)
            line += f' | oracle-build {ocode}{" ICE" if oice else ""}'
            if oexe:
                line += f' run {run(oexe)}'
        print(line)
        log.write(line + '\n')
        log.flush()
