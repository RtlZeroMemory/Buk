namespace Buk.Backend.Llvm

[<RequireQualifiedAccess>]
module Backend =
    let render = LlvmModule.render
    let renderLibrary = LlvmModule.renderLibrary
    let emitObject = LlvmModule.emitObject
    let emitLibraryObject = LlvmModule.emitLibraryObject
    let emitTrustedLibraryObject = LlvmModule.emitTrustedLibraryObject
