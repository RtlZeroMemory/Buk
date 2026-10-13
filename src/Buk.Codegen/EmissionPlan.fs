// What this file is:
// EmissionPlan, the sealed native partition and publication admission owner.
// What it does:
// Fixes symbols and hash-bucket membership from admitted Codegen, and merges actual cleanup
// receipts with exact shared-helper deduplication before an object set can be published.
// Why and how:
// Jobs never determine physical inputs. Support precedes fixed numeric buckets, and each
// bucket orders concrete functions by the existing stable key. LLVM records work; this
// owner preserves its 16,384-operation bound without a second cleanup lowering algorithm.
namespace Buk.Codegen

open System
open System.Buffers.Binary
open System.Collections.Generic
open Buk.Base
open Buk.Mir
open Buk.Semantics

type NativePartition =
    private
        { Key: string
          Functions: MirFunction list
          Identity: ContentHash }

type EmissionPlan =
    private
        { Unit: VerifiedCodegenUnit
          Symbols: Map<FunctionId, string>
          FunctionSymbols: Map<FunctionId, string>
          EmitStartup: bool
          ProvidedAnchor: string option
          RequiredAnchors: string list
          OrderedFunctions: MirFunction list
          Partitions: NativePartition list }

[<RequireQualifiedAccess>]
module EmissionPlan =
    [<Literal>]
    let PolicyVersion = "buk.native.partition.v2"

    [<Literal>]
    let CleanupWorkLimit = 16384

    [<Literal>]
    let CleanupWorkFailure =
        "LLVM003 value cleanup emission exceeds the admitted backend work"

    let bucketCount functionCount =
        if functionCount < 0 then
            invalidArg (nameof functionCount) "function count cannot be negative"

        let required = min 256L ((int64 functionCount + 63L) / 64L)
        let mutable count = 1

        while int64 count < required do
            count <- count * 2

        count

    let bucketOf count key =
        if count < 1 || count > 256 || (count &&& (count - 1)) <> 0 then
            invalidArg (nameof count) "bucket count must be a power of two from 1 through 256"

        let bytes = Convert.FromHexString(FunctionKeys.digest key)
        int (BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(0, 8)) % uint64 count)

    let create functionSymbols emitStartup provided required (unit: VerifiedCodegenUnit) =
        let facts = Abi.value unit
        let mir = Pipeline.value facts.Mir

        NativeSymbols.functionTable
            mir.IdentityPackage
            functionSymbols
            (mir.Functions
             |> List.map (fun function' -> function'.FunctionId, function'.StableKey))
        |> Result.map (fun symbols ->
            let orderedFunctions =
                mir.Functions
                |> List.sortWith (fun left right ->
                    String.CompareOrdinal(FunctionKeys.text left.StableKey, FunctionKeys.text right.StableKey))

            let count = bucketCount mir.Functions.Length
            let buckets = Array.init count (fun _ -> ResizeArray<MirFunction>())

            for function' in orderedFunctions do
                buckets[bucketOf count function'.StableKey].Add function'

            // Read-complete sliced identity (T5.5): the backend reads the
            // type/interface catalog, fixed arrays, imported functions and
            // declarations of every ordered function from MIR, plus the
            // bodies of the partition's own functions; it never reads the
            // binder context, source coordinates/maps, origins or unsafe
            // evidence, and emits no debug info. The shared slice therefore
            // binds the catalog with body-stripped declarations, and each
            // partition adds its own full bodies, so a one-body edit changes
            // only its owning bucket (and support when the edit flips the
            // system-allocator fact only support emission reads).
            let declarations =
                orderedFunctions
                |> List.map (fun function' ->
                    { function' with
                        Blocks = []
                        AwaitPlan = [] })

            let usesSystemAllocator =
                mir.Functions
                |> List.exists (fun function' ->
                    (function'.Parameters
                     |> List.exists (fun parameter -> parameter.Type = facts.Builtins.Allocator))
                    || (function'.Blocks
                        |> List.exists (fun block ->
                            match block.Terminator with
                            | Some(MirSystemBoxAllocate _)
                            | Some(MirSystemListReserve _) -> true
                            | _ -> false)))

            let shared =
                StructuralFingerprint.ofValue
                    {| Layout = facts.Layout
                       Abi = facts.Abi
                       Runtime = facts.Runtime
                       Builtins = facts.Builtins
                       PolicyIdentity = CodegenPolicy.identity facts.Policy
                       ModuleName = mir.ModuleName
                       IdentityPackage = mir.IdentityPackage
                       AuthenticatedTypes = mir.AuthenticatedTypes
                       AuthenticatedProtocols = mir.AuthenticatedProtocols
                       OptionRoles = mir.OptionRoles
                       MainFunctionId = mir.MainFunctionId
                       EntryFailureReports = mir.EntryFailureReports
                       CExports = mir.CExports
                       RequireExecutableEntry = mir.RequireExecutableEntry
                       Types = mir.Types
                       StableTypeKeys = mir.StableTypeKeys
                       StableInterfaceKeys = mir.StableInterfaceKeys
                       StableFunctionKeys = mir.StableFunctionKeys
                       TypeTemplates = mir.TypeTemplates
                       TypeApplications = mir.TypeApplications
                       TypeConstructors = mir.TypeConstructors
                       ConstantArguments = mir.ConstantArguments
                       FixedArrays = mir.FixedArrays
                       FunctionTemplates = mir.FunctionTemplates
                       FunctionApplications = mir.FunctionApplications
                       ApplicationLocals = mir.ApplicationLocals
                       ImportedFunctionTemplateIds = mir.ImportedFunctionTemplateIds
                       OpaqueAccessRows = mir.OpaqueAccessRows
                       ImportedFunctions = mir.ImportedFunctions
                       Interfaces = mir.Interfaces
                       Conformances = mir.Conformances
                       SpecializationSelections = mir.SpecializationSelections
                       OpaqueInterfaces = mir.OpaqueInterfaces
                       ErasedInterfaces = mir.ErasedInterfaces
                       CanonicalDisjointFunctionId = mir.CanonicalDisjointFunctionId
                       CanonicalDisjointFunctionIds = mir.CanonicalDisjointFunctionIds
                       Declarations = declarations
                       Symbols = symbols
                       PolicyVersion = PolicyVersion
                       Count = count |}

            let partition key functions =
                { Key = key
                  Functions = functions
                  Identity =
                    if key = "support" then
                        StructuralFingerprint.ofValue (
                            shared,
                            key,
                            emitStartup,
                            provided,
                            required,
                            usesSystemAllocator
                        )
                    else
                        StructuralFingerprint.ofValue (shared, key, functions) }

            { Unit = unit
              Symbols = symbols
              FunctionSymbols = functionSymbols
              EmitStartup = emitStartup
              ProvidedAnchor = provided
              RequiredAnchors = required
              OrderedFunctions = orderedFunctions
              Partitions =
                partition "support" []
                :: (buckets
                    |> Array.mapi (fun index functions -> partition $"bucket-{index:D3}" (List.ofSeq functions))
                    |> Array.toList) })

    /// The complete admitted-codegen input identity of one verified unit, for
    /// consumers that must fingerprint the unit without walking it structurally:
    /// the raw value carries verified-MIR closures the structural fingerprinter
    /// refuses, so the MIR enters through its own verified fingerprint exactly
    /// as in create's input above. Builtins are fixed compiler facts within a
    /// process and need no component; create extends this same component set
    /// with its symbols, anchors and partition policy.
    let inputFingerprint (unit: VerifiedCodegenUnit) =
        let facts = Abi.value unit

        StructuralFingerprint.ofValue (
            facts.ModuleName,
            Pipeline.verifiedFingerprint facts.Mir,
            facts.CExports,
            facts.Layout,
            facts.Abi,
            facts.Runtime,
            CodegenPolicy.identity facts.Policy,
            facts.ToolchainObservation |> Option.map ToolchainObservation.value
        )

    let unit plan = plan.Unit
    let symbols plan = plan.Symbols
    let functionSymbols plan = plan.FunctionSymbols
    let emitStartup plan = plan.EmitStartup
    let providedAnchor plan = plan.ProvidedAnchor
    let requiredAnchors plan = plan.RequiredAnchors
    let orderedFunctions plan = plan.OrderedFunctions
    let partitions plan = plan.Partitions
    let partitionKey partition = partition.Key
    let functions partition = partition.Functions
    let codegenIdentity partition = partition.Identity
    let isSupport partition = partition.Key = "support"

    /// Receipts preserve charged occurrences per actual enclosing native definition. An
    /// equal shared definition contributes once; a same-name unequal receipt fails closed.
    let checkCleanupWork (receipts: CleanupWorkReceipt list) =
        let owners = Dictionary<string, CleanupWorkOperation list>(StringComparer.Ordinal)
        let mutable total = 0L
        let mutable failure = None

        for receipt in receipts do
            if failure.IsNone then
                if not (NativeObjects.validCleanupReceipt receipt) then
                    failure <- Some "LLVM002 invalid native cleanup work receipt"
                else
                    for owner in receipt do
                        if failure.IsNone then
                            match owners.TryGetValue owner.Owner with
                            | true, operations when operations <> owner.Operations ->
                                failure <- Some "LLVM002 conflicting shared native cleanup work receipts"
                            | true, _ -> ()
                            | false, _ ->
                                owners.Add(owner.Owner, owner.Operations)
                                total <- total + int64 owner.Operations.Length

                                if total > int64 CleanupWorkLimit then
                                    failure <- Some CleanupWorkFailure

        match failure with
        | Some message -> Error message
        | None -> Ok()

    let admitObjects plan (objects: NativePartitionObject list) =
        NativeObjects.createSet objects
        |> Result.bind (fun set ->
            let expected =
                plan.Partitions |> List.map (fun partition -> partition.Key, partition.Identity)

            let actual =
                objects |> List.map (fun object -> object.PartitionKey, object.CodegenIdentity)

            if actual <> expected then
                Error "LLVM002 native object set does not match the sealed emission plan"
            else
                checkCleanupWork (objects |> List.map _.CleanupWork)
                |> Result.map (fun () -> set))
