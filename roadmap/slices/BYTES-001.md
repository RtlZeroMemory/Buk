# BYTES-001: owned byte buffers and byte cursors

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | STD-KERNEL-001 (landed); VIEW-WRITE-001 (inside MEMORY-SAFETY-001; span element writes); follows UNICODE-001 in lane S |
| Unblocks | binary parsing and serialization, JSON input, IO buffering |
| Decisions | P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`OwnedBuffer`, `ByteReader` and `ByteWriter` exist as
[memory and storage](../../std/memory-storage.md) specifies: the canonical
mutable byte owner and the bounds-checked cursors that advance only on success.

## Why now

No slice owns them. Parsers and serializers otherwise hand-roll index loops
over `Span[u8]`.

## Scope

- `OwnedBuffer`: captures storage; `Count`, `Capacity`, `AsSpan`,
  `AsMutableSpan`, `Reserve`, `Clear`.
- `ByteReader` over a `Span[u8]`: `ReadSpan(count)`, fixed-width little and big
  endian integer reads, fails `EndOfInput` without advancing.
- `ByteWriter`: writes existing capacity or grows through captured storage;
  partial writes are reported as the doc describes.

## Out of scope

Text decoding (UNICODE-001); streaming IO (Std.IO).

## Acceptance

- Reads at the exact end, one past the end, and zero-length reads.
- A failed read leaves the cursor unchanged.
- A live view from `ReadSpan` blocks mutation of the buffer (borrow-negative).

## Tests

Corpus run and fail cases; native tests.

## Std use

Std.Json's input handling uses `ByteReader`.

## Adoption list

None yet.

## Documents and ledgers to update

`std/memory-storage.md`, `status/stdlib-capabilities.json`.

## Flagship use

Binary input in the flagship, if it reads binary formats.
