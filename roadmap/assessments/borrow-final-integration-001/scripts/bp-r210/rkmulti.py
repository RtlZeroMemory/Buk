import os,re,sys,collections
sys.argv=[sys.argv[0],'rk-head2/rows']
exec(open('rkstrip.py').read().split('res=collections.Counter()')[0])
bad=open('rk-strip-bad.txt').read().split('\n')
def toks(s): return re.split(r'(?<=;)|(?<=\()|(?=\))', s)
for f in bad:
    x=strip(open(os.path.join(a,f),encoding='utf-8').read().split('\n',1)[1]); y=strip(open(os.path.join(b,f),encoding='utf-8').read().split('\n',1)[1])
    nx=collections.Counter(re.sub(r'\bF\d+\b','F',t) for t in toks(x)); ny=collections.Counter(re.sub(r'\bF\d+\b','F',t) for t in toks(y))
    d1=nx-ny; d2=ny-nx
    print(f, 'multiset equal' if not d1 and not d2 else ('DIFF', list(d1.items())[:6], list(d2.items())[:6]))
