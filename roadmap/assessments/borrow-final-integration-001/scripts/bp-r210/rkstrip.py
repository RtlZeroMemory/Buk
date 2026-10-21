import os,re,sys,collections,difflib
a='rk-main/rows'; b=sys.argv[1]
PAT=re.compile(r'\b(Source\w*|\w*Origins|ParameterRoles|SourceMapProof)=')
def strip(s):
    out=[]; i=0
    while True:
        m=PAT.search(s,i)
        if not m: out.append(s[i:]); break
        out.append(s[i:m.start()])
        j=m.end()
        # skip a value: Type( ... ) balanced, or token up to ;
        k=j
        while k<len(s) and s[k] not in '(;)': k+=1
        if k<len(s) and s[k]=='(':
            d=0
            while True:
                if s[k]=='(': d+=1
                elif s[k]==')':
                    d-=1
                    if d==0: k+=1; break
                k+=1
        i=k
    return re.sub(';+', ';', ''.join(out))
res=collections.Counter(); bad=[]
for f in sorted(os.listdir(a)):
    x=strip(open(os.path.join(a,f),encoding='utf-8').read().split('\n',1)[1]); y=strip(open(os.path.join(b,f),encoding='utf-8').read().split('\n',1)[1])
    if x==y: res['equal without source-map fields']+=1
    else: res['differs']+=1; bad.append((f,x,y))
print(res)
def toks(s): return re.split(r'(?<=;)|(?<=\()|(?=\))', s)
for f,x,y in bad[:4]:
    tx,ty=toks(x),toks(y); sm=difflib.SequenceMatcher(None,tx,ty,autojunk=False)
    ops=[o for o in sm.get_opcodes() if o[0]!='equal']
    print('==',f,len(ops))
    for t,i1,i2,j1,j2 in ops[:6]: print(t,'|',''.join(tx[max(0,i1-15):i1])[-200:],'|',''.join(tx[i1:i2])[:150],'=>',''.join(ty[j1:j2])[:150])
open('rk-strip-bad.txt','w').write('\n'.join(f for f,_,_ in bad))
