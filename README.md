# Vyr

**A native systems programming language for embedded software.**

Vyr brings the readability of TypeScript-inspired syntax to low-level systems
programming. It is designed for direct hardware access, explicit memory
management and predictable execution without a garbage collector, virtual
machine or JavaScript runtime.

Its initial focus is freestanding firmware, real-time operating systems and
audio DSP on microcontrollers. The first hardware target is the Teensy 4.1
(NXP i.MX RT1062, Arm Cortex-M7).

## Why Vyr?

- **Readable by design.** Familiar syntax, explicit types and clear access
  semantics without giving up control over machine-level representation.
- **Native from the start.** Vyr compiles to LLVM IR and native machine code,
  not bytecode. Firmware does not depend on the .NET runtime.
- **Explicit memory semantics.** Distinct raw addresses, observational and
  writable storage bindings, predictable value representations, and explicit
  storage placement. No hidden garbage collection.
- **Hardware-aware.** Exact data layouts, volatile memory access, aligned
  storage, linker addresses and support for freestanding firmware.
- **Designed for real systems.** The V1 specification defines an object model,
  explicit storage providers and allocators, compile-time aspects, and hardware
  operations with the intent of supporting real-time kernels and DSP applications.
- **Tooling-friendly foundations.** A reusable compiler library, immutable
  source and syntax structures, and source-located diagnostics provide a
  foundation for future editor integration and language-server support.

Vyr is a separate language, not a TypeScript dialect or JavaScript
implementation. It aims to combine approachable syntax with the control
expected in systems software.

## A taste of Vyr

The following is an excerpt from the storage witness, running on the
Teensy 4.1. It demonstrates explicit aliasing of existing typed storage:

```typescript
var origin = addr Main.values;
var roundtrip: address = (origin as usize) as address;
var mapped: writable Slice<u32> = writable Slice<u32> at roundtrip length 3;

mapped[2] = 34;

var last: view u32 = view u32 at (origin + 8);
```

The slice and ordinary view observe existing storage. Address arithmetic
uses byte offsets. No allocation is implied by forming either binding.

Hardware access is similarly explicit:

```typescript
var direction: view volatile u32 =
    view volatile u32 at (Gpio7 + DirectionOffset);
```

This excerpt reads the actual GPIO7 direction register when the binding
is used, preserving the volatile access width. The surrounding declarations,
startup prerequisites and complete runnable program are in the
[storage witness](examples/teensy41-storage/main.vyr).

## Compiler status

**v0.3.0 — Core language and memory operations (M3 developer preview)**

The Vyr V1.0 language specification is defined; the compiler is still under
active development and does not yet implement the full specification.

| Implemented in the current procedural subset | Defined in V1, not yet fully implemented |
| --- | --- |
| Primitive types, expressions and control flow | Instance classes, constructors and embedded objects |
| Static classes, methods, properties and callable references | Inheritance, interfaces and dynamic dispatch |
| Modules, imports and visibility | Allocators, acquisition, replacement and release |
| Nominal value types, exact layouts and enums | Complete voidability, recoverable failure and defer |
| Fixed arrays, slices and inline strings | Compile-time aspects and signals |
| Raw addresses, typed bindings and explicit memory mappings | Native atomics, assembly and broader native interoperation |
| Readonly and volatile access, alignment and static storage | Full language, ABI and performance verification |

The M3 implementation recorded a clean .NET 10 Release build and 400
passing automated tests with LLVM/toolchain checks enabled. Native ARM
artifacts were inspected, and source-authored firmware witnesses have
been verified on physical Teensy 4.1 hardware, including storage operations
at O0 and O2 after a platform startup correction. These are milestone
verification results, not a claim of complete target conformance.

Follow the [development roadmap](ROADMAP.md) for current milestones and
verification evidence.

## Getting started

The compiler is written in C# and runs on .NET 10. It emits textual LLVM IR,
then invokes the external LLVM toolchain and linker to produce ARM objects,
ELF executables and Intel HEX firmware.

The reference development environment is Fedora 43 with:

- .NET SDK 10.0.115 (see [global.json](global.json)).
- LLVM, Clang and LLD 21.1.8.
- LLVM compiler-rt builtins 21.1.8 for Teensy 4.1, built with the setup script below.
- `teensy_loader_cli` for flashing the reference board.

See the [toolchain guide](docs/TOOLCHAIN.md) for target settings and
runtime archive discovery.

```sh
git clone https://github.com/oridgway/VyrLang.git
cd VyrLang

dotnet restore
dotnet build Vyr.slnx --configuration Release
dotnet test --configuration Release
```

Install the per-user builtins archive and check the toolchain.

```sh
./scripts/setup-compiler-rt.sh
dotnet run --project src/Vyr.Cli --configuration Release --no-build -- doctor
```

Build the storage witness with the validated toolchain.

```sh
dotnet run --project src/Vyr.Cli --configuration Release --no-build -- build \
  --config examples/teensy41-storage/vyr.O2.json
```

The compiler reports the artifact directory containing the generated IR,
object code, linked ELF and firmware HEX. The
[storage witness guide](examples/teensy41-storage/README.md) includes
commands for both optimisation levels and physical flashing.

## Examples

| Example | Demonstrates |
| --- | --- |
| [Runtime witness](examples/teensy41-runtime/README.md) | Signed and unsigned 64-bit division and remainder on Teensy 4.1 |
| [First native program](examples/teensy41-first/main.vyr) | Primitive arithmetic, source entry and panic |
| [Procedural firmware](examples/teensy41-procedural/README.md) | Control flow, static methods and callable references |
| [Modules](examples/teensy41-modules/README.md) | Imports and cross-module resolution |
| [Composite data](examples/teensy41-composites/README.md) | Types, layouts, enums and representation |
| [Collections](examples/teensy41-collections/README.md) | Arrays, slices and strings |
| [Storage and hardware access](examples/teensy41-storage/README.md) | Addresses, bindings, mappings and volatile operations |

## Documentation

- [Language specification](LANGUAGE.md) — the normative Vyr V1.0 definition.
- [Compiler architecture](COMPILER.md) — implementation design and engineering decisions.
- [Conformance vectors](CONFORMANCE.md) — specification-derived test coverage.
- [Development roadmap](ROADMAP.md) — implementation milestones and acceptance.
- [Implemented semantics](docs/SEMANTICS.md) — current compiler subset and evidence.
- [Storage](docs/STORAGE.md) and [collections](docs/COLLECTIONS.md) — representation and access details.

## Direction

Vyr is being developed as a foundation for **Raenix**, an embedded real-time
operating system, and the real-time audio software that will run on it.

The compiler remains independent of Raenix. The minimal Teensy platform
provided here is a reference firmware and verification environment, not
an operating system dependency.

The next compiler milestone introduces instance classes, constructors,
embedded composition, polymorphism and explicit allocation. Future releases
will expand the implementation toward full V1 conformance.

---

Vyr is an early-stage language implementation. Expect compiler changes and
incomplete feature coverage until the V1 compiler release.


## Licence

Vyr-owned compiler, CLI, tests, specifications, documentation, examples and
reference platform material are licensed under the Apache License, Version 2.0
(`Apache-2.0`). Copyright 2026 Oliver Ridgway for material he owns. See the
[licence](LICENSE), [NOTICE](NOTICE) and [third-party notices](THIRD-PARTY-NOTICES.md).

Independently authored applications retain their own licensing. When distributing
firmware, check the terms of the platform code, runtime and any other material
included in the image. See the [firmware redistribution guide](docs/TOOLCHAIN.md#runtime-and-firmware-redistribution).
