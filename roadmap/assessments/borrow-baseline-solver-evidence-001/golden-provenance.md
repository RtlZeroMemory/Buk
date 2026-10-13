# Distinct seed golden ownership

`historicalRelationInput` retains the historical random algorithm used by
t3-7 and the DS1 order-free t4-4 contract. Both fixture files are byte-identical
to fetched base f542889c and passed their existing tests in the 146/146 focus.
Their SHA-256 values are respectively
`d3dcb707e0c8de56d1e42a55a24238d0b5377fe46e0962bd4419dadd67386c51` and
`841b5586f1ad8dcfda2ec2be9f3e06710722c1ec93394fc3b04ece1d88bff831`.

The new `relationInput` is a deliberate T1.5 input-contract replacement for
the every-live-field test only. `borrow-baseline-live.json`, SHA-256
`2cc6aa1e5e29e526e4e59c16cbca9591de6604c916410bc1acb9c2da661f5fd3`,
has a seed-contract note and 100 full-solution hashes. This delta is not a
DS1 ordering-only claim. The exact owning algorithm source hash at qualified
execution is `530dd2df7637fb567405a1964dad36942944c81265420cb020d662ea4518a51f`.

Initial capture ran one selected method, wrote an ignored local artifact
using only BUK_BORROW_BASELINE_PARITY_CAPTURE, and copied it into the new
fixture between runs. Capture was unset before ordinary checks. The original
capture image tuple was not saved, so its 1/1 receipt is historical only.
The ordinary committed-fixture replay at c019911a (exact tree/images in
evidence/focus-before.json) passed the 100 seeds, 1,900 sensitivities and
historical fixtures; that replay is the qualifying provisional evidence.
