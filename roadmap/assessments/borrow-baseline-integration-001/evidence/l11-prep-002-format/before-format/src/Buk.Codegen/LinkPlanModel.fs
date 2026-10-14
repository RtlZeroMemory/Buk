// What this file is:
// Link input and runtime-package facts.
// What it does:
// Describes native order, immutable host observations and raw link plans.
// Why and how:
// Host discovery supplies paths and captured hashes; ordered SDK observations preserve
// duplicate input occurrences without callbacks or another discovery owner.
namespace Buk.Codegen

open Buk.Base
open Buk.Project

type NativeInputKind =
    | SystemLibrary
    | StaticArchive
    | ImportLibrary
    | DynamicLibrary
    | ObjectFile
    | AppleFramework

type NativeLinkInput =
    { Dependency: string
      Id: string
      Kind: NativeInputKind
      Path: string option
      SdkName: string option
      Identity: ContentHash }

type NativeLinkItem =
    | NativeInput of string
    | NativeGroup of string list
    | NativeWholeArchive of string

type ResolvedSdkLibrary =
    { InputId: string
      SdkName: string
      Path: string option
      Identity: ContentHash option }

// Ordered observations preserve repeated SDK occurrences without a resolver callback.
type ResolvedLinkInputs =
    { SystemLibraryPaths: string list
      SystemLibraryHashes: ContentHash list
      SdkLibraries: ResolvedSdkLibrary list }

type RuntimePayload =
    { Id: string
      SourcePath: string
      Destination: string
      Loader: string
      Identity: ContentHash }

type RuntimePackagePlan = { Payloads: RuntimePayload list }
