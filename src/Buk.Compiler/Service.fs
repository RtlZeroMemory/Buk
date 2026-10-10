// What this file is:
// The Service public facade.
// What it does:
// Exposes the existing compiler host operations, including opt-in native/session measurement.
// Why and how:
// Each operation delegates to one earlier owner; this facade performs no semantic interpretation, IO sequencing or policy selection.
namespace Buk.Compiler

[<RequireQualifiedAccess>]
module Service =
    let dependencyTarget = CompilationHost.dependencyTarget

    let combineSourceFreeCompilations =
        SourceFreeDependencies.combineSourceFreeCompilations

    let loadSourceFreeDependency = SourceFreeDependencies.loadSourceFreeDependency
    let compileSourceFree = SourceFreeDependencies.compileSourceFree
    let dependencyHover = SourceFreeDependencies.dependencyHover
    let dependencyDefinition = SourceFreeDependencies.dependencyDefinition
    let dependencyLoadedSections = SourceFreeDependencies.dependencyLoadedSections
    let compileSourceFreeConsumer = SourceFreeCompilationHost.compileSourceFreeConsumer

    let compilePublishedSourceFree =
        SourceFreeCompilationHost.compilePublishedSourceFree

    let compilePublishedPackageSourceFree =
        SourceFreeCompilationHost.compilePublishedPackageSourceFree

    let compilePublishedSourceFreeWithOptimization =
        SourceFreeCompilationHost.compilePublishedSourceFreeWithOptimization

    let projectPackageInterface = PackageCompilation.projectPackageInterface
    let emitPackageInterface = PackageCompilation.emitPackageInterface

    let verifyNumericPolicyInputsWithPolicy =
        NumericPolicyService.verifyNumericPolicyInputsWithPolicy

    let verifyNumericPolicyInputs = NumericPolicyService.verifyNumericPolicyInputs
    let numericPolicyWithPolicy = NumericPolicyService.numericPolicyWithPolicy
    let numericPolicy = NumericPolicyService.numericPolicy
    let writeNumericPolicyReport = NumericPolicyService.writeNumericPolicyReport
    let readNumericPolicyReport = NumericPolicyService.readNumericPolicyReport
    let attachPersistentLibraryCache = LibraryCompilationMemo.attachConfiguredStore
    let cleanLibraryCache = LibraryArtifactStore.cleanConfigured
    let build = NativeBuild.build
    let buildWithOptimization = NativeBuild.buildWithOptimization
    // Inspected builds also return both LLVM texts of the build's one emission.
    let buildInspected = NativeBuild.buildInspected
    let buildInspectedWithOptimization = NativeBuild.buildInspectedWithOptimization
    let buildReported = NativeBuild.buildReported
    let resolvePackages = NativeBuild.resolvePackages
    let resolvePackagesWithOptimization = NativeBuild.resolvePackagesWithOptimization
    let verifyLock = NativeBuild.verifyLock
    let verifyLockWithOptimization = NativeBuild.verifyLockWithOptimization
    let buildLocked = NativeBuild.buildLocked
    let buildLockedWithOptimization = NativeBuild.buildLockedWithOptimization
    let package = NativeBuild.package
    let packageWithOptimization = NativeBuild.packageWithOptimization
    let prepareWithOptimization = NativeBuild.prepareWithOptimization

    let grantResolvedAuthorityForTarget =
        SemanticOperations.grantResolvedAuthorityForTarget

    let grantResolvedAuthority = SemanticOperations.grantResolvedAuthority
    let entryTypecheckRequest = SemanticOperations.entryTypecheckRequest
    let entryTypecheckLatest = SemanticOperations.entryTypecheckLatest
    let codegenUnitRequest = SemanticOperations.codegenUnitRequest
    let explainSourceFreeRequest = SemanticOperations.explainSourceFreeRequest
    let explainSourceFree = SemanticOperations.explainSourceFree
    let renderSemanticExplanation = SemanticOperations.renderSemanticExplanation
    let semanticApiDifference = SemanticOperations.semanticApiDifference
    let renderSemanticReport = SemanticOperations.renderSemanticReport
    let applySemanticRepair = SemanticOperations.applySemanticRepair
    let semanticExplanationRequest = SemanticOperations.semanticExplanationRequest
    let semanticExplanation = SemanticOperations.semanticExplanation
    let openSemanticDocument = SemanticOperations.openSemanticDocument
    let semanticDocumentExplanation = SemanticOperations.semanticDocumentExplanation
    let applySemanticDocumentRepair = SemanticOperations.applySemanticDocumentRepair
    let unsafeMap = SemanticOperations.unsafeMap
    let generateFfiBindings = SemanticOperations.generateFfiBindings
    let verifyFfiTreaties = SemanticOperations.verifyFfiTreaties
    let emitCHeader = SemanticOperations.emitCHeader
    let explainFfi = SemanticOperations.explainFfi
    let explainBorrowRequest = SemanticOperations.explainBorrowRequest
    let explainBorrow = SemanticOperations.explainBorrow
    let queryTrace = SemanticOperations.queryTrace
    let queryBaseline = SemanticOperations.queryBaseline
    let measureNative = NativeBuild.measureNative
    let measureNativeWithOptimization = NativeBuild.measureNativeWithOptimization
    let measureSession = SemanticOperations.measureSession
    let measureSessionRequests = SemanticOperations.measureSessionRequests
    let measureSessionEditRequests = SemanticOperations.measureSessionEditRequests
    let semanticReport = SemanticOperations.semanticReport
    let emitHir = SemanticOperations.emitHir
    let emitMir = SemanticOperations.emitMir
    let emitLlvm = SemanticOperations.emitLlvm
    let emitLlvmWithOptimization = SemanticOperations.emitLlvmWithOptimization
    let applySemanticFixes = CanonicalFixes.applySemanticFixes
    let applySemanticFix = CanonicalFixes.applySemanticFix

    let rootDiagnosticSource = CompilationHost.rootDiagnosticSource
    let findLinker = CompilationHost.findLinker
    let createLinkPlanManyWithNative = CompilationHost.createLinkPlanManyWithNative
    let createLinkPlanMany = CompilationHost.createLinkPlanMany
    let createLinkPlan = CompilationHost.createLinkPlan
    let verifyLinkPlan = CompilationHost.verifyLinkPlan
