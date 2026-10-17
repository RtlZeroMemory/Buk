// What this file is:
// Architecture and primitive-inventory governance tests for the compiler ledger.
// What it does:
// Checks registered primitive identities, opaque construction, and the xUnit runner bound.
// Why and how:
// Inventory claims stay executable rather than prose-only; the runner JSON is copied
// beside the test assembly so parallel collection limits are the ones tests actually load.
namespace Buk.Tests

open System
open System.IO
open System.Reflection
open System.Text.Json
open System.Text.RegularExpressions
open Buk.Base
open Buk.Semantics
open Xunit

[<Trait("Category", "Architecture")>]
[<Trait("Slice", "architecture")>]
type CompilerPrimitiveInventoryTests() =
    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable")>]
    member _.``capture disposition invalidates when invocation becomes mixed``(mixed: bool) =
        let key index = FunctionId.create index, 0
        let owner = TypeId.create 1
        let callable = TypeId.create 2

        let analyses =
            Map.ofList
                [ key 1, (Set.singleton Returned, Set.empty)
                  key 2, (Set.singleton (Invoked callable), if mixed then Set.singleton (key 4) else Set.empty)
                  key 3, (Set.singleton (EnvironmentDischarged callable), Set.empty)
                  key 4, (Set.singleton Returned, Set.empty) ]

        let owners = analyses |> Map.map (fun _ _ -> owner)
        let invocations = Map.ofList [ key 1, Set.singleton (key 2, key 3) ]

        let summaries =
            OwnershipObligations.resolveTakeFailureDispositions id (fun _ -> None) invocations owners Map.empty analyses

        let expected =
            if mixed then
                Set.empty
            else
                Set.ofList [ Returned; EnvironmentDischarged owner ]

        Assert.Equal<Set<TakeFailureDisposition>>(expected, summaries[key 1])

    [<Fact;
      HostileTestId("PRIMITIVE-INVENTORY-GOVERNANCE");
      HostileTestId("PRIMITIVE-INVENTORY-REMOVAL-TRIGGER");
      PrimitiveFamilyEvidence("scalar-types", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("storage-types", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("ffi-types", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("semantic-support-types", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("atomic-support-types", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("protocols", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("suspend-execution", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("process-arguments", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("runtime-host-entry", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "removal-trigger-live", "PRIMITIVE-INVENTORY-REMOVAL-TRIGGER");
      PrimitiveFamilyEvidence("retained-foreign-callbacks", "registry-governance", "PRIMITIVE-INVENTORY-GOVERNANCE")>]
    member _.``compiler primitive inventory exactly covers registered identities``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "status", "compiler-primitives.json")))

        let root = document.RootElement
        Assert.Equal("buk.compiler-primitives.v5", root.GetProperty("schemaVersion").GetString())

        use projectState =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "status", "project-state.json")))

        let features = projectState.RootElement.GetProperty("features")

        let families = root.GetProperty("primitiveFamilies").EnumerateArray() |> Seq.toList

        let declaredRequiredDimensions =
            root.GetProperty("requiredEvidenceDimensions").EnumerateObject()
            |> Seq.map (fun classification ->
                classification.Name, classification.Value.EnumerateArray() |> Seq.map _.GetString() |> Set.ofSeq)
            |> Map.ofSeq

        let requiredDimensions =
            Map.ofList
                [ "irreducible",
                  Set.ofList
                      [ "ordinary-lookalike-denial"
                        "hir-forgery-denial"
                        "mir-forgery-denial"
                        "projection-forgery-denial"
                        "registry-governance" ]
                  "bootstrap-temporary",
                  Set.ofList
                      [ "ordinary-lookalike-denial"
                        "ungranted-denial"
                        "signature-shape-denial"
                        "hir-forgery-denial"
                        "mir-forgery-denial"
                        "projection-forgery-denial"
                        "registry-governance"
                        "removal-trigger-live" ] ]

        Assert.Equal<Map<string, Set<string>>>(requiredDimensions, declaredRequiredDimensions)

        let familyIds =
            families |> List.map (fun family -> family.GetProperty("familyId").GetString())

        Assert.Equal(familyIds.Length, familyIds |> List.distinct |> List.length)

        let identities =
            families
            |> List.collect (fun family ->
                for property in
                    [ "canonicalOwner"
                      "reason"
                      "irreducibilityRationale"
                      "verifierOwner"
                      "backendOwner"
                      "projectionConsequences" ] do
                    Assert.False(String.IsNullOrWhiteSpace(family.GetProperty(property).GetString()), property)

                for property in [ "admittedPhases"; "verifierRules"; "hostileEvidence" ] do
                    Assert.NotEmpty(family.GetProperty(property).EnumerateArray())

                let classification = family.GetProperty("classification").GetString()
                Assert.Contains(classification, [ "irreducible"; "bootstrap-temporary" ])

                let removalTrigger = family.GetProperty("removalTrigger")
                let removalMilestone = family.GetProperty("removalMilestone")

                if classification = "bootstrap-temporary" then
                    Assert.False(String.IsNullOrWhiteSpace(removalTrigger.GetString()))
                    let milestone = removalMilestone.GetString()
                    Assert.False(String.IsNullOrWhiteSpace milestone)

                    let mutable state = Unchecked.defaultof<JsonElement>

                    if features.TryGetProperty(milestone, &state) then
                        Assert.False(state.GetString() = "validated")
                else
                    Assert.Equal(JsonValueKind.Null, removalTrigger.ValueKind)
                    Assert.Equal(JsonValueKind.Null, removalMilestone.ValueKind)

                family.GetProperty("identities").EnumerateArray()
                |> Seq.map _.GetString()
                |> Seq.toList)

        let expected =
            [ yield! BuiltinTypeIdentity.all |> List.map (fst >> BuiltinTypeIdentity.stableKey)
              yield!
                  BuiltinProtocolIdentity.all
                  |> List.map (fst >> BuiltinProtocolIdentity.stableKey)
              yield! AuthenticatedTypeIdentity.all |> List.map AuthenticatedTypeIdentity.stableKey
              yield!
                  AuthenticatedProtocolIdentity.all
                  |> List.map AuthenticatedProtocolIdentity.stableKey
              yield! TrustedPrimitive.all |> List.map (fst >> TrustedPrimitive.stableKey) ]

        Assert.Equal<string>(expected |> List.sort, identities |> List.sort)
        Assert.Equal(identities.Length, identities |> List.distinct |> List.length)

        let identitiesByFamily =
            families
            |> List.map (fun family ->
                family.GetProperty("familyId").GetString(),
                (family.GetProperty("identities").EnumerateArray()
                 |> Seq.map _.GetString()
                 |> Set.ofSeq))
            |> Map.ofList

        let declaredEvidence = ResizeArray<string * string * string * string>()

        // Per-identity evidence binds to the annotated theory's own rows: the method is a theory
        // whose only data source is its declaring type's `Identities` (review F4).
        let identityTheory (method': MethodInfo) =
            Assert.NotNull(method'.GetCustomAttribute<TheoryAttribute>())

            let sources = method'.GetCustomAttributes<MemberDataAttribute>() |> Seq.toList

            Assert.True(
                (match sources with
                 | [ source ] -> source.MemberName = "Identities" && isNull source.MemberType
                 | _ -> false),
                $"{method'.DeclaringType.Name}.{method'.Name}: PrimitiveIdentityEvidence needs MemberData(nameof Identities)"
            )

        let familyEvidenceScopes =
            typeof<CompilerPrimitiveInventoryTests>.Assembly.GetTypes()
            |> Array.collect (fun testType ->
                testType.GetMethods(BindingFlags.Instance ||| BindingFlags.Public ||| BindingFlags.NonPublic))
            |> Array.collect (fun method' ->
                method'.GetCustomAttributes<PrimitiveFamilyEvidenceAttribute>()
                |> Seq.map (fun evidence -> evidence.FamilyId, evidence.Dimension, evidence.TestId)
                |> Seq.toArray)
            |> Set.ofArray

        for family in families do
            let familyId = family.GetProperty("familyId").GetString()
            let classification = family.GetProperty("classification").GetString()

            let familyIdentities =
                family.GetProperty("identities").EnumerateArray()
                |> Seq.map _.GetString()
                |> Set.ofSeq

            let required = Map.find classification requiredDimensions
            let coverage = System.Collections.Generic.HashSet<string>()

            let coveredIdentities =
                System.Collections.Generic.Dictionary<string, System.Collections.Generic.HashSet<string>>()

            for evidence in family.GetProperty("hostileEvidence").EnumerateArray() do
                let dimensions = evidence.GetProperty("dimensions").EnumerateObject() |> Seq.toList

                for dimension in dimensions do
                    Assert.Contains(dimension.Name, required)
                    coverage.Add dimension.Name |> ignore
                    let testId = dimension.Value.GetProperty("testId").GetString()

                    let representatives =
                        dimension.Value.GetProperty("representativeIdentities").EnumerateArray()
                        |> Seq.map _.GetString()
                        |> Seq.toList

                    Assert.NotEmpty representatives

                    for identity in representatives do
                        Assert.Contains(identity, familyIdentities)

                    let covered =
                        if familyEvidenceScopes.Contains(familyId, dimension.Name, testId) then
                            familyIdentities |> Set.toList
                        else
                            representatives

                    let dimensionCoverage =
                        match coveredIdentities.TryGetValue dimension.Name with
                        | true, values -> values
                        | _ ->
                            let values = System.Collections.Generic.HashSet<string>()
                            coveredIdentities[dimension.Name] <- values
                            values

                    for identity in covered do
                        dimensionCoverage.Add identity |> ignore
                        declaredEvidence.Add(familyId, dimension.Name, testId, identity)

            for dimension in required do
                Assert.Contains(dimension, coverage)
                Assert.Equal<Set<string>>(familyIdentities, coveredIdentities[dimension] |> Set.ofSeq)

        let reflectedEvidence =
            typeof<CompilerPrimitiveInventoryTests>.Assembly.GetTypes()
            |> Array.collect (fun testType ->
                testType.GetMethods(BindingFlags.Instance ||| BindingFlags.Public ||| BindingFlags.NonPublic))
            |> Array.collect (fun method' ->
                let hostileIds =
                    method'.GetCustomAttributes<HostileTestIdAttribute>()
                    |> Seq.map _.Id
                    |> Set.ofSeq

                let exact =
                    method'.GetCustomAttributes<PrimitiveEvidenceAttribute>()
                    |> Seq.map (fun evidence ->
                        Assert.Contains(evidence.TestId, hostileIds)
                        evidence.FamilyId, evidence.Dimension, evidence.TestId, evidence.Identity)

                let family =
                    method'.GetCustomAttributes<PrimitiveFamilyEvidenceAttribute>()
                    |> Seq.collect (fun evidence ->
                        Assert.Contains(evidence.TestId, hostileIds)

                        identitiesByFamily
                        |> Map.find evidence.FamilyId
                        |> Seq.map (fun identity -> evidence.FamilyId, evidence.Dimension, evidence.TestId, identity))

                // Per-identity theories: every MemberData row is one identity's evidence.
                let perIdentity =
                    method'.GetCustomAttributes<PrimitiveIdentityEvidenceAttribute>()
                    |> Seq.collect (fun evidence ->
                        Assert.Contains(evidence.TestId, hostileIds)
                        identityTheory method'

                        let rows =
                            method'.DeclaringType
                                .GetProperty("Identities", BindingFlags.Static ||| BindingFlags.Public)
                                .GetValue(null)
                            :?> seq<obj array>

                        rows
                        |> Seq.map (fun row ->
                            let identity = row[0] :?> string

                            let familyId =
                                identitiesByFamily
                                |> Map.findKey (fun _ identities -> Set.contains identity identities)

                            familyId, evidence.Dimension, evidence.TestId, identity))

                Seq.concat [ exact; family; perIdentity ] |> Seq.toArray)
            |> Array.sort
            |> Array.toList

        Assert.Equal<string * string * string * string>(
            declaredEvidence |> Seq.distinct |> Seq.sort |> Seq.toList,
            reflectedEvidence
        )

        // BORROW-QUALIFY-001 T5.2: every identity of every family has its own forgery row in each
        // forgery dimension (a per-identity theory row, never only a family-wide claim). The count
        // of families without that evidence is 0.
        let perIdentityForgery =
            typeof<CompilerPrimitiveInventoryTests>.Assembly.GetTypes()
            |> Array.collect (fun testType ->
                testType.GetMethods(BindingFlags.Instance ||| BindingFlags.Public ||| BindingFlags.NonPublic))
            |> Array.collect (fun method' ->
                method'.GetCustomAttributes<PrimitiveIdentityEvidenceAttribute>()
                |> Seq.map (fun evidence ->
                    identityTheory method'

                    let rows =
                        method'.DeclaringType
                            .GetProperty("Identities", BindingFlags.Static ||| BindingFlags.Public)
                            .GetValue(null)
                        :?> seq<obj array>

                    evidence.Dimension, rows |> Seq.map (fun row -> row[0] :?> string) |> Set.ofSeq)
                |> Seq.toArray)
            |> Array.groupBy fst
            |> Array.map (fun (dimension, sets) -> dimension, sets |> Array.map snd |> Set.unionMany)
            |> Map.ofArray

        let familiesWithoutPerIdentityForgery =
            identitiesByFamily
            |> Map.filter (fun _ identities ->
                [ "hir-forgery-denial"; "mir-forgery-denial"; "projection-forgery-denial" ]
                |> List.exists (fun dimension ->
                    not (
                        Set.isSubset
                            identities
                            (perIdentityForgery |> Map.tryFind dimension |> Option.defaultValue Set.empty)
                    )))
            |> Map.keys
            |> Seq.toList

        Assert.Equal<string list>([], familiesWithoutPerIdentityForgery)

    [<Fact>]
    member _.``semantic identity minting is deny by default with exact admissions``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "status", "compiler-primitives.json")))

        let root = document.RootElement

        let roots =
            [ "src/Buk.Semantics"
              "src/Buk.Mir"
              "src/Buk.Codegen"
              "src/Buk.Compiler"
              "src/Buk.Backend.Llvm" ]

        let literal = "\"(?:[^\"\\\\\\r\\n]|\\\\.)*\""

        let commonForbidden =
            [ Regex($"(?:Map\\.tryFind|Map\\.containsKey|Set\\.contains|List\\.contains|resolveNamedType)\\s+{literal}")
              Regex("\\b(?:package|moduleName|name)\\s*=\\s*expected(?:Package|Module|Name)\\b")
              Regex("\\bkey\\s*=\\s*\\$\"\\{package\\}/\\{moduleName\\}/(?:type|interface)/\\{name\\}\"")
              Regex(
                  $"namespaceName\\.Text\\s*=\\s*{literal}\\s*&&\\s*typeName\\.Text\\s*=\\s*{literal}\\s*&&\\s*methodName\\.Text\\s*=\\s*{literal}"
              )
              Regex($"List\\.tryFind\\s+\\(fun\\s+method'\\s*->\\s*method'\\.Name\\s*=\\s*{literal}\\)")
              Regex(
                  "StableKey\\.value\\s+[^\\r\\n]*(?:=|<>)\\s*(?:Builtin(?:Type|Protocol)Identity|TrustedPrimitive|Authenticated(?:Type|Protocol)Identity)\\.stableKey"
              )
              Regex(
                  "(?:Builtin(?:Type|Protocol)Identity|TrustedPrimitive|Authenticated(?:Type|Protocol)Identity)\\.stableKey[^\\r\\n]*(?:=|<>)\\s*StableKey\\.value"
              )
              Regex(
                  "\"(?:buk\\.(?:builtin|protocol|trusted)/|Buk\\.Std\\.[^\"\\\\]*/[^\"\\\\]*/(?:type|interface)/)(?:[^\"\\\\]|\\\\.)*\""
              )
              Regex(
                  "(?:Builtin(?:Type|Protocol)Identity|TrustedPrimitive|Authenticated(?:Type|Protocol)Identity)\\.stableKey"
              ) ]

        let semanticForbidden =
            [ Regex($"roles\\.ContainsKey\\s+{literal}")
              Regex($"roles\\[\\s*{literal}\\s*\\]")
              Regex($"\\b(?:comparison|operation|spelling)\\s*(?:=|<>)\\s*{literal}")
              Regex("exact\\s+[^\\r\\n]*\\[\\s*\"[^\"]+\"")
              Regex("(?<![A-Za-z0-9_.])\\[\\s*\"Some\"\\s*\\]") ]

        Assert.Contains(semanticForbidden, fun (pattern: Regex) -> pattern.IsMatch "let path = [ \"Some\" ]")

        for sample in
            [ "let expected = BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.I32"
              "let expected = TrustedPrimitive.stableKey MutexAcquire"
              "let expected = AuthenticatedTypeIdentity.stableKey OptionType"
              "let expected = AuthenticatedProtocolIdentity.stableKey FromProtocol"
              "if StableKey.value key = \"buk.builtin/i32\" then"
              "if StableKey.value key = \"buk.trusted/mutex-acquire\" then"
              "match StableKey.value key with | \"buk.protocol/From\" -> ()"
              "if StableKey.value key = \"Buk.Std.Kernel/Std.Kernel/type/Option\" then"
              "match StableKey.value key with | \"buk.builtin/i32\" -> ()"
              "raw.StartsWith(\"buk.builtin/\")"
              "raw.Contains(\"buk.builtin/i32\")" ] do
            Assert.Contains(commonForbidden, fun (pattern: Regex) -> pattern.IsMatch sample)

        let files =
            roots
            |> List.collect (fun root ->
                Directory.EnumerateFiles(Path.Combine(repository, root), "*.fs", SearchOption.AllDirectories)
                |> Seq.toList)

        let lineAt (text: string) index =
            let start = text.LastIndexOf('\n', max 0 (index - 1)) + 1

            let finish =
                match text.IndexOf('\n', index) with
                | -1 -> text.Length
                | value -> value

            text.Substring(start, finish - start).Trim()

        let observed =
            files
            |> List.collect (fun path ->
                let text = File.ReadAllText path
                let relative = Path.GetRelativePath(repository, path).Replace('\\', '/')

                (if relative.StartsWith("src/Buk.Semantics/", StringComparison.Ordinal) then
                     commonForbidden @ semanticForbidden
                 else
                     commonForbidden)
                |> List.collect (fun pattern ->
                    pattern.Matches text
                    |> Seq.cast<Match>
                    |> Seq.map (fun found -> relative, lineAt text found.Index, found.Value)
                    |> Seq.toList))
            |> List.distinct
            |> List.sort

        let admitted =
            root.GetProperty("semanticDecisionAdmissions").EnumerateArray()
            |> Seq.map (fun admission ->
                Assert.False(String.IsNullOrWhiteSpace(admission.GetProperty("owner").GetString()))
                Assert.False(String.IsNullOrWhiteSpace(admission.GetProperty("reason").GetString()))

                admission.GetProperty("path").GetString(),
                admission.GetProperty("line").GetString(),
                admission.GetProperty("expression").GetString())
            |> Seq.toList

        Assert.Equal(admitted.Length, admitted |> List.distinct |> List.length)
        let admitted = admitted |> List.sort

        let missing =
            Set.difference (Set.ofList observed) (Set.ofList admitted) |> Set.toList

        let stale = Set.difference (Set.ofList admitted) (Set.ofList observed) |> Set.toList

        let render label (values: (string * string * string) list) =
            label
            + $" ({List.length values})="
            + System.Text.Json.JsonSerializer.Serialize(values |> List.truncate 20)

        let mismatch = render "missing" missing + "\n" + render "stale" stale

        Assert.True((admitted = observed), mismatch)

        let pathSemanticSwitches =
            files
            |> List.collect (fun path ->
                Regex.Matches(
                    File.ReadAllText path,
                    "(?:StartsWith|EndsWith|Contains)\\(\"(?:Buk\\.Std\\.|buk\\.(?:builtin|protocol|trusted)/)"
                )
                |> Seq.cast<Match>
                |> Seq.map (fun _ -> Path.GetRelativePath(repository, path).Replace('\\', '/'))
                |> Seq.toList)

        Assert.Empty pathSemanticSwitches

    [<Fact>]
    member _.``retired Thread behavioral compiler shims cannot return``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let roots =
            [ "src/Buk.Semantics"
              "src/Buk.Mir"
              "src/Buk.Codegen"
              "src/Buk.Backend.Llvm" ]

        let forbidden =
            [ "thread-spawn"
              "thread-scope-spawn"
              "native-thread-start-support"
              "native-thread-join-support"
              "MirThreadSpawn"
              "MirThreadJoin"
              "MirThreadScopeSpawn"
              "thread_state_heap"
              "thread_scope_heap" ]

        let matches =
            roots
            |> List.collect (fun root ->
                Directory.EnumerateFiles(Path.Combine(repository, root), "*.fs", SearchOption.AllDirectories)
                |> Seq.collect (fun path ->
                    let text = File.ReadAllText path

                    forbidden
                    |> Seq.choose (fun token ->
                        if text.Contains(token, StringComparison.Ordinal) then
                            Some(Path.GetRelativePath(repository, path), token)
                        else
                            None))
                |> Seq.toList)

        Assert.Empty matches

    [<Fact>]
    member _.``ownership classifiers and disposition propagation are bounded worklists``() =
        let depth = 12000

        let copy =
            OwnershipObligations.isDispositionCopy
                CopyBounds.concrete
                ((=) depth)
                (fun value ->
                    if value < depth then
                        Some(DispositionAggregate(false, false, [ value + 1 ]))
                    else
                        None)
                0

        Assert.True copy

        let cyclicCopy =
            OwnershipObligations.isDispositionCopy
                CopyBounds.concrete
                (fun (_: int) -> false)
                (fun value -> Some(DispositionAggregate(false, false, [ value ])))
                0

        Assert.True cyclicCopy

        let key index = FunctionId.create (index + 1), 0

        let owners =
            [ 0..depth ]
            |> List.map (fun index -> key index, TypeId.create (index + 100))
            |> Map.ofList

        let analyses =
            [ 0..depth ]
            |> List.map (fun index ->
                key index,
                ((if index = depth then Set.singleton Returned else Set.empty),
                 (if index = depth then
                      Set.empty
                  else
                      Set.singleton (key (index + 1)))))
            |> Map.ofList

        let summaries =
            OwnershipObligations.resolveTakeFailureDispositions id (fun _ -> None) Map.empty owners Map.empty analyses

        Assert.Equal<Set<TakeFailureDisposition>>(Set.singleton Returned, summaries[key 0])

    [<Theory;
      InlineData("HIR", false);
      InlineData("HIR", true);
      InlineData("MIR", false);
      InlineData("MIR", true);
      InlineData("Projection", false);
      InlineData("Projection", true);
      InlineData("Codegen", false);
      InlineData("Codegen", true);
      InlineData("LinkPlan", false);
      InlineData("LinkPlan", true);
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      Trait("Category", "Projection");
      Trait("Category", "Backend")>]
    member _.``admission representations are inaccessible downstream``(owner: string, sameCompilation: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let temporary =
            Path.Combine(Path.GetTempPath(), "buk-admission-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory temporary |> ignore

        // Use the repository-selected SDK through the normal xUnit route. Compile
        // positive controls first so missing references cannot masquerade as opacity.
        let run arguments =
            let start = System.Diagnostics.ProcessStartInfo("dotnet")
            start.WorkingDirectory <- repository
            start.UseShellExecute <- false
            start.CreateNoWindow <- true
            start.RedirectStandardOutput <- true
            start.RedirectStandardError <- true
            arguments |> List.iter start.ArgumentList.Add
            use child = System.Diagnostics.Process.Start start
            let output = child.StandardOutput.ReadToEndAsync()
            let errors = child.StandardError.ReadToEndAsync()

            if not (child.WaitForExit 30000) then
                child.Kill true
                child.WaitForExit()
                failwith "admission compile probe exceeded 30 seconds"

            child.ExitCode, output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult()

        try
            let versionExit, version = run [ "--version" ]
            Assert.True((versionExit = 0), version)
            let sdkExit, sdks = run [ "--list-sdks" ]
            Assert.True((sdkExit = 0), sdks)

            let sdk =
                sdks.Split('\n')
                |> Array.tryPick (fun line ->
                    let matched =
                        Regex.Match(line.Trim(), "^" + Regex.Escape(version.Trim()) + @" \[(.+)\]$")

                    if matched.Success then
                        Some matched.Groups[1].Value
                    else
                        None)
                |> Option.defaultWith (fun () -> failwith $"selected SDK {version.Trim()} missing from {sdks}")

            let compiler = Path.Combine(sdk, version.Trim(), "FSharp", "fsc.dll")
            let runtime = Path.GetDirectoryName(typeof<obj>.Assembly.Location)

            let codegenSources = sameCompilation && (owner = "Codegen" || owner = "LinkPlan")

            let references =
                (AppContext.GetData "TRUSTED_PLATFORM_ASSEMBLIES" :?> string).Split(Path.PathSeparator)
                |> Array.filter (fun path -> Path.GetDirectoryName path = runtime)
                |> Array.append
                    [| typeof<unit>.Assembly.Location
                       typeof<TypeId>.Assembly.Location
                       typeof<Buk.SourceSyntax.SyntaxTree>.Assembly.Location
                       typeof<Buk.Project.CodegenTarget>.Assembly.Location
                       typeof<VerifiedHir>.Assembly.Location
                       typeof<Buk.Mir.VerifiedCodegenReady>.Assembly.Location |]
                |> Array.append (
                    if not sameCompilation && (owner = "Codegen" || owner = "LinkPlan") then
                        [| typeof<Buk.Codegen.VerifiedCodegenUnit>.Assembly.Location |]
                    else
                        [||]
                )
                |> Array.distinct
                |> Array.map (fun path -> "-r:" + path)
                |> Array.toList

            let probe = Path.Combine(temporary, "Probe.fs")

            let admission, observations, forgeries =
                match owner with
                | "HIR" ->
                    Path.Combine(repository, "src", "Buk.Semantics", "Hir", "HirVerification"),
                    [ "let access (value: VerifiedHir) : HirProgram = HirVerification.value value" ],
                    [ "let forge : VerifiedHir = VerifiedHir(false, Unchecked.defaultof<HirProgram>)" ]
                | "MIR" ->
                    Path.Combine(repository, "src", "Buk.Mir", "MirAdmission"),
                    [ "let access (value: VerifiedCodegenReady) : UncheckedMir = MirAdmission.value value"
                      "let fingerprint (value: MirBody<SemanticGenericState>) = MirAdmission.fingerprint value" ],
                    [ "let forge : MirBody<SemanticGenericState> = MirBody(Unchecked.defaultof<BuiltinTypes>, Unchecked.defaultof<EventEffectAuthority>, Unchecked.defaultof<UncheckedMir>, Unchecked.defaultof<_>, Unchecked.defaultof<_>)"
                      "let forge : VerifiedCodegenReady = VerifiedCodegenReady(Unchecked.defaultof<MirBody<CodegenReadyState>>)" ]
                | "Projection" ->
                    Path.Combine(repository, "src", "Buk.Semantics", "Projection", "ProjectionBundle"),
                    [ "let access (value: VerifiedGenericCapsule) : GenericCapsule = ProjectionBundle.capsuleFacts value"
                      "let selected (value: SelectedGenericDefinition) : GenericDefinition = ProjectionBundle.selectedDefinitionFacts value" ],
                    [ "let forge : VerifiedGenericCapsule = { Bundle = Unchecked.defaultof<VerifiedBundle>; Capsule = Unchecked.defaultof<GenericCapsule> }"
                      "let forge : SelectedGenericDefinition = { Capsule = Unchecked.defaultof<VerifiedGenericCapsule>; Definition = Unchecked.defaultof<GenericDefinition> }" ]
                | "Codegen" ->
                    Path.Combine(repository, "src", "Buk.Codegen", "Codegen"),
                    [ "let access (value: VerifiedCodegenUnit) : CodegenUnit = Abi.value value"
                      "let admit (value: CodegenUnit) : VerifiedCodegenUnit option = Abi.admit value" ],
                    [ "let forge : VerifiedCodegenUnit = VerifiedCodegenUnit(Unchecked.defaultof<CodegenUnit>)" ]
                | "LinkPlan" ->
                    Path.Combine(repository, "src", "Buk.Codegen", "LinkPlan"),
                    [ "let access (value: VerifiedLinkPlan) : LinkPlan = LinkPlan.value value"
                      "let admit (identity: string -> Buk.Base.ContentHash) (inputs: ResolvedLinkInputs) (value: LinkPlan) : Result<VerifiedLinkPlan, string> = LinkPlan.verify identity inputs value" ],
                    [ "let forge : VerifiedLinkPlan = VerifiedLinkPlan(Unchecked.defaultof<LinkPlan>)" ]
                | _ -> failwith $"unknown admission probe owner {owner}"

            // Buk.Tests is the real friend identity. The second case additionally
            // compiles the actual admission signature/implementation before Probe.
            let sources =
                (if sameCompilation && owner = "Projection" then
                     // Trust fields are private to the contracts' assembly. Compile
                     // the bundle's real dependency closure so every raw schema
                     // identity and verifier belongs to this same probe assembly.
                     [ "ProjectionContracts.fs"
                       "ProjectionIdentity.fs"
                       "ProjectionEncoding.fs"
                       "ProjectionTypeIndex.fs"
                       "ProjectionIndexVerify.fsi"
                       "ProjectionIndexVerify.fs"
                       "ProjectionConformanceVerify.fs"
                       "ProjectionConformanceIndex.fs"
                       "ProjectionCompanions.fs"
                       "ProjectionGenericVerify.fs"
                       "ProjectionBundle.fsi"
                       "ProjectionBundle.fs" ]
                     |> List.map (fun file -> Path.Combine(Path.GetDirectoryName admission, file))
                 elif codegenSources then
                     // Compile the actual project closure, including both opaque
                     // signatures. Do not reference Buk.Codegen here: the positive
                     // controls must use these source-owned model and token types.
                     [ "RuntimePlanModel.fs"
                       "CodegenModel.fs"
                       "LinkPlanModel.fs"
                       "LayoutPlan.fs"
                       "NativeThreadPlan.fs"
                       "AbiPlan.fs"
                       "RuntimePrograms.fs"
                       "RuntimeProgramVerify.fs"
                       "RuntimePlan.fs"
                       "Codegen.fsi"
                       "Codegen.fs"
                       "LinkPlan.fsi"
                       "LinkPlan.fs" ]
                     |> List.map (fun file -> Path.Combine(Path.GetDirectoryName admission, file))
                 elif sameCompilation then
                     [ admission + ".fsi"; admission + ".fs" ]
                 else
                     [])
                @ [ probe ]

            let arguments =
                [ compiler
                  "--target:library"
                  "--targetprofile:netcore"
                  "--noframework"
                  "--out:" + Path.Combine(temporary, "Buk.Tests.dll") ]
                @ references
                @ sources

            let accessible =
                "namespace Buk.Tests\nopen Buk.Semantics\nopen Buk.Mir\n"
                + (if owner = "Codegen" || owner = "LinkPlan" then
                       "open Buk.Codegen\n"
                   else
                       "")
                + "module AdmissionProbe =\n"
                + (observations |> List.map (fun line -> "    " + line + "\n") |> String.concat "")

            File.WriteAllText(probe, accessible)
            let acceptedExit, accepted = run arguments
            Assert.True((acceptedExit = 0), accepted)

            // Compile each attempt independently: one rejected constructor must
            // not hide a second constructor that has accidentally become public.
            let forgeLine = accessible.Split('\n').Length

            for forgery in forgeries do
                File.WriteAllText(probe, accessible + "    " + forgery + "\n")
                let rejectedExit, rejected = run arguments
                Assert.True(rejectedExit <> 0, $"{owner} wrapper construction was accessible: {forgery}")

                Assert.True(
                    Regex.IsMatch(rejected, $@"Probe\.fs\({forgeLine},\d+\): error FS(0039|0786|0800|1093|1094)"),
                    rejected
                )
        finally
            Directory.Delete(temporary, true)

    [<Fact; Trait("Category", "Architecture")>]
    member _.``xunit runner bounds collection parallelism``() =
        let path = Path.Combine(AppContext.BaseDirectory, "xunit.runner.json")
        Assert.True(File.Exists path)
        use document = JsonDocument.Parse(File.ReadAllText path)
        let root = document.RootElement
        Assert.True(root.GetProperty("parallelizeTestCollections").GetBoolean())
        // 12 of 16 logical CPUs: the 2026-09-24 full run peaked at 44 GB of 62 GB with 12 threads.
        Assert.Equal(12, root.GetProperty("maxParallelThreads").GetInt32())

    // Decision MD3: a diagnostic is located at a real source node or is package-level; the
    // synthetic origin 0+0 of declarations without source is never a location. The literal lives
    // only in `SyntheticOrigin`; every other use of that origin is a named non-diagnostic record
    // field or evaluator plumbing, admitted per file below, and no producer may fall back to it.
    [<Fact>]
    member _.``the synthetic origin is never a diagnostic location``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let zeroLiteral =
            Regex(
                "TextRange\\.create\\s*\\(?\\s*0\\s*,?\\s+0\\b|\\{\\s*Start\\s*=\\s*0\\s*;\\s*Length\\s*=\\s*0\\s*\\}"
            )

        let synthetic = Regex("SyntheticOrigin\\.range")

        let fallback =
            Regex(
                "(?:defaultValue|defaultWith[^\\r\\n]*->)\\s*\\(?\\s*(?:Buk\\.SourceSyntax\\.)?SyntheticOrigin\\.range"
            )

        let diagnosticUse =
            Regex("\\bdiagnostic(?:At)?\\b[^\\r\\n]*SyntheticOrigin\\.range")

        // Named admissions: synthesized or imported declaration origins (`Origin =`), imported
        // pseudo-syntax ranges (`Range =`), the rehydration and constant plumbing origins, and
        // the imported conformance candidates that parent validation never reports.
        let admitted =
            Map.ofList
                [ "src/Buk.Semantics/Binding/BodyBinding.fs", 1
                  "src/Buk.Semantics/Binding/ConformanceBinding.fs", 1
                  "src/Buk.Semantics/Binding/ConformanceDeclarations.fs", 2
                  "src/Buk.Semantics/Binding/DeclarationIndex.fs", 2
                  // ERROR-COMPOSE-001: the member case name of a synthesized forwarding arm;
                  // PatternBinding admits a member case pattern only with this provenance,
                  // and reports at the arm's pattern range, never at the token.
                  "src/Buk.Semantics/Binding/FailureBinding.fs", 1
                  "src/Buk.Semantics/Binding/FunctionSignatures.fs", 2
                  "src/Buk.Semantics/Binding/TypeDefinitions.fs", 2
                  // PR56 also records an imported interface method's non-diagnostic Origin.
                  "src/Buk.Semantics/Imports/ImportedDeclarations.fs", 5
                  "src/Buk.Semantics/Imports/ImportedTypeCatalog.fs", 10
                  "src/Buk.Semantics/Meta.fs", 1
                  "src/Buk.Semantics/Projection/ProjectionRehydration.fs", 1
                  // ERROR-COMPOSE-001: the structural definitions and the failure-set member
                  // cases and fields are synthesized declarations (their `Origin =`).
                  "src/Buk.Semantics/Projection/ProjectionSourceIndex.fs", 4
                  "src/Buk.Semantics/Types/SemanticTypeCatalog.fs", 4
                  "src/Buk.Semantics/Types/TypeNormalization.fs", 1 ]

        for sample in
            [ "|> Option.defaultValue (SyntheticOrigin.range)"
              "|> Option.defaultValue Buk.SourceSyntax.SyntheticOrigin.range" ] do
            Assert.Matches(fallback, sample)

        Assert.Matches(zeroLiteral, "(TextRange.create 0 0)")
        Assert.Matches(diagnosticUse, "diagnostic \"SEM1\" tree SyntheticOrigin.range \"m\"")

        let files =
            Directory.EnumerateFiles(Path.Combine(repository, "src"), "*.fs", SearchOption.AllDirectories)
            |> Seq.map (fun path -> Path.GetRelativePath(repository, path).Replace('\\', '/'))
            |> Seq.filter (fun path -> not (path.Contains "/bin/" || path.Contains "/obj/"))
            |> Seq.toList

        let problems = Collections.Generic.List<string>()

        for file in files do
            let lines = File.ReadAllLines(Path.Combine(repository, file))

            lines
            |> Array.iteri (fun index line ->
                let at = $"{file}:{index + 1}"

                if zeroLiteral.IsMatch line && file <> "src/Buk.SourceSyntax/Syntax.fs" then
                    problems.Add $"{at}: literal zero range outside SyntheticOrigin"

                if fallback.IsMatch line then
                    problems.Add $"{at}: fallback to the synthetic origin"

                if diagnosticUse.IsMatch line then
                    problems.Add $"{at}: diagnostic at the synthetic origin")

            let uses = lines |> Array.sumBy (fun line -> synthetic.Matches(line).Count)
            let expected = admitted |> Map.tryFind file |> Option.defaultValue 0

            if uses <> expected then
                problems.Add $"{file}: {uses} synthetic-origin uses, {expected} admitted"

        let definition =
            File.ReadAllLines(Path.Combine(repository, "src", "Buk.SourceSyntax", "Syntax.fs"))
            |> Array.filter zeroLiteral.IsMatch

        Assert.Equal<string>([| "    let range = TextRange.create 0 0" |], definition)
        Assert.Empty problems
