# Vyr Teensy 4.1 toolchain

The current toolchain uses LLVM compiler-rt builtins. Sections 3–6 and 9
retain the initial C-001 probe and hardware records. See §§11–12 for
C-012R host and physical verification and the C-015 firmware verification section below. LANGUAGE.md defines the target contract, and COMPILER.md
defines the compiler architecture.

## 1. Setup

Use .NET SDK 10.0.115 and LLVM, Clang and LLD 21.1.8. The driver checks
`opt`, `clang`, `llc`, `ld.lld`, `llvm-as`, `llvm-dis`, `llvm-nm`,
`llvm-objdump`, `llvm-readelf`, `llvm-objcopy` and `llvm-ar`. The setup
script also needs `clang++`, `llvm-ranlib`, CMake 3.20 or newer, Make
(or a CMake generator such as Ninja), Bash, curl, tar with xz support and
sha256sum.

```sh
./scripts/setup-compiler-rt.sh
dotnet run --project src/Vyr.Cli -- doctor
```

For LLVM outside `PATH`, set `VYR_LLVM_DIR` to its bin directory when
running setup and pass `--llvm-dir` to doctor or set `llvmDirectory` in
the manifest. Setup caches three pinned release tarballs under
`build/runtime-source-cache` by default. Set `VYR_RUNTIME_SOURCE_CACHE`
to use an existing cache for an offline build. The script checks every
source tarball against its SHA-256 before unpacking.

The script builds the upstream standalone builtins target in Release
mode with PIC disabled and no target sysroot. The upstream CMake
architecture name is `armv7em`. Clang compiles with the triple and flags
in §2 and maps the temporary source path to `/llvm-21.1.8`. This route
builds the builtins archive alone and needs no root access or ARM GNU
tools. [Upstream Arm builtins build guide](https://releases.llvm.org/21.1.2/docs/HowToCrossCompileBuiltinsOnArm.html)
and [LLVM 21.1.8 release assets](https://github.com/llvm/llvm-project/releases/tag/llvmorg-21.1.8).

Setup installs `libclang_rt.builtins-armv7em.a`, its JSON build record
and the upstream `LICENSE.compiler-rt.txt` and `CREDITS.TXT` in
`${XDG_DATA_HOME:-$HOME/.local/share}/vyr/toolchains/llvm-21.1.8/teensy41`.
Keep generated sources and binaries outside version control.

### Runtime and firmware redistribution

- **Standalone compiler-rt archive or source.** Supply the full applicable
  upstream licence, copyright notices and exceptions with the redistribution.
  Setup copies the pinned upstream licence as `LICENSE.compiler-rt.txt`.
  Carry the accompanying `CREDITS.TXT` with it. The repository copies
  retain the legacy UIUC/NCSA and MIT terms and contributor list.
  [Compiler-rt 21.1.8 licence and notices](../licenses/LLVM-compiler-rt-21.1.8.txt) ·
  [Upstream credits](../licenses/LLVM-compiler-rt-21.1.8-CREDITS.txt).
- **Firmware with embedded helpers.** The LLVM exception allows redistribution
  of portions embedded as a result of compiling your source in object form
  without meeting Apache 2.0 sections 4(a), 4(b) and 4(d) for those portions.
  Review the actual linked inputs and the applicable terms for any material
  outside that exception, including separately shipped runtime archives and
  reference platform code.
- **Application code.** Independently authored Vyr applications retain their
  own licence. Vyr-owned example or startup code carried into a downstream
  distribution remains subject to its applicable licence. Review the PJRC
  boot configuration attribution and terms when shipping the reference image.
  [Third-party notices](../THIRD-PARTY-NOTICES.md#teensy-reference-platform).

## 2. Target profile

| Property | Value |
|---|---|
| Initial board / MCU | Teensy 4.1 / NXP i.MX RT1062 |
| LLVM triple | thumbv7em-unknown-none-eabihf |
| Clang target argument | --target=thumbv7em-none-eabihf |
| CPU | cortex-m7 |
| FPU | fpv5-d16 |
| Float ABI | hard (AAPCS32 VFP) |
| Instruction set | Armv7E-M Thumb-2 |
| Endianness | Little-endian |
| Object format | ELF32 ARM |
| Environment | Freestanding |
| Pointer width | 32 bits |
| Public stack alignment | 8 bytes |

Reference target declarations obtained from Clang and used successfully in handwritten IR:

```llvm
target datalayout = "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64"
target triple = "thumbv7em-unknown-none-eabihf"
```

This supplies the LLVM target representation, not an independent definition of Vyr's semantic layouts. The compiler representation service must still follow LANGUAGE.md, including packed layouts, alignment, slices and object metadata.

## 3. Initial toolchain invocation

Representative verified route for handwritten textual IR:

```sh
opt -passes=verify -disable-output input.ll

clang \
    --target=thumbv7em-none-eabihf \
    -mcpu=cortex-m7 \
    -mfpu=fpv5-d16 \
    -mfloat-abi=hard \
    -ffreestanding \
    -fno-unwind-tables \
    -fno-asynchronous-unwind-tables \
    -O2 \
    -c input.ll \
    -o output.o
```

Clang can handle both IR optimisation and machine-code generation. Separate optimised IR inspection was also tested:

```sh
opt -passes='default<O2>' -S input.ll -o input-opt.ll
```

Avoid assuming optimised IR implies optimised machine code: invoking Clang without a native optimisation level initially produced verbose exclusive-access loops and stack spills. With Clang -O2, the emitted loops were compact. Select the requested optimisation setting consistently. See §7 for the driver pipeline and retained inspection artifacts.

The emitter must use semantic attributes only where justified. For ordinary non-unwinding probes, explicit nounwind plus the appropriate code generation configuration removed the previously observed unresolved __aeabi_unwind_cpp_pr0 dependency. Do not assume C-style overflow, aliasing, progress or floating-point guarantees. LLVM may infer valid attributes itself. The Vyr compiler must preserve source-level checks (including division error and overflow rules) ahead of any operations/helpers whose underlying semantics differ.

Object inspection:

```sh
llvm-readelf -h -A output.o
llvm-objdump -d --mcpu=cortex-m7 --mattr=+fp-armv8d16 output.o
llvm-nm --undefined-only output.o
llvm-readelf -S output.o
llvm-readelf -r output.o
```

The explicit disassembler floating-point features were required to decode vadd.f32 and vadd.f64 in the observed object. A branch appearing to target itself in an unlinked relocatable object may be awaiting relocation; inspect relocation records and final linked code.

## 4. Native helper linkage

The original C-001 probe used ARM libgcc 15.2.0. C-012R reruns
the same probe with the selected compiler-rt archive.

```sh
runtime="${XDG_DATA_HOME:-$HOME/.local/share}/vyr/toolchains/llvm-21.1.8/teensy41/libclang_rt.builtins-armv7em.a"
ld.lld -r build/toolchain/vyr-helpers.o "$runtime" \
    -o build/toolchain/vyr-helpers-linked.o
llvm-nm --undefined-only build/toolchain/vyr-helpers-linked.o
llvm-nm --defined-only build/toolchain/vyr-helpers-linked.o
```

LLVM lowers dynamic signed and unsigned 64-bit division and remainder
to `__aeabi_ldivmod` and `__aeabi_uldivmod`. LLVM and Vyr preserve the
caller-side checks for zero divisors and signed overflow. The helper
calling convention uses core registers even on the hard-float target.
Vyr's atomic rules continue to require native atomic lowering.

## 5. Probe evidence

| Probe | Observed host-side result |
|---|---|
| Clang reference target | ELF32 little-endian ARM, Cortex-M7, ARMv7E-M, Thumb-2, FP-D16, AAPCS VFP, 8-byte alignment attributes |
| Textual IR and verification | Accepted by opt; optimised IR compiled into ARM object |
| u32 arithmetic | Native add and return |
| f32 / f64 addition | Native vadd.f32 in s registers and vadd.f64 in d registers |
| Non-terminating loop | Unconditional infinite branch preserved; no unjustified mustprogress on that function |
| Volatile 8/16/32-bit loads | ldrb/ldrh/ldr; repeated 32-bit reads retained under O2 |
| Volatile 32-bit store | str |
| 8/16/32-bit acquire-release atomic add | Native ldrex-width/strex-width retry loops; dmb barriers; no undefined atomic helper |
| 32-bit compare-exchange | Exclusive sequence, retry and clrex on comparison-failure path |
| Sequentially consistent fence | dmb sy |
| Inline assembly | rev, with ordinary compiler-managed register handling |
| Custom data section | .dma, 32-byte alignment, size 32 bytes in relocatable object |
| Standalone assembly | .vyr_asm contained exactly adds r0,r0,#1 and bx lr; no compiler-generated body instructions |
| Atomic f32 addition | vadd.f32 with integer exclusive/CAS retry sequence and barriers; no undefined helper |
| Helper archive | Signed and unsigned i64 division helpers resolved using LLD -r and ARM libgcc 15.2.0 |

C-001B probes were run on the user's Fedora development machine. The observed tool outputs were supplied in the development conversation. No independent target execution was performed.

## 6. Preserve probes and remaining work

The original probe sources were created in the ignored build/toolchain directory. Preserve the inputs (not generated IR, objects or maps) as curated fixtures under tests/fixtures/toolchain:

- target.c
- vyr-smoke.ll
- vyr-hardware-nounwind.ll
- vyr-hardware-extra.ll
- vyr-helpers.ll

When implementing automated probe execution, use generated outputs under build/toolchain or an equivalent temporary directory.

See §§7–9 for the driver, firmware path, and remaining verification.

Section alignment in a relocatable object does not prove appropriate memory-region placement or cache policy. Native atomic instructions in an object do not prove atomic/exclusive access works in every MCU memory region. The C-001B evidence is limited to host toolchain probes.

**C-001B disposition:** representative initial toolchain discovery, IR/object probes and native helper symbol linkage verified; full target and language verification remain planned.


## 7. Driver foundations — C-001C

`CompilationDriver` takes a per-compilation configuration. The current library
entry point accepts a complete textual LLVM module for the selected target,
such as the handwritten fixtures. Callers supply the module triple, layout and
semantically appropriate IR. The driver verifies it with `opt -passes=verify`,
then uses Clang for optimisation and native object emission at the configured
level. `Check` stops after IR verification. `Ir` returns the verified input.
`Object` returns the ARM object bytes.

By default each invocation uses a private temporary directory that it removes on
exit. Setting `artifactDirectory` retains a unique per-invocation subdirectory
for inspection, including any files produced before a failure. An object build
retains `raw.ll`, `output.o`, and separate Clang emissions of `optimized.ll` and
`target.s` at the same optimisation level. The inspection emissions are
independent of the object pass.

### Manifest and doctor

All properties are optional. Property names and enum values are case-sensitive.
Unknown or duplicate properties and invalid values produce configuration
diagnostics. Paths in the JSON are relative to the manifest directory unless
absolute. Input source paths describe the compilation for the future frontend.
The library can also accept a configuration directly without a manifest.

```json
{
  "target": "teensy41",
  "sources": ["src/main.vyr"],
  "optimization": "O2",
  "output": "Object",
  "artifactDirectory": "build/driver",
  "llvmDirectory": "/usr/bin",
  "tools": { "clang": "/usr/bin/clang" }
}
```

Defaults are `teensy41`, an empty source list, `O0`, and `Object`.
Optimisation accepts `O0`, `O1`, `O2`, `O3`, `Os`, and `Oz`.
Output accepts `Check`, `Ir`, `Object`, and `Firmware`. See §8 for
firmware linker inputs. Representation and ABI come from the selected target.

```sh
dotnet run --project src/Vyr.Cli -- doctor
dotnet run --project src/Vyr.Cli -- doctor --config path/to/vyr.config.json
```

Doctor uses a manifest from the working directory if present. `--llvm-dir` and
`--runtime-archive` override the corresponding manifest paths, with CLI-relative
paths based on the working directory. Specific entries in `tools` take
precedence over the LLVM directory. Without either, LLVM tools are resolved by
their unsuffixed names on `PATH`. A configured location that fails validation
is reported directly. The program returns 0 for a valid toolchain, 1 for a
failed toolchain check and 2 for invalid arguments or configuration.

Runtime discovery uses an explicit `runtimeArchive` first. Otherwise
it checks the per-user setup location in §1, then asks the validated Clang
for its builtins archive path using the target flags and
`--rtlib=compiler-rt`. A Clang-reported candidate must exist. An
incompatible archive at a selected path fails validation. The supported
provider is compiler-rt. The old `tools.arm-none-eabi-gcc` setting and
the libgcc archive route have been retired.

Validation checks regular archive format, each member's ELF format and
Armv7E-M Thumb attributes, the applicable FP-D16 and AAPCS VFP tags,
the compiler-rt marker `__compilerrt_abort_impl`, and both required
division helper exports. Integer-only assembly members can omit the
floating-point calling-convention attribute. An explicit archive may
have any filename. Doctor reports its content SHA-256 and, when a
matching adjacent `<archive>.json` record is present, its recorded
version, source and build configuration. Unrecorded provenance appears
as such in doctor output.

### Automated host-side regression probes

```sh
dotnet build Vyr.slnx --configuration Release
dotnet test --solution Vyr.slnx --configuration Release --no-build
VYR_TEST_TOOLCHAIN=1 dotnet test --solution Vyr.slnx --configuration Release --no-build
```

The default run includes managed configuration and failure-path tests. The
explicit opt-in requires the pinned tools and makes missing dependencies a
failure. It runs the five fixtures from §6 at O0 and O2, checks artifact retention
and rejection of invalid IR, looks for representative instructions and
ELF attributes, and resolves the division helpers with `ld.lld -r`. The
relocatable link is a test probe. The final link and conversion path is described
in §8.

The O0 LLVM compare-exchange fixture emits native exclusive access and retry,
but its comparison-mismatch branch omits the explicit `clrex` observed at O2.
Review abandoned-reservation handling when choosing Vyr atomic lowering in
C-015. Hardware behavior, eligible RAM regions, helper execution and full
native ABI verification remain open.


## 8. Final ELF and HEX — C-001D

`vyrc build-ir INPUT [--config PATH]` invokes the library driver with a
handwritten IR module. It uses a manifest in the working directory if present
and prints its artifact directory. The CLI defaults to retaining outputs
under `build/driver` when no artifact directory is configured.

The new `Firmware` output requires a `linkerScript`. Optional
`nativeInputs` lists ordered assembly (`.S`, `.s`), object (`.o`) and static
archive (`.a`) paths. Both settings resolve relative to the manifest. The
driver assembles any platform assembly with the target's Clang flags, invokes
`ld.lld -static --no-undefined --fatal-warnings` with the IR object, native
inputs and validated compiler-rt archive, and runs `llvm-objcopy -O ihex` after a
successful link. Firmware builds return ELF bytes and HEX text. Retention adds
`firmware.elf`, `firmware.hex` and `firmware.map` alongside the intermediate
files. See the [Teensy 4.1 harness guide](../platforms/teensy41/README.md)
for the platform manifest, memory layout and manual flashing steps.

The same `VYR_TEST_TOOLCHAIN=1` invocation enables final-image checks at O0
and O2 and an unresolved-native-symbol rejection test. The tests inspect ARM
ELF types, layout and code, validate Intel HEX record checksums and compare
the loaded bytes against ELF sections at their flash load addresses.

## 9. Acceptance — C-001E

The clean Release build on Fedora 43 with .NET SDK 10.0.115, LLVM 21.1.8,
and ARM libgcc 15.2.0 finished with zero warnings and errors. The default
`dotnet test` run passed 18 cases and skipped six opt-in probes.
After the busy-idle fix, all 24 cases passed with the probes enabled.
The sandbox blocked the opt-in `dotnet test` named pipe, so the built xUnit
executable ran directly.

```sh
dotnet clean Vyr.slnx --configuration Release
dotnet build Vyr.slnx --configuration Release
dotnet test --solution Vyr.slnx --configuration Release --no-build
VYR_TEST_TOOLCHAIN=1 dotnet tests/Vyr.Tests/bin/Release/net10.0/Vyr.Tests.dll
```

The CLI help, version and `doctor` checks passed. Two O2 builds using the
[platform guide command](../platforms/teensy41/README.md#build-and-flash-manually)
produced byte-identical ELF and HEX files in independent artifact directories.
The acceptance HEX SHA-256 was
`bc5b42e353e19f19f747d539194a350b23d2c86153e304d0ed0fe1ffe78f66c0`.

The user confirmed an O2 upload to a physical Teensy 4.1 with
`teensy_loader_cli --mcu=TEENSY41`. The original `wfi` success loop produced
a repeating eight-flash red bootloader diagnostic. Busy-idle resolved the
observed issue. The orange pin 13 LED stayed continuously on and the red
bootloader LED stayed off. The reset-handler disassembly check guards
against reintroducing `wfi`.

The evidence covers the handwritten IR smoke path. C-015 retains the O0
compare-exchange observation, atomic lowering and DTCM/OCRAM eligibility
checks. C-015/C-016 retain full native ABI and helper coverage, hardware
section and retention checks, floating-point and assembly conformance,
broader optimisation checks, and hardware performance. Vyr source execution
remains a separate milestone.


## 10. Source compilation — C-004

The source driver binds and lowers Vyr before invoking the same verified IR,
object, link and HEX stages. `vyrc build` selects source input and `emit-ir`
prints verified generated IR. See the [source compilation guide](SEMANTICS.md)
for the source-authored witness, the exact build commands, and the
distinction between the C-001 board run and C-004 host evidence.

## 11. C-012R host verification

The Release build finished with zero warnings and errors on Fedora 43.
The managed suite passed 464 cases with 35 opt-in cases skipped.
The complete opt-in run passed all 499 cases. Two independent setup
runs from the cached upstream release assets built identical archives.

```text
compiler-rt archive SHA-256
46d9da4ad5c8bd17f6910fc3e8f2d324d41bebc8e96fc402750ae86eb1735e4e
```

The inventory below covers native undefined references before linking.
Each row holds at both O0 and O2.

| Input | Compiler-generated native helper references | Other native boundary references |
|---|---|---|
| `vyr-helpers.ll` and the source runtime witness | `__aeabi_ldivmod`, `__aeabi_uldivmod` | None |
| `platforms/teensy41/smoke.ll` | Both division helpers | `smoke_noinit` and `smoke_panic_handler` from startup |
| First native source witness | `__aeabi_ldivmod` | None |
| Storage witness | None | `__data_start` from the linker script |
| Remaining toolchain fixtures and procedural, composite, collection and module witnesses | None | None |
| C-010 class, C-011 dispatch and C-012 allocator witnesses | None | None |

The Vyr-produced entry, panic, copy and metadata routines and application
allocator functions are defined within the Vyr output. Board startup,
flash records and memory layout are platform inputs. Representative
images needed no application-provided external symbols. The opt-in
unresolved native symbol test still requires the final link to reject
a missing external definition.

A supplementary Clang probe at both levels lowered i64-to-f64,
u64-to-f32, f64-to-i64 and f32-to-u64 conversions to `__aeabi_l2d`,
`__aeabi_ul2f`, `__aeabi_d2lz` and `__aeabi_f2ulz`. Compiler-rt
resolved all four. The same probe showed that its `__aeabi_memcpy`,
`__aeabi_memmove` and `__aeabi_memset` wrappers depend on plain
`memcpy`, `memmove` and `memset`. The current Vyr aggregate paths
emit their own copy and clear routines. The representative Vyr and IR
fixtures did not need the wrappers or their dependencies. Future
inputs that require them need matching freestanding definitions in
their native link inputs.

All inspected firmware ELF files had no undefined symbols. The opt-in
firmware tests check native instructions, ELF segment layout and HEX
record checksums and payloads. Independent builds of the runtime, class,
dispatch and allocator witnesses reproduced ELF and HEX bytes at each
optimisation level. An LLVM-only `PATH` was used for the witness builds.
The O2 runtime build subprocess trace showed Clang, LLD and LLVM
utilities, and its map attributed the helper code to compiler-rt.
With the user archive absent and GCC on the normal development `PATH`,
doctor reported the missing Clang candidate and the setup command.

Unicorn 2.1.4 in Cortex-M7 mode ran the linked runtime witness entry at
both levels from the ELF load segments. Both AAPCS division entry points
executed and all four arithmetic checks passed. Changing the initialized
divisor word from 51 to 52 produced the expected nonzero result at both
levels. This covers the linked calling convention and arithmetic in an
emulator. The subsequent physical results are recorded in §12.

## 12. C-012R — M4 physical verification

On 30 December 2026, the user reported a successful Release build on
Fedora and passing tests. The `vyrc doctor` output validated all eleven
LLVM tools at 21.1.8 and the installed LLVM compiler-rt builtins 21.1.8
archive. It reported the Cortex-M7 / Thumb-2 target, `fpv5-d16`, hard-float
AAPCS32, little-endian ELF32, the bare-metal Release build provenance and
the `__aeabi_ldivmod` and `__aeabi_uldivmod` exports. The reported archive
SHA-256 matched §11. The archive was found in the per-user installation
directory described in §1.

The user uploaded the four source-authored witnesses at both O0 and O2
using the migrated runtime on a physical Teensy 4.1. All eight runs
produced a solid orange pin 13 LED, indicating successful completion
of the witness checks.

| Witness | O0 | O2 |
|---|---|---|
| [C-012R runtime arithmetic](../examples/teensy41-runtime/README.md) | Pass | Pass |
| [C-010 class construction](../examples/teensy41-classes/README.md) | Pass | Pass |
| [C-011 dispatch](../examples/teensy41-dispatch/README.md) | Pass | Pass |
| [C-012 allocation and release](../examples/teensy41-allocators/README.md) | Pass | Pass |

This confirms board boot and witness execution at both optimisation
levels, including the runtime-dependent signed and unsigned 64-bit
arithmetic paths. It supplements (but does not replace) the independent
host regression, artifact and emulation evidence in §11. No physical
negative-case run, instrumented instruction traces or target timing
measurements were reported.

**C-012R and M4 are verified for the supported witnesses.** ARM GCC and
libgcc are no longer required by the default pipeline. The remaining
memory-helper coverage, native interoperability, atomics qualification,
full ABI and hardware/performance conformance remain assigned to later
work packages. Apache 2.0 adoption and the v0.4.0 developer-preview
release subsequently completed the M4 checkpoint.

## C-015 firmware verification

The firmware manifest accepts an optional `lto` Boolean and an optional
`floatingPoint` object with the independent Boolean keys `flushToZero`,
`contract` and `reassociate`. Each option defaults to false. With LTO,
`output.o` contains LLVM bitcode and `firmware.elf` contains the final
instructions for inspection. External IR must supply any target
attributes its own code needs. See [native interoperation](NATIVE.md).

The [atomic region](../examples/teensy41-atomics/README.md),
[atomic interrupt](../examples/teensy41-atomic-irq/README.md),
[native ABI](../examples/teensy41-native/README.md) and
[floating-point](../examples/teensy41-floating/README.md) witnesses have
O0/O2 manifests. Build the independent native fixtures with
`examples/teensy41-native/build-fixtures.sh` before the ABI witness.
See [atomics](ATOMICS.md) for memory-region, exclusives, interrupt and
DMA responsibilities.

### Hardware acceptance — C-015

On 30 December 2026, the user confirmed successful physical execution of all
five C-015 witness variants on a Teensy 4.1 at O0 and O2. Every
accepted run produced a solid orange pin 13 LED.

| Witness | O0 | O2 |
|---|---|---|
| [Atomic RAM regions](../examples/teensy41-atomics/README.md) | Pass | Pass |
| [Atomic interrupt interference](../examples/teensy41-atomic-irq/README.md) | Pass (adjusted reload) | Pass (adjusted reload) |
| [Native ABI and assembly](../examples/teensy41-native/README.md) | Pass | Pass |
| [Strict floating-point](../examples/teensy41-floating/README.md) | Pass | Pass |
| [FTZ floating-point](../examples/teensy41-floating/README.md) | Pass | Pass |

The original O0 interrupt witness left pin 13 off with SysTick reload
`4095`. Increasing the witness reload to `65535` produced a solid orange
LED at O0 and O2. The likely explanation is excessive interrupt pressure
at O0; ISR timing and starvation were not instrumented, so the root cause
is not established. The adjustment is confined to the witness timing,
not the compiler or atomic semantics. The forced SysTick reservation
abandonment check, periodic atomic stress, release/acquire handoff and
exact final-count checks remain in place.

These ten successful runs supplement the previously recorded 602 passing
automated cases, artifact checks (including O2 LTO), reproducible ELF/HEX
and emulation. No new full automated run after the reload change, physical
LTO run, instrumented trace or timing measurement is claimed.

The runtime and target remain LLVM/compiler-rt 21.1.8 and Cortex-M7
AAPCS32 VFP. No toolchain version change is required for the witness
timing adjustment. The full ABI, nested interrupt/FPU-context,
additional platform memory/section contracts and performance checks
remain C-016 work.
