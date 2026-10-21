import os,re,sys,collections
a='rk-main/rows'; b=sys.argv[1]
def parts(s):
    # returns dict: auth field name -> text, plus 'BODY' -> second tuple element
    depth=0; res={}; seg_start=None; name=None; elem=0; elem_start=None
    i=0; fields=[]
    cur=0
    for i,ch in enumerate(s):
        if ch=='(':
            depth+=1
            if depth==2 and elem==0 and elem_start is None: elem_start=i+1
        elif ch==')':
            depth-=1
        elif ch==';':
            if depth==2 and elem==0:
                fields.append(s[cur:i]); cur=i+1
            elif depth==1:
                elem+=1
                if elem==1: res['BODY']=s[i+1:]
    start=s.index('EventEffectAuthority(')+len('EventEffectAuthority(')
    fields=[]; depth=0; cur=start
    for i in range(start,len(s)):
        ch=s[i]
        if ch=='(': depth+=1
        elif ch==')':
            if depth==0: break
            depth-=1
        elif ch==';' and depth==0: fields.append(s[cur:i]); cur=i+1
    for f in fields:
        k=f.split('=',1)[0]; res[k]=f
    body_start=i+1
    res['BODY']=s[body_start:]
    return res
cnt=collections.Counter(); onlyset=collections.Counter()
rows=sorted(os.listdir(a))
for f in rows:
    x=parts(open(os.path.join(a,f),encoding='utf-8').read().split('\n',1)[1]); y=parts(open(os.path.join(b,f),encoding='utf-8').read().split('\n',1)[1])
    diff=tuple(sorted(k for k in set(x)|set(y) if x.get(k)!=y.get(k)))
    onlyset[diff]+=1
for k,v in onlyset.most_common(): print(v,k)

import difflib
def toks(s): return re.split(r'(?<=;)|(?<=\()|(?=\))', s)
f=sys.argv[2]
x=parts(open(os.path.join(a,f),encoding='utf-8').read().split('\n',1)[1]); y=parts(open(os.path.join(b,f),encoding='utf-8').read().split('\n',1)[1])
for key in sys.argv[3:]:
    tx,ty=toks(x[key]),toks(y[key])
    sm=difflib.SequenceMatcher(None,tx,ty,autojunk=False)
    ops=[o for o in sm.get_opcodes() if o[0]!='equal']
    print('==',key,len(ops),'ops')
    for t,i1,i2,j1,j2 in ops[:12]:
        print(t,'|',''.join(tx[max(0,i1-12):i1])[-160:],'|',''.join(tx[i1:i2])[:120],'=>',''.join(ty[j1:j2])[:120])
