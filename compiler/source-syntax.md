# Source and Syntax

This document owns immutable source storage, lexing, lossless syntax, parsing,
and recovery. Normative grammar is owned by
[language grammar](../language/grammar.md); the syntax guide is explanatory.

A WorkspaceSnapshot owns exact content identities. SourceFileId is valid only
inside that snapshot; TextRange is bound to one source identity. Storage
provides canonical content, decoded text, line maps, overlays, newline policy,
and composed origins. Timestamps never define semantics.

The lexer owns tokens, trivia, lexical errors, and ranges. It does not resolve
names, infer types/contracts, recognize primitives, or lower control flow.

The parser produces a typed lossless tree preserving concrete ranges, comments,
trivia, missing/recovered tokens, structural kinds, and formatting/refactoring
structure. Syntax nodes contain no symbol, type, effect, ownership, allocation,
backing, or execution truth.
Binding infers actual Direct, Selectable, or Suspending behavior for every
body-bearing function. A body-bearing declaration may use `suspends` only to
publish a deliberate Selectable ceiling different from its inferred actual
implementation; redundant `suspends` and every body-bearing `suspends always`
are rejected. Bodyless and callable declarations retain explicit execution
contracts. Execution never enters generic or `requires` syntax.

    ParseFile(relative path, content hash, parser identity)
      -> file-relative SyntaxTree + SyntaxDiagnostic array

A package's member files share one package source space (`PackageSources`).
Members are ordered by ordinal path relative to the manifest, numbered as
SourceFileIds from one, and each occupies its own base offset, so every
token, trivia and syntax range is unique within the package. `ParseFile` runs
once per member and produces a file-relative tree (the member lexed and parsed
at offset zero), keyed by the member's relative path, content hash and the
parser identity (`Parser.identity`, the module version ids of the parser
assemblies), and counted as `files-parsed` when computed; `Parser.rebase` places
a product at its member's base and file id when it is retrieved, so an edit that
shifts or renumbers a member leaves every other member's product reusable and no
consumer sees a file-relative range. The package tree
merges member declarations in member order and lists each member's module
header (file id, extent, module path, attributes, imports), primary member
first. A one-member package is its file exactly: base zero, the file's own id
and text. Binding, HIR, MIR and borrow reporting keep package-space ranges;
diagnostics are localized to member file ids and local ranges when they leave
the compiler, and a related span in another member becomes a located note.
`PackageModules` is the one owner of which member module holds a source
position; binding records each declaration's module from it once, and a
package-level diagnostic with an empty range at offset zero is reported
against the package manifest rather than the member that sorts first.

Recovery is deterministic and bounded. It inserts explicit missing nodes or
skips to grammar synchronization points. Recovered syntax never masquerades as
accepted semantics. Diagnostics describe expectation, primary range, recovery,
and related delimiter/declaration.

Every expression postfix bracket is one lossless `PostfixBracketSyntax`. The
parser balances delimiters and top-level commas but does not classify generic
application versus indexing. Binding classifies suffixes left-to-right from the
resolved base: a generic declaration/constructor/callable yields
`GenericApply`; an indexable runtime value with one value item yields `Index`;
two viable categories diagnose ambiguity; neither diagnoses against the base.
Neutral bracket syntax never survives binding. In a type context, a leading
`[` begins the dedicated native fixed-array production `[T; N]`, while brackets
following a type path remain nominal generic application. Capitalization,
whitespace, lexer modes, speculative rewind, and parser name resolution never
influence the decision. `<` and `>` are ordinary comparison tokens.

Array literals are ordinary prefix primaries and are syntactically distinct
from capture lists by the following `|` required for closures. `[a, b, c]`,
the Copy-repeat `[value; N]`, empty `[]`, nested fixed-array types such as
`[[u8; 4]; 4]`, and malformed semicolon/comma cases receive dedicated lossless
syntax/recovery. `Array[T,N]` has no semantic compatibility route; when parsed
as a nominal generic path it is rejected by binding/type resolution and the
diagnostic points to `[T; N]`.

Incremental reuse is content-identity-bound and cannot depend on allocation
order or machine paths. CLI, formatter, LSP, and docs use the same parse query.

Binding may reference syntax in a short-lived body product. HIR cannot retain
syntax storage. Later stages never recover semantics by token or spelling scan.

Generated declarations and expressions use a versioned typed construction
schema, not parser nodes, internal HIR, or trusted strings. After category,
hygiene, and ownership validation they enter the common semantic input boundary.
Their structured origin DAG composes generator, quotation, splice, expansion,
derive target, and generated-node origins.

Evidence includes token/trivia fixtures, accept/reject/recovery, lossless round
trip, formatter idempotence, malformed fuzzing, range stability, and clean/warm
equivalence. Generic recovery covers `Foo[Bar[Baz[Qux]]]`,
`Result[_,HashMap[String,List[User]]]`, `F[G[_]]`,
`Map[Result[_,E],List[T]]`, `Map[K = String,V = User]`, valid positional-
then-labeled and invalid positional-after-labeled/duplicate/unknown labels, and
HKT holes. Array-type recovery separately covers `[T; N + 1]`,
`[[u8; 4]; Rows]`, `[T; (N > 0)]` as a semantic non-usize reject, missing
semicolon/count/close delimiters, and the rejected legacy `Array[T,N]` spelling.
Expression fixtures classify `values[index]`, `Parse[Config](input)`,
`Factory[T](value)`, `Factory[T].Create(value)`, `items[i][j]`, `foo[bar](value)`,
`foo[bar].Baz`, `foo[bar][baz]`, `Point[T] { X: 1 }`, qualified generic product
paths, native array literals/repeats, and expected-type `.Case { Value: item }`;
ambiguous bases diagnose. Malformed brackets retain missing/skipped nodes and
bounded delimiter recovery with formatter idempotence. Fixtures also cover
`a < b`, `a > b`, missing closes, doubled commas, and no alternate generic or
fixed-array syntax.

Reason strings and module/declaration FFI attributes are lossless structural
syntax. Generated Raw bindings retain header/Clang origins and re-enter this
same parser/formatter. No regex header parser or privileged generated-source
grammar exists.

Interpolated literals preserve literal segments, embedded expressions,
specifier tokens, and ranges losslessly. Parsing supplies structure only;
typed formatter selection and diagnostics remain semantic queries. Generated
Unicode/globalization tables use ordinary typed generated-input origins.
