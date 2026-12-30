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

Vyr supports reference objects without a garbage collector. This excerpt
from the [class witness](examples/teensy41-classes/main.vyr) shows a
constructor, instance method and property:

```typescript
class Counter {
    private var count: u32 = 2;
    public readonly var seed: u32 = uninitialized;

    public constructor(initial: u32) {
        this.seed = initial;
        this.count = this.count + initial;
    }

    public function add(delta: u32): void { this.count = this.count + delta; }
    public function[get] total(): u32 { return this.count; }
    public function[set] total(value: u32): void { this.count = value; }
}
```

Inside a method, `new Counter(10)` constructs an object in local storage
by default. An explicit provider selects other storage when needed.
The [allocator witness](examples/teensy41-allocators/README.md)
demonstrates allocator-backed acquisition, replacement and release.

Hardware and memory access remain explicit:

```typescript
var origin = addr Main.values;
var roundtrip: address = (origin as usize) as address;
var mapped: writable Slice<u32> = writable Slice<u32> at roundtrip length 3;

mapped[2] = 34;

var last: view u32 = view u32 at (origin + 8);
```

The slice and ordinary view observe existing storage. Address arithmetic
uses byte offsets. No allocation is implied by forming either binding.

```typescript
var direction: view volatile u32 =
    view volatile u32 at (Gpio7 + DirectionOffset);
```

This binding preserves the volatile access width when the GPIO7 direction
register is read. See the [storage witness](examples/teensy41-storage/main.vyr)
for the surrounding declarations and complete runnable program.

## Compiler status

**v0.4.0 — Object model, allocation and LLVM runtime (M4 developer preview)**

The Vyr V1.0 language specification is defined; the compiler remains an
early-stage implementation and does not yet implement the full specification.

| Implemented for the current subset | Defined in V1, not yet fully implemented |
| --- | --- |
| Primitive types, expressions, control flow and static methods | General voidability and recoverable failure |
| Modules, imports and visibility | Complete panic and defer integration |
| Nominal value types, exact layouts and enums | Compile-time aspects and signals |
| Fixed arrays, slices and inline strings | Native atomics, assembly and broader native interoperation |
| Raw addresses, typed mappings, readonly and volatile access | Full language, ABI and performance verification |
| Classes, constructors, properties and embedded composition | |
| Inheritance, virtual dispatch, interfaces and class metadata | |
| Explicit allocators, storage providers, acquisition, replacement and release | |

The M4 implementation recorded a clean .NET 10 Release build and 499
passing automated tests with LLVM/toolchain checks enabled. Eight
post-migration hardware runs on a physical Teensy 4.1 passed: runtime
arithmetic, classes, dispatch and allocators at both O0 and O2.
The corresponding ELF and HEX artifacts were reproducible. The default
firmware pipeline now uses LLVM compiler-rt builtins 21.1.8 instead of
ARM GCC and libgcc.

These are milestone verification results for the supported witnesses,
not a claim of full V1 or target conformance. Follow the
[development roadmap](ROADMAP.md) for coverage and remaining work.

## Getting started

The compiler is written in C# and runs on .NET 10. It emits textual LLVM IR,
then invokes the external LLVM toolchain and LLD to produce ARM objects,
ELF executables and Intel HEX firmware. The default Teensy build uses
compiler-rt builtins; ARM GCC and libgcc are not required.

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

To run the complete opt-in regression suite after toolchain setup:

```sh
VYR_TEST_TOOLCHAIN=1 dotnet test --solution Vyr.slnx --configuration Release --no-build
```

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
| [Classes](examples/teensy41-classes/README.md) | Constructors, properties and embedded objects |
| [Dispatch](examples/teensy41-dispatch/README.md) | Inheritance, interfaces and polymorphism |
| [Allocators](examples/teensy41-allocators/README.md) | Explicit acquisition, storage providers and polymorphic release |

## Documentation

- [Language specification](LANGUAGE.md) — the normative Vyr V1.0 definition.
- [Compiler architecture](COMPILER.md) — implementation design and engineering decisions.
- [Conformance vectors](CONFORMANCE.md) — specification-derived test coverage.
- [Development roadmap](ROADMAP.md) — implementation milestones and acceptance.
- [Implemented semantics](docs/SEMANTICS.md) — current compiler subset and evidence.
- [Storage](docs/STORAGE.md) and [collections](docs/COLLECTIONS.md) — representation and access details.
- [Classes](docs/CLASSES.md), [dispatch](docs/DISPATCH.md) and [allocators](docs/ALLOCATORS.md) — object model and explicit allocation.
- [Toolchain](docs/TOOLCHAIN.md) — setup, runtime provenance and hardware verification.

## Direction

Vyr is being developed as a foundation for **Raenix**, an embedded real-time
operating system, and the real-time audio software that will run on it.

The compiler remains independent of Raenix. The minimal Teensy platform
provided here is a reference firmware and verification environment, not
an operating system dependency.

The next compiler work package, C-013, addresses general voidability,
recoverable failure, panic and defer. Subsequent work covers compile-time
aspects and signals, native hardware operations, and full V1 conformance.
Future development will also focus on editor integration and additional
hardware targets.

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
