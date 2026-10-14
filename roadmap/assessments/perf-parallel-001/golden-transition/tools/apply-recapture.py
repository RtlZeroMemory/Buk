# INT-C2: apply the staged ONE golden recapture to the worktree (fixtures, the S5-R118 decided
# form, its anti-vacuity control, the sealed-phase inline fingerprints, the t1-7 object-count
# assertion and the evidence folder). Run prepare-recapture.py first. Never commits.
import json, shutil
from pathlib import Path

wt = Path('F:/Buk-worktrees/perf-parallel-001')
st = wt / '.buk/int-c2/recapture'
tests = wt / 'tests/Buk.Tests'

def edit(path, old, new, count=1):
    s = path.read_text(encoding='utf-8')
    assert s.count(old) == count, (path.name, old[:70], s.count(old))
    path.write_text(s.replace(old, new), encoding='utf-8', newline='\n')

for f in (st / 'fixtures').glob('*.json'):
    shutil.copyfile(f, wt / 'tests/fixtures/perf-parity' / f.name)

mr = tests / 'MirRenumberingParityTests.fs'
edit(mr, """    /// A rank text in the form PERF-IDENTITY-001's decided changes leave invariant: the stable key
    /// fields T4.5/T4.6 add (`StableKey`, `IdentityPackage`, `StableInterfaceKeys`) and the
    /// generated types' ID1 keys omitted, and generated names erased to their kind (ID1).
    let decidedText (text: string) =
        let text =
            text
            |> dropField "StableKey"
            |> dropField "IdentityPackage"
            |> dropField "StableInterfaceKeys"
""", """    /// A rank text in the form the decided changes leave invariant: the stable key fields
    /// PERF-IDENTITY-001 T4.5/T4.6 add (`StableKey`, `IdentityPackage`, `StableInterfaceKeys`), the
    /// two metadata fields PERF-PARALLEL-001 adds to every sealed body (`StableFunctionKeys`,
    /// STABLE-FUNCTION-TRANSPORT1; `SourceCoordinates`, SOURCE-COORDINATE-TRANSPORT1; ruling
    /// S5-R118) and the generated types' ID1 keys omitted, and generated names erased to their
    /// kind (ID1). Every other rendered field stays (the anti-vacuity fact below).
    let decidedText (text: string) =
        let text =
            text
            |> dropField "StableKey"
            |> dropField "IdentityPackage"
            |> dropField "StableInterfaceKeys"
            |> dropField "StableFunctionKeys"
            |> dropField "SourceCoordinates"
""")
edit(mr, """        Assert.Equal<Set<string>>(expected, Set.ofList grouped)
        Assert.Equal(expected.Count, grouped.Length)
""", """        Assert.Equal<Set<string>>(expected, Set.ofList grouped)
        Assert.Equal(expected.Count, grouped.Length)

    // S5-R118 anti-vacuity control: the decided form drops exactly the two Sprint 5 metadata
    // fields. A change inside either leaves the decided form equal; a change to any other rendered
    // field (a type, block or local number) changes both the decided and the position-free form.
    [<Fact>]
    member _.``the decided form ignores only the decided metadata fields``() =
        let bound =
            Helpers.bind
                "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(42); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let primitive =
            Pipeline.lower builtins hir
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get

        let authority, body = ApplicationLocalsShape.parts (box primitive)
        let text, _ = MirRenumbering.render (box (authority, body))
        let decided = MirRenumbering.digest (MirRenumbering.decidedText text)
        let positionFree = MirRenumbering.digest (MirRenumbering.positionFreeText text)

        // Inserts a character right after the first `name=` that starts a field.
        let mutate (name: string) (text: string) =
            let at = text.IndexOf("(" + name + "=", StringComparison.Ordinal)
            let at = if at >= 0 then at else text.IndexOf(";" + name + "=", StringComparison.Ordinal)
            Assert.True(at >= 0, $"the rank text has no {name} field")
            let value = at + name.Length + 2
            text.Substring(0, value) + "9" + text.Substring value

        for name in [ "StableFunctionKeys"; "SourceCoordinates" ] do
            let changed = mutate name text
            Assert.NotEqual<string>(text, changed)
            Assert.Equal(decided, MirRenumbering.digest (MirRenumbering.decidedText changed))

        for name in [ "TypeId"; "BlockId"; "LocalId" ] do
            let changed = mutate name text
            Assert.NotEqual<string>(decided, MirRenumbering.digest (MirRenumbering.decidedText changed))
            Assert.NotEqual<string>(positionFree, MirRenumbering.digest (MirRenumbering.positionFreeText changed))
""")

al = tests / 'ApplicationLocalsTests.fs'
sp = json.loads((st / 'sealed-phase.json').read_text())
for o, n in zip(sp['old'], sp['new']):
    edit(al, f'"{o}"', f'"{n}"')
edit(al, """        // PERF-IDENTITY-001 FP1 (R90, #decided-delta): function-local locals (T4.5) and the MIR
        // stable keys (T4.6); the `sealed-phase/*` rows of MirRenumberingParityTests show the
        // decided forms equal the parent's.
""", """        // PERF-IDENTITY-001 FP1 (R90, #decided-delta): function-local locals (T4.5) and the MIR
        // stable keys (T4.6); PERF-PARALLEL-001 (S5-R23/R46/R118): the StableFunctionKeys and
        // SourceCoordinates metadata fields. The `sealed-phase/*` rows of
        // MirRenumberingParityTests show the decided forms equal the parent's.
""")

ir = tests / 'InterfaceRequestTests.fs'
edit(ir, """        Assert.Equal(2 * packages.Length, actual.Length)
""", """        // Per package (CS-NATIVE2, S5-R4, S5-R126): exactly one .bki, exactly one support object
        // and the contiguous bucket objects 000..N-1 with N a power of two; nothing else.
        let names = actual |> Array.map (fun (name: string, _, _) -> name)

        let owned =
            packages
            |> List.sumBy (fun package ->
                let stem = $"std/Buk.{package}."

                let own =
                    names
                    |> Array.filter (fun name -> name.StartsWith(stem, StringComparison.Ordinal))
                    |> Array.map (fun name -> name.Substring stem.Length)
                    |> Array.filter (fun rest ->
                        rest = "bki"
                        || rest = "support.obj"
                        || Text.RegularExpressions.Regex.IsMatch(rest, "^bucket-[0-9]{3}[.]obj$"))

                let buckets = own |> Array.filter (fun rest -> rest.StartsWith "bucket-") |> Array.sort
                Assert.Equal(1, own |> Array.filter ((=) "bki") |> Array.length)
                Assert.Equal(1, own |> Array.filter ((=) "support.obj") |> Array.length)
                Assert.True(buckets.Length > 0 && (buckets.Length &&& (buckets.Length - 1)) = 0, $"{package}: {buckets.Length} buckets")
                Assert.Equal<string array>(Array.init buckets.Length (fun index -> $"bucket-%03d{index}.obj"), buckets)
                own.Length)

        Assert.Equal(names.Length, owned)
""")

ev = wt / 'roadmap/assessments/perf-parallel-001/golden-transition'
ev.mkdir(parents=True, exist_ok=True)
for f in (st / 'evidence').glob('*.json'):
    shutil.copyfile(f, ev / f.name)
print('applied')
