# BP-R128 per-case comparison of explain borrow's producer, old (MirAdmission.borrowConflictsWithWork,
# at 2a116dd87) against new (MirAdmission.semanticGenericRejectionsWithWork). Inputs are the TSVs
# written by ExplainParityCompare.{old,new}.fs.txt: group, case, sha256(build admission), rejected, codes.
# Usage: python compare.py   (from this folder)
import hashlib, re, os
ok = hashlib.sha256(b'ok').hexdigest()
corpus = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', '..', '..', 'tests', 'corpus')
def load(p):
    d = {}
    for l in open(p, encoding='utf-8'):
        g, k, a, r, c = l.rstrip('\n').split('\t'); d[(g, k)] = (a, r, '' if c == '-' else c)  # an empty code list is recorded as '-'
    return d
o, n = load('compare-old.tsv'), load('compare-new.tsv')
assert o.keys() == n.keys()
print('cases', len(o))
print('admission (build verdict) hash differences', sum(o[k][0] != n[k][0] for k in o))
print('explain rejects while the build accepts (old, new)',
      sum(o[k][0] == ok and o[k][1] == 'True' for k in o), sum(n[k][0] == ok and n[k][1] == 'True' for k in n))
print('newly explained rejections (old none, new some)', sum(o[k][1] == 'False' and n[k][1] == 'True' for k in o))
print('explained rejections lost (old some, new none)', sum(o[k][1] == 'True' and n[k][1] == 'False' for k in o))
for k in o:
    if o[k][1] == n[k][1] == 'True' and o[k][2] != n[k][2]:
        print('codes changed', k[1], o[k][2], '->', n[k][2])
agree = generic = other = 0
for (g, k), (a, r, c) in n.items():
    if not k.startswith('fail/'): continue
    exp = re.findall(r'expect-error:\s*(\w+)', open(os.path.join(corpus, k), encoding='utf-8').read())
    head = c.split(',')[0]
    if re.fullmatch(r'[0-9a-f]{64}', head): generic += 1
    elif exp and head == exp[0]: agree += 1
    else: other += 1; print('head differs from the corpus expectation', k, exp, c)
print('fail cases: new head = corpus expect-error', agree, '; rejected before SemanticGeneric (MirGeneric failed, identical old/new)', generic, '; other', other)
