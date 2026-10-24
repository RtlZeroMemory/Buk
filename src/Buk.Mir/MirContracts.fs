// What this file is:
// MirContracts owns MIR program metadata authentication and rejection.
// What it does:
// Checks generic recipes, source/access metadata, hidden types, interfaces and structural legality.
// Why and how:
// Facts and mutable work remain within the existing invocation; semantic IDs,
// ordering, diagnostics and work checkpoints keep their original owners.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


// Dispatch checks combine already-solved call contracts with the one shared substitution
// catalog; no semantic predicate or alternate resolver is stored in these facts.
type internal MirDispatchFacts =
    { Types: MirTypeFacts
      Calls: MirCallFacts
      Substitution: MirSubstitutionCatalog
      OpaqueTypes: Map<TypeId, TypeId>
      InterfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>
      // Bodies whose relation contract P3 did not produce: the export check
      // (BorrowExports) rejects each with its located source error (SEM351, SEM358)
      // or MIR062, so the conformance relation leg compares only produced contracts,
      // as P6's refinement check does (MirSummaryScheduler.refinementViolations).
      UnavailableRelations: Set<FunctionId> }

// These results preserve eager metadata-check order; the coordinator alone selects
// the first diagnostic after all original fact-building steps have completed.
type internal MirHiddenMetadataFacts =
    { InvalidOpaqueMetadata: string option
      InvalidOpaquePackOrigins: bool
      InvalidOpaqueTypePositions: bool
      InvalidErasedMetadata: bool
      InvalidErasedPackOrigins: bool
      InvalidErasedTypePositions: bool
      InvalidHiddenInterfaceMetadata: bool }

// Structural reachability is computed once in the original eager metadata sequence;
// individual shape rejection remains lazy in the coordinator's diagnostic chain.
type internal MirStructuralMetadataFacts =
    { ValueCycles: Set<TypeId>
      StorageReachableTypes: Set<TypeId>
      ClosureEnvironmentOwners: Set<TypeId>
      InvalidScopedCallableEscape: bool }

type internal MirProgramMetadataChecks =
    { InvalidTransferPlacement: FunctionId option
      InvalidFailureSetNarrowing: bool
      InvalidGenericMetadata: bool
      InvalidSourceMetadata: string option
      InvalidAccessMetadata: bool
      InvalidInterfaceMetadata: string option
      InvalidCleanupRoles: bool }

module internal MirContracts =
    open MirFacts
    open MirMaterialization

    // These six ordered source tables survive phase transforms. This product is
    // raw metadata, including duplicate/invalid rows; it grants no admission.
    type private SourceRows =
        { Blocks: (FunctionId * BlockId * int) list
          Locals: (FunctionId * LocalId) list
          PatternLocals: (FunctionId * LocalId) list
          Points: MirSourcePoint list
          Functions: MirFunctionOrigin list
          LocalOrigins: MirLocalOrigin list }

    type SourceMetadata =
        private
            { Rows: SourceRows
              OriginDomain: Set<FunctionId>
              OriginChecks: (string * bool) list
              EntryChecks: (string * bool) list
              PointOrigins: Lazy<Map<FunctionId * BlockId * int, MirSourcePoint list>> }

    let private sourceRows (body: UncheckedMir) =
        { Blocks = body.SourceBlocks
          Locals = body.SourceLocals
          PatternLocals = body.SourcePatternLocals
          Points = body.SourcePoints
          Functions = body.FunctionOrigins
          LocalOrigins = body.LocalOrigins }

    let private deriveSourceMetadata (rows: SourceRows) : SourceMetadata =
        let functionOriginIds = rows.Functions |> List.map _.FunctionId
        let originDomain = Set.ofList functionOriginIds

        let sourceBlockKeys =
            rows.Blocks |> List.map (fun (functionId, blockId, _) -> functionId, blockId)

        let sourceBlocks =
            rows.Blocks
            |> List.map (fun (functionId, blockId, count) -> (functionId, blockId), count)
            |> Map.ofList

        let sourceLocals = Set.ofList rows.Locals
        let originLocals = Set.union sourceLocals (Set.ofList rows.PatternLocals)
        let validRange range = range.Start >= 0 && range.Length >= 0

        let validPoint (point: MirSourcePoint) =
            originDomain.Contains point.FunctionId
            && validRange point.Origin
            && point.Index >= 0
            && BlockId.value point.BlockId >= 0
            && (sourceBlocks
                |> Map.tryFind (point.FunctionId, point.BlockId)
                |> Option.exists (fun count -> point.Index <= count))

        let validLocal (origin: MirLocalOrigin) =
            originDomain.Contains origin.FunctionId
            && validRange origin.Origin
            && LocalId.value origin.LocalId >= 0
            && originLocals.Contains(origin.FunctionId, origin.LocalId)

        { Rows = rows
          OriginDomain = originDomain
          OriginChecks =
            [ "duplicate function origin", functionOriginIds.Length <> originDomain.Count
              "invalid function origin range",
              rows.Functions |> List.exists (fun origin -> not (validRange origin.Origin)) ]
          EntryChecks =
            [ "duplicate source block", sourceBlockKeys.Length <> (sourceBlockKeys |> Set.ofList |> Set.count)
              "invalid source block",
              (rows.Blocks
               |> List.exists (fun (functionId, blockId, count) ->
                   not (originDomain.Contains functionId) || BlockId.value blockId < 0 || count < 0))
              "duplicate source local", rows.Locals.Length <> sourceLocals.Count
              "invalid source local",
              (rows.Locals
               |> List.exists (fun (functionId, local) ->
                   not (originDomain.Contains functionId) || LocalId.value local < 0))
              "invalid source pattern local",
              (rows.PatternLocals.Length <> (rows.PatternLocals |> Set.ofList |> Set.count)
               || rows.PatternLocals
                  |> List.exists (fun (functionId, local) ->
                      not (originDomain.Contains functionId)
                      || LocalId.value local < 0
                      || sourceLocals.Contains(functionId, local)))
              "duplicate source point", rows.Points.Length <> (rows.Points |> Set.ofList |> Set.count)
              "invalid source point", rows.Points |> List.exists (validPoint >> not)
              "duplicate local origin",
              (rows.LocalOrigins.Length
               <> (rows.LocalOrigins
                   |> List.map (fun origin -> origin.FunctionId, origin.LocalId)
                   |> Set.ofList
                   |> Set.count))
              "invalid local origin", rows.LocalOrigins |> List.exists (validLocal >> not) ]
          PointOrigins =
            lazy
                (rows.Points
                 |> List.groupBy (fun point -> point.FunctionId, point.BlockId, point.Index)
                 |> Map.ofList) }

    // One bounded, atomic entry per opaque phase lineage. Raw admission receives
    // a fresh provider; changing any ordered source table derives fresh facts.
    let sourceMetadata () =
        let gate = obj ()
        let mutable previous: SourceMetadata option = None

        fun body ->
            let rows = sourceRows body

            lock gate (fun () ->
                match previous with
                | Some facts when facts.Rows = rows -> facts
                | _ ->
                    let facts = deriveSourceMetadata rows
                    previous <- Some facts
                    facts)

    let invalidSnapshots expectedPhase (body: UncheckedMir) =
        body.Functions @ (body.FunctionTemplates |> List.map _.Function)
        |> List.exists (fun function' ->
            let instructions = function'.Blocks |> List.collect _.Instructions

            let writes =
                instructions
                |> List.choose (function
                    | MirSnapshotLocal(local, _)
                    | (MirInitializeLocal(local, _) | MirStoreLocal(local, _))
                    | MirStoreField(local, _, _) -> Some local
                    | _ -> None)
                |> List.countBy id
                |> Map.ofList

            function'.Blocks
            |> List.exists (fun block ->
                let mutable declarations = Map.empty
                let mutable previous = None

                block.Instructions
                |> List.exists (fun instruction ->
                    let invalid =
                        match instruction with
                        | MirSnapshotLocal(local, value) ->
                            Map.tryFind local declarations <> Some(false, value.Type)
                            || Map.tryFind local writes <> Some 1
                            || (expectedPhase = SemanticGeneric
                                && previous <> Some(MirDeclareLocal(local, false, value.Type)))
                        | _ -> false

                    match instruction with
                    | MirDeclareLocal(local, mutable', typeId) ->
                        declarations <- Map.add local (mutable', typeId) declarations
                    | _ -> ()

                    previous <- Some instruction
                    invalid)))


    let invalidGenericMetadata
        checkWork
        expectedPhase
        (builtins: BuiltinTypes)
        (body: UncheckedMir)
        (genericParameterTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        =
        let recipeParameters =
            Set.union
                genericParameterTypes
                (Set.ofList
                    [ yield!
                          body.Conformances
                          |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId)
                      yield!
                          body.Interfaces
                          |> List.collect (fun interface' ->
                              interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                              @ (interface'.Methods
                                 |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))) ])

        let validRecipe (conformance: MirConformance) slot (application: MirFunctionApplication) =
            match
                body.Interfaces
                |> List.tryFind (fun interface' -> interface'.InterfaceId = conformance.InterfaceId)
                |> Option.bind (fun interface' ->
                    interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot))
            with
            | None -> false
            | Some method' ->
                let allowed =
                    Set.ofList (
                        (conformance.Parameters |> List.map _.TypeId)
                        @ (method'.Parameters |> List.map _.TypeId)
                    )

                let pending = Stack<TypeId>(application.Arguments)
                let visited = HashSet<TypeId>()
                let mutable valid = true

                while valid && pending.Count > 0 do
                    checkWork ()
                    let current = pending.Pop()

                    if visited.Add current then
                        if recipeParameters.Contains current then
                            valid <- allowed.Contains current
                        else
                            match body.TypeApplications |> List.tryFind (fun value -> value.TypeId = current) with
                            | Some value -> value.Arguments |> List.iter pending.Push
                            | None ->
                                match body.TypeConstructors |> List.tryFind (fun value -> value.TypeId = current) with
                                | Some value -> value.Arguments |> List.choose id |> List.iter pending.Push
                                | None ->
                                    match body.FixedArrays |> List.tryFind (fun value -> value.TypeId = current) with
                                    | Some value -> pending.Push value.ElementTypeId
                                    | None ->
                                        match Map.tryFind current typeDefinitions with
                                        | Some definition ->
                                            definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                            |> List.iter (fun field -> pending.Push field.Type)

                                            match definition.Kind with
                                            | MirTuple values -> values |> List.iter pending.Push
                                            | MirCallable contract ->
                                                (contract.ParameterTypes
                                                 @ [ contract.ResultType ]
                                                 @ Option.toList contract.FailureType)
                                                |> List.iter pending.Push
                                            | MirCFunctionPointer(_, values, result) ->
                                                (result :: values) |> List.iter pending.Push
                                            | MirOpaque value
                                            | MirBox value
                                            | MirView value
                                            | MirMutView value
                                            | MirSpan value
                                            | MirMutableSpan value
                                            | MirList value
                                            | MirSmallListIterator value
                                            | MirOwnedArray value
                                            | MirShared value
                                            | MirWeak value
                                            | MirAtomic value
                                            | MirRawPointer(_, value) -> pending.Push value
                                            | MirSmallList(value, storage, _) ->
                                                pending.Push value
                                                pending.Push storage
                                            | _ -> ()
                                        | None ->
                                            valid <-
                                                BuiltinTypeIdentity.all
                                                |> List.exists (fun (identity, _) ->
                                                    BuiltinTypes.id builtins identity = current)

                let ownerCount = application.Arguments.Length - method'.Parameters.Length

                valid
                && ownerCount >= 0
                && (application.Arguments |> List.skip ownerCount) = (method'.Parameters |> List.map _.TypeId)

        let validMapping expected mappings =
            List.length mappings = List.length expected
            && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
            && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

        let concreteTypes =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let invalidConcreteApplications =
            expectedPhase <> SemanticGeneric
            && (body.TypeApplications
                |> List.exists (fun application ->
                    Map.containsKey application.TypeId concreteTypes <> application.Concrete))

        let typeIdentities =
            (body.Types |> List.map _.TypeId)
            @ (body.TypeConstructors |> List.map _.TypeId)
            @ (body.TypeApplications
               |> List.choose (fun application ->
                   if expectedPhase = SemanticGeneric || not application.Concrete then
                       Some application.TypeId
                   else
                       None))
            @ (body.TypeTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (body.FunctionTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (body.Conformances
               |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
            @ (body.Interfaces
               |> List.collect (fun interface' ->
                   interface'.SelfTypeId
                   :: ((interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.AssociatedTypes |> List.map fst)
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

        let opaqueTypeIdentities = body.OpaqueInterfaces |> List.map _.TypeId

        let invalidTypeIdentities =
            let expectedIdentityCount =
                let typeTemplateParameters =
                    body.TypeTemplates
                    |> List.map (fun template ->
                        template.Definition.TypeId, (template.Parameters |> List.map _.TypeId |> Set.ofList))
                    |> Map.ofList

                let applicationTemplates =
                    body.TypeApplications
                    |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                    |> Map.ofList

                let ownerParameters owner =
                    let template = Map.tryFind owner applicationTemplates |> Option.defaultValue owner
                    Map.tryFind template typeTemplateParameters |> Option.defaultValue Set.empty

                let rec closedTargetsValue (value: MirValue) =
                    let many values =
                        values |> List.collect closedTargetsValue

                    match value.Kind with
                    | MirFunctionAddress target -> [ target ]
                    | MirClosedThunk(target, captures, _, _, _) ->
                        target :: (captures |> List.collect (snd >> closedTargetsValue))
                    | MirCall(target, values) -> target :: many values
                    | MirInterfaceCall(_, _, _, values, _)
                    | MirFixedArrayValue values
                    | MirSumCase(_, _, values) -> many values
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _, _)
                    | MirAwait nested
                    | MirFixedArrayRepeat(nested, _) -> closedTargetsValue nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> closedTargetsValue)
                    | _ -> []

                let deferredParents =
                    body.FunctionTemplates
                    |> List.collect (fun template ->
                        template.Function.Blocks
                        |> List.collect (fun block ->
                            [ yield!
                                  block.Instructions
                                  |> List.collect (function
                                      | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> [ target ]
                                      | MirSnapshotLocal(_, value)
                                      | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                                      | MirStoreField(_, _, value)
                                      | MirEvaluate value -> closedTargetsValue value
                                      | _ -> [])

                              match block.Terminator with
                              | Some(MirReturn value)
                              | Some(MirFail value)
                              | Some(MirBranch(value, _, _))
                              | Some(MirTryResult(value, _, _, _, _)) -> yield! closedTargetsValue value
                              | Some(MirInvoke(_, values, _, _))
                              | Some(MirInvokeNoPanic(_, values, _))
                              | Some(MirInvokePanic(_, values, _, _))
                              | Some(MirInvokeFailurePanic(_, values, _, _, _))
                              | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                              | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                              | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                              | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                              | Some(MirBoxCreate(_, _, values, _, _, _))
                              | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) ->
                                  yield! values |> List.collect closedTargetsValue
                              | Some(MirListReserve(left, right, _, _))
                              | Some(MirSystemListReserve(left, right, _, _))
                              | Some(MirSmallListAdd(left, right, _, _))
                              | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                                  yield! [ left; right ] |> List.collect closedTargetsValue
                              | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                                  yield!
                                      [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                                      |> List.collect closedTargetsValue
                              | Some(MirCheckedRefCount(_, operand, _, _, _)) -> yield! closedTargetsValue operand
                              | Some(MirSmallListSet(first, second, third, _, _)) ->
                                  yield! closedTargetsValue first
                                  yield! closedTargetsValue second
                                  yield! closedTargetsValue third
                              | _ -> () ])
                        |> List.map (fun target -> target, (template.Parameters |> List.map _.TypeId |> Set.ofList)))
                    |> List.groupBy fst
                    |> List.map (fun (target, parents) -> target, (parents |> List.map snd |> Set.unionMany))
                    |> Map.ofList

                let conformanceParents =
                    body.Conformances
                    |> List.collect (fun conformance ->
                        conformance.MethodBindings
                        |> List.map (fun { Target = implementation } ->
                            implementation, (conformance.Parameters |> List.map _.TypeId |> Set.ofList)))
                    |> Map.ofList

                // Defaults bind in their declaring interface's parameter scope, just
                // as inherent methods inherit their type owner's parameters. Count
                // those existing identities once, only for one exact ordered parent
                // binding. A duplicate target or mismatched vector receives no
                // exemption; independent callable verification checks its contract.
                let defaultParents =
                    body.Interfaces
                    |> List.collect (fun interface' ->
                        interface'.Methods
                        |> List.choose (fun method' ->
                            method'.DefaultImplementation
                            |> Option.map (fun target ->
                                target,
                                interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                                @ (interface'.AssociatedTypes |> List.map fst)
                                @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                @ (method'.Parameters |> List.map _.TypeId))))
                    |> List.groupBy fst
                    |> List.choose (fun (target, parents) ->
                        match parents with
                        | [ _, inherited ] ->
                            body.FunctionTemplates
                            |> List.filter (fun template -> template.Function.FunctionId = target)
                            |> List.tryExactlyOne
                            |> Option.filter (fun template -> (template.Parameters |> List.map _.TypeId) = inherited)
                            |> Option.map (fun _ -> target, Set.ofList inherited)
                        | _ -> None)
                    |> Map.ofList

                let functionDeclarations =
                    body.FunctionTemplates
                    |> List.collect (fun template ->
                        let inherited =
                            (template.Function.OwnerTypeId
                             |> Option.map ownerParameters
                             |> Option.defaultValue Set.empty)
                            |> Set.union (
                                Map.tryFind template.Function.FunctionId deferredParents
                                |> Option.defaultValue Set.empty
                            )
                            |> Set.union (
                                Map.tryFind template.Function.FunctionId conformanceParents
                                |> Option.defaultValue Set.empty
                            )
                            |> Set.union (
                                Map.tryFind template.Function.FunctionId defaultParents
                                |> Option.defaultValue Set.empty
                            )

                        template.Parameters
                        |> List.map _.TypeId
                        |> List.filter (fun parameter -> not (inherited.Contains parameter)))

                let genericDeclarations =
                    (body.TypeTemplates
                     |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ functionDeclarations
                    @ (body.Conformances
                       |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                    @ (body.Interfaces
                       |> List.collect (fun interface' ->
                           (interface'.Parameters |> List.map _.TypeId)
                           @ (interface'.Methods
                              |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))

                body.Types.Length
                + body.TypeConstructors.Length
                + (body.TypeApplications
                   |> List.filter (fun application -> expectedPhase = SemanticGeneric || not application.Concrete)
                   |> List.length)
                + genericDeclarations.Length
                + (body.Interfaces
                   |> List.sumBy (fun interface' -> 1 + interface'.AssociatedTypes.Length))

            (typeIdentities |> Set.ofList |> Set.count) <> expectedIdentityCount
            || (opaqueTypeIdentities |> Set.ofList |> Set.count) <> opaqueTypeIdentities.Length
            || not (
                Set.intersect (typeIdentities |> Set.ofList) (opaqueTypeIdentities |> Set.ofList)
                |> Set.isEmpty
            )
            || ((typeIdentities @ opaqueTypeIdentities)
                |> List.exists (fun typeId ->
                    IntegerConversion.isPrimitiveScalar builtins typeId
                    || FloatOperation.isFloat builtins typeId
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.Allocator
                    || typeId = builtins.Box
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                    || typeId = builtins.View
                    || typeId = builtins.MutView
                    || typeId = builtins.Span
                    || typeId = builtins.MutableSpan
                    || typeId = builtins.List))

        let typeTemplates =
            body.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let functionTemplates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template)
            |> Map.ofList

        let applicationTypes =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let generativeTypeDefinitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let generativeFixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let rec containsGenerativeTypeUnder substitutions needle visiting typeId =
            let typeId = Map.tryFind typeId substitutions |> Option.defaultValue typeId

            if typeId = needle then
                true
            elif Set.contains typeId visiting then
                false
            else
                let visiting = Set.add typeId visiting
                let contains = containsGenerativeTypeUnder substitutions needle visiting

                let definitionContains =
                    Map.tryFind typeId generativeTypeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirCallable contract ->
                            [ yield! contract.ParameterTypes
                              yield contract.ResultType
                              yield! contract.FailureType |> Option.toList ]
                            |> List.exists contains
                        | MirOpaque payload
                        | MirBox payload
                        | MirView payload
                        | MirMutView payload
                        | MirSpan payload
                        | MirMutableSpan payload
                        | MirList payload
                        | MirOwnedArray payload
                        | MirShared payload
                        | MirWeak payload
                        | MirAtomic payload
                        | MirRawPointer(_, payload) -> contains payload
                        | MirSmallList(payload, storage, _) -> contains payload || contains storage
                        | MirCFunctionPointer(_, parameters, result) ->
                            contains result || (parameters |> List.exists contains)
                        | _ ->
                            definition.Fields @ (definition.Cases |> List.collect _.Fields)
                            |> List.exists (fun field -> contains field.Type))

                definitionContains
                || (Map.tryFind typeId applicationTypes
                    |> Option.exists (fun application -> application.Arguments |> List.exists contains))
                || (Map.tryFind typeId generativeFixedArrays
                    |> Option.exists (fun array -> contains array.ElementTypeId))

        let containsGenerativeType = containsGenerativeTypeUnder Map.empty

        let invalidGenerativeTemplate (template: MirFunctionTemplate) =
            match template.GenerativeParameter with
            | None -> template.Function.ConcurrencyPrimitive = Some RuntimeHostEntry
            | Some marker ->
                let escapingCallableContainsMarker =
                    generativeTypeDefinitions
                    |> Map.exists (fun typeId definition ->
                        match definition.Kind with
                        | MirCallable contract when contract.Escaping -> containsGenerativeType marker Set.empty typeId
                        | MirCFunctionPointer _ -> containsGenerativeType marker Set.empty typeId
                        | _ -> false)

                let markerCount =
                    template.Parameters
                    |> List.filter (fun parameter -> parameter.TypeId = marker && parameter.Kind = ConcreteTypeKind)
                    |> List.length

                let carriers =
                    template.Function.Parameters
                    |> List.filter (fun parameter ->
                        parameter.Role = Ordinary
                        && containsGenerativeType marker Set.empty parameter.Type)

                let validSupport =
                    template.Function.Parameters
                    |> List.forall (fun parameter ->
                        not (containsGenerativeType marker Set.empty parameter.Type)
                        || parameter.Role = Ordinary
                        || (parameter.Role = UsingCapability && parameter.Mode = Look))

                let supportSubjects =
                    template.Function.Parameters
                    |> List.choose (fun parameter ->
                        if parameter.Role = UsingCapability && parameter.Mode = Look then
                            Some parameter.Type
                        else
                            None)
                    |> Set.ofList

                let validCarrierDisposition =
                    template.Function.Parameters
                    |> List.tryFindIndex (fun parameter ->
                        parameter.Role = Ordinary
                        && containsGenerativeType marker Set.empty parameter.Type)
                    |> Option.bind (fun index ->
                        template.Function.TakeFailureDispositions |> List.tryFind (fst >> (=) index))
                    |> Option.forall (fun (_, dispositions) ->
                        dispositions
                        |> List.forall (function
                            | Discharged _
                            | EnvironmentDischarged _
                            | Committed _
                            | Reclaimed _
                            | Invoked _ -> true
                            | Returned
                            | Transferred _ -> false))

                template.Function.ConcurrencyPrimitive <> Some RuntimeHostEntry
                || markerCount <> 1
                || carriers.Length <> 1
                || not validSupport
                || not validCarrierDisposition
                || escapingCallableContainsMarker
                || (template.Function.OwnerTypeId
                    |> Option.exists (containsGenerativeType marker Set.empty))
                || (carriers
                    |> List.exists (fun parameter ->
                        match Map.tryFind parameter.Type generativeTypeDefinitions with
                        | Some { Kind = MirCallable contract } ->
                            parameter.Role <> Ordinary
                            || parameter.Mode <> Take
                            || not contract.Scoped
                            || contract.Escaping
                            || contract.Invocation <> Take
                            || (contract.ParameterTypes
                                |> List.exists (containsGenerativeType marker Set.empty)
                                |> not)
                            || containsGenerativeType marker Set.empty contract.ResultType
                            || (contract.FailureType |> Option.exists (containsGenerativeType marker Set.empty))
                        | _ -> true))
                || containsGenerativeType marker Set.empty template.Function.ResultType
                || (template.Function.FailureType
                    |> Option.exists (containsGenerativeType marker Set.empty))
                || (template.Constraints
                    |> List.exists (fun constraint' ->
                        (containsGenerativeType marker Set.empty constraint'.Subject
                         || (constraint'.Arguments |> List.exists (containsGenerativeType marker Set.empty)))
                        && not (supportSubjects.Contains constraint'.Subject)))

        let scopedGenerativeTypes =
            [ yield! body.FunctionApplications |> List.choose _.GenerativeDomain
              yield! body.FunctionTemplates |> List.choose _.GenerativeParameter ]

        let generativeDomains = scopedGenerativeTypes |> List.distinct

        let occupiedGenerativeDomains =
            Set.unionMany
                [ typeIdentities |> Set.ofList
                  opaqueTypeIdentities |> Set.ofList
                  body.TypeApplications |> List.map _.TypeId |> Set.ofList
                  body.FixedArrays |> List.map _.TypeId |> Set.ofList
                  body.TypeConstructors |> List.map _.TypeId |> Set.ofList
                  body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList
                  BuiltinTypeIdentity.all
                  |> List.map (fst >> BuiltinTypes.id builtins)
                  |> Set.ofList ]

        let invalidEscapingGenerativeCallable =
            generativeTypeDefinitions
            |> Map.exists (fun typeId definition ->
                match definition.Kind with
                | MirCallable contract when contract.Escaping ->
                    generativeDomains
                    |> List.exists (fun domain -> containsGenerativeType domain Set.empty typeId)
                | MirCFunctionPointer _ ->
                    generativeDomains
                    |> List.exists (fun domain -> containsGenerativeType domain Set.empty typeId)
                | _ -> false)

        let invalidGenerativeCapture =
            let containsForbidden substitutions typeId =
                generativeDomains
                |> List.exists (fun domain -> containsGenerativeTypeUnder substitutions domain Set.empty typeId)

            let rec value substitutions (candidate: MirValue) =
                let nestedValue = value substitutions
                let many values = values |> List.exists nestedValue

                let nested =
                    match candidate.Kind with
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values, _)
                    | MirAtomicOperation(_, _, values)
                    | MirFloatOperation(_, values)
                    | MirIntegerNamed(_, values)
                    | MirFixedArrayValue values
                    | MirSumCase(_, _, values) -> many values
                    | MirCallableCall(callable, values) -> many (callable :: values)
                    | MirClosedThunk(_, captures, _, _, _)
                    | MirProduct(_, captures) -> captures |> List.map snd |> many
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _, _)
                    | MirAwait nested
                    | MirFixedArrayRepeat(nested, _) -> nestedValue nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | MirOpaquePack(implementer, nested)
                    | MirErasedPack(implementer, _, nested) ->
                        nestedValue nested || containsForbidden substitutions implementer
                    | _ -> false

                nested
                || (match candidate.Kind with
                    | MirClosedThunk(_, captures, _, _, _) ->
                        let canEscape =
                            Map.tryFind candidate.Type generativeTypeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract -> contract.Escaping
                                | MirCFunctionPointer _ -> true
                                | _ -> false)

                        canEscape
                        && (captures
                            |> List.exists (fun (_, capture) -> containsForbidden substitutions capture.Type))
                    | _ -> false)

            let instruction substitutions =
                function
                | MirSnapshotLocal(_, candidate)
                | (MirInitializeLocal(_, candidate) | MirStoreLocal(_, candidate))
                | MirStoreField(_, _, candidate)
                | MirEvaluate candidate -> value substitutions candidate
                | _ -> false

            let terminator substitutions =
                let nestedValue = value substitutions
                let many values = values |> List.exists nestedValue

                function
                | Some(MirReturn candidate)
                | Some(MirFail candidate)
                | Some(MirBranch(candidate, _, _))
                | Some(MirTryResult(candidate, _, _, _, _)) -> nestedValue candidate
                | Some(MirInvoke(_, values, _, _))
                | Some(MirInvokeNoPanic(_, values, _))
                | Some(MirInvokePanic(_, values, _, _))
                | Some(MirInvokeFailurePanic(_, values, _, _, _))
                | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                | Some(MirBoxCreate(_, _, values, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> many values
                | Some(MirCallableInvoke(callable, values, _, _, _)) -> many (callable :: values)
                | Some(MirListReserve(left, right, _, _))
                | Some(MirSystemListReserve(left, right, _, _))
                | Some(MirSmallListAdd(left, right, _, _))
                | Some(MirCheckedBinary(left, _, right, _, _, _)) -> many [ left; right ]
                | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                    many ([ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList))
                | Some(MirSmallListSet(first, second, third, _, _)) -> many [ first; second; third ]
                | Some(MirCheckedRefCount(_, candidate, _, _, _)) -> nestedValue candidate
                | _ -> false

            let functionEscapes substitutions (function': MirFunction) =
                function'.Blocks
                |> List.exists (fun block ->
                    (block.Instructions |> List.exists (instruction substitutions))
                    || terminator substitutions block.Terminator)

            (body.Functions @ (body.FunctionTemplates |> List.map _.Function)
             |> List.exists (functionEscapes Map.empty))
            || (body.FunctionApplications
                |> List.exists (fun application ->
                    match Map.tryFind application.TemplateFunctionId functionTemplates with
                    | Some template when template.Parameters.Length = application.Arguments.Length ->
                        let substitutions =
                            List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                            |> Map.ofList

                        functionEscapes substitutions template.Function
                    | _ -> false))

        let associatedSlots =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes |> List.map (fun (slot, _) -> slot, interface'))
            |> Map.ofList

        // Associated Item/Error of an instantiated adapter is covered by that
        // adapter template's generic Iterator conformance. Requiring only the
        // exact instantiated triple rejects MapIterator[Counter, ...].Item even
        // though conform MapIterator[I, ...] to Iterator already supplies it.
        let associatedConstraintCovered subject interfaceId arguments =
            match Map.tryFind subject applicationTypes with
            | None -> false
            | Some application ->
                body.Conformances
                |> List.exists (fun conformance ->
                    conformance.InterfaceId = interfaceId
                    && conformance.InterfaceArguments = arguments
                    && (conformance.TargetTypeId = application.TemplateTypeId
                        || (match Map.tryFind conformance.TargetTypeId applicationTypes with
                            | Some targetApplication -> targetApplication.TemplateTypeId = application.TemplateTypeId
                            | None -> false)))

        let associatedConstraints =
            (body.FunctionTemplates
             |> List.collect _.Constraints
             |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (body.TypeTemplates
               |> List.collect _.Constraints
               |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (body.Interfaces
               |> List.collect (fun interface' ->
                   [ yield interface'.SelfTypeId, interface'.InterfaceId, (interface'.Parameters |> List.map _.TypeId)
                     yield!
                         interface'.Constraints
                         |> List.map (fun constraint' ->
                             constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments)
                     yield!
                         interface'.Methods
                         |> List.collect _.Constraints
                         |> List.map (fun constraint' ->
                             constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments) ]))
            @ (body.Conformances
               |> List.collect _.Constraints
               |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (body.Conformances
               |> List.map (fun conformance ->
                   conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments))
            |> Set.ofList

        let interfaceMethodTemplates =
            body.Interfaces
            |> List.collect _.Methods
            |> List.map (fun method' -> method'.FunctionId, method')
            |> Map.ofList

        let rec isAllocatorImplementation visiting typeId =
            if typeId = builtins.Allocator then
                true
            elif Set.contains typeId visiting then
                false
            else
                body.Types
                |> List.tryFind (fun definition -> definition.TypeId = typeId)
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOpaque representation -> isAllocatorImplementation (Set.add typeId visiting) representation
                    | _ -> false)

        invalidTypeIdentities
        || (body.Conformances
            |> List.exists (fun conformance ->
                conformance.MethodBindings
                |> List.exists (fun { Slot = slot; Target = target } ->
                    body.FunctionApplications
                    |> List.tryFind (fun application -> application.FunctionId = target)
                    |> Option.exists (fun application -> not (validRecipe conformance slot application)))))
        || invalidConcreteApplications
        || ((expectedPhase <> SemanticGeneric && expectedPhase <> Instantiated)
            && not body.TypeConstructors.IsEmpty)
        || (body.TypeConstructors |> List.map _.TypeId |> Set.ofList |> Set.count)
           <> body.TypeConstructors.Length
        || (body.TypeConstructors
            |> List.exists (fun constructor ->
                constructor.Arguments.IsEmpty
                || Map.containsKey constructor.TemplateTypeId associatedSlots
                || constructor.Arguments |> List.forall Option.isSome))
        || (expectedPhase <> SemanticGeneric
            && (not body.FunctionTemplates.IsEmpty
                || (expectedPhase <> Instantiated && not body.FunctionApplications.IsEmpty)))
        || typeTemplates.Count <> body.TypeTemplates.Length
        || functionTemplates.Count <> body.FunctionTemplates.Length
        || (body.FunctionTemplates |> List.exists invalidGenerativeTemplate)
        || not (ScopedRuntimeDomain.areFresh scopedGenerativeTypes)
        || invalidEscapingGenerativeCallable
        || invalidGenerativeCapture
        || (body.TypeApplications |> List.map _.TypeId |> Set.ofList |> Set.count)
           <> body.TypeApplications.Length
        || (body.TypeApplications
            |> List.map (fun application -> application.TemplateTypeId, application.Arguments)
            |> Set.ofList
            |> Set.count)
           <> body.TypeApplications.Length
        || (body.TypeApplications
            |> List.exists (fun application ->
                match Map.tryFind application.TemplateTypeId typeTemplates with
                | None when Map.containsKey application.TemplateTypeId associatedSlots ->
                    let interface' = associatedSlots[application.TemplateTypeId]

                    application.Arguments.Length <> interface'.Parameters.Length + 1
                    || (application.Concrete
                        && (application.Arguments
                            |> List.tryHead
                            |> Option.exists genericParameterTypes.Contains))
                    || Map.containsKey application.TypeId concreteTypes
                    || not application.FieldIds.IsEmpty
                    || not application.CaseIds.IsEmpty
                    || not (
                        associatedConstraints.Contains(
                            application.Arguments.Head,
                            interface'.InterfaceId,
                            application.Arguments.Tail
                        )
                        || associatedConstraintCovered
                            application.Arguments.Head
                            interface'.InterfaceId
                            application.Arguments.Tail
                    )
                | None when application.TemplateTypeId = builtins.Box ->
                    application.Arguments.Length <> 1
                    || application.Arguments.Head = builtins.Allocator
                    || not application.FieldIds.IsEmpty
                    || not application.CaseIds.IsEmpty
                | None when
                    application.TemplateTypeId = builtins.View
                    || application.TemplateTypeId = builtins.MutView
                    || application.TemplateTypeId = builtins.Span
                    || application.TemplateTypeId = builtins.MutableSpan
                    || application.TemplateTypeId = builtins.List
                    || application.TemplateTypeId = builtins.SmallListIterator
                    || application.TemplateTypeId = builtins.OwnedArray
                    || application.TemplateTypeId = builtins.Shared
                    || application.TemplateTypeId = builtins.Weak
                    || application.TemplateTypeId = builtins.Atomic
                    || application.TemplateTypeId = builtins.Ptr
                    || application.TemplateTypeId = builtins.MutPtr
                    || application.TemplateTypeId = builtins.NullablePtr
                    || application.TemplateTypeId = builtins.NullableMutPtr
                    || application.TemplateTypeId = builtins.Out
                    || application.TemplateTypeId = builtins.OutPtr
                    || application.TemplateTypeId = builtins.Uninit
                    ->
                    application.Arguments.Length <> 1
                    || not application.FieldIds.IsEmpty
                    || not application.CaseIds.IsEmpty
                | None when application.TemplateTypeId = builtins.SmallList ->
                    application.Arguments.Length <> 2
                    || (body.FixedArrays
                        |> List.tryFind (fun storage -> storage.TypeId = application.Arguments[1])
                        |> Option.forall (fun storage -> storage.ElementTypeId <> application.Arguments[0]))
                    || not application.FieldIds.IsEmpty
                    || not application.CaseIds.IsEmpty
                | None when
                    body.Interfaces
                    |> List.exists (fun interface' -> interface'.SelfTypeId = application.TemplateTypeId)
                    ->
                    application.Arguments.IsEmpty
                    || not application.FieldIds.IsEmpty
                    || not application.CaseIds.IsEmpty
                | None when
                    [ yield! body.TypeTemplates |> List.collect _.Parameters
                      yield! body.FunctionTemplates |> List.collect _.Parameters
                      yield! body.Conformances |> List.collect _.Parameters
                      yield!
                          body.Interfaces
                          |> List.collect (fun interface' ->
                              interface'.Parameters @ (interface'.Methods |> List.collect _.Parameters)) ]
                    |> List.exists (fun parameter -> parameter.TypeId = application.TemplateTypeId)
                    ->
                    application.Arguments.IsEmpty
                    || not application.FieldIds.IsEmpty
                    || not application.CaseIds.IsEmpty
                | None -> true
                | Some template ->
                    let fields =
                        template.Definition.Fields
                        @ (template.Definition.Cases |> List.collect _.Fields)
                        |> List.map _.FieldId

                    application.Arguments.Length <> template.Parameters.Length
                    || List.contains builtins.Allocator application.Arguments
                    || not (validMapping fields application.FieldIds)
                    || not (validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds)))
        || (body.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count)
           <> body.FunctionApplications.Length
        || (body.FunctionApplications
            |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
            |> Set.ofList
            |> Set.count)
           <> body.FunctionApplications.Length
        || (body.FunctionApplications
            |> List.exists (fun application ->
                match
                    Map.tryFind application.TemplateFunctionId functionTemplates,
                    Map.tryFind application.TemplateFunctionId interfaceMethodTemplates
                with
                | None, Some method' ->
                    application.Arguments.Length <> method'.Parameters.Length
                    || application.Effects <> method'.Effects
                    || application.Blocking <> method'.Blocking
                    || application.GenerativeDomain.IsSome
                    || not application.LocalIds.IsEmpty
                | Some template, _ ->
                    let allocatorArgumentsAdmitted =
                        application.Arguments.Length = template.Parameters.Length
                        && (List.zip template.Parameters application.Arguments
                            |> List.forall (fun (parameter, argument) ->
                                not (isAllocatorImplementation Set.empty argument)
                                || ((template.Constraints
                                     |> List.exists (fun constraint' ->
                                         constraint'.Subject = parameter.TypeId
                                         && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                         && constraint'.Arguments.IsEmpty))
                                    && (template.Function.Parameters
                                        |> List.exists (fun functionParameter ->
                                            functionParameter.Type = parameter.TypeId
                                            && functionParameter.Role = StorageDestination)))))

                    let generativeIndex =
                        template.GenerativeParameter
                        |> Option.bind (fun marker ->
                            template.Parameters
                            |> List.map _.TypeId
                            |> ScopedRuntimeDomain.tryMarkerIndex marker)

                    let generativeArgumentsInvalid =
                        match generativeIndex, application.GenerativeDomain with
                        | None, None -> false
                        | Some markerIndex, Some _ ->
                            application.Arguments
                            |> List.indexed
                            |> List.exists (fun (index, argument) ->
                                index <> markerIndex
                                && (generativeDomains
                                    |> List.exists (fun domain -> containsGenerativeType domain Set.empty argument)))
                        | _ -> true

                    let applicationMatches =
                        ScopedRuntimeDomain.applicationMatches
                            generativeIndex
                            application.Arguments
                            application.GenerativeDomain

                    let domainOccupied =
                        application.GenerativeDomain |> Option.exists occupiedGenerativeDomains.Contains

                    let sourceLocalsUnique =
                        (application.LocalIds |> List.map fst |> Set.ofList |> Set.count) = application.LocalIds.Length

                    let targetLocalsUnique =
                        (application.LocalIds |> List.map snd |> Set.ofList |> Set.count) = application.LocalIds.Length

                    let invalid =
                        application.Arguments.Length <> template.Parameters.Length
                        || application.Effects <> template.Function.Effects
                        || application.Blocking <> template.Function.Blocking
                        || not applicationMatches
                        || generativeArgumentsInvalid
                        || domainOccupied
                        || not allocatorArgumentsAdmitted
                        || not sourceLocalsUnique
                        || not targetLocalsUnique

                    invalid
                | None, None when
                    expectedPhase = Instantiated
                    && not application.Concrete
                    && application.GenerativeDomain.IsNone
                    && (body.Conformances
                        |> List.exists (fun conformance ->
                            conformance.MethodBindings
                            |> List.exists (fun { Slot = slot; Target = target } ->
                                target = application.FunctionId && validRecipe conformance slot application)))
                    && not (
                        body.Functions
                        |> List.exists (fun function' -> function'.FunctionId = application.FunctionId)
                    )
                    ->
                    false
                | None, None when
                    expectedPhase = Instantiated
                    && (body.Functions
                        |> List.exists (fun function' -> function'.FunctionId = application.FunctionId))
                    ->
                    false
                | None, None -> true))


    let effectiveMethodRelations selected (method': MirInterfaceMethod) =
        RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
        |> Result.toOption

    let invalidConformanceTarget
        checkWork
        (facts: MirDispatchFacts)
        (callerDefault: TypeId -> bool)
        associated
        (method': MirInterfaceMethod)
        substitution
        target
        =
        let body = facts.Types.Body
        let typeDefinitions = facts.Types.Definitions
        let functionsById = facts.Types.Functions
        let signatures = facts.Types.Signatures
        let functionRoles = facts.Calls.FunctionRoles
        let functionDispositions = facts.Calls.FunctionDispositions
        let functionRelations = facts.Calls.FunctionRelations

        let substituteType =
            MirMaterialization.substituteWithCatalog checkWork facts.Substitution

        let associatedProjectionArguments =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes
                |> List.map (fun (slot, _) ->
                    slot, interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)))
            |> Map.ofList

        let sameDefaultType expected actual =
            expected = actual
            || (Map.tryFind expected facts.Types.TypeApplications
                |> Option.exists (fun application ->
                    (actual = application.TemplateTypeId
                     && Map.tryFind application.TemplateTypeId associatedProjectionArguments = Some(
                         application.Arguments
                     ))
                    || Map.tryFind application.TemplateTypeId substitution = Some actual))

        let sameDefaultFailure expected actual =
            match expected, actual with
            | None, None -> true
            | Some expected, Some actual -> sameDefaultType expected actual
            | _ -> false

        let typesMatch (expected: TypeId list) (actual: TypeId list) =
            expected.Length = actual.Length && List.forall2 sameDefaultType expected actual

        let effectFunctionSafe = effectFunctionSafe facts.Types facts.Calls
        let functionNonBlocking = functionNonBlocking facts.Types facts.Calls
        let functionExitSafe = functionExitSafe facts.Types facts.Calls

        // CONFREF1's one member rule (RelationDescriptor.refinesConformanceSlot) with P6's
        // classification: a transfer from a target input that holds no view is not compared;
        // an input of an unknown target, or of a template target whose type is a type
        // parameter, is compared.
        let classifier =
            MirParameterPassing.borrowClassifier
                facts.Types.Builtins.StringView
                (MirFacts.typeParameters body).Contains
                typeDefinitions
                facts.Types.FixedArrays

        // A target's receiver, parameter and result types: an owned body's, or an imported
        // member's (a source-free conformance's member is an import whose types BKI202 admitted).
        let targetShape target =
            match Map.tryFind target functionsById with
            | Some(targetFunction: MirFunction) ->
                Some(
                    targetFunction.HasReceiver,
                    targetFunction.Parameters |> List.map _.Type,
                    targetFunction.ResultType
                )
            | None ->
                Map.tryFind target facts.Types.Imports
                |> Option.map (fun (imported: MirImportedFunction) ->
                    imported.HasReceiver, imported.ParameterTypes, imported.ResultType)

        // Writability of a target's result place, for kind-for-kind refinement (FN3 stage 2):
        // an owned body's or an imported member's result type, as targetShape reads it.
        let targetWritable target =
            match targetShape target with
            | Some(_, _, resultType) -> BodylessReading.writableResultPlace classifier.BorrowShape resultType
            | None -> fun _ -> false

        let invalidSpecializedTarget target =
            (Map.tryFind target functionRoles <> Some method'.ParameterRoles
             || Map.tryFind target functionDispositions
                <> Some(
                    method'.TakeFailureDispositions
                    |> List.map (fun (index, values) ->
                        index,
                        values
                        |> List.map (function
                            | Transferred typeId -> Transferred(substituteType substitution typeId)
                            | value -> value))
                )
             || (not (facts.UnavailableRelations.Contains target)
                 && effectiveMethodRelations associated method'
                    |> Option.bind (fun published ->
                        let inMemberForm expected =
                            match Map.tryFind target functionsById with
                            | Some targetFunction when method'.HasReceiver && not targetFunction.HasReceiver ->
                                RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                            | _ -> Some expected

                        // BA11 (BORROW-PRECISION-001 T4.1): the slot's completion at this
                        // conformance, re-derived here from the target's own types in the slot's
                        // coordinates (MirFacts.slotCallRelationsFor, the one function P6, BKI202
                        // and every caller through the slot read), never taken from P6.
                        let completed =
                            match targetShape target with
                            | Some(_, parameterTypes, resultType) ->
                                MirFacts.slotCallRelationsFor
                                    facts.Types.Builtins
                                    (MirFacts.typeParameters body).Contains
                                    typeDefinitions
                                    facts.Types.FixedArrays
                                    method'.HasReceiver
                                    method'.ParameterModes
                                    parameterTypes
                                    resultType
                                    published
                            | None -> published

                        Option.map2
                            (fun expected completed -> expected, completed)
                            (inMemberForm published)
                            (inMemberForm completed))
                    |> Option.forall (fun (expected, completed) ->
                        // CONFREF1's member rule as P6 and BKI202 apply it
                        // (RelationDescriptor.refinesConformanceSlot): an empty slot reading
                        // admits only the Owned facts the member's body infers (Map's default
                        // moves take-self into MapIterator.Source, a field the generic slot cannot
                        // name), and a slot that describes no result path is also met by its BA11
                        // completion; every other fact is compared.
                        let shape = targetShape target

                        let hasReceiver =
                            method'.HasReceiver
                            && (Map.tryFind target functionsById
                                |> Option.forall (fun targetFunction -> targetFunction.HasReceiver))

                        Map.tryFind target functionRelations
                        |> Option.exists (
                            RelationDescriptor.refinesConformanceSlot
                                (BoundarySignature.create hasReceiver None method'.ParameterModes)
                                (shape |> Option.exists (fun (targetHasReceiver, _, _) -> targetHasReceiver))
                                (shape |> Option.map (fun (_, types, _) -> types) |> Option.defaultValue [])
                                classifier.HoldsNoView
                                callerDefault
                                // Unstated: the slot states no result fact (CO-R143), as
                                // P6 reads it (MirSummaryScheduler.slotUnstated).
                                (not (
                                    RelationDescriptor.describesResult (RelationDescriptor.relations method'.Relations)
                                 )
                                 && method'.RelationApplications.IsEmpty)
                                (targetWritable target)
                                expected
                                completed
                        )
                        |> not))
             || ((method'.Pure || method'.NoAlloc)
                 && not (effectFunctionSafe method'.Pure Set.empty target))
             || (method'.NonBlocking && not (functionNonBlocking Set.empty target))
             || (method'.NoPanic && not (functionExitSafe true false Set.empty target))
             || (method'.NoTrap && not (functionExitSafe false true Set.empty target))
             || (match Map.tryFind target signatures with
                 | Some(modes, parameters, result, failure) ->
                     let expectedFailure =
                         method'.FailureType |> Option.map (substituteType substitution)

                     modes <> method'.ParameterModes
                     || not (typesMatch (method'.ParameterTypes |> List.map (substituteType substitution)) parameters)
                     || not (sameDefaultType (substituteType substitution method'.ResultType) result)
                     || (not (sameDefaultFailure expectedFailure failure)
                         && not (
                             failure.IsNone
                             && expectedFailure
                                |> Option.exists (fun typeId ->
                                    Map.tryFind typeId typeDefinitions
                                    |> Option.exists (fun definition ->
                                        Map.tryFind NeverType body.AuthenticatedTypes = Some typeId
                                        && definition.Kind = MirUnion
                                        && definition.Cases.IsEmpty))
                         ))
                 | None ->
                     facts.Types.ExpectedPhase <> Instantiated
                     || not (
                         body.FunctionApplications
                         |> List.exists (fun application ->
                             application.TemplateFunctionId = target
                             && (Map.containsKey application.FunctionId functionsById
                                 || Map.containsKey application.FunctionId signatures))
                     )))


        // Instantiated MIR keeps generic conformance bindings after
        // FunctionTemplates are wiped. Residual template ids have no
        // Instantiated roles/signatures; each specialized application is
        // the executable witness. Missing every witness, or a bad witness,
        // still fails.
        let residualInstantiatedTemplate =
            facts.Types.ExpectedPhase = Instantiated
            && not (Map.containsKey target functionsById)
            && not (Map.containsKey target signatures)

        if residualInstantiatedTemplate then
            let witnesses =
                body.FunctionApplications
                |> List.filter (fun application ->
                    application.TemplateFunctionId = target
                    && application.Concrete
                    && (Map.containsKey application.FunctionId functionsById
                        || Map.containsKey application.FunctionId signatures))

            witnesses.IsEmpty
            || (witnesses
                |> List.exists (fun application -> invalidSpecializedTarget application.FunctionId))
        else
            invalidSpecializedTarget target

    let invalidConcreteInterfaceTarget
        checkWork
        (facts: MirDispatchFacts)
        (callerDefault: TypeId -> bool)
        subject
        interfaceId
        slot
        interfaceArguments
        =
        let body = facts.Types.Body
        let expectedPhase = facts.Types.ExpectedPhase
        let opaqueTypes = facts.OpaqueTypes
        let interfaceMethods = facts.InterfaceMethods
        let functionApplicationsById = facts.Types.FunctionApplications
        let exactConformance = exactConformance facts.Types

        let substituteType =
            MirMaterialization.substituteWithCatalog checkWork facts.Substitution

        if
            expectedPhase <> Instantiated
            || (body.ErasedInterfaces |> List.exists (fun erased -> erased.TypeId = subject))
        then
            false
        else
            let implementer = Map.tryFind subject opaqueTypes |> Option.defaultValue subject

            match
                selectInterfaceMethod interfaceMethods functionApplicationsById slot,
                exactConformance implementer interfaceId interfaceArguments
            with
            | Some((owner, interface', method'), methodArguments), Some(conformance, bindings) when
                owner = interfaceId
                && interface'.Parameters.Length = interfaceArguments.Length
                && method'.Parameters.Length = methodArguments.Length
                && interface'.AssociatedTypes.Length = conformance.AssociatedTypes.Length
                ->
                match conformance.MethodBindings |> List.tryFind (_.Slot >> (=) method'.FunctionId) with
                | None -> true
                | Some { Target = target } ->
                    match
                        MirMaterialization.resolveAppliedConformanceTarget
                            body
                            substituteType
                            conformance
                            bindings
                            method'
                            methodArguments
                            target
                    with
                    | Error _ -> true
                    | Ok resolved ->
                        let selectedAssociated =
                            conformance.AssociatedTypes |> List.map (substituteType bindings)

                        let associatedProjections =
                            interface'.AssociatedTypes
                            |> List.map fst
                            |> List.zip selectedAssociated
                            |> List.collect (fun (selected, slot) ->
                                let genericArguments =
                                    interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)

                                let projections =
                                    facts.Types.TypeApplications
                                    |> Map.toList
                                    |> List.choose (fun (_, application) ->
                                        if
                                            application.TemplateTypeId = slot
                                            && (application.Arguments = genericArguments
                                                || application.Arguments = implementer :: interfaceArguments)
                                        then
                                            Some(application.TypeId, selected)
                                        else
                                            None)

                                (slot, selected) :: projections)

                        let substitution =
                            [ yield interface'.SelfTypeId, implementer
                              yield! List.zip (interface'.Parameters |> List.map _.TypeId) interfaceArguments
                              yield! List.zip (method'.Parameters |> List.map _.TypeId) methodArguments
                              yield! associatedProjections ]
                            |> Map.ofList

                        invalidConformanceTarget
                            checkWork
                            facts
                            callerDefault
                            conformance.AssociatedRelations
                            method'
                            substitution
                            resolved
            | _ -> true


    let rec validBoundaryPath (boundaryTypes: MirBoundaryTypeFacts) typeId path =
        match path, boundaryDefinition boundaryTypes typeId with
        | [], _ -> true
        | name :: rest, Some definition ->
            match definition.Kind with
            | MirView payload
            | MirMutView payload when payload <> typeId -> validBoundaryPath boundaryTypes payload path
            | MirStruct
            | MirViewStruct
            | MirTuple _
            | MirOpaque _ ->
                definition.Fields
                |> List.tryFind (fun field -> field.Name = name)
                |> Option.exists (fun field -> validBoundaryPath boundaryTypes field.Type rest)
            | MirUnion
            | MirFailureSet _
            | MirEnum
            | MirFlagsEnum ->
                definition.Cases
                |> List.tryFind (fun case -> case.Name = name)
                |> Option.exists (fun case ->
                    if case.Fields.Length = 1 then
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                            validBoundaryPath boundaryTypes case.Fields.Head.Type fieldRest
                        | _ -> validBoundaryPath boundaryTypes case.Fields.Head.Type rest
                    else
                        match rest with
                        | [] -> true
                        | fieldName :: fieldRest ->
                            case.Fields
                            |> List.tryFind (fun field -> field.Name = fieldName)
                            |> Option.exists (fun field -> validBoundaryPath boundaryTypes field.Type fieldRest))
            | _ -> false
        | _ -> false

    let validBoundaryDescriptor
        (boundaryTypes: MirBoundaryTypeFacts)
        hasReceiver
        parameterTypes
        resultType
        (failureType: TypeId option)
        descriptor
        =
        let offset = if hasReceiver then 1 else 0

        let rootType exitType place =
            match place.Root with
            | ReceiverRoot when hasReceiver -> List.tryHead parameterTypes
            | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) parameterTypes
            | ResultRoot -> exitType
            | _ -> None

        let valid exitType relation =
            RelationDescriptor.places relation
            |> List.forall (fun place ->
                rootType exitType place
                |> Option.exists (fun typeId -> validBoundaryPath boundaryTypes typeId place.Path))

        // Decision FR1: a failure fact's ResultRoot is the failure payload, so its paths
        // resolve in the failure type; a function without one states no failure fact.
        descriptor
        |> RelationDescriptor.relations
        |> List.forall (function
            | FailureRelation inner -> failureType.IsSome && valid failureType inner
            | relation -> valid (Some resultType) relation)

    let private validAccessSummary
        (boundaryTypes: MirBoundaryTypeFacts)
        (undetermined: TypeId -> bool)
        hasReceiver
        parameterModes
        parameterTypes
        summary
        =
        let offset = if hasReceiver then 1 else 0

        let root place =
            match place.Root with
            | ReceiverRoot when hasReceiver -> List.tryHead parameterModes, List.tryHead parameterTypes
            | ParameterRoot index when index >= 0 ->
                List.tryItem (index + offset) parameterModes, List.tryItem (index + offset) parameterTypes
            | _ -> None, None

        let accesses = AccessSummary.accesses summary

        // A Look parameter may carry a Change when it is a directly held write token
        // (OD2b) or, in a generic body, when its type may become one (`undetermined`: a
        // type parameter or an associated type; AccessSummary.instantiate).
        let lendsWrite typeId =
            undetermined typeId
            || boundaryDefinition boundaryTypes typeId
               |> Option.exists MirParameterPassing.writeTokenDefinition

        parameterModes.Length = parameterTypes.Length
        && accesses = (accesses |> AccessSummary.create |> AccessSummary.accesses)
        && (accesses
            |> List.forall (fun access ->
                match root access.Target with
                | Some mode, Some typeId when validBoundaryPath boundaryTypes typeId access.Target.Path ->
                    AccessSummary.admits (lendsWrite typeId) mode access.AccessKind
                | _ -> false))

    let invalidAccessMetadata
        (body: UncheckedMir)
        (effectiveFunctions: MirFunction list)
        (boundaryTypes: MirBoundaryTypeFacts)
        (undetermined: TypeId -> bool)
        =
        (effectiveFunctions
         |> List.exists (fun function' ->
             validAccessSummary
                 boundaryTypes
                 undetermined
                 function'.HasReceiver
                 (function'.Parameters |> List.map _.Mode)
                 (function'.Parameters |> List.map _.Type)
                 function'.AccessSummary
             |> not))
        || (body.ImportedFunctions
            |> List.exists (fun function' ->
                validAccessSummary
                    boundaryTypes
                    undetermined
                    function'.HasReceiver
                    function'.ParameterModes
                    function'.ParameterTypes
                    function'.AccessSummary
                |> not))
        || (body.Interfaces
            |> List.collect _.Methods
            |> List.exists (fun method' ->
                validAccessSummary
                    boundaryTypes
                    undetermined
                    method'.HasReceiver
                    method'.ParameterModes
                    method'.ParameterTypes
                    method'.AccessSummary
                |> not))


    // Each unsafe origin is consumed at most once. Exact source-point matches take
    // precedence over containing ranges; candidate order stays the source traversal's.
    let invalidSourceMetadata
        (structureFor: MirFunction -> MirFunctionStructure)
        (sourceMetadataFor: UncheckedMir -> SourceMetadata)
        expectedPhase
        (body: UncheckedMir)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (functionsById: Map<FunctionId, MirFunction>)
        (importedFunctionsById: Map<FunctionId, MirImportedFunction>)
        =
        let authenticSourceMap =
            match body.SourceMapProof with
            | SourceMapProof(blocks, locals, points, unsafeEvidence, unsafeCalls, functions, localOrigins) ->
                blocks = body.SourceBlocks
                && locals = body.SourceLocals
                && points = body.SourcePoints
                && unsafeEvidence = body.UnsafeEvidence
                && unsafeCalls = body.UnsafeCalls
                && functions = body.FunctionOrigins
                && localOrigins = body.LocalOrigins

        let actualUnsafeEvidence =
            (body.FunctionTemplates |> List.map _.Function) @ body.Functions
            |> List.collect (fun function' ->
                (structureFor function').SourceObservations.Value
                |> fst
                |> List.map (fun (block, index, evidence) -> function'.FunctionId, block, index, evidence))

        let sourceMetadata = sourceMetadataFor body
        let sourcePointOrigins = sourceMetadata.PointOrigins


        let validUnsafeEvidenceSites =
            expectedPhase <> SemanticGeneric
            || (actualUnsafeEvidence
                |> List.forall (fun (functionId, blockId, index, evidence) ->
                    match Map.tryFind (functionId, blockId, index) sourcePointOrigins.Value with
                    | Some points ->
                        points
                        |> List.exists (fun point ->
                            UnsafeSiteId.category evidence.Site = RawViewReconstruction
                            && UnsafeSiteId.range evidence.Site = point.Origin)
                    | _ -> false))

        let unsafeTarget =
            function
            | HirUnsafeFunction target ->
                Map.tryFind target functionsById
                |> Option.map _.UnsafeCallerObligation
                |> Option.orElseWith (fun () ->
                    Map.tryFind target importedFunctionsById |> Option.map _.UnsafeCallerObligation) = Some true
            | HirUnsafeCallable typeId ->
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = MirCallable contract } -> contract.UnsafeCallerObligation
                | _ -> false

        let remainingUnsafeOrigins =
            lazy
                body.UnsafeCalls
                |> List.groupBy (fun (functionId, site) -> functionId, site.Target)
                |> List.map (fun (key, sites) ->
                    key,
                    ResizeArray(
                        sites
                        |> List.map (snd >> _.Origin)
                        |> List.sortBy (fun origin -> origin.Start, origin.Length)
                    ))
                |> Map.ofList


        let containsOrigin outer inner =
            int64 outer.Start <= int64 inner.Start
            && int64 inner.Start + int64 inner.Length <= int64 outer.Start + int64 outer.Length

        let locateUnsafeCall functionId blockId index target =
            match
                Map.tryFind (functionId, target) remainingUnsafeOrigins.Value,
                Map.tryFind (functionId, blockId, index) sourcePointOrigins.Value
            with
            | Some origins, Some points ->
                (origins
                 |> Seq.tryFindIndex (fun origin -> points |> List.exists (fun point -> point.Origin = origin))
                 |> Option.orElseWith (fun () ->
                     origins
                     |> Seq.tryFindIndex (fun origin ->
                         points
                         |> List.exists (fun point ->
                             containsOrigin point.Origin origin || containsOrigin origin point.Origin))))
                |> Option.map (fun originIndex ->
                    let origin = origins[originIndex]
                    origins.RemoveAt originIndex
                    functionId, target, origin)
            | _ -> None

        let actualUnsafeCallLocations =
            lazy
                (body.FunctionTemplates |> List.map _.Function) @ body.Functions
                |> List.collect (fun function' ->
                    (structureFor function').SourceObservations.Value
                    |> snd
                    |> List.filter (fun (_, _, target) -> unsafeTarget target)
                    |> List.map (fun (block, index, target) ->
                        locateUnsafeCall function'.FunctionId block index target))


        let actualUnsafeCalls =
            lazy
                actualUnsafeCallLocations.Value
                |> List.choose id
                |> List.countBy id
                |> Map.ofList


        let expectedUnsafeCalls =
            lazy
                body.UnsafeCalls
                |> List.map (fun (functionId, site) -> functionId, site.Target, site.Origin)
                |> List.countBy id
                |> Map.ofList


        let validUnsafeCalls =
            expectedPhase <> SemanticGeneric
            || (actualUnsafeCallLocations.Value |> List.forall Option.isSome
                && actualUnsafeCalls.Value = expectedUnsafeCalls.Value
                && (body.UnsafeCalls
                    |> List.forall (fun (_, site) ->
                        site.Origin.Start >= 0
                        && site.Origin.Length >= 0
                        && not (System.String.IsNullOrWhiteSpace site.Reason))))

        let sourceFunctions =
            lazy
                body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList


        [ "unauthenticated source map", not authenticSourceMap
          "unsafe evidence differs from authenticated source", actualUnsafeEvidence <> body.UnsafeEvidence
          "unsafe reconstruction evidence does not match source site", not validUnsafeEvidenceSites
          "unsafe call evidence differs from authenticated source", not validUnsafeCalls
          yield! sourceMetadata.OriginChecks
          "wrong semantic function origin domain",
          (expectedPhase = SemanticGeneric
           && sourceMetadata.OriginDomain <> (sourceFunctions.Value |> Map.keys |> Set.ofSeq))
          yield! sourceMetadata.EntryChecks ]
        |> List.tryPick (fun (problem, invalid) -> if invalid then Some problem else None)


    let invalidCleanupRoles (types: MirTypeFacts) =
        let expectedPhase = types.ExpectedPhase
        let body = types.Body
        let effectiveFunctions = types.EffectiveFunctions
        let validTypes = types.ValidTypes

        let isMustDrop = types.RequiresCleanup

        let importedCleanup = importedCleanup types.Builtins types.Imports

        let cleanupRoleFunctions =
            if expectedPhase = SemanticGeneric then
                body.Functions @ (body.FunctionTemplates |> List.map _.Function)
            else
                effectiveFunctions

        let badLocalCleanupOwners =
            if expectedPhase = SemanticGeneric then
                cleanupRoleFunctions
                |> List.filter (fun function' ->
                    function'.IsCleanup
                    && (function'.OwnerTypeId |> Option.exists (isMustDrop) |> not))
            else
                []

        let duplicateLocalCleanupOwners =
            cleanupRoleFunctions
            |> List.filter _.IsCleanup
            |> List.choose _.OwnerTypeId
            |> List.countBy id
            |> List.filter (snd >> (<>) 1)

        let invalidCleanupRoles =
            not badLocalCleanupOwners.IsEmpty
            || not duplicateLocalCleanupOwners.IsEmpty
            || (body.ImportedFunctions
                |> List.exists (fun imported ->
                    imported.IsCleanup
                    && (imported.OwnerTypeId
                        |> Option.forall (fun owner ->
                            not (validTypes.Contains owner)
                            || not (isMustDrop owner)
                            || not (importedCleanup owner imported.FunctionId)))))
            || (body.ImportedFunctions
                |> List.filter _.IsCleanup
                |> List.choose _.OwnerTypeId
                |> List.countBy id
                |> List.exists (fun (_, count) -> count <> 1))

        invalidCleanupRoles


    let hiddenMetadata
        (types: MirTypeFacts)
        (effectiveTypes: MirTypeDefinition list)
        (interfacesById: Map<InterfaceId, MirInterface>)
        (opaqueTypes: Map<TypeId, TypeId>)
        =
        let body = types.Body
        let expectedPhase = types.ExpectedPhase
        let typeDefinitions = types.Definitions
        let fixedArrays = types.FixedArrays
        let constructors = types.Constructors
        let effectiveFunctions = types.EffectiveFunctions
        let validTypes = types.ValidTypes

        let isMustDrop = types.RequiresCleanup

        let invalidOpaqueMetadata =
            let ordinarySignatures =
                body.Functions
                |> List.map (fun (function': MirFunction) ->
                    function'.FunctionId,
                    (function'.Parameters |> List.map _.Mode,
                     function'.Parameters |> List.map _.Type,
                     function'.ResultType,
                     function'.FailureType))
                |> Map.ofList

            let opaqueReason (opaque: MirOpaqueInterface) =
                match
                    Map.tryFind opaque.InterfaceId interfacesById, Map.tryFind opaque.FunctionId ordinarySignatures
                with
                | Some interface', Some(_, _, resultType, _) ->
                    if opaque.InterfaceArguments.Length <> interface'.Parameters.Length then
                        Some "interface argument arity"
                    elif not interface'.AssociatedTypes.IsEmpty then
                        Some "associated types on opaque interface"
                    elif not interface'.AssociatedConsts.IsEmpty then
                        Some "associated consts on opaque interface"
                    elif not interface'.AssociatedRelations.IsEmpty then
                        Some "associated relations on opaque interface"
                    elif opaque.InterfaceArguments |> List.exists (validTypes.Contains >> not) then
                        Some "invalid interface argument type"
                    elif not (validTypes.Contains opaque.ImplementerTypeId) then
                        Some $"missing implementer #{TypeId.value opaque.ImplementerTypeId}"
                    elif opaque.ImplementerTypeId = opaque.TypeId then
                        Some "implementer is the opaque type"
                    elif isMustDrop opaque.ImplementerTypeId then
                        Some "MustDrop implementer"
                    elif
                        Map.tryFind opaque.ImplementerTypeId typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirBox _
                            | MirList _
                            | MirShared _ -> true
                            | _ -> false)
                    then
                        Some "box/list/shared implementer"
                    elif resultType <> opaque.TypeId then
                        if expectedPhase = Instantiated && resultType = opaque.ImplementerTypeId then
                            None
                        else
                            Some $"owner result #{TypeId.value resultType} is not opaque #{TypeId.value opaque.TypeId}"
                    elif
                        not (
                            body.Conformances
                            |> List.exists (fun conformance ->
                                conformance.TargetTypeId = opaque.ImplementerTypeId
                                && conformance.InterfaceId = opaque.InterfaceId
                                && conformance.InterfaceArguments = opaque.InterfaceArguments)
                        )
                    then
                        Some "missing implementer conformance"
                    else
                        None
                | Some _, None -> Some $"opaque owner function #{FunctionId.value opaque.FunctionId} is missing"
                | None, _ -> Some $"opaque interface #{InterfaceId.value opaque.InterfaceId} is missing"

            if opaqueTypes.Count <> body.OpaqueInterfaces.Length then
                Some "duplicate opaque type identities"
            else
                body.OpaqueInterfaces |> List.tryPick opaqueReason

        let rec opaquePacks (value: MirValue) =
            let many values = values |> List.collect opaquePacks

            match value.Kind with
            | MirOpaquePack(_, nested) -> value.Type :: opaquePacks nested
            | MirErasedPack(_, _, nested) -> opaquePacks nested
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirSumCase(_, _, values) -> many values
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _, _) -> opaquePacks nested
            | MirBinary(left, _, right) -> opaquePacks left @ opaquePacks right
            | MirProduct(_, fields) -> fields |> List.collect (snd >> opaquePacks)
            | MirFixedArrayValue values -> many values
            | MirFixedArrayRepeat(value, _) -> opaquePacks value
            | _ -> []

        let invalidOpaquePackOrigins =
            let empty value = opaquePacks value |> List.isEmpty

            let validTerminator functionId =
                let ownsOpaque =
                    body.OpaqueInterfaces
                    |> List.exists (fun opaque -> opaque.FunctionId = functionId)

                function
                | Some(MirReturn({ Kind = MirOpaquePack _ } as value)) ->
                    opaquePacks value = [ value.Type ]
                    && (body.OpaqueInterfaces
                        |> List.exists (fun opaque -> opaque.TypeId = value.Type && opaque.FunctionId = functionId))
                | Some(MirReturn value) -> empty value && (not ownsOpaque || expectedPhase = Instantiated)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> empty value
                | Some(MirInvoke(_, values, _, _))
                | Some(MirInvokeNoPanic(_, values, _))
                | Some(MirInvokePanic(_, values, _, _))
                | Some(MirInvokeFailurePanic(_, values, _, _, _))
                | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                | Some(MirBoxCreate(_, _, values, _, _, _))
                | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> values |> List.forall empty
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _))
                | Some(MirSmallListAdd(receiver, additional, _, _)) -> empty receiver && empty additional
                | Some(MirSmallListSet(receiver, index, value, _, _)) -> empty receiver && empty index && empty value
                | _ -> true

            let validBlock functionId (block: MirBlock) =
                let packed =
                    block.Instructions
                    |> List.indexed
                    |> List.choose (fun (index, instruction) ->
                        match instruction with
                        | MirSnapshotLocal(local, value)
                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) when not (empty value) ->
                            Some(index, local, value)
                        | MirStoreField(_, _, value) when not (empty value) -> Some(index, LocalId.create -1, value)
                        | MirEvaluate value when not (empty value) -> Some(index, LocalId.create -1, value)
                        | _ -> None)

                match packed with
                | [] ->
                    (block.Instructions
                     |> List.forall (function
                         | MirSnapshotLocal(_, value)
                         | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                         | MirStoreField(_, _, value)
                         | MirEvaluate value -> empty value
                         | _ -> true))
                    && validTerminator functionId block.Terminator
                | [ index, local, ({ Kind = MirOpaquePack _ } as value) ] ->
                    index > 0
                    && (match block.Instructions[index - 1] with
                        | MirDeclareLocal(declared, false, typeId) -> declared = local && typeId = value.Type
                        | _ -> false)
                    && (block.Instructions
                        |> List.skip (index + 1)
                        |> List.forall (function
                            | MirRunCleanups _ -> true
                            | _ -> false))
                    && (match block.Terminator with
                        | Some(MirReturn { Kind = MirLoadLocal returned
                                           Type = typeId }) ->
                            returned = local
                            && typeId = value.Type
                            && (body.OpaqueInterfaces
                                |> List.exists (fun opaque ->
                                    opaque.TypeId = value.Type && opaque.FunctionId = functionId))
                        | _ -> false)
                | _ -> false

            (effectiveFunctions
             |> List.exists (fun function' ->
                 (function'.Blocks |> List.exists (validBlock function'.FunctionId >> not))
                 || (body.OpaqueInterfaces
                     |> List.exists (fun opaque ->
                         function'.ResultType = opaque.TypeId
                         && function'.FunctionId <> opaque.FunctionId))))
            || (expectedPhase <> Instantiated
                && (body.OpaqueInterfaces
                    |> List.exists (fun opaque ->
                        effectiveFunctions
                        |> List.tryFind (fun function' -> function'.FunctionId = opaque.FunctionId)
                        |> Option.exists (fun owner ->
                            owner.Blocks
                            |> List.collect _.Instructions
                            |> List.exists (function
                                | (MirInitializeLocal(_, { Kind = MirOpaquePack _ }) | MirStoreLocal(_,
                                                                                                     { Kind = MirOpaquePack _ })) ->
                                    true
                                | _ -> false)
                            |> not
                            && (owner.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirReturn { Kind = MirOpaquePack _ }) -> true
                                    | _ -> false)
                                |> not)))))

        let opaqueIds = body.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList

        let invalidOpaqueTypePositions =
            (effectiveTypes
             |> List.exists (fun definition ->
                 (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                 |> List.exists (fun field -> opaqueIds.Contains field.Type)))
            || (effectiveFunctions
                |> List.exists (fun function' ->
                    (function'.Parameters
                     |> List.exists (fun parameter -> opaqueIds.Contains parameter.Type))
                    || (function'.FailureType |> Option.exists opaqueIds.Contains)))
            || (body.TypeApplications
                |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))
            || (body.FunctionApplications
                |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))

        let erasedByType =
            body.ErasedInterfaces
            |> List.map (fun erased -> erased.TypeId, erased)
            |> Map.ofList

        let erasedIds = body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

        let erasedApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let semanticTypeChildren typeId =
            match
                Map.tryFind typeId erasedApplications, Map.tryFind typeId constructors, Map.tryFind typeId fixedArrays
            with
            | Some application, _, _ -> application.Arguments
            | _, Some constructor, _ -> constructor.Arguments |> List.choose id
            | _, _, Some array -> [ array.ElementTypeId ]
            | _ ->
                match Map.tryFind typeId typeDefinitions with
                | None -> []
                | Some definition ->
                    let shapeChildren =
                        match definition.Kind with
                        | MirTuple elements -> elements
                        | MirOpaque payload
                        | MirBox payload
                        | MirView payload
                        | MirMutView payload
                        | MirSpan payload
                        | MirMutableSpan payload
                        | MirList payload
                        | MirSmallListIterator payload
                        | MirOwnedArray payload
                        | MirShared payload
                        | MirWeak payload
                        | MirAtomic payload
                        | MirRawPointer(_, payload) -> [ payload ]
                        | MirSmallList(payload, storage, _) -> [ payload; storage ]
                        | MirCFunctionPointer(_, parameters, result) -> parameters @ [ result ]
                        | MirCallable contract ->
                            contract.ParameterTypes
                            @ [ contract.ResultType ]
                            @ (contract.FailureType |> Option.toList)
                        | _ -> []

                    shapeChildren
                    @ (definition.Fields |> List.map _.Type)
                    @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))

        let containsInterfaceSelf =
            SemanticTypeGraph.containment validTypes semanticTypeChildren
            |> SemanticTypeGraph.contains

        let invalidErasedMetadata =
            erasedByType.Count <> body.ErasedInterfaces.Length
            || (effectiveTypes
                |> List.filter (fun definition ->
                    match definition.Kind with
                    | MirErasedInterface _ -> true
                    | _ -> false)
                |> List.map _.TypeId
                |> Set.ofList)
               <> erasedIds
            || (body.ErasedInterfaces
                |> List.exists (fun erased ->
                    match Map.tryFind erased.TypeId typeDefinitions, Map.tryFind erased.InterfaceId interfacesById with
                    | Some definition, Some interface' ->
                        definition.Kind <> MirErasedInterface erased.InterfaceId
                        || not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || erased.InterfaceArguments.Length <> interface'.Parameters.Length
                        || not erased.InterfaceArguments.IsEmpty
                        || not interface'.Parameters.IsEmpty
                        || not interface'.Constraints.IsEmpty
                        || not interface'.AssociatedTypes.IsEmpty
                        || not interface'.AssociatedConsts.IsEmpty
                        || not interface'.AssociatedRelations.IsEmpty
                        || interface'.Methods.Length <> 1
                        || (interface'.Methods
                            |> List.exists (fun method' ->
                                not method'.Parameters.IsEmpty
                                || method'.FailureType.IsSome
                                || not method'.Pure
                                || not method'.NoAlloc
                                || not method'.NoPanic
                                || not method'.NoTrap
                                || method'.ParameterModes.IsEmpty
                                || method'.ParameterModes.Head <> Look
                                || method'.ParameterTypes.Head <> interface'.SelfTypeId
                                || containsInterfaceSelf interface'.SelfTypeId method'.ResultType
                                || (method'.ParameterTypes.Tail
                                    |> List.exists (containsInterfaceSelf interface'.SelfTypeId))))
                    | _ -> true))

        let invalidErasedTypePositions =
            not (Set.intersect erasedIds opaqueIds).IsEmpty
            || (effectiveTypes
                |> List.exists (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> erasedIds.Contains field.Type)))
            || (effectiveFunctions
                |> List.exists (fun function' ->
                    erasedIds.Contains function'.ResultType
                    || (function'.FailureType |> Option.exists erasedIds.Contains)
                    || (function'.Parameters
                        |> List.exists (fun parameter -> erasedIds.Contains parameter.Type && parameter.Mode <> Look))))
            || (body.TypeApplications
                |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))
            || (body.FunctionApplications
                |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))

        let hiddenIds = Set.union opaqueIds erasedIds

        let hiddenContainingTypes =
            SemanticTypeGraph.typesReaching validTypes semanticTypeChildren hiddenIds

        let containsHidden typeId = hiddenContainingTypes.Contains typeId

        let invalidHiddenInterfaceMetadata =
            (body.Interfaces
             |> List.exists (fun interface' ->
                 (interface'.Constraints
                  |> List.exists (fun constraint' ->
                      containsHidden constraint'.Subject
                      || (constraint'.Arguments |> List.exists containsHidden)))
                 || (interface'.AssociatedTypes |> List.exists (snd >> Option.exists containsHidden))
                 || (interface'.AssociatedConsts
                     |> List.exists (fun (_, typeId, value) ->
                         containsHidden typeId
                         || (value |> Option.exists (fun expression -> containsHidden expression.Type))))
                 || (interface'.Methods
                     |> List.exists (fun method' ->
                         (method'.ParameterTypes |> List.exists containsHidden)
                         || containsHidden method'.ResultType
                         || (method'.FailureType |> Option.exists containsHidden)))))
            || (body.Conformances
                |> List.exists (fun conformance ->
                    containsHidden conformance.TargetTypeId
                    || (conformance.InterfaceArguments |> List.exists containsHidden)
                    || (conformance.AssociatedTypes |> List.exists containsHidden)
                    || (conformance.AssociatedConsts
                        |> List.exists (fun expression -> containsHidden expression.Type))))

        let rec validErasedPackExpression allowPack (value: MirValue) =
            let rec argument (value: MirValue) =
                match value.Kind with
                | MirPass(_, Look, false, None, ({ Kind = MirErasedPack _ } as packed)) ->
                    validErasedPackExpression true packed
                | _ -> noErasedPack value

            and noErasedPack (value: MirValue) =
                match value.Kind with
                | MirErasedPack _ -> false
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values, _)
                | MirSumCase(_, _, values) -> values |> List.forall argument
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _, _) -> noErasedPack nested
                | MirBinary(left, _, right) -> noErasedPack left && noErasedPack right
                | MirProduct(_, fields) -> fields |> List.forall (snd >> noErasedPack)
                | MirFixedArrayValue values -> values |> List.forall noErasedPack
                | MirFixedArrayRepeat(value, _) -> noErasedPack value
                | _ -> true

            match value.Kind with
            | MirErasedPack(implementer, interfaceId, { Kind = MirLoadLocal _ }) when allowPack ->
                Map.tryFind value.Type erasedByType
                |> Option.exists (fun erased ->
                    erased.InterfaceId = interfaceId
                    && (body.Conformances
                        |> List.exists (fun conformance ->
                            conformance.TargetTypeId = implementer
                            && conformance.InterfaceId = interfaceId
                            && conformance.InterfaceArguments = erased.InterfaceArguments)))
            | _ -> noErasedPack value

        let invalidErasedPackOrigins =
            let arguments (values: MirValue list) =
                values
                |> List.forall (fun (value: MirValue) ->
                    match value.Kind with
                    | MirPass(_, Look, false, None, ({ Kind = MirErasedPack _ } as packed)) ->
                        validErasedPackExpression true packed
                    | _ -> validErasedPackExpression false value)

            effectiveFunctions
            |> List.exists (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    (block.Instructions
                     |> List.exists (function
                         | MirSnapshotLocal(_, value)
                         | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                         | MirStoreField(_, _, value)
                         | MirEvaluate value -> not (validErasedPackExpression false value)
                         | _ -> false))
                    || (match block.Terminator with
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> not (validErasedPackExpression false value)
                        | Some(MirInvoke(_, values, _, _))
                        | Some(MirInvokeNoPanic(_, values, _))
                        | Some(MirInvokePanic(_, values, _, _))
                        | Some(MirInvokeFailurePanic(_, values, _, _, _))
                        | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                        | Some(MirBoxCreate(_, _, values, _, _, _))
                        | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> not (arguments values)
                        | Some(MirListReserve(receiver, additional, _, _))
                        | Some(MirSystemListReserve(receiver, additional, _, _))
                        | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                            not (arguments [ receiver; additional ])
                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                            not (arguments [ receiver; index; value ])
                        | _ -> false)))

        { InvalidOpaqueMetadata = invalidOpaqueMetadata
          InvalidOpaquePackOrigins = invalidOpaquePackOrigins
          InvalidOpaqueTypePositions = invalidOpaqueTypePositions
          InvalidErasedMetadata = invalidErasedMetadata
          InvalidErasedPackOrigins = invalidErasedPackOrigins
          InvalidErasedTypePositions = invalidErasedTypePositions
          InvalidHiddenInterfaceMetadata = invalidHiddenInterfaceMetadata }

    // Called after call summaries have been frozen. Associated substitutions reuse
    // the invocation catalog and charge work only at the original query sites.
    let invalidInterfaceMetadata
        checkWork
        (dispatch: MirDispatchFacts)
        (boundaryTypes: MirBoundaryTypeFacts)
        (interfacesById: Map<InterfaceId, MirInterface>)
        (interfaceIds: Set<InterfaceId>)
        (conformanceIds: Set<ConformanceId>)
        (functionTemplatesById: Map<FunctionId, MirFunctionTemplate>)
        =
        let types = dispatch.Types
        let builtins = types.Builtins
        let body = types.Body
        let expectedPhase = types.ExpectedPhase
        let typeDefinitions = types.Definitions
        let fixedArrays = types.FixedArrays
        let constructors = types.Constructors
        let typeApplications = types.TypeApplications
        let functionsById = types.Functions
        let importedFunctionsById = types.Imports
        let effectiveFunctions = types.EffectiveFunctions
        let validTypes = types.ValidTypes
        let interfaceMethods = dispatch.InterfaceMethods
        let substituteType = substituteWithCatalog checkWork dispatch.Substitution
        let directTakeDisposition = directTakeDisposition types

        let dispositionCopy = summaryDispositionCopy types

        let validBoundaryPath = validBoundaryPath boundaryTypes
        let validBoundaryDescriptor = validBoundaryDescriptor boundaryTypes

        // The one caller-default source predicate (MirRelationCatalog.callerDefaultSource,
        // CO-R78) over this body's catalog, as P6 reads it (refinesConformanceSlot).
        let callerDefault =
            MirRelationCatalog.callerDefaultSource
                (MirRelationCatalog.catalogWithWork checkWork builtins typeDefinitions fixedArrays)
                builtins

        let invalidConformanceTarget =
            invalidConformanceTarget checkWork dispatch callerDefault

        // An explicit conformance member for a generic interface method is a
        // template whose parameters are conformance.Parameters followed by the
        // member's own method parameters (the recipe
        // resolveAppliedConformanceTarget consumes). The slot's method
        // parameters map positionally onto that suffix. A template with another
        // prefix, arity or parameter kind does not fulfill the slot (None).
        // Targets that are not templates, and slots without method parameters,
        // need no mapping. Bounds stay owned by the implementation-prerequisite
        // check, which reads the slot's method constraints through this map.
        let conformanceMethodParameters (conformance: MirConformance) (method': MirInterfaceMethod) target =
            match Map.tryFind target functionTemplatesById with
            | Some template when not method'.Parameters.IsEmpty ->
                let prefixLength = conformance.Parameters.Length

                if
                    template.Parameters.Length <> prefixLength + method'.Parameters.Length
                    || List.take prefixLength template.Parameters <> conformance.Parameters
                then
                    None
                else
                    let own = List.skip prefixLength template.Parameters

                    if
                        List.exists2
                            (fun (slot: MirGenericParameter) (actual: MirGenericParameter) -> slot.Kind <> actual.Kind)
                            method'.Parameters
                            own
                    then
                        None
                    else
                        List.zip method'.Parameters own
                        |> List.map (fun (slot, actual) -> slot.TypeId, actual.TypeId)
                        |> Map.ofList
                        |> Some
            | _ -> Some Map.empty

        let bindConformanceMethodParameters conformance method' target (substitution: Map<TypeId, TypeId>) =
            conformanceMethodParameters conformance method' target
            |> Option.map (Map.fold (fun state slot actual -> Map.add slot actual state) substitution)

        let unsubstitutedDefaultBinding slot target =
            match Map.tryFind slot interfaceMethods with
            | Some(_, _, method') -> method'.DefaultImplementation = Some target
            | None -> false

        let sameDefaultType (interface': MirInterface) expected actual =
            expected = actual
            || (Map.tryFind expected typeApplications
                |> Option.exists (fun application ->
                    actual = application.TemplateTypeId
                    && application.Arguments = interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                    && (interface'.AssociatedTypes
                        |> List.exists (fun (slot, _) -> slot = application.TemplateTypeId))))

        let sameDefaultFailure interface' expected actual =
            match expected, actual with
            | None, None -> true
            | Some expected, Some actual -> sameDefaultType interface' expected actual
            | _ -> false

        let expandInterfaceConstraints (available: (TypeId * InterfaceId * TypeId list) list) =
            Specialization.expandPrerequisites
                (fun (subject, interfaceId, arguments: TypeId list) ->
                    match Map.tryFind interfaceId interfacesById with
                    | Some interface' when interface'.Parameters.Length = arguments.Length ->
                        let bindings =
                            List.zip (interface'.Parameters |> List.map _.TypeId) arguments
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId subject

                        interface'.Constraints
                        |> List.map (fun value ->
                            substituteType bindings value.Subject,
                            value.InterfaceId,
                            value.Arguments |> List.map (substituteType bindings))
                    | _ -> [])
                available

        // Scalar metadata owns only its interface/conformance parameters. Raw
        // operator typing and normalized value checks remain in the Meta owner.
        let scalarConst
            (parameters: MirGenericParameter list)
            (available: MirConstraint list)
            typeId
            (value: MirValue)
            =
            let budget = Meta.constantBudget ()

            let owned =
                parameters
                |> List.map (fun parameter -> parameter.TypeId, parameter.Kind)
                |> Map.ofList

            (match value.Kind with
             | MirInt32Constant number ->
                 Some
                     { ValueType = value.Type
                       Expression = ScalarValue(ScalarInt32 number) }
             | MirInt64Constant number ->
                 Some
                     { ValueType = value.Type
                       Expression = ScalarValue(ScalarInt64 number) }
             | MirUnsignedConstant number ->
                 Some
                     { ValueType = value.Type
                       Expression = ScalarValue(ScalarUnsigned number) }
             | MirBooleanConstant boolean ->
                 Some
                     { ValueType = value.Type
                       Expression = ScalarValue(ScalarBoolean boolean) }
             | MirScalarConstantRecipe term when term.ValueType = value.Type -> Some term
             | _ -> None)
            |> Option.exists (fun term ->
                let pending = Stack<ScalarConstantTerm>()
                pending.Push term
                let mutable valid = value.Type = typeId && term.ValueType = typeId

                while valid && pending.Count > 0 do
                    if not (Meta.trySpendConstantWork budget 1) then
                        valid <- false
                    else
                        let current = pending.Pop()

                        match current.Expression with
                        | ScalarValue _ -> ()
                        | ScalarAssociatedConstant selection ->
                            valid <-
                                MirMaterialization.validConstantSelection
                                    dispatch.Substitution
                                    parameters
                                    available
                                    selection
                                    current.ValueType
                        | ScalarParameter parameter ->
                            valid <- Map.tryFind parameter owned = Some(ConstKind current.ValueType)
                        | ScalarUnary(_, operand) -> pending.Push operand
                        | ScalarBinary(left, _, right) ->
                            pending.Push right
                            pending.Push left

                valid
                && (match MirMaterialization.normalizeConstant dispatch.Substitution Map.empty term with
                    | Ok normalized -> normalized = term
                    | Error _ -> false))

        // Interface arguments are authenticated against parameter roles; scalar
        // catalog identities are never admitted as ordinary runtime types.
        let validInterfaceArguments
            (parameters: MirGenericParameter list)
            (available: MirConstraint list)
            interfaceId
            arguments
            =
            match Map.tryFind interfaceId interfacesById with
            // A structural predicate row (`requires T: Copy`) takes no interface arguments.
            | None when BuiltinPredicateIdentity.isPredicate interfaceId -> List.isEmpty arguments
            | Some required when required.Parameters.Length = List.length arguments ->
                List.zip required.Parameters arguments
                |> List.forall (fun (parameter, argument) ->
                    match parameter.Kind with
                    | ConstKind expected ->
                        match Map.tryFind argument dispatch.Substitution.Constants with
                        | Some term ->
                            term.ValueType = expected
                            && scalarConst
                                parameters
                                available
                                expected
                                { Kind = MirScalarConstantRecipe term
                                  Type = expected }
                        | None ->
                            parameters
                            |> List.exists (fun owned -> owned.TypeId = argument && owned.Kind = ConstKind expected)
                    | ConcreteTypeKind ->
                        validTypes.Contains argument
                        && not (Map.containsKey argument dispatch.Substitution.Constants)
                        && (SemanticTypeCatalog.tryParameter dispatch.Substitution.SemanticCatalog argument
                            |> Option.forall (fun owned -> owned.Kind = ConcreteTypeKind))
                    | ConstructorKind arity ->
                        (constructors
                         |> Map.tryFind argument
                         |> Option.exists (fun item ->
                             (item.Arguments |> List.filter Option.isNone |> List.length) = arity))
                        || (parameters
                            |> List.exists (fun owned -> owned.TypeId = argument && owned.Kind = ConstructorKind arity)))
            | _ -> false

        let implementationDetails = ResizeArray<string>()

        let invalidInterfaceMetadata =
            let runtimeInterfaceIds =
                body.ErasedInterfaces |> List.map _.InterfaceId |> Set.ofList

            let validRelationApplication (method': MirInterfaceMethod) (application: AssociatedRelationApplication) =
                let offset = if method'.HasReceiver then 1 else 0

                let valid place =
                    let rootType =
                        match place.Root with
                        | ReceiverRoot when method'.HasReceiver -> List.tryHead method'.ParameterTypes
                        | EnvironmentRoot -> None
                        | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) method'.ParameterTypes
                        | ResultRoot -> Some method'.ResultType
                        | _ -> None

                    rootType |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path)

                valid application.Target && valid application.Source

            let validAssociatedDescriptor descriptor =
                RelationDescriptor.validateSignature true [ Change ] [ false ] descriptor
                |> List.isEmpty
                && (descriptor
                    |> RelationDescriptor.relations
                    |> List.collect RelationDescriptor.places
                    |> List.forall (fun place ->
                        match place.Root with
                        | ResultRoot
                        | ReceiverRoot -> true
                        | EnvironmentRoot -> false
                        | ParameterRoot _ -> false))

            (body.Conformances
             |> List.exists (fun conformance ->
                 let parameters = conformance.Parameters |> List.map _.TypeId |> Set.ofList

                 let invalidImplementationPrerequisites =
                     conformance.MethodBindings
                     |> List.exists (fun { Slot = slot; Target = target } ->
                         let application =
                             body.FunctionApplications
                             |> List.tryFind (fun value -> value.FunctionId = target)

                         let templateId =
                             application |> Option.map _.TemplateFunctionId |> Option.defaultValue target

                         Map.tryFind templateId functionTemplatesById
                         |> Option.exists (fun template ->
                             let bindings =
                                 match application with
                                 | Some application when template.Parameters.Length = application.Arguments.Length ->
                                     List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                                     |> Map.ofList
                                 | _ -> Map.empty

                             // Default Map/Filter/MapError keep Item/Error/CallbackError
                             // generic after Directory supplies Self. Those leftover
                             // From obligations belong to the call, not this conform.
                             let residualSubjects =
                                 let catalogParameters argument =
                                     SemanticTypeCatalog.tryParameter dispatch.Substitution.SemanticCatalog argument
                                     |> Option.isSome

                                 match application with
                                 | Some application when template.Parameters.Length = application.Arguments.Length ->
                                     application.Arguments
                                     |> List.filter (fun argument ->
                                         (catalogParameters argument
                                          || (template.Parameters
                                              |> List.exists (fun parameter -> parameter.TypeId = argument)))
                                         && argument <> conformance.TargetTypeId
                                         && not (List.contains argument conformance.AssociatedTypes)
                                         && not (List.contains argument conformance.InterfaceArguments)
                                         && not (
                                             conformance.Parameters
                                             |> List.exists (fun parameter -> parameter.TypeId = argument)
                                         ))
                                     |> Set.ofList
                                 | _ when unsubstitutedDefaultBinding slot target ->
                                     template.Parameters |> List.map _.TypeId |> Set.ofList
                                 | _ -> Set.empty

                             template.Constraints
                             |> List.exists (fun requirement ->
                                 let subject = substituteType bindings requirement.Subject
                                 let arguments = requirement.Arguments |> List.map (substituteType bindings)

                                 not (residualSubjects.Contains subject)
                                 && (let available =
                                         expandInterfaceConstraints (
                                             [ conformance.TargetTypeId,
                                               conformance.InterfaceId,
                                               conformance.InterfaceArguments ]
                                             @ (conformance.Constraints
                                                |> List.map (fun value ->
                                                    value.Subject, value.InterfaceId, value.Arguments))
                                             @ (Map.tryFind conformance.InterfaceId interfacesById
                                                |> Option.filter (fun interface' ->
                                                    interface'.Parameters.Length = conformance.InterfaceArguments.Length)
                                                |> Option.map (fun interface' ->
                                                    let bindings =
                                                        List.zip
                                                            (interface'.Parameters |> List.map _.TypeId)
                                                            conformance.InterfaceArguments
                                                        |> Map.ofList
                                                        |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                                                    interface'.Constraints
                                                    |> List.map (fun value ->
                                                        substituteType bindings value.Subject,
                                                        value.InterfaceId,
                                                        value.Arguments |> List.map (substituteType bindings)))
                                                |> Option.defaultValue [])
                                             @ (Map.tryFind conformance.InterfaceId interfacesById
                                                |> Option.bind (fun interface' ->
                                                    interface'.Methods
                                                    |> List.tryFind (fun method' -> method'.FunctionId = slot))
                                                |> Option.map (fun method' ->
                                                    // The slot's own method parameters name the
                                                    // implementation template's suffix first.
                                                    let own =
                                                        conformanceMethodParameters conformance method' templateId
                                                        |> Option.defaultValue Map.empty

                                                    let slotType = substituteType own >> substituteType bindings

                                                    method'.Constraints
                                                    |> List.map (fun value ->
                                                        slotType value.Subject,
                                                        value.InterfaceId,
                                                        value.Arguments |> List.map slotType))
                                                |> Option.defaultValue [])
                                         )

                                     let unproven =
                                         not (
                                             (arguments.Length = 1
                                              && arguments.Head = subject
                                              && Map.tryFind FromProtocol body.AuthenticatedProtocols = Some(
                                                  requirement.InterfaceId
                                              ))
                                             || List.contains
                                                 (subject, requirement.InterfaceId, arguments)
                                                 available
                                             || (match
                                                     selectExactConformanceWithConstraints
                                                         constructors
                                                         typeApplications
                                                         typeDefinitions
                                                         fixedArrays
                                                         types.Conformances
                                                         available
                                                         subject
                                                         requirement.InterfaceId
                                                         arguments
                                                 with
                                                 | ExactConformance _ -> true
                                                 | _ -> false)
                                         )

                                     if unproven && implementationDetails.Count = 0 then
                                         implementationDetails.Add(
                                             $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} slot=#{FunctionId.value slot} subject=#{TypeId.value subject} iface=#{InterfaceId.value requirement.InterfaceId} args={arguments |> List.map TypeId.value} residual={residualSubjects.Contains subject} residualSet={residualSubjects |> Set.toList |> List.map TypeId.value} appArgs={application
                                                                                                                                                                                                                                                                                                                                                                                                                                                  |> Option.map (fun value -> value.Arguments |> List.map TypeId.value)} templateParams={template.Parameters |> List.map (fun parameter -> TypeId.value parameter.TypeId)}"
                                         )

                                     unproven))))

                 invalidImplementationPrerequisites
                 || (not conformance.Constraints.IsEmpty
                     && not (
                         (body.TypeApplications
                          |> List.exists (fun application -> application.TypeId = conformance.TargetTypeId))
                         || constructors.ContainsKey conformance.TargetTypeId
                     ))
                 || (conformance.Constraints
                     |> List.exists (fun prerequisite ->
                         not (parameters.Contains prerequisite.Subject)
                         || (expectedPhase <> Instantiated
                             && not (
                                 validInterfaceArguments
                                     conformance.Parameters
                                     conformance.Constraints
                                     prerequisite.InterfaceId
                                     prerequisite.Arguments
                             ))))))
            || (effectiveFunctions
                |> List.exists (fun function' ->
                    RelationDescriptor.validateSignature
                        function'.HasReceiver
                        (function'.Parameters |> List.map _.Mode)
                        (MirParameterPassing.writeTokens typeDefinitions (function'.Parameters |> List.map _.Type))
                        function'.Relations
                    |> List.isEmpty
                    |> not
                    || not (
                        validBoundaryDescriptor
                            function'.HasReceiver
                            (function'.Parameters |> List.map _.Type)
                            function'.ResultType
                            function'.FailureType
                            function'.Relations
                    )))
            || ((expectedPhase = Specialized
                 || expectedPhase = Primitive
                 || expectedPhase = CodegenReady)
                && (not body.OpaqueInterfaces.IsEmpty
                    || (body.Interfaces
                        |> List.exists (fun interface' -> not (runtimeInterfaceIds.Contains interface'.InterfaceId)))
                    || (body.Conformances
                        |> List.exists (fun conformance -> not (runtimeInterfaceIds.Contains conformance.InterfaceId)))))
            || interfaceIds.Count <> body.Interfaces.Length
            || conformanceIds.Count <> body.Conformances.Length
            || (body.Conformances
                |> List.map (fun conformance ->
                    conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                |> Set.ofList
                |> Set.count)
               <> body.Conformances.Length
            || interfaceMethods.Count
               <> (body.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || (body.Interfaces
                |> List.exists (fun interface' ->
                    interface'.FailureConversion
                    <> (Map.tryFind FromProtocol body.AuthenticatedProtocols = Some interface'.InterfaceId)
                    || interface'.AssociatedRelations.Length
                       <> (interface'.AssociatedRelations |> List.map fst |> Set.ofList |> Set.count)
                    || (interface'.AssociatedRelations
                        |> List.exists (fun (_, value) ->
                            match value with
                            | ExactRelation descriptor -> not (RelationDescriptor.isAssociatedPreset descriptor)
                            | ForwardedRelation -> false))
                    || (not interface'.Parameters.IsEmpty
                        && not (
                            not interface'.AssociatedConsts.IsEmpty
                            && interface'.Methods.IsEmpty
                            && interface'.AssociatedTypes.IsEmpty
                            && interface'.AssociatedRelations.IsEmpty
                        )
                        && not (
                            interface'.Parameters.Length = 1
                            && interface'.Constraints.IsEmpty
                            && interface'.AssociatedTypes.IsEmpty
                            && interface'.AssociatedConsts.IsEmpty
                            && interface'.AssociatedRelations.IsEmpty
                            && interface'.Methods.Length = 1
                            && interface'.Methods.Head.Parameters.IsEmpty
                            && not interface'.Methods.Head.HasReceiver
                            && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                            && not interface'.Methods.Head.HasDefault
                            && (if interface'.FailureConversion then
                                    interface'.Methods.Head.ParameterModes = [ Take ]
                                    && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                    && interface'.Methods.Head.FailureType.IsNone
                                    && interface'.Methods.Head.Pure
                                    && interface'.Methods.Head.NoAlloc
                                    && interface'.Methods.Head.Execution = Direct
                                elif
                                    Map.tryFind TryFromProtocol body.AuthenticatedProtocols = Some(
                                        interface'.InterfaceId
                                    )
                                then
                                    interface'.Methods.Head.ParameterModes = [ Look ]
                                    && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                    && interface'.Methods.Head.FailureType = Map.tryFind
                                        NumericConversionErrorType
                                        body.AuthenticatedTypes
                                    && interface'.Methods.Head.Pure
                                    && interface'.Methods.Head.NoAlloc
                                    && interface'.Methods.Head.Execution = Direct
                                else
                                    interface'.Methods.Head.ParameterModes = [ Take ]
                                    && interface'.Methods.Head.ResultType = builtins.Unit
                                    && interface'.Methods.Head.FailureType.IsNone)
                        ))
                    || (interface'.Constraints
                        |> List.exists (fun constraint' ->
                            (constraint'.Subject <> interface'.SelfTypeId
                             && not (
                                 interface'.Parameters
                                 |> List.exists (fun parameter ->
                                     parameter.TypeId = constraint'.Subject && parameter.Kind = ConcreteTypeKind)
                             ))
                            || not (
                                interfaceIds.Contains constraint'.InterfaceId
                                || BuiltinPredicateIdentity.isPredicate constraint'.InterfaceId
                            )
                            || not (
                                validInterfaceArguments
                                    ({ TypeId = interface'.SelfTypeId
                                       Kind = interface'.SelfKind }
                                     :: interface'.Parameters)
                                    interface'.Constraints
                                    constraint'.InterfaceId
                                    constraint'.Arguments
                            )))
                    || (interface'.AssociatedTypes
                        |> List.exists (fun (identity, defaultType) ->
                            not (validTypes.Contains identity)
                            || defaultType |> Option.exists (validTypes.Contains >> not)))
                    || (interface'.AssociatedConsts
                        |> List.map (fun (name, _, _) -> name)
                        |> List.distinct
                        |> List.length)
                       <> interface'.AssociatedConsts.Length
                    || (interface'.AssociatedConsts
                        |> List.exists (fun (name, typeId, value) ->
                            System.String.IsNullOrWhiteSpace name
                            || not (validTypes.Contains typeId)
                            || value
                               |> Option.exists (
                                   scalarConst
                                       ({ TypeId = interface'.SelfTypeId
                                          Kind = interface'.SelfKind }
                                        :: interface'.Parameters)
                                       ({ Subject = interface'.SelfTypeId
                                          InterfaceId = interface'.InterfaceId
                                          Arguments = interface'.Parameters |> List.map _.TypeId }
                                        :: interface'.Constraints)
                                       typeId
                                   >> not
                               )))
                    || (interface'.Methods
                        |> List.exists (fun method' ->
                            method'.HasDefault <> method'.DefaultImplementation.IsSome
                            // Later phases retain the sealed slot identity after
                            // template erasure; generic admission checks the body.
                            || (expectedPhase = SemanticGeneric
                                && (method'.DefaultImplementation
                                    |> Option.exists (fun target ->
                                        body.FunctionTemplates
                                        |> List.tryFind (fun template -> template.Function.FunctionId = target)
                                        |> Option.forall (fun template ->
                                            let expected =
                                                interface'.SelfTypeId
                                                :: (interface'.Parameters |> List.map _.TypeId)
                                                @ (interface'.AssociatedTypes |> List.map fst)
                                                @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                                @ (method'.Parameters |> List.map _.TypeId)

                                            let actualParameterTypes =
                                                template.Function.Parameters |> List.map _.Type

                                            let parametersMatch =
                                                actualParameterTypes.Length = method'.ParameterTypes.Length
                                                && (List.zip actualParameterTypes method'.ParameterTypes
                                                    |> List.forall (fun (actual, expected) ->
                                                        sameDefaultType interface' expected actual))

                                            (template.Parameters |> List.map _.TypeId) <> expected
                                            || template.Function.HasReceiver <> method'.HasReceiver
                                            || template.Function.UnsafeCallerObligation
                                            || (template.Function.Parameters |> List.map _.Role)
                                               <> method'.ParameterRoles
                                            || (method'.Execution <> Selectable
                                                && template.Function.PublishedExecution <> method'.Execution)
                                            || invalidConformanceTarget
                                                []
                                                { method' with
                                                    RelationApplications = [] }
                                                Map.empty
                                                target
                                            || (template.Function.Parameters |> List.map _.Mode)
                                               <> method'.ParameterModes
                                            || not parametersMatch
                                            || not (
                                                sameDefaultType
                                                    interface'
                                                    method'.ResultType
                                                    template.Function.ResultType
                                            )
                                            || not (
                                                sameDefaultFailure
                                                    interface'
                                                    method'.FailureType
                                                    template.Function.FailureType
                                            )))))
                            || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                            || method'.ParameterRoles.Length <> method'.ParameterTypes.Length
                            || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                            || (let required =
                                    List.zip method'.ParameterModes method'.ParameterTypes
                                    |> OwnershipObligations.takeFailureDispositionIndices
                                        dispositionCopy
                                        method'.FailureType.IsSome

                                method'.TakeFailureDispositions |> List.map fst <> required
                                || method'.TakeFailureDispositions
                                   |> List.exists (fun (index, values) ->
                                       values.IsEmpty
                                       || values <> (values |> List.distinct |> List.sort)
                                       || values
                                          |> List.exists (function
                                              | Returned -> false
                                              | Transferred typeId -> not (validTypes.Contains typeId)
                                              | Discharged target ->
                                                  directTakeDisposition target <> Some(Discharged target)
                                              | EnvironmentDischarged typeId ->
                                                  match Map.tryFind typeId typeDefinitions with
                                                  | Some { Kind = MirCallable contract } ->
                                                      typeId <> method'.ParameterTypes[index]
                                                      || contract.Invocation <> Take
                                                  | _ -> true
                                              | Committed target ->
                                                  directTakeDisposition target <> Some(Committed target)
                                              | Invoked typeId ->
                                                  match Map.tryFind typeId typeDefinitions with
                                                  | Some { Kind = MirCallable contract } ->
                                                      typeId <> method'.ParameterTypes[index]
                                                      || contract.Invocation <> Take
                                                  | _ -> true
                                              | Reclaimed typeId ->
                                                  typeId <> method'.ParameterTypes[index]
                                                  || not (validTypes.Contains typeId)
                                                  || types.RequiresCleanup typeId)))
                            || method'.RelationApplications.Length
                               <> (method'.RelationApplications |> List.map _.Name |> Set.ofList |> Set.count)
                            || (RelationDescriptor.validateSignature
                                    method'.HasReceiver
                                    method'.ParameterModes
                                    (MirParameterPassing.writeTokens typeDefinitions method'.ParameterTypes)
                                    method'.Relations
                                |> List.isEmpty
                                |> not)
                            || not (
                                validBoundaryDescriptor
                                    method'.HasReceiver
                                    method'.ParameterTypes
                                    method'.ResultType
                                    method'.FailureType
                                    method'.Relations
                            )
                            || (method'.RelationApplications
                                |> List.exists (validRelationApplication method' >> not))
                            || (effectiveMethodRelations interface'.AssociatedRelations method'
                                |> Option.forall (fun relations ->
                                    not (
                                        RelationDescriptor.validateSignature
                                            method'.HasReceiver
                                            method'.ParameterModes
                                            (MirParameterPassing.writeTokens typeDefinitions method'.ParameterTypes)
                                            relations
                                        |> List.isEmpty
                                    )
                                    || not (
                                        validBoundaryDescriptor
                                            method'.HasReceiver
                                            method'.ParameterTypes
                                            method'.ResultType
                                            method'.FailureType
                                            relations
                                    )))
                            || (method'.Pure && not method'.NoAlloc)
                            || ((method'.NoPanic || method'.NoTrap) && not method'.NoAlloc)
                            || (List.zip method'.ParameterRoles method'.ParameterModes
                                |> List.exists (fun (role, mode) -> role <> Ordinary && mode <> Look))
                            || not (validTypes.Contains method'.ResultType)
                            || method'.ResultType = builtins.Allocator
                            || method'.FailureType
                               |> Option.exists (fun typeId ->
                                   not (validTypes.Contains typeId)
                                   || typeId = builtins.Allocator
                                   || (Map.tryFind typeId typeDefinitions
                                       |> Option.exists (fun definition ->
                                           match definition.Kind with
                                           | MirBox _
                                           | MirList _ -> true
                                           | _ -> false)))
                            || List.zip3 method'.ParameterTypes method'.ParameterRoles method'.ParameterModes
                               |> List.exists (fun (typeId, role, mode) ->
                                   typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
                            || (method'.ParameterTypes |> List.exists (validTypes.Contains >> not))))))
            || (body.Conformances
                |> List.exists (fun conformance ->
                    match Map.tryFind conformance.InterfaceId interfacesById with
                    | None -> true
                    | Some _ when
                        FloatOperation.isFloat builtins conformance.TargetTypeId
                        && (body.AuthenticatedProtocols
                            |> Map.exists (fun identity interfaceId ->
                                interfaceId = conformance.InterfaceId
                                && not (AuthenticatedProtocolIdentity.admitsFloatTarget identity)))
                        ->
                        true
                    | Some _ when
                        (expectedPhase = SemanticGeneric || expectedPhase = Instantiated)
                        && constructors.ContainsKey conformance.TargetTypeId
                        ->
                        false
                    | Some _ when
                        not (validTypes.Contains conformance.TargetTypeId)
                        && (expectedPhase = Instantiated
                            || (expectedPhase = SemanticGeneric
                                && (body.FunctionApplications
                                    |> List.exists (fun application ->
                                        application.Arguments |> List.contains conformance.TargetTypeId))))
                        ->
                        false
                    | Some interface' ->
                        let slots = conformance.MethodBindings |> List.map _.Slot

                        let substitution =
                            (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                            @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        not (validTypes.Contains conformance.TargetTypeId)
                        || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                        || List.contains builtins.Allocator conformance.InterfaceArguments
                        || not (
                            validInterfaceArguments
                                conformance.Parameters
                                conformance.Constraints
                                conformance.InterfaceId
                                conformance.InterfaceArguments
                        )
                        || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                        || conformance.AssociatedConsts.Length <> interface'.AssociatedConsts.Length
                        || conformance.AssociatedRelations.Length <> interface'.AssociatedRelations.Length
                        || (conformance.AssociatedRelations |> List.map fst)
                           <> (interface'.AssociatedRelations |> List.map fst)
                        || (conformance.AssociatedRelations
                            |> List.exists (fun (_, value) ->
                                match value with
                                | ExactRelation descriptor -> not (validAssociatedDescriptor descriptor)
                                | ForwardedRelation -> false))
                        || slots.Length <> interface'.Methods.Length
                        || (slots |> Set.ofList)
                           <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                        || (conformance.AssociatedTypes |> List.exists (validTypes.Contains >> not))
                        || (interface'.Constraints
                            |> List.exists (fun prerequisite ->
                                let subject = substituteType substitution prerequisite.Subject
                                let arguments = prerequisite.Arguments |> List.map (substituteType substitution)

                                not (
                                    MirMaterialization.prerequisitesSatisfied
                                        dispatch.Substitution
                                        conformance.Constraints
                                        [ { Subject = subject
                                            InterfaceId = prerequisite.InterfaceId
                                            Arguments = arguments } ]
                                )))
                        || (List.zip interface'.AssociatedConsts conformance.AssociatedConsts
                            |> List.exists (fun ((_, typeId, _), value) ->
                                let requiredType = substituteType substitution typeId

                                value.Type <> requiredType
                                || not (validTypes.Contains requiredType)
                                || not (
                                    scalarConst
                                        conformance.Parameters
                                        ({ Subject = conformance.TargetTypeId
                                           InterfaceId = conformance.InterfaceId
                                           Arguments = conformance.InterfaceArguments }
                                         :: conformance.Constraints)
                                        requiredType
                                        value
                                )))
                        || (conformance.MethodBindings
                            |> List.exists (fun { Slot = slot; Target = target } ->
                                match Map.tryFind slot interfaceMethods with
                                | Some(interfaceId, _, method') when
                                    interfaceId = conformance.InterfaceId
                                    && method'.DefaultImplementation = Some target
                                    ->
                                    false
                                | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                    if
                                        expectedPhase = Instantiated
                                        && not (Map.containsKey target functionsById)
                                        && not (Map.containsKey target importedFunctionsById)
                                    then
                                        match
                                            body.FunctionApplications
                                            |> List.tryFind (fun application -> application.FunctionId = target)
                                        with
                                        | Some _ -> false
                                        | None ->
                                            // Instantiated wipes FunctionTemplates. Residual
                                            // generic method bindings stay on specialized
                                            // conformances until dispatch rewrite; the
                                            // executable witness is the concrete application.
                                            false
                                    else
                                        match
                                            bindConformanceMethodParameters conformance method' target substitution
                                        with
                                        | None -> true
                                        | Some substitution ->
                                            invalidConformanceTarget
                                                conformance.AssociatedRelations
                                                method'
                                                substitution
                                                target
                                | _ -> true))))

        if not invalidInterfaceMetadata then
            None
        else
            let defaultTemplateFailure =
                if expectedPhase <> SemanticGeneric then
                    None
                else
                    body.Interfaces
                    |> List.tryPick (fun interface' ->
                        interface'.Methods
                        |> List.tryPick (fun method' ->
                            method'.DefaultImplementation
                            |> Option.bind (fun target ->
                                match
                                    body.FunctionTemplates
                                    |> List.tryFind (fun template -> template.Function.FunctionId = target)
                                with
                                | None ->
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} missing default template #{FunctionId.value target}"
                                | Some template ->
                                    let expected =
                                        interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                                        @ (interface'.AssociatedTypes |> List.map fst)
                                        @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                        @ (method'.Parameters |> List.map _.TypeId)

                                    if (template.Parameters |> List.map _.TypeId) <> expected then
                                        Some
                                            $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} default template parameters actual={template.Parameters |> List.map (fun parameter -> TypeId.value parameter.TypeId)} expected={expected |> List.map TypeId.value}"
                                    elif
                                        invalidConformanceTarget
                                            []
                                            { method' with
                                                RelationApplications = [] }
                                            Map.empty
                                            target
                                    then
                                        Some
                                            $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} default template contract"
                                    else
                                        None)))

            match
                (if interfaceIds.Count <> body.Interfaces.Length then
                     Some "duplicate interface identities"
                 elif conformanceIds.Count <> body.Conformances.Length then
                     Some "duplicate conformance identities"
                 elif implementationDetails.Count > 0 then
                     Some implementationDetails[0]
                 else
                     None),
                defaultTemplateFailure
            with
            | Some detail, _ -> Some detail
            | _, Some detail -> Some detail
            | _ ->
                let methodCount =
                    if
                        interfaceMethods.Count
                        <> (body.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
                    then
                        Some
                            $"duplicate interface method identities count={interfaceMethods.Count} methods={body.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length)}"
                    else
                        None

                let bindingFailure =
                    body.Conformances
                    |> List.tryPick (fun conformance ->
                        match Map.tryFind conformance.InterfaceId interfacesById with
                        | None -> Some $"conformance#{ConformanceId.value conformance.ConformanceId} missing interface"
                        | Some _ when
                            (expectedPhase = SemanticGeneric || expectedPhase = Instantiated)
                            && constructors.ContainsKey conformance.TargetTypeId
                            ->
                            None
                        | Some interface' ->
                            let slots = conformance.MethodBindings |> List.map _.Slot

                            let substitution =
                                (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                                @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                                |> Map.ofList
                                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                            if not (validTypes.Contains conformance.TargetTypeId) then
                                Some
                                    $"conformance#{ConformanceId.value conformance.ConformanceId} invalid target #{TypeId.value conformance.TargetTypeId}"
                            elif slots.Length <> interface'.Methods.Length then
                                Some
                                    $"conformance#{ConformanceId.value conformance.ConformanceId} slot count {slots.Length} vs {interface'.Methods.Length}"
                            elif
                                (slots |> Set.ofList)
                                <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                            then
                                Some $"conformance#{ConformanceId.value conformance.ConformanceId} slot set mismatch"
                            elif conformance.AssociatedTypes |> List.exists (validTypes.Contains >> not) then
                                Some
                                    $"conformance#{ConformanceId.value conformance.ConformanceId} invalid associated types {conformance.AssociatedTypes |> List.map TypeId.value}"
                            else
                                conformance.MethodBindings
                                |> List.tryPick (fun { Slot = slot; Target = target } ->
                                    match Map.tryFind slot interfaceMethods with
                                    | Some(interfaceId, _, method') when
                                        interfaceId = conformance.InterfaceId
                                        && method'.DefaultImplementation = Some target
                                        ->
                                        None
                                    | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                        match
                                            bindConformanceMethodParameters conformance method' target substitution
                                        with
                                        | None ->
                                            Some
                                                $"conformance#{ConformanceId.value conformance.ConformanceId} slot=#{FunctionId.value slot} binding #{FunctionId.value target} does not fulfill the slot's method generic parameters or bounds"
                                        | Some substitution ->
                                            if
                                                invalidConformanceTarget
                                                    conformance.AssociatedRelations
                                                    method'
                                                    substitution
                                                    target
                                            then
                                                let expectedParameters =
                                                    method'.ParameterTypes |> List.map (substituteType substitution)

                                                let expectedResult = substituteType substitution method'.ResultType

                                                let expectedFailure =
                                                    method'.FailureType |> Option.map (substituteType substitution)

                                                match Map.tryFind target types.Signatures with
                                                | None when expectedPhase = Instantiated -> None
                                                | None ->
                                                    Some
                                                        $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} slot=#{FunctionId.value slot} binding #{FunctionId.value target} missing signature"
                                                | Some(modes, parameters, result, failure) ->
                                                    let expectedDispositions =
                                                        method'.TakeFailureDispositions
                                                        |> List.map (fun (index, values) ->
                                                            index,
                                                            values
                                                            |> List.map (function
                                                                | Transferred typeId ->
                                                                    Transferred(substituteType substitution typeId)
                                                                | value -> value))

                                                    Some
                                                        $"conformance#{ConformanceId.value conformance.ConformanceId} iface=#{InterfaceId.value conformance.InterfaceId} target=#{TypeId.value conformance.TargetTypeId} assoc={conformance.AssociatedTypes |> List.map TypeId.value} slot=#{FunctionId.value slot} binding #{FunctionId.value target} app={body.TypeApplications
                                                                                                                                                                                                                                                                                                                                                            |> List.tryFind (fun value -> value.TypeId = conformance.TargetTypeId)
                                                                                                                                                                                                                                                                                                                                                            |> Option.map (fun value -> value.TemplateTypeId, value.Arguments)} modes={modes = method'.ParameterModes} params actual={parameters |> List.map TypeId.value} expected={expectedParameters |> List.map TypeId.value} result actual=#{TypeId.value result} expected=#{TypeId.value expectedResult} failure actual={failure |> Option.map TypeId.value} expected={expectedFailure |> Option.map TypeId.value} roles={Map.tryFind target dispatch.Calls.FunctionRoles = Some method'.ParameterRoles} dispositions={Map.tryFind target dispatch.Calls.FunctionDispositions = Some expectedDispositions} relations={Map.tryFind target dispatch.Calls.FunctionRelations} expectedRelations={effectiveMethodRelations conformance.AssociatedRelations method'} pure={method'.Pure} noalloc={method'.NoAlloc} nonblocking={method'.NonBlocking} nopanic={method'.NoPanic} notrap={method'.NoTrap}"
                                            else
                                                None
                                    | _ ->
                                        Some
                                            $"conformance#{ConformanceId.value conformance.ConformanceId} slot #{FunctionId.value slot} missing method"))

                methodCount
                |> Option.orElse bindingFailure
                |> Option.orElse (
                    effectiveFunctions
                    |> List.tryPick (fun function' ->
                        let problems =
                            RelationDescriptor.validateSignature
                                function'.HasReceiver
                                (function'.Parameters |> List.map _.Mode)
                                (MirParameterPassing.writeTokens
                                    typeDefinitions
                                    (function'.Parameters |> List.map _.Type))
                                function'.Relations

                        if not problems.IsEmpty then
                            Some $"function#{FunctionId.value function'.FunctionId} relation signature {problems}"
                        elif
                            not (
                                validBoundaryDescriptor
                                    function'.HasReceiver
                                    (function'.Parameters |> List.map _.Type)
                                    function'.ResultType
                                    function'.FailureType
                                    function'.Relations
                            )
                        then
                            Some $"function#{FunctionId.value function'.FunctionId} relation boundary"
                        else
                            None)
                )
                |> Option.orElse (
                    body.Interfaces
                    |> List.tryPick (fun interface' ->
                        if
                            interface'.FailureConversion
                            <> (Map.tryFind FromProtocol body.AuthenticatedProtocols = Some interface'.InterfaceId)
                        then
                            Some
                                $"interface#{InterfaceId.value interface'.InterfaceId} FailureConversion mismatch fromProtocol={Map.tryFind FromProtocol body.AuthenticatedProtocols}"
                        else
                            interface'.Methods
                            |> List.tryPick (fun method' ->
                                if not (validTypes.Contains method'.ResultType) then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} result #{TypeId.value method'.ResultType} is not a valid type"
                                elif method'.FailureType |> Option.exists (validTypes.Contains >> not) then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} failure {method'.FailureType |> Option.map TypeId.value} is not a valid type"
                                elif method'.HasDefault <> method'.DefaultImplementation.IsSome then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} default mismatch hasDefault={method'.HasDefault} impl={method'.DefaultImplementation |> Option.map FunctionId.value}"
                                else
                                    None))
                )
                |> Option.orElse (
                    body.Conformances
                    |> List.tryPick (fun conformance ->
                        match Map.tryFind conformance.InterfaceId interfacesById with
                        | None -> Some $"conformance#{ConformanceId.value conformance.ConformanceId} missing interface"
                        | Some interface' ->
                            let substitution =
                                (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                                @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                                |> Map.ofList
                                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                            interface'.Constraints
                            |> List.tryPick (fun prerequisite ->
                                let subject = substituteType substitution prerequisite.Subject
                                let arguments = prerequisite.Arguments |> List.map (substituteType substitution)

                                if
                                    MirMaterialization.prerequisitesSatisfied
                                        dispatch.Substitution
                                        conformance.Constraints
                                        [ { Subject = subject
                                            InterfaceId = prerequisite.InterfaceId
                                            Arguments = arguments } ]
                                then
                                    None
                                else
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} missing interface constraint subject=#{TypeId.value subject} iface=#{InterfaceId.value prerequisite.InterfaceId} args={arguments |> List.map TypeId.value}"))
                )
                |> Option.orElse (
                    body.Interfaces
                    |> List.tryPick (fun interface' ->
                        if
                            not interface'.Parameters.IsEmpty
                            && not (
                                not interface'.AssociatedConsts.IsEmpty
                                && interface'.Methods.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                            )
                            && not (
                                interface'.Parameters.Length = 1
                                && interface'.Constraints.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedConsts.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                                && interface'.Methods.Length = 1
                            )
                        then
                            Some
                                $"interface#{InterfaceId.value interface'.InterfaceId} parameterized shape params={interface'.Parameters.Length} methods={interface'.Methods.Length} assocTypes={interface'.AssociatedTypes.Length} consts={interface'.AssociatedConsts.Length} relations={interface'.AssociatedRelations.Length}"
                        else
                            None)
                )
                |> Option.orElse (
                    let triples =
                        body.Conformances
                        |> List.map (fun conformance ->
                            conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)

                    if (triples |> Set.ofList |> Set.count) <> triples.Length then
                        Some "duplicate conformance target/interface/arguments"
                    else
                        None
                )
                |> Option.orElse (
                    body.Conformances
                    |> List.tryPick (fun conformance ->
                        if
                            not conformance.Constraints.IsEmpty
                            && not (
                                (body.TypeApplications
                                 |> List.exists (fun application -> application.TypeId = conformance.TargetTypeId))
                                || constructors.ContainsKey conformance.TargetTypeId
                            )
                        then
                            Some
                                $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} has constraints without a type application"
                        elif not (validTypes.Contains conformance.TargetTypeId) then
                            Some
                                $"conformance#{ConformanceId.value conformance.ConformanceId} invalid target #{TypeId.value conformance.TargetTypeId}"
                        else
                            match Map.tryFind conformance.InterfaceId interfacesById with
                            | None -> None
                            | Some interface' ->
                                if conformance.AssociatedRelations.Length <> interface'.AssociatedRelations.Length then
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} associated relation count {conformance.AssociatedRelations.Length} vs {interface'.AssociatedRelations.Length}"
                                elif conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length then
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} associated type count {conformance.AssociatedTypes.Length} vs {interface'.AssociatedTypes.Length}"
                                elif
                                    conformance.Constraints
                                    |> List.exists (fun prerequisite ->
                                        not (
                                            validInterfaceArguments
                                                conformance.Parameters
                                                conformance.Constraints
                                                prerequisite.InterfaceId
                                                prerequisite.Arguments
                                        ))
                                then
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} constraint arguments are not admitted"
                                elif
                                    not (
                                        validInterfaceArguments
                                            conformance.Parameters
                                            conformance.Constraints
                                            conformance.InterfaceId
                                            conformance.InterfaceArguments
                                    )
                                then
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} interface arguments are not admitted"
                                else
                                    None)
                )
                |> Option.orElse (
                    Some
                        $"unclassified interface or conformance identity interfaces={body.Interfaces.Length} conformances={body.Conformances
                                                                                                                           |> List.map (fun conformance ->
                                                                                                                               ConformanceId.value conformance.ConformanceId,
                                                                                                                               TypeId.value conformance.TargetTypeId,
                                                                                                                               InterfaceId.value conformance.InterfaceId,
                                                                                                                               conformance.Parameters.Length,
                                                                                                                               conformance.Constraints.Length,
                                                                                                                               conformance.MethodBindings
                                                                                                                               |> List.map (fun binding -> FunctionId.value binding.Slot, FunctionId.value binding.Target))} uniqueTriples={(body.Conformances
                                                                                                                                                                                                                                             |> List.map (fun conformance -> conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                                                                                                                                                                                                                                             |> Set.ofList
                                                                                                                                                                                                                                             |> Set.count)}"
                )


    let structuralMetadata (types: MirTypeFacts) (effectiveTypes: MirTypeDefinition list) =
        let typeDefinitions = types.Definitions
        let fixedArrays = types.FixedArrays
        let effectiveFunctions = types.EffectiveFunctions
        let fields = types.Fields

        let valueCycles =
            SemanticTypeGraph.typesReachingCycles (Seq.append typeDefinitions.Keys fixedArrays.Keys) (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId -> [ fixedArrays[typeId].ElementTypeId ]
                | None -> []
                | Some definition ->
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.map _.Type)

        let storageReachableTypes =
            MirFacts.storageReachableTypes typeDefinitions fixedArrays effectiveTypes

        let closureEnvironmentOwners =
            let rec owners (value: MirValue) =
                let many values = values |> List.collect owners

                match value.Kind with
                | MirClosedThunk(_, captures, _, _, _) ->
                    [ match captures with
                      | (field, _) :: _ -> yield! Map.tryFind field fields |> Option.toList |> List.map fst
                      | [] -> ()
                      yield! captures |> List.map snd |> many ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values, _)
                | MirSumCase(_, _, values)
                | MirFixedArrayValue values -> many values
                | MirCallableCall(callable, values) -> many (callable :: values)
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _, _)
                | MirAwait nested
                | MirFixedArrayRepeat(nested, _) -> owners nested
                | MirBinary(left, _, right) -> many [ left; right ]
                | MirProduct(_, fields) -> fields |> List.map snd |> many
                | _ -> []

            let blockValues (block: MirBlock) =
                [ yield!
                      block.Instructions
                      |> List.choose (function
                          | MirSnapshotLocal(_, value)
                          | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                          | MirStoreField(_, _, value)
                          | MirEvaluate value -> Some value
                          | _ -> None)

                  match block.Terminator with
                  | Some(MirReturn value)
                  | Some(MirFail value)
                  | Some(MirTryResult(value, _, _, _, _))
                  | Some(MirBranch(value, _, _)) -> yield value
                  | Some(MirInvoke(_, values, _, _))
                  | Some(MirInvokeNoPanic(_, values, _))
                  | Some(MirInvokePanic(_, values, _, _))
                  | Some(MirInvokeFailurePanic(_, values, _, _, _))
                  | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                  | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                  | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                  | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                  | Some(MirBoxCreate(_, _, values, _, _, _))
                  | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> yield! values
                  | Some(MirListReserve(receiver, additional, _, _))
                  | Some(MirSystemListReserve(receiver, additional, _, _))
                  | Some(MirSmallListAdd(receiver, additional, _, _)) -> yield! [ receiver; additional ]
                  | Some(MirSmallListSet(receiver, index, value, _, _)) -> yield! [ receiver; index; value ]
                  | Some(MirCallableInvoke(callable, values, _, _, _)) -> yield! callable :: values
                  | _ -> () ]

            effectiveFunctions
            |> List.collect (_.Blocks >> List.collect blockValues >> List.collect owners)
            |> Set.ofList

        let containsScopedCallable root =
            let pending = Stack<TypeId>()
            let visited = HashSet<TypeId>()
            let mutable found = false
            pending.Push root

            while not found && pending.Count > 0 do
                let typeId = pending.Pop()

                if visited.Add typeId then
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirCallable contract } when contract.Scoped -> found <- true
                    | Some definition ->
                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.iter (fun field -> pending.Push field.Type)
                    | None -> ()

            found

        let scopedCarrier typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                definition.MoveOnlyRoot && definition.MustDropRoot && definition.NoSuspendRoot)

        let retainedCallbackBoundary (function': MirFunction) =
            let boundaryValue (value: MirValue) =
                match value.Kind with
                | MirBinary(_, (MirRetainedCallbackStart _ | MirStructuredChildStart _), _) -> true
                | MirLoadLocal local ->
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirSnapshotLocal(stored, value)
                        | (MirInitializeLocal(stored, value) | MirStoreLocal(stored, value)) when stored = local ->
                            Some value
                        | _ -> None)
                    |> function
                        | [ { Kind = MirBinary(_, (MirRetainedCallbackStart _ | MirStructuredChildStart _), _) } ] ->
                            true
                        | _ -> false
                | _ -> false

            let returns =
                function'.Blocks
                |> List.choose (fun block ->
                    match block.Terminator with
                    | Some(MirReturn value) -> Some value
                    | _ -> None)

            not returns.IsEmpty && (returns |> List.forall boundaryValue)

        let invalidScopedCallableEscape =
            (effectiveTypes
             |> List.exists (fun definition ->
                 not (closureEnvironmentOwners.Contains definition.TypeId)
                 && not (scopedCarrier definition.TypeId)
                 && (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                     |> List.exists (_.Type >> containsScopedCallable))))
            || (effectiveFunctions
                |> List.exists (fun function' ->
                    containsScopedCallable function'.ResultType
                    && not (retainedCallbackBoundary function')))

        { ValueCycles = valueCycles
          StorageReachableTypes = storageReachableTypes
          ClosureEnvironmentOwners = closureEnvironmentOwners
          InvalidScopedCallableEscape = invalidScopedCallableEscape }

    let invalidTypeShape (types: MirTypeFacts) (definition: MirTypeDefinition) =
        let builtins = types.Builtins
        let validTypes = types.ValidTypes
        let fixedArrays = types.FixedArrays

        // The empty-case update fact (R2-5) was checked against the declared roots in HIR
        // (HIR012); MIR's MoveOnlyRoot is verified HIR's closure over members, so MIR checks
        // that the fact is admissible for it.
        let invalidEmptyCaseUpdateFact =
            not (
                OwnershipObligations.emptyCaseUpdateFactAdmissible
                    definition.EmptyCaseUpdateEligible
                    (definition.Kind = MirUnion)
                    definition.MoveOnlyRoot
                    definition.MustDropRoot
                    (definition.Cases |> List.exists (fun case -> case.Fields.IsEmpty))
            )

        (match definition.Kind with
         | MirStruct
         | MirViewStruct -> not definition.Cases.IsEmpty
         | MirTuple elements ->
             not definition.Cases.IsEmpty
             || elements.Length <> definition.Fields.Length
             || List.exists2
                 (fun element (field: MirFieldDefinition) -> element <> field.Type)
                 elements
                 definition.Fields
         | MirEnum
         | MirFlagsEnum ->
             // Flags are tag-only finite scalars, same structural shape as enums.
             not definition.Fields.IsEmpty
             || definition.Cases.IsEmpty
             || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
         | MirUnion -> not definition.Fields.IsEmpty
         | MirFailureSet members ->
             not definition.Fields.IsEmpty
             || members.Length < 2
             || members.Length <> (members |> List.distinct).Length
             || members.Length <> definition.Cases.Length
             || (members.Length = definition.Cases.Length
                 && List.exists2
                     (fun member' (case: MirCaseDefinition) -> case.Fields |> List.map _.Type <> [ member' ])
                     members
                     definition.Cases)
         | MirOpaque representation when definition.InlineOpaque ->
             definition.Fields.IsEmpty
             || representation <> builtins.Unit
             || not definition.Cases.IsEmpty
         | MirOpaque representation ->
             definition.Fields.Length <> 1
             || definition.Fields.Head.Type <> representation
             || not definition.Cases.IsEmpty
         | MirSmallListIterator owner ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || not (validTypes.Contains owner)
         | MirErasedInterface _ -> not definition.Fields.IsEmpty || not definition.Cases.IsEmpty
         | MirRawPointer(_, payload) ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || not (validTypes.Contains payload)
         | MirCFunctionPointer(_, parameters, result) ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || (parameters |> List.exists (validTypes.Contains >> not))
             || not (validTypes.Contains result)
         | MirCallable contract ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || definition.MoveOnlyRoot <> CallableContract.moveOnlyRoot contract
             || definition.MustDropRoot <> CallableContract.mustDropRoot contract
             || (contract.MustDrop && contract.Invocation <> Take)
             || (contract.ParameterTypes |> List.exists (validTypes.Contains >> not))
             || not (validTypes.Contains contract.ResultType)
             || (contract.FailureType |> Option.exists (validTypes.Contains >> not))
             || (contract.Scoped && contract.Escaping)
             || contract.ParameterModes.Length <> contract.ParameterTypes.Length
         | MirBox payload ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || not (validTypes.Contains payload)
             || payload = builtins.Allocator
         | MirList payload
         | MirOwnedArray payload
         | MirShared payload
         | MirWeak payload
         | MirAtomic payload ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || not (validTypes.Contains payload)
             || payload = builtins.Allocator
         | MirSmallList(payload, storage, capacity) ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || not (validTypes.Contains payload)
             || not (fixedArrays.ContainsKey storage)
             || fixedArrays[storage].ElementTypeId <> payload
             || fixedArrays[storage].Length <> capacity
             || payload = builtins.Allocator
         | MirView payload
         | MirMutView payload
         | MirSpan payload
         | MirMutableSpan payload ->
             not definition.Fields.IsEmpty
             || not definition.Cases.IsEmpty
             || not (validTypes.Contains payload)
             || payload = builtins.Allocator)
        || FiniteScalarAdmission.invalid
            (IntegerConversion.admitted builtins)
            (match definition.Kind with
             | MirEnum -> true
             | _ -> false)
            (match definition.Kind with
             | MirFlagsEnum -> true
             | _ -> false)
            definition.FiniteScalar
            (definition.Cases
             |> List.map (fun case ->
                 { DiscriminantBits = case.DiscriminantBits
                   FlagsRole = case.FlagsRole
                   HasFields = not case.Fields.IsEmpty }))
        || invalidEmptyCaseUpdateFact


    // Whether a body's startup report plans disagree with its fallible Mains: the
    // signature, the generated reporter and cleanup functions and, at SemanticGeneric
    // (where conformances still exist), the nominal Display selection.
    let invalidEntryReports (types: MirTypeFacts) (calls: MirCallFacts) =
        let builtins = types.Builtins
        let body = types.Body
        let expectedPhase = types.ExpectedPhase
        let typeDefinitions = types.Definitions
        let fixedArrays = types.FixedArrays
        let signatures = types.Signatures
        let effectiveFunctions = types.EffectiveFunctions
        let functionRoles = calls.FunctionRoles

        (body.MainFunctionId
         |> Option.bind (fun main ->
             Map.tryFind main signatures
             |> Option.map (fun (_, _, _, failure) ->
                 failure.IsSome && not (Map.containsKey main body.EntryFailureReports)))
         |> Option.defaultValue false)
        || (body.EntryFailureReports
            |> Map.exists (fun main plan ->
                match Map.tryFind main signatures with
                | Some(_, _, _, Some failure) ->
                    let selectedDisplay () =
                        Map.tryFind DisplayFormatProtocol body.AuthenticatedProtocols
                        |> Option.exists (fun protocol ->
                            match
                                selectExactConformance
                                    types.Constructors
                                    types.TypeApplications
                                    typeDefinitions
                                    fixedArrays
                                    types.Conformances
                                    failure
                                    protocol
                                    []
                            with
                            | ExactConformance _ -> true
                            | _ -> false)

                    let hasSink = Map.containsKey ErrorOutputType body.AuthenticatedTypes

                    let reporterValid =
                        match plan.Reporter with
                        | Some reporter ->
                            Map.tryFind reporter signatures = Some([ Take ], [ failure ], builtins.Unit, None)
                            && Map.tryFind reporter functionRoles = Some [ Ordinary ]
                        | None ->
                            plan.MissingFormattingSink
                            && not (body.RequireExecutableEntry && body.MainFunctionId = Some main)

                    let cleanupValid =
                        match plan.Cleanup with
                        | None -> not (types.RequiresCleanup failure)
                        | Some target ->
                            (effectiveFunctions
                             |> List.exists (fun function' ->
                                 function'.FunctionId = target
                                 && function'.IsCleanup
                                 && function'.OwnerTypeId = Some failure))
                            || (body.ImportedFunctions
                                |> List.exists (fun function' ->
                                    function'.FunctionId = target
                                    && function'.IsCleanup
                                    && function'.OwnerTypeId = Some failure))

                    // Nominal Display selection is observable only while compile-time
                    // conformances are present (SemanticGeneric). Later phases strip them;
                    // there the report is sealed by the phase authority (MIR063).
                    let selectionMismatch =
                        expectedPhase = SemanticGeneric
                        && (plan.Formatted <> (selectedDisplay () && hasSink)
                            || plan.MissingFormattingSink <> (selectedDisplay () && not hasSink))

                    System.String.IsNullOrWhiteSpace plan.TypeName
                    || selectionMismatch
                    || (plan.Formatted && (plan.Reporter.IsNone || plan.MissingFormattingSink))
                    || not reporterValid
                    || not cleanupValid
                | _ -> true))

    // All eager family checks are complete. Preserve the original short-circuit
    // diagnostic chain: effect re-observation and structural rejection occur only
    // after every preceding branch has passed, including the diagnostic List.find.
    let verifyProgramMetadata
        (types: MirTypeFacts)
        (calls: MirCallFacts)
        (structural: MirStructuralMetadataFacts)
        (hidden: MirHiddenMetadataFacts)
        (checks: MirProgramMetadataChecks)
        (effectiveTypes: MirTypeDefinition list)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        bodyCount
        // Every function's parameters and declared locals: each is declared once in its function.
        (localIds: (FunctionId * LocalId) list)
        =
        let builtins = types.Builtins
        let body = types.Body
        let expectedPhase = types.ExpectedPhase
        let typeDefinitions = types.Definitions
        let fixedArrays = types.FixedArrays
        let fields = types.Fields
        let validTypes = types.ValidTypes
        let signatures = types.Signatures
        let effectiveFunctions = types.EffectiveFunctions
        let functionRoles = calls.FunctionRoles
        let effectFunctionSafe = effectFunctionSafe types calls
        let functionNonBlocking = functionNonBlocking types calls
        let functionBodyEffectFacts = functionBodyEffectFacts types
        let invalidTypeShape = invalidTypeShape types
        let valueCycles = structural.ValueCycles
        let closureEnvironmentOwners = structural.ClosureEnvironmentOwners
        let invalidScopedCallableEscape = structural.InvalidScopedCallableEscape
        let invalidTransferPlacement = checks.InvalidTransferPlacement
        let invalidTakeDispositions = calls.InvalidTakeDispositions
        let invalidGenericMetadata = checks.InvalidGenericMetadata
        let invalidSourceMetadata = checks.InvalidSourceMetadata
        let invalidAccessMetadata = checks.InvalidAccessMetadata
        let invalidInterfaceMetadata = checks.InvalidInterfaceMetadata
        let invalidCleanupRoles = checks.InvalidCleanupRoles
        let invalidOpaqueTypePositions = hidden.InvalidOpaqueTypePositions
        let invalidHiddenInterfaceMetadata = hidden.InvalidHiddenInterfaceMetadata
        let invalidOpaqueMetadata = hidden.InvalidOpaqueMetadata
        let invalidOpaquePackOrigins = hidden.InvalidOpaquePackOrigins
        let invalidErasedMetadata = hidden.InvalidErasedMetadata
        let invalidErasedPackOrigins = hidden.InvalidErasedPackOrigins
        let invalidErasedTypePositions = hidden.InvalidErasedTypePositions

        let invalidEntryReports = invalidEntryReports types calls

        if invalidEntryReports then
            Error "MIR009 invalid startup failure report"
        elif invalidTransferPlacement.IsSome then
            let origin =
                body.FunctionOrigins
                |> List.tryFind (fun row -> row.FunctionId = invalidTransferPlacement.Value)
                |> Option.map (fun row -> row.Origin.Start)

            Error
                $"MIR056 invalid storage transfer placement in {body.ModuleName}, function#{FunctionId.value invalidTransferPlacement.Value}, source offset {origin}"
        elif checks.InvalidFailureSetNarrowing then
            Error "MIR086 failure-set narrowing is not selected by its membership test"
        // The retention summaries come first: the dispositions are read through them.
        elif calls.InvalidTakeRetentions.IsSome then
            Error(
                MirTakeRetention.report
                    body.ImportedFunctionTemplateIds
                    (fun functionId ->
                        body.FunctionApplications
                        |> List.tryFind (fun application -> application.FunctionId = functionId)
                        |> Option.map _.TemplateFunctionId)
                    (fun template ->
                        body.FunctionTemplates
                        |> List.tryFind (fun candidate -> candidate.Function.FunctionId = template)
                        |> Option.map (fun candidate -> StableKey.value candidate.Function.StableKey.Declaration))
                    (fun functionId ->
                        body.FunctionOrigins
                        |> List.tryFind (fun row -> row.FunctionId = functionId)
                        |> Option.map (fun row -> row.Origin.Start))
                    body.ModuleName
                    calls.InvalidTakeRetentions.Value
            )
        elif invalidTakeDispositions then
            Error "MIR057 invalid fallible Take disposition"
        elif invalidGenericMetadata then
            Error "MIR030 invalid generic application metadata"
        elif
            (body.ImportedFunctions
             |> List.exists (fun function' ->
                 function'.NonBlocking <> (function'.Blocking = BlockingPolicy.NonBlocking)))
            || (body.Interfaces
                |> List.collect _.Methods
                |> List.exists (fun method' -> method'.NonBlocking <> (method'.Blocking = BlockingPolicy.NonBlocking)))
            || (typeDefinitions
                |> Map.values
                |> Seq.exists (fun definition ->
                    match definition.Kind with
                    | MirCallable contract -> contract.NonBlocking <> (contract.Blocking = BlockingPolicy.NonBlocking)
                    | _ -> false))
        then
            Error "MIR059 invalid finite effect or Blocking metadata"
        elif
            effectiveFunctions
            |> List.exists (fun function' ->
                (function'.Pure && not function'.NoAlloc)
                || ((function'.Pure || function'.NoAlloc)
                    && not (effectFunctionSafe function'.Pure Set.empty function'.FunctionId))
                || (function'.NonBlocking
                    && not (functionNonBlocking Set.empty function'.FunctionId))
                || function'.NonBlocking <> (function'.Blocking = BlockingPolicy.NonBlocking)
                || not (
                    EffectFacts.within
                        { Domains = function'.Effects
                          Blocking = function'.Blocking }
                        (functionBodyEffectFacts function'.FunctionId)
                ))
        then
            let function' =
                effectiveFunctions
                |> List.find (fun function' ->
                    (function'.Pure && not function'.NoAlloc)
                    || ((function'.Pure || function'.NoAlloc)
                        && not (effectFunctionSafe function'.Pure Set.empty function'.FunctionId))
                    || (function'.NonBlocking
                        && not (functionNonBlocking Set.empty function'.FunctionId))
                    || function'.NonBlocking <> (function'.Blocking = BlockingPolicy.NonBlocking)
                    || not (
                        EffectFacts.within
                            { Domains = function'.Effects
                              Blocking = function'.Blocking }
                            (functionBodyEffectFacts function'.FunctionId)
                    ))

            Error $"MIR059 function #{FunctionId.value function'.FunctionId} exceeds declared effect ceiling"
        elif
            typeDefinitions.Count <> effectiveTypes.Length
            || fixedArrays.Count <> body.FixedArrays.Length
            || (body.FixedArrays
                |> List.map (fun array -> array.ElementTypeId, array.Length)
                |> Set.ofList
                |> Set.count)
               <> body.FixedArrays.Length
            || (body.FixedArrays
                |> List.exists (fun array ->
                    array.TypeId = array.ElementTypeId
                    || typeDefinitions.ContainsKey array.TypeId
                    || not (validTypes.Contains array.ElementTypeId)
                    || valueCycles.Contains array.TypeId))
            || cases.Count
               <> (effectiveTypes |> List.sumBy (fun definition -> definition.Cases.Length))
            || fields.Count
               <> (effectiveTypes
                   |> List.sumBy (fun definition ->
                       definition.Fields.Length
                       + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
            || (effectiveTypes
                |> List.exists (fun definition ->
                    let opaqueAllocator =
                        match definition.Kind with
                        | MirOpaque representation -> representation = builtins.Allocator
                        | _ -> false

                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field ->
                        not (validTypes.Contains field.Type)
                        || (field.Type = builtins.Allocator
                            && not opaqueAllocator
                            && not (closureEnvironmentOwners.Contains definition.TypeId)))))
            || (effectiveTypes |> List.exists invalidTypeShape)
            || invalidScopedCallableEscape
            || (effectiveTypes
                |> List.exists (fun definition -> valueCycles.Contains definition.TypeId))
        then
            Error "MIR019 invalid type definitions"
        elif invalidOpaqueTypePositions then
            Error "MIR058 invalid opaque static type position"
        elif invalidHiddenInterfaceMetadata then
            Error "MIR060 hidden type in interface or conformance metadata"
        elif invalidSourceMetadata.IsSome then
            Error $"MIR064 invalid source map metadata: {invalidSourceMetadata.Value}"
        elif invalidAccessMetadata then
            Error "MIR061 invalid access summary path"
        elif invalidInterfaceMetadata.IsSome then
            Error
                $"MIR027 invalid interface or conformance identity (phase={expectedPhase}): {invalidInterfaceMetadata.Value}"
        elif invalidOpaqueMetadata.IsSome then
            Error $"MIR058 invalid opaque static metadata: {invalidOpaqueMetadata.Value}"
        elif invalidOpaquePackOrigins then
            Error "MIR058 invalid opaque static pack origin"
        elif invalidErasedMetadata then
            Error "MIR060 invalid erased interface metadata"
        elif invalidErasedPackOrigins then
            Error "MIR060 invalid erased interface pack origin"
        elif invalidErasedTypePositions then
            Error "MIR060 invalid erased interface type position"
        elif
            invalidCleanupRoles
            || signatures.Count <> effectiveFunctions.Length + body.ImportedFunctions.Length
            || bodyCount <> effectiveFunctions.Length
            || (localIds |> Set.ofList |> Set.count) <> localIds.Length
            || (match body.RequireExecutableEntry, body.MainFunctionId with
                | false, None -> false
                | false, Some _
                | true, None -> true
                | true, Some main ->
                    match Map.tryFind main signatures, Map.tryFind main functionRoles with
                    | Some([], [], result, failure), Some [] when
                        result = builtins.I32 || (result = builtins.Unit && failure.IsSome)
                        ->
                        false
                    | Some([ Look ], [ allocator ], result, failure), Some [ StorageDestination ] when
                        allocator = builtins.Allocator
                        && (result = builtins.I32 || (result = builtins.Unit && failure.IsSome))
                        ->
                        false
                    | _ -> true)
        then
            Error "MIR009 invalid function identity"
        else
            Ok()
