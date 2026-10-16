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
    // Static format syntax selects an ordinary source presentation. The result
    // carries only typed configuration, never a runtime format string.
    let formatSpecifier (builtins: BuiltinTypes) typeId tree (token: Token) =
        let unsupported message =
            Error(diagnostic "SEM344" tree token.Range message)

        let matched =
            System.Text.RegularExpressions.Regex.Match(
                token.Text,
                "^:(?:([<>^])([0-9](?:_?[0-9])*))?(?:\\.([0-9](?:_?[0-9])*))?([A-Za-z_][A-Za-z0-9_]*)?$",
                System.Text.RegularExpressions.RegexOptions.NonBacktracking
            )

        let integer (group: int) =
            let text = matched.Groups[group].Value.Replace("_", "")

            if text = "" then
                Some 0UL
            else
                match UInt64.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Some value
                | _ -> None

        let floating = typeId = builtins.F32 || typeId = builtins.F64

        let unsigned =
            [ builtins.U8; builtins.U16; builtins.U32; builtins.U64; builtins.USize ]
            |> List.contains typeId

        let scalar =
            floating
            || unsigned
            || ([ builtins.I8
                  builtins.I16
                  builtins.I32
                  builtins.I64
                  builtins.ISize
                  builtins.Bool
                  builtins.Rune
                  builtins.StringView ]
                |> List.contains typeId)

        if not matched.Success || not scalar then
            unsupported "this type does not support a static presentation"
        else
            let kind = matched.Groups[4].Value
            let hasPrecision = matched.Groups[3].Success

            let floatPresentation =
                floating
                && (kind = "f" || kind = "e" || kind = "g" || (kind = "" && hasPrecision))

            let radix =
                if kind = "x" then 16UL
                elif kind = "b" then 2UL
                else 10UL

            let style =
                if kind = "e" then 2UL
                elif kind = "g" then 3UL
                elif floatPresentation then 1UL
                else 0UL

            let supported =
                (kind = "" && not hasPrecision)
                || floatPresentation
                || (unsigned && not hasPrecision && (kind = "x" || kind = "b"))

            match integer 2, integer 3 with
            | Some width, Some writtenPrecision when supported ->
                let precision =
                    if hasPrecision then writtenPrecision
                    elif floatPresentation then 6UL
                    else 0UL

                if precision > 324UL then
                    unsupported "float precision exceeds 324 digits"
                else
                    let precision = if kind = "g" && precision = 0UL then 1UL else precision

                    let alignment =
                        if matched.Groups[1].Value = ">" then 1UL
                        elif matched.Groups[1].Value = "^" then 2UL
                        else 0UL

                    Ok(width, alignment, style, precision, radix)
            | _ -> unsupported "unsupported format specifier or out-of-range width/precision"

    // The one escape set shared by string, Rune and byte literals: \" \' \\ \n \r \t \0
    // and \u{hex} naming one Unicode scalar value. `text[index]` is the backslash; the
    // result is the scalar value and the escape's length.
    let private decodeEscape (text: string) index (limit: int) =
        if index + 1 >= limit then
            Error "incomplete escape"
        else
            match text[index + 1] with
            | '"' -> Ok(uint64 '"', 2)
            | '\'' -> Ok(uint64 '\'', 2)
            | '\\' -> Ok(uint64 '\\', 2)
            | 'n' -> Ok(uint64 '\n', 2)
            | 'r' -> Ok(uint64 '\r', 2)
            | 't' -> Ok(uint64 '\t', 2)
            | '0' -> Ok(0UL, 2)
            | 'u' when index + 2 < limit && text[index + 2] = '{' ->
                let close = text.IndexOf('}', index + 3)

                if close < 0 || close >= limit then
                    Error "malformed Unicode escape"
                else
                    let digits = text.Substring(index + 3, close - index - 3)

                    if digits.Length = 0 || digits.Length > 6 || not (Seq.forall Uri.IsHexDigit digits) then
                        Error $"malformed Unicode escape '\\u{{{digits}}}'"
                    else
                        let value =
                            UInt64.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)

                        if IntegerConversion.isRuneScalar value then
                            Ok(value, close - index + 1)
                        else
                            Error $"'\\u{{{digits}}}' is not a Unicode scalar value"
            | escape -> Error $"unsupported escape '\\{escape}'"

    // Decodes the literal body text[start..limit) into scalar values, each marked when it
    // was written as a Unicode escape.
    let private decodeScalars (text: string) start limit =
        let values = ResizeArray<uint64 * bool>()
        let mutable index = start
        let mutable problem = None

        while index < limit && problem.IsNone do
            if text[index] = '\\' then
                match decodeEscape text index limit with
                | Ok(value, length) ->
                    values.Add(value, text[index + 1] = 'u')
                    index <- index + length
                | Error message -> problem <- Some message
            else
                match System.Text.Rune.DecodeFromUtf16(text.AsSpan(index, limit - index)) with
                | System.Buffers.OperationStatus.Done, rune, consumed ->
                    values.Add(uint64 rune.Value, false)
                    index <- index + consumed
                | _ -> problem <- Some "text is not valid Unicode"

        match problem with
        | Some message -> Error message
        | None -> Ok(List.ofSeq values)

    let private decodeString tree (token: Token) =
        decodeScalars token.Text 1 (token.Text.Length - 1)
        |> Result.map (fun values ->
            let text = StringBuilder()

            for value, _ in values do
                text.Append(System.Text.Rune(int value).ToString()) |> ignore

            Encoding.UTF8.GetBytes(text.ToString()))
        |> Result.mapError (fun message -> diagnostic "SEM209" tree token.Range $"string literal: {message}")

    // The driver supplies its selected type. Discovery keeps an unanchored
    // literal unresolved; only value binding applies the final I32 fallback.
    let integerLiteralType (builtins: BuiltinTypes) expected =
        expected
        |> Option.filter (fun typeId -> (IntegerConversion.admitted builtins typeId).IsSome)
        |> Option.defaultValue builtins.I32

    let isFloat = FloatOperation.isFloat

    let isNumeric builtins typeId =
        isFloat builtins typeId || (IntegerConversion.admitted builtins typeId).IsSome

    let floatLiteral (builtins: BuiltinTypes) tree expected (token: Token) =
        let typeId =
            expected |> Option.filter (isFloat builtins) |> Option.defaultValue builtins.F64

        let text = token.Text.Replace("_", "")

        // FB6: a finite decimal literal whose correctly rounded value is infinite at its
        // type is rejected; rounding down to a subnormal or zero is ordinary IEEE rounding.
        let overflows width =
            Error(diagnostic "SEM006" tree token.Range $"{width} literal overflows to infinity")

        if typeId = builtins.F32 then
            match Single.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true, value when Single.IsInfinity value -> overflows "f32"
            | true, value ->
                Ok
                    { Kind = BoundFloatConstant(uint64 (BitConverter.SingleToUInt32Bits value))
                      Type = typeId
                      Origin = token.Range }
            | _ -> Error(diagnostic "SEM006" tree token.Range "invalid f32 literal")
        else
            match Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true, value when Double.IsInfinity value -> overflows "f64"
            | true, value ->
                Ok
                    { Kind = BoundFloatConstant(BitConverter.DoubleToUInt64Bits value)
                      Type = typeId
                      Origin = token.Range }
            | _ -> Error(diagnostic "SEM006" tree token.Range "invalid f64 literal")

    // i32 values keep their own constant form; every other signed width carries its
    // value in an i64 constant and every unsigned width in a u64 constant. The type
    // selects the width, and phase verifiers check the value against its range.
    let signedConstant (builtins: BuiltinTypes) typeId (value: int64) =
        if typeId = builtins.I32 then
            BoundInt32Constant(int32 value)
        else
            BoundInt64Constant value

    // The message names the expected type with its range and the literal as written
    // (a pattern bound includes its sign).
    let outOfRangeText tree range (text: string) builtins typeId =
        let expected =
            match IntegerConversion.name builtins typeId, IntegerConversion.admitted builtins typeId with
            | Some name, Some(bits, true) -> $"{name} (-{bigint.Pow(2I, bits - 1)}..={bigint.Pow(2I, bits - 1) - 1I})"
            | Some name, Some(bits, false) -> $"{name} (0..={bigint.Pow(2I, bits) - 1I})"
            | _ -> "integer"

        diagnostic "SEM006" tree range $"integer literal {text} is outside {expected}"

    let private outOfRange tree (token: Token) builtins typeId =
        outOfRangeText tree token.Range token.Text builtins typeId

    let integerLiteral (builtins: BuiltinTypes) tree typeId (token: Token) =
        let typeId = integerLiteralType builtins (Some typeId)

        match IntegerLiteral.tryValue token.Text, IntegerConversion.admitted builtins typeId with
        | Some value, Some(bits, false) when bits = 64 || value < (1UL <<< bits) ->
            Ok
                { Kind = BoundUnsignedConstant value
                  Type = typeId
                  Origin = token.Range }
        | Some value, Some(bits, true) when value < (1UL <<< (bits - 1)) ->
            Ok
                { Kind = signedConstant builtins typeId (int64 value)
                  Type = typeId
                  Origin = token.Range }
        | _ -> Error(outOfRange tree token builtins typeId)

    // A Rune literal `'A'` is one Unicode scalar value; a byte literal `b'A'` is one
    // ASCII u8 and takes no \u escape.
    let characterLiteral (builtins: BuiltinTypes) tree (token: Token) =
        let isByte = token.Kind = ByteCharacter
        let start = if isByte then 2 else 1

        let problem message =
            Error(diagnostic "SEM209" tree token.Range message)

        match decodeScalars token.Text start (token.Text.Length - 1) with
        | Error message -> problem $"character literal: {message}"
        | Ok [] -> problem "character literal is empty"
        | Ok [ value, _ ] when not isByte ->
            Ok
                { Kind = BoundUnsignedConstant value
                  Type = builtins.Rune
                  Origin = token.Range }
        | Ok [ value, false ] when value <= 0x7FUL ->
            Ok
                { Kind = BoundUnsignedConstant value
                  Type = builtins.U8
                  Origin = token.Range }
        | Ok [ _ ] -> problem "byte literal must be one ASCII character without a Unicode escape"
        | Ok _ -> problem "character literal must contain exactly one Unicode scalar value"

    let stringLiteral (builtins: BuiltinTypes) describe tree expectedType (token: Token) =
        if expectedType |> Option.exists (fun typeId -> typeId <> builtins.StringView) then
            Error(
                diagnostic
                    "SEM210"
                    tree
                    token.Range
                    $"text literal requires StringView: {TypeDisplay.mismatch describe expectedType.Value builtins.StringView}"
            )
        else
            decodeString tree token
            |> Result.map (fun value ->
                { Kind = BoundStringConstant(ImmutableBytes.ofArray value)
                  Type = builtins.StringView
                  Origin = token.Range })

    let booleanLiteral (builtins: BuiltinTypes) (token: Token) value =
        Ok
            { Kind = BoundBooleanConstant value
              Type = builtins.Bool
              Origin = token.Range }

    // `-N` binds N at its magnitude, so the one magnitude past the signed maximum (the
    // type's minimum) is decoded here instead of by integerLiteral.
    let minimumLiteral (builtins: BuiltinTypes) typeId operand =
        match operand, IntegerConversion.admitted builtins typeId with
        | IntegerExpression token, Some(bits, true) ->
            match IntegerLiteral.tryValue token.Text with
            | Some value when value = (1UL <<< (bits - 1)) ->
                Some(signedConstant builtins typeId (if bits = 64 then Int64.MinValue else -(int64 value)))
            | _ -> None
        | _ -> None

    let negate (builtins: BuiltinTypes) tree range (operand: BoundExpression) =
        match IntegerConversion.admitted builtins operand.Type with
        | Some(_, true) ->
            Ok
                { Kind = BoundUnary(BoundNegate, operand)
                  Type = operand.Type
                  Origin = range }
        | _ when isFloat builtins operand.Type ->
            Ok
                { Kind = BoundFloatOperation(FloatNegate, [ operand ])
                  Type = operand.Type
                  Origin = range }
        | _ -> Error(diagnostic "SEM016" tree range "negation requires a signed integer or float")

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

    let rec isFloatSyntax syntax =
        match syntax with
        | FloatExpression _ -> true
        | UnaryExpression(Negate, operand, _)
        | GroupedExpression(operand, _)
        | PassingExpression(_, operand, _)
        | LabeledExpression(_, operand, _) -> isFloatSyntax operand
        | BinaryExpression(left, (Add | Subtract | Multiply | Divide | Remainder), right, _) ->
            isFloatSyntax left && isFloatSyntax right
        | _ -> false

    let isNumericSyntax syntax =
        isIntegerSyntax syntax || isFloatSyntax syntax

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
            | Some operation, _ when isFloat builtins left.Type ->
                let floatOperation =
                    match operation with
                    | BoundAdd -> Some FloatAdd
                    | BoundSubtract -> Some FloatSubtract
                    | BoundMultiply -> Some FloatMultiply
                    | BoundDivide -> Some FloatDivide
                    | BoundRemainder -> Some FloatRemainder
                    | _ -> None

                match floatOperation with
                | Some operation ->
                    Ok(
                        CompletedBinary
                            { Kind = BoundFloatOperation(operation, [ left; right ])
                              Type = left.Type
                              Origin = range }
                    )
                | None -> Error(diagnostic "SEM013" tree range "bitwise operators require integer operands")
            | Some operation, _ when isInteger builtins left.Type ->
                Ok(
                    CompletedBinary
                        { Kind = BoundBinary(left, operation, right)
                          Type = left.Type
                          Origin = range }
                )
            | Some(BoundBitAnd | BoundBitOr | BoundBitXor as operation), _ ->
                Ok(SameTypeOperation(operation, left, right))
            | _, Some operation when
                isInteger builtins left.Type
                || isFloat builtins left.Type
                || left.Type = builtins.Bool
                || left.Type = builtins.Rune
                ->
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
        if
            mode = ExactIntegerConversion
            && FloatOperation.exactConversion builtins value.Type target
        then
            Ok
                { Kind = BoundFloatOperation(FloatConvert, [ value ])
                  Type = target
                  Origin = range }
        elif IntegerConversion.admits builtins mode value.Type target then
            Ok
                { Kind = BoundUnary(BoundIntegerConvert mode, value)
                  Type = target
                  Origin = range }
        else
            let operation =
                match mode with
                | ExactIntegerConversion -> "From"
                | TruncatingIntegerConversion -> "Truncate"

            Error(diagnostic "SEM205" tree range $"{operation} has no conversion for these numeric types")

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
