// What this file is:
// Tests of PERF-IDENTITY-001 T4.5 (member MIRID): function-local MIR local numbering and the
// application local maps it relies on. `MirLocalNumberingTests` is an xUnit class of the MIR
// domain.
// What it does:
// Also pins total typed MIR identity translation through semantic constant/atomic/unsafe
// leaves, function headers, cleanup and continuation metadata, and source coordinates.
// Pins that a template-to-copy local map fails closed: a template local without a copy (or a
// copy without a template local) is an invariant failure at every owner that maps through an
// application (instantiation's body rewrite, the boundary-loan program, borrow diagnostics),
// never the raw local id. Pins that every function numbers its own locals from one (closures,
// defers and instances included) and that adding an unrelated function moves no other function's
// locals.
// Why and how:
// With locals numbered per function, a raw template id names an unrelated local of the instance
// (wrong code), so the maps must be total. The forged cases drop one application row from a
// lowered SemanticGeneric body and drive the owners directly.
namespace Buk.Tests

open System
open System.IO
open Buk.Compiler
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

// The raw HIR translator shares semantic leaf owners with MIR and never grants admission.
// Exact expected operands, mixed trees and deep inputs pin its complete traversal.
[<Trait("Slice", "hir"); Trait("Category", "MirIdentity")>]
type HirIdentityRewriteTests() =
    static let template =
        Helpers.bind "module Main; export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> Hir.lower
        |> _.Bodies
        |> List.head

    static let mapping =
        { BoundRewrite.identity with
            Type = TypeId.value >> ((+) 100) >> TypeId.create
            Field = FieldId.value >> ((+) 200) >> FieldId.create
            Case = CaseId.value >> ((+) 300) >> CaseId.create
            Function = FunctionId.value >> ((+) 400) >> FunctionId.create
            Body = BodyId.value >> ((+) 500) >> BodyId.create
            Local = LocalId.value >> ((+) 600) >> LocalId.create
            Cleanup = CleanupId.value >> ((+) 700) >> CleanupId.create
            Interface = InterfaceId.value >> ((+) 800) >> InterfaceId.create
            Range = fun range -> { range with Start = range.Start + 900 } }

    // Builders spell the expected translated identities directly, without invoking the walker.
    static let rows shifted =
        let type' n =
            TypeId.create (n + if shifted then 100 else 0)

        let field n =
            FieldId.create (n + if shifted then 200 else 0)

        let case n =
            CaseId.create (n + if shifted then 300 else 0)

        let target n =
            FunctionId.create (n + if shifted then 400 else 0)

        let local n =
            LocalId.create (n + if shifted then 600 else 0)

        let cleanup n =
            CleanupId.create (n + if shifted then 700 else 0)

        let interface' n =
            InterfaceId.create (n + if shifted then 800 else 0)

        let range n =
            TextRange.create (n + if shifted then 900 else 0) 2

        let item kind : HirExpression =
            { Kind = kind
              Type = type' 3
              Origin = range 1 }

        let operand = item (HirLocal(local 7))

        let edge =
            HirPropagate(HirFailureSetConversion(type' 10, type' 11, [ type' 12, Some(target 13) ]))

        let evidence =
            { Site = UnsafeSiteId.create "Main" "Value" AssumeAlignment (range 14)
              Reason = "caller alignment"
              AssertedProofClasses = Set.singleton AlignmentProof }

        let pattern =
            HirAlternativePattern
                [ HirCasePattern(type' 3, case 5, [ HirBinding(local 7, true, range 4) ])
                  HirProductPattern(
                      type' 3,
                      [ field 4, HirScalarPattern(type' 3, SignedPatternValue 1L, SignedPatternValue 2L) ]
                  ) ]

        let arm: HirMatchArm =
            { Pattern = pattern
              Selection = Some(type' 3)
              Condition = Some operand
              Value = operand
              Origin = range 4 }

        let plan =
            { Orders = [ AtomicAcquireRelease; AtomicAcquire ]
              ResultCases =
                Some
                    { Exchanged = case 5
                      Mismatch = case 6
                      Spurious = Some(case 7) } }

        [ HirConstantParameter(type' 3)
          HirAssociatedConstant
              { Subject = type' 3
                Interface = interface' 9
                Arguments = [ type' 10 ]
                Name = "Length" }
          HirLocal(local 7)
          HirFunctionAddress(target 6)
          HirInterfaceMethodAddress(type' 3, interface' 9, target 6, [ type' 10 ])
          HirTransfer(true, Some(cleanup 8), operand)
          HirPass(0, Take, true, Some(cleanup 8), operand)
          HirCall(target 6, Some(type' 10), Some edge, [ operand ])
          HirCallableCall(operand, Some(type' 10), Some edge, [ operand ])
          HirClosedThunk(target 6, [ field 4, operand ], type' 3, Some(type' 10))
          HirBoxCreate(type' 3, edge, [ operand ])
          HirListReserve(operand, operand, edge)
          HirListAdd(false, operand, operand, type' 3, field 4, field 5, edge)
          HirSmallListSet(operand, operand, operand, type' 3, field 4, field 5, edge)
          HirInterfaceCall(type' 3, interface' 9, target 6, Some(type' 10), Some edge, [ operand ], [ type' 12 ])
          HirOpaquePack(type' 3, operand)
          HirErasedPack(type' 3, interface' 9, operand)
          HirUnary(HirViewFromRaw evidence, operand)
          HirUnary(HirMutViewFromRaw evidence, operand)
          HirUnary(HirRetainedCallbackFinish(target 6), operand)
          HirUnary(HirProcessArgumentCount(target 6), operand)
          HirUnary(HirProcessArgument(target 6), operand)
          HirBinary(operand, HirSpanFromRaw evidence, operand)
          HirBinary(operand, HirMutableSpanFromRaw evidence, operand)
          HirBinary(operand, HirRetainedCallbackStart(target 6), operand)
          HirBinary(operand, HirScopeSpawn(target 6), operand)
          HirBinary(operand, HirStructuredChildStart(target 6), operand)
          HirAtomicOperation(AtomicCompareExchangeWeak, plan, [ operand ])
          HirStructuredCallbackScope(target 6, [ operand ])
          HirMutableSpanGetDisjointMutChecked(operand, operand, type' 3, case 5, case 6, edge)
          HirProduct(type' 3, [ field 4, operand ])
          HirFixedArray [ operand ]
          HirFixedArrayRepeat(operand, DependentExtent(type' 3))
          HirField(operand, field 4)
          HirSumCase(type' 3, case 5, [ operand ])
          HirMatch(operand, local 7, [ arm ], local 8)
          HirBlockValue([ HirAssignment(local 7, operand, range 4) ], operand)
          HirIs(operand, local 7, pattern, local 8, true)
          HirFail(local 7, operand, type' 3, edge)
          HirCatch(operand, local 7, operand, local 8)
          HirAttempt(operand, case 5, case 6, local 7, local 8)
          HirTryResult(operand, case 5, field 4, case 6, field 5, local 7, type' 3, edge)
          HirAwait(AwaitForProtocol(target 6), operand)
          HirScratchAllocator(local 7, DependentExtent(type' 3)) ]
        |> List.map item

    [<Fact>]
    member _.``HIR translation rewrites semantic leaves nested patterns and body headers``() =
        let raw, expected = rows false, rows true

        let body shifted expressions =
            let d offset n = n + if shifted then offset else 0
            let range n = TextRange.create (d 900 n) 2

            { template with
                FunctionId = FunctionId.create (d 400 1)
                BodyId = BodyId.create (d 500 2)
                OwnerTypeId = Some(TypeId.create (d 100 3))
                Parameters =
                    [ { LocalId = LocalId.create (d 600 4)
                        Role = Ordinary
                        Mode = Take
                        Type = TypeId.create (d 100 5)
                        Origin = range 6 } ]
                ResultType = TypeId.create (d 100 7)
                FailureType = Some(TypeId.create (d 100 8))
                TakeFailureDispositions =
                    [ 0,
                      [ Transferred(TypeId.create (d 100 9))
                        Discharged(FunctionId.create (d 400 10))
                        EnvironmentDischarged(TypeId.create (d 100 11))
                        Committed(FunctionId.create (d 400 12))
                        Invoked(TypeId.create (d 100 13))
                        Returned ] ]
                UnsafeCalls =
                    [ { Target = HirUnsafeFunction(FunctionId.create (d 400 14))
                        Origin = range 15
                        Reason = "caller" }
                      { Target = HirUnsafeCallable(TypeId.create (d 100 16))
                        Origin = range 17
                        Reason = "callable" } ]
                Statements =
                    expressions
                    |> List.map (fun value -> HirReturn(LocalId.create (d 600 18), value, range 19))
                Origin = range 20 }

        Assert.Equal<HirBody>(body true expected, HirIdentityRewrite.body mapping (body false raw))
        Assert.Equal<HirBody>(body false raw, HirIdentityRewrite.body BoundRewrite.identity (body false raw))

    [<Fact>]
    member _.``HIR cleanup statements and observing mappings share the same complete walk``() =
        let raw = List.head (rows false)

        let statement =
            HirBlock(
                [ HirUse(
                      CleanupId.create 8,
                      LocalId.create 7,
                      StaticCleanupTarget(FunctionId.create 6),
                      raw,
                      raw.Origin
                  )
                  HirUse(
                      CleanupId.create 9,
                      LocalId.create 10,
                      CallableEnvironmentCleanupTarget(TypeId.create 11),
                      raw,
                      raw.Origin
                  )
                  HirDefer(
                      CleanupId.create 8,
                      FunctionId.create 6,
                      [ LocalId.create 7, Take, TypeId.create 3, Some(CleanupId.create 9) ],
                      raw.Origin
                  )
                  HirIf(
                      raw,
                      [ HirWhile(raw, [ HirContinue raw.Origin ], raw.Origin) ],
                      [ HirLoop([ HirBreak raw.Origin ], raw.Origin) ],
                      raw.Origin
                  )
                  HirAwaitFor(
                      [ HirLocalDeclaration(LocalId.create 7, true, raw, raw.Origin)
                        HirFieldAssignment(raw, raw, raw.Origin)
                        HirExpressionStatement(raw, raw.Origin) ],
                      raw.Origin
                  ) ],
                raw.Origin
            )

        let seen = System.Collections.Generic.HashSet<int>()

        let observing =
            { BoundRewrite.identity with
                Function =
                    fun id ->
                        seen.Add(FunctionId.value id) |> ignore
                        id }

        let body =
            { template with
                Statements = [ statement ] }

        Assert.Equal<HirBody>(body, HirIdentityRewrite.body observing body)
        Assert.Contains(6, seen)
        let moved = HirIdentityRewrite.body mapping body

        match moved.Statements with
        | [ HirBlock(HirUse(cleanup, local, StaticCleanupTarget target, _, origin) :: HirUse(_,
                                                                                             _,
                                                                                             CallableEnvironmentCleanupTarget typeId,
                                                                                             _,
                                                                                             _) :: HirDefer(_,
                                                                                                            deferred,
                                                                                                            captures,
                                                                                                            _) :: _,
                     _) ] ->
            Assert.Equal(CleanupId.create 708, cleanup)
            Assert.Equal(LocalId.create 607, local)
            Assert.Equal(FunctionId.create 406, target)
            Assert.Equal(TypeId.create 111, typeId)
            Assert.Equal(FunctionId.create 406, deferred)

            Assert.Equal<(LocalId * PassingMode * TypeId * CleanupId option) list>(
                [ LocalId.create 607, Take, TypeId.create 103, Some(CleanupId.create 709) ],
                captures
            )

            Assert.Equal(TextRange.create 901 2, origin)
        | _ -> invalidOp "fixture lost its cleanup statements"

    [<Fact>]
    member _.``HIR deep mixed value blocks and patterns use a bounded call stack``() =
        let depth = 20000

        let mutable value: HirExpression =
            { Kind = HirLocal(LocalId.create 1)
              Type = TypeId.create 2
              Origin = TextRange.create 3 1 }

        for _ in 1..depth do
            value <-
                { value with
                    Kind =
                        HirBlockValue(
                            [ HirExpressionStatement(value, value.Origin) ],
                            { value with Kind = HirUnitConstant }
                        ) }

        let mutable pattern = HirBinding(LocalId.create 4, true, TextRange.create 5 1)

        for _ in 1..depth do
            pattern <- HirAlternativePattern [ pattern ]

        let body =
            { template with
                Statements =
                    [ HirExpressionStatement(value, value.Origin)
                      HirExpressionStatement(
                          { value with
                              Kind =
                                  HirIs(
                                      { value with Kind = HirUnitConstant },
                                      LocalId.create 6,
                                      pattern,
                                      LocalId.create 7,
                                      false
                                  ) },
                          value.Origin
                      ) ] }

        let shifted = HirIdentityRewrite.body mapping body

        let mutable node =
            match shifted.Statements.Head with
            | HirExpressionStatement(value, _) -> value
            | _ -> invalidOp "fixture root"

        let mutable count = 0

        while count < depth do
            match node.Kind with
            | HirBlockValue([ HirExpressionStatement(child, origin) ], tail) ->
                Assert.Equal(TextRange.create 903 1, origin)
                Assert.Equal(TypeId.create 102, tail.Type)
                node <- child
                count <- count + 1
            | _ -> invalidOp "deep mixed tree ended early"

        Assert.Equal(HirLocal(LocalId.create 601), node.Kind)

        match shifted.Statements[1] with
        | HirExpressionStatement({ Kind = HirIs(_, _, root, _, _) }, _) ->
            let mutable current = root

            for _ in 1..depth do
                match current with
                | HirAlternativePattern [ child ] -> current <- child
                | _ -> invalidOp "deep pattern ended early"

            Assert.Equal(HirBinding(LocalId.create 604, true, TextRange.create 905 1), current)
        | _ -> invalidOp "fixture pattern root"

    [<Fact>]
    member _.``HIR rewrite equals lowering the same translated bound bodies``() =
        let bound =
            Helpers.bind
                "module Main; func Keep[T](take value: T): T { let held = value; return held; } export func Main(): i32 { let value = match 1 { 1 => 42, other => other, }; return Keep(value); }"
            |> Helpers.get

        let localMapping =
            { BoundRewrite.identity with
                Local = LocalId.value >> ((+) 1000) >> LocalId.create
                Range =
                    fun range ->
                        { range with
                            Start = range.Start + 2000 } }

        let before = Hir.lower bound

        let shifted =
            { bound with
                Module =
                    { bound.Module with
                        Functions = List.map (BoundRewrite.function' localMapping) bound.Module.Functions
                        FunctionTemplates =
                            bound.Module.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Function = BoundRewrite.function' localMapping template.Function }) } }
            |> Hir.lower

        Assert.Equal<HirBody list>(shifted.Bodies, List.map (HirIdentityRewrite.body localMapping) before.Bodies)

        Assert.Equal<HirBody list>(
            shifted.FunctionTemplates |> List.map _.Body,
            before.FunctionTemplates
            |> List.map (_.Body >> HirIdentityRewrite.body localMapping)
        )

    [<Fact>]
    member _.``HIR nested semantic and unsafe coordinate refusals reach their actual owners``() =
        let expression =
            rows false
            |> List.find (fun value ->
                match value.Kind with
                | HirTryResult _ -> true
                | _ -> false)

        let body =
            { template with
                Statements = [ HirExpressionStatement(expression, expression.Origin) ] }

        let rejected =
            { mapping with
                Field = fun _ -> invalidOp "unmapped result field" }

        Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.body rejected body |> ignore)
        |> ignore

        let awaited =
            rows false
            |> List.find (fun value ->
                match value.Kind with
                | HirAwait _ -> true
                | _ -> false)

        let rejected =
            { mapping with
                Function =
                    fun id ->
                        if id = FunctionId.create 6 then
                            invalidOp "unmapped await protocol"
                        else
                            mapping.Function id }

        Assert.Throws<InvalidOperationException>(fun () ->
            HirIdentityRewrite.body
                rejected
                { body with
                    Statements = [ HirExpressionStatement(awaited, awaited.Origin) ] }
            |> ignore)
        |> ignore

        let unsafe =
            rows false
            |> List.find (fun value ->
                match value.Kind with
                | HirUnary(HirViewFromRaw _, _) -> true
                | _ -> false)

        let rejected =
            { mapping with
                Range =
                    fun range ->
                        if range.Start = 14 then
                            invalidOp "unrepresentable unsafe coordinate"
                        else
                            mapping.Range range }

        Assert.Throws<InvalidOperationException>(fun () ->
            HirIdentityRewrite.body
                rejected
                { body with
                    Statements = [ HirExpressionStatement(unsafe, unsafe.Origin) ] }
            |> ignore)
        |> ignore

    [<Fact>]
    member _.``HIR nested unmapped identities and source ranges refuse a complete result``() =
        for expression in rows false do
            let body =
                { template with
                    Statements = [ HirExpressionStatement(expression, expression.Origin) ] }

            let rejecting =
                { mapping with
                    Type = fun _ -> invalidOp "unmapped HIR type" }

            Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.body rejecting body |> ignore)
            |> ignore

        let raw =
            { template with
                Statements = [ HirExpressionStatement(List.head (rows false), TextRange.create 1 2) ] }

        let rejecting =
            { mapping with
                Range = fun _ -> invalidOp "unrepresentable HIR coordinate" }

        Assert.Throws<InvalidOperationException>(fun () -> HirIdentityRewrite.body rejecting raw |> ignore)
        |> ignore

    [<Fact>]
    member _.``HIR declaration observations cover implicit roles while references keep their original mappings``() =
        let expressions = rows false
        let raw = List.head expressions

        let body =
            { template with
                Parameters =
                    [ { LocalId = LocalId.create 4
                        Role = Ordinary
                        Mode = Look
                        Type = raw.Type
                        Origin = raw.Origin } ]
                Statements =
                    [ yield!
                          expressions
                          |> List.map (fun value -> HirReturn(LocalId.create 18, value, value.Origin))
                      HirLocalDeclaration(LocalId.create 56, false, raw, raw.Origin)
                      HirUse(
                          CleanupId.create 8,
                          LocalId.create 55,
                          StaticCleanupTarget(FunctionId.create 6),
                          raw,
                          raw.Origin
                      )
                      HirDefer(
                          CleanupId.create 9,
                          FunctionId.create 6,
                          [ LocalId.create 55, Look, raw.Type, Some(CleanupId.create 99) ],
                          raw.Origin
                      ) ] }

        let localRoles = ResizeArray<LocalId * IdentityLocalDeclaration>()
        let cleanupRoles = ResizeArray<CleanupId * IdentityCleanupDeclaration>()

        let observers: IdentityDeclarations =
            { Local = (fun local role -> localRoles.Add(local, role))
              Cleanup = (fun cleanup role -> cleanupRoles.Add(cleanup, role)) }

        let ordinaryCalls, observingCalls = ResizeArray<LocalId>(), ResizeArray<LocalId>()

        let withCalls (calls: ResizeArray<LocalId>) =
            { mapping with
                Local =
                    fun local ->
                        calls.Add local
                        mapping.Local local }

        let ordinary = HirIdentityRewrite.body (withCalls ordinaryCalls) body

        let observing =
            HirIdentityRewrite.bodyWithDeclarations (Some observers) (withCalls observingCalls) body

        Assert.Equal<HirBody>(ordinary, observing)
        Assert.Equal<LocalId list>(List.ofSeq ordinaryCalls, List.ofSeq observingCalls)

        Assert.Equal<Set<IdentityLocalDeclaration>>(
            Set.ofList
                [ IdentityLocalDeclaration.ParameterValue
                  IdentityLocalDeclaration.PatternValue
                  IdentityLocalDeclaration.DefinedValue
                  IdentityLocalDeclaration.MatchSubject
                  IdentityLocalDeclaration.MatchResult
                  IdentityLocalDeclaration.IsSubject
                  IdentityLocalDeclaration.IsResult
                  IdentityLocalDeclaration.FailValue
                  IdentityLocalDeclaration.CatchError
                  IdentityLocalDeclaration.CatchResult
                  IdentityLocalDeclaration.AttemptSuccess
                  IdentityLocalDeclaration.AttemptError
                  IdentityLocalDeclaration.TryValue
                  IdentityLocalDeclaration.ScratchAllocator
                  IdentityLocalDeclaration.ReturnValue
                  IdentityLocalDeclaration.UseValue ],
            localRoles |> Seq.map snd |> Set.ofSeq
        )

        Assert.Equal<(CleanupId * IdentityCleanupDeclaration) list>(
            [ CleanupId.create 708, IdentityCleanupDeclaration.UseCleanup
              CleanupId.create 709, IdentityCleanupDeclaration.DeferCleanup ],
            List.ofSeq cleanupRoles
        )

[<Trait("Slice", "mir")>]
[<Trait("Category", "MirIdentity")>]
type MirLocalNumberingTests() =
    // One ordinary application of a template with a declared and a pattern local.
    static let source =
        "module Main; func Keep[T](take value: T, flag: i32): T { let kept = value; let level = match flag { 1 => 1, other => other + 1, }; _ = level; return kept; } export func Main(): i32 { return Keep(42, 1); }"

    static let lowered () =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let _, body = ApplicationLocalsShape.parts (box (Pipeline.lower builtins hir))
        builtins, body

    // The body with the application's last row removed, that row, and the application.
    static let withoutLastRow (body: UncheckedMir) =
        let application =
            body.FunctionApplications
            |> List.find (fun application -> application.LocalIds.Length >= 2)

        let removed = List.last application.LocalIds

        let forged =
            { body with
                FunctionApplications =
                    body.FunctionApplications
                    |> List.map (fun candidate ->
                        if candidate = application then
                            { candidate with
                                LocalIds = List.take (application.LocalIds.Length - 1) application.LocalIds }
                        else
                            candidate) }

        forged, removed, application

    // The locals of one function in a deterministic structural walk order.
    static let localSequence (function': MirFunction) =
        let flags =
            System.Reflection.BindingFlags.Public
            ||| System.Reflection.BindingFlags.NonPublic

        let locals = ResizeArray<int>()

        let rec walk (value: obj) =
            match value with
            | null
            | :? string
            | :? FunctionId -> ()
            | :? LocalId as local -> locals.Add(LocalId.value local)
            | _ ->
                let valueType = value.GetType()

                if valueType.IsPrimitive || valueType.IsEnum then
                    ()
                elif Microsoft.FSharp.Reflection.FSharpType.IsRecord(valueType, flags) then
                    Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(value, flags)
                    |> Array.iter walk
                elif Microsoft.FSharp.Reflection.FSharpType.IsTuple valueType then
                    Microsoft.FSharp.Reflection.FSharpValue.GetTupleFields value |> Array.iter walk
                elif (value :? System.Collections.IEnumerable) then
                    for item in value :?> System.Collections.IEnumerable do
                        walk item
                elif Microsoft.FSharp.Reflection.FSharpType.IsUnion(valueType, flags) then
                    let _, items =
                        Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(value, valueType, flags)

                    items |> Array.iter walk

        walk (box function')
        List.ofSeq locals

    static let loweredFunctions (source: string) =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let _, body = ApplicationLocalsShape.parts (box (Pipeline.lower builtins hir))
        (body.FunctionTemplates |> List.map _.Function) @ body.Functions

    // Closures (with captures), a defer, a pattern match and a generic application.
    static let shapes =
        "type Work = func(): i32; func Apply(value: i32): i32 { var offset = value + 1; let add: Work = [copy offset] || offset + 1; defer { offset = 0; } return match add() { 0 => 1, other => other, }; } func Keep[T](take value: T): T { let kept = value; return kept; } export func Main(): i32 { let start = 20; return Apply(Keep(start)) + 1; }"

    [<Fact>]
    member _.``an application local map is total: an unmapped local is an invariant failure``() =
        let functionId = FunctionId.create 9

        let rows =
            [ LocalId.create 1, LocalId.create 7; LocalId.create 2, LocalId.create 8 ]

        let copies = Map.ofList rows
        let templates = MirApplicationLocals.templates rows

        Assert.Equal(LocalId.create 8, MirApplicationLocals.copyOf functionId copies (LocalId.create 2))
        Assert.Equal(LocalId.create 1, MirApplicationLocals.templateOf functionId templates (LocalId.create 7))

        Assert.Throws<InvalidOperationException>(fun () ->
            MirApplicationLocals.copyOf functionId copies (LocalId.create 3) |> ignore)
        |> ignore

        Assert.Throws<InvalidOperationException>(fun () ->
            MirApplicationLocals.templateOf functionId templates (LocalId.create 3)
            |> ignore)
        |> ignore

    [<Fact>]
    member _.``instantiation rejects a template local the application does not map``() =
        let builtins, body = lowered ()
        Assert.True(MirMaterialization.materializeFunctions builtins true body |> Result.isOk)
        let forged, _, _ = withoutLastRow body

        Assert.Throws<InvalidOperationException>(fun () ->
            MirMaterialization.materializeFunctions builtins true forged |> ignore)
        |> ignore

    [<Fact>]
    member _.``a borrow diagnostic of an instance rejects a copy local without a template local``() =
        let _, body = lowered ()
        let forged, (_, removedCopy), application = withoutLastRow body
        let _, keptCopy = application.LocalIds.Head

        let _, localOrigin, _, _, _ =
            BorrowDiagnostics.sourceOrigins forged application.FunctionId

        localOrigin keptCopy |> ignore

        Assert.Throws<InvalidOperationException>(fun () -> localOrigin removedCopy |> ignore)
        |> ignore

    [<Fact>]
    member _.``every function numbers its own locals from one, below every temporary of lowering``() =
        let functions = loweredFunctions ("module Main; " + shapes)

        let withLocals =
            functions
            |> List.filter (fun function' -> not (localSequence function').IsEmpty)

        Assert.True(withLocals.Length >= 3)

        for function' in withLocals do
            let locals = localSequence function' |> List.distinct
            Assert.Equal(1, List.min locals)
            // Lowering numbers its temporaries from 1 <<< 30 and renames them into the function's
            // own space when the function is complete.
            Assert.True(List.max locals <= 4096, $"function {function'.FunctionId} keeps local {List.max locals}")

        // Equal function-local numbers occur in several functions: every cross-function table must
        // key by (function, local), which the corpus' native runs of closures, async frames,
        // defers, cleanups and instances exercise.
        Assert.True(
            withLocals
            |> List.filter (fun function' -> localSequence function' |> List.contains 1)
            |> List.length
            >= 3
        )

    [<Fact>]
    member _.``a function's locals do not move when an unrelated function is added before it``() =
        let original = loweredFunctions ("module Main; " + shapes) |> List.map localSequence

        let edited =
            loweredFunctions (
                "module Main; func Unrelated(value: i32): i32 { let doubled = value + value; let tripled = doubled + value; return match tripled { 0 => doubled, other => other, }; } "
                + shapes
            )
            |> List.map localSequence

        Assert.Equal(original.Length + 1, edited.Length)

        // Removing exactly one function's sequence from the edited program gives the original's.
        Assert.Contains([ 0 .. edited.Length - 1 ], fun index -> List.removeAt index edited = original)

    [<Fact>]
    member _.``a new local of a function comes from that function's own space``() =
        for function' in loweredFunctions ("module Main; " + shapes) do
            let locals = localSequence function'
            let expected = (0 :: locals |> List.max) + 1
            Assert.Equal(LocalId.create expected, MirFunctionLocals.next function')

    [<Fact>]
    member _.``the boundary-loan program rejects a template local the application does not map``() =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let produced =
            MirLowering.lower builtins hir
            |> MirSummaryScheduler.produceWithWork ignore builtins

        let body = produced.Body
        let sourceLocals = Set.ofList body.SourceLocals

        // Drop one declared-local row of the application, as a corrupted sealed mapping would.
        let application, row =
            body.ApplicationLocals
            |> List.pick (fun application ->
                application.LocalIds
                |> List.tryFind (fun (template, _) -> sourceLocals.Contains(application.TemplateFunctionId, template))
                |> Option.map (fun row -> application, row))

        // Annotated: a partial application (an added parameter) must not compile as a value.
        let program (applications: MirApplicationLocals list) : BoundaryLoanProgram =
            let definitions = body.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList
            let arrays = body.FixedArrays |> List.map (fun row -> row.TypeId, row) |> Map.ofList

            BorrowModel.boundaryLoanProgram
                body.Phase
                ignore
                (MirFacts.functionStructures ())
                builtins
                (body.TypeConstructors |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
                (body.TypeApplications |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
                definitions
                arrays
                (MirFacts.createCrossingFacts builtins definitions arrays)
                (body.Functions |> List.map (fun row -> row.FunctionId, row) |> Map.ofList)
                (MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body body.Functions)
                (body.ImportedFunctions
                 |> List.map (fun row -> row.FunctionId, row)
                 |> Map.ofList)
                Map.empty
                (MirFacts.conformanceIndex body.Conformances)
                produced.States
                sourceLocals
                (Set.ofList body.SourcePatternLocals)
                applications
                (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                body.ImportedFunctionTemplateIds
                (MirFacts.genericParameterTypes body)
                (MirFacts.copyBoundTypes body)
                Map.empty
                (MirDiagnosticOrder.pointOrder body)

        program body.ApplicationLocals |> ignore

        let forged =
            body.ApplicationLocals
            |> List.map (fun candidate ->
                if candidate = application then
                    { candidate with
                        LocalIds = candidate.LocalIds |> List.filter ((<>) row) }
                else
                    candidate)

        Assert.Throws<InvalidOperationException>(fun () -> program forged |> ignore)
        |> ignore

[<Trait("Slice", "mir"); Trait("Category", "MirIdentity")>]
type MirFunctionKeyTransportTests() =
    // Coordinate fixtures use the ordinary observing binder with an independently empty
    // retained executor. Releasing its products leaves only the returned immutable module.
    static let bindCoordinates source =
        let queries = QueryExecutor(retained = true)
        queries.BeginRequest()
        let context = Helpers.semanticContext ()

        let reuse: BodyReuseInputs =
            { Queries = queries
              Cancellation = Threading.CancellationToken.None
              Package = "coordinate-tests"
              Environment = "coordinate-tests" }

        try
            Helpers.parse source
            |> Binding.bindPackageModuleObserving (fun _ _ -> ()) (Some reuse) "coordinate-tests" None context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
        finally
            queries.Release()

    static let key path =
        StableKey.create path |> Helpers.get |> FunctionKeys.declared

    static let imported (prototype: BoundFunction) id path : ImportedFunction =
        { FunctionId = FunctionId.create id
          BodyId = prototype.BodyId
          Name = "Value"
          DeclarationKey = path
          LinkName = "shared_link_symbol"
          Ffi = None
          UnsafeCallerObligation = prototype.UnsafeCallerObligation
          OwnerTypeId = None
          ConcurrencyPrimitive = None
          RuntimeLinkRole = None
          IsCleanup = false
          HasReceiver = false
          ParameterNames = []
          ParameterRoles = []
          ParameterModes = []
          ParameterTypes = []
          TakeFailureDispositions = []
          TakeRetentions = []
          ResultType = prototype.ResultType
          FailureType = prototype.FailureType
          Pure = prototype.Pure
          NoAlloc = prototype.NoAlloc
          NonBlocking = prototype.NonBlocking
          Effects = prototype.Effects
          Blocking = prototype.Blocking
          MayPanic = not prototype.NoPanic
          MayTrap = not prototype.NoTrap
          ActualExecution = prototype.ActualExecution
          Execution = prototype.PublishedExecution
          EntersRuntimeHost = prototype.EntersRuntimeHost
          AsyncAbiDigest = None
          Relations = prototype.Relations
          LockOrder = LockOrderSummary.empty
          AccessSummary = prototype.AccessSummary
          OpaqueAccess = None
          StatedRelations = false }

    [<Fact>]
    member _.``imported declaration keys distinguish packages despite equal names and link symbols``() =
        let program = Helpers.bind Helpers.canonical |> Helpers.get
        let prototype = List.head program.Module.Functions
        let first = imported prototype 100 "first/Module/function/Value"
        let second = imported prototype 101 "second/Module/function/Value"

        let module' =
            { program.Module with
                ImportedFunctions = [ first; second ]
                ImportedFunctionTemplates = [ first ] }

        let keys = FunctionKeys.programFunctionKeys module'
        Assert.Equal(key first.DeclarationKey, keys[first.FunctionId])
        Assert.Equal(key second.DeclarationKey, keys[second.FunctionId])
        Assert.NotEqual(keys[first.FunctionId], keys[second.FunctionId])
        Assert.Equal((FunctionKeys.localKeys module').Count + 2, keys.Count)

        let reordered =
            { module' with
                ImportedFunctions = [ second; first ]
                ImportedFunctionTemplates = [ second; first ] }

        Assert.Equal<Map<FunctionId, FunctionKey>>(keys, FunctionKeys.programFunctionKeys reordered)

    [<Fact>]
    member _.``complete function map refuses conflicting local import and repeated claims``() =
        let program = Helpers.bind Helpers.canonical |> Helpers.get
        let prototype = List.head program.Module.Functions
        let first = imported prototype 100 "first/Module/function/Value"

        let conflict =
            { first with
                DeclarationKey = "second/Module/function/Value" }

        let refuses module' =
            let error =
                Assert.Throws<InvalidOperationException>(fun () -> FunctionKeys.programFunctionKeys module' |> ignore)

            Assert.Contains("BKI216", error.Message)

        refuses
            { program.Module with
                ImportedFunctions = [ first ]
                ImportedFunctionTemplates = [ conflict ] }

        refuses
            { program.Module with
                ImportedFunctions =
                    [ { first with
                          FunctionId = prototype.FunctionId } ] }

        refuses
            { program.Module with
                Functions = [ prototype; { prototype with Name = "Other" } ] }

        let keys =
            FunctionKeys.withFunctionKeys [ first.FunctionId, key first.DeclarationKey ] Map.empty

        Assert.Equal<Map<FunctionId, FunctionKey>>(
            keys,
            FunctionKeys.withFunctionKeys [ first.FunctionId, key first.DeclarationKey ] keys
        )

        Assert.Throws<InvalidOperationException>(fun () ->
            FunctionKeys.withFunctionKeys [ first.FunctionId, key conflict.DeclarationKey ] keys
            |> ignore)
        |> ignore

    [<Fact>]
    member _.``generated template and slot keys survive HIR completion MIR lowering and shifted IDs``() =
        let declarations =
            "interface Gate { func Check(self): i32; } type Work = func(): i32; func Apply(value: i32): i32 { var offset = value + 1; let add: Work = [copy offset] || offset + 1; defer { offset = 0; } return add(); } func Keep[T](take value: T): T { let kept = value; return kept; } export func Main(): i32 { return Apply(Keep(40)); }"

        let lower inserted =
            let program = bindCoordinates ("module Main; " + inserted + declarations)

            let expected = FunctionKeys.programFunctionKeys program.Module
            let hir = Helpers.lowerHir program
            Assert.Equal<Map<FunctionId, FunctionKey>>(expected, hir.StableFunctionKeys)

            let bodies = hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body)

            Assert.True(
                bodies
                |> List.exists (fun body -> (FunctionKeys.text body.StableKey).Contains "/closure/")
            )

            Assert.True(
                bodies
                |> List.exists (fun body -> (FunctionKeys.text body.StableKey).Contains "/defer/")
            )

            Assert.NotEmpty hir.FunctionTemplates
            Assert.NotEmpty hir.FunctionApplications
            Assert.NotEmpty hir.Interfaces

            for body in bodies do
                Assert.Equal(body.StableKey, hir.StableFunctionKeys[body.FunctionId])

            for interface' in hir.Interfaces do
                for method' in interface'.Methods do
                    Assert.Equal(method'.StableKey, hir.StableFunctionKeys[method'.FunctionId])

            let builtins = Helpers.builtins program.Module.Context
            let admitted = Hir.verify builtins hir |> Helpers.get
            let mir = MirLowering.lower builtins admitted
            Assert.Equal<Map<FunctionId, FunctionKey>>(hir.StableFunctionKeys, mir.StableFunctionKeys)
            Assert.Equal(hir.SourceCoordinates, mir.SourceCoordinates)

            for body in bodies do
                Assert.True(
                    hir.SourceCoordinates.Own.ContainsKey body.FunctionId,
                    "known local/generated body lost its explicit source owner"
                )

            for application in hir.FunctionApplications do
                Assert.Equal(
                    BodyReuse.sourceCoordinate hir.SourceCoordinates application.TemplateFunctionId,
                    BodyReuse.sourceCoordinate hir.SourceCoordinates application.FunctionId
                )

            mir.StableFunctionKeys

        let before = lower ""
        let after = lower "func Inserted(): i32 { return 0; } "

        let byKey keys =
            keys |> Map.toList |> List.map (fun (id, key) -> key, id) |> Map.ofList

        let shifted = byKey after
        Assert.True(before |> Map.exists (fun id key -> shifted[key] <> id), "the fixture shifted no function IDs")

        for KeyValue(_, key) in before do
            Assert.True(shifted.ContainsKey key)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``imported generic completion transports declaration keys and source-free execution``() =
        let library =
            CapsuleChains.library
                "key-probe"
                []
                "module Probe; export func Keep[T](take value: T): T { return value; } export func Value(): i32 { return 42; }"

        let consumer =
            "module Main; import Probe.{Keep, Value}; export func Main(): i32 { return Keep(Value()); }"

        let root, output, built =
            CapsuleChains.build [ library ] consumer [ "key-probe" ] []

        let artifact = built |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let bound = session.BindModule() |> Helpers.get
        let hir = session.HirBody() |> Helpers.get
        Assert.NotEmpty hir.ImportedFunctions
        Assert.NotEmpty hir.ImportedFunctionTemplates
        Assert.NotEmpty hir.ImportedFunctionTemplateBodyIds

        for function' in bound.ImportedFunctions @ bound.ImportedFunctionTemplates do
            Assert.Equal(key function'.DeclarationKey, hir.StableFunctionKeys[function'.FunctionId])

        for template in hir.FunctionTemplates do
            Assert.Equal(template.Body.StableKey, hir.StableFunctionKeys[template.Body.FunctionId])

        let _, mir =
            ApplicationLocalsShape.parts (box (session.MirGeneric() |> Helpers.get))

        Assert.Equal<Map<FunctionId, FunctionKey>>(hir.StableFunctionKeys, mir.StableFunctionKeys)
        Assert.Equal(hir.SourceCoordinates, mir.SourceCoordinates)

        for function' in bound.ImportedFunctions @ bound.ImportedFunctionTemplates do
            Assert.False(
                hir.SourceCoordinates.Own.ContainsKey function'.FunctionId,
                "source-free import acquired fabricated source coordinates"
            )

        CapsuleChains.deleteSources root [ library ]

        let compiled =
            CapsuleChains.sourceFree output [ "key-probe", true ] consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact>]
    member _.``relocating an application leaves the colliding declaration key on its declaration``() =
        let program =
            bindCoordinates
                "module Main; func Keep[T](take value: T): T { return value; } export func Main(): i32 { return Keep(42); }"

        let hir = Hir.lower program
        let main = hir.MainFunctionId |> Option.get
        let application = List.head hir.FunctionApplications

        let rewrite =
            function
            | HirReturn(local, value, origin) ->
                match value.Kind with
                | HirCall(target, failure, edge, arguments) when target = application.FunctionId ->
                    HirReturn(
                        local,
                        { value with
                            Kind = HirCall(main, failure, edge, arguments) },
                        origin
                    )
                | _ -> invalidOp "fixture's Main return is not the application call"
            | _ -> invalidOp "fixture's Main has an unexpected statement"

        let colliding =
            { hir with
                FunctionApplications = [ { application with FunctionId = main } ]
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main then
                            { body with
                                Statements = List.map rewrite body.Statements }
                        else
                            body) }

        let contracts: ImportedContractSet =
            { Contracts = []
              TypeApplications = []
              FixedArrays = []
              Conformances = []
              Relations = []
              Generics = []
              GenericAuthorities = []
              CanonicalDisjointFunctionKeys = Set.empty
              Names = ImportedNameSelection.empty }

        let prepared =
            ImportedDeclarations.prepare (ImportedTypeCatalog.prepare [] contracts Set.empty) contracts []
            |> Helpers.get
            |> ImportedGenericHir.prepare

        let completed =
            ImportedGenericHir.complete prepared program colliding |> Helpers.get |> _.Hir

        Assert.NotEqual(main, (List.head completed.FunctionApplications).FunctionId)
        Assert.True(completed.StableFunctionKeys.ContainsKey main, "relocation moved the declaration's stable key")
        Assert.Equal<Map<FunctionId, FunctionKey>>(hir.StableFunctionKeys, completed.StableFunctionKeys)
        let builtins = Helpers.builtins program.Module.Context
        let admitted = Hir.verify builtins completed |> Helpers.get
        let mir = MirLowering.lower builtins admitted
        Assert.Equal<Map<FunctionId, FunctionKey>>(completed.StableFunctionKeys, mir.StableFunctionKeys)
        Assert.Equal(completed.SourceCoordinates, mir.SourceCoordinates)

        Assert.Equal(
            BodyReuse.sourceCoordinate hir.SourceCoordinates main,
            BodyReuse.sourceCoordinate completed.SourceCoordinates main
        )

        let completedApplication = List.head completed.FunctionApplications

        Assert.Equal(
            BodyReuse.sourceCoordinate completed.SourceCoordinates completedApplication.TemplateFunctionId,
            BodyReuse.sourceCoordinate completed.SourceCoordinates completedApplication.FunctionId
        )

    [<Fact>]
    member _.``shifted source coordinates translate HIR and MIR source points to the fresh lowering``() =
        let lower earlier =
            let program =
                bindCoordinates (
                    "module Main; func Earlier(): i32 { "
                    + earlier
                    + " return 0; } export func Main(): i32 { return 42; }"
                )

            let hir = Hir.lower program

            let main =
                hir.Bodies |> List.find (fun body -> Some body.FunctionId = hir.MainFunctionId)

            let builtins = Helpers.builtins program.Module.Context
            let admitted = Hir.verify builtins hir |> Helpers.get
            let mir = MirLowering.lower builtins admitted
            Assert.Equal(hir.SourceCoordinates, mir.SourceCoordinates)
            hir, main, mir, mir.Functions |> List.find (fun body -> body.FunctionId = main.FunctionId)

        let before, oldBody, oldMir, oldFunction = lower ""

        let after, newBody, newMir, newFunction =
            lower "let value = 1; let more = 2; _ = value + more;"

        let oldCoordinate, newCoordinate =
            (BodyReuse.sourceCoordinate before.SourceCoordinates oldBody.FunctionId).Value,
            (BodyReuse.sourceCoordinate after.SourceCoordinates newBody.FunctionId).Value

        Assert.NotEqual(oldBody.Origin.Start, newBody.Origin.Start)

        let local (body: HirBody) =
            match body.Statements with
            | [ HirReturn(local, _, _) ] -> local
            | _ -> invalidOp "fixture Main return"

        Assert.NotEqual(local oldBody, local newBody)

        let range (range: TextRange) =
            let position value =
                BodyReuse.encode oldCoordinate.Spans oldCoordinate.Own value
                |> Option.map (BodyReuse.decode newCoordinate.Spans newCoordinate.Own)
                |> Option.defaultWith (fun () -> invalidOp "unrepresentable source coordinate")

            TextRange.create (position range.Start) (position (TextRange.finish range) - position range.Start)

        let functionId id =
            if id = oldBody.FunctionId then
                newBody.FunctionId
            else
                invalidOp "unmapped fixture function"

        let bodyId id =
            if id = oldBody.BodyId then
                newBody.BodyId
            else
                invalidOp "unmapped fixture body"

        let hirMapping =
            { BoundRewrite.identity with
                Function = functionId
                Body = bodyId
                Local =
                    fun id ->
                        if id = local oldBody then
                            local newBody
                        else
                            invalidOp "unmapped fixture local"
                Range = range }

        Assert.Equal<HirBody>(newBody, HirIdentityRewrite.body hirMapping oldBody)
        // MIR's existing per-function local/block numbering is already identical here.
        let mirMapping =
            { BoundRewrite.identity with
                Function = functionId
                Body = bodyId
                Range = range }

        Assert.Equal<MirFunction>(newFunction, MirIdentityRename.function' mirMapping id oldFunction)

        let points (body: UncheckedMir) functionId =
            body.SourcePoints |> List.filter (fun point -> point.FunctionId = functionId)

        Assert.Equal<MirSourcePoint list>(
            points newMir newFunction.FunctionId,
            points oldMir oldFunction.FunctionId
            |> List.map (MirIdentityRename.sourcePoint mirMapping id)
        )

// Raw metadata transport carries every embedded identity without granting HIR or Copy admission.
[<Trait("Slice", "hir"); Trait("Category", "MirIdentity")>]
type MirIdentityMetadataTests() =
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

// MIR product translation must visit semantic leaves as well as locals. These raw shapes
// assert exact rewritten operands; a roundtrip alone could hide an identity missed both ways.
[<Trait("Slice", "mir"); Trait("Category", "MirIdentity")>]
type MirIdentityTranslationTests() =
    static let prototype =
        lazy
            (let bound = Helpers.bind Helpers.canonical |> Helpers.get
             let builtins = Helpers.builtins bound.Module.Context
             let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
             let _, body = ApplicationLocalsShape.parts (box (Pipeline.lower builtins hir))
             List.head body.Functions)

    static let withRoots roots terminator =
        { prototype.Value with
            Blocks =
                [ { Id = BlockId.create 0
                    Instructions = roots
                    Terminator = Some terminator } ] }

    static let mapping =
        { BoundRewrite.identity with
            Type = TypeId.value >> ((+) 100) >> TypeId.create
            Field = FieldId.value >> ((+) 200) >> FieldId.create
            Case = CaseId.value >> ((+) 300) >> CaseId.create
            Function = FunctionId.value >> ((+) 400) >> FunctionId.create
            Body = BodyId.value >> ((+) 500) >> BodyId.create
            Local = LocalId.value >> ((+) 600) >> LocalId.create
            Cleanup = CleanupId.value >> ((+) 700) >> CleanupId.create
            Interface = InterfaceId.value >> ((+) 800) >> InterfaceId.create
            Range = fun range -> { range with Start = range.Start + 900 } }

    static let block = BlockId.value >> ((+) 1000) >> BlockId.create

    static let item kind typeId : MirValue =
        { Kind = kind
          Type = TypeId.create typeId }

    static let local = item (MirLoadLocal(LocalId.create 1)) 2
    static let translatedLocal = item (MirLoadLocal(LocalId.create 601)) 102

    static let evidence start =
        { Site = UnsafeSiteId.create "Main" "Value" AssumeAlignment (TextRange.create start 3)
          Reason = "aligned by caller"
          AssertedProofClasses = Set.singleton AlignmentProof }

    [<Fact>]
    member _.``ordinary iterative MIR value walk preserves callback order and repeated occurrences``() =
        let calls = ResizeArray<string>()

        let observe name raw value =
            calls.Add(name + string (raw value))
            value

        let observing =
            { BoundRewrite.identity with
                Type = observe "type:" TypeId.value
                Local = observe "local:" LocalId.value
                Cleanup = observe "cleanup:" CleanupId.value
                Function = observe "function:" FunctionId.value }

        let shared = item (MirPass(0, Take, false, Some(CleanupId.create 9), local)) 3
        let root = item (MirBinary(shared, MirScopeSpawn(FunctionId.create 7), shared)) 4
        let rewritten = MirIdentityRename.value observing id root
        Assert.Equal(root, rewritten)

        Assert.Equal<string list>(
            [ "cleanup:9"
              "local:1"
              "type:2"
              "type:3"
              "function:7"
              "cleanup:9"
              "local:1"
              "type:2"
              "type:3"
              "type:4" ],
            List.ofSeq calls
        )

        match rewritten.Kind with
        | MirBinary(left, _, right) -> Assert.False(obj.ReferenceEquals(left, right))
        | _ -> failwith "lost binary"

    [<Fact>]
    member _.``retained MIR translation preserves aliases across every root and distinct equal values``() =
        let distinct = item local.Kind 2
        Assert.Equal(local, distinct)
        Assert.False(obj.ReferenceEquals(local, distinct))
        let tree = item (MirBinary(local, MirAdd, local)) 2

        let raw =
            withRoots
                [ MirEvaluate tree
                  MirStoreLocal(LocalId.create 3, tree)
                  MirReserveArgument(0, local)
                  MirEvaluate distinct ]
                (MirReturn tree)

        let rewritten = MirIdentityRename.functionWithSharing mapping block raw
        Assert.Equal(MirIdentityRename.function' mapping block raw, rewritten)
        Assert.Equal(MirFacts.sharingDigest [ raw ], MirFacts.sharingDigest [ rewritten ])

        match rewritten.Blocks.Head.Instructions, rewritten.Blocks.Head.Terminator with
        | [ MirEvaluate first; MirStoreLocal(_, second); MirReserveArgument(_, operand); MirEvaluate other ],
          Some(MirReturn returned) ->
            Assert.True(obj.ReferenceEquals(first, second))
            Assert.True(obj.ReferenceEquals(first, returned))
            Assert.False(obj.ReferenceEquals(first, tree))
            Assert.False(obj.ReferenceEquals(operand, other))

            match first.Kind with
            | MirBinary(left, _, right) ->
                Assert.True(obj.ReferenceEquals(left, right))
                Assert.True(obj.ReferenceEquals(left, operand))
            | _ -> failwith "lost binary"
        | _ -> failwith "lost roots"

        let ordinary = MirIdentityRename.function' mapping block raw
        Assert.NotEqual<string>(MirFacts.sharingDigest [ raw ], MirFacts.sharingDigest [ ordinary ])

    [<Fact>]
    member _.``retained MIR identity contexts never leak between function owners or mappings``() =
        let raw = withRoots [ MirEvaluate local ] (MirReturn local)
        let first = MirIdentityRename.functionWithSharing mapping block raw
        let second = MirIdentityRename.functionWithSharing BoundRewrite.identity id raw
        Assert.Equal(MirIdentityRename.function' mapping block raw, first)
        Assert.Equal(raw, second)

        match first.Blocks.Head.Terminator, second.Blocks.Head.Terminator with
        | Some(MirReturn left), Some(MirReturn right) ->
            Assert.False(obj.ReferenceEquals(left, right))
            Assert.Equal(TypeId.create 102, left.Type)
            Assert.Equal(TypeId.create 2, right.Type)
        | _ -> failwith "lost return"
        // A shared child spanning two function owners is outside the per-function contract.
        let other =
            { raw with
                FunctionId = FunctionId.create 900
                BodyId = BodyId.create 901 }

        let before = MirFacts.sharingDigest [ raw; other ]

        let after =
            MirFacts.sharingDigest
                [ MirIdentityRename.functionWithSharing BoundRewrite.identity id raw
                  MirIdentityRename.functionWithSharing BoundRewrite.identity id other ]

        Assert.NotEqual<string>(before, after)

    [<Fact>]
    member _.``iterative MIR translation handles deep mixed values without nesting the CLR stack``() =
        let depth = 20000
        let mutable root = local

        for index in 1..depth do
            root <-
                if index % 2 = 0 then
                    item (MirAwait root) 2
                else
                    item (MirBinary(root, MirAdd, item (MirInt32Constant index) 2)) 2

        let raw = withRoots [ MirEvaluate root ] (MirReturn root)
        let rewritten = MirIdentityRename.functionWithSharing mapping block raw
        Assert.Equal(MirFacts.sharingDigest [ raw ], MirFacts.sharingDigest [ rewritten ])

        let mutable current =
            match rewritten.Blocks.Head.Terminator with
            | Some(MirReturn value) -> value
            | _ -> failwith "lost return"

        for index in depth .. -1 .. 1 do
            Assert.Equal(TypeId.create 102, current.Type)

            match current.Kind with
            | MirAwait child when index % 2 = 0 -> current <- child
            | MirBinary(child, MirAdd, right) when index % 2 = 1 ->
                Assert.Equal(MirInt32Constant index, right.Kind)
                Assert.Equal(TypeId.create 102, right.Type)
                current <- child
            | _ -> failwith "changed deep value"

        Assert.Equal(translatedLocal, current)
        let ordinary = MirIdentityRename.value mapping block root

        match ordinary.Kind with
        | MirAwait _ -> ()
        | _ -> failwith "lost deep ordinary value"

    [<Fact>]
    member _.``retained cyclic MIR refuses and a later fresh scope can retry``() =
        let cyclic = item MirUnitConstant 2
        // F# rejects cyclic immutable union construction; this hostile raw value deliberately
        // forges the record's sole kind field, outside every production identity/admission owner.
        let fields =
            typeof<MirValue>
                .GetFields(
                    Reflection.BindingFlags.Instance
                    ||| Reflection.BindingFlags.Public
                    ||| Reflection.BindingFlags.NonPublic
                )
            |> Array.filter (fun field -> field.FieldType = typeof<MirValueKind>)

        Assert.Equal(1, fields.Length)
        fields[0].SetValue(cyclic, MirAwait cyclic)

        let raw = withRoots [] (MirReturn cyclic)

        let failure =
            Assert.Throws<InvalidOperationException>(fun () ->
                MirIdentityRename.functionWithSharing BoundRewrite.identity id raw |> ignore)

        Assert.Equal("cyclic MIR value in retained identity translation", failure.Message)
        let valid = withRoots [ MirEvaluate local ] (MirReturn local)
        let rewritten = MirIdentityRename.functionWithSharing mapping block valid
        Assert.Equal(MirIdentityRename.function' mapping block valid, rewritten)

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``actual admitted lowering preserves the complete function template and closure alias graph``
        (generic: bool)
        =
        let source =
            if generic then
                File.ReadAllText(
                    Path.Combine(
                        Helpers.repositoryRoot AppContext.BaseDirectory,
                        "tests",
                        "corpus",
                        "run",
                        "mir-identity",
                        "generic-use-cleanup-guarded-alternatives.buk"
                    )
                )
            else
                Helpers.canonical

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let lowered = Pipeline.lower builtins hir
        let _, raw = ApplicationLocalsShape.parts (box lowered)

        let combined (body: UncheckedMir) =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let rewrite (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (MirIdentityRename.functionWithSharing BoundRewrite.identity id)
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function = MirIdentityRename.functionWithSharing BoundRewrite.identity id template.Function }) }

        let translated = rewrite raw
        Assert.Equal(StructuralFingerprint.ofValue raw, StructuralFingerprint.ofValue translated)
        Assert.Equal<string>(MirFacts.sharingDigest (combined raw), MirFacts.sharingDigest (combined translated))
        Assert.Equal(Ok(), Pipeline.tryAdmitSemanticGenericUnchecked rewrite lowered)
        let instantiated = Pipeline.instantiate lowered |> Helpers.get
        Assert.Equal(Ok(), Pipeline.tryAdmitInstantiatedUnchecked rewrite instantiated)

    [<Fact>]
    member _.``MIR semantic operands include constant atomic unsafe and callable leaves``() =
        let constant subject interfaceId argument parameter valueType =
            { ValueType = TypeId.create valueType
              Expression =
                ScalarBinary(
                    { ValueType = TypeId.create valueType
                      Expression =
                        ScalarAssociatedConstant
                            { Subject = TypeId.create subject
                              Interface = InterfaceId.create interfaceId
                              Arguments = [ TypeId.create argument ]
                              Name = "Length" } },
                    BoundAdd,
                    { ValueType = TypeId.create valueType
                      Expression = ScalarParameter(TypeId.create parameter) }
                ) }

        let atomic exchanged mismatch spurious =
            { Orders = [ AtomicAcquireRelease; AtomicAcquire ]
              ResultCases =
                Some
                    { Exchanged = CaseId.create exchanged
                      Mismatch = CaseId.create mismatch
                      Spurious = Some(CaseId.create spurious) } }

        let rows =
            [ MirConstantParameter(TypeId.create 3), MirConstantParameter(TypeId.create 103)
              MirScalarConstantRecipe(constant 3 4 5 6 7), MirScalarConstantRecipe(constant 103 804 105 106 107)
              MirFunctionAddress(FunctionId.create 3), MirFunctionAddress(FunctionId.create 403)
              MirInterfaceMethodAddress(TypeId.create 3, InterfaceId.create 4, FunctionId.create 5, [ TypeId.create 6 ]),
              MirInterfaceMethodAddress(
                  TypeId.create 103,
                  InterfaceId.create 804,
                  FunctionId.create 405,
                  [ TypeId.create 106 ]
              )
              MirInterfaceCall(
                  TypeId.create 3,
                  InterfaceId.create 4,
                  FunctionId.create 5,
                  [ local ],
                  [ TypeId.create 6 ]
              ),
              MirInterfaceCall(
                  TypeId.create 103,
                  InterfaceId.create 804,
                  FunctionId.create 405,
                  [ translatedLocal ],
                  [ TypeId.create 106 ]
              )
              MirUnary(MirViewFromRaw(evidence 10), local), MirUnary(MirViewFromRaw(evidence 910), translatedLocal)
              MirBinary(local, MirSpanFromRaw(evidence 11), local),
              MirBinary(translatedLocal, MirSpanFromRaw(evidence 911), translatedLocal)
              MirUnary(MirFailureSetTest [ TypeId.create 3; TypeId.create 4 ], local),
              MirUnary(MirFailureSetTest [ TypeId.create 103; TypeId.create 104 ], translatedLocal)
              MirUnary(MirProcessArgument(FunctionId.create 3), local),
              MirUnary(MirProcessArgument(FunctionId.create 403), translatedLocal)
              MirBinary(local, MirScopeSpawn(FunctionId.create 3), local),
              MirBinary(translatedLocal, MirScopeSpawn(FunctionId.create 403), translatedLocal)
              MirAtomicOperation(AtomicCompareExchangeWeak, atomic 3 4 5, [ local ]),
              MirAtomicOperation(AtomicCompareExchangeWeak, atomic 303 304 305, [ translatedLocal ])
              MirProduct(TypeId.create 3, [ FieldId.create 4, local ]),
              MirProduct(TypeId.create 103, [ FieldId.create 204, translatedLocal ])
              MirSumCase(TypeId.create 3, CaseId.create 4, [ local ]),
              MirSumCase(TypeId.create 103, CaseId.create 304, [ translatedLocal ])
              MirCasePayload(local, CaseId.create 3, FieldId.create 4, true),
              MirCasePayload(translatedLocal, CaseId.create 303, FieldId.create 204, true)
              MirFixedArrayRepeat(local, DependentExtent(TypeId.create 3)),
              MirFixedArrayRepeat(translatedLocal, DependentExtent(TypeId.create 103))
              MirScratchAllocator(LocalId.create 3, DependentExtent(TypeId.create 4)),
              MirScratchAllocator(LocalId.create 603, DependentExtent(TypeId.create 104))
              MirInvokeSuccess(BlockId.create 3), MirInvokeSuccess(BlockId.create 1003)
              MirInvokeFailure(BlockId.create 3), MirInvokeFailure(BlockId.create 1003) ]

        for original, expected in rows do
            Assert.Equal(item expected 102, MirIdentityRename.value mapping block (item original 2))

    [<Fact>]
    member _.``MIR cleanup and continuation metadata translate every nested identity``() =
        let place root owner field typeId : MirRollbackPlace =
            { Root = LocalId.create root
              FieldPath = [ TypeId.create owner, FieldId.create field ]
              Type = TypeId.create typeId }

        let rawPlace = place 1 2 3 4
        let mappedPlace = place 601 102 203 104

        let rawAction = MirStaticPlaceCleanup(rawPlace, FunctionId.create 5)
        let mappedAction = MirStaticPlaceCleanup(mappedPlace, FunctionId.create 405)

        let cancellation rollback action : MirCancellationPlan =
            { Origins = [ MirCanonicalPlaceCleanup rollback, action ]
              Actions = [ action ]
              ReclaimOrigins = [ rollback ]
              Reclaims = [ rollback ] }

        let rawPlan = cancellation rawPlace rawAction
        let mappedPlan = cancellation mappedPlace mappedAction

        let closure target field typeId cleanup : MirClosureCleanupPlan =
            let action =
                MirClosureStaticCleanup(FieldId.create field, TypeId.create typeId, FunctionId.create target)

            { Origins = [ MirRegisteredCleanup(CleanupId.create cleanup), action ]
              Actions = [ action ]
              Reclaims = [ FieldId.create field, TypeId.create typeId ] }

        let rawClosure =
            MirClosedThunk(
                FunctionId.create 5,
                [ FieldId.create 3, local ],
                TypeId.create 2,
                Some(TypeId.create 4),
                closure 5 3 2 6
            )

        let mappedClosure =
            MirClosedThunk(
                FunctionId.create 405,
                [ FieldId.create 203, translatedLocal ],
                TypeId.create 102,
                Some(TypeId.create 104),
                closure 405 203 102 706
            )

        Assert.Equal(item mappedClosure 102, MirIdentityRename.value mapping block (item rawClosure 2))

        let instructions =
            [ MirDeclareLocal(LocalId.create 1, true, TypeId.create 2),
              MirDeclareLocal(LocalId.create 601, true, TypeId.create 102)
              MirStoreField(LocalId.create 1, [ TypeId.create 2, FieldId.create 3 ], local),
              MirStoreField(LocalId.create 601, [ TypeId.create 102, FieldId.create 203 ], translatedLocal)
              MirRegisterCleanup(CleanupId.create 6, rawAction), MirRegisterCleanup(CleanupId.create 706, mappedAction)
              MirStorageReclaim rawPlace, MirStorageReclaim mappedPlace
              MirSuspendPoint(
                  7,
                  Some(BlockId.create 8),
                  [ LocalId.create 1 ],
                  [ LocalId.create 9 ],
                  rawPlan,
                  Some rawPlan
              ),
              MirSuspendPoint(
                  7,
                  Some(BlockId.create 1008),
                  [ LocalId.create 601 ],
                  [ LocalId.create 609 ],
                  mappedPlan,
                  Some mappedPlan
              ) ]

        for original, expected in instructions do
            Assert.Equal(expected, MirIdentityRename.instruction mapping block original)

        let terms =
            [ MirInvokeFailurePanic(
                  FunctionId.create 5,
                  [ local ],
                  BlockId.create 6,
                  BlockId.create 7,
                  BlockId.create 8
              ),
              MirInvokeFailurePanic(
                  FunctionId.create 405,
                  [ translatedLocal ],
                  BlockId.create 1006,
                  BlockId.create 1007,
                  BlockId.create 1008
              )
              MirBoxCreate(
                  TypeId.create 2,
                  TypeId.create 3,
                  [ local ],
                  BlockId.create 6,
                  BlockId.create 7,
                  Some
                      { Initializer = FunctionId.create 5
                        Panic = Some(BlockId.create 8) }
              ),
              MirBoxCreate(
                  TypeId.create 102,
                  TypeId.create 103,
                  [ translatedLocal ],
                  BlockId.create 1006,
                  BlockId.create 1007,
                  Some
                      { Initializer = FunctionId.create 405
                        Panic = Some(BlockId.create 1008) }
              )
              MirCheckedBinaryFailure(
                  local,
                  MirAdd,
                  local,
                  TypeId.create 2,
                  TypeId.create 3,
                  CaseId.create 4,
                  CaseId.create 5,
                  BlockId.create 6,
                  BlockId.create 7,
                  Some local,
                  Some local
              ),
              MirCheckedBinaryFailure(
                  translatedLocal,
                  MirAdd,
                  translatedLocal,
                  TypeId.create 102,
                  TypeId.create 103,
                  CaseId.create 304,
                  CaseId.create 305,
                  BlockId.create 1006,
                  BlockId.create 1007,
                  Some translatedLocal,
                  Some translatedLocal
              ) ]

        for original, expected in terms do
            Assert.Equal(expected, MirIdentityRename.terminator mapping block original)

    [<Fact>]
    member _.``complete function and source-point translation use the same mappings``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let _, lowered = ApplicationLocalsShape.parts (box (Pipeline.lower builtins hir))
        let original = lowered.Functions.Head

        let roles typeOffset fieldOffset caseOffset : RuntimeHostSemanticRoles =
            { ConfigType = TypeId.create (1 + typeOffset)
              ConfigRepresentationType = TypeId.create (2 + typeOffset)
              ConfigRepresentationField = FieldId.create (3 + fieldOffset)
              WorkerCountField = FieldId.create (4 + fieldOffset)
              QueueCapacityField = FieldId.create (5 + fieldOffset)
              FrameCapacityField = FieldId.create (6 + fieldOffset)
              FrameBytesField = FieldId.create (7 + fieldOffset)
              RunErrorType = TypeId.create (8 + typeOffset)
              StartErrorCase = CaseId.create (9 + caseOffset)
              StartErrorField = FieldId.create (10 + fieldOffset)
              BodyErrorCase = CaseId.create (11 + caseOffset)
              BodyErrorField = FieldId.create (12 + fieldOffset)
              CapacityErrorCase = CaseId.create (13 + caseOffset)
              CapacityErrorField = FieldId.create (14 + fieldOffset)
              PanicErrorCase = CaseId.create (15 + caseOffset)
              PanicErrorField = FieldId.create (16 + fieldOffset)
              CapacityErrorType = TypeId.create (17 + typeOffset)
              FrameSlotsExhaustedCase = CaseId.create (18 + caseOffset)
              FrameTooLargeCase = CaseId.create (19 + caseOffset) }

        Assert.Equal(roles 100 200 300, MirIdentityRename.runtimeHost mapping (roles 0 0 0))

        let awaitPoint localOffset cleanupOffset blockOffset : MirAwaitPoint =
            let origins =
                [ MirRegisteredCleanup(CleanupId.create (6 + cleanupOffset)),
                  MirCallableCleanup(LocalId.create (4 + localOffset), TypeId.create 2) ]

            let plan: MirCancellationPlan =
                { Origins = origins
                  Actions = []
                  ReclaimOrigins = []
                  Reclaims = [] }

            { Point = 1
              BlockId = BlockId.create (10 + blockOffset)
              InstructionIndex = 0
              InvokeBlockId = Some(BlockId.create (11 + blockOffset))
              LiveLocals = [ LocalId.create (4 + localOffset) ]
              PendingLiveLocals = [ LocalId.create (5 + localOffset) ]
              FrameClosureSites =
                [ { Block = BlockId.create (10 + blockOffset)
                    Position = 0
                    Ordinal = 2 } ]
              Cancellation = plan
              InvokeCancellation = Some plan }

        let expectedAwait =
            let point = awaitPoint 600 700 1000

            let plan =
                { point.Cancellation with
                    Origins =
                        [ MirRegisteredCleanup(CleanupId.create 706),
                          MirCallableCleanup(LocalId.create 604, TypeId.create 102) ] }

            { point with
                Cancellation = plan
                InvokeCancellation = Some plan }

        let raw =
            { original with
                FunctionId = FunctionId.create 1
                BodyId = BodyId.create 2
                OwnerTypeId = Some(TypeId.create 3)
                RuntimeHostRoles = Some(roles 0 0 0)
                AwaitPlan = [ awaitPoint 0 0 0 ]
                Parameters =
                    [ { LocalId = LocalId.create 4
                        Role = Ordinary
                        Mode = Take
                        Type = TypeId.create 5 } ]
                ResultType = TypeId.create 6
                FailureType = Some(TypeId.create 7)
                TakeFailureDispositions = [ 0, [ Transferred(TypeId.create 8); Discharged(FunctionId.create 9) ] ]
                ExitSpills = [ LocalId.create 4 ]
                Blocks =
                    [ { Id = BlockId.create 10
                        Instructions = []
                        Terminator = Some(MirReturn local) } ] }

        let expected =
            { raw with
                FunctionId = FunctionId.create 401
                BodyId = BodyId.create 502
                OwnerTypeId = Some(TypeId.create 103)
                RuntimeHostRoles = Some(roles 100 200 300)
                AwaitPlan = [ expectedAwait ]
                Parameters =
                    [ { LocalId = LocalId.create 604
                        Role = Ordinary
                        Mode = Take
                        Type = TypeId.create 105 } ]
                ResultType = TypeId.create 106
                FailureType = Some(TypeId.create 107)
                TakeFailureDispositions = [ 0, [ Transferred(TypeId.create 108); Discharged(FunctionId.create 409) ] ]
                ExitSpills = [ LocalId.create 604 ]
                Blocks =
                    [ { Id = BlockId.create 1010
                        Instructions = []
                        Terminator = Some(MirReturn translatedLocal) } ] }

        Assert.Equal(expected, MirIdentityRename.function' mapping block raw)
        Assert.Equal(raw, MirIdentityRename.function' BoundRewrite.identity id raw)

        let point: MirSourcePoint =
            { FunctionId = FunctionId.create 1
              BlockId = BlockId.create 2
              Index = 3
              Origin = TextRange.create 4 5 }

        Assert.Equal(
            { point with
                FunctionId = FunctionId.create 401
                BlockId = BlockId.create 1002
                Origin = TextRange.create 904 5 },
            MirIdentityRename.sourcePoint mapping block point
        )

    [<Fact>]
    member _.``an unmapped nested MIR identity cannot silently remain dense``() =
        let rejecting =
            { BoundRewrite.identity with
                Type =
                    fun typeId ->
                        if typeId = TypeId.create 2 then
                            typeId
                        else
                            invalidOp "unmapped type" }

        let original = item (MirFixedArrayRepeat(local, DependentExtent(TypeId.create 3))) 2

        Assert.Throws<InvalidOperationException>(fun () -> MirIdentityRename.value rejecting id original |> ignore)
        |> ignore

    [<Fact>]
    member _.``MIR source coordinates share the body declaration layer owner and refuse another body``() =
        let before = BodyReuse.spans [ 10, 30; 40, 60 ]
        let after = BodyReuse.spans [ 10, 60; 70, 90 ]

        let translate position =
            BodyReuse.encode before (Some(40, 60)) position
            |> Option.map (BodyReuse.decode after (Some(70, 90)))
            |> Option.defaultWith (fun () -> invalidOp "unrepresentable source coordinate")

        let mapping =
            { BoundRewrite.identity with
                Range =
                    fun range ->
                        TextRange.create
                            (translate range.Start)
                            (translate (TextRange.finish range) - translate range.Start) }

        let point: MirSourcePoint =
            { FunctionId = FunctionId.create 1
              BlockId = BlockId.create 2
              Index = 3
              Origin = TextRange.create 45 3 }

        Assert.Equal(
            { point with
                Origin = TextRange.create 75 3 },
            MirIdentityRename.sourcePoint mapping id point
        )

        Assert.Equal(65, translate 35)

        Assert.Throws<InvalidOperationException>(fun () ->
            MirIdentityRename.sourcePoint
                mapping
                id
                { point with
                    Origin = TextRange.create 15 2 }
            |> ignore)
        |> ignore
