// What this file is:
// The opaque HIR admission contract.
// What it does:
// Exposes checked executable/library admission and read-only access to accepted HIR.
// Why and how:
// VerifiedHir has no visible representation or constructor, including to friend assemblies and later compilation units.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type VerifiedHir

/// Why HIR admission rejected a program. A source-level rejection names the
/// declaration a driver reports as a located user diagnostic.
type HirRejection =
    /// A conformance member (origin and name) whose relations do not refine its
    /// interface slot's (SEM356).
    | ConformanceRelationMismatch of TextRange * string
    /// A compiler invariant failure.
    | HirInvariant of string

[<RequireQualifiedAccess>]
module HirVerification =
    val verify: BuiltinTypes -> HirProgram -> Result<VerifiedHir, string>
    val verifyLibrary: BuiltinTypes -> HirProgram -> Result<VerifiedHir, string>
    /// Executable (true) or library admission with the rejection classified.
    val verifyClassified: bool -> BuiltinTypes -> HirProgram -> Result<VerifiedHir, HirRejection>
    val value: VerifiedHir -> HirProgram
    val requiresExecutableEntry: VerifiedHir -> bool
