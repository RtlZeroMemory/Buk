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
    // The verified family is the compiler's route: its caller passes per-pass verification
    // (the request's Paranoid verification policy) from its request. Raw supplied plans are test inputs and run
    // without per-pass verification.
    let renderVerified verifyEachPass unit = LlvmModule.render verifyEachPass unit

    let emitVerifiedObject verifyEachPass unit =
        LlvmModule.emitObject verifyEachPass unit

    let emitVerifiedInspectedObject verifyEachPass unit =
        LlvmModule.emitInspectedObject verifyEachPass unit

    let emitVerifiedInspectedObjectWithAsyncAbiAnchors verifyEachPass required =
        LlvmModule.emitInspectedObjectWithAsyncAbiAnchors verifyEachPass required

    let emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors verifyEachPass symbols provided required =
        LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors verifyEachPass symbols provided required

    let emitVerifiedObjectWithAsyncAbiAnchors verifyEachPass required =
        LlvmModule.emitObjectWithAsyncAbiAnchors verifyEachPass required

    let emitVerifiedLibraryObjectWithAsyncAbiAnchors verifyEachPass symbols provided required =
        LlvmModule.emitLibraryObjectWithAsyncAbiAnchors verifyEachPass symbols provided required

    let private withVerified action (unit: CodegenUnit) =
        match Abi.admit unit with
        | Some verified -> action verified
        | None -> Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"

    let render unit =
        withVerified (LlvmModule.render false) unit

    let renderLibrary symbols unit =
        withVerified (LlvmModule.renderLibrary false symbols) unit

    let renderWithAsyncAbiAnchors required unit =
        withVerified (LlvmModule.renderWithAsyncAbiAnchors false required) unit

    let emitObject unit =
        withVerified (LlvmModule.emitObject false) unit

    let emitObjectWithAsyncAbiAnchors required unit =
        withVerified (LlvmModule.emitObjectWithAsyncAbiAnchors false required) unit

    let emitLibraryObject symbols unit =
        withVerified (LlvmModule.emitLibraryObject false symbols) unit

    let emitLibraryObjectWithAsyncAbiAnchors symbols provided required unit =
        withVerified (LlvmModule.emitLibraryObjectWithAsyncAbiAnchors false symbols provided required) unit

    let emitInspectedObject unit =
        withVerified (LlvmModule.emitInspectedObject false) unit

    let emitInspectedObjectWithAsyncAbiAnchors required unit =
        withVerified (LlvmModule.emitInspectedObjectWithAsyncAbiAnchors false required) unit

    let emitInspectedLibraryObject symbols unit =
        withVerified (LlvmModule.emitInspectedLibraryObject false symbols) unit

    let emitInspectedLibraryObjectWithAsyncAbiAnchors symbols provided required unit =
        withVerified (LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors false symbols provided required) unit
