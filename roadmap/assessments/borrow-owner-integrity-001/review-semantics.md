# Independent semantics review

Reviewer: `/root/review_semantics`, GPT-6.1 Sol, xhigh. Read-only review;
execution claims come from retained outputs. Base
`844ff93f507c192d6fff60a7740bec57b486254d`; executed tree
`0db7ba8c21aba0d123932d592344acbbc5385b9a`, digest
`5caf12c3cec4097c62868fa7c15aa791c5160f4546783bc150235ea5c4228f74`;
documentary tree `c312740e0e5012136ab197f7d77eb7850844e123`.

Verdict: no unresolved blockers or optional findings within this bounded slice.

- **spec-alignment / correctness:** the shared rule rejects named non-Copy
  owners without retirement at owning fields, constructor components and
  consuming conversions. Borrowed observations gain no allocation reclaim
  authority. Copy reads, independent owners, reconstruction and borrowed
  descriptor assignment keep their existing contracts. Partial moves and
  nested-storage restrictions remain intact.
- **strategic-maintainability:** existing ownership, pattern-retirement and
  traversal mechanisms own the repairs. RR33/RR36 and shared argument/carrier
  classifiers preserve their semantic domains. No parallel algorithm, weaker
  verifier or new public permission was introduced.
- **buk-source-ergonomics:** ordinary explicit ownership syntax remains
  sufficient. Reconstruction preserves cleanup responsibility; try into ordinary
  data needs no ownership workaround.
- **test-adequacy:** valid/malformed pairs isolate MIR056 from MIR032. Final
  5,863/5,863 pass includes real native payload and separate cleanup/release
  counters plus Copy/MoveOnly failure-conversion controls. Exact comparisons
  expose every changed verdict and preserve historical qualification limits.

Confirmed findings and corrections:

1. MirCleanupVerification owning handoffs now reject raw/non-retiring owners,
   borrowed ViewRead payloads and Await concealment. rr39-base-verified.log
   explicitly admits both seed and raw mutation on base; the candidate rejects
   the mutation with MIR056, preserving independent MIR032 retirement checks.
2. Constructor closure captures now enter transfer-order checking. The valid
   constant-return-call mutant admits on base and fails MIR056 on candidate;
   seed and Copy neighbor admit on both. The earlier division mutant failed
   unrelated MIR003 and is not proof.
3. MirLowering.sequenceValue transfers newly materialized constructor carriers
   through transferOwnedLocal. Product/Sum/FixedArray controls pass, disjoint
   source runs42 and conflicts retain SEM125.
4. HirTryResult extracts the active payload through existing pattern binding
   and container retirement. From conversion records retirement on MirPass
   through primitive rewriting.
5. Borrowed Change-tuple descriptor assignment reaches established SEM202 via
   canonical write-token and borrowed-projection policy. Raw allocation-owner
   field loads remain rejected.

The sole changed source verdict is `owner-integrity/try-result.buk`, exact input
`1530e2eb2f6a0ce6439f0a8a1837651fb96ab1ca72d9d72d23fa905cd992b332`:
base MIR032 retired Result to candidate accepted/native42. This is justified by
language/failure.md's consuming Result re-entry contract and language/ownership.md's
ordinary-data ownership rule: extract the active payload through exact retirement,
then explicitly consume the named array with Read(take values).

Strict existing-store 2,985, six new sources and artifact comparisons have zero
differences. Historical 3,169 observational comparison has zero differences;
qualification remains refused for 25 false rejections and seven wrong
diagnostics. HIR027/CMP001, callable-link and bounded structural owners stay open.

Standards read: F# SHA256
`8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`,
Buk `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`,
Std `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`;
neutral review policy `6140b55c8c692cf5d712d269668fbf6361a14cfc45eb32c1a5ef232a75e85953`.
