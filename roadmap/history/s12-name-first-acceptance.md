# S12 name-first declarations acceptance

S12 implements [CORE-DECLARATIONS-001](name-first-declarations-plan.md) on the
combined post-S11 tree. Named value slots are `name: Type`. Old type-first named
slots are rejected. Review remains `deferred-combined`: the writer applies and
attests the Buk, Stdlib and F# source standards; no independent review clearance
is claimed.

## Implemented surface

Ordinary, storage and using parameters; fields; named callable inputs; and
explicit typed closure parameters share one name-first rule. Anonymous callable
slots, tuples and positional union payloads stay type-only. Receivers,
let/var/const, call-site labels including `in: arena`, and inferred closure
parameters are unchanged. StorageDestination and UsingCapability remain roles,
not passing modes.

The one-time migrator does not remain in the production parser. CAN010 rewrites
`using name: Allocator` to `in name: Type`. SYN195/SYN196/SYN197 reject type-first
named slots; SEM331 rejects typed-closure conflicts with the expected contract.

## Executed evidence

| Contract | Evidence |
| --- | --- |
| Name-first parameters, fields, storage, using and typed closures parse | `Buk.Tests.SourceSyntaxTests.name-first parameters fields storage using and typed closures parse` |
| Type-first named slots and old `in: Allocator storage` reject | `Buk.Tests.SourceSyntaxTests.type-first named slots are rejected` |
| Typed closures match or stay inferred; conflicts diagnose SEM331 | `Buk.Tests.BlockClosureTests.typed closure parameters match an expected contract or stay inferred`; `typed closure parameter conflicts diagnose SEM331` |
| Rift JSON compare, chunked native reads, directories and source-free From imports | `Buk.Tests.NativeDogfoodTests` Rift cases |
| Weave HKT Grow/Bounded frontier, Shared upgrade and A–H labels | `Buk.Tests.NativeDogfoodTests.Weave reports deterministic impacted nodes through its generic frontier` |
| Active Std, Runtime, tests, generators and teaching examples use the new form | this candidate tree; historical roadmap receipts stay historical |

The terminal `stdlib-core` S3 owns the configured Windows suite, HIR/MIR/LLVM
verification, native smoke, formatting, truth and strict numeric policy. Linux
native execution is not claimed by this receipt.

## Author Buk-source ergonomics check

Applied to Rift, Weave and the migrated first-party Buk examples:

- Named slots are name-first; call sites still use `in: arena` and visible
  `change`/`take`.
- Rift compares file bytes with `Prefix` plus iterator traversal; directory
  walks use `for entry in entries`. It does not Collect lending directory views.
- Weave keeps HKT `FrontierOps`, Bounded panic at capacity 4, and Shared
  downgrade/upgrade. Node/edge text is parsed from code units rather than an
  EqualsAscii whitelist.
- Numeric policy values in dogfood live in named consts (buffer size, graph
  width, exit codes, ASCII letters).
- No forwarding `catch { error => fail error }`; operational failure writes a
  fixed diagnostic then returns the failed exit.
- Match arms remain expressions; `to` is not used as a binding name.
