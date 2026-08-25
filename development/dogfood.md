# Dogfood

This document owns application dogfood purpose, start gate, evidence, and
feedback.

The F# compiler is not language dogfood. A separate real Buk application from
scratch proves public language, Std, package, build, diagnostics, and tools.

Start when modules/packages, strings/views, lists/maps, typed failure, args,
paths/files, formatting, JSON, and testing are usable. Do not start through
compiler-source adoption.

Choose a useful application exercising filesystem traversal, CLI/config,
serialization, logging, process execution, collections, and deterministic
output. Later add networking, async, services, and registered IO.

It uses no private compiler API.

Evidence includes clean declared-input build, black-box tests, invalid-input
diagnostics, package/interface reuse, explicit allocator/runtime, supported
platform behavior, size/performance baseline, and public-surface friction.

Dogfood findings repair canonical owners. They never justify application-only
recognizers, hidden intrinsics, duplicate APIs, or alternate pipelines.

Dogfood does not prove every feature, broad platform parity, ecosystem
maturity, peak performance, or compiler architecture by itself. It proves a
real application can use the public product without private knowledge.
