// What this file is:
// Ordinary typed startup-reporting body construction.
// What it does:
// Selects authenticated nominal DisplayFormat and ErrorOutput declarations, and
// synthesizes private Bound functions using the ordinary call and cleanup forms.
// Why and how:
// The owned failure is armed before user formatting. A caught writer failure ends
// the attempt without recursion; the existing body/exit owners discharge both paths.
namespace Buk.Semantics

open System.Text
open Buk.Base
open Buk.SourceSyntax

module internal EntryFailureBinding =
    let prepare
        (state: DeclarationCompletion.State)
        bindInitializer
        authenticatedTypes
        authenticatedProtocols
        completedCleanups
        (header: FunctionHeader)
        (main: BoundFunction)
        =
        let origin = main.Origin
        let builtins = state.Builtins
        let errorType = main.FailureType.Value

        let errorIsCopy =
            DeclarationCompletion.isStructurallyCopy state bindInitializer [] errorType

        let local () =
            let id, next = SemanticContext.addLocal state.Context
            state.Context <- next
            id

        let token text =
            { Kind = Identifier
              Text = text
              Range = origin }

        let value typeId kind =
            { Type = typeId
              Kind = kind
              Origin = origin }

        let unitValue = value builtins.Unit BoundUnitConstant

        let pass index mode (operand: BoundExpression) =
            value operand.Type (BoundPass(index, mode, false, None, operand))

        let function' name (parameters: BoundParameter list) failure statements =
            let functionId, next = SemanticContext.addFunction state.Context
            state.Context <- next
            let bodyId, next = SemanticContext.addBody state.Context
            state.Context <- next

            let syntax =
                { header.Syntax with
                    Attributes = []
                    Visibility = None
                    Name = Some(token name)
                    GenericParameters = []
                    Receiver = None
                    Parameters = []
                    ReturnType = None
                    FailureType = None
                    Execution = None
                    Effects = []
                    Constraints = []
                    Body = [] }

            let contract =
                { header with
                    Syntax = syntax
                    FunctionId = functionId
                    BodyId = bodyId
                    Name = name
                    Exported = false
                    CExported = false
                    OwnerTypeId = None
                    ConformanceId = None
                    IsCleanup = false
                    HasReceiver = false
                    GenericParameters = []
                    GenerativeParameter = None
                    Constraints = []
                    ParameterNames = parameters |> List.map _.Name
                    ParameterRoles = parameters |> List.map _.Role
                    ParameterModes = parameters |> List.map _.Mode
                    ParameterTypes = parameters |> List.map _.Type
                    ResultType = builtins.Unit
                    FailureType = failure
                    Pure = false
                    NoAlloc = false
                    NonBlocking = false
                    NoPanic = false
                    NoTrap = false
                    DeclaredEffects =
                        { Domains = Set.empty
                          DomainsSpecified = false
                          Blocking = None }
                    Relations = RelationDescriptor.independent
                    AccessSummary = AccessSummary.independent }

            let bound =
                { main with
                    FunctionId = functionId
                    BodyId = bodyId
                    Name = name
                    Exported = false
                    CExported = false
                    UnsafeCallerObligation = false
                    ConcurrencyPrimitive = None
                    RuntimeLinkRole = None
                    CompilerPrimitive = None
                    OwnerTypeId = None
                    ConformanceId = None
                    IsCleanup = false
                    HasReceiver = false
                    Pure = false
                    NoAlloc = false
                    NonBlocking = false
                    Parameters = parameters
                    TakeFailureDispositions = []
                    ResultType = builtins.Unit
                    FailureType = failure
                    Relations = RelationDescriptor.independent
                    AccessSummary = AccessSummary.independent
                    Body =
                        { ResultType = builtins.Unit
                          FailureType = failure
                          Parameters = parameters
                          Statements = statements }
                    Origin = origin }

            contract, bound

        let parameter mode =
            { LocalId = local ()
              Name = "failure"
              Role = Ordinary
              Mode = mode
              Type = errorType
              Origin = origin }

        let cleanup =
            DeclarationCompletion.resolveCleanup state bindInitializer header completedCleanups (Some origin) errorType

        let selected =
            Map.tryFind DisplayFormatProtocol authenticatedProtocols
            |> Option.exists (fun protocol ->
                DeclarationCompletion.hasNominalConformance state bindInitializer [] errorType protocol [])

        cleanup
        |> Result.bind (fun cleanup ->
            let plan reporter missing formatted =
                { TypeName = DeclarationCompletion.typeDisplay state errorType
                  Cleanup = cleanup |> Option.map _.FunctionId
                  Reporter = reporter
                  MissingFormattingSink = missing
                  Formatted = formatted }

            if not selected then
                let owned = parameter Take
                let held = local ()

                let transferred =
                    if errorIsCopy then
                        value errorType (BoundLocal owned.LocalId)
                    else
                        value errorType (BoundTransfer(true, None, value errorType (BoundLocal owned.LocalId)))

                let registration =
                    match cleanup with
                    | Some cleanup ->
                        let cleanupId, next = SemanticContext.addCleanup state.Context
                        state.Context <- next
                        BoundUse(cleanupId, held, StaticCleanupTarget cleanup.FunctionId, transferred, origin)
                    | None -> BoundLocalDeclaration(held, false, transferred, origin)

                let disposer =
                    function'
                        EntryFailureReport.dischargeReporterName
                        [ owned ]
                        None
                        [ registration; BoundReturn(local (), unitValue, origin) ]

                Ok([ disposer ], plan (Some (fst disposer).FunctionId) false false)
            else
                match Map.tryFind ErrorOutputType authenticatedTypes with
                | None -> Ok([], plan None true false)
                | Some writerType ->
                    DeclarationCompletion.resolveInterfaceMethod
                        state
                        bindInitializer
                        authenticatedProtocols
                        header
                        Map.empty
                        Map.empty
                        (Some DisplayFormatProtocol)
                        errorType
                        (token "Display")
                        (MemberBinding.SolvedMethodArguments [ writerType ])
                    |> Result.bind
                        (fun (interfaceId, arguments, displayId, _, _, _, modes, types, resultType, failureType) ->
                            DeclarationCompletion.resolveMember
                                state
                                bindInitializer
                                []
                                true
                                writerType
                                (token "Write")
                            |> Result.bind (fun write ->
                                let normalize = DeclarationCompletion.substituteType state Map.empty Set.empty

                                match
                                    write,
                                    failureType |> Option.map normalize,
                                    DeclarationCompletion.findDefinition state bindInitializer writerType
                                with
                                | Some write, Some sinkError, Ok(Some definition) when
                                    modes = [ Look; Change ]
                                    && List.map normalize types = [ errorType; writerType ]
                                    && resultType = builtins.Unit
                                    && (write.FailureType |> Option.map normalize) = Some sinkError
                                    && write.ResultType = builtins.Unit
                                    ->
                                    match
                                        definition.Cases
                                        |> List.tryFind (fun case -> case.Name = "Standard" && case.Fields.IsEmpty)
                                    with
                                    | None ->
                                        Error(
                                            BindingModel.diagnostic
                                                "SEM005"
                                                state.Tree
                                                origin
                                                "canonical ErrorOutput has no Standard case"
                                        )
                                    | Some standard ->
                                        let observed = parameter Look
                                        let writer = local ()
                                        let writerValue = value writerType (BoundLocal writer)

                                        let text (string: string) =
                                            value
                                                builtins.StringView
                                                (BoundStringConstant(
                                                    Encoding.UTF8.GetBytes string |> ImmutableBytes.ofArray
                                                ))

                                        let writeText string =
                                            MemberBinding.call
                                                origin
                                                write
                                                (Some sinkError)
                                                (Some(BoundPropagate BoundFailureIdentity))
                                                [ pass 0 Look writerValue; pass 1 Look (text string) ]

                                        let display =
                                            MemberBinding.interfaceCall
                                                origin
                                                errorType
                                                interfaceId
                                                arguments
                                                displayId
                                                builtins.Unit
                                                (Some sinkError)
                                                (Some(BoundPropagate BoundFailureIdentity))
                                                [ pass 0 Look (value errorType (BoundLocal observed.LocalId))
                                                  pass 1 Change writerValue ]

                                        let returnUnit () =
                                            BoundReturn(local (), unitValue, origin)

                                        let reportLook =
                                            function'
                                                "$MainReportLook"
                                                [ observed ]
                                                (Some sinkError)
                                                [ BoundLocalDeclaration(
                                                      writer,
                                                      true,
                                                      value
                                                          writerType
                                                          (BoundSumCase(writerType, standard.CaseId, [])),
                                                      origin
                                                  )
                                                  BoundExpressionStatement(writeText "error: ", origin)
                                                  BoundExpressionStatement(display, origin)
                                                  BoundExpressionStatement(writeText "\n", origin)
                                                  returnUnit () ]

                                        let owned = parameter Take
                                        let held = local ()

                                        let transferred =
                                            if errorIsCopy then
                                                value errorType (BoundLocal owned.LocalId)
                                            else
                                                value
                                                    errorType
                                                    (BoundTransfer(
                                                        true,
                                                        None,
                                                        value errorType (BoundLocal owned.LocalId)
                                                    ))

                                        let registration =
                                            match cleanup with
                                            | Some cleanup ->
                                                let cleanupId, next = SemanticContext.addCleanup state.Context
                                                state.Context <- next

                                                BoundUse(
                                                    cleanupId,
                                                    held,
                                                    StaticCleanupTarget cleanup.FunctionId,
                                                    transferred,
                                                    origin
                                                )
                                            | None -> BoundLocalDeclaration(held, false, transferred, origin)

                                        let call =
                                            MemberBinding.call
                                                origin
                                                (fst reportLook)
                                                (Some sinkError)
                                                (Some BoundCapture)
                                                [ pass 0 Look (value errorType (BoundLocal held)) ]

                                        let caught =
                                            value builtins.Unit (BoundCatch(call, local (), unitValue, local ()))

                                        let reportTake =
                                            function'
                                                EntryFailureReport.formattedReporterName
                                                [ owned ]
                                                None
                                                [ registration
                                                  BoundExpressionStatement(caught, origin)
                                                  returnUnit () ]

                                        Ok(
                                            [ reportLook; reportTake ],
                                            plan (Some (fst reportTake).FunctionId) false true
                                        )
                                | _, _, Error problems -> Error(List.head problems)
                                | _ ->
                                    Error(
                                        BindingModel.diagnostic
                                            "SEM005"
                                            state.Tree
                                            origin
                                            "canonical startup formatting has an incompatible writer contract"
                                    ))))
