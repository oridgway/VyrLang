// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private readonly List<MethodSymbol> _nativeMethods = [];
    private readonly List<VariableSymbol> _nativeReservations = [];

    private string? BoundaryParameter(DefinitionListSyntax? flags, string key)
    {
        var flag = flags?.Items.FirstOrDefault(item => Text(item.Name) == key);
        if (flag is null)
            return null;
        if (flag.Value is LiteralSyntax { Token.DecodedText: { } value } && IsBoundaryName(value))
            return value;
        Report(flag.Location, $"'{key}' requires a nonempty printable ASCII name without whitespace.");
        return null;
    }

    private void ConfigureNativeMethod(MethodSymbol method, FunctionSyntax syntax)
    {
        string? external = BoundaryParameter(syntax.Parameters, "extern");
        string? native = BoundaryParameter(syntax.Parameters, "native");
        method.NativeName = external ?? native;
        method.IsExternal = HasFlag(syntax.Parameters, "extern");
        method.Section = BoundaryParameter(syntax.Parameters, "section");
        if (syntax.Assembly?.Raw is { IsMalformed: false } body)
            method.Assembly = _tree.Source.Slice(body.Span).ToString();

        if (!method.IsNativeBoundary)
            return;
        if (method.Receiver is not null || method.FailureType is not null || method.Accessor is not null ||
            method.IsPanic || !EligibleNativeType(method.Result, result: true) ||
            method.Parameters.Any(parameter => !EligibleNativeType(parameter.Type, result: false)))
            Report(syntax.Location, "Native boundaries require an eligible static scalar signature.");
        if (method.IsExternal && method.Section is not null)
            Report(syntax.Location, "An external declaration cannot specify a method section.");
        _nativeMethods.Add(method);
    }

    private static bool EligibleNativeType(PrimitiveType type, bool result) =>
        type.PresentType is null && (type.Kind is PrimitiveKind.Signed or PrimitiveKind.Unsigned or
            PrimitiveKind.Float or PrimitiveKind.Address || result && type.Kind is PrimitiveKind.Void or PrimitiveKind.Never);

    private MethodSymbol? AddressableMethod(ExpressionSyntax operand)
    {
        if (Unwrap(operand) is not MemberSyntax member || Unwrap(member.Receiver) is not NameSyntax qualifier ||
            _module.GetValueOrDefault(Text(qualifier.Name)) is not ClassSymbol owner)
            return null;
        return FindMember(owner, Text(member.Name), member.Location, report: false) is MethodSymbol
            { Receiver: null, IsNativeBoundary: true } method ? method : null;
    }

    private void ValidateNativeSymbols()
    {
        var methods = _methods.Select(item => item.Symbol).Concat(_nativeMethods).Distinct()
            .GroupBy(method => method.LinkName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var data = new Dictionary<string, VariableSymbol>(StringComparer.Ordinal);
        foreach (var (field, _, _) in _fields)
            Register(field, field.LinkName);
        foreach (var reservation in _nativeReservations)
            Register(reservation, reservation.NativeName!);

        foreach (var (name, matches) in methods)
        {
            var first = matches[0];
            bool incompatible = matches.Any(method => first.Result != method.Result ||
                !first.Parameters.Select(parameter => parameter.Type).SequenceEqual(method.Parameters.Select(parameter => parameter.Type)));
            if (IsReserved(name) || data.ContainsKey(name) || incompatible || matches.Count(method => !method.IsExternal) > 1)
                Report(first.Location, $"Conflicting native callable symbol '{name}'.");
        }

        void Register(VariableSymbol field, string name)
        {
            if (IsReserved(name) || !data.TryAdd(name, field))
                Report(field.Location, $"Conflicting native data symbol '{name}'.");
        }

        static bool IsReserved(string name) => name is "__vyr_entry" or "__vyr_panic" or "__vyr_raise" or "__vyr_source_graph";
    }
}
