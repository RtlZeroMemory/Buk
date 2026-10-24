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
    // Re-signs the manifest after sections were rewritten.
    static let resign bundlePath (hashes: (string * string) list) =
        ProjectionFixture.rewriteSection bundlePath "manifest" (fun bytes ->
            let text =
                hashes
                |> List.fold
                    (fun (current: string) (oldHash: string, newHash: string) -> current.Replace(oldHash, newHash))
                    (Encoding.UTF8.GetString bytes)

            let marker = "signature\t"
            let unsigned = text[.. text.IndexOf(marker, StringComparison.Ordinal) - 1]

            let signed =
                unsigned
                + marker
                + ProjectionCodec.signature ProjectionFixture.trust unsigned
                + "\n"

            Encoding.UTF8.GetBytes signed)
        |> ignore

    static let verifyBundle bundlePath =
        Projection.openBundle bundlePath
        |> Result.bind (
            Projection.authenticate ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort
        )
        |> Result.bind Projection.verify


    [<Theory;
      InlineData("bits");
      InlineData("arity");
      InlineData("operation");
      InlineData("domain");
      Trait("Category", "Projection")>]
    member _.``source-free float bodies reject altered bit width arity and operation domains``(mutation: string) =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse "module Model; export func Probe[T](marker: T): f32 { return 1.25 + 2.0; }"
            |> Binding.bindModule context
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

        let owner =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Probe")

        let capsule =
            projected.Generics
            |> List.find (fun capsule -> Some capsule.Hash = owner.GenericCapsule)

        let host = Buk.Project.Target.admittedHost () |> Helpers.get

        let target =
            Projection.publicAbiTypeKeys projected.Declarations projected.TypeApplications projected.FixedArrays
            |> Set.toList
            |> List.map (fun key ->
                key,
                if StableKey.value key = "buk.builtin/f32" then
                    { Size = 4; Alignment = 4 }
                else
                    { Size = 0; Alignment = 1 })
            |> Projection.targetOverlay host.Triple 64

        let projected = { projected with Targets = [ target ] }
        let root = Helpers.testArtifactRoot "float-capsule-admission"

        let load name input =
            let path = Path.Combine(root, name + ".bki")

            Projection.emit ProjectionFixture.trust path input
            |> Result.mapError (sprintf "%A")
            |> Result.bind (fun _ ->
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> Result.mapError (sprintf "%A"))
            |> Result.bind (fun dependency ->
                Service.compileSourceFreeConsumer
                    host
                    (SourceFileId.create 2)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.{Probe}; export func Main(): i32 { let value = Probe(0); if value != 3.25 { return 1; } return 42; }")
                    dependency
                |> Result.mapError (sprintf "%A"))

        load "valid" projected |> Helpers.get |> ignore
        let mutable changed = 0

        let rec rewrite (node: GenericHirNode) =
            let node =
                { node with
                    Children = node.Children |> List.map rewrite }

            if mutation = "bits" && node.Kind = "float-bits" then
                changed <- changed + 1
                { node with Texts = [ "4294967296" ] }
            elif node.Kind = "float-operation" then
                changed <- changed + 1

                match mutation with
                | "arity" ->
                    { node with
                        Children = node.Children |> List.take 1 }
                | "operation" ->
                    { node with
                        Texts = [ "unknown-float-operation" ] }
                | "domain" ->
                    { node with
                        NodeTypeKey = ProjectionFixture.key "buk.builtin/i32" }
                | _ -> node
            else
                node

        let forged =
            { capsule with
                Definitions =
                    capsule.Definitions
                    |> List.map (fun definition ->
                        { definition with
                            Body = definition.Body |> List.map rewrite }) }
            |> Projection.rehashGenericCapsule

        Assert.True(changed > 0)

        let input =
            { projected with
                Generics =
                    projected.Generics
                    |> List.map (fun value -> if value.Hash = capsule.Hash then forged else value)
                Declarations =
                    projected.Declarations
                    |> List.map (fun value ->
                        if value.GenericCapsule = Some capsule.Hash then
                            { value with
                                GenericCapsule = Some forged.Hash }
                        else
                            value) }

        Assert.True(load "forged" input |> Result.isError)

    [<Theory; InlineData("bits"); InlineData("integer-payload"); Trait("Category", "Projection")>]
    member _.``projected f32 constants require exact float representation bits``(mutation: string) =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse "module Model; export const Value: f32 = 1.25;"
            |> Binding.bindModule context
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

        let root = Helpers.testArtifactRoot "float-constant-admission"

        let load name input =
            let path = Path.Combine(root, name + ".bki")

            Projection.emit ProjectionFixture.trust path input
            |> Result.bind (fun _ ->
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path)

        load "valid" projected |> Helpers.get |> ignore
        let mutable changed = 0

        let declarations =
            projected.Declarations
            |> List.map (fun declaration ->
                match declaration.Shape with
                | ConstantDeclaration(typeKey, _) ->
                    changed <- changed + 1

                    let value =
                        if mutation = "bits" then
                            FloatBitsConstantContract 0x100000000UL
                        else
                            UnsignedConstantContract 0UL

                    { declaration with
                        Shape = ConstantDeclaration(typeKey, value) }
                | _ -> declaration)

        Assert.Equal(1, changed)

        Assert.True(
            load
                "forged"
                { projected with
                    Declarations = declarations }
            |> Result.isError
        )

    [<Fact; Trait("Category", "Projection")>]
    member _.``callable result relations cannot be weakened or dropped in a projected type``() =
        let context = SemanticContext.create ()

        let bound =
            "module Callable.Model; export struct Buffer { Bytes: [u8; 4]; } export type Pick = func(change buffer: Buffer): MutableSpan[u8] [relation result = .ExclusiveFrom(buffer)]; export type Read = func(buffer: Buffer): Span[u8] [relation result = .SharedFrom(buffer)];"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

        let relationHash predicate =
            projected.Relations
            |> List.find (fun summary -> RelationDescriptor.relations summary.Descriptor |> List.exists predicate)
            |> _.Hash

        let exclusive =
            relationHash (function
                | ExclusiveBorrow({ Root = ResultRoot }, _) -> true
                | _ -> false)

        let shared =
            relationHash (function
                | SharedBorrow({ Root = ResultRoot }, _) -> true
                | _ -> false)

        let forge replacement =
            let mutable changed = false

            let declarations =
                projected.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration type' ->
                        match type'.Kind with
                        | CallableTypeContract callable when callable.Relations |> List.contains exclusive ->
                            changed <- true

                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            Kind =
                                                CallableTypeContract
                                                    { callable with
                                                        Relations = replacement } } }
                        | _ -> declaration
                    | _ -> declaration)

            Assert.True(changed, "expected an exclusive callable type in the projected package")

            { projected with
                Declarations = declarations }

        for name, relations in [ "weakened", [ shared ]; "dropped", [] ] do
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-callable-{name}-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path (forge relations) with
                | Error(VerificationFailed _) -> ()
                | result -> failwithf "forged callable relation %s reached projection: %A" name result
            finally
                if File.Exists path then
                    File.Delete path

    // CALLABLE-ENV-DROP-001: a projected callable type's root bits must agree with its
    // `must_drop` flag (both ways), and flipping the flag without its structural key is a
    // forged identity.
    [<Fact; Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``callable must_drop permission and root bits cannot be forged in a projected type``() =
        let context = SemanticContext.create ()

        let bound =
            "module Callable.Permission; export func Plain(func take action(): i32): i32 { return action(); } export func Marked(must_drop func take action(): i32): i32 { return action(); }"
            |> Helpers.parse
            |> Binding.bindPackageModule "permission" None None (Helpers.canonicalStdAuthority "permission") context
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

        let forge marked (rewrite: TypeDeclarationContract -> CallableShapeContract -> TypeDeclarationContract) =
            let mutable changed = 0

            let declarations =
                projected.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration({ Kind = CallableTypeContract callable } as type') when
                        callable.Invocation = Take && callable.MustDrop = marked
                        ->
                        changed <- changed + 1

                        { declaration with
                            Shape = TypeDeclaration(rewrite type' callable) }
                    | _ -> declaration)

            Assert.Equal(1, changed)

            { projected with
                Declarations = declarations }

        let forgeries =
            [ "marked-without-root", forge true (fun type' _ -> { type' with MustDropRoot = false })
              "root-without-mark", forge false (fun type' _ -> { type' with MustDropRoot = true })
              "flag-flipped",
              forge false (fun type' callable ->
                  { type' with
                      Kind = CallableTypeContract { callable with MustDrop = true }
                      MustDropRoot = true }) ]

        for name, forged in forgeries do
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-callable-permission-{name}-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path forged with
                | Error(VerificationFailed message) when name = "flag-flipped" -> Assert.Contains("BKI201", message)
                | Error(VerificationFailed _) -> ()
                | result -> failwithf "forged callable permission %s reached projection: %A" name result
            finally
                if File.Exists path then
                    File.Delete path

    // CALLABLE-ENV-DROP-001 (CE9, early review s2 F4): projection admission rejects the
    // `must_drop` permission on a repeatable callable type even when the forged shape is
    // otherwise consistent (its identity key and root bits match the flag). The same rewrite of a
    // `func take` type is admitted, so the CE9 clause is what rejects the repeatable one.
    [<Fact; Trait("Category", "Projection")>]
    member _.``a repeatable callable type cannot carry the must_drop permission in a projection``() =
        let context = SemanticContext.create ()

        let bound =
            "module Callable.Repeatable; export func Look(func action(): i32): i32 { return action(); } export func Plain(func take action(): i32): i32 { return action(); }"
            |> Helpers.parse
            |> Binding.bindPackageModule "repeatable" None None (Helpers.canonicalStdAuthority "repeatable") context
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

        // Marks the callable type of `invocation` must_drop with a consistent identity key and
        // root bits, and retargets every parameter that referred to the old key.
        let mark invocation =
            let declaration, type', callable =
                projected.Declarations
                |> List.pick (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration({ Kind = CallableTypeContract callable } as type') when
                        callable.Invocation = invocation
                        ->
                        Some(declaration, type', callable)
                    | _ -> None)

            let forged = { callable with MustDrop = true }

            let identity =
                ProjectionIndexVerify.callableTypeIdentity
                    (CallableShapeContract.identityFlags forged)
                    forged.Invocation
                    forged.ParameterModes
                    (forged.ParameterKeys
                     @ [ forged.ResultKey ]
                     @ (forged.FailureKey |> Option.toList))
                    (ProjectionIndexVerify.callableExecutionIdentity forged.Execution)
                    forged.Effects
                    (forged.Relations |> List.map ContentHash.value)
                    forged.Accesses

            let key =
                StableKey.create ("buk.structural/type/callable/" + identity)
                |> ProjectionFixture.get

            let retarget (typeKey: StableKey) =
                if typeKey = declaration.DeclarationKey then
                    key
                else
                    typeKey

            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun candidate ->
                        if candidate.DeclarationKey = declaration.DeclarationKey then
                            { candidate with
                                DeclarationKey = key
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            Kind = CallableTypeContract forged
                                            MoveOnlyRoot = true
                                            MustDropRoot = true } }
                        else
                            match candidate.Shape with
                            | FunctionDeclaration function' ->
                                { candidate with
                                    Shape =
                                        FunctionDeclaration
                                            { function' with
                                                Parameters =
                                                    function'.Parameters
                                                    |> List.map (fun parameter ->
                                                        { parameter with
                                                            TypeKey = retarget parameter.TypeKey }) } }
                            | _ -> candidate) }

        let emit name forged =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-callable-repeatable-{name}-{Guid.NewGuid():N}.bki")

            try
                Projection.emit ProjectionFixture.trust path forged
            finally
                if File.Exists path then
                    File.Delete path

        match emit "look" (mark Look) with
        | Error(VerificationFailed message) -> Assert.Contains("invalid typed declaration shape", message)
        | result -> failwithf "a must_drop repeatable callable type reached projection: %A" result

        match emit "take" (mark Take) with
        | Ok _ -> ()
        | result -> failwithf "a consistent must_drop Take callable type was rejected: %A" result

    [<Fact; Trait("Category", "Projection")>]
    member _.``exclusive callable relation cannot name a Look source that is not a write token``() =
        let context = SemanticContext.create ()

        let bound =
            "module Callable.Model; export struct Buffer { Bytes: [u8; 4]; } export type Pick = func(change buffer: Buffer): MutableSpan[u8] [relation result = .ExclusiveFrom(buffer)]; export type Reborrow = func(token: MutableSpan[u8]): MutableSpan[u8] [relation result = .ExclusiveFrom(token)];"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

        // Pick takes its Buffer by Change; Reborrow takes its token by Look.
        let callableWith mode =
            projected.Declarations
            |> List.pick (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration type' ->
                    match type'.Kind with
                    | CallableTypeContract { ParameterModes = parameterModes
                                             ParameterKeys = parameters } when parameterModes = [ mode ] ->
                        Some(declaration.Name, parameters)
                    | _ -> None
                | _ -> None)

        let _, bufferParameters = callableWith Change
        let reborrowName, _ = callableWith Look

        // Reborrow keeps `.ExclusiveFrom(token)` and its Look mode, but its parameter
        // becomes the Buffer struct: an exclusive source passed by Look that is not a
        // directly held write token (OD2b).
        let forged =
            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration type' when declaration.Name = reborrowName ->
                            match type'.Kind with
                            | CallableTypeContract callable ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { type' with
                                                Kind =
                                                    CallableTypeContract
                                                        { callable with
                                                            ParameterKeys = bufferParameters } } }
                            | _ -> declaration
                        | _ -> declaration) }

        let path =
            Path.Combine(Path.GetTempPath(), $"buk-callable-look-exclusive-{Guid.NewGuid():N}.bki")

        try
            match Projection.emit ProjectionFixture.trust path forged with
            | Error(VerificationFailed _) -> ()
            | result -> failwithf "exclusive relation from a Look struct source reached projection: %A" result
        finally
            if File.Exists path then
                File.Delete path

    // Decision FR1 at the importer: a failure fact wraps one result-shaped atom of a borrow, an
    // exclusive borrow, a backing or an owned payload. The relation codec refuses every other
    // inner kind and a nested failure (BKI201), and the consumer's boundary check refuses a
    // failure fact on a function without a failure type or with a path outside the failure type,
    // while the fact the producer could state on a failing function is admitted.
    [<Fact; Trait("Category", "Projection")>]
    member _.``an imported failure fact is admitted only in its four kinds on a failing function``() =
        for name, row in
            [ "an event", "failure:invalidated|o|n:p0"
              "a disjoint pair", "failure:disjoint|o|p0"
              "a prior payload", "failure:prior|o|p0"
              "a crossing", "failure:crossing|o|send"
              "a generation bound", "failure:generation|o|p0"
              "a nested failure", "failure:failure:shared|o|p0"
              "a target that is no result", "failure:shared|p0|p1" ] do
            match ProjectionCodec.decodeRelation (Encoding.UTF8.GetBytes(row + "\n")) with
            | Error _ -> ()
            | Ok descriptor -> failwithf "a forged failure fact (%s) decoded: %A" name descriptor

        match ProjectionCodec.decodeRelation (Encoding.UTF8.GetBytes "failure:shared|o|p0\n") with
        | Ok _ -> ()
        | Error failure -> failwithf "the admitted failure borrow was refused: %A" failure

        let context = SemanticContext.create ()

        let bound =
            "module Model.Fail; export struct Bad { Value: i32; } export func Fl(s: Span[u8]): i32 fails Span[u8] { fail s; } export func Keep(s: Span[u8]): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
            |> ProjectionFixture.get

        let project targets tooling =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                targets
                tooling
                None
            |> ProjectionFixture.get

        // Bad is four bytes; the Span[u8] application is a pointer and a length.
        let preliminary = project [] None

        let layouts =
            Projection.publicAbiTypeKeys preliminary.Declarations preliminary.TypeApplications preliminary.FixedArrays
            |> Seq.map (fun key ->
                key,
                (if key = ProjectionFixture.key "model/Model.Fail/type/Bad" then
                     { Size = 4; Alignment = 4 }
                 else
                     { Size = 16; Alignment = 8 }))
            |> Seq.toList

        let projected =
            project
                [ Projection.targetOverlay
                      (Buk.Project.Target.admittedHost () |> ProjectionFixture.get).Triple
                      64
                      layouts ]
                (Some ProjectionFixture.tooling)

        let consume declarationName relation =
            let summary =
                RelationDescriptor.create [ relation ]
                |> Helpers.get
                |> Projection.relationSummary

            let forged =
                { projected with
                    Relations = summary :: (projected.Relations |> List.filter (_.Hash >> (<>) summary.Hash))
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.Name = declarationName then
                                { declaration with
                                    Relations = [ summary.Hash ] }
                            else
                                declaration) }

            let path =
                Path.Combine(Path.GetTempPath(), $"buk-fr1-failure-fact-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path forged with
                | Error failure -> Error(sprintf "%A" failure)
                | Ok _ ->
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        path
                    |> Result.mapError (sprintf "%A")
                    |> Result.bind (fun dependency ->
                        Service.compileSourceFreeConsumer
                            (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                            (SourceFileId.create 32)
                            (Encoding.UTF8.GetBytes
                                "module Main; import Model.Fail.{Fl, Keep}; export func Main(): i32 { var a: [u8; 4] = [1; 4]; let x = Fl(a.AsSpan()) catch { _ => 0, }; return Keep(a.AsSpan()) + x + 42; }")
                            dependency
                        |> Result.map ignore
                        |> Result.mapError (sprintf "%A"))
            finally
                if File.Exists path then
                    File.Delete path

        let failure path =
            FailureRelation(SharedBorrow({ Root = ResultRoot; Path = path }, [ { Root = ParameterRoot 0; Path = [] } ]))

        match consume "Fl" (failure []) with
        | Ok() -> ()
        | Error problem -> failwithf "the failure borrow a failing function states was refused: %A" problem

        for name, declaration, relation in
            [ "a function without a failure type", "Keep", failure []
              "a path outside the failure type", "Fl", failure [ "Nope" ] ] do
            match consume declaration relation with
            | Error _ -> ()
            | Ok() -> failwithf "a forged failure fact on %s reached a consumer" name

    // BA11 (BORROW-PRECISION-001 T4.1): a Take input is a transfer source, so a slot reads
    // `backed_by(result, m)` for a lone writable transfer and loans nothing. A forged member
    // that keeps the slot's transfer reading but takes its write token by Look claims a
    // transfer for a Look input: callers would loan nothing of a token whose referent the
    // result still writes. The importer's conformance verification refuses it (BKI202).
    [<Fact; Trait("Category", "Projection"); Trait("Category", "BorrowCore")>]
    member _.``a forged slot transfer from a Look input is refused``() =
        let context = SemanticContext.create ()

        let bound =
            "module Transfer.Model; export interface Pass { func Hand(take m: MutableSpan[u8]): MutableSpan[u8]; } export struct Impl { N: u8; } conform Impl to Pass { func Hand(take m: MutableSpan[u8]): MutableSpan[u8] { return m; } }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

        let hand =
            projected.Declarations
            |> List.pick (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration interface' when declaration.Name = "Pass" ->
                    Some(List.exactlyOne interface'.Methods)
                | _ -> None)

        let transfer =
            projected.Relations
            |> List.find (fun relation -> hand.Relations |> List.contains relation.Hash)

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            RelationDescriptor.relations transfer.Descriptor
        )

        let verify (bundle: ProjectionInput) =
            let byKey =
                bundle.Declarations
                |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
                |> Map.ofList

            let verification =
                Projection.conformanceVerificationContext
                    (fun hash ->
                        bundle.Relations
                        |> List.tryFind (fun relation -> relation.Hash = hash)
                        |> Option.map _.Descriptor)
                    byKey
                    bundle.TypeApplications
                    bundle.FixedArrays
                    Map.empty
                    []
                    bundle.Conformances

            bundle.Conformances
            |> List.map (Projection.verifyConformanceInContext verification)

        Assert.All(verify projected, fun result -> Assert.Equal(Ok(), result))

        let lookMember =
            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration callable when declaration.Name = "Hand" ->
                            { declaration with
                                Shape =
                                    FunctionDeclaration
                                        { callable with
                                            Parameters =
                                                callable.Parameters
                                                |> List.map (fun parameter -> { parameter with Mode = Look }) } }
                        | _ -> declaration) }

        Assert.Contains(
            verify lookMember,
            fun result ->
                match result with
                | Error(VerificationFailed message) -> message.StartsWith("BKI202", StringComparison.Ordinal)
                | _ -> false
        )

    // Decision CRS1 at the importer: a Change input is a retention source for its allocation
    // backing only, named as a whole input that is not a write token. The importer reads an
    // imported function's relations through RelationDescriptor.validateSignature (BKI223), so a
    // forged Change-source `backed_by` naming a Change write token, the target itself or a path
    // of the source is refused, while the whole Change input the producer could state is admitted.
    [<Fact; Trait("Category", "Projection")>]
    member _.``an imported Change-source retention names a whole input that is not a write token``() =
        let context = SemanticContext.create ()

        let bound =
            "module Model.Core; export struct Cell { Value: i32; } export func Keep(change target: Cell, change source: Cell, change token: MutableSpan[u8]) { }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
            |> ProjectionFixture.get

        let project targets tooling =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                targets
                tooling
                None
            |> ProjectionFixture.get

        // Cell is four bytes; the MutableSpan[u8] application is a pointer and a length.
        let preliminary = project [] None

        let layouts =
            Projection.publicAbiTypeKeys preliminary.Declarations preliminary.TypeApplications preliminary.FixedArrays
            |> Seq.map (fun key ->
                key,
                (if key = ProjectionFixture.key "model/Model.Core/type/Cell" then
                     { Size = 4; Alignment = 4 }
                 else
                     { Size = 16; Alignment = 8 }))
            |> Seq.toList

        let projected =
            project
                [ Projection.targetOverlay
                      (Buk.Project.Target.admittedHost () |> ProjectionFixture.get).Triple
                      64
                      layouts ]
                (Some ProjectionFixture.tooling)

        let parameter index path =
            { Root = ParameterRoot index
              Path = path }

        let consume relation =
            let summary =
                RelationDescriptor.create [ relation ]
                |> Helpers.get
                |> Projection.relationSummary

            let forged =
                { projected with
                    Relations = summary :: (projected.Relations |> List.filter (_.Hash >> (<>) summary.Hash))
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.Name = "Keep" then
                                { declaration with
                                    Relations = [ summary.Hash ] }
                            else
                                declaration) }

            let path =
                Path.Combine(Path.GetTempPath(), $"buk-crs1-change-source-{Guid.NewGuid():N}.bki")

            try
                Projection.emit ProjectionFixture.trust path forged
                |> ProjectionFixture.get
                |> ignore

                let dependency =
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        path
                    |> ProjectionFixture.get

                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 31)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Cell, Keep}; export func Main(): i32 { return 42; }")
                    dependency
                |> Result.map ignore
            finally
                if File.Exists path then
                    File.Delete path

        match consume (BackedBy(parameter 0 [], [ parameter 1 [] ])) with
        | Ok() -> ()
        | Error failure -> failwithf "the whole Change source CRS1 admits was refused: %A" failure

        for name, forged in
            [ "Change write token", BackedBy(parameter 0 [], [ parameter 2 [] ])
              "the target itself", BackedBy(parameter 0 [], [ parameter 0 [] ])
              "a path of the source", BackedBy(parameter 0 [], [ parameter 1 [ "Value" ] ]) ] do
            match consume forged with
            | Error failure when (sprintf "%A" failure).Contains("BKI223", StringComparison.Ordinal) -> ()
            | result -> failwithf "forged Change-source retention (%s) reached a consumer: %A" name result

    // C5 (CO-R41 interim; review rev-c5-1 F5/F6): a retention into a callable's environment
    // (`backed_by(self, s)`) is not carried onto the captures yet, so the importer refuses that
    // atom on a callable type of every invocation mode (BKI223), on a public declaration and on a
    // capsule's private declaration alike; the unforged bundle is admitted.
    [<Fact; Trait("Category", "Projection")>]
    member _.``an imported callable type stating retention into its environment is refused``() =
        let context = SemanticContext.create ()

        let bound =
            "module Model.Core; export type Keep = func change(take s: Span[u8]); export type Look = func(take s: Span[u8]); export type Eat = func take(take s: Span[u8]); type Hold = func change(take s: Span[u16]); func Feed(change h: Hold): i32 { let b: [u16; 1] = [1; 1]; h(b.AsSpan()); return 42; } export func Make[T](value: T): i32 { var n: i32 = 0; var h: Hold = |take s| { n = 1; }; return Feed(change h); }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
            |> ProjectionFixture.get

        let project targets tooling =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                targets
                tooling
                None
            |> ProjectionFixture.get

        // The public ABI types here: a Span[u8] application (a pointer and a length) and
        // the callable types (a code pointer, an environment and its drop).
        let preliminary = project [] None

        let layouts =
            Projection.publicAbiTypeKeys preliminary.Declarations preliminary.TypeApplications preliminary.FixedArrays
            |> Seq.map (fun key ->
                key,
                (if (StableKey.value key).Contains("/type/callable/", StringComparison.Ordinal) then
                     { Size = 24; Alignment = 8 }
                 else
                     { Size = 16; Alignment = 8 }))
            |> Seq.toList

        let projected =
            project
                [ Projection.targetOverlay
                      (Buk.Project.Target.admittedHost () |> ProjectionFixture.get).Triple
                      64
                      layouts ]
                (Some ProjectionFixture.tooling)

        let summary =
            RelationDescriptor.create
                [ BackedBy({ Root = EnvironmentRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ]
            |> Helpers.get
            |> Projection.relationSummary

        // A forged copy of a callable declaration stating the retention, under the structural
        // key and name its shape implies (BKI201 would refuse any other).
        let withRetention (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration({ Kind = CallableTypeContract shape } as contract) ->
                let forged =
                    { shape with
                        Relations = [ summary.Hash ] }

                let identity =
                    ProjectionIndexVerify.callableTypeIdentity
                        (CallableShapeContract.identityFlags forged)
                        forged.Invocation
                        forged.ParameterModes
                        (forged.ParameterKeys
                         @ [ forged.ResultKey ]
                         @ (forged.FailureKey |> Option.toList))
                        (ProjectionIndexVerify.callableExecutionIdentity forged.Execution)
                        forged.Effects
                        (forged.Relations |> List.map ContentHash.value)
                        forged.Accesses

                [ { declaration with
                      DeclarationKey = ProjectionFixture.key $"buk.structural/type/callable/{identity}"
                      Name = $"Callable_{identity}"
                      Shape =
                          TypeDeclaration
                              { contract with
                                  Kind = CallableTypeContract forged } } ]
            | _ -> []

        // Every public ABI type's layout, the forged declarations' included.
        let retarget (input: ProjectionInput) =
            { input with
                Targets =
                    [ Projection.targetOverlay
                          (Buk.Project.Target.admittedHost () |> ProjectionFixture.get).Triple
                          64
                          (Projection.publicAbiTypeKeys input.Declarations input.TypeApplications input.FixedArrays
                           |> Seq.map (fun key ->
                               key,
                               (if (StableKey.value key).Contains("/type/callable/", StringComparison.Ordinal) then
                                    { Size = 24; Alignment = 8 }
                                else
                                    { Size = 16; Alignment = 8 }))
                           |> Seq.toList) ] }

        let callable (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration { Kind = CallableTypeContract _ } -> true
            | _ -> false

        let consume (forge: ProjectionInput -> ProjectionInput) =
            let forged =
                forge
                    { projected with
                        Relations = summary :: (projected.Relations |> List.filter (_.Hash >> (<>) summary.Hash)) }
                |> retarget

            let path =
                Path.Combine(Path.GetTempPath(), $"buk-c5-environment-retention-{Guid.NewGuid():N}.bki")

            try
                Projection.emit ProjectionFixture.trust path forged
                |> Result.bind (fun _ ->
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        path)
                |> Result.mapError (sprintf "%A")
                |> Result.bind (fun dependency ->
                    Service.compileSourceFreeConsumer
                        (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                        (SourceFileId.create 31)
                        (Encoding.UTF8.GetBytes
                            "module Main; import Model.Core.{Keep, Look, Eat, Make}; export func Main(): i32 { return Make(1); }")
                        dependency
                    |> Result.map ignore
                    |> Result.mapError (sprintf "%A"))
            finally
                if File.Exists path then
                    File.Delete path

        match consume id with
        | Ok() -> ()
        | Error failure -> failwithf "the unforged bundle was refused: %A" failure

        Assert.True(
            projected.Generics
            |> List.exists (fun capsule -> capsule.PrivateDeclarations |> List.exists callable),
            sprintf
                "the capsule of Make carries the private callable type Hold: %A"
                (projected.Generics
                 |> List.collect (fun capsule ->
                     capsule.PrivateDeclarations |> List.map (fun declaration -> declaration.Name)))
        )

        // The importer's relation/signature check (BKI223), run by SourceFreeDependencies over
        // the bundle's declarations and over each selected capsule's private declarations
        // (F6), refuses each forged declaration. The forged copy carries the structural key
        // its shape implies; an end-to-end forged bundle needs every reference to the key
        // rewritten as well, so the check is exercised on the decoded contracts here.
        let descriptors hash =
            if hash = summary.Hash then
                Some summary.Descriptor
            else
                projected.Relations
                |> List.tryFind (fun relation -> relation.Hash = hash)
                |> Option.map _.Descriptor

        let refused name (declarations: DeclarationContract list) =
            Assert.False(declarations.IsEmpty, $"no {name} to forge")

            Assert.False(
                Projection.relationSignatureMismatch descriptors projected.TypeApplications declarations,
                $"the unforged {name} is refused"
            )

            Assert.True(
                Projection.relationSignatureMismatch
                    descriptors
                    projected.TypeApplications
                    (declarations |> List.collect withRetention),
                $"a forged environment retention on {name} is admitted"
            )

        // The aliases name structural callable declarations; forge the one of each mode.
        let invocation (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration { Kind = CallableTypeContract shape } -> Some shape.Invocation
            | _ -> None

        for mode in [ Change; Look; Take ] do
            refused
                $"public {mode} callable type"
                (projected.Declarations
                 |> List.filter (fun declaration -> invocation declaration = Some mode))

        refused
            "the capsule's private callable type"
            (projected.Generics
             |> List.collect _.PrivateDeclarations
             |> List.filter (invocation >> Option.isSome))

    [<Fact; Trait("Category", "Projection")>]
    member _.``borrowed sealed case pattern does not claim payload Take``() =
        let context = SemanticContext.create ()

        let bound =
            "module Aggregate.Api; @move_only export struct Token { Value: i32; } export sealed union Choice { Some(Token), Empty } export func Read[T](value: Choice, marker: T): i32 { if value is .Some(item) { return item.Value; } return 0; }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

        let read =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Read")

        match read.Shape with
        | FunctionDeclaration function' ->
            Assert.True(read.GenericCapsule.IsSome)
            Assert.True(function'.OpaqueAccess.IsNone)
        | _ -> failwith "expected Read function declaration"

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``inline opaque representation stays outside public declarations``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-opaque-private-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let signer, verifier = ProjectionAuthority.createEphemeral ()
            let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            let project name hiddenType publicType hiddenSize =
                let context = SemanticContext.create ()

                let bound =
                    $"module Aggregate.Api; export opaque Hidden {{ Value: {hiddenType}; }} export sealed struct Public {{ Value: {publicType}; }}"
                    |> Helpers.parse
                    |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

                let layout key =
                    let text = StableKey.value key

                    if text.EndsWith("/Hidden", StringComparison.Ordinal) then
                        { Size = hiddenSize
                          Alignment = hiddenSize }
                    elif
                        text.EndsWith("/Public", StringComparison.Ordinal)
                        || text.EndsWith("/i32", StringComparison.Ordinal)
                    then
                        { Size = 4; Alignment = 4 }
                    elif text.EndsWith("/i64", StringComparison.Ordinal) then
                        { Size = 8; Alignment = 8 }
                    else
                        { Size = 0; Alignment = 1 }

                let target =
                    Projection.publicAbiTypeKeys projected.Declarations projected.TypeApplications projected.FixedArrays
                    |> Set.toList
                    |> List.map (fun key -> key, layout key)
                    |> Projection.targetOverlay host.Triple 64

                let path = Path.Combine(root, name + ".bki")
                let input = { projected with Targets = [ target ] }
                let publicHash = Projection.emit signer path input |> ProjectionFixture.get

                let verified =
                    Projection.openBundle path
                    |> Result.bind (Projection.authenticate verifier ProjectionFixture.package ProjectionFixture.cohort)
                    |> Result.bind Projection.verify
                    |> ProjectionFixture.get

                input, verified, publicHash, target.Hash

            let original, verified, publicHash, targetHash = project "original" "i32" "i32" 4

            let changed, changedVerified, changedPublicHash, changedTargetHash =
                project "private-changed" "i64" "i32" 8

            let hidden (declarations: DeclarationContract list) =
                declarations |> List.find (fun declaration -> declaration.Name = "Hidden")

            let fields declaration =
                match declaration.Shape with
                | TypeDeclaration shape -> shape.Fields
                | _ -> failwith "expected type declaration"

            Assert.Empty(fields (hidden (Projection.declarations verified)))
            Assert.Empty(fields (hidden (Projection.declarations changedVerified)))

            Assert.Single(fields (hidden (Projection.opaqueRepresentations verified)))
            |> ignore

            Assert.Single(fields (hidden (Projection.opaqueRepresentations changedVerified)))
            |> ignore

            Assert.Equal(publicHash, changedPublicHash)
            Assert.Empty(Projection.semanticDiff original.Declarations changed.Declarations)
            Assert.NotEqual(targetHash, changedTargetHash)

            let sealedChanged, _, sealedHash, _ = project "public-changed" "i32" "i64" 4
            Assert.NotEqual(publicHash, sealedHash)
            Assert.NotEmpty(Projection.semanticDiff original.Declarations sealedChanged.Declarations)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); HostileTestId("S20-FOREIGN-SEALED-SUM")>]
    member _.``foreign generic capsule cannot construct a sealed union``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-foreign-sealed-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let context = SemanticContext.create ()
            let package = ProjectionFixture.package
            let cohort = ProjectionFixture.cohort
            let signer, verifier = ProjectionAuthority.createEphemeral ()

            let bound =
                "module Aggregate.Api; export sealed union Choice[T] { Some(T), Empty } export func MakeChoice[T](take value: T): Choice[T] { return Choice[T].Some(value); } export func Forward[T](take value: T): Choice[T] { return MakeChoice[T](take value); } export func Consume[T](take value: Choice[T]): T { return match value { .Some(take item) => item, .Empty => panic, }; }"
                |> Helpers.parse
                |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
                |> ProjectionFixture.get

            let projected =
                Service.projectPackageInterface package cohort (SemanticContext.builtins context) bound [] None None
                |> ProjectionFixture.get

            let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            let target =
                Projection.publicAbiTypeKeys projected.Declarations projected.TypeApplications projected.FixedArrays
                |> Set.toList
                |> List.map (fun key -> key, { Size = 0; Alignment = 1 })
                |> Projection.targetOverlay host.Triple 64

            let projected = { projected with Targets = [ target ] }

            let forward =
                projected.Declarations
                |> List.find (fun declaration -> declaration.Name = "Forward")

            let make =
                projected.Declarations
                |> List.find (fun declaration -> declaration.Name = "MakeChoice")

            let consume =
                projected.Declarations
                |> List.find (fun declaration -> declaration.Name = "Consume")

            let forwardHash = forward.GenericCapsule.Value

            let forwardCapsule =
                projected.Generics |> List.find (fun capsule -> capsule.Hash = forwardHash)

            let load name input declaration =
                let path = Path.Combine(root, name + ".bki")
                Projection.emit signer path input |> ProjectionFixture.get |> ignore

                Projection.openBundle path
                |> Result.bind (Projection.authenticate verifier package cohort)
                |> Result.bind Projection.verify
                |> Result.bind (Projection.loadGeneric declaration.GenericCapsule.Value cohort)

            load "owner" projected make |> ProjectionFixture.get |> ignore
            load "owner-consume" projected consume |> ProjectionFixture.get |> ignore

            let foreignModule = ProjectionFixture.key "model/Foreign"
            let foreignKey = ProjectionFixture.key "model/Foreign/function/Forward"

            let foreignCapsule =
                { forwardCapsule with
                    DefinitionKey = foreignKey
                    BodyKey =
                        ProjectionFixture.key (
                            (StableKey.value forwardCapsule.BodyKey)
                                .Replace(StableKey.value forward.DeclarationKey, StableKey.value foreignKey)
                        )
                    Definitions =
                        forwardCapsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = forward.DeclarationKey then
                                { definition with
                                    DefinitionKey = foreignKey }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            let foreign =
                { projected with
                    // The forged module is a listed member, so verification reaches the capsule.
                    Modules = foreignModule :: projected.Modules
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = forward.DeclarationKey then
                                { declaration with
                                    DeclarationKey = foreignKey
                                    ModuleKey = foreignModule
                                    GenericCapsule = Some foreignCapsule.Hash }
                            else
                                declaration)
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = forwardHash then
                                foreignCapsule
                            else
                                capsule) }

            let foreignForward =
                foreign.Declarations
                |> List.find (fun declaration -> declaration.DeclarationKey = foreignKey)

            load "foreign-valid" foreign foreignForward |> ProjectionFixture.get |> ignore

            let mutable changed = 0

            let rec forgeNode (node: GenericHirNode) =
                if node.Kind = "call" then
                    let payload =
                        node.Children
                        |> List.pick (fun child ->
                            if child.Kind = "pass" then
                                child.Children |> List.tryHead
                            else
                                None)

                    let caseKey = ProjectionFixture.key $"{StableKey.value node.NodeTypeKey}/case/Some"

                    changed <- changed + 1

                    { node with
                        Kind = "sum-case"
                        Keys = [ node.NodeTypeKey; caseKey ]
                        Numbers = []
                        Flags = []
                        Texts = []
                        Children = [ payload ] }
                else
                    { node with
                        Children = node.Children |> List.map forgeNode }

            let forgedCapsule =
                { foreignCapsule with
                    Definitions =
                        foreignCapsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = foreignKey then
                                { definition with
                                    Body = definition.Body |> List.map forgeNode }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            Assert.Equal(1, changed)

            let forgedForward =
                { foreignForward with
                    GenericCapsule = Some forgedCapsule.Hash }

            let forged =
                { foreign with
                    Declarations =
                        foreign.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = foreignKey then
                                forgedForward
                            else
                                declaration)
                    Generics =
                        foreign.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = foreignCapsule.Hash then
                                forgedCapsule
                            else
                                capsule) }

            match load "foreign-forged" forged forgedForward with
            | Error(VerificationFailed message) -> Assert.Contains("opaque-access", message)
            | result -> failwithf "foreign sealed construction reached import: %A" result

            let consumeHash = consume.GenericCapsule.Value

            let consumeCapsule =
                projected.Generics |> List.find (fun capsule -> capsule.Hash = consumeHash)

            let foreignConsumeKey = ProjectionFixture.key "model/Foreign/function/Consume"

            let foreignConsumeCapsule =
                { consumeCapsule with
                    DefinitionKey = foreignConsumeKey
                    BodyKey =
                        ProjectionFixture.key (
                            (StableKey.value consumeCapsule.BodyKey)
                                .Replace(StableKey.value consume.DeclarationKey, StableKey.value foreignConsumeKey)
                        )
                    Definitions =
                        consumeCapsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = consume.DeclarationKey then
                                { definition with
                                    DefinitionKey = foreignConsumeKey }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            let foreignConsume =
                { consume with
                    DeclarationKey = foreignConsumeKey
                    ModuleKey = foreignModule
                    Shape =
                        match consume.Shape with
                        | FunctionDeclaration shape -> FunctionDeclaration { shape with OpaqueAccess = None }
                        | _ -> failwith "expected function"
                    GenericCapsule = Some foreignConsumeCapsule.Hash }

            let foreignPattern =
                { projected with
                    Modules = foreignModule :: projected.Modules
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = consume.DeclarationKey then
                                foreignConsume
                            else
                                declaration)
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = consumeHash then
                                foreignConsumeCapsule
                            else
                                capsule) }

            match load "foreign-pattern" foreignPattern foreignConsume with
            | Error(VerificationFailed message) -> Assert.Contains("opaque-access", message)
            | result -> failwithf "foreign sealed consuming pattern reached import: %A" result

            let choice =
                projected.Declarations
                |> List.find (fun declaration -> declaration.Name = "Choice")

            let choiceApplication =
                projected.TypeApplications @ foreignCapsule.PrivateTypeApplications
                |> List.find (fun application -> application.TemplateKey = choice.DeclarationKey)

            let helperKey =
                ProjectionFixture.key $"{StableKey.value choiceApplication.TypeKey}/member/Forged"

            let ownerCapsule =
                projected.Generics
                |> List.find (fun capsule -> capsule.Hash = make.GenericCapsule.Value)

            let helper =
                ownerCapsule.Definitions
                |> List.find (fun definition -> definition.DefinitionKey = make.DeclarationKey)
                |> fun definition ->
                    { definition with
                        DefinitionKey = helperKey }

            let mutable helperCalls = 0

            let rec callHelper (node: GenericHirNode) =
                if node.Kind = "call" then
                    helperCalls <- helperCalls + 1

                    { node with
                        Keys = helperKey :: (node.Keys |> List.tail) }
                else
                    { node with
                        Children = node.Children |> List.map callHelper }

            let spoofedCapsule =
                { foreignCapsule with
                    Definitions =
                        helper
                        :: (foreignCapsule.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = foreignKey then
                                    { definition with
                                        Body = definition.Body |> List.map callHelper }
                                else
                                    definition)) }
                |> Projection.rehashGenericCapsule

            Assert.Equal(1, helperCalls)

            let spoofedForward =
                { foreignForward with
                    GenericCapsule = Some spoofedCapsule.Hash }

            let spoofed =
                { foreign with
                    Declarations =
                        foreign.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = foreignKey then
                                spoofedForward
                            else
                                declaration)
                    Generics =
                        foreign.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = foreignCapsule.Hash then
                                spoofedCapsule
                            else
                                capsule) }

            match load "foreign-helper" spoofed spoofedForward with
            | Error(VerificationFailed message) -> Assert.Contains("opaque-access", message)
            | result -> failwithf "foreign sealed helper spoof reached import: %A" result
        finally
            Directory.Delete(root, true)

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
                            "module Main; import model.{Narrow}; export func Main(): i32 { let wide: u32 = 42; Narrow(false, wide); return 42; }")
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

    // Scalar pattern bounds travel in generic capsules as signed numbers or canonical
    // unsigned decimal texts under a type key. A rehashed capsule whose pattern forges
    // the width, carrier, spelling or order, or shrinks the coverage of a match that has
    // no fallback, is refused by rehydration or the HIR verifier at the consumer.
    [<Theory;
      InlineData("Digit", "none");
      InlineData("Digit", "out-of-width");
      InlineData("Digit", "reversed");
      InlineData("Digit", "negative-text");
      InlineData("Digit", "overflow-text");
      InlineData("Digit", "space-text");
      InlineData("Digit", "leading-zero");
      InlineData("Digit", "signed-carrier");
      InlineData("Digit", "wider-type");
      InlineData("Sign", "none");
      InlineData("Sign", "coverage-shrink");
      InlineData("Sign", "unsigned-carrier");
      Trait("Category", "Projection")>]
    member _.``projected scalar patterns reject hostile bounds and coverage``(ownerName: string, mutation: string) =
        ProjectionFixture.withBundle (fun root _ ->
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse
                    "module model; export func Digit[T](marker: T, value: u8): i32 { marker; return match value { b'0'..=b'9' => 1, _ => 0, }; } export func Sign[T](marker: T, value: i8): i32 { marker; return match value { -128..=-1 => 1, 0..=127 => 2, }; }"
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
                        || name.EndsWith("/i8", StringComparison.Ordinal)
                        || name.EndsWith("/bool", StringComparison.Ordinal)
                    then
                        { Size = 1; Alignment = 1 }
                    elif name.EndsWith("/i32", StringComparison.Ordinal) then
                        { Size = 4; Alignment = 4 }
                    else
                        { Size = 0; Alignment = 1 })
                |> Projection.targetOverlay host.Triple 64

            let input =
                { preliminary with
                    Targets = [ target ] }

            let owner =
                input.Declarations
                |> List.find (fun declaration -> declaration.Name = ownerName)

            let capsule =
                input.Generics
                |> List.find (fun capsule -> Some capsule.Hash = owner.GenericCapsule)

            let rec scalarNodes (node: GenericHirNode) =
                [ if node.Kind.StartsWith("pattern.scalar-", StringComparison.Ordinal) then
                      yield node
                  yield! node.Children |> List.collect scalarNodes ]

            let patterns =
                capsule.Definitions
                |> List.collect (fun definition -> definition.Body |> List.collect scalarNodes)

            if ownerName = "Digit" then
                let digit = Assert.Single patterns
                Assert.Equal("pattern.scalar-unsigned", digit.Kind)
                Assert.Equal<string list>([ "48"; "57" ], digit.Texts)
            else
                Assert.Equal(2, patterns.Length)

                patterns
                |> List.iter (fun node -> Assert.Equal("pattern.scalar-signed", node.Kind))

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

            let call =
                if ownerName = "Digit" then
                    "let byte: u8 = 55; return Digit(false, byte) + 41;"
                else
                    "let value: i8 = 127; return Sign(false, value) + 40;"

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
                            $"module Main; import model.{{{ownerName}}}; export func Main(): i32 {{ {call} }}")
                        dependency
                    |> Result.mapError (sprintf "%A")

            let retype (key: StableKey) =
                (StableKey.value key).Replace("/u8", "/u16")
                |> StableKey.create
                |> Result.toOption
                |> Option.get

            let mutable forgedNodes = 0

            let rec forge (node: GenericHirNode) =
                let node =
                    { node with
                        Children = node.Children |> List.map forge }

                let mutate (node: GenericHirNode) =
                    forgedNodes <- forgedNodes + 1

                    match mutation with
                    | "out-of-width" -> { node with Texts = [ "48"; "256" ] }
                    | "reversed" -> { node with Texts = [ "57"; "48" ] }
                    | "negative-text" -> { node with Texts = [ "-1"; "57" ] }
                    | "overflow-text" ->
                        { node with
                            Texts = [ "18446744073709551616"; "57" ] }
                    | "space-text" -> { node with Texts = [ " 48"; "57" ] }
                    | "leading-zero" -> { node with Texts = [ "048"; "57" ] }
                    | "signed-carrier" ->
                        { node with
                            Kind = "pattern.scalar-signed"
                            Numbers = [ 48L; 57L ]
                            Texts = [] }
                    | "wider-type" ->
                        { node with
                            Keys = node.Keys |> List.map retype }
                    | "coverage-shrink" -> { node with Numbers = [ 0L; 126L ] }
                    | "unsigned-carrier" ->
                        { node with
                            Kind = "pattern.scalar-unsigned"
                            Numbers = []
                            Texts = [ "0"; "127" ] }
                    | _ -> node

                match mutation, node.Kind, node.Numbers with
                | "none", _, _ -> node
                | ("coverage-shrink" | "unsigned-carrier"), "pattern.scalar-signed", [ 0L; 127L ] -> mutate node
                | _, "pattern.scalar-unsigned", _ -> mutate node
                | _ -> node

            let forged =
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map forge }) }
                |> Projection.rehashGenericCapsule

            let result = load ($"scalar-pattern-{ownerName}-{mutation}") (replace forged)

            if mutation = "none" then
                result |> ProjectionFixture.get |> ignore
            else
                Assert.Equal(1, forgedNodes)
                Assert.True(result |> Result.isError, $"forged {mutation} capsule was admitted"))

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects impossible sealed and opaque shape flags``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-shapes-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let input = ProjectionFixture.input ()
            let signer, _ = ProjectionAuthority.createEphemeral ()

            let rewrite shape =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = ProjectionFixture.cell then
                                { declaration with
                                    Shape = TypeDeclaration shape }
                            else
                                declaration) }

            let cellShape =
                input.Declarations
                |> List.find (fun declaration -> declaration.DeclarationKey = ProjectionFixture.cell)
                |> fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration shape -> shape
                    | _ -> failwith "cell fixture is not a type declaration"

            let forged =
                [ "struct-inline", { cellShape with InlineOpaque = true }
                  "opaque-sealed",
                  { cellShape with
                      Kind = OpaqueContract(ProjectionFixture.key "buk.builtin/i32")
                      Sealed = true
                      Fields = [] }
                  "opaque-representation",
                  { cellShape with
                      Kind = OpaqueInlineContract
                      InlineOpaque = true
                      Representation = Some TransparentRepresentation } ]

            for name, shape in forged do
                let path = Path.Combine(root, name + ".bki")

                match Projection.emit signer path (rewrite shape) with
                | Error(VerificationFailed _) -> ()
                | result -> failwithf "expected impossible shape rejection for %s, got %A" name result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects forged opaque access owner and field keys``() =
        let context = SemanticContext.create ()

        let source =
            "module Aggregate.Api; export sealed struct Public { Value: i32; } export opaque Hidden { Value: i32; Other: i32; export func Read[T](self, marker: T): i32 { return self.Value; } }"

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

        let read =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Read")

        let access =
            match read.Shape with
            | FunctionDeclaration function' ->
                function'.OpaqueAccess
                |> Option.defaultWith (fun () -> failwith "expected opaque access contract")
            | _ -> failwith "expected Read function declaration"

        let reject name forgedAccess =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-opaque-access-{name}-{Guid.NewGuid():N}.bki")

            try
                let forged =
                    { input with
                        Declarations =
                            input.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey <> read.DeclarationKey then
                                    declaration
                                else
                                    match declaration.Shape with
                                    | FunctionDeclaration function' ->
                                        { declaration with
                                            Shape =
                                                FunctionDeclaration
                                                    { function' with
                                                        OpaqueAccess = Some forgedAccess } }
                                    | _ -> declaration) }

                match Projection.emit ProjectionFixture.trust path forged with
                | Error(VerificationFailed _) -> ()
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
                        |> Result.bind (fun verified ->
                            read.GenericCapsule
                            |> Option.map (fun hash -> Projection.loadGeneric hash ProjectionFixture.cohort verified)
                            |> Option.defaultValue (Error(VerificationFailed "missing generic capsule")))

                    match result with
                    | Error(VerificationFailed _) -> ()
                    | other -> failwithf "expected forged opaque access rejection for %s, got %A" name other
                | other -> failwithf "expected forged opaque access rejection for %s, got %A" name other
            finally
                if File.Exists path then
                    File.Delete path

        let rejectSelfConsistent name forgedAccess =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-opaque-access-self-consistent-{name}-{Guid.NewGuid():N}.bki")

            try
                let genericHash =
                    read.GenericCapsule
                    |> Option.defaultWith (fun () -> failwith "expected Read generic capsule")

                let generic =
                    input.Generics |> List.find (fun capsule -> capsule.Hash = genericHash)

                let forgedGeneric =
                    { generic with
                        Definitions =
                            generic.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = read.DeclarationKey then
                                    { definition with
                                        OpaqueAccess = Some forgedAccess }
                                else
                                    definition) }
                    |> Projection.rehashGenericCapsule

                let forgedDeclarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey <> read.DeclarationKey then
                            declaration
                        else
                            match declaration.Shape with
                            | FunctionDeclaration function' ->
                                { declaration with
                                    GenericCapsule = Some forgedGeneric.Hash
                                    Shape =
                                        FunctionDeclaration
                                            { function' with
                                                OpaqueAccess = Some forgedAccess } }
                            | _ -> declaration)

                let forged =
                    { input with
                        Declarations = forgedDeclarations
                        Generics =
                            input.Generics
                            |> List.map (fun capsule ->
                                if capsule.Hash = generic.Hash then
                                    forgedGeneric
                                else
                                    capsule) }

                match Projection.emit ProjectionFixture.trust path forged with
                | Error(VerificationFailed _) -> ()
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
                        |> Result.bind (Projection.loadGeneric forgedGeneric.Hash ProjectionFixture.cohort)

                    match result with
                    | Error(VerificationFailed _) -> ()
                    | other -> failwithf "expected self-consistent forged access rejection for %s, got %A" name other
                | other -> failwithf "expected self-consistent forged access rejection for %s, got %A" name other
            finally
                if File.Exists path then
                    File.Delete path

        let hiddenOwner, hiddenField = access.Fields |> List.exactlyOne
        let otherField = ProjectionFixture.key $"{StableKey.value hiddenOwner}/field/Other"

        reject
            "unknown-field"
            { access with
                Fields = [ hiddenOwner, ProjectionFixture.key $"{StableKey.value hiddenOwner}/field/Unknown" ] }

        reject
            "mismatched-owner"
            { access with
                Fields = [ ProjectionFixture.key "model/Aggregate.Api/type/Public", hiddenField ] }

        reject
            "unknown-construction"
            { access with
                Construction = [ ProjectionFixture.key "model/Aggregate.Api/type/Missing" ] }

        reject
            "same-module-construction"
            { access with
                Construction = [ ProjectionFixture.key "model/Aggregate.Api/type/Public" ] }

        for name, field, operation in
            [ "forged-look", otherField, AccessLook
              "forged-change", hiddenField, AccessChange
              "forged-take", hiddenField, AccessTake ] do
            reject
                name
                { access with
                    Operations = [ hiddenOwner, field, OpaqueDirect, operation ] }

        rejectSelfConsistent
            "same-module-body-forgery"
            { access with
                Construction = [ ProjectionFixture.key "model/Aggregate.Api/type/Public" ]
                Operations = [ hiddenOwner, hiddenField, OpaqueDirect, AccessChange ] }

        rejectSelfConsistent
            "receiver-mode-forgery"
            { access with
                Operations = [ hiddenOwner, hiddenField, OpaqueView, AccessLook ] }

    // BORROW-CLOSEOUT-002 C11 (BKI201): an exported generic may construct and read an opaque type
    // its package keeps private. The owner is absent from the public index, so the index check leaves
    // it to the capsule check, which binds every row to the capsule body. The honest capsule loads;
    // a forged private-owner row, on the declaration alone or on declaration and capsule together,
    // is rejected.
    [<Fact; Trait("Category", "Projection")>]
    member _.``generic capsule admits a private opaque owner and rejects forged private owner rows``() =
        let context = SemanticContext.create ()

        let source =
            "module Aggregate.Api; opaque Hidden { Value: i32; Other: i32; } export func Read[T](marker: T): i32 { let h = Hidden { Value: 42, Other: 0 }; return h.Value; }"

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

        let read =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Read")

        let access =
            match read.Shape with
            | FunctionDeclaration function' ->
                function'.OpaqueAccess
                |> Option.defaultWith (fun () -> failwith "expected opaque access contract")
            | _ -> failwith "expected Read function declaration"

        let hiddenOwner = access.Construction |> List.exactlyOne
        Assert.DoesNotContain(input.Declarations, fun declaration -> declaration.DeclarationKey = hiddenOwner)

        let genericHash =
            read.GenericCapsule
            |> Option.defaultWith (fun () -> failwith "expected Read generic capsule")

        let generic =
            input.Generics |> List.find (fun capsule -> capsule.Hash = genericHash)

        let load name (bundle: ProjectionInput) hash =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-opaque-private-owner-{name}-{Guid.NewGuid():N}.bki")

            try
                Projection.emit ProjectionFixture.trust path bundle
                |> Result.bind (fun _ ->
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify
                    |> Result.bind (Projection.loadGeneric hash ProjectionFixture.cohort)
                    |> Result.map ignore)
            finally
                if File.Exists path then
                    File.Delete path

        match load "honest" input genericHash with
        | Ok() -> ()
        | other -> failwithf "expected the private opaque owner capsule to load, got %A" other

        let withAccess forgeDeclaration forgeCapsule (forgedAccess: OpaqueAccessContract) =
            let forgedGeneric =
                if forgeCapsule then
                    { generic with
                        Definitions =
                            generic.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = read.DeclarationKey then
                                    { definition with
                                        OpaqueAccess = Some forgedAccess }
                                else
                                    definition) }
                    |> Projection.rehashGenericCapsule
                else
                    generic

            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey <> read.DeclarationKey then
                            declaration
                        else
                            match declaration.Shape with
                            | FunctionDeclaration function' ->
                                { declaration with
                                    GenericCapsule = Some forgedGeneric.Hash
                                    Shape =
                                        if forgeDeclaration then
                                            FunctionDeclaration
                                                { function' with
                                                    OpaqueAccess = Some forgedAccess }
                                        else
                                            declaration.Shape }
                            | _ -> declaration)
                Generics =
                    input.Generics
                    |> List.map (fun capsule ->
                        if capsule.Hash = generic.Hash then
                            forgedGeneric
                        else
                            capsule) },
            forgedGeneric.Hash

        let hiddenField = ProjectionFixture.key $"{StableKey.value hiddenOwner}/field/Value"
        let otherField = ProjectionFixture.key $"{StableKey.value hiddenOwner}/field/Other"

        for name, forgedAccess in
            [ "unknown-field",
              { access with
                  Fields = [ hiddenOwner, ProjectionFixture.key $"{StableKey.value hiddenOwner}/field/Unknown" ] }
              "unread-field",
              { access with
                  Fields = [ hiddenOwner, otherField ] }
              "missing-construction",
              { access with
                  Construction = [ ProjectionFixture.key "model/Aggregate.Api/type/Missing" ] }
              "forged-change",
              { access with
                  Operations = [ hiddenOwner, hiddenField, OpaqueDirect, AccessChange ] }
              "forged-take",
              { access with
                  Operations = [ hiddenOwner, hiddenField, OpaqueDirect, AccessTake ] } ] do
            // The declaration alone, declaration and capsule together, and the capsule alone under
            // an honest declaration row (genericDefinitionMatchesDeclaration binds the two).
            for forgeDeclaration, forgeCapsule in [ true, false; true, true; false, true ] do
                let bundle, hash = withAccess forgeDeclaration forgeCapsule forgedAccess

                match load name bundle hash with
                | Error(VerificationFailed _) -> ()
                | other ->
                    failwithf
                        "expected forged private opaque owner row %s (declaration forged: %b, capsule forged: %b) to be rejected, got %A"
                        name
                        forgeDeclaration
                        forgeCapsule
                        other

    // BORROW-CLOSEOUT-002 C11 (BKI201, P3-3): a capsule's private opaque owner must lie in the
    // generic's own module. In a two-module package, a capsule whose private owner declaration claims
    // the other module, with its row and body otherwise consistent, is rejected by the private-index
    // re-run of the index check (its same-module owner condition).
    [<Fact; Trait("Category", "Projection")>]
    member _.``generic capsule rejects a private opaque owner claimed by another module``() =
        let context = SemanticContext.create ()

        let files =
            [ "api.buk",
              "module Aggregate.Api; opaque Hidden { Value: i32; Other: i32; } export func Read[T](marker: T): i32 { let h = Hidden { Value: 42, Other: 0 }; return h.Value; }"
              "other.buk",
              "module Aggregate.Other; opaque Hidden { Value: i32; Other: i32; } export func Ping(): i32 { return 1; }" ]

        let bound =
            files
            |> List.map (fun (file, text: string) -> $"C:/model/src/{file}", $"src/{file}", Encoding.UTF8.GetBytes text)
            |> PackageSources.create "C:/model/buk.toml" None
            |> Result.mapError string
            |> Helpers.get
            |> Parser.parsePackage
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

        let named name =
            input.Declarations |> List.find (fun declaration -> declaration.Name = name)

        let read = named "Read"
        let otherModule = (named "Ping").ModuleKey
        Assert.NotEqual(read.ModuleKey, otherModule)

        let genericHash =
            read.GenericCapsule
            |> Option.defaultWith (fun () -> failwith "expected Read generic capsule")

        let generic =
            input.Generics |> List.find (fun capsule -> capsule.Hash = genericHash)

        let hiddenOwner =
            match read.Shape with
            | FunctionDeclaration function' ->
                function'.OpaqueAccess
                |> Option.map (_.Construction >> List.exactlyOne)
                |> Option.defaultWith (fun () -> failwith "expected opaque access contract")
            | _ -> failwith "expected Read function declaration"

        let load name (bundle: ProjectionInput) hash =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-opaque-other-module-{name}-{Guid.NewGuid():N}.bki")

            try
                Projection.emit ProjectionFixture.trust path bundle
                |> Result.bind (fun _ ->
                    Projection.openBundle path
                    |> Result.bind (
                        Projection.authenticate
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                    )
                    |> Result.bind Projection.verify
                    |> Result.bind (Projection.loadGeneric hash ProjectionFixture.cohort)
                    |> Result.map ignore)
            finally
                if File.Exists path then
                    File.Delete path

        match load "honest" input genericHash with
        | Ok() -> ()
        | other -> failwithf "expected the two-module private opaque owner capsule to load, got %A" other

        Assert.Contains(generic.PrivateDeclarations, fun declaration -> declaration.DeclarationKey = hiddenOwner)

        let forgedGeneric =
            { generic with
                PrivateDeclarations =
                    generic.PrivateDeclarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = hiddenOwner then
                            { declaration with
                                ModuleKey = otherModule }
                        else
                            declaration) }
            |> Projection.rehashGenericCapsule

        let forged =
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = read.DeclarationKey then
                            { declaration with
                                GenericCapsule = Some forgedGeneric.Hash }
                        else
                            declaration)
                Generics =
                    input.Generics
                    |> List.map (fun capsule ->
                        if capsule.Hash = generic.Hash then
                            forgedGeneric
                        else
                            capsule) }

        match load "other-module" forged forgedGeneric.Hash with
        | Error(VerificationFailed _) -> ()
        | other -> failwithf "expected a private opaque owner of another module to be rejected, got %A" other

    [<Fact; Trait("Category", "Projection")>]
    member _.``generic opaque AccessTake mappings reject malformed operation owner and field``() =
        let context = SemanticContext.create ()

        let source =
            "module Aggregate.Api; export opaque Hidden[T] { Payload: T; export func Into(take self): T { return self.Payload; } } export opaque Other[T] { Payload: T; }"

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

        let declaration = input.Declarations |> List.find (fun item -> item.Name = "Into")

        let access =
            match declaration.Shape with
            | FunctionDeclaration function' ->
                function'.OpaqueAccess
                |> Option.defaultWith (fun () -> failwith "expected generic opaque AccessTake row")
            | _ -> failwith "expected Into function declaration"

        let hiddenOwner, hiddenField = access.Fields |> List.exactlyOne
        let otherOwner = ProjectionFixture.key "model/Aggregate.Api/type/Other"
        let otherField = ProjectionFixture.key $"{StableKey.value otherOwner}/field/Payload"

        let genericHash =
            declaration.GenericCapsule
            |> Option.defaultWith (fun () -> failwith "expected Into generic capsule")

        let generic =
            input.Generics |> List.find (fun capsule -> capsule.Hash = genericHash)

        let rejectSelfConsistent name forgedAccess =
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-generic-opaque-access-{name}-{Guid.NewGuid():N}.bki")

            try
                let forgedGeneric =
                    { generic with
                        Definitions =
                            generic.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = declaration.DeclarationKey then
                                    { definition with
                                        OpaqueAccess = Some forgedAccess }
                                else
                                    definition) }
                    |> Projection.rehashGenericCapsule

                let forgedDeclarations =
                    input.Declarations
                    |> List.map (fun item ->
                        if item.DeclarationKey <> declaration.DeclarationKey then
                            item
                        else
                            match item.Shape with
                            | FunctionDeclaration function' ->
                                { item with
                                    GenericCapsule = Some forgedGeneric.Hash
                                    Shape =
                                        FunctionDeclaration
                                            { function' with
                                                OpaqueAccess = Some forgedAccess } }
                            | _ -> item)

                let forged =
                    { input with
                        Declarations = forgedDeclarations
                        Generics =
                            input.Generics
                            |> List.map (fun capsule ->
                                if capsule.Hash = generic.Hash then
                                    forgedGeneric
                                else
                                    capsule) }

                match Projection.emit ProjectionFixture.trust path forged with
                | Error(VerificationFailed _) -> ()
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
                        |> Result.bind (Projection.loadGeneric forgedGeneric.Hash ProjectionFixture.cohort)

                    match result with
                    | Error(VerificationFailed _) -> ()
                    | other -> failwithf "expected malformed generic AccessTake rejection for %s, got %A" name other
                | other -> failwithf "expected malformed generic AccessTake rejection for %s, got %A" name other
            finally
                if File.Exists path then
                    File.Delete path

        for name, operations in
            [ "missing-operation", []
              "wrong-operation", [ hiddenOwner, hiddenField, OpaqueDirect, AccessLook ]
              "mapped-owner", [ otherOwner, hiddenField, OpaqueDirect, AccessTake ]
              "mapped-field", [ hiddenOwner, otherField, OpaqueDirect, AccessTake ] ] do
            rejectSelfConsistent name { access with Operations = operations }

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
                                DeclarationKey =
                                    ProjectionFixture.key "model/core/interface/iterator/member/ForgedNextIdentity" }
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

    // Decision SI6: a structural tuple has one package-independent identity. A bundle
    // that projects it under a package module, or that keeps a genuine tuple key over
    // a different element shape, is rejected; so two bundles sharing a tuple key agree.
    [<Theory;
      InlineData("package-module");
      InlineData("legacy-primary-module");
      InlineData("different-shape");
      Trait("Category", "Projection")>]
    member _.``projection rejects a structural tuple with a forged module or shape``(scenario: string) =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 903)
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

        Assert.Equal("buk.structural", StableKey.value tuple.ModuleKey)

        let forged =
            match scenario, tuple.Shape with
            | "package-module", _ ->
                { tuple with
                    ModuleKey = ProjectionFixture.key "Tuple.Api/Tuple.Api" }
            // The identity the producer emitted before SI6: the package's primary module.
            | "legacy-primary-module", _ ->
                { tuple with
                    ModuleKey = ProjectionFixture.key "model/Tuple.Api" }
            | _, TypeDeclaration({ Kind = TupleContract elements } as shape) ->
                { tuple with
                    Shape =
                        TypeDeclaration
                            { shape with
                                Kind = TupleContract(elements @ [ elements.Head ]) } }
            | _ -> failwith "expected a tuple declaration"

        let declarations =
            projected.Declarations
            |> List.map (fun declaration ->
                if declaration.DeclarationKey = tuple.DeclarationKey then
                    forged
                else
                    declaration)

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-forged-tuple-shape-" + Guid.NewGuid().ToString("N"))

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
            | Error problem -> failwithf "expected forged tuple rejection, got %A" problem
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
                | value -> failwithf "expected forged tuple rejection, got %A" value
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

        // Capsule positions are relative to the definition's origin (decision ID1b).
        let definition = source.IndexOf("export func Rebuild", StringComparison.Ordinal)

        Assert.Equal<int64 list>(
            [ int64 (source.IndexOf(reconstructionText, StringComparison.Ordinal) - definition)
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
                dependency

        try
            compile "valid" projected
            |> ProjectionFixture.get
            |> _.Artifact.Objects
            |> NativeObjects.entries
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
            "module Std.Kernel; export interface From[S] { func From(take value: S): Self [pure, noalloc]; } struct Low { Code: i32; } struct High { Error: Low; } conform High to From[Low] { func From(take value: Low): High { return High { Error: value }; } } func Counterfeit(take value: Low): High { return High { Error: value }; } func Reject(): i32 fails Low { fail Low { Code: 42 }; } export func Probe[T](marker: T): i32 { let unused = Counterfeit(Low { Code: 0 }); return Translate(marker) catch { error => error.Error.Code, }; } func Translate[T](marker: T): i32 fails High { return try Reject(); }"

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

    // A package publishes only the conformances it declares (IG6). The owner is
    // the first path segment of the key; sibling names, the dotted legacy form,
    // a bare package key and a foreign package are all refused before signing.
    [<Theory;
      InlineData("model/core/conformance/cell.iterator", true);
      InlineData("modelx/core/conformance/cell.iterator", false);
      InlineData("model.core/cell.iterator", false);
      InlineData("model", false);
      InlineData("other/model/conformance/cell.iterator", false);
      Trait("Category", "Projection")>]
    member _.``conformances are published only by their declaring package``(conformanceKey: string, owned: bool) =
        let input = ProjectionFixture.input ()
        let original = Assert.Single(input.Conformances)
        Assert.Equal("model/core/conformance/cell.iterator", StableKey.value original.ConformanceKey)

        let rekeyed =
            { input with
                Conformances =
                    [ { original with
                          ConformanceKey = ProjectionFixture.key conformanceKey } ] }

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-owner-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "model.bki")) rekeyed, owned with
            | Ok _, true -> ()
            | Error(VerificationFailed message), false -> Assert.Contains("BKI242", message)
            | other, _ -> failwithf "unexpected ownership outcome for %s: %A" conformanceKey other
        finally
            Directory.Delete(root, true)

    // Loading applies the ownership rule independently of the producer: a
    // correctly signed bundle whose conformance section names another package's
    // conformance is refused by verification (BKI242).
    [<Fact; Trait("Category", "Projection")>]
    member _.``a signed bundle that republishes a foreign conformance is refused on load``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            // Keys are stored verbatim; every key under the owned conformance is
            // re-rooted consistently and the section keeps its length.
            let owned = "model/core/conformance/cell.iterator"
            let foreign = "other/core/conformance/cell.iterator"
            Assert.Equal(owned.Length, foreign.Length)

            let oldHash, newHash =
                ProjectionFixture.rewriteSection bundlePath "conformances" (fun bytes ->
                    let text = Encoding.ASCII.GetString bytes
                    Assert.Contains(owned, text)
                    Encoding.ASCII.GetBytes(text.Replace(owned, foreign)))

            ProjectionFixture.rewriteSection bundlePath "manifest" (fun bytes ->
                let text = (Encoding.UTF8.GetString bytes).Replace(oldHash, newHash)
                let marker = "signature\t"
                let unsigned = text[.. text.IndexOf(marker, StringComparison.Ordinal) - 1]

                let signed =
                    unsigned
                    + marker
                    + ProjectionCodec.signature ProjectionFixture.trust unsigned
                    + "\n"

                Encoding.UTF8.GetBytes signed)
            |> ignore

            match
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI242", message)
            | result -> failwithf "a signed republished conformance was admitted: %A" result)

    // The conformance index (decision MR5) is verified against the conformances a bundle declares:
    // a correctly signed bundle whose index names a conformance it does not declare is refused
    // (BKI247), and so is one whose rows name declared conformances but differ from their index
    // (BKI248).
    [<Theory; InlineData("undeclared", "BKI247"); InlineData("changed", "BKI248"); Trait("Category", "Projection")>]
    member _.``a signed bundle whose conformance index misstates its conformances is refused on load``
        (mutation: string, expected: string)
        =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let oldHash, newHash =
                ProjectionFixture.rewriteSection bundlePath "conformance-index" (fun bytes ->
                    let text = Encoding.ASCII.GetString bytes

                    Assert.Equal(
                        "model/core/type/cell\tmodel/core/conformance/cell.iterator\tmodel/core/interface/iterator\tNext\n",
                        text
                    )

                    let changed =
                        match mutation with
                        | "undeclared" -> text.Replace("conformance/cell.iterator\t", "conformance/cell.iteratoz\t")
                        | _ -> text.Replace("\tNext\n", "\tNexu\n")

                    Encoding.ASCII.GetBytes changed)

            ProjectionFixture.rewriteSection bundlePath "manifest" (fun bytes ->
                let text = (Encoding.UTF8.GetString bytes).Replace(oldHash, newHash)
                let marker = "signature\t"
                let unsigned = text[.. text.IndexOf(marker, StringComparison.Ordinal) - 1]

                let signed =
                    unsigned
                    + marker
                    + ProjectionCodec.signature ProjectionFixture.trust unsigned
                    + "\n"

                Encoding.UTF8.GetBytes signed)
            |> ignore

            match
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
            with
            | Error(VerificationFailed message) -> Assert.Contains(expected, message)
            | result -> failwithf "a signed bundle with a misstated conformance index was admitted: %A" result)

    // Decision MR9: a package declaration key outside `<package>/<module>/<kind>/<name>` is refused
    // (BKI249) when a bundle is signed and when it is loaded.
    [<Fact; Trait("Category", "Projection")>]
    member _.``a declaration key outside the key grammar is refused on emit and on load``() =
        let answer key =
            { DeclarationKey = ProjectionFixture.key key
              ModuleKey = ProjectionFixture.moduleKey
              Name = "Answer"
              ConstantParameters = []
              ConstructorParameters = []
              Shape = ConstantDeclaration(ProjectionFixture.key "buk.builtin/i32", Int32ConstantContract 42)
              Relations = []
              GenericCapsule = None
              CodeSymbol = None }

        let withAnswer key =
            let input = ProjectionFixture.input ()

            { input with
                Declarations = input.Declarations @ [ answer key ] }

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-grammar-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            match
                Projection.emit ProjectionFixture.trust (Path.Combine(root, "bad.bki")) (withAnswer "model/core/Answer")
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI249", message)
            | other -> failwithf "a declaration key outside the grammar was signed: %A" other

            let bundlePath = Path.Combine(root, "good.bki")

            Projection.emit ProjectionFixture.trust bundlePath (withAnswer "model/core/const/Answer")
            |> ProjectionFixture.get
            |> ignore

            let oldHash, newHash =
                ProjectionFixture.rewriteSection
                    bundlePath
                    "declarations"
                    (ProjectionFixture.replaceAscii "model/core/const/Answer" "model/core/cons0/Answer")

            resign bundlePath [ oldHash, newHash ]

            match verifyBundle bundlePath with
            | Error(VerificationFailed message) -> Assert.Contains("BKI249", message)
            | other -> failwithf "a signed declaration key outside the grammar was admitted: %A" other
        finally
            Directory.Delete(root, true)

    // A package root `buk.` is reserved for compiler-owned identities: signing refuses it (BKI251).
    [<Fact; Trait("Category", "Projection")>]
    member _.``a bundle of a package rooted at buk is refused``() =
        let input =
            { ProjectionFixture.input () with
                Package = ProjectionFixture.key "buk.model"
                Conformances = [] }

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-root-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "buk.bki")) input with
            | Error(VerificationFailed message) -> Assert.Contains("BKI251", message)
            | other -> failwithf "a buk-rooted package was signed: %A" other
        finally
            Directory.Delete(root, true)

        // Loading refuses it too, before any other check: a correctly signed manifest whose
        // package root is rewritten to `buk.m` (artifacts and source-free dependencies bypass the
        // manifest loader's PRJ008).
        ProjectionFixture.withBundle (fun _ bundlePath ->
            ProjectionFixture.rewriteSection bundlePath "manifest" (fun bytes ->
                let text = Encoding.UTF8.GetString bytes
                Assert.StartsWith("package\tmodel\n", text)
                let text = "package\tbuk.m\n" + text.Substring "package\tmodel\n".Length
                let marker = "signature\t"
                let unsigned = text[.. text.IndexOf(marker, StringComparison.Ordinal) - 1]

                unsigned
                + marker
                + ProjectionCodec.signature ProjectionFixture.trust unsigned
                + "\n"
                |> Encoding.UTF8.GetBytes)
            |> ignore

            match
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        (ProjectionFixture.key "buk.m")
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI251", message)
            | other -> failwithf "a signed buk-rooted bundle was admitted: %A" other)

    // The conformance-index codec is canonical and bounded: noncanonical or duplicate rows, bad or
    // unsorted member names and a wrong field count are malformed (BKI162), and a section with a
    // bad member name is refused on load.
    [<Fact; Trait("Category", "Projection")>]
    member _.``the conformance index codec refuses noncanonical and malformed rows``() =
        let row = "model/core/type/cell\tmodel/core/conformance/c\tmodel/core/interface/i\t"

        let decode (text: string) =
            match ProjectionConformanceIndex.decode (Encoding.UTF8.GetBytes text) with
            | Error(Malformed message) -> Assert.Contains("BKI162", message)
            | other -> failwithf "malformed conformance index %A was decoded: %A" text other

        decode (row + "b\n" + row + "a\n")
        decode (row + "a\n" + row + "a\n")
        decode (row + "b,a\n")
        decode (row + "a,,b\n")
        decode (row + "a-b\n")
        decode "model/core/type/cell\tmodel/core/conformance/c\ta\n"

        match ProjectionConformanceIndex.decode (Encoding.UTF8.GetBytes(row + "a,b\n")) with
        | Ok [ entry ] -> Assert.Equal<string list>([ "a"; "b" ], entry.Members)
        | other -> failwithf "a canonical row was refused: %A" other

        ProjectionFixture.withBundle (fun _ bundlePath ->
            let oldHash, newHash =
                ProjectionFixture.rewriteSection
                    bundlePath
                    "conformance-index"
                    (ProjectionFixture.replaceAscii "\tNext\n" "\tNe-t\n")

            resign bundlePath [ oldHash, newHash ]

            match verifyBundle bundlePath with
            | Error(Malformed message) -> Assert.Contains("BKI162", message)
            | other -> failwithf "a malformed conformance index was admitted: %A" other)

    // Decision ID1b: a conformance row orders its derived constraints by spelling, so one meaning
    // has one byte form; the decoder refuses the same constraints in another order (review r1 F3).
    [<Fact; Trait("Category", "Projection")>]
    member _.``conformance constraints out of canonical order are refused``() =
        let input = ProjectionFixture.input ()
        let conformance = Assert.Single(input.Conformances)

        let constraint' subject =
            { SubjectTypeKey = ProjectionFixture.key subject
              InterfaceKey = ProjectionFixture.iterator
              ArgumentTypeKeys = [] }

        let spellings =
            [ constraint' "model/core/type/a"; constraint' "model/core/type/b" ]
            |> List.map (ProjectionCodec.encodeConstraint >> ProjectionCodec.encodeText)
            |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))

        let canonical = String.concat "," spellings
        let reversed = String.concat "," (List.rev spellings)

        let encoded =
            ProjectionCodec.encodeConformances
                [ { conformance with
                      Constraints = [ constraint' "model/core/type/b"; constraint' "model/core/type/a" ] } ]
            |> Encoding.UTF8.GetString

        Assert.Contains(canonical, encoded)

        match ProjectionCodec.decodeConformances (Encoding.UTF8.GetBytes encoded) with
        | Ok [ decoded ] -> Assert.Equal(2, decoded.Constraints.Length)
        | other -> failwithf "canonical constraints were refused: %A" other

        match ProjectionCodec.decodeConformances (Encoding.UTF8.GetBytes(encoded.Replace(canonical, reversed))) with
        | Error(Malformed message) -> Assert.Contains("BKI115", message)
        | other -> failwithf "noncanonical constraints were decoded: %A" other

    // Decision ID1b: take-failure dispositions are ordered by parameter index, and each parameter's
    // dispositions by their spelling (canonicalTakeFailures); the decoder refuses either list out of
    // that order (review r1 F3).
    [<Fact; Trait("Category", "Projection")>]
    member _.``take-failure dispositions out of canonical order are refused``() =
        let input = ProjectionFixture.input ()

        let declaration =
            input.Declarations
            |> List.find (fun candidate ->
                match candidate.Shape with
                | FunctionDeclaration _ -> true
                | _ -> false)

        let function' =
            match declaration.Shape with
            | FunctionDeclaration value -> value
            | _ -> failwith "unreachable"

        let first = DischargedContract(ProjectionFixture.key "model/core/function/a")
        let second = DischargedContract(ProjectionFixture.key "model/core/function/b")

        let encoded =
            ProjectionCodec.encodeDeclarations
                [ { declaration with
                      Shape =
                          FunctionDeclaration
                              { function' with
                                  TakeFailureDispositions = [ 1, [ second; first ]; 0, [ ReturnedContract ] ] } } ]
            |> Encoding.UTF8.GetString

        // The shape field (the sixth) of the one row holds the dispositions, base64-encoded.
        let shapeText (encoded: string) =
            (encoded.TrimEnd('\n').Split('\t')[5]
             |> Convert.FromBase64String
             |> Encoding.UTF8.GetString)

        let withShape (encoded: string) (shape: string) =
            let fields = encoded.TrimEnd('\n').Split('\t')
            fields[5] <- Convert.ToBase64String(Encoding.UTF8.GetBytes shape)
            String.Join("\t", fields) + "\n"

        let dispositions = "d:model/core/function/a;d:model/core/function/b"
        let canonical = "0=r,1=" + dispositions
        let shape = shapeText encoded
        Assert.Contains(canonical, shape)

        match ProjectionCodec.decodeDeclarations (Encoding.UTF8.GetBytes encoded) with
        | Ok [ decoded ] ->
            match decoded.Shape with
            | FunctionDeclaration value ->
                Assert.Equal<(int * TakeFailureDispositionContract list) list>(
                    [ 0, [ ReturnedContract ]; 1, [ first; second ] ],
                    value.TakeFailureDispositions
                )
            | other -> failwithf "unexpected declaration %A" other
        | other -> failwithf "canonical take-failure dispositions were refused: %A" other

        // The unchanged shape re-encoded by hand decodes: the forgeries below differ only in order.
        Assert.True(
            ProjectionCodec.decodeDeclarations (Encoding.UTF8.GetBytes(withShape encoded shape))
            |> Result.isOk
        )

        for forged in
            [ shape.Replace(canonical, "1=" + dispositions + ",0=r")
              shape.Replace(canonical, "0=r,1=d:model/core/function/b;d:model/core/function/a") ] do
            Assert.NotEqual<string>(shape, forged)

            match ProjectionCodec.decodeDeclarations (Encoding.UTF8.GetBytes(withShape encoded forged)) with
            | Error(Malformed message) -> Assert.Contains("BKI154", message)
            | other -> failwithf "noncanonical take-failure dispositions were decoded: %A" other

    // TV-12 negative twin: the index verifier admits a `@cleanup` owner that is MustDrop by
    // closure (it stores a Shared claim), and still refuses the same cleanup once the forged owner
    // is MustDrop by neither its root bit nor a stored field (BKI201).
    [<Fact; Trait("Category", "Projection")>]
    member _.``a cleanup owner forged to hold no MustDrop value is refused``() =
        let context = SemanticContext.create ()

        let bound =
            "module Cleanup.Owner; export struct State { Value: i32; } export struct Holder { State: Shared[State]; @cleanup export func Close(take self) { self.State.Release(); return; } }"
            |> Helpers.parse
            |> Binding.bindPackageModule
                "cleanup-owner"
                None
                None
                (Helpers.canonicalStdAuthority "cleanup-owner")
                context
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

        let mutable changed = 0

        let forged =
            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration type' when type'.Fields |> List.exists (fun field -> field.Name = "State") ->
                            changed <- changed + 1
                            Assert.False(type'.MustDropRoot)

                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            Fields =
                                                type'.Fields
                                                |> List.map (fun field ->
                                                    { field with
                                                        TypeKey = ProjectionFixture.key "buk.builtin/i32" }) } }
                        | _ -> declaration) }

        Assert.Equal(1, changed)

        for name, package, admitted in [ "control", projected, true; "forged", forged, false ] do
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-cleanup-owner-{name}-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path package, admitted with
                | Ok _, true -> ()
                | Error(VerificationFailed message), false -> Assert.Contains("BKI201", message)
                | result, _ -> failwithf "cleanup owner %s: unexpected projection result %A" name result
            finally
                if File.Exists path then
                    File.Delete path

    // TV-12b (review P3-4): the index verifier admits the genuine Returned|Committed(Eat) union and
    // refuses a Committed disposition whose target is no non-failing declared function (a failing
    // function, or a key the index does not declare). The index carries no bodies, so whether the
    // body really calls the target rests on the signed artifact, not on this check.
    [<Fact>]
    member _.``a forged committed take-failure disposition is refused``() =
        let context = SemanticContext.create ()

        let bound =
            "module Take.Union; export struct Rejected { L: List[i32]; } export func Eat(take l: List[i32]): i32 { return 0; } export func Reject(v: i32, take l: List[i32]): i32 fails Rejected { if v == 0 { Eat(take l); return 0; } fail Rejected { L: take l }; }"
            |> Helpers.parse
            |> Binding.bindPackageModule "take-union" None None (Helpers.canonicalStdAuthority "take-union") context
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

        let reject =
            projected.Declarations
            |> List.find (fun declaration ->
                match declaration.Shape with
                | FunctionDeclaration function' -> not function'.TakeFailureDispositions.IsEmpty
                | _ -> false)

        let forge target =
            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration function' when declaration.DeclarationKey = reject.DeclarationKey ->
                            let rows =
                                function'.TakeFailureDispositions
                                |> List.map (fun (index, dispositions) ->
                                    index,
                                    dispositions
                                    |> List.map (function
                                        | CommittedContract _ -> CommittedContract target
                                        | other -> other))

                            Assert.Contains(
                                rows,
                                fun (_, dispositions) ->
                                    dispositions
                                    |> List.exists (fun disposition -> disposition = CommittedContract target)
                            )

                            { declaration with
                                Shape =
                                    FunctionDeclaration
                                        { function' with
                                            TakeFailureDispositions = rows } }
                        | _ -> declaration) }

        for name, package, admitted in
            [ "control", projected, true
              "failing-target", forge reject.DeclarationKey, false
              "undeclared-target", forge (ProjectionFixture.key "app/Take.Union/function/Missing"), false ] do
            let path =
                Path.Combine(Path.GetTempPath(), $"buk-take-union-{name}-{Guid.NewGuid():N}.bki")

            try
                match Projection.emit ProjectionFixture.trust path package, admitted with
                | Ok _, true -> ()
                | Error(VerificationFailed message), false -> Assert.Contains("BKI201", message)
                | result, _ -> failwithf "take-failure disposition %s: unexpected projection result %A" name result
            finally
                if File.Exists path then
                    File.Delete path

    // TV-12b (BP-R37): the index and capsule verifiers check the one canonical form the encoder
    // writes (canonicalTakeFailures: a Committed before a Returned disposition, by spelling),
    // never a structural sort of the contract cases; reordered, duplicated or repeated rows stay
    // refused. The importer restores the semantic order (canonicalTakeFailureDispositions).
    [<Fact; Trait("Category", "Projection")>]
    member _.``take-failure rows are checked in their encoded canonical order``() =
        let committed = CommittedContract(ProjectionFixture.key "model/core/function/a")

        Assert.True(ProjectionCodec.isCanonicalTakeFailures [ 0, [ committed; ReturnedContract ] ])
        Assert.True(ProjectionCodec.isCanonicalTakeFailures [ 0, [ ReturnedContract ]; 2, [ committed ] ])
        Assert.False(ProjectionCodec.isCanonicalTakeFailures [ 0, [ ReturnedContract; committed ] ])
        Assert.False(ProjectionCodec.isCanonicalTakeFailures [ 0, [ committed; committed ] ])
        Assert.False(ProjectionCodec.isCanonicalTakeFailures [ 1, [ ReturnedContract ]; 0, [ ReturnedContract ] ])
        Assert.False(ProjectionCodec.isCanonicalTakeFailures [ 0, [ ReturnedContract ]; 0, [ ReturnedContract ] ])

        Assert.Equal<(int * TakeFailureDisposition list) list>(
            [ 0, [ Returned; Committed(FunctionId.create 3) ] ],
            OwnershipObligations.canonicalTakeFailureDispositions [ 0, [ Committed(FunctionId.create 3); Returned ] ]
        )

    // Decision ID1b in capsule definitions: take-failure parameters are in increasing index order,
    // each at most once; the generic-definition decoder refuses reordered or duplicated
    // parameters like the declaration decoder (review r2 F7).
    [<Fact; Trait("Category", "Projection")>]
    member _.``capsule take-failure parameters out of canonical order are refused``() =
        let definition = List.head ProjectionFixture.generic.Definitions

        let encoded =
            ProjectionCodec.encodeGenericDefinition
                { definition with
                    TakeFailureDispositions = [ 1, [ ReturnedContract ]; 0, [ ReturnedContract ] ] }

        let canonical = "0=r,1=r"
        Assert.Contains(canonical, encoded)

        match ProjectionCodec.decodeGenericDefinition encoded with
        | Ok decoded ->
            Assert.Equal<(int * TakeFailureDispositionContract list) list>(
                [ 0, [ ReturnedContract ]; 1, [ ReturnedContract ] ],
                decoded.TakeFailureDispositions
            )
        | Error problem -> failwithf "canonical capsule take-failure parameters were refused: %A" problem

        for forged in [ encoded.Replace(canonical, "1=r,0=r"); encoded.Replace(canonical, "0=r,0=r") ] do
            Assert.NotEqual<string>(encoded, forged)

            match ProjectionCodec.decodeGenericDefinition forged with
            | Error(Malformed message) -> Assert.Contains("BKI154", message)
            | other -> failwithf "noncanonical capsule take-failure parameters were decoded: %A" other

    // The conformance index is part of the public contract identity: the same declarations and
    // conformances with another index hash differently, and the admitted index is the derived one.
    [<Fact; Trait("Category", "Projection")>]
    member _.``the conformance index is part of the public contract identity``() =
        let input = ProjectionFixture.input ()

        let derived =
            ProjectionConformanceIndex.derive input.TypeApplications input.Conformances

        let contract index =
            ProjectionCompanions.publicContractHash
                input.Modules
                input.Declarations
                input.TypeApplications
                input.FixedArrays
                (ProjectionCodec.encodeConformances input.Conformances)
                (ProjectionConformanceIndex.encode index)
                []

        Assert.Equal<ConformanceIndexEntry list>(
            [ { Head = ProjectionFixture.cell
                Conformance = Assert.Single(input.Conformances).ConformanceKey
                Interface = ProjectionFixture.iterator
                Members = [ "Next" ] } ],
            derived
        )

        Assert.NotEqual(contract derived, contract (List.tail derived))

        ProjectionFixture.withBundle (fun _ bundlePath ->
            let bundle =
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> ProjectionFixture.get

            Assert.Equal<Set<ConformanceIndexEntry>>(
                Set.ofList derived,
                Set.ofList (Projection.conformanceIndex bundle)
            ))

    // RE1 source lists are part of relation identity. A published set that is narrowed
    // or widened under the unchanged identity is refused, and so is a narrowed set whose
    // shipped generic body returns from a source outside it: a consumer trusting it
    // would release a listed source's loan too early.
    [<Fact; Trait("Category", "Projection"); Trait("Category", "BorrowCore")>]
    member _.``forged any-source relation sets are refused``() =
        let context = SemanticContext.create ()

        let bound =
            "module Aggregate.Api; export struct Buffer { Bytes: [u8; 4]; } export func Pick[T](change left: Buffer, change right: Buffer, first: bool, marker: T): MutableSpan[u8] { if first { return left.Bytes.AsMutableSpan(); } return right.Bytes.AsMutableSpan(); }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

        let pick =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Pick")

        let published =
            projected.Relations
            |> List.find (fun relation -> pick.Relations |> List.contains relation.Hash)

        let result = { Root = ResultRoot; Path = [] }

        let left =
            { Root = ParameterRoot 0
              Path = [ "Bytes" ] }

        let right =
            { Root = ParameterRoot 1
              Path = [ "Bytes" ] }

        Assert.Contains(ExclusiveBorrow(result, [ left; right ]), RelationDescriptor.relations published.Descriptor)

        let narrowed =
            RelationDescriptor.create [ ExclusiveBorrow(result, [ left ]); BackedBy(result, [ left ]) ]
            |> ProjectionFixture.get

        let widened =
            RelationDescriptor.create
                [ ExclusiveBorrow(result, [ left; right ])
                  BackedBy(result, [ left; right ])
                  InvalidatedBy(result, NextChange left) ]
            |> ProjectionFixture.get

        let sameIdentity descriptor =
            { projected with
                Relations =
                    projected.Relations
                    |> List.map (fun relation ->
                        if relation.Hash = published.Hash then
                            { relation with
                                Descriptor = descriptor }
                        else
                            relation) }

        let narrowedSummary = Projection.relationSummary narrowed

        let rehashed =
            { projected with
                Relations = narrowedSummary :: projected.Relations
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = pick.DeclarationKey then
                            { declaration with
                                Relations =
                                    declaration.Relations
                                    |> List.map (fun hash ->
                                        if hash = published.Hash then narrowedSummary.Hash else hash) }
                        else
                            declaration) }

        let root =
            Path.Combine(Path.GetTempPath(), "buk-any-source-forged-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let genuine = Path.Combine(root, "genuine.bki")

            Projection.emit ProjectionFixture.trust genuine projected
            |> ProjectionFixture.get
            |> ignore

            verifyBundle genuine
            |> Result.bind (Projection.loadGeneric pick.GenericCapsule.Value ProjectionFixture.cohort)
            |> ProjectionFixture.get
            |> ignore

            // Each forgery is refused by its own check (RELATION-ANY-SOURCE-002): a row whose
            // descriptor no longer matches its identity at emission, and a rehashed narrowing
            // by the shipped body's verification when the capsule is loaded.
            let refusals =
                [ "narrowed-same-identity",
                  sameIdentity narrowed,
                  "BKI206 companion identity does not match canonical content"
                  "widened-same-identity",
                  sameIdentity widened,
                  "BKI206 companion identity does not match canonical content"
                  "narrowed-outside-body",
                  rehashed,
                  "BKI229 generic public contract disagrees with its executable definition" ]
                |> List.map (fun (name, forged, expected) ->
                    let path = Path.Combine(root, name + ".bki")

                    let refusal =
                        match Projection.emit ProjectionFixture.trust path forged with
                        | Error error -> sprintf "emit: %A" error
                        | Ok _ ->
                            // Bundle verification admits declarations lazily; the shipped generic
                            // body is checked against its declaration when it is loaded.
                            match
                                verifyBundle path
                                |> Result.bind (
                                    Projection.loadGeneric pick.GenericCapsule.Value ProjectionFixture.cohort
                                )
                            with
                            | Error error -> sprintf "load: %A" error
                            | Ok _ -> failwithf "forged any-source relation set %s was admitted" name

                    name, expected, refusal)

            for name, expected, refusal in refusals do
                Assert.True(
                    refusal.Contains(expected: string),
                    sprintf "%s was refused by an unexpected check: %s" name refusal
                )
        finally
            Directory.Delete(root, true)

    // RE1 source lists are unordered upper bounds, so a relation section is admitted
    // only in its normalized spelling. Hostile rows that reorder, repeat, split or
    // empty an exclusive source list are refused at decode, each by its own check.
    [<Fact; Trait("Category", "Projection"); Trait("Category", "BorrowCore")>]
    member _.``noncanonical any-source relation rows are refused at decode``() =
        let decode (rows: string list) =
            (rows |> String.concat "\n") + "\n"
            |> Encoding.UTF8.GetBytes
            |> ProjectionCodec.decodeRelation

        let refusedWith (code: string) rows =
            match decode rows with
            | Error(Malformed message)
            | Error(VerificationFailed message) -> Assert.StartsWith(code, message)
            | Error other -> failwithf "rows %A were refused for another reason: %A" rows other
            | Ok _ -> failwithf "noncanonical rows %A were admitted" rows

        match decode [ "exclusive|o|p0,p1" ] with
        | Ok descriptor ->
            let parameter index =
                { Root = ParameterRoot index
                  Path = [] }

            Assert.Equal<BoundaryRelation list>(
                [ ExclusiveBorrow({ Root = ResultRoot; Path = [] }, [ parameter 0; parameter 1 ]) ],
                RelationDescriptor.relations descriptor
            )
        | Error problem -> failwithf "the canonical source list was refused: %A" problem

        refusedWith "BKI117" [ "exclusive|o|p1,p0" ]
        refusedWith "BKI117" [ "exclusive|o|p0,p0,p1" ]
        refusedWith "BKI117" [ "backed|o|p1,p0"; "exclusive|o|p0,p1" ]
        refusedWith "BKI201" [ "exclusive|o|p0"; "exclusive|o|p1" ]
        refusedWith "BKI201" [ "exclusive|o|" ]

    // FN2 and RELATION-ANY-SOURCE-002: the prior-payload atom has one wire row, `prior|<target>|<token>`,
    // and a malformed row is refused at decode; a source list that names a place and a part
    // of it is not canonical (`.SharedFrom(other, other.Bytes)` is `.SharedFrom(other)`).
    [<Fact; Trait("Category", "Projection"); Trait("Category", "BorrowCore")>]
    member _.``prior payload and subsumed source rows decode canonically or are refused``() =
        let decode (rows: string list) =
            (rows |> String.concat "\n") + "\n"
            |> Encoding.UTF8.GetBytes
            |> ProjectionCodec.decodeRelation

        let result = { Root = ResultRoot; Path = [] }

        let parameter index =
            { Root = ParameterRoot index
              Path = [] }

        match decode [ "prior|o|p0" ] with
        | Ok descriptor ->
            Assert.Equal<BoundaryRelation list>(
                [ PriorBackedBy(result, parameter 0) ],
                RelationDescriptor.relations descriptor
            )
        | Error problem -> failwithf "the canonical prior-payload row was refused: %A" problem

        for rows in [ [ "prior|o|" ]; [ "prior|o|p0,p1" ]; [ "prior|o" ]; [ "prior|o|p0|p1" ] ] do
            match decode rows with
            | Error(Malformed message)
            | Error(VerificationFailed message) -> Assert.StartsWith("BKI", message)
            | Error other -> failwithf "rows %A were refused for another reason: %A" rows other
            | Ok _ -> failwithf "malformed prior-payload rows %A were admitted" rows

        let whole =
            RelationDescriptor.create [ SharedBorrow(result, [ parameter 0 ]); BackedBy(result, [ parameter 0 ]) ]
            |> ProjectionFixture.get

        let overlapping =
            RelationDescriptor.create
                [ SharedBorrow(
                      result,
                      [ parameter 0
                        { Root = ParameterRoot 0
                          Path = [ "Bytes" ] } ]
                  )
                  BackedBy(
                      result,
                      [ parameter 0
                        { Root = ParameterRoot 0
                          Path = [ "Bytes" ] } ]
                  ) ]
            |> ProjectionFixture.get

        Assert.Equal(whole, overlapping)
        Assert.Equal((Projection.relationSummary whole).Hash, (Projection.relationSummary overlapping).Hash)

        let part =
            RelationAtom.ofPlace
                { Root = ParameterRoot 0
                  Path = [ "Bytes" ] }

        match decode [ $"backed|o|p0,{part}"; $"shared|o|p0,{part}" ] with
        | Error(Malformed message)
        | Error(VerificationFailed message) -> Assert.StartsWith("BKI117", message)
        | result -> failwithf "a subsumed source row was admitted: %A" result

    // FN2: a published `prior_backed_by` names one whole Change write token. A forged
    // descriptor that names the Look span instead claims a prior payload of a value that has
    // no referent; the importer refuses it (BKI223).
    [<Fact; Trait("Category", "Projection"); Trait("Category", "BorrowCore")>]
    member _.``a forged prior payload of a Look input is refused``() =
        let context = SemanticContext.create ()

        let bound =
            "module Exchange.Model; export func Stated(change slot: MutView[Span[u8]], next: Span[u8]): Span[u8] [prior_backed_by(result, slot), backed_by(slot, next)] { return slot.Replace(next); }"
            |> Helpers.parse
            |> Binding.bindPackageModule "model" None None (Helpers.canonicalStdAuthority "model") context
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

        let stated =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = "Stated")

        let published =
            projected.Relations
            |> List.find (fun relation -> stated.Relations |> List.contains relation.Hash)

        let result = { Root = ResultRoot; Path = [] }

        let slot = { Root = ParameterRoot 0; Path = [] }

        let next = { Root = ParameterRoot 1; Path = [] }

        Assert.Contains(PriorBackedBy(result, slot), RelationDescriptor.relations published.Descriptor)

        let forged =
            RelationDescriptor.create [ PriorBackedBy(result, next); BackedBy(slot, [ next ]) ]
            |> ProjectionFixture.get

        // Rehashed, so only the relation's authority can refuse it.
        let forgedSummary = Projection.relationSummary forged

        let rehashed =
            { projected with
                Relations = forgedSummary :: projected.Relations
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = stated.DeclarationKey then
                            { declaration with
                                Relations =
                                    declaration.Relations
                                    |> List.map (fun hash ->
                                        if hash = published.Hash then forgedSummary.Hash else hash) }
                        else
                            declaration) }

        let mismatch (bundle: ProjectionInput) =
            Projection.relationSignatureMismatch
                (fun hash ->
                    bundle.Relations
                    |> List.tryFind (fun relation -> relation.Hash = hash)
                    |> Option.map _.Descriptor)
                bundle.TypeApplications
                bundle.Declarations

        Assert.False(mismatch projected)
        Assert.True(mismatch rehashed)

    // Every row-based section decodes through decodeRows, during verify and lazy loads alike,
    // outside the archive reader's handler: invalid UTF-8 in any section is a located BKI104,
    // never an exception (fuzz finding, bki-relation seed 1 case 9; BP-R64).
    [<Fact; Trait("Category", "Projection")>]
    member _.``row sections holding invalid UTF-8 are refused as BKI104``() =
        let damaged = Encoding.UTF8.GetBytes "crossing|p0/Qnl0ZXM=|send\n"
        damaged[5] <- 0xC3uy

        let refused name result =
            match result with
            | Error(Malformed message) -> Assert.StartsWith("BKI104", message)
            | other -> failwithf "%s did not refuse invalid UTF-8 as BKI104: %A" name other

        refused "rows" (ProjectionCodec.decodeRows damaged)
        refused "relation" (ProjectionCodec.decodeRelation damaged)
        refused "declarations" (ProjectionCodec.decodeDeclarations damaged)
