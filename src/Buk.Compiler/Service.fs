// What this file is:
// The Service public facade.
// What it does:
// Exposes the existing compiler host operations, including opt-in native/session measurement.
// Why and how:
// Each operation delegates to one earlier owner; this facade performs no semantic interpretation, IO sequencing or policy selection.
// Request-taking operations have two names: the `...For` form takes the BuildRequest of the
// command (Program, the compile host), and the plain form runs as this process's request
// (BuildRequest.ofProcess, the in-process callers such as the test suite).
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

    let compilePublishedPackageSourceFreeWithOptimizationFor =
        SourceFreeCompilationHost.compilePublishedPackageSourceFreeWithOptimizationFor

    let compilePublishedPackageSourceFree =
        SourceFreeCompilationHost.compilePublishedPackageSourceFree

    let compilePublishedSourceFreeWithOptimization =
        SourceFreeCompilationHost.compilePublishedSourceFreeWithOptimization

    let projectPackageInterface package cohort builtins boundModule targets tooling native =
        PackageCompilation.projectPackageInterface
            (BuildRequest.ofProcess ())
            package
            cohort
            builtins
            boundModule
            targets
            tooling
            native

    let emitPackageInterface trustKey path package cohort builtins boundModule targets tooling native =
        PackageCompilation.emitPackageInterface
            (BuildRequest.ofProcess ())
            trustKey
            path
            package
            cohort
            builtins
            boundModule
            targets
            tooling
            native

    let verifyNumericPolicyInputsWithPolicy =
        NumericPolicyService.verifyNumericPolicyInputsWithPolicy

    let verifyNumericPolicyInputs = NumericPolicyService.verifyNumericPolicyInputs
    let verifyNumericPolicyInputsFor = NumericPolicyService.verifyNumericPolicyInputsFor
    let numericPolicyWithPolicy = NumericPolicyService.numericPolicyWithPolicy
    let numericPolicy = NumericPolicyService.numericPolicy
    let numericPolicyFor = NumericPolicyService.numericPolicyFor
    let writeNumericPolicyReport = NumericPolicyService.writeNumericPolicyReport
    let readNumericPolicyReport = NumericPolicyService.readNumericPolicyReport
    let readNumericPolicyReportFor = NumericPolicyService.readNumericPolicyReportFor
    let cleanLibraryCacheFor = LibraryArtifactStore.cleanConfigured
    let build = NativeBuild.build
    let buildWithOptionsFor = NativeBuild.buildWithOptionsFor

    /// Explicit native evidence uses the same scoped producer without changing build policy.
    let withNativeLinkObserver = NativeBuild.withLinkObserver
    let withNativeLinkEvidence = NativeBuild.withLinkEvidence
    let linkVerifiedFor = NativeBuild.linkVerifiedFor
    let buildWithOptimization = NativeBuild.buildWithOptimization
    // Inspected builds also return both LLVM texts of the build's one emission.
    let buildInspected = NativeBuild.buildInspected
    let buildInspectedWithOptimization = NativeBuild.buildInspectedWithOptimization
    let buildReported = NativeBuild.buildReported
    let buildReportedFor = NativeBuild.buildReportedFor
    let resolvePackagesFor = NativeBuild.resolvePackagesFor
    let verifyLockFor = NativeBuild.verifyLockFor
    let buildLockedFor = NativeBuild.buildLockedFor
    let packageFor = NativeBuild.packageFor
    let resolvePackages = NativeBuild.resolvePackages
    let resolvePackagesWithOptimization = NativeBuild.resolvePackagesWithOptimization
    let verifyLock = NativeBuild.verifyLock
    let verifyLockWithOptimization = NativeBuild.verifyLockWithOptimization
    let buildLocked = NativeBuild.buildLocked
    let buildLockedWithOptimization = NativeBuild.buildLockedWithOptimization
    let package = NativeBuild.package
    let packageWithOptimization = NativeBuild.packageWithOptimization
    let prepareFor = NativeBuild.prepareFor

    let grantResolvedAuthorityForTargetFor =
        SemanticOperations.grantResolvedAuthorityForTarget

    let grantResolvedAuthorityForTarget target manifestPath packages =
        SemanticOperations.grantResolvedAuthorityForTarget (BuildRequest.ofProcess ()) target manifestPath packages

    let grantResolvedAuthorityFor = SemanticOperations.grantResolvedAuthority

    let grantResolvedAuthority manifestPath packages =
        SemanticOperations.grantResolvedAuthority (BuildRequest.ofProcess ()) manifestPath packages

    let entryTypecheckRequest = SemanticOperations.entryTypecheckRequest
    let entryTypecheckLatest = SemanticOperations.entryTypecheckLatest
    let codegenUnitRequest = SemanticOperations.codegenUnitRequest
    let explainSourceFreeRequest = SemanticOperations.explainSourceFreeRequest
    let explainSourceFree = SemanticOperations.explainSourceFree
    let renderSemanticExplanation = SemanticOperations.renderSemanticExplanation
    let semanticApiDifferenceFor = SemanticOperations.semanticApiDifference

    let semanticApiDifference beforeManifest afterManifest =
        SemanticOperations.semanticApiDifference (BuildRequest.ofProcess ()) beforeManifest afterManifest

    let renderSemanticReport = SemanticOperations.renderSemanticReport
    let applySemanticRepair = SemanticOperations.applySemanticRepair
    let semanticExplanationRequest = SemanticOperations.semanticExplanationRequest
    let semanticExplanationFor = SemanticOperations.semanticExplanation

    let semanticExplanation subject manifestPath =
        SemanticOperations.semanticExplanation (BuildRequest.ofProcess ()) subject manifestPath

    let openSemanticDocument = SemanticOperations.openSemanticDocument
    let semanticDocumentExplanation = SemanticOperations.semanticDocumentExplanation
    let applySemanticDocumentRepair = SemanticOperations.applySemanticDocumentRepair
    let unsafeMapFor = SemanticOperations.unsafeMap

    let unsafeMap manifestPath asJson =
        SemanticOperations.unsafeMap (BuildRequest.ofProcess ()) manifestPath asJson

    let generateFfiBindingsFor = SemanticOperations.generateFfiBindings

    let generateFfiBindings manifestPath dependencyName moduleName outputPath =
        SemanticOperations.generateFfiBindings
            (BuildRequest.ofProcess ())
            manifestPath
            dependencyName
            moduleName
            outputPath

    let verifyFfiTreatiesFor = SemanticOperations.verifyFfiTreaties

    let verifyFfiTreaties manifestPath =
        SemanticOperations.verifyFfiTreaties (BuildRequest.ofProcess ()) manifestPath

    let emitCHeaderFor = SemanticOperations.emitCHeader

    let emitCHeader manifestPath =
        SemanticOperations.emitCHeader (BuildRequest.ofProcess ()) manifestPath

    let explainFfiFor = SemanticOperations.explainFfi

    let explainFfi manifestPath =
        SemanticOperations.explainFfi (BuildRequest.ofProcess ()) manifestPath

    let explainBorrowRequest = SemanticOperations.explainBorrowRequest
    let explainBorrow = SemanticOperations.explainBorrow
    let queryTrace = SemanticOperations.queryTrace
    let queryBaseline = SemanticOperations.queryBaseline
    let measureNative = NativeBuild.measureNative
    let measureNativeFor = NativeBuild.measureNativeFor
    let measureNativeWithOptimization = NativeBuild.measureNativeWithOptimization
    let measureSessionFor = SemanticOperations.measureSession

    let measureSession manifestPath jsonPath =
        SemanticOperations.measureSession (BuildRequest.ofProcess ()) manifestPath jsonPath

    let measureSessionRequestsFor = SemanticOperations.measureSessionRequests

    let measureSessionRequests manifestPath jsonPath =
        SemanticOperations.measureSessionRequests (BuildRequest.ofProcess ()) manifestPath jsonPath

    let measureSessionEditRequestsFor = SemanticOperations.measureSessionEditRequests

    let measureSessionEditRequests memberPath replacementPath manifestPath jsonPath =
        SemanticOperations.measureSessionEditRequests
            (BuildRequest.ofProcess ())
            memberPath
            replacementPath
            manifestPath
            jsonPath

    let semanticReportFor = SemanticOperations.semanticReport

    let semanticReport operation manifestPath =
        SemanticOperations.semanticReport (BuildRequest.ofProcess ()) operation manifestPath

    let emitHirFor = SemanticOperations.emitHir

    let emitHir manifestPath =
        SemanticOperations.emitHir (BuildRequest.ofProcess ()) manifestPath

    let emitMirFor = SemanticOperations.emitMir

    let emitMir manifestPath =
        SemanticOperations.emitMir (BuildRequest.ofProcess ()) manifestPath

    let emitLlvmFor = SemanticOperations.emitLlvm

    let emitLlvm manifestPath =
        SemanticOperations.emitLlvm (BuildRequest.ofProcess ()) manifestPath

    let emitLlvmWithOptimizationFor = SemanticOperations.emitLlvmWithOptimization

    let emitLlvmWithOptimization profile raw manifestPath =
        SemanticOperations.emitLlvmWithOptimization (BuildRequest.ofProcess ()) profile raw manifestPath

    let applySemanticFixes = CanonicalFixes.applySemanticFixes
    let applySemanticFix = CanonicalFixes.applySemanticFix

    let rootDiagnosticSourceFor = CompilationHost.rootDiagnosticSource

    let rootDiagnosticSource manifestPath =
        CompilationHost.rootDiagnosticSource (BuildRequest.ofProcess ()) manifestPath

    let findLinker () =
        CompilationHost.findLinker (BuildRequest.ofProcess ())

    let resolvedNativePlan = PackageCompilation.resolveNativePlan

    let createLinkPlanManyWithNative = CompilationHost.createLinkPlanManyWithNative
    let createLinkPlanMany = CompilationHost.createLinkPlanMany
    let createLinkPlan = CompilationHost.createLinkPlan
    let verifyLinkPlan = CompilationHost.verifyLinkPlan
