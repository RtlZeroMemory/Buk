# PERF-PARALLEL-001 golden transition

This is the one golden recapture of Sprint 5 (S5-R4, S5-R23, S5-R46, S5-R118, S5-R126). It
was taken on the settled combined tree after the INT-2, FIX-C1, PARTS-INT4 and FRONT-INT3
merges. On that tree, `Category=PerfParity`, ImportFacts and WireClosure pass 536/536 (TRX
`f7276bc2`). Each changed row is attributed to a named decided transition; nothing else moved.

| File | Contents |
| --- | --- |
| [golden-table.json](golden-table.json) | Every golden row: file, key, old hash, new hash and attribution |
| [mir-rows.json](mir-rows.json) | 515 sealed-MIR rows: old/new complete hashes and the field-level result |
| [llvm-entities.json](llvm-entities.json) | 22 inspected cases × 2 LLVM texts: entity counts, rename map and unmatched counts (all 0) |
| [objects.json](objects.json) | t1-11 inspected cases, 108 package object sets: base single object versus head partition set (`llvm-nm`) |
| [objects-extra.json](objects-extra.json) | t1-11 o2 bsum, t2-1, t3-13 and t1-7: 216 further package object sets, with coverage per golden |
| [tools/](tools/) | The scripts that produced every table: rank-text classification, LLVM entity comparison, object comparisons, recapture staging and apply |
| [native-summary.json](native-summary.json) | Per native golden file: unchanged, changed, replaced and added rows by kind |

## Sealed MIR (STABLE-FUNCTION-TRANSPORT1, SOURCE-COORDINATE-TRANSPORT1)

Rows: t1-4, t1-5, t1-6, t3-2, t3-3, the `t3-fp1` SealedShape form of the same bodies, the five
sealed-phase SealedShape fingerprints in ApplicationLocalsTests and the five complete sealed-phase
root fingerprints in StructuralFingerprintTests. The full pre-check found that last inline set:
it is outside `Category=PerfParity`, so the first commit missed it. Pre-check fix PC-1 (S5-R129)
completes the one recapture with the same classified old/new hashes (the sealed-phase rows of
`mir-rows.json`). These were compared against the
golden-era capture `e5cc0dda`, whose complete hashes equal the old goldens.

- 515 rows were compared. 415 changed (t1-4 50, t1-5 20, t1-6 50, t3-2 122, t3-3 168,
  sealed-phase 5). The 100 t3-7 rows have byte-identical rank text.
- Every changed root gains exactly one `UncheckedMir.StableFunctionKeys` span and exactly one
  `UncheckedMir.SourceCoordinates` span, which always holds the empty value.
- With only those two spans removed, each new rank text equals the old text byte for byte.
- No row changed its hash while keeping an equal text. No row is missing, added or unscoped.

`MirRenumberingParityTests.decidedText` now also drops these two fields (S5-R118), so `t4-5`
is unchanged and all its original assertions still control, including DS1, C5 and the
position-free check. The fact "the decided form ignores only the decided metadata fields" is
the anti-vacuity control:
- a change inside either dropped field leaves the decided form equal;
- a change to a type, block or local number changes both the decided form and the
  position-free form.

## Native outputs (CS-NATIVE2 partition half, buk.native.partition.v2)

The rows are t1-11 (NativeOutputParity), t2-1 (ImportFacts), t1-7 (InterfaceRequest),
t3-13 (WireClosure) and t4-6 (decided LLVM form).

- These rows did not change: every `.bki` payload (95, 117, 21 and 23 rows), every selection
  (33), closure (33) and diagnostic (22) row.
- Each `<name>.obj` is replaced by `<name>.support.obj` plus contiguous
  `<name>.bucket-NNN.obj` files (118, 144, 22 and 40 objects).
- The executables (23, 27 and 17) are relinked from those partition sets.
- Both inspection LLVM texts (22 cases) are now the LLVM link of the ordered partition
  modules.

**LLVM texts.** Against base `2d5e2a3bb` (criterion and script below), every define, global and used declaration of all 44
texts matches after only the partition transforms. These are:
- 12 module-private runtime helpers and allocator providers become `__buk_helper_<64 hex>`
  with external linkage;
- 12 closure helpers are renamed because the helper discriminator includes the codegen policy
  identity (the rename map is injective);
- private functions become object-external;
- COMDAT spelling changes;
- LLVM's linker merges and suffixes structurally equal named types;
- unused declarations are dropped by the link;
- entity order and `; preds` comments change.

**Objects.** `tools/obj-compare.py` (objects.json) and `tools/obj-compare2.py`
(objects-extra.json) run `llvm-nm` over each package object set. For every set, base is the
single object at `2d5e2a3bb` and head is the partition set (`--defined-only --extern-only`, and
`--undefined-only`). A set matches when:
- the head union defines exactly the base external symbols, plus the shared `__buk_helper_*`
  helpers and the formerly module-private definitions;
- the formerly private definitions are the private functions `__buk_<pkg8>_<fn64>` and the
  async initializers `__buk_async_init_*` with their `_cancel` functions;
- nothing else is added or removed;
- undefined references left after the set's own definitions are equal;
- no symbol is defined twice. Selectany COMDATs are filtered out before this duplicate check:
  the MSVC constant pools (`__real@`, `__xmm@`) and the content-named literals (`__buk_lit_*`).
  Every object that needs one carries it, and the linker keeps one. `objects-extra.json`
  counts them per set.

Coverage is 216 + 108 package sets.

| Set | Count |
| --- | --- |
| t1-11 inspected cases | 22 cases, 108 sets |
| t1-11 o2 bsum | 10 |
| t2-1 | 27 cases with objects, 144 sets |
| t3-13 | 17 cases with objects, 40 sets |
| t1-7 | 22 |

Each kept test artifact was matched to its golden case by its file hashes: base artifacts
against the old fixtures, head artifacts against the recaptured ones. The 6 t2-1 and 16 t3-13
`fail/` cases publish no objects. Every set matches except the o2 bsum Std packages:

- At o2, 7 Std package sets keep undefined references to `buk.trap` (and Std.Platform to the
  kernel32 `HeapAlloc`/`HeapReAlloc`/`HeapFree` imports).
- The single optimized module removed these references, but each optimized partition keeps
  them across its own boundary.
- `buk.trap` is defined once per executable by the root's support object. Base and head o2
  `Buk.Bsum.exe` print identical output (exit 0) on the same input.
- This is a partition-scope optimization consequence of CS-NATIVE2, not a symbol change.

**Shared helpers across packages.** The 12 formerly module-private runtime helpers and
allocator providers are now `__buk_helper_<64 hex>` `linkonce_odr` COMDATs (`shareHelper`).
Every partition and package that needs one carries it.
- On Windows the COMDAT selection is ExactMatch, so a link fails if two copies differ.
- On Linux it would be Any. That is a caveat: no Linux native claim is made.

**LLVM entity comparison.** The script is `tools/llvm-compare.py`. It parses each text into
top-level entities: every `define` block, global, `declare` used in the module, and metadata
line. Named struct types are expanded structurally, so the linker's merging and suffixing of
equal types and the identified-versus-literal spelling compare equal.

The script records, and does not compare:
- linkage and visibility keywords (`private`, `internal`, `linkonce_odr`, `dso_local`,
  `hidden`, `unnamed_addr`);
- COMDAT attachments;
- `; preds` comments.

It drops declarations that nothing in the same module references, and it ignores the module
ID and entity order.

A base symbol maps to a head symbol when their entities are equal with every `@name` erased
and the mapping is consistent and injective. The criterion: after applying the map, the base
and head entity multisets are equal (0 unmatched on both sides).

The InterfaceRequest Std fact (S5-R126) still checks each package exactly: one `.bki`, one
support object, and contiguous buckets `000..N-1` with N a power of two, with no other file.

Diagnostics and runtime outcomes are unchanged. The full-diagnostics dump of the combined tree
is byte-identical to the base: 4,791 corpus, 3,005 matrix and 23 package dumps. The integration
record also shows the corpus passing at every job width.
