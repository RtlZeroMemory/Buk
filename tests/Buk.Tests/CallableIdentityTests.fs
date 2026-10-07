// What this file is:
// Order-independence tests for callable-type identity (CALLABLE-IDENTITY-EL1-001, decision K4).
// What it does:
// Builds a library whose nominals form a cycle through a callable field, in both declaration
// orders and as one or two modules, then compares the projected (.bki) type keys of the
// implied and the explicitly annotated callable spellings within and across the orders.
// Why and how:
// A callable type is keyed by its completed EL1 reading. A contract interned while a nominal it
// names is still being completed is provisional and reconciled at the outermost completion, so
// no declaration order may split one reading into two identities or raise a cycle (SEM325).
namespace Buk.Tests

open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module internal CallableIdentityCases =
    let consumer moduleName =
        $"module Main; import {moduleName}.{{A}}; export func Main(): i32 {{ return 42; }}"

    // Writes the library members beside a consumer, builds it and returns the library bundle's
    // struct declarations by name.
    let structs (members: (string * string) list) (consumerModule: string) =
        let root = Helpers.tempSourcePackage (consumer consumerModule)
        let directory = Path.Combine(root, "Shapes")
        Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        for file, source in members do
            File.WriteAllText(Path.Combine(directory, "src", file), source)

        File.WriteAllText(
            Path.Combine(directory, "buk.toml"),
            "[package]\nname = \"Shapes\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nshapes = { path = \"Shapes\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let bundle =
            Projection.openBundle (Path.Combine(output, "Shapes.bki"))
            |> Result.bind (
                Projection.authenticate
                    CompilationHost.localProjectionTrust
                    (StableKey.create "Shapes" |> Helpers.get)
                    CompilationHost.projectionCohort
            )
            |> Result.bind Projection.verify
            |> Helpers.get

        Projection.declarations bundle
        |> List.choose (fun declaration ->
            match declaration.Shape with
            | TypeDeclaration shape -> Some(declaration.Name, shape)
            | _ -> None)
        |> Map.ofList

    let fieldKey (types: Map<string, TypeDeclarationContract>) owner field =
        types[owner].Fields
        |> List.find (fun (value: FieldContract) -> value.Name = field)
        |> _.TypeKey

    let a =
        "export struct A { Cb: func(b: B): Span[u8]; Stated: func(b: B): Span[u8] [relation result = .SharedFrom(self, b)]; }"

    let aliased =
        "export type Implied = func(b: B): Span[u8]; export type Explicit = func(b: B): Span[u8] [relation result = .SharedFrom(self, b)]; export struct A { Cb: Implied; Stated: Explicit; }"

    let byValue = "export struct B { Bytes: [u8; 4]; Owner: A; }"
    let boxed = "export struct B { Bytes: [u8; 4]; Next: Box[A]; }"

    // One module in both declaration orders, and two modules (A in Shapes.First, B in
    // Shapes.Second) with their files in both orders; in every layout the implied and the
    // stated keys agree, and each layout's keys agree across its orders.
    let assertOneIdentity first second =
        let single order =
            structs [ "shapes.buk", "module Shapes; " + String.concat " " order ] "Shapes"

        let forward = single [ first; second ]
        let backward = single [ second; first ]

        let twoModules firstFile secondFile =
            structs
                [ firstFile, "module Shapes.First; import Shapes.Second.{B}; " + first
                  secondFile, "module Shapes.Second; import Shapes.First.{A}; " + second ]
                "Shapes.First"

        let aFirst = twoModules "a.buk" "b.buk"
        let aSecond = twoModules "b.buk" "a.buk"

        for types in [ forward; backward; aFirst; aSecond ] do
            Assert.Equal(fieldKey types "A" "Cb", fieldKey types "A" "Stated")

        Assert.Equal(fieldKey forward "A" "Cb", fieldKey backward "A" "Cb")
        Assert.Equal(fieldKey aFirst "A" "Cb", fieldKey aSecond "A" "Cb")
        Assert.Equal(fieldKey forward "B" "Bytes", fieldKey backward "B" "Bytes")

[<Trait("Slice", "projection")>]
[<Trait("Category", "CallableIdentity")>]
type CallableIdentityTests() =
    [<Fact>]
    member _.``a callable over a by-value cycle has one identity in every declaration order``() =
        CallableIdentityCases.assertOneIdentity CallableIdentityCases.a CallableIdentityCases.byValue

    [<Fact>]
    member _.``an implied and explicit alias pair over a cycle has one identity in every order``() =
        CallableIdentityCases.assertOneIdentity CallableIdentityCases.aliased CallableIdentityCases.byValue

    [<Fact>]
    member _.``a callable over a cycle through Box has one identity in every declaration order``() =
        CallableIdentityCases.assertOneIdentity CallableIdentityCases.a CallableIdentityCases.boxed

    // The generic field's contract has no reading until substitution; in the application
    // Holder[Span[u8]] it is the explicitly annotated concrete spelling's type, as an array
    // element (an invariant position), from source and from the published bundle alone.
    [<Fact>]
    member _.``a substituted generic callable is the concrete spelling from source and source-free``() =
        let library =
            CapsuleChains.library
                "GenericShapes"
                []
                "module GenericShapes; export struct Holder[T] { F: func(x: T, s: Span[u8]): Span[u8]; } export func Count[T](holder: Holder[T], x: T, s: Span[u8]): usize { let f = holder.F; return f(x, s).Count(); }"

        let consumer =
            "module Main; import GenericShapes.{Count, Holder}; type Concrete = func(x: Span[u8], s: Span[u8]): Span[u8] [relation result = .SharedFrom(self, x, s)]; func Second(x: Span[u8], s: Span[u8]): Span[u8] { return s; } export func Main(): i32 { let bytes: [u8; 4] = [1; 4]; let holder = Holder[Span[u8]] { F: Second }; let fields = [holder.F]; let values: [Concrete; 1] = fields; return i32.Truncate(Count[Span[u8]](holder, bytes.AsSpan(), bytes.AsSpan())) + 38; }"

        CapsuleChains.assertBothPaths [ library ] consumer [ "GenericShapes" ] [ "GenericShapes", true ]
        |> ignore
