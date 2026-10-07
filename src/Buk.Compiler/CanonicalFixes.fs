// What this file is:
// Canonical source repair construction and application.
// What it does:
// Builds proven repair candidates and applies exact byte/range/fingerprint checked edits.
// Why and how:
// Candidate construction and application share the source snapshot contract without involving host setup or build orchestration.
namespace Buk.Compiler


open System.Text
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

module internal CanonicalFixes =
    open SemanticServices

    let expressionRange =
        function
        | IntegerExpression token
        | CharacterExpression token
        | StringExpression token
        | BooleanExpression(token, _)
        | NameExpression token -> token.Range
        | CaseExpression(_, range)
        | PassingExpression(_, _, range)
        | WithUpdateExpression(_, _, _, range)
        | FailExpression(_, range)
        | CatchExpression(_, _, range)
        | AttemptExpression(_, range)
        | TryExpression(_, range)
        | AwaitExpression(_, range)
        | UnsafeExpression(_, _, range)
        | PanicExpression range
        | TrapExpression range
        | LabeledExpression(_, _, range)
        | UnaryExpression(_, _, range)
        | BinaryExpression(_, _, _, range)
        | RangeExpression(_, _, _, range)
        | GroupedExpression(_, range)
        | BracketExpression(_, _, range)
        | CallExpression(_, _, range)
        | MemberExpression(_, _, range)
        | TupleExpression(_, range)
        | ProductExpression(_, _, range)
        | FixedArrayExpression(_, range)
        | FixedArrayRepeatExpression(_, _, range)
        | MatchExpression(_, _, range)
        | IsExpression(_, _, _, range)
        | ClosureExpression(_, _, _, range)
        | InvalidExpression range -> range

    // A rejected call supplies the semantic proof; parsed ancestry chooses the
    // insertion site. In particular, a call under await is marked before await.
    let rejectedSourceFixes fingerprint sources (tree: SyntaxTree) (diagnostics: Diagnostic list) =
        let rejected =
            diagnostics
            |> List.choose (fun problem ->
                if problem.Id <> "SEM410" then
                    None
                else
                    problem.Range
                    |> Option.map (fun range ->
                        let start =
                            problem.FileId
                            |> Option.bind (fun fileId -> PackageSources.tryMemberByFileId fileId sources)
                            |> Option.map (fun member' -> member'.Base + range.Start)
                            |> Option.defaultValue range.Start

                        TextRange.create start range.Length))
            |> Set.ofList

        let fixes = ResizeArray<CanonicalFixCandidate>()

        let rec expression awaiting value =
            let range = expressionRange value

            if rejected.Contains range then
                fixes.Add
                    { Id = "CAN019"
                      Range = TextRange.create (awaiting |> Option.defaultValue range.Start) 0
                      Replacement = "try "
                      Message = "mark the selected native failure propagation with try"
                      Facts = [ "proof", "SEM410-selected-inhabited-failure-contract" ] }

            let nested = expression awaiting

            let arms values =
                values
                |> List.iter (fun arm ->
                    arm.Condition |> Option.iter nested
                    nested arm.Value)

            match value with
            | AwaitExpression(operand, range) -> expression (Some range.Start) operand
            | PassingExpression(_, operand, _)
            | FailExpression(operand, _)
            | AttemptExpression(operand, _)
            | TryExpression(operand, _)
            | UnsafeExpression(_, operand, _)
            | LabeledExpression(_, operand, _)
            | UnaryExpression(_, operand, _)
            | GroupedExpression(operand, _)
            | MemberExpression(operand, _, _)
            | BracketExpression(operand, _, _)
            | IsExpression(operand, _, _, _) -> nested operand
            | BinaryExpression(left, _, right, _)
            | RangeExpression(left, right, _, _)
            | FixedArrayRepeatExpression(left, right, _) ->
                nested left
                nested right
            | CallExpression(target, values, _) ->
                nested target
                values |> List.iter nested
            | TupleExpression(values, _)
            | FixedArrayExpression(values, _) -> values |> List.iter nested
            | ProductExpression(target, fields, _)
            | WithUpdateExpression(_, target, fields, _) ->
                nested target
                fields |> List.iter (snd >> nested)
            | CatchExpression(operand, values, _)
            | MatchExpression(operand, values, _) ->
                nested operand
                arms values
            | ClosureExpression(_, _, body, _) ->
                match body with
                | ClosureExpressionBody value -> expression None value
                | ClosureBlockBody values -> values |> List.iter statement
            | _ -> ()

        and statement value =
            let visit = expression None
            let body = List.iter statement

            match value with
            | ConstantStatement value -> visit value.Value
            | BindingStatement(_, _, _, value, _)
            | TupleBindingStatement(_, _, value, _)
            | AssignmentStatement(_, _, value, _)
            | ExpressionStatement(value, _)
            | UseStatement(_, value, _) -> visit value
            | FieldAssignmentStatement(target, _, value, _) ->
                visit target
                visit value
            | ReturnStatement(value, _) -> value |> Option.iter visit
            | IfStatement(condition, yes, no, _, _) ->
                visit condition
                body yes
                body no
            | WhileStatement(condition, values, _)
            | ForStatement(_, condition, values, _)
            | AwaitForStatement(_, condition, values, _)
            | ScratchStatement(condition, _, values, _) ->
                visit condition
                body values
            | LoopStatement(values, _)
            | DeferStatement(values, _)
            | UnsafeStatement(_, values, _)
            | BlockStatement(values, _) -> body values
            | _ -> ()

        tree.Functions
        @ (tree.Types |> List.collect _.Methods)
        @ (tree.Interfaces |> List.collect _.Methods)
        @ (tree.Conformances |> List.collect _.Methods)
        |> List.collect _.Body
        |> List.iter statement

        // A failure-set member without a direct From into a local deriving union carries
        // the exact insertion its binder proved (a related span); CAN022 applies it.
        for problem in diagnostics do
            for related in problem.Related do
                let prefix = "add the derived From case `"

                if
                    related.Label.StartsWith(prefix, System.StringComparison.Ordinal)
                    && related.Label.EndsWith("` here", System.StringComparison.Ordinal)
                    && related.Span.Length = 0
                then
                    let case' =
                        related.Label.Substring(prefix.Length, related.Label.Length - prefix.Length - "` here".Length)

                    let start =
                        problem.FileId
                        |> Option.bind (fun fileId -> PackageSources.tryMemberByFileId fileId sources)
                        |> Option.map (fun member' -> member'.Base + related.Span.Start)
                        |> Option.defaultValue related.Span.Start

                    fixes.Add
                        { Id = "CAN022"
                          Range = TextRange.create start 0
                          Replacement = ", " + case'
                          Message = "add a derived From case for the missing failure-set member"
                          Facts = [ "proof", "missing-failure-set-member-conversion"; "case", case' ] }

        (Binding.derivationFixCandidates tree @ List.ofSeq fixes)
        |> List.distinct
        |> List.map (semanticFix fingerprint)

    let sourceCanonicalFixes fingerprint (source: string) (tree: SyntaxTree) (program: ExecutableProgram) =
        let patternRange =
            function
            | WildcardPattern range
            | CasePattern(_, _, _, range)
            | TuplePattern(_, range)
            | ProductPattern(_, _, _, range)
            | TypeAscribedPattern(_, _, _, range)
            | ScalarRangePattern(_, _, _, range) -> range
            | ScalarPattern literal -> literal.Range
            | BindingPattern(token, _)
            | BooleanPattern(token, _) -> token.Range

        let mutable booleanMatches = Set.empty<TextRange>

        let rec collectBound statement =
            match statement with
            | BoundExpressionStatement({ Kind = BoundMatch(_, _, arms, _)
                                         Type = typeId },
                                       range) when
                typeId = (SemanticContext.builtins program.Module.Context).Unit
                && arms.Length = 2
                && arms |> List.forall (fun arm -> arm.Condition.IsNone && arm.Value.Type = typeId)
                && (arms |> List.map _.Pattern |> Set.ofList) = set
                    [ BoundBooleanPattern true; BoundBooleanPattern false ]
                ->
                booleanMatches <- Set.add range booleanMatches
            | BoundIf(_, yes, no, _) ->
                List.iter collectBound yes
                List.iter collectBound no
            | BoundWhile(_, body, _)
            | BoundLoop(body, _)
            | BoundAwaitFor(body, _)
            | BoundBlock(body, _) -> List.iter collectBound body
            | _ -> ()

        program.Module.Functions
        |> List.collect (_.Body.Statements)
        |> List.iter collectBound

        let slice (range: TextRange) =
            source.Substring(range.Start, range.Length)

        let fixes = ResizeArray<SemanticFixV1>()

        let relationNames =
            set
                [ "borrows"
                  "backed_by"
                  "invalidated_by"
                  "retained_until"
                  "generation_bound"
                  "no_suspend_while_live"
                  "crossing_requirement" ]

        let relationsByOrigin =
            let functions =
                program.Module.Functions
                |> List.map (fun value -> value.Origin, value.Relations)

            let interfaces =
                tree.Interfaces
                |> List.collect (fun syntax ->
                    match
                        syntax.Name
                        |> Option.bind (fun name ->
                            // Two modules may declare the same interface name: pair by module too.
                            let declaring = PackageModules.nameAt tree syntax.Range

                            program.Module.Interfaces
                            |> List.tryFind (fun interface' ->
                                interface'.Name = name.Text
                                && Map.tryFind interface'.InterfaceId program.Module.Modules.Interfaces = Some
                                    declaring))
                    with
                    | Some interface' ->
                        syntax.Methods
                        |> List.choose (fun methodSyntax ->
                            methodSyntax.Name
                            |> Option.bind (fun name ->
                                interface'.Methods
                                |> List.tryFind (_.Name >> (=) name.Text)
                                |> Option.map (fun method' -> methodSyntax.Range, method'.Relations)))
                    | None -> [])

            functions @ interfaces |> Map.ofList

        let presentation (syntax: FunctionSyntax) descriptor =
            let place (value: BoundaryPlace) =
                let root =
                    match value.Root with
                    | ReceiverRoot -> "self"
                    | EnvironmentRoot -> "self"
                    | ResultRoot -> "result"
                    | ParameterRoot index ->
                        syntax.Parameters
                        |> List.tryItem index
                        |> Option.bind _.Name
                        |> Option.map _.Text
                        |> Option.defaultValue $"parameter{index}"

                root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

            RelationDescriptor.presentation place descriptor
            |> Option.map (fun presentation -> $"relation {presentation}")

        let collectBoundaryPresentation (syntax: FunctionSyntax) =
            if syntax.DeclarationOnly && not syntax.Effects.IsEmpty then
                let exactItems =
                    syntax.Effects
                    |> List.filter (fun item ->
                        item.Tokens
                        |> List.tryHead
                        |> Option.exists (fun token -> relationNames.Contains token.Text))

                match exactItems, Map.tryFind syntax.Range relationsByOrigin with
                | _ :: _, Some relations ->
                    presentation syntax relations
                    |> Option.iter (fun normal ->
                        let retained =
                            syntax.Effects
                            |> List.except exactItems
                            |> List.map (fun item -> slice item.Range)

                        let replacement = String.concat ", " (retained @ [ normal ])
                        let first, last = syntax.Effects.Head, syntax.Effects |> List.last

                        fixes.Add(
                            { Id = "CAN007"
                              Applicability = "machine-applicable"
                              File = None
                              SourceFingerprint = fingerprint
                              Range =
                                semanticRange (
                                    TextRange.create
                                        first.Range.Start
                                        (TextRange.finish last.Range - first.Range.Start)
                                )
                              Replacement = replacement
                              Message = "exact boundary atoms have one canonical finite presentation"
                              Facts = [ "proof", "normalized-relation-equality" ] }
                        ))
                | _ -> ()

        let rec collectSyntax statement =
            match statement with
            | IfStatement(IsExpression(NameExpression subject, negated, _, _), _, _, _, range) as ladder when
                not negated
                ->
                let rec flatten expected cases statement =
                    match statement with
                    | IfStatement(IsExpression(NameExpression current, negated, (CasePattern _ as pattern), _),
                                  [ ReturnStatement(Some value, _) ],
                                  [ nested ],
                                  _,
                                  _) when not negated && current.Text = expected ->
                        flatten expected ((pattern, value) :: cases) nested
                    | ReturnStatement(Some fallback, _) -> Some(List.rev cases, fallback)
                    | _ -> None

                match flatten subject.Text [] ladder with
                | Some(cases, fallback) when cases.Length >= 2 ->
                    let arms =
                        cases
                        |> List.map (fun (pattern, value) ->
                            $"{slice (patternRange pattern)} => {slice (expressionRange value)}")
                        |> fun values -> values @ [ $"_ => {slice (expressionRange fallback)}" ]
                        |> String.concat ", "

                    fixes.Add(
                        { Id = "CAN009"
                          Applicability = "machine-applicable"
                          File = None
                          SourceFingerprint = fingerprint
                          Range = semanticRange range
                          Replacement = $"return match {subject.Text} {{ {arms}, }};"
                          Message = "repeated closed-subject is ladder is one exhaustive match"
                          Facts = [ "proof", "same-local-case-return-ladder" ] }
                    )
                | _ -> ()

                match ladder with
                | IfStatement(_, yes, no, _, _) ->
                    List.iter collectSyntax yes
                    List.iter collectSyntax no
                | _ -> ()
            | ExpressionStatement(MatchExpression(subject, arms, _), range) when booleanMatches.Contains range ->
                let trueArm =
                    arms
                    |> List.find (fun arm ->
                        match arm.Pattern with
                        | BooleanPattern(_, true) -> true
                        | _ -> false)

                let falseArm =
                    arms
                    |> List.find (fun arm ->
                        match arm.Pattern with
                        | BooleanPattern(_, false) -> true
                        | _ -> false)

                fixes.Add(
                    { Id = "CAN003"
                      Applicability = "machine-applicable"
                      File = None
                      SourceFingerprint = fingerprint
                      Range = semanticRange range
                      Replacement =
                        $"if {slice (expressionRange subject)} {{ {slice (expressionRange trueArm.Value)}; }} else {{ {slice (expressionRange falseArm.Value)}; }}"
                      Message = "Boolean-complete Unit match is identical to if/else control"
                      Facts = [ "proof", "closed-bool-unit-match" ] }
                )
            | IfStatement(_, yes, no, _, _) ->
                List.iter collectSyntax yes
                List.iter collectSyntax no
            | WhileStatement(_, body, _)
            | ForStatement(_, _, body, _)
            | LoopStatement(body, _)
            | DeferStatement(body, _)
            | BlockStatement(body, _) -> List.iter collectSyntax body
            | _ -> ()

        let rec containsLocal local (expression: BoundExpression) =
            let any values =
                values |> List.exists (containsLocal local)

            match expression.Kind with
            | BoundLocal value -> value = local
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _, _)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _) -> containsLocal local value
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values, _)
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> any values
            | BoundListReserve(owner, capacity, _)
            | BoundBinary(owner, _, capacity) -> any [ owner; capacity ]
            | BoundListAdd(_, owner, value, _, _, _, _)
            | BoundSmallListSet(owner, _, value, _, _, _, _) -> any [ owner; value ]
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> containsLocal local)
            | BoundFixedArrayRepeat(value, _) -> containsLocal local value
            | BoundMatch(subject, _, arms, _) ->
                containsLocal local subject
                || (arms
                    |> List.exists (fun arm ->
                        arm.Condition |> Option.exists (containsLocal local)
                        || containsLocal local arm.Value))
            | BoundCatch(value, _, handler, _) -> containsLocal local value || containsLocal local handler
            | _ -> false

        let rec assigns local statement =
            match statement with
            | BoundAssignment(target, _, _) -> target = local
            | BoundIf(_, yes, no, _) -> List.exists (assigns local) yes || List.exists (assigns local) no
            | BoundWhile(_, body, _)
            | BoundLoop(body, _)
            | BoundBlock(body, _) -> List.exists (assigns local) body
            | _ -> false

        let collectMutableMerge (syntax: FunctionSyntax) (bound: BoundFunction) =
            let rec scan syntaxStatements boundStatements =
                match syntaxStatements, boundStatements with
                | BindingStatement(Mutable, Some name, _, _, bindingRange) :: IfStatement(condition,
                                                                                          [ AssignmentStatement(trueName,
                                                                                                                SimpleAssign,
                                                                                                                trueValue,
                                                                                                                _) ],
                                                                                          [ AssignmentStatement(falseName,
                                                                                                                SimpleAssign,
                                                                                                                falseValue,
                                                                                                                _) ],
                                                                                          _,
                                                                                          ifRange) :: syntaxRest,
                  BoundLocalDeclaration(local, true, boundInitial, _) :: BoundIf(boundCondition,
                                                                                 [ BoundAssignment(trueLocal,
                                                                                                   boundTrue,
                                                                                                   _) ],
                                                                                 [ BoundAssignment(falseLocal,
                                                                                                   boundFalse,
                                                                                                   _) ],
                                                                                 _) :: boundRest when
                    name.Text = trueName.Text
                    && name.Text = falseName.Text
                    && local = trueLocal
                    && local = falseLocal
                    && (match boundInitial.Kind with
                        | BoundInt32Constant _
                        | BoundInt64Constant _
                        | BoundUnsignedConstant _
                        | BoundStringConstant _
                        | BoundBooleanConstant _
                        | BoundUnitConstant -> true
                        | _ -> false)
                    && not (containsLocal local boundCondition)
                    && not (containsLocal local boundTrue)
                    && not (containsLocal local boundFalse)
                    && not (boundRest |> List.exists (assigns local))
                    ->
                    fixes.Add(
                        { Id = "CAN005"
                          Applicability = "machine-applicable"
                          File = None
                          SourceFingerprint = fingerprint
                          Range =
                            semanticRange (
                                TextRange.create bindingRange.Start (TextRange.finish ifRange - bindingRange.Start)
                            )
                          Replacement =
                            $"let {name.Text} = match {slice (expressionRange condition)} {{ true => {slice (expressionRange trueValue)}, false => {slice (expressionRange falseValue)}, }};"
                          Message = "single-merge mutable local is an immutable match result"
                          Facts = [ "proof", "single-assignment-closed-bool-merge" ] }
                    )

                    scan syntaxRest boundRest
                | ConstantStatement _ :: syntaxRest, _ -> scan syntaxRest boundStatements
                | _ :: syntaxRest, _ :: boundRest -> scan syntaxRest boundRest
                | _ -> ()

            scan syntax.Body bound.Body.Statements

        let functions =
            tree.Functions
            @ (tree.Types |> List.collect _.Methods)
            @ (tree.Interfaces |> List.collect _.Methods)
            @ (tree.Conformances |> List.collect _.Methods)

        functions |> List.iter collectBoundaryPresentation

        functions
        |> List.iter (fun syntax ->
            program.Module.Functions
            |> List.tryFind (_.Origin >> (=) syntax.Range)
            |> Option.iter (collectMutableMerge syntax))

        functions |> List.collect _.Body |> List.iter collectSyntax
        fixes |> Seq.toList

    // A relation fix is machine-applicable only when removing the source relation leaves the
    // complete verified program unchanged, signatures and relation contracts included. The
    // candidate pads the removed text with spaces, so every source range is unchanged and
    // the structural fingerprint compares exactly the semantic content. The textual HIR dump
    // is a display that omits contract detail, so it cannot prove equivalence. HIR holds
    // only the relations a source states and MIR produces the rest (decision BA6), so the
    // program compared is the verified HIR with its admitted contracts written in.
    let private admittedProgram (session: CompilerSession) =
        session.Hir()
        |> Result.bind (fun verified ->
            session.MirGeneric()
            |> Result.map (fun generic ->
                let contracts = Buk.Mir.Pipeline.contracts generic
                let hir = Hir.value verified

                let admitted (body: HirBody) =
                    { body with
                        Relations =
                            Map.tryFind body.FunctionId contracts.Functions
                            |> Option.map _.Relations
                            |> Option.defaultValue body.Relations }

                Hir.fingerprint
                    { hir with
                        Bodies = hir.Bodies |> List.map admitted
                        FunctionTemplates =
                            hir.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Body = admitted template.Body })
                        Conformances =
                            hir.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    AssociatedRelations =
                                        Map.tryFind conformance.ConformanceId contracts.Conformances
                                        |> Option.defaultValue conformance.AssociatedRelations }) }))

    // Candidate sources replace the one member of a single-module package; source-edit
    // fixes are not offered for multi-module packages.
    let private candidateSnapshot (snapshot: Buk.Project.WorkspaceSnapshot) candidateSource =
        PackageSources.replace (PackageSources.primary snapshot.Sources).RelativePath candidateSource snapshot.Sources
        |> Result.toOption
        |> Option.map (fun sources ->
            { snapshot with
                Sources = sources
                Identity = Text.hash candidateSource })

    let authenticatedIteratorRelationFixes (session: CompilerSession) fingerprint (tree: SyntaxTree) =
        if PackageSources.isComposite session.Snapshot.Sources then
            Ok []
        else
            admittedProgram session
            |> Result.map (fun original ->
                let source = Text.content (PackageSources.text session.Snapshot.Sources)

                tree.Conformances
                |> List.filter (fun conformance ->
                    conformance.Interface.Name |> Option.exists (_.Text >> (=) "Iterator"))
                |> List.collect _.AssociatedRelations
                |> List.filter (fun relation -> relation.Name |> Option.exists (_.Text >> (=) "ItemRelation"))
                |> List.choose (fun relation ->
                    let padded =
                        source
                            .Remove(relation.Range.Start, relation.Range.Length)
                            .Insert(relation.Range.Start, System.String(' ', relation.Range.Length))

                    match Text.admit tree.FileId (Encoding.UTF8.GetBytes padded) with
                    | Error _ -> None
                    | Ok candidateSource ->
                        let candidate =
                            session.Candidate(
                                (candidateSnapshot session.Snapshot candidateSource).Value,
                                QueryExecutor()
                            )

                        match admittedProgram candidate with
                        | Ok value when value = original ->
                            Some
                                { Id = "CAN008"
                                  Applicability = "machine-applicable"
                                  File = None
                                  SourceFingerprint = fingerprint
                                  Range = semanticRange relation.Range
                                  Replacement = ""
                                  Message = "Iterator ItemRelation is uniquely inferred from authenticated Next truth"
                                  Facts =
                                    [ "proof", "source-equivalent-verified-hir"; "associated-item", "ItemRelation" ] }
                        | _ -> None))

    let authenticatedBodyRelationFixes (session: CompilerSession) fingerprint (tree: SyntaxTree) =
        if PackageSources.isComposite session.Snapshot.Sources then
            Ok []
        else
            admittedProgram session
            |> Result.map (fun original ->
                let source = Text.content (PackageSources.text session.Snapshot.Sources)

                let relationNames =
                    set
                        [ "borrows"
                          "backed_by"
                          "invalidated_by"
                          "retained_until"
                          "generation_bound"
                          "no_suspend_while_live"
                          "crossing_requirement" ]

                let functions =
                    tree.Functions
                    @ (tree.Types |> List.collect _.Methods)
                    @ (tree.Conformances |> List.collect _.Methods)

                functions
                |> List.choose (fun function' ->
                    let exactItems =
                        function'.Effects
                        |> List.filter (fun item ->
                            item.Tokens
                            |> List.tryHead
                            |> Option.exists (fun token -> relationNames.Contains token.Text))

                    if function'.DeclarationOnly || exactItems.IsEmpty then
                        None
                    else
                        let retained = function'.Effects |> List.except exactItems
                        let first, last = function'.Effects.Head, function'.Effects |> List.last

                        let range =
                            TextRange.create first.Range.Start (TextRange.finish last.Range - first.Range.Start)

                        let replacement =
                            retained
                            |> List.map (fun item -> source.Substring(item.Range.Start, item.Range.Length))
                            |> String.concat ", "

                        let padded = replacement.PadRight(range.Length)

                        let candidateText =
                            source.Remove(range.Start, range.Length).Insert(range.Start, padded)

                        match Text.admit tree.FileId (Encoding.UTF8.GetBytes candidateText) with
                        | Error _ -> None
                        | Ok candidateSource ->
                            match
                                session.Candidate(
                                    (candidateSnapshot session.Snapshot candidateSource).Value,
                                    QueryExecutor()
                                )
                                |> admittedProgram
                            with
                            | Ok value when value = original ->
                                Some
                                    { Id = "CAN006"
                                      Applicability = "machine-applicable"
                                      File = None
                                      SourceFingerprint = fingerprint
                                      Range = semanticRange range
                                      Replacement = replacement
                                      Message = "body relation source is identical to authenticated inferred truth"
                                      Facts = [ "proof", "source-equivalent-verified-hir" ] }
                            | _ -> None))

    let allocatorMigrationFixes fingerprint (tree: SyntaxTree) =
        let functions =
            tree.Functions
            @ (tree.Types |> List.collect _.Methods)
            @ (tree.Interfaces |> List.collect _.Methods)
            @ (tree.Conformances |> List.collect _.Methods)

        functions
        |> List.collect _.Parameters
        |> List.choose (fun parameter ->
            if
                parameter.Role = UsingCapability
                && parameter.Type.Name
                   |> Option.exists (_.Text >> (=) (BuiltinTypeIdentity.name BuiltinTypeIdentity.Allocator))
            then
                Some
                    { Id = "CAN010"
                      Applicability = "machine-applicable"
                      File = None
                      SourceFingerprint = fingerprint
                      Range =
                        { Start = parameter.Range.Start
                          Length = parameter.Type.Range.Start - parameter.Range.Start }
                      Replacement =
                        match parameter.Name with
                        | Some name -> "in " + name.Text + ": "
                        | None -> "in: "
                      Message = "allocator storage uses the dedicated StorageDestination role"
                      Facts = [ "proof", "allocator-role-migration" ] }
            else
                None)

    let applySemanticFixes (source: byte array) (fixes: SemanticFixV1 list) =
        match Text.admit (SourceFileId.create 1) source with
        | Error problem -> Error $"SVC002 source is not valid UTF-8: {problem}"
        | Ok admitted ->
            let fingerprint = ContentHash.value (Text.hash admitted)

            if fixes |> List.exists (fun fix -> fix.SourceFingerprint <> fingerprint) then
                Error "SVC003 source fingerprint does not match the fix snapshot"
            else
                let text = Text.content admitted

                let valid (fix: SemanticFixV1) =
                    fix.Range.Start >= 0
                    && fix.Range.Start <= text.Length
                    && fix.Range.Length >= 0
                    && fix.Range.Length <= text.Length - fix.Range.Start
                    && not (isNull fix.Replacement)

                let ordered = fixes |> List.sortByDescending _.Range.Start

                let invalid =
                    ordered
                    |> List.pairwise
                    |> List.exists (fun (right, left) ->
                        int64 left.Range.Start + int64 left.Range.Length > int64 right.Range.Start
                        || left.Range.Start = right.Range.Start)

                if not (fixes |> List.forall valid) then
                    Error "SVC004 fix range or replacement is invalid for the authenticated source"
                elif invalid then
                    Error "SVC005 semantic fixes overlap"
                else
                    ordered
                    |> List.fold
                        (fun (value: string) (fix: SemanticFixV1) ->
                            value.Remove(fix.Range.Start, fix.Range.Length).Insert(fix.Range.Start, fix.Replacement))
                        text
                    |> Encoding.UTF8.GetBytes
                    |> Ok

    let applySemanticFix source fix = applySemanticFixes source [ fix ]
