// What this file is:
// The BA4 source gate for the one ownership and effect definition (BORROW-OWNERS-005 and -006).
// What it does:
// Scans the compiler sources for ownership shapes built outside the catalog, Copy-scalar lists,
// operator effect lists in the effect walkers, and the call sites of the two CopyBounds constructors.
// Why and how:
// Each rule keeps an exact per-file allowlist of today's sites. A new site fails the test, and a
// removed site fails it too until its entry shrinks, so the allowlist can only get shorter.
namespace Buk.Tests

open System
open System.IO
open System.Text.RegularExpressions
open Xunit

[<Trait("Slice", "semantics")>]
[<Trait("Category", "ArchitectureGate")>]
type OwnershipDefinitionGateTests() =
    static let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    static let sources =
        Directory.EnumerateFiles(Path.Combine(repository, "src"), "*.fs", SearchOption.AllDirectories)
        |> Seq.map (fun path -> Path.GetRelativePath(repository, path).Replace('\\', '/'), path)
        |> Seq.filter (fun (relative, _) -> not (relative.Contains "/bin/" || relative.Contains "/obj/"))
        |> Seq.toList

    // Counts the matches of `pattern` per file among `files`, then requires the counts to be
    // exactly `allowed` (files absent from `allowed` must have none).
    static let gate (rule: string) (pattern: string) (files: string -> bool) (allowed: (string * int) list) =
        let regex = Regex(pattern, RegexOptions.Multiline)

        let observed =
            sources
            |> List.filter (fst >> files)
            |> List.choose (fun (relative, path) ->
                match regex.Matches(File.ReadAllText path).Count with
                | 0 -> None
                | count -> Some(relative, count))
            |> Map.ofList

        let allowed = Map.ofList allowed

        let problems =
            Seq.append observed.Keys allowed.Keys
            |> Seq.distinct
            |> Seq.choose (fun file ->
                match Map.tryFind file observed, Map.tryFind file allowed with
                | Some count, Some limit when count = limit -> None
                | Some count, Some limit when count > limit ->
                    Some $"{file}: {count} sites, allowlist {limit} (new site: use the owner)"
                | Some count, Some limit -> Some $"{file}: {count} sites, allowlist {limit} (shrink the allowlist)"
                | Some count, None -> Some $"{file}: {count} sites outside the owner"
                | None, Some limit -> Some $"{file}: no sites, allowlist {limit} (remove the entry)"
                | None, None -> None)
            |> Seq.toList

        Assert.True(problems.IsEmpty, rule + ":\n" + String.Join("\n", problems))

    static let owner = "src/Buk.Semantics/OwnershipObligations.fs"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ownership shapes are built only by the catalog``() =
        gate
            "Copy and cleanup shapes outside OwnershipObligations"
            @"\b(DispositionAggregate|DispositionStorageOwner|DispositionFixedArray|CleanupAggregate|CleanupFixedArray)\b"
            (fun file -> file <> owner)
            // Lowering's unknown policy: an undefined type that is Copy has no cleanup.
            [ "src/Buk.Mir/MirLowering.fs", 1 ]

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the Copy scalar set is listed only by the builtin ownership table``() =
        gate
            "Copy-scalar lists outside OwnershipObligations"
            (@"builtins\.StringView\s*\n\s*\|\|\s*\w+\s*=\s*builtins\.AllocError"
             + @"|BuiltinTypeIdentity\.CWChar\s*\|\s*BuiltinTypeIdentity\.CBool\)")
            (fun file -> file <> owner)
            []

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``the effect walkers classify operators only through the primitive effect table``() =
        let walkers =
            set
                [ "src/Buk.Semantics/Binding/FunctionSummaries.fs"
                  "src/Buk.Semantics/Hir/HirCallContracts.fs"
                  "src/Buk.Semantics/Hir/HirFacts.fs"
                  "src/Buk.Mir/MirCallContracts.fs"
                  // The former SEM170, HIR046, mayExit and panic-seed list owners.
                  "src/Buk.Semantics/Binding/BodyBinding.fs"
                  "src/Buk.Semantics/Binding/BoundFlow.fs"
                  "src/Buk.Semantics/Hir/HirOwnershipVerification.fs"
                  "src/Buk.Mir/MirCleanupVerification.fs"
                  "src/Buk.Mir/MirFacts.fs" ]

        gate
            "operator effect lists in the effect walkers"
            (@"\b(Bound|Hir|Mir)(Add|Subtract|Multiply|Divide|Remainder|ShiftLeft|ShiftRight|Negate|BitNot|"
             + @"SpanPrefix|SpanSuffix|SpanSlice|MutableSpanSlice|MutableSpanSplitAt|MutableSpanGetDisjointMut|"
             + @"ListAddReserved|RangeIterStepBy|SharedRetain|SharedDowngrade|WeakUpgrade)\b")
            walkers.Contains
            // Today's structural (non-effect) uses: place roots, transfers, claim results.
            [ "src/Buk.Semantics/Binding/BodyBinding.fs", 10
              "src/Buk.Semantics/Hir/HirOwnershipVerification.fs", 1
              "src/Buk.Mir/MirCleanupVerification.fs", 5
              "src/Buk.Mir/MirFacts.fs", 1 ]

    // CopyBounds.concrete states a context with no proven Copy parameter. These sites are
    // monomorphic, or keep today's conservative answer (no parameter is Copy) where a proven
    // bound is not yet threaded; each removal shrinks the list.
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``CopyBounds concrete is used only at the allowlisted sites``() =
        gate
            "CopyBounds.concrete call sites"
            @"\bCopyBounds\.concrete\b"
            (fun file -> file <> "src/Buk.Semantics/SemanticModel.fs")
            [ "src/Buk.Mir/MirFacts.fs", 1
              "src/Buk.Mir/MirMaterialization.fs", 1
              "src/Buk.Semantics/Hir/HirAuthority.fs", 1
              "src/Buk.Semantics/Hir/HirOwnershipVerification.fs", 4
              "src/Buk.Semantics/Hir/HirTypes.fs", 4
              "src/Buk.Semantics/Projection/ProjectionDeclarations.fs", 1
              "src/Buk.Semantics/Projection/ProjectionGenericVerify.fs", 1
              // An interface method's Take-failure rows stay abstract (BF-G5C): no proven bound.
              "src/Buk.Semantics/Projection/ProjectionIndexVerify.fs", 1 ]

    // CopyBounds.proven is built only by the admission owners: GenericBounds (binder, HIR
    // and MIR constraint rows) and the projection verifiers' Copy rows
    // (ProjectionTypeIndex.projectedCopyBound).
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``CopyBounds proven is built only by the admission owners``() =
        gate
            "CopyBounds.proven call sites"
            @"\bCopyBounds\.proven\b"
            (fun _ -> true)
            [ "src/Buk.Semantics/SemanticModel.fs", 2
              "src/Buk.Semantics/Projection/ProjectionTypeIndex.fs", 1 ]

    // S5-R61/R65 identity transport carries existing admitted subjects; it cannot admit
    // constraints. Only a qualified retained-product walker may call it in production.
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``CopyBounds transport is used only by the qualified identity owners``() =
        gate "CopyBounds.map call sites" @"\bCopyBounds\.map\b" (fun _ -> true) [ "src/Buk.Mir/MirLowering.fs", 1 ]
