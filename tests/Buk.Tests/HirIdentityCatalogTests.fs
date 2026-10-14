// What this file is:
// Shared identity-catalog declaration, refusal and raw-product recommit proofs.
// What it does:
// Checks every typed reference domain and compares shifted bound/HIR captures to independent
// fresh bodies, with immutable concurrent reads and the original invariant exceptions.
// Why and how:
// Synthetic rows exercise complete domains; actual bind/lower/verify owners establish body
// behavior. No adapter-only assertion claims MIR reuse, admission or retained work replay.
namespace Buk.Tests

open System
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

[<Trait("Slice", "hir"); Trait("Category", "HirIdentityCatalog")>]
type HirIdentityCatalogTests() =
    static let key value = StableKey.create value |> Helpers.get
    static let functionKey = key "probe/main/function/Value" |> FunctionKeys.declared

    static let fixture shift =
        let typeId = TypeId.create (2000 + shift)
        let fieldId = FieldId.create (3000 + shift)
        let caseField = FieldId.create (3001 + shift)
        let caseId = CaseId.create (4000 + shift)
        let functionId = FunctionId.create (5000 + shift)
        let bodyId = BodyId.create (6000 + shift)
        let localId = LocalId.create (7000 + shift)
        let cleanupId = CleanupId.create (8000 + shift)
        let interfaceId = InterfaceId.create (9000 + shift)
        let conformanceId = ConformanceId.create (10000 + shift)
        let origin = TextRange.create (110 + shift) 2

        let field identity : SemanticField =
            { FieldId = identity
              Name = "item"
              Type = typeId
              Origin = origin }

        let definition: SemanticTypeDefinition =
            { TypeId = typeId
              Name = "Value"
              Exported = false
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              Kind = UnionType
              Representation = None
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields = [ field fieldId ]
              Cases =
                [ { CaseId = caseId
                    Name = "Case"
                    Fields = [ field caseField ]
                    DiscriminantBits = None
                    FlagsRole = OrdinaryEnumCase
                    Origin = origin } ]
              FiniteScalar = None
              Origin = origin }

        let types = SemanticTypeCatalog.create [ definition ] [] []
        SemanticTypeCatalog.registerStableTypeKey types typeId (key "probe/main/type/Value")
        let spans = BodyReuse.spans [ 100 + shift, 200 + shift ]

        let inputs: HirIdentityCatalog.SemanticInputs =
            { Types = types
              Functions = Map.ofList [ functionId, functionKey ]
              Interfaces = Map.ofList [ interfaceId, key "probe/main/interface/Gate" ]
              Conformances = Map.ofList [ conformanceId, key "probe/main/conformance/Gate" ]
              Members = [ definition ]
              Bodies = [ functionId, bodyId ]
              Coordinates =
                { Spans = spans
                  Own = Map.ofList [ functionId, Some(100 + shift, 200 + shift) ] } }

        inputs, (typeId, fieldId, caseId, functionId, bodyId, localId, cleanupId, interfaceId, conformanceId, origin)

    static let walk
        (mapping: IdentityMapping)
        (typeId, field, case, target, body, local, cleanup, interfaceId, conformance, origin)
        =
        mapping.Type typeId,
        mapping.Field field,
        mapping.Case case,
        mapping.Function target,
        mapping.Body body,
        mapping.Local local,
        mapping.Cleanup cleanup,
        mapping.Interface interfaceId,
        mapping.Conformance conformance,
        mapping.Range origin

    static let scope catalog (_, _, _, target, body, local, cleanup, _, _, _) =
        HirIdentityCatalog.bodyScope
            catalog
            target
            body
            [ local, IdentityLocalDeclaration.ReturnValue ]
            [ cleanup, IdentityCleanupDeclaration.DeferCleanup ]
        |> Helpers.get

    static let bind source =
        let queries = QueryExecutor(retained = true)
        queries.BeginRequest()
        let context = Helpers.semanticContext ()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = CancellationToken.None
              Package = "catalog-tests"
              Environment = "catalog-tests" }

        try
            Assert.Equal(0L, queries.Statistics().CacheHits)

            Helpers.parse source
            |> Binding.bindPackageModuleObserving (fun _ _ -> ()) (Some reuse) "catalog-tests" None context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
        finally
            queries.Release()

    static let actual earlier =
        bind (
            "module Main; func Earlier(): i32 { "
            + earlier
            + " return 0; } func Add(value: i32): i32 { let other = value + 1; return other; } export func Main(): i32 { let local = 40; return Add(local) + 1; }"
        )

    // INT-2: a retained MIR lowering binds the complete body-independent environment. Joint
    // capture walks it once per snapshot and must give each body exactly the ranks of
    // capturing body and environment together, or decline when they would differ.
    [<Fact>]
    member _.``shared capture gives each body the ranks of capturing it with the shared reads``() =
        let program =
            bind
                "module Main; struct Pair { A: i32; } func Read(pair: Pair): i32 { return pair.A; } export func Main(): i32 { let flag = true; _ = flag; return Read(Pair { A: 42 }); }"

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        Hir.verify builtins hir |> Helpers.get |> ignore
        let catalog = HirIdentityCatalog.prepareHir builtins hir
        let types, functions = ResizeArray<TypeId>(), ResizeArray<FunctionId>()

        let recording =
            { BoundRewrite.identity with
                Type =
                    fun identity ->
                        types.Add identity
                        identity
                Function =
                    fun identity ->
                        functions.Add identity
                        identity }

        for body in hir.Bodies do
            HirIdentityRewrite.body recording body |> ignore
            functions.Add body.FunctionId

        let walkShared (mapping: IdentityMapping) (types, functions) =
            List.map mapping.Type types, List.map mapping.Function functions

        let walkPair (mapping: IdentityMapping) (body, shared) =
            HirIdentityRewrite.body mapping body, walkShared mapping shared

        let complete =
            List.distinct (List.ofSeq types), List.distinct (List.ofSeq functions)

        let typesOnly = fst complete, []
        let partial = [ List.last (fst complete) ], snd complete

        let shared value =
            HirIdentityCatalog.captureShared catalog walkShared value |> Helpers.get

        let completeShared, typesShared, partialShared =
            shared complete, shared typesOnly, shared partial

        let mutable declined = 0

        for body in hir.Bodies do
            let scope = HirIdentityCatalog.hirScope catalog body |> Helpers.get

            let within shared =
                HirIdentityCatalog.captureWithin shared scope HirIdentityRewrite.body body
                |> Helpers.get

            // Covered domains rank by the shared references; a domain the shared reads lack
            // (functions in typesOnly) ranks by the body's own. Both equal the joint capture.
            for shared, reads in [ completeShared, complete; typesShared, typesOnly ] do
                let jointBody, _ =
                    HirIdentityCatalog.capture scope walkPair (body, reads) |> Helpers.get |> fst

                match within shared with
                | Some(normalized, _) -> Assert.Equal<HirBody>(jointBody, normalized)
                | None -> failwith $"covered body {body.Name} declined"

            // The shared fingerprint is part of the body identity.
            Assert.NotEqual(
                within completeShared |> Option.map snd |> Option.get,
                within typesShared |> Option.map snd |> Option.get
            )

            match within partialShared with
            | Some(normalized, _) ->
                let jointBody, _ =
                    HirIdentityCatalog.capture scope walkPair (body, partial) |> Helpers.get |> fst

                Assert.Equal<HirBody>(jointBody, normalized)
            | None -> declined <- declined + 1

        // A body naming a type outside a non-empty shared type domain is declined.
        Assert.True(declined > 0)

    [<Fact>]
    member _.``actual alternative patterns retain their shared declared binding owner``() =
        let program =
            bind
                "module Main; func Read(pair: (i32, i32)): i32 { return match pair { (v, 1) | (1, v) => v, _ => 0, }; } export func Main(): i32 { return Read((41, 1)) + 1; }"

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        Hir.verify builtins hir |> Helpers.get |> ignore
        let catalog = HirIdentityCatalog.prepareHir builtins hir

        let boundCatalog = HirIdentityCatalog.prepareBound builtins program.Module

        for function' in program.Module.Functions do
            let scope = HirIdentityCatalog.boundScope boundCatalog function' |> Helpers.get

            let normalized, references =
                HirIdentityCatalog.capture scope BoundRewrite.function' function' |> Helpers.get

            Assert.Equal<BoundFunction>(
                function',
                HirIdentityCatalog.recommit scope BoundRewrite.function' normalized references
                |> Helpers.get
            )

        for body in hir.Bodies do
            let declarations = ResizeArray<LocalId * IdentityLocalDeclaration>()
            let ordinaryCalls, observedCalls = ResizeArray<LocalId>(), ResizeArray<LocalId>()

            let counting (calls: ResizeArray<LocalId>) =
                { BoundRewrite.identity with
                    Local =
                        fun local ->
                            calls.Add local
                            local }

            let observations: IdentityDeclarations =
                { Local = fun local role -> declarations.Add(local, role)
                  Cleanup = fun _ _ -> () }

            Assert.Equal<HirBody>(
                HirIdentityRewrite.body (counting ordinaryCalls) body,
                HirIdentityRewrite.bodyWithDeclarations (Some observations) (counting observedCalls) body
            )

            Assert.Equal<LocalId list>(List.ofSeq ordinaryCalls, List.ofSeq observedCalls)

            let scope =
                HirIdentityCatalog.hirScope catalog body
                |> Result.defaultWith (fun refusal ->
                    failwithf "scope %A declarations %A" refusal (List.ofSeq declarations))

            let normalized, references =
                HirIdentityCatalog.capture scope HirIdentityRewrite.body body |> Helpers.get

            Assert.Equal<HirBody>(
                body,
                HirIdentityCatalog.recommit scope HirIdentityRewrite.body normalized references
                |> Helpers.get
            )

        let body = hir.Bodies |> List.find (fun body -> body.Name = "Read")

        let invalid =
            match body.Statements with
            | [ HirReturn(local, ({ Kind = HirMatch(subject, subjectLocal, arms, result) } as value), origin) ] ->
                match arms.Head.Pattern with
                | HirAlternativePattern [ HirProductPattern(typeId, [ first, binding; second, _ ]); other ] ->
                    let pattern =
                        HirAlternativePattern [ HirProductPattern(typeId, [ first, binding; second, binding ]); other ]

                    let arms = { arms.Head with Pattern = pattern } :: arms.Tail

                    { body with
                        Statements =
                            [ HirReturn(
                                  local,
                                  { value with
                                      Kind = HirMatch(subject, subjectLocal, arms, result) },
                                  origin
                              ) ] }
                | other -> failwithf "expected an actual tuple alternative, got %A" other
            | other -> failwithf "expected an actual returned match, got %A" other

        Assert.Equal(Error HirIdentityCatalog.AmbiguousOwner, HirIdentityCatalog.hirScope catalog invalid)

    [<Theory>]
    [<InlineData("swapped")>]
    [<InlineData("many")>]
    [<InlineData("nested")>]
    member _.``actual alternative groups recommit nested swapped and many branches across shifted owners``
        (shape: string)
        =
        let parameter, pattern, argument =
            match shape with
            | "swapped" -> "(i32, i32)", "(1, v) | (v, 1)", "(41, 1)"
            | "many" -> "(i32, i32)", "(v, 1) | (1, v) | (v, 2)", "(41, 1)"
            | "nested" -> "((i32, i32), i32)", "((v, 1) | (1, v), 7)", "((41, 1), 7)"
            | _ -> invalidOp "unknown alternative fixture"

        let source =
            "module Main; func Earlier(): i32 { return 0; } func Read(pair: "
            + parameter
            + "): i32 { return match pair { "
            + pattern
            + " => v, _ => 0, }; } export func Main(): i32 { return Read("
            + argument
            + ") + 1; }"

        let before = bind source

        let after =
            bind (source.Replace("return 0;", "let a = 0; let b = 1; _ = a; _ = b; return 0;"))

        let oldBuiltins, newBuiltins =
            Helpers.builtins before.Module.Context, Helpers.builtins after.Module.Context

        let oldBound, newBound =
            before.Module.Functions |> List.find (fun value -> value.Name = "Read"),
            after.Module.Functions |> List.find (fun value -> value.Name = "Read")

        let oldCatalog, newCatalog =
            HirIdentityCatalog.prepareBound oldBuiltins before.Module,
            HirIdentityCatalog.prepareBound newBuiltins after.Module

        let oldScope, newScope =
            HirIdentityCatalog.boundScope oldCatalog oldBound |> Helpers.get,
            HirIdentityCatalog.boundScope newCatalog newBound |> Helpers.get

        let normalized, references =
            HirIdentityCatalog.capture oldScope BoundRewrite.function' oldBound
            |> Helpers.get

        Assert.Equal<BoundFunction>(
            newBound,
            HirIdentityCatalog.recommit newScope BoundRewrite.function' normalized references
            |> Helpers.get
        )

        let calls, observed = ResizeArray<LocalId>(), ResizeArray<LocalId>()

        let counting (rows: ResizeArray<LocalId>) =
            { BoundRewrite.identity with
                Local =
                    fun local ->
                        rows.Add local
                        local }

        let observations: IdentityDeclarations =
            { Local = fun _ _ -> ()
              Cleanup = fun _ _ -> () }

        Assert.Equal<BoundFunction>(
            BoundRewrite.function' (counting calls) oldBound,
            BoundRewrite.functionWithDeclarations (Some observations) (counting observed) oldBound
        )

        Assert.Equal<LocalId list>(List.ofSeq calls, List.ofSeq observed)

        let oldHir, newHir = Hir.lower before, Hir.lower after
        Hir.verify oldBuiltins oldHir |> Helpers.get |> ignore
        Hir.verify newBuiltins newHir |> Helpers.get |> ignore

        let oldBody, newBody =
            oldHir.Bodies |> List.find (fun value -> value.Name = "Read"),
            newHir.Bodies |> List.find (fun value -> value.Name = "Read")

        let oldScope, newScope =
            HirIdentityCatalog.hirScope (HirIdentityCatalog.prepareHir oldBuiltins oldHir) oldBody
            |> Helpers.get,
            HirIdentityCatalog.hirScope (HirIdentityCatalog.prepareHir newBuiltins newHir) newBody
            |> Helpers.get

        let normalized, references =
            HirIdentityCatalog.capture oldScope HirIdentityRewrite.body oldBody
            |> Helpers.get

        let fresh, freshReferences =
            HirIdentityCatalog.capture newScope HirIdentityRewrite.body newBody
            |> Helpers.get

        Assert.Equal<HirBody>(fresh, normalized)

        Assert.Equal(
            HirIdentityCatalog.referenceFingerprint freshReferences,
            HirIdentityCatalog.referenceFingerprint references
        )

        Assert.Equal<HirBody>(
            newBody,
            HirIdentityCatalog.recommit newScope HirIdentityRewrite.body normalized references
            |> Helpers.get
        )

        Assert.NotEqual<HirStatement list>(oldBody.Statements, newBody.Statements)

        let localCalls body =
            let calls = ResizeArray<LocalId>()
            HirIdentityRewrite.body (counting calls) body |> ignore
            List.ofSeq calls

        Assert.NotEqual<LocalId list>(localCalls oldBody, localCalls newBody)

    [<Fact>]
    member _.``actual separate alternative groups and conflicting declaration roles still refuse``() =
        let program =
            bind
                "module Main; func Read(pair: (i32, i32)): i32 { let first = match pair { (v, 1) | (1, v) => v, _ => 0, }; return match pair { (w, 2) | (2, w) => w, _ => first, }; } export func Main(): i32 { return Read((41, 1)) + 1; }"

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        Hir.verify builtins hir |> Helpers.get |> ignore
        let catalog = HirIdentityCatalog.prepareHir builtins hir
        let body = hir.Bodies |> List.find (fun value -> value.Name = "Read")
        HirIdentityCatalog.hirScope catalog body |> Helpers.get |> ignore
        let declarations = ResizeArray<LocalId * IdentityLocalDeclaration>()

        let observations: IdentityDeclarations =
            { Local = fun local role -> declarations.Add(local, role)
              Cleanup = fun _ _ -> () }

        HirIdentityRewrite.bodyWithDeclarations (Some observations) BoundRewrite.identity body
        |> ignore

        let patterns =
            declarations
            |> Seq.filter (snd >> (=) IdentityLocalDeclaration.PatternValue)
            |> Seq.map fst
            |> Seq.toList

        Assert.Equal(2, patterns.Length)

        let defined =
            declarations
            |> Seq.find (snd >> (=) IdentityLocalDeclaration.DefinedValue)
            |> fst

        for conflicting in [ patterns[1]; defined ] do
            let mapping =
                { BoundRewrite.identity with
                    Local = fun local -> if local = conflicting then patterns.Head else local }

            Assert.Equal(
                Error HirIdentityCatalog.AmbiguousOwner,
                HirIdentityCatalog.hirScope catalog (HirIdentityRewrite.body mapping body)
            )

            let bound = program.Module.Functions |> List.find (fun value -> value.Name = "Read")

            Assert.Equal(
                Error HirIdentityCatalog.AmbiguousOwner,
                HirIdentityCatalog.boundScope
                    (HirIdentityCatalog.prepareBound builtins program.Module)
                    (BoundRewrite.function' mapping bound)
            )

    [<Fact>]
    member _.``complete HIR metadata and admitted Copy identities recommit across shifted owners``() =
        let oldInputs, oldRow = fixture 0
        let newInputs, newRow = fixture 123

        let metadata (inputs: HirIdentityCatalog.SemanticInputs) (typeId, fieldId, caseId, _, _, _, _, _, _, _) =
            let definition = inputs.Members.Head

            let field (value: SemanticField) : HirFieldDefinition =
                { FieldId = value.FieldId
                  Name = value.Name
                  Type = value.Type }

            let hir: HirTypeDefinition =
                { TypeId = typeId
                  Name = definition.Name
                  Kind = HirUnion
                  Representation = definition.Representation
                  Sealed = definition.Sealed
                  InlineOpaque = definition.InlineOpaque
                  ModuleOwned = definition.ModuleOwned
                  MoveOnlyRoot = definition.MoveOnlyRoot
                  MustDropRoot = definition.MustDropRoot
                  NoSendRoot = definition.NoSendRoot
                  NoSuspendRoot = definition.NoSuspendRoot
                  EmptyCaseUpdateEligible = false
                  Fields = List.map field definition.Fields
                  Cases =
                    definition.Cases
                    |> List.map (fun value ->
                        { CaseId = value.CaseId
                          Name = value.Name
                          Fields = List.map field value.Fields
                          DiscriminantBits = value.DiscriminantBits
                          FlagsRole = value.FlagsRole })
                  FiniteScalar = None }

            let application: HirTypeApplication =
                { TypeId = typeId
                  TemplateTypeId = typeId
                  Arguments = [ typeId ]
                  FieldIds = [ fieldId, definition.Cases.Head.Fields.Head.FieldId ]
                  CaseIds = [ caseId, caseId ]
                  Concrete = false }

            let array: HirFixedArray =
                { TypeId = typeId
                  ElementTypeId = typeId
                  Length = DependentExtent typeId }

            let bounds =
                GenericBounds.copyBounds
                    [ { Subject = typeId
                        InterfaceId = BuiltinPredicateIdentity.copyInterfaceId
                        Arguments = [] } ]

            hir, application, array, bounds

        let walk (mapping: IdentityMapping) (definition, application, array, bounds) =
            HirIdentityRewrite.typeDefinition mapping definition,
            HirIdentityRewrite.typeApplication mapping application,
            HirIdentityRewrite.fixedArray mapping array,
            CopyBounds.map mapping.Type bounds

        let oldCatalog = HirIdentityCatalog.ofSemantic oldInputs
        let newCatalog = HirIdentityCatalog.ofSemantic newInputs
        let oldScope = scope oldCatalog oldRow
        let newScope = scope newCatalog newRow
        let oldMetadata = metadata oldInputs oldRow
        let newMetadata = metadata newInputs newRow

        let normalized, references =
            HirIdentityCatalog.capture oldScope walk oldMetadata |> Helpers.get

        let fresh, freshReferences =
            HirIdentityCatalog.capture newScope walk newMetadata |> Helpers.get

        Assert.Equal(fresh, normalized)

        Assert.Equal(
            HirIdentityCatalog.referenceFingerprint freshReferences,
            HirIdentityCatalog.referenceFingerprint references
        )

        Assert.Equal(newMetadata, HirIdentityCatalog.recommit newScope walk normalized references |> Helpers.get)

        let missing = HirIdentityCatalog.ofSemantic { newInputs with Members = [] }

        Assert.Equal(
            Error HirIdentityCatalog.MissingOwner,
            HirIdentityCatalog.recommit (scope missing newRow) walk normalized references
        )

    [<Fact>]
    member _.``all typed domains and range endpoints roundtrip across shifted snapshots``() =
        let oldInputs, oldRow = fixture 0
        let newInputs, newRow = fixture 123

        let oldCatalog, newCatalog =
            HirIdentityCatalog.ofSemantic oldInputs, HirIdentityCatalog.ofSemantic newInputs

        let normalized, observed =
            HirIdentityCatalog.capture (scope oldCatalog oldRow) walk oldRow |> Helpers.get

        let normalizedFresh, observedFresh =
            HirIdentityCatalog.capture (scope newCatalog newRow) walk newRow |> Helpers.get

        Assert.Equal(normalizedFresh, normalized)
        Assert.Equal(observedFresh, observed)

        Assert.Equal(
            HirIdentityCatalog.referenceFingerprint observedFresh,
            HirIdentityCatalog.referenceFingerprint observed
        )

        let committed =
            HirIdentityCatalog.recommit (scope newCatalog newRow) walk normalized observed
            |> Helpers.get

        Assert.Equal(newRow, committed)
        let typeId, field, case, target, body, _, _, iface, conformance, _ = newRow

        Assert.Equal(
            Ok typeId,
            HirIdentityCatalog.typeReference newCatalog typeId
            |> Result.bind (HirIdentityCatalog.resolveType newCatalog)
        )

        Assert.Equal(
            Ok field,
            HirIdentityCatalog.fieldReference newCatalog field
            |> Result.bind (HirIdentityCatalog.resolveField newCatalog)
        )

        Assert.Equal(
            Ok case,
            HirIdentityCatalog.caseReference newCatalog case
            |> Result.bind (HirIdentityCatalog.resolveCase newCatalog)
        )

        Assert.Equal(
            Ok target,
            HirIdentityCatalog.functionReference newCatalog target
            |> Result.bind (HirIdentityCatalog.resolveFunction newCatalog)
        )

        Assert.Equal(
            Ok body,
            HirIdentityCatalog.bodyReference newCatalog body
            |> Result.bind (HirIdentityCatalog.resolveBody newCatalog)
        )

        Assert.Equal(
            Ok iface,
            HirIdentityCatalog.interfaceReference newCatalog iface
            |> Result.bind (HirIdentityCatalog.resolveInterface newCatalog)
        )

        Assert.Equal(
            Ok conformance,
            HirIdentityCatalog.conformanceReference newCatalog conformance
            |> Result.bind (HirIdentityCatalog.resolveConformance newCatalog)
        )

        let payload = newInputs.Members.Head.Cases.Head.Fields.Head.FieldId

        Assert.Equal(
            Ok payload,
            HirIdentityCatalog.fieldReference newCatalog payload
            |> Result.bind (HirIdentityCatalog.resolveField newCatalog)
        )

    [<Fact>]
    member _.``unrelated semantic additions cannot renumber a products references``() =
        let inputs, row = fixture 0
        let before = HirIdentityCatalog.ofSemantic inputs
        let first = HirIdentityCatalog.capture (scope before row) walk row |> Helpers.get
        SemanticTypeCatalog.registerStableTypeKey inputs.Types (TypeId.create 999) (key "probe/aaa/type/Unrelated")
        let after = HirIdentityCatalog.ofSemantic inputs
        Assert.Equal(first, HirIdentityCatalog.capture (scope after row) walk row |> Helpers.get)

    [<Fact>]
    member _.``actual bound and HIR recommit equal independently fresh complete bodies``() =
        let before, after =
            actual "", actual "let first = 1; let second = 2; _ = first + second;"

        let oldBound, newBound = before.Main.Value, after.Main.Value
        Assert.NotEqual(oldBound.Origin.Start, newBound.Origin.Start)

        let oldCatalog =
            HirIdentityCatalog.prepareBound (Helpers.builtins before.Module.Context) before.Module

        let newCatalog =
            HirIdentityCatalog.prepareBound (Helpers.builtins after.Module.Context) after.Module

        let normalized, observed =
            HirIdentityCatalog.capture
                (HirIdentityCatalog.boundScope oldCatalog oldBound |> Helpers.get)
                BoundRewrite.function'
                oldBound
            |> Helpers.get

        let current =
            HirIdentityCatalog.recommit
                (HirIdentityCatalog.boundScope newCatalog newBound |> Helpers.get)
                BoundRewrite.function'
                normalized
                observed
            |> Helpers.get

        Assert.Equal<BoundFunction>(newBound, current)
        let oldHir, newHir = Hir.lower before, Hir.lower after

        let oldBody =
            oldHir.Bodies
            |> List.find (fun value -> Some value.FunctionId = oldHir.MainFunctionId)

        let newBody =
            newHir.Bodies
            |> List.find (fun value -> Some value.FunctionId = newHir.MainFunctionId)

        let oldCatalog =
            HirIdentityCatalog.prepareHir (Helpers.builtins before.Module.Context) oldHir

        let newCatalog =
            HirIdentityCatalog.prepareHir (Helpers.builtins after.Module.Context) newHir

        let oldScope, newScope =
            HirIdentityCatalog.hirScope oldCatalog oldBody |> Helpers.get,
            HirIdentityCatalog.hirScope newCatalog newBody |> Helpers.get

        let normalized, observed =
            HirIdentityCatalog.capture oldScope HirIdentityRewrite.body oldBody
            |> Helpers.get

        let fresh, freshObserved =
            HirIdentityCatalog.capture newScope HirIdentityRewrite.body newBody
            |> Helpers.get

        Assert.Equal<HirBody>(fresh, normalized)
        Assert.Equal(freshObserved, observed)

        Assert.Equal(
            HirIdentityCatalog.referenceFingerprint freshObserved,
            HirIdentityCatalog.referenceFingerprint observed
        )

        let current =
            HirIdentityCatalog.recommit newScope HirIdentityRewrite.body normalized observed
            |> Helpers.get

        Assert.Equal<HirBody>(newBody, current)
        let builtins = Helpers.builtins after.Module.Context

        Hir.verify
            builtins
            { newHir with
                Bodies =
                    newHir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = current.FunctionId then
                            current
                        else
                            body) }
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``missing and ambiguous owners refuse forward and reverse domains``() =
        let inputs, row = fixture 0
        let typeId, field, _, target, body, _, _, iface, conf, _ = row
        let duplicate = FunctionId.create 5010

        let catalog =
            HirIdentityCatalog.ofSemantic
                { inputs with
                    Functions = inputs.Functions |> Map.add duplicate functionKey
                    Bodies = [ target, body; duplicate, BodyId.create 6010 ] }

        Assert.Equal(Error HirIdentityCatalog.AmbiguousOwner, HirIdentityCatalog.functionReference catalog target)
        Assert.Equal(Error HirIdentityCatalog.AmbiguousOwner, HirIdentityCatalog.resolveFunction catalog functionKey)

        let missing =
            HirIdentityCatalog.ofSemantic
                { inputs with
                    Interfaces = Map.empty
                    Conformances = Map.empty }

        Assert.Equal(Error HirIdentityCatalog.MissingOwner, HirIdentityCatalog.interfaceReference missing iface)
        Assert.Equal(Error HirIdentityCatalog.MissingOwner, HirIdentityCatalog.conformanceReference missing conf)

        Assert.Equal(
            Error HirIdentityCatalog.MissingOwner,
            HirIdentityCatalog.typeReference missing (TypeId.create 99999)
        )

        let conflicting =
            { inputs.Members.Head with
                Cases =
                    [ { inputs.Members.Head.Cases.Head with
                          Fields = inputs.Members.Head.Fields } ] }

        let catalog =
            HirIdentityCatalog.ofSemantic
                { inputs with
                    Members = [ conflicting ] }

        Assert.Equal(Error HirIdentityCatalog.AmbiguousOwner, HirIdentityCatalog.fieldReference catalog field)
        Assert.Equal(Ok(key "probe/main/type/Value"), HirIdentityCatalog.typeReference catalog typeId)

    [<Fact>]
    member _.``undeclared locals cleanups and conflicting declarations refuse capture``() =
        let inputs, row = fixture 0
        let catalog = HirIdentityCatalog.ofSemantic inputs
        let _, _, _, target, body, local, cleanup, _, _, _ = row
        let missing = HirIdentityCatalog.bodyScope catalog target body [] [] |> Helpers.get
        Assert.Equal(Error HirIdentityCatalog.MissingOwner, HirIdentityCatalog.capture missing walk row)

        Assert.Equal(
            Error HirIdentityCatalog.AmbiguousOwner,
            HirIdentityCatalog.bodyScope
                catalog
                target
                body
                [ local, IdentityLocalDeclaration.ReturnValue
                  local, IdentityLocalDeclaration.DefinedValue ]
                [ cleanup, IdentityCleanupDeclaration.DeferCleanup ]
        )

        Assert.Equal(
            Error HirIdentityCatalog.AmbiguousOwner,
            HirIdentityCatalog.bodyScope
                catalog
                target
                body
                [ local, IdentityLocalDeclaration.ReturnValue ]
                [ cleanup, IdentityCleanupDeclaration.DeferCleanup
                  cleanup, IdentityCleanupDeclaration.UseCleanup ]
        )

    [<Fact>]
    member _.``recommit resolves every recorded domain even when the output walker omits it``() =
        let inputs, row = fixture 0
        let before = HirIdentityCatalog.ofSemantic inputs

        let normalized, observed =
            HirIdentityCatalog.capture (scope before row) walk row |> Helpers.get

        let after = HirIdentityCatalog.ofSemantic { inputs with Interfaces = Map.empty }

        Assert.Equal(
            Error HirIdentityCatalog.MissingOwner,
            HirIdentityCatalog.recommit (scope after row) (fun _ value -> value) normalized observed
        )

    [<Fact>]
    member _.``source descriptors freeze shared backing and refuse invalid current endpoints``() =
        let inputs, row = fixture 0
        let catalog = HirIdentityCatalog.ofSemantic inputs
        let _, _, _, _, _, _, _, _, _, range = row
        let bodyScope = scope catalog row
        let endpoints = HirIdentityCatalog.rangeReference bodyScope range |> Helpers.get
        inputs.Coordinates.Spans.Starts[0] <- 999
        Assert.Equal(Ok range, HirIdentityCatalog.resolveRange bodyScope endpoints)

        Assert.Equal(
            Error HirIdentityCatalog.InvalidSource,
            HirIdentityCatalog.rangeReference bodyScope (TextRange.create -1 1)
        )

        Assert.Equal(Error HirIdentityCatalog.InvalidSource, HirIdentityCatalog.resolveRange bodyScope (999, 1000))

        let changed =
            { inputs with
                Coordinates = BodyReuse.emptySourceCoordinates }
            |> HirIdentityCatalog.ofSemantic

        Assert.Equal(
            Error HirIdentityCatalog.InvalidSource,
            HirIdentityCatalog.resolveRange (scope changed row) endpoints
        )

    [<Fact>]
    member _.``unsupported key owners refuse while ordinary key budgets cycles and defects throw``() =
        let parameter: SemanticGenericParameter =
            { TypeId = TypeId.create 400
              Name = "Unowned"
              Kind = ConcreteTypeKind }

        let catalog = SemanticTypeCatalog.create [] [] []
        SemanticTypeCatalog.registerParameter catalog parameter

        Assert.Equal(
            Error(SemanticTypeCatalog.UnsupportedTypeOwner parameter.TypeId),
            SemanticTypeCatalog.tryStableTypeKey catalog parameter.TypeId
        )

        Assert.Contains(
            "BND001",
            Assert
                .Throws<InvalidOperationException>(fun () ->
                    SemanticTypeCatalog.stableTypeKey catalog parameter.TypeId |> ignore)
                .Message
        )

        let cyclic = TypeId.create 401
        SemanticTypeCatalog.registerTupleIdentity catalog cyclic [ cyclic ]

        Assert.Contains(
            "cyclic",
            Assert
                .Throws<InvalidOperationException>(fun () ->
                    SemanticTypeCatalog.tryStableTypeKey catalog cyclic |> ignore)
                .Message
        )

        let deep = SemanticTypeCatalog.create [] [] []

        for slot in 1..256 do
            SemanticTypeCatalog.registerTupleIdentity deep (TypeId.create slot) [ TypeId.create (slot + 1) ]

        Assert.Contains(
            "finite budget",
            Assert
                .Throws<InvalidOperationException>(fun () ->
                    SemanticTypeCatalog.tryStableTypeKey deep (TypeId.create 1) |> ignore)
                .Message
        )

        let inputs, row = fixture 0
        let frozen = HirIdentityCatalog.ofSemantic inputs

        Assert.Equal(
            "sentinel",
            Assert
                .Throws<InvalidOperationException>(fun () ->
                    HirIdentityCatalog.capture (scope frozen row) (fun _ _ -> invalidOp "sentinel") row
                    |> ignore)
                .Message
        )

    [<Fact>]
    member _.``speculative identity freezing does not leave memo offers or admit an active body``() =
        let catalog = SemanticTypeCatalog.create [] [] []
        let leaf, tuple = TypeId.create 1, TypeId.create 2
        SemanticTypeCatalog.registerStableTypeKey catalog leaf (key "probe/main/type/Leaf")
        SemanticTypeCatalog.registerTupleIdentity catalog tuple [ leaf ]
        let before = SemanticTypeCatalog.stableTypeKeys catalog
        let frozen = SemanticTypeCatalog.identitySnapshot catalog

        Assert.True(
            match frozen[tuple] with
            | Ok _ -> true
            | Error _ -> false
        )

        Assert.Equal<Map<TypeId, StableKey>>(before, SemanticTypeCatalog.stableTypeKeys catalog)
        let layers = SemanticTypeCatalog.layers catalog
        layers.BeginBody()

        Assert.Contains(
            "BND002",
            Assert
                .Throws<InvalidOperationException>(fun () -> SemanticTypeCatalog.identitySnapshot catalog |> ignore)
                .Message
        )

        let context = Helpers.semanticContext ()
        layers.EndBody(context, context) |> ignore

    [<Fact>]
    member _.``immutable concurrent readers share exact normalized and recommitted results``() =
        let inputs, row = fixture 0
        let catalog = HirIdentityCatalog.ofSemantic inputs
        let bodyScope = scope catalog row
        let expected = HirIdentityCatalog.capture bodyScope walk row |> Helpers.get

        let tasks =
            Array.init 32 (fun _ ->
                Task.Run(fun () ->
                    for _ in 1..100 do
                        let normalized, observed =
                            HirIdentityCatalog.capture bodyScope walk row |> Helpers.get

                        Assert.Equal(expected, (normalized, observed))
                        Assert.Equal(Ok row, HirIdentityCatalog.recommit bodyScope walk normalized observed)))

        Task.WaitAll(tasks)

    [<Fact>]
    member _.``equal ranks with different stable type owner or source endpoints have different fingerprints``() =
        let inputs, row = fixture 0
        let catalog = HirIdentityCatalog.ofSemantic inputs

        let normalized, observed =
            HirIdentityCatalog.capture (scope catalog row) walk row |> Helpers.get

        let typeId, field, case, target, body, local, cleanup, iface, conf, origin = row
        SemanticTypeCatalog.registerStableTypeKey inputs.Types typeId (key "probe/main/type/Different")
        let changed = HirIdentityCatalog.ofSemantic inputs

        let fresh, different =
            HirIdentityCatalog.capture (scope changed row) walk row |> Helpers.get

        Assert.Equal(normalized, fresh)

        Assert.NotEqual(
            HirIdentityCatalog.referenceFingerprint observed,
            HirIdentityCatalog.referenceFingerprint different
        )

        let otherRow =
            typeId, field, case, target, body, local, cleanup, iface, conf, { origin with Start = origin.Start + 1 }

        let fresh, differentRange =
            HirIdentityCatalog.capture (scope catalog otherRow) walk otherRow |> Helpers.get

        Assert.Equal(normalized, fresh)

        Assert.NotEqual(
            HirIdentityCatalog.referenceFingerprint observed,
            HirIdentityCatalog.referenceFingerprint differentRange
        )

    [<Fact>]
    member _.``changed declaration roles cannot recommit an old body slot``() =
        let inputs, row = fixture 0
        let catalog = HirIdentityCatalog.ofSemantic inputs

        let normalized, observed =
            HirIdentityCatalog.capture (scope catalog row) walk row |> Helpers.get

        let _, _, _, target, body, local, cleanup, _, _, _ = row

        let current =
            HirIdentityCatalog.bodyScope
                catalog
                target
                body
                [ local, IdentityLocalDeclaration.ParameterValue ]
                [ cleanup, IdentityCleanupDeclaration.DeferCleanup ]
            |> Helpers.get

        Assert.Equal(
            Error HirIdentityCatalog.MissingOwner,
            HirIdentityCatalog.recommit current walk normalized observed
        )

    [<Fact>]
    member _.``declaration observations preserve mapping calls and never declare assignments or operands``() =
        let program = actual ""

        let function' =
            program.Module.Functions |> List.find (fun value -> value.Name = "Add")

        let ordinary, observing = ResizeArray<LocalId>(), ResizeArray<LocalId>()

        let mapping (calls: ResizeArray<LocalId>) =
            { BoundRewrite.identity with
                Local =
                    fun identity ->
                        calls.Add identity
                        LocalId.create (LocalId.value identity + 1000) }

        let before = BoundRewrite.function' (mapping ordinary) function'
        let declared = ResizeArray<LocalId * IdentityLocalDeclaration>()

        let observers: IdentityDeclarations =
            { Local = (fun local role -> declared.Add(local, role))
              Cleanup = (fun _ _ -> ()) }

        let after =
            BoundRewrite.functionWithDeclarations (Some observers) (mapping observing) function'

        Assert.Equal<BoundFunction>(before, after)
        Assert.Equal<LocalId list>(List.ofSeq ordinary, List.ofSeq observing)

        Assert.Single(
            declared
            |> Seq.filter (fun (_, role) -> role = IdentityLocalDeclaration.ParameterValue)
        )
        |> ignore

        Assert.Equal(3, declared.Count)
        Assert.All(declared, fun (identity, _) -> Assert.True(LocalId.value identity >= 1000))

    [<Fact>]
    member _.``deep mixed HIR capture and recommit use the existing iterative walker``() =
        let program = actual ""
        let hir = Hir.lower program

        let catalog =
            HirIdentityCatalog.prepareHir (Helpers.builtins program.Module.Context) hir

        let body =
            hir.Bodies
            |> List.find (fun value -> Some value.FunctionId = hir.MainFunctionId)

        let mutable nested = HirBlock(body.Statements, body.Origin)

        for _ in 1..20000 do
            nested <- HirBlock([ nested ], body.Origin)

        let deep = { body with Statements = [ nested ] }
        let bodyScope = HirIdentityCatalog.hirScope catalog deep |> Helpers.get

        let normalized, observed =
            HirIdentityCatalog.capture bodyScope HirIdentityRewrite.body deep |> Helpers.get

        let committed =
            HirIdentityCatalog.recommit bodyScope HirIdentityRewrite.body normalized observed
            |> Helpers.get

        let mutable cursor = committed.Statements
        let mutable depth = 0
        let mutable walking = true

        while walking do
            match cursor with
            | [ HirBlock(children, _) ] ->
                depth <- depth + 1
                cursor <- children
            | _ -> walking <- false

        Assert.Equal(20001, depth)
        Assert.Equal<HirStatement list>(body.Statements, cursor)

    [<Fact>]
    member _.``actual generic closure defer and pattern bodies preserve registered declaration owners``() =
        let program =
            bind
                "module Main; type Work = func(): i32; func Apply(value: i32): i32 { var offset = value + 1; let add: Work = [copy offset] || offset + 1; defer { offset = 0; } return match add() { 0 => 1, other => other, }; } func Keep[T](take value: T): T { let kept = value; return kept; } export func Main(): i32 { return Apply(Keep(40)); }"

        let builtins = Helpers.builtins program.Module.Context
        let boundCatalog = HirIdentityCatalog.prepareBound builtins program.Module
        let hir = Hir.lower program
        let catalog = HirIdentityCatalog.prepareHir builtins hir
        let bodies = hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body)
        Assert.Contains(bodies, fun body -> (FunctionKeys.text body.StableKey).Contains "/defer/")
        Assert.Contains(bodies, fun body -> (FunctionKeys.text body.StableKey).Contains "/closure/")

        for function' in
            program.Module.Functions
            @ (program.Module.FunctionTemplates |> List.map _.Function) do
            let bodyScope = HirIdentityCatalog.boundScope boundCatalog function' |> Helpers.get

            let normalized, observed =
                HirIdentityCatalog.capture bodyScope BoundRewrite.function' function'
                |> Helpers.get

            Assert.Equal<BoundFunction>(
                function',
                HirIdentityCatalog.recommit bodyScope BoundRewrite.function' normalized observed
                |> Helpers.get
            )

        for body in bodies do
            let bodyScope = HirIdentityCatalog.hirScope catalog body |> Helpers.get

            let normalized, observed =
                HirIdentityCatalog.capture bodyScope HirIdentityRewrite.body body |> Helpers.get

            Assert.Equal<HirBody>(
                body,
                HirIdentityCatalog.recommit bodyScope HirIdentityRewrite.body normalized observed
                |> Helpers.get
            )

        Hir.verify builtins hir |> Helpers.get |> ignore

    [<Fact>]
    member _.``actual HIR conformance without transported admitted origin refuses its demanded identity``() =
        let program = actual ""
        let hir = Hir.lower program

        let conformance: HirConformance =
            { ConformanceId = ConformanceId.create 12345
              ParentConformanceId = None
              Parameters = []
              Constraints = []
              TargetTypeId = program.Main.Value.ResultType
              InterfaceId = InterfaceId.create 12346
              InterfaceArguments = []
              AssociatedTypes = []
              AssociatedConstructors = []
              AssociatedConsts = []
              AssociatedRelations = []
              MethodBindings = [] }

        let catalog =
            HirIdentityCatalog.prepareHir
                (Helpers.builtins program.Module.Context)
                { hir with
                    Conformances = [ conformance ] }

        Assert.Equal(
            Error HirIdentityCatalog.UnsupportedOwner,
            HirIdentityCatalog.conformanceReference catalog conformance.ConformanceId
        )

    [<Fact>]
    member _.``callee and declared member slot collisions remain distinct from their normalized ranks``() =
        let inputs, row = fixture 0
        let typeId, field, case, target, body, local, cleanup, iface, conf, origin = row
        let callee = FunctionId.create 5100
        let called = typeId, field, case, callee, body, local, cleanup, iface, conf, origin

        let firstInputs =
            { inputs with
                Functions =
                    inputs.Functions
                    |> Map.add callee (key "probe/main/function/First" |> FunctionKeys.declared) }

        let secondInputs =
            { inputs with
                Functions =
                    inputs.Functions
                    |> Map.add callee (key "probe/main/function/Second" |> FunctionKeys.declared) }

        let first, second =
            HirIdentityCatalog.ofSemantic firstInputs, HirIdentityCatalog.ofSemantic secondInputs

        let normalized, observed =
            HirIdentityCatalog.capture (scope first row) walk called |> Helpers.get

        let current, different =
            HirIdentityCatalog.capture (scope second row) walk called |> Helpers.get

        Assert.Equal(normalized, current)

        Assert.NotEqual(
            HirIdentityCatalog.referenceFingerprint observed,
            HirIdentityCatalog.referenceFingerprint different
        )

        let member' = inputs.Members.Head

        let extra =
            { member'.Fields.Head with
                FieldId = FieldId.create 3999
                Name = "earlier" }

        let moved =
            HirIdentityCatalog.ofSemantic
                { firstInputs with
                    Members =
                        [ { member' with
                              Fields = extra :: member'.Fields } ] }

        let current, changedSlot =
            HirIdentityCatalog.capture (scope moved row) walk called |> Helpers.get

        Assert.Equal(normalized, current)

        Assert.NotEqual(
            HirIdentityCatalog.referenceFingerprint observed,
            HirIdentityCatalog.referenceFingerprint changedSlot
        )

        Assert.Equal(Ok target, HirIdentityCatalog.resolveFunction moved functionKey)

    [<Fact>]
    member _.``actual failure and catch declaration products recommit through ordinary bound and HIR owners``() =
        let program =
            bind
                "module Main; enum Problem { Bad } func Fail(): i32 fails Problem { fail Problem.Bad; } func Forward(): i32 fails Problem { return try Fail(); } export func Main(): i32 { let result = Forward() catch { _ => 42, }; return result; }"

        let builtins = Helpers.builtins program.Module.Context
        let boundCatalog = HirIdentityCatalog.prepareBound builtins program.Module

        for function' in program.Module.Functions do
            let bodyScope = HirIdentityCatalog.boundScope boundCatalog function' |> Helpers.get

            let normalized, observed =
                HirIdentityCatalog.capture bodyScope BoundRewrite.function' function'
                |> Helpers.get

            Assert.Equal<BoundFunction>(
                function',
                HirIdentityCatalog.recommit bodyScope BoundRewrite.function' normalized observed
                |> Helpers.get
            )

        let hir = Hir.lower program
        let catalog = HirIdentityCatalog.prepareHir builtins hir

        for body in hir.Bodies do
            let bodyScope = HirIdentityCatalog.hirScope catalog body |> Helpers.get

            let normalized, observed =
                HirIdentityCatalog.capture bodyScope HirIdentityRewrite.body body |> Helpers.get

            Assert.Equal<HirBody>(
                body,
                HirIdentityCatalog.recommit bodyScope HirIdentityRewrite.body normalized observed
                |> Helpers.get
            )

        Hir.verify builtins hir |> Helpers.get |> ignore

    [<Fact>]
    member _.``associated scalar owners use the same key walker with expected interface refusal``() =
        let inputs, row = fixture 0
        let typeId, _, _, _, _, _, _, interfaceId, _, _ = row
        let constantId = TypeId.create 22222

        let argument: SemanticConstantArgument =
            { TypeId = constantId
              Term =
                { ValueType = typeId
                  Expression =
                    ScalarAssociatedConstant
                        { Subject = typeId
                          Interface = interfaceId
                          Arguments = [ typeId ]
                          Name = "Count" } } }

        SemanticTypeCatalog.registerConstantArgument inputs.Types argument

        Assert.Equal(
            Error(SemanticTypeCatalog.MissingInterfaceOwner interfaceId),
            SemanticTypeCatalog.tryStableTypeKey inputs.Types constantId
        )

        SemanticTypeCatalog.registerStableInterfaceKey inputs.Types interfaceId inputs.Interfaces[interfaceId]
        let expected = SemanticTypeCatalog.stableTypeKey inputs.Types constantId
        Assert.Equal(Ok expected, SemanticTypeCatalog.tryStableTypeKey inputs.Types constantId)
        let catalog = HirIdentityCatalog.ofSemantic inputs

        Assert.Equal(
            Ok constantId,
            HirIdentityCatalog.typeReference catalog constantId
            |> Result.bind (HirIdentityCatalog.resolveType catalog)
        )

// Raw metadata transport carries every embedded identity without granting HIR or Copy admission.
[<Trait("Slice", "hir"); Trait("Category", "HirIdentityCatalog")>]
type HirIdentityMetadataTests() =
    static let t = TypeId.create
    static let f = FieldId.create
    static let c = CaseId.create

    static let mapping =
        { BoundRewrite.identity with
            Type = TypeId.value >> ((+) 100) >> TypeId.create
            Field = FieldId.value >> ((+) 200) >> FieldId.create
            Case = CaseId.value >> ((+) 300) >> CaseId.create
            Interface = InterfaceId.value >> ((+) 400) >> InterfaceId.create }

    static let callable offset : CallableContract =
        { UnsafeCallerObligation = true
          Scoped = true
          Escaping = false
          MustDrop = true
          NoAlloc = false
          NonBlocking = false
          Effects = Set.empty
          Blocking = NonBlocking
          NoPanic = true
          NoTrap = false
          Invocation = Take
          ParameterModes = [ Look; Take ]
          ParameterTypes = [ t (1 + offset); t (2 + offset) ]
          ResultType = t (3 + offset)
          FailureType = Some(t (4 + offset))
          Execution = Direct
          EntersRuntimeHost = false
          Relations = RelationDescriptor.independent
          AccessSummary = AccessSummary.independent }

    static let field offset : HirFieldDefinition =
        { FieldId = f (1 + 2 * offset)
          Name = "Payload"
          Type = t (2 + offset) }

    static let case offset : HirCaseDefinition =
        { CaseId = c (3 + 3 * offset)
          Name = "Ready"
          Fields = [ field offset ]
          DiscriminantBits = Some 17UL
          FlagsRole = FlagsComposite }

    static let definition offset kind : HirTypeDefinition =
        { TypeId = t (5 + offset)
          Name = "Metadata"
          Kind = kind
          Representation = Some(PackedCRepresentation 2)
          Sealed = true
          InlineOpaque = true
          ModuleOwned = true
          MoveOnlyRoot = true
          MustDropRoot = true
          NoSendRoot = true
          NoSuspendRoot = true
          EmptyCaseUpdateEligible = true
          Fields = [ field offset ]
          Cases = [ case offset ]
          FiniteScalar =
            Some
                { IntegerType = t (6 + offset)
                  Signed = false
                  Width = 16
                  Kind = FlagsDomain 17UL } }

    [<Fact>]
    member _.``HIR metadata transports every type kind and preserves nonidentity facts``() =
        let rows =
            [ HirStruct, HirStruct
              HirViewStruct, HirViewStruct
              HirEnum, HirEnum
              HirFlagsEnum, HirFlagsEnum
              HirUnion, HirUnion
              HirFailureSet [ t 1; t 2 ], HirFailureSet [ t 101; t 102 ]
              HirTuple [ t 1; t 2 ], HirTuple [ t 101; t 102 ]
              HirOpaque(t 1), HirOpaque(t 101)
              HirErasedInterface(InterfaceId.create 1), HirErasedInterface(InterfaceId.create 401)
              HirBox(t 1), HirBox(t 101)
              HirView(t 1), HirView(t 101)
              HirMutView(t 1), HirMutView(t 101)
              HirSpan(t 1), HirSpan(t 101)
              HirMutableSpan(t 1), HirMutableSpan(t 101)
              HirList(t 1), HirList(t 101)
              HirSmallList(t 1, t 2, KnownExtent 17UL), HirSmallList(t 101, t 102, KnownExtent 17UL)
              HirSmallList(t 1, t 2, DependentExtent(t 3)), HirSmallList(t 101, t 102, DependentExtent(t 103))
              HirSmallListIterator(t 1), HirSmallListIterator(t 101)
              HirOwnedArray(t 1), HirOwnedArray(t 101)
              HirShared(t 1), HirShared(t 101)
              HirWeak(t 1), HirWeak(t 101)
              HirAtomic(t 1), HirAtomic(t 101)
              HirRawPointer(NullableMutablePointer, t 1), HirRawPointer(NullableMutablePointer, t 101)
              HirCFunctionPointer(WinApi, [ t 1; t 2 ], t 3), HirCFunctionPointer(WinApi, [ t 101; t 102 ], t 103)
              HirCallable(callable 0), HirCallable(callable 100) ]

        for original, expected in rows do
            Assert.Equal(definition 100 expected, HirIdentityRewrite.typeDefinition mapping (definition 0 original))

        Assert.Equal(field 100, HirIdentityRewrite.fieldDefinition mapping (field 0))
        Assert.Equal(case 100, HirIdentityRewrite.caseDefinition mapping (case 0))

        let noScalar =
            { definition 0 HirStruct with
                FiniteScalar = None }

        Assert.True((HirIdentityRewrite.typeDefinition mapping noScalar).FiniteScalar.IsNone)

    [<Fact>]
    member _.``HIR application transport maps both member domains and exact extents``() =
        let application: HirTypeApplication =
            { TypeId = t 1
              TemplateTypeId = t 2
              Arguments = [ t 3; t 4 ]
              FieldIds = [ f 5, f 6; f 7, f 8 ]
              CaseIds = [ c 9, c 10 ]
              Concrete = false }

        let expected =
            { application with
                TypeId = t 101
                TemplateTypeId = t 102
                Arguments = [ t 103; t 104 ]
                FieldIds = [ f 205, f 206; f 207, f 208 ]
                CaseIds = [ c 309, c 310 ] }

        Assert.Equal(expected, HirIdentityRewrite.typeApplication mapping application)

        for original, expected in
            [ KnownExtent 0UL, KnownExtent 0UL
              KnownExtent 17UL, KnownExtent 17UL
              DependentExtent(t 3), DependentExtent(t 103) ] do
            let array: HirFixedArray =
                { TypeId = t 1
                  ElementTypeId = t 2
                  Length = original }

            let expectedArray: HirFixedArray =
                { TypeId = t 101
                  ElementTypeId = t 102
                  Length = expected }

            Assert.Equal(expectedArray, HirIdentityRewrite.fixedArray mapping array)

        let failure = InvalidOperationException "missing extent owner"

        let refusing =
            { mapping with
                Type =
                    fun identity ->
                        if identity = t 3 then
                            raise failure
                        else
                            mapping.Type identity }

        let array: HirFixedArray =
            { TypeId = t 1
              ElementTypeId = t 2
              Length = DependentExtent(t 3) }

        Assert.Same(
            failure,
            Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.fixedArray refusing array |> ignore)
        )

    [<Fact>]
    member _.``callable leaf preserves callback order counts and every other signature field``() =
        let calls = ResizeArray<TypeId>()

        let observing =
            { mapping with
                Type =
                    fun identity ->
                        calls.Add identity
                        mapping.Type identity }

        Assert.Equal(callable 100, BoundRewrite.callable observing (callable 0))
        Assert.Equal<TypeId>([ t 1; t 2; t 3; t 4 ], calls)

    [<Fact>]
    member _.``Copy bounds transport is total injective and carries only admitted subjects``() =
        let constraints =
            [ for identity in [ 1; 2; 3 ] ->
                  { Subject = t identity
                    InterfaceId = BuiltinPredicateIdentity.copyInterfaceId
                    Arguments = [] } ]

        let bounds = GenericBounds.copyBounds constraints
        let calls = ResizeArray<TypeId>()

        let transport identity =
            calls.Add identity
            mapping.Type identity

        let mapped = CopyBounds.map transport bounds
        Assert.Equal<TypeId>([ t 1; t 2; t 3 ], calls)

        for identity in [ 101; 102; 103 ] do
            Assert.True(CopyBounds.proves (t identity) mapped)

        for identity in [ 1; 2; 3; 104 ] do
            Assert.False(CopyBounds.proves (t identity) mapped)

        calls.Clear()
        CopyBounds.map transport CopyBounds.concrete |> ignore
        Assert.Empty calls

        let failure = InvalidOperationException "missing Copy subject"

        let missing identity =
            if identity = t 2 then
                raise failure
            else
                mapping.Type identity

        Assert.Same(
            failure,
            Assert.Throws<InvalidOperationException>(fun () -> CopyBounds.map missing bounds |> ignore)
        )

        Assert.Throws<InvalidOperationException>(fun () -> CopyBounds.map (fun _ -> t 100) bounds |> ignore)
        |> ignore

        Assert.True(CopyBounds.proves (t 2) bounds)
        Assert.True(CopyBounds.proves (t 102) (CopyBounds.map mapping.Type bounds))
