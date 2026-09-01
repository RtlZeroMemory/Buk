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

    let cohort = "buk-0.1|projection-7|generic-ir-4|relation-1"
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
                GenerativeParameter = None
                Constraints = []
                Parameters = []
                ResultType = key "buk.builtin/i32"
                FailureType = None
                IsCleanup = false
                UnsafeCallerObligation = false
                CompilerPrimitive = None
                ConcurrencyPrimitive = None
                RuntimeLinkRole = None
                Pure = false
                NoAlloc = false
                NonBlocking = false
                Effects =
                  { Domains = []
                    Blocking = BlockingUnknown }
                MayPanic = false
                MayTrap = false
                ActualExecution = DirectContract
                Execution = DirectContract
                Relations = []
                LockOrder = LockOrderSummary.empty
                TakeFailureDispositions = []
                Body = genericCallReturn privateMap }
              { DefinitionKey = privateMap
                GenericParameters = []
                GenerativeParameter = None
                Constraints = []
                Parameters = []
                ResultType = key "buk.builtin/i32"
                FailureType = None
                IsCleanup = false
                UnsafeCallerObligation = false
                CompilerPrimitive = None
                ConcurrencyPrimitive = None
                RuntimeLinkRole = None
                Pure = false
                NoAlloc = false
                NonBlocking = false
                Effects =
                  { Domains = []
                    Blocking = BlockingUnknown }
                MayPanic = false
                MayTrap = false
                ActualExecution = DirectContract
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
                    DefaultNoop = false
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
                          Effects =
                            { Domains = []
                              Blocking = BlockingUnknown }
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
                    GenerativeParameter = None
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
                    Effects =
                      { Domains = []
                        Blocking = BlockingUnknown }
                    MayPanic = false
                    MayTrap = false
                    ActualExecution = DirectContract
                    Execution = DirectContract
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    CompilerPrimitive = None
                    ConcurrencyPrimitive = None
                    RuntimeLinkRole = None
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
                    GenerativeParameter = None
                    Constraints = []
                    IsCleanup = false
                    HasReceiver = false
                    Parameters = []
                    ResultType = key "buk.builtin/i32"
                    FailureType = None
                    Pure = false
                    NoAlloc = false
                    NonBlocking = false
                    Effects =
                      { Domains = []
                        Blocking = BlockingUnknown }
                    MayPanic = false
                    MayTrap = false
                    ActualExecution = DirectContract
                    Execution = DirectContract
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    CompilerPrimitive = None
                    ConcurrencyPrimitive = None
                    RuntimeLinkRole = None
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
    [<Fact; Trait("Category", "Projection")>]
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

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``callable stable identity includes finite effects and noalloc``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Callables; export func Broad(func action(): i32): i32 { return 0; } export func Tight(func action(): i32 [noalloc]): i32 { return 0; } export func Effectful(func action(): i32 [uses(Thread), Blocking]): i32 { return 0; } export func Foreign(extern(\"c\") unsafe func(i32): i32 action): i32 { return 0; }")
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

        let parameterType name =
            projected.Declarations
            |> List.find (fun declaration -> declaration.Name = name)
            |> _.Shape
            |> function
                | FunctionDeclaration function' -> function'.Parameters.Head.TypeKey
                | _ -> failwith "expected function declaration"

        let broad = parameterType "Broad"
        let tight = parameterType "Tight"
        let effectful = parameterType "Effectful"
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
                | TypeDeclaration { Kind = CallableTypeContract(_, _, _, _, _, _, _, _, _, _, _, _, _, effects) } ->
                    effects
                | _ -> failwith "expected effectful callable"

        Assert.Equal<EffectDomain list>([ EffectDomain.Thread ], effectfulContract.Domains)
        Assert.Equal(BlockingPolicy.Blocking, effectfulContract.Blocking)

        let roundTripPath =
            Path.Combine(Path.GetTempPath(), $"buk-callable-effects-{Guid.NewGuid():N}.bki")

        try
            Projection.emit ProjectionFixture.trust roundTripPath projected
            |> ProjectionFixture.get
            |> ignore

            Service.loadSourceFreeDependency
                ProjectionFixture.verifier
                ProjectionFixture.package
                ProjectionFixture.cohort
                roundTripPath
            |> ProjectionFixture.get
            |> ignore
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
                        | CallableTypeContract(unsafeCallerObligation,
                                               scoped,
                                               escaping,
                                               noAlloc,
                                               nonBlocking,
                                               noPanic,
                                               noTrap,
                                               invocation,
                                               modes,
                                               parameters,
                                               result,
                                               failure,
                                               execution,
                                               effects) ->
                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            Kind =
                                                CallableTypeContract(
                                                    unsafeCallerObligation,
                                                    scoped,
                                                    escaping,
                                                    noAlloc,
                                                    not nonBlocking,
                                                    noPanic,
                                                    noTrap,
                                                    invocation,
                                                    modes,
                                                    parameters,
                                                    result,
                                                    failure,
                                                    execution,
                                                    effects
                                                ) } }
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
                    | TypeDeclaration({ Kind = CallableTypeContract(unsafe',
                                                                    scoped,
                                                                    escaping,
                                                                    noAlloc,
                                                                    nonBlocking,
                                                                    noPanic,
                                                                    noTrap,
                                                                    invocation,
                                                                    modes,
                                                                    parameters,
                                                                    result,
                                                                    failure,
                                                                    execution,
                                                                    effects) } as type') ->
                        { declaration with
                            Shape =
                                TypeDeclaration
                                    { type' with
                                        Kind =
                                            CallableTypeContract(
                                                unsafe',
                                                scoped,
                                                escaping,
                                                noAlloc,
                                                nonBlocking,
                                                noPanic,
                                                noTrap,
                                                invocation,
                                                modes,
                                                parameters,
                                                result,
                                                failure,
                                                execution,
                                                { effects with
                                                    Domains = [ EffectDomain.Thread; EffectDomain.Thread ] }
                                            ) } }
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

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``authenticated primitive contracts round-trip and generic mismatches fail closed``() =
        let input = ProjectionFixture.input ()

        let nextContract =
            input.Declarations
            |> List.find (_.DeclarationKey >> (=) ProjectionFixture.next)
            |> _.Shape
            |> function
                | FunctionDeclaration contract -> contract
                | _ -> failwith "expected callable contract"

        let parkKey = ProjectionFixture.key "model.core/park"
        let acquireKey = ProjectionFixture.key "model.core/cell/member/Acquire"

        let park =
            { DeclarationKey = parkKey
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "Park"
              Shape =
                FunctionDeclaration
                    { nextContract with
                        HasReceiver = false
                        Parameters =
                            [ { Name = "value"
                                Role = Ordinary
                                Mode = Look
                                TypeKey = ProjectionFixture.key "buk.builtin/i32" } ]
                        ResultType = ProjectionFixture.key "buk.builtin/i32"
                        FailureType = None
                        Pure = true
                        NoAlloc = true
                        NonBlocking = true
                        Effects = { Domains = []; Blocking = NonBlocking }
                        MayPanic = false
                        MayTrap = false
                        ActualExecution = SuspendingContract
                        Execution = SuspendingContract
                        CompilerPrimitive = Some SuspendExecution
                        ConcurrencyPrimitive = None }
              Relations = []
              GenericCapsule = None
              CodeSymbol = Some(Projection.codeSymbol parkKey) }

        let lockKey = ProjectionFixture.key "model.core/cell/member/GenericLock"

        let acquire =
            { DeclarationKey = acquireKey
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "Acquire"
              Shape =
                FunctionDeclaration
                    { nextContract with
                        CompilerPrimitive = None
                        ConcurrencyPrimitive = Some MutexAcquire }
              Relations = []
              GenericCapsule = None
              CodeSymbol = Some(Projection.codeSymbol acquireKey) }

        let lockDefinition primitive =
            { DefinitionKey = lockKey
              GenericParameters = []
              GenerativeParameter = None
              Constraints = []
              Parameters = nextContract.Parameters
              ResultType = nextContract.ResultType
              FailureType = None
              IsCleanup = false
              UnsafeCallerObligation = false
              CompilerPrimitive = None
              ConcurrencyPrimitive = Some primitive
              RuntimeLinkRole = None
              Pure = false
              NoAlloc = false
              NonBlocking = false
              Effects =
                { Domains = []
                  Blocking = BlockingUnknown }
              MayPanic = false
              MayTrap = false
              ActualExecution = DirectContract
              Execution = DirectContract
              Relations = []
              LockOrder = LockOrderSummary.empty
              TakeFailureDispositions = []
              Body = ProjectionFixture.genericReturn 0 }

        let lockCapsule primitive =
            Projection.executableGenericCapsule
                lockKey
                (ProjectionFixture.key "model.core/cell/member/GenericLock.body")
                []
                []
                ProjectionFixture.cohort
                [ lockDefinition primitive ]
                []

        let capsule = lockCapsule MutexAcquire

        let lock =
            { DeclarationKey = lockKey
              ConstructorParameters = []
              ModuleKey = ProjectionFixture.moduleKey
              Name = "GenericLock"
              Shape =
                FunctionDeclaration
                    { nextContract with
                        CompilerPrimitive = None
                        ConcurrencyPrimitive = Some MutexAcquire }
              Relations = []
              GenericCapsule = Some capsule.Hash
              CodeSymbol = None }

        let declarations = input.Declarations @ [ park; acquire; lock ]

        let root =
            Path.Combine(Path.GetTempPath(), "buk-primitive-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let path = Path.Combine(root, "primitive.bki")

            Projection.emit
                ProjectionFixture.trust
                path
                { input with
                    Declarations = declarations
                    Generics = input.Generics @ [ capsule ] }
            |> ProjectionFixture.get
            |> ignore

            let compilation =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> ProjectionFixture.get
                |> Service.compileSourceFree [ parkKey; acquireKey; lockKey ]
                |> ProjectionFixture.get

            let functionContract key =
                compilation.Contracts
                |> List.find (_.DeclarationKey >> (=) key)
                |> _.Shape
                |> function
                    | FunctionDeclaration contract -> contract
                    | _ -> failwith "expected callable contract"

            Assert.Equal(Some SuspendExecution, (functionContract parkKey).CompilerPrimitive)
            Assert.Equal(Some MutexAcquire, (functionContract acquireKey).ConcurrencyPrimitive)

            let rejectMalformedPark name mutate =
                let forgedDeclarations =
                    declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = parkKey then
                            match declaration.Shape with
                            | FunctionDeclaration contract ->
                                { declaration with
                                    Shape = FunctionDeclaration(mutate contract) }
                            | _ -> failwith "expected suspension primitive contract"
                        else
                            declaration)

                let forgedPath = Path.Combine(root, name + ".bki")

                match
                    Projection.emit
                        ProjectionFixture.trust
                        forgedPath
                        { input with
                            Declarations = forgedDeclarations
                            Generics = input.Generics @ [ capsule ] }
                with
                | Error message -> Assert.Contains("BKI", string message)
                | Ok _ ->
                    match
                        Service.loadSourceFreeDependency
                            ProjectionFixture.verifier
                            ProjectionFixture.package
                            ProjectionFixture.cohort
                            forgedPath
                    with
                    | Error(VerificationFailed message) -> Assert.Contains("BKI", message)
                    | other -> failwithf "expected malformed suspension contract rejection, got %A" other

            rejectMalformedPark "suspend-arity" (fun contract -> { contract with Parameters = [] })

            rejectMalformedPark "suspend-mode" (fun contract ->
                { contract with
                    Parameters =
                        contract.Parameters
                        |> List.map (fun parameter -> { parameter with Mode = Take }) })

            rejectMalformedPark "suspend-result" (fun contract ->
                { contract with
                    ResultType = ProjectionFixture.key "buk.builtin/u32" })

            rejectMalformedPark "suspend-failure" (fun contract ->
                { contract with
                    FailureType = Some(ProjectionFixture.key "buk.builtin/i32") })

            rejectMalformedPark "suspend-effects" (fun contract ->
                { contract with
                    Effects =
                        { Domains = [ EffectDomain.Io ]
                          Blocking = NonBlocking } })

            rejectMalformedPark "suspend-execution" (fun contract ->
                { contract with
                    ActualExecution = DirectContract })

            Assert.Equal(
                Some MutexAcquire,
                compilation.Generics
                |> List.find (_.DefinitionKey >> (=) lockKey)
                |> _.Definitions
                |> List.exactlyOne
                |> _.ConcurrencyPrimitive
            )

            let mismatched = lockCapsule RwLockWriteAcquire

            let mismatchedDeclarations =
                declarations
                |> List.map (fun declaration ->
                    if declaration.DeclarationKey = lockKey then
                        { declaration with
                            GenericCapsule = Some mismatched.Hash }
                    else
                        declaration)

            let mismatchedPath = Path.Combine(root, "mismatched.bki")

            Projection.emit
                ProjectionFixture.trust
                mismatchedPath
                { input with
                    Declarations = mismatchedDeclarations
                    Generics = input.Generics @ [ mismatched ] }
            |> ProjectionFixture.get
            |> ignore

            match
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    mismatchedPath
                |> Result.bind (Service.compileSourceFree [ lockKey ])
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
            | other -> failwithf "expected primitive mismatch rejection, got %A" other

            let rejectAuthorityMismatch name update =
                let forged =
                    { capsule with
                        Definitions = capsule.Definitions |> List.map update }
                    |> Projection.rehashGenericCapsule

                let forgedDeclarations =
                    declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = lockKey then
                            { declaration with
                                GenericCapsule = Some forged.Hash }
                        else
                            declaration)

                let forgedPath = Path.Combine(root, name + ".bki")

                Projection.emit
                    ProjectionFixture.trust
                    forgedPath
                    { input with
                        Declarations = forgedDeclarations
                        Generics = input.Generics @ [ forged ] }
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        forgedPath
                    |> Result.bind (Service.compileSourceFree [ lockKey ])
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                | other -> failwithf "expected %s authority mismatch rejection, got %A" name other

            rejectAuthorityMismatch "compiler-primitive-mismatch" (fun definition ->
                { definition with
                    CompilerPrimitive = Some DriveExecution })

            rejectAuthorityMismatch "runtime-link-mismatch" (fun definition ->
                { definition with
                    RuntimeLinkRole = Some NativeThreadStartSupport })
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``generative contracts reject forged public scope metadata``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let package = "model"
        let invokeAuthority = Ffi.trustedMemberKey package "Main" "RuntimeHost" "Run"
        let driveAuthority = Ffi.trustedFunctionKey package "Main" "DriveExecution"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList
                    [ invokeAuthority, TrustedRuntimeHostRun
                      driveAuthority, TrustedDriveExecution ])
                "projection generativity receipt"
            |> ProjectionFixture.get

        let source =
            "module Main; @default_noop export interface Discharge[T] { func Discharge(take T value) [noalloc, no_panic, no_trap]; } struct RuntimeConfigStorage { usize Workers; usize QueueCapacity; usize FrameCapacity; usize FrameBytes; } export opaque RuntimeConfig: RuntimeConfigStorage { } export opaque Runtime[C]: RuntimeConfig { } export enum RuntimeCapacityError { FrameSlotsExhausted, FrameTooLarge } export union RuntimeRunError[E] { Start(AllocError), Body(E), Capacity(RuntimeCapacityError), Panicked(i32) } export type RuntimeHostBody[C,R,E] = scoped func take(Runtime[C]): R fails E suspends; type RuntimeHostBodyDischarge[C,R,E] = scoped noalloc no_panic no_trap func(take RuntimeHostBody[C,R,E]); @trusted(drive-execution) func DriveExecution[C,R,E](RuntimeConfig config, Runtime[C] runtime, take RuntimeHostBody[C,R,E] body, RuntimeHostBodyDischarge[C,R,E] bodyDischarge, in: Allocator storage): R fails RuntimeRunError[E] suspends { return (await body(runtime)) catch { error => fail RuntimeRunError[E].Body(error), }; } export struct RuntimeHost { @trusted(runtime-host-run) @generative(C) export func Run[C,R,E](RuntimeConfig config, take RuntimeHostBody[C,R,E] body, using Discharge[RuntimeHostBody[C,R,E]] bodyDischarge, in: Allocator storage): R fails RuntimeRunError[E] { let runtime = Runtime[C] { Value: config }; let dischargeBody: RuntimeHostBodyDischarge[C,R,E] = |take rejected| bodyDischarge.Discharge(take rejected); return await DriveExecution[C,R,E](config, runtime, take body, dischargeBody, in: storage); } } export func Exercise[R](in: Allocator storage): i32 { let config = RuntimeConfig { Value: RuntimeConfigStorage { Workers: 1, QueueCapacity: 1, FrameCapacity: 1, FrameBytes: 64 } }; return RuntimeHost.Run[_,i32,i32](config, |runtime| 42, in: storage) catch { _ => 0, }; } export func Exercise2[R](in: Allocator storage): bool { let config = RuntimeConfig { Value: RuntimeConfigStorage { Workers: 1, QueueCapacity: 1, FrameCapacity: 1, FrameBytes: 64 } }; return RuntimeHost.Run[_,bool,i32](config, |runtime| true, in: storage) catch { _ => false, }; }"

        let bound =
            Text.admit (SourceFileId.create 702) (Encoding.UTF8.GetBytes source)
            |> ProjectionFixture.get
            |> Parser.parse
            |> Binding.bindPackageModule package None (Some authority) context
            |> ProjectionFixture.get

        let projected =
            Service.projectPackageInterface
                ProjectionFixture.package
                ProjectionFixture.cohort
                builtins
                bound
                []
                None
                None
            |> ProjectionFixture.get

        let invoke = projected.Declarations |> List.find (_.Name >> (=) "Run")
        let exercise = projected.Declarations |> List.find (_.Name >> (=) "Exercise")
        let exercise2 = projected.Declarations |> List.find (_.Name >> (=) "Exercise2")

        let invokeContract =
            match invoke.Shape with
            | FunctionDeclaration contract -> contract
            | _ -> failwith "expected Invoke function contract"

        let marker = invokeContract.GenerativeParameter |> Option.get

        let carrier =
            invokeContract.Parameters
            |> List.filter (fun parameter -> parameter.Role = Ordinary && parameter.Mode = Take)
            |> List.exactlyOne

        let root =
            Path.Combine(Path.GetTempPath(), "buk-generative-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let validPath = Path.Combine(root, "valid.bki")

            Projection.emit ProjectionFixture.trust validPath projected
            |> ProjectionFixture.get
            |> ignore

            Service.loadSourceFreeDependency
                ProjectionFixture.verifier
                ProjectionFixture.package
                ProjectionFixture.cohort
                validPath
            |> ProjectionFixture.get
            |> Service.compileSourceFree [ invoke.DeclarationKey; exercise.DeclarationKey; exercise2.DeclarationKey ]
            |> ProjectionFixture.get
            |> ignore

            let drive =
                projected.Generics
                |> List.collect _.Definitions
                |> List.find (_.CompilerPrimitive >> (=) (Some DriveExecution))

            let missingDriveOwnerPath =
                Path.Combine(root, "drive-missing-authenticated-owner.bki")

            let driveCapsule =
                projected.Generics
                |> List.find (fun capsule ->
                    capsule.Definitions |> List.exists (_.DefinitionKey >> (=) drive.DefinitionKey))

            let missingDriveOwnerCapsule =
                { driveCapsule with
                    Definitions =
                        driveCapsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = drive.DefinitionKey then
                                { definition with Parameters = [] }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            Projection.emit
                ProjectionFixture.trust
                missingDriveOwnerPath
                { projected with
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = driveCapsule.Hash then
                                missingDriveOwnerCapsule
                            else
                                capsule)
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some driveCapsule.Hash then
                                { declaration with
                                    GenericCapsule = Some missingDriveOwnerCapsule.Hash }
                            else
                                declaration) }
            |> ProjectionFixture.get
            |> ignore

            match
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    missingDriveOwnerPath
                |> Result.bind (
                    Service.compileSourceFree
                        [ invoke.DeclarationKey; exercise.DeclarationKey; exercise2.DeclarationKey ]
                )
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
            | other -> failwithf "compiler primitive definition without an authenticated owner was admitted: %A" other

            let configKey = drive.Parameters[0].TypeKey

            let builtinKey identity =
                BuiltinTypeIdentity.stableKey identity |> ProjectionFixture.key

            let rejectForgedDriveConfig name mutate =
                let forged =
                    { projected with
                        Declarations =
                            projected.Declarations
                            |> List.map (fun declaration ->
                                if declaration.DeclarationKey <> configKey then
                                    declaration
                                else
                                    match declaration.Shape with
                                    | TypeDeclaration shape ->
                                        { declaration with
                                            Shape = TypeDeclaration(mutate shape) }
                                    | _ -> failwith "expected RuntimeConfig declaration") }

                let forgedPath = Path.Combine(root, name + ".bki")

                Projection.emit ProjectionFixture.trust forgedPath forged
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        forgedPath
                    |> Result.bind (
                        Service.compileSourceFree
                            [ invoke.DeclarationKey; exercise.DeclarationKey; exercise2.DeclarationKey ]
                    )
                with
                | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
                | other -> failwithf "forged DriveExecution structural graph was admitted: %A" other

            rejectForgedDriveConfig "drive-missing-config-representation" (fun shape ->
                { shape with Kind = StructContract })

            rejectForgedDriveConfig "drive-wrong-config-representation" (fun shape ->
                { shape with
                    Kind = OpaqueContract(builtinKey BuiltinTypeIdentity.I32) })

            let exerciseCapsule =
                projected.Generics
                |> List.find (_.Hash >> (=) (exercise.GenericCapsule |> Option.get))

            let generativeApplication =
                Assert.Single(exerciseCapsule.Applications |> List.filter _.GenerativeDomain.IsSome)

            let exercise2Capsule =
                projected.Generics
                |> List.find (_.Hash >> (=) (exercise2.GenericCapsule |> Option.get))

            let exercise2Application =
                Assert.Single(exercise2Capsule.Applications |> List.filter _.GenerativeDomain.IsSome)

            let domain = generativeApplication.GenerativeDomain |> Option.get

            let runtime = projected.Declarations |> List.find (_.Name >> (=) "Runtime")

            let assertIsolatedBodyClosure
                (capsule: GenericCapsule)
                (ownApplication: GenericFunctionApplication)
                (siblingApplication: GenericFunctionApplication)
                expectedResult
                =
                let ownDomain = ownApplication.GenerativeDomain |> Option.get
                let siblingDomain = siblingApplication.GenerativeDomain |> Option.get

                Assert.DoesNotContain(
                    capsule.Applications,
                    fun application ->
                        application.ApplicationKey = siblingApplication.ApplicationKey
                        || application.GenerativeDomain = Some siblingDomain
                )

                Assert.DoesNotContain(
                    capsule.PrivateTypeApplications,
                    fun application -> application.ArgumentKeys |> List.contains siblingDomain
                )

                Assert.DoesNotContain(siblingApplication.ApplicationKey, capsule.PrivateClosure)
                Assert.DoesNotContain(siblingDomain, capsule.PrivateClosure)

                let i32Key = builtinKey BuiltinTypeIdentity.I32

                let runtimeApplication =
                    Assert.Single(
                        capsule.PrivateTypeApplications
                        |> List.filter (fun application ->
                            application.TemplateKey = runtime.DeclarationKey
                            && application.ArgumentKeys = [ ownDomain ])
                    )

                Assert.Equal(
                    Projection.typeApplicationKey runtimeApplication.TemplateKey runtimeApplication.ArgumentKeys,
                    runtimeApplication.TypeKey
                )

                Assert.Empty runtimeApplication.HoleIndexes

                let bodyCallable =
                    Assert.Single(
                        capsule.PrivateDeclarations
                        |> List.filter (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration { Kind = CallableTypeContract(false,
                                                                            true,
                                                                            false,
                                                                            false,
                                                                            false,
                                                                            false,
                                                                            false,
                                                                            Take,
                                                                            [ Look ],
                                                                            [ parameter ],
                                                                            result,
                                                                            Some failure,
                                                                            SelectableContract,
                                                                            effects) } ->
                                StableKey.value declaration.ModuleKey = "buk.structural"
                                && parameter = runtimeApplication.TypeKey
                                && result = expectedResult
                                && failure = i32Key
                                && effects.Domains = (EffectDomain.all |> List.map fst)
                                && effects.Blocking = BlockingUnknown
                            | _ -> false)
                    )

                Assert.StartsWith("buk.structural/type/callable/", StableKey.value bodyCallable.DeclarationKey)
                Assert.Contains(bodyCallable.DeclarationKey, capsule.PrivateClosure)
                Assert.Contains(runtimeApplication.TypeKey, capsule.PrivateClosure)

            assertIsolatedBodyClosure
                exerciseCapsule
                generativeApplication
                exercise2Application
                (builtinKey BuiltinTypeIdentity.I32)

            assertIsolatedBodyClosure
                exercise2Capsule
                exercise2Application
                generativeApplication
                (builtinKey BuiltinTypeIdentity.Bool)

            Assert.Empty exerciseCapsule.PrivateFixedArrays
            Assert.Empty exerciseCapsule.PrivateConformances

            let sharedApplicationCapsule =
                { exercise2Capsule with
                    Applications = generativeApplication :: exercise2Capsule.Applications }
                |> Projection.rehashGenericCapsule

            let sharedApplicationInput =
                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = exercise2.DeclarationKey then
                                { declaration with
                                    GenericCapsule = Some sharedApplicationCapsule.Hash }
                            else
                                declaration)
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = exercise2Capsule.Hash then
                                sharedApplicationCapsule
                            else
                                capsule) }

            let sharedApplicationPath = Path.Combine(root, "shared-generative-application.bki")

            Projection.emit ProjectionFixture.trust sharedApplicationPath sharedApplicationInput
            |> ProjectionFixture.get
            |> ignore

            match
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    sharedApplicationPath
                |> Result.bind (Service.compileSourceFree [ exercise2.DeclarationKey ])
            with
            | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
            | other -> failwithf "expected unrelated generative application rejection, got %A" other

            let markerIndex =
                invokeContract.GenericParameters |> List.map snd |> List.findIndex ((=) marker)

            let withDomain replacement application =
                let arguments =
                    application.ArgumentKeys
                    |> List.mapi (fun index argument -> if index = markerIndex then replacement else argument)

                { application with
                    ApplicationKey = Projection.genericFunctionApplicationKey application.TemplateKey arguments
                    ArgumentKeys = arguments
                    GenerativeDomain = Some replacement }

            let withExerciseCapsule capsule =
                let forged = Projection.rehashGenericCapsule capsule

                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = exercise.DeclarationKey then
                                { declaration with
                                    GenericCapsule = Some forged.Hash }
                            else
                                declaration)
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = exerciseCapsule.Hash then
                                forged
                            else
                                capsule) }

            let rejectCapsule (name: string) (expected: string) rewrite =
                let path = Path.Combine(root, name + ".bki")

                rewrite exerciseCapsule
                |> withExerciseCapsule
                |> Projection.emit ProjectionFixture.trust path
                |> ProjectionFixture.get
                |> ignore

                match
                    Service.loadSourceFreeDependency
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        path
                    |> Result.bind (Service.compileSourceFree [ exercise.DeclarationKey ])
                with
                | Error(VerificationFailed message) when message.Contains(expected, StringComparison.Ordinal) -> ()
                | Error(VerificationFailed message) ->
                    failwithf "expected %s rejection for %s, got %s" expected name message
                | other -> failwithf "expected forged generative capsule rejection, got %A" other

            let mapGenerativeApplication rewrite capsule =
                let application = rewrite generativeApplication

                let replace key =
                    if key = generativeApplication.ApplicationKey then
                        application.ApplicationKey
                    else
                        key

                let rec rewriteNode node =
                    { node with
                        Keys = node.Keys |> List.map replace
                        Children = node.Children |> List.map rewriteNode }

                { capsule with
                    PrivateClosure = capsule.PrivateClosure |> List.map replace
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map rewriteNode })
                    Applications =
                        capsule.Applications
                        |> List.map (fun application ->
                            if application.ApplicationKey = generativeApplication.ApplicationKey then
                                rewrite application
                            else
                                application) }

            rejectCapsule "forged-application-key" "BKI229" (fun capsule ->
                let forged = ProjectionFixture.key "model/Main/forged/application/identity"

                let replace key =
                    if key = generativeApplication.ApplicationKey then
                        forged
                    else
                        key

                let rec rewriteNode node =
                    { node with
                        Keys = node.Keys |> List.map replace
                        Children = node.Children |> List.map rewriteNode }

                { capsule with
                    PrivateClosure = capsule.PrivateClosure |> List.map replace
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map rewriteNode })
                    Applications =
                        capsule.Applications
                        |> List.map (fun application ->
                            if application.ApplicationKey = generativeApplication.ApplicationKey then
                                { application with
                                    ApplicationKey = forged }
                            else
                                application) })

            rejectCapsule
                "missing-application-domain"
                "BKI229"
                (mapGenerativeApplication (fun application ->
                    { application with
                        GenerativeDomain = None }))

            rejectCapsule
                "mismatched-application-domain"
                "BKI229"
                (mapGenerativeApplication (fun application ->
                    { application with
                        GenerativeDomain = Some(ProjectionFixture.key "model/Main/generative/99") }))

            for name, replacement, expected in
                [ "external-application-domain", ProjectionFixture.key "other/Type", "BKI217"
                  "builtin-application-domain", ProjectionFixture.key "buk.builtin/Unit", "BKI229"
                  "colliding-application-domain", generativeApplication.ApplicationKey, "BKI217" ] do
                rejectCapsule name expected (mapGenerativeApplication (withDomain replacement))

            rejectCapsule "reused-application-domain" "BKI229" (fun capsule ->
                { capsule with
                    Applications =
                        capsule.Applications
                        @ [ { generativeApplication with
                                ApplicationKey =
                                    ProjectionFixture.key "model/Main/function/Exercise/application/reused" } ] })

            rejectCapsule "captured-application-domain" "BKI229" (fun capsule ->
                let capture =
                    { Kind = "closed-thunk.capture"
                      NodeTypeKey = ProjectionFixture.key "buk.builtin/Unit"
                      Keys = []
                      Numbers = []
                      Flags = []
                      Texts = []
                      Children =
                        [ { Kind = "i32"
                            NodeTypeKey = domain
                            Keys = []
                            Numbers = [ 0L ]
                            Flags = []
                            Texts = []
                            Children = [] } ] }

                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = exercise.DeclarationKey then
                                { definition with
                                    Body = capture :: definition.Body }
                            else
                                definition) })

            rejectCapsule "substituted-captured-application-domain" "BKI229" (fun capsule ->
                let definition =
                    capsule.Definitions
                    |> List.find (_.DefinitionKey >> (=) exercise.DeclarationKey)

                let parameter = Assert.Single definition.GenericParameters

                let capture =
                    { Kind = "closed-thunk.capture"
                      NodeTypeKey = ProjectionFixture.key "buk.builtin/Unit"
                      Keys = []
                      Numbers = []
                      Flags = []
                      Texts = []
                      Children =
                        [ { Kind = "i32"
                            NodeTypeKey = parameter
                            Keys = []
                            Numbers = [ 0L ]
                            Flags = []
                            Texts = []
                            Children = [] } ] }

                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun candidate ->
                            if candidate.DefinitionKey = definition.DefinitionKey then
                                { candidate with
                                    Body = capture :: candidate.Body }
                            else
                                candidate)
                    Applications =
                        capsule.Applications
                        @ [ { ApplicationKey =
                                ProjectionFixture.key "model/Main/function/Exercise/application/substituted-capture"
                              TemplateKey = definition.DefinitionKey
                              ArgumentKeys = [ domain ]
                              GenerativeDomain = None
                              Concrete = true } ] })

            rejectCapsule "foreign-pointer-application-domain" "BKI229" (fun capsule ->
                let pointer =
                    { DeclarationKey = ProjectionFixture.key "model/Main/type/forged-generative-foreign-pointer"
                      ConstructorParameters = []
                      ModuleKey = invoke.ModuleKey
                      Name = "<forged-generative-foreign-pointer>"
                      Shape =
                        TypeDeclaration
                            { Kind = CFunctionPointerContract(C, [ domain ], ProjectionFixture.key "buk.builtin/i32")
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

                { capsule with
                    PrivateDeclarations = pointer :: capsule.PrivateDeclarations })

            let reject name input =
                match Projection.emit ProjectionFixture.trust (Path.Combine(root, name + ".bki")) input with
                | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
                | other -> failwithf "expected forged generative contract rejection, got %A" other

            let withInvoke rewrite =
                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = invoke.DeclarationKey then
                                { declaration with
                                    Shape = FunctionDeclaration(rewrite invokeContract) }
                            else
                                declaration) }

            reject
                "missing-marker"
                (withInvoke (fun contract ->
                    { contract with
                        GenerativeParameter = None }))

            reject
                "missing-role"
                (withInvoke (fun contract ->
                    { contract with
                        ConcurrencyPrimitive = None }))

            reject
                "look-carrier"
                (withInvoke (fun contract ->
                    { contract with
                        Parameters = [ { carrier with Mode = Look } ] }))

            reject
                "capability-carrier"
                (withInvoke (fun contract ->
                    { contract with
                        Parameters = [ { carrier with Role = UsingCapability } ] }))

            reject
                "second-carrier"
                (withInvoke (fun contract ->
                    { contract with
                        Parameters = carrier :: [ { carrier with Name = "other" } ] }))

            reject "result-escape" (withInvoke (fun contract -> { contract with ResultType = marker }))

            reject
                "returned-carrier-on-failure"
                (withInvoke (fun contract ->
                    { contract with
                        FailureType = Some(ProjectionFixture.key "buk.builtin/i32")
                        TakeFailureDispositions = [ 0, [ ReturnedContract ] ] }))

            reject
                "orphan-owner"
                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = invoke.DeclarationKey then
                                { declaration with
                                    DeclarationKey = ProjectionFixture.key "model/Main/orphan/member/Invoke" }
                            else
                                declaration) }

            let exercise2Domain = exercise2Application.GenerativeDomain |> Option.get

            let exercise2TypeApplication =
                Assert.Single(
                    exercise2Capsule.PrivateTypeApplications
                    |> List.filter (fun application -> application.ArgumentKeys |> List.contains exercise2Domain)
                )

            Assert.Contains(exercise2Domain, exercise2TypeApplication.ArgumentKeys)
            Assert.Empty exercise2Capsule.PrivateFixedArrays
            Assert.Empty exercise2Capsule.PrivateConformances

            let reusedTypeArguments =
                exercise2TypeApplication.ArgumentKeys
                |> List.map (fun key -> if key = exercise2Domain then domain else key)

            let reusedTypeKey =
                Projection.typeApplicationKey exercise2TypeApplication.TemplateKey reusedTypeArguments

            let reusedApplication = withDomain domain exercise2Application

            let rewriteReusedKey key =
                if key = exercise2Domain then
                    domain
                elif key = exercise2TypeApplication.TypeKey then
                    reusedTypeKey
                elif key = exercise2Application.ApplicationKey then
                    reusedApplication.ApplicationKey
                else
                    key

            let rec rewriteReusedNode node =
                { node with
                    NodeTypeKey = rewriteReusedKey node.NodeTypeKey
                    Keys = node.Keys |> List.map rewriteReusedKey
                    Children = node.Children |> List.map rewriteReusedNode }

            let reusedCapsule =
                { exercise2Capsule with
                    PrivateClosure = exercise2Capsule.PrivateClosure |> List.map rewriteReusedKey
                    Definitions =
                        exercise2Capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                GenericParameters = definition.GenericParameters |> List.map rewriteReusedKey
                                GenerativeParameter = definition.GenerativeParameter |> Option.map rewriteReusedKey
                                Constraints =
                                    definition.Constraints
                                    |> List.map (fun constraint' ->
                                        { constraint' with
                                            SubjectTypeKey = rewriteReusedKey constraint'.SubjectTypeKey
                                            InterfaceKey = rewriteReusedKey constraint'.InterfaceKey
                                            ArgumentTypeKeys =
                                                constraint'.ArgumentTypeKeys |> List.map rewriteReusedKey })
                                Parameters =
                                    definition.Parameters
                                    |> List.map (fun parameter ->
                                        { parameter with
                                            TypeKey = rewriteReusedKey parameter.TypeKey })
                                ResultType = rewriteReusedKey definition.ResultType
                                FailureType = definition.FailureType |> Option.map rewriteReusedKey
                                TakeFailureDispositions =
                                    definition.TakeFailureDispositions
                                    |> List.map (fun (index, dispositions) ->
                                        index,
                                        dispositions
                                        |> List.map (function
                                            | TransferredContract key -> TransferredContract(rewriteReusedKey key)
                                            | DischargedContract key -> DischargedContract(rewriteReusedKey key)
                                            | EnvironmentDischargedContract key ->
                                                EnvironmentDischargedContract(rewriteReusedKey key)
                                            | CommittedContract key -> CommittedContract(rewriteReusedKey key)
                                            | InvokedContract key -> InvokedContract(rewriteReusedKey key)
                                            | ReturnedContract -> ReturnedContract))
                                Body = definition.Body |> List.map rewriteReusedNode })
                    Applications =
                        exercise2Capsule.Applications
                        |> List.map (fun application ->
                            if application.ApplicationKey = exercise2Application.ApplicationKey then
                                reusedApplication
                            else
                                application)
                    PrivateTypeApplications =
                        exercise2Capsule.PrivateTypeApplications
                        |> List.map (fun application ->
                            if application.TypeKey = exercise2TypeApplication.TypeKey then
                                { application with
                                    TypeKey = reusedTypeKey
                                    ArgumentKeys = reusedTypeArguments }
                            else
                                application) }
                |> Projection.rehashGenericCapsule

            let reusedInput =
                { projected with
                    Declarations =
                        projected.Declarations
                        |> List.map (fun declaration ->
                            if declaration.DeclarationKey = exercise2.DeclarationKey then
                                { declaration with
                                    GenericCapsule = Some reusedCapsule.Hash }
                            else
                                declaration)
                    Generics =
                        projected.Generics
                        |> List.map (fun capsule ->
                            if capsule.Hash = exercise2Capsule.Hash then
                                reusedCapsule
                            else
                                capsule) }

            let reusedPath = Path.Combine(root, "reused-cross-capsule-domain.bki")

            Projection.emit ProjectionFixture.trust reusedPath reusedInput
            |> ProjectionFixture.get
            |> ignore

            let reusedDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    reusedPath
                |> ProjectionFixture.get

            match Service.compileSourceFree [ exercise2.DeclarationKey ] reusedDependency with
            | Error(VerificationFailed message) -> Assert.Contains("BKI201", message)
            | other -> failwithf "expected incomplete private structural rekey rejection, got %A" other

            let validDependency =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    validPath
                |> ProjectionFixture.get

            let first =
                Service.compileSourceFree [ exercise.DeclarationKey ] validDependency
                |> ProjectionFixture.get

            let second =
                Service.compileSourceFree [ exercise2.DeclarationKey ] validDependency
                |> ProjectionFixture.get

            let forgedSecond =
                { second with
                    Generics =
                        second.Generics
                        |> List.map (fun capsule ->
                            { capsule with
                                Applications =
                                    capsule.Applications
                                    |> List.map (fun application ->
                                        if application.GenerativeDomain = Some exercise2Domain then
                                            withDomain domain application
                                        else
                                            application) }) }

            match Service.combineSourceFreeCompilations [ first; forgedSecond ] with
            | Error(VerificationFailed message) -> Assert.Contains("BKI229", message)
            | other -> failwithf "expected cross-capsule generative-domain rejection, got %A" other
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``source-free dependency aggregate rejects cross-bundle identity aliases``() =
        let compilation label : SourceFreeCompilation =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              PublicContract = ContentHash.ofString label }

        let reject name inputs =
            match Service.combineSourceFreeCompilations inputs with
            | Error(VerificationFailed message) -> Assert.Contains("BKI217", message)
            | other -> failwithf "expected %s identity rejection, got %A" name other

        let input = ProjectionFixture.input ()

        let cell =
            input.Declarations |> List.find (_.DeclarationKey >> (=) ProjectionFixture.cell)

        let iterator =
            input.Declarations
            |> List.find (_.DeclarationKey >> (=) ProjectionFixture.iterator)

        let argument = ProjectionFixture.key "buk.builtin/i32"
        let template = ProjectionFixture.key "aggregate/Box"

        let typeApplication =
            { TypeKey = Projection.typeApplicationKey template [ argument ]
              TemplateKey = template
              ArgumentKeys = [ argument ]
              HoleIndexes = [] }

        reject
            "declaration/type-application"
            [ { compilation "declaration" with
                  Contracts =
                      [ { cell with
                            DeclarationKey = typeApplication.TypeKey
                            ModuleKey = ProjectionFixture.key "aggregate" } ] }
              { compilation "application" with
                  TypeApplications = [ typeApplication ] } ]

        let divergent =
            { ProjectionFixture.generic with
                Definitions =
                    ProjectionFixture.generic.Definitions
                    |> List.map (fun definition ->
                        if definition.DefinitionKey = ProjectionFixture.privateMap then
                            { definition with
                                Body = ProjectionFixture.genericReturn 1 }
                        else
                            definition) }
            |> Projection.rehashGenericCapsule

        reject
            "generic-definition"
            [ { compilation "generic-a" with
                  Generics = [ ProjectionFixture.generic ] }
              { compilation "generic-b" with
                  Generics = [ divergent ] } ]

        let generativeApplication =
            { ApplicationKey = Projection.genericFunctionApplicationKey ProjectionFixture.map [ ProjectionFixture.cell ]
              TemplateKey = ProjectionFixture.map
              ArgumentKeys = [ ProjectionFixture.cell ]
              GenerativeDomain = Some ProjectionFixture.iteratorSelf
              Concrete = true }

        let generativeCapsule =
            { ProjectionFixture.generic with
                Applications = [ generativeApplication ] }
            |> Projection.rehashGenericCapsule

        reject
            "domain/nested-interface-identity"
            [ { compilation "nested" with
                  Contracts = [ iterator ] }
              { compilation "domain" with
                  Generics = [ generativeCapsule ] } ]

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``source-free dependency aggregate preserves authenticated callable aliases``() =
        let compilation label : SourceFreeCompilation =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              PublicContract = ContentHash.ofString label }

        let input = ProjectionFixture.input ()

        let byKey key =
            input.Declarations |> List.find (_.DeclarationKey >> (=) key)

        let genericDeclaration =
            { compilation "generic-declaration" with
                Contracts = [ byKey ProjectionFixture.map ] }

        let genericDefinition =
            { compilation "generic-definition" with
                Generics = [ ProjectionFixture.generic ] }

        let forward =
            Service.combineSourceFreeCompilations [ genericDeclaration; genericDefinition ]
            |> ProjectionFixture.get

        let reverse =
            Service.combineSourceFreeCompilations [ genericDefinition; genericDeclaration ]
            |> ProjectionFixture.get

        Assert.Equal(forward, reverse)

        Service.combineSourceFreeCompilations
            [ { compilation "interface" with
                  Contracts = [ byKey ProjectionFixture.iterator ]
                  Relations = [ ProjectionFixture.relation ] }
              { compilation "implementation" with
                  Contracts = [ byKey ProjectionFixture.cell; byKey ProjectionFixture.next ]
                  Conformances = input.Conformances } ]
        |> ProjectionFixture.get
        |> ignore

        let nextDeclaration = byKey ProjectionFixture.next

        let nextDefinition =
            match nextDeclaration.Shape with
            | FunctionDeclaration function' ->
                { DefinitionKey = nextDeclaration.DeclarationKey
                  GenericParameters = function'.GenericParameters |> List.map snd
                  GenerativeParameter = function'.GenerativeParameter
                  Constraints = function'.Constraints
                  Parameters = function'.Parameters
                  ResultType = function'.ResultType
                  FailureType = function'.FailureType
                  IsCleanup = function'.IsCleanup
                  UnsafeCallerObligation = function'.UnsafeCallerObligation
                  CompilerPrimitive = function'.CompilerPrimitive
                  ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                  RuntimeLinkRole = function'.RuntimeLinkRole
                  Pure = function'.Pure
                  NoAlloc = function'.NoAlloc
                  NonBlocking = function'.NonBlocking
                  Effects = function'.Effects
                  MayPanic = function'.MayPanic
                  MayTrap = function'.MayTrap
                  ActualExecution = function'.ActualExecution
                  Execution = function'.Execution
                  Relations = nextDeclaration.Relations
                  LockOrder = function'.LockOrder
                  TakeFailureDispositions = function'.TakeFailureDispositions
                  Body = ProjectionFixture.genericReturn 0 }
            | _ -> failwith "expected function declaration"

        let nextCapsule =
            { ProjectionFixture.generic with
                PrivateClosure = ProjectionFixture.next :: ProjectionFixture.generic.PrivateClosure
                Definitions = nextDefinition :: ProjectionFixture.generic.Definitions
                PrivateConformances = input.Conformances }
            |> Projection.rehashGenericCapsule

        let mapDeclaration =
            { byKey ProjectionFixture.map with
                GenericCapsule = Some nextCapsule.Hash }

        Service.combineSourceFreeCompilations
            [ { compilation "interface-definition" with
                  Contracts = [ byKey ProjectionFixture.iterator ]
                  Relations = [ ProjectionFixture.relation ] }
              { compilation "generic-implementation" with
                  Contracts = [ byKey ProjectionFixture.cell; mapDeclaration ]
                  Generics = [ nextCapsule ] } ]
        |> ProjectionFixture.get
        |> ignore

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
                                        LockOrder = LockOrderSummary.create [ forgedPlace ] [] false } }
                    | _ -> declaration)

            match
                Projection.emit
                    ProjectionFixture.trust
                    (Path.Combine(root, "forged-lock-order.bki"))
                    { input with
                        Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged lock-order rejection, got %A" other)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "AdvancedConcurrency")>]
    member _.``projection rejects forged lock-order field paths``() =
        ProjectionFixture.withBundle (fun root _ ->
            let input = ProjectionFixture.input ()

            let forgedPlace =
                { Root = ReceiverRoot
                  Path = [ "Missing" ] }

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
                    { input with
                        Declarations = declarations }
            with
            | Error(VerificationFailed message) -> Assert.Contains("callable contract", message)
            | other -> failwithf "expected forged lock path rejection, got %A" other)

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
                "module Tuple.Api; export func Pair(i32 left, i32 right): (i32, i32) { return (left, right); }"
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
            "module Capability.Api; export interface Reader { func Read(self): i32; } export struct Stateful { i32 Value; export func Read(self): i32 { return self.Value; } } conform Stateful to Reader; export func Through(using Reader reader): i32 { return reader.Read(); } export func Echo[T](T value, using Reader reader): T { return value; }"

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
                "module Main; import Capability.Api.{Echo, Stateful, Through}; func Forward(using Stateful provider): i32 { return Through() + Echo[i32](0); } export func Main(): i32 { let provider = Stateful { Value: 42 }; return Forward(provider: provider); }"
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
            "module Cleanup.Api; @default_noop export interface Cleanup[T] { func Cleanup(take T value) [noalloc, no_panic, no_trap]; } export func Through[T](take T value, using Cleanup[T] cleanup): i32 { cleanup.Cleanup(take value); return 42; } export type Work = scoped noalloc no_panic no_trap func take(): i32; @must_drop export struct Resource { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Consume(take Resource resource): i32 [noalloc, no_panic, no_trap] { resource.Close(); return 1; } export func Invoke(take Work work, using Cleanup[Work] cleanup): i32 { cleanup.Cleanup(take work); return 42; }"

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

        let defaultNoopConformance payload =
            let method' = Assert.Single(cleanupContract.Methods)

            { ConformanceKey = ProjectionFixture.key "cleanup.api/hostile-default-noop"
              ParentConformanceKey = None
              GenericParameters = []
              ConstructorParameters = []
              TargetTypeKey = ProjectionFixture.key "buk.builtin/i32"
              InterfaceKey = cleanup.DeclarationKey
              InterfaceArguments = [ payload ]
              AssociatedItems = []
              MemberBindings = [ method'.MemberKey, method'.MemberKey ] }

        let assertOwnershipBearing declarations applications payload =
            match
                Projection.verifyConformanceSemantics
                    (fun _ -> None)
                    declarations
                    applications
                    Map.empty
                    (defaultNoopConformance payload)
            with
            | Error(VerificationFailed message) ->
                Assert.Contains("BKI202 @default_noop cannot discharge an ownership-bearing payload", message)
            | other -> failwithf "expected ownership-bearing @default_noop rejection, found %A" other

        assertOwnershipBearing
            projected.Declarations
            projected.TypeApplications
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
                            Fields = []
                            Cases = [] } }

        let materialized =
            { template with
                DeclarationKey = applicationKey
                Name = "Carrier[Resource]"
                Shape =
                    TypeDeclaration
                        { resourceContract with
                            GenericParameters = []
                            MustDropRoot = false
                            Fields = []
                            Cases = [] } }

        assertOwnershipBearing
            (template :: materialized :: projected.Declarations)
            ({ TypeKey = applicationKey
               TemplateKey = templateKey
               ArgumentKeys = [ resource.DeclarationKey ]
               HoleIndexes = [] }
             :: projected.TypeApplications)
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
                "module Main; import Cleanup.Api.{Through}; export func Main(): i32 { return Through[i32](1); }"
            )

            File.WriteAllText(
                Path.Combine(tool, "buk.toml"),
                "[package]\nname = \"cleanup-tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ncleanup-api = { path = \"../library\" }\n"
            )

            let artifact =
                Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, "out"))
                |> ProjectionFixture.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            for index, rejected in
                [ "module Main; import Cleanup.Api.{Consume, Invoke, Resource}; func Free(): i32 { return Invoke(|| 1); } func Owned(take Resource resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } export func Main(): i32 { return Free(); }"
                  "module Main; import Cleanup.Api.{Consume, Invoke, Resource}; func Owned(take Resource resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } func Free(): i32 { return Invoke(|| 1); } export func Main(): i32 { return Free(); }" ]
                |> List.indexed do
                File.WriteAllText(Path.Combine(tool, "src", "main.buk"), rejected)

                match Service.build (Path.Combine(tool, "buk.toml")) (Path.Combine(root, $"out-rejected-{index}")) with
                | Error(UserDiagnostics diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
                | other -> failwithf "expected source-free capture-bearing SEM144, found %A" other
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "Projection")>]
    member _.``projection rejects forged structural tuple identity``() =
        let context = SemanticContext.create ()

        let bound =
            Text.admit
                (SourceFileId.create 902)
                (Encoding.UTF8.GetBytes
                    "module Tuple.Api; export func Pair(i32 left, i32 right): (i32, i32) { return (left, right); }")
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

    [<Fact; Trait("Category", "Projection"); Trait("Category", "MIR"); Trait("Category", "FFI")>]
    member _.``raw reconstruction is source-free and forged lineage rejects``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let bound =
            Text.admit
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes
                    "module Model.Raw; export func Rebuild[T](Span[T] values): usize [noalloc, no_panic, no_trap] { unsafe \"the pointer and count come from this live span\" { let pointer = values.AsPointer(); let rebuilt = Span.FromRaw(pointer, values.Count()); return rebuilt.Count(); } }")
            |> ProjectionFixture.get
            |> Parser.parse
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

        let rebuild = preliminary.Declarations |> List.find (_.Name >> (=) "Rebuild")

        let capsule =
            preliminary.Generics |> List.find (_.Hash >> (=) rebuild.GenericCapsule.Value)

        let rec nodes node =
            node :: (node.Children |> List.collect nodes)

        let bodyNodes = capsule.Definitions |> List.collect (_.Body >> List.collect nodes)
        Assert.Contains(bodyNodes, fun node -> node.Kind = "unary.span-as-pointer")
        Assert.Contains(bodyNodes, fun node -> node.Kind = "binary.span-from-raw")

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
    member _.``real bound package projects and compiles source-free through stable contracts``() =
        let context = SemanticContext.create ()

        let modelSource =
            "module Model.Core; export union E { Bad } @must_drop export struct Resource { i32 Value; @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return; } func Dispose(take self): i32 fails E { self.Close(); fail E.Bad; } } export interface Disposer { func Dispose(take self): i32 fails E; } export interface Counter { func Bump(change self) [access change self]; } conform Resource to Disposer { } export struct Cell { i32 Value; func Value(self): i32 { return self.Value; } } export struct Pair[T,U] { T Left; U Right; } export struct GenericCell[T] { T Value; } export struct Wrapper[T] { GenericCell[T] Inner; } struct Wrapped { i32 Value; } interface Marker { func Value(self): i32; } conform Cell to Marker { } export func Identity(i32 value): i32 { return value; } export func PairSeed(Pair[i32,bool] value): i32 { if value.Right { return value.Left; } return 0; } export func WrapperSeed(Wrapper[i32] value): i32 { return value.Inner.Value; } export func Unwrap[T](Wrapper[T] value): T { return value.Inner.Value; } export func Empty[T](): GenericCell[T] { panic; } export func DisposeThenFail(take Resource value): i32 fails E { value.Close(); fail E.Bad; } export func Read(i32 value): i32 fails E { if value == 0 { fail E.Bad; } if value == 1 { panic; } return value; } export func Divide(i32 value): i32 { return 42 / value; } export func AddReserved(change List[i32] values) { values.AddReserved(42); } export func Map[T](T value): i32 requires T: Marker { let wrapped = Wrapped { Value: T.Value(value) }; if wrapped.Value == 0 { return 0; } return wrapped.Value; } export func Guard[T](T value, i32 flag): i32 fails E requires T: Marker { if flag == 0 { fail E.Bad; } if flag == 1 { panic; } return T.Value(value); } export func Forward[T](take Resource value, T ignored): i32 fails E { value.Close(); fail E.Bad; } export func Borrow(View[Cell] value): View[Cell] [borrows(result, value), backed_by(result, value)] { return value; } export func BorrowFallible(View[Cell] value, i32 flag): View[Cell] [borrows(result, value), backed_by(result, value)] { if flag == 0 { panic; } return value; } export func Shared(View[Cell] value): i32 { return value.Value; } export func Exclusive(MutView[Cell] value): i32 { return value.Value; } export func Slice(Span[Cell] value): i32 { if value.Count() == 1 { return 42; } return 0; } export func Mutable(MutableSpan[Cell] value): i32 { if value.Count() == 1 { return 42; } return 0; } export interface Valued { type Item; func Value(self): i32; } conform Cell to Valued { type Item = i32; } export view struct TestView { i32 Value; } export struct State { Cell Config; i32 Counter; export func Primitive(change self, take i32 work) { return; } } export func BumpState(change State value) { value.Counter = value.Counter + 1; } export func NoopState(change State value) { return; } export interface StatePartition { func Separate(change State value) [disjoint(value.Config, value.Counter)]; } export interface Iterator { relation ItemRelation = .Independent; func Next(change self): TestView [applies(Self.ItemRelation, result, self)]; } export struct Cursor { TestView Current; func Next(change self): TestView [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] { return self.Current; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; }"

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

        let bumpContract =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = "BumpState")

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
                                                    ConcurrencyPrimitive = Some NativeThreadScopeSpawn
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
                        "module Main; export func Main(): i32 { var state = State { Config: Cell { Value: 42 }, Counter: 0 }; let borrowed = Borrow(state.Config); var work = 0; state.Primitive(take work); return Shared(borrowed); }")
                    [ primitiveContract.DeclarationKey
                      borrowContract.DeclarationKey
                      sharedContract.DeclarationKey ]
                    primitiveDependency
            with
            | Error(ConsumerVerification message) -> Assert.Contains("MIR061", message)
            | result -> failwithf "expected conservative primitive access rejection, got %A" result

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

            let bumpConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 20)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { var state = State { Config: Cell { Value: 0 }, Counter: 0 }; BumpState(change state); return state.Counter; }")
                    [ bumpContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty bumpConsumer.Artifact.ObjectBytes

            let noopConsumer =
                Service.compileSourceFreeConsumer
                    (Buk.Project.Target.admittedHost () |> ProjectionFixture.get)
                    (SourceFileId.create 21)
                    (Encoding.UTF8.GetBytes
                        "module Main; export func Main(): i32 { var state = State { Config: Cell { Value: 42 }, Counter: 0 }; let borrowed = Borrow(state.Config); NoopState(change state); return Shared(borrowed); }")
                    [ noopContract.DeclarationKey
                      borrowContract.DeclarationKey
                      sharedContract.DeclarationKey ]
                    dependency
                |> ProjectionFixture.get

            Assert.NotEmpty noopConsumer.Artifact.ObjectBytes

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
            | Error "MIR061 invalid access summary path" -> ()
            | result -> failwithf "expected forged imported access path rejection, got %A" result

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
                fun body -> body.FunctionId = (Hir.value consumer.Hir).MainFunctionId.Value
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

            let producerMir =
                Hir.lower { Module = producerBound; Main = None }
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
