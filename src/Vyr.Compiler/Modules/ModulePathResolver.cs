// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using Vyr.Compiler.Lexing;

namespace Vyr.Compiler.Modules;

/// <summary>Resolves decoded Vyr import paths against explicitly registered directories.</summary>
public sealed class ModulePathResolver
{
    private readonly Dictionary<string, string> _roots = new(StringComparer.Ordinal);

    public ModulePathResolver(IEnumerable<KeyValuePair<string, string>> roots)
    {
        foreach (var (name, path) in roots)
        {
            if (!IsLogicalRoot(name))
                throw new FormatException($"Invalid logical source root name '{name}'.");
            if (_roots.ContainsKey(name))
                throw new FormatException($"Duplicate logical source root '{name}'.");
            _roots.Add(name, ResolvePhysical(path, directory: true));
        }
    }

    internal static bool IsLogicalRoot(string name) => name.Length > 0 && LexicalFacts.IsIdentifierStart(name[0]) &&
        name.All(LexicalFacts.IsIdentifierPart);

    public string ResolveImport(string path)
    {
        var parts = path.Split('/');
        if (parts.Length < 2 || !IsLogicalRoot(parts[0]) ||
            path.IndexOfAny(['\\', '\0', '*', '?', '[', ']']) >= 0 ||
            Regex.IsMatch(path, @"\$(?:[A-Za-z_]|\{)|%[A-Za-z_][A-Za-z_0-9]*%") ||
            parts.Any(part => part is "" or "." or ".." || LooksLikeDrive(part)) ||
            !HasSourceExtension(parts[^1]))
            throw new FormatException($"Invalid module path '{path}'. Expected a logical root and explicit .vyr file path.");

        if (!_roots.TryGetValue(parts[0], out var root))
            throw new FormatException($"Unknown logical source root '{parts[0]}'.");

        return Walk(root, parts.Skip(1), root, directory: false);
    }

    public static string ResolveSource(string path)
    {
        if (!HasSourceExtension(path))
            throw new FormatException($"Selected source '{path}' requires an explicit .vyr extension.");
        return ResolvePhysical(path, directory: false);
    }

    private static bool HasSourceExtension(string path) => Path.GetExtension(path).Equals(".vyr", StringComparison.Ordinal);

    private static bool LooksLikeDrive(string part) => part.Length >= 2 && char.IsAsciiLetter(part[0]) && part[1] == ':';

    private static string ResolvePhysical(string path, bool directory)
    {
        var absolute = Path.GetFullPath(path);
        string root = Path.GetPathRoot(absolute)!;
        return Walk(CanonicalVolume(root), Parts(absolute[root.Length..]), boundary: null, directory);
    }

    private readonly record struct Step(string Component, bool EndOfLink = false);

    private static string Walk(string start, IEnumerable<string> parts, string? boundary, bool directory)
    {
        // Link targets are walked component by component before the original suffix.
        // End markers distinguish a real link cycle from sequential use of a link.
        var pending = new Stack<Step>();
        Push(parts);
        var activeLinks = new HashSet<string>(StringComparer.Ordinal);
        string current = start;

        while (pending.TryPop(out var step))
        {
            if (step.EndOfLink)
            {
                activeLinks.Remove(step.Component);
                continue;
            }

            string part = step.Component;
            if (part is "." or "..")
            {
                if (!Directory.Exists(current))
                    throw new IOException($"'{current}' is not a directory.");
                if (part == "..")
                {
                    if (string.Equals(current, boundary, StringComparison.Ordinal))
                        throw Escape(boundary!);
                    current = Path.GetDirectoryName(current) ?? current;
                }
                continue;
            }

            // Enumerate this directory for exact spelling, even on a case-insensitive host.
            // Only the selected entry is used; the resolver never discovers sources by scanning.
            string? entry = Directory.EnumerateFileSystemEntries(current)
                .FirstOrDefault(candidate => string.Equals(Path.GetFileName(candidate), part, StringComparison.Ordinal));
            if (entry is null)
                throw new FileNotFoundException($"No entry with exact spelling '{part}' in '{current}'.");

            string? target = new FileInfo(entry).LinkTarget;
            if (target is null && OperatingSystem.IsWindows())
                target = new DirectoryInfo(entry).LinkTarget;
            if (target is null)
            {
                if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException($"Cannot resolve filesystem link '{entry}'.");
                current = entry;
                continue;
            }

            if (!activeLinks.Add(entry))
                throw new IOException($"Symbolic link cycle at '{entry}'.");
            pending.Push(new(entry, EndOfLink: true));

            bool requireDirectory = Path.EndsInDirectorySeparator(target);
            string[] targetParts;
            if (Path.IsPathFullyQualified(target))
            {
                string volume = Path.GetPathRoot(target)!;
                targetParts = Parts(target[volume.Length..]);
                if (boundary is null)
                    current = CanonicalVolume(volume);
                else
                {
                    current = boundary;
                    targetParts = InsideBoundary(volume, targetParts, boundary);
                }
            }
            else
            {
                if (Path.IsPathRooted(target))
                    throw new IOException($"Link target '{target}' is not fully qualified.");
                targetParts = Parts(target);
            }

            if (requireDirectory)
                pending.Push(new("."));
            Push(targetParts);
        }

        bool isDirectory = File.GetAttributes(current).HasFlag(FileAttributes.Directory);
        if (directory != isDirectory)
            throw new IOException($"Expected {(directory ? "a directory" : "a source file")} at '{current}'.");
        if (directory)
        {
            // Force opening the directory, including on hosts where attributes alone are readable.
            using var entries = Directory.EnumerateFileSystemEntries(current).GetEnumerator();
            entries.MoveNext();
        }
        return current;

        void Push(IEnumerable<string> components)
        {
            foreach (var component in components.Reverse())
                pending.Push(new(component));
        }
    }

    private static string[] InsideBoundary(string volume, string[] target, string boundary)
    {
        string boundaryVolume = Path.GetPathRoot(boundary)!;
        if (!string.Equals(CanonicalVolume(volume), boundaryVolume, StringComparison.Ordinal))
            throw Escape(boundary);

        int index = 0;
        foreach (var expected in Parts(boundary[boundaryVolume.Length..]))
        {
            while (index < target.Length && target[index] == ".")
                index++;
            if (index == target.Length || !string.Equals(target[index++], expected, StringComparison.Ordinal))
                throw Escape(boundary);
        }

        return target[index..];
    }

    private static string CanonicalVolume(string volume) =>
        OperatingSystem.IsWindows() ? volume.ToUpperInvariant() : volume;

    private static string[] Parts(string path) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    private static IOException Escape(string boundary) => new($"Symbolic link escapes source root '{boundary}'.");
}
