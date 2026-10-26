import json, sys, re
f, key = sys.argv[1], sys.argv[2]
flt = sys.argv[3] if len(sys.argv) > 3 else None
lim = int(sys.argv[4]) if len(sys.argv) > 4 else 400
d = json.load(open(f))['examples'][key]
n = 0
for e in d:
    s = ' | '.join(str(x) for x in e)
    s = re.sub(r'.*?(library|index\.crates\.io-[0-9a-f]+|census\\\\src|census/src)[\\/]', '', s)
    if flt and not re.search(flt, s):
        continue
    print(s); n += 1
    if n >= lim: break
