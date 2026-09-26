// What this file is:
// The HirAuthority seal owner.
// What it does:
// Captures trusted lowering authority and validates authenticated import extension.
// Why and how:
// Extension compares the previous seal with permitted application additions before accepting the updated authority.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type internal HirAuthorityChecks =
    { AllBodies: HirBody list
      PrimitiveRows: Map<FunctionId, CompilerPrimitive>
      InvalidPrimitiveAuthority: bool
      OpaqueOwnerRows: Map<FunctionId, TypeId>
      OpaqueAccessRows: Map<FunctionId, HirOpaqueAccess>
      OpaqueOwnedTypes: Set<TypeId>
      SealedTypes: Set<TypeId>
      SealedOwnedTypes: Set<TypeId>
      InvalidAuthenticatedIdentityAuthority: bool
      ConcurrencyPrimitiveRows: Map<FunctionId, ConcurrencyPrimitive>
      InvalidConcurrencyPrimitiveAuthority: bool
      InvalidRuntimeLinkAuthority: bool
      CExports: Map<FunctionId, string>
      InvalidCExportAuthority: bool
      PrimitiveTemplateIds: Set<FunctionId>
      InvalidConcurrencyPrimitiveShape: bool
      InvalidRuntimeLinkShape: bool
      InvalidCExportContract: bool
      Functions: Set<FunctionId> }

module internal HirAuthority =
    // The seal owns the producer's exact slot choices separately from raw HIR.
    // Contract verification still checks their meaning; this prevents a candidate
    // from replacing a compatible target or its explicit/inherent/default kind.
    let private conformanceBindings (program: HirProgram) =
        program.Conformances
        |> List.map (fun conformance -> conformance.ConformanceId, conformance.MethodBindings)
        |> Map.ofList

    let private capturePrimitiveAuthority (program: HirProgram) =
        let bodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let types =
            program.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let templates =
            program.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            program.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let materializedDefinition typeId =
            Map.tryFind typeId types
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId applications
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateTypeId templates
                    |> Option.map (fun template ->
                        let fieldIds = application.FieldIds |> Map.ofList
                        let caseIds = application.CaseIds |> Map.ofList

                        { template.Definition with
                            TypeId = application.TypeId
                            Fields =
                                template.Definition.Fields
                                |> List.map (fun field ->
                                    { field with
                                        FieldId =
                                            Map.tryFind field.FieldId fieldIds |> Option.defaultValue field.FieldId })
                            Cases =
                                template.Definition.Cases
                                |> List.map (fun case' ->
                                    { case' with
                                        CaseId =
                                            Map.tryFind case'.CaseId caseIds |> Option.defaultValue case'.CaseId
                                        Fields =
                                            case'.Fields
                                            |> List.map (fun field ->
                                                { field with
                                                    FieldId =
                                                        Map.tryFind field.FieldId fieldIds
                                                        |> Option.defaultValue field.FieldId }) }) })))

        let semanticDefinitions =
            [ yield! program.Types
              yield! program.TypeTemplates |> List.map _.Definition
              yield!
                  program.TypeApplications
                  |> List.choose (fun application -> materializedDefinition application.TypeId) ]
            |> List.distinctBy _.TypeId

        let builtins = SemanticContext.builtins program.Context

        let dispositionCopy =
            let definitions =
                semanticDefinitions
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let arrays =
                program.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            OwnershipObligations.isDispositionCopy
                (fun typeId ->
                    IntegerConversion.isPrimitiveScalar builtins typeId
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
                (fun typeId ->
                    match Map.tryFind typeId definitions with
                    | Some { Kind = HirBox _ }
                    | Some { Kind = HirList _ }
                    | Some { Kind = HirOwnedArray _ }
                    | Some { Kind = HirErasedInterface _ }
                    | Some { Kind = HirMutView _ }
                    | Some { Kind = HirMutableSpan _ } -> Some DispositionStorageOwner
                    | Some definition ->
                        Some(
                            DispositionAggregate(
                                definition.MoveOnlyRoot,
                                definition.MustDropRoot,
                                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                |> List.map _.Type
                            )
                        )
                    | None ->
                        Map.tryFind typeId arrays
                        |> Option.map (fun array ->
                            match array.Length with
                            | KnownExtent length -> DispositionFixedArray(length, array.ElementTypeId)
                            | DependentExtent _ -> DispositionAggregate(false, false, [ array.ElementTypeId ])))

        let rec patternHasBinding pattern =
            match pattern with
            | HirBinding _ -> true
            | HirCasePattern(_, _, payload) -> List.exists patternHasBinding payload
            | HirProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasBinding)
            | _ -> false

        let rec patternTakes pattern =
            match pattern with
            | HirBinding(_, true) -> true
            | HirCasePattern(_, _, payload) -> List.exists patternTakes payload
            | HirProductPattern(_, fields) -> fields |> List.exists (snd >> patternTakes)
            | _ -> false

        let rec addCaseTake (access: HirOpaqueAccess) pattern =
            match pattern with
            | HirCasePattern(typeId, caseId, payload) ->
                let access =
                    match materializedDefinition typeId with
                    | Some definition when definition.ModuleOwned && definition.Sealed ->
                        match definition.Cases |> List.tryFind (fun case' -> case'.CaseId = caseId) with
                        | Some case' when case'.Fields.Length = payload.Length ->
                            (access, List.zip case'.Fields payload)
                            ||> List.fold (fun access (field, nested) ->
                                if
                                    patternTakes nested
                                    || (patternHasBinding nested && not (dispositionCopy field.Type))
                                then
                                    let owner, fieldId =
                                        Map.tryFind typeId applications
                                        |> Option.map (fun application ->
                                            let templateField =
                                                application.FieldIds
                                                |> List.tryPick (fun (candidate, concrete) ->
                                                    if concrete = field.FieldId then Some candidate else None)
                                                |> Option.defaultValue field.FieldId

                                            application.TemplateTypeId, templateField)
                                        |> Option.defaultValue (typeId, field.FieldId)

                                    { access with
                                        Fields = Set.add (owner, fieldId) access.Fields
                                        Operations =
                                            Set.add (owner, fieldId, OpaqueDirect, AccessTake) access.Operations }
                                else
                                    access)
                        | _ -> access
                    | _ -> access

                List.fold addCaseTake access payload
            | HirProductPattern(_, fields) ->
                fields |> List.fold (fun access (_, nested) -> addCaseTake access nested) access
            | _ -> access

        let builtinViewApplication typeId =
            Map.tryFind typeId applications
            |> Option.bind (fun application ->
                match application.Arguments with
                | [ payload ] when application.TemplateTypeId = builtins.View -> Some(OpaqueView, payload)
                | [ payload ] when application.TemplateTypeId = builtins.MutView -> Some(OpaqueMutView, payload)
                | _ -> None)

        let rec opaqueOwner typeId =
            match materializedDefinition typeId with
            | Some { Kind = HirOpaque _ } -> Some typeId
            | Some definition when definition.Sealed -> Some typeId
            | Some { Kind = HirView payload }
            | Some { Kind = HirMutView payload } -> opaqueOwner payload
            | _ -> builtinViewApplication typeId |> Option.bind (snd >> opaqueOwner)

        let opaqueReceiverMode typeId =
            match materializedDefinition typeId with
            | Some { Kind = HirView _ } -> OpaqueView
            | Some { Kind = HirMutView _ } -> OpaqueMutView
            | _ ->
                builtinViewApplication typeId
                |> Option.map fst
                |> Option.defaultValue OpaqueDirect

        let rec opaqueFieldRoot (expression: HirExpression) =
            match expression.Kind with
            | HirField(receiver, field) ->
                match opaqueOwner receiver.Type with
                | Some owner -> Some(owner, field, opaqueReceiverMode receiver.Type)
                | None -> opaqueFieldRoot receiver
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested) -> opaqueFieldRoot nested
            | _ -> None

        let addOperation operation (access: HirOpaqueAccess) (expression: HirExpression) =
            match opaqueFieldRoot expression with
            | Some(owner, field, mode) ->
                { access with
                    Operations = Set.add (owner, field, mode, operation) access.Operations }
            | None -> access

        let rec subjectRoot (subject: HirExpression) =
            match subject.Kind with
            | HirLocal local -> Some local
            | HirField(receiver, _) -> subjectRoot receiver
            | HirTransfer(false, _, nested)
            | HirPass(_, _, false, _, nested) -> subjectRoot nested
            | _ -> None

        let borrowedSubject lookParameters (subject: HirExpression) =
            opaqueReceiverMode subject.Type <> OpaqueDirect
            || (not (dispositionCopy subject.Type)
                && subjectRoot subject
                   |> Option.exists (fun local -> Set.contains local lookParameters))

        // A match's coverage proof may read the representation of an opaque type its
        // subject reaches (a match with no arms proves its subject uninhabited, and HIR086
        // re-proves that with the same view). Every match records the dependence as a Look
        // of each representation field of the module-owned opaque types its subject
        // reaches, the row entry a field read produces, so an imported capsule's re-proof
        // sees exactly the representations its producer could see. The reach is the one
        // projection records: application arguments, views, tuple elements, and the fields
        // and cases of struct, enum, union and owned opaque types; foreign opaque types stay
        // closed. HIR has no module identity, so these rows are scoped to the package
        // (`ModuleOwned`); they serve only this package's own HIR and MIR checks, where
        // every package opaque type is owned anyway. The rows that cross a package
        // boundary are projection's, which are scoped to the declaring module.
        let representationReads (access: HirOpaqueAccess) subjectType =
            let rec walk (visited: Set<TypeId>, access: HirOpaqueAccess) typeId =
                if visited.Contains typeId then
                    visited, access
                else
                    let visited = visited.Add typeId
                    let application = Map.tryFind typeId applications

                    let visited, access =
                        application
                        |> Option.map _.Arguments
                        |> Option.defaultValue []
                        |> List.fold walk (visited, access)

                    let nestedTypes (definition: HirTypeDefinition) =
                        (definition.Fields |> List.map _.Type)
                        @ (definition.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.Type))

                    match materializedDefinition typeId with
                    | Some { Kind = HirView payload }
                    | Some { Kind = HirMutView payload } -> walk (visited, access) payload
                    | Some({ Kind = HirOpaque _ } as definition) when definition.ModuleOwned ->
                        let access =
                            (access, definition.Fields)
                            ||> List.fold (fun access field ->
                                let owner, fieldId =
                                    application
                                    |> Option.map (fun application ->
                                        application.TemplateTypeId,
                                        application.FieldIds
                                        |> List.tryPick (fun (candidate, concrete) ->
                                            if concrete = field.FieldId then Some candidate else None)
                                        |> Option.defaultValue field.FieldId)
                                    |> Option.defaultValue (typeId, field.FieldId)

                                { access with
                                    Fields = Set.add (owner, fieldId) access.Fields
                                    Operations = Set.add (owner, fieldId, OpaqueDirect, AccessLook) access.Operations })

                        nestedTypes definition |> List.fold walk (visited, access)
                    | Some { Kind = HirTuple elements } -> elements |> List.fold walk (visited, access)
                    | Some({ Kind = HirStruct | HirViewStruct | HirEnum | HirUnion } as definition) ->
                        nestedTypes definition |> List.fold walk (visited, access)
                    | _ -> visited, access

            walk (Set.empty, access) subjectType |> snd

        let rec addAccess lookParameters (access: HirOpaqueAccess) expression =
            let access =
                HirExpression.children expression |> List.fold (addAccess lookParameters) access

            match expression.Kind with
            | HirProduct(typeId, _) when opaqueOwner typeId |> Option.isSome ->
                { access with
                    Construction = Set.add typeId access.Construction }
            | HirSumCase(typeId, _, _) when opaqueOwner typeId |> Option.isSome ->
                { access with
                    Construction = Set.add typeId access.Construction }
            | HirField(receiver, field) ->
                opaqueOwner receiver.Type
                |> Option.map (fun owner ->
                    let operation =
                        if opaqueReceiverMode expression.Type = OpaqueMutView then
                            AccessChange
                        else
                            AccessLook

                    { access with
                        Fields = Set.add (owner, field) access.Fields
                        Operations =
                            Set.add (owner, field, opaqueReceiverMode receiver.Type, operation) access.Operations })
                |> Option.defaultValue access
            | HirPass(_, Take, _, _, value)
            | HirTransfer(true, _, value) -> addOperation AccessTake access value
            | HirPass(_, Change, _, _, value) -> addOperation AccessChange access value
            | HirMatch(subject, _, arms, _) when not (borrowedSubject lookParameters subject) ->
                arms
                |> List.fold
                    (fun access arm -> addCaseTake access arm.Pattern)
                    (representationReads access subject.Type)
            | HirMatch(subject, _, _, _) -> representationReads access subject.Type
            | HirIs(subject, _, pattern, _, _) when not (borrowedSubject lookParameters subject) ->
                addCaseTake access pattern
            | _ -> access

        let rec addStatement lookParameters access statement =
            match statement with
            | HirLocalDeclaration(_, _, expression, _)
            | HirAssignment(_, expression, _)
            | HirExpressionStatement(expression, _)
            | HirReturn(_, expression, _)
            | HirUse(_, _, _, expression, _) -> addAccess lookParameters access expression
            | HirFieldAssignment(receiver, value, _) ->
                let access =
                    addAccess lookParameters (addAccess lookParameters access receiver) value

                addOperation AccessChange access receiver
            | HirIf(condition, consequent, alternate, _) ->
                (consequent @ alternate)
                |> List.fold (addStatement lookParameters) (addAccess lookParameters access condition)
            | HirWhile(condition, statements, _) ->
                List.fold (addStatement lookParameters) (addAccess lookParameters access condition) statements
            | HirLoop(statements, _)
            | HirAwaitFor(statements, _)
            | HirBlock(statements, _) -> List.fold (addStatement lookParameters) access statements
            | HirDefer _
            | HirBreak _
            | HirContinue _ -> access

        let opaqueAccessRows =
            bodies
            |> List.choose (fun body ->
                let lookParameters =
                    body.Parameters
                    |> List.choose (fun parameter ->
                        if parameter.Mode = Look then
                            Some parameter.LocalId
                        else
                            None)
                    |> Set.ofList

                let access =
                    List.fold
                        (addStatement lookParameters)
                        { Construction = Set.empty
                          Fields = Set.empty
                          Operations = Set.empty }
                        body.Statements

                if access.Construction.IsEmpty && access.Fields.IsEmpty then
                    None
                else
                    Some(body.FunctionId, access))
            |> Map.ofList

        let opaqueAccessRows =
            (program.ImportedFunctions @ program.ImportedFunctionTemplates)
            |> List.choose (fun function' ->
                function'.OpaqueAccess
                |> Option.map (fun access -> function'.FunctionId, access))
            |> List.fold (fun rows (functionId, access) -> Map.add functionId access rows) opaqueAccessRows

        let opaqueOwnerRows =
            bodies
            |> List.choose (fun body ->
                body.OwnerTypeId
                |> Option.bind (fun owner ->
                    materializedDefinition owner
                    |> Option.bind (fun definition ->
                        match definition.Kind with
                        | HirOpaque _ -> Some(body.FunctionId, owner)
                        | _ -> None)))
            |> Map.ofList

        let opaqueOwnedTypes =
            semanticDefinitions
            |> List.choose (fun definition ->
                match definition.Kind, definition.ModuleOwned with
                | HirOpaque _, true -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        let sealedTypes =
            semanticDefinitions
            |> List.choose (fun definition -> if definition.Sealed then Some definition.TypeId else None)
            |> Set.ofList

        let sealedOwnedTypes =
            semanticDefinitions
            |> List.choose (fun definition ->
                if definition.Sealed && definition.ModuleOwned then
                    Some definition.TypeId
                else
                    None)
            |> Set.ofList

        let runtimeHost functionId concurrencyPrimitive parameterTypes failureType =
            if
                concurrencyPrimitive <> Some RuntimeHostEntry
                || parameterTypes |> List.length <> 4
            then
                None
            else
                let configType = parameterTypes[0]

                match materializedDefinition configType, failureType with
                | Some { Kind = HirOpaque representation
                         Fields = [ representationField ] },
                  Some runErrorType when representationField.Type = representation ->
                    match materializedDefinition representation, materializedDefinition runErrorType with
                    | Some { Kind = HirStruct
                             Fields = configFields },
                      Some { Kind = HirUnion
                             Cases = runErrorCases } ->
                        runErrorCases
                        |> List.choose (fun case' ->
                            match case'.Fields with
                            | [ field ] ->
                                materializedDefinition field.Type
                                |> Option.bind (fun capacity ->
                                    match capacity.Kind with
                                    | HirEnum ->
                                        RuntimeHostSemanticRoles.tryCreate
                                            configType
                                            representation
                                            representationField.FieldId
                                            (configFields |> List.map (fun field -> field.Name, field.FieldId))
                                            runErrorType
                                            (runErrorCases
                                             |> List.map (fun case' ->
                                                 case'.Name,
                                                 case'.CaseId,
                                                 (match case'.Fields with
                                                  | [ field ] -> Some(field.FieldId, field.Type)
                                                  | _ -> None)))
                                            (capacity.Cases
                                             |> List.map (fun case' -> case'.Name, case'.CaseId, case'.Fields.IsEmpty))
                                    | _ -> None)
                            | _ -> None)
                        |> List.distinct
                        |> List.tryExactlyOne
                        |> Option.map (fun roles -> functionId, roles)
                    | _ -> None
                | _ -> None

        let runtimeHosts =
            [ yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      runtimeHost
                          function'.FunctionId
                          function'.ConcurrencyPrimitive
                          function'.ParameterTypes
                          function'.FailureType)
              yield!
                  bodies
                  |> List.choose (fun body ->
                      runtimeHost
                          body.FunctionId
                          body.ConcurrencyPrimitive
                          (body.Parameters |> List.map _.Type)
                          body.FailureType) ]
            |> Map.ofList

        let options =
            Map.tryFind OptionType program.AuthenticatedTypes
            |> Option.map (fun templateType ->
                program.TypeApplications
                |> List.choose (fun application ->
                    if application.TemplateTypeId <> templateType then
                        None
                    else
                        match materializedDefinition application.TypeId with
                        | Some { Cases = cases } ->
                            OptionSemanticRoles.tryCreate
                                application.TypeId
                                (cases
                                 |> List.map (fun case' ->
                                     case'.Name,
                                     case'.CaseId,
                                     (match case'.Fields with
                                      | [ field ] -> Some field.FieldId
                                      | _ -> None)))
                            |> Option.map (fun roles -> application.TypeId, roles)
                        | _ -> None)
                |> Map.ofList)
            |> Option.defaultValue Map.empty

        let bodyPrimitives =
            bodies
            |> List.choose (fun body ->
                body.CompilerPrimitive
                |> Option.map (fun primitive -> body.FunctionId, primitive))
            |> Map.ofList

        let bodyRuntimeLinks =
            [ yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role))
              yield!
                  bodies
                  |> List.choose (fun body -> body.RuntimeLinkRole |> Option.map (fun role -> body.FunctionId, role)) ]
            |> Map.ofList

        HirPrimitiveAuthority.create
            (program.FunctionApplications
             |> List.fold
                 (fun rows application ->
                     Map.tryFind application.TemplateFunctionId bodyPrimitives
                     |> Option.map (fun primitive -> Map.add application.FunctionId primitive rows)
                     |> Option.defaultValue rows)
                 bodyPrimitives)
            ([ yield!
                   bodies
                   |> List.choose (fun body ->
                       body.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> body.FunctionId, primitive))
               yield!
                   program.ImportedFunctions
                   |> List.choose (fun function' ->
                       function'.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> function'.FunctionId, primitive))
               yield!
                   program.ImportedFunctionTemplates
                   |> List.choose (fun function' ->
                       function'.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> function'.FunctionId, primitive))
               yield!
                   program.FunctionApplications
                   |> List.choose (fun application ->
                       application.ConcurrencyPrimitive
                       |> Option.map (fun primitive -> application.FunctionId, primitive)) ]
             |> Map.ofList)
            ([ yield! bodyRuntimeLinks |> Map.toList
               yield!
                   program.ImportedFunctions
                   |> List.choose (fun function' ->
                       function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role)) ]
             |> Map.ofList
             |> fun rows ->
                 program.FunctionApplications
                 |> List.fold
                     (fun rows application ->
                         Map.tryFind application.TemplateFunctionId bodyRuntimeLinks
                         |> Option.map (fun role -> Map.add application.FunctionId role rows)
                         |> Option.defaultValue rows)
                     rows)
            (program.CExports |> Map.ofList)
            (bodies
             |> List.choose (fun body ->
                 body.CompilerPrimitive
                 |> Option.map (fun _ -> body.FunctionId, not body.Statements.IsEmpty))
             |> Map.ofList)
            runtimeHosts
            options
            program.AuthenticatedTypes
            program.AuthenticatedProtocols
            (program.ImportedFunctions
             |> List.map (fun imported -> imported.FunctionId, imported)
             |> Map.ofList)
            (program.ImportedFunctionTemplates
             |> List.map (fun imported -> imported.FunctionId, imported)
             |> Map.ofList)
            (program.Interfaces
             |> List.collect _.Methods
             |> List.map (fun method' -> method'.FunctionId, (method'.AccessSummary, method'.TakeFailureDispositions))
             |> Map.ofList)
            (conformanceBindings program)
            opaqueOwnerRows
            opaqueAccessRows
            opaqueOwnedTypes
            sealedTypes
            sealedOwnedTypes

    let internal sealPrimitiveAuthority program =
        { program with
            PrimitiveAuthority = capturePrimitiveAuthority program }

    let extendPrimitiveAuthority program =
        let current = program.PrimitiveAuthority
        let candidate = capturePrimitiveAuthority program

        let extendApplications rows select =
            program.FunctionApplications
            |> List.fold
                (fun rows application ->
                    Map.tryFind application.TemplateFunctionId rows
                    |> Option.map (fun value -> Map.add application.FunctionId (select application value) rows)
                    |> Option.defaultValue rows)
                rows

        let expectedPrimitives =
            extendApplications (HirPrimitiveAuthority.primitives current) (fun _ primitive -> primitive)

        let currentConcurrency = HirPrimitiveAuthority.concurrencyPrimitives current

        let expectedConcurrency =
            extendApplications currentConcurrency (fun _ primitive -> primitive)

        let expectedRuntimeLinks =
            extendApplications (HirPrimitiveAuthority.runtimeLinks current) (fun _ role -> role)

        let optionApplicationIds =
            program.TypeApplications |> List.map _.TypeId |> Set.ofList

        let candidateOptions = HirPrimitiveAuthority.options candidate

        let optionsExtendCurrent =
            HirPrimitiveAuthority.options current
            |> Map.forall (fun typeId roles -> Map.tryFind typeId candidateOptions = Some roles)

        let optionsUseApplications =
            candidateOptions
            |> Map.forall (fun typeId _ ->
                HirPrimitiveAuthority.options current |> Map.containsKey typeId
                || optionApplicationIds.Contains typeId)

        let importedTemplateHeaders =
            program.ImportedFunctionTemplates
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let expectedOpaqueOwnerRows =
            HirPrimitiveAuthority.opaqueOwnerRows current
            |> Map.fold
                (fun rows functionId owner -> Map.add functionId owner rows)
                (HirPrimitiveAuthority.opaqueOwnerRows candidate
                 |> Map.filter (fun functionId _ -> Map.containsKey functionId importedTemplateHeaders))

        let expectedOpaqueAccessRows =
            HirPrimitiveAuthority.opaqueAccessRows current
            |> Map.fold
                (fun rows functionId access -> Map.add functionId access rows)
                (HirPrimitiveAuthority.opaqueAccessRows candidate
                 |> Map.filter (fun functionId _ -> Map.containsKey functionId importedTemplateHeaders))

        let importedTemplateSignatureProblems =
            program.FunctionTemplates
            |> List.choose (fun template ->
                match Map.tryFind template.Body.FunctionId importedTemplateHeaders with
                | None -> None
                | Some header ->
                    let body = template.Body

                    [ if not header.Ffi.IsNone then
                          "FFI"
                      if not body.CompilerPrimitive.IsNone then
                          "compiler primitive"
                      if body.OwnerTypeId <> header.OwnerTypeId then
                          "owner"
                      if body.IsCleanup <> header.IsCleanup then
                          "cleanup"
                      if body.HasReceiver <> header.HasReceiver then
                          "receiver"
                      if body.UnsafeCallerObligation <> header.UnsafeCallerObligation then
                          "unsafe"
                      if body.ConcurrencyPrimitive <> header.ConcurrencyPrimitive then
                          "concurrency"
                      if body.RuntimeLinkRole <> header.RuntimeLinkRole then
                          "runtime link"
                      if (body.Parameters |> List.map _.Role) <> header.ParameterRoles then
                          "parameter roles"
                      if (body.Parameters |> List.map _.Mode) <> header.ParameterModes then
                          "parameter modes"
                      if (body.Parameters |> List.map _.Type) <> header.ParameterTypes then
                          "parameter types"
                      if body.ResultType <> header.ResultType then
                          "result"
                      if body.FailureType <> header.FailureType then
                          "failure"
                      if body.Pure <> header.Pure then
                          "pure"
                      if body.NoAlloc <> header.NoAlloc then
                          "noalloc"
                      if body.NonBlocking <> header.NonBlocking then
                          "nonblocking"
                      if body.Effects <> header.Effects then
                          "effects"
                      if body.Blocking <> header.Blocking then
                          "blocking"
                      if body.ActualExecution <> header.ActualExecution then
                          "actual execution"
                      if body.PublishedExecution <> header.Execution then
                          "published execution"
                      if body.EntersRuntimeHost <> header.EntersRuntimeHost then
                          "runtime entry"
                      if body.Relations <> header.Relations then
                          "relations"
                      if body.AccessSummary <> header.AccessSummary then
                          "access"
                      if body.TakeFailureDispositions <> header.TakeFailureDispositions then
                          "take failure dispositions" ]
                    |> function
                        | [] -> None
                        | fields ->
                            let detail = String.concat "+" fields
                            Some $"{FunctionId.value body.FunctionId}({detail})")

        let mismatches =
            [ if HirPrimitiveAuthority.primitives candidate <> expectedPrimitives then
                  "compiler primitives"
              if HirPrimitiveAuthority.concurrencyPrimitives candidate <> expectedConcurrency then
                  "concurrency primitives"
              if HirPrimitiveAuthority.runtimeLinks candidate <> expectedRuntimeLinks then
                  "runtime links"
              if
                  HirPrimitiveAuthority.cExports candidate
                  <> HirPrimitiveAuthority.cExports current
              then
                  "C exports"
              if
                  HirPrimitiveAuthority.bodyPresence candidate
                  <> HirPrimitiveAuthority.bodyPresence current
              then
                  "primitive body presence"
              if
                  HirPrimitiveAuthority.runtimeHosts candidate
                  <> HirPrimitiveAuthority.runtimeHosts current
              then
                  "runtime host roles"
              if not optionsExtendCurrent || not optionsUseApplications then
                  "Option roles"
              if
                  HirPrimitiveAuthority.authenticatedTypes candidate
                  <> HirPrimitiveAuthority.authenticatedTypes current
              then
                  "authenticated types"
              if
                  HirPrimitiveAuthority.authenticatedProtocols candidate
                  <> HirPrimitiveAuthority.authenticatedProtocols current
              then
                  "authenticated protocols"
              if
                  HirPrimitiveAuthority.importedFunctions candidate
                  <> HirPrimitiveAuthority.importedFunctions current
              then
                  "imported functions"
              if
                  HirPrimitiveAuthority.importedFunctionTemplates candidate
                  <> HirPrimitiveAuthority.importedFunctionTemplates current
              then
                  "imported function templates"
              if
                  HirPrimitiveAuthority.interfaceMethods candidate
                  <> HirPrimitiveAuthority.interfaceMethods current
              then
                  "interface method metadata"
              if
                  HirPrimitiveAuthority.conformanceBindings candidate
                  <> HirPrimitiveAuthority.conformanceBindings current
              then
                  "conformance fulfillment selections"
              if HirPrimitiveAuthority.opaqueOwnerRows candidate <> expectedOpaqueOwnerRows then
                  "opaque owner authority"
              if HirPrimitiveAuthority.opaqueAccessRows candidate <> expectedOpaqueAccessRows then
                  "opaque access authority"
              if
                  HirPrimitiveAuthority.opaqueOwnedTypes candidate
                  <> HirPrimitiveAuthority.opaqueOwnedTypes current
              then
                  "opaque module ownership authority"
              if
                  HirPrimitiveAuthority.sealedTypes candidate
                  <> HirPrimitiveAuthority.sealedTypes current
              then
                  "sealed type authority"
              if
                  HirPrimitiveAuthority.sealedOwnedTypes candidate
                  <> HirPrimitiveAuthority.sealedOwnedTypes current
              then
                  "sealed module ownership authority"
              if not importedTemplateSignatureProblems.IsEmpty then
                  let detail = String.concat ";" importedTemplateSignatureProblems
                  $"imported template signatures {detail}" ]

        if mismatches.IsEmpty then
            Ok
                { program with
                    PrimitiveAuthority = candidate }
        else
            let detail = String.concat ", " mismatches
            Error $"HIR055 primitive authority extension mismatch: {detail}"

    let checkAuthority (builtins: BuiltinTypes, program: HirProgram) : HirAuthorityChecks =
        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)
        let capturedAuthority = capturePrimitiveAuthority program

        let bodyPrimitiveRows =
            allBodies
            |> List.choose (fun body ->
                body.CompilerPrimitive
                |> Option.map (fun primitive -> body.FunctionId, primitive))
            |> Map.ofList

        let primitiveRows =
            program.FunctionApplications
            |> List.fold
                (fun rows application ->
                    Map.tryFind application.TemplateFunctionId bodyPrimitiveRows
                    |> Option.map (fun primitive -> Map.add application.FunctionId primitive rows)
                    |> Option.defaultValue rows)
                bodyPrimitiveRows

        let invalidPrimitiveAuthority =
            primitiveRows <> HirPrimitiveAuthority.primitives program.PrimitiveAuthority
            || HirPrimitiveAuthority.opaqueOwnerRows capturedAuthority
               <> HirPrimitiveAuthority.opaqueOwnerRows program.PrimitiveAuthority
            || HirPrimitiveAuthority.opaqueAccessRows capturedAuthority
               <> HirPrimitiveAuthority.opaqueAccessRows program.PrimitiveAuthority
            || HirPrimitiveAuthority.opaqueOwnedTypes capturedAuthority
               <> HirPrimitiveAuthority.opaqueOwnedTypes program.PrimitiveAuthority
            || HirPrimitiveAuthority.sealedTypes capturedAuthority
               <> HirPrimitiveAuthority.sealedTypes program.PrimitiveAuthority
            || HirPrimitiveAuthority.sealedOwnedTypes capturedAuthority
               <> HirPrimitiveAuthority.sealedOwnedTypes program.PrimitiveAuthority

        let invalidAuthenticatedIdentityAuthority =
            program.AuthenticatedTypes
            <> HirPrimitiveAuthority.authenticatedTypes program.PrimitiveAuthority
            || program.AuthenticatedProtocols
               <> HirPrimitiveAuthority.authenticatedProtocols program.PrimitiveAuthority
            || (program.ImportedFunctions
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList)
               <> HirPrimitiveAuthority.importedFunctions program.PrimitiveAuthority
            || (program.ImportedFunctionTemplates
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList)
               <> HirPrimitiveAuthority.importedFunctionTemplates program.PrimitiveAuthority
            || (program.Interfaces
                |> List.collect _.Methods
                |> List.map (fun method' ->
                    method'.FunctionId, (method'.AccessSummary, method'.TakeFailureDispositions))
                |> Map.ofList)
               <> HirPrimitiveAuthority.interfaceMethods program.PrimitiveAuthority
            || conformanceBindings program
               <> HirPrimitiveAuthority.conformanceBindings program.PrimitiveAuthority

        let concurrencyPrimitiveRows =
            [ yield!
                  allBodies
                  |> List.choose (fun body ->
                      body.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> body.FunctionId, primitive))
              yield!
                  program.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  program.FunctionApplications
                  |> List.choose (fun application ->
                      application.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> application.FunctionId, primitive)) ]
            |> Map.ofList

        let invalidConcurrencyPrimitiveAuthority =
            concurrencyPrimitiveRows
            <> HirPrimitiveAuthority.concurrencyPrimitives program.PrimitiveAuthority

        let bodyRuntimeLinkRows =
            [ yield!
                  program.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role))
              yield!
                  allBodies
                  |> List.choose (fun body -> body.RuntimeLinkRole |> Option.map (fun role -> body.FunctionId, role)) ]
            |> Map.ofList

        let runtimeLinkRows =
            [ yield! bodyRuntimeLinkRows |> Map.toList
              yield!
                  program.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole |> Option.map (fun role -> function'.FunctionId, role)) ]
            |> Map.ofList
            |> fun rows ->
                program.FunctionApplications
                |> List.fold
                    (fun rows application ->
                        Map.tryFind application.TemplateFunctionId bodyRuntimeLinkRows
                        |> Option.map (fun role -> Map.add application.FunctionId role rows)
                        |> Option.defaultValue rows)
                    rows

        let invalidRuntimeLinkAuthority =
            runtimeLinkRows <> HirPrimitiveAuthority.runtimeLinks program.PrimitiveAuthority

        let cExports = program.CExports |> Map.ofList

        let invalidCExportAuthority =
            cExports.Count <> program.CExports.Length
            || cExports <> HirPrimitiveAuthority.cExports program.PrimitiveAuthority

        let primitiveTemplateIds =
            program.FunctionTemplates |> List.map _.Body.FunctionId |> Set.ofList

        let invalidConcurrencyPrimitiveShape =
            let runtimeHostRoles = HirPrimitiveAuthority.runtimeHosts program.PrimitiveAuthority

            let bodyShape (body: HirBody) =
                let direct =
                    body.CompilerPrimitive.IsNone
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && not (cExports.ContainsKey body.FunctionId)

                match body.ConcurrencyPrimitive with
                | Some RuntimeHostEntry ->
                    body.CompilerPrimitive.IsNone
                    && runtimeHostRoles.ContainsKey body.FunctionId
                    && primitiveTemplateIds.Contains body.FunctionId
                    && body.OwnerTypeId.IsSome
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && not (cExports.ContainsKey body.FunctionId)
                | Some RuntimeScopeSpawn ->
                    direct
                    && primitiveTemplateIds.Contains body.FunctionId
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Change; Take ]
                | Some MutexAcquire
                | Some MutexScopedAcquire
                | Some RwLockReadAcquire
                | Some RwLockWriteAcquire
                | Some RwLockScopedReadAcquire
                | Some RwLockScopedWriteAcquire ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters
                        |> List.tryHead
                        |> Option.exists (fun parameter -> parameter.Mode = Change))
                | Some LockGuardRelease ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Take ]
                    && body.ResultType = builtins.Unit
                    && body.FailureType.IsNone
                | Some RetainedCallbackStart ->
                    direct
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Take; Look ]
                | Some RetainedCallbackFinish ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && (body.Parameters |> List.map _.Mode) = [ Take ]
                    && (not body.IsCleanup
                        || (body.ResultType = builtins.Unit && body.FailureType.IsNone))
                | Some StructuredCallbackScope ->
                    direct
                    && primitiveTemplateIds.Contains body.FunctionId
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Look; Take; Look; Look ]
                | Some StructuredChildStart ->
                    direct
                    && body.OwnerTypeId.IsSome
                    && body.HasReceiver
                    && not body.IsCleanup
                    && (body.Parameters |> List.map _.Mode) = [ Change; Take ]
                | None -> true

            let importedShape (function': HirImportedFunction) =
                match function'.ConcurrencyPrimitive with
                | Some RetainedCallbackStart ->
                    function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.ParameterModes = [ Take; Look ]
                | Some RetainedCallbackFinish ->
                    function'.OwnerTypeId.IsSome
                    && function'.HasReceiver
                    && function'.ParameterModes = [ Take ]
                    && (not function'.IsCleanup
                        || (function'.ResultType = builtins.Unit && function'.FailureType.IsNone))
                | Some StructuredCallbackScope ->
                    function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.ParameterModes = [ Look; Take; Look; Look ]
                | Some StructuredChildStart ->
                    function'.OwnerTypeId.IsSome
                    && function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.ParameterModes = [ Change; Take ]
                | Some _ -> function'.OwnerTypeId.IsSome && function'.HasReceiver
                | None -> true

            (allBodies |> List.exists (bodyShape >> not))
            || (program.ImportedFunctions |> List.exists (importedShape >> not))

        let invalidRuntimeLinkShape =
            let bodyShape (body: HirBody) =
                match body.RuntimeLinkRole with
                | None -> true
                | Some ForeignThreadStartSupport ->
                    body.CompilerPrimitive.IsNone
                    && body.ConcurrencyPrimitive.IsNone
                    && not (primitiveTemplateIds.Contains body.FunctionId)
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && body.FailureType.IsNone
                    && (body.Parameters |> List.map _.Mode) = [ Look; Look ]
                    && not (cExports.ContainsKey body.FunctionId)
                | Some ForeignThreadJoinSupport ->
                    body.CompilerPrimitive.IsNone
                    && body.ConcurrencyPrimitive.IsNone
                    && not (primitiveTemplateIds.Contains body.FunctionId)
                    && body.OwnerTypeId.IsNone
                    && not body.HasReceiver
                    && not body.IsCleanup
                    && body.ActualExecution = Direct
                    && body.PublishedExecution = Direct
                    && body.FailureType.IsNone
                    && body.ResultType = builtins.Bool
                    && (body.Parameters |> List.map _.Mode) = [ Take ]
                    && not (cExports.ContainsKey body.FunctionId)

            let importedShape (function': HirImportedFunction) =
                match function'.RuntimeLinkRole with
                | None -> true
                | Some ForeignThreadStartSupport ->
                    function'.Ffi.IsNone
                    && function'.ConcurrencyPrimitive.IsNone
                    && function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.Execution = Direct
                    && function'.FailureType.IsNone
                    && function'.ParameterModes = [ Look; Look ]
                | Some ForeignThreadJoinSupport ->
                    function'.Ffi.IsNone
                    && function'.ConcurrencyPrimitive.IsNone
                    && function'.OwnerTypeId.IsNone
                    && not function'.HasReceiver
                    && not function'.IsCleanup
                    && function'.Execution = Direct
                    && function'.FailureType.IsNone
                    && function'.ResultType = builtins.Bool
                    && function'.ParameterModes = [ Take ]

            (allBodies |> List.exists (bodyShape >> not))
            || (program.ImportedFunctions |> List.exists (importedShape >> not))

        let invalidCExportContract =
            program.CExports
            |> List.exists (fun (functionId, _) ->
                allBodies
                |> List.tryFind (fun body -> body.FunctionId = functionId)
                |> Option.exists (fun body ->
                    body.ActualExecution <> Direct
                    || body.CompilerPrimitive.IsSome
                    || body.ConcurrencyPrimitive.IsSome))

        let functions =
            (allBodies |> List.map _.FunctionId)
            @ (program.FunctionApplications |> List.map _.FunctionId)
            @ (program.ImportedFunctions |> List.map _.FunctionId)
            @ (program.Interfaces
               |> List.collect (fun interface' -> interface'.Methods |> List.map _.FunctionId))
            |> Set.ofList

        { AllBodies = allBodies
          PrimitiveRows = primitiveRows
          InvalidPrimitiveAuthority = invalidPrimitiveAuthority
          OpaqueOwnerRows = HirPrimitiveAuthority.opaqueOwnerRows program.PrimitiveAuthority
          OpaqueAccessRows = HirPrimitiveAuthority.opaqueAccessRows program.PrimitiveAuthority
          OpaqueOwnedTypes = HirPrimitiveAuthority.opaqueOwnedTypes program.PrimitiveAuthority
          SealedTypes = HirPrimitiveAuthority.sealedTypes program.PrimitiveAuthority
          SealedOwnedTypes = HirPrimitiveAuthority.sealedOwnedTypes program.PrimitiveAuthority
          InvalidAuthenticatedIdentityAuthority = invalidAuthenticatedIdentityAuthority
          ConcurrencyPrimitiveRows = concurrencyPrimitiveRows
          InvalidConcurrencyPrimitiveAuthority = invalidConcurrencyPrimitiveAuthority
          InvalidRuntimeLinkAuthority = invalidRuntimeLinkAuthority
          CExports = cExports
          InvalidCExportAuthority = invalidCExportAuthority
          PrimitiveTemplateIds = primitiveTemplateIds
          InvalidConcurrencyPrimitiveShape = invalidConcurrencyPrimitiveShape
          InvalidRuntimeLinkShape = invalidRuntimeLinkShape
          InvalidCExportContract = invalidCExportContract
          Functions = functions }
