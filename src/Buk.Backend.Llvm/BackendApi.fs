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
    /// Borrows actual mapped files and IAT bindings for the entire callback.
    /// Only preparation refusal is outer Error; callback outcomes execute once.
    let withNativeImageObservation bind =
        LlvmModule.withNativeImageObservation bind

    /// Actual loaded toolchain images, available only for Buk's fixed resolver cohort.
    let nativeImageFiles () = LlvmModule.nativeImageFiles ()

    /// Borrows loaded bases only while the caller binds their backing through its lease.
    let withNativeImageFiles bind = LlvmModule.withNativeImageFiles bind

    // The verified family is the compiler's route: its caller passes per-pass verification
    // (the request's Paranoid verification policy) from its request. Raw supplied plans are test inputs and run
    // without per-pass verification.
    let renderVerified workers cancellation verifyEachPass unit =
        LlvmModule.render workers cancellation verifyEachPass unit

    let emitVerifiedObject workers cancellation verifyEachPass unit =
        LlvmModule.emitObject workers cancellation verifyEachPass unit

    let emitVerifiedInspectedObject workers cancellation verifyEachPass unit =
        LlvmModule.emitInspectedObject workers cancellation verifyEachPass unit

    let emitVerifiedInspectedObjectWithAsyncAbiAnchors workers cancellation verifyEachPass required =
        LlvmModule.emitInspectedObjectWithAsyncAbiAnchors workers cancellation verifyEachPass required

    let emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors
        workers
        cancellation
        verifyEachPass
        symbols
        provided
        required
        =
        LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors
            workers
            cancellation
            verifyEachPass
            symbols
            provided
            required

    let emitVerifiedObjectWithAsyncAbiAnchors workers cancellation verifyEachPass required =
        LlvmModule.emitObjectWithAsyncAbiAnchors workers cancellation verifyEachPass required

    let emitVerifiedLibraryObjectWithAsyncAbiAnchors workers cancellation verifyEachPass symbols provided required =
        LlvmModule.emitLibraryObjectWithAsyncAbiAnchors workers cancellation verifyEachPass symbols provided required

    let private withVerified action (unit: CodegenUnit) =
        match Abi.admit unit with
        | Some verified -> action verified
        | None -> Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"

    let render workers cancellation unit =
        withVerified (LlvmModule.render workers cancellation false) unit

    let renderLibrary workers cancellation symbols unit =
        withVerified (LlvmModule.renderLibrary workers cancellation false symbols) unit

    let renderWithAsyncAbiAnchors workers cancellation required unit =
        withVerified (LlvmModule.renderWithAsyncAbiAnchors workers cancellation false required) unit

    let emitObject workers cancellation unit =
        withVerified (LlvmModule.emitObject workers cancellation false) unit

    let emitObjectWithAsyncAbiAnchors workers cancellation required unit =
        withVerified (LlvmModule.emitObjectWithAsyncAbiAnchors workers cancellation false required) unit

    let emitLibraryObject workers cancellation symbols unit =
        withVerified (LlvmModule.emitLibraryObject workers cancellation false symbols) unit

    let emitLibraryObjectWithAsyncAbiAnchors workers cancellation symbols provided required unit =
        withVerified
            (LlvmModule.emitLibraryObjectWithAsyncAbiAnchors workers cancellation false symbols provided required)
            unit

    let emitInspectedObject workers cancellation unit =
        withVerified (LlvmModule.emitInspectedObject workers cancellation false) unit

    let emitInspectedObjectWithAsyncAbiAnchors workers cancellation required unit =
        withVerified (LlvmModule.emitInspectedObjectWithAsyncAbiAnchors workers cancellation false required) unit

    let emitInspectedLibraryObject workers cancellation symbols unit =
        withVerified (LlvmModule.emitInspectedLibraryObject workers cancellation false symbols) unit

    let emitInspectedLibraryObjectWithAsyncAbiAnchors workers cancellation symbols provided required unit =
        withVerified
            (LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors
                workers
                cancellation
                false
                symbols
                provided
                required)
            unit
