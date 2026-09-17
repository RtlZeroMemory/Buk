// What this file is:
// NumericBinding owns typed literal decoding and finite numeric expression facts.
// What it does:
// Checks selected literals, primitive operations, nominal comparison contracts
// and exact/truncating numeric conversions, then constructs their current bound forms.
// Why and how:
// The body driver selects contextual types and evaluates operands. These leaves
// preserve existing parsing, ranges and diagnostics without adding inference,
// constant evaluation or a second source binding route.
namespace Buk.Semantics

open System
open System.Globalization
open System.Text
open Buk.Base
open Buk.SourceSyntax
open BindingModel

type internal NumericBinaryBinding =
    | CompletedBinary of BoundExpression
    | NominalComparison of BoundBinaryOperator * BoundExpression * BoundExpression
    | SameTypeOperation of BoundBinaryOperator * BoundExpression * BoundExpression

module internal NumericBinding =
    let private decodeString tree (token: Token) =
        let value = StringBuilder()
        let mutable index = 1
        let mutable problem = None

        while index < token.Text.Length - 1 && problem.IsNone do
            if token.Text[index] <> '\\' then
                value.Append token.Text[index] |> ignore
                index <- index + 1
            elif index + 1 >= token.Text.Length - 1 then
                problem <- Some "incomplete string escape"
            else
                match token.Text[index + 1] with
                | '"' -> value.Append '"' |> ignore
                | '\\' -> value.Append '\\' |> ignore
                | 'n' -> value.Append '\n' |> ignore
                | 'r' -> value.Append '\r' |> ignore
                | 't' -> value.Append '\t' |> ignore
                | '0' -> value.Append '\u0000' |> ignore
                | escape -> problem <- Some $"unsupported string escape '\\{escape}'"

                index <- index + 2

        match problem with
        | Some message -> Error(diagnostic "SEM209" tree token.Range message)
        | None -> Ok(Encoding.UTF8.GetBytes(value.ToString()))

    // The driver supplies its selected type. Discovery keeps an unanchored
    // literal unresolved; only value binding applies the final I32 fallback.
    let integerLiteralType (builtins: BuiltinTypes) expected =
        expected
        |> Option.filter (fun typeId ->
            typeId = builtins.U8
            || typeId = builtins.U16
            || typeId = builtins.U32
            || typeId = builtins.USize
            || typeId = builtins.I64)
        |> Option.defaultValue builtins.I32

    let integerLiteral (builtins: BuiltinTypes) tree typeId (token: Token) =
        let typeId = integerLiteralType builtins (Some typeId)

        if
            typeId = builtins.U8
            || typeId = builtins.U16
            || typeId = builtins.U32
            || typeId = builtins.USize
        then
            match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, value when
                typeId = builtins.USize
                || (typeId = builtins.U32 && value <= uint64 UInt32.MaxValue)
                || (typeId = builtins.U16 && value <= uint64 UInt16.MaxValue)
                || (typeId = builtins.U8 && value <= uint64 Byte.MaxValue)
                ->
                Ok
                    { Kind = BoundUnsignedConstant value
                      Type = typeId
                      Origin = token.Range }
            | _ ->
                let name =
                    if typeId = builtins.U8 then "u8"
                    elif typeId = builtins.U16 then "u16"
                    elif typeId = builtins.U32 then "u32"
                    else "usize"

                Error(diagnostic "SEM006" tree token.Range $"integer literal is outside {name} range")
        elif typeId = builtins.I64 then
            match Int64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, value ->
                Ok
                    { Kind = BoundInt64Constant value
                      Type = builtins.I64
                      Origin = token.Range }
            | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i64 range")
        else
            match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, value ->
                Ok
                    { Kind = BoundInt32Constant value
                      Type = builtins.I32
                      Origin = token.Range }
            | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")

    let stringLiteral (builtins: BuiltinTypes) tree expectedType (token: Token) =
        if expectedType |> Option.exists (fun typeId -> typeId <> builtins.StringView) then
            Error(diagnostic "SEM210" tree token.Range "text literal requires StringView")
        else
            decodeString tree token
            |> Result.map (fun value ->
                { Kind = BoundStringConstant value
                  Type = builtins.StringView
                  Origin = token.Range })

    let booleanLiteral (builtins: BuiltinTypes) (token: Token) value =
        Ok
            { Kind = BoundBooleanConstant value
              Type = builtins.Bool
              Origin = token.Range }

    let minimumLiteral (builtins: BuiltinTypes) typeId operand =
        match operand with
        | IntegerExpression token ->
            match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, 2147483648UL when typeId = builtins.I32 -> Some(BoundInt32Constant Int32.MinValue)
            | true, 9223372036854775808UL when typeId = builtins.I64 -> Some(BoundInt64Constant Int64.MinValue)
            | _ -> None
        | _ -> None

    let negate (builtins: BuiltinTypes) tree range (operand: BoundExpression) =
        if operand.Type = builtins.I32 || operand.Type = builtins.I64 then
            Ok
                { Kind = BoundUnary(BoundNegate, operand)
                  Type = operand.Type
                  Origin = range }
        else
            Error(diagnostic "SEM016" tree range "negation requires a signed integer")

    let isInteger (builtins: BuiltinTypes) typeId =
        (IntegerConversion.admitted builtins typeId).IsSome

    let bitNot (builtins: BuiltinTypes) tree range (operand: BoundExpression) =
        if isInteger builtins operand.Type then
            Ok
                { Kind = BoundUnary(BoundBitNot, operand)
                  Type = operand.Type
                  Origin = range }
        else
            Error(diagnostic "SEM016" tree range "bitwise complement requires an integer")

    let integerWidth (builtins: BuiltinTypes) typeId =
        IntegerConversion.admitted builtins typeId |> Option.map fst

    let isUnsignedInteger (builtins: BuiltinTypes) typeId =
        IntegerConversion.admitted builtins typeId
        |> Option.exists (fun (_, signed) -> not signed)

    let rec isIntegerSyntax syntax =
        match syntax with
        | IntegerExpression _ -> true
        | UnaryExpression(Negate, operand, _)
        | UnaryExpression(BitNot, operand, _) -> isIntegerSyntax operand
        | GroupedExpression(operand, _) -> isIntegerSyntax operand
        | BinaryExpression(left,
                           (Add | Subtract | Multiply | Divide | Remainder | BitAnd | BitOr | BitXor | ShiftLeft | ShiftRight),
                           right,
                           _) -> isIntegerSyntax left && isIntegerSyntax right
        | PassingExpression(_, operand, _)
        | LabeledExpression(_, operand, _) -> isIntegerSyntax operand
        | _ -> false

    // Retag divergent operands left-first, then preserve the original left-biased
    // error selection. Primitive Bool comparisons never request a nominal protocol.
    let binary
        (builtins: BuiltinTypes)
        tree
        range
        operator
        (left: Result<BoundExpression, Diagnostic>)
        (right: Result<BoundExpression, Diagnostic>)
        =
        let left, right =
            match left, right with
            | Ok left, Ok right when left.Type <> right.Type ->
                match left.Kind, right.Kind with
                | (BoundFail _ | BoundPanic | BoundTrap), _ -> Ok { left with Type = right.Type }, Ok right
                | _, (BoundFail _ | BoundPanic | BoundTrap) -> Ok left, Ok { right with Type = left.Type }
                | _ -> Ok left, Ok right
            | _ -> left, right

        match left, right with
        | Ok left, Ok right when
            (operator = ShiftLeft || operator = ShiftRight)
            && isInteger builtins left.Type
            && right.Type = builtins.U32
            ->
            Ok(
                CompletedBinary
                    { Kind =
                        BoundBinary(
                            left,
                            (if operator = ShiftLeft then
                                 BoundShiftLeft
                             else
                                 BoundShiftRight),
                            right
                        )
                      Type = left.Type
                      Origin = range }
            )
        | Ok left, Ok right when left.Type = right.Type ->
            let arithmetic =
                match operator with
                | Add -> Some BoundAdd
                | Subtract -> Some BoundSubtract
                | Multiply -> Some BoundMultiply
                | Divide -> Some BoundDivide
                | Remainder -> Some BoundRemainder
                | BitAnd -> Some BoundBitAnd
                | BitOr -> Some BoundBitOr
                | BitXor -> Some BoundBitXor
                | _ -> None

            let comparison =
                match operator with
                | EqualTo -> Some BoundEqual
                | NotEqualTo -> Some BoundNotEqual
                | LessThan -> Some BoundLess
                | LessThanOrEqual -> Some BoundLessEqual
                | GreaterThan -> Some BoundGreater
                | GreaterThanOrEqual -> Some BoundGreaterEqual
                | _ -> None

            match arithmetic, comparison with
            | Some operation, _ when isInteger builtins left.Type ->
                Ok(
                    CompletedBinary
                        { Kind = BoundBinary(left, operation, right)
                          Type = left.Type
                          Origin = range }
                )
            | Some(BoundBitAnd | BoundBitOr | BoundBitXor as operation), _ ->
                Ok(SameTypeOperation(operation, left, right))
            | _, Some operation when isInteger builtins left.Type || left.Type = builtins.Bool ->
                Ok(
                    CompletedBinary
                        { Kind = BoundBinary(left, operation, right)
                          Type = builtins.Bool
                          Origin = range }
                )
            | _, Some operation -> Ok(NominalComparison(operation, left, right))
            | _ -> Error(diagnostic "SEM013" tree range "operator is not defined for these operands")
        | Ok _, Ok _ -> Error(diagnostic "SEM014" tree range "operator operands must have the same type")
        | Error problem, _
        | _, Error problem -> Error problem

    let compoundOperator =
        function
        | SimpleAssign -> None
        | AddAssign -> Some Add
        | SubtractAssign -> Some Subtract
        | MultiplyAssign -> Some Multiply
        | DivideAssign -> Some Divide
        | RemainderAssign -> Some Remainder
        | BitAndAssign -> Some BitAnd
        | BitOrAssign -> Some BitOr
        | BitXorAssign -> Some BitXor
        | ShiftLeftAssign -> Some ShiftLeft
        | ShiftRightAssign -> Some ShiftRight

    let compoundAssignment
        (builtins: BuiltinTypes)
        tree
        range
        operator
        (place: BoundExpression)
        (rhs: BoundExpression)
        =
        match compoundOperator operator with
        | None -> Ok rhs
        | Some operation ->
            binary builtins tree range operation (Ok place) (Ok rhs)
            |> Result.bind (function
                | CompletedBinary value -> Ok value
                | SameTypeOperation(operation, left, right) ->
                    Ok
                        { Kind = BoundBinary(left, operation, right)
                          Type = left.Type
                          Origin = range }
                | NominalComparison _ ->
                    Error(diagnostic "SEM013" tree range "compound assignment is not defined for these operands"))

    let comparisonTarget operation range =
        let equality = operation = BoundEqual || operation = BoundNotEqual
        let protocol = if equality then EqProtocol else OrdProtocol

        let name =
            { Kind = Identifier
              Text = (if equality then "Equals" else "Compare")
              Range = range }

        equality, protocol, name

    // Validate the selected contract before the driver demands Ordering cases.
    let comparisonCall
        (tree: SyntaxTree)
        range
        expectedResult
        (left: BoundExpression)
        (right: BoundExpression)
        (interfaceId, arguments, functionId, receiver, _, roles, modes, types, resultType, (failureType: TypeId option))
        : Result<BoundExpression, Diagnostic> =
        if
            not receiver
            || roles <> [ Ordinary; Ordinary ]
            || modes <> [ Look; Look ]
            || types <> [ left.Type; left.Type ]
            || Some resultType <> expectedResult
            || failureType.IsSome
        then
            Error(diagnostic "SEM013" tree range "comparison requires the canonical Eq or Ord contract")
        else
            let values =
                [ left; right ]
                |> List.mapi (fun index value ->
                    { value with
                        Kind = BoundPass(index, Look, false, None, value) })

            let call =
                { Kind = BoundInterfaceCall(left.Type, interfaceId, functionId, None, None, values, arguments)
                  Type = resultType
                  Origin = range }

            Ok call

    let orderingCase tree range operation (definition: SemanticTypeDefinition option) =
        let caseName =
            if operation = BoundLess || operation = BoundGreaterEqual then
                "Less"
            else
                "Greater"

        match
            definition
            |> Option.bind (fun definition ->
                definition.Cases
                |> List.tryFind (fun case' -> case'.Name = caseName && case'.Fields.IsEmpty))
        with
        | Some case' -> Ok case'
        | None -> Error(diagnostic "SEM013" tree range "comparison requires canonical Ordering cases")

    let private negateBoolean (builtins: BuiltinTypes) range value =
        { Kind = BoundUnary(BoundNot, value)
          Type = builtins.Bool
          Origin = range }

    let equality (builtins: BuiltinTypes) range operation call =
        if operation = BoundNotEqual then
            negateBoolean builtins range call
        else
            call

    // IDs arrive only after successful case admission, allocated by SemanticContext.
    let ordering (builtins: BuiltinTypes) range operation (call: BoundExpression) caseId subjectLocal resultLocal =
        let test =
            { Kind = BoundIs(call, subjectLocal, BoundCasePattern(call.Type, caseId, []), resultLocal, false)
              Type = builtins.Bool
              Origin = range }

        if operation = BoundLessEqual || operation = BoundGreaterEqual then
            negateBoolean builtins range test
        else
            test

    let convert (builtins: BuiltinTypes) tree range mode target (value: BoundExpression) =
        if IntegerConversion.admits builtins mode value.Type target then
            Ok
                { Kind = BoundUnary(BoundIntegerConvert mode, value)
                  Type = target
                  Origin = range }
        else
            let operation =
                match mode with
                | ExactIntegerConversion -> "From"
                | TruncatingIntegerConversion -> "Truncate"

            Error(diagnostic "SEM205" tree range $"{operation} has no conversion for these integer types")

    let convertWithFacts
        (builtins: BuiltinTypes)
        tree
        range
        mode
        target
        (value: BoundExpression)
        sourceFacts
        targetIsFlags
        targetFacts
        =
        if FiniteScalarConversion.admits builtins mode value.Type target sourceFacts targetIsFlags targetFacts then
            Ok
                { Kind = BoundUnary(BoundIntegerConvert mode, value)
                  Type = target
                  Origin = range }
        else
            convert builtins tree range mode target value

    // Copy is demanded by the driver only for an actual View; only these two
    // payload widths participate in the existing usize.From view conversion.
    let usizeView (builtins: BuiltinTypes) payload copy (value: BoundExpression) =
        if copy && (payload = builtins.U8 || payload = builtins.U32) then
            { Kind = BoundUnary(BoundViewRead, value)
              Type = payload
              Origin = value.Origin }
        else
            value
