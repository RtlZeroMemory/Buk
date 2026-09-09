// What this file is:
// The Meta evaluator for the admitted scalar constant-expression subset.
// What it does:
// Evaluates bound literals and operators with width checks and semantic diagnostics.
// Why and how:
// A caller-owned work budget is shared across evaluations; BigInteger intermediates
// prevent host overflow from deciding source arithmetic before declared-width checks.

namespace Buk.Semantics

open System.Numerics
open Buk.Base

type ConstantEvaluationBudget = internal { mutable Remaining: int }

[<RequireQualifiedAccess>]
module Meta =
    // The returned mutable budget begins at 65,536 visits and can span many initializers.
    // evaluateConstant also rejects depth > 128, with root depth zero.
    let constantBudget () = { Remaining = 65536 }

    let isScalarConstantType (builtins: BuiltinTypes) typeId =
        [ builtins.I32
          builtins.I64
          builtins.U8
          builtins.U16
          builtins.U32
          builtins.USize
          builtins.Bool ]
        |> List.contains typeId

    let evaluateConstant (budget: ConstantEvaluationBudget) (builtins: BuiltinTypes) fileId expression =
        let problem id range message =
            Error
                { Id = id
                  Category = Semantic
                  Stage = "const-evaluation"
                  FileId = Some fileId
                  Range = Some range
                  Message = message
                  Related = []
                  Notes = [] }

        let unsupported range =
            problem "SEM322" range "operation is outside the admitted constant evaluation subset"

        let integer (value: BoundExpression) =
            match value.Kind with
            | BoundInt32Constant number when value.Type = builtins.I32 -> Some(bigint number)
            | BoundInt64Constant number when value.Type = builtins.I64 -> Some(bigint number)
            | BoundUnsignedConstant number when
                value.Type = builtins.U8
                || value.Type = builtins.U16
                || value.Type = builtins.U32
                || value.Type = builtins.USize
                ->
                Some(bigint number)
            | _ -> None

        // Integer range checks precede host conversion; usize uses the implemented 64-bit
        // width here. Boolean short-circuiting below avoids evaluating an unused operand.
        let normalized (source: BoundExpression) (number: BigInteger) =
            let bits, signed =
                if source.Type = builtins.I32 then 32, true
                elif source.Type = builtins.I64 then 64, true
                elif source.Type = builtins.U8 then 8, false
                elif source.Type = builtins.U16 then 16, false
                elif source.Type = builtins.U32 then 32, false
                else 64, false

            let limit = BigInteger.One <<< (if signed then bits - 1 else bits)
            let minimum = if signed then -limit else BigInteger.Zero

            if number < minimum || number >= limit then
                problem "SEM323" source.Origin "constant arithmetic overflows its declared integer width"
            else
                let kind =
                    if source.Type = builtins.I32 then
                        BoundInt32Constant(int32 number)
                    elif source.Type = builtins.I64 then
                        BoundInt64Constant(int64 number)
                    else
                        BoundUnsignedConstant(uint64 number)

                Ok { source with Kind = kind }

        let boolean (source: BoundExpression) value =
            if source.Type = builtins.Bool then
                Ok
                    { source with
                        Kind = BoundBooleanConstant value }
            else
                unsupported source.Origin

        let rec evaluate depth (source: BoundExpression) =
            budget.Remaining <- budget.Remaining - 1

            if budget.Remaining < 0 || depth > 128 then
                problem "SEM324" source.Origin "constant evaluation exceeds its finite work limit"
            else
                let nested = evaluate (depth + 1)

                match source.Kind with
                | BoundInt32Constant _
                | BoundInt64Constant _
                | BoundUnsignedConstant _ ->
                    match integer source with
                    | Some value -> normalized source value
                    | None -> unsupported source.Origin
                | BoundBooleanConstant _ when source.Type = builtins.Bool -> Ok source
                | BoundUnitConstant when source.Type = builtins.Unit -> Ok source
                | BoundUnary(BoundNegate, operand) ->
                    nested operand
                    |> Result.bind (fun value ->
                        match integer value with
                        | Some number when source.Type = value.Type -> normalized source -number
                        | _ -> unsupported source.Origin)
                | BoundUnary(BoundNot, operand) ->
                    nested operand
                    |> Result.bind (fun value ->
                        match value.Kind with
                        | BoundBooleanConstant value -> boolean source (not value)
                        | _ -> unsupported source.Origin)
                | BoundBinary(left, operation, right) ->
                    nested left
                    |> Result.bind (fun left ->
                        match operation, left.Kind with
                        | BoundAnd, BoundBooleanConstant false -> boolean source false
                        | BoundOr, BoundBooleanConstant true -> boolean source true
                        | _ ->
                            nested right
                            |> Result.bind (fun right ->
                                match operation, left.Kind, right.Kind, integer left, integer right with
                                | BoundAnd, BoundBooleanConstant left, BoundBooleanConstant right, _, _ ->
                                    boolean source (left && right)
                                | BoundOr, BoundBooleanConstant left, BoundBooleanConstant right, _, _ ->
                                    boolean source (left || right)
                                | BoundEqual, BoundBooleanConstant left, BoundBooleanConstant right, _, _ ->
                                    boolean source (left = right)
                                | BoundNotEqual, BoundBooleanConstant left, BoundBooleanConstant right, _, _ ->
                                    boolean source (left <> right)
                                | _, _, _, Some a, Some b when left.Type = right.Type ->
                                    match operation with
                                    | BoundEqual -> boolean source (a = b)
                                    | BoundNotEqual -> boolean source (a <> b)
                                    | BoundLess -> boolean source (a < b)
                                    | BoundLessEqual -> boolean source (a <= b)
                                    | BoundGreater -> boolean source (a > b)
                                    | BoundGreaterEqual -> boolean source (a >= b)
                                    | _ when source.Type <> left.Type -> unsupported source.Origin
                                    | BoundAdd -> normalized source (a + b)
                                    | BoundSubtract -> normalized source (a - b)
                                    | BoundMultiply -> normalized source (a * b)
                                    | BoundDivide
                                    | BoundRemainder when b.IsZero ->
                                        problem "SEM323" source.Origin "constant arithmetic divides by zero"
                                    | BoundDivide -> normalized source (a / b)
                                    | BoundRemainder ->
                                        // The ordinary signed division pair panics even if the remainder is zero.
                                        normalized source (a / b) |> Result.bind (fun _ -> normalized source (a % b))
                                    | _ -> unsupported source.Origin
                                | _ -> unsupported source.Origin))
                | _ -> unsupported source.Origin

        evaluate 0 expression
