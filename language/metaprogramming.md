# Buk Metaprogramming

This document owns compile-time values, typed meta functions, semantic views,
quotation, expansion, authority, staging, hygiene, and generated artifacts.

Delivery is staged without deleting the final model: const evaluation;
compiler-known derives; typed metadata; restricted one-subject user derive with
precise reads and no ProgramView/artifacts/cross-package executable; then typed
quote/expand plus general meta. ProgramView, ArtifactSet, target-sensitive
generation, and cross-package executable companions are the following stage. Later identities and
artifact classes are reserved now, but none is an initial readiness claim.
Resource-bearing generated structures require verified partial-construction
rollback or remain rejected.

Buk metaprogramming is typed, semantic, deterministic, hygienic,
capability-bounded, source-mapped, inspectable, incrementally tracked, and
cacheable. It uses ordinary Buk semantics rather than tokens, textual
substitution, host plugins, build scripts, runtime reflection, or mutable
compiler IR.

## Const and meta functions

An ordinary function is const-callable when its projected facts satisfy the
deterministic const ceiling; there is no special const-function keyword.

```buk
func BuildTable(): Array[u32, 256]
{
    ...
}

export const Table = BuildTable();
```

A `meta func` is compile-time-only, consumes compiler semantic authority, or
both. It may use ordinary bindings, mutable locals, loops, recursion, patterns,
functions, generics, HKT, iterator chains, closures, and bounded compiler
scratch. It is Direct. Runtime IO, suspension, FFI, native handles, detached
work, clock, randomness, environment, and undeclared host input are absent.

Const evaluation, meta functions, derives, quotations, meta tests, and meta
debugging share one compiler-owned typed evaluator. Deterministic policy bounds
fuel, recursion, scratch, output size, declaration count, artifact bytes,
diagnostics, and generation rounds. Wall-clock limits only cancel work.

## Semantic views and staging

`TypeView`, `FieldView`, `VariantView`, `DeclView`, `ConformanceView`, and lazy `ProgramView`
expose versioned semantic facts: identity, kind, generics, fields/variants,
visibility, resolved typed metadata, interface/conformance facts, projected contracts,
and authorized layout facts. They never expose syntax, binder, HIR, MIR,
compiler table positions, arbitrary bodies, or mutable compiler state.

Every view read becomes an exact query dependency. ProgramView defaults to the
current package plus dependency public `.bki` facts; broader scope requires
declared authority. Returned enumerations have canonical order.

Values crossing into runtime/public constants satisfy structural stage
stability. `MetaValue[T]` explicitly carries a frozen staged value in meta APIs;
ordinary const bindings freeze qualifying values automatically.

```buk
interface TypeView
{
    func Identity(self): TypeIdentity;
    func Kind(self): TypeKind;
    func Visibility(self): Visibility;
    func GenericParameters(self): ViewList[GenericParameterView];
    func Fields(self): ViewList[FieldView];
    func Variants(self): ViewList[VariantView];
    func Members(self): ViewList[DeclView];
    func HasAttribute[A](self): bool;
    func Attribute[A](self): Option[A];
    func Source(self): SourceAnchor;
    func ConformsTo(self, TypeIdentity interfaceType): bool;
    func IsCopy(self): bool;
    func ProjectedContract(self): ContractView;
    func Layout(self, TargetView target): TypeLayoutView;
    func Derive(self): DeriveView;
}

meta func Type[T](): TypeIdentity;

interface FieldView
{
    func Name(self): Name;
    func Type(self): TypeView;
    func HasAttribute[A](self): bool;
    func Attribute[A](self): Option[A];
    func Source(self): SourceAnchor;
}

interface VariantView
{
    func Name(self): Name;
    func Index(self): usize;
    func Tag(self): MetaValue[usize];
    func Fields(self): ViewList[FieldView];
    func HasAttribute[A](self): bool;
    func Attribute[A](self): Option[A];
    func Source(self): SourceAnchor;
}

interface ProgramView
{
    func Declarations(self): ViewIterator[DeclView];
    func Conformances(self, TypeIdentity interfaceType): ViewIterator[ConformanceView];
}

interface FfiModuleView { func Externs(self): ViewIterator[ExternView]; }
interface ExternView
{
    func Symbol(self): StringView;
    func Source(self): SourceAnchor;
    func Parameters(self): ViewList[ExternParamView];
    func ReturnType(self): FfiTypeView;
}
interface ExternParamView
{
    func Index(self): usize;
    func Name(self): Name;
    func Type(self): FfiTypeView;
}
interface FfiTypeView { func Identity(self): TypeIdentity; }
interface FfiFactSetView
{
    func RequiredOwnership(self): FfiFactView;
    func MissingRequiredFacts(self): ViewIterator[FfiMissingFactView];
    func HasMissingRequiredFacts(self): bool;
}
interface FfiMissingFactView
{
    func Source(self): SourceAnchor;
    func Requirement(self): StringView;
}
interface FfiFactView
{
    func IsMissing(self): bool;
    func Evidence(self): ViewList[FfiEvidenceView];
}
interface FfiEvidenceView
{
    func Kind(self): FfiEvidenceKind;
    func Source(self): SourceAnchor;
}
interface FfiTreatyView
{
    func For(self, ExternView external): FfiFactSetView;
    func Evidence(self): ViewList[FfiEvidenceView];
}

interface DeclView
{
    func Identity(self): DeclarationIdentity;
    func Name(self): Name;
    func Kind(self): DeclKind;
    func Visibility(self): Visibility;
    func GenericParameters(self): ViewList[GenericParameterView];
    func HasAttribute[A](self): bool;
    func Attribute[A](self): Option[A];
    func Contract(self): ContractView;
    func Source(self): SourceAnchor;
}

interface DeriveView
{
    func Constraints(self): ConstraintBuilder;
    func Conformance(self, TypeIdentity interfaceType): ConformanceBuilder;
    func SelectInterface(self, TypeView subject, TypeIdentity interfaceType): Option[ConformanceView];
}

interface ConformanceView
{
    func Identity(self): ConformanceIdentity;
    func Subject(self): TypeView;
    func Interface(self): TypeView;
    func GenericParameters(self): ViewList[GenericParameterView];
    func Requirements(self): ViewList[ConstraintView];
    func AssociatedItems(self): ViewList[DeclView];
    func Members(self): ViewList[DeclView];
    func Source(self): SourceAnchor;
}

interface ContractView
{
    func Failure(self): TypeView;
    func Effects(self): EffectView;
    func Allocation(self): AllocationView;
    func Execution(self): ExecutionView;
    func Storage(self): StorageView;
}

struct FreshName
{
    func Create(StringView requested): FreshName;
}

struct TargetView
{
    func Triple(self): StringView;
    func PointerBits(self): usize;
    func Endian(self): Endian;
    func Feature(self, StringView name): bool;
}

struct MetaInput
{
    func Open(StringView name): MetaInput fails MetaInputError;
    func Bytes(self): ByteSpan;
    func Text(self): StringView fails Utf8Error;
}

struct DeclSet
{
    func Create(): DeclSet;
    func Add(change self, take Decl declaration);
    func AddDiagnostic(change self, SourceAnchor source, StringView message);
}

struct ArtifactSet
{
    func Create(): ArtifactSet;
    func Add(change self, StringView slot, StringView path, ByteSpan bytes);
}

struct ConstraintBuilder
{
    func Require(change self, TypeView subject, TypeIdentity interfaceType);
    func RequireConstructor(change self, ConstructorView subject,
        TypeIdentity interfaceType);
}

struct ConformanceBuilder
{
    func Constraints(change self): ConstraintBuilder;
    func Add(change self, take Decl member);
    func Build(take self): Decl;
}

opaque ExprTemplate: CompilerValue;
struct Expr[T] { func FromQuote(ExprTemplate expression): Expr[T]; }
```

## Typed metadata

`@attribute` is the compiler-owned declaration marker for an ordinary
compile-time metadata type:

```buk
@attribute(targets: [.Field])
export struct Field
{
    Option[StringView] Rename = .None;
    bool Ignore = false;
}

export struct User
{
    @Json.Field(Rename: .Some("user_name"))
    String Name;
}

@attribute(targets: [.Variant])
export struct Tag { u32 Value; }

export union Event
{
    @Wire.Tag(Value: 1)
    Connected,

    @Wire.Tag(Value: 2)
    Data(Bytes),
}
```

The nonempty `targets` value is a frozen list of the compiler-known `.Type`,
`.Field`, `.Variant`, `.Function`, `.Interface`, `.Conformance`, `.Const`, `.Static`,
and `.TypeAlias` cases. The metadata type is a non-generic struct whose fields
and ordinary const/noeffect/noalloc defaults define its typed payload. The fully
defaulted value must be structurally stage-stable. Unknown, duplicate, missing,
wrong-typed, unstable, or wrong-target arguments diagnose at the application.

One exact metadata type may occur at most once on a target. Buk has no
repeatable-attribute mode; a list-valued payload expresses multiplicity when a
real domain needs it. Attaching metadata stores no runtime bytes, invokes no
code, starts no expansion, and emits no reflection table. Compiler structural
attributes such as `@repr`, `@derive`, `@cleanup`, `@must_drop`, and `@link`
remain closed semantic cases that user metadata cannot redefine.

`HasAttribute[A]()` and `Attribute[A]()` resolve exact metadata type identity
and return the canonical typed value; users never parse tokens or strings.
Every presence/value read is an exact query dependency. Independent metadata
types compose without a universal tag channel:

```buk
module Db;

@attribute(targets: [.Field])
export struct Column
{
    Option[StringView] Name = .None;
}

export struct User
{
    @Json.Field(Rename: .Some("user_name"))
    @Db.Column(Name: .Some("user_name"))
    String Name;
}
```

Imported FFI models and treaties may be declared meta inputs. Stable FFI views
support user-imitable safe-wrapper and export-adapter generators; Clang objects,
compiler IDs, and ABI internals are never exposed. Generated wrappers are
ordinary Buk with no semantic, ownership, borrow, ABI, or projection bypass.

Unicode/globalization table generation is first-party typed-meta dogfood:
declared hashed offline inputs produce deterministic table artifacts, source
maps, and receipts containing UnicodeDataIdentity/GlobalizationDataIdentity.
Static formatting schemas are typed compiler views/builders, never runtime
format strings or native generator plugins.

Pinned TZDB generation is declared/offline/deterministic typed meta work. It
records IANA input bytes/version, parser/generator schema, result hash, source
maps, and TimeZoneDatabaseIdentity. Normal compilation and zone mapping perform
no network access or undeclared host TZDB read.

VariantView exposes tag, declaration-order index, payload fields, typed metadata,
and source anchor. DeclView exposes identity, name, kind, visibility, resolved
typed metadata, generic parameters, source, and public contract. Generic/constraint views
retain normalized types, constructor arity, substitutions, and associated items.

## Typed generation

The output categories are:

- `MetaValue[T]` for a frozen deterministic value;
- `DeclSet` for generated Buk declarations;
- `Expr[T]` for a generated typed expression;
- `ArtifactSet` for content-addressed logical non-code artifacts.

`ArtifactSet` cannot write files; the build graph materializes declared logical
outputs atomically and diagnoses conflicts.

```buk
var declarations = DeclSet.Create();
declarations.Add(quote { conform $(target) to Debug { ... } });

let comparator: Expr[func(User,User): Ordering] = quote
{
    |left, right| left.Id.Compare(right.Id)
};

var artifacts = ArtifactSet.Create();
artifacts.Add(slot: "protocol-manifest", path: "protocol.json", bytes: data);

let query = expand Sql.Prepared[User]("select id, name from users");
expand Binary.GenerateCodec(PacketSchema);
```

DeclSet accepts typed declaration quotations and `FreshName.Create(requested)` identities;
Expr[T] accepts a typed expression quotation whose result satisfies T.
Artifact paths are normalized relative paths under the authorized output root;
absolute, parent-traversal, reserved, duplicate-normalized, and
platform-colliding paths diagnose before materialization.

ConstraintBuilder adds normalized type/constructor/interface requirements.
ConformanceBuilder fixes target, generics, normalized requirements, and typed
member declarations, then emits one declaration into DeclSet. MetaInput names only a
manifest-declared logical input; embedded literals use ordinary byte/text
constants. TargetView reads are individually dependency-tracked.

`expand` is the only insertion boundary:

```buk
expand GenerateProtocol(Schema);
let decoder = expand Binary.Decoder[User]();
```

`quote { ... }` constructs typed declarations or expressions. `$(value)`
splices a contextual name, type, declaration, expression, or value; category
mismatches diagnose before admission. Fresh identities derive from request key,
quotation node, splice path, and local generation identity—never counters or
string prefixes. Provenance distinguishes generator, quote, splice, expansion site,
reflected target, and generated output.

```buk
export meta func GenerateRegistry(ProgramView program): DeclSet
{
    let services = program.Declarations()
        .Filter(|decl| decl.HasAttribute[Service]())
        .Collect[List[_]]();

    var output = DeclSet.Create();
    for service in services { output.Add(BuildService(service)); }
    return output;
}
```

Generation runs in immutable rounds. All requests in a round see the same
pre-round declaration view; results merge atomically. Collisions name both
producers, cycles report request ancestry, and deterministic round limits bound
recursive generation. Uncaught typed meta failure becomes a compile-time
diagnostic, never a runtime edge.

Each meta body is checked against `StageEnvironmentIdentity`, which excludes
its own and future-round generated declarations. Cycle diagnostics show request
ancestry and declaration dependency edges. Typed declaration sets, artifacts,
diagnostics, typed metadata, and map-like staged values canonicalize before identity
while preserving language-visible declared order.

Declared `MetaInput`, embedded content, modeled target facts, and workspace
scope are hashed and audited. Exported meta functions publish verified,
content-addressed typed executables tied to their signature, body, schemas,
authority ceiling, and `MetaExecutableIdentity`. Source maps use separate
`MetaExecutableProvenanceIdentity`; consumers never scan dependency source or
execute native plugins.
