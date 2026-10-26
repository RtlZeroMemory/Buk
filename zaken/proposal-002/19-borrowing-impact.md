# 19. Borrowing impact: what Zaken's view rules cost in real code

**Answer, and its limit.** The census counted **type declarations**, not
programs. Among the Rust type declarations it scanned, the ones that need more
than a keyword under Zaken's view rules are rare once two extensions are
adopted, and this chapter adopts both. How often *programs*, *function bodies*
and *call sites* hit the rules is **not measured**. The parsed audit of
[research/09](research/09-borrow-impact-census.md) §6 measures it before M2, and
flagship friction logs measure it from M2 on (D-120). Decision D-Q2 is decided,
with its verification pending until that audit runs.

The census behind this chapter scanned about 1.23 million lines of Rust in
7,600 type declarations, plus Buk's Std, dogfood and showcase code. The full
report, with method, limits and per-codebase tables, is
[research/09-borrow-impact-census.md](research/09-borrow-impact-census.md).

How to read every figure here:
- It is a regex and brace-matching count, not a parse. Treat any single figure
  as roughly ±10–20%.
- It counts declarations. No sentence in this chapter is a claim about bodies,
  call sites, value placement or programs.
- Rust code is already shaped by Rust's rules, so the census measures what
  Zaken loses *relative to Rust*, not the hidden demand for references
  everywhere.
- **bevy is 4,291 of the 7,600 types** (56%) and 18,529 of the 45,308 functions
  (41%). Every "of all types" figure below gives the bevy share or the figure
  without bevy beside it.

## 19.1 What was scanned

| Corpus | Kind | Size |
| --- | --- | --- |
| Rust `core`, `alloc`, `std` | Library, iterator-heavy | Standard library source of rustc 1.93.0 |
| `syn` 3.0.3, `clap` 4.6.6 | Libraries: parser, CLI | Local registry |
| ripgrep | CLI application | Shallow clone, grepped only |
| axum | Web server framework | Shallow clone |
| typst | Compiler and typesetter (stands in for compilers) | Shallow clone |
| bevy | Game engine with an entity-component system | Shallow clone |
| Buk `lib/` (Std) and `dogfood/` | Real Buk code, tracked at Buk commit `3cf422e1c` | Std 9.2K lines; dogfood 1,246 lines |
| Buk `showcase/` | Uncompiled sketches of intended style | An **untracked** working-tree directory at `3cf422e1c` (20 `.buk` files today); its figures cannot be reproduced from a commit |
| Buk `tests/corpus/run` | Test programs | Reported separately: they exist to test borrow edge cases |

## 19.2 The numbers (type declarations)

| Question | Result |
| --- | --- |
| Types carrying a lifetime (Rust) | 871 of 7,600 (11.5%); without bevy, 516 of 3,309 (15.6%). 754 have exactly one; 117 (1.5%) have two or more. |
| Lifetime structs that fit a `view struct` with only the `view` keyword | All 780, after D-36 lets a view struct own fields. Before D-36: 584, plus 36 more if a view struct may hold `List[str]` |
| Lifetime structs that also **own** heap data | 61–143 (7.8–18.3% of lifetime structs). Before D-36 each needed a split; after it, none does |
| Multi-lifetime types that collapse to one dependency set | 101 of 117 show no loss **in their declarations** (bevy's `<'w,'s>` system parameters, `&'x mut T<'y>` variance workarounds, outlives-only bounds). Their bodies were not read, and the census's own worked example (clap's `Split`) shows a real loss when one source is a temporary (research/09 §4.1). |
| Multi-lifetime types that rely on separate lifetimes | 3 named from their declarations: `clap_lex::Split<'s,'n>`, syn's `StepCursor`, typst's flow layout. An estimate from declarations alone puts the upper bound at about 8 (E). |
| `'static` references in owned structs | 158 structs (2.1% of types; 92 of them in bevy) with 228 fields, 152 of them `&'static str`, plus 51 `Cow<'static, str>` fields (50 in bevy). Mostly bevy reflection tables (92 structs) and typst's built-in function tables (37). |
| Shared ownership in graphs | 39 `Rc`/`Arc` + interior-mutability fields and 3 `Weak` fields, all porting directly to `Shared`/`Weak`/`RefCell` |
| Stored callbacks | 27 of 32 `dyn Fn` fields are already `'static` (owned captures); 5 borrow |
| Self-referential values | 1: typst's `FontInner`, which uses `unsafe`. No `ouroboros`, `self_cell` or `yoke` anywhere. |
| Functions that need an explicit dependency (`from(…)`) | 250 free functions (0.55% of 45,308; bevy has 147 of them) plus 86 methods returning a borrow of a non-`self` parameter (bevy 70). Rust annotates these too. About 12 more need it only in Zaken. Accessors that need `like(self)` (D-111) were not counted; Rust writes `'a` on the same accessors. |
| Errors carrying borrowed data | 8 types. Zaken errors are owned, so these copy their data. |

**Buk** (tracked code at `3cf422e1c`, and the untracked showcase):

| Corpus | Type declarations holding views | Zaken verdict |
| --- | --- | --- |
| Std | 9 of 193 declarations, which are **6 distinct types**: `CStr`, `DirectoryEntryValue` and `NativeTextValue` are each declared twice, once per platform file (`lib/Std.Platform/src/linux.buk:345,524`, `windows.buk:442,685`; `lib/Std.Sys.Arguments/src/linux.buk:14`, `windows.buk:16`), plus 3 guards (`lib/Std.Sync/src/sync.buk:162,282,298`) | The 3 duplicated types are already `view struct`s. The 3 guards need only the `view` keyword. None is stored in an owned struct. |
| dogfood | 0 of 13 (the census regex; a stricter one finds 11) | — |
| showcase (untracked) | 3 of 24 declarations at census time | `gitwho.buk Author` and `wordfreq.buk Row` need only `view struct`. `route.buk Map` mixes owned roads with views and needs nothing after D-36. |
| corpus | 475 owned structs hold views | These programs exist to exercise Buk's inferred backing, which Zaken removes. They say nothing about what real programs need. |

## 19.3 Two extensions the data supports, now adopted

**Extension 1: static views in owned structs** (decision D-29). Owned structs
may hold `static str`, `static T[]` and `static view T`. Only literals, `const`
items and `embed` results are static ([04-memory](04-memory.md) §4.3). This
covers all 228 `&'static` fields and the metadata-table idiom: command tables,
reflection tables and built-in function tables can stay in read-only data. Std
adds `text.StaticOrString`, an owned enum of `static str` or `String` (D-72),
which replaces Rust's `Cow<'static, str>` and clap's hand-made `Str`.

**Extension 2: a view struct may own non-view fields** (decision D-36). A
`view struct` holds views (one shared dependency set), Copy data **and owned
values**. Its owned fields are dropped with it. A view of an owned field
*borrows the struct*, and every method of a view struct borrows by default
(D-111), so soundness is unchanged and adding a field changes no caller. This
removes the 61–143 splits, most of the compiler-domain cost. A view struct with
owned non-Copy fields is move-only.

```zaken
// corpus: accept
// Zaken proposal — a compiler pass context: borrowed input plus owned scratch state
view struct GridLayouter {
    cells: Cell[]                    // borrowed: one dependency set (the input)
    rows: List[Row]                  // owned: dropped with the layouter
    cursor: int

    export func Layout(change self, in alloc): Frame fails LayoutError { … }
    export func Row(self, i: int): view Row { return self.rows[i] }   // borrows self (the default)
    export func Cells(self): Cell[] like(self) { return self.cells }  // inherits: outlives the layouter
}
```

```rust
// Rust, for comparison: the same shape, with a named lifetime
struct GridLayouter<'a> {
    cells: &'a [Cell],
    rows: Vec<Row>,
    cursor: usize,
}
```

**Not adopted: two dependency sets per value.** 101 of the 117 multi-lifetime
types show no loss in their declarations, and the 3 named ones that rely on the
separation are written with a parameter in place of a stored field, or with an
index. A second set would roughly double the view rules and the lattice. D-Q2
records this decision.

**Not adopted: static mutable views for embedded drivers.** Std's
`StaticCell[T]` provides a once-initialized static that hands out a `change T`
to one owner, the same pattern as Rust's `StaticCell` crate (decision D-37). It
lives in a `const`, which D-113 allows because `StaticCell` is `Shareable`.

## 19.4 How critical the restriction is, by domain

Grades are given only where declarations were counted, and they grade
declarations only.

| Domain | Evidence | Declarations that need more than a keyword | What remains |
| --- | --- | --- | --- |
| Servers | axum: 6.5% lifetime types, no multi-lifetime type | none counted | Everything is already `'static` in Rust servers |
| CLI tools | ripgrep, clap | clap: 1 of 94 (`Split`) | Static flag tables, now static views |
| Compilers, parsers, layout engines | typst, syn: declarations only | typst: about 5 of 1,091 (0.5%: 1 borrowed error, about 3 flow-layout types, 1 self-reference); syn: 1 of 270 | Two-lifetime layout types reshape their API; borrowed error payloads get copied |
| Games and ECS | bevy: declarations only | about 8 of 4,291 (0.2%: 6 borrowed errors, about 2 separation types) | `'w`/`'s` system parameters collapse to one set; ECS entities are handles |
| GUI and event systems | **unmeasured** | — | Long-lived callbacks that borrow need `take` lambdas over `Shared[Cell[T]]`, as Rust needs `Rc<RefCell<>>` (04 §4.9 C8) |
| Embedded | **unmeasured** | — | Peripheral and buffer ownership goes through `StaticCell` and handles |
| Graph-heavy code, caches with borrowed keys, observer registries | **unmeasured** | — | The rewrites are catalogued in 04 §4.9 (C6–C8); their frequency is what the parsed audit measures |
| Data processing | Buk showcase only (untracked) | none | Rows of borrowed keys are fine as view structs |

**Restructuring, declarations only.** After D-29 and D-36, the declarations
that need more than a keyword are the borrowed error payloads (8), the
separation-reliant multi-lifetime types (3 named, about 8 at most) and the one
self-reference: **about 12–17 of the 7,600 declarations scanned (0.16–0.22%)**,
of which bevy holds about 8. Without bevy it is about 4–9 of 3,309
(0.1–0.3%). Without the two extensions, typst's structs reached 8.0–9.8%, close
to the 10% line that the earlier open question set. The rewrites are
mechanical, and a diagnostic names each one:
- the `view` keyword, or `like(self)` on an accessor;
- deleting a collapsible second lifetime;
- an index instead of a stored reference;
- an owned copy of borrowed error data;
- offsets instead of a self-reference.

The census did not measure how many bodies or call sites these rewrites touch,
nor the run-time cost of handle checks in graph code, because it observed no
reference-based graphs in these codebases.

**Against Buk.** Buk's design allows views anywhere, with backing inferred
from bodies. Its tracked code (Std, dogfood) uses that freedom in 3 guard
types, and each needs only a keyword in Zaken. That freedom is what Buk paid
for with the 12-atom relation algebra, 33.5K lines of borrow code and 22
wrong-code defects ([01-buk-assessment](01-buk-assessment.md)). The latent
demand for it is **unmeasured**: there is no evidence of it in the 24 type
declarations of the untracked, uncompiled showcase sketches and the 13 dogfood
type declarations (research/09 §3.1), which is too small a sample to say more.
The sketches' Zaken forms are corpus cases (research/09 §4.1).

## 19.5 Side-by-side rewrites

Representative rewrites from the census, §4. Each block is labelled with its
language, and each Zaken block is a corpus case.

```rust
// Rust: a printer sink that borrows its matcher and owns its buffer (ripgrep's StandardSink shape)
struct StandardSink<'p, 's, M: Matcher, W> {
    matcher: M,
    standard: &'s mut Standard<W>,
    path: Option<PrinterPath<'p>>,
    start_time: Instant,
    match_count: u64,
}
```

```zaken
// corpus: accept
// Zaken proposal: one dependency set (the printer and the path share it); owned counters in the same struct
view struct StandardSink[M: Matcher, W: io.Writer] {
    matcher: M
    standard: change Standard[W]
    path: ?PrinterPath
    startTime: time.Instant
    matchCount: u64
}
```

```rust
// Rust: a static metadata table
struct FuncInfo { name: &'static str, docs: &'static str, params: &'static [ParamInfo] }
static FUNCS: &[FuncInfo] = &[ /* … */ ];
```

```zaken
// corpus: accept
// Zaken proposal: unchanged shape with static views (extension 1)
struct FuncInfo { name: static str; docs: static str; params: static ParamInfo[] }
const Funcs: static FuncInfo[] = FuncInfo[_]{ FuncInfo{name: "len", docs: "length", params: ParamInfo[_]{}} }
```

```rust
// Rust: a self-referential font (typst FontInner), done with unsafe
struct FontInner { data: Bytes, ttf: ttf_parser::Face<'static> /* points into data */ }
```

```zaken
// corpus: accept
// Zaken proposal: keep offsets, re-parse a view on demand; the unsafe disappears
struct FontInner {
    data: List[byte]
    tables: TableOffsets              // computed once at load
    export func Face(self): ttf.Face { return ttf.Face.FromOffsets(self.data.AsSlice(), self.tables) }   // E1: borrows self
}
```
