// What this file is:
// ProjectionBundle is the sole authenticated BKI admission boundary.
// What it does:
// Exposes parsed/authenticated/public/capsule transitions and exact checked definition selection.
// Why and how:
// Opaque representations prevent callers and pure verification workers from constructing accepted provenance.
namespace Buk.Semantics

open Buk.Base

type ParsedBundle
type AuthenticatedBundle
type VerifiedBundle
type VerifiedGenericCapsule
type SelectedGenericDefinition

module internal ProjectionBundle =
    val emit: ProjectionSigner -> string -> ProjectionInput -> Result<ContentHash, BkiError>
    val openBundle: string -> Result<ParsedBundle, BkiError>
    val authenticate: ProjectionTrust -> StableKey -> string -> ParsedBundle -> Result<AuthenticatedBundle, BkiError>
    val verify: AuthenticatedBundle -> Result<VerifiedBundle, BkiError>
    val declarations: VerifiedBundle -> DeclarationContract list
    val opaqueRepresentations: VerifiedBundle -> DeclarationContract list
    val typeApplications: VerifiedBundle -> TypeApplicationContract list
    val fixedArrays: VerifiedBundle -> FixedArrayContract list
    val conformances: VerifiedBundle -> ConformanceContract list
    val publicContract: VerifiedBundle -> ContentHash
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
