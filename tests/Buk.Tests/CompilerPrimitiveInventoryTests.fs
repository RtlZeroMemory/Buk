namespace Buk.Tests

open System
open System.IO
open System.Text.Json
open Buk.Semantics
open Xunit

[<Trait("Category", "Architecture")>]
type CompilerPrimitiveInventoryTests() =
    [<Fact>]
    member _.``compiler primitive inventory exactly covers registered identities``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "status", "compiler-primitives.json")))

        let root = document.RootElement
        Assert.Equal("buk.compiler-primitives.v1", root.GetProperty("schemaVersion").GetString())

        let families = root.GetProperty("primitiveFamilies").EnumerateArray() |> Seq.toList

        let identities =
            families
            |> List.collect (fun family ->
                for property in [ "canonicalOwner"; "reason"; "projectionConsequences" ] do
                    Assert.False(String.IsNullOrWhiteSpace(family.GetProperty(property).GetString()), property)

                for property in [ "admittedPhases"; "verifierRules"; "hostileTests" ] do
                    Assert.NotEmpty(family.GetProperty(property).EnumerateArray())

                let mutable removalTrigger = Unchecked.defaultof<JsonElement>
                Assert.True(family.TryGetProperty("removalTrigger", &removalTrigger))

                family.GetProperty("identities").EnumerateArray()
                |> Seq.map _.GetString()
                |> Seq.toList)

        let expected =
            [ yield! BuiltinTypeIdentity.all |> List.map (fst >> BuiltinTypeIdentity.stableKey)
              yield!
                  BuiltinProtocolIdentity.all
                  |> List.map (fst >> BuiltinProtocolIdentity.stableKey)
              yield! TrustedPrimitive.all |> List.map (fst >> TrustedPrimitive.stableKey) ]

        Assert.Equal<string>(expected |> List.sort, identities |> List.sort)
        Assert.Equal(identities.Length, identities |> List.distinct |> List.length)
