// What this file is:
// Borrow, memory and explanation tests. `BorrowRelationTests` is one xUnit collection in that domain.
// What it does:
// Checks ownership facts, explanations and relation adversaries.
// Why and how:
// Malformed IR neighbors stay independent of native execution proofs. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "borrow")>]
type BorrowRelationTests() =

    let point value = PointId.create value
    let loan value = LoanId.create value
    let origin value = OriginId.create value

    // The refinement boundary of the relation tests: a receiver and parameters, all by Look.
    let lookSignature = BoundarySignature.create true None [ Look; Look; Look; Look ]

    // No input of the relation tests is known to hold no view: every transfer is compared.
    let noView (_: BoundaryPlace) = false

    let place local projections =
        { Root = LocalId.create local
          Projections = projections }

    let input points edges loans uses kills reservations accesses backings placeBackings invalidations =
        { Points = List.map point points
          Edges = edges |> List.map (fun (source, target) -> point source, point target)
          Loans = loans
          LoanUses = uses
          LoanKills = kills
          ChangeReservations = reservations
          Accesses = accesses
          DisjointPlaces = []
          AffineFacts = []
          DisjointLoans = []
          SameAuthorityLoans = []
          SharedStrongClaims = []
          SharedLoanBackings = []
          SharedBackingReleases = []
          LoanCarriers = []
          CrossingEvidence = []
          CrossingDemands = []
          SuspensionResumePolicy = SameExecutionContextSameNativeThread
          SuspensionDemands = []
          Backings = backings
          PlaceBackings = placeBackings
          Invalidations = invalidations
          RegionChildren = []
          Marks = []
          BackingsAfterMarks = []
          Rewinds = [] }

    let codegenReadySource source =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Result.mapError (sprintf "%A")
        |> Result.map Hir.lower
        |> Result.bind (Hir.verify builtins)
        |> Result.map (Pipeline.lower builtins)
        |> Result.bind MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MIR operator classification keeps exclusive results and partitions distinct``() =
        let typeDefinition (typeId: TypeId) (kind: MirTypeKind) : MirTypeDefinition =
            { TypeId = typeId
              Name = "TestType"
              Kind = kind
              Representation = None
              Sealed = true
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields = []
              Cases = []
              FiniteScalar = None }

        let mutableSpan = TypeId.create 11
        let mutView = TypeId.create 12
        let span = TypeId.create 13
        let splitResult = TypeId.create 14
        let shared = TypeId.create 24
        let weak = TypeId.create 25

        let definitions =
            [ mutableSpan, typeDefinition mutableSpan (MirMutableSpan(TypeId.create 13))
              mutView, typeDefinition mutView (MirMutView(TypeId.create 13))
              span, typeDefinition span (MirSpan(TypeId.create 13))
              splitResult, typeDefinition splitResult (MirTuple [ mutableSpan; mutableSpan ])
              shared, typeDefinition shared (MirShared(TypeId.create 13))
              weak, typeDefinition weak (MirWeak(TypeId.create 13)) ]
            |> Map.ofList

        let sliced = MirOperation.binaryClassification definitions mutableSpan MirSpanSlice

        let sharedSlice = MirOperation.binaryClassification definitions span MirSpanSlice

        let indexed =
            MirOperation.binaryClassification definitions mutView MirFixedArrayIndex

        let split =
            MirOperation.binaryClassification definitions splitResult MirMutableSpanSplitAt

        let next = MirOperation.unaryClassification MirMutableSpanNext

        let sharedNext = MirOperation.unaryClassification MirSpanNext

        Assert.Equal(ReceiverMutationUse, (MirOperation.unaryClassification MirSmallListClear).ExclusiveUse)

        Assert.Equal(
            ReceiverMutationUse,
            (MirOperation.binaryClassification definitions span MirListAddReserved).ExclusiveUse
        )

        Assert.Equal(
            NoExclusiveUse,
            (MirOperation.binaryClassification definitions span (MirScopeSpawn(FunctionId.create 1))).ExclusiveUse
        )

        Assert.True(MirOperation.unaryChangesReceiver MirMutableSpanAsPointer)
        Assert.False(MirOperation.unaryChangesReceiver MirSpanAsPointer)

        Assert.Equal(
            Some SharedOperationLoan,
            (MirOperation.unaryClassification MirSpanAsPointer).Loan
            |> Option.map _.Authority
        )

        Assert.Equal(
            Some ExclusiveOperationLoan,
            (MirOperation.unaryClassification MirMutableSpanAsPointer).Loan
            |> Option.map _.Authority
        )

        Assert.True(MirOperation.unaryChangesReceiver MirSpanNext)
        Assert.Equal(Some SharedOperationLoan, sharedNext.Loan |> Option.map _.Authority)
        Assert.Equal(ReceiverChange.Changed, sharedNext.ReceiverChange)
        Assert.Equal(ReceiverChange.Changed, MirOperation.binaryReceiverChange definitions mutableSpan MirSpanSlice)

        Assert.Equal(
            ReceiverChange.ChangedWhenExclusive,
            MirOperation.binaryReceiverChange definitions span MirSpanSlice
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = ExclusiveOperationLoan
                      HasBacking = true
                      ResultPath = DirectOperationResult }
              ExclusiveUse = ExclusiveLoanUse
              Backing = None
              ReceiverChange = ReceiverChange.Changed },
            sliced
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = ExclusiveOperationLoan
                      HasBacking = true
                      ResultPath = DirectOperationResult }
              ExclusiveUse = ExclusiveLoanUse
              Backing = None
              ReceiverChange = ReceiverChange.Changed },
            indexed
        )

        Assert.Equal(
            { Loan = None
              ExclusiveUse = ExclusivePartitionUse
              Backing = None
              ReceiverChange = ReceiverChange.Changed },
            split
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = SharedOperationLoan
                      HasBacking = true
                      ResultPath = DirectOperationResult }
              ExclusiveUse = NoExclusiveUse
              Backing = None
              ReceiverChange = ReceiverChange.ChangedWhenExclusive },
            sharedSlice
        )

        Assert.Equal(
            { Loan =
                Some
                    { Authority = ExclusiveOperationLoan
                      HasBacking = true
                      ResultPath = OptionPayloadOperationResult }
              ExclusiveUse = ExclusiveLoanUse
              Backing = None
              ReceiverChange = ReceiverChange.Changed },
            next
        )

        let predecessor = BlockId.create 20

        let checkedResult: MirValue =
            { Kind = MirInvokeSuccess predecessor
              Type = splitResult }

        let operand: MirValue =
            { Kind = MirLoadLocal(LocalId.create 21)
              Type = mutableSpan }

        let index: MirValue =
            { Kind = MirUnsignedConstant 1UL
              Type = TypeId.create 22 }

        let directResult: MirValue =
            { Kind = MirBinary(operand, MirMutableSpanSplitAt, index)
              Type = splitResult }

        let checkedBlocks =
            Map.ofList
                [ predecessor,
                  { Id = predecessor
                    Instructions = []
                    Terminator =
                      Some(
                          MirCheckedBinary(
                              operand,
                              MirMutableSpanSplitAt,
                              index,
                              splitResult,
                              BlockId.create 23,
                              BlockId.create 24
                          )
                      ) } ]

        let directClassification = MirOperation.valueClassification definitions directResult

        let checkedClassification =
            MirFacts.checkedPredecessorValue checkedBlocks checkedResult
            |> Option.map (MirOperation.valueClassification definitions)
            |> Option.flatten

        Assert.Equal(directClassification, checkedClassification)
        Assert.Equal(None, MirFacts.checkedPredecessorValue Map.empty checkedResult)

        Assert.Equal(
            MirOperation.binaryReceiverChange definitions directResult.Type MirMutableSpanSplitAt,
            MirOperation.binaryReceiverChange definitions checkedResult.Type MirMutableSpanSplitAt
        )

        let directMutableSlice: MirValue =
            { Kind = MirBinary(operand, MirSpanSlice, index)
              Type = mutableSpan }

        let checkedMutableSlice: MirValue =
            { Kind = MirInvokeSuccess predecessor
              Type = mutableSpan }

        let checkedSliceBlocks =
            Map.ofList
                [ predecessor,
                  { Id = predecessor
                    Instructions = []
                    Terminator =
                      Some(
                          MirCheckedBinary(
                              operand,
                              MirSpanSlice,
                              index,
                              mutableSpan,
                              BlockId.create 25,
                              BlockId.create 28
                          )
                      ) } ]

        let directSliceClassification =
            MirOperation.valueClassification definitions directMutableSlice

        let checkedSliceClassification =
            MirFacts.checkedPredecessorValue checkedSliceBlocks checkedMutableSlice
            |> Option.map (MirOperation.valueClassification definitions)
            |> Option.flatten

        Assert.Equal(directSliceClassification, checkedSliceClassification)

        Assert.Equal(
            MirOperation.binaryReceiverChange definitions directMutableSlice.Type MirSpanSlice,
            MirOperation.binaryReceiverChange definitions checkedMutableSlice.Type MirSpanSlice
        )

        let sharedOperand: MirValue =
            { Kind = MirLoadLocal(LocalId.create 26)
              Type = shared }

        let directDowngrade: MirValue =
            { Kind = MirUnary(MirSharedDowngrade, sharedOperand)
              Type = weak }

        let checkedDowngrade: MirValue =
            { Kind = MirInvokeSuccess predecessor
              Type = weak }

        let checkedRefCountBlocks =
            Map.ofList
                [ predecessor,
                  { Id = predecessor
                    Instructions = []
                    Terminator =
                      Some(
                          MirCheckedRefCount(
                              MirSharedDowngrade,
                              sharedOperand,
                              weak,
                              BlockId.create 27,
                              BlockId.create 28
                          )
                      ) } ]

        let directBacking = MirOperation.valueClassification definitions directDowngrade

        let checkedBacking =
            MirFacts.checkedPredecessorValue checkedRefCountBlocks checkedDowngrade
            |> Option.map (MirOperation.valueClassification definitions)
            |> Option.flatten

        Assert.Equal(directBacking, checkedBacking)

        Assert.Equal(
            Some
                { ResultPath = DirectOperationResult
                  PreservePayloadDependencies = false },
            directBacking |> Option.bind (fun usage -> usage.Classification.Backing)
        )

        Assert.Equal(None, directBacking |> Option.bind (fun usage -> usage.Classification.Loan))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``unknown fixed-array read records a whole-array read fact``() =
        let root = LocalId.create 31
        let index = LocalId.create 32
        let sourceType = TypeId.create 33
        let resultType = TypeId.create 34
        let indexType = TypeId.create 35

        let source: MirValue =
            { Kind = MirLoadLocal root
              Type = sourceType }

        let indexLocal: MirValue =
            { Kind = MirLoadLocal index
              Type = indexType }

        let one: MirValue =
            { Kind = MirUnsignedConstant 1UL
              Type = indexType }

        let indexValue: MirValue =
            { Kind = MirBinary(indexLocal, MirSubtract, one)
              Type = indexType }

        let value: MirValue =
            { Kind = MirBinary(source, MirFixedArrayIndex, indexValue)
              Type = resultType }

        let calls: BorrowModel.BorrowCallFacts =
            { Functions = Map.empty
              Imports = Map.empty
              InterfaceMethods = Map.empty
              Definitions = Map.empty
              CallableRelations = fun _ -> Unchecked.defaultof<_> }

        let boundary: BorrowModel.BorrowBoundaryFacts =
            { Calls = calls
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = [] }

        let affine: BorrowModel.AffineScope =
            { Initializers = Map.empty
              Ineligible = Set.empty
              Stores = Map.empty }

        Assert.True(
            BorrowAffine.affineValueFor Map.empty affine Set.empty indexValue
            |> Option.isNone
        )

        let origins: BorrowModel.BorrowOriginFacts =
            { Boundary = boundary
              Blocks = Map.empty
              Initializers = Map.empty
              Affine = affine
              Snapshots = Map.empty
              ArgumentTemporaries = Map.empty }

        let accesses = ResizeArray<Access>()

        let pass: BorrowAccesses.AccessPass =
            { Origins = origins
              Recovery = Unchecked.defaultof<_>
              State = Unchecked.defaultof<_>
              AccessFacts = Unchecked.defaultof<_>
              Entries = []
              SuccessorsByPoint = Map.empty
              PredecessorsByPoint = Map.empty
              TerminatorsByPoint = Map.empty
              Accesses = accesses
              CrossingDemands = ResizeArray<CrossingDemand>()
              OwnerCreationPayloads = System.Collections.Generic.HashSet<PointId * Place>()
              SuspensionDemands = ResizeArray<SuspensionDemand>()
              ReservationWork = 0 }

        let at = point 9

        BorrowAccesses.addReadAccesses pass [] at None [ value ]

        Assert.Equal(1, accesses.Count)

        Assert.Equal<Access>(
            { Point = at
              Place =
                { Root = root
                  Projections = [ RangeProjection(0UL, UInt64.MaxValue) ] }
              Kind = ReadAccess },
            accesses[0]
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bounded affine disjointness proves only finite checked forms``() =
        let left = AffineLocal(LocalId.create 1)
        let right = AffineLocal(LocalId.create 2)

        let distinct, distinctTelemetry =
            MirDisjointness.proveDistinct [ AffineNotEqual(left, right) ] left right

        Assert.True distinct
        Assert.Equal(1, distinctTelemetry.AffineQueries)

        let ranges, rangeTelemetry =
            MirDisjointness.proveRanges
                []
                { Start = left
                  EndExclusive = AffineLocalPlusConstant(LocalId.create 1, 4L) }
                { Start = AffineLocalPlusConstant(LocalId.create 1, 4L)
                  EndExclusive = AffineLocalPlusConstant(LocalId.create 1, 7L) }

        Assert.True ranges
        Assert.InRange(rangeTelemetry.ProofDepth, 1, 2)

        let unknown, _ = MirDisjointness.proveDistinct [] left right

        let invalid, _ =
            MirDisjointness.proveRanges
                []
                { Start = AffineConstant System.UInt64.MaxValue
                  EndExclusive = AffineConstant 0UL }
                { Start = AffineConstant 0UL
                  EndExclusive = AffineConstant 1UL }

        Assert.False unknown
        Assert.False invalid

        let mid = AffineLocal(LocalId.create 3)
        let count = AffineLocal(LocalId.create 4)

        let splitFacts =
            [ AffineLessOrEqual(AffineConstant 0UL, mid); AffineLessOrEqual(mid, count) ]

        let split, _ =
            MirDisjointness.proveRanges
                splitFacts
                { Start = AffineConstant 0UL
                  EndExclusive = mid }
                { Start = mid; EndExclusive = count }

        Assert.True split

        let _, cutoff =
            MirDisjointness.proveDistinct (List.replicate 129 (AffineEqual(left, left))) left right

        Assert.Equal(1, cutoff.CutoffCount)

        let cutoffInput =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 10
                    Origin = origin 10
                    Place = place 10 [ AffineIndexProjection left ]
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 11
                    Origin = origin 11
                    Place = place 10 [ AffineIndexProjection right ]
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 10, point 1; loan 11, point 1 ]
                []
                []
                []
                []
                []
                []

        let cutoffSolution =
            Relations.solve
                { cutoffInput with
                    AffineFacts = [ point 0, AffineCutoff; point 1, AffineCutoff ] }

        Assert.NotEmpty cutoffSolution.Errors
        Assert.True(cutoffSolution.Telemetry.CutoffCount > 0)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation solver rejects quadratic retained fact inputs before allocation``() =
        let hostile =
            input
                [ 0..1499 ]
                []
                [ for index in 0..1499 ->
                      { Loan = loan index
                        Origin = origin index
                        Place = place index []
                        Kind = SharedLoan
                        Point = point 0 } ]
                []
                []
                []
                []
                []
                []
                []

        let problem =
            Assert.Throws<System.InvalidOperationException>(fun () -> Relations.solve hostile |> ignore)

        Assert.Equal("BND001 relation solving exceeds the admitted input/fact budget", problem.Message)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``crossing evidence is closed and requirements fail closed``() =
        let owner = place 1 []
        let at = point 0
        let baseInput = input [ 0 ] [] [] [] [] [] [] [] [] []

        let accepted =
            Relations.solve
                { baseInput with
                    CrossingEvidence =
                        [ { Place = owner; Fact = ShareRequired }
                          { Place = owner; Fact = SyncRequired } ]
                    CrossingDemands =
                        [ { Point = at
                            Place = owner
                            Fact = ShareRequired } ] }

        Assert.Empty accepted.Errors

        let forged =
            Relations.solve
                { baseInput with
                    CrossingEvidence =
                        [ { Place = owner; Fact = SendRequired }
                          { Place = owner; Fact = NoSendRequired } ]
                    CrossingDemands =
                        [ { Point = at
                            Place = owner
                            Fact = SyncRequired } ] }

        Assert.Contains(ContradictoryCrossingEvidence owner, forged.Errors)
        Assert.Contains(UnsatisfiedCrossingDemand(at, owner, SyncRequired), forged.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``NLL ends a shared loan at its last use across a loop``() =
        let root = place 1 []
        let borrowed = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 1; 2, 3 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                [ { Point = point 3
                    Place = root
                    Kind = WriteAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty solved.Errors
        Assert.Contains((borrowed, point 1), solved.LiveLoans)
        Assert.DoesNotContain((borrowed, point 3), solved.LiveLoans)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``mutually exclusive branch loans remain exclusive at their join``() =
        let root = place 1 []

        let solve edges =
            input
                [ 0; 1; 2; 3; 4 ]
                edges
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 1 }
                  { Loan = loan 2
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 2 } ]
                [ loan 1, point 3; loan 2, point 3 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Empty((solve [ 0, 1; 0, 2; 1, 3; 2, 3; 3, 4 ]).Errors)

        Assert.Contains(
            solve [ 0, 1; 1, 2; 2, 3; 3, 4 ] |> _.Errors,
            function
            | ConflictingLoans _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``backing and invalidation loans preserve distinct access laws``() =
        let root = place 1 []

        let solve kind access =
            let borrowed = loan 1

            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = kind
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                []
                []
                [ { Point = point 1
                    Place = root
                    Kind = access } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty((solve BackingLoan WriteAccess).Errors)
        Assert.NotEmpty((solve BackingLoan MoveAccess).Errors)
        Assert.NotEmpty((solve InvalidationLoan WriteAccess).Errors)
        Assert.Empty((solve InvalidationLoan ReadAccess).Errors)

        let composite =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 2
                    Origin = origin 2
                    Place = root
                    Kind = InvalidationLoan
                    Point = point 0 } ]
                [ loan 1, point 1; loan 2, point 1 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Empty composite.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``write through a MutView uses only its contained exclusive authority``() =
        let backing = place 1 [ IndexProjection 0 ]

        let writtenField =
            { backing with
                Projections = backing.Projections @ [ FieldProjection(FieldId.create 1) ] }

        let carrier = place 2 []
        let independentCarrier = place 3 []

        let issue id source kind =
            { Loan = loan id
              Origin = origin id
              Place = source
              Kind = kind
              Point = point 0 }

        let solveWith accessCarrier issues carriers sameAuthority =
            let relationInput =
                input
                    [ 0; 1; 2 ]
                    [ 0, 1; 1, 2 ]
                    issues
                    (issues |> List.map (fun issue -> issue.Loan, point 2))
                    []
                    []
                    [ { Point = point 1
                        Place = writtenField
                        Kind = WriteThroughAccess accessCarrier } ]
                    []
                    []
                    []

            { relationInput with
                LoanCarriers = carriers
                SameAuthorityLoans = sameAuthority }
            |> Relations.solve

        let solve issues carriers sameAuthority =
            solveWith carrier issues carriers sameAuthority

        let own = solve [ issue 1 backing ExclusiveLoan ] [ loan 1, carrier ] []
        Assert.Empty own.Errors

        let shared = solve [ issue 2 (place 1 []) SharedLoan ] [ loan 2, carrier ] []

        Assert.Contains(
            shared.Errors,
            function
            | ConflictingAccess(_, loanId, WriteThroughAccess accessCarrier) ->
                loanId = loan 2 && accessCarrier = carrier
            | _ -> false
        )

        let independent =
            solve
                [ issue 3 backing ExclusiveLoan; issue 4 backing ExclusiveLoan ]
                [ loan 3, carrier; loan 4, independentCarrier ]
                []

        Assert.Contains(
            independent.Errors,
            function
            | ConflictingAccess(_, loanId, WriteThroughAccess accessCarrier) ->
                loanId = loan 4 && accessCarrier = carrier
            | _ -> false
        )

        let disjoint =
            solve
                [ issue 4 backing ExclusiveLoan
                  issue 5 (place 1 [ IndexProjection 1 ]) ExclusiveLoan ]
                [ loan 4, carrier; loan 5, independentCarrier ]
                []

        Assert.Empty disjoint.Errors

        let ancestorCarrier =
            solveWith
                (place 2 [ FieldProjection(FieldId.create 2) ])
                [ issue 6 backing ExclusiveLoan ]
                [ loan 6, place 2 [] ]
                []

        Assert.NotEmpty ancestorCarrier.Errors

        let uncertainSource =
            solve [ issue 7 (place 1 [ RangeProjection(0UL, 4UL) ]) ExclusiveLoan ] [ loan 7, carrier ] []

        Assert.NotEmpty uncertainSource.Errors

        let sharedAuthorityAlias =
            solve
                [ issue 8 backing ExclusiveLoan; issue 9 backing ExclusiveLoan ]
                [ loan 8, carrier; loan 9, independentCarrier ]
                [ loan 8, loan 9 ]

        Assert.Empty sharedAuthorityAlias.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``affine disjointness accepts only authenticated no-wrap addition``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadAdjacent(change holder: Holder, index: usize): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index + 1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable admitted = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            admitted <- Some body
            body)
        |> Helpers.get
        |> ignore

        let raw = admitted.Value

        let checkedAdd =
            raw.Functions
            |> List.collect _.Blocks
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(left, MirAdd, right, resultType, success, panic)) ->
                    Some(block.Id, left, right, resultType, success, panic)
                | _ -> None)

        let predecessor, left, right, resultType, success, panic = checkedAdd

        let forgeTerminator replacement (body: UncheckedMir) =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Terminator =
                                        if block.Id = predecessor then
                                            changed <- true
                                            replacement block.Terminator
                                        else
                                            block.Terminator }) })

            Assert.True(changed)
            { body with Functions = functions }

        let uncheckedAdd _ =
            Some(
                MirBranch(
                    { Kind = MirBinary(left, MirAdd, right)
                      Type = resultType },
                    success,
                    panic
                )
            )

        match Pipeline.tryAdmitSemanticGenericUnchecked (forgeTerminator uncheckedAdd) generic with
        | Error _ -> ()
        | Ok _ -> failwith "forged unchecked usize addition minted affine disjointness"

        let panicResult _ =
            Some(MirCheckedBinary(left, MirAdd, right, resultType, panic, success))

        match Pipeline.tryAdmitSemanticGenericUnchecked (forgeTerminator panicResult) generic with
        | Error _ -> ()
        | Ok _ -> failwith "checked usize panic edge minted affine disjointness"

        Assert.Contains(raw.Functions |> List.collect _.Blocks, fun block -> block.Id = success && block.Id <> panic)

        Assert.Contains(
            raw.Functions |> List.collect _.Blocks,
            fun block -> block.Id = panic && block.Terminator = Some MirPanic
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``overlap is field-sensitive but roots overlap every projection``() =
        let left = place 1 [ FieldProjection(FieldId.create 1) ]
        let right = place 1 [ FieldProjection(FieldId.create 2) ]
        let root = place 1 []

        Assert.False(Relations.placeOverlaps left right)
        Assert.True(Relations.placeOverlaps root left)
        Assert.False(Relations.placeOverlaps (place 1 [ IndexProjection 0 ]) (place 1 [ IndexProjection 1 ]))

        Assert.False(
            Relations.placeOverlaps (place 1 [ RangeProjection(0UL, 4UL) ]) (place 1 [ RangeProjection(4UL, 8UL) ])
        )

        Assert.True(
            Relations.placeOverlaps (place 1 [ RangeProjection(0UL, 5UL) ]) (place 1 [ RangeProjection(4UL, 8UL) ])
        )

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = left
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ loan 1, point 1 ]
                []
                []
                [ { Point = point 1
                    Place = right
                    Kind = WriteAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty solved.Errors

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let left = holder.Values.GetMutChecked(0); let right = holder.Values.GetMutChecked(1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let adjacent =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadAdjacent(change holder: Holder, index: usize): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index + 1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadAdjacent(change holder, 0); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        adjacent
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let nonlinearIndices =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadNonlinear(change holder: Holder, index: usize): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index * 2); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadNonlinear(change holder, 0); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match nonlinearIndices with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong nonlinear-index proof failure: {problem}"
        | Ok _ -> failwith "nonlinear indices minted an unproven disjointness fact"

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } view struct SplitView { Left: MutView[Cell]; Right: MutView[Cell]; } func SplitBoth(change holder: Holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked(1) { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let split = SplitBoth(change holder); return split.Left.Value + split.Right.Value; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let forgedSplit =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } view struct SplitView { Left: MutView[Cell]; Right: MutView[Cell]; } func SplitBoth(change holder: Holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        match
            forgedSplit
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong forged Disjoint failure: {problem}"
        | Ok _ -> failwith "declared Disjoint minted overlapping exclusive results"

        let dynamicIndices =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadBoth(change holder: Holder, leftIndex: usize, rightIndex: usize): i32 { let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadBoth(change holder, 0, 1); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match dynamicIndices with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong dynamic-index proof failure: {problem}"
        | Ok _ -> failwith "dynamic indices minted an unproven disjointness fact"

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func ReadDistinct(change holder: Holder, leftIndex: usize, rightIndex: usize): i32 { if leftIndex == rightIndex { return 0; } let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadDistinct(change holder, 0, 1); }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let changedIndex =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func Set(next: usize, change value: usize) { value = next; } func ReadDistinct(change holder: Holder, change leftIndex: usize, rightIndex: usize): i32 { if leftIndex == rightIndex { return 0; } Set(value: change leftIndex, next: rightIndex); let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match changedIndex with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong changed-index proof failure: {problem}"
        | Ok _ -> failwith "a Change call left stale affine disjointness facts live"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``authenticated Disjoint discharges conservative overlap and forged loan facts fail closed``() =
        let root = place 1 []
        let left = loan 1
        let right = loan 2

        let conservative =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = left
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = right
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ left, point 1; right, point 1 ]
                []
                []
                []
                []
                []
                []

        Assert.Contains(
            conservative |> Relations.solve |> _.Errors,
            fun error ->
                match error with
                | ConflictingLoans _ -> true
                | _ -> false
        )

        Assert.Empty(
            Relations.solve
                { conservative with
                    DisjointLoans = [ left, right ] }
            |> _.Errors
        )

        let forged = loan 99

        Assert.Contains(
            ContradictoryDisjointLoan(left, forged),
            Relations.solve
                { conservative with
                    DisjointLoans = [ left, forged ] }
            |> _.Errors
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``same-authority loans coexist but still conflict with accesses``() =
        let root = place 1 []
        let source = loan 1
        let reissued = loan 2

        let twins =
            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = source
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = reissued
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 1 } ]
                [ source, point 2; reissued, point 2 ]
                []
                []
                []
                []
                []
                []

        Assert.Contains(
            twins |> Relations.solve |> _.Errors,
            fun error ->
                match error with
                | ConflictingLoans _ -> true
                | _ -> false
        )

        let sameAuthority =
            { twins with
                SameAuthorityLoans = [ source, reissued ] }

        Assert.Empty(Relations.solve sameAuthority |> _.Errors)

        Assert.Contains(
            Relations.solve
                { sameAuthority with
                    Accesses =
                        [ { Point = point 1
                            Place = root
                            Kind = WriteAccess } ] }
            |> _.Errors,
            fun error ->
                match error with
                | ConflictingAccess(_, loan, WriteAccess) -> loan = source || loan = reissued
                | _ -> false
        )

        Assert.Contains(
            UnknownLoan(loan 99),
            Relations.solve
                { twins with
                    SameAuthorityLoans = [ source, loan 99 ] }
            |> _.Errors
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Shared view follows the live strong claim set``() =
        let owner = place 1 []
        let sibling = place 2 []
        let view = loan 1
        let backing = BackingId.create 7

        let relationInput =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                [ { Loan = view
                    Origin = origin 1
                    Place = owner
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ view, point 3 ]
                []
                []
                [ { Point = point 2
                    Place = owner
                    Kind = MoveAccess } ]
                []
                []
                []

        let claim value place created discharged =
            { Claim = SharedClaimId.create value
              Backing = backing
              Place = place
              CreatedAt = point created
              DischargedAt = discharged |> Option.map point }

        Assert.Empty(
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim 1 owner 0 (Some 2); claim 2 sibling 1 None ]
                    SharedLoanBackings = [ view, backing ] }
            |> _.Errors
        )

        Assert.Contains(
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim 1 owner 0 (Some 2); claim 2 sibling 1 (Some 1) ]
                    SharedLoanBackings = [ view, backing ] }
            |> _.Errors,
            fun error ->
                match error with
                | ConflictingAccess _ -> true
                | _ -> false
        )

    [<Theory;
      InlineData("retained", true);
      InlineData("final-release", false);
      InlineData("simultaneous-release", false);
      InlineData("branch", false);
      InlineData("write", false);
      InlineData("unrelated", false);
      InlineData("wrong-point", false);
      Trait("Category", "BorrowCore")>]
    member _.``transferred Shared backing releases preserve exact claim identity``(scenario: string, accepted: bool) =
        let physical = place 1 []
        let owner = place 2 []
        let sibling = place 3 []
        let borrowed = loan 1
        let backing = BackingId.create 7

        let claim id source created discharged =
            { Claim = SharedClaimId.create id
              Backing = backing
              Place = source
              CreatedAt = point created
              DischargedAt = discharged |> Option.map point }

        let relationInput =
            input
                [ 0; 1; 2; 3; 4 ]
                (if scenario = "branch" then
                     [ 0, 1; 0, 2; 1, 2; 2, 3; 3, 4 ]
                 else
                     [ 0, 1; 1, 2; 2, 3; 3, 4 ])
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = physical
                    Kind = BackingLoan
                    Point = point 0 } ]
                [ borrowed, point 4 ]
                []
                []
                [ { Point = point 3
                    Place = physical
                    Kind = if scenario = "write" then InvalidateAccess else MoveAccess } ]
                []
                []
                []

        let retained =
            claim
                2
                sibling
                1
                (if scenario = "final-release" then Some 2
                 elif scenario = "simultaneous-release" then Some 3
                 else None)

        let result =
            Relations.solve
                { relationInput with
                    SharedStrongClaims =
                        [ claim 1 owner 0 (Some 3)
                          if scenario = "unrelated" then
                              { retained with
                                  Backing = BackingId.create 8 }
                          else
                              retained ]
                    SharedBackingReleases =
                        [ (point (if scenario = "wrong-point" then 2 else 3), physical, owner, backing) ] }

        if accepted then
            Assert.Empty result.Errors
        else
            Assert.Contains(
                result.Errors,
                fun error ->
                    match error with
                    | ConflictingAccess _ -> true
                    | _ -> false
            )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``suspension requires a live retained Shared backing``() =
        let owner = place 1 []
        let viewCarrier = place 2 []
        let backingLoan = loan 1
        let backing = BackingId.create 9
        let at = point 1

        let relationInput =
            { input
                  [ 0; 1; 2 ]
                  [ 0, 1; 1, 2 ]
                  [ { Loan = backingLoan
                      Origin = origin 1
                      Place = owner
                      Kind = BackingLoan
                      Point = point 0 } ]
                  [ backingLoan, point 2 ]
                  []
                  []
                  []
                  []
                  []
                  [] with
                SharedLoanBackings = [ backingLoan, backing ]
                LoanCarriers = [ backingLoan, viewCarrier ]
                SuspensionDemands =
                    [ { Point = at
                        Place = viewCarrier
                        Requirement = RetainedSharedBackingRequirement } ] }

        let claim discharged =
            { Claim = SharedClaimId.create 1
              Backing = backing
              Place = owner
              CreatedAt = point 0
              DischargedAt = discharged |> Option.map point }

        let retained =
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim None ] }

        Assert.Empty retained.Errors

        let released =
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim (Some 0) ] }

        Assert.Contains(MissingRetainedSuspensionBacking(at, viewCarrier), released.Errors)

        let raw =
            Relations.solve
                { relationInput with
                    SharedStrongClaims = []
                    SharedLoanBackings = [] }

        Assert.Contains(MissingRetainedSuspensionBacking(at, viewCarrier), raw.Errors)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``same context same native thread suspension preserves local affinity``() =
        let local = place 1 []
        let at = point 0

        let relationInput =
            { input [ 0 ] [] [] [] [] [] [] [] [] [] with
                SuspensionDemands =
                    [ { Point = at
                        Place = local
                        Requirement = ContextRequirement NoSendRequired }
                      { Point = at
                        Place = local
                        Requirement = ContextRequirement ThreadLocalRequired } ] }

        Assert.Empty((Relations.solve relationInput).Errors)

        let migrating =
            Relations.solve
                { relationInput with
                    SuspensionResumePolicy = MayRelocateExecutionContext }

        Assert.Contains(UnsatisfiedSuspensionContext(at, local, NoSendRequired), migrating.Errors)
        Assert.Contains(UnsatisfiedSuspensionContext(at, local, ThreadLocalRequired), migrating.Errors)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``Shared Get view crosses suspension while its strong claim remains live``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } struct Cell { Value: i32; } func Cross(owner: Shared[Cell], waiter: erased Waiter): i32 { let borrowed = owner.Get(); let waited = await waiter.Wait(); return borrowed.Value + waited; } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Ok _ -> ()
        | Error problem -> failwithf "retained Shared backing failed suspension proof: %s" problem

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``raw fixed frame span cannot cross suspension``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Cross(values: [i32; 1], waiter: erased Waiter): usize { let span = values.AsSpan(); let waited = await waiter.Wait(); return span.Count(); } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Error problem -> Assert.StartsWith("MIR052 local #", problem)
        | Ok _ -> failwith "raw fixed-frame Span crossed suspension"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``released Shared claim cannot authorize a live view across suspension``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } struct Cell { Value: i32; } func Cross(take owner: Shared[Cell], waiter: erased Waiter): i32 { let borrowed = owner.Get(); owner.Release(); let waited = await waiter.Wait(); return borrowed.Value + waited; } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Error problem -> Assert.True(problem.StartsWith("MIR052 local #") || problem.StartsWith("MIR061"), problem)
        | Ok _ -> failwith "released Shared claim authorized a live view across suspension"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``sum payload loans permit dead strong updates and reject live transitions``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let lower source =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        let source =
            "module Main; view struct TestView { Value: i32; } union Choice { Empty, Item(TestView) } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change source: Cell) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; var choice = Choice.Item(Borrow(cell)); let snapshot = match choice { .Empty => 0, .Item(item) => item.Value, }; choice = Choice.Empty; Edit(change cell); return snapshot + cell.Value; }"

        source |> lower |> Helpers.get |> ignore

        let live =
            source.Replace(
                "let snapshot = match choice { .Empty => 0, .Item(item) => item.Value, }; choice = Choice.Empty; Edit(change cell); return snapshot + cell.Value;",
                "let alias = match choice { .Empty => TestView { Value: 0 }, .Item(item) => item, }; choice = Choice.Empty; Edit(change cell); return alias.Value;"
            )

        match lower live with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong strong-update proof failure: {problem}"
        | Ok _ -> failwith "live sum payload survived a discriminant transition"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``two-phase Change permits reads before activation and rejects them after``() =
        let root = place 1 []
        let change = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 2)
                    CompletedAt = Some(point 3) } ]
                [ { Point = point 1
                    Place = root
                    Kind = ReadAccess }
                  { Point = point 2
                    Place = root
                    Kind = ReadAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Contains((change, point 1), solved.ReservedChanges)
        Assert.Contains((change, point 2), solved.ActiveChanges)
        Assert.True(solved.Errors = [ ConflictingAccess(point 2, change, ReadAccess) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``live backing rejects arena generation invalidation``() =
        let root = place 1 []
        let borrowed = loan 1
        let backing = BackingId.create 1
        let region = RegionId.create 1
        let generation = GenerationId.create 7

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = backing
                    Region = region
                    Generation = generation } ]
                [ root, backing ]
                [ { Region = region
                    Generation = generation
                    Point = point 1 } ]
            |> Relations.solve

        Assert.True(solved.Errors = [ InvalidatedLiveBacking(point 1, borrowed, backing) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``boundary descriptors normalize finite sources and reject movable self references``() =
        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        let parameter =
            { Root = ParameterRoot 0
              Path = [ "items" ] }

        let descriptor =
            RelationDescriptor.create
                [ SharedBorrow(result, [ parameter; receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        Assert.True(
            RelationDescriptor.relations descriptor =
                [ SharedBorrow(result, [ receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.False(RelationDescriptor.flatMapCanStoreInner false descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner true descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner false RelationDescriptor.independent)

        Assert.True(RelationDescriptor.create [ BackedBy(result, []) ] = Error [ EmptyBoundarySources result ])

        let invalidatedOnly =
            RelationDescriptor.create [ InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        let generationOnly =
            RelationDescriptor.create [ GenerationBound(result, receiver) ] |> Helpers.get

        Assert.False(RelationDescriptor.flatMapCanStoreInner false invalidatedOnly)
        Assert.False(RelationDescriptor.flatMapCanStoreInner false generationOnly)

        let field = { result with Path = [ "Value" ] }
        let otherField = { result with Path = [ "Other" ] }

        let disjoint =
            RelationDescriptor.create [ Disjoint(otherField, field) ] |> Helpers.get

        Assert.Equal<BoundaryRelation list>([ Disjoint(otherField, field) ], RelationDescriptor.relations disjoint)

        Assert.Equal(
            Error [ ContradictoryBoundaryDisjoint(result, field) ],
            RelationDescriptor.create [ Disjoint(result, field) ]
        )

        Assert.Equal(
            Error [ ConflictingBoundaryBorrow result ],
            RelationDescriptor.create [ ExclusiveBorrow(result, [ receiver ]); SharedBorrow(field, [ parameter ]) ]
        )

        let resetEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Reset parameter) ]
            |> Helpers.get

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Look ] [ false ] resetEffect
        )

        Assert.Empty(RelationDescriptor.validateSignature false [ Change ] [ false ] resetEffect)

        let releaseEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Release parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Take ] [ false ] releaseEffect)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Change ] [ false ] releaseEffect
        )

        let resetDependency =
            RelationDescriptor.create [ InvalidatedBy(result, Reset parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Look ] [ false ] resetDependency)

        // A directly held write token passed by Look lends exclusive referent authority
        // (OD2b); any other Look parameter cannot be an exclusive source.
        let exclusiveParameter =
            RelationDescriptor.create [ ExclusiveBorrow(result, [ parameter ]); BackedBy(result, [ parameter ]) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Look ] [ true ] exclusiveParameter)
        Assert.Empty(RelationDescriptor.validateSignature false [ Change ] [ false ] exclusiveParameter)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Look ] [ false ] exclusiveParameter
        )

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Take ] [ true ] exclusiveParameter
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``disjoint refinement matches the finite region oracle``() =
        let receiver path = { Root = ReceiverRoot; Path = path }

        let parameter root path =
            { Root = ParameterRoot root
              Path = path }

        let leftParent = receiver [ "Left" ]
        let leftChild = receiver [ "Left"; "Inner" ]
        let leftSibling = receiver [ "Left"; "Other" ]
        let rightParent = parameter 0 [ "Right" ]
        let rightChild = parameter 0 [ "Right"; "Inner" ]
        let rightSibling = parameter 0 [ "Right"; "Other" ]
        let distinctRoot = parameter 1 []

        let endpoints =
            [ leftParent
              leftChild
              leftSibling
              rightParent
              rightChild
              rightSibling
              distinctRoot ]

        let regions =
            [ for mask in 1..3 do
                  yield
                      [ 0; 1 ]
                      |> List.mapi (fun index value -> if mask &&& (1 <<< index) <> 0 then Some value else None)
                      |> List.choose id
                      |> Set.ofList ]

        let layouts =
            [ for parent in regions do
                  for child in regions do
                      if Set.isSubset child parent then
                          for sibling in regions do
                              yield parent, child, sibling ]

        // Independent denotational oracle: exhaust every nonempty two-cell region
        // assignment in the bounded endpoint domain while preserving containment.
        let models =
            [ for leftLayout in layouts do
                  let leftParentRegion, leftChildRegion, leftSiblingRegion = leftLayout

                  for rightLayout in layouts do
                      let rightParentRegion, rightChildRegion, rightSiblingRegion = rightLayout

                      for distinctRegion in regions do
                          yield
                              Map.ofList
                                  [ leftParent, leftParentRegion
                                    leftChild, leftChildRegion
                                    leftSibling, leftSiblingRegion
                                    rightParent, rightParentRegion
                                    rightChild, rightChildRegion
                                    rightSibling, rightSiblingRegion
                                    distinctRoot, distinctRegion ] ]

        let disjoint model (left, right) =
            match Map.tryFind left model, Map.tryFind right model with
            | Some leftRegion, Some rightRegion -> Set.intersect leftRegion rightRegion |> Set.isEmpty
            | _ -> false // unknown information never proves a positive guarantee

        let implies actual required =
            models
            |> List.forall (fun model -> not (disjoint model actual) || disjoint model required)

        let pairs =
            endpoints
            |> List.indexed
            |> List.collect (fun (index, left) ->
                endpoints |> List.skip (index + 1) |> List.map (fun right -> left, right))

        let descriptor pair =
            RelationDescriptor.create [ Disjoint pair ] |> Helpers.get

        let validPairs =
            pairs
            |> List.choose (fun pair ->
                match RelationDescriptor.create [ Disjoint pair ] with
                | Ok value -> Some(pair, value)
                | Error _ -> None)

        // Exhaust the bounded endpoint domain: the production relation may reject a
        // conservative implication, but it must never admit one the oracle refutes.
        for actualPair, actualDescriptor in validPairs do
            for requiredPair, requiredDescriptor in validPairs do
                let production =
                    RelationDescriptor.refines lookSignature noView requiredDescriptor actualDescriptor

                Assert.False(
                    production && not (implies actualPair requiredPair),
                    $"unsound Disjoint refinement: actual={actualPair}, required={requiredPair}"
                )

        Assert.True(implies (leftParent, rightParent) (leftChild, rightChild))
        Assert.False(implies (leftChild, rightChild) (leftParent, rightParent))

        let unknown = receiver [ "Unknown" ]
        Assert.False(disjoint (List.head models) (leftParent, unknown))

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                (descriptor (leftParent, rightParent))
                (descriptor (leftChild, rightChild))
        )

        Assert.True(
            RelationDescriptor.refines
                lookSignature
                noView
                (descriptor (leftChild, rightChild))
                (descriptor (rightChild, leftChild))
        )

        let repeated =
            RelationDescriptor.create
                [ Disjoint(leftChild, rightChild)
                  Disjoint(rightChild, leftChild)
                  Disjoint(leftChild, rightChild) ]
            |> Helpers.get

        Assert.Equal<BoundaryRelation list>([ Disjoint(leftChild, rightChild) ], RelationDescriptor.relations repeated)

        Assert.False(
            RelationDescriptor.satisfies
                lookSignature
                noView
                (descriptor (leftChild, rightChild))
                RelationDescriptor.independent
        )

        Assert.False(
            RelationDescriptor.satisfies
                lookSignature
                noView
                (descriptor (leftChild, rightChild))
                RelationDescriptor.unspecified
        )

        let joinDisjoint branches =
            if
                branches
                |> List.forall (fun branch ->
                    RelationDescriptor.relations branch
                    |> List.exists (fun relation -> relation = Disjoint(leftChild, rightChild)))
            then
                descriptor (leftChild, rightChild)
            else
                RelationDescriptor.unspecified

        let joinedWithUnknown =
            joinDisjoint [ descriptor (leftChild, rightChild); RelationDescriptor.unspecified ]

        Assert.True(RelationDescriptor.isUnspecified joinedWithUnknown)

        Assert.False(
            RelationDescriptor.satisfies lookSignature noView (descriptor (leftChild, rightChild)) joinedWithUnknown
        )

        let interactionRequired =
            RelationDescriptor.create [ Owned leftParent; Disjoint(leftChild, rightChild) ]
            |> Helpers.get

        let interactionActual =
            RelationDescriptor.create [ Owned leftParent; Disjoint(leftParent, rightParent) ]
            |> Helpers.get

        Assert.False(RelationDescriptor.refines lookSignature noView interactionRequired interactionActual)

        let owned place =
            RelationDescriptor.create [ Owned place ] |> Helpers.get

        let noSuspend place =
            RelationDescriptor.create [ NoSuspendWhileLive place ] |> Helpers.get

        Assert.False(RelationDescriptor.refines lookSignature noView (owned leftParent) (owned leftChild))
        Assert.True(RelationDescriptor.refines lookSignature noView (owned leftChild) (owned leftParent))
        Assert.False(RelationDescriptor.refines lookSignature noView (noSuspend leftParent) (noSuspend leftChild))
        Assert.True(RelationDescriptor.refines lookSignature noView (noSuspend leftChild) (noSuspend leftParent))

        // Independent finite property oracle: an owned/no-suspend parent guarantees
        // the contained child, but a child fact does not establish its ancestor.
        let parentChildPropertyModels =
            [ Map.ofList [ leftParent, false; leftChild, false ]
              Map.ofList [ leftParent, false; leftChild, true ]
              Map.ofList [ leftParent, true; leftChild, true ] ]

        let propertyImplies actual required =
            parentChildPropertyModels
            |> List.forall (fun model -> not (Map.find actual model) || Map.find required model)

        let checkProperty make =
            Assert.Equal(
                propertyImplies leftParent leftChild,
                RelationDescriptor.refines lookSignature noView (make leftChild) (make leftParent)
            )

            Assert.Equal(
                propertyImplies leftChild leftParent,
                RelationDescriptor.refines lookSignature noView (make leftParent) (make leftChild)
            )

        checkProperty owned
        checkProperty noSuspend

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``access refinement preserves permission and effect ceilings``() =
        let root = { Root = ReceiverRoot; Path = [] }

        let child =
            { Root = ReceiverRoot
              Path = [ "Value" ] }

        let access kind target =
            AccessSummary.create [ { AccessKind = kind; Target = target } ]

        let oracleCoversKind broader narrower =
            broader = narrower
            || (narrower = AccessLook && (broader = AccessChange || broader = AccessTake))

        let oracleCovers (broader: BoundaryPlace) (narrower: BoundaryPlace) =
            broader.Root = narrower.Root
            && broader.Path.Length <= narrower.Path.Length
            && List.take broader.Path.Length narrower.Path = broader.Path

        let oracleCreate accesses =
            accesses
            |> List.distinct
            |> List.filter (fun candidate ->
                accesses
                |> List.exists (fun broader ->
                    broader <> candidate
                    && oracleCoversKind broader.AccessKind candidate.AccessKind
                    && oracleCovers broader.Target candidate.Target)
                |> not)

        let oracleRefines ceiling actual =
            oracleCreate actual
            |> List.forall (fun candidate ->
                oracleCreate ceiling
                |> List.exists (fun required ->
                    oracleCoversKind required.AccessKind candidate.AccessKind
                    && oracleCovers required.Target candidate.Target))

        let places =
            [ root
              child
              { Root = ReceiverRoot
                Path = [ "Other" ] }
              { Root = ParameterRoot 0; Path = [] } ]

        let accessCases =
            [ yield []
              for kind in [ AccessLook; AccessChange; AccessTake; AccessInvalidate; AccessRetain ] do
                  for target in places do
                      yield [ { AccessKind = kind; Target = target } ] ]

        for ceiling in accessCases do
            for actual in accessCases do
                let production =
                    AccessSummary.refines (AccessSummary.create ceiling) (AccessSummary.create actual)

                let oracle = oracleRefines ceiling actual
                Assert.Equal(oracle, production)

        let same kind =
            AccessSummary.refines (access kind root) (access kind root)

        for kind in [ AccessLook; AccessChange; AccessTake; AccessInvalidate; AccessRetain ] do
            Assert.True(same kind)

        Assert.True(AccessSummary.refines (access AccessChange root) (access AccessLook child))
        Assert.True(AccessSummary.refines (access AccessTake root) (access AccessLook child))
        Assert.True(AccessSummary.refines (access AccessLook root) AccessSummary.independent)
        Assert.False(AccessSummary.refines (access AccessLook root) (access AccessChange child))
        Assert.False(AccessSummary.refines (access AccessTake root) (access AccessChange child))
        Assert.True(AccessSummary.refines (access AccessInvalidate root) (access AccessInvalidate child))
        Assert.False(AccessSummary.refines (access AccessInvalidate child) (access AccessInvalidate root))
        Assert.False(AccessSummary.refines (access AccessRetain root) (access AccessInvalidate child))
        Assert.False(AccessSummary.refines AccessSummary.independent (access AccessLook root))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``callable environment roots use invocation authority and do not alias a receiver``() =
        let environment = { Root = EnvironmentRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        let descriptor =
            RelationDescriptor.create [ SharedBorrow(result, [ environment ]) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignatureWithEnvironment false (Some Look) [] [] descriptor)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch environment ],
            RelationDescriptor.validateSignatureWithEnvironment false (Some Take) [] [] descriptor
        )

        let backingDescriptor =
            RelationDescriptor.create [ BackedBy(result, [ environment ]) ] |> Helpers.get

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch environment ],
            RelationDescriptor.validateSignatureWithEnvironment false (Some Take) [] [] backingDescriptor
        )

        let target = { Root = ParameterRoot 0; Path = [] }
        let source = { Root = ReceiverRoot; Path = [] }
        Assert.Equal(Error [], RelationDescriptor.apply target source descriptor)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``finite relation presentations normalize to exact atoms``() =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            Helpers.parse
                "module Main; interface Lens { func Shared(self): Self [relation result = .SharedFrom(self)]; func Exclusive(change self): Self [relation result = .ExclusiveFrom(self)]; func SharedChange(change self): Self [relation result = .SharedUntilChange(self)]; func ExclusiveChange(change self): Self [relation result = .ExclusiveUntilChange(self)]; func Retained(take self): Self [relation result = .RetainedBy(self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        let expected =
            Map.ofList
                [ "Shared", [ SharedBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]
                  "Exclusive", [ ExclusiveBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]
                  "SharedChange",
                  [ SharedBorrow(result, [ receiver ])
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "ExclusiveChange",
                  [ ExclusiveBorrow(result, [ receiver ])
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "Retained", [ RetainedUntil(result, Release receiver) ] ]
            |> Map.map (fun _ relations -> RelationDescriptor.create relations |> Helpers.get)

        for method' in interface'.Methods do
            Assert.True(RelationDescriptor.refines lookSignature noView expected[method'.Name] method'.Relations)

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .ExclusiveFrom(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .Unknown(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .SharedFrom(self) + .RetainedBy(self)]; } export func Main(): i32 { return 42; }")>]
    member _.``relation presentations reject invalid authority unknown names and composition``(source: string) =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.isError
        |> Assert.True

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrow explanation reports inferred presentation and normalized truth``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; } func Lend(values: Span[Cell]): Span[Cell] { return values.Prefix(1); } export func Main(): i32 { return 42; }"

        let explanation =
            Service.explainBorrow (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains("inferred presentation:", explanation)
        Assert.Contains("result = .SharedFrom(parameter[0])", explanation)
        Assert.Contains("normalized truth:", explanation)
        Assert.Contains("source requirement:", explanation)
        Assert.Contains("none # body-bearing", explanation)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``associated ItemRelation survives syntax binding HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable mirRelations = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            mirRelations <- mir.Interfaces.Head.AssociatedRelations
            mir)
        |> Helpers.get

        Assert.Equal(1, (Hir.value hir).Interfaces.Head.AssociatedRelations.Length)
        Assert.Equal(1, mirRelations.Length)

        match snd mirRelations.Head with
        | ExactRelation descriptor -> Assert.Empty(RelationDescriptor.relations descriptor)
        | ForwardedRelation -> failwith "Independent became Forwarded"

        let hirProgram = Hir.value hir

        let validApplication =
            hirProgram.Interfaces.Head.Methods.Head.RelationApplications.Head

        let forgeHirApplication application =
            { hirProgram with
                Interfaces =
                    hirProgram.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        RelationApplications = [ application ] }) }) }

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Name = "Missing" })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target =
                            { Root = ResultRoot
                              Path = [ "Missing" ] } })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target = { Root = ParameterRoot 99; Path = [] } })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Name = "Missing" } ] }) }) })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Target =
                                                          { Root = ResultRoot
                                                            Path = [ "Missing" ] } } ] }) }) })
            |> Result.isError
        )

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        for name, preset in
            [ "Independent", RelationDescriptor.independent
              "StableShared", RelationDescriptor.stableShared
              "SharedLend", RelationDescriptor.sharedLend
              "ExclusiveLend", RelationDescriptor.exclusiveLend ] do
            let bound =
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .{name}; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; }} export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            let expected = RelationDescriptor.apply result receiver preset |> Helpers.get
            let interface' = bound.Module.Interfaces.Head
            Assert.Equal(ExactRelation preset, snd interface'.AssociatedRelations.Head)
            Assert.Empty(RelationDescriptor.relations interface'.Methods.Head.Relations)
            let application = Assert.Single(interface'.Methods.Head.RelationApplications)
            Assert.Equal("ItemRelation", application.Name)

            Assert.Equal(
                expected,
                RelationDescriptor.apply application.Target application.Source preset
                |> Helpers.get
            )

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith ".Borrowed reached semantic relations"

        let lendingSource =
            "module Main; union Option[T] { None, Some(T) } view struct TestView { Value: i32; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Current: TestView; func Next(change self): Option[TestView] [borrows(result.Some, self), backed_by(result.Some, self), invalidated_by(result.Some, next_change(self))] { return Option[TestView].Some(self.Current); } } conform Cursor to Iterator { type Item = TestView; relation ItemRelation = .ExclusiveLend; } export func Main(): i32 { return 42; }"

        let lendingBound =
            Helpers.parse lendingSource
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let lendingProgram = lendingBound |> Hir.lower

        let targetFunction =
            lendingProgram.Conformances.Head.MethodBindings.Head |> _.Target

        let actual =
            lendingProgram.Bodies
            |> List.find (fun body -> body.FunctionId = targetFunction)
            |> _.Relations

        let expected =
            RelationDescriptor.apply
                { Root = ResultRoot; Path = [ "Some" ] }
                { Root = ReceiverRoot; Path = [] }
                RelationDescriptor.exclusiveLend
            |> Helpers.get

        Assert.Equal(expected, actual)

        let lending = lendingProgram |> Hir.verify builtins |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let inferredAccess =
            Helpers.parse
                "module Main; view struct TestView { Value: i32; } struct Config { Value: i32; } struct State { Config: Config; Counter: i32; } func Bump(change state: State) { state.Counter = state.Counter + 1; } func Borrow(state: State): TestView [borrows(result, state.Config)] { return TestView { Value: state.Config.Value }; } export func Main(): i32 { var state = State { Config: Config { Value: 41 }, Counter: 0 }; let borrowed = Borrow(state); Bump(change state); return borrowed.Value + state.Counter; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let bump =
            inferredAccess
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.Name = "Bump")

        // HIR carries only stated summaries; MIR produces the inferred one (P5).
        Assert.Empty(bump.AccessSummary |> AccessSummary.accesses)

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target =
                  { Root = ParameterRoot 0
                    Path = [ "Counter" ] } } ],
            (Helpers.contracts builtins inferredAccess).Functions[bump.FunctionId].AccessSummary
            |> AccessSummary.accesses
        )

        inferredAccess
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    SourcePoints =
                        match mir.SourcePoints with
                        | point :: rest -> { point with Index = -1 } :: rest
                        | [] -> failwith "lending MIR has no source points" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    FunctionOrigins =
                        match mir.FunctionOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no function origins" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    LocalOrigins =
                        match mir.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no local origins" })
            |> Result.isError
        )

        // A forwarded relation that its member does not forward stays forwarded after P3b
        // on MIR, whose metadata check requires an exact one (decision BA6).
        Assert.True(
            lendingSource.Replace(".ExclusiveLend", ".Forwarded")
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind (Pipeline.tryAdmitSemanticGenericUnchecked id)
            |> Result.isError
        )

        let forwardingSource =
            "module Std.Kernel; union Never {} union Option[T] { None, Some(T) } struct Cell { Value: i32; } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } func Lend(values: Span[Cell]): Option[View[Cell]] { return values.GetChecked(0); } struct Cursor { Values: Span[Cell]; func Next(change self): Option[View[Cell]] { return Lend(self.Values); } } conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; } export func Main(): i32 { return 42; }"

        let bindForwarding text =
            text
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)

        // P3b derives a forwarded relation on MIR (decision BA6): the admitted associated
        // relations of the program's one local conformance.
        let admittedAssociated verified =
            (Helpers.contracts builtins verified).Conformances[(Hir.value verified).Conformances.Head.ConformanceId]

        let forwarded =
            forwardingSource
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> admittedAssociated

        let item = { Root = ResultRoot; Path = [] }

        let iterator =
            { Root = ReceiverRoot
              Path = [ "Values" ] }

        let forwardedDescriptor =
            RelationDescriptor.create [ SharedBorrow(item, [ iterator ]); BackedBy(item, [ iterator ]) ]
            |> Helpers.get

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            forwarded
        )

        let inferredForwarded =
            forwardingSource.Replace(
                "conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; }",
                "conform Cursor to Iterator;"
            )
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> admittedAssociated

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            inferredForwarded
        )

        let aliasedForwarded =
            forwardingSource.Replace("return Lend(self.Values);", "let yielded = Lend(self.Values); return yielded;")
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> admittedAssociated

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            aliasedForwarded
        )

        // A member whose stated contract is not what the calls it returns give does not
        // authentically forward, and more than one preset fits it: the relation stays
        // forwarded after P3b and MIR rejects it as a source refinement (SEM356, like
        // base's HIR rule; tests/corpus/fail/relations/forwarded-relation-underivable.buk).
        match
            forwardingSource.Replace(
                "func Next(change self): Option[View[Cell]]",
                "func Next(change self): Option[View[Cell]] [borrows(result.Some, self.Values), backed_by(result.Some, self.Values), invalidated_by(result.Some, next_change(self.Values))]"
            )
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Error message -> Assert.StartsWith("MIR062 a contract does not refine its stated contract", message)
        | Ok() -> failwith "an underivable forwarded relation was admitted"

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Conformances =
                        mir.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedRelations = [ "ItemRelation", ForwardedRelation ] }) })
            |> Result.isError
        )

        let unsupportedAssociated =
            RelationDescriptor.create [ Owned { Root = ResultRoot; Path = [] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Interfaces =
                        hirProgram.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) }
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) })
            |> Result.isError
        )

        for applied in [ "Self.Missing"; "Bogus.ItemRelation"; "ItemRelation"; "Self..ItemRelation" ] do
            match
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): i32 [applies({applied}, result, self)]; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid associated relation application reached HIR"

        let lending =
            Helpers.bindKernelFixture
                context
                "module Main; union Never { } union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Counter { Value: i32; func Next(change self): Option[i32] fails Never { return Option[i32].None; } } conform Counter to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith "unrecognized relation descriptor reached semantics"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``function relation contracts bind authority and survive MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; struct Cell { Left: i32; Right: i32; } interface Lending { func View(self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))]; func Mut(change self): i32 [borrows(result, self)]; func Separate(change value: Cell) [disjoint(value.Left, value.Right)]; func Bump(change value: Cell) [access change value.Left]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable methods = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            methods <- mir.Interfaces.Head.Methods
            mir)
        |> Helpers.get
        |> ignore

        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        Assert.True(
            RelationDescriptor.relations methods[0].Relations =
                [ SharedBorrow(result, [ receiver ])
                  BackedBy(result, [ receiver ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.True(RelationDescriptor.relations methods[1].Relations = [ ExclusiveBorrow(result, [ receiver ]) ])

        Assert.Equal<BoundaryRelation list>(
            [ Disjoint(
                  { Root = ParameterRoot 0
                    Path = [ "Left" ] },
                  { Root = ParameterRoot 0
                    Path = [ "Right" ] }
              ) ],
            RelationDescriptor.relations methods[2].Relations
        )

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target =
                  { Root = ParameterRoot 0
                    Path = [ "Left" ] } } ],
            methods[3].AccessSummary |> AccessSummary.accesses
        )

        match
            Helpers.bind
                "module Main; func Bad(value: i32): i32 [borrows(result, missing)] { return value; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "malformed boundary contract reached semantics"

        Helpers.bind
            "module Main; struct Cell { Value: i32; } func View(value: Cell): i32 [borrows(result, value.Value)] { return value.Value; } export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> ignore

        let casePathHir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } func View(value: Maybe): Maybe [borrows(result.Some, value.Some)] { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        casePathHir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        // The second path first fails through the named union payload, then
        // succeeds through its implicit single-field payload. Both are admitted.
        for path in [ "Some.Item1.Item1.Value"; "Some.Item1.Value" ] do
            Helpers.bind
                $"module Main; struct Nested {{ Value: i32; }} struct Cell {{ Item1: Nested; }} union Maybe {{ Some(Cell) }} interface Reader {{ func Read(value: Maybe): i32 [borrows(result, value.{path})]; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get
            |> ignore

        for source in
            [ "module Main; struct Cell { Value: i32; } func Bad(value: Cell): i32 [borrows(result, value.Missing)] { return value.Value; } export func Main(): i32 { return 42; }"
              "module Main; struct Cell { Value: i32; } union Maybe { Some(Cell) } interface Reader { func Read(value: Maybe): i32 [borrows(result, value.Some.Missing)]; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(value: i32): i32 [applies(result, value)] { return value; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(change left: i32, change right: i32): i32 [borrows(result, left), borrows(result, right)] { return left; } export func Main(): i32 { return 42; }" ] do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid boundary contract reached semantics"

        match
            Helpers.bind
                "module Main; struct Cell { Value: i32; } interface Bad { func Forge(change value: Cell) [disjoint(value, value.Value)]; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "contradictory disjoint relation reached semantics"

        Helpers.parse
            "module Main; view struct TestView { Value: i32; } struct Config { Value: i32; } struct State { Config: Config; Counter: i32; } interface StateOps { func Bump(change state: State) [access change state.Counter]; } conform State to StateOps { func Bump(change state: State) { state.Counter = state.Counter + 1; } } func Borrow(state: State): TestView [borrows(result, state.Config)] { return TestView { Value: state.Config.Value }; } func Use[T](change state: State): i32 requires T: StateOps { let borrowed = Borrow(state); T.Bump(change state); return borrowed.Value + state.Counter; } export func Main(): i32 { var state = State { Config: Config { Value: 41 }, Counter: 0 }; return Use[State](change state); }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let invalidAccessHir =
            Helpers.parse
                "module Main; struct Config { Value: i32; } struct State { Config: Config; Counter: i32; } interface StateOps { func Bump(change state: State) [access change state.Counter]; } conform State to StateOps { func Bump(change state: State) { state.Config.Value = 42; } } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        // The member's access summary is produced on MIR (P5); P6 rejects a member whose
        // accesses exceed its interface method's stated ceiling, at the member (SEM356).
        match
            invalidAccessHir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
        with
        | Error(SourceViolation violation) ->
            Assert.Contains(violation.Rules, fun rule -> rule.Rule = ConformanceRelationNotRefined)
        | Error(InvariantViolation problem) -> failwith $"expected SEM356, got the invariant {problem}"
        | Ok _ -> failwith "a member whose accesses exceed its slot's ceiling was admitted"

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let validMir = hir |> Pipeline.lower builtins

        let invalidPathRelations =
            RelationDescriptor.create
                [ Owned
                      { Root = ResultRoot
                        Path = [ "Missing" ] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Bodies =
                        hirProgram.Bodies
                        |> List.map (fun body ->
                            if body.FunctionId = hirProgram.MainFunctionId.Value then
                                { body with
                                    Relations = invalidPathRelations }
                            else
                                body) }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId.Value then
                                    { function' with
                                        Relations = invalidRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId.Value then
                                    { function' with
                                        Relations = invalidPathRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Iterator conformance infers exact protocol facts from Next``() =
        let infer relation next =
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.bindKernelFixture
                    context
                    $"module Main; union Never {{}} union Option[T] {{ None, Some(T) }} struct Item {{ Value: i32; }} interface Iterator {{ type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; }} struct Cursor {{ Current: Item; {next} }} conform Cursor to Iterator; export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            // P3b derives the forwarded relation on MIR (decision BA6).
            let verified =
                bound |> Hir.lower |> Hir.verify (Helpers.builtins context) |> Helpers.get

            let conformance = (Hir.value verified).Conformances.Head.ConformanceId

            (Helpers.contracts (Helpers.builtins context) verified).Conformances[conformance].Head
            |> snd
            |> fun actual -> Assert.Equal<AssociatedRelationValue>(ExactRelation relation, actual)

        infer
            RelationDescriptor.independent
            "func Next(change self): Option[Item] { return Option[Item].Some(Item { Value: 42 }); }"

        infer
            RelationDescriptor.stableShared
            "func Next(change self): Option[Item] [relation result.Some = .SharedFrom(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.sharedLend
            "func Next(change self): Option[Item] [relation result.Some = .SharedUntilChange(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.exclusiveLend
            "func Next(change self): Option[Item] [relation result.Some = .ExclusiveUntilChange(self)] { return Option[Item].Some(self.Current); }"

        let fallible =
            let context = Helpers.semanticContext ()

            "module Main; union Never {} union Option[T] { None, Some(T) } union StepError { Failed } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { Value: i32; func Next(change self): Option[i32] fails StepError { return Option[i32].Some(self.Value); } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"
            |> Helpers.bindKernelFixture context
            |> Helpers.get

        Assert.Equal(
            fallible.Module.Types |> List.find (_.Name >> (=) "StepError") |> _.TypeId,
            fallible.Module.Conformances.Head.AssociatedTypes |> List.item 1 |> snd
        )

        let ambiguous =
            "module Main; union Never {} union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { func Next(change self): Option[i32] { return Option[i32].None; } func Next(change self): Option[bool] { return Option[bool].None; } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) ambiguous with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM003")
        | Ok _ -> failwith "ambiguous Iterator Item was inferred"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``HIR and MIR independently reject MustDrop field stores``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Token { Value: i32; } struct Holder { Item: Token; } func Replace(change holder: Holder, item: Token) { holder.Item = item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let makeTokenMoveOnly (definition: HirTypeDefinition) =
            if definition.Name = "Token" then
                { definition with
                    MoveOnlyRoot = true
                    MustDropRoot = true }
            else
                definition

        let forgedHir =
            { hir with
                Types = hir.Types |> List.map makeTokenMoveOnly }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let validMir = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Types =
                            mir.Types
                            |> List.map (fun definition ->
                                if definition.Name = "Token" then
                                    { definition with
                                        MoveOnlyRoot = true
                                        MustDropRoot = true }
                                else
                                    definition) })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation syntax recovery preserves following declarations``() =
        let missingSemicolon =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.Contains(missingSemicolon.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN086")
        Assert.Single(missingSemicolon.Interfaces.Head.Methods) |> ignore
        Assert.Single(missingSemicolon.Functions) |> ignore

        let unmatched =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent( func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.NotEmpty unmatched.Diagnostics
        Assert.Single(unmatched.Functions) |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``reservation conflicts with active exclusive and completion is authenticated``() =
        let root = place 1 []
        let exclusive = loan 1
        let change = loan 2

        let conflict =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = exclusive
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ exclusive, point 1 ]
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = None
                    CompletedAt = None } ]
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(
            conflict.Errors,
            fun error ->
                match error with
                | ConflictingLoans(_, left, right) -> left = exclusive && right = change
                | _ -> false
        )

        let badCompletion =
            input
                [ 0; 1; 2 ]
                [ 0, 1 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = Some(point 2) } ]
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(CompletionWithoutActivation change, badCompletion.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``dead uses and every backing source fail closed deterministically``() =
        let root = place 1 []
        let borrowed = loan 1

        let dead =
            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                [ borrowed, point 1 ]
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(DeadLoanUse(borrowed, point 2), dead.Errors)

        let first = BackingId.create 1
        let second = BackingId.create 2
        let region = RegionId.create 1
        let generation = GenerationId.create 1

        let solveMultiBacking placeBackings =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = first
                    Region = RegionId.create 2
                    Generation = generation }
                  { Backing = second
                    Region = region
                    Generation = generation } ]
                placeBackings
                [ { Region = region
                    Generation = generation
                    Point = point 1 } ]
            |> Relations.solve

        let multiBacking = solveMultiBacking [ root, first; root, second ]
        let reversedBacking = solveMultiBacking [ root, second; root, first ]
        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, second), multiBacking.Errors)
        Assert.Equal(multiBacking, reversedBacking)

        let duplicateFacts =
            [ { Backing = first
                Region = region
                Generation = generation }
              { Backing = first
                Region = RegionId.create 2
                Generation = generation } ]

        let solveDuplicate facts =
            input [ 0 ] [] [] [] [] [] [] facts [] [] |> Relations.solve

        let forward = solveDuplicate duplicateFacts
        let reverse = solveDuplicate (List.rev duplicateFacts)
        Assert.Contains(DuplicateBacking first, forward.Errors)
        Assert.Equal(forward, reverse)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``arena reset and rewind invalidate descendant generation backing``() =
        let root = place 1 []
        let borrowed = loan 1
        let parent = RegionId.create 1
        let child = RegionId.create 2
        let generation = GenerationId.create 1
        let childGeneration = GenerationId.create 2
        let backing = BackingId.create 1
        let parentBacking = BackingId.create 2
        let mark = MarkId.create 1

        let baseInput =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = parentBacking
                    Region = parent
                    Generation = generation }
                  { Backing = backing
                    Region = child
                    Generation = childGeneration } ]
                [ root, backing ]
                []

        let reset =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                Invalidations =
                    [ { Region = parent
                        Generation = generation
                        Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, backing), reset.Errors)

        let rewind =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ parentBacking, mark ]
                Rewinds = [ { Mark = mark; Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, backing), rewind.Errors)

        let cycle =
            { baseInput with
                RegionChildren = [ child, parent; parent, child ] }
            |> Relations.solve

        Assert.Contains(CyclicRegion parent, cycle.Errors)
        Assert.Contains(CyclicRegion child, cycle.Errors)

        let forgedGeneration = GenerationId.create 99

        let stale =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ parentBacking, mark ]
                Invalidations =
                    [ { Region = parent
                        Generation = generation
                        Point = point 0 }
                      { Region = parent
                        Generation = forgedGeneration
                        Point = point 0 } ]
                Rewinds = [ { Mark = mark; Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidGeneration(parent, forgedGeneration), stale.Errors)
        Assert.Contains(InvalidMark mark, stale.Errors)

        let unrelated = RegionId.create 3
        let unrelatedBacking = BackingId.create 3

        let malformed =
            { baseInput with
                Backings =
                    { Backing = unrelatedBacking
                      Region = unrelated
                      Generation = generation }
                    :: baseInput.Backings
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ unrelatedBacking, mark ] }
            |> Relations.solve

        Assert.Contains(InvalidMark mark, malformed.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``malformed relation identities fail closed``() =
        let root = place 1 []
        let duplicate = loan 1

        let solved =
            input
                [ 0; 1 ]
                []
                [ { Loan = duplicate
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 }
                  { Loan = duplicate
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 9, point 1 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(DuplicateLoan duplicate, solved.Errors)
        Assert.Contains(UnknownLoan(loan 9), solved.Errors)

    [<Theory; InlineData("index"); InlineData("result"); Trait("Category", "HIR")>]
    member _.``S03 suffix HIR rejects forged index and result identities``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "module Main; const Passed: i32 = 42; func Tail(bytes: Span[i32], start: usize): Span[i32] { return bytes.Suffix(start); } export func Main(): i32 { return Passed; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let rewrite (value: HirExpression) =
            match value.Kind with
            | HirBinary(left, HirSpanSuffix, right) ->
                changed <- changed + 1

                if mutation = "index" then
                    { value with
                        Kind =
                            HirBinary(
                                left,
                                HirSpanSuffix,
                                { right with
                                    Kind = HirBooleanConstant false
                                    Type = builtins.Bool }
                            ) }
                else
                    { value with Type = builtins.I32 }
            | _ -> value

        let statement =
            function
            | HirReturn(local, value, origin) -> HirReturn(local, rewrite value, origin)
            | value -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements = List.map statement body.Statements }) }

        Assert.Equal(1, changed)
        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Theory; InlineData("index"); InlineData("result"); InlineData("unchecked"); Trait("Category", "MIR")>]
    member _.``S03 suffix MIR rejects forged checked identities and unchecked evaluation``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; const Passed: i32 = 42; func Tail(bytes: Span[i32], start: usize): Span[i32] { return bytes.Suffix(start); } export func Main(): i32 { return Passed; }"

        let mutable changed = 0

        let rewrite =
            function
            | MirCheckedBinary(left, MirSpanSuffix, right, resultType, success, panic) ->
                changed <- changed + 1

                match mutation with
                | "index" ->
                    MirCheckedBinary(
                        left,
                        MirSpanSuffix,
                        { right with
                            Kind = MirBooleanConstant false
                            Type = builtins.Bool },
                        resultType,
                        success,
                        panic
                    )
                | "result" -> MirCheckedBinary(left, MirSpanSuffix, right, builtins.I32, success, panic)
                | _ ->
                    MirReturn
                        { Kind = MirBinary(left, MirSpanSuffix, right)
                          Type = resultType }
            | terminator -> terminator

        let block (value: MirBlock) =
            { value with
                Terminator = Option.map rewrite value.Terminator }

        let rewriteFunction (body: MirFunction) =
            { body with
                Blocks = List.map block body.Blocks }

        let result =
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun program ->
                    { program with
                        Functions = List.map rewriteFunction program.Functions })
                ready

        Assert.Equal(1, changed)
        Assert.True(Result.isError result)

    [<Theory;
      InlineData("Prefix", "self", false);
      InlineData("Suffix", "self", false);
      InlineData("Prefix", "self-alias", false);
      InlineData("Suffix", "self-alias", false);
      InlineData("Prefix", "foreign", false);
      InlineData("Suffix", "foreign", false);
      InlineData("Prefix", "local-empty", true);
      InlineData("Suffix", "local-empty", true);
      InlineData("Prefix", "foreign-snapshot", false);
      InlineData("Suffix", "foreign-snapshot", false);
      InlineData("Prefix", "mixed-branch", false);
      InlineData("Suffix", "mixed-branch", false);
      Trait("Category", "BorrowCore")>]
    member _.``Span partitions preserve incoming descriptor origin at Change writeback``
        (operation: string, shape: string, escapes: bool)
        =
        let body =
            match shape with
            | "self" -> $"receiver = receiver.{operation}(Partition);"
            | "self-alias" -> $"let own = receiver.{operation}(Partition); receiver = own;"
            | "foreign" -> $"receiver = foreign.{operation}(Partition);"
            | "local-empty" ->
                let boundary =
                    if operation = "Prefix" then
                        "EmptyLength"
                    else
                        "OriginalLength"

                $"let local: [u8; OriginalLength] = [LocalByte; OriginalLength]; receiver = local.AsSpan().{operation}({boundary});"
            | "foreign-snapshot" ->
                $"let original = receiver; var selected = foreign; let snapshot = selected.{operation}(Partition); selected = original; receiver = original; receiver = snapshot;"
            | "mixed-branch" ->
                $"var selected = receiver.{operation}(Partition); if chooseForeign {{ selected = foreign.{operation}(Partition); }} receiver = selected;"
            | _ -> invalidArg (nameof shape) shape

        let source =
            $"""module Main;
const OriginalLength: usize = 2;
const EmptyLength: usize = 0;
const Partition: usize = 1;
const ExpectedLength: usize = 1;
const OriginalByte: u8 = 7;
const ForeignByte: u8 = 255;
const LocalByte: u8 = 19;
const Passed: i32 = 42;
const Failed: i32 = 0;
func Narrow(change receiver: Span[u8], foreign: Span[u8], chooseForeign: bool): usize {{
    {body}
    return receiver.Count();
}}
export func Main(): i32 {{
    let original: [u8; OriginalLength] = [OriginalByte; OriginalLength];
    let other: [u8; OriginalLength] = [ForeignByte; OriginalLength];
    var receiver = original.AsSpan();
    let count = Narrow(change receiver, other.AsSpan(), true);
    if count == ExpectedLength and receiver.Count() == ExpectedLength {{ return Passed; }}
    return Failed;
}}
"""

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        // CARRIED-LOAN-CONTAINERS-001: a partition of the Look input `foreign` written
        // back into the Change receiver is Narrow's retention (the caller keeps `other`
        // borrowed); a partition of body-local storage still escapes.
        if escapes then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "partition writeback erased foreign or local backing origin"
        else
            result |> Helpers.get

    [<Theory; InlineData("direct"); InlineData("Prefix"); InlineData("Suffix"); Trait("Category", "BorrowCore")>]
    member _.``Writer failure payload cannot retain call only offered bytes``(shape: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))
                .Replace("module Std.IO;", "module Main;")

        let saved =
            if shape = "direct" then
                "bytes"
            else
                $"bytes.{shape}(FailurePartition)"

        let source =
            io
            + $"""
const PayloadLength: usize = 2;
const PayloadByte: u8 = 255;
const FailurePartition: usize = 1;
const InitialCalls: usize = 0;
const CallStride: usize = 1;
const Passed: i32 = 42;
const Failed: i32 = 0;
view struct Fault {{ Saved: Span[u8]; }}
struct Sink {{ Calls: usize; }}
conform Sink to Writer {{
    type Error = Fault;
    func Write(change self, bytes: Span[u8]): usize fails Fault {{
        self.Calls = self.Calls + CallStride;
        fail Fault {{ Saved: {saved} }};
    }}
}}
func Observe(fault: Fault): i32 {{
    if fault.Saved.Count() == FailurePartition {{ return Passed; }}
    return Failed;
}}
func Recover(error: WriteAllError[Fault]): i32 {{
    return match error {{ .Writer(fault) => Observe(fault), .NoProgress => Failed, }};
}}
func Run(change sink: Sink, bytes: Span[u8]): i32 fails WriteAllError[Fault] {{
    WriteAll(change sink, bytes);
    return Failed;
}}
export func Main(): i32 {{
    let bytes: [u8; PayloadLength] = [PayloadByte; PayloadLength];
    var sink = Sink {{ Calls: InitialCalls }};
    return Run(change sink, bytes.AsSpan()) catch {{ error => Recover(error), }};
}}
"""

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match result with
        | Error problem -> Assert.Contains("MIR061", problem)
        | Ok _ -> failwith "Writer error envelope retained call-only offered backing"

    // Boundary-loan catalogs are derived once per body (WARM-BUILD-001). Verifying each
    // function over one shared set of catalogs, forward and then in reverse, must give exactly
    // what freshly built catalogs give, on a body with generics, fixed arrays and a borrowing
    // view: the shared value carries no state from one function to the next.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``shared boundary-loan catalogs verify every function as freshly built catalogs do``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; view struct Window { Value: i32; } struct Cell { Value: i32; Weights: [i32; 2]; } func Peek(source: Cell): Window [borrows(result, source)] { return Window { Value: source.Value }; } func Echo[T](value: T): T requires T: Copy { return value; } func Sum(values: [i32; 3]): i32 { return values[0] + values[1] + values[2]; } export func Main(): i32 { let cell = Cell { Value: 30, Weights: [4, 5] }; let window = Peek(cell); let weights = Echo(cell.Weights); return window.Value + weights[0] + Echo(3) + Sum([0, 1, 0]) - 1; }"

        let body =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.NotEmpty body.FixedArrays
        // Peek, Sum and Main plus Echo's two concrete applications (i32 and [i32; 2]).
        Assert.True(
            body.Functions.Length >= 5,
            $"expected the generic applications as functions, got {body.Functions.Length}"
        )

        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let functions = body.Functions

        let program () =
            BorrowModel.boundaryLoanProgram
                builtins
                (body.TypeConstructors
                 |> List.map (fun constructor -> constructor.TypeId, constructor)
                 |> Map.ofList)
                (body.TypeApplications
                 |> List.map (fun application -> application.TypeId, application)
                 |> Map.ofList)
                typeDefinitions
                fixedArrays
                (MirFacts.createCrossingFacts builtins typeDefinitions fixedArrays)
                (functions |> List.map (fun value -> value.FunctionId, value) |> Map.ofList)
                (MirFacts.closureCaptureParameters ignore body functions)
                (body.ImportedFunctions
                 |> List.map (fun imported -> imported.FunctionId, imported)
                 |> Map.ofList)
                (body.Interfaces
                 |> List.collect (fun interface' ->
                     interface'.Methods
                     |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
                 |> Map.ofList)
                body.Conformances
                Map.empty
                (Set.ofList body.SourceLocals)
                (Set.ofList body.SourcePatternLocals)
                body.FunctionApplications
                (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                (MirFacts.genericParameterTypes body)
                (MirFacts.copyBoundTypes body)
                Map.empty

        let shared = program ()

        Assert.Equal<Set<TypeId>>(
            MirFacts.borrowReachableTypes false ignore builtins typeDefinitions fixedArrays,
            shared.ViewTypes
        )

        Assert.Equal<Set<TypeId>>(
            MirFacts.borrowReachableTypes true ignore builtins typeDefinitions fixedArrays,
            shared.BorrowTypes
        )

        Assert.True(
            shared.ViewTypes
            |> Set.exists (fun typeId -> typeDefinitions.ContainsKey typeId)
        )

        for function' in functions @ List.rev functions do
            // The mutable locals exactly as MirBorrow.boundaryConflicts derives them.
            let mutableLocals =
                (function'.Parameters
                 |> List.choose (fun parameter ->
                     if parameter.Mode = Change then
                         Some parameter.LocalId
                     else
                         None))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, true, _) -> Some local
                           | _ -> None)))
                |> Set.ofList

            let expected =
                MirBorrow.verifyBoundaryLoans (program ()) body.CanonicalDisjointFunctionId mutableLocals function'

            let actual =
                MirBorrow.verifyBoundaryLoans shared body.CanonicalDisjointFunctionId mutableLocals function'

            Assert.Equal(expected, actual)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a Weak scalar claim carries backing without entering StorageReclaim types``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let verified =
            Helpers.parse
                "module Main; func MoveWeak(take value: Weak[i32]): Weak[i32] { return take value; } func DowngradeClaim(owner: Shared[i32]): Weak[i32] { return owner.Downgrade(); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result = Helpers.admittedRelations builtins verified "MoveWeak"

        Assert.Contains(
            BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]),
            RelationDescriptor.relations result
        )

        let downgraded = Helpers.admittedRelations builtins verified "DowngradeClaim"

        Assert.Contains(
            BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]),
            RelationDescriptor.relations downgraded
        )

        let body =
            verified
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let allocationBacked =
            MirFacts.allocationBackedTypes ignore typeDefinitions fixedArrays

        let reclaimReachable =
            MirFacts.storageReachableTypes typeDefinitions fixedArrays body.Types

        let weakTypes =
            typeDefinitions
            |> Map.toSeq
            |> Seq.choose (fun (typeId, definition) ->
                match definition.Kind with
                | MirWeak _ -> Some typeId
                | _ -> None)
            |> Set.ofSeq

        Assert.NotEmpty weakTypes

        for weakType in weakTypes do
            Assert.Contains(weakType, allocationBacked)
            Assert.DoesNotContain(weakType, reclaimReachable)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation origins retain independent backing and reject incompatible access``() =
        let result = { Root = ResultRoot; Path = [] }
        let payload = { Root = ParameterRoot 0; Path = [] }
        let storage = { Root = ParameterRoot 1; Path = [] }

        let accessWithBacking =
            InferredBorrowOrigin.relationsOf true result [ payload, AccessOrigin Look; storage, BackingOrigin ]

        Assert.Equal<BoundaryRelation list option>(
            Some [ SharedBorrow(result, [ payload ]); BackedBy(result, [ payload; storage ]) ],
            accessWithBacking
        )

        let transferWithBacking =
            InferredBorrowOrigin.relationsOf false result [ payload, TransferOrigin; storage, BackingOrigin ]

        Assert.Equal<BoundaryRelation list option>(Some [ BackedBy(result, [ payload; storage ]) ], transferWithBacking)

        let mixedAccess =
            InferredBorrowOrigin.relationsOf false result [ payload, AccessOrigin Look; storage, AccessOrigin Change ]

        Assert.Equal<BoundaryRelation list option>(None, mixedAccess)

        let exclusiveChange =
            InferredBorrowOrigin.relationsOf false result [ payload, AccessOrigin Change ]

        Assert.Equal<BoundaryRelation list option>(Some [ ExclusiveBorrow(result, [ payload ]) ], exclusiveChange)

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("", "List[i32]", "take values", "")>]
    [<InlineData("@move_only struct Holder { Value: List[i32]; }", "Holder", "Holder { Value: take values }", "Value")>]
    [<InlineData("@move_only opaque Holder: List[i32] {}", "Holder", "Holder { Value: take values }", "")>]
    [<InlineData("@move_only struct Holder { Value: List[i32]; } func Wrap(take value: List[i32]): Holder { return Holder { Value: take value }; }",
                 "Holder",
                 "Wrap(take values)",
                 "Value")>]
    [<InlineData("struct Token { Code: i32; } func Plain(): Token { return Token { Code: 7 }; } @move_only struct Holder { Token: Token; Scalar: i32; Value: List[i32]; }",
                 "Shared[Holder]",
                 "Shared[Holder].Create(Holder { Token: Plain(), Scalar: scalar, Value: take values })",
                 "")>]
    member _.``changed owner result wrappers preserve only destination backing``
        (declaration, resultType, returned, path)
        =
        let bound =
            Helpers.bind
                $"module Main; {declaration} func Append(change values: List[i32], scalar: i32) {{ values.AddReserved(scalar); }} func Make(in storage: Allocator, scalar: i32): {resultType} fails AllocError {{ var values = List[i32].Create(1); Append(change values, scalar); return {returned}; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Make"
            |> RelationDescriptor.relations

        let target =
            { Root = ResultRoot
              Path = if path = "" then [] else [ path ] }

        let backing = BackedBy(target, [ { Root = ParameterRoot 0; Path = [] } ])
        Assert.Equal<BoundaryRelation list>([ backing ], actual)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``retained aggregate claim preserves allocator and excludes copied scalar``() =
        let bound =
            Helpers.bind
                "module Main; struct Token { Code: i32; } func Plain(): Token { return Token { Code: 7 }; } @move_only struct Holder { Token: Token; Scalar: i32; Value: List[i32]; } func Make(in storage: Allocator, scalar: i32): Shared[Holder] fails AllocError { let values = List[i32].Create(1); use shared = Shared[Holder].Create(Holder { Token: Plain(), Scalar: scalar, Value: take values }); use retained = shared.Retain(); return take retained; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let actual =
            Helpers.admittedRelations builtins verified "Make"
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            actual
        )

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData(true); InlineData(false)>]
    member _.``changed local flow cycles and unknown sources stay unresolved``(cycle: bool) =
        let bound =
            Helpers.bind
                "module Main; func Probe(input: Span[i32]): Span[i32] { var value = input; return value; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let functionId =
            (Hir.value verified).Bodies
            |> List.find (fun body -> body.Name = "Probe")
            |> _.FunctionId

        let body = MirLowering.lower builtins verified

        let function' =
            body.Functions |> List.find (fun body -> body.FunctionId = functionId)

        let local, stored =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(local, value) -> Some(local, value)
                | _ -> None)

        let loaded =
            { stored with
                Kind = MirLoadLocal local }

        let source =
            { loaded with
                Kind = MirLoadLocal(if cycle then local else LocalId.create 1000000) }

        let function' =
            { function' with
                Blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions =
                                block.Instructions
                                |> List.collect (function
                                    | MirStoreLocal(target, _) when target = local ->
                                        [ MirStoreLocal(local, source)
                                          MirEvaluate
                                              { loaded with
                                                  Kind = MirPass(0, Change, false, None, loaded) } ]
                                    | instruction -> [ instruction ]) }) }

        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let arrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let actual =
            MirRelationInference.infer builtins definitions arrays (fun _ -> None) false function'

        Assert.Equal<BoundaryRelation list option>(None, actual)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``initialized OwnedArray keeps destination backing beside initializer payload``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let verified source =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let scalar =
            verified
                "module Main; func Allocate(in storage: Allocator): OwnedArray[i32] fails AllocError { return OwnedArray[i32].Create(1, |index| 42); } export func Main(): i32 { return 42; }"

        let scalarMir = MirLowering.lower builtins scalar

        let scalarFunctionId =
            (Hir.value scalar).Bodies
            |> List.find (fun body -> body.Name = "Allocate")
            |> _.FunctionId

        let allocation =
            scalarMir.Functions
            |> List.find (fun body -> body.FunctionId = scalarFunctionId)

        let allocationBlocks =
            allocation.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let materializationDiagnostics = ResizeArray<Diagnostic>()

        let materializedTypes, _, _ =
            MirMaterialization.materializeApplicationsWithWork
                ignore
                builtins
                materializationDiagnostics
                false
                scalarMir

        let allocationDefinitions =
            (scalarMir.Types @ materializedTypes)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let calls: BorrowModel.BorrowCallFacts =
            { Functions = Map.empty
              Imports = Map.empty
              InterfaceMethods = Map.empty
              Definitions = allocationDefinitions
              CallableRelations = fun _ -> RelationDescriptor.independent }

        let boundary: BorrowModel.BorrowBoundaryFacts =
            { Calls = calls
              Constructors = Map.empty
              TypeApplications = Map.empty
              FixedArrays = Map.empty
              Conformances = [] }

        let affine: BorrowModel.AffineScope =
            { Initializers = Map.empty
              Ineligible = Set.empty
              Stores = Map.empty }

        let origins: BorrowModel.BorrowOriginFacts =
            { Boundary = boundary
              Blocks = allocationBlocks
              Initializers = Map.empty
              Affine = affine
              Snapshots = Map.empty
              ArgumentTemporaries = Map.empty }

        let initializedCreation =
            allocation.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirBoxCreate(_, ownerType, arguments, _, _, Some _))
                | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, Some _)) ->
                    let result: MirValue =
                        { Kind = MirInvokeSuccess block.Id
                          Type = ownerType }

                    Some(BorrowCalls.initializerStorageBacking origins result, ownerType, arguments)
                | _ -> None)
            |> List.tryHead
            |> Option.defaultWith (fun () -> failwith "Allocate has no initialized owner terminator")

        match initializedCreation with
        | Some(signature, resultType, relations, descriptorArguments, isForeign), ownerType, arguments ->
            Assert.Equal(4, arguments.Length)
            Assert.Equal(4, signature.ParameterModes.Length)
            Assert.Equal(ownerType, resultType)
            Assert.Equal<MirValue list>(arguments, descriptorArguments)
            Assert.False(isForeign)

            Assert.Contains(
                BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 1; Path = [] } ]),
                RelationDescriptor.relations relations
            )
        | None, _, _ -> failwith "initialized owner backing descriptor is missing"

        let scalarRelations = Helpers.admittedRelations builtins scalar "Allocate"
        let result = { Root = ResultRoot; Path = [] }
        let storage = { Root = ParameterRoot 0; Path = [] }

        Assert.Contains(BackedBy(result, [ storage ]), RelationDescriptor.relations scalarRelations)

        let payload =
            verified
                "module Main; func Make(bytes: Span[u8], in storage: Allocator): OwnedArray[Span[u8]] fails AllocError { return OwnedArray[Span[u8]].Create(1, |index| bytes); } export func Main(): i32 { return 42; }"

        let payloadRelations =
            Helpers.admittedRelations builtins payload "Make"
            |> RelationDescriptor.relations

        Assert.Contains(
            BackedBy(result, [ { Root = ParameterRoot 0; Path = [] }; { Root = ParameterRoot 1; Path = [] } ]),
            payloadRelations
        )

        Assert.Contains(
            payloadRelations,
            function
            | BackedBy(({ Root = ResultRoot } as target), sources)
            | SharedBorrow(({ Root = ResultRoot } as target), sources)
            | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) ->
                target = result && List.contains { Root = ParameterRoot 0; Path = [] } sources
            | _ -> false
        )

    // MIR flow facts compute reachability and dominators over dense bitsets. They must equal
    // the Map-of-Sets fixed point they replaced, on control-flow graphs with self loops,
    // unreachable predecessors, unreachable cycles and edges to missing blocks.
    [<Fact; Trait("Category", "MIR")>]
    member _.``flow facts equal the reference dominator fixed point on hostile control flow``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let template =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value
            |> _.Functions
            |> List.head

        let condition =
            { Kind = MirBooleanConstant true
              Type = builtins.Bool }

        // The replaced algorithm, kept here as the oracle.
        let reference (predecessors: Map<BlockId, Set<BlockId>>) entryBlock (blockIds: Set<BlockId>) =
            let mutable reachableBlocks = Set.singleton entryBlock
            let mutable reachabilityChanged = true

            while reachabilityChanged do
                let next =
                    blockIds
                    |> Seq.fold
                        (fun reachable block ->
                            let incoming = Map.tryFind block predecessors |> Option.defaultValue Set.empty

                            if not (Set.intersect incoming reachableBlocks |> Set.isEmpty) then
                                Set.add block reachable
                            else
                                reachable)
                        reachableBlocks

                reachabilityChanged <- next <> reachableBlocks
                reachableBlocks <- next

            let mutable dominators =
                blockIds
                |> Seq.map (fun block ->
                    block,
                    if block = entryBlock then Set.singleton entryBlock
                    elif reachableBlocks.Contains block then reachableBlocks
                    else Set.empty)
                |> Map.ofSeq

            let mutable dominatorsChanged = true

            while dominatorsChanged do
                let next =
                    blockIds
                    |> Seq.map (fun block ->
                        if block = entryBlock then
                            block, Set.singleton entryBlock
                        elif not (reachableBlocks.Contains block) then
                            block, Set.empty
                        else
                            let incoming = Map.tryFind block predecessors |> Option.defaultValue Set.empty

                            let shared =
                                match incoming |> Set.toList with
                                | [] -> Set.empty
                                | first :: rest ->
                                    rest
                                    |> List.fold
                                        (fun shared predecessor -> Set.intersect shared dominators[predecessor])
                                        dominators[first]

                            block, Set.add block shared)
                    |> Map.ofSeq

                dominatorsChanged <- next <> dominators
                dominators <- next

            reachableBlocks, dominators

        let random = Random 20260926
        let mutable graphs = 0

        for size in [ 1; 2; 3; 5; 8; 13; 21; 34; 70; 130 ] do
            for _ in 1..12 do
                // Block ids are shuffled so Set order differs from list order; the entry is
                // the first listed block, as in real functions.
                let ids =
                    [ 0 .. size - 1 ]
                    |> List.sortBy (fun _ -> random.Next())
                    |> List.map (fun value -> BlockId.create (value * 7 + 3))

                let target () =
                    // One edge in twenty names a block that does not exist.
                    if random.Next 20 = 0 then
                        BlockId.create (100000 + random.Next 5)
                    else
                        ids[random.Next size]

                let blocks =
                    ids
                    |> List.map (fun id ->
                        let terminator =
                            match random.Next 4 with
                            | 0 -> None
                            | 1 -> Some(MirGoto(target ()))
                            | _ -> Some(MirBranch(condition, target (), target ()))

                        { Id = id
                          Instructions = []
                          Terminator = terminator })

                let facts = MirFlowVerification.functionFacts { template with Blocks = blocks }

                let expectedReachable, expectedDominators =
                    reference facts.Predecessors facts.EntryBlock facts.BlockIds

                Assert.Equal(ids.Head, facts.EntryBlock)
                Assert.Equal<Set<BlockId>>(Set.ofList ids, facts.BlockIds)
                Assert.Equal<Set<BlockId>>(expectedReachable, facts.ReachableBlocks)
                Assert.Equal<Map<BlockId, Set<BlockId>>>(expectedDominators, facts.Dominators)
                graphs <- graphs + 1

        Assert.Equal(120, graphs)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation presentation source lists normalize order duplicates and one element``() =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            Helpers.parse
                "module Main; interface Lens { func Ordered(self, other: Self): Self [relation result = .SharedFrom(self, other)]; func Reordered(self, other: Self): Self [relation result = .SharedFrom(other, self, other)]; func Single(change self, change other: Self): Self [relation result = .ExclusiveFrom(self)]; func Either(change self, change other: Self): Self [relation result = .ExclusiveFrom(other, self)]; func SharedChange(self, other: Self): Self [relation result = .SharedUntilChange(self, other)]; func ExclusiveChange(change self, change other: Self): Self [relation result = .ExclusiveUntilChange(self, other)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let relations name =
            interface'.Methods |> List.find (_.Name >> (=) name) |> _.Relations

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }
        let other = { Root = ParameterRoot 0; Path = [] }
        let both = [ receiver; other ]

        let exact values =
            RelationDescriptor.create values |> Helpers.get

        Assert.Equal(relations "Ordered", relations "Reordered")
        Assert.Equal(exact [ SharedBorrow(result, both); BackedBy(result, both) ], relations "Ordered")

        Assert.Equal(
            exact [ ExclusiveBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ],
            relations "Single"
        )

        Assert.Equal(exact [ ExclusiveBorrow(result, both); BackedBy(result, both) ], relations "Either")

        Assert.Equal(
            exact
                [ SharedBorrow(result, both)
                  BackedBy(result, both)
                  InvalidatedBy(result, NextChange receiver)
                  InvalidatedBy(result, NextChange other) ],
            relations "SharedChange"
        )

        Assert.Equal(
            exact
                [ ExclusiveBorrow(result, both)
                  BackedBy(result, both)
                  InvalidatedBy(result, NextChange receiver)
                  InvalidatedBy(result, NextChange other) ],
            relations "ExclusiveChange"
        )

        // A one-element list keeps the single-source row, so existing .bki identities hold.
        Assert.Equal("exclusive|o|r", ProjectionCodec.relationAtom (ExclusiveBorrow(result, [ receiver ])))

        Assert.Equal(
            "exclusive|o|r,p0",
            ProjectionCodec.relationAtom (
                exact [ ExclusiveBorrow(result, [ other; receiver; other ]) ]
                |> RelationDescriptor.relations
                |> List.exactlyOne
            )
        )

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; interface Bad { func Read(change self, other: Self): Self [relation result = .ExclusiveFrom(self, other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self, take other: Self): Self [relation result = .SharedFrom(self, other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self, other: Self): Self [relation result = .RetainedBy(self, other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(change self, change other: Self): Self [relation result = .ExclusiveFrom(self), relation result = .ExclusiveFrom(other)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self, other: Self): Self [relation result = .SharedFrom(self, missing)]; } export func Main(): i32 { return 42; }")>]
    member _.``relation source lists reject lending authority gaps owner lists and split exclusive facts``
        (source: string)
        =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.isError
        |> Assert.True

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``source list refinement admits fewer sources and weaker authority only``() =
        let result = { Root = ResultRoot; Path = [] }
        let left = { Root = ParameterRoot 0; Path = [] }
        let right = { Root = ParameterRoot 1; Path = [] }

        let exact values =
            RelationDescriptor.create values |> Helpers.get

        let shared sources =
            exact [ SharedBorrow(result, sources); BackedBy(result, sources) ]

        let exclusive sources =
            exact [ ExclusiveBorrow(result, sources); BackedBy(result, sources) ]

        let untilChange borrow sources =
            exact (
                [ borrow sources; BackedBy(result, sources) ]
                @ (sources |> List.map (fun source -> InvalidatedBy(result, NextChange source)))
            )

        let sharedUntil = untilChange (fun sources -> SharedBorrow(result, sources))

        // The first descriptor is the required contract; the second is supplied.
        Assert.True(RelationDescriptor.refines lookSignature noView (exclusive [ left; right ]) (exclusive [ left ]))
        Assert.False(RelationDescriptor.refines lookSignature noView (exclusive [ left ]) (exclusive [ left; right ]))
        Assert.True(RelationDescriptor.refines lookSignature noView (shared [ left; right ]) (shared [ right ]))
        Assert.False(RelationDescriptor.refines lookSignature noView (shared [ right ]) (shared [ left; right ]))
        Assert.True(RelationDescriptor.refines lookSignature noView (exclusive [ left; right ]) (shared [ left ]))
        Assert.False(RelationDescriptor.refines lookSignature noView (shared [ left ]) (exclusive [ left; right ]))

        Assert.True(
            RelationDescriptor.refines lookSignature noView (sharedUntil [ left; right ]) (sharedUntil [ left ])
        )

        Assert.False(
            RelationDescriptor.refines lookSignature noView (sharedUntil [ left ]) (sharedUntil [ left; right ])
        )
        // A supplied borrow of a listed source keeps that source's invalidation, so
        // stable and lending contracts stay distinct.
        Assert.False(RelationDescriptor.refines lookSignature noView (sharedUntil [ left; right ]) (shared [ left ]))

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                RelationDescriptor.sharedLend
                RelationDescriptor.stableShared
        )

        // Separate exclusive atoms over one place are conjunctive and conflict.
        match RelationDescriptor.create [ ExclusiveBorrow(result, [ left ]); ExclusiveBorrow(result, [ right ]) ] with
        | Error errors -> Assert.Contains(ConflictingBoundaryBorrow result, errors)
        | Ok _ -> failwith "split exclusive facts must not read as alternatives"

        match RelationDescriptor.create [ ExclusiveBorrow(result, []) ] with
        | Error errors -> Assert.Contains(EmptyBoundarySources result, errors)
        | Ok _ -> failwith "an empty exclusive source list is not a borrow"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrowed paths walk each type once and keep recursive cuts per path``() =
        // A diamond: "D{n}" holds two "D{n-1}" fields over a field-less leaf, so it has
        // 2^n field paths but n + 1 types.
        let shapeCalls = ref 0

        let diamond (name: string) =
            shapeCalls.Value <- shapeCalls.Value + 1

            match name with
            | "D0" -> NoBorrow
            | _ ->
                let child = $"D{int (name.Substring 1) - 1}"
                BorrowPaths [ [ "left" ], child; [ "right" ], child ]

        // Depth 20 keeps a per-path walk a fast failure (2^21 shape calls), not a hang.
        Assert.Equal<((string list * bool) list) option>(Some [], BodylessReading.borrowedPaths diamond "D20")
        Assert.Equal(21, shapeCalls.Value)

        // The same diamond with a writable leaf keeps every path, in field order.
        let viewDiamond (name: string) =
            match name with
            | "D0" -> WritableBorrow
            | _ ->
                let child = $"D{int (name.Substring 1) - 1}"
                BorrowPaths [ [ "left" ], child; [ "right" ], child ]

        Assert.Equal<((string list * bool) list) option>(
            Some
                [ [ "left"; "left" ], true
                  [ "left"; "right" ], true
                  [ "right"; "left" ], true
                  [ "right"; "right" ], true ],
            BodylessReading.borrowedPaths viewDiamond "D2"
        )

        // Mutually recursive "A" and "B" are cut where each re-enters the walk's stack,
        // so the paths under "x" and "y" differ although both reach both types; a type
        // with an unknown borrow is unknown wherever it is reached.
        let mutual name =
            match name with
            | "Root" -> BorrowPaths [ [ "x" ], "A"; [ "y" ], "B" ]
            | "A" -> BorrowPaths [ [ "b" ], "B"; [ "v" ], "Span" ]
            | "B" -> BorrowPaths [ [ "a" ], "A"; [ "w" ], "MutableSpan" ]
            | "Span" -> ReadOnlyBorrow
            | "MutableSpan" -> WritableBorrow
            | "Unknown" -> BorrowPaths [ [ "first" ], "Span"; [ "item" ], "T" ]
            | "Twice" -> BorrowPaths [ [ "one" ], "Unknown"; [ "two" ], "Unknown" ]
            | "T" -> UnknownBorrow
            | _ -> NoBorrow

        Assert.Equal<((string list * bool) list) option>(
            Some
                [ [ "x"; "b"; "w" ], true
                  [ "x"; "v" ], false
                  [ "y"; "a"; "v" ], false
                  [ "y"; "w" ], true ],
            BodylessReading.borrowedPaths mutual "Root"
        )

        Assert.Equal<((string list * bool) list) option>(None, BodylessReading.borrowedPaths mutual "Twice")

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bodyless default reading follows EL1 per borrowed result path``() =
        let result path = { Root = ResultRoot; Path = path }
        let a = { Root = ParameterRoot 0; Path = [] }
        let b = { Root = ParameterRoot 1; Path = [] }
        let environment = { Root = EnvironmentRoot; Path = [] }

        // "Pair" is { w: MutableSpan[u8], r: Span[u8] }; "Nested" holds a Pair and a Span.
        let shape name =
            match name with
            | "Span" -> ReadOnlyBorrow
            | "MutableSpan" -> WritableBorrow
            | "T" -> UnknownBorrow
            | "Pair" -> BorrowPaths [ [ "w" ], "MutableSpan"; [ "r" ], "Span"; [ "count" ], "usize" ]
            | "Nested" -> BorrowPaths [ [ "pair" ], "Pair"; [ "tail" ], "Span" ]
            | "Loop" -> BorrowPaths [ [ "next" ], "Loop"; [ "view" ], "Span" ]
            | "Holder" -> BorrowPaths [ [ "item" ], "T"; [ "view" ], "Span" ]
            | _ -> NoBorrow

        let source place authority =
            { Place = place; Authority = authority }

        let read sources stated typeName =
            BodylessReading.read shape (Some sources) stated typeName

        let adds relations = ReadingAdds relations

        // Rule 1: one sound source is implied.
        Assert.Equal(
            adds [ SharedBorrow(result [], [ a ]); BackedBy(result [], [ a ]) ],
            read [ source a SharedSource ] [] "Span"
        )

        Assert.Equal(
            adds [ ExclusiveBorrow(result [], [ a ]); BackedBy(result [], [ a ]) ],
            read [ source a ExclusiveSource; source b SharedSource ] [] "MutableSpan"
        )

        // Rule 2 (EL1a): a read-only path with a mixed Change and Look pair is shared from both.
        Assert.Equal(
            adds [ SharedBorrow(result [], [ a; b ]); BackedBy(result [], [ a; b ]) ],
            read [ source a ExclusiveSource; source b SharedSource ] [] "Span"
        )

        // Composite: w is exclusive from a, r is shared from a or b.
        Assert.Equal(
            adds
                [ ExclusiveBorrow(result [ "w" ], [ a ])
                  BackedBy(result [ "w" ], [ a ])
                  SharedBorrow(result [ "r" ], [ a; b ])
                  BackedBy(result [ "r" ], [ a; b ]) ],
            read [ source a ExclusiveSource; source b SharedSource ] [] "Pair"
        )

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "pair"; "w" ], true; [ "pair"; "r" ], false; [ "tail" ], false ],
            BodylessReading.borrowedPaths shape "Nested"
        )

        Assert.Equal<((string list * bool) list) option>(
            Some [ [ "view" ], false ],
            BodylessReading.borrowedPaths shape "Loop"
        )

        // A generic parameter's borrows are not known before substitution.
        Assert.Equal(ReadingUndetermined, read [ source a SharedSource ] [] "Holder")
        Assert.Equal(ReadingUndetermined, BodylessReading.read shape None [] "Span")
        Assert.Equal(adds [], read [ source a SharedSource ] [] "usize")

        // Rule 3: a writable path with two exclusive-capable sources needs an annotation,
        // including a Change invocation's environment and a Look write token.
        let ambiguous = AmbiguousExclusiveSources(result [], [ environment; a ])

        Assert.Equal(
            ReadingMissing([ ambiguous ], []),
            read [ source environment ExclusiveSource; source a ExclusiveSource ] [] "MutableSpan"
        )

        Assert.Equal(
            ReadingMissing(
                [ AmbiguousExclusiveSources(result [ "w" ], [ a; b ]) ],
                [ SharedBorrow(result [ "r" ], [ a; b ]); BackedBy(result [ "r" ], [ a; b ]) ]
            ),
            read [ source a ExclusiveSource; source b WriteTokenSource ] [] "Pair"
        )

        // A lone Look token backs a writable path exclusively (OD2b referent authority).
        Assert.Equal(
            adds [ ExclusiveBorrow(result [], [ b ]); BackedBy(result [], [ b ]) ],
            read [ source b WriteTokenSource; source a SharedSource ] [] "MutableSpan"
        )

        // No exclusive-capable source: a Look, non-token source never backs a writable path.
        Assert.Equal(
            ReadingMissing([ NoBackingSource(result [], true) ], []),
            read [ source a SharedSource ] [] "MutableSpan"
        )

        Assert.Equal(ReadingMissing([ NoBackingSource(result [], false) ], []), read [] [] "Span")

        // Stated facts keep their paths; only undescribed paths are read.
        Assert.Equal(
            adds [ SharedBorrow(result [ "r" ], [ a; b ]); BackedBy(result [ "r" ], [ a; b ]) ],
            read
                [ source a ExclusiveSource; source b ExclusiveSource ]
                [ ExclusiveBorrow(result [ "w" ], [ b ]) ]
                "Pair"
        )

        // A caller that must apply a contract without a reading loans conservatively.
        Assert.Equal<BoundaryRelation list>(
            [ ExclusiveBorrow(result [], [ environment; a ])
              BackedBy(result [], [ environment; a ]) ],
            BodylessReading.conservative [ source environment ExclusiveSource; source a ExclusiveSource ] ambiguous
        )

        let place (value: BoundaryPlace) =
            match value.Root with
            | ParameterRoot 0 -> "left"
            | ParameterRoot 1 -> "right"
            | _ -> "result"

        Assert.Equal<string list>(
            [ "[relation result = .ExclusiveFrom(left)]"
              "[relation result = .ExclusiveFrom(right)]"
              "[relation result = .ExclusiveFrom(left, right)]" ],
            BodylessReading.hints place (AmbiguousExclusiveSources(result [], [ a; b ]))
        )

    // BA1: a Take input is a transfer source. It is read only as backing, lends
    // nothing, adds no exclusive authority, keeps rule 3 among several exclusive-capable
    // sources, and is interpreted once (BoundarySignature, RelationDescriptor.transfers
    // and lending), which every consumer calls.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a Take input is a transfer source read only as backing``() =
        let result path = { Root = ResultRoot; Path = path }
        let a = { Root = ParameterRoot 0; Path = [] }
        let b = { Root = ParameterRoot 1; Path = [] }
        let environment = { Root = EnvironmentRoot; Path = [] }

        let shape name =
            match name with
            | "Span" -> ReadOnlyBorrow
            | "MutableSpan" -> WritableBorrow
            | "Pair" -> BorrowPaths [ [ "w" ], "MutableSpan"; [ "r" ], "Span" ]
            | _ -> NoBorrow

        let source place authority =
            { Place = place; Authority = authority }

        let read sources typeName =
            BodylessReading.read shape (Some sources) [] typeName

        // A lone transfer backs a writable path without an exclusive borrow of itself.
        Assert.Equal(
            ReadingAdds [ BackedBy(result [], [ a ]) ],
            read [ source a (TransferSource true); source b SharedSource ] "MutableSpan"
        )

        // A read-only path: shared from the lending sources, backed by every source.
        Assert.Equal(
            ReadingAdds [ SharedBorrow(result [], [ b ]); BackedBy(result [], [ a; b ]) ],
            read [ source a (TransferSource false); source b SharedSource ] "Span"
        )

        Assert.Equal(ReadingAdds [ BackedBy(result [], [ a ]) ], read [ source a (TransferSource false) ] "Span")

        // A transfer of a read-only value cannot back a writable path.
        Assert.Equal(
            ReadingMissing([ NoBackingSource(result [], true) ], []),
            read [ source a (TransferSource false) ] "MutableSpan"
        )

        // Several exclusive-capable sources, a transfer among them, keep rule 3; the
        // conservative reading never lends from the transfer.
        let ambiguous = AmbiguousExclusiveSources(result [ "w" ], [ a; b ])

        Assert.Equal(
            ReadingMissing([ ambiguous ], [ SharedBorrow(result [ "r" ], [ b ]); BackedBy(result [ "r" ], [ a; b ]) ]),
            read [ source a (TransferSource true); source b ExclusiveSource ] "Pair"
        )

        Assert.Equal<BoundaryRelation list>(
            [ ExclusiveBorrow(result [ "w" ], [ b ]); BackedBy(result [ "w" ], [ a; b ]) ],
            BodylessReading.conservative [ source a (TransferSource true); source b ExclusiveSource ] ambiguous
        )

        // The exact atom `backed_by(result, p)` of a transfer states the path (rule 3 met).
        Assert.Equal(
            ReadingAdds [],
            BodylessReading.read
                shape
                (Some [ source a (TransferSource true); source b ExclusiveSource ])
                [ BackedBy(result [], [ a ]) ]
                "MutableSpan"
        )

        // A body bound never turns a transfer into a borrow, and a backing-only reading
        // widens without an empty shared borrow.
        Assert.Equal<BoundaryRelation list>(
            [ BackedBy(result [], [ a ]) ],
            BodylessReading.bodyBound [ source a (TransferSource true) ] [ BackedBy(result [], [ a ]) ]
        )

        // One interpretation: the signature decides which sources transfer.
        let signature = BoundarySignature.create false None [ Take; Look ]

        let descriptor =
            RelationDescriptor.create [ BackedBy(result [], [ a; b ]) ]
            |> Result.defaultWith (failwithf "%A")

        Assert.True(BoundarySignature.isTransferSource signature a)
        Assert.False(BoundarySignature.isTransferSource signature b)

        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ result [], a ],
            RelationDescriptor.transfers signature descriptor
        )

        Assert.Equal<BoundaryRelation list>(
            [ BackedBy(result [], [ b ]) ],
            RelationDescriptor.lending signature descriptor |> RelationDescriptor.relations
        )

        // Only backing may name a transfer source; a consumed environment names none.
        let modes = [ Take; Look ]
        Assert.Empty(RelationDescriptor.validateSignature false modes [ false; false ] descriptor)

        for borrowed in [ SharedBorrow(result [], [ a ]); ExclusiveBorrow(result [], [ a ]) ] do
            let invalid =
                RelationDescriptor.create [ borrowed ] |> Result.defaultWith (failwithf "%A")

            Assert.Contains(
                BoundaryAuthorityMismatch a,
                RelationDescriptor.validateSignature false modes [ false; false ] invalid
            )

        let consumed =
            RelationDescriptor.create [ BackedBy(result [], [ environment ]) ]
            |> Result.defaultWith (failwithf "%A")

        Assert.Contains(
            BoundaryAuthorityMismatch environment,
            RelationDescriptor.validateSignatureWithEnvironment false (Some Take) [] [] consumed
        )

    // CARRIED-LOAN-CONTAINERS-001: retention is `BackedBy` with a Change input as its
    // target, read once (RelationDescriptor.retentions). It lends nothing, names whole
    // Take or Look inputs (never a Change input or a Look write token), is an upper
    // bound in refinement, and an unstated slot or callable contract reads none.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a Change input retains the inputs its contract names``() =
        let receiver = { Root = ReceiverRoot; Path = [] }

        let parameter index =
            { Root = ParameterRoot index
              Path = [] }

        let result = { Root = ResultRoot; Path = [] }

        let create relations =
            RelationDescriptor.create relations |> Result.defaultWith (failwithf "%A")
        // receiver Change; value Take; view Look; token Look (a write token); other Change
        let modes = [ Change; Take; Look; Look; Change ]
        let tokens = [ false; false; false; true; false ]
        let signature = BoundarySignature.create true None modes

        let retaining =
            create
                [ BackedBy(receiver, [ parameter 0; parameter 1 ])
                  BackedBy(result, [ parameter 0 ]) ]

        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ receiver, parameter 0; receiver, parameter 1 ],
            RelationDescriptor.retentions signature retaining
        )

        // Retention is not a result transfer and lends nothing.
        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ result, parameter 0 ],
            RelationDescriptor.transfers signature retaining
        )

        Assert.Empty(RelationDescriptor.lending signature retaining |> RelationDescriptor.relations)
        Assert.Empty(RelationDescriptor.validateSignature true modes tokens retaining)

        // Invalid: a Take target, a Change source, a write-token source, a path target.
        for invalid, culprit in
            [ BackedBy(parameter 0, [ parameter 1 ]), parameter 0
              BackedBy(receiver, [ parameter 3 ]), parameter 3
              BackedBy(receiver, [ parameter 2 ]), parameter 2
              BackedBy({ receiver with Path = [ "Items" ] }, [ parameter 0 ]), { receiver with Path = [ "Items" ] } ] do
            Assert.Contains(
                BoundaryAuthorityMismatch culprit,
                RelationDescriptor.validateSignature true modes tokens (create [ invalid ])
            )

        // A stated retention is an upper bound; retaining more does not refine it.
        let stated = create [ BackedBy(receiver, [ parameter 0 ]) ]
        let none = create []
        Assert.True(RelationDescriptor.refines lookSignature noView stated none)
        Assert.True(RelationDescriptor.refines lookSignature noView stated stated)
        Assert.False(RelationDescriptor.refines lookSignature noView none stated)

        // A transfer into the result is compared unless its input holds no view: then it
        // is allocation backing, which every contract admits (G10R).
        let transfer =
            create
                [ BackedBy(
                      { Root = ResultRoot
                        Path = [ "Message" ] },
                      [ parameter 0 ]
                  ) ]

        Assert.False(RelationDescriptor.refines signature noView none transfer)
        Assert.True(RelationDescriptor.refines signature ((=) (parameter 0)) none transfer)
        Assert.False(RelationDescriptor.refines signature ((=) (parameter 1)) none transfer)
        Assert.True(RelationDescriptor.refines signature ((=) (parameter 0)) transfer none)

        Assert.False(
            RelationDescriptor.refines
                lookSignature
                noView
                stated
                (create [ BackedBy(receiver, [ parameter 0; parameter 1 ]) ])
        )

        // An unstated contract reads no retention, so a retaining supply does not meet it.
        Assert.False(RelationDescriptor.satisfies lookSignature noView RelationDescriptor.unspecified stated)
        Assert.True(RelationDescriptor.satisfies lookSignature noView RelationDescriptor.unspecified none)

        // An unverifiable boundary retains every Take and Look input in every Change input.
        Assert.Equal<(BoundaryPlace * BoundaryPlace) list>(
            [ receiver, parameter 0
              receiver, parameter 1
              receiver, parameter 2
              parameter 3, parameter 0
              parameter 3, parameter 1
              parameter 3, parameter 2 ],
            BoundarySignature.conservativeRetentions signature
        )

    // A shared contract lets callers keep reading its sources, so it never describes a
    // writable result path; refinement relies on that when an exclusive supplied borrow
    // meets a shared requirement. The owner reports every such target, on or above a
    // writable path, and stays undetermined while a reachable type is unknown.
    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``a shared borrow of a writable result path is reported``() =
        let shape typeName =
            match typeName with
            | "Pair" -> BorrowPaths [ [ "W" ], "MutableSpan"; [ "R" ], "Span" ]
            | "MutableSpan" -> WritableBorrow
            | "Span" -> ReadOnlyBorrow
            | _ -> NoBorrow

        let place path = { Root = ResultRoot; Path = path }

        let left = { Root = ParameterRoot 0; Path = [] }

        let shared path = SharedBorrow(place path, [ left ])

        let check relations =
            BodylessReading.sharedOnWritable shape relations "Pair"

        Assert.Equal<BoundaryPlace list option>(Some [ place [ "W" ] ], check [ shared [ "W" ] ])
        Assert.Equal<BoundaryPlace list option>(Some [ place [] ], check [ shared [] ])
        Assert.Equal<BoundaryPlace list option>(Some [], check [ shared [ "R" ] ])
        Assert.Equal<BoundaryPlace list option>(Some [], check [ ExclusiveBorrow(place [ "W" ], [ left ]) ])

        Assert.Equal<BoundaryPlace list option>(
            None,
            BodylessReading.sharedOnWritable (fun _ -> UnknownBorrow) [ shared [] ] "Pair"
        )
