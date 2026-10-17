// What this file is:
// Borrow, memory and explanation tests. `SemanticExplanationTests` is one xUnit collection in that domain.
// What it does:
// Checks ownership facts, explanations and relation adversaries.
// Why and how:
// Malformed IR neighbors stay independent of native execution proofs. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "borrow")>]
type SemanticExplanationTests() =

    let publicExplanations (report: SemanticExplanationReportV1) =
        report.Explanations |> List.filter (fun value -> value.Witnesses.IsEmpty)

    [<Theory;
      InlineData("whole", false);
      InlineData("field", false);
      InlineData("branch", false);
      InlineData("alias", false);
      InlineData("nested", false);
      InlineData("separate", false);
      InlineData("invoke", false);
      InlineData("failure", false);
      InlineData("mixed", false);
      InlineData("changed-origin", true);
      InlineData("local-changed-origin", false);
      InlineData("local-call-origin", false);
      InlineData("local-field-origin", false);
      InlineData("local-callback-origin", false);
      InlineData("nested-callback-origin", false);
      InlineData("nested-callback-independent", false);
      InlineData("nested-return-origin", false);
      InlineData("nested-return-independent", false);
      InlineData("callback-index-origin", false);
      InlineData("callback-index-independent", false);
      InlineData("local-callback-independent", false);
      InlineData("local-callback-scalar", false);
      InlineData("local-uninvoked", false);
      InlineData("local-field-overwritten", false);
      InlineData("callback-alias", false);
      InlineData("callback-alias-overwritten", false);
      InlineData("callback-alias-scalar", false);
      InlineData("local-independent", false);
      InlineData("local-call-independent", false);
      InlineData("independent", false);
      InlineData("nested-independent", false);
      InlineData("nested-scalar", false);
      InlineData("scalar", false);
      InlineData("echo", false);
      Trait("Category", "BorrowCore")>]
    member _.``returned borrow does not authorize a separate parameter store``(shape: string, retain: bool) =
        let store =
            match shape with
            | "whole" -> "destination = Holder { Saved: borrowed, Count: 1 };"
            | "field" -> "destination.Saved = borrowed;"
            | "branch" -> "if destination.Count == 0 { destination.Saved = borrowed; }"
            | "alias" -> "let alias = borrowed; destination = Holder { Saved: alias, Count: 1 };"
            | "nested" ->
                "let outer = Outer { Inner: Holder { Saved: borrowed, Count: 1 } }; destination.Saved = outer.Inner.Saved;"
            | "separate" -> "destination.Saved = other;"
            | "invoke" -> "destination.Saved = borrowed; if destination.Count == 0 { fail 7; }"
            | "failure" -> "destination.Saved = borrowed; fail 7;"
            | "mixed" ->
                "var selected = borrowed; if destination.Count == 0 { selected = destination.Saved; } destination.Saved = selected;"
            | "changed-origin" -> "incoming.Count = 1; destination.Saved = incoming.Saved;"
            | "local-changed-origin" ->
                "var local = Holder { Saved: borrowed, Count: 0 }; local.Count = 1; destination = local;"
            | "local-call-origin" ->
                "var local = Holder { Saved: borrowed, Count: 0 }; Touch(change local); destination = local;"
            | "local-field-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; local.Saved = borrowed; destination = local;"
            | "local-callback-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { local = Holder { Saved: borrowed, Count: 1 }; return 0; }); destination = local;"
            | "nested-callback-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { Apply(|| { local = Holder { Saved: borrowed, Count: 1 }; return 0; }); return 0; }); destination = local;"
            | "nested-callback-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); return 0; }); destination = local;"
            | "nested-return-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { return Apply(|| { local = Holder { Saved: borrowed, Count: 1 }; return 0; }); }); destination = local;"
            | "nested-return-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { return Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); }); destination = local;"
            | "callback-index-origin" ->
                "let outerIndex: usize = 0; var local = Holder { Saved: destination.Saved, Count: outerIndex }; Apply(|| { let index: usize = 1; let choices: [Holder; 2] = [Holder { Saved: destination.Saved, Count: 0 }, Holder { Saved: borrowed, Count: 1 }]; local = choices[index]; return 0; }); destination = local;"
            | "callback-index-independent" ->
                "let outerIndex: usize = 0; var local = Holder { Saved: destination.Saved, Count: outerIndex }; Apply(|| { let index: usize = 1; let choices: [Holder; 2] = [Holder { Saved: borrowed, Count: 0 }, Holder { Saved: destination.Saved, Count: 1 }]; local = choices[index]; return 0; }); destination = local;"
            | "local-callback-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { local = Holder { Saved: destination.Saved, Count: 1 }; return 0; }); destination = local;"
            | "local-callback-scalar" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); destination = local;"
            | "local-uninvoked" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; let unused: func change(): usize = || { local = Holder { Saved: borrowed, Count: 1 }; return 0; }; destination = local;"
            | "local-field-overwritten" ->
                "var local = Holder { Saved: borrowed, Count: 0 }; local.Saved = destination.Saved; destination = local;"
            | "callback-alias" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { let alias = borrowed; local = Holder { Saved: alias, Count: 1 }; return 0; }); destination = local;"
            | "callback-alias-overwritten" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { var alias = Holder { Saved: borrowed, Count: 0 }; alias = Holder { Saved: destination.Saved, Count: 1 }; local = alias; return 0; }); destination = local;"
            | "callback-alias-scalar" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { var alias = Holder { Saved: destination.Saved, Count: 0 }; alias.Count = borrowed.Count(); local = alias; return 0; }); destination = local;"
            | "local-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; local.Count = 1; destination = local;"
            | "local-call-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Touch(change local); destination = local;"
            | "independent" -> "destination = Holder { Saved: destination.Saved, Count: 1 };"
            | "nested-independent" -> "let outer = Outer { Inner: destination }; destination.Saved = outer.Inner.Saved;"
            | "nested-scalar" -> "destination = Holder { Saved: destination.Saved, Count: incoming.Count };"
            | "scalar" -> "destination.Count = borrowed.Count();"
            | _ -> ""

        let failure =
            if shape = "invoke" || shape = "failure" then
                " fails i32"
            else
                ""

        let finish = if shape = "failure" then "" else "return borrowed;"

        let source =
            $"module Main; view struct Holder {{ Saved: Span[u8]; Count: usize; }} view struct Outer {{ Inner: Holder; }} func Touch(change value: Holder) {{ value.Count = 1; }} func Apply(func change action(): usize): usize {{ return action(); }} func Save(change destination: Holder, borrowed: Span[u8], other: Span[u8], change incoming: Holder): Span[u8]{failure} {{ {store} {finish} }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let result =
            verified
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        // CARRIED-LOAN-CONTAINERS-001: a store of a Look input into the Change
        // destination is the body's retention, published as `backed_by(destination,
        // input)`; the returned relation still authorizes nothing. A Change source
        // (`incoming`) stays rejected. A closure's captures flow into each other (G2a):
        // a closure that captures `borrowed` beside a Change capture of a local that
        // reaches `destination` publishes the same retention, whether or not its body
        // stores `borrowed` (an upper bound, sound for callers; exact closure retention
        // is backlog). Before G2a the five closure shapes that store `borrowed` were
        // rejected (MIR061: a closure store had no relation to publish); the published
        // retention now protects callers (tests/corpus/fail/relations/g2a-callback-store-*).
        let retainedInput =
            match shape with
            | "whole"
            | "field"
            | "branch"
            | "alias"
            | "nested"
            | "invoke"
            | "failure"
            | "mixed"
            | "local-changed-origin"
            | "local-field-origin"
            | "local-call-origin"
            | "local-callback-origin"
            | "nested-callback-origin"
            | "nested-return-origin"
            | "callback-index-origin"
            | "callback-alias"
            // Retention inference does not follow the field overwrite: the published
            // retention is an upper bound (sound for callers; backlog).
            | "local-field-overwritten" -> Some 1
            | "separate" -> Some 2
            // Point-sensitive retention inference (BORROW-PRECISION-CLOSEOUT-001) follows
            // the constant index and the overwritten alias inside the closure, so these
            // independent shapes retain nothing, as the other closure-only independent
            // shapes do since G2c (formerly an upper bound of `borrowed`).
            | "callback-index-independent"
            | "callback-alias-overwritten"
            | _ -> None

        let parameter index =
            { Root = ParameterRoot index
              Path = [] }

        let retained =
            Helpers.admittedRelations builtins verified "Save"
            |> RelationDescriptor.relations
            |> List.choose (function
                | BackedBy(target, sources) when target = parameter 0 -> Some sources
                | _ -> None)
            |> List.concat

        if retain then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "returned relation authorized a separate retaining store"
        else
            result |> Helpers.get

            match retainedInput with
            | Some input -> Assert.Equal<BoundaryPlace list>([ parameter input ], retained)
            | None -> Assert.Empty retained

    [<Theory;
      InlineData("direct", true);
      InlineData("receiver-replacement", true);
      InlineData("receiver-alias", true);
      InlineData("receiver-nested", true);
      InlineData("receiver-repeat", true);
      InlineData("receiver-failure", true);
      InlineData("receiver-conflict", true);
      InlineData("parameter-replacement", true);
      InlineData("parameter-failure", true);
      InlineData("receiver-independent", false);
      InlineData("receiver-overwritten-independent", false);
      InlineData("receiver-snapshot-before", true);
      InlineData("receiver-snapshot-after", false);
      InlineData("receiver-both-branches", false);
      InlineData("receiver-one-branch", true);
      InlineData("receiver-zero-loop", true);
      InlineData("receiver-after-loop", false);
      InlineData("receiver-returned-aggregate", true);
      InlineData("receiver-callback", true);
      InlineData("receiver-callback-independent", false);
      InlineData("receiver-uninvoked-callback", false);
      InlineData("receiver-nested-callback", true);
      InlineData("receiver-callback-scalar", false);
      InlineData("overwritten-field-independent", false);
      InlineData("receiver-selected-independent", false);
      InlineData("parameter-independent", false);
      InlineData("local-holder", false);
      InlineData("aggregate", true);
      InlineData("nested", true);
      InlineData("alias", true);
      InlineData("nested-alias", true);
      InlineData("repeat-first", true);
      InlineData("repeat-last", true);
      InlineData("selected", true);
      InlineData("scalar", false);
      InlineData("aggregate-scalar", false);
      InlineData("repeat-independent", false);
      InlineData("repeat-borrowed", true);
      Trait("Category", "BorrowCore");
      Trait("Category", "Native")>]
    member _.``Reader destination cannot be retained in mutable field storage``(shape: string, retain: bool) =
        let body =
            match shape with
            | "direct" -> "self.Saved = buffer.AsSpan(); return 0;"
            | "receiver-replacement"
            | "receiver-conflict" -> "self = Input { Saved: buffer.AsSpan(), Count: 1 }; return 0;"
            | "receiver-alias" ->
                "let replacement = Input { Saved: buffer.AsSpan(), Count: 1 }; let alias = replacement; self = alias; return 0;"
            | "receiver-nested" ->
                "let outer = Outer { Envelope: Envelope { Saved: buffer.AsSpan(), Count: 1 } }; self = Input { Saved: outer.Envelope.Saved, Count: 1 }; return 0;"
            | "receiver-repeat" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self = Input { Saved: copies[1].Saved, Count: 1 }; return 0;"
            | "receiver-failure" -> "self = Input { Saved: buffer.AsSpan(), Count: 1 }; fail 23;"
            | "parameter-replacement"
            | "parameter-failure"
            | "parameter-independent" -> "return try Replace(change self, change buffer);"
            | "receiver-independent" -> "self = Input { Saved: self.Saved, Count: 1 }; return 0;"
            | "receiver-overwritten-independent" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; replacement = Input { Saved: self.Saved, Count: 1 }; self = replacement; return 0;"
            | "receiver-snapshot-before" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; let snapshot = replacement; replacement = Input { Saved: self.Saved, Count: 1 }; self = snapshot; return 0;"
            | "receiver-snapshot-after" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; replacement = Input { Saved: self.Saved, Count: 1 }; let snapshot = replacement; self = snapshot; return 0;"
            | "receiver-both-branches" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; if self.Count == 0 { replacement = Input { Saved: self.Saved, Count: 1 }; } else { replacement = Input { Saved: self.Saved, Count: 1 }; } self = replacement; return 0;"
            | "receiver-one-branch" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; if self.Count == 0 { replacement = Input { Saved: self.Saved, Count: 1 }; } self = replacement; return 0;"
            | "receiver-zero-loop" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; while self.Count > 0 { replacement = Input { Saved: self.Saved, Count: 1 }; break; } self = replacement; return 0;"
            | "receiver-after-loop" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; while self.Count > 0 { replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; break; } replacement = Input { Saved: self.Saved, Count: 1 }; self = replacement; return 0;"
            | "receiver-returned-aggregate" ->
                "let envelope = Observe(change buffer); let saved = envelope.Saved; self = Input { Saved: saved, Count: 1 }; return 0;"
            | "receiver-callback" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; Apply(|| { replacement = borrowed; return 0; }); self = replacement; return 0;"
            | "receiver-callback-independent" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let independent = Input { Saved: self.Saved, Count: 1 }; Apply(|| { replacement = independent; return 0; }); self = replacement; return 0;"
            | "receiver-uninvoked-callback" ->
                "var replacement = Input { Saved: self.Saved, Count: 1 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; let action: func change(): usize = || { replacement = borrowed; return 0; }; self = replacement; return 0;"
            | "receiver-nested-callback" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; var action: func change(): usize = || { replacement = borrowed; return 0; }; Apply(|| { return action(); }); self = replacement; return 0;"
            | "receiver-callback-scalar" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; let independent = Input { Saved: self.Saved, Count: 1 }; Apply(|| { replacement = Input { Saved: independent.Saved, Count: borrowed.Count }; return 0; }); self = replacement; return 0;"
            | "overwritten-field-independent" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; replacement = Input { Saved: self.Saved, Count: 1 }; self.Saved = replacement.Saved; self.Count = 1; return 0;"
            | "receiver-selected-independent" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self = Input { Saved: copies[0].Independent, Count: 1 }; return 0;"
            | "local-holder" ->
                "var holder = Envelope { Saved: self.Saved, Count: 0 }; holder = Envelope { Saved: buffer.AsSpan(), Count: 1 }; let count = holder.Saved.Count(); let again = buffer.Mut(); self.Count = count; return 0;"
            | "aggregate" ->
                "let envelope = Envelope { Saved: buffer.AsSpan(), Count: 1 }; self.Saved = envelope.Saved; return 0;"
            | "nested" ->
                "let outer = Outer { Envelope: Envelope { Saved: buffer.AsSpan(), Count: 1 } }; self.Saved = outer.Envelope.Saved; return 0;"
            | "alias" ->
                "let envelope = Envelope { Saved: buffer.AsSpan(), Count: 1 }; let alias = envelope; self.Saved = alias.Saved; return 0;"
            | "nested-alias" ->
                "let outer = Outer { Envelope: Envelope { Saved: buffer.AsSpan(), Count: 1 } }; let alias = outer; self.Saved = alias.Envelope.Saved; return 0;"
            | "repeat-first" -> "let copies: [Span[u8]; 2] = [buffer.AsSpan(); 2]; self.Saved = copies[0]; return 0;"
            | "repeat-last" -> "let copies: [Span[u8]; 2] = [buffer.AsSpan(); 2]; self.Saved = copies[1]; return 0;"
            | "repeat-independent" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self.Saved = copies[0].Independent; self.Count = 1; return 0;"
            | "repeat-borrowed" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self.Saved = copies[1].Saved; return 0;"
            | "selected" -> "self.Saved = Envelope { Saved: buffer.AsSpan(), Count: 1 }.Saved; return 0;"
            | "aggregate-scalar" ->
                "let envelope = Envelope { Saved: buffer.AsSpan(), Count: 1 }; self.Count = envelope.Count; return 0;"
            | _ -> "self.Count = buffer.AsSpan().Count(); return 0;"

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "io.buk"))
                .Replace("module Std.IO;", "module Main;")

        let source =
            io
            + $"""
view struct Envelope {{ Saved: Span[u8]; Count: usize; }}
view struct Outer {{ Envelope: Envelope; }}
view struct Pair {{ Saved: Span[u8]; Independent: Span[u8]; }}
func Observe(change buffer: MutableSpan[u8]): Envelope {{ return Envelope {{ Saved: buffer.AsSpan(), Count: 1 }}; }}
func Apply(func change action(): usize): usize {{ return action(); }}
view struct Input {{ Saved: Span[u8]; Count: usize; func Read(change self, change buffer: MutableSpan[u8]): usize fails i32 {{ {body} }} }}
conform Input to Reader {{ type Error = i32; }}
export func Main(): i32 {{ var kept: [u8; 2] = [1, 1]; var target: [u8; 1] = [2]; let saved = kept.AsSpan(); var input = Input {{ Saved: saved, Count: 0 }}; var buffer = target.AsMutableSpan(); ReadUpTo(change input, change buffer) catch {{ _ => 99, }}; if input.Saved.Count() == 2 and input.Count == 1 {{ return 42; }} return 0; }}
"""

        let source =
            if shape.StartsWith("parameter-") then
                let saved = if retain then "buffer.AsSpan()" else "destination.Saved"

                let exit =
                    if shape = "parameter-failure" then
                        "fail 23;"
                    else
                        "return 0;"

                source
                + $"func Replace(change destination: Input, change buffer: MutableSpan[u8]): usize fails i32 {{ destination = Input {{ Saved: {saved}, Count: 1 }}; {exit} }}"
            else
                source

        let source =
            if shape = "receiver-conflict" then
                source.Replace("if input.Saved.Count()", "target = [3]; if input.Saved.Count()")
            else
                source

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if retain then
            match result with
            | Error problem ->
                let destination =
                    if shape.StartsWith("receiver-") || shape.StartsWith("parameter-") then
                        "whole Change storage"
                    else
                        "field storage"

                Assert.Contains($"MIR061 borrowed result cannot escape into {destination}", problem)
            | Ok _ -> failwith "Reader retained its call-only destination"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan reborrow last use controls parent Change``(conflict: bool) =
        let body =
            if conflict then
                "Touch(change buffer); let count = child.Count();"
            else
                "let count = child.Count(); Touch(change buffer);"

        let source =
            $"module Main; func Touch(change buffer: MutableSpan[u8]) {{ var again = buffer.Mut(); again.Count(); }} export func Main(): i32 {{ var bytes: [u8; 1] = [1]; var buffer = bytes.AsMutableSpan(); var child = buffer.Mut(); {body} if count == 1 {{ return 42; }} return 0; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if conflict then
            match result with
            | Error problem -> Assert.StartsWith("MIR061", problem)
            | Ok _ -> failwith "parent Change overlapped a live exclusive reborrow"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData("ownership"); InlineData("api"); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``nested Take explanations distinguish construction cleanup from inner transfer``(subject: string) =
        let source =
            "module Main; // 😀 UTF-16 witnesses\n @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Consume(take value: Resource): i32 { let result = value.Value; value.Close(); return result; } func Invoke(must_drop func take action(): i32): i32 { return action(); } export func Main(): i32 { use owner = Resource { Value: 42 }; return Invoke(|| Invoke(|| Consume(take owner))); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let report = Service.semanticExplanation subject manifest |> Helpers.get
        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let facts =
            report.Explanations
            |> List.filter (fun value -> value.Name = "closure capture owner")

        Assert.Equal(2, facts.Length)
        Assert.Equal(2, facts |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        for fact in facts do
            let properties = fact.Truth.Head.Properties
            Assert.Contains(("mode", "Take"), properties)
            Assert.Contains(("normalized-mode", "Take"), properties)
            Assert.Contains(("source", "inferred"), properties)
            Assert.Contains(("source-retires", "True"), properties)
            let nested = List.contains ("nested", "True") properties
            Assert.Contains(("armed-cleanup-transfers", string nested), properties)

            let closure = fact.Witnesses |> List.find (fun value -> value.Role = "closure")

            Assert.Equal(
                (if nested then
                     "|| Invoke(|| Consume(take owner))"
                 else
                     "|| Consume(take owner)"),
                source.Substring(closure.Range.Start, closure.Range.Length)
            )

            let witness =
                fact.Witnesses |> List.find (fun value -> value.Role = "authority-use")

            let spelling = source.Substring(witness.Range.Start, witness.Range.Length)

            if nested then
                Assert.Equal("|| Consume(take owner)", spelling)
                Assert.Contains("nested", fact.Cause)
            else
                Assert.Equal("take owner", spelling)

        Assert.Single(
            facts
            |> List.filter (fun fact -> List.contains ("nested", "True") fact.Truth.Head.Properties)
        )
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("", "contextual");
      InlineData("take ", "explicit");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Take parameter explanations preserve contextual and explicit authority``
        (modifier: string, origin: string)
        =
        let source =
            $"module Main; // 😀 UTF-16 witnesses\n @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take value: Resource): i32 {{ let result = value.Value; value.Close(); return result; }} func With(take value: Resource, func action(take Resource): i32): i32 {{ return action(take value); }} export func Main(): i32 {{ use owner = Resource {{ Value: 42 }}; return With(take owner, |{modifier}parameter| Consume(take parameter)); }}"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for subject in [ "ownership"; "api" ] do
            let report = Service.semanticExplanation subject manifest |> Helpers.get
            Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

            let fact =
                report.Explanations
                |> List.filter (fun value -> value.Name = "closure parameter parameter")
                |> Assert.Single

            Assert.Contains(("mode", "Take"), fact.Truth.Head.Properties)
            Assert.Contains(("normalized-mode", "Take"), fact.Truth.Head.Properties)
            Assert.Contains(("source", origin), fact.Truth.Head.Properties)

            Assert.DoesNotContain(
                fact.Truth.Head.Properties,
                fun (name, _) -> name = "source-retires" || name = "armed-cleanup-transfers"
            )

            let role = if modifier = "" then "parameter" else "authority-use"
            let witness = fact.Witnesses |> List.find (fun value -> value.Role = role)
            Assert.Equal(modifier + "parameter", source.Substring(witness.Range.Start, witness.Range.Length))

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``closure explanations preserve source authority choices and witnesses``() =
        let source =
            "module Main; struct Cell { Value: i32; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Set(change value: i32): i32 { value = 42; return value; } func Consume(take value: Resource): i32 { let result = value.Value; value.Close(); return result; } func Invoke(must_drop func take action(): i32): i32 { return action(); } func Apply(func change action(): i32): i32 { return action(); } func With(func action(change i32): i32): i32 { var value = 0; return action(change value); } export func Main(): i32 { var cell = Cell { Value: 0 }; let read: func(): i32 = || cell.Value; read(); var mutate: func change(): i32 = || Set(change cell.Value); mutate(); var nested: func change(): i32 = || cell.Value + Apply(|| Set(change cell.Value)); nested(); use owner = Resource { Value: 42 }; var value = 21; let snapshot: func(): i32 = [copy value] || value; value = 99; snapshot(); With(|parameter| Set(change parameter)); return Invoke(|| Consume(take owner)); }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let facts =
            report.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Equal(facts.Length, facts |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        let find properties =
            facts
            |> List.find (fun value ->
                properties
                |> List.forall (fun property -> List.contains property value.Truth.Head.Properties))

        find [ "name", "cell"; "mode", "Look"; "source", "inferred" ] |> ignore
        let changed = find [ "name", "cell"; "mode", "Change"; "nested", "False" ]

        let witness =
            changed.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Contains("cell.Value", source.Substring(witness.Range.Start, witness.Range.Length))
        let nested = find [ "name", "cell"; "mode", "Change"; "nested", "True" ]
        Assert.Contains("nested", nested.Cause)

        let nestedWitness =
            nested.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Equal(
            "|| Set(change cell.Value)",
            source.Substring(nestedWitness.Range.Start, nestedWitness.Range.Length)
        )

        for repair in report.Repairs do
            for fix in repair.Fixes do
                Assert.DoesNotContain(
                    facts,
                    fun fact ->
                        let closure = fact.Witnesses |> List.find (fun value -> value.Role = "closure")

                        fix.Range.Start < closure.Range.Start + closure.Range.Length
                        && closure.Range.Start < fix.Range.Start + fix.Range.Length
                )

        let taken =
            find
                [ "name", "owner"
                  "mode", "Take"
                  "source-retires", "True"
                  "armed-cleanup-transfers", "True" ]

        let witness =
            taken.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Contains("take owner", source.Substring(witness.Range.Start, witness.Range.Length))

        find
            [ "name", "value"
              "mode", "Copy"
              "normalized-mode", "Take"
              "source", "explicit"
              "source-retires", "False" ]
        |> ignore

        find
            [ "name", "parameter"
              "role", "parameter"
              "mode", "Change"
              "source", "contextual" ]
        |> ignore

        for value in facts do
            Assert.Contains(value.Cause, Service.renderSemanticExplanation false report)
            Assert.Contains(value.SubjectIdentity, Service.renderSemanticExplanation true report)

    [<Theory;
      InlineData("", "Look");
      InlineData("change ", "Change");
      InlineData("take ", "Take");
      Trait("Category", "SemanticCore");
      Trait("Category", "Callable")>]
    member _.``closure explanations preserve pinned source annotations``(modifier: string, mode: string) =
        let source =
            $"module Main; // 😀 source offsets are UTF-16\n export func Main(): i32 {{ var value = 42; let action: func take(): i32 = [{modifier}value] || value; return action(); }}"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.Empty(report.Diagnostics)

        let fact =
            report.Explanations
            |> List.find (fun value -> value.Name = "closure capture value")

        Assert.Contains(("mode", mode), fact.Truth.Head.Properties)
        Assert.Contains(("source", "explicit"), fact.Truth.Head.Properties)

        let witness =
            fact.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Equal(modifier + "value", source.Substring(witness.Range.Start, witness.Range.Length))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``initializer explanations distinguish source and normalized parameter authority``() =
        let source =
            "module Main; func Run(in storage: Allocator): i32 fails AllocError { let values = try OwnedArray[i32].Create(0, |index| 42); return 42; } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let fact =
            report.Explanations
            |> List.find (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Contains(("mode", "Look"), fact.Truth.Head.Properties)
        Assert.Contains(("normalized-mode", "Take"), fact.Truth.Head.Properties)
        Assert.Contains(("source", "contextual"), fact.Truth.Head.Properties)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``closure explanation facts share the bounded traversal policy``() =
        let declarations =
            [ 0..79 ]
            |> List.map (fun index -> $"let action{index}: func(): i32 = || value;")
            |> String.concat " "

        let root =
            Helpers.tempSourcePackage
                $"module Main; export func Main(): i32 {{ let value = 0; {declarations} return action0(); }}"

        let manifest = Path.Combine(root, "buk.toml")

        let limits =
            { QueryLimits.defaults with
                MaxEvaluations = 50 }

        match
            Service.semanticExplanationRequest "ownership" manifest System.Threading.CancellationToken.None limits
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("explanation-work", capacity.Limit)
            Assert.Equal(51L, capacity.Observed)
        | other -> failwithf "expected bounded closure facts, got %A" other

        let report = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.Empty(report.Diagnostics)

        let facts =
            report.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Equal(80, facts.Length)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``accepted ownership and failure explanations retain resolved operation witnesses``() =
        let source =
            "module Main; union E { Bad } @must_drop struct R { Value: i32; @cleanup func Close(take self) { return; } } func Maybe(shouldFail: bool): i32 fails E { if shouldFail { fail E.Bad; } return 1; } func Propagate(shouldFail: bool): i32 fails E { return try Maybe(shouldFail); } func Consume(code: i32, take value: R): i32 { value.Close(); return code; } func Recover(take value: R): i32 { value.Close(); return 42; } func Run(shouldFail: bool): i32 { use owner = R { Value: 42 }; return Consume(Maybe(shouldFail), take owner) catch { .Bad => Recover(take owner), }; } export func Main(): i32 { return Run(false) + Run(true); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let ownership = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.True(ownership.Diagnostics.IsEmpty, Service.renderSemanticExplanation false ownership)

        let transfers =
            ownership.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "ownership-operation"))

        Assert.NotEmpty(transfers)
        Assert.Equal(transfers.Length, transfers |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        let transfer =
            transfers
            |> List.find (fun value -> List.contains ("callee", "Consume") value.Truth.Head.Properties)

        Assert.Contains(("armed-cleanup-transfers", "True"), transfer.Truth.Head.Properties)
        Assert.Contains("call entry", transfer.Cause)

        let operation =
            transfer.Witnesses |> List.find (fun witness -> witness.Role = "operation")

        Assert.Contains(
            "Consume(Maybe(shouldFail), take owner)",
            source.Substring(operation.Range.Start, operation.Range.Length)
        )

        Assert.Contains(transfer.Witnesses, fun witness -> witness.Role = "argument")
        let failure = Service.semanticExplanation "failure" manifest |> Helpers.get

        let continuations =
            failure.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "failure-operation"))

        Assert.Contains(
            continuations,
            fun value -> List.contains ("continuation", "captured") value.Truth.Head.Properties
        )

        Assert.Contains(
            continuations,
            fun value ->
                List.contains ("continuation", "propagated") value.Truth.Head.Properties
                && List.contains ("conversion", "identity") value.Truth.Head.Properties
        )

        for report in [ ownership; failure ] do
            Assert.Empty(report.Diagnostics)

            for value in report.Explanations |> List.filter (fun value -> not value.Witnesses.IsEmpty) do
                Assert.Contains(value.Cause, Service.renderSemanticExplanation false report)
                Assert.Contains(value.SubjectIdentity, Service.renderSemanticExplanation true report)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit auxiliary storage explanations do not claim implicit forwarding``() =
        for parameters in [ "auxiliary: Allocator"; "auxiliary: Allocator, in storage: Allocator" ] do
            let source =
                $"module Main; func Needs(in storage: Allocator): i32 {{ return 42; }} func Forward({parameters}): i32 {{ return Needs(in: auxiliary); }} export func Main(): i32 {{ return 42; }}"

            let root = Helpers.tempSourcePackage source

            let report =
                Service.semanticExplanation "storage" (Path.Combine(root, "buk.toml"))
                |> Helpers.get

            Assert.Empty(report.Diagnostics)

            let selected =
                report.Explanations
                |> List.find (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "storage-operation"))

            Assert.Contains(("source", "explicit allocator value"), selected.Truth.Head.Properties)
            Assert.Contains("explicitly supplied allocator", selected.Consequence)
            Assert.DoesNotContain("omitted forwarding", selected.Consequence)
            Assert.DoesNotContain(selected.Witnesses, fun witness -> witness.Role = "destination")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``source explanation requests bound traversal and honor cancellation``() =
        let statements = String.replicate 100 "42; "

        let root =
            Helpers.tempSourcePackage ($"module Main; export func Main(): i32 {{ {statements} return 42; }}")

        let manifest = Path.Combine(root, "buk.toml")

        let limits =
            { QueryLimits.defaults with
                MaxEvaluations = 50 }

        match Service.semanticExplanationRequest "api" manifest System.Threading.CancellationToken.None limits with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("explanation-work", capacity.Limit)
            Assert.Equal(51L, capacity.Observed)
        | other -> failwithf "expected explanation traversal capacity, got %A" other

        use cancelled = new System.Threading.CancellationTokenSource()
        cancelled.Cancel()

        Assert.Equal(
            Error CompilationCancelled,
            Service.semanticExplanationRequest "api" manifest cancelled.Token QueryLimits.defaults
        )

        let recovered = Service.semanticExplanation "api" manifest |> Helpers.get
        Assert.Empty(recovered.Diagnostics)
        Assert.True(recovered.PublicContractHash.IsSome)

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Identity[i32](42); }"
        )

        let repairLimits =
            { QueryLimits.defaults with
                MaxMirWork = 0 }

        match
            Service.semanticExplanationRequest "api" manifest System.Threading.CancellationToken.None repairLimits
        with
        | Error(CompilationCapacity capacity) -> Assert.Equal("mir-work", capacity.Limit)
        | other -> failwithf "expected repair preflight capacity, got %A" other

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "ExplainBorrow")>]
    member _.``borrow explanation honours cancellation and recovers the same explanation``() =
        // EXPLAIN-BORROW-QUERY-001 acceptance 2: the borrow subject runs the build's own
        // SemanticGeneric verification inside the request, so a cancelled request is
        // CompilationCancelled and leaves nothing behind: the next request equals a fresh one.
        let root =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; }"

        let manifest = Path.Combine(root, "buk.toml")

        let render report =
            Service.renderSemanticExplanation true report

        let fresh = Service.semanticExplanation "borrow" manifest |> Helpers.get |> render
        Assert.Contains("SEM202", fresh)

        use cancelled = new System.Threading.CancellationTokenSource()
        cancelled.Cancel()

        Assert.Equal(
            Error CompilationCancelled,
            Service.semanticExplanationRequest "borrow" manifest cancelled.Token QueryLimits.defaults
        )

        Assert.Equal(fresh, Service.semanticExplanation "borrow" manifest |> Helpers.get |> render)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``failure explanations preserve selected From and nested catch continuations``() =
        let source =
            "module Std.Kernel; export interface From[S] { func From(take value: S): Self [pure, noalloc]; } union Low { Bad(i32) } union High { Low(Low) } conform High to From[Low] { func From(take value: Low): High { return High.Low(value); } } func LowCall(): i32 fails Low { fail Low.Bad(42); } export func HighCall(): i32 fails High { return try LowCall(); }"

        let root = Helpers.tempNamedSourcePackage "Buk.Std.Kernel" source
        let manifest = Path.Combine(root, "buk.toml")
        File.WriteAllText(manifest, "[package]\nname = \"Buk.Std.Kernel\"\nkind = \"library\"\nroot = \"src\"\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let report = Service.semanticExplanation "failure" manifest |> Helpers.get
        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let converted =
            report.Explanations
            |> List.find (fun value ->
                value.Truth
                |> List.exists (fun fact ->
                    fact.Kind = "failure-operation"
                    && fact.Properties
                       |> List.exists (fun (key, value) ->
                           key = "conversion" && value <> "identity" && value <> "none")))

        Assert.Contains("From", converted.Truth.Head.Properties |> List.find (fst >> (=) "conversion") |> snd)

        let operation =
            converted.Witnesses |> List.find (fun value -> value.Role = "operation")

        Assert.Equal("LowCall()", source.Substring(operation.Range.Start, operation.Range.Length))

        let nestedSource =
            "module Main; union E { Bad } func Maybe(): i32 fails E { fail E.Bad; } func Nested(choose: bool): i32 fails E { return match choose { true => Maybe() catch { .Bad => try Maybe(), }, false => try Maybe(), }; } export func Main(): i32 { return 42; }"

        let nestedRoot = Helpers.tempSourcePackage nestedSource

        let nested =
            Service.semanticExplanation "failure" (Path.Combine(nestedRoot, "buk.toml"))
            |> Helpers.get

        Assert.True(nested.Diagnostics.IsEmpty, Service.renderSemanticExplanation false nested)

        let calls =
            nested.Explanations
            |> List.filter (fun value ->
                value.Witnesses
                |> List.exists (fun witness ->
                    witness.Role = "operation"
                    && nestedSource.Substring(witness.Range.Start, witness.Range.Length) = "Maybe()"))

        Assert.Equal(3, calls.Length)
        Assert.Equal(3, calls |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        Assert.Single(
            calls
            |> List.filter (fun value -> List.contains ("continuation", "captured") value.Truth.Head.Properties)
        )
        |> ignore

        Assert.Equal(
            2,
            calls
            |> List.filter (fun value -> List.contains ("conversion", "identity") value.Truth.Head.Properties)
            |> List.length
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``OwnedArray descriptor is not an eager call but initializer body has operation witnesses``() =
        let source =
            "module Main; func Consume(take value: i32): i32 { return value; } func Initialize(seed: i32, index: usize): i32 { return Consume(take seed); } func Run(in storage: Allocator): i32 fails AllocError { let seed = 42; let items = try OwnedArray[i32].Create(2, |index| Initialize(seed, index)); return 42; } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let ownership = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.Empty(ownership.Diagnostics)

        let transfers =
            ownership.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "ownership-operation"))

        let transfer = Assert.Single(transfers)
        Assert.Contains(("callee", "Consume"), transfer.Truth.Head.Properties)

        let operation =
            transfer.Witnesses |> List.find (fun value -> value.Role = "operation")

        Assert.Equal("Consume(take seed)", source.Substring(operation.Range.Start, operation.Range.Length))
        let storage = Service.semanticExplanation "storage" manifest |> Helpers.get
        Assert.Empty(storage.Diagnostics)

        let destinations =
            storage.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "storage-operation"))

        Assert.Contains(("callee", "storage construction"), (Assert.Single destinations).Truth.Head.Properties)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``erased interface explanation explicitly reports unavailable contract semantics``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Cross(waiter: erased Waiter): i32 { return await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for subject in [ "ownership"; "failure"; "storage"; "borrow"; "execution"; "api" ] do
            let report = Service.semanticExplanation subject manifest |> Helpers.get
            Assert.Equal(None, report.PublicContractHash)
            Assert.Empty(report.Repairs)
            Assert.Empty(report.Explanations)
            Assert.Contains("erased-interface runtime dispatch", report.UnsupportedReason.Value)
            Assert.Contains(report.UnsupportedReason.Value, Service.renderSemanticExplanation false report)
            Assert.Contains(report.UnsupportedReason.Value, Service.renderSemanticExplanation true report)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``storage explanation preserves the contract across explicit and inferred forwarding``() =
        let source =
            "module Main; func Needs(in storage: Allocator): i32 { return 42; } export func Forward(in storage: Allocator): i32 { return Needs(); } export func Main(in storage: Allocator): i32 { return Forward(); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let inferred = Service.semanticExplanation "storage" manifest |> Helpers.get

        let forward =
            inferred.Explanations |> List.find (fun value -> value.Name = "Forward")

        let storage = forward.Truth |> List.find (fun value -> value.Kind = "storage")
        Assert.Contains(("parameter[0]", "StorageDestination"), storage.Properties)
        Assert.Contains("StorageDestination", Service.renderSemanticExplanation false inferred)
        Assert.Contains("StorageDestination", Service.renderSemanticExplanation true inferred)
        File.WriteAllText(inferred.FileIdentity.Value, source.Replace("Needs()", "Needs(in: storage)"))
        let explicit = Service.semanticExplanation "storage" manifest |> Helpers.get
        Assert.Equal(inferred.PublicContractHash, explicit.PublicContractHash)

        let explicitForward =
            explicit.Explanations |> List.find (fun value -> value.Name = "Forward")

        Assert.Equal<SemanticFactV1>(forward.Truth, explicitForward.Truth)

        let destination (report: SemanticExplanationReportV1) =
            report.Explanations
            |> List.find (fun value ->
                value.Truth
                |> List.exists (fun fact ->
                    fact.Kind = "storage-operation"
                    && List.contains ("callee", "Needs") fact.Properties))

        let inferredDestination = destination inferred
        let explicitDestination = destination explicit

        Assert.Equal<(string * string) list>(
            inferredDestination.Truth.Head.Properties,
            explicitDestination.Truth.Head.Properties
        )

        Assert.Contains(("source", "enclosing StorageDestination"), inferredDestination.Truth.Head.Properties)
        Assert.Contains(inferredDestination.Witnesses, fun witness -> witness.Role = "destination")
        Assert.NotEqual<string>(inferredDestination.SubjectIdentity, explicitDestination.SubjectIdentity)
        Assert.Empty(explicit.Diagnostics)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("retained-backing",
                 "func Cross(values: [i32; 1], func waiter(): i32 suspends always): usize { let span = values.AsSpan(); let waited = await waiter(); return span.Count(); }")>]
    [<InlineData("NoSuspend",
                 "@no_suspend struct Guard { Value: i32; } func Cross(guard: Guard, func waiter(): i32 suspends always): i32 { let waited = await waiter(); return guard.Value + waited; }")>]
    member _.``execution explanation retains suspension cause and source witnesses``
        (requirement: string, body: string)
        =
        let source = "module Main; " + body + " export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "execution" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let conflict =
            report.Explanations
            |> List.find (fun value -> value.Name = "invalid suspension crossing")

        Assert.Contains(("requirement", requirement), conflict.Truth.Head.Properties)
        Assert.Contains(conflict.Witnesses, fun value -> value.Role = "live-value")

        let suspension =
            conflict.Witnesses |> List.find (fun value -> value.Role = "suspension")

        Assert.Contains("await", source.Substring(suspension.Range.Start, suspension.Range.Length))
        Assert.Contains(conflict.Cause, Service.renderSemanticExplanation false report)
        Assert.Contains("suspension-conflict", Service.renderSemanticExplanation true report)
        Assert.Empty(report.Repairs)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic suspension explanations retain distinct source locations and dead values do not conflict``() =
        let source =
            "module Main; @no_suspend struct Guard { Value: i32; } func Generic[T](value: T, func waiter(): i32 suspends always): i32 { let first = await waiter(); let second = await waiter(); value; return first + second; } func Cross(guard: Guard, func waiter(): i32 suspends always): i32 { return await Generic(guard, waiter); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "execution" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let conflicts =
            report.Explanations
            |> List.filter (fun value -> value.Name = "invalid suspension crossing")

        Assert.NotEmpty(conflicts)

        let locations =
            conflicts
            |> List.collect _.Witnesses
            |> List.filter (fun value -> value.Role = "suspension")
            |> List.map _.Range

        let covers offset (range: SemanticRangeV1) =
            range.Start <= offset && offset < range.Start + range.Length

        let first = locations |> List.find (covers (source.IndexOf("await waiter()")))
        let second = locations |> List.find (covers (source.LastIndexOf("await waiter()")))
        Assert.NotEqual(first.Start, second.Start)
        Assert.Equal(conflicts.Length, conflicts |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        for conflict in conflicts do
            if
                conflict.Witnesses
                |> List.exists (fun value -> value.Role = "suspension" && (value.Range = first || value.Range = second))
            then
                Assert.Contains(conflict.Witnesses, fun value -> value.Role = "live-value")
            elif not (conflict.Witnesses |> List.exists (fun value -> value.Role = "live-value")) then
                Assert.Contains("source origin of the live value is unavailable", conflict.UnsupportedReason.Value)

        let valid =
            "module Main; @no_suspend struct Guard { Value: i32; } func Cross(guard: Guard, func waiter(): i32 suspends always): i32 { let saved = guard.Value; return saved + await waiter(); } export func Main(): i32 { return 42; }"

        let validRoot = Helpers.tempSourcePackage valid

        let validReport =
            Service.semanticExplanation "execution" (Path.Combine(validRoot, "buk.toml"))
            |> Helpers.get

        Assert.DoesNotContain(validReport.Explanations, fun value -> value.Name = "invalid suspension crossing")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("failure",
                 "module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take value: R): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("ownership",
                 "module Main; @move_only struct Token { Value: i32; } func Consume(take value: Token) { return; } export func Main(): i32 { let token = Token { Value: 42 }; Consume(take token); return token.Value; }")>]
    [<InlineData("storage",
                 "module Main; func Needs(in storage: Allocator): i32 { return 42; } export func Main(): i32 { return Needs(); }")>]
    member _.``rejection explanations retain compiler causes across semantic seams``(subject: string, source: string) =
        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation subject (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.NotEmpty(report.Diagnostics)
        Assert.Empty(report.Repairs)
        Assert.True(report.PublicContractHash.IsNone)

        for diagnostic in report.Diagnostics do
            let explanation =
                report.Explanations
                |> List.find (fun value -> value.Name = diagnostic.Id && value.Cause = diagnostic.Message)

            Assert.NotEmpty(explanation.Witnesses)
            Assert.Contains(diagnostic.Message, Service.renderSemanticExplanation false report)
            Assert.Contains(diagnostic.Id, Service.renderSemanticExplanation true report)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``single file repair rechecks equivalence and rejects stale conflicting or changed intent``() =
        let source =
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Identity[i32](42); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let report = Service.semanticReport "check" manifest |> Helpers.get
        let explanation = Service.semanticExplanation "api" manifest |> Helpers.get
        let fix = report.Fixes |> List.find (_.Id >> (=) "CAN004")
        Assert.Single(explanation.Repairs) |> ignore
        Assert.Equal("CAN004", explanation.Repairs.Head.Fixes.Head.Id)
        let renderedRepair = Service.renderSemanticExplanation false explanation
        Assert.Contains("replacement:", renderedRepair)
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(fix.Replacement), renderedRepair)

        let request =
            { SnapshotIdentity = explanation.SnapshotIdentity
              FileIdentity = explanation.FileIdentity.Value
              SourceFingerprint = report.SourceFingerprint
              ExpectedPublicContractHash = explanation.PublicContractHash.Value
              Fixes = [ fix ] }

        let repaired = Service.applySemanticRepair manifest request |> Helpers.get
        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString repaired.Source)
        Assert.Equal(request.ExpectedPublicContractHash, repaired.PublicContractHash)
        Assert.Equal(source, File.ReadAllText request.FileIdentity)

        for invalid in
            [ { request with
                  SnapshotIdentity = "stale" }
              { request with
                  FileIdentity = request.FileIdentity + ".other" }
              { request with Fixes = [ fix; fix ] }
              { request with
                  Fixes =
                      [ { fix with
                            Replacement = "13"
                            Range =
                                { Start = source.IndexOf("42")
                                  Length = 2 } } ] }
              { request with
                  Fixes =
                      [ { fix with
                            Range = { Start = Int32.MaxValue; Length = 1 } } ] } ] do
            Assert.True(Service.applySemanticRepair manifest invalid |> Result.isError)
            Assert.Equal(source, File.ReadAllText request.FileIdentity)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``document repair commits once and preserves intervening edits``() =
        let source =
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Identity[i32](42); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let document = Service.openSemanticDocument manifest |> Helpers.get

        let version, explanation =
            Service.semanticDocumentExplanation "api" document |> Helpers.get

        let request = Assert.Single(explanation.Repairs)
        let before = document.Read()
        before.Source[0] <- 0uy
        Assert.Equal(source, Encoding.UTF8.GetString(document.Read().Source))

        let invalid =
            { request with
                Fixes = request.Fixes @ request.Fixes }

        Assert.True(Service.applySemanticDocumentRepair document version invalid |> Result.isError)
        Assert.Equal(version, document.Read().Version)

        let repaired =
            Service.applySemanticDocumentRepair document version request |> Helpers.get

        Assert.NotEqual<string>(version, repaired.Version)
        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString repaired.Source)
        let _, after = Service.semanticDocumentExplanation "api" document |> Helpers.get
        Assert.Equal(explanation.PublicContractHash, after.PublicContractHash)
        Assert.Empty(after.Repairs)
        Assert.True(Service.applySemanticDocumentRepair document version request |> Result.isError)

        // Returning to identical bytes must not make the original version current again.
        let restored =
            document.Update(repaired.Version, Encoding.UTF8.GetBytes source) |> Helpers.get

        Assert.NotEqual<string>(version, restored.Version)
        Assert.True(Service.applySemanticDocumentRepair document version request |> Result.isError)
        Assert.True(document.Update(repaired.Version, repaired.Source) |> Result.isError)
        Assert.Equal(source, Encoding.UTF8.GetString(document.Read().Source))

        let currentVersion, current =
            Service.semanticDocumentExplanation "api" document |> Helpers.get

        Service.applySemanticDocumentRepair document currentVersion (Assert.Single current.Repairs)
        |> Helpers.get
        |> ignore

        let contestedVersion = document.Read().Version

        let edits =
            [| Encoding.UTF8.GetBytes(source + " // first")
               Encoding.UTF8.GetBytes(source + " // second") |]

        let results =
            edits
            |> Array.Parallel.map (fun bytes -> document.Update(contestedVersion, bytes))

        Assert.Equal(1, results |> Array.filter Result.isOk |> Array.length)
        Assert.Equal(1, results |> Array.filter Result.isError |> Array.length)

        let winner =
            results
            |> Array.pick (function
                | Ok value -> Some value
                | Error _ -> None)

        Assert.Equal(winner.Version, document.Read().Version)
        Assert.Equal<byte>(winner.Source, document.Read().Source)
        Assert.Equal(source, File.ReadAllText request.FileIdentity)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``public explanations share source free facts and stable private edit hashes``() =
        let source =
            "module Main; export interface Readable { func Read(self): i32; } export struct Cell { Value: i32; func Read(self): i32 { return self.Value; } } conform Cell to Readable; export union E { Bad } export func Fallible(take value: i32): i32 fails E { fail E.Bad; } export func Store(in storage: Allocator): i32 { return 0; } export func Lend(values: Span[i32]): Span[i32] { return values.Prefix(1); } export func Value(): i32 { return 9; } func Private(): i32 { let value = 1; let action: func(): i32 = || value; return action(); } export func Main(): i32 { return 42; }"

            + " @must_drop export struct Resource { Value: i32; @cleanup func Close(take self) { return; } } export struct Rejected[T,F] { Value: T; Error: F; } export func Reject(take value: Resource): i32 fails Rejected[Resource,E] { fail Rejected[Resource,E] { Value: take value, Error: E.Bad }; } export func Dispose(take value: Resource): i32 fails E { value.Close(); fail E.Bad; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let bound =
            Helpers.parse source
            |> Binding.bindPackageModule "test" None None None context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "test" |> Helpers.get

        let projected =
            Projection.projectModule
                package
                ProjectionCohort.current
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                None
            |> Helpers.get

        let signer, trust = ProjectionAuthority.createEphemeral ()
        let bundle = Path.Combine(root, "public.bki")
        let emittedHash = Projection.emit signer bundle projected |> Helpers.get
        Assert.Equal(emittedHash, Projection.inputPublicContract projected)

        let dependency =
            Service.loadSourceFreeDependency trust package ProjectionCohort.current bundle
            |> Helpers.get

        for subject in [ "ownership"; "failure"; "storage"; "borrow"; "execution"; "api" ] do
            let local = Service.semanticExplanation subject manifest |> Helpers.get
            let imported = Service.explainSourceFree subject dependency |> Helpers.get
            Assert.Empty(local.Diagnostics)
            Assert.Equal<SemanticExplanationV1 list>(publicExplanations local, imported.Explanations)
            Assert.All(imported.Explanations, fun value -> Assert.Empty(value.Witnesses))
            Assert.Equal(local.PublicContractHash, imported.PublicContractHash)
            let human = Service.renderSemanticExplanation false local
            let json = Service.renderSemanticExplanation true local

            if subject = "failure" then
                for name, disposition in
                    [ "Reject", "Returned"
                      "Dispose", "Discharged: test/Main/type/Resource/member/Close" ] do
                    let explanation = local.Explanations |> List.find (fun value -> value.Name = name)
                    let facts = explanation.Truth |> List.find (fun value -> value.Kind = "failure")
                    Assert.Contains(("parameter[0]", disposition), facts.Properties)
                    Assert.Contains(disposition, human)
                    Assert.Contains(disposition, json)

            for explanation in local.Explanations do
                Assert.Contains(explanation.SubjectIdentity, human)
                Assert.Contains(explanation.SubjectIdentity, json)

            for privateId in [ "LoanId"; "OriginId"; "RegionId"; "PointId" ] do
                Assert.DoesNotContain(privateId, human)
                Assert.DoesNotContain(privateId, json)

        let before = Service.semanticExplanation "api" manifest |> Helpers.get

        Assert.Contains(
            before.Explanations,
            fun (value: SemanticExplanationV1) -> value.Name.StartsWith("conformance ")
        )

        let cell = before.Explanations |> List.find (_.Name >> (=) "Cell")

        Assert.Contains(
            cell.Truth |> List.collect _.Properties,
            fun (name, value) -> name = "source-form" && value.Contains("Value")
        )

        File.Delete(Path.Combine(root, "src", "main.buk"))
        let timer = System.Diagnostics.Stopwatch.StartNew()

        let measuredDependency =
            Service.loadSourceFreeDependency trust package ProjectionCohort.current bundle
            |> Helpers.get

        let loadMilliseconds = timer.Elapsed.TotalMilliseconds
        let loadedBefore = Service.dependencyLoadedSections measuredDependency
        let queries = QueryExecutor()

        let request executor cancellation =
            Service.explainSourceFreeRequest "api" measuredDependency executor cancellation

        timer.Restart()

        let firstImported =
            request queries System.Threading.CancellationToken.None |> Helpers.get

        let firstMilliseconds = timer.Elapsed.TotalMilliseconds
        let firstStatistics = queries.Statistics()
        let loadedAfter = Service.dependencyLoadedSections measuredDependency
        queries.BeginRequest()
        timer.Restart()

        let repeatedImported =
            request queries System.Threading.CancellationToken.None |> Helpers.get

        let repeatMilliseconds = timer.Elapsed.TotalMilliseconds
        let repeatStatistics = queries.Statistics()
        Assert.Equal(3L, firstStatistics.ExecutedQueries)
        Assert.Equal(firstStatistics.ExecutedQueries, repeatStatistics.ExecutedQueries)
        Assert.Equal(1L, repeatStatistics.CacheHits)
        Assert.Equal(1L, repeatStatistics.RequestEvaluations)
        Assert.Equal(2, repeatStatistics.DependencyEdges)
        let importedBytes = firstStatistics.RequestWork["imported-bytes"]
        Assert.True(importedBytes > 0L)
        Assert.Equal<Map<string, int64>>(firstStatistics.RequestWork, repeatStatistics.RequestWork)

        let exactBytes =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxImportedBytes = int importedBytes }
            )

        request exactBytes System.Threading.CancellationToken.None
        |> Helpers.get
        |> ignore

        Assert.Equal(importedBytes, exactBytes.Statistics().RequestWork["imported-bytes"])

        let byteLimitedDependency =
            Service.loadSourceFreeDependency trust package ProjectionCohort.current bundle
            |> Helpers.get

        let sectionsBeforeLimit = Service.dependencyLoadedSections byteLimitedDependency

        let byteLimited =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxImportedBytes = int importedBytes - 1 }
            )

        match
            Service.explainSourceFreeRequest
                "api"
                byteLimitedDependency
                byteLimited
                System.Threading.CancellationToken.None
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("imported-bytes", capacity.Limit)
            Assert.Equal(importedBytes, capacity.Observed)
        | other -> failwithf "expected imported byte capacity, got %A" other

        Assert.Equal<string list>(sectionsBeforeLimit, Service.dependencyLoadedSections byteLimitedDependency)
        Assert.Equal(1, byteLimited.Statistics().CacheEntries)
        use cancellation = new System.Threading.CancellationTokenSource()
        cancellation.Cancel()
        let cancelledQueries = QueryExecutor()
        Assert.Equal(Error CompilationCancelled, request cancelledQueries cancellation.Token)
        Assert.Equal(0, cancelledQueries.Statistics().CacheEntries)

        let limited =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxEvaluations = 2 }
            )

        match request limited System.Threading.CancellationToken.None with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("evaluations", capacity.Limit)
            Assert.Equal(3L, capacity.Observed)
        | other -> failwithf "expected source-free capacity, got %A" other

        Assert.Contains(limited.Records(), fun (record: QueryRecord) -> record.Disposition = CapacityRun)
        Assert.Equal(1, limited.Statistics().CacheEntries)

        Assert.Contains(
            limited.Records(),
            fun (record: QueryRecord) ->
                record.Key.StartsWith("SemanticExplanation:api:")
                && record.Disposition = CapacityRun
        )

        Assert.Equal<SemanticExplanationV1 list>(publicExplanations before, firstImported.Explanations)
        Assert.Equal<SemanticExplanationV1 list>(firstImported.Explanations, repeatedImported.Explanations)
        Assert.Equal<string list>(loadedAfter, Service.dependencyLoadedSections measuredDependency)

        let measurementDirectory =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, ".buk", "measurements", "core-query-001")

        Directory.CreateDirectory measurementDirectory |> ignore

        let measurements =
            {| sourceDeleted = true
               authenticateAndRehydrateMilliseconds = loadMilliseconds
               firstExplanationMilliseconds = firstMilliseconds
               retainedRepeatExplanationMilliseconds = repeatMilliseconds
               loadedSectionsBeforeExplanation = loadedBefore
               loadedSectionsAfterExplanation = loadedAfter
               explanationCount = firstImported.Explanations.Length
               firstCumulativeExecutions = firstStatistics.ExecutedQueries
               repeatCumulativeExecutions = repeatStatistics.ExecutedQueries
               repeatCumulativeHits = repeatStatistics.CacheHits
               repeatRequestEvaluations = repeatStatistics.RequestEvaluations
               dependencyEdges = repeatStatistics.DependencyEdges
               retainedSuccessfulEntries = repeatStatistics.CacheEntries
               retainedGenerations = "Unavailable: loaded-section names are not backing-generation accounting." |}

        File.WriteAllText(
            Path.Combine(measurementDirectory, "source-free-accounted.json"),
            System.Text.Json.JsonSerializer.Serialize(
                measurements,
                System.Text.Json.JsonSerializerOptions(WriteIndented = true)
            )
        )

        queries.Release()
        Assert.Equal(0, queries.Statistics().CacheEntries)
        Assert.Equal(0, queries.Statistics().DependencyEdges)

        let sourceFree = Service.explainSourceFree "api" dependency |> Helpers.get
        Assert.Equal<SemanticExplanationV1 list>(publicExplanations before, sourceFree.Explanations)
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source.Replace("let value = 1;", "let value = 2;"))
        let after = Service.semanticExplanation "api" manifest |> Helpers.get
        Assert.NotEqual<string>(before.SnapshotIdentity, after.SnapshotIdentity)
        Assert.Equal(before.PublicContractHash, after.PublicContractHash)
        Assert.Equal<SemanticExplanationV1 list>(publicExplanations before, publicExplanations after)

        let changedRoot = Helpers.tempSourcePackage (source.Replace("return 42;", "panic;"))
        let changedManifest = Path.Combine(changedRoot, "buk.toml")
        let changed = Service.semanticExplanation "api" changedManifest |> Helpers.get
        Assert.NotEqual<string option>(before.PublicContractHash, changed.PublicContractHash)

        let panic =
            changed.Explanations
            |> List.find (fun value -> value.Name = "controlled Panic operation")

        Assert.Contains("Panic", panic.Cause)
        Assert.NotEmpty(panic.Witnesses)

        let differences =
            Service.semanticApiDifference manifest changedManifest |> Helpers.get

        let main = differences.Explanations |> List.find (_.Name >> (=) "Main")
        Assert.Contains("Public contract changed", main.Consequence)

        Assert.Contains(
            main.Truth |> List.collect _.Properties,
            fun (name, value) -> name = "controlled-panic" && value = "True"
        )

        let widerRoot =
            Helpers.tempSourcePackage (source.Replace("Value(): i32", "Value(): i64"))

        let wider =
            Service.semanticApiDifference manifest (Path.Combine(widerRoot, "buk.toml"))
            |> Helpers.get

        let value = wider.Explanations |> List.find (_.Name >> (=) "Value")

        let result kind =
            value.Truth
            |> List.find (_.Kind >> (=) kind)
            |> _.Properties
            |> List.find (fst >> (=) "result")
            |> snd

        Assert.Contains("i32", result "previous.signature")
        Assert.Contains("i64", result "signature")

        for json in [ false; true ] do
            let rendered = Service.renderSemanticExplanation json wider
            Assert.Contains(result "previous.signature", rendered)
            Assert.Contains(result "signature", rendered)

        let removedRoot =
            Helpers.tempSourcePackage (source.Replace("export func Value(): i32 { return 9; }", ""))

        let removed =
            Service.semanticApiDifference manifest (Path.Combine(removedRoot, "buk.toml"))
            |> Helpers.get

        let removedValue = removed.Explanations |> List.find (_.Name >> (=) "Value")
        Assert.Contains("removed", removedValue.Consequence)
        Assert.NotEmpty(removedValue.Truth)
        Assert.All(removedValue.Truth, fun fact -> Assert.StartsWith("previous.", fact.Kind))
        Assert.Contains(removedValue.Truth, fun fact -> fact.Kind = "previous.signature")

        for json in [ false; true ] do
            let rendered = Service.renderSemanticExplanation json removed
            Assert.Contains("previous.signature", rendered)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``rejected explanation retains diagnostics without claiming a public contract``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return missing; }"

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.NotEmpty(report.Diagnostics)
        Assert.Equal(report.Diagnostics.Length, report.Explanations.Length)

        for diagnostic in report.Diagnostics do
            Assert.Contains(
                report.Explanations,
                fun (value: SemanticExplanationV1) -> value.Cause = diagnostic.Message && value.Name = diagnostic.Id
            )

        Assert.True(report.PublicContractHash.IsNone)
        Assert.True(report.UnsupportedReason.IsSome)
        let human = Service.renderSemanticExplanation false report
        Assert.Contains(report.FileIdentity.Value, human)
        Assert.Contains("zero-based UTF-16", human)
        Assert.Contains("primary:", human)
