# BORROW-TEMPLATE-DEFERRED-PATHS-001: a template contract that states its own facts and defers open paths

| Field | Value |
| --- | --- |
| Lane | C |
| Owner | lane C (relation inference, `.bki` contract projection and import) |
| Minimum review tier | C (borrow semantics, projection) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | ruling BP-R235 (21 October 2026), from BP-R227 |
| Profile | stdlib-core |
| Status | queued (follow-up stub) |

## Goal

A generic template whose result carries its own backing (an allocation in `storage`) and also holds
an open-typed value read through an associated relation no conformance selects (`I.Next`'s
`applies(Self.ItemRelation, result.Some, self)`) publishes a mixed contract: its own facts, plus
the open paths deferred to each application's reading.

## Why

BP-R227 leaves such a template's whole result undescribed (sound: Pair, tuple and union escapes are
located). A source-free consumer then compares the instance's own backing with the empty published
contract and rejects a valid program (SEM358). Census row
`false-rejection/source-free-undescribed-template-own-backing` (NEW, open, owner this slice); probe
`roadmap/assessments/borrow-closeout-001/probes/sf-open-element-pair-valid`.

## Done when

The probe runs 42 natively and in an oracle build in both library modes; the Pair, tuple and union
escapes stay located; `.bki` round-trips the deferred paths and the importer authenticates them.
