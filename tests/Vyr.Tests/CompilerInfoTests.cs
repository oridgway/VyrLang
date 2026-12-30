// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

// tests/Vyr.Tests/CompilerInfoTests.cs
using Vyr.Compiler;
using Xunit;

namespace Vyr.Tests;

public sealed class CompilerInfoTests
{
    [Fact]
    public void CompilerLibraryExposesItsToolName()
    {
        Assert.Equal("vyrc", CompilerInfo.Name);
    }

    [Fact]
    public void CompilerLibraryExposesAVersion()
    {
        Assert.True(System.Version.TryParse(CompilerInfo.Version, out _));
    }
}
