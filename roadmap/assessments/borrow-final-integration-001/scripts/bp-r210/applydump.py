import sys, os
root = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
p = root + '/tests/Buk.Tests/DenseParityTests.fs'
t = open(p, encoding='utf-8').read()
old = '            hash (admission + "\\n--\\n" + conflicts))'
assert t.count(old) == 1, 'anchor'
new = ('            let text = admission + "\\n--\\n" + conflicts\n'
       '\n'
       '            match Environment.GetEnvironmentVariable "BUK_DENSE_DUMP" with\n'
       '            | null\n'
       '            | "" -> ()\n'
       '            | dir ->\n'
       '                Directory.CreateDirectory dir |> ignore\n'
       "                File.WriteAllText(Path.Combine(dir, path.Replace('/', '_') + \".txt\"), text)\n"
       '\n'
       '            hash text)')
open(p, 'w', encoding='utf-8', newline='').write(t.replace(old, new))
q = root + '/tests/Buk.Tests/MirRenumberingParityTests.fs'
open(q, 'a', encoding='utf-8', newline='').write(open(here + '/rankdump.fs.txt', encoding='utf-8').read())
print('patched')
