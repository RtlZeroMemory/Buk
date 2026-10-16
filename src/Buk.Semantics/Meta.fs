// What this file is:
// The Meta evaluator for the admitted scalar constant-expression subset.
// What it does:
// Evaluates bound literals and operators with width checks and semantic diagnostics.
// Why and how:
// A caller-owned work budget is shared across evaluations; BigInteger intermediates
// prevent host overflow from deciding source arithmetic before declared-width checks.
// Every constant walker charges through that same budget owner. Retained body captures
// keep immutable ordered receipts; ordinary visits create no capture or replay records.

namespace Buk.Semantics

open System.Numerics
open System.Collections.Generic
open Buk.Base

/// The exact ordered visits/spends made by one capture on the original constant budget.
/// Only the budget owner constructs receipts; no successful check or remaining balance is copied.
[<Sealed>]
type ConstantWorkReceipt internal (charges: (int option * bool) list) =
    member internal _.Charges = charges

/// One semantic invocation owns this budget. All visits and explicit spends go through it,
/// including catalog, normalization, HIR and projection walks. Captures observe actual work;
/// they neither reset the budget nor accept work on a worker's behalf.
[<Sealed>]
type ConstantEvaluationBudget internal (initial: int) =
    let mutable remaining = initial
    let mutable captures: Stack<ResizeArray<int option * bool>> option = None

    // Visits always decrement, including after exhaustion. Explicit spends retain the
    // original negative/insufficient-amount refusal, which sets the terminal balance to -1.
    let apply balance explicitSpend amount =
        if not explicitSpend then
            let next = balance - 1
            struct (next, next >= 0)
        elif amount < 0 || balance < amount then
            struct (-1, false)
        else
            struct (balance - amount, true)

    let charge explicitSpend amount =
        let struct (next, accepted) = apply remaining explicitSpend amount
        remaining <- next

        match captures with
        | Some scopes ->
            let recorded = if explicitSpend then Some amount else None

            for scope in scopes do
                scope.Add(recorded, accepted)
        | None -> ()

        accepted

    member _.Remaining = remaining

    member internal _.Visit() = charge false 0 |> ignore
    member internal _.TrySpend(amount) = charge true amount

    member internal _.Capture(action: unit -> 'T) =
        let scope = ResizeArray<int option * bool>()

        let scopes =
            match captures with
            | Some scopes -> scopes
            | None ->
                let scopes = Stack()
                captures <- Some scopes
                scopes

        scopes.Push scope

        try
            let value = action ()
            value, ConstantWorkReceipt(List.ofSeq scope)
        finally
            scopes.Pop() |> ignore

            if scopes.Count = 0 then
                captures <- None

    member internal _.Current(receipt: ConstantWorkReceipt) =
        let mutable balance = remaining
        let mutable valid = balance >= 0

        for amount, originallyAccepted in receipt.Charges do
            if valid then
                let struct (next, accepted) =
                    match amount with
                    | None -> apply balance false 0
                    | Some amount -> apply balance true amount

                balance <- next
                valid <- originallyAccepted && accepted

        valid

    member internal this.Replay(receipt: ConstantWorkReceipt) =
        // A refused trace cannot consume a prefix and then rerun fresh on a changed budget.
        // Current is observational and validates the complete immutable receipt first.
        if not (this.Current receipt) then
            false
        else
            let mutable accepted = true

            for amount, _ in receipt.Charges do
                if accepted then
                    accepted <-
                        match amount with
                        | None -> charge false 0
                        | Some amount -> charge true amount

            accepted

[<RequireQualifiedAccess>]
module Meta =
    // The returned mutable budget begins at 65,536 visits and can span many initializers.
    // evaluateConstant also rejects depth > 128, with root depth zero.
    let constantBudget () = ConstantEvaluationBudget 65536

    /// A worker-private budget seeded with the canonical budget's current balance (T5.2).
    /// It only bounds the private attempt: its captured receipt is validated and replayed
    /// against the canonical budget at the merge (`constantWorkCurrent` first), and a
    /// receipt the canonical balance no longer admits refuses the private product. The
    /// canonical budget is never charged by the fork.
    let forkConstantBudget (budget: ConstantEvaluationBudget) =
        ConstantEvaluationBudget budget.Remaining

    // Cross-assembly walkers spend the same bounded budget without exposing its state.
    let trySpendConstantWork (budget: ConstantEvaluationBudget) amount = budget.TrySpend amount

    /// The same single-node decrement used by every constant graph walker; its caller keeps
    /// its original depth/shape/error check and source diagnostic position.
    let visitConstantWork (budget: ConstantEvaluationBudget) = budget.Visit()

    /// Captures on the original owner. Throwing/canceled attempts close their private recorder
    /// while preserving all actual spent work; only a completed action returns a receipt.
    let captureConstantWork (budget: ConstantEvaluationBudget) action = budget.Capture action

    /// Observational current check; failed or now-too-large traces refuse retained replay.
    let constantWorkCurrent (budget: ConstantEvaluationBudget) receipt = budget.Current receipt

    /// Refuses before mutation unless the complete originally accepted trace is current,
    /// then replays through the same charge owner without a reset or copied spend balance.
    let tryReplayConstantWork (budget: ConstantEvaluationBudget) receipt = budget.Replay receipt

    let isScalarConstantType (builtins: BuiltinTypes) typeId =
        IntegerConversion.isPrimitiveScalar builtins typeId
        || FloatOperation.isFloat builtins typeId
        || typeId = builtins.Bool

    let private evaluateConstantCore
        (budget: ConstantEvaluationBudget)
        (builtins: BuiltinTypes)
        (fileId: SourceFileId option)
        expression
        =
        let problem id range message =
            Error
                { Id = id
                  Category = Semantic
                  Stage = "const-evaluation"
                  FileId = fileId
                  Range = fileId |> Option.map (fun _ -> range)
                  Message = message
                  Related = []
                  Fixes = []
                  Notes = [] }

        let unsupported range =
            problem "SEM322" range "operation is outside the admitted constant evaluation subset"

        let integer (value: BoundExpression) =
            match value.Kind with
            | BoundInt32Constant number when value.Type = builtins.I32 -> Some(bigint number)
            | BoundInt64Constant number when IntegerConversion.signedConstantFits builtins value.Type number ->
                Some(bigint number)
            | BoundUnsignedConstant number when
                value.Type <> builtins.Rune
                && IntegerConversion.unsignedConstantFits builtins value.Type number
                ->
                Some(bigint number)
            | _ -> None

        // Integer range checks precede host conversion; usize uses the implemented 64-bit
        // width here. Boolean short-circuiting below avoids evaluating an unused operand.
        let integerShape typeId =
            match IntegerConversion.admitted builtins typeId with
            | Some shape -> shape
            | None -> invalidOp "constant evaluation requires an admitted integer width"

        let integerWidth typeId = fst (integerShape typeId)

        let normalized (source: BoundExpression) (number: BigInteger) =
            let bits, signed = integerShape source.Type

            let limit = BigInteger.One <<< (if signed then bits - 1 else bits)
            let minimum = if signed then -limit else BigInteger.Zero

            if number < minimum || number >= limit then
                problem "SEM323" source.Origin "constant arithmetic overflows its declared integer width"
            else
                let kind =
                    if source.Type = builtins.I32 then
                        BoundInt32Constant(int32 number)
                    elif signed then
                        BoundInt64Constant(int64 number)
                    else
                        BoundUnsignedConstant(uint64 number)

                Ok { source with Kind = kind }

        let wrapBits (source: BoundExpression) (number: BigInteger) =
            let bits, signed = integerShape source.Type

            let modulus = BigInteger.One <<< bits
            let truncated = number &&& (modulus - BigInteger.One)

            let result =
                if signed && truncated >= (BigInteger.One <<< (bits - 1)) then
                    truncated - modulus
                else
                    truncated

            normalized source result

        let toBits (source: BoundExpression) (number: BigInteger) =
            let bits = integerWidth source.Type

            if number < BigInteger.Zero then
                number + (BigInteger.One <<< bits)
            else
                number

        let boolean (source: BoundExpression) value =
            if source.Type = builtins.Bool then
                Ok
                    { source with
                        Kind = BoundBooleanConstant value }
            else
                unsupported source.Origin

        let rec evaluate depth (source: BoundExpression) =
            visitConstantWork budget

            if budget.Remaining < 0 || depth > 128 then
                problem "SEM324" source.Origin "constant evaluation exceeds its finite work limit"
            else
                let nested = evaluate (depth + 1)

                match source.Kind with
                | BoundConstantParameter _
                | BoundAssociatedConstant _ ->
                    problem "SEM322" source.Origin "constant parameter requires exact substitution"
                | BoundUnsignedConstant number when source.Type = builtins.Rune && IntegerConversion.isRuneScalar number ->
                    Ok source
                | BoundFloatConstant bits when FloatOperation.constantFits builtins source.Type bits -> Ok source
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
                | BoundUnary(BoundBitNot, operand) ->
                    nested operand
                    |> Result.bind (fun value ->
                        match integer value with
                        | Some number when source.Type = value.Type ->
                            let bits = integerWidth value.Type
                            let mask = (BigInteger.One <<< bits) - BigInteger.One
                            wrapBits source (toBits value number ^^^ mask)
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
                                // Runes compare by scalar value and admit no arithmetic.
                                | _, BoundUnsignedConstant a, BoundUnsignedConstant b, _, _ when
                                    left.Type = builtins.Rune && right.Type = builtins.Rune
                                    ->
                                    match operation with
                                    | BoundEqual -> boolean source (a = b)
                                    | BoundNotEqual -> boolean source (a <> b)
                                    | BoundLess -> boolean source (a < b)
                                    | BoundLessEqual -> boolean source (a <= b)
                                    | BoundGreater -> boolean source (a > b)
                                    | BoundGreaterEqual -> boolean source (a >= b)
                                    | _ -> unsupported source.Origin
                                | _, _, _, Some a, Some b when
                                    operation = BoundShiftLeft || operation = BoundShiftRight
                                    ->
                                    if left.Type <> source.Type || right.Type <> builtins.U32 then
                                        unsupported source.Origin
                                    else
                                        let width = integerWidth left.Type

                                        if b < BigInteger.Zero || b >= bigint width then
                                            problem
                                                "SEM323"
                                                source.Origin
                                                "constant shift count is outside the value width"
                                        else
                                            let count = int b

                                            match operation with
                                            | BoundShiftLeft ->
                                                wrapBits source (BigInteger.op_LeftShift (toBits left a, count))
                                            | BoundShiftRight when integerShape left.Type |> snd ->
                                                wrapBits source (BigInteger.op_RightShift (a, count))
                                            | BoundShiftRight ->
                                                wrapBits source (BigInteger.op_RightShift (toBits left a, count))
                                            | _ -> unsupported source.Origin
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
                                    | BoundBitAnd -> wrapBits source (toBits left a &&& toBits right b)
                                    | BoundBitOr -> wrapBits source (toBits left a ||| toBits right b)
                                    | BoundBitXor -> wrapBits source (toBits left a ^^^ toBits right b)
                                    | BoundDivide
                                    | BoundRemainder when b.IsZero ->
                                        problem "SEM323" source.Origin "constant arithmetic divides by zero"
                                    | BoundDivide -> normalized source (a / b)
                                    | BoundRemainder ->
                                        // The ordinary signed division pair panics even if the remainder is zero.
                                        normalized source (a / b) |> Result.bind (fun _ -> normalized source (a % b))
                                    | _ -> unsupported source.Origin
                                | _ -> unsupported source.Origin))
                | BoundFloatOperation(FloatNegate, [ operand ]) ->
                    nested operand
                    |> Result.bind (fun value ->
                        match value.Kind with
                        | BoundFloatConstant bits when
                            value.Type = source.Type
                            && FloatOperation.constantFits builtins source.Type bits
                            ->
                            let sign =
                                if source.Type = builtins.F32 then
                                    0x80000000UL
                                else
                                    0x8000000000000000UL

                            Ok
                                { source with
                                    Kind = BoundFloatConstant(bits ^^^ sign) }
                        | _ -> unsupported source.Origin)
                | BoundFloatOperation _ -> unsupported source.Origin
                | BoundIntegerNamed(operation, operands) ->
                    operands
                    |> List.fold
                        (fun state operand ->
                            state
                            |> Result.bind (fun values -> nested operand |> Result.map (fun value -> value :: values)))
                        (Ok [])
                    |> Result.bind (fun values ->
                        let values = List.rev values
                        let numbers = values |> List.map integer

                        let width typeId = integerWidth typeId

                        let wrap source number = wrapBits source number

                        let saturate (source: BoundExpression) (number: BigInteger) =
                            let bits, signed = integerShape source.Type

                            let limit = BigInteger.One <<< (if signed then bits - 1 else bits)
                            let minimum = if signed then -limit else BigInteger.Zero
                            let maximum = limit - BigInteger.One

                            if number < minimum then normalized source minimum
                            elif number > maximum then normalized source maximum
                            else normalized source number

                        let countBits operand number bits =
                            let mutable remaining =
                                toBits operand number &&& ((BigInteger.One <<< bits) - BigInteger.One)

                            let mutable count = 0

                            while remaining > BigInteger.Zero do
                                if remaining &&& BigInteger.One = BigInteger.One then
                                    count <- count + 1

                                remaining <- remaining >>> 1

                            bigint count

                        match operation, values, numbers with
                        | IntegerWrappingAdd, [ left; right ], [ Some a; Some b ] when
                            left.Type = source.Type && right.Type = source.Type
                            ->
                            wrap source (a + b)
                        | IntegerWrappingSub, [ left; right ], [ Some a; Some b ] when
                            left.Type = source.Type && right.Type = source.Type
                            ->
                            wrap source (a - b)
                        | IntegerWrappingMul, [ left; right ], [ Some a; Some b ] when
                            left.Type = source.Type && right.Type = source.Type
                            ->
                            wrap source (a * b)
                        | IntegerWrappingNeg, [ operand ], [ Some a ] when operand.Type = source.Type -> wrap source -a
                        | IntegerSaturatingAdd, [ left; right ], [ Some a; Some b ] when
                            left.Type = source.Type && right.Type = source.Type
                            ->
                            saturate source (a + b)
                        | IntegerSaturatingSub, [ left; right ], [ Some a; Some b ] when
                            left.Type = source.Type && right.Type = source.Type
                            ->
                            saturate source (a - b)
                        | IntegerSaturatingMul, [ left; right ], [ Some a; Some b ] when
                            left.Type = source.Type && right.Type = source.Type
                            ->
                            saturate source (a * b)
                        | IntegerLeadingZeros, [ operand ], [ Some a ] when source.Type = builtins.U32 ->
                            let bits = width operand.Type
                            let mask = (BigInteger.One <<< bits) - BigInteger.One
                            let value = toBits operand a &&& mask

                            if value = BigInteger.Zero then
                                normalized source (bigint bits)
                            else
                                let mutable leading = 0
                                let mutable bit = BigInteger.One <<< (bits - 1)

                                while leading < bits && (value &&& bit) = BigInteger.Zero do
                                    leading <- leading + 1
                                    bit <- bit >>> 1

                                normalized source (bigint leading)
                        | IntegerTrailingZeros, [ operand ], [ Some a ] when source.Type = builtins.U32 ->
                            let bits = width operand.Type
                            let mask = (BigInteger.One <<< bits) - BigInteger.One
                            let value = toBits operand a &&& mask

                            if value = BigInteger.Zero then
                                normalized source (bigint bits)
                            else
                                let mutable trailing = 0
                                let mutable remaining = value

                                while remaining &&& BigInteger.One = BigInteger.Zero do
                                    trailing <- trailing + 1
                                    remaining <- remaining >>> 1

                                normalized source (bigint trailing)
                        | IntegerPopCount, [ operand ], [ Some a ] when source.Type = builtins.U32 ->
                            normalized source (countBits operand a (width operand.Type))
                        | IntegerRotateLeft, [ operand; countOperand ], [ Some a; Some b ] when
                            operand.Type = source.Type && countOperand.Type = builtins.U32
                            ->
                            let bits = width operand.Type
                            let count = int (b % bigint bits)
                            let mask = (BigInteger.One <<< bits) - BigInteger.One
                            let value = toBits operand a &&& mask
                            let rotated = ((value <<< count) ||| (value >>> (bits - count))) &&& mask
                            wrap source rotated
                        | IntegerRotateRight, [ operand; countOperand ], [ Some a; Some b ] when
                            operand.Type = source.Type && countOperand.Type = builtins.U32
                            ->
                            let bits = width operand.Type
                            let count = int (b % bigint bits)
                            let mask = (BigInteger.One <<< bits) - BigInteger.One
                            let value = toBits operand a &&& mask
                            let rotated = ((value >>> count) ||| (value <<< (bits - count))) &&& mask
                            wrap source rotated
                        | IntegerByteSwap, [ operand ], [ Some a ] when operand.Type = source.Type ->
                            let bits = width operand.Type
                            let bytes = bits / 8
                            let mask = (BigInteger.One <<< bits) - BigInteger.One
                            let value = toBits operand a &&& mask
                            let mutable swapped = BigInteger.Zero

                            for index in 0 .. bytes - 1 do
                                let byte = (value >>> (index * 8)) &&& bigint 255
                                swapped <- swapped ||| (byte <<< ((bytes - 1 - index) * 8))

                            wrap source swapped
                        | _ -> unsupported source.Origin)
                | _ -> unsupported source.Origin

        evaluate 0 expression

    let evaluateConstant budget builtins fileId expression =
        evaluateConstantCore budget builtins (Some fileId) expression

    // Raw representation conversion: scalar term admission belongs to normalization.
    // A dependent term has no concrete expression and cannot enter runtime IR here.
    let tryConstantTermValue range (term: ScalarConstantTerm) =
        match term.Expression with
        | ScalarValue literal ->
            let kind =
                match literal with
                | ScalarInt32 number -> BoundInt32Constant number
                | ScalarFloatBits number -> BoundFloatConstant number
                | ScalarInt64 number -> BoundInt64Constant number
                | ScalarUnsigned number -> BoundUnsignedConstant number
                | ScalarBoolean value -> BoundBooleanConstant value

            Some
                { Type = term.ValueType
                  Origin = range
                  Kind = kind }
        | _ -> None

    // Reify an admitted recipe for the ordinary typed binder without executing it.
    let rec expressionOfConstantTerm range (term: ScalarConstantTerm) =
        let nested = expressionOfConstantTerm range

        let kind =
            match term.Expression with
            | ScalarValue _ -> (tryConstantTermValue range term).Value.Kind
            | ScalarParameter parameter -> BoundConstantParameter parameter
            | ScalarAssociatedConstant selection -> BoundAssociatedConstant selection
            | ScalarUnary(operation, operand) -> BoundUnary(operation, nested operand)
            | ScalarBinary(left, operation, right) -> BoundBinary(nested left, operation, nested right)

        { Type = term.ValueType
          Origin = range
          Kind = kind }

    // Scalar recipes reuse evaluateConstant for every arithmetic operation. This
    // pass only substitutes exact parameter values, preserves unresolved terms,
    // and decides whether a Boolean right operand executes. Validation checks the
    // complete typed tree first, including the unexecuted arm, without evaluating
    // its arithmetic. One caller budget charges all traversal and evaluation.
    let private normalizeConstantTermCore
        (budget: ConstantEvaluationBudget)
        (builtins: BuiltinTypes)
        (fileId: SourceFileId option)
        range
        (resolveSelection: TypeId -> AssociatedConstantSelection -> Result<ScalarConstantTerm option, Diagnostic>)
        (substitution: Map<TypeId, ScalarConstantTerm>)
        (term: ScalarConstantTerm)
        =
        let activeSelections =
            System.Collections.Generic.HashSet<AssociatedConstantSelection>()

        let problem id message =
            Error
                { Id = id
                  Category = Semantic
                  Stage = "const-evaluation"
                  FileId = fileId
                  Range = fileId |> Option.map (fun _ -> range)
                  Message = message
                  Related = []
                  Fixes = []
                  Notes = [] }

        let charge depth =
            visitConstantWork budget

            if budget.Remaining < 0 || depth > 128 then
                problem "SEM324" "constant evaluation exceeds its finite work limit"
            else
                Ok()

        let bound valueType value =
            { Type = valueType
              Origin = range
              Kind =
                match value with
                | ScalarInt32 number -> BoundInt32Constant number
                | ScalarFloatBits number -> BoundFloatConstant number
                | ScalarInt64 number -> BoundInt64Constant number
                | ScalarUnsigned number -> BoundUnsignedConstant number
                | ScalarBoolean value -> BoundBooleanConstant value }

        let scalar (value: BoundExpression) =
            let literal =
                match value.Kind with
                | BoundFloatConstant bits -> ScalarFloatBits bits
                | BoundInt32Constant number -> ScalarInt32 number
                | BoundInt64Constant number -> ScalarInt64 number
                | BoundUnsignedConstant number -> ScalarUnsigned number
                | BoundBooleanConstant value -> ScalarBoolean value
                | _ -> invalidOp "scalar recipe evaluation returned a non-scalar value"

            { ValueType = value.Type
              Expression = ScalarValue literal }

        let rec validate depth (current: ScalarConstantTerm) =
            charge depth
            |> Result.bind (fun () ->
                let integer typeId =
                    IntegerConversion.isPrimitiveScalar builtins typeId

                let nested = validate (depth + 1)

                let shape valid =
                    if valid then
                        Ok()
                    else
                        problem "SEM322" "invalid typed scalar constant recipe"

                if not (isScalarConstantType builtins current.ValueType) then
                    shape false
                else
                    match current.Expression with
                    | ScalarValue literal ->
                        evaluateConstantCore budget builtins fileId (bound current.ValueType literal)
                        |> Result.map ignore
                    | ScalarParameter _ -> Ok()
                    | ScalarAssociatedConstant selection ->
                        shape (not (System.String.IsNullOrWhiteSpace selection.Name))
                    | ScalarUnary(operation, operand) ->
                        nested operand
                        |> Result.bind (fun () ->
                            shape (
                                current.ValueType = operand.ValueType
                                && match operation with
                                   | BoundNegate -> integer current.ValueType
                                   | BoundNot -> current.ValueType = builtins.Bool
                                   | BoundBitNot -> integer current.ValueType
                                   | _ -> false
                            ))
                    | ScalarBinary(left, operation, right) ->
                        nested left
                        |> Result.bind (fun () -> nested right)
                        |> Result.bind (fun () ->
                            shape (
                                left.ValueType = right.ValueType
                                && match operation with
                                   | BoundAnd
                                   | BoundOr -> left.ValueType = builtins.Bool && current.ValueType = builtins.Bool
                                   | BoundEqual
                                   | BoundNotEqual -> current.ValueType = builtins.Bool
                                   | BoundLess
                                   | BoundLessEqual
                                   | BoundGreater
                                   | BoundGreaterEqual -> integer left.ValueType && current.ValueType = builtins.Bool
                                   | BoundAdd
                                   | BoundSubtract
                                   | BoundMultiply
                                   | BoundDivide
                                   | BoundRemainder
                                   | BoundBitAnd
                                   | BoundBitOr
                                   | BoundBitXor ->
                                       left.ValueType = right.ValueType
                                       && integer left.ValueType
                                       && current.ValueType = left.ValueType
                                   | BoundShiftLeft
                                   | BoundShiftRight ->
                                       integer left.ValueType
                                       && right.ValueType = builtins.U32
                                       && current.ValueType = left.ValueType
                                   | _ -> false
                            )))
        // An unresolved Boolean left operand makes execution of the right operand
        // conditional. Substitute its parameters without folding arithmetic there;
        // a later exact instantiation decides whether that arithmetic executes.
        let rec substituteOnly depth active (current: ScalarConstantTerm) =
            charge depth
            |> Result.bind (fun () ->
                let nested = substituteOnly (depth + 1) active

                match current.Expression with
                | ScalarValue _
                | ScalarAssociatedConstant _ -> Ok current
                | ScalarParameter parameter ->
                    match Map.tryFind parameter substitution with
                    | None -> Ok current
                    | Some replacement when replacement.ValueType <> current.ValueType ->
                        problem "SEM327" "constant substitution differs from its parameter type"
                    | Some _ when Set.contains parameter active ->
                        problem "SEM325" "cyclic constant parameter substitution"
                    | Some replacement ->
                        validate (depth + 1) replacement
                        |> Result.bind (fun () -> substituteOnly (depth + 1) (Set.add parameter active) replacement)
                | ScalarUnary(operation, operand) ->
                    nested operand
                    |> Result.map (fun value ->
                        { current with
                            Expression = ScalarUnary(operation, value) })
                | ScalarBinary(left, operation, right) ->
                    nested left
                    |> Result.bind (fun left ->
                        nested right
                        |> Result.map (fun right ->
                            { current with
                                Expression = ScalarBinary(left, operation, right) })))

        let rec normalize depth active (current: ScalarConstantTerm) =
            charge depth
            |> Result.bind (fun () ->
                let nested = normalize (depth + 1) active

                match current.Expression with
                | ScalarValue _ -> Ok current
                | ScalarAssociatedConstant selection ->
                    if not (activeSelections.Add selection) then
                        problem "SEM325" "cyclic associated constant selection"
                    else
                        try
                            resolveSelection current.ValueType selection
                            |> Result.bind (function
                                | None -> Ok current
                                | Some replacement when replacement.ValueType <> current.ValueType ->
                                    problem "SEM327" "associated constant selection changes its exact scalar type"
                                | Some replacement ->
                                    validate (depth + 1) replacement
                                    |> Result.bind (fun () -> normalize (depth + 1) active replacement))
                        finally
                            activeSelections.Remove selection |> ignore
                | ScalarParameter parameter ->
                    match Map.tryFind parameter substitution with
                    | None -> Ok current
                    | Some replacement when replacement.ValueType <> current.ValueType ->
                        problem "SEM327" "constant substitution differs from its parameter type"
                    | Some _ when Set.contains parameter active ->
                        problem "SEM325" "cyclic constant parameter substitution"
                    | Some replacement ->
                        validate (depth + 1) replacement
                        |> Result.bind (fun () -> normalize (depth + 1) (Set.add parameter active) replacement)
                | ScalarUnary(operation, operand) ->
                    nested operand
                    |> Result.bind (fun operand ->
                        match operand.Expression with
                        | ScalarValue literal ->
                            evaluateConstantCore
                                budget
                                builtins
                                fileId
                                { Type = current.ValueType
                                  Origin = range
                                  Kind = BoundUnary(operation, bound operand.ValueType literal) }
                            |> Result.map scalar
                        | _ ->
                            Ok
                                { current with
                                    Expression = ScalarUnary(operation, operand) })
                | ScalarBinary(left, operation, right) ->
                    nested left
                    |> Result.bind (fun left ->
                        match operation, left.Expression with
                        | BoundAnd, ScalarValue(ScalarBoolean false) -> Ok left
                        | BoundOr, ScalarValue(ScalarBoolean true) -> Ok left
                        | (BoundAnd | BoundOr),
                          (ScalarParameter _ | ScalarAssociatedConstant _ | ScalarUnary _ | ScalarBinary _) ->
                            substituteOnly (depth + 1) active right
                            |> Result.map (fun right ->
                                { current with
                                    Expression = ScalarBinary(left, operation, right) })
                        | _ ->
                            nested right
                            |> Result.bind (fun right ->
                                match left.Expression, right.Expression with
                                | ScalarValue a, ScalarValue b ->
                                    evaluateConstantCore
                                        budget
                                        builtins
                                        fileId
                                        { Type = current.ValueType
                                          Origin = range
                                          Kind =
                                            BoundBinary(bound left.ValueType a, operation, bound right.ValueType b) }
                                    |> Result.map scalar
                                | _ ->
                                    Ok
                                        { current with
                                            Expression = ScalarBinary(left, operation, right) })))

        validate 0 term |> Result.bind (fun () -> normalize 0 Set.empty term)

    let normalizeConstantTerm budget builtins fileId range substitution term =
        normalizeConstantTermCore budget builtins (Some fileId) range (fun _ _ -> Ok None) substitution term

    // Synthetic expression ranges are evaluator plumbing only. Unlocated semantic
    // demands return no file/range; source adapters attach their actual demand origin.
    let normalizeConstantTermUnlocated budget builtins substitution term =
        normalizeConstantTermCore
            budget
            builtins
            None
            Buk.SourceSyntax.SyntheticOrigin.range
            (fun _ _ -> Ok None)
            substitution
            term

    // The resolver exists only for this invocation. It is called by the same
    // short-circuit traversal that decides which scalar arithmetic executes.
    let normalizeConstantTermWithSelection budget builtins fileId range resolveSelection substitution term =
        normalizeConstantTermCore budget builtins fileId range resolveSelection substitution term

    // The ordinary binder supplies already typed expressions. This adapter keeps
    // parameter identities and the scalar operator tree, without a second binder
    // or runtime-local fiction. Existing concrete evaluateConstant remains usable
    // for its wider skipped-expression behavior. A resolved Boolean left operand
    // skips conversion of the right side too. An unresolved left operand cannot
    // retain arbitrary calls/reads in this scalar-only recipe surface; full function
    // const execution is not supplied by this adapter.
    let constantTermOfExpression (budget: ConstantEvaluationBudget) builtins fileId (expression: BoundExpression) =
        let problem id range message =
            Error
                { Id = id
                  Category = Semantic
                  Stage = "const-evaluation"
                  FileId = Some fileId
                  Range = Some range
                  Message = message
                  Related = []
                  Fixes = []
                  Notes = [] }

        let rec convert depth executes (value: BoundExpression) =
            visitConstantWork budget

            if budget.Remaining < 0 || depth > 128 then
                problem "SEM324" value.Origin "constant evaluation exceeds its finite work limit"
            else
                let term kind =
                    { ValueType = value.Type
                      Expression = kind }

                match value.Kind with
                | BoundInt32Constant number -> Ok(term (ScalarValue(ScalarInt32 number)))
                | BoundFloatConstant number -> Ok(term (ScalarValue(ScalarFloatBits number)))
                | BoundInt64Constant number -> Ok(term (ScalarValue(ScalarInt64 number)))
                | BoundUnsignedConstant number -> Ok(term (ScalarValue(ScalarUnsigned number)))
                | BoundBooleanConstant flag -> Ok(term (ScalarValue(ScalarBoolean flag)))
                | BoundConstantParameter parameter -> Ok(term (ScalarParameter parameter))
                | BoundAssociatedConstant selection -> Ok(term (ScalarAssociatedConstant selection))
                | BoundUnary(operation, operand) ->
                    convert (depth + 1) executes operand
                    |> Result.map (fun operand -> term (ScalarUnary(operation, operand)))
                | BoundBinary(left, operation, right) ->
                    convert (depth + 1) executes left
                    |> Result.bind (fun converted ->
                        if executes && (operation = BoundAnd || operation = BoundOr) then
                            normalizeConstantTerm budget builtins fileId left.Origin Map.empty converted
                        else
                            Ok converted)
                    |> Result.bind (fun left ->
                        match operation, left.Expression with
                        | BoundAnd, ScalarValue(ScalarBoolean false)
                        | BoundOr, ScalarValue(ScalarBoolean true) -> Ok(term left.Expression)
                        | _ ->
                            let rightExecutes =
                                executes
                                && (match operation, left.Expression with
                                    | (BoundAnd | BoundOr), ScalarValue(ScalarBoolean _) -> true
                                    | (BoundAnd | BoundOr), _ -> false
                                    | _ -> true)

                            convert (depth + 1) rightExecutes right
                            |> Result.map (fun right -> term (ScalarBinary(left, operation, right))))
                | _ -> problem "SEM322" value.Origin "operation is outside the admitted scalar constant recipe subset"

        convert 0 true expression
        |> Result.bind (normalizeConstantTerm budget builtins fileId expression.Origin Map.empty)

    // Selection operands use the semantic type substitution map; scalar parameter
    // replacement remains the existing evaluator's separate typed operation.
    let rebaseConstantSelections (budget: ConstantEvaluationBudget) substitution term =
        let rec rebase depth (current: ScalarConstantTerm) =
            visitConstantWork budget

            if budget.Remaining < 0 || depth > 128 then
                Error
                    { Id = "SEM324"
                      Category = Semantic
                      Stage = "const-evaluation"
                      FileId = None
                      Range = None
                      Message = "constant selection substitution exceeds its finite work limit"
                      Related = []
                      Fixes = []
                      Notes = [] }
            else
                let replace id =
                    Map.tryFind id substitution |> Option.defaultValue id

                match current.Expression with
                | ScalarValue _
                | ScalarParameter _ -> Ok current
                | ScalarAssociatedConstant selection ->
                    let selected =
                        { selection with
                            Subject = replace selection.Subject
                            Arguments = selection.Arguments |> List.map replace }

                    Ok
                        { current with
                            Expression = ScalarAssociatedConstant selected }
                | ScalarUnary(operation, nested) ->
                    rebase (depth + 1) nested
                    |> Result.map (fun nested ->
                        { current with
                            Expression = ScalarUnary(operation, nested) })
                | ScalarBinary(left, operation, right) ->
                    rebase (depth + 1) left
                    |> Result.bind (fun left ->
                        rebase (depth + 1) right
                        |> Result.map (fun right ->
                            { current with
                                Expression = ScalarBinary(left, operation, right) }))

        rebase 0 term

    // MIR/HIR substitution has identity maps rather than typed term maps. Resolve
    // their constant references, then delegate all folding and exact width checks
    // to the same unlocated evaluator. No structural or runtime IDs are allocated.
    let substituteConstantTermIds
        (budget: ConstantEvaluationBudget)
        builtins
        (constants: Map<TypeId, ScalarConstantTerm>)
        (substitution: Map<TypeId, TypeId>)
        term
        =
        let mutable bindings = Map.empty
        let discovered = System.Collections.Generic.HashSet<TypeId>()
        let pending = System.Collections.Generic.Stack<ScalarConstantTerm>()
        let mutable failure = None

        let problem id message =
            { Id = id
              Category = Semantic
              Stage = "const-evaluation"
              FileId = None
              Range = None
              Message = message
              Related = []
              Fixes = []
              Notes = [] }

        let rec replacement active valueType parameter =
            visitConstantWork budget

            if budget.Remaining < 0 || Set.count active >= 128 then
                Error(problem "SEM324" "constant substitution exceeds its finite work limit")
            elif Set.contains parameter active then
                Error(problem "SEM325" "cyclic constant identity substitution")
            else
                match Map.tryFind parameter substitution with
                | Some next when next <> parameter ->
                    match Map.tryFind next constants with
                    | Some value when value.ValueType = valueType -> Ok value
                    | Some _ -> Error(problem "SEM327" "constant identity substitution changes its exact scalar type")
                    | None -> replacement (Set.add parameter active) valueType next
                | _ ->
                    Ok
                        { ValueType = valueType
                          Expression = ScalarParameter parameter }

        pending.Push term

        while pending.Count > 0 && failure.IsNone do
            visitConstantWork budget

            if budget.Remaining < 0 then
                failure <- Some(problem "SEM324" "constant substitution exceeds its finite work limit")
            else
                let current = pending.Pop()

                match current.Expression with
                | ScalarValue _
                | ScalarAssociatedConstant _ -> ()
                | ScalarUnary(_, nested) -> pending.Push nested
                | ScalarBinary(left, _, right) ->
                    pending.Push right
                    pending.Push left
                | ScalarParameter parameter ->
                    match replacement Set.empty current.ValueType parameter with
                    | Error problem -> failure <- Some problem
                    | Ok value when value <> current ->
                        rebaseConstantSelections budget substitution value
                        |> function
                            | Error problem -> failure <- Some problem
                            | Ok value ->
                                bindings <- Map.add parameter value bindings
                                // Replacement recipes can introduce caller parameters. Discover
                                // their bindings once; the evaluator owns cycle/type validation.
                                if discovered.Add parameter then
                                    pending.Push value
                    | Ok _ -> ()

        match failure with
        | Some problem -> Error problem
        | None ->
            rebaseConstantSelections budget substitution term
            |> Result.bind (normalizeConstantTermUnlocated budget builtins bindings)

    // Admission checks raw scalar inventories independently of their producer.
    // The shared evaluator proves normalized shape and arithmetic; this walk only
    // checks exact parameter ownership and uniqueness in the semantic ID domain.
    let validateConstantInventoryWithSelections
        validateSelection
        (budget: ConstantEvaluationBudget)
        builtins
        (parameters: Map<TypeId, SemanticGenericKind>)
        (arguments: SemanticConstantArgument list)
        =
        let problem message =
            { Id = "SEM282"
              Category = Semantic
              Stage = "const-evaluation"
              FileId = None
              Range = None
              Message = message
              Related = []
              Fixes = []
              Notes = [] }

        let identities = System.Collections.Generic.HashSet<TypeId>()
        let terms = System.Collections.Generic.HashSet<ScalarConstantTerm>()
        let mutable failure = None

        for argument in arguments do
            if failure.IsNone then
                if
                    not (identities.Add argument.TypeId)
                    || not (terms.Add argument.Term)
                    || parameters.ContainsKey argument.TypeId
                then
                    failure <- Some(problem "constant inventory contains duplicate or conflicting identities")
                else
                    let pending = System.Collections.Generic.Stack<ScalarConstantTerm>()
                    pending.Push argument.Term

                    while pending.Count > 0 && failure.IsNone do
                        visitConstantWork budget

                        if budget.Remaining < 0 then
                            failure <- Some(problem "constant inventory exceeds its finite work limit")
                        else
                            let term = pending.Pop()

                            match term.Expression with
                            | ScalarValue _ -> ()
                            | ScalarParameter parameter when
                                Map.tryFind parameter parameters = Some(ConstKind term.ValueType)
                                ->
                                ()
                            | ScalarParameter _ ->
                                failure <-
                                    Some(problem "constant recipe references an undeclared or wrong-kind parameter")
                            | ScalarAssociatedConstant selection when validateSelection selection term.ValueType -> ()
                            | ScalarAssociatedConstant _ ->
                                failure <- Some(problem "constant recipe references an invalid associated selection")
                            | ScalarUnary(_, nested) -> pending.Push nested
                            | ScalarBinary(left, _, right) ->
                                pending.Push right
                                pending.Push left

                    if failure.IsNone then
                        match normalizeConstantTermUnlocated budget builtins Map.empty argument.Term with
                        | Error problem -> failure <- Some problem
                        | Ok normalized when normalized <> argument.Term ->
                            failure <- Some(problem "constant inventory contains an unnormalized recipe")
                        | Ok _ -> ()

        match failure with
        | Some problem -> Error problem
        | None -> Ok()

    let validateConstantInventory budget builtins parameters arguments =
        validateConstantInventoryWithSelections (fun _ _ -> false) budget builtins parameters arguments
