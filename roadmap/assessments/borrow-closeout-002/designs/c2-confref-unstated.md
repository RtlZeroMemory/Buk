# C2: unstated slots refine by the caller default (CO-R143)

Decision CONFREF1-U (coordinator ruling CO-R143, 2026-10-24), amending CONFREF1.

## The reading

An *unstated* interface slot — one stating no result fact: no result-targeted
atom among its direct relations (`RelationDescriptor.describesResult`) and no
associated-relation application — is refined by its caller-default reading. A
member's allocation-backing fact (`BackedBy`) of a result path is covered when
every one of its sources is a caller-default source under the one CO-R78
predicate (`MirRelationCatalog.callerDefaultSourceOf`): a view type, a type that
can hold an allocation-backed value or a callable, or the `Allocator` itself.
Only `BackedBy` is covered this way; every other relation compares as before.

A slot stating any result relation, a stated-empty and `.Independent`
included, stays exact under CONFREF1. A stated associated relation that
expands to no atom is still stated: its application is present in the slot's
signature, which the unstated test reads.

## Why this is sound

A caller through such a slot issues its loans from the slot's contract. A slot
stating no result fact carries no backing statement of its own, and callers
already follow its result, by the caller default (G10B/EL1), into every
caller-default source, exactly as for an undescribed plain function. So
admitting a member whose backing stays within those sources changes no loan
any caller makes; a backing of any other source still has to be stated. This
is the same argument that lets an unstated plain contract be verified against
a body whose backing the caller default covers, now read for slots.

## One rule, every reader

`RelationDescriptor.refinesConformanceSlot` is the single owner, parameterized
by the one source predicate and the unstated test. Its readers — conformance
admission in the summary scheduler (SEM356, members and default bodies), the
MIR verifier's conformance invariant (`MirContracts`, through
`MirFlowVerification`) and the imported check (`ProjectionConformanceVerify`,
BKI202) — pass the same predicate and compute the unstated test the same way,
so verification phase cannot change the verdict (the VC1 verify-once
argument). The two-mode reachability the projection uses is the same
predicate over stable type keys; an open type parameter passes it only at a
ground signature.

C11's E3 is the same predicate read at produced-contract comparison
(`BorrowExports.callerDefaultBacks`) and caller recovery
(`BorrowRecovery.undescribedBacking`), stated once: a source backs by the
caller default when it passes the predicate and the contract leaves that
backing to the default — it states no result fact, or the source is the
allocator, which no contract ever names (EL1). One predicate, one gate.

## Verdict moves (against the wave base)

Admitted (run pins): `confref-slot-unstated-backing`,
`confref-default-unstated-backing`, a Change-receiver `Retain`
(`confref-change-retain-unstated`), a Take-receiver member
(`confref-take-receiver-unstated`), and a slot stating only a retention
(`confref-retention-only-slot`). Rejected (documented gate-4 move): a
stated-`.Independent` whole-result member with receiver backing
(`confref-independent-whole-backing`, SEM356), with a `.Forwarded` twin that
runs. No hit in `lib/`, `dogfood/` or Std beyond `Iterator`'s defaulted
`ItemRelation`, which conformances override.
