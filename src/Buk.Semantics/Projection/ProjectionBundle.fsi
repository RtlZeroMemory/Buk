// What this file is:
// ProjectionBundle is the sole authenticated BKI admission boundary.
// What it does:
// Exposes image/parsed/authenticated/admitted/public/capsule transitions and exact checked definition selection.
// Why and how:
// Opaque representations prevent callers and pure verification workers from constructing accepted provenance.
// An admission is immutable and keyed by every input it reads, so one may back several consumers;
// each consumer holds its own VerifiedBundle handle and observation set.
namespace Buk.Semantics

open Buk.Base

type BundleImage
type ParsedBundle
type AuthenticatedBundle
type AdmissionInputs
type AdmittedBundle
type VerifiedBundle
type SectionObservation
type VerifiedGenericCapsule
type SelectedGenericDefinition

module internal ProjectionBundle =
    val emit: ProjectionSigner -> string -> ProjectionInput -> Result<ContentHash, BkiError>
    val readImage: string -> Result<BundleImage, BkiError>
    val imageLength: BundleImage -> int64
    /// A bounded private image of bytes already held in memory.
    val imageOfBytes: byte array -> Result<BundleImage, BkiError>
    /// A copy of the image's exact bytes.
    val imageBytes: BundleImage -> byte array
    /// Re-signs an intact archive's manifest with the signer, keeping every section; the result
    /// still needs authenticate and verify. Only a caller that authenticated the bytes by other
    /// means (the persistent library cache) may vouch for them this way.
    val reseal: ProjectionSigner -> BundleImage -> Result<BundleImage, BkiError>
    val openBundle: string -> Result<ParsedBundle, BkiError>
    /// The channel hashes of image bytes an earlier admission in this process already admitted;
    /// opens the archive structure only and authenticates nothing.
    val imageInterfaceVector: BundleImage -> Result<InterfaceVector, BkiError>
    val authenticate: ProjectionTrust -> StableKey -> string -> ParsedBundle -> Result<AuthenticatedBundle, BkiError>
    val verify: AuthenticatedBundle -> Result<VerifiedBundle, BkiError>
    val admission: VerifiedBundle -> AdmittedBundle
    /// Exact private input-image size; does not load lazy sections or expose bytes.
    val admittedImageLength: AdmittedBundle -> int64
    val consume: AdmittedBundle -> VerifiedBundle
    val admissionInputs: ProjectionTrust -> StableKey -> string -> BundleImage -> AdmissionInputs
    val admissionIdentity: AdmissionInputs -> ContentHash
    val admit: AdmissionInputs -> Result<AdmittedBundle, BkiError>
    val admittedIdentity: AdmittedBundle -> ContentHash option
    val observation: VerifiedBundle -> SectionObservation
    val replay: SectionObservation -> VerifiedBundle -> unit
    val declarations: VerifiedBundle -> DeclarationContract list
    /// The package's member modules after target selection, as `<package>/<module>` keys.
    val modules: VerifiedBundle -> StableKey list
    val opaqueRepresentations: VerifiedBundle -> DeclarationContract list
    val typeApplications: VerifiedBundle -> TypeApplicationContract list
    val fixedArrays: VerifiedBundle -> FixedArrayContract list
    val conformances: VerifiedBundle -> ConformanceContract list
    /// The bundle's conformance index (decision MR5), verified against its conformances.
    val conformanceIndex: VerifiedBundle -> ConformanceIndexEntry list
    val publicContract: VerifiedBundle -> ContentHash
    /// The admitted image's channel hashes (decision ECUT1), computed once per admission:
    /// exact manifest/section contents, independent of ephemeral re-signing. Hashes actual
    /// immutable bytes without loading or admitting lazy sections.
    val interfaceVector: VerifiedBundle -> InterfaceVector
    val package: VerifiedBundle -> StableKey
    val loadedSections: VerifiedBundle -> string list
    val targetHashes: VerifiedBundle -> ContentHash list
    val findDeclaration: StableKey -> VerifiedBundle -> DeclarationContract option
    val relationSectionBytes: ContentHash -> VerifiedBundle -> Result<int, BkiError>
    val loadRelation: ContentHash -> VerifiedBundle -> Result<RelationSummary, BkiError>
    val loadGeneric: ContentHash -> string -> VerifiedBundle -> Result<VerifiedGenericCapsule, BkiError>
    val capsuleFacts: VerifiedGenericCapsule -> GenericCapsule
    val selectDefinition: VerifiedGenericCapsule -> StableKey -> Result<SelectedGenericDefinition, BkiError>
    val selectedDefinitionFacts: SelectedGenericDefinition -> GenericDefinition
    val loadTarget: ContentHash -> string -> VerifiedBundle -> Result<TargetOverlay, BkiError>
    val loadTooling: ContentHash -> VerifiedBundle -> Result<ToolingCompanion, BkiError>
    val loadNative: ContentHash -> VerifiedBundle -> Result<NativeCompanion, BkiError>
