// What this file is:
// MirRelationCatalog owns the type-only facts shared by relation inference and recovery.
// What it does:
// Classifies borrow, allocation, callable and shared-Copy carriers, and indexes their
// field and case names for one immutable MIR type catalog.
// Why and how:
// P3 inference and P6 lifetime recovery consume the same catalog without depending
// on each other's algorithms. The caller builds these facts once per type snapshot.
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
      ViewTypes: Set<TypeId>
      SharedCopyTypes: Set<TypeId>
      FieldNames: Map<FieldId, string>
      Cases: Map<CaseId, MirCaseDefinition> }

module internal MirRelationCatalog =
    open MirFacts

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

        { RelationTypes = borrowReachableTypes true checkWork builtins typeDefinitions fixedArrays
          AllocationBackedTypes = allocationBackedTypes checkWork typeDefinitions fixedArrays
          CallableTypes = callableReachableTypes checkWork typeDefinitions fixedArrays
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
