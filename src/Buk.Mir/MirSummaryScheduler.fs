// What this file is:
// MirSummaryScheduler is the one producer of the body-derived boundary contracts of
// local functions (decision BA6): result relations and retention (P3), forwarded
// associated relations (P3b) and application contracts (P3c); access summaries (P5)
// are still the binder's until P5 moves here.
// What it does:
// Orders the local call graph (bodies, templates, closure thunks, and the members of a
// conformance with a forwarded relation for its interface's callers) into strongly
// connected components, callees first, and infers each component's contracts to a
// fixed point from the bottom state with MirRelationInference, reading final
// contracts outside the component and the component's own iterates inside it. It
// records each contract's state for admission and re-derives Verified ones (P6).
// Why and how:
// A component's iterates are Provisional: they live only in this module's fixed point
// and never reach a function record, a projection or another phase. Iteration starts
// every member at "no facts" and is monotone in the callee contracts it reads, so the
// fixed point it reaches is the least one and holds the facts of every terminating
// path. Stated (Explicit) contracts are read, never replaced: the export check requires
// their bodies to refine them. A component that exhausts its budget takes its
// conservative ceiling, checked like a stated contract
// (compiler/borrow-solver.md, "Summary production on MIR: the phase schedule").
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal MirSummaryScheduler =
    open MirFacts
    open BorrowModel

    // The strongly connected components of a graph, each component after every
    // component it reaches (Tarjan), so callees come before their callers.
    let internal components (nodes: FunctionId list) (successors: FunctionId -> FunctionId list) =
        let index = Dictionary<FunctionId, int>()
        let lowLink = Dictionary<FunctionId, int>()
        let onStack = HashSet<FunctionId>()
        let stack = Stack<FunctionId>()
        let result = ResizeArray<FunctionId list>()
        let nodeSet = HashSet<FunctionId>(nodes)
        let mutable next = 0

        let enter node =
            index[node] <- next
            lowLink[node] <- next
            next <- next + 1
            stack.Push node
            onStack.Add node |> ignore

        // An explicit work stack of (node, its successors not yet visited): a long call
        // chain must not recurse once per edge (fsharp-code-standards, worklists).
        let visit root =
            let work = Stack<FunctionId * FunctionId list>()
            enter root
            work.Push(root, successors root)

            while work.Count > 0 do
                match work.Pop() with
                | node, successor :: rest ->
                    work.Push(node, rest)

                    if nodeSet.Contains successor then
                        if not (index.ContainsKey successor) then
                            enter successor
                            work.Push(successor, successors successor)
                        elif onStack.Contains successor then
                            lowLink[node] <- min lowLink[node] index[successor]
                | node, [] ->
                    if work.Count > 0 then
                        let parent = fst (work.Peek())
                        lowLink[parent] <- min lowLink[parent] lowLink[node]

                    if lowLink[node] = index[node] then
                        let members = ResizeArray<FunctionId>()
                        let mutable popping = true

                        while popping do
                            let member' = stack.Pop()
                            onStack.Remove member' |> ignore
                            members.Add member'
                            popping <- member' <> node

                        result.Add(members |> Seq.sort |> Seq.toList)

        for node in nodes do
            if not (index.ContainsKey node) then
                visit node

        result |> Seq.toList

    // The locals a body may store more than once: its Change parameters and its
    // mutable declarations (as the borrow check reads them).
    let internal mutableLocals (function': MirFunction) =
        (function'.Parameters
         |> List.choose (fun parameter ->
             if parameter.Mode = Change then
                 Some parameter.LocalId
             else
                 None))
        @ (function'.Blocks
           |> List.collect (fun block ->
               block.Instructions
               |> List.choose (function
                   | MirDeclareLocal(local, true, _) -> Some local
                   | _ -> None)))
        |> Set.ofList

    // The call facts every inference of one program reads, except the functions' and
    // conformances' contracts, which change while components converge.
    type private RelationProgram =
        { Builtins: BuiltinTypes
          TypeDefinitions: Map<TypeId, MirTypeDefinition>
          FixedArrays: Map<TypeId, MirFixedArray>
          Catalog: RelationInferenceCatalog
          // What a retention can keep: borrow-carrying, callable-holding and generic types.
          RetentionHolders: Set<TypeId>
          // The EL1 classifier and the structural substitution of P3c.
          Classifier: BorrowClassifier
          Substitute: Map<TypeId, TypeId> -> TypeId -> TypeId
          // The templates: one whose result depends on its type arguments leaves it
          // undescribed, and each application completes it (P3c).
          Templates: Set<FunctionId>
          Boundary: Map<FunctionId, MirFunction> -> MirConformance list -> BorrowBoundaryFacts }

    // The type parameters of a program's templates, interfaces and conformances: a
    // value of one may carry a borrow once substituted (BA1).
    let internal typeParameters (body: UncheckedMir) =
        [ yield! body.FunctionTemplates |> List.collect _.Parameters
          yield! body.TypeTemplates |> List.collect _.Parameters
          yield! body.Conformances |> List.collect _.Parameters
          yield! body.Interfaces |> List.collect _.Parameters
          yield!
              body.Interfaces
              |> List.collect (fun value -> value.Methods |> List.collect _.Parameters) ]
        |> List.map _.TypeId
        |> Set.ofList
        |> Set.union (body.Interfaces |> List.map _.SelfTypeId |> Set.ofList)

    let private relationProgram builtins (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let materializedTypes, _, _ =
            MirMaterialization.materializeApplicationsWithWork ignore builtins constantFailures false body

        let typeDefinitions =
            body.Types @ materializedTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let imports =
            body.ImportedFunctions
            |> List.map (fun imported -> imported.FunctionId, imported)
            |> Map.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let constructors =
            body.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let callableRelations =
            MirFacts.callableCallRelationsFor builtins typeDefinitions fixedArrays

        let catalog =
            MirRelationInference.catalogWithWork ignore builtins typeDefinitions fixedArrays

        let parameters = typeParameters body

        { Builtins = builtins
          TypeDefinitions = typeDefinitions
          FixedArrays = fixedArrays
          Catalog = catalog
          RetentionHolders =
            MirFacts.retentionHolderTypes ignore typeDefinitions fixedArrays parameters
            |> Set.union catalog.RelationTypes
            |> Set.add builtins.StringView
          Classifier =
            MirParameterPassing.borrowClassifier builtins.StringView parameters.Contains typeDefinitions fixedArrays
          Substitute = MirMaterialization.structuralTypeSubstitutionWithWork ignore builtins constantFailures body
          Templates = body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList
          Boundary =
            fun functions conformances ->
                { Calls =
                    { Functions = functions
                      Imports = imports
                      InterfaceMethods = interfaceMethods
                      Definitions = typeDefinitions
                      CallableRelations = callableRelations }
                  Constructors = constructors
                  TypeApplications = typeApplications
                  FixedArrays = fixedArrays
                  Conformances = conformances } }

    // Whether a body's result needs a relation contract: it can carry a borrow and
    // some path returns (as the export check reads it).
    let private describesResult (program: RelationProgram) (function': MirFunction) =
        (function'.ResultType = program.Builtins.StringView
         || program.Catalog.RelationTypes.Contains function'.ResultType)
        && function'.Blocks
           |> List.exists (fun block ->
               match block.Terminator with
               | Some(MirReturn _) -> true
               | _ -> false)

    // How P3 reads a call: through the export check's reading (BorrowCalls.inferenceCall),
    // against the current contracts of `functions` and `conformances`.
    let private callReading (program: RelationProgram) functions conformances (function': MirFunction) =
        let origins: BorrowOriginFacts =
            { Boundary = program.Boundary functions conformances
              Blocks = function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
              Initializers = Map.empty
              Affine =
                { Initializers = Map.empty
                  Ineligible = Set.empty
                  Stores = Map.empty }
              Snapshots = Map.empty
              ArgumentTemporaries = Map.empty }

        BorrowCalls.inferenceCall origins

    // The contract each conformance member may take from its interface method: the
    // method's relations at the conformance's associated relations (none while one is
    // forwarded), in the member's receiver form; a default body takes its method's own.
    let private slotContracts
        (interfaces: Map<InterfaceId, MirInterface>)
        (applicationTemplates: Map<FunctionId, FunctionId>)
        (conformances: MirConformance list)
        =
        let members =
            conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    Map.tryFind conformance.InterfaceId interfaces
                    |> Option.bind (fun interface' ->
                        interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot))
                    |> Option.filter (fun method' ->
                        method'.DefaultImplementation <> Some target
                        && (method'.DefaultImplementation.IsNone
                            || Map.tryFind target applicationTemplates <> method'.DefaultImplementation))
                    |> Option.bind (fun method' ->
                        MirContracts.effectiveMethodRelations conformance.AssociatedRelations method'
                        |> Option.map (fun expected -> target, (method'.HasReceiver, expected)))))

        let defaults =
            interfaces
            |> Map.values
            |> Seq.collect _.Methods
            |> Seq.choose (fun method' ->
                method'.DefaultImplementation
                |> Option.map (fun template -> template, (method'.HasReceiver, method'.Relations)))
            |> List.ofSeq

        members @ defaults |> Map.ofList

    // A conformance member or default body whose relations its source does not state
    // takes its slot's result facts when they cover its inferred ones (as the export check
    // covers a stated contract), so it refines its slot and passes as the slot does;
    // retention stays its own.
    let private adoptSlot (program: RelationProgram) slots (function': MirFunction) atoms =
        match Map.tryFind function'.FunctionId slots with
        | Some(slotReceiver, expected) ->
            (if slotReceiver && not function'.HasReceiver then
                 RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
             else
                 Some expected)
            |> Option.map (
                RelationDescriptor.relations
                >> List.filter (RelationDescriptor.isRetention >> not)
            )
            |> Option.filter (fun declared ->
                not declared.IsEmpty
                && BorrowExports.statedCovers program.TypeDefinitions function' declared atoms)
            |> Option.defaultValue atoms
        | None -> atoms

    // One body's contract, read against the current contracts through the export check's
    // call reading: its result relations (a conformance member's adopted from its slot)
    // and its retention. A template whose result inference cannot describe (it depends on
    // the type arguments) states no result fact, where a described independent result is
    // an owned one: each application completes it by the EL1 reading of its substituted
    // signature (P3c, compiler/borrow-solver.md "Generic templates"). None when inference
    // cannot describe any other body's result.
    let private inferContract (program: RelationProgram) slots functions conformances (function': MirFunction) =
        let resolve = callReading program functions conformances function'

        let result =
            if describesResult program function' then
                match
                    MirRelationInference.inferWithCatalog
                        program.Catalog
                        program.Builtins
                        program.TypeDefinitions
                        program.FixedArrays
                        (mutableLocals function')
                        resolve
                        false
                        function'
                with
                | None when program.Templates.Contains function'.FunctionId -> Some []
                | inferred -> inferred
            else
                Some []

        let retained =
            MirRelationInference.inferRetentions
                program.Builtins
                program.TypeDefinitions
                program.RetentionHolders.Contains
                resolve
                function'

        result
        |> Option.bind (fun atoms ->
            adoptSlot program slots function' atoms @ retained
            |> RelationDescriptor.create
            |> Result.toOption)

    // The contract a member has before its component iterates: no facts (an owned
    // result when its result needs a contract), so no call reads a borrow from it.
    let private bottom (program: RelationProgram) (function': MirFunction) =
        if describesResult program function' then
            RelationDescriptor.create [ Owned { Root = ResultRoot; Path = [] } ]
            |> Result.defaultWith (fun _ -> invalidOp "invalid owned result contract")
        else
            RelationDescriptor.independent

    // A signature's EL1 reading for every result path `stated` leaves undescribed, a
    // missing reading loaned conservatively (RE1), with `stated` kept; the reading's
    // sources name each borrowed field path of a source beside it (a view-struct field is
    // its own precise source; a transfer source carries every dependency of its whole
    // value, BA1). None when the reading adds nothing.
    let private completedReading
        (classifier: BorrowClassifier)
        (function': MirFunction)
        (parameterTypes: TypeId list)
        resultType
        stated
        =
        let withFieldPaths (sources: BodylessSource list) =
            sources
            |> List.collect (fun source ->
                match source.Authority with
                | TransferSource _ -> [ source ]
                | SharedSource
                | ExclusiveSource
                | WriteTokenSource ->
                    let fields =
                        BoundarySignature.item function'.HasReceiver source.Place parameterTypes
                        |> Option.bind (BodylessReading.borrowedPaths classifier.BorrowShape)
                        |> Option.defaultValue []
                        |> List.choose (fun (path, _) ->
                            if path.IsEmpty then
                                None
                            else
                                Some
                                    { source with
                                        Place = { source.Place with Path = path } })

                    source :: fields)

        let sources =
            BorrowClassifier.parameterSources
                classifier
                function'.HasReceiver
                (function'.Parameters |> List.map _.Mode)
                parameterTypes
            |> Option.map withFieldPaths

        match BorrowClassifier.conservativeReading classifier sources stated resultType with
        | [] -> Ok None
        | added ->
            stated @ BodylessReading.bodyBound (sources |> Option.defaultValue []) added
            |> RelationDescriptor.create
            |> Result.map Some
            |> Result.mapError (fun _ -> "reading is not canonical")

    /// P3c: an application's one contract (GENERIC-CALLABLE-RESULT-001): its template's
    /// contract, completed by the EL1 reading of the substituted signature for every
    /// result path the contract leaves undescribed (a template whose result depends on
    /// its type arguments describes none), a missing reading loaned conservatively. A
    /// template whose result's borrowed paths are known without its type arguments and
    /// that has relations is not read again: its relations describe those same paths, so
    /// a path they only back holds no borrow. Passing, the ABI and caller loans read
    /// this one value. Error when the application does not match its template.
    let internal applicationRelations
        (classifier: BorrowClassifier)
        (substitute: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (template: MirFunctionTemplate)
        (application: MirFunctionApplication)
        =
        let function' = template.Function
        let stated = RelationDescriptor.relations function'.Relations

        if template.Parameters.Length <> application.Arguments.Length then
            Error "arguments do not match its template's parameters"
        elif
            stated |> List.exists (RelationDescriptor.isRetention >> not)
            && (BodylessReading.borrowedPaths classifier.BorrowShape function'.ResultType).IsSome
        then
            Ok function'.Relations
        else
            let substituted =
                substitute (
                    List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                    |> Map.ofList
                )

            completedReading
                classifier
                function'
                (function'.Parameters |> List.map (_.Type >> substituted))
                (substituted function'.ResultType)
                stated
            |> Result.map (Option.defaultValue function'.Relations)

    // The ceiling of a member whose component exhausted its budget: the conservative
    // reading of its own signature (decision 2 of BA6), checked like a stated contract.
    let private ceiling (program: RelationProgram) (function': MirFunction) =
        completedReading program.Classifier function' (function'.Parameters |> List.map _.Type) function'.ResultType []
        |> Result.map (Option.defaultValue RelationDescriptor.independent)

    // P3b support: the contract of the calls a member returns, mapped onto the member's
    // boundary through their arguments; Some only when every place maps (HirRelations'
    // authenticDescriptor, moved). A local stored once stands for its value.
    let private forwardedContract (program: RelationProgram) resolve (function': MirFunction) =
        let parameters =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                parameter.LocalId,
                { Root = BoundarySignature.indexRoot function'.HasReceiver index
                  Path = [] })
            |> Map.ofList

        let written = mutableLocals function'

        let aliases =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, value)
                | MirSnapshotLocal(local, value) -> Some(local, value)
                | _ -> None)
            |> List.groupBy fst
            |> List.choose (fun (local, stores) ->
                match stores with
                | [ _, value ] when not (written.Contains local) -> Some(local, value)
                | _ -> None)
            |> Map.ofList

        let rec origin visiting (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local parameters
                |> Option.orElseWith (fun () ->
                    Map.tryFind local aliases |> Option.bind (origin (Set.add local visiting)))
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> origin visiting nested
            | MirField(receiver, field) ->
                origin visiting receiver
                |> Option.bind (fun place ->
                    Map.tryFind field program.Catalog.FieldNames
                    |> Option.map (fun name ->
                        { place with
                            Path = place.Path @ [ name ] }))
            | _ -> None

        let rec descriptor visiting (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local when not (Set.contains local visiting) ->
                Map.tryFind local aliases |> Option.bind (descriptor (Set.add local visiting))
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> descriptor visiting nested
            | _ ->
                resolve value
                |> Option.bind (fun ((signature: BoundarySignature), _, relations, (arguments: MirValue list), _) ->
                    relations
                    |> RelationDescriptor.tryMapPlaces (fun place ->
                        let argument () =
                            BoundarySignature.item signature.HasReceiver place arguments
                            |> Option.bind (origin Set.empty)
                            |> Option.map (fun source ->
                                { source with
                                    Path = source.Path @ place.Path })

                        match place.Root with
                        | ResultRoot -> Some place
                        | ReceiverRoot when signature.HasReceiver -> argument ()
                        | ParameterRoot _ -> argument ()
                        | _ -> None))

        function'.Blocks
        |> List.choose (fun block ->
            match block.Terminator with
            | Some(MirReturn value) -> Some value
            | _ -> None)
        |> function
            | [] -> None
            | returned ->
                returned
                |> List.map (descriptor Set.empty >> Option.map RelationDescriptor.relations)
                |> List.fold (Option.map2 (@)) (Some [])
                |> Option.bind (RelationDescriptor.create >> Result.toOption)

    /// P3b: a conformance's associated relations, each forwarded one derived from its
    /// members' final contracts (HirRelations' normalizeAssociatedRelations, moved). A
    /// member that is independent or exactly forwards the calls it returns gives the
    /// relation by unapplying its contract; otherwise the one preset every member refines
    /// is chosen. The conformance is unchanged when a relation stays forwarded or the
    /// derived set does not hold for every member.
    let private associatedRelations
        (interfaces: Map<InterfaceId, MirInterface>)
        (targets: Map<FunctionId, MirFunction>)
        (forwards: MirFunction -> bool)
        (conformance: MirConformance)
        =
        let slotOf slot =
            Map.tryFind conformance.InterfaceId interfaces
            |> Option.bind (fun interface' ->
                interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot))

        let matches selected =
            conformance.MethodBindings
            |> List.forall (fun { Slot = slot; Target = target } ->
                match slotOf slot, Map.tryFind target targets with
                | Some method', Some member' ->
                    RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
                    |> Result.toOption
                    |> Option.bind (fun expected ->
                        if method'.HasReceiver && not member'.HasReceiver then
                            RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                        else
                            Some expected)
                    |> Option.exists (fun expected -> RelationDescriptor.refines expected member'.Relations)
                | _ -> false)

        let selected = conformance.AssociatedRelations |> Map.ofList

        let derive name =
            conformance.MethodBindings
            |> List.choose (fun { Slot = slot; Target = target } ->
                match slotOf slot, Map.tryFind target targets with
                | Some method', Some member' when
                    member'.Relations = RelationDescriptor.independent || forwards member'
                    ->
                    match method'.RelationApplications |> List.filter (fun value -> value.Name = name) with
                    | [ application ] when
                        method'.RelationApplications
                        |> List.forall (fun candidate ->
                            candidate.Name = name
                            || Map.tryFind candidate.Name selected
                               |> Option.exists (function
                                   | ExactRelation _ -> true
                                   | ForwardedRelation -> false))
                        ->
                        let knownApplications =
                            method'.RelationApplications |> List.filter (fun value -> value.Name <> name)

                        RelationDescriptor.instantiateAssociated
                            conformance.AssociatedRelations
                            knownApplications
                            method'.Relations
                        |> Result.bind (fun known ->
                            (if method'.HasReceiver && not member'.HasReceiver then
                                 RelationDescriptor.firstParameterAsReceiver member'.Relations
                             else
                                 Ok member'.Relations)
                            |> Result.bind (fun actual ->
                                RelationDescriptor.relations actual
                                |> List.except (RelationDescriptor.relations known)
                                |> RelationDescriptor.create))
                        |> Result.bind (RelationDescriptor.unapply application.Target application.Source)
                        |> Result.toOption
                    | _ -> None
                | _ -> None)
            |> List.distinct
            |> function
                | [ descriptor ] -> Some descriptor
                | _ -> None

        let normalized =
            conformance.AssociatedRelations
            |> List.map (fun (name, value) ->
                match value with
                | ExactRelation _ -> name, value
                | ForwardedRelation ->
                    derive name
                    |> Option.orElseWith (fun () ->
                        [ RelationDescriptor.independent
                          RelationDescriptor.stableShared
                          RelationDescriptor.sharedLend
                          RelationDescriptor.exclusiveLend ]
                        |> List.filter (fun descriptor ->
                            selected |> Map.add name (ExactRelation descriptor) |> Map.toList |> matches)
                        |> List.distinct
                        |> function
                            | [ descriptor ] -> Some descriptor
                            | _ -> None)
                    |> Option.map (fun descriptor -> name, ExactRelation descriptor)
                    |> Option.defaultValue (name, value))

        if normalized |> List.exists (snd >> (=) ForwardedRelation) then
            conformance.AssociatedRelations
        elif matches normalized then
            normalized
        else
            conformance.AssociatedRelations

    let private forwarded (conformance: MirConformance) =
        conformance.AssociatedRelations |> List.exists (snd >> (=) ForwardedRelation)

    // The interfaces a body calls through (a value or an invoke terminator).
    let private interfaceCalls (function': MirFunction) =
        let fromValue (value: MirValue) =
            match value.Kind with
            | MirInterfaceCall(_, interfaceId, _, _, _) -> Some interfaceId
            | _ -> None

        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  yield!
                      MirFacts.instructionValues instruction
                      |> List.collect BorrowPlaces.values
                      |> List.choose fromValue

              yield!
                  MirFacts.terminatorValues block.Terminator
                  |> List.collect BorrowPlaces.values
                  |> List.choose fromValue

              match block.Terminator with
              | Some(MirInterfaceInvokeNoPanic(_, interfaceId, _, _, _, _))
              | Some(MirInterfaceInvoke(_, interfaceId, _, _, _, _, _))
              | Some(MirInterfaceInvokePanic(_, interfaceId, _, _, _, _, _))
              | Some(MirInterfaceInvokeFailurePanic(_, interfaceId, _, _, _, _, _, _)) -> yield interfaceId
              | _ -> () ]
        |> List.distinct

    /// A program whose contracts the summary scheduler produced, and the state of each
    /// SemanticGeneric body-bearing function's and template's relation contract.
    type internal ProducedContracts =
        { Body: UncheckedMir
          States: Map<FunctionId, MirContractStates> }

    /// P3, P3b and P3c (compiler/borrow-solver.md, "Summary production on MIR: the phase
    /// schedule"). Every local body and template whose relations its source does not
    /// state, and that is not a capsule's published template, gets the least fixed point
    /// of its component (Verified), or its conservative ceiling when the component
    /// exhausts its budget (Explicit); a body whose result inference cannot describe
    /// stays Unavailable with the bottom contract, which admission rejects (MIR062).
    /// Stated contracts are read, never replaced. Each forwarded associated relation is
    /// derived once its conformance's members are final, before any caller reads it (a
    /// caller through an interface with forwarded relations follows those members), and
    /// every application reads its template's contract at its substitution.
    let internal produceWithBudget passBudget builtins (body: UncheckedMir) : ProducedContracts =
        let program = relationProgram builtins body

        let owned = body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let ownedIds = owned |> List.map _.FunctionId |> Set.ofList

        let stated =
            owned
            |> List.filter (fun function' ->
                not (RelationDescriptor.relations function'.Relations).IsEmpty
                || body.ImportedFunctionTemplateIds.Contains function'.FunctionId)
            |> List.map _.FunctionId
            |> Set.ofList

        let templates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template)
            |> Map.ofList

        let applicationTemplates =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> Map.ofList

        let memberOf target =
            Map.tryFind target applicationTemplates |> Option.defaultValue target

        let interfaces =
            body.Interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList

        // A conformance with a forwarded relation is derived from its members, so a
        // caller through its interface follows them.
        let forwardingMembers =
            body.Conformances
            |> List.filter forwarded
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.map (fun binding -> conformance.InterfaceId, memberOf binding.Target))
            |> List.groupBy fst
            |> List.map (fun (interfaceId, members) -> interfaceId, members |> List.map snd)
            |> Map.ofList

        let successors =
            owned
            |> List.map (fun function' ->
                function'.FunctionId,
                (functionFunctionTargets ignore program.TypeDefinitions Map.empty function'
                 |> List.map memberOf)
                @ (interfaceCalls function'
                   |> List.collect (fun interfaceId ->
                       Map.tryFind interfaceId forwardingMembers |> Option.defaultValue []))
                |> List.filter ownedIds.Contains
                |> List.distinct)
            |> Map.ofList

        let mutable current =
            owned
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let mutable conformances = body.Conformances
        let states = Dictionary<FunctionId, ContractState>()

        for id in stated do
            states[id] <- Explicit

        // An application reads its template's current contract (P3c); one that does not
        // match its template keeps its own, which the export check then rejects.
        let applicationContract (application: MirFunctionApplication) =
            match Map.tryFind application.TemplateFunctionId templates with
            | Some template ->
                let template =
                    { template with
                        Function = Map.find application.TemplateFunctionId current }

                applicationRelations program.Classifier program.Substitute template application
                |> Result.defaultValue application.Relations
            | None -> application.Relations

        let functionsNow () =
            body.FunctionApplications
            |> List.fold
                (fun functions application ->
                    match Map.tryFind application.TemplateFunctionId current with
                    | Some template ->
                        Map.add
                            application.FunctionId
                            { template with
                                FunctionId = application.FunctionId
                                BodyId = application.BodyId
                                Relations = applicationContract application }
                            functions
                    | None -> functions)
                current

        let finalized = HashSet<FunctionId>()

        let deriveReadyConformances () =
            let functions = functionsNow ()

            let forwards (member': MirFunction) =
                forwardedContract program (callReading program functions conformances member') member' = Some
                    member'.Relations

            conformances <-
                conformances
                |> List.map (fun conformance ->
                    if
                        forwarded conformance
                        && conformance.MethodBindings
                           |> List.forall (fun binding ->
                               let target = memberOf binding.Target
                               not (ownedIds.Contains target) || finalized.Contains target)
                    then
                        { conformance with
                            AssociatedRelations = associatedRelations interfaces functions forwards conformance }
                    else
                        conformance)

        for members in components (owned |> List.map _.FunctionId) (fun id -> Map.find id successors) do
            let inferred = members |> List.filter (stated.Contains >> not)

            let sources =
                members |> List.sumBy (fun id -> (Map.find id current).Parameters.Length + 1)

            let budget = passBudget members.Length sources

            for id in inferred do
                let function' = Map.find id current

                current <-
                    Map.add
                        id
                        { function' with
                            Relations = bottom program function' }
                        current

            let mutable changed = not inferred.IsEmpty
            let mutable passes = 0

            while changed && passes <= budget do
                changed <- false
                passes <- passes + 1
                let functions = functionsNow ()
                let slots = slotContracts interfaces applicationTemplates conformances

                for id in inferred do
                    let function' = Map.find id current

                    match inferContract program slots functions conformances function' with
                    | Some relations when relations <> function'.Relations ->
                        current <- Map.add id { function' with Relations = relations } current
                        changed <- true
                    | _ -> ()

            if changed then
                for id in inferred do
                    let function' = Map.find id current

                    match ceiling program function' with
                    | Ok relations ->
                        current <- Map.add id { function' with Relations = relations } current
                        states[id] <- Explicit
                    | Error _ -> states[id] <- Unavailable
            else
                let functions = functionsNow ()
                let slots = slotContracts interfaces applicationTemplates conformances

                for id in inferred do
                    let function' = Map.find id current

                    states[id] <-
                        match inferContract program slots functions conformances function' with
                        | Some relations when relations = function'.Relations -> Verified
                        | _ -> Unavailable

            for id in members do
                finalized.Add id |> ignore

            deriveReadyConformances ()

        let contract (function': MirFunction) =
            (Map.find function'.FunctionId current).Relations


        { Body =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Relations = contract function' })
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function =
                                { template.Function with
                                    Relations = contract template.Function } })
                FunctionApplications =
                    body.FunctionApplications
                    |> List.map (fun application ->
                        { application with
                            Relations = applicationContract application })
                Conformances = conformances }
          States =
            states
            |> Seq.map (fun pair -> pair.Key, { RelationState = pair.Value })
            |> Map.ofSeq }

    /// P3, P3b and P3c with the schedule's pass budget: a component of `members` bodies
    /// with `sources` parameters and results in all may iterate members x sources + 1 times,
    /// the height of its lattice plus the confirming pass.
    let internal produce builtins body =
        produceWithBudget (fun members sources -> members * sources + 1) builtins body

    /// P6 for relations at SemanticGeneric: every body-bearing function and template has
    /// exactly one contract state, and a Verified contract equals its body's re-derivation
    /// against the admitted contracts. Error names the first violation (MIR062: a producer
    /// or a forged contract, never the source program). An Unavailable contract is
    /// rejected by the export check (BorrowExports), after the body's own source rules.
    let internal verifyVerified builtins (states: Map<FunctionId, MirContractStates>) (body: UncheckedMir) =
        let program = relationProgram builtins body

        let owned = body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let functions =
            let templates =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template.Function)
                |> Map.ofList

            body.FunctionApplications
            |> List.fold
                (fun functions application ->
                    match Map.tryFind application.TemplateFunctionId templates with
                    | Some template ->
                        Map.add
                            application.FunctionId
                            { template with
                                FunctionId = application.FunctionId
                                BodyId = application.BodyId
                                Relations = application.Relations }
                            functions
                    | None -> functions)
                (owned
                 |> List.map (fun function' -> function'.FunctionId, function')
                 |> Map.ofList)

        let ownedIds = owned |> List.map _.FunctionId |> Set.ofList
        let stateIds = states |> Map.keys |> Set.ofSeq

        let slots =
            slotContracts
                (body.Interfaces
                 |> List.map (fun interface' -> interface'.InterfaceId, interface')
                 |> Map.ofList)
                (body.FunctionApplications
                 |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                 |> Map.ofList)
                body.Conformances

        if ownedIds <> stateIds then
            Error "MIR062 contract states do not cover exactly the body-bearing functions"
        else
            owned
            |> List.tryPick (fun function' ->
                match (Map.find function'.FunctionId states).RelationState with
                // A member whose slot relation P3b derived after the member was final
                // did not adopt it: either derivation is its body's.
                | Verified when
                    [ slots; Map.empty ]
                    |> List.forall (fun slots ->
                        inferContract program slots functions body.Conformances function'
                        <> Some function'.Relations)
                    ->
                    Some
                        $"MIR062 verified relation contract of function#{FunctionId.value function'.FunctionId} differs from its body"
                | _ -> None)
            |> function
                | Some problem -> Error problem
                | None -> Ok()

    /// P6's located relation refinements at SemanticGeneric (decision BA6): a conformance
    /// member whose contract does not refine its interface method's (SEM356, at the
    /// member), an interface default body whose contract does not refine its method's
    /// (SEM356, at the body), and a function or closure coerced to a callable type whose
    /// relations its contract does not refine (SEM359, at the coercion). The verifier keeps
    /// each refinement as an invariant (MIR027, MIR078, MIR079); this names the source cause
    /// first. A member that is the interface's default or an application of it is checked
    /// at the default body. A body whose contract was not produced (Unavailable) is left to
    /// the export check, which reports its own error (SEM351, SEM358) or MIR062.
    let internal refinementViolations
        builtins
        (states: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        : MirRuleViolation list =
        let program = relationProgram builtins body

        let owned =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)
            |> List.filter (fun function' ->
                Map.tryFind function'.FunctionId states
                |> Option.forall (fun state -> state.RelationState <> Unavailable))

        let functions =
            owned
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let applicationTemplates =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> Map.ofList

        let methods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, method')))
            |> Map.ofList

        let violation rule functionId location =
            { Rule = rule
              FunctionId = functionId
              Location = location
              SourceLocal = None }

        let members =
            body.Conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    match Map.tryFind slot methods, Map.tryFind target functions with
                    | Some(interfaceId, method'), Some member' when
                        interfaceId = conformance.InterfaceId
                        && method'.DefaultImplementation <> Some target
                        && (method'.DefaultImplementation.IsNone
                            || Map.tryFind target applicationTemplates <> method'.DefaultImplementation)
                        ->
                        MirContracts.effectiveMethodRelations conformance.AssociatedRelations method'
                        |> Option.bind (fun expected ->
                            if method'.HasReceiver && not member'.HasReceiver then
                                RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                            else
                                Some expected)
                        |> Option.filter (fun expected -> not (RelationDescriptor.refines expected member'.Relations))
                        |> Option.map (fun _ -> violation ConformanceRelationNotRefined target None)
                    | _ -> None))

        // A forwarded associated relation that P3b could not derive from the members: the
        // members forward no one relation their interface methods admit.
        let underived =
            body.Conformances
            |> List.filter forwarded
            |> List.choose (fun conformance ->
                conformance.MethodBindings
                |> List.tryFind (fun binding -> Map.containsKey binding.Target functions)
                |> Option.map (fun binding -> violation ConformanceRelationNotRefined binding.Target None))

        let defaults =
            methods
            |> Map.toList
            |> List.choose (fun (_, (_, method')) ->
                method'.DefaultImplementation
                |> Option.bind (fun templateId -> Map.tryFind templateId functions)
                |> Option.filter (fun template ->
                    not (RelationDescriptor.refines method'.Relations template.Relations))
                |> Option.map (fun template -> violation ConformanceRelationNotRefined template.FunctionId None))

        let targetRelations target =
            Map.tryFind target functions
            |> Option.map _.Relations
            |> Option.orElseWith (fun () ->
                body.ImportedFunctions
                |> List.tryFind (fun imported -> imported.FunctionId = target)
                |> Option.map _.Relations)

        // The classifier the verifier's callable check uses, so this rule fires exactly
        // where that invariant would.
        let classifier =
            MirParameterPassing.borrowClassifier
                builtins.StringView
                (fun _ -> false)
                program.TypeDefinitions
                program.FixedArrays

        // A coerced function or closure whose relations the callable type does not admit,
        // with the closure's own body when the coercion creates one.
        let unrefinedCoercion (value: MirValue) =
            let coerced =
                match value.Kind with
                | MirFunctionAddress target -> Some(target, 0, None)
                | MirClosedThunk(target, captures, _, _, _) -> Some(target, captures.Length, Some target)
                | _ -> None

            match coerced, Map.tryFind value.Type program.TypeDefinitions with
            | Some(target, captureCount, closure), Some { Kind = MirCallable contract } ->
                targetRelations target
                |> Option.bind (
                    RelationDescriptor.closureParametersAsEnvironment captureCount
                    >> Result.toOption
                )
                |> Option.filter (CallableContract.admits classifier contract >> not)
                |> Option.map (fun _ -> closure)
            | _ -> None

        let rec values (value: MirValue) =
            value :: (MirValue.children value |> List.collect values)

        // SEM359 at the coercion's point, or at the closure it creates.
        let coercions =
            owned
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.collect (fun block ->
                    (block.Instructions |> List.map instructionValues)
                    @ [ terminatorValues block.Terminator ]
                    |> List.indexed
                    |> List.collect (fun (index, point) ->
                        point
                        |> List.collect values
                        |> List.choose unrefinedCoercion
                        |> List.map (function
                            | Some closure -> violation CallableRelationNotRefined closure None
                            | None ->
                                violation CallableRelationNotRefined function'.FunctionId (Some(block.Id, index))))))

        members @ underived @ defaults @ coercions
