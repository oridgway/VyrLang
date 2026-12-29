# Vyr

Vyr is a native systems programming language with TypeScript-inspired readability, explicit storage and deterministic execution. Its first implementation targets freestanding embedded development on Teensy 4.1 (Arm Cortex-M7), with Raenix RTOS and Musique as motivating applications.

The compiler, `vyrc`, is implemented in C#/.NET 10. It emits textual LLVM IR and uses external LLVM tools for native code generation and linking.

## Status

Vyr language specification V1.0 is ratified. Compiler architecture (C-000) is accepted. This repository is an initial C-001A scaffold: the compiler and CLI projects, test project and development configuration exist; source compilation is **not implemented yet**. The scaffold version is 0.1.0, separate from the language specification version.

## Prerequisites

- .NET 10 SDK, pinned to 10.0.405 in `global.json`. Install that SDK or deliberately update the pin once a different installed SDK is agreed and verified.
- Git (for version control).
- Internet access for initial NuGet restore.

LLVM is not required for the initial managed scaffold. Its executable versions, paths and Cortex-M7 toolchain configuration will be selected and validated in C-001B. No LLVMSharp or managed LLVM binding is required.

## Build and test

From the repository root:

```sh
dotnet --version
dotnet restore Vyr.slnx
dotnet build Vyr.slnx
dotnet test Vyr.slnx
dotnet run --project src/Vyr.Cli -- --version
dotnet run --project src/Vyr.Cli -- --help
```

At this stage the only tests are compiler-library wiring smoke tests. Successful execution of these tests does not establish Vyr language or target conformance.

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

Complete C-001A by building and running the scaffold on the development host, then validate the pinned external LLVM toolchain and target smoke harness. No compiler feature or hardware verification is claimed yet.
