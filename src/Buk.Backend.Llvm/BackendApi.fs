// What this file is:
// Backend is the public raw-plan adapter to native LLVM emission.
// What it does:
// Admits raw supplied plans once; planner-sealed products enter the same token-only native owner.
// Why and how:
// All rendering and object routes share this boundary. Failed exact-plan
// admission preserves LLVM001 and allocates no native context or module.
namespace Buk.Backend.Llvm

open Buk.Codegen

[<RequireQualifiedAccess>]
module Backend =
    let renderVerified = LlvmModule.render
    let emitVerifiedObject = LlvmModule.emitObject
    let emitVerifiedInspectedObject = LlvmModule.emitInspectedObject

    let emitVerifiedInspectedObjectWithAsyncAbiAnchors required =
        LlvmModule.emitInspectedObjectWithAsyncAbiAnchors required

    let emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors symbols provided required =
        LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors symbols provided required

    let emitVerifiedObjectWithAsyncAbiAnchors required =
        LlvmModule.emitObjectWithAsyncAbiAnchors required

    let emitVerifiedLibraryObjectWithAsyncAbiAnchors symbols provided required =
        LlvmModule.emitLibraryObjectWithAsyncAbiAnchors symbols provided required

    let private withVerified action (unit: CodegenUnit) =
        match Abi.admit unit with
        | Some verified -> action verified
        | None -> Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"

    let render unit = withVerified LlvmModule.render unit

    let renderLibrary symbols unit =
        withVerified (LlvmModule.renderLibrary symbols) unit

    let renderWithAsyncAbiAnchors required unit =
        withVerified (LlvmModule.renderWithAsyncAbiAnchors required) unit

    let emitObject unit = withVerified LlvmModule.emitObject unit

    let emitObjectWithAsyncAbiAnchors required unit =
        withVerified (LlvmModule.emitObjectWithAsyncAbiAnchors required) unit

    let emitLibraryObject symbols unit =
        withVerified (LlvmModule.emitLibraryObject symbols) unit

    let emitLibraryObjectWithAsyncAbiAnchors symbols provided required unit =
        withVerified (LlvmModule.emitLibraryObjectWithAsyncAbiAnchors symbols provided required) unit

    let emitInspectedObject unit =
        withVerified LlvmModule.emitInspectedObject unit

    let emitInspectedObjectWithAsyncAbiAnchors required unit =
        withVerified (LlvmModule.emitInspectedObjectWithAsyncAbiAnchors required) unit

    let emitInspectedLibraryObject symbols unit =
        withVerified (LlvmModule.emitInspectedLibraryObject symbols) unit

    let emitInspectedLibraryObjectWithAsyncAbiAnchors symbols provided required unit =
        withVerified (LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors symbols provided required) unit
