# INT-B4 D: derives every gate-table number from the D raw results under BP-R10.
# Time ceiling = max(N=5) x 1.5 rounded up to 100 ms; memory ceiling = max compiler peak x 1.25
# rounded up to 1 MiB. Exceptions: (a) C11 rows take the attributed defect-free component;
# (b) fuzz budgets are labelled policy; (c) the oracle row is the paired overhead x 1.5.
import json, math, glob, os, sys, statistics, xml.etree.ElementTree as ET
D = sys.argv[1]; OUT = sys.argv[2]
MiB = 1024 * 1024
def tceil(ms): return int(math.ceil(ms * 1.5 / 100.0) * 100)
def mceil(b): return int(math.ceil(b * 1.25 / MiB))
rows = {}
def scale_cells(path, key):
    d = json.load(open(path, encoding='utf-8'))
    out = []
    for c in d.get(key, []):
        name = c.get('fixture') or f"{c.get('program')}/{c.get('scenario')}"
        peak = c.get('peakWorkingSetBytes') if key == 'pathologyCells' else c['telemetry'].get('peakWorkingSetBytes')
        out.append(dict(name=name, tool=c.get('tool'), samples=c['samples'], outcomes=c.get('outcomes'),
            medianMs=round(c['medianMilliseconds'], 1), minMs=round(c['minMilliseconds'], 1), maxMs=round(c['maxMilliseconds'], 1),
            peakComplete=bool(peak and peak.get('complete')), peakMaxMiB=round(peak['maximum'] / MiB, 1) if peak and peak.get('maximum') else None,
            peakMedianMiB=round(peak['median'] / MiB, 1) if peak and peak.get('median') else None,
            timeCeilingMs=tceil(c['maxMilliseconds']), memoryCeilingMiB=mceil(peak['maximum']) if peak and peak.get('complete') else None))
    return out, d.get('toolchain')
rows['borrow'], tc = scale_cells(f'{D}/borrow/results.json', 'pathologyCells')
rows['pathology'], _ = scale_cells(f'{D}/pathology/results.json', 'pathologyCells')
rows['dogfoodCli'], _ = scale_cells(f'{D}/dogfood-cli/results.json', 'cells')
rows['dogfoodHost'], _ = scale_cells(f'{D}/dogfood-host/results.json', 'cells')
for k in ('dogfoodCli', 'dogfoodHost'):
    wf = json.load(open(f'{D}/{"dogfood-cli" if k == "dogfoodCli" else "dogfood-host"}/results.json', encoding='utf-8')).get('workflows', [])
    by = {}
    for w in wf: by.setdefault(w['program'] + '/' + str(w.get('compiler')), []).append(w['wallMilliseconds'])
    rows[k + 'Workflows'] = {p: dict(n=len(v), medianMs=round(statistics.median(v), 1), minMs=round(min(v), 1), maxMs=round(max(v), 1), timeCeilingMs=tceil(max(v))) for p, v in by.items()}
# calibration: per-test durations from the five TRXs
ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
cal = {}; trxs = []
for log in sorted(glob.glob(f'{D}/calibration-r*.log')):
    txt = open(log, encoding='utf-8', errors='replace').read()
    import re
    m = re.findall(r'Results File: (\S+\.trx)', txt)
    if not m: continue
    trx = m[-1]; trxs.append(trx)
    r = ET.parse(trx).getroot()
    for u in r.iterfind('.//t:UnitTestResult', ns):
        h, mi, s = u.get('duration').split(':')
        sec = int(h) * 3600 + int(mi) * 60 + float(s)
        cal.setdefault(u.get('testName'), []).append((sec, u.get('outcome')))
rows['calibration'] = {n: dict(n=len(v), outcomes=sorted(set(o for _, o in v)), medianS=round(statistics.median([s for s, _ in v]), 2),
                               minS=round(min(s for s, _ in v), 2), maxS=round(max(s for s, _ in v), 2), timeCeilingMs=tceil(max(s for s, _ in v) * 1000)) for n, v in cal.items()}
rows['calibrationTrx'] = trxs
# oracle suite pairs
pairs = {}
for f in glob.glob(f'{D}/suite/*.json'):
    j = json.load(open(f, encoding='utf-8')); pairs.setdefault(j['rep'], {})[j['side']] = j
over = []
for rep in sorted(pairs):
    p = pairs[rep]
    if 'normal' in p and 'oracle' in p:
        over.append(dict(rep=rep, normalS=p['normal']['hostIntervalSeconds'], oracleS=p['oracle']['hostIntervalSeconds'],
                         overheadS=round(p['oracle']['hostIntervalSeconds'] - p['normal']['hostIntervalSeconds'], 1),
                         normalSummedS=p['normal']['summedTestSeconds'], oracleSummedS=p['oracle']['summedTestSeconds'],
                         normalCounts=f"{p['normal']['passed']}/{p['normal']['executed']}", oracleCounts=f"{p['oracle']['passed']}/{p['oracle']['executed']}",
                         normalTrxSha256=p['normal']['trxSha256'], oracleTrxSha256=p['oracle']['trxSha256']))
rows['oraclePairs'] = over
if over:
    o = [x['overheadS'] for x in over]
    rows['oracleSummary'] = dict(n=len(o), medianOverheadS=round(statistics.median(o), 1), minOverheadS=min(o), maxOverheadS=max(o),
        medianNormalS=round(statistics.median([x['normalS'] for x in over]), 1), medianOracleS=round(statistics.median([x['oracleS'] for x in over]), 1),
        ceilingAddedSuiteMs=tceil(max(max(o), 0) * 1000))
rows['toolchain'] = tc
json.dump(rows, open(OUT, 'w', encoding='utf-8'), indent=1)
print(json.dumps({k: (v if k in ('oracleSummary', 'dogfoodCliWorkflows', 'dogfoodHostWorkflows') else len(v) if isinstance(v, (list, dict)) else v) for k, v in rows.items() if k != 'toolchain'}, indent=1))
