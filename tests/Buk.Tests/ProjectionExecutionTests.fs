// What this file is:
// Projection/.bki authenticity tests. `ProjectionExecutionTests` is one xUnit collection in that domain.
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
type ProjectionExecutionTests() =

    [<Fact;
      Trait("Category", "Projection");
      HostileTestId("PROJ-PROCESS-ARGUMENT-FORGERY");
      PrimitiveFamilyEvidence("process-arguments", "projection-forgery-denial", "PROJ-PROCESS-ARGUMENT-FORGERY")>]
    member _.``startup primitive projections round-trip and reject malformed contracts``() =
        let input = ProjectionFixture.input ()

        let contract =
            input.Declarations
            |> List.find (_.DeclarationKey >> (=) ProjectionFixture.next)
            |> _.Shape
            |> function
                | FunctionDeclaration contract -> contract
                | _ -> failwith "expected function"

        let element = ProjectionFixture.key "buk.builtin/u16"
        let template = ProjectionFixture.key "buk.builtin/Span"

        let application =
            { TypeKey = Projection.typeApplicationKey template [ element ]
              TemplateKey = template
              ArgumentKeys = [ element ]
              HoleIndexes = [] }

        let usize = ProjectionFixture.key "buk.builtin/usize"
        let countKey = ProjectionFixture.key "model/core/function/ArgumentCount"
        let argumentKey = ProjectionFixture.key "model/core/function/Argument"

        let declarations =
            [ for key, name, primitive in
                  [ countKey, "ArgumentCount", ProcessArgumentCount
                    argumentKey, "Argument", ProcessArgument ] do
                  yield
                      { DeclarationKey = key
                        ConstantParameters = []
                        ConstructorParameters = []
                        ModuleKey = ProjectionFixture.moduleKey
                        Name = name
                        Shape =
                          FunctionDeclaration
                              { contract with
                                  HasReceiver = false
                                  Parameters =
                                      if primitive = ProcessArgumentCount then
                                          []
                                      else
                                          [ { Name = "index"
                                              Role = Ordinary
                                              Mode = Look
                                              TypeKey = usize } ]
                                  ResultType =
                                      if primitive = ProcessArgumentCount then
                                          usize
                                      else
                                          application.TypeKey
                                  FailureType = None
                                  Pure = true
                                  NoAlloc = true
                                  NonBlocking = true
                                  Effects = { Domains = []; Blocking = NonBlocking }
                                  MayPanic = false
                                  MayTrap = primitive = ProcessArgument
                                  ActualExecution = DirectContract
                                  Execution = DirectContract
                                  CompilerPrimitive = Some primitive
                                  ConcurrencyPrimitive = None
                                  RuntimeLinkRole = None }
                        Relations = []
                        GenericCapsule = None
                        CodeSymbol = Some(Projection.codeSymbol key) } ]

        let input =
            { input with
                Declarations = input.Declarations @ declarations
                TypeApplications = application :: input.TypeApplications
                Targets =
                    [ Projection.targetOverlayWithAsyncAbis
                          "x86_64-pc-windows-msvc"
                          64
                          [ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                            application.TypeKey, { Size = 16; Alignment = 8 } ]
                          [] ] }

        let path =
            Path.Combine(Path.GetTempPath(), $"buk-startup-projection-{Guid.NewGuid():N}.bki")

        try
            Projection.emit ProjectionFixture.trust path input
            |> ProjectionFixture.get
            |> ignore

            let compilation =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> ProjectionFixture.get
                |> Service.compileSourceFree [ countKey; argumentKey ]
                |> ProjectionFixture.get

            for declaration in declarations do
                let loaded =
                    compilation.Contracts
                    |> List.find (_.DeclarationKey >> (=) declaration.DeclarationKey)

                Assert.Equal(declaration.Shape, loaded.Shape)

                let reject mutate =
                    let forged =
                        { input with
                            Declarations =
                                input.Declarations
                                |> List.map (fun current ->
                                    if current.DeclarationKey <> declaration.DeclarationKey then
                                        current
                                    else
                                        match current.Shape with
                                        | FunctionDeclaration contract ->
                                            { current with
                                                Shape = FunctionDeclaration(mutate contract) }
                                        | _ -> failwith "expected startup function") }

                    match Projection.emit ProjectionFixture.trust path forged with
                    | Error message -> Assert.Contains("invalid callable contract", string message)
                    | Ok _ ->
                        match
                            Service.loadSourceFreeDependency
                                ProjectionFixture.verifier
                                ProjectionFixture.package
                                ProjectionFixture.cohort
                                path
                        with
                        | Error(VerificationFailed message) -> Assert.Contains("invalid callable contract", message)
                        | other -> failwithf "malformed startup projection admitted: %A" other

                reject (fun contract ->
                    { contract with
                        ResultType = ProjectionFixture.key "buk.builtin/u32" })

                reject (fun contract ->
                    { contract with
                        MayTrap = not contract.MayTrap })

                reject (fun contract -> { contract with NoAlloc = false })

                reject (fun contract ->
                    { contract with
                        ActualExecution = SuspendingContract })

                reject (fun contract ->
                    { contract with
                        Execution = SuspendingContract })

                reject (fun contract ->
                    { contract with
                        FailureType = Some usize })

                reject (fun contract ->
                    { contract with
                        CompilerPrimitive =
                            Some(
                                if contract.CompilerPrimitive = Some ProcessArgument then
                                    ProcessArgumentCount
                                else
                                    ProcessArgument
                            ) })

                reject (fun contract ->
                    { contract with
                        Parameters =
                            if contract.Parameters.IsEmpty then
                                [ { Name = "index"
                                    Role = Ordinary
                                    Mode = Look
                                    TypeKey = usize } ]
                            else
                                [] })
        finally
            if File.Exists path then
                File.Delete path

    // Two packages whose generic capsules use the same structural tuple type project one
    // identical tuple contract: a consumer importing both builds (previously BKI217,
    // because each package projected the tuple under its own module key).
    [<Fact; Trait("Category", "Projection")>]
    member _.``a structural tuple shared by two packages' capsules has one contract``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-shared-tuple-" + Guid.NewGuid().ToString("N"))

        try
            for name, moduleName in [ "left", "Left"; "right", "Right" ] do
                let directory = Path.Combine(root, name)
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

                File.WriteAllText(
                    Path.Combine(directory, "src", "lib.buk"),
                    $"module {moduleName}; export func Pick{moduleName}[T](value: T, first: bool): i32 {{ let pair: (i32, i32) = (20, 22); let (a, b) = pair; if first {{ return a; }} return b; }}"
                )

                File.WriteAllText(
                    Path.Combine(directory, "buk.toml"),
                    $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n"
                )

            let tool = Path.Combine(root, "tool")
            Directory.CreateDirectory(Path.Combine(tool, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Left.{PickLeft}; import Right.{PickRight}; export func Main(): i32 { return PickLeft(1, true) + PickRight(true, false); }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"shared-tuple-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nleft = { path = \"../left\" }\nright = { path = \"../right\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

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
                "module Generic.Storage; export opaque CustomAllocator: Allocator; export func Seed(): i32 { return 0; } export func Answer[A](in storage: A): i32 fails AllocError requires A: Allocator { let values = try List[i32].Create(1); return 42; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"generic-storage\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Generic.Storage.{Answer, CustomAllocator}; export func Main(in storage: Allocator): i32 { return Answer[CustomAllocator]() catch { _ => 0, }; }"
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

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``selected Change access survives generic source-free execution``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-access-consumer-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            let librarySource =
                "module Access.Api; export interface Reader { func Read(change self): i32; } export struct Adapter { Value: i32; export func Read(change self): i32 { return self.Value; } } conform Adapter to Reader; export func Through[T](change value: T): i32 requires T: Reader { return T.Read(change value); }"

            File.WriteAllText(Path.Combine(library, "src", "access.buk"), librarySource)

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"access-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            let consumerSource =
                "module Main; import Access.Api.{Adapter,Through}; export func Main(): i32 { var adapter = Adapter { Value: 42 }; return Through[Adapter](change adapter); }"

            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumerSource)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"access-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\naccess = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
            File.Delete(Path.Combine(library, "src", "access.buk"))

            let published =
                [ ProjectionFixture.key "access-api", Path.Combine(root, "out", "access-api.bki"), true ]

            let sourceFree =
                Service.compilePublishedSourceFree
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 978)
                    (Encoding.UTF8.GetBytes consumerSource)
                    published
                |> ProjectionFixture.get

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    sourceFree.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run executable)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``sealed public shape and opaque whole-value transport survive source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-sealed-opaque-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")
        let kernel = Path.Combine(root, "Std.Kernel")

        try
            for directory in [ library; tool; kernel ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            Helpers.copyStdPackage "Std.Kernel" kernel

            File.WriteAllText(
                Path.Combine(library, "src", "aggregate.buk"),
                "module Aggregate.Api; export sealed struct Public { Value: i32; } @move_only export sealed struct MovePublic { Value: i32; } export sealed struct GenericPublic[T] { Value: T; } export sealed union GenericChoice[T] { Some(T), Empty } export interface Marker { func Mark(self): i32; } export struct HiddenStorage { Data: i32; } conform HiddenStorage to Marker { func Mark(self): i32 { return self.Data; } } export opaque Hidden { Value: HiddenStorage; export func Read(self): i32 { return self.Value.Data; } } @move_only export opaque MoveHidden { Value: i32; export func Read(self): i32 { return self.Value; } } @must_drop export opaque DropHidden { Value: i32; @cleanup func Close(take self) { return; } } export opaque Explicit { Value: i32; } conform Explicit to Marker { func Mark(self): i32 { return 40; } } export opaque Represented: HiddenStorage { } export union ParseError { Invalid } export func MakePublic(): Public { return Public { Value: 40 }; } export func IncrementPublic(change value: Public): i32 { let updated = take value with { Value: value.Value + 1 }; return updated.Value; } export func ParsePublic(input: i32): Public fails ParseError { if input == 40 { return Public { Value: input }; } fail ParseError.Invalid; } export func ParseAndRead(input: i32): i32 fails ParseError { let value = try ParsePublic(input); return value.Value; } export func ParseHeader(input: [u8; 2]): Public fails ParseError { if input[0] == 40 and input[1] == 2 { return Public { Value: 42 }; } fail ParseError.Invalid; } export func ParseHiddenHeader(input: [u8; 2]): Hidden fails ParseError { if input[0] == 40 and input[1] == 2 { return Hidden { Value: HiddenStorage { Data: 42 } }; } fail ParseError.Invalid; } export func EchoPublic(take value: Public): Public { return take value; } export func ValidatePublic(value: Public): bool { return value.Value == 40; } export func BorrowPublic(value: View[Public]): View[Public] [borrows(result, value), backed_by(result, value)] { return value; } export func ReadPublic(value: View[Public]): i32 { return value.Value; } export func UpdatePublic(value: MutView[Public]): i32 { value.Value = value.Value + 1; return value.Value; } export func MakeMovePublic(): MovePublic { return MovePublic { Value: 40 }; } export func EchoMovePublic(take value: MovePublic): MovePublic { return take value; } export func MakeGenericPublic(): GenericPublic[i32] { return GenericPublic[i32] { Value: 40 }; } export func MakeGenericChoice[T](take value: T): GenericChoice[T] { return GenericChoice[T].Some(value); } export func ConsumeGenericChoice[T](take value: GenericChoice[T]): T { return match value { .Some(item) => item, .Empty => panic, }; } export func MakeHidden(): Hidden { return Hidden { Value: HiddenStorage { Data: 0 } }; } export func ReadHiddenView(value: View[Hidden]): i32 { return value.Value.Data; } export func UpdateHiddenView(value: MutView[Hidden]): i32 { value.Value.Data = value.Value.Data + 1; return value.Value.Data; } export func MakeMoveHidden(): MoveHidden { return MoveHidden { Value: 0 }; } export func EchoMoveHidden(take value: MoveHidden): MoveHidden { return take value; } export func MakeDropHidden(): DropHidden { return DropHidden { Value: 42 }; } export func ConsumeDropHidden(take value: DropHidden): i32 { let result = value.Value; value.Close(); return result; } export func MakeExplicit(): Explicit { return Explicit { Value: 40 }; } export func MakeRepresented(): Represented { return Represented { Value: HiddenStorage { Data: 0 } }; } export func MakeGenericHidden(): GenericHidden[i32] { return GenericHidden[i32] { First: 0, Second: 0 }; } export opaque GenericHidden[T] { First: T; Second: i32; export func Read(self): i32 { return self.Second; } } @move_only export struct Payload { Value: i32; } export sealed union PayloadChoice { Some(Payload), Empty } export func MakePayloadChoice(): PayloadChoice { return PayloadChoice.Some(Payload { Value: 40 }); } export opaque Legacy: i32 { } export func MakeLegacy(): Legacy { return Legacy { Value: 0 }; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"aggregate-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            let toolManifest =
                "[package]\nname = \"aggregate-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\naggregate = { path = \"../library\" }\nkernel = { path = \"../Std.Kernel\" }\n"

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main;  import Aggregate.Api.{MakePublic, IncrementPublic, BorrowPublic, ReadPublic, UpdatePublic, ParsePublic, ParseAndRead, ParseHeader, ParseHiddenHeader, ParseError, EchoPublic, ValidatePublic, MakeMovePublic, EchoMovePublic, MakeGenericPublic, MakeGenericChoice, ConsumeGenericChoice, MakeHidden, ReadHiddenView, UpdateHiddenView, MakeMoveHidden, EchoMoveHidden, MakeDropHidden, ConsumeDropHidden, MakeExplicit, MakeRepresented, MakeGenericHidden, Hidden, MoveHidden, DropHidden, Explicit, Represented, Marker, GenericHidden, GenericChoice, MakePayloadChoice, PayloadChoice, Payload, MakeLegacy, Legacy, Public}; struct HiddenHolder { Value: Hidden; } func BorrowMutableHidden(change owner: HiddenHolder): MutView[Hidden] [borrows(result, owner.Value), backed_by(result, owner.Value)] { return owner.Value; } struct PublicHolder { Value: Public; } func BorrowPublicField(owner: View[PublicHolder]): View[Public] [borrows(result, owner), backed_by(result, owner)] { return owner.Value; } func BorrowMutablePublicField(change owner: PublicHolder): MutView[Public] [borrows(result, owner.Value), backed_by(result, owner.Value)] { return owner.Value; } struct Cell { Value: i32; } struct CleanupCell { Value: i32; } struct CleanupOwner { Value: CleanupCell; } func BorrowCleanup(change owner: CleanupOwner): MutView[CleanupCell] [borrows(result, owner.Value), backed_by(result, owner.Value)] { return owner.Value; } @must_drop struct CleanupProbe { Target: MutView[CleanupCell]; Code: i32; @cleanup func Close(take self) { self.Target.Value = self.Code; return; } } func CleanupFailure(change owner: CleanupOwner): i32 fails ParseError { use probe = CleanupProbe { Target: BorrowCleanup(change owner), Code: 43 }; fail ParseError.Invalid; } func ObserveCleanup(change owner: CleanupOwner): i32 { { use probe = CleanupProbe { Target: BorrowCleanup(change owner), Code: 43 }; } return owner.Value.Value; } func ObserveCleanupFailure(change owner: CleanupOwner): i32 { let ignored = CleanupFailure(change owner) catch { _ => 0, }; return owner.Value.Value; } func Echo(take value: Hidden): Hidden { return take value; } func EchoGeneric(take value: GenericHidden[i32]): GenericHidden[i32] { return take value; } func ComposeView(input: View[Cell]): i32 { return input.Value; } func ComposeMut(input: MutView[Cell]): i32 { input.Value = input.Value + 1; return input.Value; } func RunView(values: [Cell; 1]): i32 { let span = values.AsSpan(); return match span.GetChecked(0) { .None => 0, .Some(item) => ComposeView(item), }; } func RunMut(change values: [Cell; 1]): i32 { var mutable = values.AsMutableSpan(); return match mutable.GetMutChecked(0) { .None => 0, .Some(item) => ComposeMut(item), }; } func Observe(value: Public): i32 { return value.Value; } func Use[T](value: T): i32 requires T: Marker { return value.Mark(); } func AcceptView(value: View[Represented]) { return; } func AcceptMut(change value: MutView[Represented]) { return; } export func Main(): i32 { let validHeader: [u8; 2] = [40, 2]; let invalidHeader: [u8; 2] = [40, 3]; let header = ParseHeader(validHeader) catch { _ => MakePublic(), }; if header.Value != 42 { return 0; } let invalid = ParseHeader(invalidHeader) catch { _ => MakePublic(), }; if invalid.Value != 40 { return 0; } let opaqueHeader = ParseHiddenHeader(validHeader) catch { _ => MakeHidden(), }; if opaqueHeader.Read() != 42 { return 0; } let invalidOpaque = ParseHiddenHeader(invalidHeader) catch { _ => MakeHidden(), }; if invalidOpaque.Read() != 0 { return 0; } let parsed = ParsePublic(40) catch { _ => MakePublic(), }; if not ValidatePublic(parsed) { return 0; } if (ParseAndRead(41) catch { _ => 0, }) != 0 { return 0; } let viewOwner: [Cell; 1] = [Cell { Value: 40 }]; if RunView(viewOwner) != 40 { return 0; } var mutOwner: [Cell; 1] = [Cell { Value: 40 }]; if RunMut(change mutOwner) != 41 { return 0; } var publicOwner = MakePublic(); if IncrementPublic(change publicOwner) != 41 { return 0; } let viewHolders: [PublicHolder; 1] = [PublicHolder { Value: MakePublic() }]; let viewSpan = viewHolders.AsSpan(); let publicView = match viewSpan.GetChecked(0) { .Some(item) => item, .None => panic, }; if ReadPublic(BorrowPublic(BorrowPublicField(publicView))) != 40 { return 0; } var mutablePublicHolder = PublicHolder { Value: MakePublic() }; if UpdatePublic(BorrowMutablePublicField(change mutablePublicHolder)) != 41 { return 0; } if mutablePublicHolder.Value.Value != 41 { return 0; } var cleanupOwner = CleanupOwner { Value: CleanupCell { Value: 40 } }; if ObserveCleanup(change cleanupOwner) != 43 { return 0; } var failureOwner = CleanupOwner { Value: CleanupCell { Value: 40 } }; if ObserveCleanupFailure(change failureOwner) != 43 { return 0; } if EchoPublic(take MakePublic()).Value != 40 { return 0; } if Observe(MakePublic()) != 40 { return 0; } let movedPublic = EchoMovePublic(take MakeMovePublic()); if movedPublic.Value != 40 { return 0; } let wholeMatched = match MakeMovePublic() { owned => owned.Value, }; if wholeMatched != 40 { return 0; } let wholeTaken = match MakeMovePublic() { take owned => owned.Value, }; if wholeTaken != 40 { return 0; } let move = MakeMoveHidden(); let movedHidden = EchoMoveHidden(take move); if movedHidden.Read() != 0 { return 0; } let dropped = ConsumeDropHidden(take MakeDropHidden()); if Use[Explicit](MakeExplicit()) != 40 { return 0; } let represented = MakeRepresented(); represented; let genericPublic = MakeGenericPublic(); if genericPublic.Value != 40 { return 0; } if match MakePublic() { Public { Value: item } => item, } != 40 { return 0; } let choiceResult = match MakeGenericChoice[i32](2) { .Some(item) => item, .Empty => 0, }; if choiceResult != 2 { return 0; } let genericChoice = MakeGenericChoice[i32](2); let genericChoiceResult = ConsumeGenericChoice[i32](take genericChoice); if genericChoiceResult != 2 { return 0; } let hiddenOwners: [Hidden; 1] = [MakeHidden()]; let hiddenSpan = hiddenOwners.AsSpan(); let hiddenView = match hiddenSpan.GetChecked(0) { .Some(item) => item, .None => panic, }; if ReadHiddenView(hiddenView) != 0 { return 0; } var hiddenHolder = HiddenHolder { Value: MakeHidden() }; if UpdateHiddenView(BorrowMutableHidden(change hiddenHolder)) != 1 { return 0; } if hiddenHolder.Value.Read() != 1 { return 0; } let hidden = MakeHidden(); let observed = hidden.Read(); if observed != 0 { return 0; } let moved = Echo(take hidden); if moved.Read() != 0 { return 0; } let generic = MakeGenericHidden(); let genericObserved = generic.Read(); if genericObserved != 0 { return 0; } let genericMoved = EchoGeneric(take generic); if genericMoved.Read() != 0 { return 0; } return dropped; }"
            )

            File.WriteAllText(Path.Combine(tool, "buk.toml"), toolManifest)

            Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ "Buk.Std.Kernel" ]
            |> ProjectionFixture.get
            |> ignore

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            let optimized =
                Service.buildWithOptimization "o2" (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "o2"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run optimized.ExecutablePath)
            let consumerSource = File.ReadAllText(Path.Combine(tool, "src", "main.buk"))
            let negativeCases = ResizeArray<string * string>()

            let expectDiagnostic _index expected (source: string) =
                let declarationStart =
                    [ "struct "; "func "; "export "; "@" ]
                    |> List.choose (fun marker ->
                        let position = source.IndexOf(marker, StringComparison.Ordinal)
                        if position >= 0 then Some position else None)
                    |> List.min

                let sharedImports =
                    consumerSource.Substring(0, consumerSource.IndexOf("struct Cell", StringComparison.Ordinal))

                let source = sharedImports + source.Substring(declarationStart)

                negativeCases.Add((expected, source))
                File.WriteAllText(Path.Combine(tool, "src", "main.buk"), source)

            expectDiagnostic
                0
                "SEM176"
                "module Main; import Aggregate.Api.{MakeLegacy, Legacy}; export func Main(): i32 { var value = MakeLegacy(); value.Value = 42; return 0; }"

            expectDiagnostic
                1
                "SEM176"
                "module Main; import Aggregate.Api.{MakeLegacy, Legacy}; func Set(change value: i32) { value = 42; } export func Main(): i32 { var value = MakeLegacy(); Set(change value.Value); return 0; }"

            expectDiagnostic
                2
                "SEM039"
                "module Main; import Aggregate.Api.{MakeLegacy, Legacy}; func Take(take value: i32): i32 { return value; } export func Main(): i32 { let value = MakeLegacy(); return Take(take value.Value); }"

            expectDiagnostic
                3
                "SEM190"
                "module Main; import Aggregate.Api.{Public}; export func Main(): i32 { let value = Public { Value: 1 }; return value.Value; }"

            expectDiagnostic
                5
                "SEM039"
                "module Main; import Aggregate.Api.{MakeHidden, Hidden}; export func Main(): i32 { let value = MakeHidden(); return value.Value; }"

            expectDiagnostic
                6
                "SEM176"
                "module Main; import Aggregate.Api.{Hidden}; export func Main(): i32 { let value = Hidden { Value: 1 }; return 0; }"

            expectDiagnostic
                7
                "SEM176"
                "module Main; import Aggregate.Api.{MakeHidden, Hidden}; export func Main(): i32 { var value = MakeHidden(); value.Item1 = 42; return 0; }"

            expectDiagnostic
                9
                "SEM262"
                "module Main; export opaque Bad: i32 { Value: i32; } export func Main(): i32 { return 0; }"

            expectDiagnostic
                10
                "SEM190"
                "module Main; import Aggregate.Api.{MakePublic, Public}; func Take(take value: Public): Public { return take value; } export func Main(): i32 { let value = MakePublic(); let changed = Take(take value with { Value: 2 }); return changed.Value; }"

            expectDiagnostic
                11
                "SEM190"
                "module Main; import Aggregate.Api.{MakePublic, Public}; func Set(change value: MutView[Public]) { value.Value = 2; } export func Main(): i32 { let value = MakePublic(); Set(change value); return 0; }"

            expectDiagnostic
                12
                "SEM039"
                "module Main; import Aggregate.Api.{MakeHidden, Hidden}; export func Main(): i32 { let value = MakeHidden(); return value.Value.Data; }"

            expectDiagnostic
                13
                "SEM039"
                "module Main; import Aggregate.Api.{Represented, HiddenStorage}; func ReadView(value: View[Represented]): View[HiddenStorage] { return value.Value; } export func Main(): i32 { return 0; }"

            expectDiagnostic
                14
                "SEM039"
                "module Main; import Aggregate.Api.{Represented, HiddenStorage}; func ReadMut(value: MutView[Represented]): MutView[HiddenStorage] { return value.Value; } export func Main(): i32 { return 0; }"

            expectDiagnostic
                15
                "SEM176"
                "module Main; import Aggregate.Api.{Represented}; func Change(change value: MutView[Represented]) { value.Value = value.Value; } export func Main(): i32 { return 0; }"

            expectDiagnostic
                16
                "SEM095"
                "module Main; import Aggregate.Api.{MakeHidden, Hidden, Marker}; func Use[T](value: T): i32 requires T: Marker { return value.Mark(); } export func Main(): i32 { return Use[Hidden](MakeHidden()); }"

            expectDiagnostic
                17
                "SEM190"
                "module Main; import Aggregate.Api.{MakePublic, Public}; export func Main(): i32 { var value = MakePublic(); value.Value = 2; return 0; }"

            expectDiagnostic
                18
                "SEM190"
                "module Main; import Aggregate.Api.{MakeGenericChoice, GenericChoice}; export func Main(): i32 { let value = MakeGenericChoice[i32](2); return match value { .Some(take item) => item, .Empty => 0, }; }"

            expectDiagnostic
                19
                "SEM202"
                "module Main; import Aggregate.Api.{MakePublic, Public}; struct Holder { Value: Public; } func Borrow(change owner: Holder): MutView[Public] [borrows(result, owner.Value), backed_by(result, owner.Value)] { return owner.Value; } export func Main(): i32 { var owner = Holder { Value: MakePublic() }; let borrowed = Borrow(change owner); owner = Holder { Value: MakePublic() }; return borrowed.Value; }"

            expectDiagnostic
                20
                "SEM069"
                "module Main; import Aggregate.Api.{MakeHidden, Hidden}; export func Main(): i32 { let value = MakeHidden(); return match value { Hidden { Value: inner } => inner.Data, }; }"

            expectDiagnostic
                21
                "SEM190"
                "module Main; import Aggregate.Api.{MakePayloadChoice, PayloadChoice}; export func Main(): i32 { let value = MakePayloadChoice(); return match value { .Some(payload) => payload.Value, .Empty => 0, }; }"

            let negativeTool = Path.Combine(root, "negative-tool")
            Directory.CreateDirectory(Path.Combine(negativeTool, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(negativeTool, "buk.toml"),
                "[package]\nname = \"aggregate-negative-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\naggregate = { path = \"../library\" }\n"
            )

            for index, (expected, source) in negativeCases |> Seq.indexed do
                File.WriteAllText(Path.Combine(negativeTool, "src", "main.buk"), source)

                match
                    Service.build (Path.Combine(negativeTool, "buk.toml")) (Path.Combine(root, $"out-rejected-{index}"))
                with
                | Error(Helpers.Diagnosed diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
                | Ok _ -> failwithf "expected source-present %s at %d, found success" expected index
                | other -> failwithf "expected source-present %s at %d, found %A" expected index other

            File.Delete(Path.Combine(library, "src", "aggregate.buk"))

            let publishedPackages =
                [ ProjectionFixture.key "aggregate-api", Path.Combine(root, "out", "aggregate-api.bki"), true
                  ProjectionFixture.key "Buk.Std.Kernel", Path.Combine(root, "out", "Buk.Std.Kernel.bki"), true ]

            let sourceFree =
                Service.compilePublishedSourceFree
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 906)
                    (Encoding.UTF8.GetBytes consumerSource)
                    publishedPackages
                |> ProjectionFixture.get

            let sourceFreeExecutable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    sourceFree.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run sourceFreeExecutable)

            for index, (expected, source) in negativeCases |> Seq.indexed do
                match
                    Service.compilePublishedSourceFree
                        (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                        (SourceFileId.create (907 + index))
                        (Encoding.UTF8.GetBytes source)
                        publishedPackages
                with
                | Error(ConsumerDiagnostics diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
                | other -> failwithf "expected source-free %s at %d, found %A" expected index other
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``external Copy payload Look survives move-only sealed owner source deletion``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-sealed-copy-look-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        let consumer =
            "module Main; import Aggregate.Api.{Choice,MakeChoice}; export func Main(): i32 { return match MakeChoice() { .Some(item) => item, .Empty => 0, }; }"

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "src", "aggregate.buk"),
                "module Aggregate.Api; @move_only export sealed union Choice { Some(i32), Empty } export func MakeChoice(): Choice { return Choice.Some(42); }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"aggregate-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumer)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"aggregate-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\naggregate = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
            File.Delete(Path.Combine(library, "src", "aggregate.buk"))

            let published =
                [ ProjectionFixture.key "aggregate-api", Path.Combine(root, "out", "aggregate-api.bki"), true ]

            let sourceFree =
                Service.compilePublishedSourceFree
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 974)
                    (Encoding.UTF8.GetBytes consumer)
                    published
                |> ProjectionFixture.get

            let mainId =
                sourceFree.Bound.Functions
                |> List.find (fun function' -> function'.Name = "Main")
                |> _.FunctionId

            let mir = MirAdmission.value sourceFree.Mir

            match Map.tryFind mainId mir.OpaqueAccessRows with
            | Some row -> Assert.DoesNotContain(row.Operations, fun (_, _, _, operation) -> operation = AccessTake)
            | None -> ()

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    sourceFree.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run executable)

            let forbidden = consumer.Replace(".Some(item)", ".Some(take item)")

            match
                Service.compilePublishedSourceFree
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 975)
                    (Encoding.UTF8.GetBytes forbidden)
                    published
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM190")
            | other -> failwithf "expected source-free SEM190 for explicit payload Take, found %A" other
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``defining module can consume an ordinary aggregate with-update``() =
        Helpers.codegenReadySource
            "module Main; struct Point { X: i32; Y: i32; } export func Main(): i32 { let point = Point { X: 40, Y: 2 }; let changed = take point with { X: 41 }; return changed.X + changed.Y; }"
        |> ignore

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "Projection")>]
    member _.``target pairing resolves a deep public generic chain``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-target-chain-" + Guid.NewGuid().ToString("N"))

        try
            let library = Path.Combine(root, "library")
            let tool = Path.Combine(root, "tool")

            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            let nested = [ 1..16 ] |> List.fold (fun current _ -> $"Layer[{current}]") "i32"

            File.WriteAllText(
                Path.Combine(library, "src", "chain.buk"),
                $"module Target.Chain; export struct Layer[T] {{ Value: T; }} export func Observe(value: {nested}): i32 {{ return 42; }}"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"target-chain\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; export func Main(): i32 { return 42; }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"target-chain-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nchain = { path = \"../library\" }\n"
            )

            Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
            |> ProjectionFixture.get
            |> ignore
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

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``scalar literal patterns cross a source-free generic package boundary``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-scalar-patterns-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            // Generic bodies carry byte, Rune, negative signed and full-width unsigned
            // interval patterns in the capsule; the consumer instantiates them without
            // source, so rehydration and the HIR verifier see every carrier.
            File.WriteAllText(
                Path.Combine(library, "src", "classify.buk"),
                "module Classify.Api; export func Byte[T](tag: T, byte: u8): i32 { return match byte { b'0'..=b'9' => 1, b'a'..b'{' => 2, 0..=47 => 3, _ => 0, }; } export func Letter[T](tag: T, rune: Rune): i32 { return match rune { 'a'..='z' => 1, '\\u{E000}'..='\\u{10FFFF}' => 2, _ => 0, }; } export func Sign[T](tag: T, value: i8): i32 { return match value { -128..=-1 => 1, 0 => 2, 1..=127 => 3, }; } export func Top[T](tag: T, value: u64): i32 { return match value { 9223372036854775808..=18446744073709551615 => 1, _ => 0, }; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"classify\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Classify.Api.{Byte, Letter, Sign, Top}; export func Main(): i32 { if Byte[i32](0, b'9') != 1 { return 1; } if Byte[i32](0, b'z') != 2 { return 2; } if Byte[i32](0, b'/') != 3 { return 3; } if Byte[i32](0, b'{') != 0 { return 4; } if Letter[bool](true, 'a') != 1 { return 5; } if Letter[bool](true, '\\u{10FFFF}') != 2 { return 6; } if Letter[bool](true, '\\u{D7FF}') != 0 { return 7; } if Sign[i32](0, -128) != 1 { return 8; } if Sign[i32](0, 127) != 3 { return 9; } if Top[i32](0, 18446744073709551615) != 1 { return 10; } if Top[i32](0, 9223372036854775807) != 0 { return 11; } return 42; }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"classify-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nclassify = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``new scalar widths and Rune cross a source-free generic package boundary``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-scalars-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            // Exported constants of every new scalar project their typed values; the generic
            // body and struct are instantiated by the consumer at each new type.
            File.WriteAllText(
                Path.Combine(library, "src", "scalars.buk"),
                "module Scalars.Api; export const Wide: u64 = 0xFFFF_FFFF_FFFF_FFFF; export const Low: i8 = -128; export const Short: i16 = -32768; export const Signed: isize = -9223372036854775808; export const Letter: Rune = 'Z'; export struct Pair[T] { Left: T; Right: T; } export func Identity[T](take value: T): T { return take value; } export func Widen(value: i16): isize { return isize.From(value); }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"scalars\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Scalars.Api.{Wide, Low, Short, Signed, Letter, Pair, Identity, Widen}; export func Main(): i32 { if Identity[u64](Wide) != 18446744073709551615 { return 1; } if Identity[i8](Low) != -128 { return 2; } if Identity[Rune](Letter) != 'Z' { return 3; } let pair = Pair[isize] { Left: Signed, Right: 1 }; if pair.Left != Signed { return 4; } if Widen(Short) != -32768 { return 5; } return 42; }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"scalars-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nscalars = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``structural tuples survive public source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-tuple-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "src", "tuple.buk"),
                "module Tuple.Api; export func Pair(left: i32, right: i32): (i32, i32) { return (left, right); }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"tuple-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Tuple.Api.{Pair}; export func Main(): i32 { let pair = Pair(40, 2); return pair.0 + pair.1; }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"tuple-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntuple-api = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``interface typed lexical using preserves state source free``() =
        let contractSource =
            "module Capability.Api; export interface Reader { func Read(self): i32; } export struct Stateful { Value: i32; export func Read(self): i32 { return self.Value; } } conform Stateful to Reader; export func Through(using reader: Reader): i32 { return reader.Read(); } export func Echo[T](value: T, using reader: Reader): T requires T: Copy { return value; }"

        let context = SemanticContext.create ()

        let projected =
            contractSource
            |> Encoding.UTF8.GetBytes
            |> Text.admit (SourceFileId.create 903)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get
            |> fun bound ->
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (SemanticContext.builtins context)
                    bound
                    []
                    None
                    None
            |> ProjectionFixture.get

        let reader = projected.Declarations |> List.find (_.Name >> (=) "Reader")

        let through =
            projected.Declarations
            |> List.find (_.Name >> (=) "Through")
            |> _.Shape
            |> function
                | FunctionDeclaration function' -> function'
                | _ -> failwith "expected Through function"

        let requirement = Assert.Single through.Constraints
        Assert.Equal(reader.DeclarationKey, requirement.InterfaceKey)
        Assert.Equal(through.Parameters.Head.TypeKey, requirement.SubjectTypeKey)
        Assert.Contains(through.GenericParameters, snd >> (=) requirement.SubjectTypeKey)

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-using-interface-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(Path.Combine(library, "src", "capability.buk"), contractSource)

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"capability-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Capability.Api.{Echo, Stateful, Through}; func Forward(using provider: Stateful): i32 { return Through() + Echo[i32](0); } export func Main(): i32 { let provider = Stateful { Value: 42 }; return Forward(provider: provider); }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"capability-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ncapability-api = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``default noop capability is authenticated and equal source free``() =
        let source =
            "module Cleanup.Api; @default_noop export interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } export func Through[T](take value: T, using cleanup: Cleanup[T]): i32 { cleanup.Cleanup(take value); return 42; } export func Forward[T](take value: T): T { return value; } export type Work = scoped must_drop noalloc no_panic no_trap func take(): i32; @must_drop export struct Resource { Value: i32; @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Consume(take resource: Resource): i32 [noalloc, no_panic, no_trap] { resource.Close(); return 1; } export func Invoke(take work: Work, using cleanup: Cleanup[Work]): i32 { cleanup.Cleanup(take work); return 42; } export type Plain = func take(): i32; export func InvokePlain(take work: Plain, using cleanup: Cleanup[Plain]): i32 { cleanup.Cleanup(take work); return 42; }"

        let context = SemanticContext.create ()

        let projected =
            source
            |> Encoding.UTF8.GetBytes
            |> Text.admit (SourceFileId.create 904)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindModule context
            |> ProjectionFixture.get
            |> fun bound ->
                Service.projectPackageInterface
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    (SemanticContext.builtins context)
                    bound
                    []
                    None
                    None
            |> ProjectionFixture.get

        let cleanup = projected.Declarations |> List.find (_.Name >> (=) "Cleanup")

        match cleanup.Shape with
        | InterfaceDeclaration contract ->
            Assert.True(contract.DefaultNoop)
            Assert.Single(contract.Methods) |> ignore
        | _ -> failwith "expected Cleanup interface"

        let cleanupContract =
            match cleanup.Shape with
            | InterfaceDeclaration contract -> contract
            | _ -> failwith "expected Cleanup interface"

        let defaultNoopConformance payload target =
            let method' = Assert.Single(cleanupContract.Methods)

            { ConformanceKey = ProjectionFixture.key "cleanup.api/hostile-default-noop"
              ParentConformanceKey = None
              GenericParameters = []
              ConstantParameters = []
              ConstructorParameters = []
              Constraints = []
              TargetTypeKey = ProjectionFixture.key "buk.builtin/Unit"
              InterfaceKey = cleanup.DeclarationKey
              InterfaceArguments = [ payload ]
              AssociatedItems = []
              MemberBindings =
                [ { Slot = method'.MemberKey
                    Target = target
                    Kind = DefaultFulfillment } ] }

        let assertOwnershipBearing declarations applications arrays payload =
            match
                Projection.verifyConformanceSemantics
                    (fun _ -> None)
                    declarations
                    applications
                    arrays
                    Map.empty
                    []
                    []
                    (defaultNoopConformance payload (Assert.Single(cleanupContract.Methods)).MemberKey)
            with
            | Error(VerificationFailed message) ->
                Assert.Contains("BKI202 @default_noop cannot discharge an ownership-bearing payload", message)
            | other -> failwithf "expected ownership-bearing @default_noop rejection, found %A" other

        let assertObligationFree declarations applications arrays payload =
            let method' = Assert.Single(cleanupContract.Methods)

            let target =
                ProjectionFixture.key $"cleanup.api/hostile-default-noop/member/{method'.Name}"

            let prototype =
                projected.Declarations
                |> List.pick (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration function' -> Some(declaration, function')
                    | _ -> None)

            let declaration, function' = prototype
            let parameter = cleanupContract.GenericParameters |> List.exactlyOne |> snd

            let bound =
                { function' with
                    GenericParameters = []
                    GenerativeParameter = None
                    Constraints = []
                    IsCleanup = false
                    HasReceiver = method'.HasReceiver
                    Parameters =
                        method'.Parameters
                        |> List.map (fun value ->
                            if value.TypeKey = parameter then
                                { value with TypeKey = payload }
                            else
                                value)
                    ResultType = method'.ResultType
                    FailureType = method'.FailureType
                    Pure = method'.Pure
                    NoAlloc = method'.NoAlloc
                    NonBlocking = method'.NonBlocking
                    Effects = method'.Effects
                    MayPanic = not method'.NoPanic
                    MayTrap = not method'.NoTrap
                    ActualExecution = method'.Execution
                    Execution = method'.Execution
                    EntersRuntimeHost = method'.EntersRuntimeHost
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    CompilerPrimitive = None
                    ConcurrencyPrimitive = None
                    RuntimeLinkRole = None
                    Accesses = method'.Accesses
                    TakeFailureDispositions = method'.TakeFailureDispositions }

            let implementation =
                { declaration with
                    DeclarationKey = target
                    Name = method'.Name
                    Shape = FunctionDeclaration bound
                    Relations = method'.Relations
                    GenericCapsule = None
                    CodeSymbol = None }

            Projection.verifyConformanceSemantics
                (fun _ -> None)
                (implementation :: declarations)
                applications
                arrays
                Map.empty
                []
                []
                (defaultNoopConformance payload target)
            |> ProjectionFixture.get
            |> ignore

        assertOwnershipBearing
            projected.Declarations
            projected.TypeApplications
            []
            (ProjectionFixture.key "buk.builtin/NotAType")

        let resource = projected.Declarations |> List.find (_.Name >> (=) "Resource")

        let resourceContract =
            match resource.Shape with
            | TypeDeclaration contract -> contract
            | _ -> failwith "expected Resource type"

        let templateKey = ProjectionFixture.key "cleanup.api/type/Carrier"
        let parameterKey = ProjectionFixture.key "cleanup.api/type/Carrier/parameter/T"

        let applicationKey =
            Projection.typeApplicationKey templateKey [ resource.DeclarationKey ]

        let template =
            { resource with
                DeclarationKey = templateKey
                Name = "Carrier"
                Shape =
                    TypeDeclaration
                        { resourceContract with
                            GenericParameters = [ "T", parameterKey ]
                            MustDropRoot = false
                            Fields =
                                [ { resourceContract.Fields.Head with
                                      TypeKey = parameterKey } ]
                            Cases = []
                            IntegerRepresentation = None } }

        let materialized =
            { template with
                DeclarationKey = applicationKey
                Name = "Carrier[Resource]"
                Shape =
                    TypeDeclaration
                        { resourceContract with
                            GenericParameters = []
                            MustDropRoot = false
                            Fields = resourceContract.Fields
                            Cases = []
                            IntegerRepresentation = None } }

        let i32 = ProjectionFixture.key "buk.builtin/i32"
        let scalarApplicationKey = Projection.typeApplicationKey templateKey [ i32 ]

        let scalarApplication =
            { TypeKey = scalarApplicationKey
              TemplateKey = templateKey
              ArgumentKeys = [ i32 ]
              HoleIndexes = [] }

        let tuple =
            [ i32; ProjectionFixture.key "buk.builtin/bool" ]
            |> List.map StableKey.value
            |> String.concat ","
            |> ContentHash.ofString
            |> ContentHash.value
            |> fun identity -> ProjectionFixture.key $"buk.structural/type/tuple/{identity}"

        let tupleDeclaration =
            { template with
                DeclarationKey = tuple
                Name = "(i32,bool)"
                Shape =
                    TypeDeclaration
                        { resourceContract with
                            GenericParameters = []
                            MustDropRoot = false
                            Kind = TupleContract [ i32; ProjectionFixture.key "buk.builtin/bool" ]
                            Fields = []
                            Cases = []
                            IntegerRepresentation = None } }

        let viewApplication =
            { TypeKey = Projection.typeApplicationKey (ProjectionFixture.key "buk.builtin/View") [ i32 ]
              TemplateKey = ProjectionFixture.key "buk.builtin/View"
              ArgumentKeys = [ i32 ]
              HoleIndexes = [] }

        let spanApplication =
            { TypeKey = Projection.typeApplicationKey (ProjectionFixture.key "buk.builtin/Span") [ i32 ]
              TemplateKey = ProjectionFixture.key "buk.builtin/Span"
              ArgumentKeys = [ i32 ]
              HoleIndexes = [] }

        let positiveDeclarations = template :: tupleDeclaration :: projected.Declarations

        let positiveApplications =
            scalarApplication
            :: viewApplication
            :: spanApplication
            :: projected.TypeApplications

        for payload in
            [ scalarApplicationKey
              tuple
              viewApplication.TypeKey
              spanApplication.TypeKey ] do
            assertObligationFree positiveDeclarations positiveApplications [] payload

        let fixedArray element length =
            { TypeKey = Projection.fixedArrayKey element (KnownExtentContract length)
              ElementTypeKey = element
              Length = KnownExtentContract length }

        let scalarArray = fixedArray i32 1UL
        let emptyResourceArray = fixedArray resource.DeclarationKey 0UL
        let resourceArray = fixedArray resource.DeclarationKey 1UL

        assertObligationFree positiveDeclarations positiveApplications [ scalarArray ] scalarArray.TypeKey

        assertObligationFree positiveDeclarations positiveApplications [ emptyResourceArray ] emptyResourceArray.TypeKey

        assertOwnershipBearing positiveDeclarations positiveApplications [ resourceArray ] resourceArray.TypeKey

        let obligationChain count =
            let mutable payload = i32

            let declarations =
                [ for index in 1..count do
                      let key = ProjectionFixture.key $"cleanup.api/type/obligation-chain/{index}"

                      yield
                          { resource with
                              DeclarationKey = key
                              Name = $"ObligationChain{index}"
                              Shape =
                                  TypeDeclaration
                                      { resourceContract with
                                          GenericParameters = []
                                          MustDropRoot = false
                                          Fields =
                                              [ { resourceContract.Fields.Head with
                                                    TypeKey = payload } ]
                                          Cases = []
                                          IntegerRepresentation = None } }

                      payload <- key ]

            payload, declarations

        let nearPayload, nearDeclarations = obligationChain 12000

        assertObligationFree (nearDeclarations @ positiveDeclarations) positiveApplications [] nearPayload

        let overPayload, overDeclarations = obligationChain 16385

        assertOwnershipBearing (overDeclarations @ positiveDeclarations) positiveApplications [] overPayload

        let environmentChain count =
            let mutable payload = i32
            let declarations = ResizeArray<DeclarationContract>()
            let applications = ResizeArray<TypeApplicationContract>()

            for index in 1..count do
                let templateKey =
                    ProjectionFixture.key $"cleanup.api/type/environment-chain/{index}"

                let parameterKey =
                    ProjectionFixture.key $"cleanup.api/type/environment-chain/{index}/T"

                let applicationKey = Projection.typeApplicationKey templateKey [ payload ]

                declarations.Add
                    { resource with
                        DeclarationKey = templateKey
                        Name = $"EnvironmentChain{index}"
                        Shape =
                            TypeDeclaration
                                { resourceContract with
                                    GenericParameters = [ "T", parameterKey ]
                                    MustDropRoot = false
                                    Fields =
                                        [ { resourceContract.Fields.Head with
                                              TypeKey = parameterKey } ]
                                    Cases = []
                                    IntegerRepresentation = None } }

                applications.Add
                    { TypeKey = applicationKey
                      TemplateKey = templateKey
                      ArgumentKeys = [ payload ]
                      HoleIndexes = [] }

                payload <- applicationKey

            payload, List.ofSeq declarations, List.ofSeq applications

        let environmentPayload, environmentDeclarations, environmentApplications =
            environmentChain 1500

        assertOwnershipBearing
            (environmentDeclarations @ positiveDeclarations)
            (environmentApplications @ positiveApplications)
            []
            environmentPayload

        assertOwnershipBearing
            (template :: materialized :: projected.Declarations)
            ({ TypeKey = applicationKey
               TemplateKey = templateKey
               ArgumentKeys = [ resource.DeclarationKey ]
               HoleIndexes = [] }
             :: projected.TypeApplications)
            []
            applicationKey

        let forged =
            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | InterfaceDeclaration contract when declaration.DeclarationKey = cleanup.DeclarationKey ->
                            { declaration with
                                Shape =
                                    InterfaceDeclaration
                                        { contract with
                                            Methods =
                                                contract.Methods
                                                |> List.map (fun method' -> { method' with HasReceiver = true }) } }
                        | _ -> declaration) }

        let forgedPath =
            Path.Combine(Path.GetTempPath(), "buk-forged-default-noop-" + Guid.NewGuid().ToString("N") + ".bki")

        try
            match Projection.emit ProjectionFixture.trust forgedPath forged with
            | Error(VerificationFailed _) -> ()
            | other -> failwithf "expected forged @default_noop rejection, found %A" other
        finally
            if File.Exists forgedPath then
                File.Delete forgedPath

        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-default-noop-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(Path.Combine(library, "src", "cleanup.buk"), source)

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"cleanup-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Cleanup.Api.{Through}; func Scalar(): i32 { return Through[[i32; 1]]([1]); } func EmptyOwnerArray(): i32 { return Through[[Box[i32]; 0]]([]); } export func Main(): i32 { return Scalar() + EmptyOwnerArray() - 42; }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"cleanup-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ncleanup-api = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            // CE5 by type (CALLABLE-ENV-DROP-001): an unmarked library callable type is
            // obligation-free by its contract, so the default no-op admits a storage-owning
            // closure by type through the projection, and the dropped work reclaims its List
            // (a leak exits 103).
            File.WriteAllText(
                Path.Combine(tool, "src", "main.buk"),
                "module Main; import Cleanup.Api.{InvokePlain}; func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); } export func Main(in storage: Allocator): i32 { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return InvokePlain([take xs] || Sum(take xs)); }"
            )

            let byType =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out-by-type"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run byType.ExecutablePath)

            for index, (rejected, expected) in
                [ "module Main; import Cleanup.Api.{Consume, Invoke, Resource}; func Free(): i32 { return Invoke(|| 1); } func Owned(take resource: Resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } export func Main(): i32 { return Free(); }",
                  "SEM144"
                  "module Main; import Cleanup.Api.{Consume, Invoke, Resource}; func Owned(take resource: Resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } func Free(): i32 { return Invoke(|| 1); } export func Main(): i32 { return Free(); }",
                  "SEM144"
                  "module Main; import Cleanup.Api.{Forward}; type Unmarked = scoped noalloc no_panic no_trap func take(): i32; export func Main(): i32 { let work: Unmarked = Forward[Unmarked](|| 42); return work(); }",
                  "SEM299"
                  "module Main; import Cleanup.Api.{Through}; func Bad(take value: [Box[i32]; 1]): i32 { return Through[[Box[i32]; 1]](take value); } export func Main(): i32 { return 42; }",
                  "SEM144" ]
                |> List.indexed do
                File.WriteAllText(Path.Combine(tool, "src", "main.buk"), rejected)

                match Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, $"out-rejected-{index}")) with
                | Error(Helpers.Diagnosed diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
                | other -> failwithf "expected source-free %s, found %A" expected other
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    // CALLABLE-ENV-DROP-001: the `must_drop` permission is equal source free. The producer's
    // `Hold(take job: Job)` and MustDrop-permitted `Keep[T]` admit a Resource-owning closure
    // that the consumer disposes of, its unmarked `Drop(take w: Work)` and generic `G[T]` reclaim
    // storage-owning closures they never invoke, and `Drop` rejects a Resource-owning one at the
    // consumer's capture (SEM418), with the producer source present and deleted alike.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``callable must_drop permission is equal source free``() =
        let resource =
            "@must_drop struct Resource { Marker: i32; @cleanup func Close(take self) { return; } } func Release(take r: Resource): i32 { let marker = r.Marker; r.Close(); return marker; }"

        let disposes =
            $"module Main; import Jobs.{{Hold, Job, Keep}}; {resource} export func Main(): i32 {{ use first = Resource {{ Marker: 42 }}; use second = Resource {{ Marker: 7 }}; use kept: Job = Keep[Job]([take second] || Release(take second)); let skipped = Hold(take kept, false); return Hold([take first] || Release(take first), true) + skipped; }}"

        let rejects =
            $"module Main; import Jobs.{{Drop}}; {resource} export func Main(): i32 {{ use r = Resource {{ Marker: 42 }}; return Drop([take r] || Release(take r)); }}"

        // `param-drop` and the generic drop: storage-owning closures the producer's unmarked
        // `Drop` and `G[T]` never invoke are reclaimed (a leak exits 103).
        let drops =
            "module Main; import Jobs.{Drop, G, Work}; func Sum(take xs: List[i32]): i32 { return i32.Truncate(xs.AsSpan().Count()); } func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); xs.AddReserved(2); return xs; } export func Main(in storage: Allocator): i32 { let a = Make(); let b = Make(); return Drop([take a] || Sum(take a)) + G[Work]([take b] || Sum(take b)); }"

        let root = Helpers.tempSourcePackage disposes
        let library = Path.Combine(root, "jobs")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "jobs.buk")

        File.WriteAllText(
            librarySource,
            "module Jobs; export type Work = func take(): i32; export type Job = must_drop func take(): i32; export func Drop(take w: Work): i32 { return 0; } export func G[T](take t: T): i32 { return 42; } export func Hold(take job: Job, go: bool): i32 { use held = take job; if go { return held(); } return 0; } export func Keep[T](take value: T): T requires T: MustDrop { return take value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"callable-jobs\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\njobs = { path = \"jobs\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let witness (diagnostics: Diagnostic list) =
            diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "SEM418")
            |> List.map _.Range
            |> List.exactlyOne

        let mainSource = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(mainSource, drops)

        let dropped =
            Service.build manifest (Path.Combine(root, "out-drops")) |> Helpers.get

        Assert.Equal(42, Helpers.run dropped.ExecutablePath)
        File.WriteAllText(mainSource, rejects)

        let withSource =
            match Service.build manifest (Path.Combine(root, "out-rejects")) with
            | Error(Helpers.Diagnosed diagnostics) -> witness diagnostics
            | other -> failwithf "expected SEM418 with the producer source, found %A" other

        File.Delete librarySource
        File.Delete mainSource

        let compile index (source: string) =
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create index)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "callable-jobs" |> Helpers.get, Path.Combine(output, "callable-jobs.bki"), true ]

        let compiled = compile 1 disposes |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let droppedFree =
            NativeSupport.linkPublishedConsumer
                artifact
                (compile 3 drops |> Helpers.get).Artifact.Objects
                []
                (Path.Combine(output, "source-free-drops"))

        Assert.Equal(42, Helpers.run droppedFree)

        match compile 2 rejects with
        | Error(ConsumerDiagnostics diagnostics) -> Assert.Equal(withSource, witness diagnostics)
        | other -> failwithf "expected source-free SEM418, found %A" other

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
struct Cell { Value: i32; }
export interface Lens { func View(self): Self [relation result = .SharedFrom(self)]; }

func Initialize(index: usize): i32
{
    if index == 0 { return 20; }
    return 22;
}

export func Fixed(): i32
{
    var values = [Cell { Value: 19 }, Cell { Value: 21 }];
    return 42;
}

export func Owned(in storage: Allocator): i32 fails AllocError
{
    var values = try OwnedArray[i32].Create(2, Initialize);
    if values.Count() == 2 { return 42; }
    return 0;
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

export func Main(in storage: Allocator): i32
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
            [ ProjectionFixture.key "Buk.Collections.Api", Path.Combine(output, "Buk.Collections.Api.bki"), true ]
        |> ProjectionFixture.get
        |> ignore

    [<Fact; Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``all builtin owner families survive package-built source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-builtin-owners-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "carriers.buk"),
            """module Carriers.Api;
export struct Cell { Value: i32; }
export interface Carriers
{
    func Strong(self): Shared[Cell];
    func Weak(self): Weak[Cell];
    func Counter(self): Atomic[i32];
}
"""
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"Buk.Carriers.Api\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let consumer =
            """
module Main;
import Carriers.Api.{Carriers};
export func Main(): i32 { return 42; }
"""

        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumer)

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"carriers-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ncarriers = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")

        Service.build (Path.Combine(tool, "buk.toml")) output
        |> ProjectionFixture.get
        |> ignore

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
            (SourceFileId.create 906)
            (Encoding.UTF8.GetBytes consumer)
            [ ProjectionFixture.key "Buk.Carriers.Api", Path.Combine(output, "Buk.Carriers.Api.bki"), true ]
        |> ProjectionFixture.get
        |> ignore

    [<Fact; Trait("Category", "Projection"); Trait("Category", "StdCore")>]
    member _.``SmallList and its scoped consumer survive public source-free projection``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-small-list-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")
        let kernel = Path.Combine(root, "Std.Kernel")

        for directory in [ library; tool; kernel ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        Helpers.copyStdPackage "Std.Kernel" kernel

        File.WriteAllText(
            Path.Combine(library, "src", "small.buk"),
            "module Small.Api;  func Add(change total: i32, take value: i32) [noalloc, no_panic, no_trap] { if value == 20 { total = 20; } if value == 22 { total = 42; } return; } export func Sum(change values: SmallList[i32, 2]): i32 { var total = 42; values.Drain([change total] |take value| Add(change total, take value)); return total; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"Buk.Small.Api\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        let consumer =
            "module Main; import Small.Api.{Sum}; export func Main(): i32 { var values = SmallList[i32, 2].Create(); return Sum(change values); }"

        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumer)

        File.WriteAllText(
            Path.Combine(tool, "buk.toml"),
            "[package]\nname = \"small-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsmall = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")

        Service.grantResolvedAuthority (Path.Combine(tool, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> ProjectionFixture.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(tool, "buk.toml")) output |> ProjectionFixture.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Service.compilePublishedSourceFree
            (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
            (SourceFileId.create 904)
            (Encoding.UTF8.GetBytes consumer)
            [ ProjectionFixture.key "Buk.Small.Api", Path.Combine(output, "Buk.Small.Api.bki"), true ]
        |> ProjectionFixture.get
        |> ignore

        for rejected in
            [ "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; }  export func Main(): i32 { var values = SmallList[i32, 1].Create(); values.Add(42) catch { _ => {}, }; let iterator = values.IntoIter(); return values.Count(); }"
              "module Main; export func Main(): i32 { let values = SmallList[i32, 1].Create(); let wrong: SmallList[i32, 1] = values.IntoIter(); return 0; }" ] do
            Assert.True(Helpers.bind rejected |> Result.isError)

    [<Fact; Trait("Category", "Projection")>]
    member _.``real bound package projects and compiles source-free through stable contracts``() =
        let context = SemanticContext.create ()

        let modelSource =
            "module Model.Core; export union E { Bad } @must_drop export struct Resource { Value: i32; @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return; } func Dispose(take self): i32 fails E { self.Close(); fail E.Bad; } } export interface Disposer { func Dispose(take self): i32 fails E; } export interface Counter { func Bump(change self) [access change self]; } conform Resource to Disposer { } export struct Cell { Value: i32; func Value(self): i32 { return self.Value; } } export struct Pair[T,U] { Left: T; Right: U; } export struct GenericCell[T] { Value: T; } export struct Wrapper[T] { Inner: GenericCell[T]; } struct Wrapped { Value: i32; } interface Marker { func Value(self): i32; } conform Cell to Marker { } export func Identity(value: i32): i32 { return value; } export func PairSeed(value: Pair[i32,bool]): i32 { if value.Right { return value.Left; } return 0; } export func WrapperSeed(value: Wrapper[i32]): i32 { return value.Inner.Value; } export func Unwrap[T](value: Wrapper[T]): T requires T: Copy { return value.Inner.Value; } export func Empty[T](): GenericCell[T] { panic; } export func DisposeThenFail(take value: Resource): i32 fails E { value.Close(); fail E.Bad; } export func CopyTake[T](take value: i32, marker: T): i32 fails E { fail E.Bad; } export func CopyArray[T](take value: [i32; 1], marker: T): i32 fails E { fail E.Bad; } export func EmptyOwnedArray[T](take value: [Box[i32]; 0], marker: T): i32 fails E { fail E.Bad; } export func Read(value: i32): i32 fails E { if value == 0 { fail E.Bad; } if value == 1 { panic; } return value; } export func Divide(value: i32): i32 { return 42 / value; } export func AddReserved(change values: List[i32]) { values.AddReserved(42); } export func Map[T](value: T): i32 requires T: Marker { let wrapped = Wrapped { Value: T.Value(value) }; if wrapped.Value == 0 { return 0; } return wrapped.Value; } export func Guard[T](value: T, flag: i32): i32 fails E requires T: Marker { if flag == 0 { fail E.Bad; } if flag == 1 { panic; } return T.Value(value); } export func Forward[T](take value: Resource, ignored: T): i32 fails E { value.Close(); fail E.Bad; } export func Borrow(value: View[Cell]): View[Cell] [borrows(result, value), backed_by(result, value)] { return value; } export func BorrowFallible(value: View[Cell], flag: i32): View[Cell] [borrows(result, value), backed_by(result, value)] { if flag == 0 { panic; } return value; } export func Shared(value: View[Cell]): i32 { return value.Value; } export func Exclusive(value: MutView[Cell]): i32 { return value.Value; } export func Slice(value: Span[Cell]): i32 { if value.Count() == 1 { return 42; } return 0; } export func Mutable(value: MutableSpan[Cell]): i32 { if value.Count() == 1 { return 42; } return 0; } export interface Valued { type Item; func Value(self): i32; } conform Cell to Valued { type Item = i32; } export view struct TestView { Value: i32; } export struct State { Config: Cell; Counter: i32; export func Primitive(change self, take work: i32) { return; } } export func BumpState(change value: State) { value.Counter = value.Counter + 1; } export func BumpGeneric[T](change value: State, ignored: T) [access change value.Counter] { value.Counter = value.Counter + 1; } export func NoopState(change value: State) { return; } export interface StatePartition { func Separate(change value: State) [disjoint(value.Config, value.Counter)]; } export interface Iterator { relation ItemRelation = .Independent; func Next(change self): TestView [applies(Self.ItemRelation, result, self)]; } export struct Cursor { Current: TestView; func Next(change self): TestView [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] { return self.Current; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; }"

        let modelSource =
            modelSource
            + """
func MarkSnapshot(change value: i32): i32 { value = value + 1; return value; }
union ResourceChoice { Have(Resource), None, Other }
func ReadResource(take value: Resource): i32 { let result = value.Value; value.Close(); return result; }
export func PatternOwner[T](marker: T): i32 {
    return match ResourceChoice.Have(Resource { Value: 42 }) {
        .Have(value) => ReadResource(take value), .None => 0, .Other => 0,
    };
}
export func Negate32(value: i32): i32 { return -value; }
export func Negate64(value: i64): i64 { return -value; }
union BooleanMaybe { None, Some(i32) }
export func BooleanProof[T](ignored: T): i32
{
    let value = BooleanMaybe.Some(42);
    if value is .Some(item) and (item > 0 or item < -10) { return item; }
    return 0;
}
export func BooleanAnd(value: bool): bool { return value and panic; }
export func BooleanOr(value: bool): bool { return value or panic; }
func ReplaceSnapshot[T](change current: T, next: T): i32 requires T: Copy { current = next; return 1 + 1; }
func SelectSnapshot[T](first: T, ignored: i32): T requires T: Copy { return first; }
export func Earlier[T](initial: T, next: T): T requires T: Copy
{
    var current = initial;
    return SelectSnapshot(current, ReplaceSnapshot(change current, next));
}
export func Snapshot[T](ignored: T): i32
{
    var x = 41;
    let values = (x, MarkSnapshot(change x));
    if values.0 != 41 { return 1; }
    if values.1 != 42 { return 2; }
    return 42;
}
"""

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
                    | "buk.builtin/Box" -> { Size = 24; Alignment = 8 }
                    | "buk.builtin/List" -> { Size = 56; Alignment = 8 }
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

        let fixedArrayLayouts =
            preliminary.FixedArrays
            |> List.filter (fun array -> publicAbiTypes.Contains array.TypeKey)
            |> List.map (fun array ->
                array.TypeKey,
                if array.Length = KnownExtentContract(0UL) then
                    { Size = 0; Alignment = 8 }
                else
                    { Size = 4; Alignment = 4 })

        let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

        let target =
            Projection.targetOverlay
                host.Triple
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
                 @ applicationLayouts
                 @ fixedArrayLayouts)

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

        let forwardContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Forward")

        let copyTakeContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "CopyTake")

        let copyTakeCapsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = copyTakeContract.GenericCapsule)

        Assert.Empty(copyTakeCapsule.Definitions.Head.TakeFailureDispositions)

        match copyTakeContract.Shape with
        | FunctionDeclaration copyTake -> Assert.Empty copyTake.TakeFailureDispositions
        | _ -> failwith "expected fallible copy Take callable contract"

        let copyArrayContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "CopyArray")

        let emptyOwnedArrayContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "EmptyOwnedArray")

        for contract in [ copyArrayContract; emptyOwnedArrayContract ] do
            let capsule =
                input.Generics
                |> List.find (fun capsule -> Some capsule.Hash = contract.GenericCapsule)

            Assert.Empty(capsule.Definitions.Head.TakeFailureDispositions)

            match contract.Shape with
            | FunctionDeclaration function' -> Assert.Empty function'.TakeFailureDispositions
            | _ -> failwith "expected fallible fixed-array Take callable contract"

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

        let bumpContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "BumpState")

        let bumpGenericContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "BumpGeneric")

        let bumpGenericCapsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = bumpGenericContract.GenericCapsule)

        Assert.NotEmpty bumpGenericCapsule.Definitions.Head.Accesses

        let noopContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "NoopState")

        match noopContract.Shape with
        | FunctionDeclaration noop -> Assert.Empty noop.Accesses
        | _ -> failwith "expected projected NoopState function"

        let primitiveContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "Primitive")

        match bumpContract.Shape with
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
            Assert.True(addReserved.MayPanic)
            Assert.False(addReserved.MayTrap)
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

            let primitivePath = Path.Combine(root, "primitive.bki")

            let primitiveInput =
                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = primitiveContract.DeclarationKey then
                                match declaration.Shape with
                                | FunctionDeclaration function' ->
                                    { declaration with
                                        Shape =
                                            FunctionDeclaration
                                                { function' with
                                                    ConcurrencyPrimitive = Some StructuredChildStart
                                                    Accesses = [] } }
                                | _ -> failwith "expected Primitive function contract"
                            else
                                declaration) }

            Projection.emit ProjectionFixture.trust primitivePath primitiveInput
            |> ProjectionFixture.get
            |> ignore

            let primitiveDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    primitivePath
                |> ProjectionFixture.get

            match
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 22)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Borrow, Cell, Counter, Shared, State}; export func Main(): i32 { var state = State { Config: Cell { Value: 42 }, Counter: 0 }; let borrowed = Borrow(state.Config); var work = 0; state.Primitive(take work); return Shared(borrowed); }")
                    primitiveDependency
            with
            | Error(ConsumerDiagnostics [ diagnostic ]) ->
                // The source-free consumer presents the MIR borrow witness itself.
                Assert.Equal("SEM202", diagnostic.Id)
                Assert.Contains("while 'borrowed', which borrows from it, is still live", diagnostic.Message)
                // The witness names the borrowed place (WITNESS T3.2 over PLACES's field loan): the
                // loan is of state.Config, which the Change of `state` writes.
                Assert.StartsWith("'state.Config' is changed here", diagnostic.Message)
                Assert.True(diagnostic.Range.IsSome)
            | result -> failwithf "expected conservative primitive access rejection, got %A" result

            // DIAG-003 item 13: an imported place round-trips, so a consumer that borrows a Box
            // payload through published `Borrow` and then `Exclusive` gets the user diagnostics
            // of the same program built with its producer's source (it was the invariant
            // "MIR061 invalid imported boundary place"), with or without the fallible wrapper.
            for consumerSource in
                [ "module Main; import Model.Core.{Borrow, Cell, Exclusive}; func Run(in storage: Allocator): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = Box[Cell].Create(cell); let borrowed = Borrow(box.Get()); let changed = Exclusive(box.GetMut()); return borrowed.Value + changed; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }"
                  "module Main; import Model.Core.{Borrow, BorrowFallible, Cell, Exclusive}; func Run(in storage: Allocator): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = Box[Cell].Create(cell); let borrowed = Borrow(BorrowFallible(box.Get(), 1)); let changed = Exclusive(box.GetMut()); return borrowed.Value + changed; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }" ] do
                let sourceFree =
                    match
                        Service.compileSourceFreeConsumer
                            (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                            (SourceFileId.create 23)
                            (Encoding.UTF8.GetBytes consumerSource)
                            dependency
                    with
                    | Error(ConsumerDiagnostics diagnostics) -> diagnostics
                    | result -> failwithf "expected source-free user diagnostics, got %A" result

                let withSource =
                    let packageRoot = Helpers.tempNamedSourcePackage "parity" consumerSource
                    File.WriteAllText(Path.Combine(packageRoot, "src", "core.buk"), modelSource)

                    match Service.build (Path.Combine(packageRoot, "buk.toml")) (Path.Combine(packageRoot, "out")) with
                    | Error(Helpers.Diagnosed diagnostics) -> diagnostics
                    | result -> failwithf "expected with-source user diagnostics, got %A" result

                let shape (diagnostics: Diagnostic list) =
                    diagnostics |> List.map (fun value -> value.Id, value.Message, value.Range)

                Assert.NotEmpty sourceFree
                Assert.Equal<(string * string * TextRange option) list>(shape withSource, shape sourceFree)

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
                        "module Main; import Model.Core.{Pair}; export func Main(): i32 { let pair = Pair[i32,bool] { Left: 42, Right: true }; if pair.Right { return pair.Left; } return 0; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries pairConsumer.Artifact.Objects)

            let bumpConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 20)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{BumpState, Cell, Counter, State}; export func Main(): i32 { var state = State { Config: Cell { Value: 0 }, Counter: 0 }; BumpState(change state); return state.Counter; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries bumpConsumer.Artifact.Objects)

            let noopConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 21)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Borrow, Cell, Counter, NoopState, Shared, State}; export func Main(): i32 { var state = State { Config: Cell { Value: 42 }, Counter: 0 }; let borrowed = Borrow(state.Config); NoopState(change state); return Shared(borrowed); }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries noopConsumer.Artifact.Objects)

            let bumpGenericConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 23)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{BumpGeneric, Cell, Counter, State}; export func Main(): i32 { var state = State { Config: Cell { Value: 0 }, Counter: 0 }; BumpGeneric[i32](change state, 42); return state.Counter; }")
                    dependency
                |> ProjectionFixture.get

            let bumpHir = Hir.value bumpGenericConsumer.Hir

            let bumpGenericTemplate =
                bumpHir.FunctionTemplates
                |> List.find (fun template ->
                    template.Body.AccessSummary |> AccessSummary.accesses |> List.isEmpty |> not)

            let bumpGenericHeader: HirImportedFunction =
                bumpHir.ImportedFunctionTemplates
                |> List.find (_.FunctionId >> (=) bumpGenericTemplate.Body.FunctionId)

            let forgedHir =
                { bumpHir with
                    ImportedFunctionTemplates =
                        bumpHir.ImportedFunctionTemplates
                        |> List.map (fun function' ->
                            if function'.FunctionId = bumpGenericHeader.FunctionId then
                                { function' with
                                    AccessSummary = AccessSummary.independent }
                            else
                                function')
                    FunctionTemplates =
                        bumpHir.FunctionTemplates
                        |> List.map (fun (template: HirFunctionTemplate) ->
                            if template.Body.FunctionId = bumpGenericHeader.FunctionId then
                                { template with
                                    Body =
                                        { template.Body with
                                            AccessSummary = AccessSummary.independent } }
                            else
                                template) }

            match Hir.extendPrimitiveAuthority forgedHir with
            | Error problem -> Assert.StartsWith("HIR055", problem)
            | Ok _ -> failwith "imported generic access metadata re-minted HIR authority"

            let genericTemplateMir =
                Pipeline.lower (SemanticContext.builtins bumpGenericConsumer.Bound.Context) bumpGenericConsumer.Hir

            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun mir ->
                        { mir with
                            FunctionTemplates =
                                mir.FunctionTemplates
                                |> List.map (fun template ->
                                    if template.Function.FunctionId = bumpGenericHeader.FunctionId then
                                        { template with
                                            Function =
                                                { template.Function with
                                                    AccessSummary = AccessSummary.independent } }
                                    else
                                        template) })
                    genericTemplateMir
            with
            | Error "MIR063 boundary event effect authority mismatch" -> ()
            | result -> failwithf "expected forged imported generic metadata rejection, got %A" result

            let bumpId =
                bumpConsumer.ProjectionBound.ImportedFunctions
                |> List.find (_.Name >> (=) "BumpState")
                |> _.FunctionId

            let generic =
                Pipeline.lower (SemanticContext.builtins bumpConsumer.Bound.Context) bumpConsumer.Hir

            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun mir ->
                        { mir with
                            ImportedFunctions =
                                mir.ImportedFunctions
                                |> List.map (fun function' ->
                                    if function'.FunctionId = bumpId then
                                        { function' with
                                            AccessSummary =
                                                AccessSummary.create
                                                    [ { AccessKind = AccessChange
                                                        Target =
                                                          { Root = ParameterRoot 0
                                                            Path = [ "Missing" ] } } ] }
                                    else
                                        function') })
                    generic
            with
            | Error "MIR063 boundary event effect authority mismatch" -> ()
            | result -> failwithf "expected forged imported access path rejection, got %A" result

            let wrapperConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 11)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{GenericCell, Wrapper}; export func Main(): i32 { let wrapped = Wrapper[i32] { Inner: GenericCell[i32] { Value: 42 } }; return wrapped.Inner.Value; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries wrapperConsumer.Artifact.Objects)

            let unwrapConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 12)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{GenericCell, Unwrap, Wrapper}; export func Main(): i32 { let wrapped = Wrapper[i32] { Inner: GenericCell[i32] { Value: 42 } }; return Unwrap(wrapped); }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries unwrapConsumer.Artifact.Objects)

            let expectedResultConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 14)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Empty, GenericCell}; export func Main(): i32 { if false { let empty: GenericCell[i32] = Empty(); return empty.Value; } return 42; }")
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

            Assert.NotEmpty(NativeObjects.entries expectedResultConsumer.Artifact.Objects)

            let dispositionConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 13)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{DisposeThenFail, E, Resource}; func Probe(take value: Resource): i32 fails E { return try DisposeThenFail(take value); } export func Main(): i32 { return 42; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries dispositionConsumer.Artifact.Objects)

            let genericDispositionConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 23)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{E, Forward, Resource}; func Probe(take value: Resource): i32 fails E { return try Forward(take value, 0); } export func Main(): i32 { return 42; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries genericDispositionConsumer.Artifact.Objects)

            let copyTakeConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 25)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{CopyTake, E}; func Probe(): i32 fails E { return try CopyTake[i32](take 42, 0); } export func Main(): i32 { return 42; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries copyTakeConsumer.Artifact.Objects)

            for fileId, source in
                [ 26,
                  "module Main; import Model.Core.{CopyArray, E}; func Probe(): i32 fails E { let value: [i32; 1] = [42]; return try CopyArray[i32](take value, 0); } export func Main(): i32 { return 42; }"
                  27,
                  "module Main; import Model.Core.{E, EmptyOwnedArray}; func Probe(): i32 fails E { let value: [Box[i32]; 0] = []; return try EmptyOwnedArray[i32](take value, 0); } export func Main(): i32 { return 42; }" ] do
                let fixedArrayConsumer =
                    Service.compileSourceFreeConsumer
                        (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                        (SourceFileId.create fileId)
                        (Encoding.UTF8.GetBytes source)
                        dependency
                    |> ProjectionFixture.get

                Assert.NotEmpty(NativeObjects.entries fixedArrayConsumer.Artifact.Objects)

            let genericAccessConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 24)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{BumpGeneric, State}; func Probe(change value: State) { BumpGeneric(change value, 0); return; } export func Main(): i32 { return 42; }")
                    dependency
                |> ProjectionFixture.get

            let expectedGenericAccess =
                AccessSummary.create
                    [ { AccessKind = AccessChange
                        Target =
                          { Root = ParameterRoot 0
                            Path = [ "Counter" ] } } ]

            let accessApplication =
                genericAccessConsumer.Bound.FunctionApplications |> List.exactlyOne

            let importedAccessTemplate =
                genericAccessConsumer.Bound.ImportedFunctionTemplates
                |> List.find (fun function' -> function'.Name = "BumpGeneric")

            Assert.Equal(expectedGenericAccess, importedAccessTemplate.AccessSummary)

            let instantiatedAccess =
                (Pipeline.value genericAccessConsumer.Mir).Functions
                |> List.find (fun function' -> function'.FunctionId = accessApplication.FunctionId)

            Assert.Equal(expectedGenericAccess, instantiatedAccess.AccessSummary)
            Assert.NotEmpty(NativeObjects.entries genericAccessConsumer.Artifact.Objects)

            let consumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 2)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Cell, Cursor, Guard, Identity, Map, Read, TestView, Valued}; func Value[T](value: T): i32 requires T: Valued { return T.Value(value); } export func Main(): i32 { let cell = Cell { Value: Identity(41) }; var cursor = Cursor { Current: TestView { Value: 42 } }; let item = cursor.Next(); let read = Read(2) catch { .Bad => 0, }; let guarded = Guard(cell, 2) catch { .Bad => 0, }; return Map(cell) + guarded + item.Value + read - 85; }")
                    dependency
                |> ProjectionFixture.get

            Assert.Contains(
                (Hir.value consumer.Hir).Bodies,
                fun body -> body.FunctionId = (Hir.value consumer.Hir).MainFunctionId.Value
            )

            Assert.NotEmpty(NativeObjects.entries consumer.Artifact.Objects)

            let addressConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 4)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{AddReserved, Cell, Exclusive, Mutable, Shared, Slice}; func Run(in storage: Allocator): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = try Box[Cell].Create(cell); let shared = Shared(box.Get()); var exclusiveView = box.GetMut(); let exclusive = Exclusive(exclusiveView); var values = try List[Cell].Create(1); values.AddReserved(cell); let sliced = Slice(values.AsSpan()); var mutableSpan = values.AsMutableSpan(); let changed = Mutable(mutableSpan); return shared + exclusive + sliced + changed - 125; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries addressConsumer.Artifact.Objects)

            let nestedBorrowConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 5)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Borrow, Cell, Shared}; func Compose(input: View[Cell]): i32 { let borrowed = Borrow(Borrow(input)); return Shared(borrowed); } export func Main(): i32 { return 42; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries nestedBorrowConsumer.Artifact.Objects)

            let nestedInvokeConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 7)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Borrow, BorrowFallible, Cell, Shared}; func Compose(input: View[Cell]): i32 { let borrowed = Borrow(BorrowFallible(input, 1)); return Shared(borrowed); } export func Main(): i32 { return 42; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries nestedInvokeConsumer.Artifact.Objects)

            let cleanupConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 8)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Resource}; export func Main(): i32 { use resource = Resource { Value: 42 }; let result = resource.Value; return result; }")
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty(NativeObjects.entries cleanupConsumer.Artifact.Objects)

            match
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 6)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Borrow, Cell, Exclusive}; func Run(in storage: Allocator): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = try Box[Cell].Create(cell); let borrowed = Borrow(box.Get()); let changed = Exclusive(box.GetMut()); return borrowed.Value + changed; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }")
                    dependency
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM354")
            | result -> failwithf "expected imported loan conflict, got %A" result

            match
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 9)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Model.Core.{Borrow, BorrowFallible, Cell, Exclusive}; func Run(in storage: Allocator): i32 fails AllocError { let cell = Cell { Value: 41 }; var box = try Box[Cell].Create(cell); let borrowed = Borrow(BorrowFallible(box.Get(), 1)); let changed = Exclusive(box.GetMut()); return borrowed.Value + changed; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }")
                    dependency
            with
            // The nested fallible call is a computed final argument with its own point
            // (BORROW-PRECISION-CLOSEOUT-001, ruling 4): the conflict is located at the
            // exclusive borrow of `box` while `borrowed` is live (formerly SEM354).
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(
                    diagnostics,
                    fun diagnostic ->
                        diagnostic.Id = "SEM202"
                        && diagnostic.Message = "'box' is changed here while 'borrowed', which borrows from it, is still live"
                )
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

            let producerHir =
                Hir.lower { Module = producerBound; Main = None }
                |> Hir.verifyLibrary (SemanticContext.builtins producerContext)
                |> ProjectionFixture.get

            let producerSymbols package =
                Projection.projectModuleWithClosureAndSymbols
                    []
                    []
                    []
                    []
                    package
                    ProjectionFixture.cohort
                    (SemanticContext.builtins producerContext)
                    producerBound
                    producerHir
                    (Helpers.contracts (SemanticContext.builtins producerContext) producerHir)
                    []
                    None
                    None
                |> ProjectionFixture.get
                |> snd

            let producerMir =
                producerHir
                |> Pipeline.lower (SemanticContext.builtins producerContext)
                |> Pipeline.instantiate
                |> Result.bind Pipeline.specialize
                |> Result.bind Pipeline.primitive
                |> Result.bind Pipeline.codegenReady
                |> ProjectionFixture.get

            let producerLlvm =
                Abi.plan host producerMir
                |> Result.bind (
                    Backend.renderLibrary
                        Buk.Base.WorkerBudget.shared
                        1
                        System.Threading.CancellationToken.None
                        (producerSymbols ProjectionFixture.package)
                )
                |> ProjectionFixture.get

            let consumerLlvm =
                Abi.plan host consumer.Mir
                |> Result.bind (Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None)
                |> ProjectionFixture.get

            let identitySymbol = identityContract.CodeSymbol |> Option.get
            Assert.Contains($"@{identitySymbol}", producerLlvm)
            Assert.Contains($"@{identitySymbol}", consumerLlvm)

            let otherSymbols = producerSymbols (ProjectionFixture.key "other")

            let otherLlvm =
                Abi.plan host producerMir
                |> Result.bind (
                    Backend.renderLibrary
                        Buk.Base.WorkerBudget.shared
                        1
                        System.Threading.CancellationToken.None
                        otherSymbols
                )
                |> ProjectionFixture.get

            Assert.DoesNotContain($"@{identitySymbol}", otherLlvm)
            Assert.Contains("@buk_", otherLlvm)

            let producerArtifact =
                Abi.plan host producerMir
                |> Result.bind (
                    Backend.emitLibraryObjectWithAsyncAbiAnchors
                        Buk.Base.WorkerBudget.shared
                        1
                        None
                        System.Threading.CancellationToken.None
                        (producerSymbols ProjectionFixture.package)
                        target.AsyncAbiAnchors.Head
                        []
                )
                |> ProjectionFixture.get

            let producerObject = Path.Combine(root, "model.obj")

            let producerObjects = NativeObjects.write producerObject producerArtifact.Objects

            let linker =
                Helpers.executableOnPath (
                    if OperatingSystem.IsWindows() then
                        "lld-link.exe"
                    else
                        "clang"
                )

            let linkAndRun stem (objects: NativeObjectSet) expected =
                let objectPath = Path.Combine(root, stem + ".obj")
                let executablePath = Path.Combine(root, stem + ".exe")
                let objectPaths = NativeObjects.write objectPath objects

                let plan =
                    Buk.Compiler.Service.createLinkPlanMany host linker (objectPaths @ producerObjects) executablePath
                    |> Buk.Compiler.Service.verifyLinkPlan
                    |> ProjectionFixture.get
                    |> LinkPlan.value

                let start = ProcessStartInfo(plan.LinkerPath)
                plan.Arguments |> List.iter start.ArgumentList.Add
                let link = ChildProcess.run (BuildRequest.ofProcess ()) start
                Assert.True(link.ExitCode = 0, link.StandardOutput + link.StandardError)

                use run = Process.Start(ProcessStartInfo(executablePath, UseShellExecute = false))
                run.WaitForExit()
                Assert.Equal(expected, run.ExitCode)

            let linkFails stem (consumerObjects: NativeObjectSet) (providerObjects: NativeObjectSet) =
                let objectPath = Path.Combine(root, stem + ".obj")
                let providerPath = Path.Combine(root, stem + "-provider.obj")
                let executablePath = Path.Combine(root, stem + ".exe")
                let objectPaths = NativeObjects.write objectPath consumerObjects
                let providerPaths = NativeObjects.write providerPath providerObjects

                let plan =
                    Buk.Compiler.Service.createLinkPlanMany host linker (objectPaths @ providerPaths) executablePath
                    |> Buk.Compiler.Service.verifyLinkPlan
                    |> ProjectionFixture.get
                    |> LinkPlan.value

                let start = ProcessStartInfo(plan.LinkerPath)
                plan.Arguments |> List.iter start.ArgumentList.Add
                let link = ChildProcess.run (BuildRequest.ofProcess ()) start
                Assert.NotEqual(0, link.ExitCode)

            let staleAnchor = "__buk_async_abi_" + String.replicate 64 "f"
            let forgedNativeThreadAnchor = "__buk_native_thread_abi_" + String.replicate 64 "f"

            let staleConsumer =
                Abi.plan host consumer.Mir
                |> Result.bind (
                    Backend.emitObjectWithAsyncAbiAnchors
                        Buk.Base.WorkerBudget.shared
                        1
                        None
                        System.Threading.CancellationToken.None
                        [ staleAnchor ]
                )
                |> ProjectionFixture.get

            let staleProvider =
                Abi.plan host producerMir
                |> Result.bind (
                    Backend.emitLibraryObjectWithAsyncAbiAnchors
                        Buk.Base.WorkerBudget.shared
                        1
                        None
                        System.Threading.CancellationToken.None
                        (producerSymbols ProjectionFixture.package)
                        staleAnchor
                        []
                )
                |> ProjectionFixture.get

            linkFails "stale-projection-new-object" staleConsumer.Objects producerArtifact.Objects
            linkFails "new-projection-stale-object" consumer.Artifact.Objects staleProvider.Objects

            let forgedNativeThreadConsumer =
                Abi.plan host consumer.Mir
                |> Result.bind (
                    Backend.emitObjectWithAsyncAbiAnchors
                        Buk.Base.WorkerBudget.shared
                        1
                        None
                        System.Threading.CancellationToken.None
                        [ forgedNativeThreadAnchor ]
                )
                |> ProjectionFixture.get

            linkFails "forged-native-thread-abi" forgedNativeThreadConsumer.Objects producerArtifact.Objects

            linkAndRun "consumer" consumer.Artifact.Objects 41
            linkAndRun "address" addressConsumer.Artifact.Objects 41
            linkAndRun "cleanup" cleanupConsumer.Artifact.Objects 42

            let linkedRead fileNumber stem argument expected =
                let compiled =
                    Service.compileSourceFreeConsumer
                        host
                        (SourceFileId.create fileNumber)
                        (Encoding.UTF8.GetBytes
                            $"module Main; import Model.Core.{{Read}}; export func Main(): i32 {{ return Read({argument}) catch {{ .Bad => 42, }}; }}")
                        dependency
                    |> ProjectionFixture.get

                linkAndRun stem compiled.Artifact.Objects expected

            linkedRead 4 "failure" 0 42
            linkedRead 5 "panic" 1 101

            for stem, source, expected in
                [ "pattern-owner",
                  "module Main; import Model.Core.{PatternOwner}; export func Main(): i32 { if PatternOwner(true) != 42 { return 0; } return PatternOwner(1); }",
                  42
                  "boolean-short-circuit",
                  "module Main; import Model.Core.{BooleanAnd, BooleanOr, BooleanProof}; export func Main(): i32 { if BooleanAnd(false) { return 1; } if not BooleanOr(true) { return 2; } return BooleanProof(1); }",
                  42
                  "boolean-and-panic",
                  "module Main; import Model.Core.{BooleanAnd}; export func Main(): i32 { let ignored = BooleanAnd(true); return 0; }",
                  101
                  "boolean-or-panic",
                  "module Main; import Model.Core.{BooleanOr}; export func Main(): i32 { let ignored = BooleanOr(false); return 0; }",
                  101
                  "negation",
                  "module Main; import Model.Core.{Negate32, Negate64}; export func Main(): i32 { let wide: i64 = -42; if Negate64(wide) != 42 { return 1; } return Negate32(-42); }",
                  42
                  "negation-minimum32",
                  "module Main; import Model.Core.{Negate32}; export func Main(): i32 { return Negate32(-2147483648); }",
                  101
                  "negation-minimum64",
                  "module Main; import Model.Core.{Negate64}; export func Main(): i32 { let minimum: i64 = -9223372036854775808; let ignored = Negate64(minimum); return 0; }",
                  101
                  "snapshots",
                  "module Main; import Model.Core.{Earlier, Snapshot}; export func Main(): i32 { if Earlier(41, 42) != 41 { return 1; } if Earlier(false, true) { return 2; } if Snapshot(1) != 42 { return 3; } return Snapshot(true); }",
                  42
                  "reservation-panic",
                  "module Main; import Model.Core.{AddReserved}; func Run(in storage: Allocator): i32 fails AllocError { var values = try List[i32].Create(0); AddReserved(change values); return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }",
                  101 ] do
                let compiled =
                    Service.compileSourceFreeConsumer
                        host
                        (SourceFileId.create 31)
                        (Encoding.UTF8.GetBytes source)
                        dependency
                    |> ProjectionFixture.get

                linkAndRun stem compiled.Artifact.Objects expected

            Assert.False(File.Exists sourcePath)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "HIR")>]
    member _.``negated is flags survive source-free projection``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let producerSource =
            "module Model.Core; @move_only export struct Token { Value: i32; } export union Maybe { None, Some(Token) } export func Probe[T](value: Maybe, marker: T): bool { return value is not .Some(_); } export func ProbeTake[T](marker: T): bool { let value = Maybe.Some(Token { Value: 42 }); if value is not .Some(take item) { return false; } return item.Value == 42; }"

        let bound =
            Helpers.parse producerSource
            |> Binding.bindModule context
            |> ProjectionFixture.get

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

        let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get
        let token = preliminary.Declarations |> List.find (_.Name >> (=) "Token")
        let maybe = preliminary.Declarations |> List.find (_.Name >> (=) "Maybe")

        let input =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound
                [ Projection.targetOverlay
                      host.Triple
                      64
                      [ token.DeclarationKey, { Size = 4; Alignment = 4 }
                        maybe.DeclarationKey, { Size = 8; Alignment = 4 } ] ]
                None
                None
            |> ProjectionFixture.get

        let probe = input.Declarations |> List.find (_.Name >> (=) "Probe")
        let probeTake = input.Declarations |> List.find (_.Name >> (=) "ProbeTake")
        let capsule = input.Generics |> List.find (_.Hash >> (=) probe.GenericCapsule.Value)

        let takeCapsule =
            input.Generics |> List.find (_.Hash >> (=) probeTake.GenericCapsule.Value)

        let rec nodes node =
            node :: (node.Children |> List.collect nodes)

        let isNode =
            capsule.Definitions
            |> List.collect (_.Body >> List.collect nodes)
            |> List.find (_.Kind >> (=) "is")

        Assert.Equal<bool list>([ true ], isNode.Flags)

        let bindingNode =
            takeCapsule.Definitions
            |> List.collect (_.Body >> List.collect nodes)
            |> List.find (_.Kind >> (=) "pattern.binding")

        Assert.Equal<bool list>([ true ], bindingNode.Flags)

        let root =
            Path.Combine(Path.GetTempPath(), "buk-negated-is-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let path = Path.Combine(root, "model.bki")
        let producerPath = Path.Combine(root, "model.buk")
        File.WriteAllText(producerPath, producerSource)

        let runtimeRoot =
            Helpers.tempKernelSourcePackage "module Main; export func Main(): i32 { return 0; }"

        try
            let forgeFlags kind =
                let mutable changed = false

                let rec rewrite (node: GenericHirNode) =
                    let node =
                        if not changed && node.Kind = kind then
                            changed <- true
                            { node with Flags = [ true; false ] }
                        else
                            node

                    { node with
                        Children = node.Children |> List.map rewrite }

                let forgedCapsule =
                    { takeCapsule with
                        Definitions =
                            takeCapsule.Definitions
                            |> List.map (fun definition ->
                                { definition with
                                    Body = definition.Body |> List.map rewrite }) }

                Assert.True(changed, $"projection fixture did not contain {kind}")

                { forgedCapsule with
                    Hash = ProjectionCodec.encodeGeneric forgedCapsule |> ContentHash.ofBytes }

            let forgeInput kind =
                let forgedCapsule = forgeFlags kind
                let oldHash = takeCapsule.Hash

                { input with
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some oldHash then
                                { declaration with
                                    GenericCapsule = Some forgedCapsule.Hash }
                            else
                                declaration)
                    Generics =
                        input.Generics
                        |> List.map (fun capsule -> if capsule.Hash = oldHash then forgedCapsule else capsule) }

            for kind in [ "is"; "pattern.binding" ] do
                let forgedPath = Path.Combine(root, $"forged-{kind.Replace('.', '-')}.bki")

                try
                    Projection.emit ProjectionFixture.trust forgedPath (forgeInput kind)
                    |> ProjectionFixture.get
                    |> ignore

                    let forgedDependency =
                        Service.loadSourceFreeDependency
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                            forgedPath
                        |> ProjectionFixture.get

                    match
                        Service.compileSourceFreeConsumer
                            host
                            (SourceFileId.create 906)
                            (Encoding.UTF8.GetBytes
                                "module Main; import Model.Core.{ProbeTake}; export func Main(): i32 { return ProbeTake[i32](0); }")
                            forgedDependency
                    with
                    | Error(ConsumerVerification message) -> Assert.Contains("BKI229", message)
                    | _ -> failwithf "forged {kind} projection was not rejected"
                finally
                    if File.Exists forgedPath then
                        File.Delete forgedPath

            Projection.emit ProjectionFixture.trust path input
            |> ProjectionFixture.get
            |> ignore

            File.Delete producerPath
            Assert.False(File.Exists producerPath)

            let dependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> ProjectionFixture.get

            let importedCompilation =
                Service.compileSourceFree [ probe.DeclarationKey; probeTake.DeclarationKey ] dependency
                |> ProjectionFixture.get

            let imported =
                importedCompilation.Generics |> List.find (_.Hash >> (=) capsule.Hash)

            let importedTake =
                importedCompilation.Generics |> List.find (_.Hash >> (=) takeCapsule.Hash)

            let importedIsNode =
                imported.Definitions
                |> List.collect (_.Body >> List.collect nodes)
                |> List.find (_.Kind >> (=) "is")

            Assert.Equal<bool list>([ true ], importedIsNode.Flags)

            let importedBindingNode =
                importedTake
                |> _.Definitions
                |> List.collect (_.Body >> List.collect nodes)
                |> List.find (_.Kind >> (=) "pattern.binding")

            Assert.Equal<bool list>([ true ], importedBindingNode.Flags)

            Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 905)
                (Encoding.UTF8.GetBytes
                    "module Main; import Model.Core.{Maybe, Probe, ProbeTake, Token}; export func Main(): i32 { if Probe[i32](Maybe.None, 0) and not Probe[i32](Maybe.Some(Token { Value: 42 }), 0) and ProbeTake[i32](0) { return 42; } return 0; }")
                dependency
            |> ProjectionFixture.get
            |> fun compiled ->
                let runtimeArtifact =
                    Service.build (Path.Combine(runtimeRoot, "buk.toml")) (Path.Combine(runtimeRoot, "out"))
                    |> ProjectionFixture.get

                let anchorObject = Path.Combine(root, "anchor.obj")

                // The anchor provider is a distinct unit: re-emitting the
                // consumer unit as a library would define every consumer
                // symbol a second time under external cross-partition linkage.
                // A minimal unrelated library unit provides only the anchor
                // (in its support partition) plus its own unrelated function.
                let anchorContext = SemanticContext.create ()

                let anchorBound =
                    Text.admit
                        (SourceFileId.create 907)
                        (Encoding.UTF8.GetBytes "module Anchor.Core; export func AnchorValue(): i32 { return 0; }")
                    |> ProjectionFixture.get
                    |> Parser.parse
                    |> Binding.bindModule anchorContext
                    |> ProjectionFixture.get

                let anchorHir =
                    Hir.lower { Module = anchorBound; Main = None }
                    |> Hir.verifyLibrary (SemanticContext.builtins anchorContext)
                    |> ProjectionFixture.get

                let anchorMir =
                    anchorHir
                    |> Pipeline.lower (SemanticContext.builtins anchorContext)
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> ProjectionFixture.get

                let anchorArtifact =
                    Abi.plan host anchorMir
                    |> Result.bind (
                        Backend.emitLibraryObjectWithAsyncAbiAnchors
                            Buk.Base.WorkerBudget.shared
                            1
                            None
                            System.Threading.CancellationToken.None
                            Map.empty
                            input.Targets.Head.AsyncAbiAnchors.Head
                            []
                    )
                    |> ProjectionFixture.get

                let anchorObjects = NativeObjects.write anchorObject anchorArtifact.Objects

                let executable =
                    let consumerObject = Path.Combine(root, "consumer.obj")
                    let executable = Path.Combine(root, "source-free-run.exe")

                    let consumerObjects = NativeObjects.write consumerObject compiled.Artifact.Objects

                    let dependencyObjects =
                        Directory.GetFiles(Path.GetDirectoryName runtimeArtifact.ObjectPaths.Head, "*.obj")
                        |> Array.filter (fun path ->
                            runtimeArtifact.ObjectPaths
                            |> List.forall (fun root -> Path.GetFullPath path <> Path.GetFullPath root))
                        |> Array.toList

                    Assert.NotEmpty dependencyObjects

                    let plan =
                        Service.createLinkPlanMany
                            host
                            (Helpers.nativeLinker ())
                            (consumerObjects @ dependencyObjects @ (anchorObjects @ []))
                            executable
                        |> Service.verifyLinkPlan
                        |> ProjectionFixture.get
                        |> LinkPlan.value

                    let linkStart = ProcessStartInfo(plan.LinkerPath)
                    plan.Arguments |> List.iter linkStart.ArgumentList.Add
                    let link = ChildProcess.run (BuildRequest.ofProcess ()) linkStart
                    Assert.True(link.ExitCode = 0, link.StandardOutput + link.StandardError)
                    executable

                Assert.Equal(42, Helpers.run executable)
        finally
            Directory.Delete(root, true)
            Directory.Delete(runtimeRoot, true)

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
                [ "conformance-index"
                  "conformances"
                  "declarations"
                  "fixed-arrays"
                  "manifest"
                  "modules"
                  $"native/{ContentHash.value ProjectionFixture.native.Hash}"
                  "opaque-representations"
                  $"relations/{ContentHash.value ProjectionFixture.relation.Hash}"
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
                [ "conformance-index"
                  "conformances"
                  "declarations"
                  "fixed-arrays"
                  "manifest"
                  "modules"
                  $"native/{ContentHash.value ProjectionFixture.native.Hash}"
                  "opaque-representations"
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

            let fingerprint (value: SourceFreeCompilation) = value.PublicContract

            executor.Evaluate(queryKey, Threading.CancellationToken.None, compute, fingerprint)
            |> ProjectionFixture.get
            |> ignore

            executor.Invalidate queryKey

            executor.Evaluate(queryKey, Threading.CancellationToken.None, compute, fingerprint)
            |> ProjectionFixture.get
            |> ignore

            Assert.Equal(Cutoff, executor.Record(queryKey).Value.Disposition))

    [<Fact; Trait("Category", "Projection")>]
    member _.``native fixed-array contracts round-trip and rehydrate source-free``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-projection-array-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let arrayKey =
                Projection.fixedArrayKey (ProjectionFixture.key "buk.builtin/u8") (KnownExtentContract 32UL)

            let array =
                { TypeKey = arrayKey
                  ElementTypeKey = ProjectionFixture.key "buk.builtin/u8"
                  Length = KnownExtentContract(32UL) }

            Assert.Equal(Some 0UL, Projection.tryParseFixedArrayLength "0")
            Assert.Equal(Some UInt64.MaxValue, Projection.tryParseFixedArrayLength "18446744073709551615")

            for hostile in [ ""; "01"; "-1"; "+1"; " 1"; "18446744073709551616" ] do
                Assert.Equal(None, Projection.tryParseFixedArrayLength hostile)

            let input = ProjectionFixture.input ()

            let digest = ProjectionFixture.key "model/core/type/digest"

            let declarations =
                input.Declarations
                @ [ { DeclarationKey = digest
                      ConstantParameters = []
                      ConstructorParameters = []
                      ModuleKey = ProjectionFixture.moduleKey
                      Name = "Digest"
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
                              Fields = [ { Name = "Bytes"; TypeKey = arrayKey } ]
                              Cases = []
                              IntegerRepresentation = None }
                      Relations = []
                      GenericCapsule = None
                      CodeSymbol = None } ]

            let host = Buk.Project.Target.admittedHost () |> ProjectionFixture.get

            let target =
                Projection.targetOverlay
                    host.Triple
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
            Assert.Contains("Bytes: [u8; 32]", hover)
            Assert.DoesNotContain("buk.structural/native-array/", hover)

            let definition =
                Service.dependencyDefinition digest None dependency |> ProjectionFixture.get

            Assert.Contains("Bytes: [u8; 32]", definition)

            Service.compileSourceFreeConsumer
                host
                (SourceFileId.create 901)
                (Encoding.UTF8.GetBytes "module Main; import core.{Digest}; export func Main(): i32 { return 42; }")
                dependency
            |> ProjectionFixture.get
            |> ignore

            let changedArray =
                { array with
                    TypeKey = Projection.fixedArrayKey array.ElementTypeKey (KnownExtentContract 31UL)
                    Length = KnownExtentContract(31UL) }

            let changedTarget =
                Projection.targetOverlay
                    host.Triple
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
                              TypeKey = ProjectionFixture.key "model/core/forged-array" } ] }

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
                    host.Triple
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

            let parameterKey = ProjectionFixture.key "model/core/T"

            let symbolicArrayKey =
                Projection.fixedArrayKey parameterKey (KnownExtentContract 4UL)

            let packetKey = ProjectionFixture.key "model/core/type/packet"

            // A parameter may reserve a canonical structural key before any array
            // row exists. Reuse must remain visible to HIR's duplicate-ID check.
            let reservedArrayKey =
                Projection.fixedArrayKey (ProjectionFixture.key "buk.builtin/u8") (KnownExtentContract 4UL)

            let packetU8Key =
                Projection.typeApplicationKey
                    packetKey
                    [ ProjectionFixture.key "buk.builtin/u8"
                      ProjectionFixture.key "buk.builtin/u8" ]

            let packet =
                { DeclarationKey = packetKey
                  ConstantParameters = []
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Packet"
                  Shape =
                    TypeDeclaration
                        { Kind = StructContract
                          GenericParameters =
                            [ "T", parameterKey
                              "Reserved", ProjectionFixture.key "model/core/type/packet/Reserved" ]
                          Constraints = []
                          Representation = None
                          Sealed = false
                          InlineOpaque = false
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          NoSendRoot = false
                          NoSuspendRoot = false
                          Fields =
                            [ { Name = "Items"
                                TypeKey = symbolicArrayKey } ]
                          Cases = []
                          IntegerRepresentation = None }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let packetUseKey = ProjectionFixture.key "model/core/type/packet-use"

            let packetUse =
                { packet with
                    DeclarationKey = packetUseKey
                    Name = "PacketUse"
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
                              Fields =
                                [ { Name = "Value"
                                    TypeKey = packetU8Key } ]
                              Cases = []
                              IntegerRepresentation = None } }

            let symbolicTarget =
                Projection.targetOverlay
                    host.Triple
                    64
                    ([ ProjectionFixture.cell, { Size = 4; Alignment = 4 }
                       packetKey, { Size = 0; Alignment = 1 }
                       packetUseKey, { Size = 4; Alignment = 1 }
                       packetU8Key, { Size = 4; Alignment = 1 } ]
                     |> List.sortBy fst)

            let symbolicPath = Path.Combine(root, "array-symbolic.bki")

            let symbolicInput =
                { ProjectionFixture.input () with
                    Declarations = (ProjectionFixture.input ()).Declarations @ [ packet; packetUse ]
                    TypeApplications =
                        [ { TypeKey = packetU8Key
                            TemplateKey = packetKey
                            ArgumentKeys =
                              [ ProjectionFixture.key "buk.builtin/u8"
                                ProjectionFixture.key "buk.builtin/u8" ]
                            HoleIndexes = [] } ]
                    FixedArrays =
                        [ { TypeKey = symbolicArrayKey
                            ElementTypeKey = parameterKey
                            Length = KnownExtentContract(4UL) } ]
                    Targets = [ symbolicTarget ] }

            Projection.emit ProjectionFixture.trust symbolicPath symbolicInput
            |> ProjectionFixture.get
            |> ignore

            let symbolicDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    symbolicPath
                |> ProjectionFixture.get

            let symbolicConsumer =
                Service.compileSourceFreeConsumer
                    host
                    (SourceFileId.create 903)
                    (Encoding.UTF8.GetBytes
                        "module Main; import core.{Packet, PacketUse}; export func Main(): i32 { return 42; }")
                    symbolicDependency
                |> ProjectionFixture.get

            let realizedArray =
                symbolicConsumer.Bound.FixedArrays
                |> List.find (fun array ->
                    array.ElementTypeId = (SemanticContext.builtins symbolicConsumer.Bound.Context).U8
                    && array.Length = KnownExtent 4UL)

            Assert.Equal(KnownExtent 4UL, realizedArray.Length)

            let reservedPath = Path.Combine(root, "array-reserved.bki")

            let reservedInput =
                { symbolicInput with
                    Declarations =
                        symbolicInput.Declarations
                        |> List.map (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration shape when declaration.DeclarationKey = packetKey ->
                                { declaration with
                                    Shape =
                                        TypeDeclaration
                                            { shape with
                                                GenericParameters = [ "T", parameterKey; "Reserved", reservedArrayKey ] } }
                            | _ -> declaration) }

            Projection.emit ProjectionFixture.trust reservedPath reservedInput
            |> ProjectionFixture.get
            |> ignore

            let reservedDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    reservedPath
                |> ProjectionFixture.get

            match
                Service.compileSourceFreeConsumer
                    host
                    (SourceFileId.create 904)
                    (Encoding.UTF8.GetBytes
                        "module Main; import core.{Packet, PacketUse}; export func Main(): i32 { return 42; }")
                    reservedDependency
            with
            | Error(ConsumerVerification message) -> Assert.Equal("HIR011 duplicate type identity", message)
            | other -> failwithf "expected reserved structural identity rejection, got %A" other

            let zeroArrayKey =
                Projection.fixedArrayKey
                    (ProjectionFixture.key "buk.builtin/Unit")
                    (KnownExtentContract UInt64.MaxValue)

            let zeroKey = ProjectionFixture.key "model/core/type/zero"

            let zero =
                { DeclarationKey = zeroKey
                  ConstantParameters = []
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Zero"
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
                          Fields =
                            [ { Name = "Items"
                                TypeKey = zeroArrayKey } ]
                          Cases = []
                          IntegerRepresentation = None }
                  Relations = []
                  GenericCapsule = None
                  CodeSymbol = None }

            let zeroTarget =
                Projection.targetOverlay
                    host.Triple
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
                            Length = KnownExtentContract(UInt64.MaxValue) } ]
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

            match
                Service.compileSourceFreeConsumer
                    host
                    (SourceFileId.create 902)
                    (Encoding.UTF8.GetBytes "module Main; import core.{Zero}; export func Main(): i32 { return 42; }")
                    zeroDependency
            with
            | Error(ConsumerVerification message) -> Assert.Contains("ABI011", message)
            | other -> failwithf "expected bounded logical-layout rejection, got %A" other

            let recursiveKey = ProjectionFixture.key "model/core/type/recursive"

            let recursiveArrayKey =
                Projection.fixedArrayKey recursiveKey (KnownExtentContract 0UL)

            let recursive =
                { DeclarationKey = recursiveKey
                  ConstantParameters = []
                  ConstructorParameters = []
                  ModuleKey = ProjectionFixture.moduleKey
                  Name = "Recursive"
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
                          Fields =
                            [ { Name = "Items"
                                TypeKey = recursiveArrayKey } ]
                          Cases = []
                          IntegerRepresentation = None }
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
                            Length = KnownExtentContract(0UL) } ]
                    Targets =
                        [ Projection.targetOverlay
                              host.Triple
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
                (Encoding.UTF8.GetBytes "module Main; import core.{Recursive}; export func Main(): i32 { return 42; }")
            |> function
                | Error(ConsumerVerification message) -> Assert.Contains("HIR012", message)
                | result -> failwithf "expected zero-length recursive array rejection, got %A" result
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``generic opaque representation Take survives source-free publication``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-opaque-take-source-free-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let tool = Path.Combine(root, "tool")

        try
            for directory in [ library; tool ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "src", "opaque.buk"),
                "module Opaque.Api; export opaque Hidden[T] { Payload: T; export func Into(take self): T { return self.Payload; } } export func Wrap[T](take value: T): Hidden[T] { return Hidden[T] { Payload: value }; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"opaque-api\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            let consumer =
                "module Main; import Opaque.Api.{Hidden, Wrap}; export func Main(): i32 { let value: Hidden[i32] = Wrap[i32](42); return value.Into(); }"

            File.WriteAllText(Path.Combine(tool, "src", "main.buk"), consumer)

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"opaque-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nopaque = { path = \"../library\" }\n"
            )

            let output = Path.Combine(root, "out")

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) output |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            let published =
                [ ProjectionFixture.key "opaque-api", Path.Combine(output, "opaque-api.bki"), true ]

            File.Delete(Path.Combine(library, "src", "opaque.buk"))

            let sourceFree =
                Service.compilePublishedSourceFree
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 918)
                    (Encoding.UTF8.GetBytes consumer)
                    published
                |> ProjectionFixture.get

            let template =
                sourceFree.Bound.ImportedFunctionTemplates
                |> List.find (fun function' -> function'.Name = "Into")

            let templateAccess =
                template.OpaqueAccess
                |> Option.defaultWith (fun () -> failwith "expected published generic AccessTake row")

            Assert.Contains(templateAccess.Operations, fun (_, _, _, operation) -> operation = AccessTake)

            let application =
                sourceFree.Bound.FunctionApplications
                |> List.find (fun application -> application.TemplateFunctionId = template.FunctionId)

            let mir = MirAdmission.value sourceFree.Mir

            let instantiatedAccess =
                Map.tryFind application.FunctionId mir.OpaqueAccessRows
                |> Option.defaultWith (fun () -> failwith "expected instantiated AccessTake row")

            Assert.Contains(instantiatedAccess.Operations, fun (_, _, _, operation) -> operation = AccessTake)

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    sourceFree.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run executable)
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)
