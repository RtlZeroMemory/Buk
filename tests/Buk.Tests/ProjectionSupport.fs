// What this file is:
// ProjectionSupport holds ephemeral projection authority and .bki rewrite helpers.
// What it does:
// Creates one immutable trust/verifier pair and section-rewrite utilities.
// Why and how:
// Keys are process-wide and read-only after startup; tests still write Guid-named files.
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

module internal ProjectionFixture =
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

    let cohort = ProjectionCohort.current
    let package = key "model"
    let moduleKey = key "model/core"
    let cell = key "model/core/type/cell"
    let iterator = key "model/core/interface/iterator"
    let iteratorSelf = key "model/core/interface/iterator/Self"
    let iteratorItem = key "model/core/interface/iterator/associated/Item"
    let nextSlot = key "model/core/interface/iterator/member/Next"
    let next = key "model/core/conformance/cell.iterator/member/Next"
    let map = key "model/core/function/map"
    let privateMap = key "model/core/function/private.map.helper"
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
            (key "model/core/map.body")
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
                EntersRuntimeHost = false
                Relations = []
                Accesses = []
                OpaqueAccess = None
                LockOrder = LockOrderSummary.empty
                TakeFailureDispositions = []
                TakeRetentions = []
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
                EntersRuntimeHost = false
                Relations = []
                Accesses = []
                OpaqueAccess = None
                LockOrder = LockOrderSummary.empty
                TakeFailureDispositions = []
                TakeRetentions = []
                Body = genericReturn 0 } ]
            []

    let target =
        let host = Buk.Project.Target.admittedHost () |> get
        Projection.targetOverlay host.Triple 64 [ cell, { Size = 4; Alignment = 4 } ]

    let tooling =
        Projection.toolingCompanion
            [ cell, "export struct Cell { Value: i32; }"
              next, "export func Next(change self): Option[View[i32]] [applies(Self.ItemRelation, result.Some, self)];" ]

    let native = Projection.nativeCompanion [ key "model.runtime" ]

    let declarations relationHash capsuleHash =
        [ { DeclarationKey = cell
            ConstantParameters = []
            ConstructorParameters = []
            ModuleKey = moduleKey
            Name = "Cell"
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
                    NoSendRoot = true
                    NoSuspendRoot = false
                    Fields =
                      [ { Name = "Value"
                          TypeKey = key "buk.builtin/i32" } ]
                    Cases = []
                    IntegerRepresentation = None }
            Relations = []
            GenericCapsule = None
            CodeSymbol = None }
          { DeclarationKey = iterator
            ConstantParameters = []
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
                      [ { MemberKey = nextSlot
                          DefaultImplementation = None
                          Name = "Next"
                          GenericParameters = []
                          Constraints = []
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
                          EntersRuntimeHost = false
                          Relations = [ relationHash ]
                          Accesses = []
                          RelationApplications = [] } ] }
            Relations = [ relationHash ]
            GenericCapsule = None
            CodeSymbol = None }
          { DeclarationKey = next
            ConstantParameters = []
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
                    EntersRuntimeHost = false
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    CompilerPrimitive = None
                    ConcurrencyPrimitive = None
                    RuntimeLinkRole = None
                    Accesses = []
                    OpaqueAccess = None
                    LockOrder = LockOrderSummary.empty
                    TakeFailureDispositions = []
                    StatedRelations = false
                    TakeRetentions = [] }
            Relations = [ relationHash ]
            GenericCapsule = None
            CodeSymbol = Some(Projection.codeSymbol next) }
          { DeclarationKey = map
            ConstantParameters = []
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
                    EntersRuntimeHost = false
                    CExported = false
                    Ffi = None
                    UnsafeCallerObligation = false
                    CompilerPrimitive = None
                    ConcurrencyPrimitive = None
                    RuntimeLinkRole = None
                    Accesses = []
                    OpaqueAccess = None
                    LockOrder = LockOrderSummary.empty
                    TakeFailureDispositions = []
                    StatedRelations = false
                    TakeRetentions = [] }
            Relations = []
            GenericCapsule = Some capsuleHash
            CodeSymbol = None } ]

    let input () =
        { Package = package
          Cohort = cohort
          Modules = [ key "model/core" ]
          Declarations = declarations relation.Hash generic.Hash
          OpaqueRepresentations = []
          TypeApplications = []
          FixedArrays = []
          Conformances =
            [ { ConformanceKey = key "model/core/conformance/cell.iterator"
                ParentConformanceKey = None
                GenericParameters = []
                ConstantParameters = []
                ConstructorParameters = []
                Constraints = []
                TargetTypeKey = cell
                InterfaceKey = iterator
                InterfaceArguments = []
                AssociatedItems =
                  [ "Item", AssociatedTypeContract(key "buk.builtin/i32")
                    "ItemRelation", AssociatedRelationContract relation.Hash ]
                MemberBindings =
                  [ { Slot = nextSlot
                      Target = next
                      Kind = ExplicitFulfillment } ] } ]
          Relations = [ relation ]
          Generics = [ generic ]
          Targets = [ target ]
          Tooling = Some tooling
          Native = Some native }

    let scalarDeclaration term =
        let scalarKey = Projection.scalarConstantKey term

        { DeclarationKey = scalarKey
          ConstantParameters = []
          ConstructorParameters = []
          ModuleKey = key "buk.structural"
          Name = "Constant_" + ((StableKey.value scalarKey).Split('/') |> Array.last)
          Shape =
            TypeDeclaration
                { Kind = ScalarConstantArgumentContract term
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
