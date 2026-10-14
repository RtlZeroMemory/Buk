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
| [objects.json](objects.json) | 108 package object sets: base single object versus head partition set (`llvm-nm`) |
| [native-summary.json](native-summary.json) | Per native golden file: unchanged, changed, replaced and added rows by kind |

## Sealed MIR (STABLE-FUNCTION-TRANSPORT1, SOURCE-COORDINATE-TRANSPORT1)

Rows: t1-4, t1-5, t1-6, t3-2, t3-3, the `t3-fp1` SealedShape form of the same bodies, and
the five sealed-phase fingerprints in ApplicationLocalsTests. These were compared against the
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

**LLVM texts.** Against base `2d5e2a3bb`, every define, global and used declaration of all 44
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

**Objects.** For each package, the union of its partition objects defines exactly the base
object's external symbols. It adds only the shared `__buk_helper_*` support helpers and the
formerly private `__buk_<pkg8>_<fn64>` functions. The only duplicate definitions are the MSVC
`__real@` constant-pool COMDATs, and the undefined external references are unchanged. The
t1-7 objects match in the same way, and the base t1-7 capture equals the old golden.

The InterfaceRequest Std fact (S5-R126) still checks each package exactly: one `.bki`, one
support object, and contiguous buckets `000..N-1` with N a power of two, with no other file.

Diagnostics and runtime outcomes are unchanged. The full-diagnostics dump of the combined tree
is byte-identical to the base: 4,791 corpus, 3,005 matrix and 23 package dumps. The integration
record also shows the corpus passing at every job width.
