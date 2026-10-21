import json,sys
g=json.load(open(sys.argv[1],encoding='utf-8'))
ok=bad=0
for k,v in g.items():
    if k.startswith('#'): continue
    fp=open(sys.argv[2]+'/'+k.replace('/','_')+'.txt',encoding='utf-8').readline().strip()
    if fp==v: ok+=1
    else: bad+=1
print('vs golden ok',ok,'bad',bad)
