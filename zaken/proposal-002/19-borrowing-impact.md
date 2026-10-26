# 19. Borrowing impact: what Zaken's view rules cost in real code

**Answer.** Measured against Rust, Zaken's borrowing rules cost little once two
extensions are adopted, and this chapter adopts both. Measured against Buk's
more permissive design, real Buk programs barely use the extra freedom.

The census behind this chapter scanned about 1.23 million lines of Rust in
7,600 types, plus all of Buk's Std, dogfood and showcase code. The full report,
with method, limits and per-codebase tables, is
[research/09-borrow-impact-census.md](research/09-borrow-impact-census.md).

Status: measured by regex and brace matching, not by a parser. Treat any single
figure as roughly ±10–20%. Rust code is already shaped by Rust's own rules, so
the census measures what Zaken loses *relative to Rust*, not the hidden demand
for references everywhere.

## 19.1 What was scanned

| Corpus | Kind | Size |
| --- | --- | --- |
| Rust `core`, `alloc`, `std` | Library, iterator-heavy | Standard library source |
| `syn` 3.0, `clap` 4.6 | Libraries: parser, CLI | Local registry |
| ripgrep | CLI application | Shallow clone, grepped only |
| axum | Web server framework | Shallow clone |
| typst | Compiler and typesetter (stands in for compilers) | Shallow clone |
| bevy | Game engine with an entity-component system | Shallow clone |
| Buk `lib/`, `dogfood/`, `showcase/` | Real and intended Buk programs | 9.2K + 1.2K lines, plus 24 sketches |
| Buk `tests/corpus/run` | Test programs | Reported separately: they exist to test borrow edge cases |

## 19.2 The numbers

| Question | Result |
| --- | --- |
| Types carrying a lifetime (Rust) | 871 of 7,600 (11.5%). 754 have exactly one; 117 (1.5%) have two or more. |
| Lifetime structs that fit a Zaken `view struct` as first drafted | 584 of 780, plus 36 more if a view struct may hold `List[str]` |
| Lifetime structs that also **own** heap data (first draft: must be split in two) | 61–143 (7.8–18.3%), concentrated in compilers: 28–42% of typst's lifetime structs and 42% of all "context/state" types |
| Multi-lifetime types that collapse to one dependency set with no practical loss | 101 of 117 (bevy's `<'w,'s>` system parameters, `&'x mut T<'y>` variance workarounds, outlives-only bounds) |
| Multi-lifetime types that genuinely rely on separate lifetimes | About 8 (≈ 0.1% of types): `clap_lex::Split<'s,'n>`, syn's `StepCursor`, typst's flow layout |
| `'static` references in owned structs | 158 structs (2.1% of types) with 228 fields, 152 of them `&'static str`, plus 51 `Cow<'static, str>`. Mostly bevy reflection tables (92 structs) and typst's built-in function tables (37). |
| Shared ownership in graphs | 39 `Rc`/`Arc` + interior-mutability fields and 3 `Weak`, all porting directly to `Shared`/`Weak`/`RefCell` |
| Stored callbacks | 27 of 32 are already `'static` (owned captures); 5 borrow |
| Self-referential values | 1: typst's `FontInner`, which uses `unsafe`. No `ouroboros`, `self_cell` or `yoke` anywhere. |
| Functions that need an explicit dependency (`from(…)`) | 250 free functions (0.55% of 45,308) plus 86 methods returning a borrow of a non-`self` parameter. Rust annotates all of these too. About 12 more need it only in Zaken, so **the annotation burden matches Rust's**. |
| Errors carrying borrowed data | 8 types. Zaken errors are owned, so these copy their data. |

**Buk:**

| Corpus | Types holding views | Zaken verdict |
| --- | --- | --- |
| Std (193 type declarations) | 9 | 6 are already `view struct`s. 3 guards (`MutexGuard`, `ReadGuard`, `WriteGuard`; `lib/Std.Sync/src/sync.buk:162,282,298`) need only the `view` keyword. None is stored in an owned struct. |
| dogfood (13) | 0 | — |
| showcase (24 sketches) | 3 | `gitwho.buk Author` and `wordfreq.buk Row` need only `view struct`. `route.buk Map` mixes owned roads with views and needs owned copies or, with extension 2 below, nothing. |
| corpus | 475 owned structs hold views | These programs exist to exercise Buk's inferred backing, which Zaken removes. They say nothing about what real programs need. |

## 19.3 Two extensions the data supports, now adopted

**Extension 1: static views in owned structs** (decision D-29). Owned structs
may hold `static str`, `static []T` and `static view T`. Only literals, `const`
items and `embed` results are static ([04-memory](04-memory.md) §4.3).

This covers all 228 `&'static` fields and the metadata-table idiom: command
tables, reflection tables and built-in function tables can stay in read-only
data. Std adds `text.StaticOrString`, an owned enum of `static str` or
`String` (D-72). It replaces
Rust's `Cow<'static, str>` and clap's hand-made `Str`.

**Extension 2: a view struct may own non-view fields** (decision D-36). A
`view struct` holds views (one shared dependency set), Copy data **and owned
values**. Its owned fields are dropped with it. A view of an owned field
*borrows the struct*, by the mode rule of §4.3, so soundness is unchanged.

This removes the 61–143 splits, most of the compiler-domain cost. A layout pass
context can hold `items: []Item` and `rows: List[Row]` in one struct. A view
struct with owned non-Copy fields is move-only.

```zaken
// Zaken proposal — a compiler pass context: borrowed input plus owned scratch state
view struct GridLayouter {
    cells: []Cell                    // borrowed: one dependency set (the input)
    rows: List[Row]                  // owned: dropped with the layouter
    cursor: int

    export func Layout(change self, in alloc): Frame fails LayoutError { … }
    export func Row(self, i: int): view Row { return self.rows[i] }   // borrows self (owned field)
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
types collapse to one set without loss. The remaining few (about 0.1% of types)
are written with a parameter in place of a stored field, or with an index. A
second set would roughly double the view rules and the lattice. D-Q2 records
this decision.

**Not adopted: static mutable views for embedded drivers.** Std's
`StaticCell[T]` provides a once-initialized static that hands out a `change T`
to one owner, the same pattern as Rust's `StaticCell` crate (decision D-37).

## 19.4 How critical the restriction is, by domain

With both extensions:

| Domain | How hard it is felt | What remains |
| --- | --- | --- |
| Servers | Very low | Everything is already `'static` in Rust servers |
| CLI tools | Low | Nothing measurable once static views exist |
| Data processing | Low | Occasional mixed aggregates, now allowed by extension 2 |
| Games and ECS | Low | `'w`/`'s` system parameters collapse to one set; ECS entities are handles |
| Compilers, parsers, layout engines | Low to medium | About 8 genuinely two-lifetime types per large codebase; borrowed error payloads get copied |
| GUI and event systems | Medium (estimated, not measured) | Long-lived callbacks that borrow need `take` lambdas over `Shared[Cell[T]]`, as Rust needs `Rc<RefCell<>>` |
| Embedded | Medium (estimated, not measured) | Peripheral and buffer ownership goes through `StaticCell` and handles |

**Restructuring overall.** With both extensions, about **1–2% of all types**
need a rewrite relative to Rust. Without them, typst reached 8.0–9.8% of its
structs, close to the 10% line the earlier open question set. The rewrites are
mechanical, and a diagnostic names each one:
- the `view` keyword;
- deleting a collapsible second lifetime;
- an index instead of a stored reference;
- an owned copy of borrowed error data;
- offsets instead of a self-reference.

None costs run time except handle checks in graph code, which the census did
not observe in these codebases.

**Against Buk.** Buk's design allows views anywhere, with backing inferred
from bodies. Its real code (Std, dogfood) uses that freedom in three guard
types, and each needs only a keyword in Zaken. That freedom is what Buk paid
for with the 12-atom relation algebra, 33.5K lines of borrow code and 22
wrong-code defects ([01-buk-assessment](01-buk-assessment.md)). The census
finds no program that needed it.

## 19.5 Side-by-side rewrites

Representative rewrites from the census, §4. Each block is labelled with its
language.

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
// Zaken proposal: one dependency set (the printer and the path share it); owned counters in the same struct
view struct StandardSink[M: Matcher, W: Writer] {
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
// Zaken proposal: unchanged shape with static views (extension 1)
struct FuncInfo { name: static str; docs: static str; params: static []ParamInfo }
const Funcs: static []FuncInfo = [ … ]
```

```rust
// Rust: a self-referential font (typst FontInner), done with unsafe
struct FontInner { data: Bytes, ttf: ttf_parser::Face<'static> /* points into data */ }
```

```zaken
// Zaken proposal: keep offsets, re-parse a view on demand; the unsafe disappears
struct FontInner {
    data: List[byte]
    tables: TableOffsets              // computed once at load
    export func Face(self): ttf.Face { return ttf.Face.FromOffsets(self.data.Items(), self.tables) }   // E1: borrows self
}
```
