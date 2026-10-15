# Buk Source Grammar

This document owns the normative syntactic skeleton. Lexical token details,
precedence, and recovery are compiler-owned refinements that cannot admit a
shape outside these productions. Semantic restrictions belong to topic owners.

Conditional expressions and arm blocks follow
[the conditional-expression owner](control-patterns.md#conditional-expressions-and-value-blocks).
Function and statement control bodies keep explicit statements and returns.
Statement-position match/catch arm blocks contain ordinary statements and no
tail expression; a live arm falls through as Unit. Empty product expressions
`Name {}` are admitted by grammar context. At the outer level of a control
header, empty braces belong to the control body; an expression inside its own
delimiters admits empty products: call arguments, parenthesized and tuple
expressions, array and repeat literal elements, field values, interpolation
holes and an unsafe value body. Identifier capitalization and
name resolution do not decide that parse.

The current scalar-constant implementation admits `[export] const Name [: Type]
= expression;` at module scope and `const Name [: Type] = expression;` in statement
blocks through the same ordinary expression parser. Local constants cannot be
exported. Nominal bodies, including generic owners with uniform scalar values,
admit the same declaration with optional export; attributes and function modifiers
reject. Interface/conformance associated
requirements retain their distinct optional-initializer contract and admit ordinary
scalar initializer expressions. Repeat counts use ordinary scalar constant
normalization. Dependent generic values, named type extents and remaining static
positions are not completed by this bounded admission.
Scalar evaluation limits belong to [metaprogramming](metaprogramming.md).
A text constant requires an explicit `StringView` annotation and one SC3 string
literal at module or inherent scope. Local and associated text constants are
rejected; text is not evaluated by the scalar evaluator.

```ebnf
file          = { attribute }, module_decl, { import_decl | declaration } ;
module_decl   = "module", source_path, ";" ;
import_decl   = "import", source_path,
                [ ".", "{", name, { ",", name }, [ "," ], "}" ],
                [ "as", name ], ";" ;

declaration   = { attribute }, [ visibility ], [ "trusted" ],
                ( function | type_decl | interface_decl | conform_decl |
                  capability_decl | const_decl | static_decl | type_alias |
                  const_control(declaration) | const_eval | splice_item ) ;
visibility    = "export" | "internal" ;
attribute     = "@", attribute_path,
                [ "(", named_or_positional_args, ")" ] ;
attribute_path = attribute_segment, { ".", attribute_segment } ;
attribute_segment = name | "export" ;

function      = [ "extern" ], [ "unsafe" ], "func", name,
                [ generic_params ], parameters, [ ":", type ],
                [ "fails", [ failure_type ] ], function_tail ;
failure_type  = type, { "|", type } ;
function_tail = [ execution ], [ facts ], [ requires_clause ], ";" |
                [ execution ], [ facts ], [ requires_clause ],
                ( block | "=", expression, ";" ) ;
execution     = "suspends", [ "always" ] ;
facts         = "[", fact, { ",", fact }, "]" ;
parameters    = "(", [ parameter, { ",", parameter }, [ "," ] ], ")" ;
parameter     = receiver | storage_destination | using_parameter |
                callback_parameter |
                [ passing_mode ], parameter_name, ":", type,
                [ "=", expression ] ;
callback_parameter = [ "must_drop" ], "func", [ passing_mode ], parameter_name,
                "(", [ callable_parameter,
                { ",", callable_parameter }, [ "," ] ], ")",
                [ ":", type ], [ "fails", failure_type ], [ execution ],
                [ callback_facts ] ;
callback_facts = "[", callback_fact, { ",", callback_fact }, "]" ;
callback_fact = "noalloc" | "nonblocking" | "no_panic" | "no_trap" ;
storage_destination = "in", parameter_name, ":", type ;
using_parameter = "using", [ passing_mode ], parameter_name, ":", type,
                  [ "=", expression ] ;
receiver      = "self" | "change", "self" | "take", "self" ;
passing_mode  = "change" | "take" ;
parameter_name = name | "in" | "into" ;

generic_params = "[", generic_param, { ",", generic_param }, [ "," ], "]" ;
generic_param  = name | "const", name, ":", type |
                 name, constructor_holes ;
constructor_holes = "[", "_", { ",", "_" }, "]" ;

type_decl       = sealed_decl | struct_decl | view_struct_decl | enum_decl |
                  flags_enum_decl | union_decl | unsafe_union_decl |
                  opaque_decl ;
sealed_decl     = "sealed", ( struct_decl | union_decl ) ;
struct_decl     = "struct", name, [ generic_params ], [ requires_clause ],
                  struct_body ;
view_struct_decl = "view", "struct", name, [ generic_params ],
                  [ requires_clause ], struct_body ;
struct_body     = "{", { struct_member }, "}" ;
struct_member   = { attribute },
                  ( field_decl | method_decl | inherent_const_decl ) ;
field_decl      = name, ":", type, [ "=", expression ], ";" ;

enum_decl       = [ "open" ], "enum", name, [ generic_params ],
                  [ ":", type ], [ requires_clause ], sum_body ;
union_decl      = [ "open" ], "union", name, [ generic_params ],
                  [ requires_clause ], sum_body ;
sum_body        = "{", { sum_member }, "}" ;
sum_member      = { attribute },
                  ( sum_case, [ "," ] | method_decl | inherent_const_decl ) ;
sum_case        = name,
                  [ "(", [ type, { ",", type } ], ")" |
                    variant_product | "=", expression ] ;
variant_product = "{",
                  [ variant_field, { ",", variant_field }, [ "," ] ],
                  "}" ;
variant_field   = { attribute }, name, ":", type, [ "=", expression ] ;

flags_enum_decl = "flags", "enum", name, [ generic_params ],
                  [ ":", type ], [ requires_clause ], flags_body ;
flags_body      = "{", { flags_member }, "}" ;
flags_member    = { attribute },
                  ( flags_case, [ "," ] | method_decl | inherent_const_decl ) ;
flags_case      = name, [ "=", expression ] ;

unsafe_union_decl = "unsafe", "union", name, [ generic_params ],
                  [ requires_clause ], struct_body ;
opaque_decl     = "opaque", name, [ generic_params ], [ ":", type ],
                  ( ";" | opaque_body ) ;
opaque_body     = "{", { opaque_member }, "}" ;
opaque_member   = { attribute },
                  ( field_decl | method_decl | inherent_const_decl ) ;
method_decl     = [ visibility ], [ "trusted" ], function ;
inherent_const_decl = [ visibility ], const_decl ;

capability_decl = "capability", name, ";" ;
type_alias      = "type", name, [ generic_params ], "=", type, ";" ;
const_decl      = "const", name, [ ":", type ], "=", expression, ";" ;
static_decl     = [ "extern" ], "unsafe", "static", [ "var" ],
                  name, ":", type, [ "=", expression ], ";" ;

interface_decl  = "interface", name, [ generic_params ],
                  [ requires_clause ],
                  "{", { interface_member }, "}" ;
interface_member = { attribute }, ( associated_item | associated_relation |
                   function ) ;
conform_decl    = "conform", [ generic_params ], type, "to", type,
                  [ requires_clause ],
                  ( ";" | "{", { conform_member }, "}" ) ;
conform_member  = { attribute }, ( associated_item | associated_relation |
                  function ) ;
associated_item = "type", name, [ constructor_holes ], [ "=", type ], ";" |
                  "const", name, ":", type, [ "=", expression ], ";" ;
associated_relation = "relation", name, "=", relation_descriptor, ";" ;
relation_descriptor = balanced_token_subtree ;
requires_clause = "requires", constraint, { ",", constraint } ;
constraint      = type, ":", type, { "+", type } ;

type            = type_path | splice | tuple_type | array_type |
                  callable_type | opaque_interface_type | erased_type |
                  extern_callable_type | type_lambda | grouped_type ;
grouped_type     = "(", type, ")" ;
array_type      = "[", type, ";", expression, "]" ;
type_path       = type_segment, { ".", type_segment } ;
type_segment    = name, [ generic_arguments ] ;
generic_arguments = "[", generic_argument,
                  { ",", generic_argument }, [ "," ], "]" ;
generic_argument = "_" | [ name, "=" ], generic_argument_syntax ;
generic_argument_syntax = balanced_token_subtree ;
type_lambda     = "type", "[", name, { ",", name }, "]", "=>", type ;
erased_type     = "erased", ( type_path | callable_type ) ;
opaque_interface_type = "opaque", type_path ;
extern_callable_type = "extern", "(", string, ")", "unsafe",
                  callable_signature ;
callable_type   = [ "unsafe" ], callable_signature ;
callable_signature = [ "scoped" | "escaping" ], [ "must_drop" ], [ "noalloc" ],
                  [ "nonblocking" ], [ "no_panic" ], [ "no_trap" ],
                  "func", [ passing_mode ],
                  "(", [ callable_parameter,
                  { ",", callable_parameter }, [ "," ] ], ")",
                  [ ":", type ], [ "fails", type ], [ execution ] ;
callable_parameter = [ passing_mode ], ( name, ":", type | type ) ;

block           = "{", { statement }, "}" ;
statement       = binding | const_decl | resource_binding | discard_stmt | expression, ";" |
                  return_stmt | fail_stmt | break_stmt | continue_stmt |
                  if_stmt | loop_stmt | defer_stmt | scratch_stmt |
                  unsafe_statement | const_control(statement) | const_eval | block ;
binding         = ( "let" | "var" ), pattern, [ ":", type ],
                  "=", expression, ";" ;
resource_binding = "use", name, [ ":", type ], "=", expression, ";" ;
discard_stmt    = "_", "=", expression, ";" ;
loop_stmt       = [ label, ":" ], ( "while", expression, block |
                  [ "try" ], [ "await" ], "for", pattern, "in", expression, block |
                  "loop", block ) ;
return_stmt     = "return", [ expression ], ";" ;
fail_stmt       = "fail", expression, ";" ;
break_stmt      = "break", [ label ], ";" ;
continue_stmt   = "continue", [ label ], ";" ;
if_stmt         = "if", expression, block,
                  [ "else", ( block | if_stmt ) ] ;
defer_stmt      = "defer", block ;
scratch_stmt    = "scratch", expression, "as", name, block ;

pattern         = or_pattern ;
or_pattern      = bind_pattern, { "|", bind_pattern } ;
bind_pattern    = [ name, "@" ], primary_pattern ;
primary_pattern = "_" | binding_pattern | typed_pattern | pattern_literal |
                  tuple_pattern |
                  case_path, [ product_pattern | tuple_pattern ] |
                  range_pattern | quote_pattern ;
binding_pattern = [ "take" ], name ;
typed_pattern   = [ "take" ], name, ":", type ;

expression      = assignment ;
assignment      = catch_expr, [ assign_op, assignment ] ;
catch_expr      = logical_or, [ "catch", match_body ] ;
logical_or      = logical_and, { "or", logical_and } ;
logical_and     = equality, { "and", equality } ;
equality        = comparison, { ( "==" | "!=" ), comparison } ;
comparison      = bit_or, { ( "<" | "<=" | ">" | ">=" ), bit_or |
                  "is", [ "not" ], pattern } ;
bit_or          = bit_xor, { "|", bit_xor } ;
bit_xor         = bit_and, { "^", bit_and } ;
bit_and         = shift, { "&", shift } ;
shift           = sum, { ( "<<" | ">>" ), sum } ;
sum             = product, { ( "+" | "-" ), product } ;
product         = unary, { ( "*" | "/" | "%" ), unary } ;
unary           = { "-" | "~" | "not" | "change" | "await" |
                    "fail" | "attempt" | "try" }, take_expr ;
take_expr       = postfix | "take", postfix, [ "with", product_update_body ] ;
postfix         = primary, { call | member | postfix_bracket } ;
postfix_bracket = "[", neutral_bracket_item,
                  { ",", neutral_bracket_item }, [ "," ], "]" ;
neutral_bracket_item = [ name, "=" ], balanced_token_subtree ;
primary         = literal | ".", name | path | product_literal |
                  array_literal | tuple_or_group | conditional_expression |
                  match_expression | closure | quotation |
                  unsafe_expr | format_expression | splice |
                  "panic" | "trap" ;
conditional_expression = "if", expression, arm_block, "else",
                         ( arm_block | conditional_expression ) ;
arm_block       = "{", { statement }, [ expression ], "}" ;
product_update_body = "{", [ argument, { ",", argument }, [ "," ] ], "}" ;
format_expression = interpolated_string_literal ;
unsafe_expr     = "unsafe", string, unsafe_value_body ;
unsafe_statement = "unsafe", string, block ;
unsafe_value_body = "{", { statement }, expression, "}" ;
quotation       = "quote", ( quote_body | "(", expression, ")" | closure ) ;
quote_body      = "{", category_items, "}" ;
quote_pattern   = "quote", ( quote_body | "(", expression, ")" ) ;
splice_item     = splice, ";" ;
const_eval      = "const", expression, ";" ;
const_control(C) = "const", ( static_if(C) |
                    "match", expression, "{", { pattern, [ "if", expression ],
                      "=>", staged_body(C), "," }, "}" |
                    "for", pattern, "in", expression, staged_body(C) ) ;
static_if(C)     = "if", expression, staged_body(C),
                    [ "else", ( staged_body(C) | static_if(C) ) ] ;
staged_body(C)  = "{", staged_items(C), "}" ;
staged_items(C) = { C | const_control(C) | splice_item } ;
closure         = [ capture_list ], "|", [ closure_param,
                  { ",", closure_param } ], "|", expression ;
closure_param   = [ passing_mode ], name, [ ":", type ] ;
capture_list    = "[", [ capture, { ",", capture } ], "]" ;
capture         = [ "copy" | "change" | "take" ], name ;


match_expression = "match", expression, match_body ;
match_body      = "{", match_arm, { match_arm }, "}" ;
match_arm       = pattern, [ "if", expression ], "=>", ( expression | arm_block ), "," ;
call            = "(", [ argument, { ",", argument }, [ "," ] ], ")" ;
argument        = [ argument_label, ":" ], expression ;
argument_label  = name | "in" | "into" ;
member          = ".", ( name | splice ) ;
assign_op       = "=" | "+=" | "-=" | "*=" | "/=" | "%=" |
                  "&=" | "|=" | "^=" | "<<=" | ">>=" ;
tuple_pattern   = "(", pattern, { ",", pattern }, ")" ;
product_pattern = "{", [ field_pattern, { ",", field_pattern } ], "}" ;
field_pattern   = name, [ ":", pattern ] | ".." ;
range_pattern   = pattern_literal, ( ".." | "..=" ), pattern_literal ;
pattern_literal = [ "-" ], integer | literal ;
tuple_or_group  = "(", expression,
                  [ ",", expression, { ",", expression }, [ "," ] ], ")" ;
product_literal = case_path, { postfix_bracket },
                  "{", [ argument, { ",", argument }, [ "," ] ], "}" ;
array_literal   = "[", [ expression,
                  ( ";", expression |
                    { ",", expression }, [ "," ] ) ], "]" ;
named_or_positional_args = argument, { ",", argument } ;
tuple_type      = "(", type, { ",", type }, ")" ;
literal         = integer | float | rune | byte | string | "true" | "false" ;
label           = name ;
path            = path_segment, { ".", path_segment } ;
case_path       = [ "." ], path ;
path_segment    = name | splice ;
name            = identifier | splice ;
source_path     = identifier, { ".", identifier } ;
splice       = "$(", expression, ")" | "$", source_path, call ;
fact            = name, [ "(", [ expression, { ",", expression } ], ")" ] ;
identifier      = identifier_start, { identifier_continue } ;
integer         = decimal_integer | hexadecimal_integer | binary_integer ;
float           = decimal_float ;
decimal_float   = decimal_digits, ".", decimal_digits, [ decimal_exponent ] |
                  decimal_digits, decimal_exponent ;
decimal_exponent = ( "e" | "E" ), [ "+" | "-" ], decimal_digits ;
decimal_digits  = decimal_digit, { [ "_" ], decimal_digit } ;
decimal_digit   = "0" | "1" | "2" | "3" | "4" | "5" | "6" | "7" | "8" | "9" ;
rune            = rune_literal ;
byte            = byte_literal ;
string          = string_literal ;
interpolated_string_literal = interpolated_literal ;
interpolated_literal = '$"', { format_text | string_escape |
                       "{{" | "}}" | format_placeholder }, '"' ;
format_placeholder = "{", expression, [ ":", format_spec ], "}" ;
format_spec     = format_alignment, [ ".", decimal_integer ], [ identifier ] |
                  ".", decimal_integer, [ identifier ] | identifier ;
format_alignment = ( "<" | ">" | "^" ), decimal_integer ;
```

A leading `if` in a block is an `if` statement, except in an `arm_block` (or
another block that may end with a value): there an `if … else …` whose branches
yield a value and that closes the block is the block's `conditional_expression`
tail. In statement position an `if` is always a statement, so its branch blocks
have no tail.

`must_drop` is a contextual keyword, recognized only in its prefix position
before `func` (in `callable_signature` and `callback_parameter`); elsewhere it
is an ordinary identifier. It is admitted only on a `func take` type (SEM419 on
`func` and `func change`), and `extern_callable_type` does not admit it
(SYN106, as for `scoped`); a misordered or repeated prefix is SYN179. The
annotated `resource_binding` gives its initializer an expected type, as a
`binding` annotation does ([callables](callables.md#the-obligation-permission-must_drop)).

A `failure_type` written with `|` is a failure set
([failure](failure.md)); `|` there is the set separator, distinct from the
or-pattern `|` of `or_pattern`. A `typed_pattern` (`error: ParseError`) selects
the failure-set member of that type in a `catch` or `match` arm and binds it;
over a subject of exactly that type it binds the whole subject.

## Meta grammar completion

The Meta productions describe accepted design; they do not assert parser
implementation. `C` above is a grammar-category parameter, not Buk syntax.
For each list below, `staged_items(C)` replaces the ordinary repeated item
sequence; ordinary items retain their separators and punctuation. Static
controls and `splice_item` are standalone entries. `category_items` in a quote
uses exactly one of these categories, or one expression/type. The invocation's
fixed expected category resolves the body; unresolved ambiguity diagnoses.

| List | C (including its ordinary separator) |
| --- | --- |
| Module declarations after module/import headers | declaration |
| Struct, opaque, interface and conformance members | respective member production |
| Union/enum/flags body entries | respective member/case production |
| Statement block | statement |
| Match arms | match_arm |
| Struct-literal and product-update fields | argument with its comma |
| Function/callable parameters | parameter/callable_parameter with its comma |
| Call arguments | argument with its comma |

The usual optional final comma remains allowed. An item's required separator
is emitted as part of that list's syntax, not as a runtime value. Quote patterns
are an additional primary-pattern form; their `$(identifier)` holes bind one
sub-Code category and cannot repeat a binder. Declaration names and labels admit
`splice` through `name`; member/case handles use the same form. The approved
semantic roles are in [insertion](metaprogramming.md#insertion).

Module declarations, import paths and imported aliases remain literal source
identifiers: generation cannot create a module/import graph. In those productions
`source_path` and `identifier` take precedence over the general `name` production.
`$F(...)` resolves parameter kinds before its arguments; Code parameters retain
parsed caller fragments. `const Name =`/`const Name:` bind constants;
`const if`/`match`/`for` select list/control forms; other `const e;` evaluates
Unit/Never. Header lists complete before call/body checking. A header depending
on its own completed shape diagnoses a cycle. `$"..."` is formatting, never a
splice. The parser uses ordinary function syntax for all compile-time functions.

Omission in existing generic application/construction syntax follows
[expression-local inference](inference.md). This semantic amendment introduces
no grammar production, universal `_` hole or ownerless factory search. Syntax
admission alone does not claim that every contextual form is implemented.

Fields and cases inherit the containing type's visibility. Functions inside a
type independently use default, `internal`, or `export` visibility. A function
with `self`, `change self`, or `take self` is a method; one without a receiver
is an associated function. Types cannot be reopened, and foreign packages
cannot add inherent functions. Represented opaque bodies expose no source
representation and admit functions and associated constants; inline opaque
bodies additionally admit hidden fields. A declaration cannot combine a named
representation with inline fields, and semicolon-only opaques remain legal.
Associated constants use the same distinct `const` starter in every type body.
Semantic checking rejects a declaration that has neither a value nor
compiler/foreign authority to supply one.

`balanced_token_subtree` is a nonempty lossless token sequence whose nested
parentheses, brackets, and braces are balanced. A comma or closing bracket at
depth zero ends it. It is syntax storage, not a type/expression decision.
An enum/union/flags case may omit its comma only before `}`, `func`, or `const`;
two consecutive cases require the comma. These distinct starters keep cases,
functions, and associated constants unambiguous.

`format_text` excludes quote, backslash, and braces; `string_escape` is the
one literal escape set owned by [syntax](syntax.md), which also defines the
integer, rune and byte literal spellings. `{{` and `}}` emit literal braces. The
placeholder scanner balances nested expression delimiters; only a colon at
placeholder depth zero begins the static spec. Width and precision are decimal
tokens, never runtime expressions. Unmatched braces, invalid escapes, empty
placeholders, and malformed static specs are syntax errors; formatter/type
agreement is checked semantically.

Native fixed-array types are `[T; N]`. Array literals are `[value, ...]` or
`[value; const_count]`; their semantic typing, Copy repeat rule, inline layout,
and ownership are owned by [arrays](arrays.md). `Array[T,N]` is not a type
production or compatibility alias. A prefix bracket list is a capture list only
when followed by `|` and its contents satisfy capture grammar. Array patterns
are not a grammar production.

Every expression postfix bracket is one lossless neutral syntax node. The
parser balances delimiters and top-level commas without choosing generic
application or indexing. Binding classifies each suffix once, left-to-right:
a generic declaration, constructor, or callable yields generic application; a
runtime indexable value with one value item yields indexing; two viable
categories diagnose ambiguity; neither diagnoses against the resolved base.
The classified HIR is `GenericApply` or `Index`; neutral bracket syntax never
survives binding. A leading bracket in a type context is the dedicated
fixed-array production; brackets following a type path are generic application.
Capitalization, whitespace, speculative rewind, and parser name resolution
never affect the decision.

Recovery balances `()`, `[]`, and `{}` and synchronizes at the matching bracket
or enclosing comma, parenthesis, brace, semicolon, or declaration boundary.
Missing and skipped items remain explicit recovered nodes. The formatter prints
the neutral tree without semantic classification. `<` and `>` are ordinary
comparison tokens only.

Execution clauses are a dedicated function/callable contract dimension, never
generic arguments or `requires` constraints. A body-bearing function with no
clause infers its exact public execution contract. A body-bearing function may
publish `suspends` only as a deliberate Selectable ceiling different from its
uniquely inferred actual implementation. Redundant `suspends` and every
body-bearing `suspends always` are rejected. Bodyless declarations and callable
types use no clause for Direct, `suspends` for a Selectable ceiling, or
`suspends always` for Suspending-only.

A declaration-shaped callback parameter is scoped and nonescaping by default;
its one optional `change` or `take` disposition governs both parameter authority
and callable invocation kind. When those two facts intentionally differ, the
ordinary parameter uses a grouped first-class callable type such as
`take (func(Event): Result) handler`. Ungrouped type-shaped callback parameter
stacks are rejected.

Pattern precedence is primary, then optional `name @`, then left-associative
or-pattern. `take` occurs only on binding leaves/payload bindings; whole-subject
transfer is spelled on the match subject. Alternatives bind identical names,
modes, and compatible types. `name @ pattern` binds the whole matched value
with authority derived from the subject and does not implicitly Take it.

## Accepted future expression and contract extensions

The productions above describe the admitted baseline subject to each topic's
implementation inventory. CORE-BITS-001 bit/shift/complement/compound-assign
forms and CORE-ENUM-001 representation/discriminant clauses are in that
baseline. Binding rejects an unparenthesized edge between arithmetic
(+ - * / %) and bit (& | ^ << >>) operator families. The following 2026-09-14
amendments are listed below; CORE-PATTERN-EXIT-001 and CORE-RANGE-001 are
admitted, while the remaining targets are not source admission.

CORE-RANGE-001 inserts a nonassociative range expression between comparison and
bit_or: bit_or followed optionally by (.. or ..=) and another bit_or. A comparison
mixed directly with an unparenthesized range requires grouping, avoiding
`0..n == value` ambiguity. Endpoint/slice forms and authority are owned by
[arrays](arrays.md#range-values-and-slice-expressions); bracket-open ranges are
slice-only and inclusive slices are not part of initial admission.

CORE-PATTERN-EXIT-001 is admitted and changes the is clause to
"is", ["not"], pattern; its binding restrictions are owned by
[control](control-patterns.md#negated-pattern-and-surviving-bindings).
CORE-CALLABLE-RELATION-001 adds a trailing existing relation fact list to
first-class and declaration-shaped callable signatures, with named input paths.
CORE-OPAQUE-AGGREGATE-001 adds sealed struct/sealed union using ordinary
aggregate bodies and module-owned construction/field authority. It also admits
opaque Name with an inline hidden product body under the existing opaque owner.
N2 supersedes the earlier opaque-aggregate spelling; no dual form is retained.
CORE-NAMED-OPAQUE-001 later permits opaque Name: opaque Interface[...] under
the bounded [static representation rule](generics-interfaces.md#named-opaque-static-representations).
These later forms use S12's named-slot grammar without expanding S12's scope.

Each implementation updates the baseline productions, parser tests, normalized
contracts, diagnostics and source-free/native acceptance together. Value `if`
and value-position blocks follow the ratified conditional-expression rules
referenced at the top of this document; no other gate applies to them.
No local using declaration or general tail-expression block is added.

## Name-first declaration target

CORE-DECLARATIONS-001 is admitted. Named value slots use `name: Type`;
anonymous callable slots, tuples and positional union payloads remain type-only.
The baseline productions above are the current parser surface. Old type-first
typed declarations are rejected. Receiver spelling, inferred types/modes,
let/var/const, generic binders, product expressions, patterns and call-site
labels are unchanged. Roles are not passing modes.
[The migration plan](../roadmap/history/name-first-declarations-plan.md) owns the
historical delivery inventory.

## Accepted future generator amendment

CORE-GENERATOR-001 is designed, not current parser admission. Its semantic owner
is [generators](generators.md). Implementation extends the existing function and
statement alternatives together; it does not introduce a second parser.

```ebnf
generator_function = [ "unsafe" ], "func", name, [ generic_params ], parameters,
                     "yields", type, [ "fails", type ],
                     [ execution ], [ facts ], [ requires_clause ], block ;
yield_statement = "yield", expression, ";"
                | "yield", "next", expression, ";" ;
```

Existing declaration attributes/export contexts remain available. The first
lane admits named free/inherent/interface-default bodies; source conformance
method generators reject until separately admitted. Generated result
conformances do not widen that source grammar scope.
`yields T` and `: Return` are mutually exclusive; extern/compile-time-only/bodyless/expression
bodies reject. A private generator may write bare `fails`, inferring the
normalized failure set of its escaping failures (IT4); otherwise absent means
Never and the Error type is written (possibly an ordinary generic or a set).
`yield` is a statement scoped to the nearest generator body; return-with-value
rejects. In the first alternative, next is reserved contextually at the start
of the yield operand for the second alternative; parentheses disambiguate a
user expression beginning with an identifier named next. This adds no global
ban on such identifiers. `yield next` captures one Option/error outcome and is
nonterminal even for None/error; return/fallthrough/unhandled fail terminate.
Current grammar claims and formatter support must remain distinguished from
this future production until the full lane qualifies.
