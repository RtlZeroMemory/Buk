// What this file is:
// Per-identity forgery evidence for every compiler primitive identity (BORROW-QUALIFY-001 T5.2).
// What it does:
// For each identity of status/compiler-primitives.json, forges it in HIR, in MIR (through the
// tryAdmit*Unchecked probes) and in a projected `.bki` descriptor, and requires each forgery to be
// refused with its named invariant while the same input unforged (its genuine twin) is admitted.
// Why and how:
// Each theory's rows are the stable keys of the five identity catalogs, so every identity runs as
// its own row, and CompilerPrimitiveInventoryTests checks that the rows equal each family's
// identities (PrimitiveIdentityEvidence). The forging form is chosen by an exhaustive match, so a
// new identity does not compile until it has one. A row passes only when the forged input is
// refused and the genuine twin is admitted by the same probe, so a probe that refuses everything
// (as `tryAdmitUnchecked` does with MIR064) cannot pass a row.
namespace Buk.Tests

open System
open System.Buffers.Binary
open System.IO
open System.Text
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Buk.Compiler
open Buk.Project
open Buk.SourceSyntax
open Buk.Codegen
open Xunit

type internal PrimitiveIdentityRow =
    | BuiltinTypeRow of BuiltinTypeIdentity
    | BuiltinProtocolRow of BuiltinProtocolIdentity
    | AuthenticatedTypeRow of AuthenticatedTypeIdentity
    | AuthenticatedProtocolRow of AuthenticatedProtocolIdentity
    | TrustedRow of TrustedPrimitive

// The marker a trusted primitive grants a declaration in HIR, MIR and a projected contract.
type internal TrustedMarker =
    | CompilerMarker of CompilerPrimitive
    | ConcurrencyMarker of ConcurrencyPrimitive
    | LinkMarker of RuntimeLinkRole

module internal PrimitiveForgery =
    let rows =
        [ yield!
              BuiltinTypeIdentity.all
              |> List.map (fun (identity, _) -> BuiltinTypeIdentity.stableKey identity, BuiltinTypeRow identity)
          yield!
              BuiltinProtocolIdentity.all
              |> List.map (fun (identity, _) -> BuiltinProtocolIdentity.stableKey identity, BuiltinProtocolRow identity)
          yield!
              AuthenticatedTypeIdentity.all
              |> List.map (fun identity -> AuthenticatedTypeIdentity.stableKey identity, AuthenticatedTypeRow identity)
          yield!
              AuthenticatedProtocolIdentity.all
              |> List.map (fun identity ->
                  AuthenticatedProtocolIdentity.stableKey identity, AuthenticatedProtocolRow identity)
          yield!
              TrustedPrimitive.all
              |> List.map (fun (identity, _) -> TrustedPrimitive.stableKey identity, TrustedRow identity) ]

    let row key =
        rows |> List.find (fst >> (=) key) |> snd

    let marker =
        function
        | TrustedSuspendExecution -> CompilerMarker SuspendExecution
        | TrustedProcessArgumentCount -> CompilerMarker ProcessArgumentCount
        | TrustedProcessArgument -> CompilerMarker ProcessArgument
        | TrustedRuntimeHostEntry -> ConcurrencyMarker RuntimeHostEntry
        | TrustedRuntimeScopeSpawn -> ConcurrencyMarker RuntimeScopeSpawn
        | TrustedMutexAcquire -> ConcurrencyMarker MutexAcquire
        | TrustedMutexScopedAcquire -> ConcurrencyMarker MutexScopedAcquire
        | TrustedRwLockReadAcquire -> ConcurrencyMarker RwLockReadAcquire
        | TrustedRwLockWriteAcquire -> ConcurrencyMarker RwLockWriteAcquire
        | TrustedRwLockScopedReadAcquire -> ConcurrencyMarker RwLockScopedReadAcquire
        | TrustedRwLockScopedWriteAcquire -> ConcurrencyMarker RwLockScopedWriteAcquire
        | TrustedLockGuardRelease -> ConcurrencyMarker LockGuardRelease
        | TrustedRetainedCallbackStart -> ConcurrencyMarker RetainedCallbackStart
        | TrustedRetainedCallbackFinish -> ConcurrencyMarker RetainedCallbackFinish
        | TrustedForeignThreadStartSupport -> LinkMarker ForeignThreadStartSupport
        | TrustedForeignThreadJoinSupport -> LinkMarker ForeignThreadJoinSupport
        | TrustedStructuredCallbackScope -> ConcurrencyMarker StructuredCallbackScope
        | TrustedStructuredChildStart -> ConcurrencyMarker StructuredChildStart

    // A builtin protocol has no HIR or MIR carrier of its own: binding resolves it to the
    // authenticated identity it names, or (Allocator) to the reserved allocator interface ID.
    // Forging the protocol in HIR or MIR is forging that resolution (BP-R120).
    let resolve =
        function
        | BuiltinProtocolIdentity.Allocator -> None
        | BuiltinProtocolIdentity.Iterator -> Some(AuthenticatedProtocolRow IteratorProtocol)
        | BuiltinProtocolIdentity.From -> Some(AuthenticatedProtocolRow FromProtocol)
        | BuiltinProtocolIdentity.Result -> Some(AuthenticatedTypeRow ResultType)
        | BuiltinProtocolIdentity.Never -> Some(AuthenticatedTypeRow NeverType)
        | BuiltinProtocolIdentity.Rejected -> Some(AuthenticatedTypeRow RejectedType)
        | BuiltinProtocolIdentity.Option -> Some(AuthenticatedTypeRow OptionType)

    let private typeDeclaration identity =
        let key = AuthenticatedTypeIdentity.stableKey identity
        let name = key.Split('/')[3]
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

        match shape.Kind with
        | AuthenticatedStruct -> $"export struct {name}{genericParameters} {{ {fields} }}"
        | AuthenticatedUnion -> $"export union {name}{genericParameters} {{ {cases} }}"
        | AuthenticatedEnum -> $"export enum {name} {{ {cases} }}"
        | AuthenticatedOpaque -> $"export opaque {name}: i32;"

    let private counterfeit =
        "interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }"

    let private eq =
        "export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; }"

    /// The canonical package, module and source that genuinely declare an authenticated identity,
    /// plus a counterfeit interface to rebind it to.
    let canonicalSource =
        function
        | AuthenticatedTypeRow identity ->
            let key = AuthenticatedTypeIdentity.stableKey identity
            let parts = key.Split('/')
            parts[0], $"module {parts[1]}; {typeDeclaration identity} {counterfeit}"
        | AuthenticatedProtocolRow identity ->
            let declarations =
                match identity with
                | FromProtocol -> "export interface From[S] { func From(take value: S): Self [pure, noalloc]; }"
                | TryFromProtocol ->
                    "export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(value: S): Self fails NumericConversionError [pure, noalloc]; }"
                | IteratorProtocol -> "export interface Iterator { func Next(change self): i32; }"
                | DischargeProtocol ->
                    "@default_noop export interface Discharge[T] { func Discharge(take value: T) [noalloc, no_panic, no_trap]; }"
                | EqProtocol -> eq
                | HashProtocol ->
                    $"{typeDeclaration HashStateType} {eq} export interface Hash requires Self: Eq {{ func Hash(self, state: HashState): HashState [pure, noalloc]; }}"
                | OrdProtocol ->
                    $"{typeDeclaration OrderingType} {eq} export interface Ord requires Self: Eq {{ func Compare(self, other: Self): Ordering [pure, noalloc]; }}"
                | TextWriterProtocol ->
                    "export interface TextWriter { type Error; func Write(change self, text: StringView) fails Self.Error; }"
                | DisplayFormatProtocol ->
                    "export interface TextWriter { type Error; func Write(change self, text: StringView) fails Self.Error; } export interface DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter; }"

            let parts = (AuthenticatedProtocolIdentity.stableKey identity).Split('/')
            parts[0], $"module {parts[1]}; {declarations} {counterfeit}"
        | other -> failwithf "%A has no canonical declaring source" other

    let canonicalHir context row =
        let package, source = canonicalSource row

        source
        |> Helpers.parse
        |> Binding.bindPackageModule package None None (Helpers.canonicalStdAuthority package) context
        |> Helpers.get
        |> fun bound -> Hir.lower { Module = bound; Main = None }

    let executableHir context =
        let builtins = Helpers.builtins context

        Helpers.parse
            "module Main; interface Counterfeit { func Value(self): i32; } export func Main(): i32 { return 42; }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower

    let forgedHirType (typeId: TypeId) : HirTypeDefinition =
        { TypeId = typeId
          Name = "Forged"
          Kind = HirStruct
          Representation = None
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          MoveOnlyRoot = false
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          EmptyCaseUpdateEligible = false
          Fields = []
          Cases = []
          FiniteScalar = None }

    let forgedMirType (typeId: TypeId) : MirTypeDefinition =
        { TypeId = typeId
          Name = "Forged"
          Kind = MirStruct
          Representation = None
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          MoveOnlyRoot = false
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          EmptyCaseUpdateEligible = false
          Fields = []
          Cases = []
          FiniteScalar = None }

    let expectRejected (code: string) what (result: Result<'value, string>) =
        match result with
        | Error message -> Assert.True(message.StartsWith code, $"{what}: {message}")
        | Ok _ -> failwithf "%s was admitted" what

    let expectRejectedAny (codes: string list) what (result: Result<'value, string>) =
        match result with
        | Error message -> Assert.True(codes |> List.exists (fun code -> message.StartsWith code), $"{what}: {message}")
        | Ok _ -> failwithf "%s was admitted" what

    let emitResult input =
        let path =
            Path.Combine(Path.GetTempPath(), $"buk-primitive-forgery-{Guid.NewGuid():N}.bki")

        try
            Projection.emit ProjectionFixture.trust path input |> Result.map ignore
        finally
            if File.Exists path then
                File.Delete path

    let expectProjectionRefused (expected: string) what input =
        match emitResult input with
        | Error(VerificationFailed message) -> Assert.True(message.Contains expected, $"{what}: {message}")
        | other -> failwithf "%s reached projection: %A" what other

[<Trait("Category", "PrimitiveForgery")>]
type PrimitiveForgeryBreadthTests() =
    static member Identities: obj array seq =
        PrimitiveForgery.rows |> Seq.map (fun (key, _) -> [| box key |])

    [<Theory;
      MemberData(nameof PrimitiveForgeryBreadthTests.Identities);
      Trait("Category", "HIR");
      HostileTestId("HIR-PRIMITIVE-IDENTITY-FORGERY");
      PrimitiveIdentityEvidence("hir-forgery-denial", "HIR-PRIMITIVE-IDENTITY-FORGERY")>]
    member _.``HIR refuses a forged primitive identity whose genuine twin verifies``(key: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let executable = PrimitiveForgery.executableHir context
        Hir.verify builtins executable |> Helpers.get |> ignore

        let rec forge row =
            match row with
            | BuiltinTypeRow identity ->
                // Invariant HIR011: a builtin TypeId is minted only by SemanticContext builtins. The
                // forged definition is declared by module Main, so only the identity is wrong.
                let typeId = BuiltinTypes.id builtins identity

                Hir.verify
                    builtins
                    { executable with
                        Types = executable.Types @ [ PrimitiveForgery.forgedHirType typeId ]
                        TypeModules = executable.TypeModules |> Map.add typeId "Main" }
                |> PrimitiveForgery.expectRejected "HIR011 duplicate type identity" key
            | BuiltinProtocolRow identity ->
                match PrimitiveForgery.resolve identity with
                | Some resolved -> forge resolved
                | None ->
                    // Invariant HIR011: the allocator interface ID is reserved for the builtin protocol.
                    let counterfeit = executable.Interfaces |> List.last

                    Hir.verify
                        builtins
                        { executable with
                            Interfaces =
                                executable.Interfaces
                                @ [ { counterfeit with
                                        InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId } ] }
                    |> PrimitiveForgery.expectRejected "HIR011 duplicate type identity" key
            | AuthenticatedTypeRow identity ->
                // Invariant HIR055: an authenticated type is bound only by its canonical declaration.
                let hir = PrimitiveForgery.canonicalHir context row
                Assert.True(hir.AuthenticatedTypes.ContainsKey identity)
                Hir.verifyLibrary builtins hir |> Helpers.get |> ignore

                let forged =
                    { hir with
                        AuthenticatedTypes = hir.AuthenticatedTypes |> Map.add identity builtins.I32 }

                Hir.verifyLibrary builtins forged
                |> PrimitiveForgery.expectRejected "HIR055" key

                Hir.extendPrimitiveAuthority forged
                |> PrimitiveForgery.expectRejected "HIR055" key
            | AuthenticatedProtocolRow identity ->
                // Invariant HIR055: an authenticated protocol is bound only by its canonical interface.
                let hir = PrimitiveForgery.canonicalHir context row
                Assert.True(hir.AuthenticatedProtocols.ContainsKey identity)
                Hir.verifyLibrary builtins hir |> Helpers.get |> ignore
                let counterfeit = hir.Interfaces |> List.last

                let forged =
                    { hir with
                        AuthenticatedProtocols = hir.AuthenticatedProtocols |> Map.add identity counterfeit.InterfaceId }

                Hir.verifyLibrary builtins forged
                |> PrimitiveForgery.expectRejected "HIR055" key

                Hir.extendPrimitiveAuthority forged
                |> PrimitiveForgery.expectRejected "HIR055" key
            | TrustedRow primitive ->
                // Invariant HIR055/HIR080/HIR081: a primitive marker needs an exact trusted grant.
                let stamp (body: HirBody) =
                    match PrimitiveForgery.marker primitive with
                    | CompilerMarker value ->
                        { body with
                            CompilerPrimitive = Some value }
                    | ConcurrencyMarker value ->
                        { body with
                            ConcurrencyPrimitive = Some value }
                    | LinkMarker value ->
                        { body with
                            RuntimeLinkRole = Some value }

                Hir.verify
                    builtins
                    { executable with
                        Bodies = executable.Bodies |> List.map stamp }
                |> PrimitiveForgery.expectRejectedAny [ "HIR055"; "HIR080"; "HIR081" ] key

        forge (PrimitiveForgery.row key)

    [<Theory;
      MemberData(nameof PrimitiveForgeryBreadthTests.Identities);
      Trait("Category", "MIR");
      HostileTestId("MIR-PRIMITIVE-IDENTITY-FORGERY");
      PrimitiveIdentityEvidence("mir-forgery-denial", "MIR-PRIMITIVE-IDENTITY-FORGERY")>]
    member _.``MIR refuses a forged primitive identity whose genuine twin is admitted``(key: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        // The genuine twin goes through the same probe with an identity forge, so a probe that
        // refuses every body cannot pass the row.
        let probe (generic: MirBody<SemanticGenericState>) forge =
            Assert.Equal(Ok(), Pipeline.tryAdmitSemanticGenericUnchecked id generic)
            Pipeline.tryAdmitSemanticGenericUnchecked forge generic

        let executable () =
            PrimitiveForgery.executableHir context
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let library row =
            PrimitiveForgery.canonicalHir context row
            |> Hir.verifyLibrary builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rec forge row =
            match row with
            | BuiltinTypeRow identity ->
                // Invariant MIR019 (the MIR mirror of HIR011): a builtin TypeId is minted only by
                // the builtins, never by a type definition.
                let typeId = BuiltinTypes.id builtins identity

                probe (executable ()) (fun body ->
                    { body with
                        Types = body.Types @ [ PrimitiveForgery.forgedMirType typeId ] })
                |> PrimitiveForgery.expectRejected
                    $"MIR019 type definition Forged (type#{TypeId.value typeId}) carries the builtin type identity {BuiltinTypeIdentity.name identity}"
                    key

                // The same identity minted through a type application, whose materialized
                // definition takes the application's TypeId (review F1), in a generic program.
                let generic =
                    Helpers.parse
                        "module Main; struct Wrap[T] { V: T; } export func Main(): i32 { let w = Wrap[i32] { V: 42 }; return w.V; }"
                    |> Binding.bindModule context
                    |> Result.bind (EntryPoint.validateExecutable builtins)
                    |> Helpers.get
                    |> Hir.lower
                    |> Hir.verify builtins
                    |> Helpers.get
                    |> Pipeline.lower builtins

                probe generic (fun body ->
                    { body with
                        TypeApplications =
                            body.TypeApplications
                            @ [ { TypeId = typeId
                                  TemplateTypeId = builtins.Box
                                  Arguments = [ builtins.I32 ]
                                  FieldIds = []
                                  CaseIds = []
                                  Concrete = true } ] })
                |> PrimitiveForgery.expectRejected
                    $"MIR019 type application (type#{TypeId.value typeId}) carries the builtin type identity {BuiltinTypeIdentity.name identity}"
                    key
            | BuiltinProtocolRow identity ->
                match PrimitiveForgery.resolve identity with
                | Some resolved -> forge resolved
                | None ->
                    // Invariant MIR063: interface identities are part of the authenticated MIR
                    // authority, so relabelling the counterfeit interface (in place, nothing else
                    // changes) with the reserved Allocator protocol identity breaks the seal before
                    // any structural check runs. MIR needs no separate reservation rule.
                    probe (executable ()) (fun body ->
                        let counterfeit = body.Interfaces |> List.last

                        { body with
                            Interfaces =
                                (body.Interfaces |> List.filter ((<>) counterfeit))
                                @ [ { counterfeit with
                                        InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId } ] })
                    |> PrimitiveForgery.expectRejected "MIR063 boundary event effect authority mismatch" key
            | AuthenticatedTypeRow identity ->
                // Invariant MIR063: authenticated types are part of the authenticated MIR authority.
                probe (library row) (fun body ->
                    { body with
                        AuthenticatedTypes = body.AuthenticatedTypes |> Map.add identity builtins.I32 })
                |> PrimitiveForgery.expectRejected "MIR063" key
            | AuthenticatedProtocolRow identity ->
                let generic = library row

                probe generic (fun body ->
                    let counterfeit = body.Interfaces |> List.last

                    { body with
                        AuthenticatedProtocols =
                            body.AuthenticatedProtocols |> Map.add identity counterfeit.InterfaceId })
                |> PrimitiveForgery.expectRejected "MIR063" key
            | TrustedRow primitive ->
                // Invariant MIR063: a primitive marker is part of the authenticated function authority.
                probe (executable ()) (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                match PrimitiveForgery.marker primitive with
                                | CompilerMarker value ->
                                    { function' with
                                        CompilerPrimitive = Some value }
                                | ConcurrencyMarker value ->
                                    { function' with
                                        ConcurrencyPrimitive = Some value }
                                | LinkMarker value ->
                                    { function' with
                                        RuntimeLinkRole = Some value }) })
                |> PrimitiveForgery.expectRejected "MIR063" key

        forge (PrimitiveForgery.row key)

    [<Theory;
      MemberData(nameof PrimitiveForgeryBreadthTests.Identities);
      Trait("Category", "Projection");
      HostileTestId("PROJ-PRIMITIVE-IDENTITY-FORGERY");
      PrimitiveIdentityEvidence("projection-forgery-denial", "PROJ-PRIMITIVE-IDENTITY-FORGERY")>]
    member _.``a projected descriptor refuses a forged primitive identity whose genuine twin emits``(key: string) =
        let fixture () = ProjectionFixture.input ()

        // The genuine twin of the fixture rows: the same input, unforged, emits.
        let twin () =
            Assert.Equal(Ok(), PrimitiveForgery.emitResult (fixture ()))

        let mapDeclaration target update (input: ProjectionInput) =
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = target then
                            update declaration
                        else
                            declaration) }

        let forgedKey (protocolKey: string) (input: ProjectionInput) =
            let template =
                input.Declarations
                |> List.find (_.DeclarationKey >> (=) ProjectionFixture.iterator)

            { input with
                Declarations =
                    input.Declarations
                    @ [ { template with
                            DeclarationKey = ProjectionFixture.key protocolKey
                            Name = "Forged" } ] }

        match PrimitiveForgery.row key with
        | BuiltinTypeRow _ ->
            // Invariant BKI201: a `buk.builtin` key is compiler-reserved, never a published declaration.
            twin ()

            fixture ()
            |> mapDeclaration ProjectionFixture.cell (fun declaration ->
                { declaration with
                    DeclarationKey = ProjectionFixture.key key })
            |> PrimitiveForgery.expectProjectionRefused "BKI201" key
        | BuiltinProtocolRow _
        | AuthenticatedProtocolRow _ ->
            // Invariant BKI201: a declaration key lies inside its own module identity, so no package
            // publishes a protocol key (buk.protocol or a canonical Std interface) it does not own.
            twin ()

            fixture ()
            |> forgedKey key
            |> PrimitiveForgery.expectProjectionRefused "BKI201 declaration is outside its module identity" key
        | AuthenticatedTypeRow identity as row ->
            // Invariant BKI201: an authenticated type publishes exactly its canonical shape.
            let context = SemanticContext.create ()
            let builtins = SemanticContext.builtins context
            let package, source = PrimitiveForgery.canonicalSource row
            let name = (AuthenticatedTypeIdentity.stableKey identity).Split('/')[3]

            let projected =
                source
                |> Helpers.parse
                |> Binding.bindPackageModule package None None (Helpers.canonicalStdAuthority package) context
                |> ProjectionFixture.get
                |> fun bound ->
                    Service.projectPackageInterface
                        (ProjectionFixture.key package)
                        ProjectionFixture.cohort
                        builtins
                        bound
                        []
                        None
                        None
                |> ProjectionFixture.get

            Assert.Equal(Ok(), PrimitiveForgery.emitResult projected)

            { projected with
                Declarations =
                    projected.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration type' when declaration.Name = name ->
                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { type' with
                                            MoveOnlyRoot = not type'.MoveOnlyRoot } }
                        | _ -> declaration) }
            |> PrimitiveForgery.expectProjectionRefused $"BKI201 invalid typed declaration shape: {name}" key
        | TrustedRow primitive ->
            // Invariant: a primitive marker publishes only on a declaration with that primitive's
            // exact contract. The base declaration is one whose shape the primitive excludes: the
            // conformance member `Next(change self)` for free-function primitives, the free function
            // `Map()` for receiver primitives.
            twin ()
            let marker = PrimitiveForgery.marker primitive

            let target =
                match marker with
                | ConcurrencyMarker(MutexAcquire | MutexScopedAcquire | RwLockReadAcquire | RwLockWriteAcquire | RwLockScopedReadAcquire | RwLockScopedWriteAcquire | RuntimeScopeSpawn | StructuredChildStart | LockGuardRelease | RetainedCallbackFinish) ->
                    ProjectionFixture.map
                | ConcurrencyMarker(RuntimeHostEntry | RetainedCallbackStart | StructuredCallbackScope)
                | CompilerMarker _
                | LinkMarker _ -> ProjectionFixture.next

            fixture ()
            |> mapDeclaration target (fun declaration ->
                match declaration.Shape with
                | FunctionDeclaration contract ->
                    { declaration with
                        Shape =
                            FunctionDeclaration(
                                match marker with
                                | CompilerMarker value ->
                                    { contract with
                                        CompilerPrimitive = Some value }
                                | ConcurrencyMarker value ->
                                    { contract with
                                        ConcurrencyPrimitive = Some value }
                                | LinkMarker value ->
                                    { contract with
                                        RuntimeLinkRole = Some value }
                            ) }
                | _ -> failwith "expected a callable declaration")
            |> PrimitiveForgery.expectProjectionRefused "invalid callable contract" key

/// The genuine SplitBoth library of T5.3: a Disjoint-publishing producer, its consumer (42) and
/// its violating consumer (SEM202), shared by the trust-boundary tests.
module internal SplitBothLibrary =
    let library (second: int) =
        "module Split.Model; export struct Cell { Value: i32; } export struct Holder { Values: [Cell; 2]; } export view struct SplitView { Left: MutView[Cell]; Right: MutView[Cell]; } export func SplitBoth(change holder: Holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked("
        + string second
        + ") { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; }"

    let consumer =
        "module Main; import Split.Model.{Cell,Holder,SplitBoth}; export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let split = SplitBoth(change holder); return split.Left.Value + split.Right.Value; }"

    // Reads the holder while the split views are live: SEM202, in source and source-free.
    let violating =
        "module Main; import Split.Model.{Cell,Holder,SplitBoth}; export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 1 }, Cell { Value: 2 }] }; let split = SplitBoth(change holder); let first = holder.Values[0].Value; return split.Left.Value + split.Right.Value + first; }"

    let package (second: int) =
        let root = Helpers.tempKernelSourcePackage consumer
        let directory = Path.Combine(root, "split")
        Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore
        let source = Path.Combine(directory, "src", "model.buk")
        File.WriteAllText(source, library second)

        File.WriteAllText(
            Path.Combine(directory, "buk.toml"),
            "[package]\nname = \"splitmodel\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        File.AppendAllText(Path.Combine(root, "buk.toml"), "split = { path = \"split\" }\n")

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        root, source

// BORROW-QUALIFY-001 T5.3: the two `Disjoint` pins of the FN7 trust boundary (language/borrowing.md).
// A published `disjoint(result.Left, result.Right)` is producer-trusted: its producer must prove it
// when the library is built (BorrowExports.disjointAuthenticated, MIR061), and a source-free
// consumer relies on the published fact without the library's source.
[<Trait("Category", "PrimitiveForgery")>]
type DisjointTrustBoundaryTests() =
    let consumer = SplitBothLibrary.consumer
    let violating = SplitBothLibrary.violating
    let package = SplitBothLibrary.package

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Disjoint positive: a source-deleted SplitBoth library is accepted source-free and runs``() =
        let root, source = package 1
        let manifest = Path.Combine(root, "buk.toml")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // The same program under the runtime memory-error oracle.
        let instrumented =
            Service.buildWithOptionsFor
                (BuildRequest.ofProcess ()
                 |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1")
                { Inspect = false }
                "baseline"
                manifest
                (Path.Combine(root, "oracle"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run instrumented.ExecutablePath)

        File.Delete source
        File.Delete(Path.Combine(root, "src", "main.buk"))
        Assert.False(File.Exists source)

        let host = Target.admittedHost () |> Helpers.get

        let bundle =
            [ StableKey.create "splitmodel" |> Helpers.get, Path.Combine(output, "splitmodel.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        // The published fact keeps the holder's loan: the violating consumer is still SEM202.
        match
            Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes violating) bundle
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | result -> failwithf "source-free SplitBoth lost the holder loan: %A" result

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Disjoint negative: an overlapping-result producer is refused when the library is built``() =
        let root, _ = package 0

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Ok _ -> failwith "a library declaring Disjoint over one element was built"
        | Error failure ->
            let text = sprintf "%A" failure

            Assert.True(
                text.Contains "MIR061"
                && text.Contains "declared Disjoint is not produced by distinct exclusive loans",
                text
            )

    // BORROW-QUALIFY-001 T5.2 (review F3, narrowed under BP-R162): the borrow-fact descriptor
    // mutations of the genuine SplitBoth library. Each mutated `.bki` is refused when a source-free
    // consumer loads it, while the unmodified twin runs 42 natively and in a poison-quarantine-v1
    // build, runs 42 source-free and still rejects its violating consumer. Structural edits of a
    // published relation under the trusted signer (outside-signature and unknown-path `Disjoint`
    // places, row F3s) are TrustBoundaryTests.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``Disjoint descriptor mutations of the SplitBoth library are refused while its twin runs``() =
        let root, source = package 1
        let manifest = Path.Combine(root, "buk.toml")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let instrumented =
            Service.buildWithOptionsFor
                (BuildRequest.ofProcess ()
                 |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1")
                { Inspect = false }
                "baseline"
                manifest
                (Path.Combine(root, "oracle"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run instrumented.ExecutablePath)

        File.Delete source
        File.Delete(Path.Combine(root, "src", "main.buk"))
        let host = Target.admittedHost () |> Helpers.get
        let genuine = Path.Combine(output, "splitmodel.bki")

        let bundle (library: string) =
            [ StableKey.create "splitmodel" |> Helpers.get, library, true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compile (library: string) (fileId: int) (text: string) =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create fileId)
                (Encoding.UTF8.GetBytes text)
                (bundle library)

        // The genuine twin: accepted source-free and runs; its violating consumer is still SEM202.
        let compiled = compile genuine 1 consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile genuine 2 violating with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | result -> failwithf "the genuine twin lost the holder loan: %A" result

        let mutated name (bytes: byte array) =
            let directory = Path.Combine(root, "mutated-" + name)
            Directory.CreateDirectory directory |> ignore
            let path = Path.Combine(directory, "splitmodel.bki")
            File.WriteAllBytes(path, bytes)
            path

        // Every mutation row runs; the failures are reported together.
        let problems = ResizeArray<string>()

        let refused name expected (library: string) =
            match compile library 3 consumer with
            | Ok _ -> problems.Add $"{name}: a mutated SplitBoth descriptor was loaded"
            | Error failure ->
                let text = sprintf "%A" failure

                if not (text.Contains(expected: string)) then
                    problems.Add $"{name}: {text}"

        // Invariant: every section is bound to the signed manifest by its hash. One changed byte
        // of a published relation section (the borrow facts, `relations/<hash>`) is refused
        // before any fact is read: as is (the directory hash no longer matches), and with the
        // directory hash rewritten to match (the signed manifest no longer matches).
        let relationSections =
            let bytes = File.ReadAllBytes genuine
            let count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4))
            let mutable cursor = 12

            [ for _ in 1..count do
                  let nameLength =
                      int (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor, 2)))

                  let name = Encoding.UTF8.GetString(bytes, cursor + 2, nameLength)
                  cursor <- cursor + 2 + nameLength + 8 + 4 + 64

                  if name.StartsWith("relations/", StringComparison.Ordinal) then
                      name ]

        Assert.NotEmpty relationSections

        // The relation sections SplitBoth's own contract names: the consumer demands these. Other
        // relation sections are verified only when demanded (lazy admission,
        // ImportAdmissionTests), so an unread one never supplies a fact.
        let demanded =
            Projection.readImage genuine
            |> Result.bind (fun image ->
                Projection.admissionInputs
                    (CompilationHost.projectionTrust ())
                    (StableKey.create "splitmodel" |> Helpers.get)
                    CompilationHost.projectionCohort
                    image
                |> Projection.admit)
            |> Result.map Projection.consume
            |> Helpers.get
            |> Projection.declarations
            |> List.filter (fun declaration -> declaration.Name = "SplitBoth")
            |> List.collect _.Relations
            |> List.map (fun hash -> "relations/" + ContentHash.value hash)
            |> Set.ofList

        Assert.NotEmpty demanded
        Assert.True(Set.isSubset demanded (Set.ofList relationSections))

        for section in relationSections do
            let path =
                mutated ("byte-edit-" + string (abs (section.GetHashCode()))) (File.ReadAllBytes genuine)

            let oldHash, newHash =
                ProjectionFixture.rewriteSection path section (fun bytes ->
                    bytes[0] <- bytes[0] ^^^ 1uy
                    bytes)

            // The directory now names the changed hash, which the signed manifest does not.
            refused
                ("relation byte-edit, signed manifest " + section)
                "BKI302 manifest/directory references differ"
                path

            File.ReadAllBytes path
            |> ProjectionFixture.replaceAscii newHash oldHash
            |> fun bytes -> File.WriteAllBytes(path, bytes)

            // The directory and manifest agree, but the bytes no longer hash to the relation's
            // content identity: refused when the consumer reads SplitBoth's relation.
            if demanded.Contains section then
                refused ("relation byte-edit, section hash " + section) "BKI201 invalid relation companion" path

        // Invariant BKI404: a bundle resealed by a signer the consumer does not trust is refused,
        // whatever its sections claim.
        let attacker, _ = ProjectionAuthority.createEphemeral ()

        let resealed =
            Projection.readImage genuine
            |> Result.bind (Projection.reseal attacker)
            |> Helpers.get
            |> Projection.imageBytes

        refused "attacker signer" "BKI404" (mutated "attacker" resealed)
        Assert.True(problems.Count = 0, String.concat "; " problems)

        // Invariant: a published relation is decoded only through RelationDescriptor.create
        // (ProjectionEncoding), which refuses a Disjoint whose places overlap and a Disjoint over
        // a parameter outside the signature, so no such fact reaches a consumer.
        let left = { Root = ResultRoot; Path = [ "Left" ] }

        match RelationDescriptor.create [ Disjoint(left, { Root = ResultRoot; Path = [] }) ] with
        | Error problems ->
            Assert.Contains(
                problems,
                fun problem ->
                    match problem with
                    | ContradictoryBoundaryDisjoint _ -> true
                    | _ -> false
            )
        | Ok _ -> failwith "a contradictory Disjoint was constructed"

        match RelationDescriptor.create [ Disjoint(left, { Root = ParameterRoot -1; Path = [] }) ] with
        | Error problems -> Assert.Contains(InvalidBoundaryParameter -1, problems)
        | Ok _ -> failwith "a Disjoint over a parameter outside the signature was constructed"
