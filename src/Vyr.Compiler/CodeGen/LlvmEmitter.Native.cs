// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.CodeGen;

internal sealed partial class LlvmEmitter
{
    private readonly HashSet<string> _definedNativeSymbols = new(StringComparer.Ordinal);

    private static string Visibility(string? nativeName) => nativeName is null ? "hidden " : "";
    private static string QuotedGlobal(string name) => name.StartsWith("llvm.", StringComparison.Ordinal)
        ? "@\"\\01" + QuoteName(name)[1..] : $"@{QuoteName(name)}";

    private static string GlobalName(string name)
    {
        if (name.StartsWith("llvm.", StringComparison.Ordinal))
            return QuotedGlobal(name);
        static bool First(char c) => char.IsAsciiLetter(c) || c is '_' or '$' or '.';
        return name.Length > 0 && First(name[0]) && name.All(c => First(c) || char.IsAsciiDigit(c) || c == '-')
            ? $"@{name}" : $"@{QuoteName(name)}";
    }

    private string Extension(PrimitiveType type) => type.IsInteger && program.Types.Bits(type) < 32
        ? type.IsSigned ? "signext " : "zeroext " : "";

    private string NativeResultType(PrimitiveType type) => $"{Extension(type)}{ResultType(type)}";
    private string CallArgument(Vyr.Compiler.Lowering.Operand value) =>
        $"{Type(value.Type)} {Extension(value.Type)}{Value(value)}";

    private bool IsPureNativeLibrary() =>
        program.Entry is null && program.Panic is null && program.Classes.IsEmpty &&
        program.NativeMethods.Any(method => !method.IsExternal) &&
        program.Methods.All(method => method.Symbol.IsNativeBoundary || method.Symbol.Owner.ReferenceType is null);

    private void EmitNativeDeclarations()
    {
        // Private Vyr layouts and dispatch indices belong to one source graph.
        // Retain a strong __vyr_source_graph marker for graphs that may hold
        // private representations, while allowing pure handlerless native-ABI
        // libraries (no classes/entry/panic) to link with a Vyr executable
        // through the uniform native panic boundary (LANGUAGE §§11.2, 11.6, 14.8).
        bool emitGraphMarker = !IsPureNativeLibrary();
        if (emitGraphMarker)
        {
            Line("@__vyr_source_graph = hidden constant i8 1, section \".rodata.vyr.abi\"");
            _definedNativeSymbols.Add("__vyr_source_graph");
        }
        var defined = program.Methods.Select(method => method.Symbol.LinkName).ToHashSet(StringComparer.Ordinal);
        _definedNativeSymbols.UnionWith(defined);
        _definedNativeSymbols.UnionWith(program.Fields.Select(field => field.LinkName));
        _definedNativeSymbols.UnionWith(program.Methods.SelectMany(method => method.PersistentReservations)
            .Select(field => field.PersistentName!));
        foreach (var group in program.NativeMethods.GroupBy(method => method.LinkName, StringComparer.Ordinal))
        {
            _definedNativeSymbols.Add(group.Key);
            if (defined.Contains(group.Key))
                continue;
            var method = group.FirstOrDefault(method => method.Assembly is not null) ?? group.First();
            if (method.Assembly is { } body)
            {
                string label = AssemblerName(method.LinkName);
                string section = AssemblerName(method.Section ?? ".text");
                var assembly = $".pushsection {section},\"ax\",%progbits\n.syntax unified\n.thumb\n.fpu fpv5-d16\n" +
                    $".p2align 1\n.globl {label}\n.type {label},%function\n.thumb_func\n{label}:\n" +
                    $"{body}\n.size {label}, .-{label}\n.popsection";
                Line($"module asm \"{EscapeLlvmString(assembly)}\"");
            }
            string parameters = string.Join(", ", method.Parameters.Select(parameter =>
                (Type(parameter.Type) + " " + Extension(parameter.Type)).TrimEnd()));
            string never = method.Result.Kind == PrimitiveKind.Never ? " noreturn" : "";
            Line($"declare {NativeResultType(method.Result)} {GlobalName(method.LinkName)}({parameters}) nounwind{never}");
        }
    }

    private static string AssemblerName(string name) =>
        "\"" + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private void EmitRetention()
    {
        var symbols = program.NativeMethods.Where(method => !method.IsExternal)
            .Concat(program.Methods.Select(method => method.Symbol).Where(method => method.Section is not null))
            .Select(method => method.LinkName)
            .Concat(program.Fields.Where(field => field.NativeName is not null || field.Section is not null).Select(field => field.LinkName))
            .Concat(program.Methods.SelectMany(method => method.PersistentReservations)
                .Where(reservation => reservation.NativeName is not null || reservation.Section is not null)
                .Select(reservation => reservation.PersistentName!))
            .Concat(Enumerable.Range(0, _messages.Count).Select(index => $".vyr.message.{index}"))
            .Concat(!IsPureNativeLibrary() ? ["__vyr_source_graph"] : Array.Empty<string>())
            .Concat(program.Entry is not null ? ["__vyr_entry"] : Array.Empty<string>())
            .Concat(program.Panic is not null ? ["__vyr_panic"] : Array.Empty<string>())
            .Distinct(StringComparer.Ordinal)
            .Select(symbol => $"ptr {GlobalName(symbol)}").ToArray();
        if (symbols.Length != 0)
            Line($"@llvm.used = appending global [{symbols.Length} x ptr] [{string.Join(", ", symbols)}], section \"llvm.metadata\"");
    }
}
