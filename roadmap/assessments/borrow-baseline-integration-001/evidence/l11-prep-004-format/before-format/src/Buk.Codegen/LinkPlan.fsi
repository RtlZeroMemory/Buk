// What this file is:
// The link admission contract.
// What it does:
// Exposes immutable plan construction and verification while hiding token construction.
// Why and how:
// The host resolves observations and schedules normalization; raw plans gain launch
// authority only after canonical policy and current file identities are checked here.
// File identities come from the host's identity reader (its toolchain file lease, LK1).
namespace Buk.Codegen

open Buk.Base
open Buk.Project

type LinkPlan =
    {
        Target: TargetIdentity
        LinkerPath: string
        LinkerIdentity: ContentHash option
        ObjectPaths: string list
        OutputPath: string
        EntrySymbol: string
        NativeInputs: NativeLinkInput list
        NativeOrder: NativeLinkItem list
        Runtime: RuntimePackagePlan
        SystemLibraryPaths: string list
        SystemLibraryHashes: ContentHash list
        SdkLibraries: ResolvedSdkLibrary list
        Arguments: string list
        /// True when every file the linker reads is an explicit, identified plan input (the msvc
        /// plan's /nodefaultlib head); recorded by the plan's builder with its arguments.
        Closed: bool
    }

type VerifiedLinkPlan

[<RequireQualifiedAccess>]
module LinkPlan =
    val canonicalRuntimePlan: RuntimePackagePlan -> Result<RuntimePackagePlan, string>
    val nativeInput: Map<string, NativeLinkInput> -> string -> Result<NativeLinkInput, string>

    val createManyWithNative:
        (string -> ContentHash) ->
        ResolvedLinkInputs ->
        TargetIdentity ->
        string ->
        string list ->
        string ->
        NativeLinkInput list ->
        NativeLinkItem list ->
        RuntimePackagePlan ->
            Result<LinkPlan, string>

    val verify: (string -> ContentHash) -> ResolvedLinkInputs -> LinkPlan -> Result<VerifiedLinkPlan, string>

    val internal createManyWithNativeForToolchain:
        ToolchainObservation ->
        ResolvedLinkInputs ->
        TargetIdentity ->
        string ->
        string list ->
        string ->
        NativeLinkInput list ->
        NativeLinkItem list ->
        RuntimePackagePlan ->
            Result<LinkPlan, string>

    val matchesToolchainIdentity: string -> LinkPlan -> bool
    /// The plan's recorded closedness; only a closed plan's completed link may be reused
    /// (decision XR1, PERF-PRODUCTS-001 R17 and R54).
    val closed: LinkPlan -> bool
    /// The admitted plan relinked from `objectPaths` (one per plan object, in order, holding the
    /// same bytes) into `outputPath`; every other input and option is unchanged.
    val relocate: VerifiedLinkPlan -> string -> string list -> Result<VerifiedLinkPlan, string>
    val value: VerifiedLinkPlan -> LinkPlan
