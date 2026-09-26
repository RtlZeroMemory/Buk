// What this file is:
// Tests for the one match-coverage owner (PatternCoverage) and its consumers.
// What it does:
// Checks usefulness and the uncovered-pattern witness directly, the binder's SEM065
// witness messages, the HIR085 scalar re-proof through the same owner, and a
// source-free consumer that instantiates nested-pattern and literal-join capsules.
// Why and how:
// Corpus cases pin diagnostic IDs and positions; these tests pin what the corpus
// cannot: the rendered witness, hostile pattern kinds, forged HIR and native
// execution of an imported generic body without its source.
namespace Buk.Tests

open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics"); Trait("Category", "PatternCoverage")>]
type PatternCoverageTests() =
    // A small closed world: Outer[Inner] { Wrap(Inner), Other }, Inner { A, B(i32) },
    // u8, i8, Rune, bool, a (bool, bool) tuple, Point { X: i32; Y: bool } and an open type.
    let outer, inner, i32Type, u8Type, i8Type, runeType, boolType, pair, point, openType =
        TypeId.create 1,
        TypeId.create 2,
        TypeId.create 3,
        TypeId.create 4,
        TypeId.create 5,
        TypeId.create 6,
        TypeId.create 7,
        TypeId.create 8,
        TypeId.create 9,
        TypeId.create 10

    // An empty union (Never), a union reachable only through itself, and a union
    // whose one inhabited case has no payload.
    let emptyType, loopType, holderType =
        TypeId.create 11, TypeId.create 12, TypeId.create 13

    let wrap, other, a, b =
        CaseId.create 1, CaseId.create 2, CaseId.create 3, CaseId.create 4

    let first, second, x, y =
        FieldId.create 1, FieldId.create 2, FieldId.create 3, FieldId.create 4

    let space typeId =
        if typeId = outer then
            CaseSpace
                [ { CaseId = wrap
                    Name = "Wrap"
                    Payload = [ inner ] }
                  { CaseId = other
                    Name = "Other"
                    Payload = [] } ]
        elif typeId = inner then
            CaseSpace
                [ { CaseId = a; Name = "A"; Payload = [] }
                  { CaseId = b
                    Name = "B"
                    Payload = [ i32Type ] } ]
        elif typeId = i32Type then
            ScalarSpace(false, [ -2147483648I, 2147483647I ])
        elif typeId = u8Type then
            ScalarSpace(false, [ 0I, 255I ])
        elif typeId = i8Type then
            ScalarSpace(false, [ -128I, 127I ])
        elif typeId = runeType then
            ScalarSpace(true, [ 0I, 55295I; 57344I, 1114111I ])
        elif typeId = boolType then
            BooleanSpace
        elif typeId = pair then
            ProductSpace(
                "(bool, bool)",
                true,
                [ { FieldId = first
                    Name = "0"
                    Type = boolType }
                  { FieldId = second
                    Name = "1"
                    Type = boolType } ]
            )
        elif typeId = point then
            ProductSpace(
                "Point",
                false,
                [ { FieldId = x
                    Name = "X"
                    Type = i32Type }
                  { FieldId = y
                    Name = "Y"
                    Type = boolType } ]
            )
        elif typeId = emptyType then
            CaseSpace []
        elif typeId = loopType then
            CaseSpace
                [ { CaseId = CaseId.create 10
                    Name = "Again"
                    Payload = [ loopType ] } ]
        elif typeId = holderType then
            CaseSpace
                [ { CaseId = CaseId.create 11
                    Name = "Held"
                    Payload = [ emptyType ] }
                  { CaseId = CaseId.create 12
                    Name = "Vacant"
                    Payload = [] } ]
        else
            OpenSpace

    let missing subject rows =
        PatternCoverage.missing ignore space subject rows

    let reachable subject rows pattern =
        PatternCoverage.reachable ignore space subject rows pattern

    let wrapped pattern = CoverCase(wrap, [ pattern ])

    [<Fact>]
    member _.``nested cases are exhaustive and a dropped nested case is named``() =
        let complete =
            [ wrapped (CoverCase(a, []))
              wrapped (CoverCase(b, [ CoverAny ]))
              CoverCase(other, []) ]

        Assert.Equal(None, missing outer complete)
        Assert.Equal(Some ".Wrap(.B(_))", missing outer [ complete[0]; complete[2] ])
        Assert.Equal(Some ".Other", missing outer [ wrapped CoverAny ])
        Assert.Equal(Some "_", missing outer [])

    [<Fact>]
    member _.``an arm is unreachable only when earlier rows cover all its values``() =
        let rows = [ wrapped (CoverCase(a, [])); CoverCase(other, []) ]
        Assert.False(reachable outer rows (wrapped (CoverCase(a, []))))
        Assert.True(reachable outer rows (wrapped (CoverCase(b, [ CoverInterval(0I, 0I) ]))))
        Assert.False(reachable outer [ wrapped CoverAny ] (wrapped (CoverCase(b, [ CoverAny ]))))

        let full = rows @ [ wrapped (CoverCase(b, [ CoverAny ])) ]
        Assert.False(reachable outer full CoverAny)
        Assert.True(reachable outer rows CoverAny)

    [<Fact>]
    member _.``scalar witnesses are values or ranges of the column's own type``() =
        Assert.Equal(Some "128", missing u8Type [ CoverInterval(0I, 127I); CoverInterval(129I, 255I) ])
        Assert.Equal(Some "-128..=-1", missing i8Type [ CoverInterval(0I, 127I) ])
        Assert.Equal(None, missing i8Type [ CoverInterval(-128I, -1I); CoverInterval(0I, 127I) ])
        // Rune's domain skips the surrogate gap; printable ASCII renders as a literal.
        Assert.Equal(Some "'b'..='\\u{D7FF}'", missing runeType [ CoverInterval(0I, 97I) ])
        Assert.Equal(None, missing runeType [ CoverInterval(0I, 55295I); CoverInterval(57344I, 1114111I) ])

        Assert.Equal(
            Some "'\\u{10FFFF}'",
            missing runeType [ CoverInterval(0I, 55295I); CoverInterval(57344I, 1114110I) ]
        )
        // Overlap is allowed; the later arm is reachable while part of it is new.
        Assert.True(reachable u8Type [ CoverInterval(0I, 127I) ] (CoverInterval(100I, 200I)))
        Assert.False(reachable u8Type [ CoverInterval(0I, 127I); CoverInterval(128I, 255I) ] (CoverInterval(3I, 3I)))

    [<Fact>]
    member _.``tuples and products cover by combination``() =
        let tuple firstValue secondValue =
            CoverProduct [ first, firstValue; second, secondValue ]

        let rows =
            [ tuple (CoverBoolean true) CoverAny
              tuple (CoverBoolean false) (CoverBoolean true) ]

        Assert.Equal(Some "(false, false)", missing pair rows)
        Assert.Equal(None, missing pair (rows @ [ tuple (CoverBoolean false) (CoverBoolean false) ]))
        Assert.False(reachable pair rows (tuple (CoverBoolean true) (CoverBoolean false)))
        // An omitted product field is a wildcard.
        Assert.Equal(Some "Point { Y: false, .. }", missing point [ CoverProduct [ y, CoverBoolean true ] ])

        Assert.Equal(
            Some "Point { X: 0, Y: true }",
            missing
                point
                [ CoverProduct [ x, CoverInterval(-2147483648I, -1I) ]
                  CoverProduct [ x, CoverInterval(1I, 2147483647I) ]
                  CoverProduct [ y, CoverBoolean false ] ]
        )

    [<Fact>]
    member _.``zero rows are exhaustive exactly over an uninhabited type``() =
        Assert.Equal(None, missing emptyType [])
        Assert.Equal(None, missing loopType [])
        Assert.Equal(Some "_", missing holderType [])
        Assert.Equal(Some "_", missing u8Type [])
        Assert.Equal(Some "_", missing boolType [])
        Assert.Equal(Some "_", missing openType [])
        // A case whose payload is uninhabited needs no arm.
        Assert.Equal(None, missing holderType [ CoverCase(CaseId.create 12, []) ])

        Assert.False(
            reachable holderType [ CoverCase(CaseId.create 12, []) ] (CoverCase(CaseId.create 11, [ CoverAny ]))
        )

    [<Theory>]
    [<InlineData(true)>]
    [<InlineData(false)>]
    member _.``inhabitedness is decided once per type, negative answers included``(emptyLeaf: bool) =
        // Level k is `union Uk { A(Uk-1), B(Uk-1) }` over a leaf that is empty or has one
        // case: a search that re-decided negative answers under each assumption took
        // 2^k steps (forty levels here).
        let levels = 40
        let level k = TypeId.create (1000 + k)

        let chain typeId =
            let k = TypeId.value typeId - 1000

            if k = 0 then
                CaseSpace(
                    if emptyLeaf then
                        []
                    else
                        [ { CaseId = CaseId.create 999
                            Name = "Leaf"
                            Payload = [] } ]
                )
            else
                CaseSpace
                    [ { CaseId = CaseId.create (2 * k)
                        Name = "A"
                        Payload = [ level (k - 1) ] }
                      { CaseId = CaseId.create (2 * k + 1)
                        Name = "B"
                        Payload = [ level (k - 1) ] } ]

        // The budget stops an exponential search at once instead of letting it run.
        let mutable work = 0

        let charge () =
            work <- work + 1

            if work > 20000 then
                failwith "inhabitedness exceeded a linear work budget"

        let witness = PatternCoverage.missing charge chain (level levels) []
        Assert.Equal((if emptyLeaf then None else Some "_"), witness)

    [<Fact>]
    member _.``an open space is covered only by a wildcard``() =
        Assert.Equal(Some "_", missing openType [ CoverCase(a, []) ])
        Assert.Equal(None, missing openType [ CoverCase(a, []); CoverAny ])
        Assert.False(reachable openType [ CoverCase(a, []) ] (CoverCase(a, [])))
        Assert.True(reachable openType [ CoverCase(a, []) ] (CoverCase(b, [])))

    [<Fact>]
    member _.``a pattern of the wrong kind never adds coverage``() =
        Assert.Equal(Some ".Wrap(_)", missing outer [ CoverBoolean true; CoverCase(other, []) ])
        Assert.Equal(Some "0..=255", missing u8Type [ CoverCase(a, []) ])
        // A payload arity that disagrees with the case never matches it.
        Assert.Equal(Some ".A", missing inner [ CoverCase(a, [ CoverAny ]); CoverCase(b, [ CoverAny ]) ])

    [<Theory>]
    [<InlineData("union Inner { A, B(i32) } union Outer[E] { Wrap(E), Other } func G(value: Outer[Inner]): i32 { return match value { .Wrap(.A) => 1, .Other => 3, }; }",
                 "match is not exhaustive: missing .Wrap(.B(_))")>]
    [<InlineData("union InputError { Unavailable, Native(u32) } union LineError[E] { Reader(E), TooLong } func Read(): i32 fails LineError[InputError] { return 1; } func G(): i32 { return Read() catch { .Reader(.Unavailable) => 1, .TooLong => 2, }; }",
                 "match is not exhaustive: missing .Reader(.Native(_))")>]
    [<InlineData("func G(value: u8): i32 { return match value { 0..=9 => 1, 11..=255 => 2, }; }",
                 "match is not exhaustive: missing 10")>]
    [<InlineData("func G(value: Rune): i32 { return match value { '\\0'..='z' => 1, }; }",
                 "match is not exhaustive: missing '{'..='\\u{D7FF}'")>]
    [<InlineData("func G(first: bool, second: bool): i32 { return match (first, second) { (true, _) => 1, (false, true) => 2, }; }",
                 "match is not exhaustive: missing (false, false)")>]
    [<InlineData("struct Point { X: i32; Y: bool; } func G(point: Point): i32 { return match point { Point { Y: true, .. } => 1, }; }",
                 "match is not exhaustive: missing Point { Y: false, .. }")>]
    [<InlineData("flags enum Access: u8 { Read = 1, Write = 2 } func G(access: Access): i32 { return match access { .Read => 1, .Write => 2, }; }",
                 "match is not exhaustive: missing _")>]
    member _.``SEM065 names one uncovered pattern``(declarations: string, message: string) =
        match
            $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            Assert.Equal<(string * string) list>(
                [ "SEM065", message ],
                diagnostics |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Message)
            )
        | Ok _ -> Assert.Fail "expected SEM065"

    // Rewrites the arms of the match that `Probe` returns, then re-verifies the HIR.
    member private this.verifyForged source (rewrite: HirMatchArm list -> HirMatchArm list) =
        this.verifyForgedMatch false source (fun _ _ subject arms -> subject, rewrite arms)

    // Rewrites the subject and arms of the match that `Probe` returns, given the
    // builtins, then re-verifies the HIR.
    member private _.verifyForgedMatch
        kernel
        source
        (rewrite: BuiltinTypes -> HirBody -> HirExpression -> HirMatchArm list -> HirExpression * HirMatchArm list)
        =
        let bound =
            if kernel then
                Helpers.bindKernelFixture (Helpers.semanticContext ()) source |> Helpers.get
            else
                Helpers.bind source |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        hir |> Hir.verify builtins |> Helpers.get |> ignore
        let mutable rewritten = false

        let rec statement body item =
            match item with
            | HirReturn(local, ({ Kind = HirMatch(subject, subjectLocal, arms, resultLocal) } as value), range) ->
                rewritten <- true
                let subject, arms = rewrite builtins body subject arms

                HirReturn(
                    local,
                    { value with
                        Kind = HirMatch(subject, subjectLocal, arms, resultLocal) },
                    range
                )
            | HirBlock(items, range) -> HirBlock(List.map (statement body) items, range)
            | item -> item

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                if body.Name = "Probe" then
                    { body with
                        Statements = List.map (statement body) body.Statements }
                else
                    body)

        let result = { hir with Bodies = bodies } |> Hir.verify builtins
        Assert.True(rewritten, "the probe match was not found")
        result

    [<Fact; Trait("Category", "HIR")>]
    member this.``HIR085 re-proves scalar coverage through the coverage owner``() =
        let source =
            "module Main; func Probe(value: u8, flag: bool): i32 { return match value { 0..=127 => 1, 128..=255 => 2, }; } export func Main(): i32 { return Probe(3, true) + 41; }"

        let narrowed =
            this.verifyForged source (fun arms ->
                arms
                |> List.map (fun arm ->
                    match arm.Pattern with
                    | HirScalarPattern(typeId, lower, UnsignedPatternValue 255UL) ->
                        { arm with
                            Pattern = HirScalarPattern(typeId, lower, UnsignedPatternValue 254UL) }
                    | _ -> arm))

        match narrowed with
        | Error problem -> Assert.Contains("HIR085", string problem)
        | Ok _ -> Assert.Fail "a narrowed scalar arm must be refused"

        let unchanged = this.verifyForged source id
        Assert.True(Result.isOk unchanged, sprintf "%A" unchanged)

    [<Fact; Trait("Category", "HIR")>]
    member this.``HIR085 does not count a conditioned arm``() =
        let source =
            "module Main; func Probe(value: u8, flag: bool): i32 { return match value { 0..=127 if flag => 1, 0..=127 => 3, 128..=255 => 2, }; } export func Main(): i32 { return Probe(3, true) + 41; }"

        let dropped =
            this.verifyForged source (fun arms ->
                match arms with
                | guarded :: _ :: rest -> guarded :: rest
                | arms -> arms)

        match dropped with
        | Error problem -> Assert.Contains("HIR085", string problem)
        | Ok _ -> Assert.Fail "a conditioned arm must not cover"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("boolean")>]
    [<InlineData("case")>]
    [<InlineData("inverted")>]
    member this.``HIR085 never counts a forged pattern of the wrong kind or order``(mutation: string) =
        let source =
            "module Main; func Probe(value: u8, flag: bool): i32 { return match value { 0..=127 => 1, 128..=255 => 2, }; } export func Main(): i32 { return Probe(3, true) + 41; }"

        let forged =
            this.verifyForged source (fun arms ->
                arms
                |> List.map (fun arm ->
                    match arm.Pattern with
                    | HirScalarPattern(typeId, _, UnsignedPatternValue 255UL) ->
                        let pattern =
                            match mutation with
                            | "boolean" -> HirBooleanPattern true
                            | "case" -> HirCasePattern(typeId, CaseId.create 1, [])
                            | _ -> HirScalarPattern(typeId, UnsignedPatternValue 255UL, UnsignedPatternValue 128UL)

                        { arm with Pattern = pattern }
                    | _ -> arm))

        // HIR085 runs before pattern admission, so the coverage re-proof itself refuses
        // the forged arm; a mapping that let the forged kind cover would reach HIR014.
        match forged with
        | Error problem -> Assert.Contains("HIR085", string problem)
        | Ok _ -> Assert.Fail $"a forged {mutation} arm must not cover the u8 domain"

    [<Fact; Trait("Category", "HIR")>]
    member this.``HIR085 re-proves the Rune domain around the surrogate gap``() =
        let source =
            "module Main; func Probe(value: Rune): i32 { return match value { '\\0'..='\\u{D7FF}' => 1, '\\u{E000}'..='\\u{10FFFF}' => 2, }; } export func Main(): i32 { return Probe('a') + 41; }"

        Assert.True(Result.isOk (this.verifyForged source id))

        let narrowed =
            this.verifyForged source (fun arms ->
                arms
                |> List.map (fun arm ->
                    match arm.Pattern with
                    | HirScalarPattern(typeId, UnsignedPatternValue 0xE000UL, upper) ->
                        { arm with
                            Pattern = HirScalarPattern(typeId, UnsignedPatternValue 0xE001UL, upper) }
                    | _ -> arm))

        match narrowed with
        | Error problem -> Assert.Contains("HIR085", string problem)
        | Ok _ -> Assert.Fail "a forged Rune arm that leaves U+E000 uncovered must be refused"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("u8")>]
    [<InlineData("bool")>]
    [<InlineData("union")>]
    [<InlineData("pretender")>]
    member this.``a match without arms is admitted only over an uninhabited subject``(subjectKind: string) =
        // Probe returns a Never call converted to i32: a match with no arms over it.
        // Bound as Std.Kernel so its empty `Never` is the authenticated Never.
        let source =
            "module Main; export union Never { } union Maybe { None, Some(i32) } union Pretender { Only } func Stop(): Never { panic; } func Probe(maybe: Maybe, pretender: Pretender): i32 { return Stop(); } export func Main(): i32 { return 42; }"

        Assert.True(Result.isOk (this.verifyForgedMatch true source (fun _ _ subject arms -> subject, arms)))

        let forged =
            this.verifyForgedMatch true source (fun builtins body subject arms ->
                Assert.Empty arms

                let replacement =
                    match subjectKind with
                    | "u8" ->
                        { subject with
                            Kind = HirUnsignedConstant 3UL
                            Type = builtins.U8 }
                    | "bool" ->
                        { subject with
                            Kind = HirBooleanConstant true
                            Type = builtins.Bool }
                    | _ ->
                        // An inhabited union parameter in place of the Never value.
                        let parameter = body.Parameters[if subjectKind = "union" then 0 else 1]

                        { subject with
                            Kind = HirLocal parameter.LocalId
                            Type = parameter.Type }

                replacement, arms)

        let expected = if subjectKind = "u8" then "HIR085" else "HIR086"

        match forged with
        | Error problem -> Assert.Contains(expected, string problem)
        | Ok _ -> Assert.Fail $"a match without arms over a {subjectKind} subject must be refused"

    [<Fact>]
    member _.``arm diagnostics keep source order when arms bind out of order``() =
        // The catch arm is invisible to discovery, so it binds first and anchors the
        // literal arm at usize; its SEM062 must still follow the literal arm's SEM016.
        let source =
            "module Main; enum Mode { A, B } enum Problem { Bad } func Check(value: usize): usize fails Problem { return value; } func Probe(mode: Mode, count: usize): usize { let value = match mode { .A => -1, .B => Check(count) catch { _ => 1, _ => 2, }, }; return value; } export func Main(): i32 { return 42; }"

        match source |> Helpers.parse |> Binding.bindModule (Helpers.semanticContext ()) with
        | Error diagnostics -> Assert.Equal<string list>([ "SEM016"; "SEM062" ], diagnostics |> List.map _.Id)
        | Ok _ -> Assert.Fail "expected SEM016 and SEM062"

[<Trait("Slice", "native"); Trait("Category", "PatternCoverage")>]
type PatternCoverageNativeTests() =
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``nested coverage and the literal join survive a source-deleted import``() =
        let source =
            "module Main; import Nest.{Inner,Outer,Classify,Fields}; export func Main(): i32 { return Classify(Outer[Inner].Wrap(Inner.B(30)), true) + Classify(Outer[Inner].Other, 1) + 9; }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "nest")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "nest.buk")

        File.WriteAllText(
            librarySource,
            "module Nest; export union Inner { A, B(i32) } export union Outer[E] { Wrap(E), Other } export func Classify[T](value: Outer[Inner], witness: T): i32 { return match value { .Wrap(.A) => 1, .Wrap(.B(amount)) => amount, .Other => 3, }; } export func Fields[T](value: Outer[T], delimiters: usize): usize { let fields = match value { .Other => 0, .Wrap(_) => delimiters + 1, }; return fields; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"pattern-coverage-nest\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "nest = { path = \"nest\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists librarySource)

        let consumer =
            "module Main; import Nest.{Inner,Outer,Classify,Fields}; export func Main(): i32 { if Fields(Outer[bool].Wrap(true), 8) != 9 { return 1; } if Fields(Outer[bool].Other, 8) != 0 { return 2; } if Classify(Outer[Inner].Wrap(Inner.A), 0) != 1 { return 3; } return Classify(Outer[Inner].Wrap(Inner.B(30)), true) + Classify(Outer[Inner].Other, 1) + 9; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "pattern-coverage-nest" |> Helpers.get,
                  Path.Combine(output, "pattern-coverage-nest.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(output, "sf"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Never arms and catch discovery survive a source-deleted import``() =
        let source =
            "module Main; import Bottom.{Outer,Depth,Listed}; export func Main(): i32 { if Depth(Outer[bool].Wrap(true), 40) != 40 { return 1; } if Listed(true, 0) != 7 { return 2; } return 42; }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "bottom")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "bottom.buk")

        File.WriteAllText(
            librarySource,
            "module Bottom; import Std.Kernel.{Never}; enum Problem { Bad } export union Outer[E] { Wrap(E), Other } func Stop(): Never { panic; } func Check(value: u32): u32 fails Problem { if value == 0 { fail Problem.Bad; } return value; } export func Depth[T](value: Outer[T], delimiters: usize): usize { let fields = match value { .Other => Stop(), .Wrap(_) => delimiters, }; return fields; } export func Listed[T](witness: T, value: u32): u32 { let items = [Check(value) catch { _ => 3, }, 4]; return items[0] + items[1]; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"pattern-coverage-bottom\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "bottom = { path = \"bottom\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let consumer =
            "module Main; import Bottom.{Outer,Depth,Listed}; export func Main(): i32 { if Depth(Outer[i32].Wrap(1), 9) != 9 { return 1; } if Listed(0, 5) != 9 { return 2; } if Listed(false, 0) != 7 { return 3; } return 42; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "pattern-coverage-bottom" |> Helpers.get,
                  Path.Combine(output, "pattern-coverage-bottom.bki"),
                  true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), false ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(output, "sf"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Never conversions and diverging catches survive a source-deleted import``() =
        let source =
            "module Main; import Bottom.{Hidden,Kept,Converted,Returned,Ends,Deep}; export func Main(): i32 { if Deep(false, 1) != 10 { return 5; } return Hidden(false, 1) + Kept(false, 1) + Converted(false, true) + Returned(false, 0) + Ends(true, 0); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "bottom")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "bottom.buk")

        // Hidden converts a Never call into a library-local opaque type over Never and
        // matches it with no arms, so the consumer re-proves that opaque type
        // uninhabited from the capsule; Kept and Converted catch into a MustDrop Cell
        // with a panic arm and a Never arm; Returned and Ends return and end with a
        // Never call; Deep reaches Void through a struct field (no arms) and through an
        // Option payload (the uninhabited case needs no arm).
        File.WriteAllText(
            librarySource,
            "module Bottom; import Std.Kernel.{Never, Option}; union Problem { Bad } opaque Void: Never; struct Holder { Inner: Void; } func Nested[T](value: Holder, witness: T): i32 { return match value {}; } func Optional[T](value: Option[Void], witness: T): i32 { return match value { .None => 10, }; } export func Deep[T](flag: bool, witness: T): i32 { if flag { return Nested(Holder { Inner: Stop() }, witness); } return Optional(Option[Void].None, witness); } @must_drop export struct Cell { Value: i32; @cleanup func Close(take self) { return; } } func Stop(): Never { panic; } func Make(flag: bool): Cell fails Problem { if flag { fail Problem.Bad; } return Cell { Value: 10 }; } func Absurd[T](value: Void, witness: T): i32 { return match value {}; } export func Hidden[T](flag: bool, witness: T): i32 { if flag { return Absurd(Stop(), witness); } return 10; } export func Kept[T](flag: bool, witness: T): i32 { use cell = Make(flag) catch { _ => panic, }; return cell.Value; } export func Converted[T](flag: bool, witness: T): i32 { use cell = Make(flag) catch { _ => Stop(), }; return cell.Value; } export func Returned[T](flag: bool, witness: T): i32 { if flag { return Stop(); } return 0; } export func Ends[T](flag: bool, witness: T): i32 { if flag { return 12; } Stop(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"pattern-coverage-never\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "bottom = { path = \"bottom\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let consumer =
            "module Main; import Bottom.{Hidden,Kept,Converted,Returned,Ends,Deep}; export func Main(): i32 { if Deep(false, true) != 10 { return 5; } if Hidden(false, 'a') != 10 { return 1; } if Kept(false, 'b') != 10 { return 2; } return Hidden(false, true) + Kept(false, 2) + Converted(false, 3) + Returned(false, false) + Ends(true, 4); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "pattern-coverage-never" |> Helpers.get,
                  Path.Combine(output, "pattern-coverage-never.bki"),
                  true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), false ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(output, "sf"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``opaque coverage rows follow members and tuples across modules in a source-deleted import``() =
        let source =
            "module Main; import Lib.{Mem}; export func Main(): i32 { return Mem(false, true) + 40; }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "lib")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let voidsSource = Path.Combine(library, "src", "voids.buk")
        let librarySource = Path.Combine(library, "src", "lib.buk")

        // The opaque types and the generic type live in module Lib.Voids; the exported
        // generic in module Lib calls members of an application of that type, whose
        // matches (with arms, and with no arms) reach the Lib.Voids opaque types, and a
        // zero-arm match over a tuple that holds one. Each capsule's access row names the
        // declaring module Lib.Voids, which the verifier and the consumer re-derive.
        File.WriteAllText(
            voidsSource,
            "module Lib.Voids; import Std.Kernel.{Option, Never}; internal opaque Token: i32; internal opaque Void: Never; internal func MakeToken(): Token { return Token { Value: 5 }; } internal func Stop(): Never { panic; } internal struct Crate[T] { V: T; func Probe[U](self, t: Option[Token], u: U): i32 { return match t { .None => 1, .Some(_) => 2, }; } func Absurd[U](self, v: Void, u: U): i32 { return match v {}; } } internal func Tup[T](value: (Void, i32), witness: T): i32 { return match value {}; }"
        )

        File.WriteAllText(
            librarySource,
            "module Lib; import Std.Kernel.{Option}; import Lib.Voids.{Token, MakeToken, Crate, Stop, Tup}; export func Mem[T](flag: bool, witness: T): i32 { let crate = Crate[i32] { V: 1 }; if flag { return crate.Absurd(Stop(), witness); } if flag { return Tup((Stop(), 1), witness); } return crate.Probe(Option[Token].Some(MakeToken()), witness); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"pattern-coverage-modules\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "lib = { path = \"lib\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete voidsSource
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        for kernelSource in Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel")) do
            File.Delete kernelSource

        let consumer =
            "module Main; import Lib.{Mem}; export func Main(): i32 { if Mem(false, 'a') != 2 { return 1; } return Mem(false, 7) + 40; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "pattern-coverage-modules" |> Helpers.get,
                  Path.Combine(output, "pattern-coverage-modules.bki"),
                  true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), false ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer artifact compiled.Artifact.ObjectBytes [] (Path.Combine(output, "sf"))

        Assert.Equal(42, Helpers.run executable)
