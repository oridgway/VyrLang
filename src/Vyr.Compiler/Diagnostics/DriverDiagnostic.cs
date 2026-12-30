// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

namespace Vyr.Compiler.Diagnostics;

public enum DiagnosticSeverity { Error, Warning, Info }
public enum DiagnosticCategory { Configuration, Toolchain, Artifact, Source, Lexical, Syntax, Semantic, Internal }

public sealed record DriverDiagnostic(
    string Code,
    DiagnosticSeverity Severity,
    DiagnosticCategory Category,
    string Message,
    string? Path = null,
    int? Line = null,
    int? Column = null,
    string? Detail = null);
