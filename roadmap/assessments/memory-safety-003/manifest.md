# MEMORY-SAFETY-003 finite member manifest — 7 October 2026

Base: `0cbfa430f99d99785c2aa35963a9ba7008d99e4f` (PR63). One umbrella branch and PR; REVIEW-TIERS-001 is an integration prerequisite. Dated reports and original inputs remain unchanged. Current reproduction results below are filled only after execution in this worktree.

| Member / finding | Exact reproduction / acceptance | Intended outcome | Current reconciliation | Owner / required evidence |
| --- | --- | --- | --- | --- |
| VIEW-WRITE / Get, Set | backlog `vw01-slot-set.buk`, `vw05-slot-get.buk` | native 42 | baseline execution pending | BodyBinding, authenticated view place operations; Copy/non-Copy/generic neighbors |
| VIEW-WRITE / span write | backlog `vw02-span-index-write-look.buk`, `vw03-let-token-write.buk` | native 42 | baseline execution pending | checked element-place binding, HIR/MIR/LLVM; direct Look/let, holder downgrade, overlaps |
| VIEW-WRITE / Span read | backlog `vw04-span-read-index.buk` | native 42 | baseline execution pending | same checked element-place owner; Copy/generic/member/Look/non-Copy Take, bounds |
| VIEW-WRITE / Replace and cleanup | member acceptance table | return old owner, exactly one disposal per value; Set reclaims old storage once | absent API, reproduction pending | place update lowering, ownership/cleanup verification, native allocator and cleanup counters |
| VIEW-WRITE / compound once | member `span[Next()] += 1`, `TakeSpan(change buffer)[0] += 1` | each operand once, left to right | reproduction pending | shared destination preparation; actual call and backing observations |
| VIEW-WRITE / N1 tuple token | `var pair = (slot, 7); pair.0.Set(42)` and span form | native write through backing | reproduce after API admission | TokenReach and place authority; owned/shared tuple neighbors |
| VIEW-WRITE / N2 Copy generic | Get/Set/span writes under `requires T: Copy` | native 42 | MIR contextual Copy proof exists; API absent | contextual HIR/MIR facts; real source-free generic execution |
| VIEW-WRITE / N3 nested token | `holder.Slot.Set(42)` and `holder.Span[0] = 42` through MutView holder | one authority rule | reproduce after API admission | field projection, shared downgrade; direct/borrowed nested holders |
| VIEW-WRITE / N5 carriers | union payload, Option field, nested view struct, imported field write | native observed write | pending new surface | BA10 borrowed pattern aliases, TokenReach; negative shared carriers |
| VIEW-WRITE / F1b summary | member parameter field AsMutableSpan/temporary/GetMutChecked/Change-self routes | SEM202 with live loan | access-summary repair landed; current recheck pending | access summaries, BorrowAccesses; all new write routes and negative call windows |
| VIEW-WRITE / source-free subviews | BorrowRelationNativeTests source-free subview case | write observed through original backing | old test merely compiled/unobserved write | real published artifacts and native consumer |
| VIEW-WRITE / MIR057 | forged field/payload store of obligation type | independent verifier rejects | gate retained; new payload store test pending | MirFlowVerification; malformed MIR exact rule |
| VIEW-TOKEN / retired let local | backlog vt01 and i03a, MoveOnly/token let moves | located SEM117 | current let-move owner exists; recheck pending | transfer binder and availability; no MIR032 |
| VIEW-TOKEN / shared holder match | backlog vt02b and vt03 | read-only shared alias legal; writes reject | qualification records deferred shared reading | pattern/place aliases, TokenReach, lowerer; actual reads and failed upgrades |
| VIEW-TOKEN / field call | corrected qualification vt04 and G6B corpus | native 42 | landed G6B; exact recheck pending | member receiver owner; first-party Buffered adoption |
| VIEW-TOKEN / local view array | backlog vt05 | native 42 | landed story 1; recheck pending | existing corpus |
| VIEW-TOKEN / escape name | backlog vt06 | located source diagnostic naming local | broader DQ-05 delegated to precision worker | no duplicate implementation; umbrella-specific pattern ranges remain here |
| VIEW-TOKEN / HIR downgrade | SharedDowngradeTests | HIR086 independent rejection | landed S3; recheck after new routes | HIR TokenReach; malformed HIR writes |
| VIEW-TOKEN / forwarded boundaries | vt08, vt09, vt10, vt11; H-19 | located SEM117/SEM125/SEM207 or legal native result | G2/G4 and B1 landed; recheck pending | existing boundary/availability owners |
| RELATION / self narrowing | ri01, ri02, ri03 | native 42, loop valid | G2 corpus landed; exact recheck pending | MirRelationInference only; negative local escape |
| RELATION / parameter selection | ri05, ri08 | native 42 with reaching source | G2 corpus landed; recheck pending | inferred relation and reaching-store owners; old/new source loan neighbors |
| RELATION / Direct | ri06 | stated SharedFrom owner builds/runs 42 | G2b-2 corpus landed | actual native run |
| RELATION / closure carrier and scalar loop | ri07 and H-18 | native correct result | S1a/B3 landed | targeted corpus evidence |
| RELATION / descriptor dependency | qualification rr23 | exact source/authority retained through reassignment | BA16 retains conservative token-move rule; PP-04 not scheduled | preserve settled BA16; no unilateral precision redesign |
| P3 / scope end loan kills | cyclic declaration and negated/or/guard/value is bindings | MirStorageDead at actual scope ends, loans remain live until then | lowering scope owner exists; per-shape recheck pending | lowering, borrow point facts; actual loan kill and negative stale binding tests |
| P3 / initializing-store fact | scoped-local initial store | lowering-owned initialized fact, no adjacency inference | scope metadata exists; trace current producer pending | MirLowering to BorrowPointFacts/BorrowIssue |
| P3 / pattern attribution | pattern binding conflicting loan | SEM202 range and name point to binding | current pattern origins exist; exact recheck pending | pattern origins and source map |
| P3 / shared non-Copy places | Look pattern payload | borrow place, no copied owner | BA10 aliases landed with token reading limitation | same shared alias repair as VIEW-TOKEN, negative Take/cleanup |
| P3 / predicates and wording | four source predicates, inline SEM355, SEQUENCED text | existing located diagnostics, correct terminology | broader diagnostic owner belongs precision worker | preserve existing tests; no unrelated DIAG-003 scope |

## Controlling interpretation and implementation choices

OD2/OD2b, MS-VW1, SX1 and BA10 are settled public semantics. Direct descriptor authority differs from referent authority. BA16 remains the explicit conservative token-move contract; a false rejection does not become a permanent language prohibition. No new borrow census, parallel semantic owner, hidden token upgrade or weakened verifier is authorized. Material implementation choices and exact executed results will be recorded here as the candidate settles.
