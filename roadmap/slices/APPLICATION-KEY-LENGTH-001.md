# APPLICATION-KEY-LENGTH-001: a generic application key over 240 characters crashes with invalidOp

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | PERF-IDENTITY-001 (landed) |
| Unblocks | located diagnostics for overlong application keys |
| Decisions | none yet |
| Profile | foundation |
| Status | queued (bug stub) |

## Goal

A generic application whose stable key exceeds the 240-character declaration cap is reported as a
located user diagnostic (or admitted under the generated-key cap if the key grammar says so),
never an `invalidOp` crash.

## Problem

Confirmed pre-existing at `68061041` by PERF-IDENTITY-001 member SYNTAX (rulings R59, R78): an
application key of a declaration whose key is near 240 characters exceeds the cap and is refused
by `invalidOp`. Pinned today by `GeneratedNameTests` "an application key over 240 characters is
refused by invalidOp today"; the fix turns it into the reported outcome.

## Scope

- Decide the cap for application keys (declaration cap 240, generated cap 1024, R59) and the
  diagnostic.
- Regression: the pinned test becomes the located diagnostic (or acceptance); boundary cases at
  240 and 241 characters.
