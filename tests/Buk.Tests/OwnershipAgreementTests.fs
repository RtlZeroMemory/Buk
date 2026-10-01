// What this file is:
// Semantic-agreement tests for the one ownership catalog and the one primitive-effect table (BA4).
// What it does:
// Checks that the builtin ownership table covers every builtin identity, that the binder, HIR and MIR
// type-kind adapters map every kind to the same ownership representation, that the Copy and cleanup
// shapes state the accepted answers (SmallList, views, `[T; 0]`, the named unknown policy), and that
// the three operator adapters give every operator the same primitive effect.
// Why and how:
// Each layer keeps its own IR, so its adapter is explicit; these tests pair the isomorphic union cases
// by name (reflection is test-only, NR1 binds compiler code) so a new case without agreement fails here.
namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Microsoft.FSharp.Reflection
open Xunit

[<AutoOpen>]
module private OwnershipAgreementFixtures =
    let payloadType = TypeId.create 100
    let storageType = TypeId.create 101

    // Sample payloads by field type: the adapters decide by case, never by payload value.
    let sample (field: System.Reflection.PropertyInfo) : obj =
        let t = field.PropertyType

        if t = typeof<TypeId> then
            box payloadType
        elif t = typeof<TypeId list> then
            box [ payloadType; storageType ]
        elif t = typeof<ConstantExtent> then
            box (KnownExtent 4UL)
        elif t = typeof<InterfaceId> then
            box (InterfaceId.create 7)
        elif t = typeof<CCallingConvention> then
            box C
        elif t = typeof<CPointerKind> then
            box ReadPointer
        else
            Unchecked.defaultof<obj>

    // Every case of a kind union, with RawPointer expanded over each pointer kind.
    let cases<'kind> (prefix: string) (suffix: string) : Map<string, 'kind> =
        FSharpType.GetUnionCases typeof<'kind>
        |> Array.toList
        |> List.collect (fun case' ->
            let name = case'.Name.Substring(prefix.Length)

            let name =
                if suffix <> "" && name.EndsWith suffix then
                    name.Substring(0, name.Length - suffix.Length)
                else
                    name

            let fields = case'.GetFields()

            if fields |> Array.exists (fun field -> field.PropertyType = typeof<CPointerKind>) then
                FSharpType.GetUnionCases typeof<CPointerKind>
                |> Array.toList
                |> List.map (fun pointer ->
                    let pointerValue = FSharpValue.MakeUnion(pointer, [||])

                    let values =
                        fields
                        |> Array.map (fun field ->
                            if field.PropertyType = typeof<CPointerKind> then
                                pointerValue
                            else
                                sample field)

                    $"{name}:{pointer.Name}", FSharpValue.MakeUnion(case', values) :?> 'kind)
            else
                [ name, FSharpValue.MakeUnion(case', fields |> Array.map sample) :?> 'kind ])
        |> Map.ofList

    // A tiny catalog: 1 is a Copy scalar, 2 a MustDrop root, 3 a MoveOnly root; the
    // shapes of the other ids come from the catalog under test.
    let copyUnder bounds (shapes: Map<int, DispositionCopyShape<int>>) root =
        OwnershipObligations.isDispositionCopy
            bounds
            ((=) 1)
            (fun id ->
                match id with
                | 2 -> Some(DispositionAggregate(false, true, []))
                | 3 -> Some(DispositionAggregate(true, false, []))
                | _ -> Map.tryFind id shapes)
            root

    let builtinCopyShape identity payload =
        OwnershipObligations.copyShape false false [] (BuiltinRepresentation(identity, payload))

    // Every case of an operator union by its name without the layer prefix.
    let operators<'op> (prefix: string) : Map<string, 'op> =
        FSharpType.GetUnionCases typeof<'op>
        |> Array.toList
        |> List.map (fun case' ->
            case'.Name.Substring(String.length prefix),
            FSharpValue.MakeUnion(case', case'.GetFields() |> Array.map sample) :?> 'op)
        |> Map.ofList

[<Trait("Slice", "semantics")>]
type OwnershipAgreementTests() =
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``storage roots agree with the canonical ownership class in every layer``() =
        let semantic = cases<SemanticTypeKind> "" "Type"
        let mir = cases<MirTypeKind> "Mir" ""

        for KeyValue(name, kind) in semantic do
            let semanticRoot =
                OwnershipObligations.semanticRepresentation kind false
                |> OwnershipObligations.storageOwnerRoot

            let mirRoot =
                MirFacts.ownershipRepresentation mir[name] false
                |> OwnershipObligations.storageOwnerRoot

            Assert.Equal(semanticRoot, mirRoot)
            Assert.Equal(List.contains name [ "Box"; "List"; "OwnedArray" ], semanticRoot)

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
            [ builtins.I8
              builtins.I16
              builtins.I32
              builtins.I64
              builtins.ISize
              builtins.U8
              builtins.U16
              builtins.U32
              builtins.U64
              builtins.USize
              builtins.Bool
              builtins.Rune
              builtins.Unit
              builtins.StringView
              builtins.AllocError
              builtins.CVoid
              builtins.CChar
              builtins.CSChar
              builtins.CUChar
              builtins.CShort
              builtins.CUShort
              builtins.CInt
              builtins.CUInt
              builtins.CLong
              builtins.CULong
              builtins.CLongLong
              builtins.CULongLong
              builtins.CSize
              builtins.CSSize
              builtins.CFloat
              builtins.CDouble
              builtins.CWChar
              builtins.CBool ]
            |> Set.ofList

        for identity, _ in BuiltinTypeIdentity.all do
            let typeId = BuiltinTypes.id builtins identity
            Assert.Equal(expected.Contains typeId, OwnershipObligations.isCopyScalar builtins typeId)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``a SmallList is Copy exactly when its payload is Copy``() =
        let shapes payload =
            Map.ofList [ 10, builtinCopyShape BuiltinTypeIdentity.SmallList [ payload ] ]

        Assert.True(copyUnder CopyBounds.concrete (shapes 1) 10)
        Assert.False(copyUnder CopyBounds.concrete (shapes 2) 10)
        Assert.False(copyUnder CopyBounds.concrete (shapes 3) 10)
        // A type parameter payload is Copy only under a proven bound.
        Assert.False(copyUnder CopyBounds.concrete (shapes 50) 10)
        Assert.True(copyUnder (CopyBounds.proven (Set.singleton 50)) (shapes 50) 10)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``views spans and pointers are Copy and write tokens storage and claims are not``() =
        for identity in
            [ BuiltinTypeIdentity.View
              BuiltinTypeIdentity.Span
              BuiltinTypeIdentity.Ptr
              BuiltinTypeIdentity.MutPtr
              BuiltinTypeIdentity.NullablePtr
              BuiltinTypeIdentity.NullableMutPtr ] do
            // Whatever the payload: a read view is Copy even of a MustDrop value.
            Assert.True(
                copyUnder CopyBounds.concrete (Map.ofList [ 10, builtinCopyShape identity [ 2 ] ]) 10,
                $"{identity}"
            )

        for identity in
            [ BuiltinTypeIdentity.MutView
              BuiltinTypeIdentity.MutableSpan
              BuiltinTypeIdentity.Atomic
              BuiltinTypeIdentity.Out
              BuiltinTypeIdentity.Box
              BuiltinTypeIdentity.List
              BuiltinTypeIdentity.OwnedArray
              BuiltinTypeIdentity.Shared
              BuiltinTypeIdentity.Weak
              BuiltinTypeIdentity.Allocator
              BuiltinTypeIdentity.SmallListIterator ] do
            Assert.False(
                copyUnder CopyBounds.concrete (Map.ofList [ 10, builtinCopyShape identity [ 1 ] ]) 10,
                $"{identity}"
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``an empty fixed array is Copy and carries no obligation whatever its element``() =
        let copyShape length =
            OwnershipObligations.fixedArrayCopyShape (KnownExtent length) 2

        Assert.True(copyUnder CopyBounds.concrete (Map.ofList [ 10, copyShape 0UL ]) 10)
        Assert.False(copyUnder CopyBounds.concrete (Map.ofList [ 10, copyShape 2UL ]) 10)

        let requires length =
            OwnershipObligations.requiresCleanup
                UnknownHasNoCleanup
                ((=) 1)
                (fun id ->
                    match id with
                    | 2 -> Some(CleanupAggregate(true, []))
                    | 10 -> Some(OwnershipObligations.fixedArrayCleanupShape (KnownExtent length) 2)
                    | _ -> None)
                10

        Assert.False(requires 0UL)
        Assert.True(requires 3UL)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the unknown cleanup policy is named by the caller``() =
        let requires unknown =
            OwnershipObligations.requiresCleanup
                unknown
                ((=) 1)
                (fun id ->
                    if id = 10 then
                        Some(CleanupAggregate(false, [ 1; 50 ]))
                    else
                        None)
                10

        Assert.True(requires UnknownRequiresCleanup)
        Assert.False(requires UnknownHasNoCleanup)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the cleanup shapes carry payload obligations only through owning collections``() =
        let carries identity =
            OwnershipObligations.requiresCleanup
                UnknownHasNoCleanup
                ((=) 1)
                (fun id ->
                    match id with
                    | 2 -> Some(CleanupAggregate(true, []))
                    | 10 -> Some(OwnershipObligations.cleanupShape false [] (BuiltinRepresentation(identity, [ 2 ])))
                    | _ -> None)
                10

        for identity in
            [ BuiltinTypeIdentity.List
              BuiltinTypeIdentity.OwnedArray
              BuiltinTypeIdentity.SmallList
              BuiltinTypeIdentity.SmallListIterator
              BuiltinTypeIdentity.Shared
              BuiltinTypeIdentity.Weak ] do
            Assert.True(carries identity, $"{identity}")

        for identity in
            [ BuiltinTypeIdentity.View
              BuiltinTypeIdentity.Span
              BuiltinTypeIdentity.MutView
              BuiltinTypeIdentity.MutableSpan
              BuiltinTypeIdentity.Ptr
              BuiltinTypeIdentity.Atomic ] do
            Assert.False(carries identity, $"{identity}")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the materialized builtin root flags come from the table``() =
        for identity, spelling in BuiltinTypeIdentity.all do
            let expectedMoveOnly =
                match OwnershipObligations.builtinOwnership identity with
                | BuiltinOwnership.CopyScalar
                | BuiltinOwnership.CopyView
                | BuiltinOwnership.ErasedInterface -> false
                | _ -> true

            Assert.True((expectedMoveOnly = OwnershipObligations.builtinMoveOnlyRoot identity), spelling)

            Assert.True(
                (OwnershipObligations.builtinMustDropRoot identity = (identity = BuiltinTypeIdentity.Shared
                                                                      || identity = BuiltinTypeIdentity.Weak)),
                spelling
            )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``binder, HIR and MIR kinds map to one ownership representation``() =
        let semantic = cases<SemanticTypeKind> "" "Type"
        let hir = cases<HirTypeKind> "Hir" ""
        let mir = cases<MirTypeKind> "Mir" ""

        Assert.Equal<string list>(semantic.Keys |> Seq.toList, hir.Keys |> Seq.toList)
        Assert.Equal<string list>(semantic.Keys |> Seq.toList, mir.Keys |> Seq.toList)

        for KeyValue(name, kind) in semantic do
            for inlineOpaque in [ false; true ] do
                let expected = OwnershipObligations.semanticRepresentation kind inlineOpaque

                Assert.True(
                    (expected = HirTypeDefinition.ownershipRepresentation hir[name] inlineOpaque),
                    $"HIR {name}"
                )

                Assert.True((expected = MirFacts.ownershipRepresentation mir[name] inlineOpaque), $"MIR {name}")

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``binder, HIR and MIR operators have one primitive effect``() =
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
