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

module private ProjectionFixture =
    let get =
        function
        | Ok value -> value
        | Error problem -> failwithf "expected success, got %A" problem

    let key value = StableKey.create value |> get
    let trust, verifier = ProjectionAuthority.createEphemeral ()

    let rewriteSection (path: string) (expectedName: string) (rewrite: byte array -> byte array) =
        let bytes = File.ReadAllBytes path
        let count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4))
        let mutable cursor = 12
        let mutable found = None

        for _ in 1..count do
            let nameLength =
                int (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor, 2)))

            cursor <- cursor + 2
            let name = Encoding.UTF8.GetString(bytes, cursor, nameLength)
            cursor <- cursor + nameLength
            let offset = int (BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(cursor, 8)))
            cursor <- cursor + 8
            let length = int (BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(cursor, 4)))
            cursor <- cursor + 4
            let hashOffset = cursor
            cursor <- cursor + 64

            if name = expectedName then
                found <- Some(offset, length, hashOffset)

        let offset, length, hashOffset =
            found |> Option.defaultWith (fun () -> failwith $"missing {expectedName}")

        let original = bytes[offset .. offset + length - 1]
        let changed: byte array = rewrite (Array.copy original)
        Assert.Equal(length, changed.Length)
        Buffer.BlockCopy(changed, 0, bytes, offset, length)
        let oldHash = ContentHash.ofBytes original |> ContentHash.value
        let newHash = ContentHash.ofBytes changed |> ContentHash.value
        Buffer.BlockCopy(Encoding.ASCII.GetBytes newHash, 0, bytes, hashOffset, 64)
        File.WriteAllBytes(path, bytes)
        oldHash, newHash

    let replaceAscii (oldText: string) (newText: string) (bytes: byte array) =
        Assert.Equal(oldText.Length, newText.Length)
        let oldBytes = Encoding.ASCII.GetBytes oldText

        let index =
            bytes |> Array.windowed oldBytes.Length |> Array.findIndex ((=) oldBytes)

        Buffer.BlockCopy(Encoding.ASCII.GetBytes newText, 0, bytes, index, newText.Length)
        bytes

    let cohort = "buk-0.1|projection-6|generic-ir-1|relation-1"
    let package = key "model"
    let moduleKey = key "model.core"
    let cell = key "model.core/cell"
    let iterator = key "model.core/iterator"
    let iteratorSelf = key "model.core/iterator/Self"
    let iteratorItem = key "model.core/iterator/associated/Item"
    let next = key "model.core/iterator/member/Next"
    let map = key "model.core/map"
    let privateMap = key "model.core/private.map.helper"
    let relation = Projection.relationSummary RelationDescriptor.stableShared

    let genericReturn value =
        [ { Kind = "statement.return"
            NodeTypeKey = key "buk.builtin/Unit"
            Keys = []
            Numbers = [ 0L ]
            Flags = []
            Texts = []
            Children =
              [ { Kind = "i32"
                  NodeTypeKey = key "buk.builtin/i32"
                  Keys = []
                  Numbers = [ int64 value ]
                  Flags = []
                  Texts = []
                  Children = [] } ] } ]

    let genericCallReturn target =
        [ { Kind = "statement.return"
            NodeTypeKey = key "buk.builtin/Unit"
            Keys = []
            Numbers = [ 0L ]
            Flags = []
            Texts = []
            Children =
              [ { Kind = "call"
                  NodeTypeKey = key "buk.builtin/i32"
                  Keys = [ target ]
                  Numbers = []
                  Flags = [ false; false ]
                  Texts = []
                  Children = [] } ] } ]

    let generic =
        Projection.executableGenericCapsule
            map
            (key "model.core/map.body")
            [ privateMap ]
            [ relation.Hash ]
            cohort
            [ { DefinitionKey = map
                GenericParameters = []
                Constraints = []
                Parameters = []
                ResultType = key "buk.builtin/i32"
                FailureType = None
                IsCleanup = false
                Pure = false
                NoAlloc = false
                NonBlocking = false
                MayPanic = false
                MayTrap = false
                Execution = DirectContract
                Relations = []
                LockOrder = LockOrderSummary.empty
                TakeFailureDispositions = []
                Body = genericCallReturn privateMap }
              { DefinitionKey = privateMap
                GenericParameters = []
                Constraints = []
                Parameters = []
                ResultType = key "buk.builtin/i32"
                FailureType = None
                IsCleanup = false
                Pure = false
                NoAlloc = false
                NonBlocking = false
                MayPanic = false
                MayTrap = false
                Execution = DirectContract
                Relations = []
                LockOrder = LockOrderSummary.empty
                TakeFailureDispositions = []
                Body = genericReturn 0 } ]
            []

    let target =
        Projection.targetOverlay "x86_64-pc-windows-msvc" 64 [ cell, { Size = 4; Alignment = 4 } ]

    let tooling =
        Projection.toolingCompanion
            [ cell, "export struct Cell { i32 Value; }"
              next, "export func Next(change self): Option[View[i32]] [applies(Self.ItemRelation, result.Some, self)];" ]

    let native = Projection.nativeCompanion [ key "model.runtime" ]

    let declarations relationHash capsuleHash =
        [ { DeclarationKey = cell
            ConstructorParameters = []
            ModuleKey = moduleKey
            Name = "Cell"
            Shape =
              TypeDeclaration
                  { Kind = StructContract
                    GenericParameters = []
                    Representation = None
                    MoveOnlyRoot = false
                    MustDropRoot = false
                    NoSendRoot = true
                    NoSuspendRoot = false
                    Fields =
                      [ { Name = "Value"
                          TypeKey = key "buk.builtin/i32" } ]
                    Cases = [] }
            Relations = []
            GenericCapsule = None
            CodeSymbol = None }
          { DeclarationKey = iterator
            ConstructorParameters = []
            ModuleKey = moduleKey
            Name = "Iterator"
            Shape =
              InterfaceDeclaration
                  { SelfTypeKey = iteratorSelf
                    GenericParameters = []
                    Constraints = []
                    AssociatedTypes = [ "Item", iteratorItem, Some(key "buk.builtin/i32") ]
                    AssociatedConstructors = []
                    AssociatedConsts = []
                    AssociatedRelations = [ "ItemRelation", relationHash ]
                    Methods =
                      [ { MemberKey = next
                          Name = "Next"
                          GenericParameters = []
                          HasReceiver = true
                          Parameters =
                            [ { Name = "self"
                                Role = Ordinary
                                Mode = Change
                                TypeKey = iteratorSelf } ]
                          ResultType = key "buk.builtin/i32"
                          FailureType = None
                          TakeFailureDispositions = []
                          Pure = false
                          NoAlloc = false
                          NonBlocking = false
                          NoPanic = false
                          NoTrap = false
                          Execution = DirectContract
                          Relations = [ relationHash ]
                          Accesses = []
                          RelationApplications = [] } ] }
            Relations = [ relationHash ]
            GenericCapsule = None
            CodeSymbol = None }
          { DeclarationKey = next
            ConstructorParameters = []
            ModuleKey = moduleKey
            Name = "Next"
            Shape =
              FunctionDeclaration
                  { GenericParameters = []
                    Constraints = []
                    IsCleanup = false
                    HasReceiver = true
                    Parameters =
                      [ { Name = "self"
                          Role = Ordinary
                          Mode = Change
                          TypeKey = cell } ]
                    ResultType = key "buk.builtin/i32"
                    FailureType = None
                    Pure = false
                    NoAlloc = false
                    NonBlocking = false
                    MayPanic = false
                    MayTrap = false
                    ActualExecution = DirectContract
                    Execution = DirectContract
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    Accesses = []
                    LockOrder = LockOrderSummary.empty
                    TakeFailureDispositions = [] }
            Relations = [ relationHash ]
            GenericCapsule = None
            CodeSymbol = Some(Projection.codeSymbol next) }
          { DeclarationKey = map
            ConstructorParameters = []
            ModuleKey = moduleKey
            Name = "Map"
            Shape =
              FunctionDeclaration
                  { GenericParameters = []
                    Constraints = []
                    IsCleanup = false
                    HasReceiver = false
                    Parameters = []
                    ResultType = key "buk.builtin/i32"
                    FailureType = None
                    Pure = false
                    NoAlloc = false
                    NonBlocking = false
                    MayPanic = false
                    MayTrap = false
                    ActualExecution = DirectContract
                    Execution = DirectContract
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    Accesses = []
                    LockOrder = LockOrderSummary.empty
                    TakeFailureDispositions = [] }
            Relations = []
            GenericCapsule = Some capsuleHash
            CodeSymbol = None } ]

    let input () =
        { Package = package
          Cohort = cohort
          Declarations = declarations relation.Hash generic.Hash
          TypeApplications = []
          FixedArrays = []
          Conformances =
            [ { ConformanceKey = key "model.core/cell.iterator"
                ParentConformanceKey = None
                GenericParameters = []
                ConstructorParameters = []
                TargetTypeKey = cell
                InterfaceKey = iterator
                InterfaceArguments = []
                AssociatedItems =
                  [ "Item", AssociatedTypeContract(key "buk.builtin/i32")
                    "ItemRelation", AssociatedRelationContract relation.Hash ]
                MemberBindings = [ next, next ] } ]
          Relations = [ relation ]
          Generics = [ generic ]
          Targets = [ target ]
          Tooling = Some tooling
          Native = Some native }

    let withBundle action =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bundlePath = Path.Combine(root, "model.bki")

        try
            Projection.emit trust bundlePath (input ()) |> get |> ignore
            action root bundlePath
        finally
            Directory.Delete(root, true)

type ProjectionCoreTests() =
    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``projection rejects forged lock-order boundary roots``() =
        ProjectionFixture.withBundle (fun root _ ->
            let input = ProjectionFixture.input ()
            let forgedPlace = { Root = ResultRoot; Path = [] }

            let declarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration function' when declaration.Name = "Next" ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        LockOrder =
                                            LockOrderSummary.create [ forgedPlace ] [] false } }
                    | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-lock-order.bki"))
                    { input with Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged lock-order rejection, got %A" other)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``projection rejects forged lock-order field paths``() =
        ProjectionFixture.withBundle (fun root _ ->
            let input = ProjectionFixture.input ()
            let forgedPlace = { Root = ReceiverRoot; Path = [ "Missing" ] }

            let declarations =
                input.Declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration function' when declaration.Name = "Next" ->
                        { declaration with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        LockOrder = LockOrderSummary.create [ forgedPlace ] [] false } }
                    | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-lock-field.bki"))
                    { input with Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged lock path rejection, got %A" other)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``generic StorageDestination proof survives source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-generic-storage-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "src", "storage.buk"),
                "module Generic.Storage; export opaque CustomAllocator: Allocator; export func Seed(): i32 { return 0; } export func Answer[A](in: A storage): i32 fails AllocError requires A: Allocator { let values = List[i32].Create(1); return 42; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"generic-storage\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Generic.Storage.{Answer, CustomAllocator}; export func Main(in: Allocator storage): i32 { return Answer[CustomAllocator]() catch { _ => 0, }; }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"generic-storage-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nstorage = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``legitimate source-free A to B to C package chain executes``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-chain-" + Guid.NewGuid().ToString("N"))

        let packageA = Path.Combine(root, "a")
        let packageB = Path.Combine(root, "b")
        let packageC = Path.Combine(root, "c")

        try
            for directory in [ packageA; packageB; packageC ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(packageA, "src", "a.buk"),
                "module Alpha.Api; export func Base(): i32 { return 40; }"
            )

            File.WriteAllText(
                Path.Combine(packageA, "buk.toml"),
                "[package]\nname = \"alpha\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(packageB, "src", "b.buk"),
                "module Beta.Api; import Alpha.Api.{Base}; export func Answer(): i32 { return Base() + 2; }"
            )

            File.WriteAllText(
                Path.Combine(packageB, "buk.toml"),
                "[package]\nname = \"beta\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nalpha = { path = \"../a\" }\n"
            )

            File.WriteAllText(
                Path.Combine(packageC, "src", "main.buk"),
                "module Main; import Beta.Api.{Answer}; export func Main(): i32 { return Answer(); }"
            )

            File.WriteAllText(
                Path.Combine(packageC, "buk.toml"),
                "[package]\nname = \"chain-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nbeta = { path = \"../b\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(packageC, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``fixed and owned collection operations execute through public source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-owned-collections-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "collections.buk"),
            """module Collections.Api;
union Option[T] { None, Some(T) }
enum BoundsError { OutOfBounds }
struct Rejected[T,E] { T Value; E Error; }
struct Cell { i32 Value; }
export interface Lens { func View(self): Self [relation result = .SharedFrom(self)]; }

func Initialize(usize index): i32
{
    if index == 0 { return 20; }
    return 22;
}

func Recover(take Rejected[i32,BoundsError] failure): i32
{
    return failure.Value;
}

export func Fixed(): i32
{
    var values = [Cell { Value: 19 }, Cell { Value: 21 }];
    for value in values.Mut() { value.Value = value.Value + 1; }
    var total = 0;
    for value in take values { total = total + value.Value; }
    return total;
}

export func Owned(in: Allocator storage): i32 fails AllocError
{
    var values = OwnedArray[i32].Create(2, Initialize);
    let prior = values.Set(0, 20) catch { failure => Recover(take failure), };
    var total = 0;
    for value in take values { total = total + value; }
    return total;
}
"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"Buk.Collections.Api\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let consumer =
            """module Main;
import Collections.Api.{Fixed, Lens, Owned};

export func Main(in: Allocator storage): i32
{
    let owned = Owned() catch { _ => 0, };
    if Fixed() == 42
    {
        if owned == 42 { return 42; }
    }
    return 0;
}
"""

        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumer)

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"collections-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ncollections = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) output |> ProjectionFixture.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
            (SourceFileId.create 905)
            (Encoding.UTF8.GetBytes consumer)
            [ ProjectionFixture.key "Buk.Collections.Api",
              Path.Combine(output, "Buk.Collections.Api.bki"),
              [ "Fixed"; "Lens"; "Owned" ] ]
        |> ProjectionFixture.get
        |> ignore

    [<Fact; Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``SmallList and its scoped consumer survive public source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-small-list-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "small.buk"),
            "module Small.Api; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Add(change i32 total, take i32 value) [noalloc, no_panic, no_trap] { if value == 20 { total = 20; } if value == 22 { total = 42; } return; } export func Sum(change SmallList[i32, 2] values): i32 { var total = 0; values.Drain([change total] |take value| Add(change total, take value)); return total; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"Buk.Small.Api\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let consumer =
            "module Main; import Small.Api.{Sum}; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } export func Main(): i32 { var values = SmallList[i32, 2].Create(); values.Add(20) catch { _ => Ignore(), }; values.Add(22) catch { _ => Ignore(), }; return Sum(change values); }"

        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumer)

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"small-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsmall = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) output |> ProjectionFixture.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
            (SourceFileId.create 904)
            (Encoding.UTF8.GetBytes consumer)
            [ ProjectionFixture.key "Buk.Small.Api", Path.Combine(output, "Buk.Small.Api.bki"), [ "Sum" ] ]
        |> ProjectionFixture.get
        |> ignore

        for rejected in
            [ "module Main; enum CapacityError { Full } struct Rejected[T,E] { T Value; E Error; } func Ignore() { return; } export func Main(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => Ignore(), }; let iterator = values.IntoIter(); return values.Count(); }"
              "module Main; export func Main(): i32 { let values = SmallList[i32, 1].Create(); let wrong: SmallList[i32, 1] = values.IntoIter(); return 0; }" ] do
            Assert.True(Helpers.bind rejected |> Result.isError)

    [<Fact; Trait("Category", "Projection")>]
    member _.``bound generic capsule closes over a private helper``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Generic; func Private[T](T value): T { return value; } export func Map[T](T value): T { return Private[T](value); }")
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

    [<Fact; Trait("Category", "Projection")>]
    member _.``bound Iterator relation projects as exact authenticated conformance fact``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Iteration; export union Never {} export union Option[T] { None, Some(T) } export struct Item { i32 Value; } export interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } export struct Cursor { Item Current; func Next(change self): Option[Item] [relation result.Some = .ExclusiveUntilChange(self)] { return Option[Item].Some(self.Current); } } conform Cursor to Iterator;")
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

        let root =
            Path.Combine(Path.GetTempPath(), "buk-iterator-inference-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let bundlePath = Path.Combine(root, "iteration.bki")

            Projection.emit ProjectionFixture.trust bundlePath projected
            |> ProjectionFixture.get
            |> ignore

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath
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
                    "module Model.Iteration; export view struct Item { i32 Value; } export interface Iterator { relation ItemRelation = .Independent; func Next(change self): Item [applies(Self.ItemRelation, result, self)]; } export struct Cursor { Item Current; func Next(change self): Item [relation result = .ExclusiveUntilChange(self)] { return self.Current; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; } export func Forward[T](change T value): Item requires T: Iterator { return T.Next(change value); }")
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
    member _.``real bound package projects and compiles source-free through stable contracts``() =
        let context = SemanticContext.create ()

        let modelSource =
            "module Model.Core; export union E { Bad } @must_drop export struct Resource { i32 Value; @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return; } func Dispose(take self): i32 fails E { self.Close(); fail E.Bad; } } export interface Disposer { func Dispose(take self): i32 fails E; } export interface Counter { func Bump(change self) [access change self]; } conform Resource to Disposer { } export struct Cell { i32 Value; func Value(self): i32 { return self.Value; } } export struct Pair[T,U] { T Left; U Right; } export struct GenericCell[T] { T Value; } export struct Wrapper[T] { GenericCell[T] Inner; } struct Wrapped { i32 Value; } interface Marker { func Value(self): i32; } conform Cell to Marker { } export func Identity(i32 value): i32 { return value; } export func PairSeed(Pair[i32,bool] value): i32 { if value.Right { return value.Left; } return 0; } export func WrapperSeed(Wrapper[i32] value): i32 { return value.Inner.Value; } export func Unwrap[T](Wrapper[T] value): T { return value.Inner.Value; } export func Empty[T](): GenericCell[T] { panic; } export func DisposeThenFail(take Resource value): i32 fails E { value.Close(); fail E.Bad; } export func Read(i32 value): i32 fails E { if value == 0 { fail E.Bad; } if value == 1 { panic; } return value; } export func Divide(i32 value): i32 { return 42 / value; } export func AddReserved(change List[i32] values) { values.AddReserved(42); } export func Map[T](T value): i32 requires T: Marker { let wrapped = Wrapped { Value: T.Value(value) }; if wrapped.Value == 0 { return 0; } return wrapped.Value; } export func Guard[T](T value, i32 flag): i32 fails E requires T: Marker { if flag == 0 { fail E.Bad; } if flag == 1 { panic; } return T.Value(value); } export func Forward[T](take Resource value, T ignored): i32 fails E { value.Close(); fail E.Bad; } export func Borrow(View[Cell] value): View[Cell] [borrows(result, value), backed_by(result, value)] { return value; } export func BorrowFallible(View[Cell] value, i32 flag): View[Cell] [borrows(result, value), backed_by(result, value)] { if flag == 0 { panic; } return value; } export func Shared(View[Cell] value): i32 { return value.Value; } export func Exclusive(MutView[Cell] value): i32 { return value.Value; } export func Slice(Span[Cell] value): i32 { if value.Count() == 1 { return 42; } return 0; } export func Mutable(MutableSpan[Cell] value): i32 { if value.Count() == 1 { return 42; } return 0; } export interface Valued { type Item; func Value(self): i32; } conform Cell to Valued { type Item = i32; } export view struct TestView { i32 Value; } export struct State { Cell Config; i32 Counter; } export func BumpState(change State value) { value.Counter = value.Counter + 1; } export interface StatePartition { func Separate(change State value) [disjoint(value.Config, value.Counter)]; } export interface Iterator { relation ItemRelation = .Independent; func Next(change self): TestView [applies(Self.ItemRelation, result, self)]; } export struct Cursor { TestView Current; func Next(change self): TestView [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] { return self.Current; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; }"

        let bound =
            Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes modelSource)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get

        let preliminary =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                []
                (Some ProjectionFixture.tooling)
                None
            |> ProjectionFixture.get

        let counter = preliminary.Declarations |> List.find (_.Name >> (=) "Counter")

        match counter.Shape with
        | InterfaceDeclaration interface' ->
            Assert.Equal<BoundaryAccess list>(
                [ { AccessKind = AccessChange
                    Target = { Root = ReceiverRoot; Path = [] } } ],
                interface'.Methods.Head.Accesses
            )
        | _ -> failwith "expected Counter interface"

        let publicAbiTypes =
            Projection.publicAbiTypeKeys preliminary.Declarations preliminary.TypeApplications preliminary.FixedArrays

        let applicationLayouts =
            preliminary.TypeApplications
            |> List.filter (fun application -> publicAbiTypes.Contains application.TypeKey)
            |> List.map (fun application ->
                let layout =
                    match StableKey.value application.TemplateKey with
                    | "buk.builtin/Span"
                    | "buk.builtin/MutableSpan" -> { Size = 16; Alignment = 8 }
                    | value when value.EndsWith("/type/Pair", StringComparison.Ordinal) -> { Size = 8; Alignment = 4 }
                    | value when
                        value.EndsWith("/type/GenericCell", StringComparison.Ordinal)
                        || value.EndsWith("/type/Wrapper", StringComparison.Ordinal)
                        ->
                        { Size = 4; Alignment = 4 }
                    | _ -> { Size = 8; Alignment = 8 }

                application.TypeKey, layout)

        let target =
            Projection.targetOverlay
                "x86_64-pc-windows-msvc"
                64
                ([ ProjectionFixture.key "model/Model.Core/type/Cell", { Size = 4; Alignment = 4 }
                   ProjectionFixture.key "model/Model.Core/type/E", { Size = 4; Alignment = 4 }
                   ProjectionFixture.key "model/Model.Core/type/Resource", { Size = 4; Alignment = 4 }
                   ProjectionFixture.key "model/Model.Core/type/Pair", { Size = 16; Alignment = 8 }
                   ProjectionFixture.key "model/Model.Core/type/GenericCell", { Size = 8; Alignment = 8 }
                   ProjectionFixture.key "model/Model.Core/type/Wrapper", { Size = 8; Alignment = 8 }
                   ProjectionFixture.key "model/Model.Core/type/TestView", { Size = 4; Alignment = 4 }
                   ProjectionFixture.key "model/Model.Core/type/State", { Size = 8; Alignment = 4 }
                   ProjectionFixture.key "model/Model.Core/type/Cursor", { Size = 4; Alignment = 4 } ]
                 @ applicationLayouts)

        let input =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                [ target ]
                (Some ProjectionFixture.tooling)
                None
            |> ProjectionFixture.get

        Assert.Contains(input.Declarations, fun declaration -> declaration.Name = "Cell")
        Assert.Contains(input.Declarations, fun declaration -> declaration.Name = "Valued")
        Assert.Contains(input.TypeApplications, fun application -> application.ArgumentKeys.Length = 2)
        Assert.Equal(3, input.Conformances.Length)

        let cellContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Cell")

        let identityContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Identity")

        let pairContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Pair")

        let wrapperContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Wrapper")

        let unwrapContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Unwrap")

        let emptyContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Empty")

        let disposeThenFailContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "DisposeThenFail")

        let disposerContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Disposer")

        match disposerContract.Shape with
        | InterfaceDeclaration disposer -> Assert.NotEmpty disposer.Methods.Head.TakeFailureDispositions
        | _ -> failwith "expected disposer interface contract"

        let mapContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Map")

        let mapCapsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = mapContract.GenericCapsule)

        Assert.Contains(mapCapsule.PrivateDeclarations, fun declaration -> declaration.Name = "Marker")
        Assert.Contains(mapCapsule.PrivateDeclarations, fun declaration -> declaration.Name = "Wrapped")
        Assert.Single(mapCapsule.PrivateConformances) |> ignore

        let readContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Read")

        let guardContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Guard")

        let forwardContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Forward")

        let forwardCapsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = forwardContract.GenericCapsule)

        Assert.NotEmpty forwardCapsule.Definitions.Head.TakeFailureDispositions

        match forwardContract.Shape with
        | FunctionDeclaration forward -> Assert.NotEmpty forward.TakeFailureDispositions
        | _ -> failwith "expected fallible Take callable contract"

        let divideContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Divide")

        let addReservedContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "AddReserved")

        let sharedContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Shared")

        let borrowContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Borrow")

        let borrowFallibleContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "BorrowFallible")

        let resourceContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Resource")

        let cleanupContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Close")

        let exclusiveContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Exclusive")

        let sliceContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Slice")

        let mutableContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Mutable")

        match
            (input.Declarations
             |> List.find (fun declaration -> declaration.Name = "BumpState"))
                .Shape
        with
        | FunctionDeclaration bump ->
            Assert.Equal<BoundaryAccess list>(
                [ { AccessKind = AccessChange
                    Target =
                      { Root = ParameterRoot 0
                        Path = [ "Counter" ] } } ],
                bump.Accesses
            )
        | _ -> failwith "expected projected BumpState function"

        let statePartition =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "StatePartition")

        match statePartition.Shape with
        | InterfaceDeclaration partition ->
            let relationHash = Assert.Single(partition.Methods).Relations |> Assert.Single
            let relation = input.Relations |> List.find (_.Hash >> (=) relationHash)

            Assert.Equal<BoundaryRelation list>(
                [ Disjoint(
                      { Root = ParameterRoot 0
                        Path = [ "Config" ] },
                      { Root = ParameterRoot 0
                        Path = [ "Counter" ] }
                  ) ],
                RelationDescriptor.relations relation.Descriptor
            )
        | _ -> failwith "expected projected StatePartition interface"

        match readContract.Shape, divideContract.Shape, addReservedContract.Shape with
        | FunctionDeclaration read, FunctionDeclaration divide, FunctionDeclaration addReserved ->
            Assert.True(read.MayPanic)
            Assert.True(divide.MayPanic)
            Assert.False(divide.MayTrap)
            Assert.True(addReserved.MayTrap)
        | _ -> failwith "expected callable exit contracts"

        let cursorContract =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Cursor")

        let viewContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "TestView")

        let iteratorContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Iterator")

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projected-source-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let sourcePath = Path.Combine(root, "model.buk")
        let bundlePath = Path.Combine(root, "model.bki")

        try
            File.WriteAllText(sourcePath, "source deliberately unavailable after projection")

            Service.emitPackageInterface
                ProjectionFixture.trust
                bundlePath
                ProjectionFixture.package
                ProjectionFixture.cohort
                (SemanticContext.builtins context)
                bound
                [ target ]
                (Some ProjectionFixture.tooling)
                None
            |> ProjectionFixture.get
            |> ignore

            File.Delete sourcePath

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath
                |> ProjectionFixture.get

            let compiled =
                Service.compileSourceFree
                    [ cellContract.DeclarationKey
                      identityContract.DeclarationKey
                      mapContract.DeclarationKey
                      cursorContract.DeclarationKey
                      viewContract.DeclarationKey
                      iteratorContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.Equal("Cell", compiled.Contracts.Head.Name)
            Assert.Equal(3, compiled.Conformances.Length)

            let pairConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 10)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { let pair = Pair[i32,bool] { Left: 42, Right: true }; if pair.Right { return pair.Left; } return 0; }")
                    [ pairContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty pairConsumer.Artifact.ObjectBytes

            let wrapperConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 11)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { let wrapped = Wrapper[i32] { Inner: GenericCell[i32] { Value: 42 } }; return wrapped.Inner.Value; }")
                    [ wrapperContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty wrapperConsumer.Artifact.ObjectBytes

            let unwrapConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 12)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { let wrapped = Wrapper[i32] { Inner: GenericCell[i32] { Value: 42 } }; return Unwrap(wrapped); }")
                    [ unwrapContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty unwrapConsumer.Artifact.ObjectBytes

            let expectedResultConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 14)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { if false { let empty: GenericCell[i32] = Empty(); return empty.Value; } return 42; }")
                    [ emptyContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            let inferredApplication =
                expectedResultConsumer.Bound.FunctionApplications |> List.exactlyOne

            let consumerBuiltins = SemanticContext.builtins expectedResultConsumer.Bound.Context
            Assert.Equal<TypeId list>([ consumerBuiltins.I32 ], inferredApplication.Arguments)

            Assert.Equal<TypeId list>(
                inferredApplication.Arguments,
                (Hir.value expectedResultConsumer.Hir).FunctionApplications.Head.Arguments
            )

            Assert.Contains(
                (Pipeline.value expectedResultConsumer.Mir).Functions,
                fun function' -> function'.FunctionId = inferredApplication.FunctionId
            )

            Assert.NotEmpty expectedResultConsumer.Artifact.ObjectBytes

            let dispositionConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 13)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Probe(take Resource value): i32 fails E { return DisposeThenFail(take value); } export func Main(): i32 { return 42; }")
                    [ disposeThenFailContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty dispositionConsumer.Artifact.ObjectBytes

            let consumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 2)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Value[T](T value): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { let cell = Cell { Value: Identity(41) }; var cursor = Cursor { Current: TestView { Value: 42 } }; let item = cursor.Next(); let read = Read(2) catch { .Bad => 0, }; let guarded = Guard(cell, 2) catch { .Bad => 0, }; return Map(cell) + guarded + item.Value + read - 85; }")
                    [ cellContract.DeclarationKey
                      identityContract.DeclarationKey
                      readContract.DeclarationKey
                      guardContract.DeclarationKey
                      forwardContract.DeclarationKey
                      mapContract.DeclarationKey
                      sharedContract.DeclarationKey
                      exclusiveContract.DeclarationKey
                      sliceContract.DeclarationKey
                      cursorContract.DeclarationKey
                      viewContract.DeclarationKey
                      iteratorContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.Contains(
                (Hir.value consumer.Hir).Bodies,
                fun body -> body.FunctionId = (Hir.value consumer.Hir).MainFunctionId
            )

            Assert.NotEmpty consumer.Artifact.ObjectBytes

            let addressConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 4)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Run(in: Allocator storage): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = Box[Cell].Create(cell); let shared = Shared(box.Get()); var exclusiveView = box.GetMut(); let exclusive = Exclusive(exclusiveView); var values = List[Cell].Create(1); values.AddReserved(cell); let sliced = Slice(values.AsSpan()); var mutableSpan = values.AsMutableSpan(); let changed = Mutable(mutableSpan); return shared + exclusive + sliced + changed - 125; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 2, }; }")
                    [ cellContract.DeclarationKey
                      borrowContract.DeclarationKey
                      sharedContract.DeclarationKey
                      exclusiveContract.DeclarationKey
                      sliceContract.DeclarationKey
                      mutableContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty addressConsumer.Artifact.ObjectBytes

            let nestedBorrowConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 5)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Compose(View[Cell] input): i32 { let borrowed = Borrow(Borrow(input)); return Shared(borrowed); } export func Main(): i32 { return 42; }")
                    [ cellContract.DeclarationKey
                      borrowContract.DeclarationKey
                      sharedContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty nestedBorrowConsumer.Artifact.ObjectBytes

            let nestedInvokeConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 7)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Compose(View[Cell] input): i32 { let borrowed = Borrow(BorrowFallible(input, 1)); return Shared(borrowed); } export func Main(): i32 { return 42; }")
                    [ cellContract.DeclarationKey
                      borrowContract.DeclarationKey
                      borrowFallibleContract.DeclarationKey
                      sharedContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty nestedInvokeConsumer.Artifact.ObjectBytes

            let cleanupConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 8)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { use resource = Resource { Value: 42 }; let result = resource.Value; return result; }")
                    [ resourceContract.DeclarationKey; cleanupContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty cleanupConsumer.Artifact.ObjectBytes

            match
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 6)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Run(in: Allocator storage): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = Box[Cell].Create(cell); let borrowed = Borrow(box.Get()); let changed = Exclusive(box.GetMut()); return borrowed.Value + changed; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 2, }; }")
                    [ cellContract.DeclarationKey
                      borrowContract.DeclarationKey
                      exclusiveContract.DeclarationKey ]
                    dependency
            with
            | Error(ConsumerVerification problem) when problem.StartsWith("MIR061") -> ()
            | result -> failwithf "expected imported loan conflict, got %A" result

            match
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 9)
                    (Encoding.UTF8.GetBytes
                        "module Main; func Run(in: Allocator storage): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = Box[Cell].Create(cell); let borrowed = Borrow(BorrowFallible(box.Get(), 1)); let changed = Exclusive(box.GetMut()); return borrowed.Value + changed; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 2, }; }")
                    [ cellContract.DeclarationKey
                      borrowContract.DeclarationKey
                      borrowFallibleContract.DeclarationKey
                      exclusiveContract.DeclarationKey ]
                    dependency
            with
            | Error(ConsumerVerification problem) when problem.StartsWith("MIR061") -> ()
            | result -> failwithf "expected imported invoke loan conflict, got %A" result

            let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            let producerContext = SemanticContext.create ()

            let producerBound =
                Text.admit
                    (SourceFileId.create 3)
                    (Encoding.UTF8.GetBytes(modelSource + " export func Main(): i32 { return Identity(0); }"))
                |> ProjectionFixture.get
                |> Parser.parse
                |> Binding.bindModule producerContext
                |> ProjectionFixture.get

            let producerEntry =
                producerBound.Functions |> List.find (fun function' -> function'.Name = "Main")

            let producerMir =
                Hir.lower
                    { Module = producerBound
                      Main = producerEntry }
                |> Hir.verifyLibrary (SemanticContext.builtins producerContext)
                |> ProjectionFixture.get
                |> Pipeline.lower (SemanticContext.builtins producerContext)
                |> Pipeline.instantiate
                |> Result.bind Pipeline.specialize
                |> Result.bind Pipeline.primitive
                |> Result.bind Pipeline.codegenReady
                |> ProjectionFixture.get

            let producerLlvm =
                Abi.plan host producerMir
                |> Result.bind (
                    Backend.renderLibrary (
                        Projection.packageFunctionSymbols ProjectionFixture.package producerBound
                        |> ProjectionFixture.get
                    )
                )
                |> ProjectionFixture.get

            let consumerLlvm =
                Abi.plan host consumer.Mir
                |> Result.bind Backend.render
                |> ProjectionFixture.get

            let identitySymbol = identityContract.CodeSymbol |> Option.get
            Assert.Contains($"@{identitySymbol}", producerLlvm)
            Assert.Contains($"@{identitySymbol}", consumerLlvm)

            let otherSymbols =
                Projection.packageFunctionSymbols (ProjectionFixture.key "other") producerBound
                |> ProjectionFixture.get

            let otherLlvm =
                Abi.plan host producerMir
                |> Result.bind (Backend.renderLibrary otherSymbols)
                |> ProjectionFixture.get

            Assert.DoesNotContain($"@{identitySymbol}", otherLlvm)
            Assert.Contains("@buk_", otherLlvm)

            let producerArtifact =
                Abi.plan host producerMir
                |> Result.bind (
                    Backend.emitLibraryObject (
                        Projection.packageFunctionSymbols ProjectionFixture.package producerBound
                        |> ProjectionFixture.get
                    )
                )
                |> ProjectionFixture.get

            let producerObject = Path.Combine(root, "model.obj")
            File.WriteAllBytes(producerObject, producerArtifact.ObjectBytes)

            let linker =
                (Environment.GetEnvironmentVariable("PATH")
                 |> Option.ofObj
                 |> Option.defaultValue "")
                    .Split(Path.PathSeparator)
                |> Array.map (fun directory -> Path.Combine(directory, "lld-link.exe"))
                |> Array.find File.Exists

            let linkAndRun stem (objectBytes: byte array) expected =
                let objectPath = Path.Combine(root, stem + ".obj")
                let executablePath = Path.Combine(root, stem + ".exe")
                File.WriteAllBytes(objectPath, objectBytes)

                let plan =
                    LinkPlan.createMany host linker [ objectPath; producerObject ] executablePath true
                    |> LinkPlan.verify
                    |> ProjectionFixture.get
                    |> LinkPlan.value

                let start =
                    ProcessStartInfo(
                        plan.LinkerPath,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    )

                plan.Arguments |> List.iter start.ArgumentList.Add
                use link = Process.Start start
                link.WaitForExit()
                Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())

                use run = Process.Start(ProcessStartInfo(executablePath, UseShellExecute = false))
                run.WaitForExit()
                Assert.Equal(expected, run.ExitCode)

            linkAndRun "consumer" consumer.Artifact.ObjectBytes 41
            linkAndRun "address" addressConsumer.Artifact.ObjectBytes 41
            linkAndRun "cleanup" cleanupConsumer.Artifact.ObjectBytes 42

            let linkedRead fileNumber stem argument expected =
                let compiled =
                    Service.compileSourceFreeConsumer
                        host
                        (SourceFileId.create fileNumber)
                        (Encoding.UTF8.GetBytes
                            $"module Main; export func Main(): i32 {{ return Read({argument}) catch {{ .Bad => 42, }}; }}")
                        [ readContract.DeclarationKey ]
                        dependency
                    |> ProjectionFixture.get

                linkAndRun stem compiled.Artifact.ObjectBytes expected

            linkedRead 4 "failure" 0 42
            linkedRead 5 "panic" 1 101

            Assert.False(File.Exists sourcePath)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``source-free dependency rehydrates declarations and preserves lazy companions``() =
        ProjectionFixture.withBundle (fun root bundlePath ->
            let sourceRoot = Path.Combine(root, "model-source")
            Directory.CreateDirectory sourceRoot |> ignore
            File.WriteAllText(Path.Combine(sourceRoot, "model.buk"), "module Model.Core;")
            Directory.Delete(sourceRoot, true)

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath
                |> ProjectionFixture.get

            Assert.Equal<string list>(
                [ "conformances"
                  "declarations"
                  "fixed-arrays"
                  "manifest"
                  $"native/{ContentHash.value ProjectionFixture.native.Hash}"
                  "type-applications" ],
                Service.dependencyLoadedSections dependency
            )

            let compilation =
                Service.compileSourceFree
                    [ ProjectionFixture.cell; ProjectionFixture.iterator; ProjectionFixture.next ]
                    dependency
                |> ProjectionFixture.get

            Assert.Equal(3, compilation.Contracts.Length)
            Assert.Single(compilation.Conformances) |> ignore
            Assert.Equal("ItemRelation", compilation.Conformances.Head.AssociatedItems[1] |> fst)

            match compilation.Contracts |> List.find (_.Name >> (=) "Cell") |> _.Shape with
            | TypeDeclaration cell -> Assert.True cell.NoSendRoot
            | _ -> failwith "expected Cell type contract"

            Assert.Equal<string list>(
                [ "conformances"
                  "declarations"
                  "fixed-arrays"
                  "manifest"
                  $"native/{ContentHash.value ProjectionFixture.native.Hash}"
                  $"relations/{ContentHash.value ProjectionFixture.relation.Hash}"
                  "type-applications" ],
                Service.dependencyLoadedSections dependency
            )

            let hover = Service.dependencyHover ProjectionFixture.next dependency |> Option.get
            Assert.Contains("change", hover)
            Assert.Contains("shared", hover)

            let definition =
                Service.dependencyDefinition ProjectionFixture.next (Some ProjectionFixture.tooling.Hash) dependency
                |> ProjectionFixture.get

            Assert.Contains("ItemRelation", definition)

            Assert.Contains(
                $"tooling/{ContentHash.value ProjectionFixture.tooling.Hash}",
                Service.dependencyLoadedSections dependency
            )

            let target = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            let overlay =
                Service.dependencyTarget target ProjectionFixture.target.Hash dependency
                |> ProjectionFixture.get

            Assert.Equal(target.Triple, overlay.Triple))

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

            Assert.Equal<StableKey list>([ ProjectionFixture.privateMap ], capsule.PrivateClosure)

            let overlay =
                Projection.loadTarget ProjectionFixture.target.Hash "x86_64-pc-windows-msvc" verified
                |> ProjectionFixture.get

            Assert.Equal(64, overlay.PointerBits)

            match Projection.loadTarget ProjectionFixture.target.Hash "x86_64-unknown-linux-gnu" verified with
            | Error(WrongTarget _) -> ()
            | result -> failwithf "expected wrong-target companion rejection, got %A" result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects a target overlay without exact public type coverage``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-overlay-" + Guid.NewGuid().ToString("N"))

        let path = Path.Combine(root, "model.bki")
        Directory.CreateDirectory root |> ignore

        try
            let extra = ProjectionFixture.key "model.core/extra"

            let extraDeclaration =
                { DeclarationKey = extra
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Extra"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = []
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = [] }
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

            let where = ProcessStartInfo("where.exe", "lld-link.exe")
            where.RedirectStandardOutput <- true
            where.UseShellExecute <- false
            use child = Process.Start where
            let linker = child.StandardOutput.ReadLine()
            child.WaitForExit()
            Assert.Equal(0, child.ExitCode)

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

    [<Fact; Trait("Category", "Projection")>]
    member _.``query invalidation cuts off on unchanged source-free public contract``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let executor = QueryExecutor()
            let queryKey = QueryKey.create "PackageInterface:model"

            let compute () =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath
                |> Result.mapError string
                |> Result.bind (fun dependency ->
                    Service.compileSourceFree [ ProjectionFixture.next ] dependency
                    |> Result.mapError string)

            let fingerprint value = value.PublicContract

            executor.Evaluate(queryKey, Threading.CancellationToken.None, compute, fingerprint)
            |> ProjectionFixture.get
            |> ignore

            executor.Invalidate queryKey

            executor.Evaluate(queryKey, Threading.CancellationToken.None, compute, fingerprint)
            |> ProjectionFixture.get
            |> ignore

            Assert.Equal(Cutoff, executor.Record(queryKey).Value.Disposition))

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
                    (ProjectionFixture.key "model.core/map.changed-body")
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
                (ProjectionFixture.key "model.core/map.bad-body")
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
                        Targets = [ ProjectionFixture.target; ProjectionFixture.target ] }
            with
            | Error(Malformed _) -> ()
            | result -> failwithf "expected duplicate-section rejection, got %A" result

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
                      ProjectionFixture.key "model.core/extra", { Size = 4; Alignment = 4 } ]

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
                                { Kind = OpaqueContract(ProjectionFixture.key "model.core/missing")
                                  GenericParameters = []
                                  Representation = None
                                  MoveOnlyRoot = false
                                  MustDropRoot = false
                                  NoSendRoot = false
                                  NoSuspendRoot = false
                                  Fields = []
                                  Cases = [] } }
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
                                            LockOrderSummary.create
                                                [ { Root = ReceiverRoot; Path = [] } ]
                                                []
                                                false } }
                    | _ -> declaration
                else
                    declaration)

        match Projection.semanticDiff before lockOrderChanged with
        | [ Changed(key, [ "concurrency" ]) ] -> Assert.Equal(ProjectionFixture.next, key)
        | changes -> failwithf "unexpected lock-order API diff: %A" changes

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

        let typeText = Projection.synthesizeDeclaration [] before.Head
        let interfaceText = Projection.synthesizeDeclaration [] before[1]
        Assert.Contains("i32 Value", typeText)
        Assert.Contains("ItemRelation", interfaceText)
        Assert.Contains("change", interfaceText)
        Assert.Contains("effects[", interfaceText)

    [<Fact; Trait("Category", "Projection")>]
    member _.``native fixed-array contracts round-trip and rehydrate source-free``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-array-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let arrayKey =
                Projection.fixedArrayKey (ProjectionFixture.key "buk.builtin/u8") 32UL

            let array =
                { TypeKey = arrayKey
                  ElementTypeKey = ProjectionFixture.key "buk.builtin/u8"
                  Length = 32UL }

            Assert.Equal(Some 0UL, Projection.tryParseFixedArrayLength "0")
            Assert.Equal(Some UInt64.MaxValue, Projection.tryParseFixedArrayLength "18446744073709551615")

            for hostile in [ ""; "01"; "-1"; "+1"; " 1"; "18446744073709551616" ] do
                Assert.Equal(None, Projection.tryParseFixedArrayLength hostile)

            let input = ProjectionFixture.input ()

            let digest = ProjectionFixture.key "model.core/digest"

            let declarations =
                input.Declarations
                @ [ { DeclarationKey = digest
                      ConstructorParameters = []
                      ModuleKey = ProjectionFixture.moduleKey
                      Name = "Digest"
                      Shape =
                        TypeDeclaration
                            { Kind = StructContract
                              GenericParameters = []
                              Representation = None
                              MoveOnlyRoot = false
                              MustDropRoot = false
                              NoSendRoot = false
                              NoSuspendRoot = false
                              Fields = [ { Name = "Bytes"; TypeKey = arrayKey } ]
                              Cases = [] }
                      Relations = []
                      GenericCapsule = None
                      CodeSymbol = None } ]

            let target =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                      digest, { Size = 32; Alignment = 1 }
                      arrayKey, { Size = 32; Alignment = 1 } ]

            let input =
                { input with
                    Declarations = declarations
                    FixedArrays = [ array ]
                    Targets = [ target ] }

            let bundlePath = Path.Combine(root, "array.bki")

            let publicContract =
                Projection.emit ProjectionFixture.trust bundlePath input
                |> ProjectionFixture.get

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath
                |> ProjectionFixture.get

            let compilation =
                Service.compileSourceFree [ digest ] dependency |> ProjectionFixture.get

            let projected = Assert.Single(compilation.FixedArrays)
            Assert.Equal(array, projected)

            let hover = Service.dependencyHover digest dependency |> Option.get
            Assert.Contains("[u8; 32] Bytes", hover)
            Assert.DoesNotContain("buk.structural/native-array/", hover)

            let definition =
                Service.dependencyDefinition digest None dependency |> ProjectionFixture.get

            Assert.Contains("[u8; 32] Bytes", definition)

            let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 901)
                (Encoding.UTF8.GetBytes "module Main; export func Main(): i32 { return 42; }")
                [ digest ]
                dependency
            |> ProjectionFixture.get
            |> ignore

            let changedArray =
                { array with
                    TypeKey = Projection.fixedArrayKey array.ElementTypeKey 31UL
                    Length = 31UL }

            let changedTarget =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                      digest, { Size = 31; Alignment = 1 }
                      changedArray.TypeKey, { Size = 31; Alignment = 1 } ]

            let changedDeclarations =
                declarations
                |> List.map (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration shape when declaration.DeclarationKey = digest ->
                        { declaration with
                            Shape =
                                TypeDeclaration
                                    { shape with
                                        Fields =
                                            [ { Name = "Bytes"
                                                TypeKey = changedArray.TypeKey } ] } }
                    | _ -> declaration)

            let changedContract =
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "array-changed.bki"))
                    { input with
                        Declarations = changedDeclarations
                        FixedArrays = [ changedArray ]
                        Targets = [ changedTarget ] }
                |> ProjectionFixture.get

            Assert.NotEqual(publicContract, changedContract)

            let forged =
                { input with
                    FixedArrays =
                        [ { array with
                              TypeKey = ProjectionFixture.key "model.core/forged-array" } ] }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "array-forged.bki")) forged with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected forged fixed-array identity rejection, got %A" result

            let duplicate =
                { input with
                    FixedArrays = [ array; array ] }

            match Projection.emit ProjectionFixture.trust (Path.Combine(root, "array-duplicate.bki")) duplicate with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | result -> failwithf "expected duplicate fixed-array rejection, got %A" result

            let wrongLayout =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                      digest, { Size = 32; Alignment = 1 }
                      arrayKey, { Size = 31; Alignment = 1 } ]

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "array-layout.bki"))
                    { input with Targets = [ wrongLayout ] }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI218", message)
            | result -> failwithf "expected forged fixed-array layout rejection, got %A" result

            let invalidPointerTarget = { target with PointerBits = 0 }

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "array-invalid-pointer.bki"))
                    { input with
                        Targets = [ invalidPointerTarget ] }
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI218", message)
            | result -> failwithf "expected total hostile target rejection, got %A" result

            let parameterKey = ProjectionFixture.key "model.core/T"
            let symbolicArrayKey = Projection.fixedArrayKey parameterKey 4UL
            let packetKey = ProjectionFixture.key "model.core/packet"

            let packetU8Key =
                Projection.typeApplicationKey packetKey [ ProjectionFixture.key "buk.builtin/u8" ]

            let packet =
                { DeclarationKey = packetKey
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Packet"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = [ "T", parameterKey ]
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields =
                            [ { Name = "Items"
                                TypeKey = symbolicArrayKey } ]
                          Cases = [] }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let symbolicTarget =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    ([ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                       packetKey, { Size = 0; Alignment = 1 }
                       packetU8Key, { Size = 4; Alignment = 1 } ]
                     |> List.sortBy fst)

            let symbolicPath = Path.Combine(root, "array-symbolic.bki")

            Projection.emit
                ProjectionFixture.trust
                symbolicPath
                { ProjectionFixture.input () with
                    Declarations = (ProjectionFixture.input ()).Declarations @ [ packet ]
                    TypeApplications =
                        [ { TypeKey = packetU8Key
                            TemplateKey = packetKey
                            ArgumentKeys = [ ProjectionFixture.key "buk.builtin/u8" ]
                            HoleIndexes = [] } ]
                    FixedArrays =
                        [ { TypeKey = symbolicArrayKey
                            ElementTypeKey = parameterKey
                            Length = 4UL } ]
                    Targets = [ symbolicTarget ] }
            |> ProjectionFixture.get
            |> ignore

            let symbolicDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    symbolicPath
                |> ProjectionFixture.get

            Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 903)
                (Encoding.UTF8.GetBytes "module Main; export func Main(): i32 { return 42; }")
                [ packetKey ]
                symbolicDependency
            |> ProjectionFixture.get
            |> ignore

            let zeroArrayKey =
                Projection.fixedArrayKey (ProjectionFixture.key "buk.builtin/Unit") UInt64.MaxValue

            let zeroKey = ProjectionFixture.key "model.core/zero"

            let zero =
                { DeclarationKey = zeroKey
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Zero"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = []
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields =
                            [ { Name = "Items"
                                TypeKey = zeroArrayKey } ]
                          Cases = [] }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let zeroTarget =
                Projection.targetOverlay
                    "x86_64-pc-windows-msvc"
                    64
                    [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                      zeroKey, { Size = 0; Alignment = 1 }
                      zeroArrayKey, { Size = 0; Alignment = 1 } ]

            let zeroPath = Path.Combine(root, "array-zero.bki")

            Projection.emit
                ProjectionFixture.trust
                zeroPath
                { ProjectionFixture.input () with
                    Declarations = (ProjectionFixture.input ()).Declarations @ [ zero ]
                    FixedArrays =
                        [ { TypeKey = zeroArrayKey
                            ElementTypeKey = ProjectionFixture.key "buk.builtin/Unit"
                            Length = UInt64.MaxValue } ]
                    Targets = [ zeroTarget ] }
            |> ProjectionFixture.get
            |> ignore

            let zeroDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    zeroPath
                |> ProjectionFixture.get

            Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 902)
                (Encoding.UTF8.GetBytes "module Main; export func Main(): i32 { return 42; }")
                [ zeroKey ]
                zeroDependency
            |> ProjectionFixture.get
            |> ignore

            let recursiveKey = ProjectionFixture.key "model.core/recursive"
            let recursiveArrayKey = Projection.fixedArrayKey recursiveKey 0UL

            let recursive =
                { DeclarationKey = recursiveKey
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Recursive"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = []
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields =
                            [ { Name = "Items"
                                TypeKey = recursiveArrayKey } ]
                          Cases = [] }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let recursivePath = Path.Combine(root, "array-recursive-zero.bki")

            Projection.emit
                ProjectionFixture.trust
                recursivePath
                { ProjectionFixture.input () with
                    Declarations = (ProjectionFixture.input ()).Declarations @ [ recursive ]
                    FixedArrays =
                        [ { TypeKey = recursiveArrayKey
                            ElementTypeKey = recursiveKey
                            Length = 0UL } ]
                    Targets =
                        [ Projection.targetOverlay
                              "x86_64-pc-windows-msvc"
                              64
                              [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                                recursiveKey, { Size = 0; Alignment = 1 }
                                recursiveArrayKey, { Size = 0; Alignment = 1 } ] ] }
            |> ProjectionFixture.get
            |> ignore

            Service.loadSourceFreeDependency
                ProjectionFixture.verifier
                ProjectionFixture.package
                ProjectionFixture.cohort
                recursivePath
            |> ProjectionFixture.get
            |> Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 904)
                (Encoding.UTF8.GetBytes "module Main; export func Main(): i32 { return 42; }")
                [ recursiveKey ]
            |> function
                | Error(ConsumerVerification message) -> Assert.Contains("HIR012", message)
                | result -> failwithf "expected zero-length recursive array rejection, got %A" result
        finally
            Directory.Delete(root, true)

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

            let parameter = ProjectionFixture.key "model.core/iterator/parameter/T"
            let associated = ProjectionFixture.key "model.core/iterator/associated/A"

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
                    Map.empty
                    cyclicSubstitution.Conformances.Head
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI202", message)
            | result -> failwithf "expected conformance substitution cycle rejection, got %A" result

            let left = ProjectionFixture.key "model.core/type-application/left"
            let right = ProjectionFixture.key "model.core/type-application/right"
            let chainTemplate = ProjectionFixture.key "model.core/Chain"
            let chainParameter = ProjectionFixture.key "model.core/Chain/T"

            let chainDeclaration =
                { DeclarationKey = chainTemplate
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Chain"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters = [ "T", chainParameter ]
                          Representation = None
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields = []
                          Cases = [] }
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
        finally
            Directory.Delete(root, true)
