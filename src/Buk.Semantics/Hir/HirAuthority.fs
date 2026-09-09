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

        let primitiveApplicationIds =
            program.FunctionApplications
            |> List.choose (fun application ->
                if primitiveTemplateIds.Contains application.TemplateFunctionId then
                    Some application.FunctionId
                else
                    None)
            |> Set.ofList

        let primitiveGenericArities =
            let templateArities =
                program.FunctionTemplates
                |> List.map (fun template -> template.Body.FunctionId, template.Parameters.Length)
                |> Map.ofList

            program.FunctionApplications
            |> List.fold
                (fun arities application ->
                    Map.tryFind application.TemplateFunctionId templateArities
                    |> Option.map (fun arity -> Map.add application.FunctionId arity arities)
                    |> Option.defaultValue arities)
                templateArities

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
                    && body.OwnerTypeId.IsSome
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
                    && (body.Parameters |> List.map _.Mode) = [ Look; Take; Take; Look ]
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
                    function'.OwnerTypeId.IsSome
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
                    && function'.ParameterModes = [ Look; Take; Take; Look ]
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
