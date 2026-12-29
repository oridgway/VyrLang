# Vyr

Vyr is a native systems programming language with TypeScript-inspired readability, explicit storage and deterministic execution. Its first implementation targets freestanding embedded development on Teensy 4.1 (Arm Cortex-M7), with Raenix RTOS and Musique as motivating applications.

The compiler, `vyrc`, is implemented in C#/.NET 10. It emits textual LLVM IR and uses external LLVM tools for native code generation and linking.

## Status

Vyr language specification V1.0 is ratified. Compiler architecture (C-000) is accepted. C-001 is complete. The driver reproducibly builds a Teensy 4.1 smoke image from handwritten LLVM IR, and the user confirmed O2 smoke execution on a physical board. The `vyrc doctor` command checks the initial target and toolchain. The compiler library now includes source decoding, lexical analysis, and a tooling-ready syntax tree. C-006 compiles the procedural subset across explicitly imported modules to ARM objects and linked Teensy firmware. The user confirmed physical execution of the C-004 through C-006 witnesses. C-007 adds composite types, exact layouts and enums. The C-007 witness passed host execution and ARM artifact checks at O0 and O2. Physical C-007 verification is pending. The tool version is 0.1.0, separate from the language specification version.

## Prerequisites

- .NET 10 SDK, pinned to 10.0.115 in `global.json`. Install that SDK or deliberately update the pin once a different installed SDK is agreed and verified.
- Git (for version control).
- Internet access for initial NuGet restore.

The driver and opt-in toolchain tests use external LLVM 21.1.8 and ARM libgcc 15.2.0. See [toolchain setup and configuration](docs/TOOLCHAIN.md#7-driver-foundations--c-001c). The default managed tests run without these external tools.

## Build and test

From the repository root:

```sh
dotnet --version
dotnet clean Vyr.slnx --configuration Release
dotnet build Vyr.slnx --configuration Release
dotnet test --solution Vyr.slnx --configuration Release --no-build
dotnet run --project src/Vyr.Cli -- --version
dotnet run --project src/Vyr.Cli -- --help
dotnet run --project src/Vyr.Cli -- doctor
VYR_TEST_TOOLCHAIN=1 dotnet test --solution Vyr.slnx --configuration Release --no-build
```

C-001 acceptance passed 18 default managed cases and all 24 cases with the LLVM and firmware probes enabled. The probes cover O0/O2 ARM objects, helper linkage, and final ELF/HEX structure. [Acceptance record](docs/TOOLCHAIN.md#9-acceptance--c-001e)

## Repository structure

```text
Vyr/
├── src/
│   ├── Vyr.Compiler/       Reusable compiler library
│   └── Vyr.Cli/            vyrc command-line application
├── tests/
│   └── Vyr.Tests/          xUnit test project
├── .github/workflows/      Host-side CI
├── Vyr.slnx
├── Directory.Build.props
└── global.json
```

Additional directories for fixtures, platform harnesses, examples and benchmarks will be introduced when needed.

## Development documents

- [LANGUAGE.md](LANGUAGE.md) — authoritative Vyr V1.0 language specification.
- [CONFORMANCE.md](CONFORMANCE.md) — derived conformance vectors.
- [COMPILER.md](COMPILER.md) — accepted architecture and implementation constraints.
- [ROADMAP.md](ROADMAP.md) — implementation phases and acceptance criteria.
- [AGENTS.md](AGENTS.md) — instructions for development agents.

Language semantics may not be changed to simplify implementation. Report specification ambiguities for explicit resolution.

## Next steps

The [C-005 firmware guide](examples/teensy41-procedural/README.md) has build and flash commands for the procedural witness. The [source compilation guide](docs/SEMANTICS.md) lists the supported subset and verification results. The [syntax analysis notes](docs/PARSING.md) document the parser and its integration contract. The [Teensy 4.1 smoke guide](platforms/teensy41/README.md) records the hardware observation and manual build and flash steps.

The [module guide](docs/MODULES.md) describes C-006 logical source roots and multi-module compilation. The [C-006 witness guide](examples/teensy41-modules/README.md) gives build and flash commands for both images.

The [composite guide](docs/COMPOSITES.md) records C-007 representation and verification. The [C-007 witness](examples/teensy41-composites/README.md) gives commands for both firmware images.
