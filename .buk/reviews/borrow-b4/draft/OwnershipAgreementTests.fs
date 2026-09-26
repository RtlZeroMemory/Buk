// DRAFT (BORROW-B4 phase 1): written against the API PLAN.md names; phase 2 moves it to
// tests/Buk.Tests/, adds it to the fsproj and a test-affinity rule, and adjusts names.
//
// What this file is:
// Semantic-agreement tests for the one ownership catalog and the one primitive-effect table (BA4).
// What it does:
// Checks that the builtin ownership table covers every builtin identity, that the binder, HIR and MIR
// type-kind adapters map every kind to the same ownership representation, and that the three operator
// adapters give every operator the same primitive effect.
// Why and how:
// Each layer keeps its own IR, so its adapter is explicit; these tests pair the isomorphic union cases
// by name (reflection is test-only, NR1 binds compiler code) so a new case without agreement fails here.
namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Microsoft.FSharp.Reflection
open Xunit

[<Trait("Slice", "semantics")>]
type OwnershipAgreementTests() =
    static let payloadType = TypeId.create 100
    static let storageType = TypeId.create 101

    // Sample payloads by field type: the adapters decide by case, never by payload value.
    static let sample (field: System.Reflection.PropertyInfo) : obj =
        let t = field.PropertyType

        if t = typeof<TypeId> then box payloadType
        elif t = typeof<TypeId list> then box [ payloadType; storageType ]
        elif t = typeof<ConstantExtent> then box (KnownExtent 4UL)
        elif t = typeof<InterfaceId> then box (InterfaceId.create 7)
        elif t = typeof<CCallingConvention> then box C
        elif t = typeof<CPointerKind> then box ReadPointer
        else Unchecked.defaultof<obj>

    // Every case of a kind union, with RawPointer expanded over each pointer kind.
    static let cases<'kind> (prefix: string) (suffix: string) =
        FSharpType.GetUnionCases typeof<'kind>
        |> Array.toList
        |> List.collect (fun case' ->
            let name = case'.Name.Substring(prefix.Length)
            let name = if suffix <> "" && name.EndsWith suffix then name.Substring(0, name.Length - suffix.Length) else name
            let fields = case'.GetFields()

            if fields |> Array.exists (fun field -> field.PropertyType = typeof<CPointerKind>) then
                FSharpType.GetUnionCases typeof<CPointerKind>
                |> Array.toList
                |> List.map (fun pointer ->
                    let pointerValue = FSharpValue.MakeUnion(pointer, [||])

                    let values =
                        fields
                        |> Array.map (fun field -> if field.PropertyType = typeof<CPointerKind> then pointerValue else sample field)

                    $"{name}:{pointer.Name}", FSharpValue.MakeUnion(case', values) :?> 'kind)
            else
                [ name, FSharpValue.MakeUnion(case', fields |> Array.map sample) :?> 'kind ])
        |> Map.ofList

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``every builtin identity has one ownership class``() =
        for identity, spelling in BuiltinTypeIdentity.all do
            // The match is exhaustive in the compiler; this pins the classes the audit named.
            let ownership = OwnershipObligations.builtinOwnership identity

            match identity with
            | BuiltinTypeIdentity.MutView
            | BuiltinTypeIdentity.MutableSpan -> Assert.Equal(BuiltinOwnership.WriteToken, ownership)
            | BuiltinTypeIdentity.Atomic
            | BuiltinTypeIdentity.Out
            | BuiltinTypeIdentity.OutPtr
            | BuiltinTypeIdentity.Uninit -> Assert.Equal(BuiltinOwnership.MoveOnlyValue, ownership)
            | BuiltinTypeIdentity.Box
            | BuiltinTypeIdentity.List
            | BuiltinTypeIdentity.OwnedArray -> Assert.Equal(BuiltinOwnership.StorageOwner, ownership)
            | BuiltinTypeIdentity.Shared
            | BuiltinTypeIdentity.Weak -> Assert.Equal(BuiltinOwnership.SharedClaim, ownership)
            | BuiltinTypeIdentity.View
            | BuiltinTypeIdentity.Span
            | BuiltinTypeIdentity.Ptr
            | BuiltinTypeIdentity.MutPtr
            | BuiltinTypeIdentity.NullablePtr
            | BuiltinTypeIdentity.NullableMutPtr -> Assert.Equal(BuiltinOwnership.CopyView, ownership)
            | _ -> Assert.True(ownership <> BuiltinOwnership.WriteToken, spelling)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the copy scalar set is the scalar identities of the table``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let expected =
            [ builtins.I8; builtins.I16; builtins.I32; builtins.I64; builtins.ISize
              builtins.U8; builtins.U16; builtins.U32; builtins.U64; builtins.USize
              builtins.Bool; builtins.Rune; builtins.Unit; builtins.StringView; builtins.AllocError
              builtins.CVoid; builtins.CChar; builtins.CSChar; builtins.CUChar; builtins.CShort
              builtins.CUShort; builtins.CInt; builtins.CUInt; builtins.CLong; builtins.CULong
              builtins.CLongLong; builtins.CULongLong; builtins.CSize; builtins.CSSize; builtins.CFloat
              builtins.CDouble; builtins.CWChar; builtins.CBool ]
            |> Set.ofList

        for identity, _ in BuiltinTypeIdentity.all do
            let typeId = BuiltinTypes.id builtins identity
            Assert.Equal(expected.Contains typeId, OwnershipObligations.isCopyScalar builtins typeId)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``binder, HIR and MIR kinds map to one ownership representation``() =
        let semantic = cases<SemanticTypeKind> "" "Type"
        let hir = cases<HirTypeKind> "Hir" ""
        let mir = cases<MirTypeKind> "Mir" ""

        Assert.Equal<string list>(semantic.Keys |> Seq.toList, hir.Keys |> Seq.toList)
        Assert.Equal<string list>(semantic.Keys |> Seq.toList, mir.Keys |> Seq.toList)

        for KeyValue(name, kind) in semantic do
            for inlineOpaque in [ false; true ] do
                let expected = TypeDefinitions.ownershipRepresentation kind inlineOpaque
                Assert.True((expected = HirTypeDefinition.ownershipRepresentation hir[name] inlineOpaque), $"HIR {name}")
                Assert.True((expected = MirFacts.ownershipRepresentation mir[name] inlineOpaque), $"MIR {name}")

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``binder, HIR and MIR operators have one primitive effect``() =
        let operators<'op> prefix =
            FSharpType.GetUnionCases typeof<'op>
            |> Array.toList
            |> List.map (fun case' ->
                case'.Name.Substring(String.length prefix),
                FSharpValue.MakeUnion(case', case'.GetFields() |> Array.map sample) :?> 'op)
            |> Map.ofList

        let boundBinary = operators<BoundBinaryOperator> "Bound"
        let hirBinary = operators<HirBinaryOperator> "Hir"
        let mirBinary = operators<MirBinaryOperator> "Mir"

        for KeyValue(name, operation) in boundBinary do
            let expected = BoundOperation.binaryEffect operation
            Assert.Equal(expected, HirOperation.binaryEffect hirBinary[name])
            // MIR lowers `or` to control flow and has no MirOr.
            match Map.tryFind name mirBinary with
            | Some mirOperation -> Assert.Equal(expected, MirOperation.binaryEffect mirOperation)
            | None -> Assert.Equal("Or", name)

        let boundUnary = operators<BoundUnaryOperator> "Bound"
        let hirUnary = operators<HirUnaryOperator> "Hir"
        let mirUnary = operators<MirUnaryOperator> "Mir"

        for KeyValue(name, operation) in boundUnary do
            let expected = BoundOperation.unaryEffect operation
            Assert.Equal(expected, HirOperation.unaryEffect hirUnary[name])
            Assert.Equal(expected, MirOperation.unaryEffect mirUnary[name])

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the operators the audit found disagreeing have one answer``() =
        // BitNot is total (H-24); GetDisjointMut, a runtime fixed-array index and a span
        // prefix may panic (bounds); addition may panic (overflow).
        Assert.False(PrimitiveEffect.mayPanic (BoundOperation.unaryEffect BoundBitNot))
        Assert.True(PrimitiveEffect.mayPanic (BoundOperation.binaryEffect BoundMutableSpanGetDisjointMut))
        Assert.True(PrimitiveEffect.mayPanic (BoundOperation.binaryEffect BoundFixedArrayIndex))
        Assert.True(PrimitiveEffect.mayPanic (BoundOperation.binaryEffect BoundSpanPrefix))
        Assert.True(PrimitiveEffect.mayPanic (BoundOperation.binaryEffect BoundAdd))
        Assert.False(PrimitiveEffect.mayPanic (BoundOperation.binaryEffect BoundBitAnd))
