// What this file is:
// ProjectionIdentity defines canonical semantic keys.
// What it does:
// Hashes structural type and function application shapes and names code symbols.
// Why and how:
// These byte-stable identities do not depend on archive or JSON encoding.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionIdentity =

    // Raw terms are bounded before hashing or dependency discovery. Returning no
    // partial traversal lets admission reject malformed DAGs as one typed error.
    let private scalarConstantNodes (term: ScalarConstantTermContract) =
        let pending = Stack<int * ScalarConstantTermContract>()
        let nodes = ResizeArray<ScalarConstantTermContract>()
        let mutable exceeded = false
        let mutable edges = 0
        pending.Push(0, term)

        while pending.Count > 0 && not exceeded do
            let depth, node = pending.Pop()

            if
                depth > 128
                || nodes.Count + edges >= 65536
                || obj.ReferenceEquals(node, null)
                || obj.ReferenceEquals(node.Kind, null)
            then
                exceeded <- true
            else
                nodes.Add node

                match node.Kind with
                | ScalarValueContract _
                | ScalarParameterContract _ -> ()
                | ScalarAssociatedConstantContract selection ->
                    if
                        obj.ReferenceEquals(selection, null)
                        || obj.ReferenceEquals(selection.ArgumentKeys, null)
                        || isNull selection.Name
                        || selection.Name.Length = 0
                        || selection.Name.Length > 240
                    then
                        exceeded <- true
                    else
                        edges <- edges + List.length selection.ArgumentKeys

                        if edges > 65536 - nodes.Count then
                            exceeded <- true
                | ScalarUnaryContract(_, operand) -> pending.Push(depth + 1, operand)
                | ScalarBinaryContract(left, _, right) ->
                    pending.Push(depth + 1, right)
                    pending.Push(depth + 1, left)

        if exceeded then
            Error(VerificationFailed "BKI160 scalar contract exceeds its depth or work budget")
        else
            Ok(List.ofSeq nodes)

    let scalarDeclarationBudget (declarations: DeclarationContract list) =
        let mutable total = 0
        let mutable problem = None

        for declaration in declarations do
            if problem.IsNone then
                match declaration.Shape with
                | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                    match scalarConstantNodes term with
                    | Error error -> problem <- Some error
                    | Ok nodes ->
                        total <-
                            total
                            + nodes.Length
                            + (nodes
                               |> List.sumBy (fun node ->
                                   match node.Kind with
                                   | ScalarAssociatedConstantContract selection -> selection.ArgumentKeys.Length
                                   | _ -> 0))

                        if total > 65536 then
                            problem <-
                                Some(VerificationFailed "BKI160 scalar declarations exceed their shared work budget")
                | _ -> ()

        match problem with
        | Some error -> Error error
        | None -> Ok()

    // Prefix tokens have unambiguous boundaries because keys contain no commas.
    // Rehashing is a raw operation, not admission: an oversized term is encoded
    // as one explicit invalid tag, which decodeScalarConstant rejects. Never emit
    // a truncated valid recipe or throw from raw companion hashing.
    let scalarConstantShape (term: ScalarConstantTermContract) =
        match scalarConstantNodes term with
        | Error _ -> "invalid-scalar-budget"
        | Ok nodes ->
            let tokens = ResizeArray<string>()

            for node in nodes do
                tokens.Add(StableKey.value node.ValueTypeKey)

                match node.Kind with
                | ScalarValueContract value ->
                    match value with
                    | Int32ConstantContract value ->
                        tokens.Add "i"
                        tokens.Add(value.ToString(CultureInfo.InvariantCulture))
                    | Int64ConstantContract value ->
                        tokens.Add "l"
                        tokens.Add(value.ToString(CultureInfo.InvariantCulture))
                    | UnsignedConstantContract value ->
                        tokens.Add "u"
                        tokens.Add(value.ToString(CultureInfo.InvariantCulture))
                    | BooleanConstantContract value ->
                        tokens.Add "b"
                        tokens.Add(if value then "1" else "0")
                    | UnitConstantContract
                    | ScalarRecipeConstantContract _ -> tokens.Add "invalid"
                | ScalarParameterContract parameter ->
                    tokens.Add "p"
                    tokens.Add(StableKey.value parameter)
                | ScalarAssociatedConstantContract selection ->
                    tokens.Add "assoc"
                    tokens.Add(StableKey.value selection.SubjectTypeKey)
                    tokens.Add(StableKey.value selection.InterfaceKey)
                    tokens.Add(Convert.ToHexString(Encoding.UTF8.GetBytes selection.Name))
                    tokens.Add(selection.ArgumentKeys.Length.ToString(CultureInfo.InvariantCulture))

                    for key in selection.ArgumentKeys do
                        tokens.Add(StableKey.value key)
                | ScalarUnaryContract(operator, _) ->
                    tokens.Add(
                        match operator with
                        | BoundNegate -> "neg"
                        | BoundNot -> "not"
                        | BoundBitNot -> "bitnot"
                        | _ -> "invalid"
                    )
                | ScalarBinaryContract(_, operator, _) ->
                    tokens.Add(
                        match operator with
                        | BoundAdd -> "add"
                        | BoundSubtract -> "sub"
                        | BoundMultiply -> "mul"
                        | BoundDivide -> "div"
                        | BoundRemainder -> "rem"
                        | BoundBitAnd -> "bitand"
                        | BoundBitOr -> "bitor"
                        | BoundBitXor -> "bitxor"
                        | BoundShiftLeft -> "shl"
                        | BoundShiftRight -> "shr"
                        | BoundAnd -> "and"
                        | BoundOr -> "or"
                        | BoundEqual -> "eq"
                        | BoundNotEqual -> "ne"
                        | BoundLess -> "lt"
                        | BoundLessEqual -> "le"
                        | BoundGreater -> "gt"
                        | BoundGreaterEqual -> "ge"
                        | _ -> "invalid"
                    )

            String.concat "," tokens

    let validScalarConstantWithSelection selectionValueType parameterValueType (root: ScalarConstantTermContract) =
        let mutable work = 0

        let primitive key =
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

        let integer key =
            match primitive key with
            | Some(BuiltinTypeIdentity.I32 | BuiltinTypeIdentity.I64 | BuiltinTypeIdentity.U8 | BuiltinTypeIdentity.U16 | BuiltinTypeIdentity.U32 | BuiltinTypeIdentity.USize) ->
                true
            | _ -> false

        let boolean key =
            primitive key = Some BuiltinTypeIdentity.Bool
        // Validation checks scalar typing without evaluating dormant operands.
        // A symbolic short-circuit may legitimately retain an unevaluated subtree.
        let rec check depth (term: ScalarConstantTermContract) =
            work <- work + 1

            if
                depth > 128
                || work > 65536
                || obj.ReferenceEquals(term, null)
                || obj.ReferenceEquals(term.Kind, null)
            then
                false, false
            else
                match term.Kind with
                | ScalarValueContract value ->
                    let valid =
                        match primitive term.ValueTypeKey, value with
                        | Some BuiltinTypeIdentity.I32, Int32ConstantContract _
                        | Some BuiltinTypeIdentity.I64, Int64ConstantContract _
                        | Some BuiltinTypeIdentity.USize, UnsignedConstantContract _
                        | Some BuiltinTypeIdentity.Bool, BooleanConstantContract _ -> true
                        | Some BuiltinTypeIdentity.U8, UnsignedConstantContract value ->
                            value <= uint64 System.Byte.MaxValue
                        | Some BuiltinTypeIdentity.U16, UnsignedConstantContract value ->
                            value <= uint64 System.UInt16.MaxValue
                        | Some BuiltinTypeIdentity.U32, UnsignedConstantContract value ->
                            value <= uint64 System.UInt32.MaxValue
                        | _ -> false

                    valid, false
                | ScalarParameterContract parameter ->
                    (integer term.ValueTypeKey || boolean term.ValueTypeKey)
                    && parameterValueType parameter = Some term.ValueTypeKey,
                    true
                | ScalarAssociatedConstantContract selection ->
                    (integer term.ValueTypeKey || boolean term.ValueTypeKey)
                    && selectionValueType selection = Some term.ValueTypeKey,
                    true
                | ScalarUnaryContract(operator, operand) ->
                    let valid, dependent = check (depth + 1) operand

                    valid
                    && term.ValueTypeKey = operand.ValueTypeKey
                    && (match operator with
                        | BoundNegate -> integer term.ValueTypeKey
                        | BoundNot -> boolean term.ValueTypeKey
                        | BoundBitNot -> integer term.ValueTypeKey
                        | _ -> false),
                    dependent
                | ScalarBinaryContract(left, operator, right) ->
                    let leftValid, leftDependent = check (depth + 1) left
                    let rightValid, rightDependent = check (depth + 1) right
                    let dependent = leftDependent || rightDependent
                    let same = left.ValueTypeKey = right.ValueTypeKey

                    let valid =
                        match operator with
                        | BoundAdd
                        | BoundSubtract
                        | BoundMultiply
                        | BoundDivide
                        | BoundRemainder
                        | BoundBitAnd
                        | BoundBitOr
                        | BoundBitXor -> same && term.ValueTypeKey = left.ValueTypeKey && integer term.ValueTypeKey
                        | BoundShiftLeft
                        | BoundShiftRight ->
                            integer left.ValueTypeKey
                            && primitive right.ValueTypeKey = Some BuiltinTypeIdentity.U32
                            && term.ValueTypeKey = left.ValueTypeKey
                        | BoundAnd
                        | BoundOr -> same && boolean term.ValueTypeKey && boolean left.ValueTypeKey
                        | BoundEqual
                        | BoundNotEqual ->
                            same
                            && boolean term.ValueTypeKey
                            && (integer left.ValueTypeKey || boolean left.ValueTypeKey)
                        | BoundLess
                        | BoundLessEqual
                        | BoundGreater
                        | BoundGreaterEqual -> same && boolean term.ValueTypeKey && integer left.ValueTypeKey
                        | _ -> false

                    leftValid && rightValid && valid, dependent

        check 0 root |> fst

    let validScalarConstant parameterValueType term =
        validScalarConstantWithSelection (fun _ -> None) parameterValueType term

    let scalarConstantKey term =
        let identity = scalarConstantShape term |> ContentHash.ofString |> ContentHash.value

        StableKey.create $"buk.structural/constant/{identity}"
        |> Result.defaultWith invalidOp

    let extentShape =
        function
        | KnownExtentContract length -> length.ToString(CultureInfo.InvariantCulture)
        | DependentExtentContract key -> "const:" + StableKey.value key

    let constantDependencies =
        function
        | ScalarRecipeConstantContract key -> [ key ]
        | _ -> []

    let extentDependencies =
        function
        | KnownExtentContract _ -> []
        | DependentExtentContract key -> [ key ]

    let tryScalarConstantDependencies term =
        scalarConstantNodes term
        |> Result.map (fun nodes ->
            [ for node in nodes do
                  yield node.ValueTypeKey

                  match node.Kind with
                  | ScalarParameterContract key -> yield key
                  | ScalarAssociatedConstantContract selection ->
                      yield selection.SubjectTypeKey
                      yield selection.InterfaceKey
                      yield! selection.ArgumentKeys
                  | _ -> () ]
            |> List.distinct)

    // Only admitted bundle/source graphs use this list-shaped internal helper.
    // Raw admission entry points run scalarDeclarationBudget before any index;
    // callers handling raw individual terms use tryScalarConstantDependencies.
    let scalarConstantDependencies term =
        tryScalarConstantDependencies term
        |> Result.defaultWith (fun _ -> invalidOp "admitted scalar dependency exceeded its verified bound")

    let fixedArrayKey (elementTypeKey: StableKey) (length: ConstantExtentContract) =
        let identity =
            $"buk.native-fixed-array|{StableKey.value elementTypeKey}|{extentShape length}"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/native-array/{identity}"
        |> Result.defaultWith invalidOp

    let typeApplicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let identity =
            StableKey.value templateKey
            + "["
            + (argumentKeys |> List.map StableKey.value |> String.concat ",")
            + "]"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type-application/{identity}"
        |> Result.defaultWith invalidOp

    let typeConstructorKey (templateKey: StableKey) (argumentKeys: StableKey option list) =
        let identity =
            StableKey.value templateKey
            + "["
            + (argumentKeys
               |> List.map (Option.map StableKey.value >> Option.defaultValue "_")
               |> String.concat ",")
            + "]"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type-constructor/{identity}"
        |> Result.defaultWith invalidOp

    let tryParseFixedArrayLength (value: string) =
        let mutable parsed = 0UL

        if
            String.IsNullOrEmpty value
            || (value.Length > 1 && value[0] = '0')
            || not (value |> Seq.forall Char.IsAsciiDigit)
            || not (UInt64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, &parsed))
            || parsed.ToString(CultureInfo.InvariantCulture) <> value
        then
            None
        else
            Some parsed

    let codeSymbol declarationKey =
        "buk_"
        + (StableKey.value declarationKey |> ContentHash.ofString |> ContentHash.value).Substring(0, 32)

    let genericFunctionApplicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let shape = argumentKeys |> List.map StableKey.value |> String.concat ","

        StableKey.create $"{StableKey.value templateKey}/application/{ContentHash.value (ContentHash.ofString shape)}"
        |> Result.defaultWith invalidOp

    let cFunctionPointerTypeKey convention parameters result =
        let convention = if convention = C then "c" else "winapi"

        let identity =
            convention
            + "|"
            + String.concat "," (parameters |> List.map StableKey.value)
            + "|"
            + StableKey.value result
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type/c-function/{identity}"
        |> Result.defaultWith invalidOp

    let tupleTypeKey elements =
        elements
        |> List.map StableKey.value
        |> String.concat ","
        |> ContentHash.ofString
        |> ContentHash.value
        |> fun identity -> StableKey.create $"buk.structural/type/tuple/{identity}"
        |> Result.defaultWith invalidOp

    // Interface evidence is explicit: a selection names one declared scalar slot
    // with the exact generic arity. Kind checking remains the index's admission
    // responsibility; this adapter never manufactures an interface signature.
    let scalarSelectionValueType
        (declarations: DeclarationContract list)
        (selection: AssociatedConstantSelectionContract)
        =
        declarations
        |> List.tryPick (fun declaration ->
            if declaration.DeclarationKey <> selection.InterfaceKey then
                None
            else
                match declaration.Shape with
                | InterfaceDeclaration interface' when
                    interface'.GenericParameters.Length = selection.ArgumentKeys.Length
                    ->
                    interface'.AssociatedConsts
                    |> List.tryPick (fun (name, valueType, _) ->
                        if name = selection.Name then Some valueType else None)
                | _ -> None)
