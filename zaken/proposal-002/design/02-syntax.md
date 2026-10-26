# Zaken engineering design: syntax (SYN)

Lexer, parser, lossless syntax tree, AST views, the formatter, foreign-idiom
recovery, and **the full grammar** of Zaken.

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement. Every budget names what it is derived from.
Normative inputs: [../03-language.md](../03-language.md) (the language),
[../13-agent-tooling.md](../13-agent-tooling.md) AF-L2, AF-L7, AF-T3,
[../12-performance.md](../12-performance.md) T1, T11, E1, and the master
[00-architecture.md](00-architecture.md).

## 1. Purpose and scope

`zaken_syntax` turns file bytes into a lossless, error-tolerant syntax tree
(stage S1), gives every later stage typed views over that tree, computes the
position-free hashes that key stages S2 and S4, and formats source. It also
owns the parser half of the agent contract: every foreign idiom in AF-L7 that
is visible in the token stream gets a dedicated diagnostic, a machine-applicable
fix and recovery past it.

**In scope:**
1. The lexical grammar, token kinds, keywords and contextual words.
2. The newline and statement-termination rule of 03 §3.2, made exact.
3. The complete syntactic grammar in EBNF (§4.4), with every ambiguity and its
   resolution (§4.5).
4. The green tree, the red cursor layer, typed AST views, error nodes.
5. Error recovery, cascade suppression at the syntax level, syntax validation.
6. Foreign-idiom detection and fixes (§4.7).
7. The formatter: canonical form, algorithm, guarantees (§4.8).
8. `semantic_hash` and `header_hash`, the position-free keys of S2 and S4.
9. Incremental reparse for the daemon.
10. A tree builder for code synthesized by `quote` materialization ([08-interp-meta](08-interp-meta.md)).

**Non-goals:**
- Name resolution, types, or any meaning beyond the tree shape. Whether
  `List[int]` is a generic application or an index is decided in `zaken_sema`
  (§4.5 A1).
- Naming-convention checks (PascalCase/camelCase). They need references to
  produce the rename fix and belong to `zaken_sema::index` (code block
  ZK0200–ZK0299).
- The unresolved-name idioms of AF-L7 (`null`, `nil`, `.Count()`, `.Length`).
  They are name-resolution diagnostics with fixes, allocated in
  [11-diagnostics-tooling](11-diagnostics-tooling.md) §4.4 (ZK0240, ZK0241).
- Syntax highlighting grammars for third-party editors (TextMate,
  tree-sitter). Editors get semantic tokens from LSP ([11](11-diagnostics-tooling.md)).
- Formatter options of any kind (AF-T3).
- Macros over tokens. There are none (03 §3.13).

## 2. Owner

| Module | Contents |
| --- | --- |
| `zaken_syntax::token` | `TokenKind`, keyword and contextual-word tables, `TokenFlags` |
| `zaken_syntax::lexer` | The lexer, bracket matching, lexical diagnostics ZK0001–ZK0009 |
| `zaken_syntax::kind` | `SyntaxKind` (generated) |
| `zaken_syntax::parser` | Event-based recursive descent plus Pratt expressions; `grammar/*.rs` split by area (items, types, statements, expressions, patterns), each ≤ 1,500 lines |
| `zaken_syntax::tree` | `GreenTree`, `SyntaxTree`, `SyntaxNode`, `SyntaxToken`, the tree builder |
| `zaken_syntax::ast` | Typed AST views (generated from `grammar/zaken.ungram`) |
| `zaken_syntax::recover` | Recovery sets, foreign-idiom detectors (ZK0040–ZK0054) |
| `zaken_syntax::validate` | Post-parse syntax validation (ZK0016–ZK0033) |
| `zaken_syntax::hash` | `semantic_hash`, `header_hash`, `module_header_hash` |
| `zaken_syntax::reparse` | Incremental relex and block reparse |
| `zaken_syntax::fmt` | Doc IR, printer, canonicalization rules |
| `grammar/zaken.ungram` | The AST shape (node kinds and child roles); input to the generator `cargo xtask codegen syntax`, whose output is checked in |

Change control (00 §10): one writer per wave for `parser` and `fmt`; one
reviewer. A change to §4.4 (the grammar) or §4.3 (termination) is a language
change: it needs a matching amendment of 03 first and the owner's approval.

## 3. Interfaces

### 3.1 Functions

```rust
// zaken_syntax (public API; no other entry points)
pub fn lex(text: &[u8]) -> Lexed;                          // pure, never fails
pub fn parse(file: FileId, text: Arc<[u8]>) -> SyntaxTree; // S1 product; never fails, never panics
pub fn reparse(old: &SyntaxTree, edit: &TextEdit, new_text: Arc<[u8]>) -> SyntaxTree;
pub fn semantic_hash(node: SyntaxNode<'_>) -> Fingerprint; // position- and trivia-free
pub fn header_hash(item: ast::Item<'_>) -> Fingerprint;    // item minus its body block(s)
pub fn module_header_hash(trees: &[&SyntaxTree]) -> Fingerprint; // S2 key: order-independent
pub fn item_anchors(tree: &SyntaxTree) -> AnchorTable;     // item path -> node, for span side tables
pub fn format(tree: &SyntaxTree) -> Result<String, NotFormattable>;
pub fn format_synthesized(items: &SynthTree) -> String;    // for .zaken/gen output (M5)
pub mod build { pub struct TreeBuilder { /* start_node, token, finish_node */ } }
```

`Fingerprint` (the BLAKE3 content hash type of `zaken_base`; 03 names it
`Hash256`), `FileId`, `Span`, `TextRange` and `LineIndex` come from
`zaken_base`. `zaken_sema::index` stores the results of `header_hash` and of
`semantic_hash` on bodies as `Decl::header_hash` and `Decl::body_hash`
([03-resolve-interfaces](03-resolve-interfaces.md) §4.1); it does not compute
its own. Diagnostics are
`zaken_diag::Diagnostic` values.

### 3.2 Facts produced and read

| Fact | Produced here | Read by |
| --- | --- | --- |
| Syntax tree per file (S1) | `parse` | `zaken_sema::index`, `check`; tools |
| Syntax diagnostics ZK0001–ZK0054 | `parse` (lexer, parser, validator) | driver (rendered per file) |
| Item header hashes | `header_hash` | S2 key ([01-driver-query-cache](01-driver-query-cache.md) §4.2) |
| Body hashes (S4 "syntax hash") | `semantic_hash` on a function body | S4 key |
| Anchor table (item path → node) | `item_anchors` | diagnostic span side tables (INV-X-6) |

Read: file bytes only. Nothing else (INV-SYN-9).

### 3.3 The position-free hashes

`semantic_hash(n)` is BLAKE3 over a normalized structural walk of the subtree
`n`:
1. Each node contributes `(kind, child_count)`.
2. Each non-trivia token contributes `(kind, text)`; identifiers and literals
   contribute their text, punctuation and keywords their kind only.
3. Trivia (whitespace, newlines, comments, doc comments) contributes nothing.
4. A `;` and a significant newline (§4.3) both contribute one `Terminator`.
5. Forms the formatter rewrites (§4.8 F1–F14) hash as their canonical form:
   trailing commas are dropped, redundant header parentheses are dropped,
   `buf: change T[]` in a parameter hashes as `change buf: T[]` (F2).
6. No byte offset, token index, line or file identity enters the hash.

Consequences: a comment edit, a reindent, a blank line, `zaken fmt` itself, or
a line inserted above a function leaves every body hash unchanged (E1). Any
change to a non-trivia token changes it (INV-SYN-4).

**Anchored spans.** Because a whitespace edit inside a body leaves its hash
unchanged, the body is not re-checked, so any span stored with its products
must survive the edit. Spans stored in products are therefore **token-relative**:

```rust
// zaken_base (plain data, so zaken_diag can hold it without depending on zaken_syntax)
pub struct TokPos { pub tok: u32, pub byte: u32 } // non-trivia token ordinal from the anchor's first token; byte offset inside that token
pub struct AnchoredRange { pub anchor: StableId, pub start: TokPos, pub end: TokPos }
// zaken_syntax
pub fn anchor_range(tree: &SyntaxTree, anchors: &AnchorTable, item: StableId, r: TextRange) -> AnchoredRange;
pub fn resolve(tree: &SyntaxTree, anchors: &AnchorTable, r: AnchoredRange) -> TextRange;
```

Trivia edits change no non-trivia ordinal and no offset inside a token, so a
stored `AnchoredRange` resolves to the right text in the edited file. An edit
that changes any non-trivia token changes the hash, so the product is
recomputed. `zaken_diag` (`DiagSpan::Item`) and the HIR span side tables of
`zaken_sema` use this form.

`header_hash(item)` is `semantic_hash` of the item with every function body
block replaced by one `BodyElided` marker. Doc comments are excluded; they go
to the `.zki` `tooling` section through `ast::Item::docs()`.
`module_header_hash` combines the header hashes of all items of a module
sorted by `(item kind, name)`, so file order and declaration order do not
matter (AF-L3).

## 4. Data structures

### 4.1 Tokens

```rust
#[repr(u8)]
pub enum TokenKind {
    // trivia
    Whitespace, Newline, LineComment, DocComment, ForeignBlockComment,
    // names and literals
    Ident, Underscore, IntLit, FloatLit, StringLit, RawStringLit, RuneLit,
    InterpStart, InterpText, HoleOpen, HoleAlign, HoleSpec, HoleClose, InterpEnd,
    // the 36 reserved keywords of 03 §3.2
    KwImport, KwExport, KwFunc, KwStruct, KwEnum, KwInterface, KwExtend, KwType,
    KwConst, KwLet, KwVar, KwIf, KwElse, KwMatch, KwFor, KwIn, KwBreak, KwContinue,
    KwReturn, KwDefer, KwTry, KwCatch, KwFail, KwFails, KwAttempt, KwChange, KwTake,
    KwUnsafe, KwExtern, KwScope, KwSpawn, KwIs, KwAnd, KwOr, KwNot, KwQuote,
    // punctuation and operators
    LParen, RParen, LBracket, RBracket, LBrace, RBrace, Comma, Colon, Semicolon,
    Dot, DotDot, DotDotEq, QuestionDot, QuestionQuestion, Question, Bang, At,
    DollarParen, FatArrow,
    Plus, Minus, Star, Slash, Percent, PlusPercent, PlusPipe, Shl, Shr,
    Amp, Caret, Pipe, EqEq, BangEq, Lt, Le, Gt, Ge,
    Eq, PlusEq, MinusEq, StarEq, SlashEq, PercentEq, ShlEq, ShrEq, AmpEq, CaretEq, PipeEq,
    // foreign tokens: lexed only so the parser can name the idiom (§4.7)
    AmpAmp, PipePipe, ThinArrow, ColonColon, ColonEq, Hash, PlusPlus, Lifetime,
    // other
    Error, Eof,
}

bitflags! { pub struct TokenFlags: u8 {
    const NL_BEFORE   = 1 << 0; // a Newline token precedes it in the trivia run
    const SPACE_BEFORE = 1 << 1; // any trivia precedes it (formatter, idiom detection)
    const TERMINATED  = 1 << 2; // set by the parser: a significant newline precedes it (§4.3)
}}
```

**Contextual words** are `Ident` tokens that the parser recognizes by text in
one position each: `view`, `from`, `like`, `requires`, `result` (only in
`requires result:`), `any`, `test`, `as`, `static`, `captures`, `with` (only in
`take e with { … }`) and `local` (only before a function type, A27, D-253).
That is 12 contextual words. **Predeclared names** (`true false none self Self void
int Never` and the scalar names) are plain identifiers; the parser
special-cases only `true`, `false`, `none` and `self` in patterns and
parameters.

**Keyword accounting (D-256, X-4).** 36 reserved keywords; **52 meaningful
spellings** = 36 reserved + 12 contextual words + 4 predeclared names that the
parser special-cases (`true`, `false`, `none`, `self`). Attribute names
(§4.4) and the other predeclared names are ordinary identifiers and are not
counted. The repository check recounts the three lists from this section.

### 4.2 Lexical grammar

```ebnf
(* Source: UTF-8 bytes. A leading BOM is trivia. Invalid UTF-8 -> Error token + ZK0002. *)
Ident         = IdentStart { IdentStart | Digit } .          (* ASCII only; "_" alone is Underscore *)
IdentStart    = "A" … "Z" | "a" … "z" | "_" .
Digit         = "0" … "9" .
IntLit        = DecInt | "0x" HexDigit { [ "_" ] HexDigit }
              | "0o" OctDigit { [ "_" ] OctDigit } | "0b" BinDigit { [ "_" ] BinDigit } .
DecInt        = Digit { [ "_" ] Digit } .                    (* "0" or no leading zero: else ZK0006 *)
FloatLit      = DecInt "." DecInt [ Exponent ] | DecInt Exponent .
Exponent      = ( "e" | "E" ) [ "+" | "-" ] DecInt .
RuneLit       = "'" ( RuneChar | Escape ) "'" .               (* exactly one scalar value *)
StringLit     = '"' { StrChar | Escape } '"' .                (* no raw line break: ZK0003 *)
RawStringLit  = '"""' RawBody '"""' .                         (* no escapes; see rule L5 *)
Escape        = "\" ( "n" | "r" | "t" | "0" | "\" | "'" | '"' | "u{" HexDigit { HexDigit } "}" ) .
InterpString  = '$"' { InterpText | Hole } '"' .              (* "{{" and "}}" are literal braces *)
Hole          = "{" Expr [ "," [ "-" ] DecInt ] [ ":" SpecChar { SpecChar } ] "}" .
LineComment   = "//" { AnyCharExceptNewline } .               (* "///" starts a DocComment *)
Newline       = "\n" | "\r\n" .
Whitespace    = ( " " | "\t" ) { " " | "\t" } .
```

Lexical rules:
- **L1. Literal methods.** After a `DecInt`, a `.` belongs to a `FloatLit` only
  if the next byte is a digit. `2.Seconds()` lexes as `IntLit Dot Ident LParen
  RParen`; `1..=9` lexes as `IntLit DotDotEq IntLit`.
- **L2. Maximal munch** over the operator set, with these consequences:
  `x!=y` is `x BangEq y`; `a+|b` is `a PlusPipe b`; `a+%b` is `a PlusPercent
  b`. `--` is never one token, so `a--b` stays `a - (-b)`; `++` is the foreign
  `PlusPlus` (Zaken has no unary `+`, so `++` is never valid Zaken).
- **L3. `$`** begins `DollarParen` (`$(`) or `InterpStart` (`$"`); anything else
  is ZK0001. `$"""` is not supported (ZK0009).
- **L4. Interpolation modes.** The lexer keeps a mode stack. In a hole it lexes
  ordinary tokens, tracking `()`, `[]`, `{}` depth; at depth 0 a `,` starts
  `HoleAlign`, a `:` starts `HoleSpec` (raw text up to `}`), and `}` emits
  `HoleClose`. A newline inside an interpolated string is ZK0003.
- **L5. Raw strings.** If `"""` is followed by a newline, the literal is
  multi-line: that newline is not content, the closing `"""` must be preceded on
  its line only by whitespace, that whitespace prefix is removed from every
  content line, and the newline before the closing line is not content. A
  single-line raw string `"""a"b"""` keeps its content verbatim.
- **L6. Foreign tokens.** `&&`, `||`, `->`, `::`, `:=`, `#`, `++`, `'ident`
  (not followed by `'`) and `/* … */` are lexed as their foreign kinds so the
  parser can name the idiom. `/* … */` becomes `ForeignBlockComment` trivia and
  ZK0051.
- **L7. Bracket matching.** The lexer computes `bracket_match: Vec<u32>` for
  every `(`, `[`, `{`, `HoleOpen` and its closer, with a stack. Unmatched
  openers point at EOF; unmatched closers are flagged (ZK0011, ZK0012). The
  parser uses this table for O(1) lookahead (§4.5).

### 4.3 The newline and termination rule

03 §3.2 states Go's rule. Zaken applies it **in the parser**, not the lexer,
because two parts of it depend on context the lexer does not have (the bracket
kind and match/catch arm lists). The lexer only records `NL_BEFORE`.

**Definitions.**
- `TRIGGER` = { `Ident` (including contextual words and predeclared names),
  `Underscore`, `IntLit`, `FloatLit`, `StringLit`, `RawStringLit`, `RuneLit`,
  `InterpEnd`, `)`, `]`, `}`, postfix `!`, `return`, `break`, `continue` }.
  This is the 03 §3.2 list exactly.
- The **brace context** of a position is the innermost open bracket around it:
  `{` (or file level) is *significant*; `(`, `[` and a hole are *insignificant*.
- An **arm list** is the brace pair directly after `match Header` or after
  `catch`.

**Rule N1 (terminator).** A token `t` that has `NL_BEFORE` is preceded by a
*significant newline* iff (a) its brace context is significant, (b) the
previous non-trivia token is in `TRIGGER`, and (c) N2 does not apply. The
parser sets `TERMINATED` on `t`. A significant newline and `;` are both the
terminator `T` of the grammar.

**Rule N2 (leading dot).** If `t` is `.` or `?.` and the brace context is
*not* an arm list, the newline is not significant: the line continues the
previous one (method chains break before the dot). Directly inside an arm list,
N2 does not apply, so a line starting with `.Case` starts a new arm.

**Rule N3 (insignificant contexts).** Inside `(`, `[` and holes, newlines are
never significant. Multi-line argument lists, parameter lists and list literals
need no trailing commas. A `{` opened inside parentheses restores a
significant context until its `}`.

**Rule N4 (continuation).** A line whose last token is not in `TRIGGER`
continues: binary operators, `,`, `(`, `[`, `{`, `.`, `=`, `=>`, and every
other non-trigger token such as `catch`, `else` or `fails`. 03 lists the
common ones; the rule is the complement of `TRIGGER`.

**Rule N5 (`;`).** `;` is a terminator inside a significant context. At the end
of a line (followed by a newline or `}`) it is the foreign idiom ZK0041 with a
delete fix. Inside `(`, `[` or a hole it is ZK0028.

**Rule N6 (leading binary operator).** When an expression has ended by N1 and
the next statement starts with a binary-only operator (`+ * / % == and or ??
..` and so on, but not `-`, which is also unary), the parser reports ZK0015
with a fix that moves the operator to the end of the previous line.

Worked consequences, all tested in the corpus family `syntax/newline`:

| Source | Parse |
| --- | --- |
| `let x = a`↵`.Trim()` | one statement: `a.Trim()` (N2) |
| `match s {`↵`.A => f(x)`↵`.B => g`↵`}` | two arms (N2 off in arm list) |
| `match s {`↵`.A => x`↵`.Trim()`↵`}` | second line is an arm pattern `.Trim()` with no `=>`: ZK0027, fix wraps the arm body in parentheses |
| `let y = a`↵`-b` | two statements: `let y = a` and `-b` |
| `F(a,`↵`b`↵`)` | one call (N3) |
| `if ok`↵`{` | ZK0040 (Allman), fix joins the lines |
| `}`↵`else {` | ZK0014, fix joins |
| `return`↵`x` | `return` and a separate statement `x` (Go) |
| `@must_finish`↵`export struct W {` | attribute, terminator, item (grammar allows `T` after attributes) |

### 4.4 The grammar

Notation: ISO-style EBNF. `{ X }` repeats, `[ X ]` is optional, terminals are
quoted, `T` is a terminator (§4.3). Two helpers:

```ebnf
Seps          = { T } .
BraceList<X>  = "{" Seps [ X { T Seps X } Seps ] "}" .
```

**Files and items**

```ebnf
File          = Seps [ Item { T Seps Item } Seps ] EOF .
Item          = { Attribute Seps } ItemBody .
Attribute     = "@" Path [ "(" [ ArgList ] ")" ] .
ItemBody      = ImportDecl | ConstDecl | ConstEval | FuncDecl | ExternFunc | ExternVar | StructDecl
              | EnumDecl | InterfaceDecl | ExtendDecl | TypeAlias | TestDecl | DeclSplice .
ImportDecl    = "import" ImportPath [ "as" Ident ] .
ImportPath    = Ident { "." Ident } { "/" Ident } .     (* std/fs, acme.dev/geo, acme/server/http *)
ConstDecl     = [ "export" ] "const" Name [ ":" Type ] "=" Expr .
ConstEval     = "const" PostfixExpr .                   (* must end in a call: const assert(…) *)
FuncDecl      = [ "export" ] [ "static" ] [ "unsafe" ] "func" Name [ GenericParams ] ParamList
                [ ":" ResultType ] [ FailsClause ] [ DepClause ] [ RequiresClause ] [ Block ] .
ParamList     = "(" [ Param { "," Param } [ "," ] ] ")" .
Param         = SelfParam | AllocParam | ValueParam .
SelfParam     = [ Mode ] "self" .
AllocParam    = "in" Ident [ ":" Type ] .               (* at most one, last: ZK0023; typed form D-210, D-292 *)
ValueParam    = [ Mode ] Name ":" Type .
Mode          = "change" | "take" .
ResultType    = Type<nofails> .
FailsClause   = "fails" ErrorSet .
ErrorSet      = Type<nofails> { "|" Type<nofails> } .
DepClause     = "from" "(" [ Ident { "," Ident } ] ")" | "like" "(" "self" ")" .
RequiresClause= "requires" Requirement { "," Requirement } .
Requirement   = "result" ":" Bounds | Expr .
ExternFunc    = [ "export" ] "extern" StringLit "func" Name ParamList [ ":" ResultType ]
                [ "captures" Ident ] [ Block ] .         (* with a body: defined in Zaken, C ABI (D-82, D-83) *)
ExternVar     = [ "export" ] "extern" StringLit "var" Name ":" Type .   (* access is U5 (D-80, D-237) *)
StructDecl    = [ "export" ] [ "view" ] "struct" Name [ GenericParams ]
                ( BraceList<Member> | "=" "$(" Expr ")" ) .   (* constructed declaration, D-171 *)
Member        = { Attribute Seps } ( FieldDecl | FuncDecl ) .
FieldDecl     = [ "export" ] Name ":" Type<nofails> .
EnumDecl      = [ "export" ] [ "view" ] "enum" Name [ GenericParams ]
                ( BraceList<EnumMember> | "=" "$(" Expr ")" ) .   (* constructed declaration, D-171 *)
EnumMember    = { Attribute Seps } ( CaseDecl | FuncDecl ) .
CaseDecl      = Name [ "(" PayloadField { "," PayloadField } [ "," ] ")" ] .
PayloadField  = [ Name ":" ] Type .
InterfaceDecl = [ "export" ] "interface" Name [ GenericParams ] [ ":" Bounds ] BraceList<IfaceMember> .
IfaceMember   = { Attribute Seps } ( FuncDecl | AssocType | AssocConst ) .
AssocType     = "type" Name [ ":" Bounds ] [ "=" Type ] .
AssocConst    = "const" Name ":" Type [ "=" Expr ] .
ExtendDecl    = "extend" [ GenericParams ] Type [ ":" Bounds ] BraceList<ExtendMember> .
ExtendMember  = { Attribute Seps } ( FuncDecl | "type" Name "=" Type | "const" Name [ ":" Type ] "=" Expr ) .
TypeAlias     = [ "export" ] "type" Name [ GenericParams ] "=" ErrorSet .
TestDecl      = "test" StringLit Block .
DeclSplice    = "$(" Expr ")" .
GenericParams = "[" GenericParam { "," GenericParam } [ "," ] "]" .
GenericParam  = Name [ ":" Bounds ] [ "=" Type ] | "const" Name ":" Type .   (* defaults trailing only, D-105 (ZK0212) *)
Bounds        = Bound { "+" Bound } .
Bound         = Path { BracketGroup } .                  (* a dimension-only group here is ZK0032 (C5) *)
Name          = Ident | "$(" Expr ")" .                 (* splice form only inside quote: ZK0024 *)
Path          = Ident { "." Ident } .
```

Item-level validation (in `validate`, not the grammar): a `FuncDecl` without a
body is legal only in an interface; `static` only in an interface; `export`
not on `extend`, `test`, imports, locals or interface members (ZK0025);
`ConstEval` only at file level or as a statement. An `ExternFunc` without a
body declares a foreign symbol; with a body it defines a C-ABI function in
Zaken (callbacks, D-83; exports, D-82). There is no variadic `extern`
function: a call to a variadic C function goes through a declared
fixed-arity shim (design/15 §7.4, D-240). A constructed declaration
(`struct N = $(e)`, `enum N = $(e)`) is legal at file level and among quoted
items; its value must be a member list of its kind (ZK0655, D-171).

**Language attributes** are ordinary `Attribute` syntax, never keywords; the
parser checks only their shape, and their meaning is the owning document's:
`@derive`, `@deriver(F, skip: A)`, `@register`, `@must_finish`, `@local`,
`@interior`, `@shareable("reason")`, `@may_dangle`, `@repr(…)`, `@align(n)`,
`@c_layout`, `@link_name("…")`, `@oracle_shim`, `@noalloc` and `@no_panic`
(on `func` declarations and interface members, D-99, D-215), and
`@trusted("reason")` (on `extend T: mem.Allocator`, D-212). A reason string
of `@shareable` or `@trusted` is checked like an `unsafe` reason (ZK0030).

**Types**

```ebnf
Type          = FuncType | PrefixType .
Type<nofails> = FuncType<nofails> | PrefixType .         (* a FuncType here takes no FailsClause *)
FuncType      = [ "local" ] [ "take" | "change" ] "(" [ FnTypeParam { "," FnTypeParam } [ "," ] ] ")"
                "=>" Type<nofails> [ FailsClause ]       (* "local": contextual, D-253 *)
              | "extern" StringLit "(" [ Type { "," Type } [ "," ] ] ")" "=>" Type<nofails> .  (* C function pointer, D-83; no fails *)
FnTypeParam   = [ Mode ] Type .
PrefixType    = "?" ( PrefixType | FuncType )           (* "?" before a function type: the whole function type, D-252 *)
              | "*" PrefixType
              | "view" PrefixType | "change" PrefixType | "static" PrefixType
              | "any" Bound                             (* D-254: a Bound, never a dimensioned type *)
              | PostfixType .
PostfixType   = PrimaryType { Dim } .                   (* D-92, D-103, D-250: dimensions bind tightest *)
PrimaryType   = Path { BracketGroup } | "(" Type ")" | TupleType | "$(" Expr ")" .
Dim           = "[" [ DimArg ] "]" .                    (* after ")" or a splice: every group is a dimension *)
BracketGroup  = "[" [ GenericArg { "," GenericArg } [ "," ] | DimArg ] "]" .  (* RES splits: §4.4.1 rule C3 *)
DimArg        = Expr | "*" [ ":" Expr ] | "_" .         (* N | * | *:sentinel | _ (literal heads only, ZK0032) *)
TupleType     = "(" Type "," Type { "," Type } [ "," ] ")" .
GenericArg    = Type | Expr .                           (* §4.5 A2 *)
```

Examples covered: `T[]`, `T[N]`, `u8[16][16]`, `?view T`, `?change T`,
`view T`, `change T`, `change T[]`, `static str`, `static T[]`, `*u8`,
`T[*]`, `change T[*]`, `T[*:0]`, `?T[*:0]`, `change T[*:0]`,
`?change T[*:0]` (D-241), `any Writer`, `view any I`, `change any I`,
`(any Widget)[]`, `(view any Display)[n]`, `(A, B) => R`, `(T) => R fails E`,
`take (A) => R`, `change (A) => R`, `take (Event) => void`,
`local take (Event) => void`, `extern "C" (c_int) => c_int`,
`?extern "C" (A) => R`, `I.Item`, `Task[Page, net.HttpError]`,
`simd.Vec[f32, Lanes]`, `List[u8[]]`, `$(StorageFor(T))`,
`((int) => int fails ParseError)` in result position.

#### 4.4.1 Postfix dimensions: binding and composition (D-92, D-103, D-250)

A **dimension** is a bracket group after a type: `[N]` (fixed array), `[]`
(slice), `[*]` (many-item pointer), `[*:s]` (sentinel-terminated many-item
pointer) and `[_]` (an array whose length the literal supplies). It is a
postfix **type** operator: declarations keep `name: Type` (`buf: u8[4096]`),
and there is no C declarator form (`buf[4096]: u8` is ZK0010).

Rules:
- **C1. Binding.** Dimensions bind tighter than every prefix operator (`?`,
  `*`, `view`, `change`, `static`, `any`). A prefix operator applies to the
  whole dimensioned type to its right. To apply a dimension to a prefixed
  type, parenthesize the prefixed type.
- **C2. Order.** A run of dimensions applies outermost first, in written
  order: `T[d1][d2]` is an array of `d1` elements of type `T[d2]`. This is
  also the indexing order: with `x: u8[4][16]`, `x[i]` (`i < 4`) is a
  `u8[16]`, and `x[i][j]` (`j < 16`) is a `u8`. The layout is row-major and
  contiguous (64 bytes, alignment 1): fixed arrays of fixed arrays, not
  arrays of references as in C#'s jagged arrays.
- **C3. Bracket groups after a name.** `Name[g1][g2]…` is one parse node
  (`PathType` with its groups). Resolution splits it (design/03 §4.2 rule 7):
  for a generic item, `g1` is the argument list (completed with trailing
  defaults, D-105) and every later group is a dimension; for any other name
  (a non-generic item, a predeclared scalar, a type parameter, `Self`) every
  group is a dimension. Parentheses end the node: `(List[int])[4]` is an
  array of four lists. For a generic `G` whose parameters all have defaults,
  `G[]` is `G` with every default and `(G)[]` is a slice of it. Errors in the
  split are RES's ZK0211.
- **C4. Function types.** A dimension after a function type's result belongs to
  the result: `(T) => u8[]` returns a slice. An array of function values is
  `((T) => u8)[4]`.
- **C5. `any`.** `any` takes a bound, which is an interface with its generic
  arguments, so `any Widget[]` has no meaning. The parser reports a
  dimension-only group (`[]`, `[*…]`, `[_]`) inside `any`'s bound as ZK0032
  with the fix `(any Widget)[]`; a numeric group on a non-generic interface is
  ZK0211 at resolution, with the same alternative (D-254).
- **C6. Sentinels.** The sentinel of `[*:s]` is a constant expression of the
  element type; `[*:0]` is the C-string form.

| Written | Parse | Meaning | Canonical form |
| --- | --- | --- | --- |
| `u8[4][16]` | `Array(4, Array(16, u8))` | 4 rows of 16 bytes; `x[i]` is a `u8[16]` | as written |
| `(u8[16])[4]` | same type | same | accepted; `zaken lint` suggests `u8[4][16]` (needs resolution, INV-SYN-9) |
| `List[T][4]` | `Array(4, List[T])` | four lists | as written |
| `List[T[4]]` | `List[Array(4, T)]` | a list of arrays | as written |
| `List[u8[]]` | `List[Slice(u8)]` | a list of slices (a view kind, R1) | as written |
| `T[][]` | `Slice(Slice(T))` | a slice of slices | as written |
| `T[4][]` / `T[][4]` | `Array(4, Slice(T))` / `Slice(Array(4, T))` | four slices / a slice of 4-element arrays | as written |
| `?T[N]` | `Option(Array(N, T))` | an optional array | as written |
| `(?T)[N]` | `Array(N, Option(T))` | an array of optionals | as written |
| `change T[]` | `Change(Slice(T))` | a mutable slice | as written; as a parameter type, F2 |
| `(change T)[K]` | `Array(K, Change(T))` | an array of `K` exclusive views (formerly `?[K]change T` inside an optional: `?(change T)[K]`) | as written; F2 does not apply |
| `static T[]` | `Static(Slice(T))` | a static slice | as written |
| `(T) => u8[]` | `Fn([T], Slice(u8))` | a function returning a slice | as written |
| `((T) => u8)[4]` | `Array(4, Fn([T], u8))` | four function values | as written |
| `*T[N]` | `Ptr(Array(N, T))` | a pointer to an array | as written |
| `(*T)[N]` | `Array(N, Ptr(T))` | an array of pointers | as written |
| `T[*]`, `change T[*]` | `Many(T)`, `Change(Many(T))` | many-item pointers, read and write (D-79) | as written |
| `T[*:0]`, `?T[*:0]` | `Sentinel(T, 0)`, `Option(Sentinel(T, 0))` | a C string, nullable | as written |
| `change T[*:0]`, `?change T[*:0]` | `Change(Sentinel(T, 0))`, `Option(…)` | a writable C string (D-241) | as written |
| `(any Widget)[]` | `Slice(Any(Widget))` | a slice of trait objects | as written |
| `any Widget[]` | — | ZK0032 | fix: `(any Widget)[]` |
| `[]T`, `[N]T`, `[*]T`, `[*:0]T` | — | ZK0050 (removed prefix spellings, D-92) | fix: `T[]`, `T[N]`, `T[*]`, `T[*:0]` |

**Composite literals.** A brace literal after a type is one node
(`CompositeLit`): `Point{x: 0, y: 0}`, `Pair[int]{a: 1, b: 2}`,
`u8[4]{1, 2, 3, 4}`, `u8[4096]{}` (zeroed), `u8[_]{1, 2, 3}` (length 3) and
`u8[2][3]{{1, 2, 3}, {4, 5, 6}}`. Resolution decides from the head: a struct
type takes `name: value` fields, an array type takes elements, and `{}` is
the zero value of either (an empty struct literal or a zeroed array). Inside
an element list, a `{` at the start of an element opens a **nested
elided-type literal** whose type is the element type, never a block, so
`Point[2]{{x: 1, y: 2}, {x: 3, y: 4}}` and the nested byte array above parse
without repeating the element type. A block as an element is parenthesized:
`({ … })`. Indexing `x[i]` and slicing `x[a..b]` are unchanged.

```zaken
// corpus: accept
const Rows = 4
type Grid = u8[Rows][16]                       // 4 rows of 16 bytes (C2)

struct Point { x: int; y: int }

func Compose(src: u8[], change dst: u8[], cb: ?extern "C" (c_int) => c_int) {
    var grid = Grid{}                          // zeroed, 64 bytes on the stack
    grid[3][15] = 1                            // x[i][j], i < 4, j < 16
    let row: u8[16] = grid[0]                  // one row, copied (Copy)
    let lens = int[_]{1, 2, 3}                 // int[3]
    let pts = Point[2]{{x: 1, y: 2}, {x: 3, y: 4}}
    let nested = u8[2][3]{{1, 2, 3}, {4, 5, 6}}
    let slots = Slots{none, 3}                 // an array of optionals through an alias (A26)
    let window = src[1..3]                     // slicing is unchanged
    _ = (row, lens, pts, nested, slots, window, dst.Len(), cb)
}

type Slots = (?int)[2]                         // (C1): parentheses apply the dimension to `?int`
```

```zaken
// corpus: parse
// one alias per row of the composition table (D-250)
type R1 = u8[4][16]
type R2 = (u8[16])[4]
type R3 = List[int][4]
type R4 = List[int[4]]
type R5 = List[u8[]]
type R6 = int[][]
type R7 = int[4][]
type R8 = int[][4]
type R9 = ?int[4]
type R10 = (?int)[4]
type R11 = change int[]
type R12 = (change int)[4]
type R13 = static int[]
type R14 = (int) => u8[]
type R15 = ((int) => u8)[4]
type R16 = *u8[4]
type R17 = (*u8)[4]
type R18 = u8[*]
type R19 = change u8[*]
type R20 = u8[*:0]
type R21 = ?u8[*:0]
type R22 = change u8[*:0]
type R23 = ?change u8[*:0]
type R24 = (any Widget)[]
type R25 = ?extern "C" (c_int) => c_int
type R26 = local take (int) => void
```

```zaken
// corpus: reject ZK0050, ZK0032
interface Widget {}
func Old(buf: []u8, key: [16]u8): int { return 0 }     // fix: buf: u8[], key: u8[16]
func Widgets(ws: any Widget[]) {}                     // fix: ws: (any Widget)[]
```

**Statements**

```ebnf
Block         = "{" Seps [ Stmt { T Seps Stmt } Seps ] "}" .
Stmt          = LetStmt | VarStmt | ConstDecl | ConstEval | DeferStmt | AssignStmt | ExprStmt .
LetStmt       = "let" Pattern [ ":" Type ] "=" Expr .
VarStmt       = "var" Pattern [ ":" Type ] "=" Expr .
DeferStmt     = "defer" Expr .
AssignStmt    = ( Expr | "_" ) AssignOp Expr .           (* "_" only with "=" *)
AssignOp      = "=" | "+=" | "-=" | "*=" | "/=" | "%=" | "<<=" | ">>=" | "&=" | "^=" | "|=" .
ExprStmt      = Expr .
```

`let` and `var` require an initializer. Assignment is a statement (03 §3.14):
an `AssignOp` after an expression in expression position (a lambda body, an
argument) is ZK0018 with a fix that wraps the lambda body in braces.

**Expressions** (precedence from 03 §3.14, extended by the rows marked *new*;
§4.5 A5 explains them)

| Level | Operators | Associativity |
| --- | --- | --- |
| 1 | postfix `.` `?.` `()` `[]` `!` struct body `{…}` | left |
| 2 | prefix `-` `not`, and *new*: `try` `attempt` `take` `change` `spawn` | right (prefix) |
| 3 | `*` `/` `%` | left |
| 4 | `+` `-` `+%` `+\|` | left |
| 5 | `<<` `>>` | left |
| 6 | `&` | left |
| 7 | `^` | left |
| 8 | `\|` | left |
| 9 | `..` `..=` | none |
| 10 | `==` `!=` `<` `<=` `>` `>=`, and *new*: `is` Pattern | none (no chaining: ZK0017) |
| 11 | `and` | left |
| 12 | `or` | left |
| 13 | `??` | left |
| 14 | *new*: postfix `catch` handler | none |

```ebnf
Expr          = CatchExpr .
CatchExpr     = CoalesceExpr [ "catch" CatchHandler ] .
CatchHandler  = BraceList<Arm> | Pattern "=>" Expr .     (* one-arm form: body extends maximally *)
Arm           = Pattern [ "if" Expr ] "=>" Expr .
CoalesceExpr  = OrExpr { "??" OrExpr } .
OrExpr        = AndExpr { "or" AndExpr } .
AndExpr       = CmpExpr { "and" CmpExpr } .
CmpExpr       = RangeExpr [ CmpOp RangeExpr | "is" Pattern ] .
CmpOp         = "==" | "!=" | "<" | "<=" | ">" | ">=" .
RangeExpr     = BitOrExpr [ ( ".." | "..=" ) BitOrExpr ] .
BitOrExpr     = BitXorExpr { "|" BitXorExpr } .
BitXorExpr    = BitAndExpr { "^" BitAndExpr } .
BitAndExpr    = ShiftExpr { "&" ShiftExpr } .
ShiftExpr     = AddExpr { ( "<<" | ">>" ) AddExpr } .
AddExpr       = MulExpr { ( "+" | "-" | "+%" | "+|" ) MulExpr } .
MulExpr       = UnaryExpr { ( "*" | "/" | "%" ) UnaryExpr } .
UnaryExpr     = PrefixOp UnaryExpr | UpdateExpr | PostfixExpr .
PrefixOp      = "-" | "not" | "try" | "attempt" | "take" | "change" | "spawn" .
UpdateExpr    = [ "take" ] PostfixExpr "with" StructBody . (* D-30: take p with {…}; p with {…} for Copy *)
PostfixExpr   = Primary { Postfix } .
Postfix       = "." Name | "?." Name | "(" [ ArgList ] ")" | "[" [ IndexArg { "," IndexArg } [ "," ] ] "]"
              | "!" | CompositeBody .                    (* CompositeBody: §4.5 A6, §4.4.1 *)
ArgList       = Arg { "," Arg } [ "," ] .
Arg           = [ ( Ident | "in" ) ":" ] Expr .          (* named after positional: ZK0022 *)
IndexArg      = [ BitOrExpr ] ( ".." | "..=" ) [ BitOrExpr ] | GenericArg | "*" [ ":" Expr ] | "_" .
                                                         (* "", "*", "*:s", "_": dimensions; on a value, ZK0211 *)
StructBody    = "{" Seps [ FieldInit { ( "," | T ) Seps FieldInit } [ "," ] Seps ] "}" .
CompositeBody = "{" Seps [ Init { ( "," | T ) Seps Init } [ "," ] Seps ] "}" .   (* fields or elements, not both: ZK0033 *)
Init          = FieldInit | ElidedLit | Expr .           (* "Ident :" starts a FieldInit (LL(2), as A16) *)
ElidedLit     = CompositeBody .                          (* "{" at element start: nested literal, element type (A25) *)
FieldInit     = Name ":" Expr .
Primary       = Literal | InterpString | Ident | EnumShorthand | ParenExpr | TupleExpr | Lambda
              | ListLit | Block | IfExpr | MatchExpr | ForExpr | ScopeExpr
              | UnsafeExpr | ConstIfExpr | ConstMatchExpr | QuoteExpr | ExprSplice | JumpExpr .
Literal       = IntLit | FloatLit | StringLit | RawStringLit | RuneLit .
EnumShorthand = "." Name .
ParenExpr     = "(" Expr ")" .
TupleExpr     = "(" Expr "," [ Expr { "," Expr } [ "," ] ] ")" .
Lambda        = [ "take" ] "(" [ LambdaParam { "," LambdaParam } [ "," ] ] ")" "=>" ( Block | Expr ) .
LambdaParam   = [ Mode ] ( Name | "_" ) [ ":" Type ] .   (* "_": an ignored parameter, (_) => 0 *)
ListLit       = "[" [ Expr { "," Expr } [ "," ] ] "]" .  (* "[" at operand position is always a ListLit (A7) *)
IfExpr        = "if" Header Block [ "else" ( IfExpr | Block ) ] .
MatchExpr     = "match" Header BraceList<Arm> .
ForExpr       = "for" [ Pattern { "," Pattern } "in" Header | Header ] Block .
ScopeExpr     = "scope" [ Ident ] Block .
UnsafeExpr    = "unsafe" StringLit Block .
ConstIfExpr   = "const" IfExpr .
ConstMatchExpr= "const" MatchExpr .
QuoteExpr     = "quote" ( "(" Expr ")" | "{" Seps [ Item { T Seps Item } Seps ] "}"
              | "struct" BraceList<Member> | "enum" BraceList<EnumMember>
              | "match" BraceList<Arm> ) .               (* member and arm quotes, D-172 *)
ExprSplice    = "$(" Expr ")" .                          (* only inside quote: ZK0024; "$(e)(args)": A22 *)
JumpExpr      = "return" [ Expr ] | "fail" Expr | "break" | "continue" .
Header        = Expr .                                   (* with the no-struct-body restriction, A6 *)
```

`JumpExpr` operands extend maximally (as Rust's `return`): `x ?? fail .Missing(key: k)`
parses the whole `.Missing(…)` as `fail`'s operand. `return` followed by a
significant newline or `}` has no operand.

**Evaluation order (D-290).** Evaluation is left to right everywhere, in
tree order: a call evaluates its receiver, then its arguments in written
order (named arguments in written order, not parameter order), then calls.
Operands of binary operators, elements of list and composite literals, and
fields of struct literals (in written order) are evaluated left to right. A
`change` argument's loan activates at the call, after every argument is
evaluated (two-phase, D-52), so `list.Push(list.Len())` is accepted.
Assignment evaluates the right-hand side before the place's final projection:
in `a[i()] = f()`, `f()` runs first, then `i()`, then the bounds check and the
store; a place prefix that needs evaluation (`g().items` in
`g().items[i()] = f()`) is evaluated before the right-hand side. `and`, `or` and `??` evaluate their right operand only when needed. The
order is part of the language, not of the backend; MIR lowering emits it
(gate: M2 MIR lowering corpus).

```zaken
// corpus: accept
func Order(change list: List[int], change xs: int[4]) {
    list.Push(list.Len())             // receiver, then the argument, then the loan (D-290)
    xs[Index(1)] = Value(2)           // Value runs before Index (D-290)
}

func Index(n: int): int { return n }
func Value(n: int): int { return n }
```

**Patterns**

```ebnf
Pattern       = PatternAtom { "|" PatternAtom } .
PatternAtom   = "_" | BindingPat | TypedBinding | LiteralPat | RangePat
              | ShorthandPat | PathPat | TuplePat | FieldsPat .
FieldsPat     = "{" [ FieldPat { "," FieldPat } [ "," ] ] "}" .  (* D-64: let {a, b} = take self *)
FieldPat      = Ident [ ":" Pattern ] .
BindingPat    = LowerIdent .                              (* first letter lowercase; not none/true/false *)
TypedBinding  = ( LowerIdent | "_" ) ":" Type .           (* catch arms: e: io.IoError *)
LiteralPat    = [ "-" ] IntLit | RuneLit | StringLit | "true" | "false" | "none" .
RangePat      = LiteralPat ( ".." | "..=" ) LiteralPat .
ShorthandPat  = "." Name [ "(" [ SubPat { "," SubPat } [ "," ] ] ")" ] .
PathPat       = UpperPath [ "(" [ SubPat { "," SubPat } [ "," ] ] ")" ] .  (* Shape.Circle(r), MaxLine *)
SubPat        = [ Ident ":" ] Pattern .
TuplePat      = "(" Pattern "," [ Pattern { "," Pattern } [ "," ] ] ")" .
UpperPath     = Ident { "." Ident } .                     (* a single Ident must start uppercase *)
```

**Qualified case patterns (D-255).** A case pattern may be qualified by its
enum type: `Shape.Circle(r)`, `net.HttpError.Cancelled`. Both forms are a
`PathPat`, and resolution decides the case. In a `catch` arm over an error
set, an unqualified `.Case` that more than one member of the set has is the
ambiguity error ZK0330 with a fix that qualifies it by each candidate
(`alternatives` when there are several; the fix when the arms already handle
all but one). The same rule applies to `.Case` in a `match` over a value of a
set type.

```zaken
// corpus: accept
func Fetch(url: str, in alloc): Page fails io.IoError | net.HttpError {
    return net.Get(url) catch {                                      // every arm fails or returns: no `try`
        net.HttpError.Cancelled => fail net.HttpError.Cancelled   // qualified: two members have Cancelled
        io.IoError.Cancelled => fail io.IoError.Cancelled
        e: net.HttpError => fail e
        e: io.IoError => fail e
    }
}
```

Float literals are not patterns (NaN). `FieldsPat` exists for D-64 (a
`take self` method destructuring `self`); `zaken_sema` restricts where it may
appear. It is not allowed as a `for` binding, where `for {` would read as an
infinite loop (A14 sees no `in` and parses a block).

**What the grammar does not contain**, by design: block comments, labelled
`break`, `while`, `loop`, `switch`, tuple field access `t.0`, a dereference
operator (raw pointers are read and written through `unsafe` Std methods over
intrinsics), struct-literal field shorthand, unary `+`, `++`/`--`, variadic
`extern` functions (shims instead, D-240), `$"""…"""`, Unicode identifiers,
default parameter values (D-40), prefix array spellings `[N]T`/`[]T` (D-92;
ZK0050), C declarators (`buf[4]: u8`), and wrapping or saturating operators
other than `+%` and `+|` (D-Q9: other forms are Std methods, and unchecked
arithmetic is `std/core/unchecked`).

### 4.5 Ambiguities and their resolutions

| # | Ambiguity | Resolution | Why |
| --- | --- | --- | --- |
| A1 | `e[…]` is an index, a slice, generic arguments or a dimension (`args[1]`, `rest[n..]`, `List[int].New()`, `x.Truncate[u8]()`, `Map[String, int]`, `u8[4]{…}`, `u8[]`) | One node, `IndexExpr`, whose arguments are `IndexArg`s. `zaken_sema` decides from what `e` resolves to: a generic type or function means generic arguments (first group, §4.4.1 C3), a type means a dimension, a value means an index. Range arguments are index-only; an empty group, `*`, `*:s` and `_` are dimension-only (ZK0211 on a value). | Go 1.18 made the same choice (`IndexExpr`/`IndexListExpr`). Deciding in the parser would need name resolution. |
| A2 | A `GenericArg` is a type or a value (`u8[N]`, `simd.Vec[f32, Lanes]`, `Dot[4]`) | By first token: `?`, `*`, a function-type `(`, `view`, `change`, `static`, `any`, `take`, `local`, `extern` start a type; a literal, `-`, `not`, `[` (a list literal) start an expression; a path, with its bracket groups, is parsed as one `PathType`/`IndexExpr` node and `zaken_sema` reads it as a type (generic instance or dimensioned type, §4.4.1 C3) or a constant. No type starts with `[` (D-92). | Only paths are genuinely ambiguous, and resolution decides paths |
| A3 | `(` at operand position: lambda, tuple or parenthesized expression; in type position: function type, tuple type, parenthesized type | O(1) lookahead through `bracket_match`: if the token after the matching `)` is `=>` on the same line, it is a lambda (or function type); otherwise a tuple when a top-level `,` occurs inside, otherwise parentheses | No backtracking; the matching table exists already (L7) |
| A4 | `take (x) => e` (owned lambda) vs `take (x)` (move of a parenthesized place) | A3 applied after `take`: `=>` after the matching `)` makes an owned lambda | Same rule as A3 |
| A5 | Where `try`, `attempt`, `take`, `change`, `spawn`, `is` and `catch` bind (03 §3.14 does not list them) | Prefix keywords are level 2 and apply to the following unary expression, which includes its whole postfix chain: `try parts.Map(f).ToList()` covers the chain, `try a + try b` covers each operand. `is` is a level-10 comparison whose right side is a `Pattern`. `catch` is level 14, the loosest, so `let x = Load(p) catch { … }` handles the whole `Load(p)`. `try X catch {…}` would mean `(try X) catch {…}`; partial catch is therefore written `try (Load(p) catch { … })`, as 05 R3 already does. | Matches every example in 03, 05, 07 and 14 |
| A6 | `Name {` is a composite literal or a block (`if x {`, `match s {`, `for x in xs {`) | Go's rule: in a `Header` (after `if`, `else if`, `match`, `for`) the parser does not accept a `CompositeBody` postfix. The restriction is lifted inside `()`, `[]` and nested blocks. Elsewhere a `CompositeBody` is accepted only after a path with optional bracket groups (`Point{…}`, `Pair[int]{…}`, `u8[4]{…}`, `Grid{}`); resolution then decides struct or array (§4.4.1). Recovery: when a header contains `Path {` `Ident :` or `Path [ … ] {` and the matching `}` is followed by `{` on the same line, ZK0016 offers the parenthesized form: `if b == (u8[2]{0, 1}) {` | 03 §3.14 adopts Go's rule |
| A7 | `[` at operand position | Always a `ListLit` (`[1, 2]`). Array literals start with their element type (`u8[4]{…}`), so the old A7 lookahead is gone (D-103). The removed form `[4]u8{…}` is ZK0050 with the fix `u8[4]{…}`. | No Zaken type starts with `[` |
| A8 | `extend[T: Eq] Box[T]: Eq` vs `extend u8[4]: Hash` | After `extend`, `[` always opens generic parameters; the target type follows and may carry dimensions: `extend[T: Hash] T[]: Hash`. ZK0029 (the old parenthesizing fix) is retired, because no type starts with `[`. | — |
| A9 | `.Case` vs leading-dot continuation | N2 (§4.3). At an operand position `.Name` is an `EnumShorthand`; at an operator position after a significant newline it continues the line, except in arm lists, where it starts an arm | 03 §3.2, review finding H-P1-1 |
| A10 | Where `.Case` may appear (03 §3.2 lists `=`, `==`, `!=`, `(`, `,`, `return`, `fail`, `=>`, `??`) | The parser accepts `EnumShorthand` at every operand position. Whether an expected type exists is a type-checking question; `zaken_sema` reports "no expected type" with a fix to `Type.Case`. The listed contexts are where an expected type always exists; named arguments and field initializers (`mode: .Fast`) and list elements also have one. | A syntactic whitelist would reject `Config{mode: .Fast}` for no reason |
| A11 | `\|` as bitwise OR, error-set union (`A \| B` after `fails` and in `type X = A \| B`) and pattern alternatives | By grammatical context: in a `Type` position after `fails` or in a `TypeAlias` it is `ErrorSet`; in a `Pattern` it is alternatives (including `x is .A \| .B`); otherwise it is level-8 bitwise OR | Three non-overlapping contexts |
| A12 | `fails` after a function type in result or field position (`func Make(): (int) => int fails E`) | In `Type<nofails>` a `FuncType` takes no `FailsClause`; the `fails` belongs to the enclosing function. A fallible function type there must be parenthesized; a field followed by `fails` is ZK0019 with the parenthesizing fix | 03 §3.4, §3.14 |
| A13 | Signature clause order | Canonical order `: Result fails E from(…)/like(self) requires …`. Other orders are ZK0020 with a reordering fix. | One canonical form (AF-L2) |
| A14 | `for a in b {` vs `for cond {` | Scan the header at bracket depth 0 (using `bracket_match`) up to the block's `{`: an `in` keyword at depth 0 makes it a `for`-`in`. `in` cannot otherwise occur at depth 0 of an expression. | Bounded, linear scan |
| A15 | `const X = …`, `const X: T = …`, `const assert(…)`, `const if`, `const match` | Three-token lookahead: `const if`/`const match` are expressions; `const Ident (`…`)` is `ConstEval`; `const Ident` followed by `:` or `=` is `ConstDecl` | LL(3) at one keyword |
| A16 | `Name: value` as a named argument vs an expression | `Ident :` (or `in :`) at the start of an argument is a label. No Zaken expression contains `Ident :` at the top level of an argument (there is no type ascription). | LL(2) |
| A17 | Binding vs constant in patterns (`e =>` vs `MaxLine =>`) | A lone identifier starting with a lowercase letter is a binding; one starting with an uppercase letter, or a dotted path, is a `PathPat` resolved by `zaken_sema` to a case or a constant | The naming convention (03 §3.2) is enforced, so case carries meaning |
| A18 | `x!` (unwrap) vs `x != y` | Maximal munch (L2): `!=` is one token. `!` followed by `=` with a space is unwrap then assignment. | — |
| A19 | `2.Seconds()` vs a float | L1 | 03 §3.14 |
| A20 | `scope s {` vs `scope {` | `scope` followed by `Ident` then `{` names the handle | — |
| A21 | `take p with { … }` and `p with { … }` (D-30) vs an identifier `with` | `with` is recognized only directly after a postfix expression (optionally under one prefix `take`), on the same line, followed by `{`. `take p with {…}` is one `UpdateExpr` with the consuming flag, not `take` applied to `p with {…}`. Whether `p` is Copy (no `take` needed) is checked by `zaken_sema`. | `with` is contextual |
| A22 | `$(…)` meaning | At file level or among quoted items: `DeclSplice`. After `struct N =` or `enum N =`: a constructed declaration (D-171, legal outside `quote`). In a type position: a type splice (legal anywhere, for type functions). Inside a member quote (`quote struct {…}`, `quote enum {…}`), a `$(…)` in member position splices a member list. In a pattern inside `quote match`, `.$(c)` is a case hole and `$(n)` a binder hole. `$(e)(args)` parses as a splice then a call; the materializer reads it as an applied hole (an expression, or in statement position one statement per element). In a composite literal's element list, `$(xs)` splices elements. A `test` name may be a constant hole. Every form except the type splice and the constructed declaration is legal only inside `quote` (ZK0024) | 08 §8.5, D-171, D-172 |
| A23 | Lambda body that assigns, `() => x = 1` | ZK0018; fix `() => { x = 1 }` | 03 §3.14 |
| A24 | Dimensions after a type: `List[T][4]` vs `List[T[4]]` vs `Foo[4]` | One node per name (`Name[g1][g2]…`); resolution splits it by §4.4.1 C3: a generic name's first group is its argument list, every later group a dimension; a non-generic name's groups are all dimensions. `(G)[…]` after parentheses is always a dimension. Precedence against prefix operators is C1 (`?T[N]` is an optional array, `(?T)[N]` an array of optionals; `*T[N]` vs `(*T)[N]`; `change T[]` vs `(change T)[K]`). | One parse; resolution supplies the one fact the parser lacks (D-103) |
| A25 | `{` inside a composite literal's element list: a nested literal or a block | A `{` at the start of an element opens an elided-type `CompositeBody` whose type is the element type (`u8[2][3]{{1, 2, 3}, {4, 5, 6}}`, `Point[2]{{x: 1, y: 2}, …}`). A block element is written `({ … })`. Fields and elements are not mixed in one body (ZK0033). | Nested literals never repeat the element type, and a block as an array element is rare |
| A26 | A composite literal of a parenthesized type (`(?int)[2]{…}`) | Not an expression: in operand position `(` starts a parenthesized expression, and `?` is not an expression operator. Name the type with an alias (`type Slots = (?int)[2]`, then `Slots{none, 3}`) or let the expected type supply it to a `ListLit` (`let s: (?int)[2] = [none, 3]`, 03 §3.14). | Keeps A3 unchanged |
| A27 | `local` in a type: contextual word or a path named `local` | `local` directly followed by `take`, `change` or a function-type `(` (A3) in type position is the `local` function-type prefix (D-253); elsewhere it is an identifier. `local` cannot name a type (types are PascalCase, 03 §3.2). | Contextual, no keyword |
| A28 | `extern` in type position vs an item | `extern` followed by a `StringLit` and `(` in a type position is a C function-pointer type; at item start it begins `ExternFunc` (`func`) or `ExternVar` (`var`) | Position decides |
| A29 | `?` before a function type, `?(T) => R` vs `?(T)` | A3 after `?`: `=>` after the matching `)` makes the whole function type optional; otherwise `(T)` is a parenthesized type. In `Type<nofails>`, the optional function type takes no `fails` (A12). | One rule, reused |

### 4.6 The syntax tree

**Green layer** (per file, immutable, flat arrays, no per-node allocation):

```rust
pub struct GreenTree {
    tok_kind:  Vec<TokenKind>,   // u8
    tok_len:   Vec<u32>,         // byte length; offsets are prefix sums (red layer)
    tok_flags: Vec<TokenFlags>,
    node_kind: Vec<SyntaxKind>,  // u16, preorder
    node_first_tok: Vec<u32>,    // token index of the first token (including leading trivia owned by the node)
    node_end_tok:   Vec<u32>,    // one past the last token
    node_end:  Vec<u32>,         // preorder index one past the last descendant
}
pub struct SyntaxTree {
    pub file: FileId,
    text: Arc<[u8]>,
    green: GreenTree,
    tok_start: Vec<u32>,         // red index: absolute offsets, computed once
    bracket_match: Vec<u32>,
    errors: Vec<Diagnostic>,     // ZK0001–ZK0054 found in this file, in source order
}
#[derive(Copy, Clone)] pub struct SyntaxNode<'t> { tree: &'t SyntaxTree, idx: u32 }
#[derive(Copy, Clone)] pub struct SyntaxToken<'t> { tree: &'t SyntaxTree, idx: u32 }
```

Trivia attachment: leading trivia (comments, doc comments, blank lines)
belongs to the first token of the following node; trailing trivia up to and
excluding the next newline belongs to the previous token. Doc comments are
therefore inside the item node they document.

**Node kinds** (`SyntaxKind`, generated; the complete list):
- *Items:* `SourceFile`, `Attribute`, `ImportDecl`, `ImportPath`, `ConstDecl`,
  `ConstEval`, `FuncDecl`, `ParamList`, `SelfParam`, `AllocParam`,
  `ValueParam`, `ResultType`, `FailsClause`, `ErrorSet`, `FromClause`, `ExternVar`, `ConstructedDecl`,
  `LikeClause`, `RequiresClause`, `Requirement`, `ExternFunc`,
  `CapturesClause`, `StructDecl`, `FieldDecl`, `EnumDecl`, `CaseDecl`,
  `PayloadField`, `InterfaceDecl`, `AssocType`, `AssocConst`, `ExtendDecl`,
  `TypeAlias`, `TestDecl`, `DeclSplice`, `GenericParamList`, `TypeParam`,
  `ConstParam`, `BoundList`, `Bound`, `Name`, `SpliceName`, `Path`.
- *Types:* `PathType`, `GenericArgList`, `OptionalType`, `PointerType`,
  `DimType` (with `DimKind` `Fixed`, `Slice`, `Many`, `Sentinel`, `Infer`), `BracketGroup`, `ViewType`, `ChangeType`, `StaticType`, `ExternFuncType`, `LocalMarker`,
  `AnyType`, `FuncType`, `FuncTypeParam`, `TupleType`, `ParenType`,
  `SpliceType`.
- *Statements:* `Block`, `LetStmt`, `VarStmt`, `DeferStmt`, `AssignStmt`,
  `ExprStmt`.
- *Expressions:* `LiteralExpr`, `InterpString`, `Hole`, `NameRef`,
  `EnumShorthand`, `ParenExpr`, `TupleExpr`, `LambdaExpr`, `LambdaParam`,
  `ListLit`, `CompositeLit`, `CompositeBody`, `ElidedLit`, `IfExpr`, `MatchExpr`, `ArmList`, `Arm`, `Guard`,
  `ForExpr`, `ForBinding`, `ScopeExpr`, `UnsafeExpr`, `ConstIfExpr`,
  `ConstMatchExpr`, `QuoteExpr`, `SpliceExpr`, `ReturnExpr`, `FailExpr`,
  `BreakExpr`, `ContinueExpr`, `PrefixExpr`, `UpdateExpr`, `BinaryExpr`,
  `RangeExpr`, `IsExpr`, `CatchExpr`, `CatchArmOne`, `FieldExpr`,
  `OptFieldExpr`, `CallExpr`, `ArgList`, `Arg`, `IndexExpr`, `IndexArg`,
  `UnwrapExpr`, `StructBody`, `FieldInit`, `MemberQuote`, `ArmQuote`.
- *Patterns:* `WildcardPat`, `BindingPat`, `TypedBindingPat`, `LiteralPat`,
  `RangePat`, `ShorthandPat`, `PathPat`, `SubPat`, `TuplePat`, `FieldsPat`,
  `FieldPat`, `AltPat`.
- *Recovery:* `Error` (wraps skipped tokens), `Missing` (zero-width, names the
  expected kind).

**AST views** are generated `Copy` wrappers with typed accessors:

```rust
pub struct FuncDecl<'t>(SyntaxNode<'t>);
impl<'t> FuncDecl<'t> {
    pub fn is_exported(self) -> bool;
    pub fn name(self) -> Option<Name<'t>>;           // None only when Missing
    pub fn generic_params(self) -> Option<GenericParamList<'t>>;
    pub fn params(self) -> Option<ParamList<'t>>;
    pub fn result(self) -> Option<Type<'t>>;
    pub fn fails(self) -> Option<ErrorSet<'t>>;
    pub fn dep_clause(self) -> Option<DepClause<'t>>;
    pub fn requires(self) -> Option<RequiresClause<'t>>;
    pub fn body(self) -> Option<Block<'t>>;
    pub fn docs(self) -> impl Iterator<Item = SyntaxToken<'t>>;
}
pub enum Expr<'t> { Literal(LiteralExpr<'t>), Interp(InterpString<'t>), /* one variant per expression kind */ }
```

Every enum view (`Item`, `Type`, `Stmt`, `Expr`, `Pattern`) has one variant
per node kind and no catch-all (INV-X-4).

### 4.7 Foreign idioms (AF-L7)

Each row is a dedicated code with a machine-applicable fix (proved by the
AF-C3 harness, [11](11-diagnostics-tooling.md) §7.3) and a recovery that
parses the Zaken meaning, so later diagnostics are real ones. `facts.idiom`
names the exact form.

| Code | Idiom (`facts.idiom`) | Detection | Fix | Recovery |
| --- | --- | --- | --- | --- |
| ZK0040 | Allman brace | A `{` with `TERMINATED` whose previous line ends a header (`if`, `for`, `match`, `else`, `func` signature, type declaration head, `catch`, `scope`, `unsafe "…"`, `quote`) | Join the `{` onto the header line | Parse as if joined |
| ZK0041 | `;` at end of statement | N5 | Delete | Treat as terminator |
| ZK0042 | `&&`, `\|\|`, prefix `!x` | Foreign tokens; `!` at operand position | `and`, `or`, `not x` | Parse as the Zaken operator |
| ZK0043 | `<T>` generics: `List<int>`, `func F<T>(`, `F<T>(x)` | `<` after a type path in type position; `<` … `>` with type-start contents followed by `(` or `{` in expression position, checked with bounded lookahead (≤ 16 tokens) | `[T]` | Parse the bracketed list as a `BracketGroup` |
| ZK0044 | `\|x\| e`, `\|\| e`, `move \|x\| e` | `\|` or `\|\|` at operand position | `(x) => e`; `take (x) => e` | Parse as a lambda |
| ZK0045 | `fn`, `fun`, `function`, `def`, `pub`, `let mut`, `mut`, `impl`, `trait`, `class` | `Ident` with that text at item or statement start followed by the idiom's shape | `func`, `export`, `var`, `extend`, `interface`, `struct` | Parse as the Zaken item |
| ZK0046 | `->` | Foreign token: in a signature before the result type; in a lambda or arm | `:`; `=>` | As the Zaken token |
| ZK0047 | Postfix `?` on an expression | `?` at operator position | Remove `?`, insert `try` before the postfix chain | Parse as `try` |
| ZK0048 | `await e`, `e.await` | `Ident` `await` at operand position followed by an operand; `.await` member | Delete | Parse the operand |
| ZK0049 | `while c {`, `loop {`, `switch e {`, `throw e`, `raise e` | Identifier at statement start with that shape | `for c {`, `for {`, `match e {`, `fail e` | As the Zaken form |
| ZK0050 | `::` paths, `&x`, `&mut x`, `&T`, `&str`, `'a` lifetimes; Go/Zig prefix arrays `[]T`, `[N]T`, `[*]T`, `[*:0]T`, `[]change T`, and the literal `[4]u8{…}` (D-92, D-103) | Foreign tokens; prefix `&` at operand or type position; a `[` at type position (or at operand position followed, after its matching `]`, by a type-start token on the same line) through `bracket_match` | `.`; `x`; `change x`; `view T` / `T[]` / `str`; delete lifetime; move the group after the element type: `T[]`, `T[N]`, `T[*]`, `T[*:0]`, `change T[]`, `u8[4]{…}` (nested groups keep their order: `[4][16]u8` → `u8[4][16]`) | As the Zaken form |
| ZK0051 | `#[attr]`, `/* … */` | `Hash` then `[`; `ForeignBlockComment` | `@attr`; one `//` line per comment line | As the Zaken form |
| ZK0052 | Buk forms: an `in` parameter typed by an interface (`in storage: Allocator`), comma-separated match and catch arms, `use x = …` | `,` after an arm body in an arm list; `Ident` `use` at statement start followed by `Ident =`. `in x: T` is legal (D-210): a type parameter or a concrete allocator type is fine, so the interface case is reported after resolution, under this code, as ZK0240 is | `in alloc` (or `in alloc: A` with `[A: mem.Allocator]`); delete the comma; `let x = …` | As the Zaken form |
| ZK0053 | `x := e`, `x++`, `x--` | `ColonEq`; `PlusPlus` or two `-` before a terminator | `var x = e` (the parser cannot tell whether `x` is reassigned, so it always offers `var`); `x += 1`, `x -= 1` | As the Zaken form |
| ZK0054 | `import "fmt"`, `use a::b`, `#include <x>` | String after `import`; `use` path with `::` at file level; `Hash` `include` | `import std/fmt`, `import a/b`; no fix for `#include` (alternatives: `build.CImport`) | Skip the line |

Not parser-level: `null`/`nil` → `none` (ZK0240) and `.Count()`, `.Length`,
`.len()`, `.size()` → `.Len()` (ZK0241) are reported by name resolution, which
knows whether the name exists. They use the same `facts.idiom` field.

### 4.8 The formatter

**Contract (AF-T3):** no options; idempotent; total on every file that
*parses*, meaning its tree contains no `Error` or `Missing` node. Syntax
validation diagnostics (ZK0016–ZK0033) do not stop formatting. A file that
does not parse is left unchanged; `zaken fmt` reports its diagnostics and
exits with the user-error code, and LSP formatting returns no edits.

**Fixed parameters:** 4-space indentation; maximum line width 100 columns
(rustfmt's default and common review-tool width; the C# and Go examples of the
proposal fit it); LF line endings; one final newline; at most one consecutive
blank line; no trailing whitespace.

**Canonicalization rules** (each preserves `semantic_hash`, §3.3):

| # | Rule |
| --- | --- |
| F1 | `;` between statements, fields or cases becomes a newline |
| F2 | A parameter whose type's outermost operator is `change` takes the mode form: `buf: change T[]` becomes `change buf: T[]` (03 §3.4). It does not apply when `change` is inside a dimension (`views: (change T)[K]`) |
| F3 | Redundant parentheses around a whole header are removed (`if (x) {` → `if x {`) |
| F4 | Lists inside `()` and `[]` that fit stay on one line with `, `; otherwise one element per line, no trailing comma |
| F5 | Struct bodies and array literals that fit stay on one line with `, `; otherwise one field per line, no commas |
| F6 | Match and catch arms: one per line, never commas; a single-arm `catch e => x` stays inline |
| F7 | `} else {`, `} else if`, and a `catch` handler start on the line of the preceding token |
| F8 | Imports: one contiguous block at the top, sorted by path, `std/` first |
| F9 | Attributes on items, one per line above the item; attributes on fields inline when the line fits |
| F10 | Empty blocks print as `{}`; one-statement blocks in lambdas and arms print inline when they fit |
| F11 | Method chains that do not fit break before each `.`, indented one level. Inside an arm list they are wrapped in parentheses first, so N2 never applies there |
| F12 | Binary expressions that do not fit break after the operator (N4) |
| F13 | Hex digits uppercase, `0x`/`0o`/`0b` lowercase, exponent `e` lowercase; underscores kept as written |
| F14 | Signature clauses in canonical order (A13); trailing commas dropped everywhere |
| F15 | Types and dimensions print without inner spaces: `u8[4][16]`, `T[*:0]`, `T[]`; a composite literal prints its head and body without a space (`u8[4]{1, 2}`, `Grid{}`). Type parentheses are kept as written (removing one may change the split of C3, which needs resolution); `zaken lint` suggests the canonical spelling where it is redundant |

Comments are never moved across tokens. A trailing `//` comment forces a line
break after its token. Doc comments stay attached to their items. Error-set
member order is preserved (sets are unordered, and sorting would only add
churn).

### 4.9 Syntax diagnostic codes

The block ZK0001–ZK0099 belongs to this subsystem
([11](11-diagnostics-tooling.md) §4.4); 47 codes are active (48 allocated, ZK0029 retired), within the
block budget of 50.

| Codes | Group | Codes and meaning |
| --- | --- | --- |
| ZK0001–ZK0009 | Lexical | 0001 invalid character; 0002 invalid UTF-8; 0003 unterminated string or rune, or a line break inside one; 0004 unterminated raw string; 0005 invalid escape; 0006 malformed number (bad digit, misplaced `_`, leading zero); 0007 malformed rune (empty, several scalars); 0008 non-ASCII identifier; 0009 malformed interpolation (empty or unterminated hole, bad alignment, `$"""`) |
| ZK0010–ZK0015 | Structure | 0010 unexpected token (`facts.expected` lists the expected set); 0011 unclosed delimiter; 0012 unmatched closing delimiter; 0013 two statements on one line without `;` (fix: newline); 0014 `else` or `catch` starting a new line (fix: join); 0015 leading binary operator (fix: move to the previous line) |
| ZK0016–ZK0033 | Validation | 0016 struct literal in a control header (fix: parenthesize); 0017 chained comparison; 0018 assignment in expression position (fix: braces); 0019 unparenthesized fallible function type in result or field position (fix); 0020 signature clause order (fix); 0021 open range outside an index; 0022 named argument before a positional one; 0023 misplaced or duplicate `in` parameter (fix: move last); 0024 splice outside `quote`; 0025 misplaced modifier (`export`, `view`, `static`, attribute) (fix: remove); 0026 statement at file level; 0027 a line in an arm list that continues the previous arm (fix: parenthesize); 0028 `;` inside parentheses or brackets (fix: `,` or delete); 0029 **retired** (D-250: no type starts with `[`, so an `extend` target never needs parentheses); 0030 empty or filler `unsafe`, `@shareable` or `@trusted` reason (no fix); 0031 nesting deeper than 256 levels; 0032 misplaced dimension group: `[]`, `[*…]` or `[_]` inside `any`'s bound (fix: `(any I)[]`), or `[_]` outside a composite literal's head (no fix) (D-250, D-254); 0033 a composite body mixing `name: value` fields and bare elements (no fix) |
| ZK0040–ZK0054 | Foreign idioms | §4.7 |

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-SYN-1 | **Lossless.** The concatenated token texts of every tree equal the input bytes, for every input including invalid UTF-8. | Fuzz round-trip; corpus |
| INV-SYN-2 | **Total and linear.** `lex`, `parse` and `reparse` never panic and run in O(n). Every parser loop consumes a token or exits; a fuel counter (4 × token count) asserts it in debug builds. Nesting deeper than 256 levels is ZK0031, not a stack overflow. | Fuzzing with a timeout; the fuel assertion; pathology fixtures |
| INV-SYN-3 | **Deterministic.** The same bytes give identical tree arrays, diagnostics and hashes. | Double-run test; parallel parse of the corpus compared with serial |
| INV-SYN-4 | **Hash sensitivity.** `semantic_hash` is unchanged by trivia edits and by every F-rule, and changes on any change to a non-trivia token, a terminator, or a node boundary. | Property test: random trivia edits (must not change), random token mutations (must change); E1 corpus |
| INV-SYN-5 | **Incremental equals full.** `reparse(old, edit)` is structurally identical to `parse(new_text)`. | Fuzzed edit sequences; a debug-mode cross-check in the daemon |
| INV-SYN-6 | **Formatter idempotent.** `fmt(fmt(x)) == fmt(x)`. | Corpus and generated programs |
| INV-SYN-7 | **Formatter preserves meaning.** `semantic_hash(parse(fmt(x))) == semantic_hash(parse(x))` for every parseable `x`, and the formatted file parses. | Same |
| INV-SYN-8 | **Grammar conformance.** Every example in 03, every corpus file marked valid, and every program produced by the grammar-based generator parses with zero diagnostics; `zaken.ungram` and §4.4 agree. | Reference-example test; generator test |
| INV-SYN-9 | **No meaning in syntax.** `zaken_syntax` depends only on `zaken_base` and `zaken_diag`, reads only the bytes it is given, and contains no name tables. | Architecture test (crate graph) |
| INV-SYN-10 | **Budgets.** 36 reserved keywords (≤ 40); every user-facing syntax code is in ZK0001–ZK0099; at most 50 allocated at 1.0. | Repository check command (INV-X-9) |
| INV-SYN-11 | **Fix soundness.** Every machine-applicable fix of ZK0001–ZK0054 removes its diagnostic, introduces no new one and is idempotent. | AF-C3 harness on `syntax-fail/` and `foreign/` |
| INV-SYN-12 | **Cascade cap.** At most one parser diagnostic per statement or item; an `Error` node never produces a second diagnostic downstream. | Mutation corpus (AF-C8 ≤ 10%) |
| INV-SYN-13 | **Exhaustive views.** No `_ =>` arm over `SyntaxKind`, `TokenKind` or AST enums outside generated code. | The INV-X-4 lint |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-SYN-1 | Implement the full grammar of §4.4 and the termination rules N1–N6 | INV-SYN-8 green; `syntax/newline` family green |
| REQ-SYN-2 | Implement every row of §4.5 and §4.7 | One corpus case per row, valid and invalid |
| REQ-SYN-3 | Recover from errors so that a file with k independent syntax errors reports k diagnostics and still yields AST views for every unaffected item | Mutation corpus: unaffected items parse identically before and after the mutation |
| REQ-SYN-4 | Lexer throughput ≥ 300 MB/s per core on the benchmark generator's programs | Benchmark harness. Derived: at ≈30 bytes per line this is 10M lines/s, 0.5% of T1's 50K lines/s per core |
| REQ-SYN-5 | Parse throughput, lexer and tree building included, ≥ 2M lines/s per core (≥ 60 MB/s) | Benchmark harness. Derived from T1: S1 may use at most 2.5% of the front-end budget, leaving the rest to S2–S6 |
| REQ-SYN-6 | Tree memory ≤ 6 bytes per source byte; ≤ 32 heap allocations per file, independent of size | Allocation counter in the benchmark harness |
| REQ-SYN-7 | Formatter ≥ 1M lines/s per core; `zaken fmt` on an unchanged file does no work beyond a hash compare | Benchmark; work counter `files_formatted` |
| REQ-SYN-8 | Incremental reparse of a one-keystroke edit in a 10K-line file ≤ 2 ms p95 | Daemon benchmark; it is part of T11's 100 ms |
| REQ-SYN-9 | Error-heavy input costs ≤ 2× clean input per byte | Fuzz corpus timing |
| REQ-SYN-10 | Pathology fixtures parse within budget: a 10,000-statement function, a 4,096-element array literal, 256-deep nesting, a 1M-line file | Benchmark suite (12 §12.6) |
| REQ-SYN-11 | `semantic_hash` of a function body costs ≤ 5% of its parse time | Benchmark |
| REQ-SYN-12 | The tree builder accepts synthesized trees (no source text) and `format_synthesized` prints them canonically | `.zaken/gen` golden files (M5) |

## 7. Algorithms

| Job | Chosen algorithm | Complexity | Rejected alternatives |
| --- | --- | --- | --- |
| Lexing | Hand-written byte loop with a 256-entry class table; ASCII fast path; mode stack for interpolation; bracket stack | O(n) | Generated DFA (logos): opaque recovery for foreign tokens and interpolation modes |
| Termination | Parser-side N1–N6 using `NL_BEFORE` and a brace-context stack | O(1) per token | Lexer-inserted semicolons (Go): the lexer cannot know arm lists or bracket kinds; JavaScript-style ASI: famous hazards |
| Parsing | Recursive descent for items, statements and patterns; Pratt loop for expressions with the §4.4 table; event stream (`Start(kind)`, `Token`, `Finish`, `Error`) with forward-parent markers for left-recursive wrapping | O(n) | LR/LALR generators: poor messages and recovery. Tree-sitter GLR: a C runtime and a second grammar. PEG/packrat: memory per position. |
| Lookahead | `bracket_match` table: O(1) jumps for A3, A4, A6, A7, A14 | O(1) per decision | Speculative parse with rollback: hidden quadratic cases |
| Recovery | Per-construct recovery sets (item starts at line start; statement terminators at the same depth; the matching closer). Missing tokens become `Missing` nodes. After a diagnostic, the parser suppresses further diagnostics until the next terminator at the same depth. | O(n) | Panic-mode to the next `}` only: loses whole functions |
| Tree building | Events to the flat arrays of §4.6 in one pass; trivia attached by the rule of §4.6 | O(n), ≤ 32 allocations | Rowan-style `Arc` green nodes with deduplication: one allocation per node; the flat form is smaller and is what INV-X budgets ask for |
| Hashing | One BLAKE3 stream over the normalized preorder walk (§3.3) | O(subtree) | Hashing raw text: breaks E1; hashing token kinds only: misses terminator changes (`a`↵`-b` vs `a - b`) |
| Incremental reparse | (1) Relex from the start of the edited line until the lexer state and the following bytes resynchronize with the old token stream. (2) Find the smallest enclosing `Block`, `StructBody`, `ArmList` or item whose bracket balance is unchanged. (3) Reparse it with that construct's entry point. (4) Splice the arrays (prefix, new subtree, suffix) and adjust ancestors' token ranges. Fall back to a full parse when any step fails or the file is under 2,000 lines. | O(edit + subtree) plus one O(file) memcpy | Red-green reuse of unchanged nodes (Roslyn): far more code for a file-local gain that full reparse already meets |
| Formatting | Build a Wadler–Lindig document (text, line, group, nest, if-break) from the AST views, then print with width 100 by the standard best-fit algorithm | O(n) for the bounded group depth used | gofmt's width-free printer: keeps the author's line breaks, so two canonical forms exist for one construct (AF-L2) |
| Foreign idioms | Detectors run only when the parser is about to report ZK0010 or meets a foreign token; each detector is a pattern over ≤ 16 tokens | O(1) per error | A separate pre-pass: costs every clean file |

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-SYN-1 | An ambiguity resolved differently from the language's intent, so a program parses with another meaning (for example a newline splitting `a`↵`-b` silently) | wrong code | Reference examples; grammar generator plus formatter round trip; the `syntax/newline` family | Fix the rule, add the case; if the rule itself is wrong, amend 03 first |
| FAIL-SYN-2 | `semantic_hash` misses a meaningful token, so a changed body reuses a stale product | wrong code | INV-SYN-4 property test; the driver's key-completeness test (INV-X-2) | Treated as a soundness defect: three-reviewer tier for the fix |
| FAIL-SYN-3 | `semantic_hash` changes on trivia, so E1 re-checks bodies | performance cliff | E1 work-count gate | Fix the normalization; add the edit to the property test |
| FAIL-SYN-4 | Panic, hang or quadratic time on malformed input | internal error / performance cliff | Fuzzing with timeouts; fuel assertion; REQ-SYN-9 | Regression test in the same change (INV-X-7) |
| FAIL-SYN-5 | A valid program rejected (for example a method chain inside an arm) | false rejection | Corpus; generator | Fix the parser, or amend 03 if the program is not valid by the rules |
| FAIL-SYN-6 | Formatter changes meaning or is not idempotent | wrong code | INV-SYN-6/7 | Block the release of `zaken fmt` until fixed |
| FAIL-SYN-7 | Incremental reparse diverges from a full parse | wrong code (editor) | Debug cross-check; fuzzed edits | Fall back to full parse for that construct; fix |
| FAIL-SYN-8 | Error cascades | false rejection (noise) | AF-C8 mutation corpus | Tighten recovery sets |
| FAIL-SYN-9 | A foreign-idiom fix produces wrong or non-parsing code | false rejection | AF-C3 harness | Demote the fix to `alternatives` until corrected |
| FAIL-SYN-10 | Deep nesting overflows the native stack | internal error | 256-deep fixture | ZK0031 at depth 256 |

## 9. Deliverables

| ID | Deliverable | Acceptance |
| --- | --- | --- |
| DEL-SYN-M0-1 | `TokenKind`, keyword table, `SyntaxKind` generator, `zaken.ungram` skeleton, budget checks for keywords and code block | Repository check reports 36 keywords and the ZK0001–ZK0099 block |
| DEL-SYN-M1-1 | Lexer and parser for the whole grammar except `quote` and splices (16 allows the parser in Phase 1); fuzz harness | INV-SYN-1, -2, -3 green; every 03 example except §8 parses |
| DEL-SYN-M1-2 | Formatter prototype | INV-SYN-6 on the corpus at hand |
| DEL-SYN-M2-1 | Complete grammar including `quote`, `$(…)`, `$"…"` holes; validation codes ZK0016–ZK0033 | INV-SYN-8 green on ≥ 500 corpus files |
| DEL-SYN-M2-2 | Foreign-idiom detectors ZK0040–ZK0054 with fixes | `foreign/` corpus reaches green through `zaken fix` alone (AF-L7) |
| DEL-SYN-M2-3 | `semantic_hash`, `header_hash`, `module_header_hash`, `item_anchors` | INV-SYN-4; E1 invariant gated (with DRV) |
| DEL-SYN-M2-4 | Final formatter, F1–F14 | AF-L2: 100% corpus round trip; INV-SYN-6/7 |
| DEL-SYN-M3-1 | Performance: REQ-SYN-4..7, REQ-SYN-10 | Measured at the T1 gate (Phase 2b) |
| DEL-SYN-M3-2 | 24-hour fuzz run clean for lexer, parser, formatter | No crash, hang or divergence |
| DEL-SYN-M4-1 | Std and flagship 1 formatted; no syntax change without a 03 amendment | `zaken fmt --check` clean on Std |
| DEL-SYN-M4-2 | `TreeBuilder` and `format_synthesized` for generated code (minimal `quote` and basic derive arrive at M4, D-57) | REQ-SYN-12; `.zaken/gen` golden files for `@derive(Eq, Hash, Copy, Debug)` |
| DEL-SYN-M5-1 | Module-splice output formatting at file level (`DeclSplice` results) | Golden files for one registry splice and one `sql.Query`-style splice |
| DEL-SYN-M6-1 | Incremental reparse; LSP helpers (token at offset, selection ranges, folding ranges, semantic token classes) | INV-SYN-5; REQ-SYN-8 within T11 |
| DEL-SYN-M7-1 | Grammar frozen for edition 2027; removed-form diagnostics kept for two editions (AF-D2) | Edition test corpus |

## 10. Tests

- **Corpus families:** `syntax/` (valid programs per grammar area),
  `syntax/newline` (every row of §4.3 and N1–N6), `syntax-fail/` (one file
  per code ZK0001–ZK0033 with the corpus header of [13-testing](13-testing.md) §4.1: `// corpus: fail` then
  `// expect-error: ZK00nn @ line:col`),
  `foreign/` (one program per AF-L7 idiom; expectation: green after `zaken
  fix`), `fmt/` (input and expected output pairs), `reference/` (every code
  block of 03 to 15 marked as Zaken).
- **Arrays (D-250, D-251):** `syntax/arrays` has one accept case per row of
  the §4.4.1 table and per literal form; `foreign/prefix-arrays` has one
  reject-and-fix case per removed spelling, including nested groups, checked
  by the `fix-golden/arrays/` goldens (design/11 §7.3a).
- **Generated:** a grammar-based generator walks §4.4 with depth limits and
  emits random valid programs (parse, format, re-parse, hash compare); a
  mutation generator deletes, duplicates and swaps tokens (no panic, bounded
  diagnostics, INV-SYN-12).
- **Fuzz targets:** `lex`, `parse`, `reparse` with edit scripts, `format`.
- **Lattice axes:** none (syntax is not part of the semantic lattice).
- **Benchmark scenarios:** E1 (whitespace, comment, inserted line: zero
  bodies re-checked, by INV-SYN-4); E10 (file rename: no hash change);
  throughput on the generator's five shapes at 10K/100K/1M lines; the 12
  §12.6 pathology fixtures.

## 11. Review checklist

1. Does the change alter accepted programs? Then 03 is amended first, and the
   change names the amendment.
2. Every new `SyntaxKind` is in `zaken.ungram`, in the AST enum views and in
   `semantic_hash` normalization; no catch-all arm was added.
3. Every new diagnostic has a code in ZK0001–ZK0099, an explain entry, a
   `syntax-fail/` case, and either a proven fix or `alternatives`.
4. Every parser loop consumes a token or exits; recovery sets are explicit.
5. Lookahead uses `bracket_match` or a constant number of tokens; no
   backtracking.
6. Hash normalization: does the change make trivia observable, or a
   meaningful token unobservable?
7. Formatter rules: idempotence and meaning preservation tests added for any
   new rule.
8. No allocation per node or per token; arrays reserved from source length.
9. File ≤ 1,500 lines, function ≤ 200 lines.

## 12. Open items

Items 1–3 are closed by decisions in
[../17-open-questions.md](../17-open-questions.md); item 4 needs no decision.

1. **Closed (D-65, with D-30 and D-64); 03 §3.2, §3.7 and §3.14 now record
   them.** This grammar adds to 03 §3.2/§3.14:
   (a) `with` as a contextual word (`take p with { … }` and `p with { … }`,
   decided in D-30 and required by 00 §4, but absent from 03's keyword and
   contextual lists);
   (b) `static` as a type prefix (`static str`, 04 §4.3), where 03 §3.2 allows
   it only before `func` in an interface;
   (c) `result` as a contextual word in `requires result: Bound` (08 §8.4);
   (d) precedence rows for `try`/`attempt`/`take`/`change`/`spawn` (level 2),
   `is` (level 10) and `catch` (level 14);
   (e) `?.` as a leading-line continuation alongside `.` (N2);
   (f) `.Case` accepted at every operand position, with "no expected type"
   reported by type checking (A10).
   All six are adopted as written here (D-65).
   (g) the struct-fields pattern `{a, b}` of D-64, now in 03 §3.7's pattern
   list;
   (h) the keyword count: 36 everywhere (03 §3.2, 02 §2.4, review-notes).
2. **Closed (D-66).** Empty or filler `unsafe` reasons are the syntax
   validation diagnostic ZK0030 reported by `zaken check`; the formatter
   formats such files and stays total (AF-T3). 04 §4.10 now says so.
3. **Closed (D-67).** The hashes contain no positions at all (§3.3), and
   stored spans use `AnchoredRange` (token-relative), which stays correct
   across trivia edits. 03-resolve-interfaces §4.1 and 04-types-hir §3.1 now
   cite this.
4. **Closed (D-253, NEW-E15-1).** A `local` function type has a spelling:
   the contextual prefix `local` (`local take (Event) => void`, A27). A
   lambda's own type is still computed (D-Q18), but a field, a container
   argument or an exported signature that must hold a `local` function value
   now declares it at the boundary, as the central principle requires; a
   non-`local` function value coerces to the `local` type, never the reverse
   (ZK0132).
