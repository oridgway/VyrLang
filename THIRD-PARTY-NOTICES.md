# Third-party notices

Vyr's licence covers Vyr-owned material. Third-party copyright, licence
conditions and exceptions continue to apply to their respective material.
This inventory covers the repository, the resolved .NET 10 Release dependency
graph and the documented Teensy 4.1 toolchain.

## Bundled material and firmware inputs

No .NET distribution, NuGet test binaries, LLVM executables, Teensy loader,
Teensyduino core source tree or compiler-rt archive is committed. The source
tree includes the reference platform and upstream licence texts. A local
firmware build can include platform bytes and compiler-rt helper code. The
standard .NET publish is framework-dependent and uses the installed .NET
runtime.

| Material | Terms and distribution |
| --- | --- |
| LLVM compiler-rt builtins 21.1.8 | Built locally from the pinned upstream source. Apache-2.0 WITH LLVM-exception, with legacy UIUC/NCSA and MIT notices and any applicable file-level terms. See the [complete upstream licence](licenses/LLVM-compiler-rt-21.1.8.txt), [credits](licenses/LLVM-compiler-rt-21.1.8-CREDITS.txt) and [tagged upstream sources](https://github.com/llvm/llvm-project/tree/llvmorg-21.1.8/compiler-rt). |
| Reference boot, startup and link inputs | Vyr-authored expression is covered by the project licence. See the [Teensy reference platform audit](#teensy-reference-platform) for PJRC attribution and the review boundary. |

See [runtime and firmware redistribution](docs/TOOLCHAIN.md#runtime-and-firmware-redistribution)
for the difference between shipping compiler-rt and shipping compiler-generated
firmware. A downstream application retains its own licensing.

## Teensy reference platform

The project owner confirmed that Raenix's Teensy platform implementation was
independently written using hardware documentation and PJRC material as
references, without copying or adapting substantial portions of PJRC's
implementation. For Vyr, the original harness record identifies its sources
as written for the harness and credits Raenix's documented separation of
copied, cleared and retained RAM as a design reference.
[Vyr platform provenance](platforms/teensy41/README.md#source-provenance).

`boot.S` incorporates board-specific FlexSPI flash configuration values
and lookup table words from PJRC's `bootdata.c`, alongside the ROM-defined
boot record layout. The Apache grant covers Vyr-owned implementation
expression. Retain Copyright (c) 2019 PJRC.COM, LLC and the
[Teensyduino terms](licenses/PJRC-Teensyduino.txt) with the incorporated
material, including reference images containing it. The upstream terms
include a condition on selection of similar PJRC devices in a multi-target
build system. [PJRC boot configuration](https://github.com/PaulStoffregen/cores/blob/master/teensy4/bootdata.c).

The review identified the PJRC-derived boot configuration values and found
no further identifiable third-party expression with uncertain licensing in
the three harness files. The PJRC linker script was a layout reference. Its
lack of a file-level licence header does not grant permission to reuse its
expression. PJRC and NXP reference material remains attributed in the
[platform guide](platforms/teensy41/README.md#source-provenance).

## Externally installed tools

| Tool | Upstream licence and scope |
| --- | --- |
| .NET SDK 10.0.115, MSBuild, Roslyn and .NET 10 runtime | MIT upstream with component notices. Used to build or run the host compiler and tests. Use the installed distribution's licence and ThirdPartyNotices if repackaging any of it. [SDK licence](https://github.com/dotnet/sdk/blob/v10.0.100/LICENSE.TXT) · [MSBuild](https://github.com/dotnet/msbuild) · [Roslyn](https://github.com/dotnet/roslyn) · [Runtime notices](https://github.com/dotnet/runtime/blob/v10.0.0/THIRD-PARTY-NOTICES.TXT). |
| LLVM utilities, Clang and LLD 21.1.8 | Apache-2.0 WITH LLVM-exception, with legacy and component-specific terms where applicable. Vyr invokes these host tools as external executables. [LLVM](https://github.com/llvm/llvm-project/blob/llvmorg-21.1.8/llvm/LICENSE.TXT) · [Clang](https://github.com/llvm/llvm-project/blob/llvmorg-21.1.8/clang/LICENSE.TXT) · [LLD](https://github.com/llvm/llvm-project/blob/llvmorg-21.1.8/lld/LICENSE.TXT). |
| `teensy_loader_cli` | GPL-3.0-only per upstream source header. Optional external flashing tool. [Upstream source](https://github.com/PaulStoffregen/teensy_loader_cli/blob/master/teensy_loader_cli.c). |
| Setup shell utilities and build tools | The setup script uses separately installed Bash, curl, tar/xz, GNU coreutils, CMake and the selected build generator. No copies are shipped. Retain the installed distribution's terms if redistributing any of these tools. [CMake licence](https://github.com/Kitware/CMake/blob/master/Copyright.txt). |
| GitHub Actions | `actions/checkout@v4` and `actions/setup-dotnet@v4` use MIT and run in CI. [Checkout licence](https://github.com/actions/checkout/blob/v4/LICENSE) · [Setup .NET licence](https://github.com/actions/setup-dotnet/blob/v4/LICENSE). |

## NuGet test and development dependencies

Neither the compiler library nor the CLI directly references a third-party
NuGet package. The CLI references the Vyr compiler project. The following
entries cover the test project's direct and transitive packages, verified
against the resolved package metadata and upstream projects. Their licence
expressions describe the packages. Retain notices shipped inside the
packages if distributing the test binaries or package contents.

| Resolved package IDs | Version | Licence and upstream |
| --- | --- | --- |
| `Microsoft.NET.Test.Sdk` (direct), `Microsoft.CodeCoverage`, `Microsoft.TestPlatform.ObjectModel`, `Microsoft.TestPlatform.TestHost` | 18.0.1 | MIT. [VSTest](https://github.com/microsoft/vstest). |
| `Microsoft.Testing.Platform`, `Microsoft.Testing.Platform.MSBuild`, `Microsoft.Testing.Extensions.Telemetry`, `Microsoft.Testing.Extensions.TrxReport.Abstractions` | 2.5.3 | MIT. [TestFX and Microsoft Testing Platform](https://github.com/microsoft/testfx). |
| `Microsoft.ApplicationInsights` | 2.23.0 | MIT. [Application Insights SDK](https://github.com/microsoft/ApplicationInsights-dotnet). |
| `Microsoft.Bcl.AsyncInterfaces` | 6.0.0 | MIT. [.NET runtime](https://github.com/dotnet/runtime/blob/v6.0.0/LICENSE.TXT). |
| `Microsoft.Win32.Registry` | 5.0.0 | MIT. [.NET runtime](https://github.com/dotnet/runtime/blob/v5.0.0/LICENSE.TXT). |
| `System.Security.AccessControl` | 6.0.1 | MIT. [.NET runtime](https://github.com/dotnet/runtime/blob/v6.0.1/LICENSE.TXT). |
| `Newtonsoft.Json` | 13.0.3 | MIT. [Json.NET licence](https://github.com/JamesNK/Newtonsoft.Json/blob/13.0.3/LICENSE.md). |
| `xunit.v3` (direct), `xunit.v3.assert`, `xunit.v3.common`, `xunit.v3.core.mtp-v2`, `xunit.v3.extensibility.core`, `xunit.v3.mtp-v2`, `xunit.v3.runner.common`, `xunit.v3.runner.inproc.console` | 4.0.4 | Apache-2.0. [xUnit.net v3 licence](https://github.com/xunit/xunit/blob/bc682a75656bb3858e8726ac8e219c256943d5ea/LICENSE). |
| `xunit.runner.visualstudio` (direct) | 4.0.2 | Apache-2.0. [Visual Studio runner](https://github.com/xunit/visualstudio.xunit). |
| `xunit.analyzers` | 2.4.0 | Apache-2.0. [xUnit analyzers](https://github.com/xunit/xunit.analyzers). |
