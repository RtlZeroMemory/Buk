# Requests from writer `reconcile-a`

| ID | Target | Exact change | Why |
| --- | --- | --- | --- |
| RA-1 | tooling: design/11 §4.4 | Register ZK0264 (RES: two members of a written error set share a tag, D-301) and ZK0300 (TYP: bound not satisfied at an application, D-300). Do **not** register ZK0350–ZK0352 (types' request): the `@noalloc`/`@no_panic` codes are ZK0171/ZK0172 (RQ-std-9), emitted by TYP. TYP block: 5 codes allocated (04 §11.1); RES block: 27 (03 §11.1); DRV block: ZK0755, ZK0756 (01 §11.1) | One reporter per code; budgets |
| RA-2 | tooling: design/11 §2 owner table | `zaken_driver::query`, `zaken_driver::lsp`, `zaken_driver::mcp` → `zaken_tools::query`, `zaken_server::{lsp, mcp}` (00 §2, D-197) | design/01 §2 now follows 00 §2 |
| RA-3 | process: design/14 owner table | Add `design/05a-mir-catalog.md` (the MIR catalog, split from 05; owner and tier as 05) | 05 was over the 1,500-line cap |
| RA-4 | std: design/16 §7.1 item 3 and §3.1 | (a) "request to 09 §7.x, R9-8's fresh-allocation row" → "09 §7.8 row B7" (B7 now carries the inlined fast path's metadata). (b) `InSlot` is defined in design/03 §4.3 (RES owns it); 16 §3.1 should cite it instead of defining it a second time | One definition per name |
| RA-5 | memory: 03-language §3.6, §3.9 | Apply RQ-M2 (D-110, D-111); not in my files | Rerouted |
| RA-6 | coordinator | Merge D-300–D-305 from `.wave/decisions/reconcile-a.md` | Append-only record |
