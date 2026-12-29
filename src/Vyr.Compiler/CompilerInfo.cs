// src/Vyr.Compiler/CompilerInfo.cs
namespace Vyr.Compiler;

public static class CompilerInfo
{
    public const string Name = "vyrc";

    public static string Version =>
        typeof(CompilerInfo).Assembly.GetName().Version?.ToString(3) ?? "unknown";
}
