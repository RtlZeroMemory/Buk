namespace Buk.Backend.Llvm

[<RequireQualifiedAccess>]
module Backend =
    let render = LlvmModule.render
    let renderLibrary = LlvmModule.renderLibrary
    let renderWithAsyncAbiAnchors = LlvmModule.renderWithAsyncAbiAnchors
    let emitObject = LlvmModule.emitObject
    let emitObjectWithAsyncAbiAnchors = LlvmModule.emitObjectWithAsyncAbiAnchors
    let emitLibraryObject = LlvmModule.emitLibraryObject

    let emitLibraryObjectWithAsyncAbiAnchors =
        LlvmModule.emitLibraryObjectWithAsyncAbiAnchors
