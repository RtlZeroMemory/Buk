// What this file is:
// BorrowCalls owns what a call, or a compiler-known view operation, borrows and accesses.
// What it does:
// Resolves direct, interface and callable calls to their boundary signature and relations, reads applied access summaries, maps boundary places to arguments and caller places, classifies result borrowing, ownership and transfer, boundary events, and the loans of compiler-known views.
// Why and how:
// Every borrow stage asks the same questions of a call (D3 module 3); keeping the answers here lets recovery, issue, forwarding, exports and accesses agree on one call's facts. Compiler-known views are the intrinsic counterpart of borrowing calls, so their loan classification lives beside them.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowCalls =
    open MirFacts
    open BorrowModel
    open BorrowPlaces

    // The access summary a call applies (borrow-solver.md, contract states). A
    // body-bearing callee's summary is Verified (inferred from its body) or Explicit
    // (a stated ceiling its body refines), so an empty one proves no access, whether
    // the callee is local or imported. A boundary without a body (an interface slot, a
    // callable type, a foreign, runtime-link or concurrency-primitive function) has
    // only a stated summary; without one it is Unavailable and the call applies its
    // parameter modes (None).
    let private appliedAccessSummary bodyBearing (summary: AccessSummary) =
        if bodyBearing || not (AccessSummary.accesses summary).IsEmpty then
            Some summary
        else
            None

    // Boundary-call lookup preserves local-before-import precedence and exact associated
    // relation fallback. These facts contain data only, not binder/verifier callbacks.
    let private effectiveInterfaceRelations (context: BorrowBoundaryFacts) subject interfaceId interfaceArguments slot =
        match Map.tryFind slot context.Calls.InterfaceMethods with
        | Some(owner, _, method') when owner = interfaceId ->
            let relations =
                (match
                    selectExactConformance
                        context.Constructors
                        context.TypeApplications
                        context.Calls.Definitions
                        context.FixedArrays
                        context.Conformances
                        subject
                        interfaceId
                        interfaceArguments
                 with
                 | ExactConformance(conformance, _) ->
                     RelationDescriptor.instantiateAssociated
                         conformance.AssociatedRelations
                         method'.RelationApplications
                         method'.Relations
                     |> Result.toOption
                 | NoExactConformance
                 | AmbiguousExactConformance -> None)
                |> Option.orElseWith (fun () ->
                    if method'.RelationApplications.IsEmpty then
                        Some method'.Relations
                    else
                        None)

            relations
            |> Option.map (fun relations ->
                interfaceMethodSignature method',
                method'.ResultType,
                relations,
                appliedAccessSummary false method'.AccessSummary)
        | _ -> None

    let internal callable (context: BorrowCallFacts) target arguments =
        match Map.tryFind target context.Functions with
        | Some callee ->
            Some(
                functionSignature callee,
                callee.ResultType,
                callee.Relations,
                appliedAccessSummary
                    (callee.ConcurrencyPrimitive.IsNone && callee.RuntimeLinkRole.IsNone)
                    callee.AccessSummary,
                arguments
            )
        | None ->
            Map.tryFind target context.Imports
            |> Option.map (fun callee ->
                importedSignature callee,
                callee.ResultType,
                callee.Relations,
                appliedAccessSummary
                    (callee.Ffi.IsNone
                     && callee.ConcurrencyPrimitive.IsNone
                     && callee.RuntimeLinkRole.IsNone)
                    callee.AccessSummary,
                arguments)

    let private callableValue (context: BorrowCallFacts) (value: MirValue) arguments =
        Map.tryFind value.Type context.Definitions
        |> Option.bind (fun definition ->
            match definition.Kind with
            | MirCallable contract ->
                let relations =
                    RelationDescriptor.environmentAsFirstParameter (context.CallableRelations contract)
                    |> Result.defaultWith (fun _ -> invalidOp "invalid callable environment relation")

                let accessSummary = AccessSummary.environmentAsFirstParameter contract.AccessSummary

                Some(
                    callableArgumentSignature contract,
                    contract.ResultType,
                    relations,
                    appliedAccessSummary false accessSummary,
                    value :: arguments
                )
            | _ -> None)

    // The compiler-owned contract of a storage owner's creation. A single-value owner
    // (Box.Create, Shared.Create) takes its payload by Take, and the payload transfers
    // into the owner, which carries its dependencies while it or a claim to it lives
    // (BA1, CARRIED-LOAN-CONTAINERS-001). A collection's creation (List.Create from a
    // capacity) owns fresh, empty storage. The other arguments (the allocator, a
    // discharge witness, a capacity) back nothing.
    let private ownerCreation ownerType (arguments: MirValue list) =
        let modes = arguments |> List.map BorrowForms.passingMode

        let result = { Root = ResultRoot; Path = [] }

        let relations =
            match modes with
            | Take :: _ -> [ BackedBy(result, [ { Root = ParameterRoot 0; Path = [] } ]) ]
            | _ -> [ Owned result ]
            |> RelationDescriptor.create
            |> Result.defaultWith (fun _ -> invalidOp "invalid storage owner creation contract")

        Some(BoundarySignature.create false None modes, ownerType, relations, None, arguments)

    let internal terminatorCall (context: BorrowBoundaryFacts) =
        function
        | Some(MirInvoke(target, arguments, _, _))
        | Some(MirInvokeNoPanic(target, arguments, _))
        | Some(MirInvokePanic(target, arguments, _, _))
        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> callable context.Calls target arguments
        | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, _, _, interfaceArguments))
        | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, _, interfaceArguments))
        | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, _, _, interfaceArguments))
        | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, target, arguments, _, _, _, interfaceArguments)) ->
            effectiveInterfaceRelations context subject interfaceId interfaceArguments target
            |> Option.map (fun ((signature: BoundarySignature), resultType, relations, accessSummary) ->
                signature, resultType, relations, accessSummary, arguments)
        | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> callableValue context.Calls callable arguments
        | Some(MirBoxCreate(_, ownerType, arguments, _, _, None))
        | Some(MirSystemBoxAllocate(_, ownerType, arguments, _, _, None)) -> ownerCreation ownerType arguments
        // An owner created by an initializer runs the initializer as its own call: its
        // element loans come from BorrowIssue's initializer path (initializationDescriptor).
        | Some(MirBoxCreate(_, _, _, _, _, Some _))
        | Some(MirSystemBoxAllocate(_, _, _, _, _, Some _))
        // Container growth and checked operations are compiler-owned primitives: their
        // receiver and operand accesses come from BorrowAccesses and the primitive effect
        // table, not from a call boundary.
        | Some(MirListReserve _)
        | Some(MirSystemListReserve _)
        | Some(MirSmallListAdd _)
        | Some(MirSmallListSet _)
        | Some(MirCheckedBinary _)
        | Some(MirCheckedBinaryFailure _)
        | Some(MirCheckedRefCount _)
        // A result test forwards its operand; control transfers and exits call nothing.
        | Some(MirTryResult _)
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some MirPanic
        | Some MirTrap
        | Some(MirGoto _)
        | Some(MirBranch _)
        | Some MirUnreachable
        | None -> None

    let internal directCall (boundaryFacts: BorrowBoundaryFacts) (value: MirValue) =
        let callable = callable boundaryFacts.Calls
        let effectiveInterfaceRelations = effectiveInterfaceRelations boundaryFacts

        match BorrowForms.call value with
        | ValueCall.DirectCall(target, arguments)
        // A structured callback scope is a call of its trusted scope function: its body
        // closure is an argument whose captures are call arguments (BA2).
        | ValueCall.ScopeCall(target, arguments) -> callable target arguments
        | ValueCall.InterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
            effectiveInterfaceRelations subject interfaceId interfaceArguments target
            |> Option.map (fun ((signature: BoundarySignature), resultType, relations, accessSummary) ->
                signature, resultType, relations, accessSummary, arguments)
        | ValueCall.CallableCall(callable, arguments) -> callableValue boundaryFacts.Calls callable arguments
        // An invoke result's call is the predecessor's terminator (terminatorCall, resolvedCall);
        // a value that is no call resolves no call boundary.
        | ValueCall.InvokedCall _
        | ValueCall.NotACall -> None


    let internal compilerKnownLoan (typeDefinitions: Map<TypeId, MirTypeDefinition>) (loanValue: MirValue) =
        match loanValue.Kind with
        | MirUnary((MirBoxGet | MirBoxGetMut as operation), operand) ->
            Some(
                operand,
                [ if operation = MirBoxGet then
                      SharedLoan
                  else
                      ExclusiveLoan
                      BackingLoan ],
                []
            )
        | MirUnary(MirSharedGet, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutableSpanAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirSpanAsPointer, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutableSpanAsPointer, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirOwnedArrayAsPointer, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirViewFromRaw _, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutViewFromRaw _, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirStringAsBytes, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirSpanUtf8View, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirFixedArrayAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirFixedArrayAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirSmallListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirSmallListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary((MirSpanIter | MirMutableSpanIter), operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirUnary(MirMutableSpanMut, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirUnary(MirSpanNext, operand) -> Some(operand, [ SharedLoan; BackingLoan ], OptionSemanticRoles.payloadPath)
        | MirUnary(MirMutableSpanNext, operand) ->
            Some(operand, [ ExclusiveLoan; BackingLoan ], OptionSemanticRoles.payloadPath)
        | MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice), _) ->
            let exclusive =
                match Map.tryFind loanValue.Type typeDefinitions |> Option.map _.Kind with
                | Some(MirMutableSpan _) -> true
                | _ -> false

            Some(operand, [ (if exclusive then ExclusiveLoan else SharedLoan); BackingLoan ], [])
        | MirBinary(operand, MirSpanFromRaw _, _) -> Some(operand, [ SharedLoan; BackingLoan ], [])
        | MirBinary(operand, MirMutableSpanFromRaw _, _) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
        | MirBinary(operand, operation, _) when
            operation = MirSpanGetChecked
            || operation = MirMutableSpanGetChecked
            || operation = MirMutableSpanGetMutChecked
            || operation = MirFixedArrayGetChecked
            || operation = MirFixedArrayGetMutChecked
            || operation = MirListGetChecked
            ->
            Some(
                operand,
                [ if
                      operation = MirMutableSpanGetMutChecked
                      || operation = MirFixedArrayGetMutChecked
                  then
                      ExclusiveLoan
                  else
                      SharedLoan
                  BackingLoan ],
                OptionSemanticRoles.payloadPath
            )
        | MirBinary(operand, MirFixedArrayIndex, _) when
            Map.tryFind loanValue.Type typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirView _
                | MirMutView _ -> true
                | _ -> false)
            ->
            let authority =
                match Map.tryFind loanValue.Type typeDefinitions |> Option.map _.Kind with
                | Some(MirMutView _) -> ExclusiveLoan
                | _ -> SharedLoan

            Some(operand, [ authority; BackingLoan ], [])
        // A view projected from a field of a held place (`let v: View[T] = holder.Field`,
        // and the subject of a borrowing pattern, BA10) borrows that field: the field is
        // declared with the payload type, never with the view type, and its receiver is
        // the holder itself. A view read out of a view-typed field or through a view
        // receiver carries the loans its receiver already holds.
        | MirField(receiver, field) ->
            let viewKind typeId =
                match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
                | Some(MirView _) -> Some SharedLoan
                | Some(MirMutView _) -> Some ExclusiveLoan
                | _ -> None

            let declared =
                Map.tryFind receiver.Type typeDefinitions
                |> Option.bind (fun definition ->
                    definition.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field))

            match viewKind loanValue.Type, viewKind receiver.Type, declared with
            | Some authority, None, Some declared when (viewKind declared.Type).IsNone ->
                Some(
                    { Kind = MirField(receiver, field)
                      Type = declared.Type },
                    [ authority; BackingLoan ],
                    []
                )
            | _ -> None
        | _ -> None

    // The place a compiler-known view borrows: its operand's place, narrowed to the
    // element or prefix that a constant or affine index selects.
    let internal compilerKnownLoanSource affineValue (loanValue: MirValue) (source: Place) =
        match loanValue.Kind with
        | MirBinary(_,
                    (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                    { Kind = MirUnsignedConstant index }) when index <= uint64 System.Int32.MaxValue ->
            { source with
                Projections = source.Projections @ [ IndexProjection(int index) ] }
        | MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
            match affineValue Set.empty index with
            | Some index ->
                { source with
                    Projections = source.Projections @ [ AffineIndexProjection index ] }
            | None -> source
        | MirBinary(_, MirSpanPrefix, count) ->
            match affineValue Set.empty count with
            | Some finish ->
                { source with
                    Projections =
                        source.Projections
                        @ [ AffineRangeProjection
                                { Start = AffineConstant 0UL
                                  EndExclusive = finish } ] }
            | None -> source
        | _ -> source


    // Recovers the origins a borrow-capable value carries at one point. It walks
    // transfers, span narrowing, aggregate fields and, when `at` names a point,
    // the reaching definition of every borrow-capable local it loads. `reportsCall`
    // marks call results the caller resolves itself (their relation descriptors);
    // other leaves reached through a local report that local's load. Each result is
    // (origin, carrier prefix, selection, where it was found; see RecoveredOrigin).
    let private boundaryArgument (signature: BoundarySignature) (arguments: MirValue list) boundary =
        BoundarySignature.item signature.HasReceiver boundary arguments

    /// BA1: the arguments whose supplied values a call's result carries (its transfer
    /// sources, RelationDescriptor.transfers), each with the result path it backs and
    /// the source path. A transfer lends nothing: consumers follow the argument value.
    let internal resultTransfers ((signature: BoundarySignature), _, relations, _, arguments: MirValue list) =
        RelationDescriptor.transfers signature relations
        |> List.choose (fun (target, source) ->
            match target.Root with
            | ResultRoot ->
                boundaryArgument signature arguments source
                |> Option.map (fun argument -> target, source, argument)
            | _ -> None)

    let rec private valueBoundaryAt (context: BorrowOriginFacts) visiting (value: MirValue) (path: string list) =
        let blocks = context.Blocks
        let snapshots = context.Snapshots
        let typeDefinitions = context.Boundary.Calls.Definitions
        let immutableInitializers = context.Initializers
        let place = place typeDefinitions

        let appendPath typeId names place' =
            appendProjections typeDefinitions typeId names place'.Projections
            |> Option.map (fun projections ->
                { place' with
                    Projections = projections })

        let terminatorCall = terminatorCall context.Boundary

        let passed =
            match BorrowForms.passing value with
            | ValuePassing.PassedArgument(value = nested) -> nested
            | ValuePassing.NoPassingForm -> value

        let passed = checkedPredecessorValue blocks passed |> Option.defaultValue passed
        let passed = snapshotSource ignore snapshots visiting passed

        // A call result's boundary: the one argument source its result relation names
        // for this path.
        let callBoundary () =
            let call =
                (match BorrowForms.call passed with
                 | ValueCall.InvokedCall predecessor ->
                     Map.tryFind predecessor blocks
                     |> Option.bind (fun block -> terminatorCall block.Terminator)
                 | ValueCall.DirectCall _
                 | ValueCall.ScopeCall _
                 | ValueCall.InterfaceCall _
                 | ValueCall.CallableCall _
                 | ValueCall.NotACall -> directCall context.Boundary passed)
                |> Option.map (fun ((signature: BoundarySignature), _, relations, _, arguments) ->
                    signature, relations, arguments)

            call
            |> Option.bind (fun ((signature: BoundarySignature), relations, arguments) ->
                RelationDescriptor.relations relations
                |> List.choose (function
                    | SharedBorrow(({ Root = ResultRoot } as result), [ source ])
                    | ExclusiveBorrow(({ Root = ResultRoot } as result), [ source ]) when
                        result.Path.Length <= path.Length
                        && List.take result.Path.Length path = result.Path
                        ->
                        Some(source, path |> List.skip result.Path.Length)
                    | _ -> None)
                |> function
                    | [ (source, suffix) ] ->
                        BoundarySignature.item signature.HasReceiver source arguments
                        |> Option.bind (fun argument ->
                            valueBoundaryAt context visiting argument (source.Path @ suffix))
                    | _ -> None)

        let direct () =
            match place [] passed |> Option.bind (appendPath passed.Type path) with
            | Some place -> Some place
            | None ->
                match passed.Kind, path with
                | MirProduct(typeId, fields), name :: rest ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.Name = name)
                        |> Option.bind (fun field ->
                            fields
                            |> List.tryFind (fst >> (=) field.FieldId)
                            |> Option.bind (snd >> fun nested -> valueBoundaryAt context visiting nested rest)))
                | MirSumCase(typeId, caseId, values), caseName :: rest ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId && case.Name = caseName))
                    |> Option.bind (fun case ->
                        if case.Fields.Length = 1 then
                            let field = case.Fields.Head

                            let rest =
                                match rest with
                                | fieldName :: fieldRest when fieldName = field.Name -> fieldRest
                                | _ -> rest

                            values
                            |> List.tryHead
                            |> Option.bind (fun nested -> valueBoundaryAt context visiting nested rest)
                        else
                            match rest with
                            | fieldName :: fieldRest ->
                                List.zip case.Fields values
                                |> List.tryPick (fun (field, nested) ->
                                    if field.Name = fieldName then
                                        Some(valueBoundaryAt context visiting nested fieldRest)
                                    else
                                        None)
                                |> Option.flatten
                            | [] -> None)
                | MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice | MirMutableSpanSlice), _), _ ->
                    valueBoundaryAt context visiting operand path
                | _ -> callBoundary ()

        match passed.Kind, path with
        | MirLoadLocal local, _ :: _ when not (Set.contains local visiting) ->
            match Map.tryFind passed.Type typeDefinitions, Map.tryFind local immutableInitializers with
            | Some { Kind = MirViewStruct }, Some initializer ->
                valueBoundaryAt context (Set.add local visiting) initializer path
                |> Option.orElseWith direct
            | _ -> direct ()
        | _ -> direct ()


    // The argument a boundary place's root names.
    let internal boundaryPlace (context: BorrowOriginFacts) signature arguments boundary =
        let valueBoundary = valueBoundaryAt context Set.empty

        boundaryArgument signature arguments boundary
        |> Option.bind (fun argument -> valueBoundary argument boundary.Path)


    // A string literal's bytes are static data: a result that borrows such an argument
    // is backed by storage that outlives every local, so the call issues no loan for it.
    let internal staticBoundary (context: BorrowOriginFacts) signature (arguments: MirValue list) boundary =
        let rec literal (value: MirValue) =
            match value.Kind with
            | _ when MirValue.isStaticConstant value -> true
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> literal nested
            | _ ->
                let source = snapshotSource ignore context.Snapshots Set.empty value
                source <> value && literal source

        boundaryArgument signature arguments boundary |> Option.exists literal

    // BA2: a result that borrows a closure argument's environment, which is a temporary
    // of the call, borrows the places the closure captures by Look or Change. None,
    // so the call still refuses the borrowed temporary (SEM354), when the argument is
    // not a closure literal or the closure owns a captured value (a Take or copy
    // capture), whose storage ends with the environment.
    let internal closureEnvironmentPlaces (context: BorrowOriginFacts) signature arguments boundary =
        let place = place context.Boundary.Calls.Definitions

        let rec environment (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> environment nested
            | MirClosedThunk(_, captures, _, _, _) ->
                (Some [], captures)
                ||> List.fold (fun places (_, capture) ->
                    match places, capture.Kind with
                    | Some places, MirPass(_, (Look | Change), _, _, passed) ->
                        place [] passed |> Option.map (fun source -> source :: places)
                    | _ -> None)
            | _ ->
                let source = snapshotSource ignore context.Snapshots Set.empty value
                if source <> value then environment source else None

        match boundary.Path with
        | [] -> boundaryArgument signature arguments boundary |> Option.bind environment
        | _ -> None


    let private invokedCall (context: BorrowOriginFacts) predecessor =
        let blocks = context.Blocks
        let terminatorCall = terminatorCall context.Boundary

        Map.tryFind predecessor blocks
        |> Option.bind (fun block -> terminatorCall block.Terminator)


    let internal resolvedCall (context: BorrowOriginFacts) (value: MirValue) =
        let invokedCall = invokedCall context
        let blocks = context.Blocks
        let typeDefinitions = context.Boundary.Calls.Definitions
        let callable = callable context.Boundary.Calls
        let directCall = directCall context.Boundary

        match BorrowForms.call value with
        | ValueCall.InvokedCall predecessor ->
            invokedCall predecessor
            |> Option.orElseWith (fun () ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block -> initializationDescriptor typeDefinitions block.Terminator)
                |> Option.bind (fun (arrayType, target, captures, _) ->
                    callable target captures
                    |> Option.map (fun (receiver, _, relations, access, arguments) ->
                        receiver, arrayType, relations, access, arguments)))
        | ValueCall.DirectCall _
        | ValueCall.ScopeCall _
        | ValueCall.InterfaceCall _
        | ValueCall.CallableCall _
        | ValueCall.NotACall -> directCall value


    /// A call as relation inference reads it (MirRelationInference's resolveCall): its
    /// boundary, relations and arguments, and whether it is a foreign import, whose
    /// result without relations borrows nothing. The summary scheduler (P3) and the
    /// export check (P6) resolve calls through this one reading, so a re-derivation of
    /// an admitted body sees the calls its contract was inferred from.
    let internal inferenceCall (context: BorrowOriginFacts) (value: MirValue) =
        let imports = context.Boundary.Calls.Imports

        let foreignTarget target =
            Map.tryFind target imports |> Option.exists (fun callee -> callee.Ffi.IsSome)

        // Only an import's target can be foreign. Interface methods, callables (whose contract
        // is their type's) and the trusted callback-scope function are Buk contracts: false
        // keeps their declared relations, the conservative reading.
        let isForeign =
            match BorrowForms.call value with
            | ValueCall.DirectCall(target, _) -> foreignTarget target
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor context.Blocks
                |> Option.exists (fun block ->
                    match block.Terminator with
                    | Some(MirInvoke(target, _, _, _))
                    | Some(MirInvokeNoPanic(target, _, _))
                    | Some(MirInvokePanic(target, _, _, _))
                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> foreignTarget target
                    | _ -> false)
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.CallableCall _
            | ValueCall.NotACall -> false

        resolvedCall context value
        |> Option.map (fun ((signature: BoundarySignature), resultType, relations, _, arguments) ->
            signature, resultType, relations, arguments, isForeign)

    let borrowsResult ((signature: BoundarySignature), _, relations, _, _) =
        RelationDescriptor.lending signature relations
        |> RelationDescriptor.relations
        |> List.exists (function
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _)
            | InvalidatedBy({ Root = ResultRoot }, _)
            | RetainedUntil({ Root = ResultRoot }, _)
            | GenerationBound({ Root = ResultRoot }, _) -> true
            | _ -> false)


    let ownsResult (_, _, relations, _, _) =
        RelationDescriptor.relations relations
        |> List.exists (function
            | Owned { Root = ResultRoot; Path = [] } -> true
            | _ -> false)

    /// Whether a call's facts describe its result: owned, lending or transferring (BA1).
    /// A described result carries no argument's loans beyond what the facts name.
    let describesResult call =
        ownsResult call || borrowsResult call || not (resultTransfers call).IsEmpty


    let eventPlace =
        function
        | NextChange place
        | Reset place
        | Rewind place
        | Release place -> place


    let invalidationLoanKind =
        function
        | NextChange _ -> InvalidationLoan
        | Reset _ -> ResetInvalidationLoan
        | Rewind _ -> RewindInvalidationLoan
        | Release _ -> ReleaseInvalidationLoan


    let retentionLoanKind =
        function
        | NextChange _ -> NextChangeRetentionLoan
        | Reset _ -> ResetRetentionLoan
        | Rewind _ -> RewindRetentionLoan
        | Release _ -> ReleaseRetentionLoan


    let eventAccessKind =
        function
        | NextChange _ -> WriteAccess
        | Reset _ -> ResetAccess
        | Rewind _ -> RewindAccess
        | Release _ -> ReleaseAccess


    let unsupportedBoundary (_, _, relations, _, _) =
        RelationDescriptor.relations relations
        |> List.exists (function
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _)
            | InvalidatedBy({ Root = ResultRoot }, _)
            | RetainedUntil({ Root = ResultRoot }, _)
            | GenerationBound({ Root = ResultRoot }, _) -> false
            | InvalidatedBy(target, event) when target = eventPlace event -> false
            // Retention into a Change input: callRetentions reads it.
            | BackedBy _ as relation when RelationDescriptor.isRetention relation -> false
            | SharedBorrow _
            | ExclusiveBorrow _
            | BackedBy _
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _ -> true
            | _ -> false)
