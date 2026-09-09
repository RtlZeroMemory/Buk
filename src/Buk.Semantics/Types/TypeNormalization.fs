// What this file is:
// TypeNormalization owns substitution, associated selection and prerequisite proof.
// What it does:
// Matches structural contracts and conformance heads, fills constructor holes and interns substituted
// types through SemanticTypeCatalog, using semantic facts without source or wire keys.
// Why and how:
// Compilation-local facts distinguish registered rules from completed associated
// bindings; readiness enables selection at the existing completion boundary.
// Substitution, selection and prerequisite proof form one genuine recursive group.
// Each run retains context advances and semantic failures; adapters own diagnostics.
// Active associated selections are removed in finally, including failed selection.
// Represented imports retain compilation-local concreteness/matching budgets;
// the wire adapter uses semantic shape demands to preserve reserved-key IDs.
// Pure shape matching groups callable members so callers retain their established
// traversal and work-accounting order while sharing exact authority/effect checks.
namespace Buk.Semantics

open Buk.Base
open System.Collections.Generic

[<RequireQualifiedAccess>]
module TypeNormalization =
    type AssociatedTypeSlot =
        { InterfaceId: InterfaceId
          Name: string
          SelfTypeId: TypeId
          Parameters: SemanticGenericParameter list
          BindingCount: int }

    type ConformanceRule =
        { ConformanceId: ConformanceId
          Parent: ConformanceId option
          Parameters: SemanticGenericParameter list
          Target: TypeId
          InterfaceId: InterfaceId
          Arguments: TypeId list
          Prerequisites: SemanticConstraint list
          AssociatedTypes: (string * TypeId) list option }

    type RuleOrigin =
        | ImportedRule
        | DeclaredRule

    type private InterfaceFacts =
        { SelfTypeId: TypeId
          Parameters: SemanticGenericParameter list
          Prerequisites: SemanticConstraint list }

    type RepresentedProduct =
        | CallableInstance of source: TypeId * instance: TypeId * contract: CallableContract
        | FixedArrayInstance of SemanticFixedArray
        | ApplicationInstance of SemanticTypeApplication

    type Reconstruction =
        private
            { Catalog: SemanticTypeCatalog.Catalog
              Templates: Map<TypeId, SemanticTypeTemplate>
              SymbolicTypes: Set<TypeId>
              ClosedFields: HashSet<TypeId>
              ConcreteTypes: Dictionary<TypeId, bool>
              Products: ResizeArray<RepresentedProduct>
              mutable ConcreteWork: int64
              mutable MatchWork: int }

    type State =
        private
            { Catalog: SemanticTypeCatalog.Catalog
              Interfaces: Dictionary<InterfaceId, InterfaceFacts>
              Slots: Dictionary<TypeId, AssociatedTypeSlot>
              Rules: Dictionary<ConformanceId, ConformanceRule>
              ImportedRules: ResizeArray<ConformanceId>
              DeclaredRules: ResizeArray<ConformanceId>
              ActiveAssociated: HashSet<TypeId * TypeId list>
              mutable Reconstruction: Reconstruction option
              mutable AssociatedReady: bool }

    let create catalog =
        { Catalog = catalog
          Interfaces = Dictionary()
          Slots = Dictionary()
          Rules = Dictionary()
          ImportedRules = ResizeArray()
          DeclaredRules = ResizeArray()
          ActiveAssociated = HashSet()
          Reconstruction = None
          AssociatedReady = false }

    // Represented applications carry exact field/case recipes. Their reconstruction
    // queries and work budgets live for this compilation, while the catalogue owns
    // each resulting representation. Open declaration substitution has no recipes.
    let beginReconstruction state symbolicTypes (templates: SemanticTypeTemplate list) applications =
        applications
        |> List.iter (SemanticTypeCatalog.registerRepresentation state.Catalog)

        let reconstruction =
            { Catalog = state.Catalog
              Templates =
                templates
                |> List.map (fun template -> template.Definition.TypeId, template)
                |> Map.ofList
              SymbolicTypes = symbolicTypes
              ClosedFields = HashSet()
              ConcreteTypes = Dictionary()
              Products = ResizeArray()
              ConcreteWork = 0L
              MatchWork = 0 }

        state.Reconstruction <- Some reconstruction
        reconstruction

    let takeRepresentedProducts reconstruction =
        let products = reconstruction.Products |> Seq.toList
        reconstruction.Products.Clear()
        products

    // Expanded frames compute only after their children have memoized results.
    // An active back edge is conservatively nonconcrete. Both the cache and the
    // charged node/edge work span this reconstruction, not an individual query.
    let isConcrete (reconstruction: Reconstruction) root =
        let catalog = reconstruction.Catalog
        let active = HashSet<TypeId>()
        let pending = Stack<TypeId * bool>()
        pending.Push(root, false)

        let charge amount =
            reconstruction.ConcreteWork <- reconstruction.ConcreteWork + amount

            if reconstruction.ConcreteWork > 1048576L then
                invalidOp "BND001 source-free type concreteness exceeds the admitted work budget"

        let children typeId =
            match
                SemanticTypeCatalog.tryCallable catalog typeId,
                SemanticTypeCatalog.tryRepresentation catalog typeId,
                SemanticTypeCatalog.tryFixedArray catalog typeId
            with
            | Some contract, _, _ ->
                contract.ParameterTypes
                @ [ contract.ResultType ]
                @ (contract.FailureType |> Option.toList)
            | None, Some application, _ -> application.Arguments
            | None, None, Some array -> [ array.ElementTypeId ]
            | _ -> []

        while pending.Count > 0 do
            charge 1L
            let typeId, expanded = pending.Pop()

            if reconstruction.ConcreteTypes.ContainsKey typeId then
                ()
            elif reconstruction.SymbolicTypes.Contains typeId then
                reconstruction.ConcreteTypes[typeId] <- false
            elif expanded then
                active.Remove typeId |> ignore
                let dependencies = children typeId
                charge (int64 dependencies.Length)

                reconstruction.ConcreteTypes[typeId] <-
                    dependencies |> List.forall (fun child -> reconstruction.ConcreteTypes[child])
            elif active.Add typeId then
                let dependencies = children typeId
                pending.Push(typeId, true)

                for child in List.rev dependencies do
                    if not (reconstruction.ConcreteTypes.ContainsKey child) then
                        pending.Push(child, false)
            else
                reconstruction.ConcreteTypes[typeId] <- false

        reconstruction.ConcreteTypes[root]

    let registerInterface state (interface': SemanticInterface<'Constant>) =
        state.Interfaces[interface'.InterfaceId] <-
            { SelfTypeId = interface'.SelfTypeId
              Parameters = interface'.Parameters
              Prerequisites = interface'.Constraints }

        for name, slot, _ in interface'.AssociatedTypes do
            state.Slots[slot] <-
                { InterfaceId = interface'.InterfaceId
                  Name = name
                  SelfTypeId = interface'.SelfTypeId
                  Parameters = interface'.Parameters
                  BindingCount = interface'.AssociatedTypes.Length }

    let registerRule state origin rule =
        if not (state.Rules.ContainsKey rule.ConformanceId) then
            match origin with
            | ImportedRule -> state.ImportedRules.Add rule.ConformanceId
            | DeclaredRule -> state.DeclaredRules.Add rule.ConformanceId

        state.Rules[rule.ConformanceId] <- rule

    let setParent state conformanceId parent =
        state.Rules[conformanceId] <-
            { state.Rules[conformanceId] with
                Parent = parent }

    let completeAssociatedTypes state conformanceId types =
        state.Rules[conformanceId] <-
            { state.Rules[conformanceId] with
                AssociatedTypes = Some types }

    // Registration and completion are different phases. The initial declaration
    // pass retains symbolic associated applications even for imported rules; only
    // the existing associated-completion boundary makes selection available.
    let enableAssociatedSelection state = state.AssociatedReady <- true

    let associatedSlot state slot = state.Slots[slot]

    type ConstructorFailure =
        | InvalidConstructorApplication of string
        | UnavailableConstructorTemplate

    // A constructor parameter may remain symbolic. Only an actual constructor
    // fills holes; another parameter is reusable only at the same arity. The
    // caller performs the resulting ordinary application request, preserving its
    // normalizing demand boundary and source diagnostic classification.
    let applyConstructor catalog builtins substitution (parameter: SemanticGenericParameter) arguments =
        match Map.tryFind parameter.TypeId substitution with
        | None -> Ok None
        | Some replacement ->
            match SemanticTypeCatalog.tryConstructor catalog replacement with
            | Some constructor ->
                match
                    Hkt.apply arguments constructor,
                    SemanticTypeCatalog.tryTemplate catalog builtins constructor.TemplateTypeId
                with
                | Ok completed, Some template -> Ok(Some(template, completed))
                | Error message, _ -> Error(InvalidConstructorApplication message)
                | _, None -> Error UnavailableConstructorTemplate
            | None ->
                match SemanticTypeCatalog.tryParameter catalog replacement with
                | Some({ Kind = ConstructorKind arity } as parameter) when arity = arguments.Length ->
                    Ok(Some(ParameterTemplate parameter, arguments))
                | _ -> Ok None

    type ShapeMatch =
        | Members of (TypeId * TypeId) list
        | CallableMembers of
            parameters: (TypeId * TypeId) list *
            result: (TypeId * TypeId) *
            failure: (TypeId * TypeId) list

    let sameCallableShape (left: CallableContract) (right: CallableContract) =
        left.UnsafeCallerObligation = right.UnsafeCallerObligation
        && left.Scoped = right.Scoped
        && left.Escaping = right.Escaping
        && left.NoAlloc = right.NoAlloc
        && left.NonBlocking = right.NonBlocking
        && left.Effects = right.Effects
        && left.Blocking = right.Blocking
        && left.NoPanic = right.NoPanic
        && left.NoTrap = right.NoTrap
        && left.Invocation = right.Invocation
        && left.ParameterModes = right.ParameterModes
        && left.ParameterTypes.Length = right.ParameterTypes.Length
        && left.FailureType.IsSome = right.FailureType.IsSome
        && left.Execution = right.Execution

    let matchShape catalog expected found =
        match SemanticTypeCatalog.tryConstructor catalog expected, SemanticTypeCatalog.tryConstructor catalog found with
        | Some left, Some right when
            left.TemplateTypeId = right.TemplateTypeId
            && left.Arguments.Length = right.Arguments.Length
            ->
            let pairs = List.zip left.Arguments right.Arguments

            if
                pairs
                |> List.forall (function
                    | None, None
                    | Some _, Some _ -> true
                    | _ -> false)
            then
                pairs
                |> List.choose (function
                    | Some left, Some right -> Some(left, right)
                    | _ -> None)
                |> Members
                |> Some
            else
                None
        | _ ->
            match
                SemanticTypeCatalog.tryApplicationById catalog expected,
                SemanticTypeCatalog.tryApplicationById catalog found
            with
            | Some left, Some right when
                left.TemplateTypeId = right.TemplateTypeId
                && left.Arguments.Length = right.Arguments.Length
                ->
                Some(Members(List.zip left.Arguments right.Arguments))
            | _ ->
                match
                    SemanticTypeCatalog.tryCallable catalog expected, SemanticTypeCatalog.tryCallable catalog found
                with
                | Some left, Some right when sameCallableShape left right ->
                    Some(
                        CallableMembers(
                            List.zip left.ParameterTypes right.ParameterTypes,
                            (left.ResultType, right.ResultType),
                            List.zip (left.FailureType |> Option.toList) (right.FailureType |> Option.toList)
                        )
                    )
                | _ ->
                    match SemanticTypeCatalog.tryTuple catalog expected, SemanticTypeCatalog.tryTuple catalog found with
                    | Some left, Some right when left.Length = right.Length -> Some(Members(List.zip left right))
                    | _ ->
                        match
                            SemanticTypeCatalog.tryFixedArray catalog expected,
                            SemanticTypeCatalog.tryFixedArray catalog found
                        with
                        | Some left, Some right when left.Length = right.Length ->
                            Some(Members [ left.ElementTypeId, right.ElementTypeId ])
                        | _ -> None

    type Failure =
        | AllocatorTypeArgument
        | BoxTypeArgument of template: TypeId
        | ConstructorApplicationFailure of ConstructorFailure
        | ExpandingValueLayout of template: TypeId
        | RecursiveAssociatedType of slot: TypeId

    type Outcome<'Value> =
        { Value: 'Value
          Context: SemanticContext
          Failures: Failure list }

    type private Run =
        { State: State
          mutable Context: SemanticContext
          Failures: ResizeArray<Failure> }

    let applicationTemplate state builtins (application: SemanticTypeCatalog.Application) =
        SemanticTypeCatalog.tryTemplate state.Catalog builtins application.TemplateTypeId
        |> Option.defaultValue (AssociatedTemplate application.TemplateTypeId)

    // Source matching visits the target first and callable parameters before the
    // result. Reconstruction retains its original stack root order/result-first
    // callable order and cumulative work limit; partial bindings are source-only.
    let private matchHead state (rule: ConformanceRule) subject (arguments: TypeId list) =
        if rule.Arguments.Length <> arguments.Length then
            None
        else
            let children expected found =
                matchShape state.Catalog expected found
                |> Option.map (function
                    | Members pairs -> pairs
                    | CallableMembers(parameters, result, failure) ->
                        if state.Reconstruction.IsSome then
                            result :: parameters @ failure
                        else
                            parameters @ [ result ] @ failure)

            let charge () =
                match state.Reconstruction with
                | None -> ()
                | Some reconstruction ->
                    reconstruction.MatchWork <- reconstruction.MatchWork + 1

                    if reconstruction.MatchWork > 1048576 then
                        invalidOp "BND001 source-free conformance matching exceeds the admitted work budget"

            let pairs = List.zip (rule.Target :: rule.Arguments) (subject :: arguments)

            SemanticTypeGraph.tryMatchPairs
                charge
                (rule.Parameters |> List.map _.TypeId |> Set.ofList)
                children
                (if state.Reconstruction.IsSome then
                     pairs
                 else
                     List.rev pairs)
            |> Option.filter (fun bindings ->
                state.Reconstruction.IsNone
                || rule.Parameters
                   |> List.forall (fun parameter -> bindings.ContainsKey parameter.TypeId))

    type SubstitutionShape =
        | TupleShape
        | CallableShape of CallableContract
        | FixedArrayShape of SemanticFixedArray
        | ApplicationShape of SemanticTypeCatalog.Application

    type private SubstitutionFrame =
        { TypeId: TypeId
          Shape: SubstitutionShape
          mutable Remaining: TypeId list
          Values: ResizeArray<TypeId> }

    type SubstitutionCursor =
        private
            { Active: HashSet<TypeId>
              Frames: Stack<SubstitutionFrame>
              Resolved: Dictionary<TypeId, TypeId>
              mutable Next: TypeId option
              mutable Result: TypeId }

    type SubstitutionStep =
        | SubstitutionFinished of TypeId
        | SubstitutionDemand of TypeId * SubstitutionShape * TypeId list

    let beginSubstitution (visiting: Set<TypeId>) root =
        { Active = HashSet(visiting)
          Frames = Stack()
          Resolved = Dictionary()
          Next = Some root
          Result = root }

    // The shared walk yields a completed semantic shape before its representation
    // is interned. Wire adapters honor pre-existing key reservations before ID
    // allocation; source and represented imports finish through this module.
    // Frames retain per-edge source results; reconstruction preserves its per-run
    // memo and active-cycle behavior. No callback is retained.
    let advanceSubstitution state cursor substitution completed =
        let catalog = state.Catalog
        let frames = cursor.Frames
        let resolved = cursor.Resolved
        let active = cursor.Active
        let mutable demand = None

        let deliver value =
            if frames.Count = 0 then
                cursor.Result <- value
            else
                frames.Peek().Values.Add value

        let complete value =
            let frame = frames.Pop()

            if state.Reconstruction.IsSome then
                resolved[frame.TypeId] <- value

            active.Remove frame.TypeId |> ignore
            deliver value

        completed |> Option.iter complete

        while demand.IsNone && (cursor.Next.IsSome || frames.Count > 0) do
            match cursor.Next with
            | Some typeId ->
                cursor.Next <- None

                match Map.tryFind typeId substitution with
                | Some replacement ->
                    if state.Reconstruction.IsSome then
                        resolved[typeId] <- replacement

                    deliver replacement
                | None when resolved.ContainsKey typeId -> deliver resolved[typeId]
                | None when active.Contains typeId ->
                    if state.Reconstruction.IsSome then
                        resolved[typeId] <- typeId

                    deliver typeId
                | None ->
                    let shape =
                        match
                            SemanticTypeCatalog.tryTuple catalog typeId,
                            SemanticTypeCatalog.tryCallable catalog typeId,
                            SemanticTypeCatalog.tryApplicationById catalog typeId
                        with
                        | Some elements, _, _ when state.Reconstruction.IsNone -> Some(TupleShape, elements)
                        | _, Some contract, _ ->
                            Some(
                                CallableShape contract,
                                contract.ParameterTypes
                                @ [ contract.ResultType ]
                                @ (contract.FailureType |> Option.toList)
                            )
                        | _, _, Some application -> Some(ApplicationShape application, application.Arguments)
                        | _ ->
                            SemanticTypeCatalog.tryFixedArray catalog typeId
                            |> Option.map (fun array -> FixedArrayShape array, [ array.ElementTypeId ])

                    match shape with
                    | None ->
                        if state.Reconstruction.IsSome then
                            resolved[typeId] <- typeId

                        deliver typeId
                    | Some(shape, children) ->
                        active.Add typeId |> ignore

                        frames.Push
                            { TypeId = typeId
                              Shape = shape
                              Remaining = children
                              Values = ResizeArray() }
            | None ->
                let frame = frames.Peek()

                match frame.Remaining with
                | child :: rest ->
                    frame.Remaining <- rest
                    cursor.Next <- Some child
                | [] ->
                    match resolved.TryGetValue frame.TypeId with
                    | true, value -> complete value
                    | _ -> demand <- Some(SubstitutionDemand(frame.TypeId, frame.Shape, frame.Values |> Seq.toList))

        demand |> Option.defaultValue (SubstitutionFinished cursor.Result)

    let rec private substituteIn run substitution (visiting: Set<TypeId>) root =
        let catalog = run.State.Catalog
        let builtins = SemanticContext.builtins run.Context
        let cursor = beginSubstitution visiting root

        let finish typeId shape values =

            match shape with
            | TupleShape ->
                let result, context = SemanticTypeCatalog.requestTuple catalog run.Context values
                run.Context <- context
                result
            | CallableShape contract ->
                let parameters, results = List.splitAt contract.ParameterTypes.Length values

                let contract =
                    { contract with
                        ParameterTypes = parameters
                        ResultType = results.Head
                        FailureType =
                            if contract.FailureType.IsSome then
                                Some results.Tail.Head
                            else
                                None }

                let existing = SemanticTypeCatalog.tryCallableByShape catalog contract

                let result, context =
                    SemanticTypeCatalog.requestCallable catalog run.Context contract

                run.Context <- context

                match run.State.Reconstruction, existing with
                | Some reconstruction, None -> reconstruction.Products.Add(CallableInstance(typeId, result, contract))
                | _ -> ()

                result
            | FixedArrayShape array ->
                let existing =
                    SemanticTypeCatalog.tryFixedArrayByShape catalog values.Head array.Length

                let result, context =
                    SemanticTypeCatalog.requestFixedArray catalog run.Context values.Head array.Length

                run.Context <- context

                match run.State.Reconstruction, existing with
                | Some reconstruction, None ->
                    reconstruction.Products.Add(
                        FixedArrayInstance
                            { TypeId = result
                              ElementTypeId = values.Head
                              Length = array.Length }
                    )
                | _ -> ()

                result
            | ApplicationShape application when run.State.Reconstruction.IsSome ->
                completeRepresentationIn run run.State.Reconstruction.Value application values
            | ApplicationShape application ->
                let template = applicationTemplate run.State builtins application

                match template with
                | ParameterTemplate parameter ->
                    match applyConstructor catalog builtins substitution parameter values with
                    | Ok(Some(template, arguments)) -> requestApplicationIn run template arguments
                    | Ok None -> typeId
                    | Error problem ->
                        run.Failures.Add(ConstructorApplicationFailure problem)
                        typeId
                | _ ->
                    match SemanticTypeCatalog.tryApplication catalog application.TemplateTypeId values with
                    | Some existing -> existing
                    | None when cursor.Active.Contains application.TemplateTypeId ->
                        run.Failures.Add(ExpandingValueLayout application.TemplateTypeId)
                        typeId
                    | None -> requestApplicationIn run template values

        let mutable step = advanceSubstitution run.State cursor substitution None
        let mutable result = None

        while result.IsNone do
            match step with
            | SubstitutionFinished value -> result <- Some value
            | SubstitutionDemand(typeId, shape, values) ->
                let value = finish typeId shape values
                step <- advanceSubstitution run.State cursor substitution (Some value)

        result.Value

    and private closeRepresentationIn run reconstruction typeId templateId (arguments: TypeId list) =
        match Map.tryFind templateId reconstruction.Templates with
        | Some template when
            template.Parameters.Length = arguments.Length
            && reconstruction.ClosedFields.Add typeId
            ->
            let substitution =
                List.zip template.Parameters arguments
                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                |> Map.ofList

            (template.Definition.Fields
             @ (template.Definition.Cases |> List.collect _.Fields))
            |> List.iter (fun field -> substituteIn run substitution Set.empty field.Type |> ignore)
        | _ -> ()

    and private completeRepresentationIn run reconstruction (application: SemanticTypeCatalog.Application) arguments =
        let catalog = run.State.Catalog
        // A represented demand normalizes first. Its field closure runs before
        // the next sibling, including cache hits, so type discovery order survives.
        match normalizeAssociatedIn run application.TemplateTypeId arguments with
        | Some replacement -> replacement
        | None ->
            match SemanticTypeCatalog.tryApplication catalog application.TemplateTypeId arguments with
            | Some replacement ->
                closeRepresentationIn run reconstruction replacement application.TemplateTypeId arguments
                replacement
            | None when arguments = application.Arguments -> application.TypeId
            | None ->
                let source =
                    SemanticTypeCatalog.tryRepresentation catalog application.TypeId
                    |> Option.defaultWith (fun () -> invalidOp "represented application has no field/case recipe")

                let replacement, context =
                    SemanticTypeCatalog.requestApplication catalog run.Context application.TemplateTypeId arguments

                run.Context <- context

                let fields =
                    source.FieldIds
                    |> List.map (fun (template, _) ->
                        let field, context = SemanticContext.addField run.Context
                        run.Context <- context
                        template, field)

                let cases =
                    source.CaseIds
                    |> List.map (fun (template, _) ->
                        let caseId, context = SemanticContext.addCase run.Context
                        run.Context <- context
                        template, caseId)

                let generated =
                    { TypeId = replacement
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = arguments
                      FieldIds = fields
                      CaseIds = cases
                      Concrete = arguments |> List.forall (isConcrete reconstruction) }

                SemanticTypeCatalog.registerRepresentation catalog generated
                reconstruction.Products.Add(ApplicationInstance generated)
                closeRepresentationIn run reconstruction replacement application.TemplateTypeId arguments
                replacement

    and private requestApplicationIn run template arguments =
        let catalog = run.State.Catalog
        let builtins = SemanticContext.builtins run.Context
        let templateId = SemanticTypeCatalog.templateId builtins template

        if List.contains builtins.Allocator arguments then
            run.Failures.Add AllocatorTypeArgument

        match template with
        | DeclaredTemplate _ when
            arguments
            |> List.exists (fun argument ->
                SemanticTypeCatalog.tryApplicationById catalog argument
                |> Option.exists (fun application -> application.TemplateTypeId = builtins.Box))
            ->
            run.Failures.Add(BoxTypeArgument templateId)
        | _ -> ()

        let normalized =
            match template with
            | AssociatedTemplate slot -> normalizeAssociatedIn run slot arguments
            | _ -> None

        match normalized with
        | Some typeId -> typeId
        | None ->
            let typeId, context =
                SemanticTypeCatalog.requestApplication catalog run.Context templateId arguments

            run.Context <- context
            typeId

    and private normalizeAssociatedIn run slot arguments =
        let state = run.State

        match state.AssociatedReady, state.Slots.TryGetValue slot, arguments with
        | true, (true, owner), subject :: interfaceArguments when
            state.Reconstruction.IsSome
            || owner.Parameters.Length = interfaceArguments.Length
            ->
            if not (state.ActiveAssociated.Add(slot, arguments)) then
                run.Failures.Add(RecursiveAssociatedType slot)
                None
            else
                try
                    let candidates =
                        Seq.append state.ImportedRules state.DeclaredRules
                        |> Seq.choose (fun id ->
                            let rule = state.Rules[id]

                            match rule.AssociatedTypes with
                            | Some types when rule.InterfaceId = owner.InterfaceId ->
                                matchHead state rule subject interfaceArguments
                                |> Option.filter (fun bindings -> provesIn run [] bindings rule.Prerequisites)
                                |> Option.bind (fun bindings ->
                                    if state.Reconstruction.IsSome || types.Length = owner.BindingCount then
                                        let binding = types |> List.tryFind (fst >> (=) owner.Name) |> Option.map snd

                                        if state.Reconstruction.IsSome || binding.IsSome then
                                            Some(id, (bindings, binding, rule.Parent))
                                        else
                                            None
                                    else
                                        None)
                            | _ -> None)
                        |> Map.ofSeq

                    Specialization.selectMostSpecific
                        (fun id -> candidates |> Map.tryFind id |> Option.bind (fun (_, _, parent) -> parent))
                        (candidates |> Map.keys |> Seq.toList)
                    |> Option.bind (fun id -> Map.tryFind id candidates)
                    |> Option.bind (fun (bindings, typeId, _) ->
                        typeId |> Option.map (substituteIn run bindings Set.empty))
                finally
                    state.ActiveAssociated.Remove(slot, arguments) |> ignore
        | _ -> None

    and private expandIn run constraints =
        Specialization.expandPrerequisites
            (fun (constraint': SemanticConstraint) ->
                match run.State.Interfaces.TryGetValue constraint'.InterfaceId with
                | true, interface' when interface'.Parameters.Length = constraint'.Arguments.Length ->
                    let substitution =
                        List.zip interface'.Parameters constraint'.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList
                        |> Map.add interface'.SelfTypeId constraint'.Subject

                    interface'.Prerequisites
                    |> List.map (fun prerequisite ->
                        { prerequisite with
                            Subject = substituteIn run substitution Set.empty prerequisite.Subject
                            Arguments = prerequisite.Arguments |> List.map (substituteIn run substitution Set.empty) })
                | _ -> [])
            constraints

    and private provesIn run availableConstraints bindings constraints =
        let requirements bindings (values: SemanticConstraint list) =
            values
            |> List.map (fun value ->
                substituteIn run bindings Set.empty value.Subject,
                value.InterfaceId,
                value.Arguments |> List.map (substituteIn run bindings Set.empty))

        let expanded = expandIn run availableConstraints

        let available requirement =
            expanded
            |> Seq.exists (fun value -> (value.Subject, value.InterfaceId, value.Arguments) = requirement)

        let candidates (subject, interfaceId, arguments) =
            Seq.append run.State.DeclaredRules run.State.ImportedRules
            |> Seq.choose (fun id ->
                let rule = run.State.Rules[id]

                if rule.InterfaceId <> interfaceId then
                    None
                else
                    matchHead run.State rule subject arguments
                    |> Option.map (fun bindings -> id, rule.Parent, requirements bindings rule.Prerequisites))
            |> Seq.toList

        Specialization.provesPrerequisites available candidates (requirements bindings constraints)

    let private run state context operation =
        let execution =
            { State = state
              Context = context
              Failures = ResizeArray() }

        let value = operation execution

        { Value = value
          Context = execution.Context
          Failures = execution.Failures |> Seq.toList }

    let substitute state context substitution visiting typeId =
        run state context (fun execution -> substituteIn execution substitution visiting typeId)

    let requestApplication state context template arguments =
        run state context (fun execution -> requestApplicationIn execution template arguments)

    let expandConstraints state context constraints =
        run state context (fun execution -> expandIn execution constraints)

    let provesPrerequisites state context available bindings constraints =
        run state context (fun execution -> provesIn execution available bindings constraints)

    let matchConformance state context conformanceId subject arguments =
        run state context (fun execution ->
            let rule = state.Rules[conformanceId]

            matchHead state rule subject arguments
            |> Option.filter (fun bindings -> provesIn execution [] bindings rule.Prerequisites))

    // Directional source matching permits partial bindings and visits the target
    // before interface arguments. The shared graph matcher pops its roots in
    // reverse, so its input stack is reversed at this boundary.
    let matchPattern
        catalog
        (target: TypeId)
        (arguments: TypeId list)
        (candidateInterfaceId: InterfaceId)
        (subject: TypeId)
        (interfaceArguments: TypeId list)
        (requestedInterfaceId: InterfaceId)
        (parameters: SemanticGenericParameter list)
        =
        if
            candidateInterfaceId <> requestedInterfaceId
            || arguments.Length <> interfaceArguments.Length
        then
            None
        else
            let children expected found =
                matchShape catalog expected found
                |> Option.map (function
                    | Members pairs -> pairs
                    | CallableMembers(parameters, result, failure) -> parameters @ [ result ] @ failure)

            SemanticTypeGraph.tryMatchPairs
                ignore
                (parameters |> List.map _.TypeId |> Set.ofList)
                children
                (List.zip (target :: arguments) (subject :: interfaceArguments) |> List.rev)

    // Symmetric overlap binds variables from both heads and rejects occurs cycles.
    // Preserve constructor-hole and callable child order: each successful child
    // can extend the bindings for the next child.
    // Source imports seed both indexes; normalization adopts generated applications
    // before returning to the driver. These read-only walks therefore use the
    // shared catalog without starting declaration demands or allocating identities.
    let headsOverlap
        catalog
        (leftParameters: SemanticGenericParameter list)
        (leftTarget: TypeId)
        (leftArguments: TypeId list)
        (leftInterface: InterfaceId)
        (rightParameters: SemanticGenericParameter list)
        (rightTarget: TypeId)
        (rightArguments: TypeId list)
        (rightInterface: InterfaceId)
        =
        if leftInterface <> rightInterface || leftArguments.Length <> rightArguments.Length then
            false
        else
            let variables =
                (leftParameters @ rightParameters) |> List.map _.TypeId |> Set.ofList

            let rec unify visiting bindings left right =
                let rec resolve seen value =
                    match Map.tryFind value bindings with
                    | Some next when not (Set.contains value seen) -> resolve (Set.add value seen) next
                    | _ -> value

                let rec occurs visiting needle value =
                    let value = resolve Set.empty value

                    if value = needle then
                        true
                    elif Set.contains value visiting then
                        false
                    else
                        let visiting = Set.add value visiting

                        match SemanticTypeCatalog.tryConstructor catalog value with
                        | Some constructor ->
                            constructor.Arguments |> List.choose id |> List.exists (occurs visiting needle)
                        | None ->
                            match SemanticTypeCatalog.tryApplicationById catalog value with
                            | Some application -> application.Arguments |> List.exists (occurs visiting needle)
                            | None ->
                                match SemanticTypeCatalog.tryCallable catalog value with
                                | Some callable ->
                                    (callable.ResultType :: (callable.FailureType |> Option.toList)
                                     @ callable.ParameterTypes)
                                    |> List.exists (occurs visiting needle)
                                | None ->
                                    match SemanticTypeCatalog.tryTuple catalog value with
                                    | Some elements -> elements |> List.exists (occurs visiting needle)
                                    | None ->
                                        match SemanticTypeCatalog.tryFixedArray catalog value with
                                        | Some array -> occurs visiting needle array.ElementTypeId
                                        | None -> false

                let left = resolve Set.empty left
                let right = resolve Set.empty right

                if left = right || Set.contains (left, right) visiting then
                    Some bindings
                elif variables.Contains left then
                    if occurs Set.empty left right then
                        None
                    else
                        Some(Map.add left right bindings)
                elif variables.Contains right then
                    if occurs Set.empty right left then
                        None
                    else
                        Some(Map.add right left bindings)
                else
                    let visiting = Set.add (left, right) visiting

                    match
                        SemanticTypeCatalog.tryConstructor catalog left,
                        SemanticTypeCatalog.tryConstructor catalog right
                    with
                    | Some left, Some right when
                        left.TemplateTypeId = right.TemplateTypeId
                        && left.Arguments.Length = right.Arguments.Length
                        ->
                        List.zip left.Arguments right.Arguments
                        |> List.fold
                            (fun state (left, right) ->
                                state
                                |> Option.bind (fun current ->
                                    match left, right with
                                    | None, None -> Some current
                                    | Some left, Some right -> unify visiting current left right
                                    | _ -> None))
                            (Some bindings)
                    | _ ->
                        match
                            SemanticTypeCatalog.tryApplicationById catalog left,
                            SemanticTypeCatalog.tryApplicationById catalog right
                        with
                        | Some left, Some right when
                            left.TemplateTypeId = right.TemplateTypeId
                            && left.Arguments.Length = right.Arguments.Length
                            ->
                            List.zip left.Arguments right.Arguments
                            |> List.fold
                                (fun state (left, right) ->
                                    state |> Option.bind (fun current -> unify visiting current left right))
                                (Some bindings)
                        | _ ->
                            match
                                SemanticTypeCatalog.tryCallable catalog left,
                                SemanticTypeCatalog.tryCallable catalog right
                            with
                            | Some left, Some right when sameCallableShape left right ->
                                List.zip left.ParameterTypes right.ParameterTypes
                                |> List.fold
                                    (fun state (left, right) ->
                                        state |> Option.bind (fun current -> unify visiting current left right))
                                    (Some bindings)
                                |> Option.bind (fun current -> unify visiting current left.ResultType right.ResultType)
                                |> Option.bind (fun current ->
                                    match left.FailureType, right.FailureType with
                                    | None, None -> Some current
                                    | Some left, Some right -> unify visiting current left right
                                    | _ -> None)
                            | _ ->
                                match
                                    SemanticTypeCatalog.tryTuple catalog left,
                                    SemanticTypeCatalog.tryTuple catalog right
                                with
                                | Some left, Some right when left.Length = right.Length ->
                                    List.zip left right
                                    |> List.fold
                                        (fun state (left, right) ->
                                            state |> Option.bind (fun current -> unify visiting current left right))
                                        (Some bindings)
                                | _ ->
                                    match
                                        SemanticTypeCatalog.tryFixedArray catalog left,
                                        SemanticTypeCatalog.tryFixedArray catalog right
                                    with
                                    | Some left, Some right when left.Length = right.Length ->
                                        unify visiting bindings left.ElementTypeId right.ElementTypeId
                                    | _ -> None

            unify Set.empty Map.empty leftTarget rightTarget
            |> Option.bind (fun initial ->
                List.zip leftArguments rightArguments
                |> List.fold
                    (fun state (left, right) ->
                        state |> Option.bind (fun current -> unify Set.empty current left right))
                    (Some initial))
            |> Option.isSome
