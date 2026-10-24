// What this file is:
// Projection/.bki authenticity tests. `ProjectionFormatTests` is one xUnit collection in that domain.
// What it does:
// Emits, authenticates, forges and consumes source-free capsules.
// Why and how:
// Shared ephemeral keys are immutable after creation; each test writes Guid-named files. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Buffers.Binary
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Backend.Llvm
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "projection")>]
type ProjectionFormatTests() =
    // projection-22 (CO-R96): each projected function states whether its source states the result
    // relations, so a source-free caller reads a stated contract exactly (BorrowIssue.accessIssueKind).
    // The bit round-trips, and a function row without it is a malformed declaration (BKI113).
    [<Fact; Trait("Category", "Projection")>]
    member _.``function rows carry the stated relation bit and a row without it is refused``() =
        let context = SemanticContext.create ()

        let source =
            "module Aggregate.Api; export func Stated(s: Span[i32]): Span[i32] [borrows(result, s), backed_by(result, s)] { return s; } export func Inferred(s: Span[i32]): Span[i32] { return s; }"

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
            |> ProjectionFixture.get

        let input =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let stated name =
            input.Declarations
            |> List.pick (fun declaration ->
                match declaration.Shape with
                | FunctionDeclaration function' when declaration.Name = name -> Some function'.StatedRelations
                | _ -> None)

        Assert.True(stated "Stated")
        Assert.False(stated "Inferred")

        let encoded = ProjectionCodec.encodeDeclarations input.Declarations

        match ProjectionCodec.decodeDeclarations encoded with
        | Ok decoded ->
            Assert.Equal<DeclarationContract list>(
                input.Declarations |> List.sortBy _.DeclarationKey,
                decoded |> List.sortBy _.DeclarationKey
            )
        | Error problem -> failwithf "expected the declarations to round-trip, got %A" problem

        // The same rows with the last field of every function shape removed (a projection-21 row).
        let withoutBit =
            (Encoding.UTF8.GetString encoded).TrimEnd('\n').Split('\n')
            |> Array.map (fun row ->
                row.Split('\t')
                |> Array.map (fun field ->
                    match ProjectionCodec.decodeText field with
                    | Ok text when text.StartsWith "f|" ->
                        ProjectionCodec.encodeText (text.Substring(0, text.LastIndexOf '|'))
                    | _ -> field)
                |> String.concat "\t")

        let rows = (String.concat "\n" withoutBit) + "\n"
        Assert.NotEqual<string>(Encoding.UTF8.GetString encoded, rows)

        match ProjectionCodec.decodeDeclarations (Encoding.UTF8.GetBytes rows) with
        | Error(Malformed message) -> Assert.StartsWith("BKI113", message)
        | other -> failwithf "expected a function row without the stated relation bit to be refused, got %A" other

    [<Fact; Trait("Category", "Projection")>]
    member _.``value if and equivalent match publish identical contracts``() =
        ProjectionFixture.withBundle (fun _ path ->
            let write body =
                let context = Helpers.semanticContext ()

                let bound =
                    Helpers.parse
                        $"module Choice; export func Select[T](value: T, flag: bool): T requires T: Copy {{ return {body}; }}"
                    |> Binding.bindModule context
                    |> Helpers.get

                let input =
                    Service.projectPackageInterface
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        (Helpers.builtins context)
                        bound
                        []
                        None
                        None
                    |> Helpers.get

                Projection.emit ProjectionFixture.trust path input |> Helpers.get |> ignore

                let bundle =
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify
                    |> Helpers.get

                input, Projection.publicContract bundle

            let before, beforeHash = write "if flag { value } else { value }"
            let after, afterHash = write "match flag { true => value, false => value, }"
            Assert.Equal(beforeHash, afterHash)

            let signature (input: ProjectionInput) =
                input.Declarations
                |> List.find (fun declaration -> declaration.Name = "Select")
                |> fun declaration -> declaration.Shape, declaration.Relations

            Assert.Equal(signature before, signature after))

    [<Theory;
      InlineData("exported");
      InlineData("private-used");
      InlineData("private-unused");
      Trait("Category", "Projection")>]
    member _.``text constant edits obey OC10 contract and capsule identity``(scenario: string) =
        ProjectionFixture.withBundle (fun _ path ->
            let write literal =
                let context = Helpers.semanticContext ()
                let visibility = if scenario = "exported" then "export " else ""
                let returned = if scenario = "private-unused" then "\"fixed\"" else "Text"

                let source =
                    $"module Texts; {visibility}const Text: StringView = \"{literal}\"; export func Answer[T](marker: T): StringView {{ marker; return {returned}; }}"

                let bound = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

                let input =
                    Service.projectPackageInterface
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        (Helpers.builtins context)
                        bound
                        []
                        None
                        None
                    |> Helpers.get

                Projection.emit ProjectionFixture.trust path input |> Helpers.get |> ignore

                let bundle =
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify
                    |> Helpers.get

                let declaration =
                    Projection.declarations bundle |> List.find (fun row -> row.Name = "Answer")

                let capsule =
                    Projection.loadGeneric declaration.GenericCapsule.Value ProjectionFixture.cohort bundle
                    |> Helpers.get
                    |> Projection.capsuleFacts

                bundle, capsule

            let before, beforeCapsule = write "first"
            let after, afterCapsule = write "second"
            Assert.Equal((scenario = "exported"), Projection.publicContract before <> Projection.publicContract after)
            Assert.Equal((scenario <> "private-unused"), beforeCapsule.Hash <> afterCapsule.Hash)
            Assert.Equal((scenario <> "private-unused"), beforeCapsule.BodyKey <> afterCapsule.BodyKey))


    [<Fact; Trait("Category", "Projection")>]
    member _.``capsule public application lookup remains first while private duplicates reject``() =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse
                "module PublicFacts; export struct Holder[T] { Value: T; } export func First[T](value: Holder[i32], other: T): i32 requires T: Copy { return value.Value; } export func Second[T](value: Holder[i32], other: T): i32 requires T: Copy { return value.Value; }"
            |> Binding.bindModule context
            |> Helpers.get

        let input =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (Helpers.builtins context)
                bound
                []
                None
                None
            |> Helpers.get

        let application =
            input.TypeApplications
            |> List.find (fun value -> (StableKey.value value.TemplateKey).EndsWith("/type/Holder"))

        let conflicting =
            { application with
                ArgumentKeys = [ ProjectionFixture.key (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.Bool) ] }

        let first = input.Declarations |> List.find (fun value -> value.Name = "First")
        let second = input.Declarations |> List.find (fun value -> value.Name = "Second")

        let firstCapsule =
            input.Generics
            |> List.find (fun value -> Some value.Hash = first.GenericCapsule)

        let secondCapsule =
            input.Generics
            |> List.find (fun value -> Some value.Hash = second.GenericCapsule)

        Assert.NotEqual(firstCapsule.Hash, secondCapsule.Hash)

        let privateRows =
            firstCapsule.PrivateTypeApplications
            |> List.filter (fun value -> value.TypeKey <> application.TypeKey)

        let changed =
            { firstCapsule with
                PrivateTypeApplications = privateRows @ [ conflicting ] }
            |> Projection.rehashGenericCapsule

        let duplicate =
            { changed with
                PrivateTypeApplications = privateRows @ [ conflicting; conflicting ] }
            |> Projection.rehashGenericCapsule

        let verify (capsule: GenericCapsule) =
            let declarations =
                input.Declarations
                |> List.map (fun value ->
                    if value.DeclarationKey = first.DeclarationKey then
                        { value with
                            GenericCapsule = Some capsule.Hash }
                    else
                        value)

            let facts =
                ProjectionGenericVerify.publicCapsuleFacts
                    declarations
                    input.TypeApplications
                    input.FixedArrays
                    input.Conformances

            ProjectionGenericVerify.verifyCapsuleIndexed
                None
                facts
                input.Package
                input.Cohort
                (fun _ -> true)
                (fun hash -> input.Relations |> List.find (fun value -> value.Hash = hash) |> Ok)
                capsule.Hash
                input.Cohort
                capsule

        Assert.Equal(Ok changed, verify changed)

        Assert.Equal(
            Error(VerificationFailed "BKI217 generic capsule has duplicate or colliding semantic identity"),
            verify duplicate
        )

        // Distinct capsules share only immutable public inputs. Each consumer starts with
        // its own section set; loading order cannot lend private facts to another capsule.
        let root = Helpers.testArtifactRoot "capsule-public-facts-orders"
        let path = Path.Combine(root, "input.bki")
        Projection.emit ProjectionFixture.trust path input |> Helpers.get |> ignore

        let admit () =
            Projection.openBundle path
            |> Result.bind (Projection.authenticate ProjectionFixture.verifier input.Package input.Cohort)
            |> Result.bind Projection.verify
            |> Helpers.get
            |> Projection.admission

        let load admitted order =
            let consumer = Projection.consume admitted

            let values =
                order
                |> List.map (fun hash ->
                    Projection.loadGeneric hash input.Cohort consumer
                    |> Helpers.get
                    |> Projection.capsuleFacts)

            values, Projection.loadedSections consumer

        let forwardAdmission = admit ()
        let reverseAdmission = admit ()
        Assert.False(obj.ReferenceEquals(forwardAdmission, reverseAdmission))

        let forward, forwardSections =
            load forwardAdmission [ firstCapsule.Hash; secondCapsule.Hash; firstCapsule.Hash ]

        let reverse, reverseSections =
            load reverseAdmission [ secondCapsule.Hash; firstCapsule.Hash ]

        Assert.Equal<GenericCapsule list>([ firstCapsule; secondCapsule; firstCapsule ], forward)
        Assert.Equal<GenericCapsule list>([ secondCapsule; firstCapsule ], reverse)
        Assert.Equal<string list>(forwardSections, reverseSections)

    [<Fact; Trait("Category", "Projection")>]
    member _.``retained public comparisons replay the first conformance work crossing``() =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse "module PairBudget; export interface Mark {} export struct Cell {} conform Cell to Mark;"
            |> Binding.bindModule context
            |> Helpers.get

        let input =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (Helpers.builtins context)
                bound
                []
                None
                None
            |> Helpers.get

        let cell = input.Declarations |> List.find (fun row -> row.Name = "Cell")
        let mark = input.Declarations |> List.find (fun row -> row.Name = "Mark")
        let baseline = Assert.Single input.Conformances

        let conformanceKey target =
            let head =
                StableKey.value target + ":" + StableKey.value baseline.InterfaceKey + "[]"

            ProjectionFixture.key
                $"{StableKey.value cell.ModuleKey}/conformance/{ContentHash.value (ContentHash.ofString head)}"

        Assert.Equal(baseline.ConformanceKey, conformanceKey baseline.TargetTypeKey)

        let cells =
            [ for index in 1..592 ->
                  { cell with
                      Name = $"Cell{index}"
                      DeclarationKey = ProjectionFixture.key $"{StableKey.value cell.ModuleKey}/type/Cell{index}" } ]

        let rows =
            cells
            |> List.map (fun cell ->
                { baseline with
                    TargetTypeKey = cell.DeclarationKey
                    ConformanceKey = conformanceKey cell.DeclarationKey })

        let publicRows = rows |> List.take 591

        let comparisons =
            ProjectionIndexVerify.createPublicConformanceComparisons [] publicRows

        let verify memo rows =
            ProjectionIndexVerify.verifySemanticIndex
                memo
                input.Package
                (fun _ -> failwith "unexpected relation")
                (fun _ -> false)
                (fun _ -> false)
                Set.empty
                Set.empty
                (mark :: cells)
                []
                []
                rows

        // 591 disjoint rows spend 3 * 591 * 590 visits. The next row crosses 1,048,576.
        verify None publicRows |> ProjectionFixture.get
        verify (Some comparisons) publicRows |> ProjectionFixture.get
        verify (Some comparisons) publicRows |> ProjectionFixture.get

        let spoof =
            { publicRows[0] with
                TargetTypeKey = publicRows[1].TargetTypeKey }

        for memo in [ None; Some comparisons ] do
            Assert.Equal(
                Error(VerificationFailed "BKI201 duplicate or colliding semantic identity"),
                verify memo (publicRows @ [ spoof ])
            )

        let i32 =
            ProjectionFixture.key (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.I32)

        let bool =
            ProjectionFixture.key (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.Bool)

        let filledLookups =
            [ for index in 0..1 ->
                  { TypeKey = publicRows[index].TargetTypeKey
                    TemplateKey = ProjectionFixture.key (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.Ptr)
                    ArgumentKeys = List.replicate 999 i32 @ [ if index = 0 then i32 else bool ]
                    HoleIndexes = [] } ]

        // Filling two recorded None lookups changes matching work, even though both
        // forged application identities are rejected later by the ordinary verifier.
        for memo in [ None; Some comparisons ] do
            let error =
                Assert.Throws<InvalidOperationException>(fun () ->
                    ProjectionIndexVerify.verifySemanticIndex
                        memo
                        input.Package
                        (fun _ -> failwith "unexpected relation")
                        (fun _ -> false)
                        (fun _ -> false)
                        Set.empty
                        Set.empty
                        (mark :: cells)
                        filledLookups
                        []
                        publicRows
                    |> ignore)

            Assert.Equal("BND001 projection conformance matching exceeds the admitted work budget", error.Message)

        for memo in [ None; Some comparisons; Some comparisons ] do
            let error =
                Assert.Throws<InvalidOperationException>(fun () -> verify memo rows |> ignore)

            Assert.Equal("BND001 projection conformance matching exceeds the admitted work budget", error.Message)

        verify (Some comparisons) publicRows |> ProjectionFixture.get

    [<Fact; Trait("Category", "Projection")>]
    member _.``conformance overlap resolves each root against its current bindings``() =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module Main; export struct Holder[A,B] { First: A; Second: B; } export interface Mark {} conform[T] Holder[T,T] to Mark; conform Holder[i32,bool] to Mark;"
                |> Binding.bindModule context
                |> Helpers.get

            let input =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            Assert.Equal(2, input.Conformances.Length)
            let path = Path.Combine(root, "disjoint-heads.bki")

            Projection.emit ProjectionFixture.trust path input
            |> Result.bind (fun _ -> Projection.openBundle path)
            |> Result.bind (
                Projection.authenticate ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort
            )
            |> Result.bind Projection.verify
            |> ProjectionFixture.get
            |> Projection.conformances
            |> fun rows ->
                Assert.Equal<ConformanceContract list>(
                    input.Conformances |> List.sortBy _.ConformanceKey,
                    rows |> List.sortBy _.ConformanceKey
                ))

    [<Fact; Trait("Category", "Projection")>]
    member _.``signature extent selections require each owning contract to retain its evidence``() =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module Extents; export interface Sized { const Capacity: usize; } export func Make[T](): [i32; T.Capacity] requires T: Sized { panic; }"
                |> Binding.bindModule context
                |> Helpers.get

            let input =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let owner =
                input.Declarations |> List.find (fun declaration -> declaration.Name = "Make")

            let capsule =
                input.Generics
                |> List.find (fun capsule -> Some capsule.Hash = owner.GenericCapsule)

            let definition =
                capsule.Definitions
                |> List.find (fun definition -> definition.DefinitionKey = owner.DeclarationKey)

            Assert.Single definition.Constraints |> ignore

            let rec selections (node: GenericHirNode) =
                [ if node.Kind = "const-associated" then
                      yield node
                  yield! node.Children |> List.collect selections ]

            Assert.Empty(definition.Body |> List.collect selections)

            let extent =
                (input.FixedArrays @ capsule.PrivateFixedArrays)
                |> List.find (fun array -> array.TypeKey = definition.ResultType)

            match extent.Length with
            | DependentExtentContract _ -> ()
            | other -> failwithf "expected a signature-only dependent extent, got %A" other

            let replace (capsule: GenericCapsule) removePublicConstraint =
                { input with
                    Generics =
                        input.Generics
                        |> List.map (fun value ->
                            if Some value.Hash = owner.GenericCapsule then
                                capsule
                            else
                                value)
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            let declaration =
                                if declaration.GenericCapsule = owner.GenericCapsule then
                                    { declaration with
                                        GenericCapsule = Some capsule.Hash }
                                else
                                    declaration

                            if removePublicConstraint && declaration.DeclarationKey = owner.DeclarationKey then
                                match declaration.Shape with
                                | FunctionDeclaration shape ->
                                    { declaration with
                                        Shape = FunctionDeclaration { shape with Constraints = [] } }
                                | _ -> failwith "Make lost its function contract"
                            else
                                declaration) }

            let admit name input hash =
                let path = Path.Combine(root, name + ".bki")

                Projection.emit ProjectionFixture.trust path input
                |> Result.bind (fun _ -> Projection.openBundle path)
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Result.bind (Projection.loadGeneric hash ProjectionFixture.cohort)

            let control = Projection.rehashGenericCapsule capsule

            admit "extent-control" (replace control false) control.Hash
            |> ProjectionFixture.get
            |> ignore

            let forged =
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun value ->
                            if value.DefinitionKey = owner.DeclarationKey then
                                { value with Constraints = [] }
                            else
                                value) }
                |> Projection.rehashGenericCapsule

            for removePublicConstraint in [ false; true ] do
                // Keeping the public requirement isolates executable ownership;
                // removing both requirements isolates declaration admission.
                match
                    admit
                        (if removePublicConstraint then
                             "extent-no-public-proof"
                         else
                             "extent-no-definition-proof")
                        (replace forged removePublicConstraint)
                        forged.Hash
                with
                | Error(VerificationFailed message) ->
                    if removePublicConstraint then
                        Assert.Contains("BKI201", message)
                        Assert.Contains("invalid signature scalar selection evidence", message)
                    else
                        Assert.Contains("BKI229", message)
                        Assert.Contains("invalid executable definitions", message)
                | other ->
                    failwithf
                        "expected typed signature selection rejection (public removal=%b), got %A"
                        removePublicConstraint
                        other)

    [<Theory;
      InlineData("missing-constraint");
      InlineData("wrong-member");
      InlineData("wrong-argument");
      InlineData("wrong-value-type");
      Trait("Category", "Projection")>]
    member _.``rehashed associated selection capsule requires owner evidence and exact member typing``
        (mutation: string)
        =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module Values; export interface Valued { const Value: i32; } export func Read[T](): i32 requires T: Valued { return T.Value; }"
                |> Binding.bindModule context
                |> Helpers.get

            let input =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let owner =
                input.Declarations |> List.find (fun declaration -> declaration.Name = "Read")

            let capsule =
                input.Generics
                |> List.find (fun capsule -> Some capsule.Hash = owner.GenericCapsule)

            let definition =
                capsule.Definitions
                |> List.find (fun definition -> definition.DefinitionKey = owner.DeclarationKey)

            Assert.Single definition.Constraints |> ignore

            let rec selectionNodes (node: GenericHirNode) =
                [ if node.Kind = "const-associated" then
                      yield node
                  yield! node.Children |> List.collect selectionNodes ]

            let selection = definition.Body |> List.collect selectionNodes |> Assert.Single
            Assert.Equal<string list>([ "Value" ], selection.Texts)
            Assert.Equal(2, selection.Keys.Length)

            let replaceCapsule (capsule: GenericCapsule) removeConstraint =
                { input with
                    Generics =
                        input.Generics
                        |> List.map (fun value ->
                            if Some value.Hash = owner.GenericCapsule then
                                capsule
                            else
                                value)
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            let declaration =
                                if declaration.GenericCapsule = owner.GenericCapsule then
                                    { declaration with
                                        GenericCapsule = Some capsule.Hash }
                                else
                                    declaration

                            if removeConstraint && declaration.DeclarationKey = owner.DeclarationKey then
                                match declaration.Shape with
                                | FunctionDeclaration shape ->
                                    { declaration with
                                        Shape = FunctionDeclaration { shape with Constraints = [] } }
                                | _ -> failwith "Read lost its function contract"
                            else
                                declaration) }

            let load name input hash =
                let path = Path.Combine(root, name + ".bki")

                Projection.emit ProjectionFixture.trust path input
                |> ProjectionFixture.get
                |> ignore

                let verified =
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify
                    |> ProjectionFixture.get

                Projection.loadGeneric hash ProjectionFixture.cohort verified

            // Rehash the valid control too: signatures and hashes are legitimate
            // in every case, so rejection must come from semantic admission.
            let valid = Projection.rehashGenericCapsule capsule

            load "selection-valid" (replaceCapsule valid false) valid.Hash
            |> ProjectionFixture.get
            |> ignore

            let rec forge (node: GenericHirNode) =
                if node.Kind = "const-associated" then
                    match mutation with
                    | "wrong-member" -> { node with Texts = [ "Missing" ] }
                    | "wrong-argument" ->
                        { node with
                            Keys = node.Keys @ [ ProjectionFixture.key "buk.builtin/i32" ] }
                    | "wrong-value-type" ->
                        { node with
                            NodeTypeKey = ProjectionFixture.key "buk.builtin/bool" }
                    | "missing-constraint" -> node
                    | _ -> failwith "unknown associated selection mutation"
                else
                    { node with
                        Children = List.map forge node.Children }

            let forged =
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun value ->
                            if value.DefinitionKey = owner.DeclarationKey then
                                { value with
                                    Constraints =
                                        if mutation = "missing-constraint" then
                                            []
                                        else
                                            value.Constraints
                                    Body = List.map forge value.Body }
                            else
                                value) }
                |> Projection.rehashGenericCapsule
            // Remove the public requirement as well, preventing a mere public/body
            // contract mismatch from masking the missing selection evidence.
            match load "selection-forged" (replaceCapsule forged (mutation = "missing-constraint")) forged.Hash with
            | Error(VerificationFailed message) ->
                Assert.Contains("BKI229", message)
                Assert.Contains("invalid executable definitions", message)
            | other -> failwithf "expected typed associated selection rejection for %s, got %A" mutation other)

    [<Fact; Trait("Category", "Projection")>]
    member _.``scalar argument envelope cannot become a runtime field type``() =
        ProjectionFixture.withBundle (fun root _ ->
            let source = ProjectionFixture.input ()

            let scalar =
                ProjectionFixture.scalarDeclaration
                    { ValueTypeKey = ProjectionFixture.key "buk.builtin/u8"
                      Kind = ScalarValueContract(UnsignedConstantContract 42UL) }

            let valid =
                { source with
                    Declarations = source.Declarations @ [ scalar ] }

            Projection.emit ProjectionFixture.trust (Path.Combine(root, "scalar-valid.bki")) valid
            |> ProjectionFixture.get
            |> ignore

            let runtimeUse =
                { valid with
                    Declarations =
                        valid.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration shape when declaration.DeclarationKey = ProjectionFixture.cell ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { shape with
                                                Fields =
                                                    [ { Name = "Value"
                                                        TypeKey = scalar.DeclarationKey } ] } }
                            | _ -> declaration) }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "scalar-runtime.bki")) runtimeUse with
            | Error(VerificationFailed message) ->
                Assert.Contains("BKI201", message)
                Assert.Contains("invalid typed declaration shape", message)
            | other -> failwithf "expected scalar-as-runtime field rejection BKI201, got %A" other)

    [<Theory;
      InlineData("u8", 256UL);
      InlineData("u16", 65536UL);
      InlineData("u32", 4294967296UL);
      Trait("Category", "Projection")>]
    member _.``scalar argument envelope rejects a value beyond its exact unsigned width``
        (width: string, value: uint64)
        =
        ProjectionFixture.withBundle (fun root _ ->
            let source = ProjectionFixture.input ()

            let scalar =
                ProjectionFixture.scalarDeclaration
                    { ValueTypeKey = ProjectionFixture.key ("buk.builtin/" + width)
                      Kind = ScalarValueContract(UnsignedConstantContract value) }

            let malformed =
                { source with
                    Declarations = source.Declarations @ [ scalar ] }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "scalar-width.bki")) malformed with
            | Error(VerificationFailed message) ->
                Assert.Contains("BKI201", message)
                Assert.Contains("invalid typed declaration shape", message)
            | other -> failwithf "expected exact-width scalar rejection BKI201, got %A" other)

    [<Fact; Trait("Category", "Projection")>]
    member _.``default projected members prove their selected prerequisites``() =
        let bound =
            Helpers.bind
                "module Main; export interface Gate {} export interface Reader { func Read(self): i32 { return 11; } } export struct Owner {} conform Owner to Reader; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let input, _ =
            Projection.projectModuleWithClosureAndSymbols
                []
                []
                []
                []
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound.Module
                verified
                (Helpers.contracts builtins verified)
                []
                None
                None
            |> Helpers.get

        let verify declarations genericDefinitions genericApplications conformances conformance =
            Projection.verifyConformanceSemantics
                (fun hash ->
                    input.Relations
                    |> List.tryFind (fun value -> value.Hash = hash)
                    |> Option.map _.Descriptor)
                declarations
                input.TypeApplications
                input.FixedArrays
                genericDefinitions
                genericApplications
                conformances
                conformance

        let conformance =
            input.Conformances
            |> List.find (fun value ->
                value.MemberBindings
                |> List.exists (fun binding -> binding.Kind = DefaultFulfillment))

        Assert.Equal(DefaultFulfillment, (Assert.Single conformance.MemberBindings).Kind)

        let genericDefinitions =
            input.Generics
            |> List.collect _.Definitions
            |> List.map (fun definition -> definition.DefinitionKey, definition)
            |> Map.ofList

        let genericApplications =
            input.Generics
            |> List.collect _.Applications
            |> List.distinctBy _.ApplicationKey

        verify input.Declarations genericDefinitions genericApplications input.Conformances conformance
        |> Helpers.get

        let selected = Assert.Single conformance.MemberBindings

        let selectedApplication =
            genericApplications
            |> List.find (fun application -> application.ApplicationKey = selected.Target)

        let selectedDefinition = selectedApplication.TemplateKey
        Assert.True(Map.containsKey selectedDefinition genericDefinitions)

        // Exercise the direct default path, which has no generic application recipe.
        let directConformance =
            { conformance with
                MemberBindings =
                    conformance.MemberBindings
                    |> List.map (fun binding ->
                        if binding.Kind = DefaultFulfillment then
                            { binding with
                                Target = selectedDefinition }
                        else
                            binding) }

        let directApplications =
            genericApplications
            |> List.filter (fun application -> application.ApplicationKey <> selected.Target)

        verify input.Declarations genericDefinitions directApplications input.Conformances directConformance
        |> Helpers.get

        let forgedDefaultScope =
            genericDefinitions
            |> Map.map (fun key definition ->
                if key = selectedDefinition then
                    { definition with
                        GenericParameters =
                            ProjectionFixture.key "Main.forged-default-prefix"
                            :: definition.GenericParameters }
                else
                    definition)

        let forgedDefaultDeclarations =
            input.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey <> selectedDefinition then
                    declaration
                else
                    match declaration.Shape with
                    | FunctionDeclaration contract ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { contract with
                                        GenericParameters =
                                            ("Forged", ProjectionFixture.key "Main.forged-default-prefix")
                                            :: contract.GenericParameters } }
                    | other -> failwithf "selected default has unexpected shape: %A" other)

        match
            verify forgedDefaultDeclarations forgedDefaultScope directApplications input.Conformances directConformance
        with
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI202", message)
        | other -> failwithf "default generic scope was admitted without its complete owner prefix: %A" other

        let owner = input.Declarations |> List.find (fun value -> value.Name = "Owner")
        let gate = input.Declarations |> List.find (fun value -> value.Name = "Gate")

        let unsupported =
            { SubjectTypeKey = owner.DeclarationKey
              InterfaceKey = gate.DeclarationKey
              ArgumentTypeKeys = [] }

        // The original application is valid with its original prerequisites; the
        // forged template constraint below must be the reason admission fails.
        verify input.Declarations genericDefinitions genericApplications input.Conformances conformance
        |> Helpers.get

        let forgedGenericDefinitions =
            genericDefinitions
            |> Map.map (fun key definition ->
                if key = selectedDefinition then
                    { definition with
                        Constraints = [ unsupported ] }
                else
                    definition)

        let forgedDeclarations =
            input.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey <> selectedDefinition then
                    declaration
                else
                    match declaration.Shape with
                    | FunctionDeclaration contract ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { contract with
                                        Constraints = [ unsupported ] } }
                    | other -> failwithf "selected generic member has unexpected shape: %A" other)

        let forgedConformance = conformance

        match
            verify forgedDeclarations forgedGenericDefinitions genericApplications input.Conformances forgedConformance
        with
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI202", message)
        | other -> failwithf "default prerequisite was admitted without its Gate evidence: %A" other

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``oversized scalar recipe rehash stays bounded and raw admission rejects the whole recipe``
        (sharedDag: bool)
        =
        ProjectionFixture.withBundle (fun root _ ->
            let i32 = ProjectionFixture.key "buk.builtin/i32"

            let mutable term =
                { ValueTypeKey = i32
                  Kind = ScalarValueContract(Int32ConstantContract 0) }
            // The DAG case has only 18 allocated records but exceeds the expanded
            // node budget. The unary case isolates the independent depth limit.
            for _ in 1 .. (if sharedDag then 17 else 130) do
                term <-
                    { ValueTypeKey = i32
                      Kind =
                        if sharedDag then
                            ScalarBinaryContract(term, BoundAdd, term)
                        else
                            ScalarUnaryContract(BoundNegate, term) }

            match Projection.tryScalarConstantDependencies term with
            | Error(VerificationFailed message) -> Assert.Contains("BKI160", message)
            | other -> failwithf "expected whole-recipe dependency budget rejection BKI160, got %A" other

            let scalar = ProjectionFixture.scalarDeclaration term
            let source = ProjectionFixture.input ()

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "scalar-budget.bki"))
                    { source with
                        Declarations = source.Declarations @ [ scalar ] }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI160", message)
            | other -> failwithf "expected early raw scalar admission rejection BKI160, got %A" other

            // Rehashing raw data does not admit it. Its explicit invalid recipe
            // payload must be rejected when the companion is decoded, not clipped.
            let capsule =
                { ProjectionFixture.generic with
                    PrivateDeclarations = [ scalar ]
                    PrivateClosure = ProjectionFixture.generic.PrivateClosure @ [ scalar.DeclarationKey ] }
                |> Projection.rehashGenericCapsule

            let encoded =
                { source with
                    Declarations =
                        source.Declarations
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some ProjectionFixture.generic.Hash then
                                { declaration with
                                    GenericCapsule = Some capsule.Hash }
                            else
                                declaration)
                    Generics = [ capsule ] }

            let path = Path.Combine(root, "scalar-budget-capsule.bki")

            Projection.emit ProjectionFixture.trust path encoded
            |> ProjectionFixture.get
            |> ignore

            let bundle =
                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> ProjectionFixture.get

            match Projection.loadGeneric capsule.Hash ProjectionFixture.cohort bundle with
            | Error(Malformed message) -> Assert.Contains("BKI158", message)
            | other -> failwithf "expected invalid encoded scalar recipe rejection BKI158, got %A" other)


    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``generic inherent constants authenticate uniform values and API changes``(changed: bool) =
        ProjectionFixture.withBundle (fun _ path ->
            let write expression =
                let context = Helpers.semanticContext ()

                let bound =
                    Helpers.parse
                        $"module Values; const Seed = 20; export struct Owner[T] {{ Item: T; export const Value: i32 = {expression}; }}"
                    |> Binding.bindModule context
                    |> Helpers.get

                let input =
                    Service.projectPackageInterface
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        (Helpers.builtins context)
                        bound
                        []
                        None
                        None
                    |> Helpers.get

                Projection.emit ProjectionFixture.trust path input |> Helpers.get |> ignore

                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Helpers.get

            let before = write "Seed * 2 + 2"
            let after = write (if changed then "43" else "42")
            let declarations = Projection.declarations after
            let owner = declarations |> List.find (fun value -> value.Name = "Owner")

            match owner.Shape with
            | TypeDeclaration shape -> Assert.Single shape.GenericParameters |> ignore
            | other -> failwithf "generic constant owner lost its nominal declaration: %A" other

            let constant = declarations |> List.find (fun value -> value.Name = "Value")

            Assert.Equal(
                StableKey.value owner.DeclarationKey + "/member/Value",
                StableKey.value constant.DeclarationKey
            )

            Assert.Equal(
                ConstantDeclaration(
                    ProjectionFixture.key "buk.builtin/i32",
                    Int32ConstantContract(if changed then 43 else 42)
                ),
                constant.Shape
            )

            Assert.Equal(changed, Projection.publicContract before <> Projection.publicContract after)

            Assert.Equal(
                changed,
                not (ProjectionApiDiff.semanticDiff (Projection.declarations before) declarations).IsEmpty
            ))

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``constant repeat counts preserve normalized capsule identity``(changed: bool) =
        ProjectionFixture.withBundle (fun _ path ->
            let write count =
                let context = Helpers.semanticContext ()

                let bound =
                    Helpers.parse
                        $"module Counts; const Capacity: usize = 2; export func Answer[T](marker: T): i32 {{ marker; let empty = [42; Capacity - Capacity]; let values = [42; {count}]; return 42; }}"
                    |> Binding.bindModule context
                    |> Helpers.get

                let input =
                    Service.projectPackageInterface
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        (Helpers.builtins context)
                        bound
                        []
                        None
                        None
                    |> Helpers.get

                Projection.emit ProjectionFixture.trust path input |> Helpers.get |> ignore

                let bundle =
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify
                    |> Helpers.get

                let declaration =
                    Projection.declarations bundle |> List.find (fun value -> value.Name = "Answer")

                let capsule =
                    Projection.loadGeneric declaration.GenericCapsule.Value ProjectionFixture.cohort bundle
                    |> Helpers.get
                    |> Projection.capsuleFacts

                Assert.Empty(Projection.fixedArrays bundle)
                bundle, capsule

            let before, beforeCapsule = write "Capacity + 1"
            let after, afterCapsule = write (if changed then "4" else "3")
            Assert.Equal(changed, beforeCapsule.Hash <> afterCapsule.Hash)
            Assert.Equal(changed, beforeCapsule.BodyKey <> afterCapsule.BodyKey)
            Assert.Equal(Projection.publicContract before, Projection.publicContract after)

            Assert.Empty(
                ProjectionApiDiff.semanticPackageDiff
                    (Projection.declarations before)
                    (Projection.fixedArrays before)
                    (Projection.conformances before)
                    (Projection.declarations after)
                    (Projection.fixedArrays after)
                    (Projection.conformances after)
            )

            for capsule, count in [ beforeCapsule, 3UL; afterCapsule, if changed then 4UL else 3UL ] do
                Assert.Equal<ConstantExtentContract list>(
                    [ KnownExtentContract 0UL; KnownExtentContract count ],
                    capsule.PrivateFixedArrays |> List.map _.Length |> List.sort
                )

                let rec repeats (node: GenericHirNode) =
                    (if node.Kind = "fixed-array-repeat" then [ node ] else [])
                    @ (node.Children |> List.collect repeats)

                let nodes =
                    capsule.Definitions
                    |> List.collect (fun definition -> definition.Body |> List.collect repeats)

                Assert.Equal<string list list>([ [ "0" ]; [ string count ] ], nodes |> List.map _.Texts |> List.sort)

                for node in nodes do
                    Assert.Single node.Children |> ignore

                    Assert.Contains(
                        capsule.PrivateFixedArrays,
                        fun array ->
                            array.TypeKey = node.NodeTypeKey
                            && array.Length = KnownExtentContract(UInt64.Parse node.Texts.Head)
                    ))

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``associated scalar expressions reject Unit metadata``(defaulted: bool) =
        ProjectionFixture.withBundle (fun _ path ->
            let input = ProjectionFixture.input ()

            let forged =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration interface' ->
                                { declaration with
                                    Shape =
                                        InterfaceDeclaration
                                            { interface' with
                                                AssociatedConsts =
                                                    [ "Value",
                                                      ProjectionFixture.key "buk.builtin/Unit",
                                                      if defaulted then Some UnitConstantContract else None ] } }
                            | _ -> declaration)
                    Conformances =
                        input.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedItems =
                                    ("Value", AssociatedConstContract UnitConstantContract)
                                    :: conformance.AssociatedItems }) }

            match Projection.emit ProjectionFixture.trust path forged with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | other -> failwithf "unsupported associated Unit constant was admitted: %A" other)

    [<Theory;
      InlineData("same");
      InlineData("self");
      InlineData("default");
      InlineData("supplied");
      Trait("Category", "Projection")>]
    member _.``associated scalar expressions preserve normalized API identity``(scenario: string) =
        ProjectionFixture.withBundle (fun _ path ->
            let write defaultExpression suppliedExpression =
                let context = Helpers.semanticContext ()

                let bound =
                    Helpers.parse
                        $"module Values; const Seed = 20; struct Self {{ const Seed = 99; }} export interface Policy {{ const Value: i32 = {defaultExpression}; }} export struct Owner {{ const Seed = 42; }} conform Owner to Policy {{ const Value: i32 = {suppliedExpression}; }}"
                    |> Binding.bindModule context
                    |> Helpers.get

                let input =
                    Service.projectPackageInterface
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        (Helpers.builtins context)
                        bound
                        []
                        None
                        None
                    |> Helpers.get

                Projection.emit ProjectionFixture.trust path input |> Helpers.get |> ignore

                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Helpers.get

            let before = write "Seed * 2 + 1" "Seed * 2 + 2"

            let after =
                match scenario with
                | "default" -> write "Seed * 2 + 3" "Seed * 2 + 2"
                | "supplied" -> write "Seed * 2 + 1" "Seed * 2 + 3"
                | "self" -> write "41" "Self.Seed"
                | _ -> write "41" "42"

            Assert.Equal(
                scenario = "default" || scenario = "supplied",
                Projection.publicContract before <> Projection.publicContract after
            )

            let changes =
                ProjectionApiDiff.semanticPackageDiff
                    (Projection.declarations before)
                    (Projection.fixedArrays before)
                    (Projection.conformances before)
                    (Projection.declarations after)
                    (Projection.fixedArrays after)
                    (Projection.conformances after)

            match scenario, changes with
            | ("same" | "self"), [] -> ()
            | "default", [ Changed(_, [ "signature" ]) ] -> ()
            | "supplied", [ Changed(_, [ "conformance" ]) ] -> ()
            | _ -> failwithf "unexpected associated constant API change %A" changes)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``inherent constants round trip and invalidate public values``(changed: bool) =
        ProjectionFixture.withBundle (fun _ path ->
            let input = ProjectionFixture.input ()

            let declaration value =
                { DeclarationKey = ProjectionFixture.key "model/core/type/cell/member/Answer"
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Answer"
                  ConstantParameters = []
                  ConstructorParameters = []
                  Shape = ConstantDeclaration(ProjectionFixture.key "buk.builtin/i32", Int32ConstantContract value)
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let write value =
                Projection.emit
                    ProjectionFixture.trust
                    path
                    { input with
                        Declarations = declaration value :: input.Declarations }
                |> ProjectionFixture.get
                |> ignore

                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> ProjectionFixture.get

            let before = write 42
            Assert.Contains(declaration 42, Projection.declarations before)
            let after = write (if changed then 43 else 42)
            Assert.Equal(changed, Projection.publicContract before <> Projection.publicContract after)

            Assert.Equal(
                changed,
                not
                    (ProjectionApiDiff.semanticDiff (Projection.declarations before) (Projection.declarations after))
                        .IsEmpty
            ))

    [<Theory;
      InlineData("missing");
      InlineData("name");
      InlineData("interface");
      InlineData("symbolic");
      Trait("Category", "Projection")>]
    member _.``inherent constants reject malformed projected owners``(scenario: string) =
        ProjectionFixture.withBundle (fun _ path ->
            let input = ProjectionFixture.input ()

            let declarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration owner when
                        declaration.DeclarationKey = ProjectionFixture.cell && scenario = "symbolic"
                        ->
                        { declaration with
                            Shape =
                                TypeDeclaration
                                    { owner with
                                        GenericParameters = [ "T", ProjectionFixture.key "model/core/type/cell/T" ] } }
                    | _ -> declaration)

            let owner =
                match scenario with
                | "missing" -> "type/missing"
                | "interface" -> "interface/iterator"
                | _ -> "type/cell"

            let declaration =
                { DeclarationKey = ProjectionFixture.key $"model/core/{owner}/member/Answer"
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = if scenario = "name" then "Other" else "Answer"
                  ConstantParameters = []
                  ConstructorParameters = []
                  Shape =
                    ConstantDeclaration(
                        ProjectionFixture.key (
                            if scenario = "symbolic" then
                                "model/core/type/cell/T"
                            else
                                "buk.builtin/i32"
                        ),
                        Int32ConstantContract 42
                    )
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            match
                Projection.emit
                    ProjectionFixture.trust
                    path
                    { input with
                        Declarations = declaration :: declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("constant declaration", message)
            | result -> failwithf "malformed inherent constant owner was admitted: %A" result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``module constants round trip and invalidate public values``() =
        ProjectionFixture.withBundle (fun _ path ->
            let declaration value =
                { DeclarationKey = ProjectionFixture.key "model/core/const/Answer"
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Answer"
                  ConstantParameters = []
                  ConstructorParameters = []
                  Shape = ConstantDeclaration(ProjectionFixture.key "buk.builtin/i64", Int64ConstantContract value)
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let write value =
                let input = ProjectionFixture.input ()

                Projection.emit
                    ProjectionFixture.trust
                    path
                    { input with
                        Declarations = declaration value :: input.Declarations }
                |> ProjectionFixture.get
                |> ignore

                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> ProjectionFixture.get

            let before = write System.Int64.MinValue
            Assert.Contains(declaration System.Int64.MinValue, Projection.declarations before)
            let after = write System.Int64.MaxValue
            Assert.NotEqual(Projection.publicContract before, Projection.publicContract after)

            Assert.NotEmpty(
                ProjectionApiDiff.semanticDiff (Projection.declarations before) (Projection.declarations after)
            ))

    [<Theory;
      InlineData("width");
      InlineData("i8-width");
      InlineData("i16-width");
      InlineData("i32-long-form");
      InlineData("u64-signed-form");
      InlineData("rune-surrogate");
      InlineData("rune-maximum");
      InlineData("kind");
      InlineData("unit");
      InlineData("nominal");
      InlineData("symbol");
      InlineData("parameters");
      InlineData("relations");
      InlineData("capsule");
      Trait("Category", "Projection")>]
    member _.``module constants reject malformed projected values``(scenario: string) =
        ProjectionFixture.withBundle (fun _ path ->
            let typeKey, value =
                match scenario with
                | "width" -> "buk.builtin/u8", UnsignedConstantContract 256UL
                | "i8-width" -> "buk.builtin/i8", Int64ConstantContract 128L
                | "i16-width" -> "buk.builtin/i16", Int64ConstantContract -32769L
                | "i32-long-form" -> "buk.builtin/i32", Int64ConstantContract 1L
                | "u64-signed-form" -> "buk.builtin/u64", Int64ConstantContract 1L
                | "rune-surrogate" -> "buk.builtin/Rune", UnsignedConstantContract 0xD800UL
                | "rune-maximum" -> "buk.builtin/Rune", UnsignedConstantContract 0x110000UL
                | "kind" -> "buk.builtin/i32", BooleanConstantContract true
                | "unit" -> "buk.builtin/Unit", UnitConstantContract
                | "nominal" -> "model/core/type/cell", Int32ConstantContract 42
                | _ -> "buk.builtin/i32", Int32ConstantContract 42

            let declaration =
                { DeclarationKey = ProjectionFixture.key "model/core/const/Answer"
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Answer"
                  ConstantParameters = []
                  ConstructorParameters =
                    if scenario = "parameters" then
                        [ ProjectionFixture.key "model/core/T", 1 ]
                    else
                        []
                  Shape = ConstantDeclaration(ProjectionFixture.key typeKey, value)
                  Relations =
                    if scenario = "relations" then
                        [ ProjectionFixture.relation.Hash ]
                    else
                        []
                  GenericCapsule =
                    if scenario = "capsule" then
                        Some ProjectionFixture.generic.Hash
                    else
                        None
                  CodeSymbol = if scenario = "symbol" then Some "runtime_answer" else None }

            let input = ProjectionFixture.input ()

            let result =
                Projection.emit
                    ProjectionFixture.trust
                    path
                    { input with
                        Declarations = declaration :: input.Declarations }
                |> Result.bind (fun _ -> Projection.openBundle path)
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify

            match result with
            | Error(VerificationFailed message) ->
                Assert.StartsWith("BKI201", message)

                Assert.Contains(
                    (if scenario = "symbol" then
                         "non-callable declaration"
                     elif scenario = "parameters" then
                         "constructor parameter contract"
                     else
                         "constant declaration"),
                    message
                )
            | result -> failwithf "malformed constant contract was admitted: %A" result)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``generic inherent projected prerequisites retain the exact owner parameter``(wrongParameter: bool) =
        let bound =
            Helpers.bind
                "module Main; export interface Gate {} export interface Reader { func Read(self): i32; } export struct Adapter[A,B] { Value: i32; export func Read(self): i32 requires A: Gate { return self.Value; } } conform[X,Y] Adapter[X,Y] to Reader requires X: Gate; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let input, _ =
            Projection.projectModuleWithClosureAndSymbols
                []
                []
                []
                []
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound.Module
                verified
                (Helpers.contracts builtins verified)
                []
                None
                None
            |> Helpers.get

        let verify conformance =
            Projection.verifyConformanceSemantics
                (fun hash ->
                    input.Relations
                    |> List.tryFind (fun value -> value.Hash = hash)
                    |> Option.map _.Descriptor)
                input.Declarations
                input.TypeApplications
                input.FixedArrays
                (input.Generics
                 |> List.collect _.Definitions
                 |> List.map (fun definition -> definition.DefinitionKey, definition)
                 |> Map.ofList)
                (input.Generics
                 |> List.collect _.Applications
                 |> List.distinctBy _.ApplicationKey)
                input.Conformances
                conformance

        let conformance = Assert.Single input.Conformances
        verify conformance |> Helpers.get

        let forged =
            { conformance with
                Constraints =
                    if wrongParameter then
                        conformance.Constraints
                        |> List.map (fun value ->
                            { value with
                                SubjectTypeKey = conformance.GenericParameters[1] })
                    else
                        [] }

        match verify forged with
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI202", message)
        | other -> failwithf "expected substituted prerequisite rejection, got %A" other

    [<Fact; Trait("Category", "Projection")>]
    member _.``projected conformance rejects member allocation backing its slot does not state``() =
        // CONFREF1 (hostile): a forged member contract that backs its result by the Change
        // receiver's field refines a slot that states nothing only if allocation backing is
        // not compared; an imported conformance is verified with backing compared (BKI202).
        let bound =
            Helpers.bind
                "module Main; export struct Holder { Value: i32; } export interface Reader { func Read(change self): Holder; } export struct Adapter { Inner: Holder; export func Read(change self): Holder { return self.Inner; } } conform Adapter to Reader; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let input, _ =
            Projection.projectModuleWithClosureAndSymbols
                []
                []
                []
                []
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound.Module
                verified
                (Helpers.contracts builtins verified)
                []
                None
                None
            |> Helpers.get

        let forgedHash = ContentHash.ofString "confref1-forged-member-backing"

        let forgedDescriptor =
            RelationDescriptor.create
                [ BackedBy(
                      { Root = ResultRoot; Path = [] },
                      [ { Root = ReceiverRoot
                          Path = [ "Inner" ] } ]
                  ) ]
            |> Helpers.get

        let verify declarations =
            Projection.verifyConformanceSemantics
                (fun hash ->
                    if hash = forgedHash then
                        Some forgedDescriptor
                    else
                        input.Relations
                        |> List.tryFind (fun value -> value.Hash = hash)
                        |> Option.map _.Descriptor)
                declarations
                input.TypeApplications
                input.FixedArrays
                (input.Generics
                 |> List.collect _.Definitions
                 |> List.map (fun definition -> definition.DefinitionKey, definition)
                 |> Map.ofList)
                (input.Generics
                 |> List.collect _.Applications
                 |> List.distinctBy _.ApplicationKey)
                input.Conformances
                (Assert.Single input.Conformances)

        verify input.Declarations |> Helpers.get

        let selected = (Assert.Single input.Conformances).MemberBindings |> Assert.Single

        let forged =
            input.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey <> selected.Target then
                    declaration
                else
                    match declaration.Shape with
                    | FunctionDeclaration _ ->
                        Assert.Empty declaration.Relations

                        { declaration with
                            Relations = [ forgedHash ] }
                    | _ -> failwith "selected conformance member is not a function")

        match verify forged with
        | Error(VerificationFailed message) ->
            Assert.Contains("BKI202 conformance member contract mismatch for 'Read'", message)
            Assert.Contains("relations=False", message)
            Assert.Contains("accesses=True", message)
        | other -> failwithf "forged member allocation backing was admitted: %A" other

    [<Fact; Trait("Category", "Projection")>]
    member _.``projected conformance rejects selected access above its ceiling``() =
        let bound =
            Helpers.bind
                "module Main; export interface Reader { func Read(change self): i32; } export struct Adapter { Value: i32; export func Read(change self): i32 { return self.Value; } } conform Adapter to Reader; func Through[T](change value: T): i32 requires T: Reader { return T.Read(change value); } export func Main(): i32 { var adapter = Adapter { Value: 42 }; return Through[Adapter](change adapter); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let input, _ =
            Projection.projectModuleWithClosureAndSymbols
                []
                []
                []
                []
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound.Module
                verified
                (Helpers.contracts builtins verified)
                []
                None
                None
            |> Helpers.get

        let verify declarations typeApplications fixedArrays conformances conformance =
            Projection.verifyConformanceSemantics
                (fun hash ->
                    input.Relations
                    |> List.tryFind (fun value -> value.Hash = hash)
                    |> Option.map _.Descriptor)
                declarations
                typeApplications
                fixedArrays
                (input.Generics
                 |> List.collect _.Definitions
                 |> List.map (fun definition -> definition.DefinitionKey, definition)
                 |> Map.ofList)
                (input.Generics
                 |> List.collect _.Applications
                 |> List.distinctBy _.ApplicationKey)
                conformances
                conformance

        let conformance = Assert.Single input.Conformances
        let selected = Assert.Single conformance.MemberBindings

        let ceilingDeclarations =
            input.Declarations
            |> List.map (fun declaration ->
                if declaration.Name <> "Reader" then
                    declaration
                else
                    match declaration.Shape with
                    | InterfaceDeclaration contract ->
                        { declaration with
                            Shape =
                                InterfaceDeclaration
                                    { contract with
                                        Methods =
                                            contract.Methods
                                            |> List.map (fun method' ->
                                                if method'.MemberKey <> selected.Slot then
                                                    method'
                                                else
                                                    { method' with
                                                        Accesses =
                                                            [ { AccessKind = AccessLook
                                                                Target = { Root = ReceiverRoot; Path = [] } } ] }) } }
                    | _ -> failwith "Reader declaration is not an interface")

        verify ceilingDeclarations input.TypeApplications input.FixedArrays input.Conformances conformance
        |> Helpers.get

        let forgedDeclarations =
            ceilingDeclarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey <> selected.Target then
                    declaration
                else
                    match declaration.Shape with
                    | FunctionDeclaration contract ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { contract with
                                        Accesses =
                                            [ { AccessKind = AccessChange
                                                Target = { Root = ReceiverRoot; Path = [] } } ] } }
                    | _ -> failwith "selected conformance member is not a function")

        let emptyDeclarations =
            ceilingDeclarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey <> selected.Target then
                    declaration
                else
                    match declaration.Shape with
                    | FunctionDeclaration contract ->
                        { declaration with
                            Shape = FunctionDeclaration { contract with Accesses = [] } }
                    | _ -> failwith "selected conformance member is not a function")

        verify emptyDeclarations input.TypeApplications input.FixedArrays input.Conformances conformance
        |> Helpers.get

        match verify forgedDeclarations input.TypeApplications input.FixedArrays input.Conformances conformance with
        | Error(VerificationFailed message) ->
            Assert.Contains("accesses=False", message)
            Assert.Contains("BKI202 conformance member contract mismatch", message)

            let root =
                Path.Combine(Path.GetTempPath(), "buk-access-ceiling-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory root |> ignore

            try
                let path = Path.Combine(root, "forged.bki")

                let validInput =
                    { input with
                        Declarations = ceilingDeclarations }

                Projection.emit ProjectionFixture.trust path validInput
                |> Result.bind (fun _ -> Projection.openBundle path)
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> function
                    | Ok _ -> ()
                    | other -> failwithf "valid authenticated projection was rejected: %A" other

                let forgedPath = Path.Combine(root, "forged-access.bki")

                let forgedInput =
                    { validInput with
                        Declarations = forgedDeclarations }

                match Projection.emit ProjectionFixture.trust forgedPath forgedInput with
                | Error error ->
                    failwithf "structurally valid forged access was rejected before authentication: %A" error
                | Ok _ ->
                    let result =
                        Projection.openBundle forgedPath
                        |> Result.bind (
                            Projection.authenticate
                                ProjectionFixture.verifier
                                ProjectionFixture.package
                                ProjectionFixture.cohort
                        )
                        |> Result.bind Projection.verify
                        |> Result.bind (fun verified ->
                            let decodedConformances = Projection.conformances verified

                            verify
                                (Projection.declarations verified)
                                (Projection.typeApplications verified)
                                (Projection.fixedArrays verified)
                                decodedConformances
                                (Assert.Single decodedConformances))

                    match result with
                    | Error(VerificationFailed forgedMessage) ->
                        Assert.Contains("BKI202 conformance member contract mismatch", forgedMessage)
                        Assert.Contains("accesses=False", forgedMessage)
                    | other -> failwithf "authenticated forged access was admitted: %A" other

                let malformedDeclarations =
                    ceilingDeclarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey <> selected.Target then
                            declaration
                        else
                            match declaration.Shape with
                            | FunctionDeclaration contract ->
                                { declaration with
                                    Shape =
                                        FunctionDeclaration
                                            { contract with
                                                Accesses =
                                                    [ { AccessKind = AccessLook
                                                        Target = { Root = ParameterRoot -1; Path = [] } } ] } }
                            | _ -> failwith "selected conformance member is not a function")

                let malformedInput =
                    { validInput with
                        Declarations = malformedDeclarations }

                match Projection.emit ProjectionFixture.trust path malformedInput with
                | Error(VerificationFailed malformedMessage) -> Assert.Contains("BKI", malformedMessage)
                | Ok _ -> failwith "negative projection parameter root was admitted"
                | other ->
                    failwithf
                        "negative projection parameter root was rejected before authentication unexpectedly: %A"
                        other
            finally
                Directory.Delete(root, true)
        | other -> failwithf "selected access ceiling mutation was admitted: %A" other

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection")>]
    member _.``implied projected prerequisites retain the exact owner parameter``(wrongParameter: bool) =
        let bound =
            Helpers.bind
                "module Main; export interface Gate {} export interface Strong requires Self: Gate {} export interface Reader { func Read(self): i32; } export struct Adapter[A,B] { Value: i32; export func Read(self): i32 requires A: Gate { return self.Value; } } conform[X,Y] Adapter[X,Y] to Reader requires X: Strong; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let input, _ =
            Projection.projectModuleWithClosureAndSymbols
                []
                []
                []
                []
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound.Module
                verified
                (Helpers.contracts builtins verified)
                []
                None
                None
            |> Helpers.get

        let verify conformance =
            Projection.verifyConformanceSemantics
                (fun hash ->
                    input.Relations
                    |> List.tryFind (fun value -> value.Hash = hash)
                    |> Option.map _.Descriptor)
                input.Declarations
                input.TypeApplications
                input.FixedArrays
                (input.Generics
                 |> List.collect _.Definitions
                 |> List.map (fun definition -> definition.DefinitionKey, definition)
                 |> Map.ofList)
                (input.Generics
                 |> List.collect _.Applications
                 |> List.distinctBy _.ApplicationKey)
                input.Conformances
                conformance

        let conformance = Assert.Single input.Conformances
        verify conformance |> Helpers.get

        let forged =
            { conformance with
                Constraints =
                    if wrongParameter then
                        conformance.Constraints
                        |> List.map (fun value ->
                            { value with
                                SubjectTypeKey = conformance.GenericParameters[1] })
                    else
                        [] }

        match verify forged with
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI202", message)
        | other -> failwithf "expected substituted prerequisite rejection, got %A" other

    [<Theory;
      InlineData("types");
      InlineData("captures");
      InlineData("interface");
      InlineData("use-interface");
      Trait("Category", "Projection");
      Trait("Category", "Callable")>]
    member _.``generic body collectors retain facts beneath callable and use operands``(case: string) =
        let declarations =
            match case with
            | "types" ->
                "struct Packet[T] { Value: i32; } func Through[T](marker: T, func action(i32): i32): i32 { return action(Packet[T] { Value: 42 }.Value); }"
            | "captures" ->
                "func Through[T](marker: T, seed: i32, func action(func(): i32): i32): i32 { return action(|| seed); }"
            | "interface" ->
                "interface Reader { func Read(self): i32; } func Through[T](value: T, func action(i32): i32): i32 requires T: Reader { return action(value.Read()); }"
            | _ ->
                "@must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } interface Factory { func Acquire(self): Resource; } func Through[T](factory: T): i32 requires T: Factory { use resource = factory.Acquire(); return resource.Value; }"

        let bound =
            Helpers.bind ("module Main; " + declarations + " export func Main(): i32 { return 42; }")
            |> Helpers.get

        let program = Hir.lower bound

        let body =
            (program.FunctionTemplates
             |> List.find (fun template -> template.Body.Name = "Through"))
                .Body

        let operand =
            if case = "use-interface" then
                body.Statements
                |> List.pick (function
                    | HirUse(_, _, _, value, _) -> Some value
                    | _ -> None)
            else
                body.Statements
                |> List.pick (function
                    | HirReturn(_, { Kind = HirCallableCall(_, _, _, [ argument ]) }, _) -> Some argument
                    | _ -> None)

        let rec unwrap (value: HirExpression) =
            match value.Kind with
            | HirPass(_, _, _, _, nested)
            | HirTransfer(_, _, nested) -> unwrap nested
            | _ -> value

        match case, (unwrap operand).Kind with
        | "types", HirField({ Kind = HirProduct(typeId, _) }, _) -> Assert.Contains(typeId, Hir.bodyTypes body)
        | "captures", HirClosedThunk(_, captures, _, _) ->
            Assert.NotEmpty(captures)

            for field, _ in captures do
                Assert.Contains(field, Hir.bodyClosureFields body)
        | ("interface" | "use-interface"), HirInterfaceCall(subject, interfaceId, slot, _, _, _, arguments) ->
            Assert.Contains((subject, interfaceId, arguments, slot), Hir.bodyInterfaceCalls body)
        | _ -> failwithf "unexpected collector fixture: %A" operand

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``generic body discovers calls beneath callable arguments and use initializers``(resource: bool) =
        let declarations =
            if resource then
                "@must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Seed[T](marker: T): Resource { return Resource { Value: 42 }; } export func Through[T](marker: T): i32 { use resource = Seed(marker); return resource.Value; }"
            else
                "func Seed[T](marker: T): i32 { return 42; } export func Through[T](marker: T, func action(i32): i32): i32 { return action(Seed(marker)); }"

        let bound =
            Helpers.bind ("module Main; " + declarations + " export func Main(): i32 { return 42; }")
            |> Helpers.get

        let program = Hir.lower bound

        let through =
            program.FunctionTemplates
            |> List.find (fun template -> template.Body.Name = "Through")

        let seed =
            program.FunctionTemplates
            |> List.find (fun template -> template.Body.Name = "Seed")

        let application =
            program.FunctionApplications
            |> List.find (fun application -> application.TemplateFunctionId = seed.Body.FunctionId)

        Assert.Contains(application.FunctionId, Hir.bodyCallTargets through.Body)

        if resource then
            let cleanup = program.Bodies |> List.find (fun body -> body.Name = "Close")
            Assert.Contains(cleanup.FunctionId, Hir.bodyCallTargets through.Body)

    [<Fact; Trait("Category", "Projection")>]
    member _.``associated type slots cannot become projected constructors``() =
        let input = ProjectionFixture.input ()

        let application =
            { TypeKey = Projection.typeConstructorKey ProjectionFixture.iteratorItem [ None ]
              TemplateKey = ProjectionFixture.iteratorItem
              ArgumentKeys = []
              HoleIndexes = [ 0 ] }

        let path =
            Path.Combine(Path.GetTempPath(), $"buk-associated-constructor-{Guid.NewGuid():N}.bki")

        try
            match
                Projection.emit
                    ProjectionFixture.trust
                    path
                    { input with
                        TypeApplications = application :: input.TypeApplications }
            with
            | Error(VerificationFailed message) ->
                Assert.Contains("invalid type application", message)
                Assert.Contains(StableKey.value application.TypeKey, message)
            | other -> failwithf "expected associated constructor rejection, got %A" other
        finally
            if File.Exists path then
                File.Delete path

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Callable"); HostileTestId("PROJ-FFI-FORGERY")>]
    member _.``callable stable identity includes finite effects and noalloc``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Callables; export type Work = func(): Span[i32] [relation result = .SharedFrom(self)]; export func Broad(func action(): i32): i32 { return 0; } export func Tight(func action(): i32 [noalloc]): i32 { return 0; } export func Effectful(func action(): i32 [uses(Thread), Blocking]): i32 { return 0; } export func Borrowed(action: Work): usize { let value = action(); return value.Count(); } export func Foreign(action: extern(\"c\") unsafe func(i32): i32): i32 { return 0; }")
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let functionDeclaration name =
            projected.Declarations |> List.find (fun declaration -> declaration.Name = name)

        let parameterType name =
            functionDeclaration name
            |> _.Shape
            |> function
                | FunctionDeclaration function' -> function'.Parameters.Head.TypeKey
                | _ -> failwith "expected function declaration"

        let broad = parameterType "Broad"
        let tight = parameterType "Tight"
        let effectful = parameterType "Effectful"
        let borrowed = parameterType "Borrowed"
        let borrowedFunction = functionDeclaration "Borrowed"
        let foreign = parameterType "Foreign"
        Assert.NotEqual(broad, tight)
        Assert.NotEqual(broad, effectful)

        for key in [ broad; tight; effectful ] do
            let declaration = projected.Declarations |> List.find (_.DeclarationKey >> (=) key)
            Assert.Equal("buk.structural", StableKey.value declaration.ModuleKey)
            Assert.StartsWith("buk.structural/type/callable/", StableKey.value key)

        let effectfulContract =
            projected.Declarations
            |> List.find (_.DeclarationKey >> (=) effectful)
            |> _.Shape
            |> function
                | TypeDeclaration { Kind = CallableTypeContract { Effects = effects } } -> effects
                | _ -> failwith "expected effectful callable"

        Assert.Equal<EffectDomain list>([ EffectDomain.Thread ], effectfulContract.Domains)
        Assert.Equal(BlockingPolicy.Blocking, effectfulContract.Blocking)

        let roundTripPath =
            Path.Combine(Path.GetTempPath(), $"buk-callable-effects-{Guid.NewGuid():N}.bki")

        try
            Projection.emit ProjectionFixture.trust roundTripPath projected
            |> ProjectionFixture.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    roundTripPath
                |> ProjectionFixture.get

            let imported =
                Service.compileSourceFree [ borrowedFunction.DeclarationKey ] dependency
                |> ProjectionFixture.get

            let importedFunction =
                imported.Contracts
                |> List.find (_.DeclarationKey >> (=) borrowedFunction.DeclarationKey)
                |> _.Shape
                |> function
                    | FunctionDeclaration shape -> shape.Parameters.Head.TypeKey
                    | _ -> failwith "expected imported callable function"

            Assert.Equal(borrowed, importedFunction)

            let importedCallable =
                imported.Contracts |> List.find (_.DeclarationKey >> (=) borrowed)

            match importedCallable.Shape with
            | TypeDeclaration { Kind = CallableTypeContract { Relations = relationHashes } } ->
                Assert.NotEmpty relationHashes
                Assert.Contains(imported.Relations, fun relation -> relation.Hash = List.head relationHashes)
            | _ -> failwith "expected imported callable relation contract"
        finally
            if File.Exists roundTripPath then
                File.Delete roundTripPath

        Assert.StartsWith("buk.structural/type/c-function/", StableKey.value foreign)

        let forgedDeclarations =
            projected.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = tight then
                    match declaration.Shape with
                    | TypeDeclaration type' ->
                        match type'.Kind with
                        | CallableTypeContract callable ->
                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            Kind =
                                                CallableTypeContract
                                                    { callable with
                                                        NonBlocking = not callable.NonBlocking } } }
                        | _ -> failwith "expected callable type"
                    | _ -> failwith "expected callable declaration"
                else
                    declaration)

        let reject name declarations =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-{name}-identity-{Guid.NewGuid():N}.bki")

            try
                match
                    Projection.emit
                        ProjectionFixture.trust
                        path
                        { projected with
                            Declarations = declarations }
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
                | result -> failwithf "expected forged structural identity rejection, got %A" result
            finally
                if File.Exists path then
                    File.Delete path

        reject "callable" forgedDeclarations

        let duplicatedEffects =
            projected.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = effectful then
                    match declaration.Shape with
                    | TypeDeclaration({ Kind = CallableTypeContract callable } as type') ->
                        { declaration with
                            Shape =
                                TypeDeclaration
                                    { type' with
                                        Kind =
                                            CallableTypeContract
                                                { callable with
                                                    Effects =
                                                        { callable.Effects with
                                                            Domains = [ EffectDomain.Thread; EffectDomain.Thread ] } } } }
                    | _ -> failwith "expected effectful callable declaration"
                else
                    declaration)

        reject "effects" duplicatedEffects

        let forgedForeignDeclarations =
            projected.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = foreign then
                    match declaration.Shape with
                    | TypeDeclaration({ Kind = CFunctionPointerContract(convention, _, result) } as type') ->
                        { declaration with
                            Shape =
                                TypeDeclaration
                                    { type' with
                                        Kind =
                                            CFunctionPointerContract(
                                                convention,
                                                [ ProjectionFixture.key "buk.builtin/u32" ],
                                                result
                                            ) } }
                    | _ -> failwith "expected C function pointer declaration"
                else
                    declaration)

        reject "c-function" forgedForeignDeclarations

    // CALLABLE-ENV-DROP-001: the `must_drop` permission is the eighth flag of the callable
    // record, part of the structural type key, and survives a source-free round trip.
    [<Fact; Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``callable must_drop permission round-trips and keys the callable type``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Permission; export func Plain(func take action(): i32): i32 { return action(); } export func Marked(must_drop func take action(): i32): i32 { return action(); } export func Printed(take action: scoped must_drop noalloc no_panic no_trap func take(): i32): i32 { return action(); }")
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let functionDeclaration name =
            projected.Declarations |> List.find (fun declaration -> declaration.Name = name)

        let parameterType name =
            match (functionDeclaration name).Shape with
            | FunctionDeclaration function' -> function'.Parameters.Head.TypeKey
            | _ -> failwith "expected function declaration"

        let callable (declarations: DeclarationContract list) key =
            match (declarations |> List.find (_.DeclarationKey >> (=) key)).Shape with
            | TypeDeclaration({ Kind = CallableTypeContract contract } as type') -> type', contract
            | _ -> failwith "expected callable type declaration"

        let plain = parameterType "Plain"
        let marked = parameterType "Marked"
        Assert.NotEqual(plain, marked)

        let plainType, plainContract = callable projected.Declarations plain
        let markedType, markedContract = callable projected.Declarations marked
        Assert.False(plainContract.MustDrop)
        Assert.True(markedContract.MustDrop)
        Assert.False(plainType.MustDropRoot)
        Assert.True(markedType.MustDropRoot)
        Assert.True(plainType.MoveOnlyRoot)
        Assert.True(markedType.MoveOnlyRoot)

        let path =
            Path.Combine(Path.GetTempPath(), $"buk-callable-permission-{Guid.NewGuid():N}.bki")

        try
            Projection.emit ProjectionFixture.trust path projected
            |> ProjectionFixture.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> ProjectionFixture.get

            let imported =
                Service.compileSourceFree
                    [ (functionDeclaration "Plain").DeclarationKey
                      (functionDeclaration "Marked").DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            let importedType, importedContract = callable imported.Contracts marked
            Assert.True(importedContract.MustDrop)
            Assert.True(importedType.MustDropRoot)
            let _, importedPlain = callable imported.Contracts plain
            Assert.False(importedPlain.MustDrop)

            // B8: source-free hover names a projected callable type by its structural key,
            // which carries the permission (the marked and unmarked keys differ above).
            let hover =
                Service.dependencyHover (functionDeclaration "Printed").DeclarationKey dependency
                |> Option.get

            let printed = parameterType "Printed"
            Assert.Contains($"take action: {StableKey.value printed}", hover)
            let _, printedContract = callable projected.Declarations printed
            Assert.True(printedContract.MustDrop)
        finally
            if File.Exists path then
                File.Delete path

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "SemanticCore")>]
    member _.``source type nesting retains its admitted boundary``() =
        let nested = [ 1..256 ] |> List.fold (fun current _ -> $"Layer[{current}]") "i32"

        let source =
            $"module Target.Chain; struct Layer[T] {{ Value: T; }} func Observe(value: {nested}): i32 {{ return 42; }}"

        source
        |> Helpers.parse
        |> Binding.bindModule (SemanticContext.create ())
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "SemanticCore")>]
    member _.``excessive source type nesting fails closed``() =
        let context = SemanticContext.create ()

        let nested = [ 1..257 ] |> List.fold (fun current _ -> $"Layer[{current}]") "i32"

        let source =
            $"module Target.Chain; struct Layer[T] {{ Value: T; }} func Observe(value: {nested}): i32 {{ return 42; }}"

        match source |> Helpers.parse |> Binding.bindModule context with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM078")
        | Ok _ -> failwith "excessive source type nesting reached semantic binding"

    [<Fact; Trait("Category", "Projection")>]
    member _.``bound generic capsule closes over a private helper``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Generic; func Private[T](value: T): T requires T: Copy { return value; } export func Map[T](value: T): T requires T: Copy { return Private[T](value); }")
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let map =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Map")

        let capsuleHash = map.GenericCapsule |> Option.get

        let capsule =
            projected.Generics |> List.find (fun capsule -> capsule.Hash = capsuleHash)

        let helper =
            capsule.Definitions
            |> List.find (fun definition -> definition.DefinitionKey <> capsule.DefinitionKey)

        let application =
            capsule.Applications
            |> List.find (fun application -> application.TemplateKey = helper.DefinitionKey)

        Assert.Contains(capsule.PrivateClosure, fun key -> key = helper.DefinitionKey)
        Assert.Contains(capsule.PrivateClosure, fun key -> key = application.ApplicationKey)

        Assert.Contains(
            capsule.Definitions.Head.Body.Head.Children,
            fun node -> node.Kind = "call" && node.Keys = [ application.ApplicationKey ]
        )

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Architecture")>]
    member _.``generic capsule closes a long reverse dependency chain once``() =
        let depth = 32

        let helpers =
            [ 0..depth ]
            |> List.map (fun index ->
                if index = depth then
                    $"func Private{index}[T](value: T): T requires T: Copy {{ return value; }}"
                else
                    $"func Private{index}[T](value: T): T requires T: Copy {{ return Private{index + 1}[T](value); }}")
            |> String.concat " "

        let context = SemanticContext.create ()

        let bound =
            $"module Model.Generic; {helpers} export func Map[T](value: T): T requires T: Copy {{ return Private0[T](value); }}"
            |> Encoding.UTF8.GetBytes
            |> Text.admit (SourceFileId.create 907)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let capsule = projected.Generics |> List.exactlyOne
        Assert.Equal(depth + 2, capsule.Definitions.Length)
        Assert.True(capsule.PrivateClosure.Length >= depth + 1)

    [<Fact;
      Trait("Category", "Projection");
      HostileTestId("PROJ-PROTOCOL-FORGERY");
      HostileTestId("ERGO-CANONICAL-PROTOCOL-PATH");
      PrimitiveFamilyEvidence("protocols", "projection-forgery-denial", "PROJ-PROTOCOL-FORGERY")>]
    member _.``bound Iterator relation projects as exact authenticated conformance fact``() =
        let context = SemanticContext.create ()
        let package = ProjectionFixture.key "Buk.Std.Kernel"

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Std.Kernel; export union Never {} export union Option[T] { None, Some(T) } export struct Item { Value: i32; } export interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } export struct Cursor { Current: Item; func Next(change self): Option[Item] [relation result.Some = .ExclusiveUntilChange(self)] { return Option[Item].Some(self.Current); } } conform Cursor to Iterator;")
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let relationHash =
            projected.Conformances.Head.AssociatedItems
            |> List.pick (function
                | "ItemRelation", AssociatedRelationContract hash -> Some hash
                | _ -> None)

        let descriptor =
            projected.Relations
            |> List.find (fun relation -> relation.Hash = relationHash)
            |> _.Descriptor

        Assert.Equal(RelationDescriptor.exclusiveLend, descriptor)

        Assert.Equal<string list>(
            [ "Item"; "Error"; "ItemRelation" ],
            projected.Conformances.Head.AssociatedItems |> List.map fst
        )

        let interfaceContract =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Iterator")

        match interfaceContract.Shape with
        | InterfaceDeclaration contract ->
            Assert.Contains(contract.Methods, fun method' -> method'.Name = "Next")
            Assert.Contains(contract.AssociatedRelations, fun (name, _) -> name = "ItemRelation")
        | _ -> failwith "expected interface contract"

        Assert.Single(interfaceContract.Relations) |> ignore

        let protocolKeys =
            [ yield!
                  BuiltinProtocolIdentity.all
                  |> List.map (fst >> BuiltinProtocolIdentity.stableKey)
              yield!
                  AuthenticatedProtocolIdentity.all
                  |> List.map AuthenticatedProtocolIdentity.stableKey ]

        let forgedTemplate =
            (ProjectionFixture.input ()).Declarations
            |> List.find (_.DeclarationKey >> (=) ProjectionFixture.iterator)

        for key in protocolKeys do
            let path = Path.Combine(Path.GetTempPath(), $"buk-protocol-{Guid.NewGuid():N}.bki")

            try
                let input = ProjectionFixture.input ()

                let forged =
                    { forgedTemplate with
                        DeclarationKey = ProjectionFixture.key key
                        Name = "Forged" }

                match
                    Projection.emit
                        ProjectionFixture.trust
                        path
                        { input with
                            Declarations = input.Declarations @ [ forged ] }
                with
                | Error(VerificationFailed _) -> ()
                | other -> failwithf "forged protocol identity %s reached projection: %A" key other
            finally
                if File.Exists path then
                    File.Delete path

        let root =
            Path.Combine(Path.GetTempPath(), "buk-iterator-inference-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let bundlePath = Path.Combine(root, "iteration.bki")

            Projection.emit ProjectionFixture.trust bundlePath projected
            |> ProjectionFixture.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency ProjectionFixture.verifier package ProjectionFixture.cohort bundlePath
                |> ProjectionFixture.get

            let selected =
                projected.Declarations
                |> List.filter (fun declaration ->
                    [ "Never"; "Option"; "Item"; "Iterator"; "Cursor" ]
                    |> List.contains declaration.Name)
                |> List.map _.DeclarationKey

            let sourceFree =
                Service.compileSourceFree selected dependency |> ProjectionFixture.get

            let conformance = Assert.Single(sourceFree.Conformances)

            Assert.Equal<string list>([ "Error"; "Item"; "ItemRelation" ], conformance.AssociatedItems |> List.map fst)

            Assert.Single(conformance.MemberBindings) |> ignore
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``generic Iterator forwarding projects its symbolic interface dependency``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Iteration; export view struct Item { Value: i32; } export interface Iterator { relation ItemRelation = .Independent; func Next(change self): Item [applies(Self.ItemRelation, result, self)]; } export struct Cursor { Current: Item; func Next(change self): Item [relation result = .ExclusiveUntilChange(self)] { return self.Current; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; } export func Forward[T](change value: T): Item requires T: Iterator { return T.Next(change value); }")
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let forward = projected.Declarations |> List.find (_.Name >> (=) "Forward")

        let capsule =
            projected.Generics
            |> List.find (_.Hash >> (=) (forward.GenericCapsule |> Option.get))

        let definition =
            capsule.Definitions |> List.find (_.DefinitionKey >> (=) forward.DeclarationKey)

        let rec flatten node =
            node :: (node.Children |> List.collect flatten)

        let call =
            definition.Body
            |> List.collect flatten
            |> List.find (_.Kind >> (=) "interface-call")

        let iterator = projected.Declarations |> List.find (_.Name >> (=) "Iterator")

        match iterator.Shape with
        | InterfaceDeclaration contract ->
            let next = Assert.Single(contract.Methods)
            Assert.Single(next.RelationApplications) |> ignore
            Assert.Contains(iterator.DeclarationKey, call.Keys)
            Assert.Contains(next.MemberKey, call.Keys)
        | _ -> failwith "expected Iterator interface"

        Assert.DoesNotContain(
            projected.Conformances.Head.AssociatedItems,
            fun (_, item) ->
                match item with
                | AssociatedRelationContract hash ->
                    projected.Relations
                    |> List.find (_.Hash >> (=) hash)
                    |> _.Descriptor
                    |> (=) RelationDescriptor.independent
                | _ -> false
        )

    [<Fact; Trait("Category", "Projection")>]
    member _.``selected generic definition retains authenticated facts and recipient identities``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let capsule =
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Result.bind (Projection.loadGeneric ProjectionFixture.generic.Hash ProjectionFixture.cohort)
                |> ProjectionFixture.get

            let selected =
                Projection.selectDefinition capsule ProjectionFixture.map
                |> ProjectionFixture.get

            let original = Projection.selectedDefinitionFacts selected

            let copiedDefinition =
                { original with
                    Body = ProjectionFixture.genericReturn 99 }

            let copiedCapsule =
                { Projection.capsuleFacts capsule with
                    Definitions = [ copiedDefinition ] }

            Assert.NotEqual<GenericHirNode list>(original.Body, copiedCapsule.Definitions.Head.Body)
            Assert.Equal<GenericDefinition>(original, Projection.selectedDefinitionFacts selected)

            Assert.Equal<GenericDefinition>(
                original,
                Projection.selectDefinition capsule ProjectionFixture.map
                |> ProjectionFixture.get
                |> Projection.selectedDefinitionFacts
            )

            match Projection.selectDefinition capsule ProjectionFixture.cell with
            | Error(VerificationFailed message) -> Assert.Contains("does not contain definition", message)
            | result -> failwithf "expected wrong definition key rejection, got %A" result

            let rehydrate skip =
                let mutable context = Helpers.semanticContext ()

                for _ in 1..skip do
                    context <- SemanticContext.addFunction context |> snd
                    context <- SemanticContext.addLocal context |> snd

                let target, next = SemanticContext.addFunction context
                context <- next
                let returnLocal, next = SemanticContext.addLocal context
                context <- next
                let mutable localAllocations = 0

                let body, unsafeCalls =
                    Projection.rehydrateGenericBody
                        selected
                        (fun key ->
                            let builtins = SemanticContext.builtins context

                            if key = ProjectionFixture.key "buk.builtin/i32" then
                                Some builtins.I32
                            elif key = ProjectionFixture.key "buk.builtin/Unit" then
                                Some builtins.Unit
                            else
                                None)
                        (fun key ->
                            if key = ProjectionFixture.privateMap then
                                Some target
                            else
                                None)
                        (fun _ -> None)
                        (fun _ -> None)
                        (fun _ -> None)
                        (fun () ->
                            localAllocations <- localAllocations + 1
                            returnLocal)
                        (fun () -> failwith "fixture has no cleanup ordinal")
                        []
                    |> ProjectionFixture.get

                Assert.Empty unsafeCalls
                Assert.Equal(1, localAllocations)

                match body with
                | [ HirReturn(actualLocal, { Kind = HirCall(actualTarget, _, _, []) }, _) ] ->
                    Assert.Equal(returnLocal, actualLocal)
                    Assert.Equal(target, actualTarget)
                | result -> failwithf "authenticated call body was replaced: %A" result

                target, returnLocal

            let firstTarget, firstLocal = rehydrate 0
            let secondTarget, secondLocal = rehydrate 1
            Assert.NotEqual(firstTarget, secondTarget)
            Assert.NotEqual(firstLocal, secondLocal))

    [<Fact; Trait("Category", "Projection")>]
    member _.``generic definition selection cannot use an unrelated authenticated capsule``() =
        ProjectionFixture.withBundle (fun root bundlePath ->
            let load path hash =
                Projection.openBundle path
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Result.bind (Projection.loadGeneric hash ProjectionFixture.cohort)
                |> ProjectionFixture.get

            let original = load bundlePath ProjectionFixture.generic.Hash

            Projection.selectDefinition original ProjectionFixture.privateMap
            |> ProjectionFixture.get
            |> ignore

            let unrelated =
                Projection.executableGenericCapsule
                    ProjectionFixture.map
                    (ProjectionFixture.key "model/core/map.independent-body")
                    []
                    [ ProjectionFixture.relation.Hash ]
                    ProjectionFixture.cohort
                    [ { ProjectionFixture.generic.Definitions.Head with
                          Body = ProjectionFixture.genericReturn 7 } ]
                    []

            let path = Path.Combine(root, "unrelated.bki")

            Projection.emit
                ProjectionFixture.trust
                path
                { ProjectionFixture.input () with
                    Declarations = ProjectionFixture.declarations ProjectionFixture.relation.Hash unrelated.Hash
                    Generics = [ unrelated ] }
            |> ProjectionFixture.get
            |> ignore

            let capsule = load path unrelated.Hash

            match Projection.selectDefinition capsule ProjectionFixture.privateMap with
            | Error(VerificationFailed message) -> Assert.Contains("does not contain definition", message)
            | result -> failwithf "unrelated capsule supplied another capsule's definition: %A" result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``generic capsule closes over private semantic dependencies and target remains separate``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let verified =
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> ProjectionFixture.get

            let capsule =
                Projection.loadGeneric ProjectionFixture.generic.Hash ProjectionFixture.cohort verified
                |> ProjectionFixture.get
                |> Projection.capsuleFacts

            Assert.Equal<StableKey list>([ ProjectionFixture.privateMap ], capsule.PrivateClosure)

            let overlay =
                Projection.loadTarget ProjectionFixture.target.Hash ProjectionFixture.target.Triple verified
                |> ProjectionFixture.get

            Assert.Equal(64, overlay.PointerBits)

            let otherTriple =
                if ProjectionFixture.target.Triple = "x86_64-pc-windows-msvc" then
                    "x86_64-unknown-linux-gnu"
                else
                    "x86_64-pc-windows-msvc"

            match Projection.loadTarget ProjectionFixture.target.Hash otherTriple verified with
            | Error(WrongTarget _) -> ()
            | result -> failwithf "expected wrong-target companion rejection, got %A" result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects a target overlay without exact public type coverage``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-overlay-" + Guid.NewGuid().ToString("N"))

        let path = Path.Combine(root, "model.bki")
        Directory.CreateDirectory root |> ignore

        try
            let extra = ProjectionFixture.key "model/core/type/extra"

            let extraDeclaration =
                { DeclarationKey = extra
                  ConstantParameters = []
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Extra"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = []
                          Constraints = []
                          Representation = None
                          Sealed = false
                          InlineOpaque = false
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = []
                          IntegerRepresentation = None }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let input = ProjectionFixture.input ()

            match
                Projection.emit
                    ProjectionFixture.trust
                    path
                    { input with
                        Declarations = input.Declarations @ [ extraDeclaration ] }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI218", message)
            | result -> failwithf "expected target coverage rejection, got %A" result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``bundle bytes are deterministic and tooling edits preserve the public contract``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-stability-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let firstPath = Path.Combine(root, "first.bki")
            let secondPath = Path.Combine(root, "second.bki")
            let toolingPath = Path.Combine(root, "tooling.bki")
            let genericPath = Path.Combine(root, "generic.bki")
            let input = ProjectionFixture.input ()

            let first =
                Projection.emit ProjectionFixture.trust firstPath input |> ProjectionFixture.get

            let second =
                Projection.emit ProjectionFixture.trust secondPath input
                |> ProjectionFixture.get

            let changedTooling =
                Projection.toolingCompanion [ ProjectionFixture.cell, "updated documentation only" ]

            let toolingOnly =
                Projection.emit
                    ProjectionFixture.trust
                    toolingPath
                    { input with
                        Tooling = Some changedTooling }
                |> ProjectionFixture.get

            let changedGeneric =
                Projection.executableGenericCapsule
                    ProjectionFixture.map
                    (ProjectionFixture.key "model/core/map.changed-body")
                    [ ProjectionFixture.privateMap ]
                    [ ProjectionFixture.relation.Hash ]
                    ProjectionFixture.cohort
                    ProjectionFixture.generic.Definitions
                    ProjectionFixture.generic.Applications

            let changedDeclarations =
                input.Declarations
                |> List.map (fun declaration ->
                    if declaration.DeclarationKey = ProjectionFixture.map then
                        { declaration with
                            GenericCapsule = Some changedGeneric.Hash }
                    else
                        declaration)

            let genericOnly =
                Projection.emit
                    ProjectionFixture.trust
                    genericPath
                    { input with
                        Declarations = changedDeclarations
                        Generics = [ changedGeneric ] }
                |> ProjectionFixture.get

            Assert.Equal<byte array>(File.ReadAllBytes firstPath, File.ReadAllBytes secondPath)
            Assert.Equal(first, second)
            Assert.Equal(first, toolingOnly)
            Assert.Equal(first, genericOnly)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``generic companion rejects an unavailable relation input locally``() =
        let missingRelation = ContentHash.ofString "not-in-bundle"

        let generic =
            Projection.executableGenericCapsule
                ProjectionFixture.map
                (ProjectionFixture.key "model/core/map.bad-body")
                [ ProjectionFixture.privateMap ]
                [ missingRelation ]
                ProjectionFixture.cohort
                ProjectionFixture.generic.Definitions
                ProjectionFixture.generic.Applications

        let input = ProjectionFixture.input ()

        let declarations =
            input.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = ProjectionFixture.map then
                    { declaration with
                        GenericCapsule = Some generic.Hash }
                else
                    declaration)

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-generic-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bundlePath = Path.Combine(root, "model.bki")

        try
            Projection.emit
                ProjectionFixture.trust
                bundlePath
                { input with
                    Declarations = declarations
                    Generics = [ generic ] }
            |> ProjectionFixture.get
            |> ignore

            let verified =
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> ProjectionFixture.get

            match Projection.loadGeneric generic.Hash ProjectionFixture.cohort verified with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected local missing-relation rejection, got %A" result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``emission rejects duplicate sections and invalid target layouts``() =
        let input = ProjectionFixture.input ()

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-target-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "duplicate.bki"))
                    { input with
                        Relations = input.Relations @ input.Relations }
            with
            | Error(Malformed _) -> ()
            | result -> failwithf "expected duplicate-section rejection, got %A" result

            let duplicateTriple =
                Projection.targetOverlay ProjectionFixture.target.Triple 32 ProjectionFixture.target.Layouts

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "duplicate-triple.bki"))
                    { input with
                        Targets = [ ProjectionFixture.target; duplicateTriple ] }
            with
            | Error(VerificationFailed problem) -> Assert.Contains("BKI207", problem)
            | result -> failwithf "expected duplicate-target rejection, got %A" result

            let invalid =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    [ ProjectionFixture.cell, { Size = 4; Alignment = 3 } ]

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "invalid-layout.bki"))
                    { input with Targets = [ invalid ] }
            with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected invalid-layout rejection, got %A" result

            let missing = Projection.targetOverlay "x86_64-pc-windows-msvc" 64 []

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "missing-layout.bki"))
                    { input with Targets = [ missing ] }
            with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected missing-layout rejection, got %A" result

            let extra =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                      ProjectionFixture.key "model/core/type/extra", { Size = 4; Alignment = 4 } ]

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "extra-layout.bki"))
                    { input with Targets = [ extra ] }
            with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected extra-layout rejection, got %A" result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``authenticated semantic strings cannot mint unknown compiler facts``() =
        let input = ProjectionFixture.input ()

        let forged =
            input.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = ProjectionFixture.cell then
                    { declaration with
                        Shape =
                            TypeDeclaration
                                { Kind = OpaqueContract(ProjectionFixture.key "model/core/type/missing")
                                  GenericParameters = []
                                  Constraints = []
                                  Representation = None
                                  Sealed = false
                                  InlineOpaque = false
                                  MoveOnlyRoot = false
                                  MustDropRoot = false
                                  NoSendRoot = false
                                  NoSuspendRoot = false
                                  Fields = []
                                  Cases = []
                                  IntegerRepresentation = None } }
                else
                    declaration)

        let path =
            Path.Combine(Path.GetTempPath(), "buk-projection-forged-" + Guid.NewGuid().ToString("N") + ".bki")

        try
            match Projection.emit ProjectionFixture.trust path { input with Declarations = forged } with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "expected semantic-domain rejection, got %A" result
        finally
            if File.Exists path then
                File.Delete path

    [<Fact; Trait("Category", "Projection")>]
    member _.``semantic API diff separates public contract channels``() =
        let before =
            ProjectionFixture.declarations ProjectionFixture.relation.Hash ProjectionFixture.generic.Hash

        let after =
            before
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = ProjectionFixture.next then
                    match declaration.Shape with
                    | FunctionDeclaration callable ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { callable with
                                        Parameters =
                                            callable.Parameters |> List.map (fun value -> { value with Mode = Take })
                                        ResultType = ProjectionFixture.key "buk.builtin/bool"
                                        FailureType = Some(ProjectionFixture.key "buk.builtin/i32")
                                        Execution = SelectableContract }
                            Relations = [] }
                    | _ -> declaration
                else
                    declaration)

        match Projection.semanticDiff before after with
        | [ Changed(key, channels) ] ->
            Assert.Equal(ProjectionFixture.next, key)
            Assert.Equal<string list>([ "signature"; "ownership"; "failure"; "execution"; "relation" ], channels)
        | changes -> failwithf "unexpected API diff: %A" changes

        let sealedChanged =
            before
            |> List.map (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration type' ->
                    { declaration with
                        Shape = TypeDeclaration { type' with Sealed = not type'.Sealed } }
                | _ -> declaration)

        match Projection.semanticDiff before sealedChanged with
        | [ Changed(_, [ "signature" ]) ] -> ()
        | changes -> failwithf "sealedness API diff was not reported: %A" changes

        let changeNext update =
            before
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = ProjectionFixture.next then
                    match declaration.Shape with
                    | FunctionDeclaration callable ->
                        { declaration with
                            Shape = FunctionDeclaration(update callable) }
                    | _ -> declaration
                else
                    declaration)

        for changed in
            [ changeNext (fun callable ->
                  { callable with
                      NonBlocking = not callable.NonBlocking })
              changeNext (fun callable ->
                  { callable with
                      UnsafeCallerObligation = not callable.UnsafeCallerObligation }) ] do
            match Projection.semanticDiff before changed with
            | [ Changed(key, [ "signature" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
            | changes -> failwithf "unexpected callable-signature API diff: %A" changes

        let accessChanged =
            changeNext (fun callable ->
                { callable with
                    Accesses =
                        [ { AccessKind = AccessLook
                            Target = { Root = ReceiverRoot; Path = [] } } ] })

        match Projection.semanticDiff before accessChanged with
        | [ Changed(key, [ "access" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
        | changes -> failwithf "unexpected access API diff: %A" changes

        let dispositionChanged =
            after
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = ProjectionFixture.next then
                    match declaration.Shape with
                    | FunctionDeclaration callable ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { callable with
                                        TakeFailureDispositions = [ 0, [ CommittedContract ProjectionFixture.map ] ] } }
                    | _ -> declaration
                else
                    declaration)

        match Projection.semanticDiff after dispositionChanged with
        | [ Changed(key, [ "failure" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
        | changes -> failwithf "unexpected disposition API diff: %A" changes

        let lockOrderChanged =
            before
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = ProjectionFixture.next then
                    match declaration.Shape with
                    | FunctionDeclaration callable ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { callable with
                                        LockOrder =
                                            LockOrderSummary.create [ { Root = ReceiverRoot; Path = [] } ] [] false } }
                    | _ -> declaration
                else
                    declaration)

        match Projection.semanticDiff before lockOrderChanged with
        | [ Changed(key, [ "concurrency" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
        | changes -> failwithf "unexpected lock-order API diff: %A" changes

        match
            Projection.semanticDiff
                before
                (changeNext (fun callable ->
                    { callable with
                        CompilerPrimitive = Some SuspendExecution }))
        with
        | [ Changed(key, [ "execution" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
        | changes -> failwithf "unexpected compiler-primitive API diff: %A" changes

        match
            Projection.semanticDiff
                before
                (changeNext (fun callable ->
                    { callable with
                        ConcurrencyPrimitive = Some MutexAcquire }))
        with
        | [ Changed(key, [ "concurrency" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
        | changes -> failwithf "unexpected concurrency-primitive API diff: %A" changes

        let beforeConformance = (ProjectionFixture.input ()).Conformances

        let afterConformance =
            beforeConformance
            |> List.map (fun conformance ->
                { conformance with
                    AssociatedItems =
                        conformance.AssociatedItems
                        |> List.map (fun (name, item) ->
                            if name = "ItemRelation" then
                                name, AssociatedRelationContract(ContentHash.ofString "changed-relation")
                            else
                                name, item) })

        match Projection.semanticPackageDiff before [] beforeConformance before [] afterConformance with
        | [ Changed(key, [ "conformance" ]) ] -> Assert.Equal(beforeConformance.Head.ConformanceKey, key)
        | changes -> failwithf "unexpected conformance API diff: %A" changes

        let typeText = Projection.synthesizeDeclaration [] [] before.Head
        let interfaceText = Projection.synthesizeDeclaration [] [] before[1]
        Assert.Contains("Value: i32", typeText)
        Assert.Contains("ItemRelation", interfaceText)
        Assert.Contains("change", interfaceText)
        Assert.Contains("effects[", interfaceText)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Architecture")>]
    member _.``projection tooling renders near-budget fixed-array chains without recursion``() =
        let mutable element = ProjectionFixture.key "buk.builtin/u8"

        let arrays =
            [ for index in 1..12000 do
                  let key = ProjectionFixture.key $"model/core/type/deep-array-{index}"

                  yield
                      { TypeKey = key
                        ElementTypeKey = element
                        Length = KnownExtentContract(uint64 index) }

                  element <- key ]

        let declaration =
            { DeclarationKey = ProjectionFixture.key "model/core/type/deep-array-holder"
              ConstantParameters = []
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "DeepArrayHolder"
              Shape =
                TypeDeclaration
                    { Kind = StructContract
                      GenericParameters = []
                      Constraints = []
                      Representation = None
                      Sealed = false
                      InlineOpaque = false
                      MoveOnlyRoot = false
                      MustDropRoot = false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      Fields = [ { Name = "Value"; TypeKey = element } ]
                      Cases = []
                      IntegerRepresentation = None }
              Relations = []
              GenericCapsule = None
              CodeSymbol = None }

        let rendered = Projection.synthesizeDeclaration arrays [] declaration
        Assert.Contains("u8", rendered)
        Assert.Equal(12000, rendered |> Seq.filter ((=) '[') |> Seq.length)

    [<Fact; Trait("Category", "Projection")>]
    member _.``semantic index rejects duplicate identities and cyclic type applications``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-index-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let input = ProjectionFixture.input ()

            let duplicate =
                { input with
                    Declarations = input.Declarations @ [ input.Declarations.Head ] }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "duplicate.bki")) duplicate with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected duplicate identity rejection, got %A" result

            let forgedCleanup =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = ProjectionFixture.next then
                                match declaration.Shape with
                                | FunctionDeclaration callable ->
                                    { declaration with
                                        Shape =
                                            FunctionDeclaration
                                                { callable with
                                                    IsCleanup = true
                                                    Parameters =
                                                        callable.Parameters
                                                        |> List.mapi (fun index parameter ->
                                                            if index = 0 then
                                                                { parameter with
                                                                    Role = UsingCapability }
                                                            else
                                                                parameter) } }
                                | _ -> declaration
                            else
                                declaration) }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "cleanup.bki")) forgedCleanup with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected forged cleanup rejection, got %A" result

            let forgedAssociatedConst =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration interface' ->
                                { declaration with
                                    Shape =
                                        InterfaceDeclaration
                                            { interface' with
                                                AssociatedConsts =
                                                    [ "Limit",
                                                      ProjectionFixture.key "foreign/Absent",
                                                      Some(UnsignedConstantContract 1UL) ] } }
                            | _ -> declaration) }

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "associated-const.bki"))
                    forgedAssociatedConst
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected forged associated const rejection, got %A" result

            let forgedConformanceConst =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration interface' ->
                                { declaration with
                                    Shape =
                                        InterfaceDeclaration
                                            { interface' with
                                                AssociatedConsts =
                                                    [ "Flag",
                                                      ProjectionFixture.key "buk.builtin/bool",
                                                      Some(BooleanConstantContract false) ] } }
                            | _ -> declaration)
                    Conformances =
                        input.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedItems =
                                    ("Flag", AssociatedConstContract(Int32ConstantContract 1))
                                    :: conformance.AssociatedItems }) }

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "conformance-const.bki"))
                    forgedConformanceConst
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected forged conformance const rejection, got %A" result

            let aliasedSymbol =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration interface' ->
                                { declaration with
                                    Shape =
                                        InterfaceDeclaration
                                            { interface' with
                                                SelfTypeKey = ProjectionFixture.key "buk.builtin/i32" } }
                            | _ -> declaration) }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "symbol-alias.bki")) aliasedSymbol with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected interface symbol alias rejection, got %A" result

            let parameter = ProjectionFixture.key "model/core/interface/iterator/parameter/T"
            let associated = ProjectionFixture.key "model/core/interface/iterator/associated/A"

            let cyclicSubstitution =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration interface' ->
                                { declaration with
                                    Shape =
                                        InterfaceDeclaration
                                            { interface' with
                                                GenericParameters = [ "T", parameter ]
                                                AssociatedTypes =
                                                    interface'.AssociatedTypes @ [ "A", associated, None ] } }
                            | _ -> declaration)
                    Conformances =
                        input.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                InterfaceArguments = [ associated ]
                                AssociatedItems =
                                    ("A", AssociatedTypeContract parameter) :: conformance.AssociatedItems }) }

            match
                Projection.verifyConformanceSemantics
                    (fun hash ->
                        cyclicSubstitution.Relations
                        |> List.tryFind (fun relation -> relation.Hash = hash)
                        |> Option.map _.Descriptor)
                    cyclicSubstitution.Declarations
                    cyclicSubstitution.TypeApplications
                    cyclicSubstitution.FixedArrays
                    Map.empty
                    []
                    cyclicSubstitution.Conformances
                    cyclicSubstitution.Conformances.Head
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI202", message)
            | result -> failwithf "expected conformance substitution cycle rejection, got %A" result

            let conformanceChain count cyclic =
                let keys =
                    List.init count (fun index -> ProjectionFixture.key $"model/core/associated/Chain{index}")

                let names = List.init count (fun index -> $"Chain{index}")

                let declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | InterfaceDeclaration interface' ->
                            { declaration with
                                Shape =
                                    InterfaceDeclaration
                                        { interface' with
                                            AssociatedTypes =
                                                interface'.AssociatedTypes
                                                @ (List.zip names keys |> List.map (fun (name, key) -> name, key, None))
                                            Methods =
                                                interface'.Methods
                                                |> List.map (fun method' -> { method' with ResultType = keys.Head }) } }
                        | _ -> declaration)

                let items =
                    List.mapi
                        (fun index name ->
                            let replacement =
                                if index = count - 1 then
                                    if cyclic then
                                        keys.Head
                                    else
                                        ProjectionFixture.key "buk.builtin/i32"
                                else
                                    keys[index + 1]

                            name, AssociatedTypeContract replacement)
                        names

                declarations,
                { input.Conformances.Head with
                    AssociatedItems = input.Conformances.Head.AssociatedItems @ items }

            let verifyChain count cyclic =
                let declarations, conformance = conformanceChain count cyclic

                Projection.verifyConformanceSemantics
                    (fun hash ->
                        input.Relations
                        |> List.tryFind (fun relation -> relation.Hash = hash)
                        |> Option.map _.Descriptor)
                    declarations
                    input.TypeApplications
                    input.FixedArrays
                    Map.empty
                    []
                    [ conformance ]
                    conformance

            verifyChain 12000 false |> ProjectionFixture.get |> ignore

            for count, cyclic in [ 12000, true; 16385, false ] do
                match verifyChain count cyclic with
                | Error(VerificationFailed message) -> Assert.StartsWith("BKI202", message)
                | other -> failwithf "expected bounded conformance substitution rejection, got %A" other

            let arrayParameter =
                ProjectionFixture.key "model/core/interface/iterator/parameter/ArrayItem"

            let i32 = ProjectionFixture.key "buk.builtin/i32"

            let symbolicArray =
                { TypeKey = Projection.fixedArrayKey arrayParameter (KnownExtentContract 1UL)
                  ElementTypeKey = arrayParameter
                  Length = KnownExtentContract(1UL) }

            let concreteArray =
                { TypeKey = Projection.fixedArrayKey i32 (KnownExtentContract 1UL)
                  ElementTypeKey = i32
                  Length = KnownExtentContract(1UL) }

            let arrayDeclarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | InterfaceDeclaration interface' ->
                        { declaration with
                            Shape =
                                InterfaceDeclaration
                                    { interface' with
                                        GenericParameters = [ "T", arrayParameter ]
                                        Methods =
                                            interface'.Methods
                                            |> List.map (fun method' ->
                                                { method' with
                                                    Parameters =
                                                        method'.Parameters
                                                        @ [ { Name = "value"
                                                              Role = Ordinary
                                                              Mode = Take
                                                              TypeKey = symbolicArray.TypeKey } ] }) } }
                    | FunctionDeclaration callable when declaration.DeclarationKey = ProjectionFixture.next ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { callable with
                                        Parameters =
                                            callable.Parameters
                                            @ [ { Name = "value"
                                                  Role = Ordinary
                                                  Mode = Take
                                                  TypeKey = concreteArray.TypeKey } ] } }
                    | _ -> declaration)

            Projection.verifyConformanceSemantics
                (fun hash ->
                    input.Relations
                    |> List.tryFind (fun relation -> relation.Hash = hash)
                    |> Option.map _.Descriptor)
                arrayDeclarations
                input.TypeApplications
                [ symbolicArray; concreteArray ]
                Map.empty
                []
                input.Conformances
                { input.Conformances.Head with
                    InterfaceArguments = [ i32 ] }
            |> ProjectionFixture.get
            |> ignore

            let left = ProjectionFixture.key "model/core/type-application/left"
            let right = ProjectionFixture.key "model/core/type-application/right"
            let chainTemplate = ProjectionFixture.key "model/core/type/Chain"
            let chainParameter = ProjectionFixture.key "model/core/type/Chain/parameter/T"

            let chainDeclaration =
                { DeclarationKey = chainTemplate
                  ConstantParameters = []
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Chain"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = [ "T", chainParameter ]
                          Constraints = []
                          Representation = None
                          Sealed = false
                          InlineOpaque = false
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = []
                          IntegerRepresentation = None }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let cyclic =
                { input with
                    Declarations = chainDeclaration :: input.Declarations
                    TypeApplications =
                        [ { TypeKey = left
                            TemplateKey = chainTemplate
                            ArgumentKeys = [ right ]
                            HoleIndexes = [] }
                          { TypeKey = right
                            TemplateKey = chainTemplate
                            ArgumentKeys = [ left ]
                            HoleIndexes = [] } ] }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "cycle.bki")) cyclic with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected cyclic type application rejection, got %A" result

            let duplicateShape =
                let duplicate =
                    Projection.typeApplicationKey chainTemplate [ ProjectionFixture.key "buk.builtin/i32" ]

                { input with
                    Declarations = chainDeclaration :: input.Declarations
                    TypeApplications =
                        [ { TypeKey = duplicate
                            TemplateKey = chainTemplate
                            ArgumentKeys = [ ProjectionFixture.key "buk.builtin/i32" ]
                            HoleIndexes = [] }
                          { TypeKey = duplicate
                            TemplateKey = chainTemplate
                            ArgumentKeys = [ ProjectionFixture.key "buk.builtin/i32" ]
                            HoleIndexes = [] } ] }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "shape.bki")) duplicateShape with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected duplicate application shape rejection, got %A" result

            let chain =
                (0, ProjectionFixture.key "buk.builtin/i32")
                |> List.unfold (fun (index, argument) ->
                    if index = 12000 then
                        None
                    else
                        let key = Projection.typeApplicationKey chainTemplate [ argument ]

                        Some(
                            { TypeKey = key
                              TemplateKey = chainTemplate
                              ArgumentKeys = [ argument ]
                              HoleIndexes = [] },
                            (index + 1, key)
                        ))

            let acyclic =
                { input with
                    Declarations = chainDeclaration :: input.Declarations
                    TypeApplications = chain
                    Targets = [] }

            Projection.emit ProjectionFixture.trust (Path.Combine(root, "acyclic.bki")) acyclic
            |> ProjectionFixture.get
            |> ignore

            let overBudget =
                (0, ProjectionFixture.key "buk.builtin/i32")
                |> List.unfold (fun (index, argument) ->
                    if index = 16385 then
                        None
                    else
                        let key = Projection.typeApplicationKey chainTemplate [ argument ]

                        Some(
                            { TypeKey = key
                              TemplateKey = chainTemplate
                              ArgumentKeys = [ argument ]
                              HoleIndexes = [] },
                            (index + 1, key)
                        ))

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "over-budget.bki"))
                    { acyclic with
                        TypeApplications = overBudget }
            with
            | Error(VerificationFailed message) -> Assert.StartsWith("BKI504", message)
            | other -> failwithf "expected bounded public ABI graph rejection, got %A" other
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``imported applications distinguish conformance-owned const parameters from concrete arguments``() =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module Counts; export interface Policy { const Value: usize; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy { const Value: usize = N + 1; } export func Keep(value: Owner[2]): Owner[2] { return value; }"
                |> Binding.bindModule context
                |> Helpers.get

            let input =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let roots =
                input.Declarations
                |> List.filter (fun declaration -> List.contains declaration.Name [ "Owner"; "Policy"; "Keep" ])
                |> List.map _.DeclarationKey

            Assert.Equal(3, roots.Length)
            let path = Path.Combine(root, "conformance-const-import.bki")

            Projection.emit ProjectionFixture.trust path input
            |> ProjectionFixture.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> ProjectionFixture.get

            let compilation =
                Service.compileSourceFree roots dependency |> ProjectionFixture.get

            let conformance = Assert.Single compilation.Conformances
            let parameterKey, valueTypeKey = Assert.Single conformance.ConstantParameters
            Assert.Equal(ProjectionFixture.key (BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize), valueTypeKey)
            Assert.Equal<StableKey list>([ parameterKey ], conformance.GenericParameters)
            // The symbolic identity belongs only to the conformance, not to the
            // Owner declaration's distinct N or a function generic parameter.
            Assert.DoesNotContain<StableKey>(
                parameterKey,
                compilation.Contracts
                |> List.collect (fun declaration -> declaration.ConstantParameters |> List.map fst)
            )

            let target =
                compilation.TypeApplications
                |> List.find (fun application -> application.TypeKey = conformance.TargetTypeKey)

            let argumentKey = Assert.Single target.ArgumentKeys

            match
                (compilation.Contracts
                 |> List.find (fun item -> item.DeclarationKey = argumentKey))
                    .Shape
            with
            | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                Assert.Equal(valueTypeKey, term.ValueTypeKey)
                Assert.Equal(ScalarParameterContract parameterKey, term.Kind)
            | _ -> failwith "conformance argument lost its typed parameter recipe"

            let concreteKey =
                match
                    (compilation.Contracts
                     |> List.find (fun declaration -> declaration.Name = "Keep"))
                        .Shape
                with
                | FunctionDeclaration shape -> (Assert.Single shape.Parameters).TypeKey
                | _ -> failwith "Keep lost its concrete parameter contract"

            let concrete =
                compilation.TypeApplications
                |> List.find (fun application -> application.TypeKey = concreteKey)

            Assert.Equal(target.TemplateKey, concrete.TemplateKey)
            Assert.NotEqual<StableKey list>(target.ArgumentKeys, concrete.ArgumentKeys)

            let contracts: ImportedContractSet =
                { Contracts = compilation.Contracts
                  TypeApplications = compilation.TypeApplications
                  FixedArrays = compilation.FixedArrays
                  Conformances = compilation.Conformances
                  Relations = compilation.Relations
                  Generics = compilation.Generics
                  GenericAuthorities = compilation.GenericAuthorities
                  CanonicalDisjointFunctionKeys = Set.empty
                  Names = ImportedNameSelection.empty }

            let declarations =
                ImportedTypeCatalog.rehydrate (SemanticContext.create ()) compilation.Contracts

            let catalog = ImportedTypeCatalog.prepare [ declarations ] contracts Set.empty

            let prepared =
                ImportedDeclarations.prepare catalog contracts [] |> ProjectionFixture.get

            let imports = ImportedGenericHir.imports prepared
            let importedConformance = Assert.Single imports.Conformances
            let parameter = Assert.Single importedConformance.Parameters

            match parameter.Kind with
            | ConstKind valueType ->
                Assert.Equal((SemanticContext.builtins (ImportedGenericHir.context prepared)).USize, valueType)
            | other -> failwithf "import lost the conformance's exact ConstKind: %A" other

            let typeId key =
                ImportedTypeCatalog.tryType key catalog
                |> Option.defaultWith (fun () -> failwith "admitted application lost its semantic identity")

            let symbolicApplication =
                imports.TypeApplications
                |> List.find (fun application -> application.TypeId = typeId target.TypeKey)

            let argumentId = Assert.Single symbolicApplication.Arguments

            let argument =
                imports.ConstantArguments |> List.find (fun item -> item.TypeId = argumentId)

            Assert.Equal(ScalarParameter parameter.TypeId, argument.Term.Expression)
            Assert.False(symbolicApplication.Concrete)

            let concreteApplication =
                imports.TypeApplications
                |> List.find (fun application -> application.TypeId = typeId concrete.TypeKey)

            Assert.True(concreteApplication.Concrete))

    [<Fact; Trait("Category", "Projection")>]
    member _.``S04 API diff separates fulfillment selection from same target body edits``() =
        let project body inherent defaulted =
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context
            let implementation = if defaulted then $"{{ return {body}; }}" else ";"

            let source =
                $"module Selection; export interface Reader {{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] {implementation} }} export struct Owner {{ Value: i32; {inherent} }} conform Owner to Reader;"

            let bound =
                Helpers.parse source
                |> Binding.bindPackageModule "selection" None None None context
                |> Helpers.get

            let hir =
                Hir.lower { Module = bound; Main = None }
                |> Hir.verifyLibrary builtins
                |> Helpers.get

            Projection.projectModule
                (ProjectionFixture.key "selection")
                ProjectionCohort.current
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                None
            |> Helpers.get

        let before = project 11 "" true
        let bodyChanged = project 12 "" true

        let selectionChanged =
            project 11 "export func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 22; }" true

        let diff after =
            ProjectionApiDiff.semanticPackageDiff
                before.Declarations
                before.FixedArrays
                before.Conformances
                after.Declarations
                after.FixedArrays
                after.Conformances

        let first = Assert.Single before.Conformances
        let second = Assert.Single bodyChanged.Conformances
        Assert.Equal<ConformanceMemberBinding<StableKey> list>(first.MemberBindings, second.MemberBindings)
        Assert.Empty(diff bodyChanged)
        let changed = Assert.Single selectionChanged.Conformances
        Assert.Equal(DefaultFulfillment, (Assert.Single first.MemberBindings).Kind)
        Assert.Equal(InherentFulfillment, (Assert.Single changed.MemberBindings).Kind)
        Assert.NotEqual((Assert.Single first.MemberBindings).Target, (Assert.Single changed.MemberBindings).Target)

        Assert.Contains(
            diff selectionChanged,
            fun change ->
                match change with
                | Changed(key, details) ->
                    let prior = Assert.Single first.MemberBindings
                    let selected = Assert.Single changed.MemberBindings

                    let expected =
                        $"dispatch-selection:{StableKey.value selected.Slot}:DefaultFulfillment/{StableKey.value prior.Target}->InherentFulfillment/{StableKey.value selected.Target}"

                    key = first.ConformanceKey && List.contains expected details
                | _ -> false
        )

        let priorInherent =
            project 11 "export func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 22; }" false

        Assert.Equal<ConformanceMemberBinding<StableKey> list>(
            (Assert.Single priorInherent.Conformances).MemberBindings,
            (Assert.Single selectionChanged.Conformances).MemberBindings
        )
// Adding the default changes the interface API, but preserves the exact
// prior inherent target/kind. Do not assert the whole API diff is empty.
