// What this file is:
// NumericBinding owns typed literal decoding and finite numeric expression facts.
// What it does:
// Checks selected literals, primitive operations, nominal comparison contracts
// and exact numeric conversions, then constructs their current bound forms.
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

    // The driver supplies its selected type. Preserve the existing I32 fallback
    // for other expected types; this leaf does not infer a different width.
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
        typeId = builtins.I32
        || typeId = builtins.I64
        || typeId = builtins.U8
        || typeId = builtins.U16
        || typeId = builtins.U32
        || typeId = builtins.USize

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
        | Ok left, Ok right when left.Type = right.Type ->
            let arithmetic =
                match operator with
                | Add -> Some BoundAdd
                | Subtract -> Some BoundSubtract
                | Multiply -> Some BoundMultiply
                | Divide -> Some BoundDivide
                | Remainder -> Some BoundRemainder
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
            { Kind = BoundIs(call, subjectLocal, BoundCasePattern(call.Type, caseId, []), resultLocal)
              Type = builtins.Bool
              Origin = range }

        if operation = BoundLessEqual || operation = BoundGreaterEqual then
            negateBoolean builtins range test
        else
            test

    let usizeFrom (builtins: BuiltinTypes) tree range (value: BoundExpression) =
        if value.Type = builtins.U8 then
            Ok
                { Kind = BoundUnary(BoundUSizeFromU8, value)
                  Type = builtins.USize
                  Origin = range }
        elif value.Type = builtins.U32 then
            Ok
                { Kind = BoundUnary(BoundUSizeFromU32, value)
                  Type = builtins.USize
                  Origin = range }
        else
            Error(diagnostic "SEM205" tree range "usize.From requires u8 or u32")

    let u16FromU8 (builtins: BuiltinTypes) range value =
        { Kind = BoundUnary(BoundU16FromU8, value)
          Type = builtins.U16
          Origin = range }

    let u32TruncateUSize (builtins: BuiltinTypes) range value =
        { Kind = BoundUnary(BoundU32TruncateUSize, value)
          Type = builtins.U32
          Origin = range }

    let i32TruncateU32 (builtins: BuiltinTypes) range value =
        { Kind = BoundUnary(BoundI32TruncateU32, value)
          Type = builtins.I32
          Origin = range }

    let cSizeFromUSize (builtins: BuiltinTypes) range value =
        { Kind = BoundUnary(BoundCSizeFromUSize, value)
          Type = builtins.CSize
          Origin = range }

    let usizeTruncateI64 (builtins: BuiltinTypes) range value =
        { Kind = BoundUnary(BoundUSizeTruncateI64, value)
          Type = builtins.USize
          Origin = range }

    // Copy is demanded by the driver only for an actual View; only these two
    // payload widths participate in the existing usize.From view conversion.
    let usizeView (builtins: BuiltinTypes) payload copy (value: BoundExpression) =
        if copy && (payload = builtins.U8 || payload = builtins.U32) then
            { Kind = BoundUnary(BoundViewRead, value)
              Type = payload
              Origin = value.Origin }
        else
            value
