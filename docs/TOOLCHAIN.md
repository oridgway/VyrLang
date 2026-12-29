# Vyr initial target toolchain — C-001

**Status:** C-001 is complete. Sections 1–6 record the C-001B host probes. Section 9 records acceptance and the user-confirmed O2 hardware smoke result.

Follow LANGUAGE.md for required semantics and COMPILER.md for the accepted architecture. The probes use handwritten LLVM IR and Clang-generated reference IR.

## 1. Selected baseline

| Component | Version / configuration |
|---|---|
| Development host | Fedora 43, x86-64 |
| .NET SDK | 10.0.115 |
| LLVM backend (llc) | 21.1.8 |
| Clang | 21.1.8 (Fedora 21.1.8-6.fc43) |
| LLD | 21.1.8 |
| LLVM utilities | opt, llvm-as, llvm-dis, llvm-nm, llvm-objdump, llvm-readelf, llvm-objcopy and llvm-ar present; individual versions to be validated by the future toolchain discovery component |
| Initial freestanding helper provider | ARM GNU libgcc, 15.2.0 (Fedora 15.2.0-1.fc43) |
| Multilib | thumb/v7e-m+dp/hard |

The managed compiler emits textual LLVM IR; LLVMSharp is not used. GCC is not used to compile Vyr programs. Its compatible static runtime archive is used initially to satisfy selected native helper symbols. Compiler-rt may be substituted in a future validated configuration.

Fedora's Clang reported a bare-metal compiler-rt builtins path, but that file did not exist on the development machine. Treat the reported path as a candidate, not evidence of installed support. The known working libgcc path was:

```text
/usr/lib/gcc/arm-none-eabi/15.2.0/thumb/v7e-m+dp/hard/libgcc.a
```

Do not hardcode this installation path into the compiler. Discover it once using the matching ARM GCC target flags, or accept an explicitly configured, validated archive. The driver should diagnose missing/incompatible dependencies rather than silently select a host or different ABI library. GCC itself need not be present where the correct archive is explicitly configured.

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

## 4. Native helper discovery and linkage

```sh
runtime=$(arm-none-eabi-gcc \
    -mcpu=cortex-m7 \
    -mthumb \
    -mfpu=fpv5-d16 \
    -mfloat-abi=hard \
    -print-libgcc-file-name)

test -f "$runtime"

ld.lld -r build/toolchain/vyr-helpers.o "$runtime" \
    -o build/toolchain/vyr-helpers-linked.o

llvm-nm --undefined-only build/toolchain/vyr-helpers-linked.o
llvm-nm --defined-only build/toolchain/vyr-helpers-linked.o | grep aeabi
```

Observed: LLVM lowered signed and unsigned 64-bit division to __aeabi_ldivmod and __aeabi_uldivmod. LLD resolved both from the selected archive; no undefined symbols remained in the resulting relocatable object. Weak __aeabi_idiv0 and __aeabi_ldiv0 definitions also became present. These are not Vyr's panic implementation: the compiler must lower the specified checks and failures itself.

This test proves representative helper symbol linkage only. Verify actual helper calling conventions, transitive dependencies and native results before claiming full runtime support. Memory helpers and every other required operation remain subject to separate coverage. Never use a runtime helper as a fallback for a native atomic operation forbidden to use one.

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

Discovery validates the LLVM tools listed in §1 at version 21.1.8 and checks
that Clang and llc list Thumb support. ARM GCC is resolved by its configured path
(`tools.arm-none-eabi-gcc`) or by name on `PATH`. Discovery asks version 15.2.0
for its `thumb/v7e-m+dp/hard` archive using the profile flags in §4. An explicit
`runtimeArchive` can be used without GCC. Since the archive has no reliable
self-reported version, the explicit path is accepted for byte-identical copies
of the verified Fedora archive. Its SHA-256 is
`7774915784680f6be61d950c6495a3f6c3e2b99948f8e70938dcf55279193a7a`.
Other installations can use GCC discovery, which checks the GCC version,
selected multilib, ELF attributes and helper exports.

Both discovery routes check ARM ELF class, byte order and representative
architecture and hard-float ABI attributes, and report
`__aeabi_ldivmod` and `__aeabi_uldivmod` when exported. The archive includes
assembly members without floating-point calling-convention tags. This check
provides baseline compatibility evidence. Runtime behavior and additional
helper dependencies require separate verification.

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
inputs and validated libgcc archive, and runs `llvm-objcopy -O ihex` after a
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
