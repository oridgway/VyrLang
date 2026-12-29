// src/Vyr.Cli/Program.cs
using Vyr.Compiler;

namespace Vyr.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args is ["--help"] or ["-h"])
        {
            Console.WriteLine("vyrc — Vyr compiler (development scaffold)");
            Console.WriteLine("Usage: vyrc [--help | --version]");
            Console.WriteLine("Source compilation is not implemented yet.");
            return 0;
        }

        if (args is ["--version"])
        {
            Console.WriteLine($"{CompilerInfo.Name} {CompilerInfo.Version}");
            return 0;
        }

        Console.Error.WriteLine("Source compilation is not implemented yet. Use --help.");
        return 2;
    }
}
