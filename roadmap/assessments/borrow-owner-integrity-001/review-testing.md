# Independent regression and outcome review

Reviewer: `/root/review_outcomes`, GPT-6.1 Sol, xhigh. Read-only; execution queued
through the writer. Base `844ff93f507c192d6fff60a7740bec57b486254d`; executed
tree `0db7ba8c21aba0d123932d592344acbbc5385b9a`; documentary tree
`c312740e0e5012136ab197f7d77eb7850844e123`.

Verdict: clear within the bounded slice. No remaining blocking findings or
optional changes.

- **spec-alignment:** field/constructor ownership requires retirement,
  independently from availability. MIR056 controls are distinct from MIR032
  reuse/illegal-retirement controls. Copy reads, borrowed aliases, write-token
  loans and implicit result handoffs keep their established contracts.
- **strategic-maintainability:** existing raw-owner classification, canonical
  traversal, pattern extraction/retirement and MirPass retirement own the repair.
  Shared authority/carrier/projection helpers remove duplicated policy. No new
  intrinsic, algorithm or widened allowlist; residual structural owners remain
  accurately recorded.
- **test-adequacy:** valid seeds are admitted before exact malformed mutations.
  Tests cover fields, constructor returns/failures/arguments, consuming
  conversions, Await concealment, borrowed view reads and closure ordering.
  Product/sum/array controls protect newly sequenced carriers. Existing corpus
  siblings retain SEM125/SEM202 and the valid native result 42.

Native reconstruction verifies payload 42, allocations 2, releases 2, semantic
cleanup 1 and invalid frees 0. At replacement it asserts one free and zero
cleanups while the Holder is live. Artifact evidence independently records
sourceUnavailable=true, consumerImportReached=true and native exit42.

Inspected final execution: 5,863 passed, zero failures/skips. Store has 2,992
records (2,894 ok, 57 unsupported, 41 known failures). Strict existing-store
2,985, new-six and artifact comparisons pass with zero differences. The exact
try input has the independently justified MIR032-to-exit42 change and a passing
strict comparison. Whole scope has 3,176 records: 3,040 ok, 60 unsupported,
41 known failures, 25 false rejections, seven wrong diagnostics and three
internals. Historical 3,169 comparison is unchanged; qualification refuses the
32 mismatches.

All derived candidate/base subset records exactly equal their parent records;
unique counts, compiler identities and parent hashes were checked. Invalidated
intermediate runs, the broken original RR39 probe, initial SEM151 fixture and
unrelated MIR003 closure probe provide no clearance. No new internal, tool,
stale-known-failure or wrong-code verdict remains. ce01/i01, i18/no-Std and
CALLABLE-THUNK-LINK-001 remain separately owned. No full-suite, triples or
whole-core qualification claim is made.

Standards read/applied: F# SHA256
`8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`,
Buk `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`,
Std `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`.
Buk/Std conventions apply to fixtures and public-contract coverage; no Std
implementation or API was edited.
