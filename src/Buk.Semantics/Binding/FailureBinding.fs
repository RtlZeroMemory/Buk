// What this file is:
// FailureBinding owns ordinary failure and Result-transition completion facts.
// What it does:
// Checks Result shape, transfers failure locals, retires consumed Result locals
// and constructs failure/catch/attempt/try expressions from admitted facts.
// Why and how:
// The body driver retains expected scopes, declaration/conversion and ownership
// consistency demands and semantic-ID allocation; BodyState owns catch joins.
// Failure transfer disarms its use;
// Result retirement intentionally preserves the existing distinct transition.
// Helpers never bind syntax, and error exits preserve the original local state.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal FailureBinding =
    open BindingModel

    // Result recognition is nominal and authenticated before its two union cases
    // are inspected. Read existing draft/template facts only; this check never
    // completes a declaration or manufactures a structurally similar Result.
    let isResultApplication
        (applications: System.Collections.Generic.IReadOnlyDictionary<TypeId, TypeApplicationDraft>)
        typeDefinitions
        sourceTemplates
        authenticatedTypes
        typeId
        =
        match applications.TryGetValue typeId with
        | true, application ->
            match application.Template with
            | BuiltinTemplate _ -> false
            | ParameterTemplate _
            | AssociatedTemplate _ -> false
            | DeclaredTemplate applicationTemplate ->
                match TypeDefinitions.tryTemplate typeDefinitions applicationTemplate with
                | true, template when
                    Map.tryFind ResultType authenticatedTypes = Some applicationTemplate
                    && ((DeclarationIndex.templatesById sourceTemplates)[applicationTemplate]).Parameters.Length = 2
                    && template.Kind = UnionType
                    && template.Fields.IsEmpty
                    ->
                    match template.Cases with
                    | [ ok; error ] ->
                        ok.Fields.Length = 1
                        && error.Fields.Length = 1
                        && ok.Fields.Head.Type = ((DeclarationIndex.templatesById sourceTemplates)[applicationTemplate])
                            .Parameters[0]
                            .TypeId
                        && error.Fields.Head.Type = ((DeclarationIndex.templatesById sourceTemplates)[applicationTemplate])
                            .Parameters[1]
                            .TypeId
                    | _ -> false
                | _ -> false
        | _ -> false

    let resultShape isResultApplication (definition: SemanticTypeDefinition) =
        if
            not isResultApplication
            || definition.Kind <> UnionType
            || not definition.Fields.IsEmpty
            || definition.Cases.Length <> 2
        then
            None
        else
            match definition.Cases with
            | [ ok; error ] when ok.Fields.Length = 1 && error.Fields.Length = 1 ->
                Some(ok, ok.Fields.Head, error, error.Fields.Head)
            | _ -> None

    let fail range successType failureLocal (value: BoundExpression) failureType failure =
        { Kind = BoundFail(failureLocal, value, failureType, failure)
          Type = successType
          Origin = range }

    let attempt range resultType operand okCase errorCase resultLocal errorLocal =
        { Kind = BoundAttempt(operand, okCase, errorCase, resultLocal, errorLocal)
          Type = resultType
          Origin = range }

    let tryResult
        range
        operand
        (ok: SemanticCase)
        (okField: SemanticField)
        (error: SemanticCase)
        (errorField: SemanticField)
        resultLocal
        failure
        =
        { Kind =
            BoundTryResult(
                operand,
                ok.CaseId,
                okField.FieldId,
                error.CaseId,
                errorField.FieldId,
                resultLocal,
                errorField.Type,
                failure
            )
          Type = okField.Type
          Origin = range }

    let catchOperand expectedType (operand: BoundExpression) (handler: BoundExpression) =
        match expectedType, operand.Kind with
        | None, BoundFail _ -> { operand with Type = handler.Type }
        | _ -> operand

    let catchType describe tree range (operand: BoundExpression) (handler: BoundExpression) =
        if handler.Type <> operand.Type then
            Error(
                diagnostic
                    "SEM130"
                    tree
                    range
                    $"catch handler has the wrong success type: {TypeDisplay.mismatch describe operand.Type handler.Type}"
            )
        else
            Ok()

    let catchValue range (operand: BoundExpression) errorLocal handler resultLocal =
        { Kind = BoundCatch(operand, errorLocal, handler, resultLocal)
          Type = operand.Type
          Origin = range }

    // A partial catch uses ordinary case extraction and explicit failure for each
    // remaining member. The driver supplies coverage and the normal fail owner
    // checks propagation, authority and cleanup when these arms bind.
    let forwardingMemberArms range (catchToken: Token) takes (cases: SemanticCase list) =
        cases
        |> List.map (fun case ->
            let binding =
                { catchToken with
                    Text = catchToken.Text + "." + case.Name
                    Range = range }

            let caseName =
                { catchToken with
                    Text = case.Name
                    Range = SyntheticOrigin.range }

            { Pattern =
                CasePattern(None, Some caseName, [ BindingPattern(binding, takes case.Fields.Head.Type) ], range)
              Condition = None
              Value = FailExpression(NameExpression binding, range)
              Range = range })

    // The forwarding catch is rewritten to the direct propagation it equals, which the try
    // marker rule (SEM416) spells `try <operand>`: the fix replaces the whole catch with the
    // operand's own source text behind the marker, so applying it alone yields a valid program.
    // Under a `try` that already covers the catch (`marked`), only the catch suffix goes
    // (FR1 S5): a second marker would be redundant (CAN020). Comments in the removed text
    // are kept.
    let forwardingCatchFix
        (tree: SyntaxTree)
        ambientFailureType
        functionName
        marked
        operandSyntax
        range
        errorLocal
        failureType
        (handler: BoundExpression)
        =
        match handler.Kind with
        | BoundMatch({ Kind = BoundLocal subject }, _, [ arm ], _) ->
            match arm.Pattern, arm.Condition, arm.Value.Kind with
            | BoundBinding(binding, _, _),
              None,
              BoundFail(_, { Kind = BoundLocal forwarded }, ambient, BoundPropagate BoundFailureIdentity) when
                subject = errorLocal
                && binding = forwarded
                && ambient = failureType
                && ambientFailureType = Some failureType
                ->
                let operandRange = expressionRange operandSyntax
                let operandEnd = TextRange.finish operandRange

                let within start finish (lexemeRange: TextRange) =
                    lexemeRange.Start >= start && TextRange.finish lexemeRange <= finish

                let operandText =
                    tree.Lexemes
                    |> Array.choose (fun lexeme ->
                        let text, lexemeRange =
                            match lexeme with
                            | Trivia(_, text, lexemeRange) -> text, lexemeRange
                            | Token token -> token.Text, token.Range

                        if within operandRange.Start operandEnd lexemeRange then
                            Some text
                        else
                            None)
                    |> String.concat ""

                // The removed catch suffix keeps its comments; a line comment ends its line.
                let suffixComments =
                    tree.Lexemes
                    |> Array.choose (function
                        | Trivia(LineComment, text, lexemeRange) when
                            within operandEnd (TextRange.finish range) lexemeRange
                            ->
                            Some(" " + text.TrimEnd('\r', '\n') + "\n")
                        | Trivia(BlockComment, text, lexemeRange) when
                            within operandEnd (TextRange.finish range) lexemeRange
                            ->
                            Some(" " + text)
                        | _ -> None)
                    |> String.concat ""

                let start, replacement =
                    if marked then
                        operandEnd, suffixComments
                    else
                        operandRange.Start, "try " + operandText + suffixComments

                Some
                    { Id = "CAN001"
                      Range = TextRange.create start (TextRange.finish range - start)
                      Applicability = MachineApplicable
                      Replacement = replacement
                      Message = "same-domain forwarding catch is identical to direct propagation"
                      Facts = [ "proof", "identity-failure-propagation"; "function", functionName ] }
            | _ -> None
        | _ -> None

    let transferFailure tree range (state: BodyBindingState) localId (value: BoundExpression) =
        let local = state.Locals.Values |> Seq.find (fun local -> local.Id = localId)

        match BodyState.transferAuthority tree state range local with
        | Error problem -> Error problem
        | Ok() when state.DeferredLocals.Contains localId ->
            Error(diagnostic "SEM155" tree range "failure value is required by an active defer")
        | Ok() -> Ok(BodyState.transferStorageLocal state local value.Origin value)

    let retireResult tree (state: BodyBindingState) (parameters: BoundParameter list) (token: Token) =
        match state.Locals.TryGetValue token.Text with
        | true, local when state.DeferredLocals.Contains local.Id ->
            Error(diagnostic "SEM155" tree token.Range $"binding '{token.Text}' is required by an active defer")
        | true, local when
            parameters
            |> List.tryFind (fun parameter -> parameter.LocalId = local.Id)
            |> Option.exists (fun parameter -> parameter.Mode <> Take)
            ->
            Error(diagnostic "SEM207" tree token.Range "consuming Result transition requires Take authority")
        | true, local when local.Available ->
            local.Available <- false
            local.Retirements <- local.Retirements + 1
            Ok()
        | true, _ -> Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
        | _ when BodyState.isPoisoned state token.Text -> Error(BodyState.poisonedUse state tree token.Range token.Text)
        | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")

    // Call failure admission precedes conversion demand. Capture and infallible
    // calls need no conversion or outgoing ownership validation. `fails Never`
    // is uninhabited, so Iterator.Next whose normalized set is Never is an
    // ordinary success edge: Main calling mapped.Next() needs no catch.
    type CallFailurePreparation =
        | CallFailureReady of BoundCallFailure option
        | CallFailureConversion of source: TypeId * target: TypeId

    let inhabitedFailure neverType failureType =
        match failureType, neverType with
        | Some source, Some neverId when source = neverId -> None
        | _ -> failureType

    // The marker check (SEM416, repaired by CAN019's `try`) comes only where a `try` can
    // propagate (FR1 S1). A body without an ambient contract that neither captures nor
    // infers its failures can only handle the call (SEM127). A cleanup or defer action may
    // not fail at all: with a contract its call takes the marked path and the summary's
    // cleanup/defer ceiling reports it; without one the ceiling is reported here (SEM168),
    // so no diagnostic offers a `try` that cannot repair it.
    let prepareCallFailure
        tree
        range
        description
        failureType
        covered
        cleanupCeiling
        captureFailure
        ambientFailure
        neverType
        =
        match inhabitedFailure neverType failureType with
        | None -> Ok(CallFailureReady None)
        // A cleanup or defer action of a body without a contract: the ceiling wins over
        // the handling advice (ERA1 FR2 R2-3), as it does where the call can be converted.
        | Some _ when cleanupCeiling && not captureFailure && Option.isNone ambientFailure ->
            Error(
                diagnostic
                    "SEM168"
                    tree
                    range
                    $"cleanup/defer ceiling disallows the call to failing {description}: a cleanup or defer action may not fail"
            )
        | Some _ when not captureFailure && Option.isNone ambientFailure ->
            Error(diagnostic "SEM127" tree range $"call to failing {description} requires catch or attempt")
        | Some _ when not covered && not cleanupCeiling ->
            Error(diagnostic "SEM416" tree range $"call to failing {description} requires try, catch or attempt")
        | Some _ when captureFailure -> Ok(CallFailureReady(Some BoundCapture))
        | Some source ->
            match ambientFailure with
            | None -> Error(diagnostic "SEM127" tree range $"call to failing {description} requires catch or attempt")
            | Some ambient -> Ok(CallFailureConversion(source, ambient))
