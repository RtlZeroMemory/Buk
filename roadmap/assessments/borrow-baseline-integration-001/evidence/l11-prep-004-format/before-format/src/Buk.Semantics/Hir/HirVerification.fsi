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

/// One HIR admission: its result and, in the comparison modes, the call contracts whose checked
/// claims differ from the re-solved summaries, in canonical order (PERF-VERIFY-001 T3.9, R11).
type HirAdmission =
    { Result: Result<VerifiedHir, string>
      ContractDifferences: HirContractDifference list }

[<RequireQualifiedAccess>]
module HirVerification =
    /// Admits an executable program; `check` selects how call contracts are admitted (R11).
    val verify: HirContractCheck -> BuiltinTypes -> HirProgram -> HirAdmission
    /// Admits a library program; `check` selects how call contracts are admitted (R11).
    val verifyLibrary: HirContractCheck -> BuiltinTypes -> HirProgram -> HirAdmission
    val value: VerifiedHir -> HirProgram
    val requiresExecutableEntry: VerifiedHir -> bool
