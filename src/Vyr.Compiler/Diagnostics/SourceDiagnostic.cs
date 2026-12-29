using Vyr.Compiler.Source;

namespace Vyr.Compiler.Diagnostics;

public sealed record SourceDiagnostic(
    string Code,
    DiagnosticSeverity Severity,
    DiagnosticCategory Category,
    string Message,
    SourceIdentity Identity,
    SourceLocation? Location = null,
    int? ByteOffset = null);
