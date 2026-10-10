# PERF-PRODUCTS-001: coordinator decisions

Sprint 2 of the [compiler performance plan](../../compiler-performance-plan.md)
ran as an integration wave of five members (IMPORTS, KEYS, LINK, HOST, CLIENT)
under the Claude coordinator on 10 October 2026, from base `9a180efa`. The owner
delegated ambiguous choices to the coordinator ("decide what is best according
to Buk architecture long term and record that solution"). This file records
every ruling with its rationale. Rows marked **decision-log** also have a row in
the [decision log](../../../development/decision-log.md).

## Process rulings

| ID | Ruling | Rationale |
| --- | --- | --- |
| R0 | Ambiguous writer questions are decided by the long-term architecture (plan §4: one route, stable content identity, determinism, unchanged trust boundaries, greenfield) and recorded here. | Owner instruction: autonomous finish. |
| R1 | Members branch from `9a180efa` and stay there; members push branches without PRs; inner loops use `DOTNET_PROCESSOR_COUNT=2`; member timings are indicative (shared machine), mirWork exact. | One integration point; honest evidence. |
| R2 | Entry (decision GT1): Sprint 1's timing gates were measured in the first quiet window after landing, at N = 5, before any Sprint 2 writer built; writers started with a read-and-design phase. A quiet full suite stands in for Sprint 1's S3 (not like for like). | GT1; a noisy gate number is worse than a late one. |
| R3 | Five members by owning mechanism; HOST and CLIENT in parallel against the fixed protocol; client↔host end-to-end tests are integration-only. | The protocol was fully specified; the split halved the host's critical path. |
| R7 | No output-changing decision row exists in this sprint: every parity golden, `.bki` payload, object, executable and diagnostic stays byte-identical. | Plan §5.4. |
| R9, R52 | The Linux lane was planned once at integration (R9); on the owner's instruction (R52: "Skip Linux tests, do adversarial review and speed up merge") it was skipped. The `-ViaHost` smoke run and the 50k host-memory check moved to the post-landing gate. | Owner instruction; Linux paths are recorded as unverified and carried. |

## Technical rulings

| ID | Member | Ruling | Rationale |
| --- | --- | --- | --- |
| R4, R32, R35, R37 (**decision-log HS6**) | CLIENT | Compiler builds are path-independent: `PathMap` maps the checkout root in every compiler assembly; five F# matches whose failure nodes embedded the source path were rewritten behaviour-equally; a test asserts no checkout path in CodeView, PDB or IL user strings. Cross-checkout MVID equality is a recorded two-checkout proof. Residual: fsc sizes the IL debug directory by the unmapped PDB path length (80 bytes of padding), so only an IL development build's physical hash differs across checkouts. | Stable content identity (plan §4.3) before host pipes and store keys depend on the image. |
| R5, R23, R31 | HOST, CLIENT | Pipe name `buk-<SID or uid>-<16 hex of SHA-256 of the image directory's ready-to-run.json>`; IL images use an identity over `(name:sha256)` lines of the top-level assemblies, JSON files and host executable; both members pin the same fixture values (`47041f529ec5b874`, `70c8e2005999ef28`). | One image, one host; a stale host never serves a changed image. |
| R6 | LINK | The projection signer is created lazily on the first seal or reseal; a CLI no-op that reseals Std store hits still creates one (CC1a not adopted). | OD4 unchanged; no store hit is served without admission. |
| R8, R47 (**decision-log SGC1 amended**) | CLIENT | The client starts the host with server GC; server GC passed the spec's adoption rule for the one-shot route as well, so the client derives one effective environment (its own plus `DOTNET_gcServer=1` unless set) for the host start, the forwarded request and the one-shot child. The runtimeconfig stays workstation. The quiet gate re-checks the rule. | Measured win under the decided rule; identical request inputs on both routes. |
| R10, R21, R24 | CLIENT | One-shot gate rows measure the user command (`bukc` with `BUK_HOST=0`); harness-internal invocations run `bukc-host` directly; direct rows are informative and labelled with their GC mode. | Gates measure what a user runs. |
| R11, R12, R15 (**decision-log ECUT1 amended**) | KEYS | Library and executable keys bind the interface vector (five channel hashes, together the whole image except the per-process signature envelope) of every admitted image in the transitive closure plus every closure member's authority scope; dependency input keys left the key; ECUT1 amends OC11's "keys keep full source identity" for dependencies. | ECUT1 and plan §4.4 agree; CC1 purity: a compile reads images, not dependency sources. |
| R13 | KEYS | New command `bukc prepare [--profile] <buk.toml>...` compiles libraries through the ordinary route with the store attached; `grants` runs it over `lib/*`. | No existing command compiled a library alone with the store. |
| R14 | KEYS | The `std` scale assertion expects exactly Kernel to miss after a private Kernel edit. | Strict evidence of the cutoff. |
| R16, R17 | LINK | The link receipt key binds the complete linker environment; receipts apply only to closed link plans (Linux relinks; follow-up carried). | XR1 requires every link input in the key; never trust an unleased input. |
| R18, R42 | LINK | The receipt takes the executable key from the existing computation; `scale`'s cold-run cleanup also removes link receipts. | One key owner; honest cold measurements. |
| R19, R20, R33 | IMPORTS | One generic `SingleFlightLru` serves products, import facts and selection indexes; per-bundle selection indexes are shared facts. | One algorithm, never a copy of the gate. |
| R22, R46 | CLIENT, HOST | The client buffers host frames until the exit frame and reruns one-shot when none arrives; output frames carry base64 UTF-16LE (exact for unpaired surrogates); unrepresentable requests run one-shot and the host refuses them. | One command's exact output, never duplicated. |
| R25 | CLIENT | No Dockerfile change: NativeAOT publishes in the Linux image without extra packages. | Measured, not assumed. |
| R26 | HOST | The build request is explicit (`CompilationWork.Request`, explicit entry parameters, `BuildRequest.fs` the only process reader, enforced by an architecture test); no `AsyncLocal`. | Plan §4.5; caches must see every input they read; Sprint 5's process-wide workers. |
| R27 | HOST, CLIENT | Drive-relative arguments run one-shot; the host refuses them. | Per-drive directories are not in the environment block; fail closed. |
| R28 | HOST | Memo capacity is a host-process input; `cache clean` through the host ends the host after the request. | Output-neutral tuning; no new clear routes. |
| R29 | HOST | Temp paths, cancellation tokens and LLVM verify-each come from the request. | No ambient reads mid-build. |
| R30 | HOST, CLIENT | Protocol: one request per connection; 4-byte little-endian length + UTF-8 JSON; request `{argv,cwd,env}`; frames `{stream,data}` then `{exit}`. | Fixed early so the members could work in parallel. |
| R34, R41 | IMPORTS | T2.1 was narrowed to per-bundle facts (≈60 corpus test-s, measured-short of 800); exact selection index cuts priced below their threshold; the real cost (re-verifying selected conformances every closure round, ≈303 test-s) is a new mechanism carried to PERF-VERIFY-001. | Take exact wins; move the rest to its owner. |
| R36 | integration | Test-spawned compilers use private stores (the user store's churn came from tests). | Hermetic tests. |
| R38 (**decision-log LK1b**) | LINK | The linker runs without `LINK` and `_LINK_`; the verified plan is everything the linker is told. | Closes an argument-injection channel that bypassed plan verification. |
| R39, R40, R44 | LINK | One per-output lock under the store, waited for without bound (cancellable); the store directory is versioned (`package-v4`); sweeps reconcile the index with the listing, remove stale temporaries and unheld lock files. | A receipt records only its own link; bounds hold with foreign writers. |
| R43 | KEYS | Snapshot source replacement has one owner (`WorkspaceSnapshot.withSources`); the dependency parse for SEM212 text is lazy. | Identities always agree with their sources. |
| R45, R50, R51 | IMPORTS, CLIENT, HOST | Early-review P3s fixed in the same pass (opaque section observations; `host` in any argv position runs one-shot; deterministic Windows client; per-row GC labels; serialized inspection measurements; in-process relative paths; Linux key policy in the cached store identity). | Exactness and honest records. |
| R48 | integration | Store scans counted per directory (a test race found only on the combined tree). | Interactions appear at integration. |
| R49 | HOST | A host notices a cache-key rotation by the SHA-256 of the key file's bytes (inode reuse on Linux). | Content identity over file identity. |

## Carried to later sprints

- PERF-VERIFY-001: incremental wire closure (R41); the remainder of the Kernel
  private edit (Kernel's own recompilation, KEYS T2.3); verification of the Linux
  paths this sprint did not run (R52).
- PERF-IDENTITY-001: per-root wire merge, declaration and catalog preparation
  (IMPORTS attribution); body-level reuse for the 50k and Kernel edits.
- Follow-up: Linux closed link plan for receipts (R17).
