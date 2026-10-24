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

    let mirOwnershipDefinition typeId moveOnly mustDrop members : MirTypeDefinition =
        { TypeId = typeId
          Name = "Ownership"
          Kind = MirStruct
          Representation = None
          Sealed = false
          InlineOpaque = false
          ModuleOwned = true
          MoveOnlyRoot = moveOnly
          MustDropRoot = mustDrop
          NoSendRoot = false
          NoSuspendRoot = false
          EmptyCaseUpdateEligible = false
          Fields =
            members
            |> List.mapi (fun index memberType ->
                { FieldId = FieldId.create index
                  Name = "member"
                  Type = memberType })
          Cases = []
          FiniteScalar = None }

    let mirBoundary definitions arrays : MirBoundaryTypeFacts =
        { Definitions = definitions
          TypeApplications = Map.empty
          ApplicationTemplates = Map.empty
          ConstructorTemplates = Map.empty
          Templates = Map.empty
          FixedArrays = arrays }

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
    static let borrowedBody () =
        let bound =
            Helpers.bind
                "module Main; @move_only struct Token { Value: i32; } func Read(token: Token): i32 { let alias = token; return alias.Value; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let program = Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Hir.value
        let body = program.Bodies |> List.find (fun body -> body.Name = "Read")
        let parameter = List.exactlyOne body.Parameters
        Assert.Equal(Look, parameter.Mode)

        let alias =
            body.Statements
            |> List.pick (function
                | HirLocalDeclaration(local, _, _, _) -> Some local
                | _ -> None)

        builtins, program.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList, body, parameter, alias

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR borrowed local facts preserve body and frozen environment distinctions``() =
        let builtins, definitions, body, parameter, alias = borrowedBody ()
        let full = Set.ofList [ parameter.LocalId; alias ]

        let check generic bounds builtins arrays definitions body expectedPattern expectedOwnership =
            Assert.Equal<Set<LocalId>>(
                expectedPattern,
                HirBorrowedFacts.borrowedPatternLocals
                    generic
                    bounds
                    builtins
                    arrays
                    definitions
                    Map.empty
                    (fun _ -> false)
                    body
            )

            Assert.Equal<Set<LocalId>>(
                expectedOwnership,
                HirBorrowedFacts.borrowedOwnershipLocals
                    generic
                    bounds
                    builtins
                    arrays
                    definitions
                    Map.empty
                    (fun _ -> false)
                    body
            )

            let query =
                HirBorrowedFacts.createQueries generic bounds builtins arrays definitions Map.empty (fun _ -> false)

            let product = query body
            Assert.Equal<Set<LocalId>>(expectedPattern, product.Pattern)
            Assert.Equal<Set<LocalId>>(expectedOwnership, product.Ownership)
            Assert.Same(product, query body)
            Assert.Same(product.Pattern, (query body).Pattern)
            Assert.Same(product.Ownership, (query body).Ownership)

        check Set.empty CopyBounds.concrete builtins Map.empty definitions body full full

        let changed =
            { body with
                Parameters = [ { parameter with Mode = Change } ] }

        check Set.empty CopyBounds.concrete builtins Map.empty definitions changed full (Set.singleton alias)

        check
            (Set.singleton parameter.Type)
            CopyBounds.concrete
            builtins
            Map.empty
            definitions
            changed
            Set.empty
            Set.empty

        check
            (Set.singleton parameter.Type)
            (CopyBounds.proven (Set.singleton parameter.Type))
            builtins
            Map.empty
            definitions
            body
            Set.empty
            Set.empty

        let copyDefinition =
            { definitions[parameter.Type] with
                MoveOnlyRoot = false
                MustDropRoot = false }

        let copyDefinitions = Map.add parameter.Type copyDefinition definitions
        check Set.empty CopyBounds.concrete builtins Map.empty copyDefinitions body Set.empty Set.empty
        check Set.empty CopyBounds.concrete builtins Map.empty definitions body full full

        // Raw producer probes isolate catalog meaning, independently of phase
        // admission. Stores use the same projected root under each tested type.
        let typed typeId =
            { body with
                Parameters = [ { parameter with Type = typeId } ]
                Statements =
                    [ HirLocalDeclaration(
                          alias,
                          false,
                          { Kind = HirLocal parameter.LocalId
                            Type = typeId
                            Origin = body.Origin },
                          body.Origin
                      ) ] }

        let unknown = TypeId.create 100000
        let unknownBody = typed unknown
        check Set.empty CopyBounds.concrete builtins Map.empty Map.empty unknownBody full full

        let grown =
            Map.ofList
                [ unknown,
                  { copyDefinition with
                      TypeId = unknown
                      Fields = []
                      Cases = [] } ]

        check Set.empty CopyBounds.concrete builtins Map.empty grown unknownBody Set.empty Set.empty
        check Set.empty CopyBounds.concrete builtins Map.empty Map.empty unknownBody full full

        let arrayType = TypeId.create 100001

        let arrays extent : Map<TypeId, HirFixedArray> =
            Map.ofList
                [ arrayType,
                  { TypeId = arrayType
                    ElementTypeId = unknown
                    Length = KnownExtent extent } ]

        let arrayBody = typed arrayType
        check Set.empty CopyBounds.concrete builtins (arrays 0UL) Map.empty arrayBody Set.empty Set.empty
        check Set.empty CopyBounds.concrete builtins (arrays 1UL) Map.empty arrayBody full full

        let preferred =
            Map.ofList
                [ arrayType,
                  { copyDefinition with
                      TypeId = arrayType
                      Fields = []
                      Cases = [] } ]

        check Set.empty CopyBounds.concrete builtins (arrays 1UL) preferred arrayBody Set.empty Set.empty
        check Set.empty CopyBounds.concrete builtins (arrays 1UL) Map.empty arrayBody full full

        let scalarBody = typed builtins.I32
        check Set.empty CopyBounds.concrete builtins Map.empty Map.empty scalarBody Set.empty Set.empty

        check
            Set.empty
            CopyBounds.concrete
            { builtins with
                I32 = TypeId.create 100002 }
            Map.empty
            Map.empty
            scalarBody
            full
            full

        let original =
            HirBorrowedFacts.createQueries
                Set.empty
                CopyBounds.concrete
                builtins
                Map.empty
                definitions
                Map.empty
                (fun _ -> false)

        let copying =
            HirBorrowedFacts.createQueries
                Set.empty
                CopyBounds.concrete
                builtins
                Map.empty
                copyDefinitions
                Map.empty
                (fun _ -> false)

        let before = original body
        Assert.Empty((copying body).Pattern)
        Assert.Empty((copying body).Ownership)
        Assert.Same(before, original body)
        Assert.Equal<Set<LocalId>>(full, (original body).Pattern)
        Assert.Equal<Set<LocalId>>(full, (original body).Ownership)

        let viewType = TypeId.create 100003

        let viewDefinitions kind =
            Map.ofList
                [ viewType,
                  { copyDefinition with
                      TypeId = viewType
                      Kind = kind } ]

        for kind in [ HirView parameter.Type; HirMutView parameter.Type ] do
            check
                Set.empty
                (CopyBounds.proven (Set.singleton viewType))
                builtins
                Map.empty
                (viewDefinitions kind)
                (typed viewType)
                full
                full

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR borrowed local queries share only exact complete bodies within one invocation``() =
        let builtins, definitions, body, parameter, alias = borrowedBody ()

        let query =
            HirBorrowedFacts.createQueries
                Set.empty
                CopyBounds.concrete
                builtins
                Map.empty
                definitions
                Map.empty
                (fun _ -> false)

        let original = query body
        let expected = Set.ofList [ parameter.LocalId; alias ]
        Assert.Equal<Set<LocalId>>(expected, original.Pattern)
        Assert.Equal<Set<LocalId>>(expected, original.Ownership)
        Assert.Same(original, query body)

        let clone =
            { body with
                Parameters = body.Parameters |> List.toArray |> Array.toList }

        Assert.Equal(body, clone)
        let cloned = query clone
        Assert.NotSame(original, cloned)
        Assert.NotSame(original.Pattern, cloned.Pattern)
        Assert.NotSame(original.Ownership, cloned.Ownership)
        Assert.Equal<Set<LocalId>>(expected, cloned.Pattern)
        Assert.Equal<Set<LocalId>>(expected, cloned.Ownership)

        let withoutAlias = { body with Statements = [] }
        Assert.Equal(body.FunctionId, withoutAlias.FunctionId)
        Assert.Equal(body.BodyId, withoutAlias.BodyId)
        let changed = query withoutAlias
        Assert.NotSame(original, changed)
        Assert.Equal<Set<LocalId>>(Set.singleton parameter.LocalId, changed.Pattern)
        Assert.Equal<Set<LocalId>>(Set.singleton parameter.LocalId, changed.Ownership)
        Assert.Same(original, query body)
        Assert.Equal<Set<LocalId>>(expected, (query body).Pattern)

        let independent =
            HirBorrowedFacts.createQueries
                Set.empty
                CopyBounds.concrete
                builtins
                Map.empty
                definitions
                Map.empty
                (fun _ -> false)

        Assert.NotSame(original, independent body)
        Assert.Equal<Set<LocalId>>(expected, (independent body).Pattern)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``HIR borrowed local facts retain independent Copy root capacity boundaries``() =
        let builtins, definitions, body, parameter, _ = borrowedBody ()

        let definition =
            { definitions[parameter.Type] with
                MoveOnlyRoot = false
                MustDropRoot = false }

        let id index = TypeId.create (100000 + index)
        let local index = LocalId.create (100000 + index)

        let probe definitions roots expected =
            let body =
                { body with
                    Parameters =
                        roots
                        |> List.mapi (fun index typeId ->
                            { parameter with
                                LocalId = local index
                                Type = typeId })
                    Statements = [] }

            let query =
                HirBorrowedFacts.createQueries
                    Set.empty
                    CopyBounds.concrete
                    builtins
                    Map.empty
                    definitions
                    Map.empty
                    (fun _ -> false)

            let product = query body

            for _ in 1..2 do
                Assert.Equal<Set<LocalId>>(
                    expected,
                    HirBorrowedFacts.borrowedPatternLocals
                        Set.empty
                        CopyBounds.concrete
                        builtins
                        Map.empty
                        definitions
                        Map.empty
                        (fun _ -> false)
                        body
                )

                Assert.Equal<Set<LocalId>>(expected, (query body).Pattern)
                Assert.Equal<Set<LocalId>>(expected, (query body).Ownership)
                Assert.Same(product, query body)

        let chain =
            [ for index in 0..16384 do
                  yield
                      id index,
                      { definition with
                          TypeId = id index
                          Fields =
                              if index < 16384 then
                                  [ { FieldId = FieldId.create index
                                      Name = "next"
                                      Type = id (index + 1) } ]
                              else
                                  [] } ]
            |> Map.ofList

        probe chain [ id 1; id 0 ] (Set.singleton (local 1))
        probe chain [ id 0; id 1 ] (Set.singleton (local 0))

        for count, expected in [ 65536, Set.empty; 65537, Set.singleton (local 0) ] do
            let wide =
                { definition with
                    TypeId = id 0
                    Fields =
                        List.replicate
                            count
                            { FieldId = FieldId.create 0
                              Name = "member"
                              Type = builtins.I32 } }

            probe (Map.ofList [ id 0, wide ]) [ id 0 ] expected

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``storage roots agree with the canonical ownership class in every layer``() =
        let semantic = cases<SemanticTypeKind> "" "Type"
        let mir = cases<MirTypeKind> "Mir" ""

        for KeyValue(name, kind) in semantic do
            let semanticRoot =
                OwnershipObligations.semanticRepresentation kind false
                |> OwnershipObligations.builtinStorageOwner

            let mirRoot =
                MirFacts.ownershipRepresentation mir[name] false
                |> OwnershipObligations.builtinStorageOwner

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
              builtins.F32
              builtins.F64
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
    member _.``Copy roots preserve scalar bound and graph callback behavior``() =
        let observed = ResizeArray<string>()

        let scalar id =
            observed.Add($"scalar:{id}")
            id = 1

        let shape id =
            observed.Add($"shape:{id}")

            match id with
            | 10 -> Some(DispositionAggregate(false, false, [ 1; 10 ]))
            | _ -> None

        let copy bounds root =
            OwnershipObligations.isDispositionCopy bounds scalar shape root

        Assert.True(copy CopyBounds.concrete 1)
        Assert.Equal<string list>([ "scalar:1" ], List.ofSeq observed)
        observed.Clear()
        Assert.True(copy (CopyBounds.proven (Set.singleton 50)) 50)
        Assert.Empty observed
        Assert.True(copy CopyBounds.concrete 10)
        Assert.Equal<string list>([ "scalar:10"; "shape:10"; "scalar:1" ], List.ofSeq observed)
        observed.Clear()
        Assert.False(copy CopyBounds.concrete 20)
        Assert.Equal<string list>([ "scalar:20"; "shape:20" ], List.ofSeq observed)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``Copy graph node and edge limits retain their exact neighbors``() =
        let chain count =
            OwnershipObligations.isDispositionCopy
                CopyBounds.concrete
                (fun _ -> false)
                (fun id -> Some(DispositionAggregate(false, false, if id + 1 < count then [ id + 1 ] else [])))
                0

        Assert.True(chain 16384)
        Assert.False(chain 16385)

        let wide count =
            OwnershipObligations.isDispositionCopy
                CopyBounds.concrete
                ((=) 1)
                (fun _ -> Some(DispositionAggregate(false, false, List.replicate count 1)))
                0

        Assert.True(wide 65536)
        Assert.False(wide 65537)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership query scopes retain complete root cycle and capacity answers``() =
        let builtins = Helpers.semanticContext () |> SemanticContext.builtins
        let id index = TypeId.create (100000 + index)

        let cycle =
            [ mirOwnershipDefinition (id 0) false false [ id 1; id 2 ]
              mirOwnershipDefinition (id 1) false false [ id 0 ]
              mirOwnershipDefinition (id 2) false true [] ]
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        for roots in [ [ id 0; id 1 ]; [ id 1; id 0 ] ] do
            let copy = MirFacts.copyQueries builtins cycle Map.empty CopyBounds.concrete
            let cleanup = MirFacts.cleanupQuery builtins (mirBoundary cycle Map.empty)

            for root in roots @ roots do
                Assert.False(copy.Bound root)
                Assert.False(copy.Concrete root)
                Assert.True(cleanup root)

        // A completed suffix cannot supply internal answers to a different root's
        // walk: adding its parent crosses the existing 16,384-node boundary.
        let chain =
            [ for index in 0..16384 do
                  let members = if index < 16384 then [ id (index + 1) ] else []
                  let definition = mirOwnershipDefinition (id index) false false members
                  yield definition.TypeId, definition ]
            |> Map.ofList

        let copy = MirFacts.copyQueries builtins chain Map.empty CopyBounds.concrete
        let cleanup = MirFacts.cleanupQuery builtins (mirBoundary chain Map.empty)
        Assert.True(copy.Bound(id 1))
        Assert.False(cleanup (id 1))
        Assert.False(copy.Bound(id 0))
        Assert.True(cleanup (id 0))
        Assert.True(copy.Concrete(id 1))
        Assert.False(copy.Concrete(id 0))

        for count, expectedCopy in [ 65536, true; 65537, false ] do
            let definition =
                mirOwnershipDefinition (id 0) false false (List.replicate count builtins.I32)

            let definitions = Map.ofList [ definition.TypeId, definition ]
            let copy = MirFacts.copyQueries builtins definitions Map.empty CopyBounds.concrete
            let cleanup = MirFacts.cleanupQuery builtins (mirBoundary definitions Map.empty)

            for _ in 1..2 do
                Assert.Equal(expectedCopy, copy.Bound(id 0))
                Assert.Equal(not expectedCopy, cleanup (id 0))

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership query scopes preserve bounds catalog meanings and boundary fallback``() =
        let builtins = Helpers.semanticContext () |> SemanticContext.builtins
        let parameter = TypeId.create 100000
        let aggregate = TypeId.create 100001
        let definition = mirOwnershipDefinition aggregate false false [ parameter ]
        let definitions = Map.ofList [ aggregate, definition ]

        let proven =
            MirFacts.copyQueries builtins definitions Map.empty (CopyBounds.proven (Set.singleton parameter))

        for _ in 1..2 do
            Assert.True(proven.Bound parameter)
            Assert.True(proven.Bound aggregate)
            Assert.False(proven.Concrete parameter)
            Assert.False(proven.Concrete aggregate)

        let oldCopy = MirFacts.copyQueries builtins Map.empty Map.empty CopyBounds.concrete
        let oldCleanup = MirFacts.cleanupQuery builtins (mirBoundary Map.empty Map.empty)
        Assert.False(oldCopy.Bound aggregate)
        Assert.False(oldCleanup aggregate)

        let dropDefinition = mirOwnershipDefinition aggregate false true []
        let changed = Map.ofList [ aggregate, dropDefinition ]

        let changedCopy =
            MirFacts.copyQueries builtins changed Map.empty CopyBounds.concrete

        let changedCleanup = MirFacts.cleanupQuery builtins (mirBoundary changed Map.empty)
        Assert.False(changedCopy.Bound aggregate)
        Assert.True(changedCleanup aggregate)

        let ordinary =
            Map.ofList [ aggregate, mirOwnershipDefinition aggregate false false [] ]

        Assert.True((MirFacts.copyQueries builtins ordinary Map.empty CopyBounds.concrete).Bound aggregate)
        Assert.False((MirFacts.cleanupQuery builtins (mirBoundary ordinary Map.empty)) aggregate)
        Assert.False(oldCopy.Bound aggregate)
        Assert.False(oldCleanup aggregate)

        // Cleanup asks for a shape before its scalar fallback; Copy's existing
        // scalar fast path has the opposite precedence.
        let scalar =
            Map.ofList [ builtins.I32, mirOwnershipDefinition builtins.I32 false true [] ]

        Assert.True((MirFacts.copyQueries builtins scalar Map.empty CopyBounds.concrete).Bound builtins.I32)
        Assert.True((MirFacts.cleanupQuery builtins (mirBoundary scalar Map.empty)) builtins.I32)

        let application, constructor = TypeId.create 100002, TypeId.create 100003

        let boundary =
            { mirBoundary Map.empty Map.empty with
                ApplicationTemplates = Map.ofList [ application, aggregate ]
                ConstructorTemplates = Map.ofList [ constructor, aggregate ]
                Templates = changed }

        let cleanup = MirFacts.cleanupQuery builtins boundary
        Assert.True(cleanup application)
        Assert.True(cleanup constructor)

        let direct = MirFacts.cleanupQuery builtins { boundary with Definitions = ordinary }
        Assert.False(direct application)
        Assert.False(direct constructor)
        Assert.True(cleanup application)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership query scopes preserve empty dependent array and opaque ownership``() =
        let builtins = Helpers.semanticContext () |> SemanticContext.builtins
        let element = TypeId.create 100000
        let drop = mirOwnershipDefinition element false true []
        let opaque = TypeId.create 100001

        let opaqueDefinition =
            { mirOwnershipDefinition opaque false false [] with
                Kind = MirOpaque element }

        let definitions = Map.ofList [ element, drop; opaque, opaqueDefinition ]

        let arrays =
            [ for index, extent in
                  [ 0, KnownExtent 0UL
                    1, KnownExtent 1UL
                    2, DependentExtent(TypeId.create 100100) ] do
                  let array: MirFixedArray =
                      { TypeId = TypeId.create (100010 + index)
                        ElementTypeId = element
                        Length = extent }

                  yield array.TypeId, array ]
            |> Map.ofList

        let copy = MirFacts.copyQueries builtins definitions arrays CopyBounds.concrete
        let cleanup = MirFacts.cleanupQuery builtins (mirBoundary definitions arrays)

        for _ in 1..2 do
            Assert.False(copy.Bound opaque)
            Assert.True(cleanup opaque)
            Assert.True(copy.Bound(TypeId.create 100010))
            Assert.False(cleanup (TypeId.create 100010))
            Assert.False(copy.Bound(TypeId.create 100011))
            Assert.True(cleanup (TypeId.create 100011))
            Assert.False(copy.Bound(TypeId.create 100012))
            Assert.True(cleanup (TypeId.create 100012))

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

    // CALLABLE-ENV-DROP-001 (CE2, CE3): a `must_drop` callable is a MustDrop root and every
    // `func take` callable is MoveOnly, alike in the binder catalog, HIR and MIR.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``callable roots agree with the obligation permission in every layer``() =
        let source =
            "module Main; func Marked(must_drop func take job(): i32): i32 { return job(); } func Plain(func take work(): i32): i32 { return work(); } func Look(func look(): i32): i32 { return look(); } export func Main(): i32 { return Marked(|| 1) + Plain(|| 2) + Look(|| 39); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let expected (invocation: PassingMode) mustDrop =
            (invocation = Take || mustDrop), mustDrop

        let semantic =
            program.Module.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | CallableType contract ->
                    Some((contract.Invocation, contract.MustDrop), (definition.MoveOnlyRoot, definition.MustDropRoot))
                | _ -> None)

        let hirProgram = Hir.lower program

        let hir =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract ->
                    Some((contract.Invocation, contract.MustDrop), (definition.MoveOnlyRoot, definition.MustDropRoot))
                | _ -> None)

        let mutable mir = []

        let generic =
            hirProgram |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                mir <-
                    body.Types
                    |> List.choose (fun definition ->
                        match definition.Kind with
                        | MirCallable contract ->
                            Some(
                                (contract.Invocation, contract.MustDrop),
                                (definition.MoveOnlyRoot, definition.MustDropRoot)
                            )
                        | _ -> None)

                body)
            generic
        |> Helpers.get
        |> ignore

        for name, layer in [ "binder", semantic; "HIR", hir; "MIR", mir ] do
            let kinds = layer |> List.map fst |> Set.ofList

            for kind in [ Take, true; Take, false; Look, false ] do
                Assert.True(kinds.Contains kind, $"{name} lacks the callable kind {kind}")

            for (invocation, mustDrop), roots in layer do
                Assert.Equal(expected invocation mustDrop, roots)

    // CALLABLE-ENV-DROP-001 (CE1, CE4; spec "Verifier tripwires"): the ownership class of each
    // callable kind agrees in every layer: an unmarked `func take` is StorageReclaim, a
    // `must_drop` one Cleanup, a repeatable one none. A Take capture of a type parameter is
    // classified by BF-G3's bounds through the one environment classifier: an unbounded `T` is
    // storage-class (its template admits the capture into an unmarked type; the instances run in
    // the corpus cells `generic-take-capture-list` and `-scalar`), a MustDrop-permitted `T` is
    // obligation-class (SEM418 at the template, cell `template-permitted-capture`).
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``callable environment classes agree in every layer``() =
        let source =
            "module Main; func Marked(must_drop func take job(): i32): i32 { return job(); } func Plain(func take work(): i32): i32 { return work(); } func Look(func look(): i32): i32 { return look(); } export func Main(): i32 { return Marked(|| 1) + Plain(|| 2) + Look(|| 39); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let expected (invocation: PassingMode) mustDrop =
            match invocation, mustDrop with
            | Take, true -> CleanupObligation
            | Take, false -> StorageReclaimObligation
            | _ -> NoDispositionObligation

        let semanticDefinitions =
            program.Module.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let semantic =
            program.Module.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | CallableType contract ->
                    Some(
                        (contract.Invocation, contract.MustDrop),
                        OwnershipObligations.classifyType
                            Set.empty
                            (fun typeId -> Map.tryFind typeId semanticDefinitions)
                            definition.TypeId
                    )
                | _ -> None)

        let hirProgram = Hir.lower program

        let hirDefinitions =
            hirProgram.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let hirFacts = builtins, Map.empty, hirDefinitions

        // HIR plans no reclaim; its classes are MustDrop (Cleanup), and a non-Copy owner that a
        // store may retire implicitly because its death reclaims it (StorageReclaim).
        let hir =
            hirProgram.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract ->
                    let typeId = definition.TypeId

                    let copy =
                        HirTypes.dispositionCopyUnderWithFacts
                            (builtins, Map.empty, hirDefinitions, CopyBounds.concrete)
                            typeId

                    let retirable =
                        HirTypes.canImplicitlyRetireWithFacts hirFacts (fun _ -> false) typeId

                    let obligation =
                        if HirTypes.isMustDropWithFacts hirFacts typeId then
                            Assert.False(retirable)
                            CleanupObligation
                        elif not copy then
                            Assert.True(retirable)
                            StorageReclaimObligation
                        else
                            NoDispositionObligation

                    Some((contract.Invocation, contract.MustDrop), obligation)
                | _ -> None)

        let mir =
            (Helpers.codegenReadySource source |> Pipeline.value).Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirCallable contract ->
                    let obligation =
                        if definition.MustDropRoot then
                            CleanupObligation
                        elif MirStorageOwners.isRoot definition.Kind then
                            StorageReclaimObligation
                        else
                            NoDispositionObligation

                    Some((contract.Invocation, contract.MustDrop), obligation)
                | _ -> None)

        for name, layer in [ "binder", semantic; "HIR", hir; "MIR", mir ] do
            let kinds = layer |> List.map fst |> Set.ofList

            for kind in [ Take, true; Take, false; Look, false ] do
                Assert.True(kinds.Contains kind, $"{name} lacks the callable kind {kind}")

            for (invocation, mustDrop), obligation in layer do
                Assert.Equal(expected invocation mustDrop, obligation)

        // The shared environment classifier under BF-G3's two parameter shapes.
        let capture shape =
            OwnershipObligations.environmentCaptureObligation (fun (_: int) -> false) (fun _ -> Some shape) 1

        Assert.False(capture OwnershipObligations.unboundedParameterShape)
        Assert.True(capture OwnershipObligations.mustDropParameterShape)

        let template bound =
            Helpers.bind
                $"module Main; func Drop[T](take w: func take(): T): i32{bound} {{ return 0; }} func Hold[T](take t: T): i32{bound} {{ return Drop[T]([take t] || {{ return take t; }}); }} export func Main(): i32 {{ return 42; }}"

        template "" |> Helpers.get |> ignore

        match template " requires T: MustDrop" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM418")
        | Ok _ -> failwith "a MustDrop-permitted capture entered an unmarked callable type"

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

    // CALLABLE-ENV-DROP-001 (K58): the binder's statement-discard rule and MIR's reclaim roots
    // ask one storage-owner root rule. OwnershipObligations.storageOwnerRoot agrees with
    // MirStorageOwners.isRoot for every kind, and for the callable kinds by contract: only an
    // unmarked `func take` is a root.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "MIR")>]
    member _.``the storage-owner root rule agrees between the binder and MIR``() =
        let semantic = cases<SemanticTypeKind> "" "Type"
        let mir = cases<MirTypeKind> "Mir" ""

        for KeyValue(name, kind) in semantic do
            match kind with
            | CallableType _ -> ()
            | _ ->
                let binder =
                    OwnershipObligations.semanticRepresentation kind false
                    |> OwnershipObligations.storageOwnerRoot None

                Assert.True((binder = MirStorageOwners.isRoot mir[name]), $"storage-owner root {name}")

        let program =
            "module Main; func Marked(must_drop func take job(): i32): i32 { return job(); } func Plain(func take work(): i32): i32 { return work(); } func Look(func look(): i32): i32 { return look(); } export func Main(): i32 { return Marked(|| 1) + Plain(|| 2) + Look(|| 39); }"
            |> Helpers.bind
            |> Helpers.get

        let callables =
            program.Module.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | CallableType contract ->
                    let root = OwnershipObligations.semanticStorageOwnerRoot definition
                    Assert.Equal(MirStorageOwners.isRoot (MirCallable contract), root)
                    Some((contract.Invocation, contract.MustDrop), root)
                | _ -> None)
            |> Map.ofList

        Assert.Equal<Map<PassingMode * bool, bool>>(
            Map.ofList [ (Take, true), false; (Take, false), true; (Look, false), false ],
            callables
        )

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``binder, HIR and MIR operators have one primitive effect``() =
        let boundBinary = operators<BoundBinaryOperator> "Bound"
        let hirBinary = operators<HirBinaryOperator> "Hir"
        let mirBinary = operators<MirBinaryOperator> "Mir"

        for KeyValue(name, operation) in boundBinary do
            let expected = BoundOperation.binaryEffect operation
            Assert.Equal(expected, HirOperation.binaryEffect hirBinary[name])
            // CO-R125: the three referent-derivation tables agree operator by operator.
            Assert.Equal(
                BoundOperation.binaryDerivesFromReceiver operation,
                HirOperation.binaryDerivesFromReceiver hirBinary[name]
            )
            // MIR lowers `or` to control flow and `Set` to an authenticated payload store.
            match Map.tryFind name mirBinary with
            | Some mirOperation ->
                Assert.Equal(expected, MirOperation.binaryEffect mirOperation)

                Assert.Equal(
                    BoundOperation.binaryDerivesFromReceiver operation,
                    MirOperation.binaryDerivesFromReceiver mirOperation
                )
            | None -> Assert.Contains(name, [ "Or"; "ViewSet" ])

        let boundUnary = operators<BoundUnaryOperator> "Bound"
        let hirUnary = operators<HirUnaryOperator> "Hir"
        let mirUnary = operators<MirUnaryOperator> "Mir"

        for KeyValue(name, operation) in boundUnary do
            let expected = BoundOperation.unaryEffect operation
            Assert.Equal(expected, HirOperation.unaryEffect hirUnary[name])
            Assert.Equal(expected, MirOperation.unaryEffect mirUnary[name])

            Assert.Equal(
                BoundOperation.unaryDerivesFromOperand operation,
                HirOperation.unaryDerivesFromOperand hirUnary[name]
            )

            Assert.Equal(
                BoundOperation.unaryDerivesFromOperand operation,
                MirOperation.unaryDerivesFromOperand mirUnary[name]
            )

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
