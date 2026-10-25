// What this file is:
// Shared bound-source and imported semantic fact contracts.
// What it does:
// Defines expressions, declarations, types, callable/cleanup contracts and primitive shape checks.
// Why and how:
// Records carry context-owned identities between binding, HIR and projection;
// they do not allocate IDs or confer phase admission. Small companion modules keep
// borrow-origin composition and primitive contract rules shared by those consumers.
namespace Buk.Semantics

open Buk.Base

// A dependent extent is a typed const argument identity, never a placeholder
// length. Only KnownExtent reaches concrete layout and native element loops.
type ConstantExtent =
    | KnownExtent of uint64
    | DependentExtent of TypeId

[<RequireQualifiedAccess>]
module ConstantExtent =
    let dependencies =
        function
        | KnownExtent _ -> []
        | DependentExtent id -> [ id ]

    let tryValue =
        function
        | KnownExtent value -> Some value
        | DependentExtent _ -> None

    let isZero =
        function
        | KnownExtent 0UL -> true
        | _ -> false

type InferredBorrowOrigin =
    | AccessOrigin of PassingMode
    | BackingOrigin
    /// The value supplied for a Take input (BA1): the result carries what it depends
    /// on, never a borrow of the input's storage.
    | TransferOrigin
    /// FN2: the payload a token parameter's referent held at entry (a Change token or a
    /// directly held Look write token, BP-R134), moved out by
    /// a Replace with proven entry lineage: the result carries what that payload carried
    /// and borrows nothing of the token (`prior_backed_by`). Any derivation or mix reads
    /// as the token's exclusive borrow, its sound upper bound.
    | PriorPayloadOrigin

/// Fully resolved origins that cannot normalize on one public result path: a Look source
/// place above a Change source place (FN3 stage 2 reduces every other Look/Change mix).
/// Unresolved provenance and other inference failures do not establish this fact.
type InferredRelationFailure = MixedBorrowAuthorities of BoundaryPlace

// InferredBorrowOrigin composes access and backing provenance from boundary facts.
// Backing stays backing through access adaptation, so composing an access promise
// does not turn a backing-only dependency into access; a transfer composes as the
// identity, and a transferred value stays a transfer through a lending call.
[<RequireQualifiedAccess>]
module InferredBorrowOrigin =
    let withAccess mode origin =
        match origin with
        // A Take input's own storage never becomes a lending source: a result reached
        // from it is its supplied value's transfer or a callee-local escape, which the
        // MIR loan check tells apart (BA1).
        | AccessOrigin Take -> AccessOrigin Take
        | AccessOrigin _
        | PriorPayloadOrigin -> AccessOrigin mode
        | BackingOrigin -> BackingOrigin
        | TransferOrigin -> TransferOrigin

    let through promised origin =
        match promised with
        | BackingOrigin -> BackingOrigin
        | TransferOrigin -> origin
        | AccessOrigin mode -> withAccess mode origin
        | PriorPayloadOrigin -> withAccess Change origin

    // BackedBy sources already represented by an access relation are not emitted
    // twice. Owned results use None; pure backing dependencies retain BackingOrigin
    // rather than being strengthened into Look or Change access, and transfer
    // sources (BoundarySignature.isTransferSource) give TransferOrigin.
    let resultOrigins signature descriptor =
        let relations = RelationDescriptor.relations descriptor

        let hasAccess target source =
            relations
            |> List.exists (function
                | SharedBorrow(candidate, sources) -> candidate = target && List.contains source sources
                | ExclusiveBorrow(candidate, sources) -> candidate = target && List.contains source sources
                | _ -> false)

        relations
        |> List.collect (function
            | Owned({ Root = ResultRoot } as target) -> [ target, None ]
            | SharedBorrow(({ Root = ResultRoot } as target), sources) -> [ target, Some(sources, AccessOrigin Look) ]
            | ExclusiveBorrow(({ Root = ResultRoot } as target), sources) ->
                [ target, Some(sources, AccessOrigin Change) ]
            // FN2: through a call, a prior payload reads as an exclusive borrow of the
            // token, its sound upper bound; the entry lineage of the callee's token is
            // not the caller's, so the atom is never composed.
            | PriorBackedBy(({ Root = ResultRoot } as target), source) ->
                [ target, Some([ source ], AccessOrigin Change) ]
            | BackedBy(({ Root = ResultRoot } as target), sources) ->
                let transfers, backing =
                    sources
                    |> List.filter (hasAccess target >> not)
                    |> List.partition (BoundarySignature.isTransferSource signature)

                [ if not backing.IsEmpty then
                      target, Some(backing, BackingOrigin)
                  if not transfers.IsEmpty then
                      target, Some(transfers, TransferOrigin) ]
            | _ -> [])

    /// The origin of a value a view, projection or copy derives from its operand:
    /// `derived` is the operand's origin read through that derivation (Look for a
    /// shared view, Change for a mutable one, Backing for a copied descriptor). A Take
    /// input's origin stays Take whatever derives from it: whether its storage or its
    /// supplied value backs a result is the MIR loan check's question (BA1).
    let derive derived origin =
        match origin with
        | AccessOrigin Take -> origin
        | _ -> derived

    /// The origin of a view of an input's own storage (an array, list or owned array
    /// the input holds, not the referent of a view it carries). A Take input's storage
    /// dies with the callee, and transfer does not authorize escape from it (BA1): such
    /// a view backs no result through the input, so it has no origin, and the MIR loan
    /// check reports the escape (SEM351). Any other input's storage view derives as
    /// `derive` does.
    let deriveStorageView derived origin =
        match origin with
        | AccessOrigin Take -> None
        | _ -> Some derived

    /// A Take origin on a result path that can carry a borrow is the supplied value's
    /// transfer (BA1); on any other path the result is owned.
    let transferredOn pathCarries (source, origin) =
        if origin = AccessOrigin Take && pathCarries then
            source, TransferOrigin
        else
            source, origin

    /// The relations one result path's inferred origins give: backing alone is
    /// backing; Look alone a shared borrow; Change alone an exclusive borrow (one
    /// upper-bound list when return paths borrow different ones, RE1; the inference
    /// joins every value a local can hold, so a store or a Change pass in the body
    /// adds its sources instead of hiding them); Take of a borrow-free value alone is
    /// owned. Independent backing and transfer sources add backing facts beside an
    /// access relation (BA1).
    /// `addressBacked` says whether the path's type holds an address, which then
    /// backs a borrow too. A Look/Change mix is the mixed-authority pair, after dropping
    /// each Look place on or under a Change place (FN3 stage 2, classes B and B0) and
    /// widening the exclusive half to each Look place above a Change place when
    /// `exclusiveCapable` authorises an exclusive borrow of it (B0-above, BP-R167); an
    /// unauthorised ancestor is irreducible. Other missing normalizations remain
    /// unavailable, rather than becoming a source proof.
    let private accessRelationsOf
        (exclusiveCapable: BoundaryPlace -> bool)
        addressBacked
        target
        (sources: (BoundaryPlace * InferredBorrowOrigin) list)
        =
        let transferred, others =
            sources |> List.distinct |> List.partition (snd >> (=) TransferOrigin)

        let explicitBacking, origins = others |> List.partition (snd >> (=) BackingOrigin)
        let accessSources = origins |> List.map fst |> List.distinct |> List.sort

        let accessRelations =
            if origins.IsEmpty then
                Ok(Some [])
            elif origins |> List.forall (snd >> (=) (AccessOrigin Look)) then
                Ok(Some [ SharedBorrow(target, accessSources) ])
            elif origins |> List.forall (snd >> (=) (AccessOrigin Change)) then
                Ok(Some [ ExclusiveBorrow(target, accessSources) ])
            elif
                explicitBacking.IsEmpty
                && origins |> List.forall (snd >> (=) (AccessOrigin Take))
            then
                if transferred.IsEmpty then
                    Ok(Some [ Owned target ])
                else
                    Ok(Some [])
            elif
                origins
                |> List.forall (fun (_, origin) -> origin = AccessOrigin Look || origin = AccessOrigin Change)
            then
                // A Look/Change mix (FN3 stage 2). B0-above: a Look place above a Change place
                // joins the exclusive half when an exclusive borrow of it is authorised; its
                // exclusive loan covers the shared reads and the writes under it, an
                // over-approximation of the pair. B0: a Look place on or under an exclusive place
                // is subsumed by it. B: the remaining Look places are the shared half of the
                // mixed-authority pair. An unauthorised Look ancestor stays irreducible.
                let sourcesOf mode =
                    origins
                    |> List.filter (snd >> (=) (AccessOrigin mode))
                    |> List.map fst
                    |> List.distinct
                    |> List.sort

                let covers (broader: BoundaryPlace) (narrower: BoundaryPlace) =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let changeSources = sourcesOf Change

                let widened =
                    sourcesOf Look
                    |> List.filter (fun look ->
                        changeSources
                        |> List.exists (fun change -> look <> change && covers look change)
                        && exclusiveCapable look)

                let exclusiveSources =
                    let all = changeSources @ widened |> List.distinct
                    // A place under another exclusive place folds into it (one canonical list).
                    all
                    |> List.filter (fun place ->
                        not (all |> List.exists (fun other -> other <> place && covers other place)))
                    |> List.sort

                let sharedSources =
                    sourcesOf Look
                    |> List.filter (fun look ->
                        not (exclusiveSources |> List.exists (fun change -> covers change look)))

                if
                    sharedSources
                    |> List.exists (fun look -> exclusiveSources |> List.exists (covers look))
                then
                    Error(MixedBorrowAuthorities target)
                elif sharedSources.IsEmpty then
                    Ok(Some [ ExclusiveBorrow(target, exclusiveSources) ])
                else
                    Ok(
                        Some
                            [ SharedBorrow(target, sharedSources)
                              ExclusiveBorrow(target, exclusiveSources) ]
                    )
            else
                Ok None

        accessRelations
        |> Result.map (
            Option.bind (fun access ->
                if
                    access
                    |> List.exists (function
                        | Owned _ -> true
                        | _ -> false)
                then
                    Some access
                else
                    let borrowedSources =
                        if
                            addressBacked
                            && access
                               |> List.exists (function
                                   | SharedBorrow _
                                   | ExclusiveBorrow _ -> true
                                   | _ -> false)
                        then
                            accessSources
                        else
                            []

                    let backingSources =
                        [ yield! explicitBacking |> List.map fst
                          yield! borrowedSources
                          yield! transferred |> List.map fst ]
                        |> List.distinct
                        |> List.sort

                    let backing =
                        if backingSources.IsEmpty then
                            []
                        else
                            [ BackedBy(target, backingSources) ]

                    if access.IsEmpty && backing.IsEmpty then
                        None
                    else
                        Some(access @ backing))
        )

    /// FN2: a path whose only origin is one entry payload is that payload
    /// (`prior_backed_by`); mixed with any other origin, the payload reads as its token's
    /// exclusive borrow, as the token's reading was before FN2.
    let relationsOf exclusiveCapable addressBacked target (sources: (BoundaryPlace * InferredBorrowOrigin) list) =
        match List.distinct sources with
        | [ source, PriorPayloadOrigin ] -> Ok(Some [ PriorBackedBy(target, source) ])
        | sources ->
            sources
            |> List.map (function
                | source, PriorPayloadOrigin -> source, AccessOrigin Change
                | origin -> origin)
            |> accessRelationsOf exclusiveCapable addressBacked target

    /// The relations a MIR body's inferred result facts give: an
    /// owned result without facts; otherwise each target's `relationsOf` over its
    /// origins, Take origins read by `transferredOn`. Known irreducibility stays
    /// distinct from unavailable normalization through the owning inference pass.
    let inferredRelations
        (exclusiveCapable: BoundaryPlace -> bool)
        (addressBacked: BoundaryPlace -> bool)
        (pathCarries: BoundaryPlace -> bool)
        result
        (facts: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
        =
        if facts.IsEmpty then
            Ok(Some [ Owned result ])
        else
            facts
            |> List.groupBy fst
            |> List.fold
                (fun relations (target, sources) ->
                    relations
                    |> Result.bind (fun current ->
                        match current with
                        | None -> Ok None
                        | Some accumulated ->
                            sources
                            |> List.map (snd >> transferredOn (pathCarries target))
                            |> relationsOf exclusiveCapable (addressBacked target) target
                            |> Result.map (Option.map (fun added -> added @ accumulated))))
                (Ok(Some []))

/// Machine float operations are total IEEE operations. Representation conversions
/// have explicit domains; ordinary arithmetic never inherits integer Panic edges.
type FloatOperation =
    | FloatNegate
    | FloatAdd
    | FloatSubtract
    | FloatMultiply
    | FloatDivide
    | FloatRemainder
    | FloatAbs
    | FloatSqrt
    | FloatRound
    | FloatFloor
    | FloatCeil
    | FloatTrunc
    | FloatMulAdd
    | FloatToBits
    | FloatFromBits
    | FloatConvert
    | FloatIntegralConvert

type BoundUnaryOperator =
    | BoundNegate
    | BoundNot
    | BoundBitNot
    | BoundIntegerConvert of IntegerConversionMode
    | BoundNullPointer
    | BoundPointerNullable
    | BoundPointerIsNotNull
    | BoundViewRead
    | BoundBorrowPlace
    | BoundPointerRead
    | BoundPointerTake
    | BoundOwnedArrayAsPointer
    | BoundPointerReinterpret
    | BoundViewFromRaw of UnsafeReconstructionEvidence
    | BoundMutViewFromRaw of UnsafeReconstructionEvidence
    | BoundAssumeNonNull
    | BoundOutTake
    | BoundAssumeInit
    | BoundUninitCreate
    | BoundStringByteCount
    | BoundStringAsBytes
    | BoundBoxGet
    | BoundBoxGetMut
    // Box.IntoInner(take self): consumes the transferred Box, frees its backing
    // and yields the payload as a fresh owner (BOX-TAKE-PAYLOAD-001).
    | BoundBoxIntoInner
    | BoundSharedGet
    | BoundSharedRetain
    | BoundSharedDowngrade
    | BoundSharedRelease
    | BoundWeakUpgrade
    | BoundWeakRelease
    | BoundSpanCount
    | BoundMutableSpanCount
    | BoundMutableSpanAsSpan
    | BoundSpanAsPointer
    | BoundMutableSpanAsPointer
    | BoundSpanUtf8View
    | BoundSpanIter
    | BoundMutableSpanIter
    | BoundMutableSpanMut
    | BoundSpanNext
    | BoundMutableSpanNext
    | BoundFixedArrayCount
    | BoundFixedArrayAsSpan
    | BoundFixedArrayAsMutableSpan
    | BoundListCount
    | BoundListCapacity
    | BoundListIsEmpty
    | BoundListAsSpan
    | BoundListAsMutableSpan
    | BoundListIntoIter
    | BoundListNext
    | BoundListDischargeRemaining
    | BoundOwnedArrayFromList
    | BoundSmallListCreate
    | BoundSmallListDischargeRemaining
    | BoundSmallListCount
    | BoundSmallListCapacity
    | BoundSmallListClear
    | BoundSmallListIntoIter
    | BoundSmallListAsSpan
    | BoundSmallListAsMutableSpan
    | BoundRetainedCallbackFinish of FunctionId
    | BoundProcessArgumentCount of FunctionId
    | BoundProcessArgument of FunctionId
    | BoundRangeIsEmpty
    | BoundRangeTryLength
    | BoundRangeIter
    | BoundRangeIterNext
    | BoundRangeIterRev

and IntegerConversionMode =
    | ExactIntegerConversion
    | TruncatingIntegerConversion

[<RequireQualifiedAccess>]
module IntegerConversion =
    /// isize/usize take the admitted target pointer width for layout and lowering.
    let targetPointerBits = BuiltinTypeIdentity.admittedPointerBits

    // Exact conversion admission treats the target-width integers as any width in
    // [MinimumTargetBits, targetPointerBits], so a From stays exact on every target.
    let private minimumTargetBits = 32

    let private identity (builtins: BuiltinTypes) typeId =
        if typeId = builtins.I32 then
            Some BuiltinTypeIdentity.I32
        elif typeId = builtins.I64 then
            Some BuiltinTypeIdentity.I64
        elif typeId = builtins.U8 then
            Some BuiltinTypeIdentity.U8
        elif typeId = builtins.USize then
            Some BuiltinTypeIdentity.USize
        elif typeId = builtins.U32 then
            Some BuiltinTypeIdentity.U32
        elif typeId = builtins.U16 then
            Some BuiltinTypeIdentity.U16
        elif typeId = builtins.U64 then
            Some BuiltinTypeIdentity.U64
        elif typeId = builtins.I8 then
            Some BuiltinTypeIdentity.I8
        elif typeId = builtins.I16 then
            Some BuiltinTypeIdentity.I16
        elif typeId = builtins.ISize then
            Some BuiltinTypeIdentity.ISize
        else
            None

    let private ordinary builtins typeId =
        identity builtins typeId
        |> Option.bind (BuiltinTypeIdentity.integerShape targetPointerBits)

    /// Width and signedness of an ordinary integer (i8..i64, isize, u8..u64, usize).
    let admitted builtins typeId = ordinary builtins typeId

    /// An ordinary integer or a Rune: the copyable builtin scalars besides bool.
    let isPrimitiveScalar (builtins: BuiltinTypes) typeId =
        (ordinary builtins typeId).IsSome || typeId = builtins.Rune

    let private isTargetWidth (builtins: BuiltinTypes) typeId =
        typeId = builtins.ISize || typeId = builtins.USize

    let private exactRange (sourceBits, sourceSigned) (targetBits, targetSigned) =
        if sourceSigned then
            targetSigned && targetBits >= sourceBits
        else
            targetBits > sourceBits || (not targetSigned && targetBits >= sourceBits)

    // The exact native bridges between a Buk integer and the C scalar of the same
    // width and signedness on every admitted target. C.Char, C.Long, C.ULong and
    // C.WChar vary by target and have no bridge.
    let private cBridges (builtins: BuiltinTypes) =
        [ builtins.I8, builtins.CSChar
          builtins.U8, builtins.CUChar
          builtins.I16, builtins.CShort
          builtins.U16, builtins.CUShort
          builtins.I32, builtins.CInt
          builtins.U32, builtins.CUInt
          builtins.I64, builtins.CLongLong
          builtins.U64, builtins.CULongLong
          builtins.USize, builtins.CSize
          builtins.ISize, builtins.CSSize ]

    /// The one integer whose exact bridge reaches this C scalar, if any.
    let cBridgeSource builtins typeId =
        cBridges builtins
        |> List.tryPick (fun (integer, scalar) -> if scalar = typeId then Some integer else None)

    let private cShape (builtins: BuiltinTypes) typeId =
        if typeId = builtins.CSChar then
            Some(8, true)
        elif typeId = builtins.CUChar then
            Some(8, false)
        elif typeId = builtins.CShort then
            Some(16, true)
        elif typeId = builtins.CUShort then
            Some(16, false)
        elif typeId = builtins.CInt then
            Some(32, true)
        elif typeId = builtins.CUInt then
            Some(32, false)
        elif typeId = builtins.CLongLong then
            Some(64, true)
        elif typeId = builtins.CULongLong then
            Some(64, false)
        elif typeId = builtins.CSize then
            Some(targetPointerBits, false)
        elif typeId = builtins.CSSize then
            Some(targetPointerBits, true)
        else
            None

    let admits builtins mode source target =
        match mode, ordinary builtins source, ordinary builtins target with
        | TruncatingIntegerConversion, Some _, Some _ -> source <> target
        // Only the unsafe trusted Rune.FromTrustedScalar(u32) produces this form; the
        // checked conversion is the Kernel's Rune.TryFrom(u32).
        | TruncatingIntegerConversion, Some _, None -> source = builtins.U32 && target = builtins.Rune
        | ExactIntegerConversion, Some(sourceBits, sourceSigned), Some(targetBits, targetSigned) ->
            let sourceBits =
                if isTargetWidth builtins source then
                    targetPointerBits
                else
                    sourceBits

            let targetBits =
                if isTargetWidth builtins target then
                    minimumTargetBits
                else
                    targetBits

            source <> target
            && exactRange (sourceBits, sourceSigned) (targetBits, targetSigned)
        | ExactIntegerConversion, _, _ ->
            // A Rune is one Unicode scalar value; its u32 bits are exact.
            (source = builtins.Rune && target = builtins.U32)
            || cBridges builtins
               |> List.exists (fun (integer, scalar) ->
                   (source = integer && target = scalar) || (source = scalar && target = integer))
        | _ -> false

    /// Width and signedness for lowering: ordinary integers, the bridged C scalars and
    /// the u32 bits of Rune.
    let shape builtins typeId =
        ordinary builtins typeId
        |> Option.orElseWith (fun () -> cShape builtins typeId)
        |> Option.orElseWith (fun () -> if typeId = builtins.Rune then Some(32, false) else None)

    let isRuneScalar = BuiltinTypeIdentity.isRuneScalar

    let private scalarIdentity (builtins: BuiltinTypes) typeId =
        if typeId = builtins.Rune then
            Some BuiltinTypeIdentity.Rune
        else
            identity builtins typeId

    let signedConstantFits builtins typeId value =
        scalarIdentity builtins typeId
        |> Option.exists (fun identity -> BuiltinTypeIdentity.signedConstantFits identity value)

    let unsignedConstantFits builtins typeId value =
        scalarIdentity builtins typeId
        |> Option.exists (fun identity -> BuiltinTypeIdentity.unsignedConstantFits identity value)

    let name builtins typeId =
        identity builtins typeId |> Option.map BuiltinTypeIdentity.name

[<RequireQualifiedAccess>]
module FloatOperation =
    let all =
        [ FloatNegate, "negate"
          FloatAdd, "add"
          FloatSubtract, "subtract"
          FloatMultiply, "multiply"
          FloatDivide, "divide"
          FloatRemainder, "remainder"
          FloatAbs, "abs"
          FloatSqrt, "sqrt"
          FloatRound, "round"
          FloatFloor, "floor"
          FloatCeil, "ceil"
          FloatTrunc, "trunc"
          FloatMulAdd, "mul-add"
          FloatToBits, "to-bits"
          FloatFromBits, "from-bits"
          FloatConvert, "convert"
          FloatIntegralConvert, "integral-convert" ]

    let name operation =
        all |> List.find (fst >> (=) operation) |> snd

    let tryParse name =
        all
        |> List.tryPick (fun (operation, spelling) -> if spelling = name then Some operation else None)

    let isFloat (builtins: BuiltinTypes) typeId =
        typeId = builtins.F32 || typeId = builtins.F64

    let bitsType (builtins: BuiltinTypes) typeId =
        if typeId = builtins.F32 then builtins.U32 else builtins.U64

    let constantFits (builtins: BuiltinTypes) typeId bits =
        typeId = builtins.F64
        || (typeId = builtins.F32 && bits <= uint64 System.UInt32.MaxValue)

    let cBridgeSource (builtins: BuiltinTypes) typeId =
        if typeId = builtins.CFloat then Some builtins.F32
        elif typeId = builtins.CDouble then Some builtins.F64
        else None

    let exactConversion (builtins: BuiltinTypes) source target =
        (source = builtins.F32 && target = builtins.F64)
        || (cBridgeSource builtins source = Some target)
        || (cBridgeSource builtins target = Some source)
        || (isFloat builtins target
            && (IntegerConversion.admitted builtins source
                |> Option.exists (fun (width, signed) ->
                    width - (if signed then 1 else 0) <= (if target = builtins.F32 then 24 else 53))))

    let receiverOperation =
        function
        | "Abs" -> Some(FloatAbs, 0)
        | "Sqrt" -> Some(FloatSqrt, 0)
        | "Round" -> Some(FloatRound, 0)
        | "Floor" -> Some(FloatFloor, 0)
        | "Ceil" -> Some(FloatCeil, 0)
        | "Trunc" -> Some(FloatTrunc, 0)
        | "MulAdd" -> Some(FloatMulAdd, 2)
        | "ToBits" -> Some(FloatToBits, 0)
        | _ -> None

    let valid (builtins: BuiltinTypes) operation result operands =
        match operation, operands with
        | FloatToBits, [ source ] -> isFloat builtins source && result = bitsType builtins source
        | FloatFromBits, [ source ] -> isFloat builtins result && source = bitsType builtins result
        | FloatConvert, [ source ] ->
            (isFloat builtins result
             && (isFloat builtins source || (IntegerConversion.admitted builtins source).IsSome))
            || cBridgeSource builtins source = Some result
            || cBridgeSource builtins result = Some source
        | FloatIntegralConvert, [ source ] ->
            isFloat builtins source && (IntegerConversion.admitted builtins result).IsSome
        | (FloatAdd | FloatSubtract | FloatMultiply | FloatDivide | FloatRemainder), [ left; right ] ->
            isFloat builtins result && left = result && right = result
        | FloatMulAdd, [ first; second; third ] ->
            isFloat builtins result && first = result && second = result && third = result
        | (FloatNegate | FloatAbs | FloatSqrt | FloatRound | FloatFloor | FloatCeil | FloatTrunc), [ source ] ->
            isFloat builtins result && source = result
        | _ -> false

type BoundFailureConversion =
    | BoundFailureIdentity
    | BoundFailureFrom of FunctionId
    | BoundFailureSet of source: TypeId * target: TypeId * members: (TypeId * FunctionId option) list

[<RequireQualifiedAccess>]
module BoundFailureConversion =
    let targets =
        function
        | BoundFailureIdentity -> []
        | BoundFailureFrom target -> [ target ]
        | BoundFailureSet(_, _, members) -> members |> List.choose snd

type BoundCallFailure =
    | BoundPropagate of BoundFailureConversion
    | BoundCapture

type TakeFailureDisposition =
    | Returned
    | Transferred of TypeId
    | Discharged of FunctionId
    | EnvironmentDischarged of TypeId
    | Committed of FunctionId
    | Invoked of TypeId
    /// A storage owner without a MustDrop root, reclaimed by the compiler where its explicit
    /// `_ = parameter;` discard ends, before every later failure point on that path (BB1,
    /// FALLIBLE-TAKE-RECLAIM-001). The type is the parameter's own type.
    | Reclaimed of TypeId

/// What a function's body can do with one of its Take arguments (BORROW-CLOSEOUT-002 C6 B2, decision
/// CLOSEOUT-C6-RETENTION1), over every exit, failure included: whether the value (or one holding it) may
/// reach the result or a failure payload (`HandsBack`), and the parameter positions whose storage may
/// receive it (`RetainedIn`: a `change` place, a container reached through it, or a place behind write
/// authority reachable from it, the Take position itself included). A call is the owner's disposition,
/// or a hands-back carrier, only through argument positions the summary excludes. It complements the
/// position's TakeFailureDispositions (where the owner is at this body's failure edges).
type TakeRetention =
    { HandsBack: bool
      RetainedIn: int list }

type AtomicOperation =
    | AtomicCreate
    | AtomicIsAlwaysLockFree
    | AtomicLoad
    | AtomicStore
    | AtomicExchange
    | AtomicFetchAdd
    | AtomicCompareExchange
    | AtomicCompareExchangeWeak

type BoundBinaryOperator =
    | BoundAnd
    | BoundOr
    | BoundAdd
    | BoundSubtract
    | BoundMultiply
    | BoundDivide
    | BoundRemainder
    | BoundBitAnd
    | BoundBitOr
    | BoundBitXor
    | BoundShiftLeft
    | BoundShiftRight
    | BoundEqual
    | BoundNotEqual
    | BoundLess
    | BoundLessEqual
    | BoundGreater
    | BoundGreaterEqual
    | BoundPointerWrite
    | BoundPointerOffset
    | BoundStringGetByteChecked
    | BoundSpanPrefix
    | BoundSpanSuffix
    | BoundMutableSpanSplitAt
    | BoundMutableSpanGetDisjointMut
    | BoundSpanFromRaw of UnsafeReconstructionEvidence
    | BoundMutableSpanFromRaw of UnsafeReconstructionEvidence
    | BoundSpanGetChecked
    | BoundMutableSpanGetChecked
    | BoundMutableSpanGetMutChecked
    | BoundFixedArrayGetChecked
    | BoundFixedArrayGetMutChecked
    /// The checked element place of a fixed array or of a MutableSpan.
    | BoundFixedArrayIndex
    | BoundViewSet
    | BoundViewReplace
    | BoundFixedArrayIntoIter
    | BoundListGetChecked
    | BoundListAddReserved
    | BoundSmallListRemove
    | BoundSmallListDrain
    | BoundRetainedCallbackStart of FunctionId
    | BoundScopeSpawn of FunctionId
    | BoundStructuredChildStart of FunctionId
    | BoundRangeContains
    | BoundRangeIterStepBy
    | BoundSpanSlice
    | BoundMutableSpanSlice

type IntegerNamedOperation =
    | IntegerWrappingAdd
    | IntegerWrappingSub
    | IntegerWrappingMul
    | IntegerWrappingNeg
    | IntegerSaturatingAdd
    | IntegerSaturatingSub
    | IntegerSaturatingMul
    | IntegerCheckedAdd
    | IntegerCheckedSub
    | IntegerCheckedMul
    | IntegerCheckedDiv
    | IntegerCheckedShl
    | IntegerLeadingZeros
    | IntegerTrailingZeros
    | IntegerPopCount
    | IntegerRotateLeft
    | IntegerRotateRight
    | IntegerByteSwap
    | IntegerToLittleEndianBytes
    | IntegerFromLittleEndianBytes
    | IntegerToBigEndianBytes
    | IntegerFromBigEndianBytes
    | IntegerHashSeed
    | IntegerHashMix

[<RequireQualifiedAccess>]
module IntegerNamedOperation =
    let encode =
        function
        | IntegerWrappingAdd -> "wrapping-add"
        | IntegerWrappingSub -> "wrapping-sub"
        | IntegerWrappingMul -> "wrapping-mul"
        | IntegerWrappingNeg -> "wrapping-neg"
        | IntegerSaturatingAdd -> "saturating-add"
        | IntegerSaturatingSub -> "saturating-sub"
        | IntegerSaturatingMul -> "saturating-mul"
        | IntegerCheckedAdd -> "checked-add"
        | IntegerCheckedSub -> "checked-sub"
        | IntegerCheckedMul -> "checked-mul"
        | IntegerCheckedDiv -> "checked-div"
        | IntegerCheckedShl -> "checked-shl"
        | IntegerLeadingZeros -> "leading-zeros"
        | IntegerTrailingZeros -> "trailing-zeros"
        | IntegerPopCount -> "pop-count"
        | IntegerRotateLeft -> "rotate-left"
        | IntegerRotateRight -> "rotate-right"
        | IntegerByteSwap -> "byte-swap"
        | IntegerToLittleEndianBytes -> "to-le-bytes"
        | IntegerFromLittleEndianBytes -> "from-le-bytes"
        | IntegerToBigEndianBytes -> "to-be-bytes"
        | IntegerFromBigEndianBytes -> "from-be-bytes"
        | IntegerHashSeed -> "hash-seed"
        | IntegerHashMix -> "hash-mix"

    let tryParse =
        function
        | "wrapping-add" -> Some IntegerWrappingAdd
        | "wrapping-sub" -> Some IntegerWrappingSub
        | "wrapping-mul" -> Some IntegerWrappingMul
        | "wrapping-neg" -> Some IntegerWrappingNeg
        | "saturating-add" -> Some IntegerSaturatingAdd
        | "saturating-sub" -> Some IntegerSaturatingSub
        | "saturating-mul" -> Some IntegerSaturatingMul
        | "checked-add" -> Some IntegerCheckedAdd
        | "checked-sub" -> Some IntegerCheckedSub
        | "checked-mul" -> Some IntegerCheckedMul
        | "checked-div" -> Some IntegerCheckedDiv
        | "checked-shl" -> Some IntegerCheckedShl
        | "leading-zeros" -> Some IntegerLeadingZeros
        | "trailing-zeros" -> Some IntegerTrailingZeros
        | "pop-count" -> Some IntegerPopCount
        | "rotate-left" -> Some IntegerRotateLeft
        | "rotate-right" -> Some IntegerRotateRight
        | "byte-swap" -> Some IntegerByteSwap
        | "to-le-bytes" -> Some IntegerToLittleEndianBytes
        | "from-le-bytes" -> Some IntegerFromLittleEndianBytes
        | "to-be-bytes" -> Some IntegerToBigEndianBytes
        | "from-be-bytes" -> Some IntegerFromBigEndianBytes
        | "hash-seed" -> Some IntegerHashSeed
        | "hash-mix" -> Some IntegerHashMix
        | _ -> None

// A scalar associated read retains semantic selection data, never source syntax
// or an evaluator callback. Exact conformance selection follows substitution.
type AssociatedConstantSelection =
    { Subject: TypeId
      Interface: InterfaceId
      Arguments: TypeId list
      Name: string }

/// One bound of a scalar literal pattern. Signed integers carry an int64; unsigned
/// integers and Rune carry a uint64. The pattern's scalar type selects width and order.
type ScalarPatternValue =
    | SignedPatternValue of int64
    | UnsignedPatternValue of uint64

/// The one owner of scalar-pattern value rules shared by binding, the HIR verifier,
/// projection and lowering: signedness by subject type, per-width fit, the inclusive
/// interval order, the Rune predecessor and the value domain that PatternCoverage covers.
[<RequireQualifiedAccess>]
module ScalarPattern =
    /// The position of a bound on the integer line.
    let key =
        function
        | SignedPatternValue value -> bigint value
        | UnsignedPatternValue value -> bigint value

    /// The integer shape of a pattern subject: the ordinary integers and Rune, with
    /// width and signedness from the IntegerConversion owner.
    let shape (builtins: BuiltinTypes) typeId =
        if IntegerConversion.isPrimitiveScalar builtins typeId then
            IntegerConversion.shape builtins typeId
        else
            None

    /// The full value domain as ascending, disjoint inclusive intervals, for coverage;
    /// Rune excludes the surrogate gap.
    let domain (builtins: BuiltinTypes) typeId =
        if typeId = builtins.Rune then
            [ 0I, bigint BuiltinTypeIdentity.firstSurrogate - 1I
              bigint BuiltinTypeIdentity.lastSurrogate + 1I, bigint BuiltinTypeIdentity.maximumRuneScalar ]
        else
            match IntegerConversion.admitted builtins typeId with
            | Some(bits, true) -> [ -(bigint.Pow(2I, bits - 1)), bigint.Pow(2I, bits - 1) - 1I ]
            | Some(bits, false) -> [ 0I, bigint.Pow(2I, bits) - 1I ]
            | None -> []

    /// A bound admitted for its type follows the constant rules of the type: the
    /// carrier matches the signedness and the value fits the width (a Rune bound is a
    /// Unicode scalar value). i32 bounds use the int64 carrier within the i32 range.
    let fits (builtins: BuiltinTypes) typeId value =
        match value with
        | SignedPatternValue value when typeId = builtins.I32 ->
            value >= int64 System.Int32.MinValue && value <= int64 System.Int32.MaxValue
        | SignedPatternValue value -> IntegerConversion.signedConstantFits builtins typeId value
        | UnsignedPatternValue value -> IntegerConversion.unsignedConstantFits builtins typeId value

    /// A well-formed inclusive interval: both bounds fit and lower <= upper.
    let admits builtins typeId lower upper =
        fits builtins typeId lower
        && fits builtins typeId upper
        && key lower <= key upper

    /// The carrier for an in-domain integer position of this type.
    let value (builtins: BuiltinTypes) typeId (position: bigint) =
        if
            domain builtins typeId
            |> List.exists (fun (lower, upper) -> lower <= position && position <= upper)
        then
            match shape builtins typeId with
            | Some(_, true) -> Some(SignedPatternValue(int64 position))
            | Some(_, false) -> Some(UnsignedPatternValue(uint64 position))
            | None -> None
        else
            None

    /// The greatest domain value below this one, if any: the exclusive range bound.
    /// A Rune predecessor skips the surrogate gap.
    let predecessor builtins typeId bound =
        let position = key bound

        domain builtins typeId
        |> List.filter (fun (lower, _) -> lower < position)
        |> List.tryLast
        |> Option.bind (fun (_, upper) -> value builtins typeId (min upper (position - 1I)))

type BoundPattern =
    | BoundWildcard
    | BoundBinding of LocalId * bool * TextRange
    /// An inclusive scalar interval `lower..=upper` over the named integer or Rune type;
    /// a literal is the interval with lower = upper.
    | BoundScalarPattern of TypeId * ScalarPatternValue * ScalarPatternValue
    | BoundBooleanPattern of bool
    | BoundCasePattern of TypeId * CaseId * BoundPattern list
    | BoundProductPattern of TypeId * (FieldId * BoundPattern) list
    | BoundAlternativePattern of BoundPattern list

type CleanupTarget =
    | StaticCleanupTarget of FunctionId
    | CallableEnvironmentCleanupTarget of TypeId

type BoundMatchArm =
    {
        Pattern: BoundPattern
        /// The member a source type-ascribed arm selects (`error: ParseError =>`), kept as
        /// written so an instantiation that normalizes two selections to one member is
        /// diagnosed (ERROR-COMPOSE-001). Generated and ordinary arms have None.
        Selection: TypeId option
        Condition: BoundExpression option
        Value: BoundExpression
        Origin: TextRange
    }

and BoundExpressionKind =
    | BoundConstantParameter of TypeId
    | BoundAssociatedConstant of AssociatedConstantSelection
    | BoundInt32Constant of int32
    /// Raw IEEE bits; the selected f32/f64 type determines their width.
    | BoundFloatConstant of uint64
    | BoundInt64Constant of int64
    | BoundUnsignedConstant of uint64
    | BoundStringConstant of ImmutableBytes
    | BoundBooleanConstant of bool
    | BoundUnitConstant
    | BoundLocal of LocalId
    | BoundFunctionAddress of FunctionId
    | BoundInterfaceMethodAddress of TypeId * InterfaceId * FunctionId * TypeId list
    | BoundTransfer of bool * CleanupId option * BoundExpression
    | BoundPass of int * PassingMode * bool * CleanupId option * BoundExpression
    | BoundCall of FunctionId * TypeId option * BoundCallFailure option * BoundExpression list
    | BoundCallableCall of BoundExpression * TypeId option * BoundCallFailure option * BoundExpression list
    | BoundClosedThunk of FunctionId * (FieldId * BoundExpression) list * TypeId * TypeId option
    | BoundBoxCreate of TypeId * BoundCallFailure * BoundExpression list
    | BoundListReserve of BoundExpression * BoundExpression * BoundCallFailure
    | BoundListAdd of bool * BoundExpression * BoundExpression * TypeId * FieldId * FieldId * BoundCallFailure
    | BoundSmallListSet of
        BoundExpression *
        BoundExpression *
        BoundExpression *
        TypeId *
        FieldId *
        FieldId *
        BoundCallFailure
    | BoundInterfaceCall of
        TypeId *
        InterfaceId *
        FunctionId *
        TypeId option *
        BoundCallFailure option *
        BoundExpression list *
        TypeId list
    | BoundOpaquePack of TypeId * BoundExpression
    | BoundErasedPack of TypeId * InterfaceId * BoundExpression
    | BoundUnary of BoundUnaryOperator * BoundExpression
    | BoundBinary of BoundExpression * BoundBinaryOperator * BoundExpression
    | BoundAtomicOperation of AtomicOperation * AtomicSemanticPlan * BoundExpression list
    | BoundStructuredCallbackScope of FunctionId * BoundExpression list
    // Checked disjoint access keeps its typed failure at the semantic boundary;
    // the receiver remains a Change place and no partial view authority escapes.
    | BoundMutableSpanGetDisjointMutChecked of
        BoundExpression *
        BoundExpression *
        TypeId *
        CaseId *
        CaseId *
        BoundCallFailure
    | BoundProduct of TypeId * (FieldId * BoundExpression) list
    | BoundFixedArray of BoundExpression list
    | BoundFixedArrayRepeat of BoundExpression * ConstantExtent
    | BoundIntegerNamed of IntegerNamedOperation * BoundExpression list
    | BoundFloatOperation of FloatOperation * BoundExpression list
    | BoundField of BoundExpression * FieldId
    | BoundSumCase of TypeId * CaseId * BoundExpression list
    | BoundMatch of BoundExpression * LocalId * BoundMatchArm list * LocalId
    | BoundBlockValue of BoundStatement list * BoundExpression
    | BoundIs of BoundExpression * LocalId * BoundPattern * LocalId * bool
    | BoundFail of LocalId * BoundExpression * TypeId * BoundCallFailure
    | BoundCatch of BoundExpression * LocalId * BoundExpression * LocalId
    | BoundAttempt of BoundExpression * CaseId * CaseId * LocalId * LocalId
    | BoundTryResult of BoundExpression * CaseId * FieldId * CaseId * FieldId * LocalId * TypeId * BoundCallFailure
    | BoundAwait of AwaitSite * BoundExpression
    | BoundScratchAllocator of LocalId * ConstantExtent
    | BoundPanic
    | BoundTrap

and BoundExpression =
    { Kind: BoundExpressionKind
      Type: TypeId
      Origin: TextRange }

and BoundStatement =
    | BoundLocalDeclaration of LocalId * bool * BoundExpression * TextRange
    | BoundAssignment of LocalId * BoundExpression * TextRange
    | BoundFieldAssignment of BoundExpression * BoundExpression * TextRange
    | BoundExpressionStatement of BoundExpression * TextRange
    | BoundReturn of LocalId * BoundExpression * TextRange
    | BoundIf of BoundExpression * BoundStatement list * BoundStatement list * TextRange
    | BoundWhile of BoundExpression * BoundStatement list * TextRange
    | BoundLoop of BoundStatement list * TextRange
    | BoundBreak of TextRange
    | BoundContinue of TextRange
    | BoundDefer of CleanupId * FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list * TextRange
    | BoundUse of CleanupId * LocalId * CleanupTarget * BoundExpression * TextRange
    | BoundAwaitFor of BoundStatement list * TextRange
    | BoundBlock of BoundStatement list * TextRange

/// One immediate structural part of a bound node: an operand expression or, for a
/// value block and a compound statement, a nested statement.
[<RequireQualifiedAccess>]
type BoundPart =
    | Expression of BoundExpression
    | Statement of BoundStatement

// The one structural child view of bound bodies (BM1: one definition, many
// checkers). `expressionChildren` is the expression-only view: every nested operand
// once, statement facts dropped. `expressionParts`/`statementParts` keep a value
// block's statements as statements, so walkers that own statement facts route them.
[<RequireQualifiedAccess>]
module BoundParts =
    // Structural statement roots for type demands. Expression children remain
    // owned by expressionChildren, including closure and nested control operands.
    let rec statementExpressions statement =
        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _)
        | BoundUse(_, _, _, value, _) -> [ value ]
        | BoundFieldAssignment(target, value, _) -> [ target; value ]
        | BoundIf(condition, yes, no, _) ->
            condition
            :: (List.collect statementExpressions yes @ List.collect statementExpressions no)
        | BoundWhile(condition, body, _) -> condition :: List.collect statementExpressions body
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> List.collect statementExpressions body
        | BoundBreak _
        | BoundContinue _
        | BoundDefer _ -> []

    // The structural child view of a bound expression: immediate operands in
    // source/operation order, without interpreting calls, ownership or effects.
    // Collectors that must see every nested expression recurse through it, so a
    // new expression form cannot silently hide its operands from them.
    let expressionChildren (expression: BoundExpression) =
        match expression.Kind with
        | BoundBlockValue(statements, tail) -> List.collect statementExpressions statements @ [ tail ]
        | BoundTransfer(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundUnary(_, value)
        | BoundFixedArrayRepeat(value, _)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
        | BoundFail(_, value, _, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _)
        | BoundAwait(_, value) -> [ value ]
        | BoundCall(_, _, _, values)
        | BoundStructuredCallbackScope(_, values)
        | BoundBoxCreate(_, _, values)
        | BoundInterfaceCall(_, _, _, _, _, values, _)
        | BoundAtomicOperation(_, _, values)
        | BoundFloatOperation(_, values)
        | BoundIntegerNamed(_, values)
        | BoundFixedArray values
        | BoundSumCase(_, _, values) -> values
        | BoundCallableCall(callable, _, _, values) -> callable :: values
        | BoundMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) -> [ left; right ]
        | BoundClosedThunk(_, fields, _, _)
        | BoundProduct(_, fields) -> fields |> List.map snd
        | BoundListReserve(left, right, _)
        | BoundBinary(left, _, right) -> [ left; right ]
        | BoundListAdd(_, first, second, _, _, _, _) -> [ first; second ]
        | BoundSmallListSet(first, second, third, _, _, _, _) -> [ first; second; third ]
        | BoundMatch(subject, _, arms, _) ->
            subject
            :: (arms |> List.collect (fun arm -> Option.toList arm.Condition @ [ arm.Value ]))
        | BoundCatch(value, _, handler, _) -> [ value; handler ]
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundFloatConstant _
        | BoundInt32Constant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> []

    /// The immediate parts of a statement, shallow: its operand expressions and
    /// its directly nested statements, in source order.
    let statementParts statement =
        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _)
        | BoundUse(_, _, _, value, _) -> [ BoundPart.Expression value ]
        | BoundFieldAssignment(target, value, _) -> [ BoundPart.Expression target; BoundPart.Expression value ]
        | BoundIf(condition, yes, no, _) -> BoundPart.Expression condition :: List.map BoundPart.Statement (yes @ no)
        | BoundWhile(condition, body, _) -> BoundPart.Expression condition :: List.map BoundPart.Statement body
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> List.map BoundPart.Statement body
        | BoundBreak _
        | BoundContinue _
        | BoundDefer _ -> []

    /// The immediate parts of an expression. A value block yields its statements as
    /// statements and then its tail, so a walker that owns statement facts
    /// (declarations, writes, defers, uses, exits) routes them through its own
    /// statement case. `expressionChildren` is the expression-only view.
    let expressionParts (expression: BoundExpression) =
        match expression.Kind with
        | BoundBlockValue(statements, tail) -> List.map BoundPart.Statement statements @ [ BoundPart.Expression tail ]
        | _ -> expressionChildren expression |> List.map BoundPart.Expression


// Which receiver an operator changes (BoundOperation.binaryReceiverChange).
[<RequireQualifiedAccess>]
type ReceiverChange =
    | Unchanged
    | Changed
    /// A span narrowing changes its receiver only when it produces a mutable span.
    | ChangedWhenExclusive

// The binder's operator adapter onto the canonical PrimitiveEffect table (BA4): exhaustive,
// so a new operator cannot silently read as Total.
[<RequireQualifiedAccess>]
module BoundOperation =
    let unaryEffect =
        function
        | BoundNegate -> PrimitiveEffect.CheckedArithmetic
        | BoundNot
        | BoundBitNot
        | BoundIntegerConvert _
        | BoundNullPointer
        | BoundPointerNullable
        | BoundPointerIsNotNull
        | BoundViewRead
        | BoundBorrowPlace
        | BoundPointerRead
        | BoundPointerTake
        | BoundOwnedArrayAsPointer
        | BoundPointerReinterpret
        | BoundViewFromRaw _
        | BoundMutViewFromRaw _
        | BoundAssumeNonNull
        | BoundOutTake
        | BoundAssumeInit
        | BoundUninitCreate
        | BoundStringByteCount
        | BoundStringAsBytes
        | BoundBoxGet
        | BoundBoxGetMut
        | BoundBoxIntoInner
        | BoundSharedGet
        | BoundSharedRelease
        | BoundWeakRelease
        | BoundSpanCount
        | BoundMutableSpanCount
        | BoundMutableSpanAsSpan
        | BoundSpanAsPointer
        | BoundMutableSpanAsPointer
        | BoundSpanUtf8View
        | BoundSpanIter
        | BoundMutableSpanIter
        | BoundMutableSpanMut
        | BoundSpanNext
        | BoundMutableSpanNext
        | BoundFixedArrayCount
        | BoundFixedArrayAsSpan
        | BoundFixedArrayAsMutableSpan
        | BoundListCount
        | BoundListCapacity
        | BoundListIsEmpty
        | BoundListAsSpan
        | BoundListAsMutableSpan
        | BoundListIntoIter
        | BoundListNext
        | BoundListDischargeRemaining
        | BoundOwnedArrayFromList
        | BoundSmallListCreate
        | BoundSmallListDischargeRemaining
        | BoundSmallListCount
        | BoundSmallListCapacity
        | BoundSmallListClear
        | BoundSmallListIntoIter
        | BoundSmallListAsSpan
        | BoundSmallListAsMutableSpan
        | BoundRetainedCallbackFinish _
        | BoundProcessArgumentCount _
        | BoundRangeIsEmpty
        | BoundRangeTryLength
        | BoundRangeIter
        | BoundRangeIterNext
        | BoundRangeIterRev -> PrimitiveEffect.Total
        | BoundSharedRetain
        | BoundSharedDowngrade
        | BoundWeakUpgrade -> PrimitiveEffect.ClaimCount
        | BoundProcessArgument _ -> PrimitiveEffect.ProcessArgument

    let binaryEffect =
        function
        | BoundAnd
        | BoundOr
        | BoundBitAnd
        | BoundBitOr
        | BoundBitXor
        | BoundEqual
        | BoundNotEqual
        | BoundLess
        | BoundLessEqual
        | BoundGreater
        | BoundGreaterEqual
        | BoundViewReplace
        | BoundViewSet
        | BoundPointerWrite
        | BoundPointerOffset
        | BoundStringGetByteChecked
        | BoundSpanFromRaw _
        | BoundMutableSpanFromRaw _
        | BoundSpanGetChecked
        | BoundMutableSpanGetChecked
        | BoundMutableSpanGetMutChecked
        | BoundFixedArrayGetChecked
        | BoundFixedArrayGetMutChecked
        | BoundFixedArrayIntoIter
        | BoundListGetChecked
        | BoundSmallListRemove
        | BoundSmallListDrain
        | BoundRetainedCallbackStart _
        | BoundScopeSpawn _
        | BoundStructuredChildStart _
        | BoundRangeContains -> PrimitiveEffect.Total
        | BoundAdd
        | BoundSubtract
        | BoundMultiply
        | BoundDivide
        | BoundRemainder
        | BoundShiftLeft
        | BoundShiftRight -> PrimitiveEffect.CheckedArithmetic
        | BoundSpanPrefix
        | BoundSpanSuffix
        | BoundMutableSpanSplitAt
        | BoundMutableSpanGetDisjointMut
        | BoundFixedArrayIndex
        | BoundSpanSlice
        | BoundMutableSpanSlice -> PrimitiveEffect.CheckedIndex
        | BoundListAddReserved -> PrimitiveEffect.CheckedCapacity
        | BoundRangeIterStepBy -> PrimitiveEffect.CheckedStep

    /// Whether a unary operator changes its receiver (the operand): it mutates it or
    /// creates an exclusive borrow of it. Exhaustive, so a new operator states its answer
    /// (BA3); BoundFlow.changedReceiver is the one consumer.
    let unaryChangesReceiver =
        function
        | BoundFixedArrayAsMutableSpan
        | BoundListAsMutableSpan
        | BoundSmallListAsMutableSpan
        | BoundBoxGetMut
        | BoundMutableSpanMut
        | BoundSpanNext
        | BoundMutableSpanNext
        | BoundListNext
        | BoundRangeIterNext
        | BoundSmallListClear
        | BoundMutableSpanAsPointer
        | BoundOwnedArrayAsPointer
        | BoundMutViewFromRaw _ -> true
        | BoundNegate
        | BoundNot
        | BoundBitNot
        | BoundIntegerConvert _
        | BoundNullPointer
        | BoundPointerNullable
        | BoundPointerIsNotNull
        | BoundViewRead
        | BoundBorrowPlace
        | BoundPointerRead
        | BoundPointerTake
        | BoundPointerReinterpret
        | BoundViewFromRaw _
        | BoundAssumeNonNull
        | BoundOutTake
        | BoundAssumeInit
        | BoundUninitCreate
        | BoundStringByteCount
        | BoundStringAsBytes
        | BoundBoxGet
        | BoundBoxIntoInner
        | BoundSharedGet
        | BoundSharedRelease
        | BoundWeakRelease
        | BoundSpanCount
        | BoundMutableSpanCount
        | BoundMutableSpanAsSpan
        | BoundSpanAsPointer
        | BoundSpanUtf8View
        | BoundSpanIter
        | BoundMutableSpanIter
        | BoundFixedArrayCount
        | BoundFixedArrayAsSpan
        | BoundListCount
        | BoundListCapacity
        | BoundListIsEmpty
        | BoundListAsSpan
        | BoundListIntoIter
        | BoundListDischargeRemaining
        | BoundOwnedArrayFromList
        | BoundSmallListCreate
        | BoundSmallListDischargeRemaining
        | BoundSmallListCount
        | BoundSmallListCapacity
        | BoundSmallListIntoIter
        | BoundSmallListAsSpan
        | BoundRetainedCallbackFinish _
        | BoundProcessArgumentCount _
        | BoundRangeIsEmpty
        | BoundRangeTryLength
        | BoundRangeIter
        | BoundRangeIterRev
        | BoundSharedRetain
        | BoundSharedDowngrade
        | BoundWeakUpgrade
        | BoundProcessArgument _ -> false

    /// How a binary operator changes its receiver (the left operand): it mutates it or
    /// creates an exclusive borrow of it, or, for a span narrowing, only when the result
    /// is a mutable span. Exhaustive (BA3).
    let binaryReceiverChange =
        function
        | BoundFixedArrayGetMutChecked
        | BoundMutableSpanGetMutChecked
        | BoundMutableSpanGetDisjointMut
        | BoundMutableSpanSplitAt
        | BoundMutableSpanSlice
        | BoundMutableSpanFromRaw _
        | BoundSmallListRemove
        | BoundSmallListDrain
        | BoundViewSet
        | BoundViewReplace
        | BoundListAddReserved
        | BoundScopeSpawn _
        | BoundStructuredChildStart _ -> ReceiverChange.Changed
        | BoundSpanPrefix
        | BoundSpanSuffix
        | BoundSpanSlice -> ReceiverChange.ChangedWhenExclusive
        | BoundAnd
        | BoundOr
        | BoundBitAnd
        | BoundBitOr
        | BoundBitXor
        | BoundEqual
        | BoundNotEqual
        | BoundLess
        | BoundLessEqual
        | BoundGreater
        | BoundGreaterEqual
        | BoundPointerWrite
        | BoundPointerOffset
        | BoundStringGetByteChecked
        | BoundSpanFromRaw _
        | BoundSpanGetChecked
        | BoundMutableSpanGetChecked
        | BoundFixedArrayGetChecked
        | BoundFixedArrayIntoIter
        | BoundListGetChecked
        | BoundRetainedCallbackStart _
        | BoundRangeContains
        | BoundAdd
        | BoundSubtract
        | BoundMultiply
        | BoundDivide
        | BoundRemainder
        | BoundShiftLeft
        | BoundShiftRight
        | BoundFixedArrayIndex
        | BoundRangeIterStepBy -> ReceiverChange.Unchanged

    /// The primitive effect of an expression's own operation, or None for a form that is not a
    /// primitive operation (calls, callable calls, panic and trap have their own contracts).
    let expressionEffect (arrayLength: TypeId -> uint64 option) (kind: BoundExpressionKind) =
        match kind with
        | BoundFloatOperation _ -> Some PrimitiveEffect.Total
        | BoundUnary(operation, _) -> Some(unaryEffect operation)
        | BoundBinary(left, BoundFixedArrayIndex, { Kind = BoundUnsignedConstant index }) ->
            Some(PrimitiveEffect.checkedIndex (arrayLength left.Type) (Some index))
        | BoundBinary(_, operation, _) -> Some(binaryEffect operation)
        | BoundListAdd(false, _, _, _, _, _, _) -> Some PrimitiveEffect.CheckedCapacity
        | BoundScratchAllocator _ -> Some PrimitiveEffect.ScratchExhaustion
        | _ -> None

    /// Whether a unary operator's result is a view (or an iterator or element view) of its
    /// operand's storage, so write authority in the result reaches the operand's referent
    /// (CO-R125 referent-root provenance; the loan rows of MirOperation's classification,
    /// without the raw reconstructions and pointer escapes). Exhaustive (BA3).
    let unaryDerivesFromOperand =
        function
        | (BoundBorrowPlace | BoundBoxGet | BoundBoxGetMut | BoundSharedGet)
        | (BoundStringAsBytes | BoundMutableSpanAsSpan | BoundSpanUtf8View | BoundSpanIter)
        | (BoundMutableSpanIter | BoundMutableSpanMut | BoundSpanNext | BoundMutableSpanNext)
        | (BoundFixedArrayAsSpan | BoundFixedArrayAsMutableSpan | BoundListAsSpan | BoundListAsMutableSpan)
        | (BoundSmallListAsSpan | BoundSmallListAsMutableSpan) -> true
        | (BoundNegate | BoundNot | BoundBitNot | BoundIntegerConvert _)
        | (BoundNullPointer | BoundPointerNullable | BoundPointerIsNotNull | BoundViewRead)
        | (BoundPointerRead | BoundPointerTake | BoundOwnedArrayAsPointer | BoundPointerReinterpret)
        | (BoundViewFromRaw _ | BoundMutViewFromRaw _ | BoundAssumeNonNull | BoundOutTake)
        | (BoundAssumeInit | BoundUninitCreate | BoundStringByteCount | BoundBoxIntoInner)
        | (BoundSharedRelease | BoundWeakRelease | BoundSpanCount | BoundMutableSpanCount)
        | (BoundSpanAsPointer | BoundMutableSpanAsPointer | BoundFixedArrayCount | BoundListCount)
        | (BoundListCapacity | BoundListIsEmpty | BoundListIntoIter | BoundListNext)
        | (BoundListDischargeRemaining | BoundOwnedArrayFromList | BoundSmallListCreate | BoundSmallListDischargeRemaining)
        | (BoundSmallListCount | BoundSmallListCapacity | BoundSmallListClear | BoundSmallListIntoIter)
        | (BoundRetainedCallbackFinish _ | BoundProcessArgumentCount _ | BoundRangeIsEmpty | BoundRangeTryLength)
        | (BoundRangeIter | BoundRangeIterNext | BoundRangeIterRev | BoundSharedRetain)
        | (BoundSharedDowngrade | BoundWeakUpgrade | BoundProcessArgument _) -> false

    /// Whether a binary operator's result is a view (or an element place) of its receiver's
    /// (the left operand's) storage, so write authority in the result reaches the receiver's
    /// referent (CO-R125; MirOperation's loan and partition rows, without the raw
    /// reconstructions). An element read (the GetChecked rows) is not a derivation: its result
    /// is the element value, and write authority carried by a token element reaches that
    /// token's own referent, not the receiver's storage, so a token read out of a parameter
    /// span stays caller-local (fail closed; rev-c6-3 R1-5, the element-read precision row).
    /// Exhaustive (BA3).
    let binaryDerivesFromReceiver =
        function
        | BoundMutableSpanGetMutChecked
        | BoundFixedArrayGetMutChecked
        | BoundSpanPrefix
        | BoundSpanSuffix
        | BoundMutableSpanSplitAt
        | BoundMutableSpanGetDisjointMut
        | BoundFixedArrayIndex
        | BoundSpanSlice
        | BoundMutableSpanSlice -> true
        | BoundAnd
        | BoundOr
        | BoundBitAnd
        | BoundBitOr
        | BoundBitXor
        | BoundEqual
        | BoundNotEqual
        | BoundLess
        | BoundLessEqual
        | BoundGreater
        | BoundGreaterEqual
        | BoundViewReplace
        | BoundViewSet
        | BoundPointerWrite
        | BoundPointerOffset
        | BoundStringGetByteChecked
        | BoundSpanGetChecked
        | BoundMutableSpanGetChecked
        | BoundFixedArrayGetChecked
        | BoundListGetChecked
        | BoundSpanFromRaw _
        | BoundMutableSpanFromRaw _
        | BoundFixedArrayIntoIter
        | BoundSmallListRemove
        | BoundSmallListDrain
        | BoundRetainedCallbackStart _
        | BoundScopeSpawn _
        | BoundStructuredChildStart _
        | BoundRangeContains
        | BoundAdd
        | BoundSubtract
        | BoundMultiply
        | BoundDivide
        | BoundRemainder
        | BoundShiftLeft
        | BoundShiftRight
        | BoundListAddReserved
        | BoundRangeIterStepBy -> false

    /// The operands a primitive view derivation reads its referent from (CO-R125): Some [source]
    /// for a derivation (unaryDerivesFromOperand, binaryDerivesFromReceiver, a disjoint
    /// mutable-span get), Some [] for any other primitive operation, and None for a form that
    /// is not a primitive operation.
    let derivationSources (expression: BoundExpression) =
        match expression.Kind with
        | BoundUnary(operation, operand) ->
            Some(
                if unaryDerivesFromOperand operation then
                    [ operand ]
                else
                    []
            )
        | BoundBinary(receiver, operation, _) ->
            Some(
                if binaryDerivesFromReceiver operation then
                    [ receiver ]
                else
                    []
            )
        | BoundMutableSpanGetDisjointMutChecked(receiver, _, _, _, _, _) -> Some [ receiver ]
        | _ -> None

// Scalar constant recipes contain only typed finite scalar syntax. They have no
// runtime values, source AST, or provenance in their structural identity; a demand
// supplies its source range separately. Catalog identities use the generic argument
// TypeId domain, while ValueType is the actual scalar type checked by ConstKind.
type ScalarConstantValue =
    | ScalarInt32 of int32
    | ScalarFloatBits of uint64
    | ScalarInt64 of int64
    | ScalarUnsigned of uint64
    | ScalarBoolean of bool

type ScalarConstantTerm =
    { ValueType: TypeId
      Expression: ScalarConstantExpression }

and ScalarConstantExpression =
    | ScalarValue of ScalarConstantValue
    | ScalarParameter of TypeId
    | ScalarAssociatedConstant of AssociatedConstantSelection
    | ScalarUnary of BoundUnaryOperator * ScalarConstantTerm
    | ScalarBinary of ScalarConstantTerm * BoundBinaryOperator * ScalarConstantTerm

type SemanticConstantArgument =
    { TypeId: TypeId
      Term: ScalarConstantTerm }

// CleanupTarget separates a named cleanup function from a callable environment
// type. Its optional projections let consumers handle each case without inventing
// a function identity for environment-owned cleanup.
[<RequireQualifiedAccess>]
module CleanupTarget =
    let functionId =
        function
        | StaticCleanupTarget target -> Some target
        | CallableEnvironmentCleanupTarget _ -> None

    let typeId =
        function
        | StaticCleanupTarget _ -> None
        | CallableEnvironmentCleanupTarget typeId -> Some typeId

type BoundParameter =
    { LocalId: LocalId
      Name: string
      Role: ParameterRole
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type BoundBody =
    { ResultType: TypeId
      FailureType: TypeId option
      Parameters: BoundParameter list
      Statements: BoundStatement list }

type ConcurrencyPrimitive =
    | RuntimeHostEntry
    | RuntimeScopeSpawn
    | MutexAcquire
    | MutexScopedAcquire
    | RwLockReadAcquire
    | RwLockWriteAcquire
    | RwLockScopedReadAcquire
    | RwLockScopedWriteAcquire
    | LockGuardRelease
    | RetainedCallbackStart
    | RetainedCallbackFinish
    | StructuredCallbackScope
    | StructuredChildStart

type RuntimeLinkRole =
    | ForeignThreadStartSupport
    | ForeignThreadJoinSupport

type CompilerPrimitive =
    | SuspendExecution
    | ProcessArgumentCount
    | ProcessArgument

// CompilerPrimitive supplies the intrinsic execution kind of the finite primitive
// set. Call/execution inference combines this seed with other facts; names alone
// do not grant primitive authority.
[<RequireQualifiedAccess>]
module CompilerPrimitive =
    let execution =
        function
        | SuspendExecution -> Suspending
        | ProcessArgumentCount
        | ProcessArgument -> Direct

type BoundFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      CExported: bool
      UnsafeCallerObligation: bool
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      // Transitively infallible, no Panic and no Trap: published by FunctionSummaries.finalizeFunction
      // from the summaries the binder solved; HIR checks them (PERF-VERIFY-001 T3.9).
      Infallible: bool
      NoPanic: bool
      NoTrap: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      CompilerPrimitive: CompilerPrimitive option
      ActualExecution: ExecutionKind
      PublishedExecution: ExecutionKind
      EntersRuntimeHost: bool
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      Parameters: BoundParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      // Published by FunctionSummaries.finalizeFunction from TakeRetention.compute (C6 B2).
      TakeRetentions: (int * TakeRetention) list
      ResultType: TypeId
      FailureType: TypeId option
      Body: BoundBody
      Origin: TextRange }

type FfiResultProvenance =
    { BackingParameter: int
      LengthParameter: int }

type ImportedFfiBoundary =
    { Convention: CCallingConvention
      NativeDependency: string
      RawFfiAuthenticated: bool
      Blocking: BlockingPolicy
      TreatyIdentity: string option
      ResultProvenance: FfiResultProvenance option }

type UnsafeOperation =
    { Category: UnsafeCategory
      Reason: string
      EnclosingDeclaration: string
      Authority: string option
      Origin: TextRange }

type ImportedFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      DeclarationKey: string
      LinkName: string
      Ffi: ImportedFfiBoundary option
      UnsafeCallerObligation: bool
      OwnerTypeId: TypeId option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      IsCleanup: bool
      HasReceiver: bool
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      // The producer's Take retention summaries as projected (C6 B2); empty where none was published.
      TakeRetentions: (int * TakeRetention) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      MayPanic: bool
      MayTrap: bool
      ActualExecution: ExecutionKind
      Execution: ExecutionKind
      EntersRuntimeHost: bool
      AsyncAbiDigest: string option
      Relations: RelationDescriptor
      LockOrder: LockOrderSummary
      AccessSummary: AccessSummary
      OpaqueAccess: OpaqueAccess option
      // Whether the source states the result relations (the projected FunctionContract bit, CO-R96):
      // a stated contract is read exactly (BorrowIssue.accessIssueKind).
      StatedRelations: bool }

and OpaqueAccess =
    { Construction: Set<TypeId>
      Fields: Set<TypeId * FieldId>
      Operations: Set<TypeId * FieldId * OpaqueReceiverMode * BoundaryAccessKind> }

type CallableContract =
    {
        UnsafeCallerObligation: bool
        Scoped: bool
        Escaping: bool
        /// The obligation permission (CE2): a `must_drop func take` value may own an
        /// environment that carries cleanup obligations, and the type is a MustDrop
        /// root. An unmarked callable admits only obligation-free environments.
        MustDrop: bool
        NoAlloc: bool
        NonBlocking: bool
        Effects: Set<EffectDomain>
        Blocking: BlockingPolicy
        NoPanic: bool
        NoTrap: bool
        Invocation: PassingMode
        ParameterModes: PassingMode list
        ParameterTypes: TypeId list
        ResultType: TypeId
        FailureType: TypeId option
        Execution: ExecutionKind
        EntersRuntimeHost: bool
        // Callable identity carries the same normalized boundary facts as a function.
        // Empty relations mean that no result contract was supplied or inferred; they
        // are not an independence proof at a consuming boundary.
        Relations: RelationDescriptor
        AccessSummary: AccessSummary
    }

/// How one layer's type catalog classifies types for the EL1 reading: the borrow
/// shape of a result, whether a value of a type can back a borrow (None while the
/// type is not known yet, such as a generic parameter), and whether it is a
/// directly held write token (MutView or MutableSpan), and whether a value of a type
/// can hold no view at all (so it carries no loan but its allocation backing).
/// Generic over the type identity: layers classify TypeIds, and callable identity
/// classifies virtual types (a type read under a substitution, VirtualType).
type BorrowClassifierOf<'Type> =
    {
        BorrowShape: 'Type -> BorrowShape<'Type>
        Lends: 'Type -> bool option
        WriteToken: 'Type -> bool
        HoldsNoView: 'Type -> bool
        /// Whether a moved value of the type carries a borrow (Some(Some writable)),
        /// carries none (Some None), or is not known yet (None): its borrowed paths, or
        /// those of what it holds (a Box's payload, a list's elements).
        Carries: 'Type -> bool option option
    }

type BorrowClassifier = BorrowClassifierOf<TypeId>

/// A layer-neutral view of one type for the EL1 classifier: a borrowed leaf (and
/// whether it can write), a composite with named fields and sum cases (whether it
/// is itself a view, whether it lends even without fields, and the values it holds
/// beyond them: an opaque type's representation, a tuple's elements), a type that
/// owns or captures storage it can lend, or a
/// plain value. `held` of a lender or plain value lists the payloads a value holds
/// (a container's elements, a Box, Shared or Weak payload), None when it hides what
/// it holds (a callable's captures, an erased interface value). Generic over the type
/// identity so that projected types (stable keys) read through the same walk.
/// Known held dependencies form one public result path on an owner; its storage
/// ownership does not erase the payload's shared or exclusive carried authority.
type BorrowTypeView<'Type> =
    | BorrowLeaf of writable: bool
    | BorrowComposite of
        view: bool *
        lendsWhenEmpty: bool *
        fields: (string * 'Type) list *
        cases: (string * (string * 'Type) list) list *
        held: 'Type list
    | BorrowLender of held: 'Type list option
    | BorrowPlain of held: 'Type list option

/// A type read under a substitution of generic parameters, without interning the
/// substituted type (CALLABLE-IDENTITY-EL1-001, the virtual-substitution adapter): an
/// application whose own view is not materialized yet reads through its template's
/// view with the template's parameters bound to the (virtual) arguments. `Depth`
/// counts nested template substitutions and is bounded by the classifier's budget.
[<CustomEquality; CustomComparison>]
type VirtualType =
    { Type: TypeId
      Substitution: Map<TypeId, VirtualType>
      Depth: int }

    member private this.Key = this.Type, this.Substitution

    override this.Equals other =
        match other with
        | :? VirtualType as other -> this.Key = other.Key
        | _ -> false

    override this.GetHashCode() = hash this.Key

    interface System.IComparable with
        member this.CompareTo other =
            match other with
            | :? VirtualType as other -> compare this.Key other.Key
            | _ -> invalidArg "other" "not a virtual type"

/// One layer's type facts for the virtual-substitution adapter: its materialized
/// views (`Describe`, None for a scalar or a type not known yet), the application and
/// declared template behind a type without a view, its fixed arrays, and whether a
/// type with none of these is a generic parameter (not known before substitution).
type VirtualBorrowCatalog =
    { StringView: TypeId
      IsParameter: TypeId -> bool
      FixedArrayElement: TypeId -> (TypeId * bool) option
      Describe: TypeId -> BorrowTypeView<TypeId> option
      Application: TypeId -> (TypeId * TypeId list) option
      Template: TypeId -> (TypeId list * BorrowTypeView<TypeId>) option }

// The layer-neutral type classifier supplies result paths, carried authority and
// lending capability from one type view. Copy admission remains its caller's
// concern. Each carried walk owns fresh per-root graph state; hidden captures
// retain their separate callable/erasure contract instead of exposing payloads.
[<RequireQualifiedAccess>]
module BorrowClassifier =
    // Carried authority is a property of all reachable payloads, including an
    // owner's unnamed payload and nonempty array elements. Walk the type graph
    // once per root; a borrowed field must not stop a writable sibling's walk.
    let private carriedOver
        (isStringView: 'Type -> bool)
        (isParameter: 'Type -> bool)
        (fixedArrayElement: 'Type -> ('Type * bool) option)
        (describe: 'Type -> BorrowTypeView<'Type> option)
        (typeId: 'Type)
        =
        let reached = System.Collections.Generic.HashSet<'Type>(HashIdentity.Structural)
        let pending = System.Collections.Generic.Stack<'Type>([ typeId ])
        let mutable unknown = false
        let mutable carried = false
        let mutable writable = false

        while pending.Count > 0 do
            let current = pending.Pop()

            if reached.Add current then
                if isStringView current then
                    carried <- true
                elif isParameter current then
                    unknown <- true
                else
                    match fixedArrayElement current with
                    | Some(_, true) -> ()
                    | Some(element, false) -> pending.Push element
                    | None ->
                        match describe current with
                        | Some(BorrowLeaf writes) ->
                            carried <- true
                            writable <- writable || writes
                        | Some(BorrowComposite(view, _, fields, cases, held)) ->
                            carried <- carried || view

                            (fields |> List.map snd) @ (cases |> List.collect (snd >> List.map snd)) @ held
                            |> List.iter pending.Push
                        | Some(BorrowLender(Some held))
                        | Some(BorrowPlain(Some held)) -> held |> List.iter pending.Push
                        // Hidden captures retain their existing callable/erasure
                        // contract; no representation path is invented here.
                        | Some(BorrowLender None)
                        | Some(BorrowPlain None)
                        | None -> ()

        if unknown then None
        elif carried then Some(Some writable)
        else Some None

    /// Whether a value of the type can hold a view anywhere it holds values: in a
    /// field, case, element, payload or capture. A string view, a generic parameter
    /// (not known before substitution) and what hides what it holds can; a type met
    /// again on the same path adds nothing new (a recursive type holds a view only
    /// through some other member). `describe` is None only for a scalar. The one walk
    /// behind HoldsNoView for every layer, including projected types.
    let mayHoldViewOver
        (isStringView: 'Type -> bool)
        (isParameter: 'Type -> bool)
        (fixedArrayElement: 'Type -> ('Type * bool) option)
        (describe: 'Type -> BorrowTypeView<'Type> option)
        : 'Type -> bool =
        let rec mayHoldView visiting typeId =
            let anyHolds = List.exists (mayHoldView (Set.add typeId visiting))

            if isStringView typeId || isParameter typeId then
                true
            elif Set.contains typeId visiting then
                false
            else
                match fixedArrayElement typeId with
                | Some(_, true) -> false
                | Some(element, false) -> anyHolds [ element ]
                | None ->
                    match describe typeId with
                    | Some(BorrowLeaf _) -> true
                    | Some(BorrowComposite(view, _, fields, cases, held)) ->
                        view
                        || anyHolds (List.map snd fields)
                        || anyHolds (cases |> List.collect (snd >> List.map snd))
                        || anyHolds held
                    | Some(BorrowLender None)
                    | Some(BorrowPlain None) -> true
                    | Some(BorrowLender(Some held))
                    | Some(BorrowPlain(Some held)) -> anyHolds held
                    | None -> false

        mayHoldView Set.empty

    /// The one classifier over a layer's type view, so the binder, HIR and MIR read
    /// every contract the same way. `describe` is None for a type without a
    /// definition (a scalar); `isParameter` marks a generic parameter, whose borrows
    /// are not known before substitution.
    let createOver
        (isStringView: 'Type -> bool)
        (isParameter: 'Type -> bool)
        (fixedArrayElement: 'Type -> ('Type * bool) option)
        (describe: 'Type -> BorrowTypeView<'Type> option)
        : BorrowClassifierOf<'Type> =
        let carries = carriedOver isStringView isParameter fixedArrayElement describe

        let carriedShape typeId =
            match carries typeId with
            | None -> UnknownBorrow
            | Some None -> NoBorrow
            | Some(Some false) -> ReadOnlyBorrow
            | Some(Some true) -> WritableBorrow

        let rec shape typeId =
            if isStringView typeId then
                ReadOnlyBorrow
            else
                match fixedArrayElement typeId with
                | Some(_, true) -> NoBorrow
                // An array is one borrowed path: it can write when an element can.
                | Some(_, false) -> carriedShape typeId
                | None when isParameter typeId -> UnknownBorrow
                | None ->
                    match describe typeId with
                    | Some(BorrowLeaf false) -> ReadOnlyBorrow
                    | Some(BorrowLeaf true) -> WritableBorrow
                    // An opaque type (the only composite that lends when empty) is an
                    // owner: a boundary path stops at it (as relation inference's
                    // publicPath stops), so it is one borrowed path over what it holds.
                    | Some(BorrowComposite(_, true, _, _, _)) -> carriedShape typeId
                    | Some(BorrowComposite(view, _, fields, cases, _)) ->
                        let children =
                            (fields |> List.map (fun (name, field) -> [ name ], field))
                            @ (cases
                               |> List.collect (fun (case, fields) ->
                                   match fields with
                                   | [ _, field ] -> [ [ case ], field ]
                                   | values -> values |> List.map (fun (name, field) -> [ case; name ], field)))

                        // A view struct is itself borrowed: without a borrowed field it
                        // is one read-only path.
                        if
                            view
                            && children
                               |> List.forall (fun (_, child) -> BodylessReading.borrowedPaths shape child = Some [])
                        then
                            ReadOnlyBorrow
                        else
                            BorrowPaths children
                    | Some(BorrowLender(Some _))
                    | Some(BorrowPlain(Some _)) -> carriedShape typeId
                    | Some(BorrowLender None)
                    | Some(BorrowPlain None)
                    | None -> NoBorrow

        let lends typeId =
            if isParameter typeId then
                None
            elif isStringView typeId || fixedArrayElement typeId |> Option.isSome then
                Some true
            else
                match describe typeId with
                | Some(BorrowLeaf _)
                | Some(BorrowLender _) -> Some true
                | Some(BorrowComposite(view, lendsWhenEmpty, fields, cases, _)) ->
                    Some(
                        view
                        || lendsWhenEmpty
                        || not fields.IsEmpty
                        || (cases |> List.exists (snd >> List.isEmpty >> not))
                    )
                | Some(BorrowPlain _)
                | None -> Some false

        let writeToken typeId =
            fixedArrayElement typeId |> Option.isNone
            && describe typeId = Some(BorrowLeaf true)

        let mayHoldView =
            mayHoldViewOver isStringView isParameter fixedArrayElement describe

        { BorrowShape = shape
          Lends = lends
          WriteToken = writeToken
          HoldsNoView = mayHoldView >> not
          Carries = carries }

    let create
        (stringView: TypeId)
        (isParameter: TypeId -> bool)
        (fixedArrayElement: TypeId -> (TypeId * bool) option)
        (describe: TypeId -> BorrowTypeView<TypeId> option)
        : BorrowClassifier =
        createOver ((=) stringView) isParameter fixedArrayElement describe

    /// The nested template substitutions one virtual walk may enter. A polymorphically
    /// recursive application (`G[T]` holding `G[Box[T]]`) spends it and reads as not
    /// known yet, never as independence, so the walk terminates.
    [<Literal>]
    let VirtualSubstitutionBudget = 16

    let private mapView (map: 'A -> 'B) (view: BorrowTypeView<'A>) : BorrowTypeView<'B> =
        let fields values =
            values |> List.map (fun (name, value) -> name, map value)

        match view with
        | BorrowLeaf writable -> BorrowLeaf writable
        | BorrowComposite(isView, lendsWhenEmpty, values, cases, held) ->
            BorrowComposite(
                isView,
                lendsWhenEmpty,
                fields values,
                cases |> List.map (fun (name, values) -> name, fields values),
                List.map map held
            )
        | BorrowLender held -> BorrowLender(Option.map (List.map map) held)
        | BorrowPlain held -> BorrowPlain(Option.map (List.map map) held)

    /// A type without substitution, as the virtual classifier reads it.
    let virtualRoot typeId =
        { Type = typeId
          Substitution = Map.empty
          Depth = 0 }

    /// The virtual-substitution adapter: the one classifier over a layer's facts that
    /// reads an unmaterialized application through its template's view, binding the
    /// template's parameters to the virtual arguments. It interns nothing and forces no
    /// declaration; past VirtualSubstitutionBudget a type reads as not known yet.
    let createVirtual (catalog: VirtualBorrowCatalog) : BorrowClassifierOf<VirtualType> =
        let rec resolve (value: VirtualType) =
            match Map.tryFind value.Type value.Substitution with
            | Some bound -> resolve bound
            | None -> value

        let lift (value: VirtualType) typeId =
            { Type = typeId
              Substitution = value.Substitution
              Depth = value.Depth }

        let describe (value: VirtualType) =
            let value = resolve value

            match catalog.Describe value.Type with
            | Some view -> Some(mapView (lift value) view)
            | None ->
                match catalog.Application value.Type with
                | Some(template, arguments) when value.Depth < VirtualSubstitutionBudget ->
                    match catalog.Template template with
                    | Some(parameters, view) when parameters.Length = arguments.Length ->
                        let bound =
                            List.zip parameters (arguments |> List.map (lift value >> resolve))
                            |> Map.ofList

                        let depth =
                            1
                            + (bound
                               |> Map.fold (fun depth _ (argument: VirtualType) -> max depth argument.Depth) value.Depth)

                        view
                        |> mapView (fun typeId ->
                            { Type = typeId
                              Substitution = bound
                              Depth = depth })
                        |> Some
                    | _ -> None
                | _ -> None

        let fixedArrayElement (value: VirtualType) =
            let value = resolve value

            catalog.FixedArrayElement value.Type
            |> Option.map (fun (element, empty) -> lift value element, empty)

        let isParameter (value: VirtualType) =
            let value = resolve value

            catalog.FixedArrayElement value.Type |> Option.isNone
            && describe value |> Option.isNone
            && (catalog.IsParameter value.Type
                || catalog.Application value.Type |> Option.isSome)

        createOver (fun value -> (resolve value).Type = catalog.StringView) isParameter fixedArrayElement describe

    /// Whether an input root of a signature holds no view: no value of its type
    /// (`parameterTypes`, receiver at zero) can hold one, so a value supplied for it
    /// carries no loan but its allocation backing (RelationDescriptor.refines). False
    /// for any other root and for a type that may hold a view: a container, owner or
    /// capture of a view, a generic parameter, or an erased value.
    let holdsNoView (classifier: BorrowClassifier) hasReceiver (parameterTypes: TypeId list) place =
        BoundarySignature.item hasReceiver place parameterTypes
        |> Option.exists classifier.HoldsNoView

    /// The authority with which an input of this mode and type backs a result path:
    /// Some None when it cannot back one, None while its type is not known yet. A Take
    /// input is a transfer source when its value can carry a borrow (BA1): its
    /// storage dies with the callee, so only the dependencies it carries count,
    /// including those of what it holds (a moved Box's payload).
    let authority (classifier: BorrowClassifierOf<'Type>) mode (typeId: 'Type) =
        match mode with
        | Take -> classifier.Carries typeId |> Option.map (Option.map TransferSource)
        | Look when classifier.WriteToken typeId -> Some(Some WriteTokenSource)
        | Look ->
            classifier.Lends typeId
            |> Option.map (fun lends -> if lends then Some SharedSource else None)
        | Change ->
            classifier.Lends typeId
            |> Option.map (fun lends -> if lends then Some ExclusiveSource else None)

    /// The EL1 sources among a boundary's inputs (the receiver first when there is
    /// one): every input whose mode and type can back a result path. None while an
    /// input's type is not known yet.
    let parameterSources
        (classifier: BorrowClassifierOf<'Type>)
        hasReceiver
        (modes: PassingMode list)
        (types: 'Type list)
        =
        List.zip modes types
        |> List.indexed
        |> List.fold
            (fun sources (index, (mode, typeId)) ->
                sources
                |> Option.bind (fun sources ->
                    authority classifier mode typeId
                    |> Option.map (fun authority ->
                        match authority with
                        | Some authority ->
                            let root =
                                match hasReceiver, index with
                                | true, 0 -> ReceiverRoot
                                | true, index -> ParameterRoot(index - 1)
                                | false, index -> ParameterRoot index

                            sources
                            @ [ { Place = { Root = root; Path = [] }
                                  Authority = authority } ]
                        | None -> sources)))
            (Some [])

    /// The relations a caller applies for a boundary's undescribed result paths: the
    /// EL1 reading, and for a path without a reading every exclusive-capable source
    /// exclusively (BodylessReading.conservative). Missing facts are never
    /// independence; an undetermined reading adds nothing, and its consumer decides.
    let conservativeReading
        (classifier: BorrowClassifier)
        (sources: BodylessSource list option)
        (statedRelations: BoundaryRelation list)
        resultType
        =
        match BodylessReading.read classifier.BorrowShape sources statedRelations resultType with
        | ReadingAdds added -> added
        | ReadingMissing(problems, added) ->
            let sources = sources |> Option.defaultValue []
            added @ (problems |> List.collect (BodylessReading.conservative sources))
        | ReadingUndetermined -> []

    /// BA11 (T4.1): the contract of a slot whose published descriptor describes no
    /// result path because its completion could not read it, at one conformance. A slot
    /// over Self or an interface parameter (`From[T]`'s `From(take value: T): Self`) is
    /// read only where its signature is concrete: the member's signature (`modes`, `types`,
    /// receiver first). Only BA11's reading is added: a borrowed result path whose EL1
    /// reading is a transfer alone (a lone Take input whose value carries borrows, or Take
    /// inputs backing a read-only path), `backed_by(result, input)`. A transfer lends
    /// nothing, so the result only keeps what the supplied values carry. Every other path
    /// stays undescribed: one with a lending source, and one without a reading (EL1 rule 3
    /// with several exclusive-capable sources, a transfer included, or no source). A slot
    /// that states or was completed with any result fact is unchanged. Conformance
    /// admission (MirSummaryScheduler) and every caller through the slot (BorrowCalls)
    /// read this one function, so source and source-free consumers agree.
    let instantiatedSlotReading
        (classifier: BorrowClassifierOf<'Type>)
        hasReceiver
        (modes: PassingMode list)
        (types: 'Type list)
        (resultType: 'Type)
        (stated: RelationDescriptor)
        =
        let statedRelations = RelationDescriptor.relations stated

        let describesResult =
            statedRelations
            |> List.exists (fun relation ->
                RelationDescriptor.places relation
                |> List.exists (fun place -> place.Root = ResultRoot))

        let sources = parameterSources classifier hasReceiver modes types

        let transfer place =
            sources
            |> Option.defaultValue []
            |> List.exists (fun source ->
                source.Place = place
                && (match source.Authority with
                    | TransferSource _ -> true
                    | SharedSource
                    | ExclusiveSource
                    | WriteTokenSource -> false))

        // A path's reading is BA11's when it is one backing by transfer sources alone.
        let transferOnly (added: BoundaryRelation list) =
            added
            |> List.groupBy (function
                | SharedBorrow(target, _)
                | ExclusiveBorrow(target, _)
                | BackedBy(target, _) -> Some target
                | _ -> None)
            |> List.collect (fun (_, relations) ->
                match relations with
                | [ BackedBy(_, backing) as relation ] when List.forall transfer backing -> [ relation ]
                | _ -> [])

        if RelationDescriptor.isUnspecified stated || describesResult then
            stated
        else
            match BodylessReading.read classifier.BorrowShape sources statedRelations resultType with
            | ReadingAdds added
            | ReadingMissing(_, added) ->
                match transferOnly added with
                | [] -> stated
                | added ->
                    RelationDescriptor.create (statedRelations @ added)
                    |> Result.defaultValue stated
            | ReadingUndetermined -> stated

[<RequireQualifiedAccess>]
module CallableContract =
    /// The ownership roots of a callable type (CE2, CE3), one rule for every layer's
    /// catalog: a `func take` value owns its environment, so it is MoveOnly; a
    /// `must_drop` value may carry cleanup obligations, so it is also a MustDrop root.
    let moveOnlyRoot (contract: CallableContract) =
        contract.Invocation = Take || contract.MustDrop

    let mustDropRoot (contract: CallableContract) = contract.MustDrop

    /// Whether a callable type is a storage owner (CE1): an unmarked `func take` value owns an
    /// obligation-free environment, which every end of its ownership other than invocation
    /// reclaims through the descriptor's cleanup word. A repeatable value is borrow-only; a
    /// `must_drop` one is disposed of explicitly.
    let storageRoot (contract: CallableContract) =
        contract.Invocation = Take && not contract.MustDrop

    let hasResultFact (contract: CallableContract) =
        RelationDescriptor.relations contract.Relations
        |> List.exists (function
            | Owned { Root = ResultRoot }
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _) -> true
            | _ -> false)

    /// The EL1 sources of a callable boundary: the environment by invocation mode
    /// (shared for Look, exclusive for Change, none for take, which destroys it) and
    /// every parameter the classifier admits. None while an input is not known yet.
    /// A consumed environment is not read as a transfer source by default: a caller
    /// cannot yet follow a closure's Take captures into the result, so such a result
    /// needs stated facts (SEM357), which stays sound.
    let private sourcesOver
        (classifier: BorrowClassifierOf<'Type>)
        (lift: TypeId -> 'Type)
        (contract: CallableContract)
        =
        let environment =
            match contract.Invocation with
            | Look ->
                Some
                    [ { Place = { Root = EnvironmentRoot; Path = [] }
                        Authority = SharedSource } ]
            | Change ->
                Some
                    [ { Place = { Root = EnvironmentRoot; Path = [] }
                        Authority = ExclusiveSource } ]
            | Take -> Some []

        Option.map2
            (@)
            environment
            (BorrowClassifier.parameterSources
                classifier
                false
                contract.ParameterModes
                (List.map lift contract.ParameterTypes))

    let sources (classifier: BorrowClassifier) (contract: CallableContract) = sourcesOver classifier id contract

    let private readingOver (classifier: BorrowClassifierOf<'Type>) lift (contract: CallableContract) =
        BodylessReading.read
            classifier.BorrowShape
            (sourcesOver classifier lift contract)
            (RelationDescriptor.relations contract.Relations)
            (lift contract.ResultType)

    /// The EL1 reading of a callable contract's undescribed result paths.
    let reading (classifier: BorrowClassifier) (contract: CallableContract) = readingOver classifier id contract

    let private completedOver (classifier: BorrowClassifierOf<'Type>) lift (contract: CallableContract) =
        match readingOver classifier lift contract with
        | ReadingAdds(_ :: _ as added) ->
            { contract with
                Relations =
                    RelationDescriptor.relations contract.Relations @ added
                    |> RelationDescriptor.create
                    |> Result.defaultWith (fun _ -> invalidOp "EL1 callable reading is not canonical") }
        | ReadingAdds []
        | ReadingUndetermined
        | ReadingMissing _ -> contract

    /// The contract with its EL1 reading stored (decision RE3), so an implied reading
    /// and the equivalent explicit annotation are one callable identity. A contract
    /// whose reading is undetermined or missing is returned unchanged; its use reads
    /// or rejects it.
    let completed (classifier: BorrowClassifier) (contract: CallableContract) = completedOver classifier id contract

    /// The callable identity key (CALLABLE-IDENTITY-EL1-001): the contract completed
    /// over the virtual-substitution classifier, so every interning funnel of every
    /// layer keys equal readings alike, whatever has been materialized so far.
    let identity (classifier: BorrowClassifierOf<VirtualType>) (contract: CallableContract) =
        completedOver classifier BorrowClassifier.virtualRoot contract

    /// Whether a contract's identity reading is not determined yet: over a generic
    /// parameter, or over a nominal whose view is not known yet (a provisional identity
    /// that reconciliation settles once the nominal completes).
    let identityPending (classifier: BorrowClassifierOf<VirtualType>) (contract: CallableContract) =
        readingOver classifier BorrowClassifier.virtualRoot contract = ReadingUndetermined

    // `known`: whether the supplied relations are known (a stated reading or a body's
    // inferred summary). Only known relations are widened over the result's borrowed paths;
    // a readingless callable type's relations are unknown at a coercion (BP-R224).
    let private admitsRelations known (classifier: BorrowClassifier) (required: CallableContract) actualRelations =
        let stated = RelationDescriptor.relations required.Relations

        let overlaps (left: BoundaryPlace) (right: BoundaryPlace) =
            let shared = min left.Path.Length right.Path.Length

            left.Root = right.Root
            && List.take shared left.Path = List.take shared right.Path

        let shape =
            BodylessReading.sharedOnWritable classifier.BorrowShape stated required.ResultType

        let sharedOnWritable =
            match shape with
            | Some targets -> targets
            | None ->
                let exclusive =
                    RelationDescriptor.relations actualRelations
                    |> List.choose (function
                        | ExclusiveBorrow({ Root = ResultRoot } as target, _) -> Some target
                        | _ -> None)

                // A stated mixed-authority pair names its writable place itself (FN3 stage 2):
                // its shared half is not counted here, and refinement matches it kind for kind
                // through the stated exclusive partner.
                let paired target =
                    stated
                    |> List.exists (function
                        | ExclusiveBorrow(partner, _) -> partner = target
                        | _ -> false)

                stated
                |> List.choose (function
                    | SharedBorrow({ Root = ResultRoot } as target, _) when
                        not (paired target) && exclusive |> List.exists (overlaps target)
                        ->
                        Some target
                    | _ -> None)

        // A borrow of a result place that is not itself a borrowed path reaches the result's
        // views only through the borrowed paths under it, so it is that borrow of each of them:
        // an application's contract is widened to the whole result (BodylessReading.bodyBound),
        // a callable's reading names each path (a generic closure's instance, JOINS g02). Its
        // backing is read the same way; the backing of a part that holds no view needs no
        // atom, since a call through a callable value follows the result into every
        // allocation-backed argument and capture (G10B, BorrowRecovery.undescribedBacking).
        // Read only over a known result shape and known relations; an unknown one is
        // unchanged.
        let actualRelations =
            match BodylessReading.borrowedPaths classifier.BorrowShape required.ResultType with
            | _ when not known -> Some actualRelations
            | None -> Some actualRelations
            | Some paths ->
                let under (target: BoundaryPlace) =
                    let below =
                        paths
                        |> List.map fst
                        |> List.filter (fun path ->
                            path.Length >= target.Path.Length
                            && List.take target.Path.Length path = target.Path)

                    if below.IsEmpty || below = [ target.Path ] then
                        [ target ]
                    else
                        below |> List.map (fun path -> { target with Path = path })

                RelationDescriptor.relations actualRelations
                |> List.collect (function
                    | SharedBorrow({ Root = ResultRoot } as target, sources) ->
                        under target |> List.map (fun place -> SharedBorrow(place, sources))
                    | ExclusiveBorrow({ Root = ResultRoot } as target, sources) ->
                        under target |> List.map (fun place -> ExclusiveBorrow(place, sources))
                    | BackedBy({ Root = ResultRoot } as target, sources) ->
                        under target |> List.map (fun place -> BackedBy(place, sources))
                    | relation -> [ relation ])
                |> List.distinct
                |> RelationDescriptor.create
                |> Result.toOption

        // FN3 class A (the upper bound) needs a known result shape; an unknown one (a generic
        // result) keeps the fact-count refinement, so no instance refuses what this admits.
        let refine =
            if shape.IsSome then
                RelationDescriptor.refines
            else
                RelationDescriptor.refinesExact

        sharedOnWritable.IsEmpty
        && (actualRelations
            |> Option.exists (
                RelationDescriptor.satisfiesBy
                    refine
                    (BoundarySignature.create false (Some required.Invocation) required.ParameterModes)
                    (BorrowClassifier.holdsNoView classifier false required.ParameterTypes)
                    (BodylessReading.writableResultPlace classifier.BorrowShape required.ResultType)
                    (completed classifier required).Relations
            ))

    /// Whether a callable value whose relations are `actualRelations` may stand where
    /// `required` is expected, comparing completed EL1 readings (RE3). A required
    /// contract that states a shared borrow of a writable result path admits nothing:
    /// its callers would keep reading a source that an exclusive result borrows. While
    /// the result's shape is not known (a generic result type, checked once for every
    /// instantiation), a path the supplied value borrows exclusively counts as writable,
    /// so a shared requirement on it is not admitted either.
    let admits classifier required actualRelations =
        admitsRelations true classifier required actualRelations

    /// The result paths of a callable contract that have no reading; a call or
    /// coercion through such a contract needs its facts stated (SEM357).
    let missingReading (classifier: BorrowClassifier) (contract: CallableContract) =
        match reading classifier contract with
        | ReadingMissing(problems, _) -> problems
        | ReadingAdds _
        | ReadingUndetermined -> []

    /// The relations a caller applies to a call through a callable value: the stated
    /// facts plus the EL1 reading of any undescribed result path. A path without a
    /// reading, which only a substituted generic contract can still carry here, is
    /// loaned conservatively; missing facts are never read as independence. The facts
    /// keep the callable's own coordinates.
    let callerRelations (classifier: BorrowClassifier) (contract: CallableContract) =
        let added =
            BorrowClassifier.conservativeReading
                classifier
                (sources classifier contract)
                (RelationDescriptor.relations contract.Relations)
                contract.ResultType

        match added with
        | [] -> contract.Relations
        | added ->
            RelationDescriptor.relations contract.Relations @ added
            |> RelationDescriptor.create
            |> Result.defaultWith (fun _ -> invalidOp "conservative callable relations are not canonical")

    // Compatibility compares completed contracts; declaration lookup remains in the driver.
    let invocationAdmits required actual =
        match required, actual with
        | Look, Look
        | Change, (Look | Change)
        | Take, _ -> true
        | _ -> false

    let satisfies neverType (classifier: BorrowClassifier) (required: CallableContract) (actual: CallableContract) =
        let relationFactsSatisfy =
            admitsRelations
                (List.isEmpty (missingReading classifier actual))
                classifier
                required
                (completed classifier actual).Relations

        let accessFactsSatisfy =
            AccessSummary.accesses required.AccessSummary |> List.isEmpty
            || (not (AccessSummary.accesses actual.AccessSummary |> List.isEmpty)
                && AccessSummary.refines required.AccessSummary actual.AccessSummary)

        let result =
            required.UnsafeCallerObligation = actual.UnsafeCallerObligation
            && (required.Scoped || not actual.Scoped)
            && (not required.Escaping || actual.Escaping)
            // CE2: an unmarked (obligation-free) value widens into a `must_drop`
            // requirement; a `must_drop` value never satisfies an unmarked one.
            && (required.MustDrop || not actual.MustDrop)
            && (not required.NoAlloc || actual.NoAlloc)
            && (not required.NonBlocking || actual.NonBlocking)
            && EffectFacts.within
                { Domains = required.Effects
                  Blocking = required.Blocking }
                { Domains = actual.Effects
                  Blocking = actual.Blocking }
            && (not required.NoPanic || actual.NoPanic)
            && (not required.NoTrap || actual.NoTrap)
            && invocationAdmits required.Invocation actual.Invocation
            && required.ParameterModes = actual.ParameterModes
            && required.ParameterTypes = actual.ParameterTypes
            && required.ResultType = actual.ResultType
            && (required.FailureType = actual.FailureType
                || (actual.FailureType.IsNone
                    && required.FailureType = neverType
                    && neverType.IsSome))
            && (required.Execution = Selectable || required.Execution = actual.Execution)
            && required.EntersRuntimeHost = actual.EntersRuntimeHost
            && relationFactsSatisfy
            && accessFactsSatisfy

        result


    // A Change parameter writes into the caller's slot as well as reading it.
    // Scope is the existing borrow-tracked exception; every other obligation
    // must survive replacement in both directions.
    let argumentAdmits neverType classifier writesBack required actual =
        satisfies neverType classifier required actual
        && (not writesBack
            || satisfies neverType classifier actual { required with Scoped = actual.Scoped })


type SemanticTypeKind =
    | StructType
    | ViewStructType
    | EnumType
    | FlagsEnumType
    | UnionType
    | FailureSetType of TypeId list
    | TupleType of TypeId list
    | OpaqueType of TypeId
    | ErasedInterfaceType of InterfaceId
    | BoxType of TypeId
    | ViewType of TypeId
    | MutViewType of TypeId
    | SpanType of TypeId
    | MutableSpanType of TypeId
    | ListType of TypeId
    | SmallListType of TypeId * TypeId * ConstantExtent
    | SmallListIteratorType of TypeId
    | OwnedArrayType of TypeId
    | SharedType of TypeId
    | WeakType of TypeId
    | AtomicType of TypeId
    | RawPointerType of CPointerKind * TypeId
    | CFunctionPointerType of CCallingConvention * TypeId list * TypeId
    | CallableType of CallableContract

[<RequireQualifiedAccess>]
module SemanticTypeKind =
    let isUnion =
        function
        | UnionType
        | FailureSetType _ -> true
        | _ -> false

type FiniteScalarKind =
    | RepresentedEnum
    | FlagsDomain of allBits: uint64

type FiniteScalarFacts =
    { IntegerType: TypeId
      Signed: bool
      Width: int
      Kind: FiniteScalarKind }

module FiniteScalarConversion =
    let admits
        builtins
        mode
        source
        target
        (sourceFacts: FiniteScalarFacts option)
        targetIsFlags
        (targetFacts: FiniteScalarFacts option)
        =
        IntegerConversion.admits builtins mode source target
        || (mode = ExactIntegerConversion
            && match sourceFacts with
               | Some facts -> facts.IntegerType = target
               | None -> false)
        || (mode = TruncatingIntegerConversion
            && targetIsFlags
            && match targetFacts with
               | Some facts -> facts.IntegerType = source
               | None -> false)

type FiniteScalarCaseRole =
    | OrdinaryEnumCase
    | FlagsAtom
    | FlagsComposite

module FiniteScalarAdmission =
    type CaseFact =
        { DiscriminantBits: uint64 option
          FlagsRole: FiniteScalarCaseRole
          HasFields: bool }

    let builtinShape =
        BuiltinTypeIdentity.integerShape IntegerConversion.targetPointerBits

    let private unsignedLimit width =
        if width = 64 then
            System.UInt64.MaxValue
        else
            (1UL <<< width) - 1UL

    let private signedLimit width =
        if width = 64 then
            int64 System.Int64.MinValue, int64 System.Int64.MaxValue
        else
            let max = (1L <<< (width - 1)) - 1L
            -max - 1L, max

    let canonicalBits signed width bits =
        if width = 64 then
            bits
        elif signed then
            let shift = 64 - width
            uint64 ((int64 bits <<< shift) >>> shift)
        else
            bits &&& unsignedLimit width

    let inRange signed width bits =
        canonicalBits signed width bits = bits
        && if signed then
               let minValue, maxValue = signedLimit width
               let shift = 64 - width
               let value = (int64 bits <<< shift) >>> shift
               value >= minValue && value <= maxValue
           else
               bits <= unsignedLimit width

    let private powerOfTwo bits =
        bits <> 0UL && (bits &&& (bits - 1UL)) = 0UL

    let private representedCases signed width (cases: CaseFact list) =
        let bits =
            cases
            |> List.choose (fun case ->
                match case.DiscriminantBits, case.FlagsRole, case.HasFields with
                | Some value, OrdinaryEnumCase, false when inRange signed width value -> Some value
                | _ -> None)

        bits.Length = cases.Length
        && (bits |> List.distinct |> List.length) = bits.Length

    let private flagsCases width allBits (cases: CaseFact list) =
        let rec walk atoms composites remaining =
            match remaining with
            | [] ->
                let combined = atoms |> List.fold (|||) 0UL
                combined = allBits && (atoms |> List.distinct |> List.length) = atoms.Length
            | case :: rest ->
                match case.DiscriminantBits, case.FlagsRole, case.HasFields with
                | Some bits, FlagsAtom, false when inRange false width bits && powerOfTwo bits ->
                    walk (bits :: atoms) composites rest
                | Some bits, FlagsComposite, false when inRange false width bits && (bits &&& ~~~allBits) = 0UL ->
                    walk atoms (bits :: composites) rest
                | _ -> false

        walk [] [] cases

    let invalid
        (admittedInteger: TypeId -> (int * bool) option)
        isEnum
        isFlags
        (facts: FiniteScalarFacts option)
        (cases: CaseFact list)
        =
        let tagOnly = cases |> List.forall (fun case -> not case.HasFields)

        match isEnum, isFlags, facts with
        | false, false, Some _ -> true
        | false, false, None ->
            cases
            |> List.exists (fun case -> case.DiscriminantBits.IsSome || case.FlagsRole <> OrdinaryEnumCase)
        | true, true, _ -> true
        | true, false, None ->
            not tagOnly
            || cases.IsEmpty
            || (cases
                |> List.exists (fun case -> case.DiscriminantBits.IsSome || case.FlagsRole <> OrdinaryEnumCase))
        | true, false, Some facts ->
            match admittedInteger facts.IntegerType, facts.Kind with
            | Some(width, signed), RepresentedEnum when
                width = facts.Width
                && signed = facts.Signed
                && tagOnly
                && representedCases signed width cases
                ->
                false
            | _ -> true
        | false, true, None -> true
        | false, true, Some facts ->
            match admittedInteger facts.IntegerType, facts.Kind with
            | Some(width, signed), FlagsDomain allBits when
                width = facts.Width
                && signed = facts.Signed
                && not signed
                && tagOnly
                && flagsCases width allBits cases
                ->
                false
            | _ -> true

    let invalidProjected isEnum isFlags representationKeyPresent (shape: (int * bool) option) (cases: CaseFact list) =
        let tagOnly = cases |> List.forall (fun case -> not case.HasFields)

        match isEnum, isFlags, representationKeyPresent, shape with
        | false, false, true, _ -> true
        | false, false, false, _ ->
            cases
            |> List.exists (fun case -> case.DiscriminantBits.IsSome || case.FlagsRole <> OrdinaryEnumCase)
        | true, true, _, _ -> true
        | true, false, false, _ ->
            not tagOnly
            || cases.IsEmpty
            || (cases
                |> List.exists (fun case -> case.DiscriminantBits.IsSome || case.FlagsRole <> OrdinaryEnumCase))
        | true, false, true, None -> true
        | true, false, true, Some(width, signed) -> not tagOnly || not (representedCases signed width cases)
        | false, true, false, _ -> true
        | false, true, true, None -> true
        | false, true, true, Some(_, true) -> true
        | false, true, true, Some(width, false) ->
            let allBits =
                cases
                |> List.choose (fun case ->
                    match case.FlagsRole, case.DiscriminantBits with
                    | FlagsAtom, Some bits -> Some bits
                    | _ -> None)
                |> List.fold (|||) 0UL

            not tagOnly || not (flagsCases width allBits cases)

type SemanticField =
    { FieldId: FieldId
      Name: string
      Type: TypeId
      Origin: TextRange }

type SemanticTypeDefinition =
    { TypeId: TypeId
      Name: string
      Exported: bool
      Sealed: bool
      InlineOpaque: bool
      ModuleOwned: bool
      Kind: SemanticTypeKind
      Representation: CRepresentation option
      MoveOnlyRoot: bool
      MustDropRoot: bool
      NoSendRoot: bool
      NoSuspendRoot: bool
      Fields: SemanticField list
      Cases: SemanticCase list
      FiniteScalar: FiniteScalarFacts option
      Origin: TextRange }

and SemanticCase =
    { CaseId: CaseId
      Name: string
      Fields: SemanticField list
      DiscriminantBits: uint64 option
      FlagsRole: FiniteScalarCaseRole
      Origin: TextRange }

type SemanticGenericKind =
    | ConcreteTypeKind
    | ConstructorKind of int
    | ConstKind of TypeId

type SemanticGenericParameter =
    { TypeId: TypeId
      Name: string
      Kind: SemanticGenericKind }

type SemanticTypeConstructor =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      HoleCount: int
      Arguments: TypeId option list }

type SemanticTypeAlias =
    { Name: string
      Exported: bool
      Imported: bool
      Parameters: SemanticGenericParameter list
      TargetTypeId: TypeId
      // The declaration's source range (its identity within the package source space); the
      // synthetic origin for an imported alias.
      Origin: TextRange }

type SemanticConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

/// The type parameters a `requires T: Copy` in scope proves Copy (decision GC4), as the one
/// required bound argument of every Copy query (BA4). Only the admission owners prove it:
/// GenericBounds from constraint rows, and the projection verifiers from their key rows;
/// `concrete` states a monomorphic context, where no type parameter is in scope.
/// Identity transport maps the complete admitted set injectively; it cannot add proof.
/// OwnershipDefinitionGateTests keeps constructors and transport at exact owning call sites.
type CopyBounds<'typeId when 'typeId: comparison> = private CopyBounds of Set<'typeId>


[<RequireQualifiedAccess>]
module CopyBounds =
    let concrete<'typeId when 'typeId: comparison> : CopyBounds<'typeId> =
        CopyBounds Set.empty

    let proven (subjects: Set<'typeId>) = CopyBounds subjects

    let proves typeId (CopyBounds subjects) = subjects.Contains typeId

    /// Identity transport preserves the complete admitted set; it grants no new Copy proof.
    /// The caller supplies a total validated mapping. Collapsing distinct subjects refuses.
    let map mapping (CopyBounds subjects) =
        let mapped = subjects |> Seq.map mapping |> Set.ofSeq

        if mapped.Count <> subjects.Count then
            invalidOp "Copy bound identity transport is not injective"

        CopyBounds mapped

// GenericBounds reads the builtin predicate rows of a constraint list (decision GC4). A
// `requires T: Copy` row makes T proven-Copy wherever that list is in scope; every Copy check
// that sees a generic parameter consults it instead of treating the parameter as Copy.
[<RequireQualifiedAccess>]
module GenericBounds =
    /// A Copy row, whatever record carries it: the Copy predicate with no interface arguments.
    let isCopyRow interfaceId (arguments: 'argument list) =
        interfaceId = BuiltinPredicateIdentity.copyInterfaceId && arguments.IsEmpty

    let isCopyBound (constraint': SemanticConstraint) =
        isCopyRow constraint'.InterfaceId constraint'.Arguments

    let provesCopy (constraints: SemanticConstraint seq) typeId =
        constraints
        |> Seq.exists (fun constraint' -> constraint'.Subject = typeId && isCopyBound constraint')

    let copyBoundSubjects (constraints: SemanticConstraint seq) =
        constraints |> Seq.filter isCopyBound |> Seq.map _.Subject |> Set.ofSeq

    /// The proven Copy bound of a constraint scope.
    let copyBounds (constraints: SemanticConstraint seq) =
        copyBoundSubjects constraints |> CopyBounds.proven

    /// The bounded parameters of a program: the subjects of every Copy row of its function
    /// templates and conformances, given as (subject, interface, arguments). Parameter type
    /// identities are unique per declaration, and a conformance's members share its parameters.
    let copyBoundSubjectsOf (rows: seq<TypeId * InterfaceId * 'argument list>) =
        rows
        |> Seq.choose (fun (subject, interfaceId, arguments) ->
            if isCopyRow interfaceId arguments then
                Some subject
            else
                None)
        |> Set.ofSeq

    /// The proven Copy bound of a program's Copy rows.
    let copyBoundsOf (rows: seq<TypeId * InterfaceId * 'argument list>) =
        copyBoundSubjectsOf rows |> CopyBounds.proven

    /// A MustDrop row (decision BF-G3): the MustDrop permission with no interface arguments.
    let isMustDropRow interfaceId (arguments: 'argument list) =
        interfaceId = BuiltinPredicateIdentity.mustDropInterfaceId && arguments.IsEmpty

    /// The type parameters a `requires T: MustDrop` in a constraint scope permits to carry a
    /// cleanup obligation. Inside that scope they are MustDrop roots with no known cleanup;
    /// a parameter outside the set admits only arguments with no cleanup obligation.
    let mustDropSubjects (constraints: SemanticConstraint seq) =
        constraints
        |> Seq.filter (fun constraint' -> isMustDropRow constraint'.InterfaceId constraint'.Arguments)
        |> Seq.map _.Subject
        |> Set.ofSeq

type SemanticTypeTemplate =
    { Definition: SemanticTypeDefinition
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list }

// Instantiation records preserve explicit template-to-instance field/case maps.
// Consumers remap using these identities rather than assuming numeric adjacency.
type SemanticTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type SemanticFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: ConstantExtent }

type ImportedGenericFunction =
    { Function: ImportedFunction
      GenericParameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy }

type SemanticFunctionTemplate =
    { Function: BoundFunction
      Parameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list }

[<RequireQualifiedAccess>]
type ExecutionCall =
    | Ordinary of FunctionId
    | Interface of TypeId * InterfaceId * TypeId list * FunctionId

// One step from a pattern subject to a nested pattern: a case payload field by
// position, or a product field.
[<RequireQualifiedAccess>]
type ExecutionPatternStep =
    | CasePayload of CaseId * int
    | ProductField of FieldId

// A structural dependency view of an admitted body. Imports derive it from the
// existing authenticated generic capsule; it carries no selected implementation
// or trusted execution result. Declaration completion resolves the same demands
// as a source body and the independent HIR owner checks the completed graph.
// PatternProjections names each non-wildcard node of an `is`/`match` pattern by its
// subject type and path: a node below a View or MutView subject is projected as the
// lent view of its field type (MirLowering), which no expression carries when the
// binding is never read (MIR022, TV-19).
type ExecutionBodyDependencies =
    { Calls: ExecutionCall list
      Demands: ExecutionCall list
      CallableTypes: TypeId list
      Types: TypeId list
      PatternProjections: (TypeId * ExecutionPatternStep list) list
      Intrinsic: ExecutionKind
      EntersRuntimeHost: bool }

type SemanticFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      LocalIds: (LocalId * LocalId) list
      Concrete: bool }

type SemanticInterfaceMethod =
    { FunctionId: FunctionId
      Name: string
      Origin: TextRange
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      NoPanic: bool
      NoTrap: bool
      Execution: ExecutionKind
      EntersRuntimeHost: bool
      Relations: RelationDescriptor
      AccessSummary: AccessSummary
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool
      DefaultImplementation: FunctionId option }

type SemanticInterface<'Constant> =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Exported: bool
      DefaultNoop: bool
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      AssociatedTypes: (string * TypeId * TypeId option) list
      AssociatedConstructors: (string * SemanticGenericParameter * TypeId option) list
      AssociatedConsts: (string * TypeId * 'Constant option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: SemanticInterfaceMethod list }

type SemanticInterface = SemanticInterface<BoundExpression>

// A producer-selected slot keeps its exact operation and selection reason together.
// The same record crosses semantic, HIR/MIR and stable projection identities; consumers
// transport the choice instead of repeating inherent/default discovery.
type ConformanceFulfillment =
    | ExplicitFulfillment
    | InherentFulfillment
    | DefaultFulfillment

type ConformanceMemberBinding<'Identity> =
    { Slot: 'Identity
      Target: 'Identity
      Kind: ConformanceFulfillment }

type SemanticConformance =
    { ConformanceId: ConformanceId
      DeclarationKey: string option
      ParentConformanceId: ConformanceId option
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: (string * TypeId) list
      AssociatedConstructors: (string * TypeId) list
      AssociatedConsts: (string * BoundExpression) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: ConformanceMemberBinding<FunctionId> list }

type SemanticOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type SemanticErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type ClosureAuthorityRole =
    | ClosureCapture
    | ClosureParameter

type ClosureAuthoritySource =
    | BodyDemand
    | ExpectedContract
    | SourceAnnotation

type ClosureAuthorityFact =
    { Closure: TextRange
      Role: ClosureAuthorityRole
      Name: string
      Mode: PassingMode
      NormalizedMode: PassingMode
      Snapshot: bool
      Source: ClosureAuthoritySource
      Witness: TextRange
      Nested: bool
      Retires: bool
      TransfersCleanup: bool }

type SemanticConstant =
    { Name: string
      OwnerTypeId: TypeId option
      Exported: bool
      Imported: bool
      Value: BoundExpression
      Origin: TextRange }

// Snapshot-local evidence for a fully solved selected expression. Public type
// identity remains in the existing normalized application/projection records.
type ExpressionInferenceFact =
    { Region: TextRange
      SelectedName: string
      Substitutions: (string * TypeId) list
      Evidence: (string * TextRange) list }

// One step of a generated function's identity below the declaration whose body holds it
// (decision ID1): a closure or a defer, numbered from zero per kind in depth-first source order
// within its innermost enclosing closure, defer or declaration body.
type GeneratedStep =
    | ClosureStep of int
    | DeferStep of int

// Where a closure or defer thunk, or a closure's environment type, comes from: the declaration
// whose body holds it and the steps from that body down to it. A pure function of the
// declaration's syntax, so an edit elsewhere never changes it.
type GeneratedOrigin =
    { Declaration: FunctionId
      Steps: GeneratedStep list }

// The declaring module of every source declaration of a bound package, recorded once by the
// binder from the member module extents (PackageModules). Conformance members take their
// conformance's module, inherent members their owner type's and interface default templates their
// interface's; generated functions, closure environments and generative domains are recorded by
// their origin (decision ID1).
// Consumers read this record; a missing entry is an invariant failure.
type DeclarationModuleTable =
    { // Every member module of the package after target selection, whether or not it declares
      // anything; the projected module list (decision MN9).
      Members: string list
      Functions: Map<FunctionId, string>
      Types: Map<TypeId, string>
      Interfaces: Map<InterfaceId, string>
      Conformances: Map<ConformanceId, string>
      // Aliases and module constants are keyed by their declaration's source range, since two
      // modules may declare the same name.
      Aliases: Map<TextRange, string>
      Constants: Map<TextRange, string>
      // The origin of every closure and defer thunk, and of every closure environment type
      // (decision ID1); their stable keys and names derive from it, never from an offset or an ID.
      GeneratedFunctions: Map<FunctionId, GeneratedOrigin>
      // Explicit ordinary source-body spans from the binder's existing lexical owner.
      // Unknown, imported and header-affecting bodies have no representable entry here.
      SourceBodies: Map<FunctionId, int * int>
      ClosureEnvironments: Map<TypeId, GeneratedOrigin>
      // Each generative domain's allocating declaration and call site; a domain is keyed by its
      // declaration and its site's order among that declaration's sites.
      GenerativeSites: Map<TypeId, FunctionId * TextRange> }

// The projected declaration keys of imported nominal types and interfaces, as the import catalog
// resolved them. Projection and target layout pair an imported declaration by this key, never by
// its name: two dependency modules may export the same name.
type ImportedDeclarationKeys =
    { Types: Map<TypeId, string>
      Interfaces: Map<InterfaceId, string>
      // The package that declares each imported nominal type, read from its key by StableKey.
      TypePackages: Map<TypeId, string> }

[<RequireQualifiedAccess>]
module ImportedDeclarationKeys =
    let empty =
        { Types = Map.empty
          Interfaces = Map.empty
          TypePackages = Map.empty }

// Startup selects ordinary private reporting bodies; executable admission checks
// missing graph facilities. The maps preserve semantic identities through lowering.
type EntryFailureReport =
    { TypeName: string
      Cleanup: FunctionId option
      Reporter: FunctionId option
      MissingFormattingSink: bool
      Formatted: bool }

[<RequireQualifiedAccess>]
module EntryFailureReport =
    // The generated reporting bodies. Source cannot spell a `$` name, so a reporter
    // body with the expected name is the generated one (HIR006).
    let formattedReporterName = "$MainReportTake"
    let dischargeReporterName = "$MainFailureDischarge"

    let reporterName (plan: EntryFailureReport) =
        if plan.Formatted then
            formattedReporterName
        else
            dischargeReporterName

type BoundModule =
    { ModuleId: ModuleId
      Context: SemanticContext
      Name: string
      // The package segment of every source stable key the binder spells (the package name, or
      // `buk.source` for a standalone compilation); function keys read it (FunctionKeys).
      IdentityPackage: string
      Modules: DeclarationModuleTable
      ImportedKeys: ImportedDeclarationKeys
      // The primary (entry) module's `module` path, the anchor of package-level entry problems.
      ModuleOrigin: TextRange
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      FileId: SourceFileId
      CExports: (FunctionId * string) list
      NativeDependencies: string list
      UnsafeOperations: UnsafeOperation list
      Types: SemanticTypeDefinition list
      StableTypeKeys: Map<TypeId, string>
      TypeTemplates: SemanticTypeTemplate list
      TypeApplications: SemanticTypeApplication list
      TypeConstructors: SemanticTypeConstructor list
      TypeAliases: SemanticTypeAlias list
      ConstantArguments: SemanticConstantArgument list
      FixedArrays: SemanticFixedArray list
      Functions: BoundFunction list
      Constants: SemanticConstant list
      FunctionTemplates: SemanticFunctionTemplate list
      FunctionApplications: SemanticFunctionApplication list
      ImportedFunctions: ImportedFunction list
      ImportedFunctionTemplates: ImportedFunction list
      Interfaces: SemanticInterface list
      Conformances: SemanticConformance list
      OpaqueInterfaces: SemanticOpaqueInterface list
      ErasedInterfaces: SemanticErasedInterface list
      ClosureAuthorityFacts: ClosureAuthorityFact list
      ExpressionInferenceFacts: ExpressionInferenceFact list
      CanonicalFixCandidates: CanonicalFixCandidate list
      CanonicalDisjointFunctionId: FunctionId option
      EntryFailureReports: Map<FunctionId, EntryFailureReport> }

// Executable entry selection is separate from general module binding. Library
// and non-entry workflows can carry the same BoundModule without a chosen Main.
type ExecutableProgram =
    { Module: BoundModule
      Main: BoundFunction option }

type CompilerPrimitiveFunctionContract<'typeIdentity when 'typeIdentity: equality> =
    { GenericArity: int
      OwnerType: 'typeIdentity option
      IsCleanup: bool
      HasReceiver: bool
      UnsafeCallerObligation: bool
      CExported: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: 'typeIdentity list
      ResultType: 'typeIdentity
      FailureType: 'typeIdentity option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: Set<EffectDomain>
      Blocking: BlockingPolicy
      ActualExecution: ExecutionKind
      PublishedExecution: ExecutionKind
      HasBody: bool }

// CompilerPrimitiveContract checks exact primitive signature/effect shapes across
// source, HIR, MIR and projected identities. Generic identity parameters keep the
// same policy reusable without converting stable keys into numeric semantic IDs.
[<RequireQualifiedAccess>]
module CompilerPrimitiveContract =
    let validProcessArguments primitive usize isNativeSpan (contract': CompilerPrimitiveFunctionContract<_>) =
        let parameters, result =
            match primitive with
            | ProcessArgumentCount -> [], contract'.ResultType = usize
            | ProcessArgument -> [ usize ], isNativeSpan contract'.ResultType
            | SuspendExecution -> [], false

        result
        && contract'.GenericArity = 0
        && contract'.OwnerType.IsNone
        && not contract'.IsCleanup
        && not contract'.HasReceiver
        && not contract'.UnsafeCallerObligation
        && not contract'.CExported
        && contract'.ParameterRoles = List.replicate parameters.Length Ordinary
        && contract'.ParameterModes = List.replicate parameters.Length Look
        && contract'.ParameterTypes = parameters
        && contract'.FailureType.IsNone
        && contract'.Pure
        && contract'.NoAlloc
        && contract'.NonBlocking
        && contract'.Effects.IsEmpty
        && contract'.Blocking = NonBlocking
        && contract'.ActualExecution = Direct
        && contract'.PublishedExecution = Direct
        && contract'.HasBody

    let validSuspendExecution i32 (contract': CompilerPrimitiveFunctionContract<_>) =
        contract'.GenericArity = 0
        && contract'.OwnerType.IsNone
        && not contract'.IsCleanup
        && not contract'.HasReceiver
        && not contract'.UnsafeCallerObligation
        && not contract'.CExported
        && contract'.ParameterRoles = [ Ordinary ]
        && contract'.ParameterModes = [ Look ]
        && contract'.ParameterTypes = [ i32 ]
        && contract'.ResultType = i32
        && contract'.FailureType.IsNone
        && contract'.Pure
        && contract'.NoAlloc
        && contract'.NonBlocking
        && contract'.Effects.IsEmpty
        && contract'.Blocking = NonBlocking
        && contract'.ActualExecution = Suspending
        && contract'.PublishedExecution = Suspending
        && contract'.HasBody

/// The semantic catalog's EL1 type view, shared by the binder's readings.
[<RequireQualifiedAccess>]
module SemanticBorrowTypes =
    // A builtin application's borrowed view does not depend on materialized
    // members. Keep its template reading with the same semantic kind owner so
    // structural interning can read an authenticated application before layout.
    let tryBuiltinView identity arguments =
        match identity, arguments with
        | (BuiltinTypeIdentity.View | BuiltinTypeIdentity.Span | BuiltinTypeIdentity.Ptr | BuiltinTypeIdentity.MutPtr | BuiltinTypeIdentity.NullablePtr | BuiltinTypeIdentity.NullableMutPtr),
          [ _ ] -> Some(BorrowLeaf false)
        | (BuiltinTypeIdentity.MutView | BuiltinTypeIdentity.MutableSpan), [ _ ] -> Some(BorrowLeaf true)
        | (BuiltinTypeIdentity.Box | BuiltinTypeIdentity.List | BuiltinTypeIdentity.SmallList | BuiltinTypeIdentity.SmallListIterator | BuiltinTypeIdentity.OwnedArray | BuiltinTypeIdentity.Atomic | BuiltinTypeIdentity.Shared),
          payload :: _ -> Some(BorrowLender(Some [ payload ]))
        | BuiltinTypeIdentity.Weak, [ payload ] -> Some(BorrowPlain(Some [ payload ]))
        | (BuiltinTypeIdentity.Out | BuiltinTypeIdentity.OutPtr | BuiltinTypeIdentity.Uninit), [ _ ] ->
            Some(BorrowPlain(Some []))
        | _ -> None

    /// One layer's facts as the virtual-substitution catalog behind callable identity
    /// (CALLABLE-IDENTITY-EL1-001), so the binder, HIR, MIR and projection read every
    /// contract alike: a type's own view, else an application of a builtin template
    /// through its builtin view; an application of a declared template without a view
    /// through that template's view and parameters; and a type with none of these that
    /// is no builtin is not known yet (a generic parameter, or a nominal still being
    /// completed), never a field-less scalar.
    let virtualCatalog
        (builtins: BuiltinTypes)
        (isDeclaredParameter: TypeId -> bool)
        (describe: TypeId -> BorrowTypeView<TypeId> option)
        (fixedArrayElement: TypeId -> (TypeId * bool) option)
        (application: TypeId -> (TypeId * TypeId list) option)
        (template: TypeId -> (TypeId list * BorrowTypeView<TypeId>) option)
        : VirtualBorrowCatalog =
        { StringView = builtins.StringView
          IsParameter =
            fun typeId ->
                isDeclaredParameter typeId
                || BuiltinTypes.tryIdentity builtins typeId |> Option.isNone
          FixedArrayElement = fixedArrayElement
          Describe =
            fun typeId ->
                describe typeId
                |> Option.orElseWith (fun () ->
                    application typeId
                    |> Option.bind (fun (template, arguments) ->
                        BuiltinTypes.tryIdentity builtins template
                        |> Option.bind (fun identity -> tryBuiltinView identity arguments)))
          Application =
            fun typeId ->
                application typeId
                |> Option.filter (fun (template, _) -> BuiltinTypes.tryIdentity builtins template |> Option.isNone)
          Template = template }

    let private builtinKind =
        function
        | ViewType value -> Some(BuiltinTypeIdentity.View, [ value ])
        | SpanType value -> Some(BuiltinTypeIdentity.Span, [ value ])
        | MutViewType value -> Some(BuiltinTypeIdentity.MutView, [ value ])
        | MutableSpanType value -> Some(BuiltinTypeIdentity.MutableSpan, [ value ])
        | BoxType value -> Some(BuiltinTypeIdentity.Box, [ value ])
        | ListType value -> Some(BuiltinTypeIdentity.List, [ value ])
        | SmallListType(value, storage, _) -> Some(BuiltinTypeIdentity.SmallList, [ value; storage ])
        | SmallListIteratorType value -> Some(BuiltinTypeIdentity.SmallListIterator, [ value ])
        | OwnedArrayType value -> Some(BuiltinTypeIdentity.OwnedArray, [ value ])
        | AtomicType value -> Some(BuiltinTypeIdentity.Atomic, [ value ])
        | SharedType value -> Some(BuiltinTypeIdentity.Shared, [ value ])
        | WeakType value -> Some(BuiltinTypeIdentity.Weak, [ value ])
        | RawPointerType(kind, value) ->
            let identity =
                match kind with
                | ReadPointer -> BuiltinTypeIdentity.Ptr
                | MutablePointer -> BuiltinTypeIdentity.MutPtr
                | NullableReadPointer -> BuiltinTypeIdentity.NullablePtr
                | NullableMutablePointer -> BuiltinTypeIdentity.NullableMutPtr
                | OutValue -> BuiltinTypeIdentity.Out
                | OutPointer -> BuiltinTypeIdentity.OutPtr
                | Uninitialized -> BuiltinTypeIdentity.Uninit

            Some(identity, [ value ])
        | _ -> None

    let describe (definition: SemanticTypeDefinition) =
        let fields (values: SemanticField list) =
            values |> List.map (fun field -> field.Name, field.Type)

        let cases () =
            definition.Cases |> List.map (fun case -> case.Name, fields case.Fields)

        match
            builtinKind definition.Kind
            |> Option.bind (fun (identity, values) -> tryBuiltinView identity values)
        with
        | Some view -> view
        | None ->
            match definition.Kind with
            | ViewStructType -> BorrowComposite(true, false, fields definition.Fields, cases (), [])
            | StructType
            | UnionType
            | FailureSetType _
            | EnumType -> BorrowComposite(false, false, fields definition.Fields, cases (), [])
            | TupleType elements -> BorrowComposite(false, false, fields definition.Fields, cases (), elements)
            | OpaqueType representation ->
                BorrowComposite(false, true, fields definition.Fields, cases (), [ representation ])
            | CallableType _ -> BorrowLender None
            | ErasedInterfaceType _ -> BorrowPlain None
            | FlagsEnumType
            | CFunctionPointerType _ -> BorrowPlain(Some [])
            | ViewType _
            | SpanType _
            | MutViewType _
            | MutableSpanType _
            | BoxType _
            | ListType _
            | SmallListType _
            | SmallListIteratorType _
            | OwnedArrayType _
            | AtomicType _
            | SharedType _
            | WeakType _
            | RawPointerType _ -> invalidOp "builtin kind has no semantic borrowed view"

    /// The binder's one write-token test: a directly held MutView or MutableSpan, which
    /// lends exclusive referent authority when passed by Look (OD2b).
    let writeToken (definition: SemanticTypeDefinition) = describe definition = BorrowLeaf true
