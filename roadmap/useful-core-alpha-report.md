# Useful Core Alpha — Phase 5 closure

Phase 5 is complete for `x86_64-pc-windows-msvc` on the Windows native host.
The publication profile is `stdlib-core`; its ignored receipt is stored under
`.buk/receipts/stdlib-core/<tracked-content-digest>.json`.

## Delivered surface

- Ordinary public packages: `Std.Kernel`, `Std.Memory`, `Std.Platform`,
  `Std.Json`, and `Std.Testing`. `Std.Sys` is the authenticated internal native
  substrate and is not an application-facing API.
- Native fixed arrays, `Span`/`MutableSpan`, `List`, `SmallList`, `OwnedArray`,
  strings and builders, paths and OS strings, files/directories, processes,
  environment and arguments, JSON values/parser/writer, testing support, and
  monotonic `Instant`/`Duration` behavior required by the alpha mission.
- Authenticated source-free package dependencies and public projection/tooling
  for the delivered declarations, generic and fixed-array structure, native
  target facts, hover/definition, API comparison, and executable compilation.
- Rift, built from repository-owned Buk source through only public package and
  Std surfaces, with file and directory comparison black-box coverage.

Collection payload ownership is native: successful insertion transfers the
payload; reservation failure preserves or discharges it according to the public
operation; return, typed failure, and panic paths reclaim residual resource and
nested storage owners exactly once.

## Product evidence

The focused clean Rift source-free build and black-box corpus completed in
5.829 seconds. The resulting Windows executable was 297,472 bytes. A warm
four-byte equal-file comparison, measured as 25 fresh captured processes after
five warmups, had a 4.900 ms median (4.818 ms minimum, 5.221 ms maximum).
These numbers are an environment baseline, not an optimization claim.

Environment: Microsoft Windows 10.0.26200, x64, AMD Ryzen 7 9800X3D,
.NET SDK 10.0.303, and LLD 21.1.8.

Independent adversarial review covered correctness, ownership/resource
cleanup, projection/source-free consumption, phase acceptance, and first-party
Buk/Std ergonomics. Confirmed defects were fixed and targeted regressions were
added before the terminal profile.

## Retained friction and nonclaims

Direct checked Span indexing and path-prefix composition remain more verbose
than desired, so a small amount of private first-party helper ceremony remains.
This is language-ergonomics work, not a missing Phase 5 capability.

This closure makes no performance, optimization, async/runtime, C ABI/FFI,
SIMD, concurrency, globalization, or post-alpha compatibility claim. Phase 6
and later roadmap work were not started.
