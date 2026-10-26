# Disposition matrix: writer `syntax`

| ID | Disposition | Where changed | Evidence | Gate if deferred |
| --- | --- | --- | --- | --- |
| R13-8 | Accepted-fixed | design/02 §4.4 Types EBNF, §4.4.1 (rules C1–C6, composition table, composite literals, two corpus blocks), §4.5 A1/A2/A6/A7/A8/A22 and new A24–A29, §4.7 ZK0050, §4.8 F2/F15, §3.3 hash rule, §4.9 (ZK0029 retired, ZK0032/ZK0033); 03 §3.4, §3.12 rationale (D-92), §3.14; D-250, D-251 | Every case of R13-8(2) has a table row with parse and canonical form; `u8[4][16]` order matches design/03 §4.2 rule 7; literal forms `u8[4]{…}`, `u8[4096]{}`, `u8[_]{…}`, nested; reject case for `[]T`/`[N]T` with fixes; X-7 check clean in the five files | — |
| X-7 (own files) | Accepted-fixed | 03, design/02, design/11, 13, 14 | `zaken_check.py --strict`: no X-7 error in these files; quotes of removed forms are allowlisted in `tools/respell-allowlist.d/syntax.txt` | — |
| R13-5 | Accepted-fixed | design/02 §4.4 (extern function types, `?` before function types, `unsafe func`, `extern` func with body, `ExternVar`, pointer dimensions, language attributes, variadic note), A27–A29; 03 §3.4 C-interop row, §3.14; D-252 | Grammar covers every form design/15 §4.4.1 and D-79/D-80/D-83 use | — |
| A1 (ffi-amendments) | Accepted-fixed | 03 §3.4 C-interop row | "distinct builtin types, not aliases" with the design/15 §4.4 names | — |
| A2 (ffi-amendments) | Accepted-fixed | design/02 §4.4 | D-252; `T[*]`, `change T[*]`, `T[*:0]` replace the prefix forms | — |
| A3 (ffi-amendments) | Accepted-fixed | 03 §3.4 Text row | Literals typed `ffi.CStr`/`ffi.WStr` where expected | — |
| A8 (ffi-amendments) | Accepted-fixed | 03 §3.2 naming convention | Raw generated modules exempt; safe layers follow the convention | — |
| A12 (ffi-amendments) | Accepted-fixed | design/11 §4.4 FFI and CG rows | ZK0700–ZK0707 with meanings; ZK0802 in CG | — |
| REQ-ffi-6 | Accepted-fixed | design/11 §4.4 (ZK0702 `ffi.Movable`, ZK0704 `facts.missing` renderings, ZK0705 skipped-declaration use); design/02 §4.4 examples and §4.4.1 table (`change T[*:0]`, `?change T[*:0]`) | 8 codes kept (INV-FFI-21) | — |
| REQ-compiler-C-8 | Accepted-modified | design/11 §4.4 CG row, §4.8 (`frame-size`, `instances --size`), §12 item 6; D-257 | ZK0803/ZK0804 registered as lint-class, because AF-C7 forbids warnings; request RQ-syn-5 to design/09 | — |
| R-Y1 (concurrency) | Accepted-fixed | design/02 §4.4 patterns (qualified case patterns, corpus block); D-255 | `net.HttpError.Cancelled =>` is a `PathPat`; ambiguity is ZK0330 with a fix; RQ-syn-3 widens ZK0330 in design/04 | — |
| R-Y2 (concurrency) | Accepted-fixed | 13 §13.6 family 8; design/11 §4.15 item 2 | Fan-out, pipeline, accept loop, `Within`; first-compile success reported | — |
| R-D1 item 2 (concurrency, to coordinator) | Accepted-fixed | 14 §14.4, §14.5 | "every non-panic exit" in both rows | — |
| RQ-meta-6 | Accepted-fixed | design/02 §4.4 (`= $(e)` declarations, five quote forms), A22, node kinds; 03 §3.3 | No keyword added; reply RQ-syn-9 (typed `in` spelling matches) | — |
| RQ-meta-10 | Accepted-fixed | design/11 §4.4 INT row | 23 of 25 codes, ZK0621's new meaning | — |
| RQ-meta-11 | Accepted-fixed | design/11 §4.1 `origin` order, INV-DIAG-11, §4.8 (`expand --log/--debug`, `comptime`, `--comptime-log`); 13 §13.4 | Origin chain order of D-180 | — |
| RQ-meta-13 | Accepted-fixed | 14 §14.1 Metaprogramming row; §14.2 "Against Jai" | Six entry points, D-95/D-170, 08 §8.14, no unqualified win | — |
| RQ-std-7 | Accepted-fixed | design/02 `AllocParam`, `GenericParam` defaults, ZK0052 row | ZK0052 narrowed to an interface-typed `in`, reported after resolution | — |
| RQ-std-8 | Accepted-fixed | design/02 §4.4 language attributes; 03 §3.14 | `@noalloc`, `@no_panic`, `@trusted("reason")` (ZK0030 for the reason); no keyword | — |
| RQ-std-9 | Accepted-fixed | design/11 §4.4 BCK/ANL row | ZK0171–ZK0174, ZK0177; sub-block owner TYP; 35/45 | — |
| RQ-std-10 | Accepted-fixed | design/11 §4.8 | `audit memory --level`, `query alloc-sites`, two lint notes | — |
| RQ-std-40 | Accepted-fixed | 03 §3.8 | Out-of-memory text per D-211 | — |
| types → syntax (`any` precedence) | Accepted-fixed | design/02 §4.4.1 C5, table rows; D-254 | `(any Widget)[]`, `(view any Display)[n]`; `any I[]` is ZK0032 | — |
| types → tooling (registry) | Accepted-modified | design/11 §4.4 | RES 27 codes registered (with ZK0264); TYP registered as design/04 §11.1 now allocates (ZK0300, ZK0330, ZK0340–ZK0342; ZK0350–ZK0352 are not allocated there); DRV ZK0755–ZK0756. design/13 §7.8 E13/E14 is not my file | — |
| M-5 | Accepted-fixed | design/02 §4.4 evaluation-order paragraph and corpus block; 03 §3.6 rule 5, §3.14 | D-290 stated; examples audited (`list.Push(list.Len())`, `rest = rest[try self.Write(rest)..]`, `a[i()] = f()`) | — |
| R13-1 | Accepted-fixed | design/11 §4.15 (new); 13 §13.6; D-260 | Preregistration, holdout, tool parity, absolute floor + relative gates, fix rounds, replication command | — |
| R13-2 | Accepted-fixed | design/11 §4.8 (schemas per operation, `SymbolId`, versioning, three full JSON answers), §4.10; D-259 | `signature`, `loans-at`, `effects` examples | — |
| R13-3 | Accepted-fixed | design/11 §4.4 `codes.toml`, §4.6, §7.3a (new), INV-DIAG-7, REQ-DIAG-13, §11; 13 §13.3; D-258 | Eight fix classes with golden families; `class` → `struct` first | — |
| R13-4 | Accepted-fixed | design/02 §4.1 (count), 03 §3.2, 14 §14.1 and §14.4; D-256 | 36 reserved, 52 meaningful; Buk-like count 41 (Buk also reserves `requires`, `Syntax.fs:805-865`) | — |
| R13-6 | Accepted-fixed (deck: request) | `(_)`: design/02 `LambdaParam`; 03 §3.13 absences; AF-L1 tokenizer pinned (13); AF-T7 reworded (13); deck: RQ-syn-1 | The deck is not my file | Deck: coordinator |
| R13-7 | Accepted-fixed | 14 intro (versions, c/r basis), §14.1 Basis column, Swift and Hylo table, example A "without boxing", Zig/Go details, NEW-RS08-6 date; RQ-syn-7 for research/ | Every external row carries a basis; recalled cells marked r | M0 documentation review checks every r cell |
| Round-3 P3: corpus header | Accepted-fixed (own files) | design/02 §10, design/11 §4.7 | One header form cited; RQ-syn-6 for design/13 and ch. 11 | — |
| Round-3 P3: 13:138 `effects`/`instances` (D-88) | Accepted-fixed | 13 §13.4; design/11 §12 item 2 closed | — | — |
| NEW-syntax-1 | Accepted-fixed | D-257 | D-203 said "warning ZK0803", contradicting AF-C7 | — |
| NEW-syntax-2 | Accepted-fixed | 13 §13.6 family 7 | "Runs on both the Rust and the Go prototype" was stale (the compiler is Rust, D-291) | — |
| NEW-syntax-3 | Accepted-fixed | design/02 §12 item 4; D-253 | It said `local` function types need no spelling; NEW-E15-1 shows a stored field needs one | — |
| NEW-syntax-4 | Accepted-fixed | design/02 A26 | A composite literal of a parenthesized type cannot be written as an expression; an alias or a list literal with an expected type is the form | — |
| NEW-syntax-5 | Accepted-fixed | 03 §3.4 Text, 14 example A | "Only Zaken and Rust keep typed payloads without allocating" was false (`String` payloads allocate) | — |
