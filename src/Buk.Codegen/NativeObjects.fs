// What this file is:
// NativeObjects, the immutable physical payload boundary for an ordered native object set.
// What it does:
// Validates canonical partition bindings and their image hashes, keeping cleanup receipts
// distinct from immutable byte content.
// Why and how:
// A shared image grants neither another product's work nor its admission. This structural
// owner hides set construction; EmissionPlan separately checks membership and total work.
namespace Buk.Codegen

open System
open System.Globalization
open System.Security.Cryptography
open Buk.Base

type CleanupWorkOperation = { TypeKey: string }

type CleanupOwnerWork =
    { Owner: string
      Operations: CleanupWorkOperation list }

type CleanupWorkReceipt = CleanupOwnerWork list

type NativePartitionObject =
    { PartitionKey: string
      CodegenIdentity: ContentHash
      ImageIdentity: ContentHash
      Image: ImmutableBytes
      CleanupWork: CleanupWorkReceipt }

type NativeObjectSet = private NativeObjectSet of NativePartitionObject list

type NativeObjectReference =
    { PartitionKey: string
      CodegenIdentity: ContentHash
      ImageIdentity: ContentHash }

/// The per-partition object cache seam (T5.5): the compiler's store owner
/// loads one authenticated partition object by its sliced codegen identity
/// and publishes freshly emitted ones. The backend validates the returned
/// object's key, identity and image hash, and publishes only after the
/// complete set passes canonical cleanup admission.
type NativePartitionCache =
    { Load: ContentHash -> NativePartitionObject option
      Publish: NativePartitionObject -> unit }

[<RequireQualifiedAccess>]
module NativeObjects =
    let partitionIndex (key: string) =
        if key = "support" then
            Some -1
        elif
            not (isNull key)
            && key.Length = 10
            && key.StartsWith("bucket-", StringComparison.Ordinal)
        then
            let mutable index = 0

            if
                Int32.TryParse(key.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, &index)
                && index < 256
                && key = $"bucket-{index:D3}"
            then
                Some index
            else
                None
        else
            None

    let imageIdentity (image: ImmutableBytes) =
        SHA256.HashData(image.AsSpan())
        |> Convert.ToHexString
        |> fun hash -> hash.ToLowerInvariant()
        |> ContentHash.tryParse
        |> Option.get

    let validCleanupReceipt (receipt: CleanupWorkReceipt) =
        not (obj.ReferenceEquals(receipt, null))
        && (receipt
            |> List.forall (fun owner ->
                not (obj.ReferenceEquals(owner, null))
                && not (String.IsNullOrEmpty owner.Owner)
                && not (obj.ReferenceEquals(owner.Operations, null))
                && not owner.Operations.IsEmpty
                && (owner.Operations
                    |> List.forall (fun operation ->
                        not (obj.ReferenceEquals(operation, null))
                        && not (String.IsNullOrEmpty operation.TypeKey)))))
        && (receipt |> List.map _.Owner |> List.distinct |> List.length) = receipt.Length

    let createSet (objects: NativePartitionObject list) =
        let mutable previous = -2
        let mutable failure = None

        if obj.ReferenceEquals(objects, null) || objects.IsEmpty then
            Error "LLVM002 native object set is empty"
        else
            for object in objects do
                if failure.IsNone then
                    if obj.ReferenceEquals(object, null) then
                        failure <- Some "LLVM002 null native partition binding"
                    else
                        match partitionIndex object.PartitionKey with
                        | None -> failure <- Some "LLVM002 invalid native partition key"
                        | Some index when index <= previous ->
                            failure <- Some "LLVM002 native partitions are duplicated or out of order"
                        | Some index ->
                            previous <- index

                            if
                                not (ImmutableBytes.isValid object.Image)
                                || obj.ReferenceEquals(object.ImageIdentity, null)
                                || obj.ReferenceEquals(object.CodegenIdentity, null)
                                || imageIdentity object.Image <> object.ImageIdentity
                            then
                                failure <- Some "LLVM002 native partition image identity mismatch"
                            elif not (validCleanupReceipt object.CleanupWork) then
                                failure <- Some "LLVM002 invalid native cleanup work receipt"

            match failure with
            | Some message -> Error message
            | None -> Ok(NativeObjectSet objects)

    let entries (NativeObjectSet objects) = objects

    /// The file of partition `partitionKey` beside a package's nominal object path: `stem.ext`
    /// names the set, `stem.<partition>.ext` each member (support, then bucket-NNN).
    let partitionPath (objectPath: string) (partitionKey: string) =
        IO.Path.Combine(
            IO.Path.GetDirectoryName objectPath,
            IO.Path.GetFileNameWithoutExtension objectPath
            + "."
            + partitionKey
            + IO.Path.GetExtension objectPath
        )

    /// Writes every partition image of the set beside `objectPath`, in set order, and returns
    /// the written paths (the link inputs).
    let write (objectPath: string) objects =
        entries objects
        |> List.map (fun object ->
            let path = partitionPath objectPath object.PartitionKey
            use stream = IO.File.Create path
            stream.Write(object.Image.AsSpan())
            path)

    let references objects : NativeObjectReference list =
        entries objects
        |> List.map (fun object ->
            { PartitionKey = object.PartitionKey
              CodegenIdentity = object.CodegenIdentity
              ImageIdentity = object.ImageIdentity })

    let identity objects =
        entries objects
        |> List.map (fun object -> object.PartitionKey, object.ImageIdentity)
        |> StructuralFingerprint.ofValue
