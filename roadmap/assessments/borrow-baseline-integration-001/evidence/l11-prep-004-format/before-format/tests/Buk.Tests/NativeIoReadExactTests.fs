// What this file is:
// Native-domain Std IO short-read tests for ReadExact. `NativeIoReadExactTests` is one xUnit collection in that domain.
// What it does:
// Runs the ReadExact half of the short-read matrix through ShortReadCase, including typed
// ReadExactError outcomes, reader calls, buffer bytes and Panic cleanup after failures.
// Why and how:
// Each test writes its packages into a unique .buk artifact root, so this class runs as its own
// parallel collection beside the other native classes without sharing directories.
// The class-level Slice trait selects product filters without replacing method Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Xunit

[<Trait("Slice", "native")>]
type NativeIoReadExactTests() =

    [<Theory;
      InlineData(true, 5, 5, 2, 0, false, 5, 3, 5, 42);
      InlineData(true, 5, 3, 2, 0, false, 3, 3, 3, 42);
      InlineData(true, 5, 0, 2, 0, false, 0, 1, 0, 42);
      InlineData(true, 0, 5, 2, 0, false, 0, 0, 0, 42);
      InlineData(true, 5, 5, 1, 0, false, 5, 5, 5, 42);
      InlineData(true, 5, 5, 9, 0, false, 5, 1, 5, 42);
      InlineData(true, 5, 5, 2, 2, false, 99, 2, 2, 42);
      InlineData(true, 5, 5, 2, 0, true, 0, 0, 0, 101);
      Trait("Category", "Native");
      Trait("Category", "SemanticCore")>]
    member _.``Std IO fills across short reads and preserves buffer after failure``
        (
            readExact: bool,
            capacity: int,
            limit: int,
            chunk: int,
            failAt: int,
            oversized: bool,
            expectedCount: int,
            expectedCalls: int,
            written: int,
            expectedExit: int
        ) =
        ShortReadCase.run
            readExact
            capacity
            limit
            chunk
            failAt
            oversized
            expectedCount
            expectedCalls
            written
            expectedExit
