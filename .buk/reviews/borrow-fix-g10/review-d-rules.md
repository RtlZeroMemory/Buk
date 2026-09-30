# Review d: rules and soundness (targeted, finisher 3)

Reviewer: claude-opus-5-5 / buk-reviewer (agent a4b8be80ad7190da9). Candidate c1a44913 on base d2a40d33. About 110 probes under
`F:\Buk-worktreesorrow-fix-g10-scratch-claudev-src-k7q2\` (outputs `f3-vv-k7q2-<name>\`). Verdict: blocked (F1, F2).

- F1 BLOCKING (B3): a struct owning an OwnedArray moved into a union payload (ih02, g04, ih10, ih04, ih11, ih12, g08) was accepted
  (exit 7 or freed read); base SEM202. The nullary TransferAccess was never expanded and union owners are not resolved.
- F2 (B3): two-hop forms through `var q = p` exposed base's one-hop holes (list element g07/ye11, in-loop replacement g12/ye09).
- Fix (after the review, not re-reviewed): TransferAccess removed; every move is MoveAccess and reaches the stable sources except the
  payload of an owner creation (`ownerCreationPayloads`). ih02, g04, ih04, ih11, g08, g07, g12, ye09 are SEM202 again; stored as
  `g10-stable-owner-union-payload-take`, `-replace`, `g10-stable-owner-rebound-list-element`. `var q = p` of a self-referential
  aggregate is rejected again, as on base.
- Newly accepted confirmed valid: f12, g10-take-param-reassign-valid, rr15c (by reading); the self-referential move was confirmed
  but is withdrawn by the fix.
- B4: no candidate-only unsoundness (j07-j09, k01-k06); signature coordinates read only.
- Accepted->rejected spot check: fx06/rr12 and rr04/box valid neighbours stay accepted (t02-t05, n01-n08).
- Non-blocking items: see `backlog-borrow-fix-g10.md`, "review d" lines.
