# Vyr

Vyr is a native systems programming language with TypeScript-inspired readability, explicit storage and deterministic execution. Its first implementation targets freestanding embedded development on Teensy 4.1 (Arm Cortex-M7), with Raenix RTOS and Musique as motivating applications.

The compiler, `vyrc`, is implemented in C#/.NET 10. It emits textual LLVM IR and uses external LLVM tools for native code generation and linking.

## Status

Vyr language specification V1.0 is ratified. Compiler architecture (C-000) is accepted. The C-001D driver can build a Teensy 4.1 smoke image from handwritten LLVM IR. The `vyrc doctor` command checks the initial target and toolchain. Vyr source compilation is still planned. The tool version is 0.1.0, separate from the language specification version.

## Prerequisites

- .NET 10 SDK, pinned to 10.0.115 in `global.json`. Install that SDK or deliberately update the pin once a different installed SDK is agreed and verified.
- Git (for version control).
- Internet access for initial NuGet restore.

The driver and opt-in toolchain tests use external LLVM 21.1.8 and ARM libgcc 15.2.0. See [toolchain setup and configuration](docs/TOOLCHAIN.md#7-driver-foundations--c-001c). The default managed tests run without these external tools.

## Build and test

From the repository root:

```sh
dotnet --version
dotnet restore Vyr.slnx
dotnet build Vyr.slnx
dotnet test Vyr.slnx
dotnet run --project src/Vyr.Cli -- --version
dotnet run --project src/Vyr.Cli -- --help
dotnet run --project src/Vyr.Cli -- doctor
VYR_TEST_TOOLCHAIN=1 dotnet test --solution Vyr.slnx
```

The opt-in host-side probes compile fixtures at O0 and O2, inspect the ARM objects and check relocatable helper resolution.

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

Build and manually flash the [Teensy 4.1 smoke harness](platforms/teensy41/README.md). Physical verification is pending.
