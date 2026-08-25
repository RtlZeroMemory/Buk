namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

type MirPhase =
    | SemanticGeneric
    | Instantiated
    | Specialized
    | Primitive
    | CodegenReady

type SemanticGenericState = class end
type InstantiatedState = class end
type SpecializedState = class end
type PrimitiveState = class end
type CodegenReadyState = class end
type BlockId = private BlockId of int

[<RequireQualifiedAccess>]
module BlockId =
    let create value = BlockId value
    let value (BlockId value) = value

type MirUnaryOperator = MirNegate

type MirBinaryOperator =
    | MirAdd
    | MirSubtract
    | MirMultiply
    | MirDivide
    | MirRemainder
    | MirEqual
    | MirNotEqual
    | MirLess
    | MirLessEqual
    | MirGreater
    | MirGreaterEqual
    | MirAnd

type MirValueKind =
    | MirInt32Constant of int32
    | MirBooleanConstant of bool
    | MirLoadLocal of LocalId
    | MirCall of FunctionId * MirValue list
    | MirUnary of MirUnaryOperator * MirValue
    | MirBinary of MirValue * MirBinaryOperator * MirValue
    | MirProduct of TypeId * (FieldId * MirValue) list
    | MirField of MirValue * FieldId
    | MirSumCase of TypeId * CaseId * MirValue list
    | MirCaseTest of MirValue * CaseId
    | MirCasePayload of MirValue * CaseId * FieldId

and MirValue = { Kind: MirValueKind; Type: TypeId }

type MirInstruction =
    | MirDeclareLocal of LocalId * TypeId
    | MirStoreLocal of LocalId * MirValue
    | MirEvaluate of MirValue

type MirTerminator =
    | MirReturn of MirValue
    | MirGoto of BlockId
    | MirBranch of MirValue * BlockId * BlockId
    | MirUnreachable

type MirBlock =
    { Id: BlockId
      Instructions: MirInstruction list
      Terminator: MirTerminator option }

type MirParameter = { LocalId: LocalId; Type: TypeId }

type MirFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Parameters: MirParameter list
      ResultType: TypeId
      Blocks: MirBlock list }

type MirFieldDefinition = { FieldId: FieldId; Type: TypeId }

type MirTypeKind =
    | MirStruct
    | MirViewStruct
    | MirEnum
    | MirFlagsEnum
    | MirUnion

type MirCaseDefinition =
    { CaseId: CaseId
      Fields: MirFieldDefinition list }

type MirTypeDefinition =
    { TypeId: TypeId
      Kind: MirTypeKind
      Fields: MirFieldDefinition list
      Cases: MirCaseDefinition list }

type UncheckedMir =
    { Phase: MirPhase
      ModuleName: string
      MainFunctionId: FunctionId
      Types: MirTypeDefinition list
      Functions: MirFunction list }

type MirBody<'phase> = private MirBody of BuiltinTypes * UncheckedMir
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

type private BlockDraft =
    { Id: BlockId
      Instructions: ResizeArray<MirInstruction>
      mutable Terminator: MirTerminator option }

[<RequireQualifiedAccess>]
module Pipeline =
    let private verifyValue
        (builtins: BuiltinTypes)
        (validTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fields: Map<FieldId, TypeId * TypeId>)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        (signatures: Map<FunctionId, TypeId list * TypeId>)
        (locals: Map<LocalId, TypeId>)
        (assigned: Set<LocalId>)
        (caseFacts: Set<MirValue * CaseId>)
        (value: MirValue)
        =
        let rec verify (value: MirValue) =
            if not (validTypes.Contains value.Type) then
                Error "MIR001 invalid value type"
            else
                match value.Kind with
                | MirInt32Constant _ when value.Type = builtins.I32 -> Ok()
                | MirBooleanConstant _ when value.Type = builtins.Bool -> Ok()
                | MirLoadLocal local when Map.tryFind local locals = Some value.Type && assigned.Contains local -> Ok()
                | MirCall(target, arguments) ->
                    match Map.tryFind target signatures with
                    | Some(parameterTypes, resultType) when
                        resultType = value.Type && parameterTypes.Length = arguments.Length
                        ->
                        let typesMatch =
                            List.zip parameterTypes arguments
                            |> List.forall (fun (expected, argument) -> expected = argument.Type)

                        if not typesMatch then
                            Error "MIR002 call argument type mismatch"
                        else
                            arguments
                            |> List.map verify
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())
                    | _ -> Error "MIR003 invalid call target or signature"
                | MirUnary(MirNegate, operand) when value.Type = builtins.I32 && operand.Type = builtins.I32 ->
                    verify operand
                | MirBinary(left, operation, right) when left.Type = right.Type ->
                    let arithmetic =
                        match operation with
                        | MirAdd
                        | MirSubtract
                        | MirMultiply
                        | MirDivide
                        | MirRemainder -> true
                        | _ -> false

                    let logical = operation = MirAnd
                    let comparison = not arithmetic && not logical

                    if arithmetic && (left.Type <> builtins.I32 || value.Type <> builtins.I32) then
                        Error "MIR004 invalid arithmetic"
                    elif logical && (left.Type <> builtins.Bool || value.Type <> builtins.Bool) then
                        Error "MIR024 invalid logical operation"
                    elif
                        comparison
                        && (value.Type <> builtins.Bool
                            || (left.Type <> builtins.I32 && left.Type <> builtins.Bool))
                    then
                        Error "MIR005 invalid comparison"
                    else
                        verify left |> Result.bind (fun () -> verify right)
                | MirProduct(typeId, values) when typeId = value.Type ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition when
                        (definition.Kind = MirStruct || definition.Kind = MirViewStruct)
                        && definition.Fields.Length = values.Length
                        ->
                        List.zip definition.Fields values
                        |> List.map (fun (field, (fieldId, fieldValue)) ->
                            if field.FieldId <> fieldId || field.Type <> fieldValue.Type then
                                Error "MIR016 invalid product field"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR017 invalid product type"
                | MirField(receiver, field) ->
                    match Map.tryFind receiver.Type typeDefinitions with
                    | Some definition when definition.Kind = MirStruct || definition.Kind = MirViewStruct ->
                        match definition.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field) with
                        | Some definition when definition.Type = value.Type -> verify receiver
                        | _ -> Error "MIR018 invalid field projection"
                    | _ -> Error "MIR018 invalid field projection"
                | MirSumCase(typeId, caseId, payload) when typeId = value.Type ->
                    match Map.tryFind caseId cases with
                    | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                        List.zip case.Fields payload
                        |> List.map (fun (field, fieldValue) ->
                            if field.Type <> fieldValue.Type then
                                Error "MIR020 invalid case payload"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR021 invalid sum construction"
                | MirCaseTest(receiver, caseId) when value.Type = builtins.Bool ->
                    match Map.tryFind caseId cases with
                    | Some(owner, _) when owner = receiver.Type -> verify receiver
                    | _ -> Error "MIR023 invalid case test"
                | MirCasePayload(receiver, caseId, fieldId) ->
                    match Map.tryFind caseId cases, Map.tryFind fieldId fields with
                    | Some(owner, case), Some(fieldOwner, fieldType) when
                        owner = receiver.Type
                        && fieldOwner = owner
                        && fieldType = value.Type
                        && (case.Fields |> List.exists (fun field -> field.FieldId = fieldId))
                        ->
                        if caseFacts.Contains(receiver, caseId) then
                            verify receiver
                        else
                            Error "MIR026 case payload lacks dominating tag proof"
                    | _ -> Error "MIR022 invalid case payload projection"
                | _ -> Error "MIR006 malformed value"

        verify value

    let verifyUnchecked (expectedPhase: MirPhase) (builtins: BuiltinTypes) (body: UncheckedMir) =
        if body.Phase <> expectedPhase then
            Error $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ModuleName = "" || body.Functions.IsEmpty then
            Error "MIR008 module has no functions"
        else
            let validTypes =
                body.Types
                |> List.map _.TypeId
                |> Set.ofList
                |> Set.add builtins.I32
                |> Set.add builtins.Bool

            let typeDefinitions =
                body.Types
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let fields =
                body.Types
                |> List.collect (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
                |> Map.ofList

            let cases =
                body.Types
                |> List.collect (fun definition ->
                    definition.Cases
                    |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
                |> Map.ofList

            let signatures =
                body.Functions
                |> List.map (fun function' ->
                    function'.FunctionId, (function'.Parameters |> List.map _.Type, function'.ResultType))
                |> Map.ofList

            let bodyIds = body.Functions |> List.map _.BodyId |> Set.ofList

            let localIds =
                body.Functions
                |> List.collect (fun function' ->
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect (fun block ->
                           block.Instructions
                           |> List.choose (function
                               | MirDeclareLocal(local, _) -> Some local
                               | _ -> None))))

            let rec hasValueCycle visiting typeId =
                if Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId typeDefinitions with
                    | None -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

            if
                typeDefinitions.Count <> body.Types.Length
                || (body.Types
                    |> List.exists (fun definition ->
                        definition.TypeId = builtins.I32 || definition.TypeId = builtins.Bool))
                || cases.Count
                   <> (body.Types |> List.sumBy (fun definition -> definition.Cases.Length))
                || fields.Count
                   <> (body.Types
                       |> List.sumBy (fun definition ->
                           definition.Fields.Length
                           + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
                || (body.Types
                    |> List.exists (fun definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> not (validTypes.Contains field.Type))))
                || (body.Types
                    |> List.exists (fun definition ->
                        match definition.Kind with
                        | MirStruct
                        | MirViewStruct -> not definition.Cases.IsEmpty
                        | MirEnum ->
                            not definition.Fields.IsEmpty
                            || definition.Cases.IsEmpty
                            || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                        | MirFlagsEnum -> true
                        | MirUnion -> not definition.Fields.IsEmpty || definition.Cases.IsEmpty))
                || (body.Types
                    |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
            then
                Error "MIR019 invalid type definitions"
            elif
                signatures.Count <> body.Functions.Length
                || bodyIds.Count <> body.Functions.Length
                || (localIds |> Set.ofList |> Set.count) <> localIds.Length
                || not (signatures.ContainsKey body.MainFunctionId)
                || Map.tryFind body.MainFunctionId signatures <> Some([], builtins.I32)
            then
                Error "MIR009 invalid function identity"
            else
                let verifyFunction (function': MirFunction) =
                    let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

                    if
                        parameterLocals.Count <> function'.Parameters.Length
                        || (function'.Parameters
                            |> List.exists (fun parameter -> not (validTypes.Contains parameter.Type)))
                    then
                        Error "MIR025 invalid parameters"
                    elif not (validTypes.Contains function'.ResultType) then
                        Error "MIR010 invalid result type"
                    elif function'.Blocks.IsEmpty then
                        Error "MIR011 function has no basic block"
                    else
                        let ids =
                            function'.Blocks |> List.map (fun block -> BlockId.value block.Id) |> Set.ofList

                        let declarations =
                            function'.Blocks
                            |> List.collect (fun block ->
                                block.Instructions
                                |> List.choose (function
                                    | MirDeclareLocal(local, type') -> Some(local, type')
                                    | _ -> None))

                        let localEntries =
                            (function'.Parameters
                             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                            @ declarations

                        let locals = localEntries |> Map.ofList

                        if
                            ids.Count <> function'.Blocks.Length
                            || locals.Count <> localEntries.Length
                            || (declarations |> List.exists (fun (_, type') -> not (validTypes.Contains type')))
                        then
                            Error "MIR012 duplicate block identity"
                        else
                            let mutable problem: string option = None

                            let blocks =
                                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                            let incoming = Dictionary<BlockId, Set<LocalId> * Set<MirValue * CaseId>>()
                            let queue = Queue<BlockId>()
                            let reached = HashSet<BlockId>()

                            let merge target (assigned, facts) =
                                match incoming.TryGetValue target with
                                | true, (knownAssigned, knownFacts) ->
                                    let next = Set.intersect knownAssigned assigned, Set.intersect knownFacts facts

                                    if next <> (knownAssigned, knownFacts) then
                                        incoming[target] <- next
                                        queue.Enqueue target
                                | _ ->
                                    incoming.Add(target, (assigned, facts))
                                    queue.Enqueue target

                            let verify assigned facts value =
                                verifyValue
                                    builtins
                                    validTypes
                                    typeDefinitions
                                    fields
                                    cases
                                    signatures
                                    locals
                                    assigned
                                    facts
                                    value

                            let rec usesLocal local (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal candidate -> candidate = local
                                | MirCall(_, arguments)
                                | MirSumCase(_, _, arguments) -> arguments |> List.exists (usesLocal local)
                                | MirUnary(_, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> usesLocal local operand
                                | MirBinary(left, _, right) -> usesLocal local left || usesLocal local right
                                | MirProduct(_, values) -> values |> List.exists (snd >> usesLocal local)
                                | _ -> false

                            let simulate propagate (block: MirBlock) initialAssigned initialFacts =
                                let mutable assigned = initialAssigned
                                let mutable facts = initialFacts

                                for instruction in block.Instructions do
                                    if problem.IsNone then
                                        match instruction with
                                        | MirDeclareLocal _ -> ()
                                        | MirStoreLocal(local, value) when Map.tryFind local locals = Some value.Type ->
                                            match verify assigned facts value with
                                            | Error value -> problem <- Some value
                                            | Ok() ->
                                                assigned <- Set.add local assigned

                                                facts <-
                                                    facts
                                                    |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                        | MirEvaluate value ->
                                            match verify assigned facts value with
                                            | Ok() -> ()
                                            | Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR013 invalid local instruction"

                                if problem.IsNone then
                                    match block.Terminator with
                                    | Some(MirReturn value) when value.Type = function'.ResultType ->
                                        match verify assigned facts value with
                                        | Ok() -> ()
                                        | Error value -> problem <- Some value
                                    | Some(MirGoto target) when ids.Contains(BlockId.value target) ->
                                        if propagate then
                                            merge target (assigned, facts)
                                    | Some(MirBranch(condition, whenTrue, whenFalse)) when
                                        condition.Type = builtins.Bool
                                        && ids.Contains(BlockId.value whenTrue)
                                        && ids.Contains(BlockId.value whenFalse)
                                        ->
                                        match verify assigned facts condition with
                                        | Error value -> problem <- Some value
                                        | Ok() when propagate ->
                                            match condition.Kind with
                                            | MirCaseTest(receiver, caseId) ->
                                                merge whenTrue (assigned, Set.add (receiver, caseId) facts)
                                                merge whenFalse (assigned, Set.remove (receiver, caseId) facts)
                                            | _ ->
                                                merge whenTrue (assigned, facts)
                                                merge whenFalse (assigned, facts)
                                        | Ok() -> ()
                                    | Some MirUnreachable -> ()
                                    | None -> problem <- Some "MIR014 block has no terminator"
                                    | _ -> problem <- Some "MIR015 invalid terminator"

                            let parameterAssignments = parameterLocals
                            incoming.Add(function'.Blocks.Head.Id, (parameterAssignments, Set.empty))
                            queue.Enqueue function'.Blocks.Head.Id

                            while queue.Count > 0 && problem.IsNone do
                                let blockId = queue.Dequeue()
                                reached.Add blockId |> ignore
                                let assigned, facts = incoming[blockId]
                                simulate true blocks[blockId] assigned facts

                            if problem.IsNone then
                                let allAssigned = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                for block in function'.Blocks do
                                    if problem.IsNone && not (reached.Contains block.Id) then
                                        simulate false block allAssigned Set.empty

                            match problem with
                            | Some value -> Error value
                            | None -> Ok()

                body.Functions
                |> List.map verifyFunction
                |> List.tryFind Result.isError
                |> Option.defaultValue (Ok())
                |> Result.map (fun () -> body)

    let private lowerFunction
        (builtins: BuiltinTypes)
        (fieldDefinitions: Map<FieldId, HirFieldDefinition>)
        (cases: Map<CaseId, HirCaseDefinition>)
        (body: HirBody)
        =
        let drafts = ResizeArray<BlockDraft>()

        let createBlock () =
            let block =
                { Id = BlockId.create drafts.Count
                  Instructions = ResizeArray()
                  Terminator = None }

            drafts.Add block
            block

        let boolValue value =
            { Kind = MirBooleanConstant value
              Type = builtins.Bool }

        let rec patternCondition subject pattern =
            match pattern with
            | HirWildcard
            | HirBinding _ -> boolValue true
            | HirInt32Pattern value ->
                { Kind =
                    MirBinary(
                        subject,
                        MirEqual,
                        { Kind = MirInt32Constant value
                          Type = builtins.I32 }
                    )
                  Type = builtins.Bool }
            | HirInt32RangePattern(lower, upper, inclusive) ->
                let constant value =
                    { Kind = MirInt32Constant value
                      Type = builtins.I32 }

                { Kind =
                    MirBinary(
                        { Kind = MirBinary(subject, MirGreaterEqual, constant lower)
                          Type = builtins.Bool },
                        MirAnd,
                        { Kind = MirBinary(subject, (if inclusive then MirLessEqual else MirLess), constant upper)
                          Type = builtins.Bool }
                    )
                  Type = builtins.Bool }
            | HirBooleanPattern value ->
                { Kind = MirBinary(subject, MirEqual, boolValue value)
                  Type = builtins.Bool }
            | HirCasePattern(_, caseId, _) ->
                { Kind = MirCaseTest(subject, caseId)
                  Type = builtins.Bool }
            | HirProductPattern _ -> boolValue true

        let rec bindPattern (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            match pattern with
            | HirWildcard
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ -> ()
            | HirBinding local ->
                block.Instructions.Add(MirDeclareLocal(local, subject.Type))
                block.Instructions.Add(MirStoreLocal(local, subject))
            | HirCasePattern(_, caseId, payload) ->
                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.iter (fun (field, pattern) ->
                    bindPattern
                        block
                        { Kind = MirCasePayload(subject, caseId, field.FieldId)
                          Type = field.Type }
                        pattern)
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.iter (fun (fieldId, pattern) ->
                    bindPattern
                        block
                        { Kind = MirField(subject, fieldId)
                          Type = fieldDefinitions[fieldId].Type }
                        pattern)

        let rec branchPattern (block: BlockDraft) subject pattern success failure =
            match pattern with
            | HirWildcard
            | HirBinding _ -> block.Terminator <- Some(MirGoto success)
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ ->
                block.Terminator <- Some(MirBranch(patternCondition subject pattern, success, failure))
            | HirCasePattern(_, caseId, payload) ->
                let payloadBlock = createBlock ()

                block.Terminator <-
                    Some(
                        MirBranch(
                            { Kind = MirCaseTest(subject, caseId)
                              Type = builtins.Bool },
                            payloadBlock.Id,
                            failure
                        )
                    )

                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.map (fun (field, pattern) ->
                    { Kind = MirCasePayload(subject, caseId, field.FieldId)
                      Type = field.Type },
                    pattern)
                |> branchPatterns payloadBlock success failure
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.map (fun (fieldId, pattern) ->
                    { Kind = MirField(subject, fieldId)
                      Type = fieldDefinitions[fieldId].Type },
                    pattern)
                |> branchPatterns block success failure

        and branchPatterns (block: BlockDraft) success failure patterns =
            match patterns with
            | [] -> block.Terminator <- Some(MirGoto success)
            | [ subject, pattern ] -> branchPattern block subject pattern success failure
            | (subject, pattern) :: rest ->
                let next = createBlock ()
                branchPattern block subject pattern next.Id failure
                branchPatterns next success failure rest

        let rec lowerExpressions block expressions =
            match expressions with
            | [] -> block, []
            | expression :: rest ->
                let block, value = lowerExpression block expression
                let block, values = lowerExpressions block rest
                block, value :: values

        and lowerExpression (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let result kind =
                block, { Kind = kind; Type = expression.Type }

            match expression.Kind with
            | HirInt32Constant value -> result (MirInt32Constant value)
            | HirBooleanConstant value -> result (MirBooleanConstant value)
            | HirLocal local -> result (MirLoadLocal local)
            | HirCall(target, arguments) ->
                let block, arguments = lowerExpressions block arguments

                block,
                { Kind = MirCall(target, arguments)
                  Type = expression.Type }
            | HirUnary(HirNegate, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirNegate, operand)
                  Type = expression.Type }
            | HirBinary(left, operation, right) ->
                let block, left = lowerExpression block left
                let block, right = lowerExpression block right

                let operation =
                    match operation with
                    | HirAdd -> MirAdd
                    | HirSubtract -> MirSubtract
                    | HirMultiply -> MirMultiply
                    | HirDivide -> MirDivide
                    | HirRemainder -> MirRemainder
                    | HirEqual -> MirEqual
                    | HirNotEqual -> MirNotEqual
                    | HirLess -> MirLess
                    | HirLessEqual -> MirLessEqual
                    | HirGreater -> MirGreater
                    | HirGreaterEqual -> MirGreaterEqual

                block,
                { Kind = MirBinary(left, operation, right)
                  Type = expression.Type }
            | HirProduct(typeId, fields) ->
                let block, values = lowerExpressions block (fields |> List.map snd)

                block,
                { Kind = MirProduct(typeId, List.zip (fields |> List.map fst) values)
                  Type = expression.Type }
            | HirField(receiver, field) ->
                let block, receiver = lowerExpression block receiver

                block,
                { Kind = MirField(receiver, field)
                  Type = expression.Type }
            | HirSumCase(typeId, caseId, payload) ->
                let block, payload = lowerExpressions block payload

                block,
                { Kind = MirSumCase(typeId, caseId, payload)
                  Type = expression.Type }
            | HirIs(subject, subjectLocal, pattern, resultLocal) ->
                let block, subject = lowerExpression block subject
                block.Instructions.Add(MirDeclareLocal(subjectLocal, subject.Type))
                block.Instructions.Add(MirStoreLocal(subjectLocal, subject))
                block.Instructions.Add(MirDeclareLocal(resultLocal, builtins.Bool))
                let whenTrue, whenFalse, joinBlock = createBlock (), createBlock (), createBlock ()

                branchPattern
                    block
                    { Kind = MirLoadLocal subjectLocal
                      Type = subject.Type }
                    pattern
                    whenTrue.Id
                    whenFalse.Id

                whenTrue.Instructions.Add(MirStoreLocal(resultLocal, boolValue true))
                whenTrue.Terminator <- Some(MirGoto joinBlock.Id)
                whenFalse.Instructions.Add(MirStoreLocal(resultLocal, boolValue false))
                whenFalse.Terminator <- Some(MirGoto joinBlock.Id)

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = builtins.Bool }
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                let block, subject = lowerExpression block subject
                block.Instructions.Add(MirDeclareLocal(subjectLocal, subject.Type))
                block.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                let subject =
                    { Kind = MirLoadLocal subjectLocal
                      Type = subject.Type }

                block.Instructions.Add(MirDeclareLocal(resultLocal, expression.Type))
                let joinBlock = createBlock ()
                let mutable testBlock = block

                for arm in arms do
                    let armBlock = createBlock ()
                    let nextTest = createBlock ()

                    branchPattern testBlock subject arm.Pattern armBlock.Id nextTest.Id

                    bindPattern armBlock subject arm.Pattern

                    let valueStart =
                        match arm.Condition with
                        | None -> armBlock
                        | Some conditionExpression ->
                            let valueBlock = createBlock ()

                            match conditionExpression.Kind with
                            | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                                let conditionEnd, subject = lowerExpression armBlock subjectExpression
                                conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, subject.Type))
                                conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                                let subject =
                                    { Kind = MirLoadLocal subjectLocal
                                      Type = subject.Type }

                                branchPattern conditionEnd subject pattern valueBlock.Id nextTest.Id
                                bindPattern valueBlock subject pattern
                            | _ ->
                                let conditionEnd, condition = lowerExpression armBlock conditionExpression
                                conditionEnd.Terminator <- Some(MirBranch(condition, valueBlock.Id, nextTest.Id))

                            valueBlock

                    let valueEnd, value = lowerExpression valueStart arm.Value
                    valueEnd.Instructions.Add(MirStoreLocal(resultLocal, value))
                    valueEnd.Terminator <- Some(MirGoto joinBlock.Id)
                    testBlock <- nextTest

                testBlock.Terminator <- Some MirUnreachable

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }

        let rec lowerStatements (current: BlockDraft option) breakTarget continueTarget statements =
            match current, statements with
            | current, [] -> current
            | None, _ -> None
            | Some block, statement :: rest ->
                let next =
                    match statement with
                    | HirLocalDeclaration(local, _, value, _) ->
                        let block, value = lowerExpression block value
                        block.Instructions.Add(MirDeclareLocal(local, value.Type))
                        block.Instructions.Add(MirStoreLocal(local, value))
                        Some block
                    | HirAssignment(local, value, _) ->
                        let block, value = lowerExpression block value
                        block.Instructions.Add(MirStoreLocal(local, value))
                        Some block
                    | HirExpressionStatement(value, _) ->
                        let block, value = lowerExpression block value
                        block.Instructions.Add(MirEvaluate value)
                        Some block
                    | HirReturn(value, _) ->
                        let block, value = lowerExpression block value
                        block.Terminator <- Some(MirReturn value)
                        None
                    | HirIf(condition, whenTrue, whenFalse, _) ->
                        let conditionExpression = condition

                        let trueBlock, falseBlock, joinBlock =
                            createBlock (), createBlock (), createBlock ()

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression block subjectExpression
                            conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, subject.Type))
                            conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                            let subject =
                                { Kind = MirLoadLocal subjectLocal
                                  Type = subject.Type }

                            branchPattern conditionEnd subject pattern trueBlock.Id falseBlock.Id
                            bindPattern trueBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression block conditionExpression
                            conditionEnd.Terminator <- Some(MirBranch(condition, trueBlock.Id, falseBlock.Id))

                        let trueEnd = lowerStatements (Some trueBlock) breakTarget continueTarget whenTrue

                        let falseEnd =
                            lowerStatements (Some falseBlock) breakTarget continueTarget whenFalse

                        for ending in [ trueEnd; falseEnd ] do
                            match ending with
                            | Some value -> value.Terminator <- Some(MirGoto joinBlock.Id)
                            | None -> ()

                        if trueEnd.IsNone && falseEnd.IsNone then
                            joinBlock.Terminator <- Some MirUnreachable
                            None
                        else
                            Some joinBlock
                    | HirWhile(condition, body, _) ->
                        let conditionExpression = condition

                        let conditionBlock, bodyBlock, exitBlock =
                            createBlock (), createBlock (), createBlock ()

                        block.Terminator <- Some(MirGoto conditionBlock.Id)

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression conditionBlock subjectExpression
                            conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, subject.Type))
                            conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                            let subject =
                                { Kind = MirLoadLocal subjectLocal
                                  Type = subject.Type }

                            branchPattern conditionEnd subject pattern bodyBlock.Id exitBlock.Id
                            bindPattern bodyBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression conditionBlock conditionExpression
                            conditionEnd.Terminator <- Some(MirBranch(condition, bodyBlock.Id, exitBlock.Id))

                        match lowerStatements (Some bodyBlock) (Some exitBlock.Id) (Some conditionBlock.Id) body with
                        | Some ending -> ending.Terminator <- Some(MirGoto conditionBlock.Id)
                        | None -> ()

                        Some exitBlock
                    | HirLoop(body, _) ->
                        let bodyBlock, exitBlock = createBlock (), createBlock ()
                        block.Terminator <- Some(MirGoto bodyBlock.Id)

                        match lowerStatements (Some bodyBlock) (Some exitBlock.Id) (Some bodyBlock.Id) body with
                        | Some ending -> ending.Terminator <- Some(MirGoto bodyBlock.Id)
                        | None -> ()

                        Some exitBlock
                    | HirBreak _ ->
                        match breakTarget with
                        | Some target ->
                            block.Terminator <- Some(MirGoto target)
                            None
                        | None -> None
                    | HirContinue _ ->
                        match continueTarget with
                        | Some target ->
                            block.Terminator <- Some(MirGoto target)
                            None
                        | None -> None
                    | HirBlock(statements, _) -> lowerStatements (Some block) breakTarget continueTarget statements

                lowerStatements next breakTarget continueTarget rest

        let entry = createBlock ()
        lowerStatements (Some entry) None None body.Statements |> ignore

        { FunctionId = body.FunctionId
          BodyId = body.BodyId
          Parameters =
            body.Parameters
            |> List.map (fun parameter ->
                { LocalId = parameter.LocalId
                  Type = parameter.Type })
          ResultType = body.ResultType
          Blocks =
            drafts
            |> Seq.map (fun (block: BlockDraft) ->
                ({ Id = block.Id
                   Instructions = block.Instructions |> Seq.toList
                   Terminator = block.Terminator }
                : MirBlock))
            |> Seq.toList }

    let lower builtins (verifiedHir: VerifiedHir) =
        let hir = Hir.value verifiedHir

        let cases =
            hir.Types
            |> List.collect _.Cases
            |> List.map (fun case -> case.CaseId, case)
            |> Map.ofList

        let fieldDefinitions =
            hir.Types
            |> List.collect _.Fields
            |> List.map (fun field -> field.FieldId, field)
            |> Map.ofList

        let lowerField (field: HirFieldDefinition) : MirFieldDefinition =
            { FieldId = field.FieldId
              Type = field.Type }

        MirBody(
            builtins,
            { Phase = SemanticGeneric
              ModuleName = hir.ModuleName
              MainFunctionId = hir.MainFunctionId
              Types =
                hir.Types
                |> List.map (fun definition ->
                    { TypeId = definition.TypeId
                      Kind =
                        match definition.Kind with
                        | HirStruct -> MirStruct
                        | HirViewStruct -> MirViewStruct
                        | HirEnum -> MirEnum
                        | HirFlagsEnum -> MirFlagsEnum
                        | HirUnion -> MirUnion
                      Fields = definition.Fields |> List.map lowerField
                      Cases =
                        definition.Cases
                        |> List.map (fun case ->
                            { CaseId = case.CaseId
                              Fields = case.Fields |> List.map lowerField }) })
              Functions = hir.Bodies |> List.map (lowerFunction builtins fieldDefinitions cases) }
        )

    let private transition expected next (MirBody(builtins, body)) =
        verifyUnchecked expected builtins body
        |> Result.bind (fun _ ->
            let nextBody = { body with Phase = next } in

            verifyUnchecked next builtins nextBody
            |> Result.map (fun verified -> MirBody(builtins, verified)))

    let instantiate body : Result<MirBody<InstantiatedState>, string> =
        transition SemanticGeneric Instantiated body

    let specialize body : Result<MirBody<SpecializedState>, string> =
        transition Instantiated Specialized body

    let primitive body : Result<MirBody<PrimitiveState>, string> = transition Specialized Primitive body

    let codegenReady body =
        transition Primitive CodegenReady body
        |> Result.map (fun verified -> VerifiedCodegenReady verified)

    let value (VerifiedCodegenReady(MirBody(_, body))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _))) = builtins

    let fingerprint (MirBody(_, body)) =
        ContentHash.ofString (sprintf "%A" body)

    let dump (VerifiedCodegenReady(MirBody(_, body))) =
        let value (value: MirValue) = sprintf "%A" value.Kind

        let terminator =
            function
            | Some(MirReturn result) -> $"return {value result}"
            | Some(MirGoto target) -> $"goto bb{BlockId.value target}"
            | Some(MirBranch(condition, yes, no)) ->
                $"branch {value condition} bb{BlockId.value yes} bb{BlockId.value no}"
            | Some MirUnreachable -> "unreachable"
            | None -> "invalid"

        let functions =
            body.Functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block -> $"bb{BlockId.value block.Id}: {terminator block.Terminator}")
                    |> String.concat "\n" in

                $"func#{FunctionId.value function'.FunctionId}\n{blocks}\n")
            |> String.concat ""

        $"mir CodegenReady {body.ModuleName}\n{functions}"

    let tryAdmitUnchecked builtins body =
        verifyUnchecked CodegenReady builtins body |> Result.map ignore
