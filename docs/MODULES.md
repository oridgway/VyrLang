# Modules and imports

C-006 implements discovery and binding for the supported procedural
declarations. Each participating source file has one declaration scope.
The compiler emits one LLVM module for the compilation.

## Project configuration

`sources` lists selected .vyr files. `sourceRoots` maps logical names to
physical directories. Both resolve relative to the manifest directory
unless absolute.

```json
{
    "sources": ["main.vyr", "worker.vyr"],
    "sourceRoots": {
        "App": ".",
        "Lib": "../shared"
    },
    "output": "Check"
}
```

`import { Counter as Shared } from "Lib/counter.vyr";` binds the exported
`Counter` declaration to the local name `Shared`. Logical root names
use the ASCII identifier form and can spell keywords. Each registration
must name an existing accessible directory. Import root names and path
components are case-sensitive, and the path must include the explicit
`.vyr` suffix. Register `Core` explicitly if the project uses it.

`vyrc build --config path/to/vyr.config.json` selects the listed sources.
`vyrc build input.vyr` selects an explicit source. An explicit input
overrides manifest sources and retains the remaining project settings.
Discovery follows explicit imports from the selected files.

## Resolution and binding

`ModulePathResolver` validates decoded imports and resolves physical
components in order. It compares directory entries ordinally for exact
spelling, including on case-insensitive filesystems. Link targets are
walked before the remaining suffix, with active-link cycle detection.
A relative target crossing the canonical root or an absolute target
outside it fails before resolving further components, including when a
later link would re-enter the root. These checks operate on the source
tree seen during compilation.

The canonical path keys discovery and identity. In-root links and
overlapping roots can resolve to the same source. Hard links and identical
file contents at distinct canonical paths remain separate. A queue
discovers all imports, including unused ones, and permits circular imports
between distinct sources. Direct self-imports are rejected after
canonicalization. Import failures identify the importing literal when
available. UTF-8 and parse diagnostics retain the defining source path.

The binder collects declarations and explicit exports before inserting
import aliases. Only the target module's own exports can be imported.
Aliased names retain the original symbols. An alias is immutable, and
access through it preserves the original member's permissions. Public
contracts in this subset resolve to globally available built-in types
and callable signatures of those types. C-007 extends contracts to exported [nominal types](COMPOSITES.md).
Failure and aspect contracts remain deferred.

The constant pass orders module and class initializers by value dependency,
including references in statically skipped operands. It rejects cycles and
enforces same-module declaration-before-use. Imported constants count as
declared at the import. Static initialization, assertions and ordinary
method bodies follow. Cross-module calls can be mutually recursive;
required-inline cycles use the original method symbols for validation.

Multi-module LLVM names use canonical-path order to assign module
prefixes. Single-module emission retains its earlier naming. Aliases share
static storage and method symbols. Entry and panic adapters are selected
from the unique canonical declarations. `CompilationDriver.BuildProjectAsync`
accepts manifest settings. `SourceBuildResult.Semantics.Modules` exposes
participating syntax trees and resolved import edges.

## Verification and conformance

The clean Release build passed with zero warnings or errors. All 302 xUnit
cases passed with the pinned LLVM and firmware probes enabled, including
56 new cases and the existing C-004 and C-005 witnesses. The sandbox blocked
the opt-in `dotnet test` named pipe, so the built xUnit executable ran
directly.

The [module firmware guide](../examples/teensy41-modules/README.md) builds
O0 and O2 ARM objects and ELF/HEX images. Both ELF images had no undefined
dependencies. The tests inspect mandatory cross-module inlining, callable
invocation and hard-float attributes. The host-retargeted source passed
at both levels. Physical execution of both images is now user-confirmed;
see the hardware acceptance record below.

| Vectors | C-006 evidence |
|---|---|
| MOD-01–04, 07–10, 17–19 | Empty and independent module scopes, explicit imports, private helpers, alias collisions, non-transitivity, unused-import validation and contextual names. Import syntax also uses the C-003 regressions. |
| MOD-05 | Named class and constant export; rejection of alias re-export. Error exports are deferred. |
| MOD-06, AUD-08.018 | Supported contracts use built-in types. User-defined nominal, failure and aspect contract cases are deferred. |
| MOD-11–15, AUD-08.015–017 | Exact decoded paths, registered roots, overlapping roots, Linux links and containment, hard-link distinction and legal circular imports. |
| MOD-16, 22 | Inheritance, aggregate representation and aspect cases are deferred. Constant cycles are covered by MOD-20. |
| MOD-20–21 | Imported initializers, same-module order, cycles through skipped constant branches, and static field access through immutable aliases. |
| MOD-23–24 | Shared static storage and unique entry/panic declarations through aliases. Signal, allocator, composite and other unsupported declaration categories remain deferred. |

## Hardware acceptance — C-006

On 29 December 2026, the user reported the orange pin 13 LED was lit
for both the O0 and O2 multi-module witness images on a physical
Teensy 4.1. The board startup illuminates this success indicator after
the generated Vyr entry returns zero.

| Optimisation | Host execution and ARM artifact checks | Physical witness |
|---|---|---|
| O0 | Passed | User-confirmed pass |
| O2 | Passed | User-confirmed pass |

The witness checks imported constants, aliases under overlapping logical
roots sharing canonical static storage, static accessors, indirect
cross-module invocation, mandatory cross-module inlining, mutual recursion
through a legal import cycle and distinct same-named module declarations.

**C-006 physical smoke acceptance is complete.** This is evidence of
successful execution of the witness as a whole, not exhaustive
module-resolution, instruction-level or native ABI conformance.
The deferred coverage listed above remains assigned to later phases.
The recorded 302 passing automated cases are unchanged; no additional
automated test run is claimed.

See the [semantic implementation and hardware record](SEMANTICS.md#hardware-acceptance--c-006)
and [roadmap](../ROADMAP.md#c-006-physical-hardware-acceptance).
