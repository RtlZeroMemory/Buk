// What this file is:
// MirRelationCatalog owns the type-only facts shared by relation inference and recovery.
// What it does:
// Classifies borrow, allocation, callable and shared-Copy carriers, and indexes their
// field and case names for one immutable MIR type catalog.
// Why and how:
// P3 inference and P6 lifetime recovery consume the same catalog, so neither keeps its
// own copy of these type facts. Inference reuses recovery's canonical boundary-value
// recovery (BorrowRecovery.recoverBoundaryValues, through RelationProgram.Recovery)
// rather than a second algorithm. The caller builds these facts once per type snapshot.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

// The facts of one type-definition catalog that relation inference reads. They
// depend only on the catalog, so a caller that infers many functions against one
// catalog (a verification's BoundaryLoanProgram) builds them once; they are valid
// only for the catalog they were built from.
type internal RelationInferenceCatalog =
    { RelationTypes: Set<TypeId>
      AllocationBackedTypes: Set<TypeId>
      // The types whose values can hold a callable, and with it a closure's capture
      // dependencies (BA2, RR-10).
      CallableTypes: Set<TypeId>
      // The types whose values can hold a write token or a callable (BP-R211, BP-R262c).
      WriteTokenHolderTypes: Set<TypeId>
      ViewTypes: Set<TypeId>
      SharedCopyTypes: Set<TypeId>
      FieldNames: Map<FieldId, string>
      Cases: Map<CaseId, MirCaseDefinition> }

module internal MirRelationCatalog =
    open MirFacts

    let internal carriesRelations (catalog: RelationInferenceCatalog) typeId =
        catalog.RelationTypes.Contains typeId
        || catalog.AllocationBackedTypes.Contains typeId
        || catalog.CallableTypes.Contains typeId

    /// The caller default's sources (G10B, G10B2): what a call's undescribed result may live in.
    /// A value that can carry a loan (a view or what can hold one, an allocation-backed owner), a
    /// callable (its closure's captures; an invoked callable is argument zero of its own call),
    /// and an allocator the call allocates in (BP-R236b). The one reading of relation inference
    /// (MirRelationInference), the backing recovery (BorrowRecovery.undescribedBacking and
    /// failureBacking) and the export check (BorrowExports.callerDefaultBacks), CO-R78.
    let internal callerDefaultSourceOf
        (builtins: BuiltinTypes)
        (relationTypes: Set<TypeId>)
        (allocationBackedTypes: Set<TypeId>)
        (callableTypes: Set<TypeId>)
        typeId
        =
        typeId = builtins.StringView
        || relationTypes.Contains typeId
        || allocationBackedTypes.Contains typeId
        || callableTypes.Contains typeId
        || typeId = builtins.Allocator

    let internal callerDefaultSource (catalog: RelationInferenceCatalog) builtins typeId =
        callerDefaultSourceOf builtins catalog.RelationTypes catalog.AllocationBackedTypes catalog.CallableTypes typeId

    /// The type selected by a public boundary path. Single-payload cases accept
    /// both the case alone and its explicit field name, as the relation reader does.
    let rec internal boundaryTypeAt checkWork (definitions: Map<TypeId, MirTypeDefinition>) typeId path =
        checkWork ()
        let nested = boundaryTypeAt checkWork definitions

        match path, Map.tryFind typeId definitions with
        | [], _ -> Some typeId
        | name :: rest, Some definition ->
            match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
            | Some field -> nested field.Type rest
            | None ->
                definition.Cases
                |> List.tryFind (fun case -> case.Name = name)
                |> Option.bind (fun case ->
                    match case.Fields, rest with
                    | [ field ], fieldName :: fieldRest when fieldName = field.Name -> nested field.Type fieldRest
                    | [ field ], _ -> nested field.Type rest
                    | fields, fieldName :: fieldRest ->
                        fields
                        |> List.tryFind (fun field -> field.Name = fieldName)
                        |> Option.bind (fun field -> nested field.Type fieldRest)
                    | _, [] -> None)
        | _ :: _, None -> None

    /// A view struct lends its carried fields, rather than separate aggregate
    /// storage. Inference and generic completion use these same source paths.
    /// A scalar-only view struct remains its own view; cycles retain their boundary.
    let internal inPlaceSources
        checkWork
        (definitions: Map<TypeId, MirTypeDefinition>)
        canCarry
        hasReceiver
        parameterTypes
        (source: BoundaryPlace)
        =
        let viewStruct typeId =
            match Map.tryFind typeId definitions with
            | Some { Kind = MirViewStruct } -> true
            | _ -> false

        let rec leaves visiting typeId path =
            checkWork ()

            match Map.tryFind typeId definitions with
            | Some definition when viewStruct typeId && not (Set.contains typeId visiting) ->
                match definition.Fields |> List.filter (_.Type >> canCarry) with
                | [] -> [ path ]
                | fields ->
                    fields
                    |> List.collect (fun field -> leaves (Set.add typeId visiting) field.Type (path @ [ field.Name ]))
            | Some _
            | None -> [ path ]

        BoundarySignature.item hasReceiver source parameterTypes
        |> Option.bind (fun typeId -> boundaryTypeAt checkWork definitions typeId source.Path)
        |> Option.filter viewStruct
        |> Option.map (fun typeId ->
            leaves Set.empty typeId source.Path
            |> List.map (fun path -> { source with Path = path }))
        |> Option.defaultValue [ source ]

    /// Copy duplicates read-only carried descriptors, not the source slot's
    /// exclusive authority. Both body inference and application completion read
    /// this classification; writable or unresolved payloads never qualify.
    let internal lendsShared
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (classifier: BorrowClassifier)
        isCopy
        typeId
        =
        (match Map.tryFind typeId typeDefinitions with
         | Some { Kind = MirView _ | MirSpan _ | MirViewStruct } -> true
         | Some _
         | None -> false)
        && isCopy typeId
        && (BodylessReading.borrowedPaths classifier.BorrowShape typeId
            |> Option.exists (fun paths -> not paths.IsEmpty && paths |> List.forall (snd >> not)))

    let internal catalogWithWork
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        : RelationInferenceCatalog =
        let classifier =
            MirParameterPassing.borrowClassifier builtins.StringView (fun _ -> false) typeDefinitions fixedArrays

        let copy = concreteCopyQuery builtins typeDefinitions fixedArrays

        { RelationTypes =
            borrowReachableTypes true checkWork builtins typeDefinitions fixedArrays
            |> Set.add builtins.StringView
          AllocationBackedTypes = allocationBackedTypes checkWork typeDefinitions fixedArrays
          CallableTypes = callableReachableTypes checkWork typeDefinitions fixedArrays
          WriteTokenHolderTypes = writeTokenHolderTypes checkWork typeDefinitions fixedArrays
          ViewTypes = borrowReachableTypes false checkWork builtins typeDefinitions fixedArrays
          SharedCopyTypes =
            Seq.append (Map.keys typeDefinitions) (Map.keys fixedArrays)
            |> Seq.append [ builtins.StringView ]
            |> Seq.filter (fun typeId ->
                checkWork ()
                lendsShared typeDefinitions classifier copy typeId)
            |> Set.ofSeq
          FieldNames =
            seq {
                for definition in Map.values typeDefinitions do
                    checkWork ()
                    yield! definition.Fields

                    for case in definition.Cases do
                        checkWork ()
                        yield! case.Fields
            }
            |> mapWithWork checkWork (fun field -> field.FieldId, field.Name)
          Cases =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition ->
                checkWork ()
                definition.Cases)
            |> mapWithWork checkWork (fun case -> case.CaseId, case) }
