// What this file is:
// Projection/.bki authenticity tests. `ProjectionHostileTests` is one xUnit collection in that domain.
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
type ProjectionHostileTests() =

    [<Theory;
      InlineData("unary.integer-counterfeit");
      InlineData("unary.integer-exact");
      Trait("Category", "Projection");
      Trait("Category", "NumericConversion")>]
    member _.``projected integer conversion preserves mode and rejects a hostile rewrite``(hostileKind: string) =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module model; export func Narrow[T](marker: T, value: u32): u8 { marker; return u8.Truncate(value); }"
                |> Binding.bindPackageModule "model" None None None context
                |> Helpers.get

            let preliminary =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            let target =
                Projection.publicAbiTypeKeys
                    preliminary.Declarations
                    preliminary.TypeApplications
                    preliminary.FixedArrays
                |> Set.toList
                |> List.map (fun key ->
                    let name = StableKey.value key

                    key,
                    if
                        name.EndsWith("/u8", StringComparison.Ordinal)
                        || name.EndsWith("/bool", StringComparison.Ordinal)
                    then
                        { Size = 1; Alignment = 1 }
                    elif
                        name.EndsWith("/u32", StringComparison.Ordinal)
                        || name.EndsWith("/i32", StringComparison.Ordinal)
                    then
                        { Size = 4; Alignment = 4 }
                    else
                        { Size = 0; Alignment = 1 })
                |> Projection.targetOverlay host.Triple 64

            let input =
                { preliminary with
                    Targets = [ target ] }

            let owner =
                input.Declarations |> List.find (fun declaration -> declaration.Name = "Narrow")

            let capsule =
                input.Generics
                |> List.find (fun capsule -> Some capsule.Hash = owner.GenericCapsule)

            let rec conversionNodes (node: GenericHirNode) =
                [ if node.Kind.StartsWith("unary.integer-", StringComparison.Ordinal) then
                      yield node
                  yield! node.Children |> List.collect conversionNodes ]

            let conversion =
                capsule.Definitions
                |> List.collect (fun definition -> definition.Body |> List.collect conversionNodes)
                |> Assert.Single

            Assert.Equal("unary.integer-truncate", conversion.Kind)

            let replace (capsule: GenericCapsule) =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = owner.DeclarationKey then
                                { declaration with
                                    GenericCapsule = Some capsule.Hash }
                            else
                                declaration)
                    Generics =
                        input.Generics
                        |> List.map (fun existing ->
                            if Some existing.Hash = owner.GenericCapsule then
                                capsule
                            else
                                existing) }

            let load name input =
                let path = Path.Combine(root, name + ".bki")

                Projection.emit ProjectionFixture.trust path input
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        path
                with
                | Error problem -> Error(sprintf "%A" problem)
                | Ok dependency ->
                    Service.compileSourceFreeConsumer
                        host
                        (SourceFileId.create 41)
                        (Encoding.UTF8.GetBytes
                            "module Main; export func Main(): i32 { let wide: u32 = 42; Narrow(false, wide); return 42; }")
                        [ owner.DeclarationKey ]
                        dependency
                    |> Result.mapError (sprintf "%A")

            let valid = Projection.rehashGenericCapsule capsule

            load "numeric-mode-valid" (replace valid) |> ProjectionFixture.get |> ignore

            let rec forge (node: GenericHirNode) =
                { node with
                    Kind =
                        if node.Kind = "unary.integer-truncate" then
                            hostileKind
                        else
                            node.Kind
                    Children = node.Children |> List.map forge }

            let forged =
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map forge }) }
                |> Projection.rehashGenericCapsule

            Assert.True(load ("numeric-mode-forged-" + hostileKind) (replace forged) |> Result.isError))

    [<Fact;
      Trait("Category", "Projection");
      HostileTestId("PROJ-AUTHENTICATED-TYPE-FORGERY");
      PrimitiveFamilyEvidence("semantic-support-types", "projection-forgery-denial", "PROJ-AUTHENTICATED-TYPE-FORGERY");
      PrimitiveFamilyEvidence("atomic-support-types", "projection-forgery-denial", "PROJ-AUTHENTICATED-TYPE-FORGERY")>]
    member _.``projection rejects forged authenticated source type shapes``() =
        let render identity =
            let key = AuthenticatedTypeIdentity.stableKey identity
            let parts = key.Split('/')
            let package = parts[0]
            let moduleName = parts[1]
            let name = parts[3]
            let shape = AuthenticatedTypeIdentity.shape identity

            let genericParameters =
                match shape.GenericParameters with
                | [] -> ""
                | values -> "[" + String.concat "," values + "]"

            let typeAt index = shape.GenericParameters[index]

            let fields =
                shape.Fields
                |> List.map (fun (field, fieldType) ->
                    $"{field}: {AuthenticatedTypeIdentity.fieldSourceType shape fieldType};")
                |> String.concat " "

            let cases =
                shape.Cases
                |> List.map (fun (caseName, indices) ->
                    match indices with
                    | [] -> caseName
                    | values -> caseName + "(" + (values |> List.map typeAt |> String.concat ",") + ")")
                |> String.concat ", "

            let declaration =
                match shape.Kind with
                | AuthenticatedStruct -> $"struct {name}{genericParameters} {{ {fields} }}"
                | AuthenticatedUnion -> $"union {name}{genericParameters} {{ {cases} }}"
                | AuthenticatedEnum -> $"enum {name} {{ {cases} }}"
                | AuthenticatedOpaque -> $"opaque {name}: i32;"

            package, $"module {moduleName}; export {declaration} export func Probe(): i32 {{ return 0; }}", name

        let cases = AuthenticatedTypeIdentity.all |> List.map render

        for package, source, typeName in cases do
            let context = SemanticContext.create ()
            let builtins = SemanticContext.builtins context

            let bound =
                source
                |> Helpers.parse
                |> Binding.bindPackageModule package None None (Helpers.canonicalStdAuthority package) context
                |> ProjectionFixture.get

            let projected =
                Service.projectPackageInterface
                    (ProjectionFixture.key package)
                    ProjectionFixture.cohort
                    builtins
                    bound
                    []
                    None
                    None
                |> ProjectionFixture.get

            let forged =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name = typeName then
                        match declaration.Shape with
                        | TypeDeclaration type' ->
                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            MoveOnlyRoot = not type'.MoveOnlyRoot } }
                        | _ -> failwith "expected authenticated type declaration"
                    else
                        declaration)

            let path = Path.Combine(Path.GetTempPath(), $"buk-auth-type-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path { projected with Declarations = forged } with
                | Error(VerificationFailed _) -> ()
                | result -> failwithf "forged authenticated source type reached projection: %A" result
            finally
                if File.Exists path then
                    File.Delete path

    [<Fact; Trait("Category", "Projection"); HostileTestId("PROJ-AUTHENTICATED-TYPE-FORGERY")>]
    member _.``projection rejects RangeIter BuiltinField swapped onto generic T``() =
        let identity = AuthenticatedTypeIdentity.RangeIterType
        let key = AuthenticatedTypeIdentity.stableKey identity
        let parts = key.Split('/')
        let package = parts[0]
        let moduleName = parts[1]
        let name = parts[3]
        let shape = AuthenticatedTypeIdentity.shape identity

        let genericParameters = "[" + String.concat "," shape.GenericParameters + "]"

        let fields =
            shape.Fields
            |> List.map (fun (field, fieldType) ->
                $"{field}: {AuthenticatedTypeIdentity.fieldSourceType shape fieldType};")
            |> String.concat " "

        let source =
            $"module {moduleName}; export struct {name}{genericParameters} {{ {fields} }} export func Probe(): i32 {{ return 0; }}"

        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None None (Helpers.canonicalStdAuthority package) context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                (ProjectionFixture.key package)
                ProjectionFixture.cohort
                builtins
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let usize =
            BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize
            |> StableKey.create
            |> Helpers.get

        let forged =
            projected.Declarations
            |> List.map (fun declaration ->
                if declaration.Name = name then
                    match declaration.Shape with
                    | TypeDeclaration type' ->
                        let parameter = snd type'.GenericParameters.Head

                        { declaration with
                            Shape =
                                TypeDeclaration
                                    { type' with
                                        Fields =
                                            type'.Fields
                                            |> List.map (fun field ->
                                                match field.Name with
                                                | "NextValue" -> { field with TypeKey = usize }
                                                | "Step" -> { field with TypeKey = parameter }
                                                | _ -> field) } }
                    | _ -> failwith "expected RangeIter type declaration"
                else
                    declaration)

        let path =
            Path.Combine(Path.GetTempPath(), $"buk-rangeiter-field-{Guid.NewGuid():N}.bki")

        try
            match Projection.emit ProjectionFixture.trust path { projected with Declarations = forged } with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "forged RangeIter BuiltinField reached projection: %A" result
        finally
            if File.Exists path then
                File.Delete path

    [<Fact;
      Trait("Category", "Projection");
      HostileTestId("PROJ-BUILTIN-IDENTITY-FORGERY");
      HostileTestId("PROJ-COMPILER-TYPE-FORGERY");
      PrimitiveFamilyEvidence("scalar-types", "projection-forgery-denial", "PROJ-BUILTIN-IDENTITY-FORGERY");
      PrimitiveFamilyEvidence("storage-types", "projection-forgery-denial", "PROJ-BUILTIN-IDENTITY-FORGERY");
      PrimitiveFamilyEvidence("ffi-types", "projection-forgery-denial", "PROJ-BUILTIN-IDENTITY-FORGERY")>]
    member _.``projection rejects forged builtin prefixes and mismatched member identities``() =
        let reject name update =
            let path = Path.Combine(Path.GetTempPath(), $"buk-{name}-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path (update (ProjectionFixture.input ())) with
                | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
                | other -> failwithf "expected hostile projection rejection, got %A" other
            finally
                if File.Exists path then
                    File.Delete path

        reject "forged-builtin-prefix" (fun input ->
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = ProjectionFixture.cell then
                            match declaration.Shape with
                            | TypeDeclaration type' ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { type' with
                                                Fields =
                                                    [ { Name = "Value"
                                                        TypeKey = ProjectionFixture.key "buk.builtin/ForgedResource" } ] } }
                            | _ -> failwith "expected Cell type declaration"
                        else
                            declaration) })

        reject "forged-storage-shape" (fun input ->
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = ProjectionFixture.cell then
                            match declaration.Shape with
                            | TypeDeclaration type' ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { type' with
                                                Fields =
                                                    [ { Name = "Value"
                                                        TypeKey = ProjectionFixture.key "buk.builtin/Box" } ] } }
                            | _ -> failwith "expected Cell type declaration"
                        else
                            declaration) })

        reject "mismatched-member-identity" (fun input ->
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = ProjectionFixture.next then
                            { declaration with
                                DeclarationKey = ProjectionFixture.key "model.core/iterator/member/ForgedNextIdentity" }
                        else
                            declaration) })

        for identity, _ in BuiltinTypeIdentity.all do
            reject ("forged-" + (BuiltinTypeIdentity.name identity).Replace('.', '-')) (fun input ->
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = ProjectionFixture.cell then
                                { declaration with
                                    DeclarationKey = ProjectionFixture.key (BuiltinTypeIdentity.stableKey identity) }
                            else
                                declaration) })

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects forged access-summary field paths``() =
        ProjectionFixture.withBundle (fun root _ ->
            let input = ProjectionFixture.input ()

            let declarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration function' when declaration.Name = "Next" ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        Accesses =
                                            [ { AccessKind = AccessChange
                                                Target =
                                                  { Root = ReceiverRoot
                                                    Path = [ "Missing" ] } } ] } }
                    | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-access-field.bki"))
                    { input with
                        Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged access path rejection, got %A" other)

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects forged structural tuple identity``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 902)
                (Encoding.UTF8.GetBytes
                    "module Tuple.Api; export func Pair(left: i32, right: i32): (i32, i32) { return (left, right); }")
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
                (Some ProjectionFixture.tooling)
                None
            |> ProjectionFixture.get

        let tuple =
            projected.Declarations
            |> List.find (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration { Kind = TupleContract _ } -> true
                | _ -> false)

        let forgedKey =
            ProjectionFixture.key
                "buk.structural/type/tuple/0000000000000000000000000000000000000000000000000000000000000000"

        let declarations =
            projected.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = tuple.DeclarationKey then
                    { declaration with
                        DeclarationKey = forgedKey }
                else
                    match declaration.Shape with
                    | FunctionDeclaration function' when function'.ResultType = tuple.DeclarationKey ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        ResultType = forgedKey } }
                    | _ -> declaration)

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-forged-tuple-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let path = Path.Combine(root, "tuple.bki")

        try
            match
                Projection.emit
                    ProjectionFixture.trust
                    path
                    { projected with
                        Declarations = declarations }
            with
            | Error(VerificationFailed _) -> ()
            | Error problem -> failwithf "expected forged tuple identity rejection, got %A" problem
            | Ok _ ->
                let result =
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify

                match result with
                | Error(VerificationFailed _) -> ()
                | value -> failwithf "expected forged tuple identity rejection, got %A" value
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "MIR"); Trait("Category", "FFI")>]
    member _.``raw reconstruction is source-free and forged lineage rejects``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let reason = "the pointer and count come from this live span"

        let source =
            $"module Model.Raw; export func Rebuild[T](values: Span[T]): usize [noalloc, no_panic, no_trap] {{ unsafe \"{reason}\" {{ let pointer = values.AsPointer(); let rebuilt = Span.FromRaw(pointer, values.Count()); return rebuilt.Count(); }} }}"

        let bound =
            Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes source)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let unsafeGeneric =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> ProjectionFixture.get
            |> Pipeline.lower builtins

        Assert.True(
            unsafeGeneric
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    UnsafeEvidence =
                        mir.UnsafeEvidence
                        |> List.map (fun (functionId, blockId, index, evidence) ->
                            functionId,
                            blockId,
                            index,
                            { evidence with
                                Reason = evidence.Reason + " (forged)" }) })
            |> Result.isError
        )

        let preliminary =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let rebuild = preliminary.Declarations |> List.find (_.Name >> (=) "Rebuild")

        let capsule =
            preliminary.Generics |> List.find (_.Hash >> (=) rebuild.GenericCapsule.Value)

        let rec nodes node =
            node :: (node.Children |> List.collect nodes)

        let bodyNodes = capsule.Definitions |> List.collect (_.Body >> List.collect nodes)
        Assert.Contains(bodyNodes, fun node -> node.Kind = "unary.span-as-pointer")
        Assert.Contains(bodyNodes, fun node -> node.Kind = "binary.span-from-raw")

        let reconstruction = bodyNodes |> List.find (_.Kind >> (=) "binary.span-from-raw")
        let reconstructionText = "Span.FromRaw(pointer, values.Count())"

        Assert.Equal<int64 list>(
            [ int64 (source.IndexOf(reconstructionText, StringComparison.Ordinal))
              int64 reconstructionText.Length ],
            reconstruction.Numbers
        )

        Assert.Equal<bool list>([ false; false; false; false ], reconstruction.Flags)

        Assert.Equal<string list>(
            [ "Model.Raw"; "Rebuild"; Ffi.unsafeCategoryName RawViewReconstruction; reason ],
            reconstruction.Texts
        )

        let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

        let target =
            Projection.publicAbiTypeKeys preliminary.Declarations preliminary.TypeApplications preliminary.FixedArrays
            |> Set.toList
            |> List.map (fun key ->
                let name = StableKey.value key

                key,
                if name.Contains("/Span", StringComparison.Ordinal) then
                    { Size = 16; Alignment = 8 }
                elif name.Contains("/Ptr", StringComparison.Ordinal) then
                    { Size = 8; Alignment = 8 }
                else
                    { Size = 0; Alignment = 1 })
            |> Projection.targetOverlay host.Triple 64

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound
                [ target ]
                None
                None
            |> ProjectionFixture.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-provenance-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        let load name input =
            let path = Path.Combine(root, name + ".bki")

            Projection.emit ProjectionFixture.trust path input
            |> ProjectionFixture.get
            |> ignore

            Service.loadSourceFreeDependency
                ProjectionFixture.verifier
                ProjectionFixture.package
                ProjectionFixture.cohort
                path

        let compile name input =
            let dependency = load name input |> ProjectionFixture.get

            Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes
                    "module Main; import Model.Raw.{Rebuild}; export func Main(): i32 { let values = [40, 2]; let span = values.AsSpan(); if Rebuild(span) == 2 { return 42; } return 0; }")
                [ rebuild.DeclarationKey ]
                dependency

        try
            compile "valid" projected
            |> ProjectionFixture.get
            |> _.Artifact.ObjectBytes
            |> Assert.NotEmpty

            let rec swapSite (node: GenericHirNode) =
                if node.Kind = "binary.span-from-raw" then
                    { node with
                        Texts = [ node.Texts[0]; "OtherFunction"; node.Texts[2]; node.Texts[3] ] }
                else
                    { node with
                        Children = node.Children |> List.map swapSite }

            let wrongSiteCapsule =
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map swapSite }) }
                |> Projection.rehashGenericCapsule

            let wrongSite =
                { projected with
                    Generics =
                        projected.Generics
                        |> List.map (fun generic ->
                            if generic.Hash = capsule.Hash then
                                wrongSiteCapsule
                            else
                                generic)
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some capsule.Hash then
                                { declaration with
                                    GenericCapsule = Some wrongSiteCapsule.Hash }
                            else
                                declaration) }

            match compile "wrong-site" wrongSite with
            | Error(ConsumerVerification message) -> Assert.Contains("HIR083", message)
            | result -> failwithf "expected unsafe-site rejection, got %A" result

            let rec forge (node: GenericHirNode) =
                if node.Kind = "unary.span-as-pointer" then
                    { node with
                        Kind = "local"
                        Numbers = node.Children.Head.Numbers
                        Children = [] }
                else
                    { node with
                        Children = node.Children |> List.map forge }

            let forgedCapsule =
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map forge }) }
                |> Projection.rehashGenericCapsule

            let forged =
                { projected with
                    Generics =
                        projected.Generics
                        |> List.map (fun generic ->
                            if generic.Hash = capsule.Hash then
                                forgedCapsule
                            else
                                generic)
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some capsule.Hash then
                                { declaration with
                                    GenericCapsule = Some forgedCapsule.Hash }
                            else
                                declaration) }

            match compile "forged" forged with
            | Error(ConsumerVerification message) ->
                Assert.True(
                    message.Contains("HIR", StringComparison.Ordinal)
                    || message.Contains("MIR083", StringComparison.Ordinal),
                    message
                )
            | result -> failwithf "expected forged provenance rejection, got %A" result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``authentication hash truncation and cohort attacks fail closed``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let parsed = Projection.openBundle bundlePath |> ProjectionFixture.get
            let _, wrongTrust = ProjectionAuthority.createEphemeral ()

            match Projection.authenticate wrongTrust ProjectionFixture.package ProjectionFixture.cohort parsed with
            | Error(AuthenticationFailed _) -> ()
            | result -> failwithf "expected authentication rejection, got %A" result

            match
                Projection.authenticate
                    ProjectionFixture.verifier
                    (ProjectionFixture.key "wrong.package")
                    ProjectionFixture.cohort
                    parsed
            with
            | Error(AuthenticationFailed _) -> ()
            | result -> failwithf "expected package identity rejection, got %A" result

            match
                Projection.authenticate ProjectionFixture.verifier ProjectionFixture.package "wrong-cohort" parsed
            with
            | Error(WrongCohort _) -> ()
            | result -> failwithf "expected cohort rejection, got %A" result

            let bytes = File.ReadAllBytes bundlePath
            File.WriteAllBytes(bundlePath, bytes[.. bytes.Length - 2])

            match Projection.openBundle bundlePath with
            | Error(Malformed _) -> ()
            | result -> failwithf "expected truncation rejection, got %A" result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``recomputed section and manifest hashes cannot forge compiler provenance``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let oldHash, newHash =
                ProjectionFixture.rewriteSection bundlePath "declarations" (fun bytes ->
                    let marker =
                        Encoding.ASCII.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes "Cell"))

                    let index = bytes |> Array.windowed marker.Length |> Array.findIndex ((=) marker)
                    bytes[index] <- if bytes[index] = byte 'Q' then byte 'R' else byte 'Q'
                    bytes)

            ProjectionFixture.rewriteSection bundlePath "manifest" (ProjectionFixture.replaceAscii oldHash newHash)
            |> ignore

            let parsed = Projection.openBundle bundlePath |> ProjectionFixture.get

            match
                Projection.authenticate
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    parsed
            with
            | Error(AuthenticationFailed _) -> ()
            | result -> failwithf "rehashed payload forged compiler provenance: %A" result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``public contract hash edits and the former toolchain HMAC cannot mint trust``() =
        let assertRejected rewrite =
            ProjectionFixture.withBundle (fun _ bundlePath ->
                ProjectionFixture.rewriteSection bundlePath "manifest" rewrite |> ignore
                let parsed = Projection.openBundle bundlePath |> ProjectionFixture.get

                match
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        parsed
                with
                | Error(AuthenticationFailed _) -> ()
                | result -> failwithf "public metadata forged compiler provenance: %A" result)

        assertRejected (fun bytes ->
            let marker = Encoding.ASCII.GetBytes "public\t"

            let index =
                bytes
                |> Array.windowed marker.Length
                |> Array.findIndex ((=) marker)
                |> (+) marker.Length

            bytes[index] <- if bytes[index] = byte '0' then byte '1' else byte '0'
            bytes)

        assertRejected (fun bytes ->
            let text = Encoding.UTF8.GetString bytes
            let signatureMarker = "signature\t"
            let signatureStart = text.IndexOf(signatureMarker, StringComparison.Ordinal)
            let unsigned = text[.. signatureStart - 1]

            let oldUnsigned =
                unsigned.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                |> Array.filter (fun row -> not (row.StartsWith("authority\t", StringComparison.Ordinal)))
                |> String.concat "\n"
                |> fun value -> value + "\n"

            let linker =
                Helpers.executableOnPath (
                    if OperatingSystem.IsWindows() then
                        "lld-link.exe"
                    else
                        "clang"
                )

            let linkerHash =
                File.ReadAllBytes linker |> ContentHash.ofBytes |> ContentHash.value

            let identity = $"dotnet-10.0.303|llvm-20.1.2|lld-link:{linkerHash}"
            let oldKey = SHA256.HashData(Encoding.UTF8.GetBytes identity)
            use hmac = new HMACSHA256(oldKey)
            let oldReceipt = hmac.ComputeHash(Encoding.UTF8.GetBytes oldUnsigned)

            let forgedSignature =
                Convert.ToBase64String(Array.append oldReceipt (Array.zeroCreate<byte> 224))

            let valueStart = signatureStart + signatureMarker.Length
            let valueLength = text.IndexOf('\n', valueStart) - valueStart
            Assert.Equal(valueLength, forgedSignature.Length)
            Buffer.BlockCopy(Encoding.ASCII.GetBytes forgedSignature, 0, bytes, valueStart, valueLength)
            bytes)

    [<Fact; Trait("Category", "Projection")>]
    member _.``untrusted authorities cannot mint semantic safety claims``() =
        let input = ProjectionFixture.input ()

        let storageRole =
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
                                                Parameters =
                                                    callable.Parameters
                                                    |> List.map (fun parameter ->
                                                        { parameter with
                                                            Role = StorageDestination }) } }
                            | _ -> declaration
                        else
                            declaration) }

        let forgedRelation = Projection.relationSummary RelationDescriptor.exclusiveLend

        let backingAndIterator =
            { input with
                Relations = [ forgedRelation ]
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        let shape =
                            match declaration.Shape with
                            | InterfaceDeclaration interface' ->
                                InterfaceDeclaration
                                    { interface' with
                                        AssociatedRelations = [ "ItemRelation", forgedRelation.Hash ]
                                        Methods =
                                            interface'.Methods
                                            |> List.map (fun method' ->
                                                { method' with
                                                    Relations = [ forgedRelation.Hash ] }) }
                            | shape -> shape

                        { declaration with
                            Shape = shape
                            Relations =
                                if declaration.Relations.IsEmpty then
                                    []
                                else
                                    [ forgedRelation.Hash ] })
                Conformances =
                    input.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedItems =
                                conformance.AssociatedItems
                                |> List.map (function
                                    | "ItemRelation", AssociatedRelationContract _ ->
                                        "ItemRelation", AssociatedRelationContract forgedRelation.Hash
                                    | item -> item) }) }

        let forgedGeneric =
            { input with
                Generics =
                    [ { input.Generics.Head with
                          Cohort = "forged-cohort" } ] }

        let attacker, _ = ProjectionAuthority.createEphemeral ()

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-attacker-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            for name, forged in
                [ "no-panic", input
                  "storage-destination", storageRole
                  "backing-and-iterator", backingAndIterator
                  "generic-capsule", forgedGeneric ] do
                let path = Path.Combine(root, name + ".bki")

                match Projection.emit attacker path forged with
                | Error(VerificationFailed _)
                | Error(AuthenticationFailed _)
                | Error(WrongCohort _) -> ()
                | Error problem -> failwithf "unexpected structural result for %s: %A" name problem
                | Ok _ ->
                    let parsed = Projection.openBundle path |> ProjectionFixture.get

                    match
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                            parsed
                    with
                    | Error(AuthenticationFailed _) -> ()
                    | result -> failwithf "untrusted %s claim reached semantic verification: %A" name result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``indexed payload corruption is rejected before semantic trust``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let bytes = File.ReadAllBytes bundlePath

            let marker =
                Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(Text.Encoding.UTF8.GetBytes "Cell"))

            let index = bytes |> Array.windowed marker.Length |> Array.findIndex ((=) marker)

            bytes[index] <- if bytes[index] = byte 'Q' then byte 'R' else byte 'Q'
            File.WriteAllBytes(bundlePath, bytes)

            let parsed = Projection.openBundle bundlePath |> ProjectionFixture.get

            let authenticated =
                Projection.authenticate
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    parsed
                |> ProjectionFixture.get

            match Projection.verify authenticated with
            | Error(HashMismatch _) -> ()
            | result -> failwithf "expected indexed payload hash rejection, got %A" result)

    [<Theory; InlineData("panic"); InlineData("trap"); InlineData("counterfeit"); Trait("Category", "Projection")>]
    member _.``generic From rejects altered selected eligibility and counterfeit edge``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let packageName = "Buk.Std.Kernel"
        let package = StableKey.create packageName |> Helpers.get

        let source =
            "module Std.Kernel; export interface From[S] { func From(take value: S): Self [pure, noalloc]; } struct Low { Code: i32; } struct High { Error: Low; } conform High to From[Low] { func From(take value: Low): High { return High { Error: value }; } } func Counterfeit(take value: Low): High { return High { Error: value }; } func Reject(): i32 fails Low { fail Low { Code: 42 }; } export func Probe[T](marker: T): i32 { let unused = Counterfeit(Low { Code: 0 }); return Translate(marker) catch { error => error.Error.Code, }; } func Translate[T](marker: T): i32 fails High { return Reject(); }"

        let bound =
            Helpers.parse source
            |> Binding.bindPackageModule packageName None None (Helpers.canonicalStdAuthority packageName) context
            |> Helpers.get

        let projected =
            Service.projectPackageInterface package ProjectionCohort.current builtins bound [] None None
            |> Helpers.get

        let owner =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Probe")

        let capsule =
            projected.Generics
            |> List.find (fun capsule -> Some capsule.Hash = owner.GenericCapsule)

        let rec nodes node =
            node :: (node.Children |> List.collect nodes)

        let edges =
            capsule.Definitions
            |> List.collect (fun definition -> definition.Body |> List.collect nodes)
            |> List.filter (fun node -> node.Kind = "failure.from")

        Assert.NotEmpty edges
        let selected = edges |> List.collect _.Keys |> List.distinct |> Assert.Single

        let counterfeit =
            capsule.PrivateDeclarations
            |> List.find (fun declaration -> declaration.Name = "Counterfeit")
            |> _.DeclarationKey

        Assert.NotEqual(selected, counterfeit)

        let rewriteNode node =
            let rec rewrite (node: GenericHirNode) =
                { node with
                    Keys =
                        if mutation = "counterfeit" && node.Kind = "failure.from" then
                            [ counterfeit ]
                        else
                            node.Keys
                    Children = node.Children |> List.map rewrite }

            rewrite node

        let changed =
            { capsule with
                PrivateDeclarations =
                    capsule.PrivateDeclarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration contract when declaration.DeclarationKey = selected ->
                            let contract =
                                { contract with
                                    MayPanic = contract.MayPanic || mutation = "panic"
                                    MayTrap = contract.MayTrap || mutation = "trap" }

                            { declaration with
                                Shape = FunctionDeclaration contract }
                        | _ -> declaration)
                Definitions =
                    capsule.Definitions
                    |> List.map (fun definition ->
                        { definition with
                            MayPanic =
                                definition.MayPanic
                                || (mutation = "panic" && definition.DefinitionKey = selected)
                            MayTrap = definition.MayTrap || (mutation = "trap" && definition.DefinitionKey = selected)
                            Body = definition.Body |> List.map rewriteNode }) }
            |> Projection.rehashGenericCapsule

        if mutation <> "counterfeit" then
            Assert.Contains(capsule.PrivateDeclarations, fun declaration -> declaration.DeclarationKey = selected)

        let forged =
            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = owner.DeclarationKey then
                            { declaration with
                                GenericCapsule = Some changed.Hash }
                        else
                            declaration)
                Generics =
                    projected.Generics
                    |> List.map (fun existing -> if existing.Hash = capsule.Hash then changed else existing) }

        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

        let signer, verifier = ProjectionAuthority.createEphemeral ()
        let validPath = Path.Combine(root, "valid.bki")
        Projection.emit signer validPath projected |> Helpers.get |> ignore

        Service.loadSourceFreeDependency verifier package ProjectionCohort.current validPath
        |> Result.bind (Service.compileSourceFree [ owner.DeclarationKey ])
        |> Helpers.get
        |> ignore

        let forgedPath = Path.Combine(root, "forged.bki")
        Projection.emit signer forgedPath forged |> Helpers.get |> ignore

        Assert.True(
            Service.loadSourceFreeDependency verifier package ProjectionCohort.current forgedPath
            |> Result.bind (Service.compileSourceFree [ owner.DeclarationKey ])
            |> Result.isError
        )

    [<Fact; Trait("Category", "Projection")>]
    member _.``finite-scalar representation participates in API diff and BKI241``() =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module model; export enum Color: i32 { Red = 1, Blue = 3 } export func Probe(): i32 { return 42; }"
                |> Binding.bindPackageModule "model" None None None context
                |> Helpers.get

            let projected =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let color =
                projected.Declarations
                |> List.find (fun declaration -> declaration.Name = "Color")

            match color.Shape with
            | TypeDeclaration type' ->
                Assert.True(type'.IntegerRepresentation.IsSome)

                let representationOnly =
                    let replacement =
                        BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize
                        |> StableKey.create
                        |> Helpers.get

                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.Name <> "Color" then
                            declaration
                        else
                            match declaration.Shape with
                            | TypeDeclaration shape ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { shape with
                                                IntegerRepresentation = Some replacement } }
                            | _ -> declaration)

                Assert.False((ProjectionApiDiff.semanticDiff projected.Declarations representationOnly).IsEmpty)

                let rewritten =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.Name <> "Color" then
                            declaration
                        else
                            match declaration.Shape with
                            | TypeDeclaration shape ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { shape with
                                                Cases =
                                                    shape.Cases
                                                    |> List.map (fun case ->
                                                        { case with
                                                            DiscriminantBits = Some 1UL }) } }
                            | _ -> declaration)

                Assert.False((ProjectionApiDiff.semanticDiff projected.Declarations rewritten).IsEmpty)

                let path = Path.Combine(root, "forged-finite-scalar.bki")

                match
                    Projection.emit
                        ProjectionFixture.trust
                        path
                        { projected with
                            Declarations = rewritten }
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
                | result -> failwithf "forged finite-scalar facts reached projection: %A" result

                let countRewritten =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.Name <> "Count" then
                            declaration
                        else
                            match declaration.Shape with
                            | ConstantDeclaration(typeKey, UnsignedConstantContract _) ->
                                { declaration with
                                    Shape = ConstantDeclaration(typeKey, UnsignedConstantContract 5UL) }
                            | _ -> declaration)

                match
                    Projection.emit
                        ProjectionFixture.trust
                        (Path.Combine(root, "forged-finite-scalar-count.bki"))
                        { projected with
                            Declarations = countRewritten }
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
                | result -> failwithf "forged Count reached projection: %A" result

                let u8Key =
                    BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.U8
                    |> StableKey.create
                    |> Helpers.get

                let countRetyped =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.Name <> "Count" then
                            declaration
                        else
                            match declaration.Shape with
                            | ConstantDeclaration(_, UnsignedConstantContract n) ->
                                { declaration with
                                    Shape = ConstantDeclaration(u8Key, UnsignedConstantContract n) }
                            | _ -> declaration)

                match
                    Projection.emit
                        ProjectionFixture.trust
                        (Path.Combine(root, "forged-finite-scalar-count-type.bki"))
                        { projected with
                            Declarations = countRetyped }
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
                | result -> failwithf "retyped Count reached projection: %A" result
            | _ -> failwith "expected Color type declaration")

        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module model; export flags enum Access: u8 { Read = 1, Write = 2, Both = 3 } export func Probe(): i32 { return 42; }"
                |> Binding.bindPackageModule "model" None None None context
                |> Helpers.get

            let projected =
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (Helpers.builtins context)
                    bound
                    []
                    None
                    None
                |> Helpers.get

            let countRewritten =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name <> "Count" then
                        declaration
                    else
                        match declaration.Shape with
                        | ConstantDeclaration(typeKey, UnsignedConstantContract _) ->
                            { declaration with
                                Shape = ConstantDeclaration(typeKey, UnsignedConstantContract 3UL) }
                        | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-flags-count.bki"))
                    { projected with
                        Declarations = countRewritten }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
            | result -> failwithf "forged flags Count reached projection: %A" result

            let emptyForged =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name <> "Empty" then
                        declaration
                    else
                        match declaration.Shape with
                        | ConstantDeclaration(typeKey, UnsignedConstantContract _) ->
                            { declaration with
                                Shape = ConstantDeclaration(typeKey, UnsignedConstantContract 255UL) }
                        | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-flags-empty.bki"))
                    { projected with
                        Declarations = emptyForged }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
            | result -> failwithf "forged flags Empty reached projection: %A" result

            let emptyIdentity =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name <> "Empty" then
                        declaration
                    else
                        match declaration.Shape with
                        | ConstantDeclaration(typeKey, UnsignedConstantContract _) ->
                            { declaration with
                                Shape = ConstantDeclaration(typeKey, UnsignedConstantContract 3UL) }
                        | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-flags-empty-identity.bki"))
                    { projected with
                        Declarations = emptyIdentity }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
            | result -> failwithf "retyped flags Empty reached projection: %A" result

            let allIdentity =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name <> "All" then
                        declaration
                    else
                        match declaration.Shape with
                        | ConstantDeclaration(typeKey, UnsignedConstantContract _) ->
                            { declaration with
                                Shape = ConstantDeclaration(typeKey, UnsignedConstantContract 0UL) }
                        | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-flags-all-identity.bki"))
                    { projected with
                        Declarations = allIdentity }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
            | result -> failwithf "retyped flags All reached projection: %A" result

            let usizeKey =
                BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.USize
                |> StableKey.create
                |> Helpers.get

            let emptyRetyped =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name <> "Empty" then
                        declaration
                    else
                        match declaration.Shape with
                        | ConstantDeclaration(_, UnsignedConstantContract n) ->
                            { declaration with
                                Shape = ConstantDeclaration(usizeKey, UnsignedConstantContract n) }
                        | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-flags-empty-type.bki"))
                    { projected with
                        Declarations = emptyRetyped }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
            | result -> failwithf "retyped flags Empty reached projection: %A" result

            let u8Key =
                BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.U8
                |> StableKey.create
                |> Helpers.get

            let allRetyped =
                projected.Declarations
                |> List.map (fun declaration ->
                    if declaration.Name <> "All" then
                        declaration
                    else
                        match declaration.Shape with
                        | ConstantDeclaration(_, UnsignedConstantContract n) ->
                            { declaration with
                                Shape = ConstantDeclaration(u8Key, UnsignedConstantContract n) }
                        | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-flags-all-type.bki"))
                    { projected with
                        Declarations = allRetyped }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI241", message)
            | result -> failwithf "retyped flags All reached projection: %A" result)
