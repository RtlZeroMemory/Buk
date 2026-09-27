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

[<RequireQualifiedAccess>]
module HirVerification =
    val verify: BuiltinTypes -> HirProgram -> Result<VerifiedHir, string>
    val verifyLibrary: BuiltinTypes -> HirProgram -> Result<VerifiedHir, string>
    val value: VerifiedHir -> HirProgram
    val requiresExecutableEntry: VerifiedHir -> bool
