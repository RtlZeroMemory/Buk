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

    /// Committed-memory region queries native import-table walks made on this thread.
    let nativeRegionQueryCount () = LlvmModule.regionQueryCount ()

    /// Actual loaded toolchain images, available only for Buk's fixed resolver cohort.
    let nativeImageFiles () = LlvmModule.nativeImageFiles ()

    /// Native target machines alive in this process (pool instrumentation for tests).
    let liveTargetMachines () = LlvmModule.liveTargetMachines ()

    /// Borrows loaded bases only while the caller binds their backing through its lease.
    let withNativeImageFiles bind = LlvmModule.withNativeImageFiles bind

    // The verified family is the compiler's route: its caller passes per-pass verification
    // (the request's Paranoid verification policy) from its request. Raw supplied plans are test inputs and run
    // without per-pass verification.
    let renderVerified workers jobs cancellation verifyEachPass unit =
        LlvmModule.render workers jobs cancellation verifyEachPass unit

    let emitVerifiedObject workers jobs cache cancellation verifyEachPass unit =
        LlvmModule.emitObject workers jobs cache cancellation verifyEachPass unit

    let emitVerifiedInspectedObject workers jobs cache cancellation verifyEachPass unit =
        LlvmModule.emitInspectedObject workers jobs cache cancellation verifyEachPass unit

    let emitVerifiedInspectedObjectWithAsyncAbiAnchors workers jobs cache cancellation verifyEachPass required =
        LlvmModule.emitInspectedObjectWithAsyncAbiAnchors workers jobs cache cancellation verifyEachPass required

    let emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors
        workers
        jobs
        cache
        cancellation
        verifyEachPass
        symbols
        provided
        required
        =
        LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors
            workers
            jobs
            cache
            cancellation
            verifyEachPass
            symbols
            provided
            required

    let emitVerifiedObjectWithAsyncAbiAnchors workers jobs cache cancellation verifyEachPass required =
        LlvmModule.emitObjectWithAsyncAbiAnchors workers jobs cache cancellation verifyEachPass required

    let emitVerifiedLibraryObjectWithAsyncAbiAnchors
        workers
        jobs
        cache
        cancellation
        verifyEachPass
        symbols
        provided
        required
        =
        LlvmModule.emitLibraryObjectWithAsyncAbiAnchors
            workers
            jobs
            cache
            cancellation
            verifyEachPass
            symbols
            provided
            required

    let private withVerified action (unit: CodegenUnit) =
        match Abi.admit unit with
        | Some verified -> action verified
        | None -> Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"

    let render workers jobs cancellation unit =
        withVerified (LlvmModule.render workers jobs cancellation false) unit

    let renderLibrary workers jobs cancellation symbols unit =
        withVerified (LlvmModule.renderLibrary workers jobs cancellation false symbols) unit

    let renderWithAsyncAbiAnchors workers jobs cancellation required unit =
        withVerified (LlvmModule.renderWithAsyncAbiAnchors workers jobs cancellation false required) unit

    let emitObject workers jobs cache cancellation unit =
        withVerified (LlvmModule.emitObject workers jobs cache cancellation false) unit

    let emitObjectWithAsyncAbiAnchors workers jobs cache cancellation required unit =
        withVerified (LlvmModule.emitObjectWithAsyncAbiAnchors workers jobs cache cancellation false required) unit

    let emitLibraryObject workers jobs cache cancellation symbols unit =
        withVerified (LlvmModule.emitLibraryObject workers jobs cache cancellation false symbols) unit

    let emitLibraryObjectWithAsyncAbiAnchors workers jobs cache cancellation symbols provided required unit =
        withVerified
            (LlvmModule.emitLibraryObjectWithAsyncAbiAnchors
                workers
                jobs
                cache
                cancellation
                false
                symbols
                provided
                required)
            unit

    let emitInspectedObject workers jobs cache cancellation unit =
        withVerified (LlvmModule.emitInspectedObject workers jobs cache cancellation false) unit

    let emitInspectedObjectWithAsyncAbiAnchors workers jobs cache cancellation required unit =
        withVerified
            (LlvmModule.emitInspectedObjectWithAsyncAbiAnchors workers jobs cache cancellation false required)
            unit

    let emitInspectedLibraryObject workers jobs cache cancellation symbols unit =
        withVerified (LlvmModule.emitInspectedLibraryObject workers jobs cache cancellation false symbols) unit

    let emitInspectedLibraryObjectWithAsyncAbiAnchors workers jobs cache cancellation symbols provided required unit =
        withVerified
            (LlvmModule.emitInspectedLibraryObjectWithAsyncAbiAnchors
                workers
                jobs
                cache
                cancellation
                false
                symbols
                provided
                required)
            unit
