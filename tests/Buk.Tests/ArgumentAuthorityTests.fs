// What this file is:
// Tests of the one argument-authority rule (ArgumentAuthority, SEM125) and its callers.
// What it does:
// Checks the rule table (every pair of authorities, the transient and created flags,
// `x.Grow(Len(x))`), that a write token passed to two Look parameters is rejected in an
// imported executable capsule body, that HIR027 (capsule HIR) and MIR agree on lent
// facts, and that a source SEM125 comes from MIR and never from HIR027.
// Why and how:
// SEM125 has one definition below HIR and MIR (BORROW-OWNERS-002). Capsule bodies are
// not produced by this package's binder, so the rule must hold in MIR for capsule
// instances and in HIR027 on capsule HIR, where a violation fails closed.
namespace Buk.Tests

open System.IO
open Xunit
open Buk.Base
open Buk.Compiler
open Buk.Semantics

[<Trait("Slice", "borrow")>]
type ArgumentAuthorityTests() =
    let fact place authority created transient argument : ArgumentAuthorityFact<string> =
        { Place = place
          Authority = authority
          Created = created
          Carried = false
          Transient = transient
          Argument = argument }

    let lent place authority argument =
        fact place authority false false argument

    let conflict facts =
        ArgumentAuthority.firstConflict (fun (left: string) right -> left = right) facts

    let buildDiagnostics root =
        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) -> diagnostics |> List.map _.Id
        | Ok _ -> []
        | result -> failwithf "expected user diagnostics or success, got %A" result

    static member Authorities =
        [ ExclusiveAuthority; SharedAuthority; SharedCopyReadAuthority; MovedAuthority ]

    // Rule 1 over lent facts: an earlier Exclusive meets all but a Copy read, an earlier
    // Moved meets everything, a later Exclusive or Moved meets all but an earlier Copy read.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``the reservation rule covers every pair of lent authorities``() =
        let writes authority =
            authority = ExclusiveAuthority || authority = MovedAuthority

        for earlier in ArgumentAuthorityTests.Authorities do
            for later in ArgumentAuthorityTests.Authorities do
                let expected =
                    (earlier = ExclusiveAuthority && later <> SharedCopyReadAuthority)
                    || earlier = MovedAuthority
                    || (writes later && earlier <> SharedCopyReadAuthority)

                Assert.True(
                    (expected = (conflict [ lent "x" earlier 0; lent "x" later 1 ]).IsSome),
                    $"{earlier} then {later}"
                )

                // Disjoint places never conflict.
                Assert.True((conflict [ lent "x" earlier 0; lent "y" later 1 ]).IsNone)

    // Rule 2 (BA2): a created or carried borrow meets any overlapping fact when either
    // writes, including a Copy read.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a created borrow conflicts whenever either fact writes``() =
        for earlier in ArgumentAuthorityTests.Authorities do
            for later in ArgumentAuthorityTests.Authorities do
                // An earlier Copy read took its copy before the later borrow existed.
                let writes =
                    earlier <> SharedCopyReadAuthority
                    && [ earlier; later ]
                       |> List.exists (fun authority -> authority = ExclusiveAuthority || authority = MovedAuthority)

                Assert.True(
                    (writes = (conflict [ fact "x" earlier true false 0; lent "x" later 1 ]).IsSome),
                    $"created {earlier} then {later}"
                )

        // A carried exclusive loan beside a Copy Take (a Copy read) is rejected; a carried
        // shared one is admitted.
        Assert.True((conflict [ fact "a" ExclusiveAuthority true false 0; lent "a" SharedCopyReadAuthority 1 ]).IsSome)

        Assert.True((conflict [ fact "a" SharedAuthority true false 0; lent "a" SharedCopyReadAuthority 1 ]).IsNone)

    // A nested pass is checked against earlier kept facts only, meets an earlier
    // reservation only when it writes itself, and is not kept for later arguments.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``transient facts follow the two-phase reservation``() =
        // x.Grow(Len(x)): a nested shared read during the receiver's Change.
        Assert.True((conflict [ lent "x" ExclusiveAuthority 0; fact "x" SharedAuthority false true 1 ]).IsNone)

        // A nested Change or retiring Take during the reservation conflicts.
        Assert.True((conflict [ lent "x" ExclusiveAuthority 0; fact "x" ExclusiveAuthority false true 1 ]).IsSome)

        Assert.True((conflict [ lent "x" SharedAuthority 0; fact "x" MovedAuthority false true 1 ]).IsSome)

        // A nested read after a move conflicts.
        Assert.True((conflict [ lent "x" MovedAuthority 0; fact "x" SharedCopyReadAuthority false true 1 ]).IsSome)

        // f(g(change x), x): the nested Change ended before the later argument lends x.
        Assert.True((conflict [ fact "x" ExclusiveAuthority false true 0; lent "x" SharedAuthority 1 ]).IsNone)

        // The pair names the earlier fact and the later one, in evaluation order.
        match
            conflict
                [ lent "y" SharedAuthority 0
                  lent "x" SharedAuthority 1
                  lent "x" ExclusiveAuthority 2 ]
        with
        | Some(earlier, later) ->
            Assert.Equal(1, earlier.Argument)
            Assert.Equal(2, later.Argument)
        | None -> failwith "the later Change of x was admitted"

    // A generic library body passes one value to two Look parameters. With T :=
    // MutableSpan[u8] the consumer's instance lends the token exclusively twice (OD2b):
    // MIR's rule checks the materialized capsule instance and reports SEM125.
    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``a capsule body passing one write token to two Look parameters is rejected``() =
        let consumer body =
            $"module Main; import Token.Api.{{Forward}}; export func Main(): i32 {{ var a: [u8; 4] = [0; 4]; {body} }}"

        let package body =
            let root = Helpers.tempKernelSourcePackage (consumer body)
            let library = Path.Combine(root, "token")
            Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "src", "api.buk"),
                "module Token.Api; export func Twice[T](first: T, second: T): i32 { return 42; } export func Forward[T](w: T): i32 { return Twice[T](w, w); }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"tokenapi\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
            )

            File.AppendAllText(Path.Combine(root, "buk.toml"), "token = { path = \"token\" }\n")

            Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

            root

        Assert.Equal<string list>(
            [ "SEM125" ],
            buildDiagnostics (package "let w = a.AsMutableSpan(); return Forward[MutableSpan[u8]](w);")
        )

        // Control: a shared span passed twice is admitted.
        Assert.Equal<string list>([], buildDiagnostics (package "let s = a.AsSpan(); return Forward[Span[u8]](s);"))

    // With the binder's check deleted, a source SEM125 is MIR's located diagnostic; HIR027
    // does not run on source HIR, so no infrastructure failure pre-empts it.
    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; struct P { X: u8; } func Both(first: MutableSpan[P], second: MutableSpan[P]): i32 { return 42; } export func Main(): i32 { var values: [P; 2] = [P { X: 0 }; 2]; let w = values.AsMutableSpan(); return Both(w, w); }")>]
    [<InlineData("module Main; struct Pair { Left: i32; Right: i32; } func ChangeBoth(change left: i32, change right: i32): i32 { return 42; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; return ChangeBoth(change pair.Left, change pair.Left); }")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { Value: i32; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Pair(reader: erased Reader, change other: File): i32 { return reader.Read(); } export func Main(): i32 { var first = File { Value: 42 }; return Pair(first, change first); }")>]
    [<InlineData("module Main; func Swap(change left: i32, change right: i32): i32 { return 42; } func Run(i: usize, j: usize): i32 { var values: [i32; 4] = [0; 4]; return Swap(change values[i], change values[j]); } export func Main(): i32 { return Run(1, 2); }")>]
    member _.``a source SEM125 comes from MIR and not from HIR027``(source: string) =
        let root = Helpers.tempSourcePackage source

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM125" ], diagnostics |> List.map _.Id |> List.distinct)
            Assert.All(diagnostics, fun diagnostic -> Assert.Equal("borrow", diagnostic.Stage))
        | result -> failwithf "expected MIR's SEM125, got %A" result

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Change of a MutView referent does not require descriptor mutation``() =
        let referent =
            "module Main; struct P { X: u8; } func Inc(change x: u8) { x = 7; } func F(mv: MutView[P]) { Inc(change mv.X); } export func Main(): i32 { return 42; }"

        Assert.Empty(buildDiagnostics (Helpers.tempKernelSourcePackage referent))

        let descriptor =
            "module Main; struct P { X: u8; } func Update(change mv: MutView[P]) { } func F(mv: MutView[P]) { Update(change mv); } export func Main(): i32 { return 42; }"

        Assert.Equal<string list>([ "SEM122" ], buildDiagnostics (Helpers.tempKernelSourcePackage descriptor))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a nested shared View still blocks Change through MutView``() =
        let source =
            "module Main; struct P { X: u8; } struct Nested { Slot: View[P]; } func Inc(change x: u8) { x = 7; } func F(mv: MutView[Nested]) { Inc(change mv.Slot.X); } export func Main(): i32 { return 42; }"

        Assert.NotEmpty(buildDiagnostics (Helpers.tempKernelSourcePackage source))

    // BA4 adapter agreement on identical inputs: the same bodies, checked as imported
    // capsule HIR by HIR027 and lowered to MIR, give the same verdict when their conflict
    // needs only lent facts.
    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("struct P { X: u8; } func Both(first: MutableSpan[P], second: MutableSpan[P]): i32 { return 42; } export func Main(): i32 { var values: [P; 2] = [P { X: 0 }; 2]; let w = values.AsMutableSpan(); return Both(w, w); }",
                 false)>]
    [<InlineData("struct Pair { Left: i32; Right: i32; } func Observe(change left: Pair, right: i32): i32 { return right; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; return Observe(change pair, pair.Right); }",
                 true)>]
    [<InlineData("struct Pair { Left: i32; Right: i32; } func ChangeBoth(change left: Pair, change right: i32): i32 { return 42; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; return ChangeBoth(change pair, change pair.Right); }",
                 false)>]
    [<InlineData("struct Pair { Left: i32; Right: i32; } func ChangeBoth(change left: i32, change right: i32): i32 { return 42; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; return ChangeBoth(change pair.Left, change pair.Right); }",
                 true)>]
    [<InlineData("func Swap(change left: i32, change right: i32): i32 { return 42; } func Run(i: usize, j: usize): i32 { var values: [i32; 4] = [0; 4]; return Swap(change values[i], change values[j]); } export func Main(): i32 { return Run(1, 2); }",
                 false)>]
    member _.``HIR027 and MIR agree on lent argument facts``(declarations: string, admitted: bool) =
        let source = "module Main; " + declarations
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let asCapsule =
            { program with
                ImportedFunctionTemplateBodyIds = program.Bodies |> List.map _.FunctionId |> Set.ofList }

        let hirAdmitted =
            match Hir.verify builtins asCapsule with
            | Ok _ -> true
            | Error problem ->
                Assert.Equal("HIR027 conflicting call authority", problem)
                false

        let root = Helpers.tempSourcePackage source

        let mirAdmitted =
            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
            | Ok _ -> true
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Equal<string list>([ "SEM125" ], diagnostics |> List.map _.Id |> List.distinct)
                false
            | result -> failwithf "MIR failed outside the argument rule: %A" result

        Assert.Equal(admitted, hirAdmitted)
        Assert.Equal(admitted, mirAdmitted)
