# FFI design: amendments to other documents (open, for the reconciliation pass)

The FFI writer produced [../20-ffi-unsafe.md](../20-ffi-unsafe.md) and
[../design/15-ffi-unsafe.md](../design/15-ffi-unsafe.md) under D-77–D-85. Its choices are recorded as D-91. The
documents below must be brought in line with design/15. Until they are, design/15 and D-91 win.

| ID | Document and section | Change |
| --- | --- | --- |
| A1 | `03-language.md` §3.4, `06-types.md` (FFI row) | The C scalar types `c_char` … `c_ulonglong` and `c_wchar` are distinct builtin types, not aliases |
| A2 | `design/02-syntax.md` (Types and Items), `03-language.md` §3.14 | Grammar additions; see the list below this table |
| A3 | D-39, `03-language.md` §3.4 | String literals are also typed as `ffi.CStr`/`ffi.WStr` where those types are expected |
| A4 | D-80 | A `/// Requires:` doc section, not a `requires` block; U6 is `mem.Bits`; pointer casts are safe |
| A5 | `design/10-runtime.md` §3.3 (Tier 3) | Add contract C10: callback depth, pinned park with foreign frames, the bracket in a callback's prologue and epilogue, and `task.Enter`. Update the wording of INV-RT-1 and the §7.10 cross-reference |
| A6 | `design/05-mir.md` §4.8.3 | `PtrCast`, `PtrToInt`, `IntToPtr` and `RawAddr` become safe |
| A7 | D-46, `design/03-resolve-interfaces.md` INV-RES-5 | Generated cimport raw modules count as platform modules |
| A8 | `03-language.md` §3.2 | Generated raw modules are exempt from the naming convention |
| A9 | `09-modules-build.md` §9.5 | Add `[[native.cimport]]`, `link = [{name, kind, path}]`, `link_paths`, `frameworks`, `c_flags`, and `kind = "staticlib" \| "dylib"` |
| A10 | `design/13-testing.md` §7.2 | Add the families `ffi/import`, `ffi/bind`, `ffi/callback`, `ffi/export`, `ffi/link`, `ffi/ledger`, `ffi/examples`, `unsafe/` and `oracle/seeded/ffi-*`, and the TEST-LF lattice |
| A11 | `design/08-interp-meta.md` §7.12 item 5 and §7.4 item 2 | §7.12 (and `BuildGraph::CImport`): the clang bridge plus a pure `cimport` step, and the `bind` argument. §7.4: the libc shim and `@oracle_shim` |
| A12 | `design/11-diagnostics-tooling.md` §4.4 | Block ZK0700–ZK0749 belongs to FFI, with ZK0700–ZK0707 in use. Add ZK0802 (library not found, duplicate symbol) to the CG block |
| A13 | `design/09-codegen.md` | See the list below this table |
| A14 | `design/12-std.md` | See the list below this table |
| A15 | `design/14-process.md` | Add an FFI row to the deliverables matrix. The bridge, `cimport`, `unsafe_ops` and `std/ffi` are Tier 3 |
| A16 | `04-memory.md` §4.10 | Use the D-79 pointer forms in the example (`?*change ffi.Void`, `[*:0]u8`) |
| A17 | `README.md` | List chapter 20 and design/15 (**done**) |

**A2: grammar additions.**
- `[*]T`, `[*]change T` and `[*:0]T` in `PrefixType`.
- The function type `extern "C" (A) => R`.
- An optional `unsafe` before `func`.
- `extern "C" func` with an optional body.
- `ExternVar = ["export"] "extern" StringLit "var" Name ":" Type`.
- The "no variadic extern" note points at the shims.

**A13: `design/09-codegen.md`.**
- §1: four targets; variadic functions through shims.
- §7.3: `abi::check_record`.
- §7.6: LTO with C bitcode and linking of the shim module.
- §7.9: native link order and rpath.
- §7.11: callbacks per D-83 rather than only `extern "C" func`, and the counter in a callback's prologue and epilogue.

**A14: `design/12-std.md`.**
- §3.1: the language attributes `@repr(union/transparent/opaque/packed)`, `@align`, `@c_layout`, `@link_name` and
  `@oracle_shim`.
- §4.4: the contents of `std/ffi` (`CStr`, `CString`, `WStr`, `Void`, `Volatile`, `Callback`, `Ledger`, `com`), and how
  `std/os/*` is generated.
- §4.4 row 3: the split between M4 and M5.

**Contradictions the writer reported:**
- The variadic mapping disagrees with 09 §1 and 02 §4.4. The shims resolve it.
- 08 §7.12 describes one libclang tool, but design/15 has a bridge plus a pure import step. A11 resolves it.
- 05 §4.8.3 makes pointer casts unsafe. A6 resolves it.
- D-79/D-80 use constructs the grammar does not define. A2 resolves it.
- The `requires` doc block collides with the `requires` clause. A4 resolves it.
- 09 counts three targets where 00 counts four. A13 resolves it, as does consistency finding F17.

Chapter 20 and design/15 have not been independently reviewed yet. They are in scope for the external review.
