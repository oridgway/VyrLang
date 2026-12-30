// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private const int SignalHeaderSize = 8;
    private const int RegistrationSize = 8;
    private readonly List<StaticFieldSymbol> _staticSignalStorage = [];
    private PrimitiveType _signalError = null!;

    private void CollectSignal(ClassSymbol owner, SignalSyntax syntax, TokenKind access, bool isStatic)
    {
        var capacitySyntax = syntax.Parameters.Items.FirstOrDefault(flag => Text(flag.Name) == "capacity");
        if (capacitySyntax?.Value is not ExpressionSyntax expression)
            return;
        var boundCapacity = BindExpression(expression, _types["usize"]);
        if (boundCapacity.Constant is not { Address: null, Bits: > 0 } value ||
            value.Bits > (uint.MaxValue - SignalHeaderSize) / RegistrationSize)
        {
            Report(expression.Location, "Signal capacity must be a positive constant usize that fits inline storage.");
            return;
        }
        var capacity = (uint)value.Bits;
        var arguments = ImmutableArray.CreateBuilder<PrimitiveType>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in syntax.Arguments)
        {
            if (!names.Add(Text(parameter.Name!)))
                Report(parameter.Location, "Duplicate signal parameter.");
            var type = ResolveSlotType(parameter.Type, parameter.Voidable is not null);
            if (!EnsureStoredRepresentation(type, parameter.Location) || type.ContainsVolatile)
                Report(parameter.Location, "A signal argument must have an eligible value representation.");
            arguments.Add(type);
        }
        var storage = new PrimitiveType("signal storage", PrimitiveKind.RawStorage);
        _types.SetRepresentation(storage, new(SignalHeaderSize + (long)capacity * RegistrationSize, 4, 0));
        var signal = new SignalSymbol(Text(syntax.Name), syntax.Location, owner, access, arguments.ToImmutable(), capacity);
        if (!DeclareMember(owner, signal))
            return;
        if (isStatic)
        {
            signal.StaticStorage = new StaticFieldSymbol($"$signal.{signal.Name}", syntax.Location, storage, true, owner, false)
                { IsSignalStorage = true };
            _staticSignalStorage.Add(signal.StaticStorage);
        }
        else
        {
            var field = new CompositeField(signal.Name, syntax.Location, storage, owner.InstanceFields.Count, false, false);
            signal.Field = field;
            owner.InstanceFields.Add(new(owner, field, access, false) { Signal = signal });
        }
    }

    private sealed record SignalAccess(SignalSymbol Signal, ExpressionSyntax? Receiver, bool Super = false);

    private SignalAccess? FindSignal(ExpressionSyntax syntax)
    {
        if (Unwrap(syntax) is not MemberSyntax member)
            return null;
        var name = Text(member.Name);
        if (Unwrap(member.Receiver) is NameSyntax typeName &&
            _module.GetValueOrDefault(Text(typeName.Name)) is ClassSymbol statics)
        {
            var candidate = statics.EffectiveMembers.GetValueOrDefault(name) ?? statics.Members.GetValueOrDefault(name);
            return candidate is SignalSymbol { StaticStorage: not null } signal ? new(signal, null) : null;
        }
        bool super = IsSuper(member.Receiver);
        var owner = super ? _owner?.Base : Probe(member.Receiver)?.Class;
        return owner?.EffectiveMembers.GetValueOrDefault(name) is SignalSymbol { Field: not null } instance
            ? new(instance, member.Receiver, super) : null;
    }

    private BoundSignal? BindSignalAccess(MemberSyntax syntax, SignalAccess access, SignalOperation operation,
        ImmutableArray<ExpressionSyntax> arguments)
    {
        var signal = access.Signal;
        var receiver = access.Receiver;
        bool accessible = receiver is null
            ? signal.Accessibility == TokenKind.PublicKeyword || _owner == signal.Owner ||
              signal.Accessibility == TokenKind.ProtectedKeyword && IsOrDerivesFrom(_owner, signal.Owner)
            : access.Super
                ? !_beforeSuper && _method?.Receiver is not null && signal.Accessibility != TokenKind.PrivateKeyword
                : AccessibleInstance(receiver, signal.Owner, signal.Accessibility);
        if (!accessible)
        {
            Report(syntax.Location, "Signal is inaccessible.");
            return null;
        }

        if (operation is SignalOperation.Emit or SignalOperation.Clear &&
            (_owner != signal.Owner || receiver is not null &&
             Unwrap(receiver) is not NameSyntax { Name.Kind: TokenKind.ThisKeyword }))
        {
            Report(syntax.Location, "Only the declaring class may publish or clear a signal, through direct this for an instance signal.");
            return null;
        }

        BoundExpression? publisher = receiver is null ? null : access.Super
            ? new BoundRead(receiver.Location, _method!.Receiver!) : BindExpression(receiver);
        ImmutableArray<BoundExpression> values = [];
        BoundSubscriber? subscriber = null;
        switch (operation)
        {
            case SignalOperation.Add or SignalOperation.Remove or SignalOperation.RemoveAll or SignalOperation.Contains:
                if (arguments is not [var designation] || BindSubscriber(designation, signal) is not { } binding)
                {
                    Report(syntax.Location, "Signal subscription requires a direct compatible non-failable void method designation.");
                    return null;
                }
                subscriber = binding;
                break;
            case SignalOperation.Emit:
                if (arguments.Length != signal.Parameters.Length)
                    Report(syntax.Location, "Incorrect signal emission argument count.");
                values = [.. arguments.Select((argument, index) =>
                {
                    var type = index < signal.Parameters.Length ? signal.Parameters[index] : null;
                    RequireExplicitSliceAccess(argument, type);
                    return BindExpression(argument, type);
                })];
                break;
            default:
                if (!arguments.IsEmpty)
                    Report(syntax.Location, "This signal operation takes no arguments.");
                break;
        }
        var result = operation switch
        {
            SignalOperation.Capacity or SignalOperation.Count or SignalOperation.RemoveAll => _types["usize"],
            SignalOperation.Contains => Boolean,
            _ => Void,
        };
        return new(syntax.Location, result, signal, publisher, operation, values, subscriber);
    }

    private BoundSubscriber? BindSubscriber(ExpressionSyntax designation, SignalSymbol signal)
    {
        if (Unwrap(designation) is not MemberSyntax member)
            return null;
        var qualifier = Unwrap(member.Receiver);
        string name = Text(member.Name);
        MethodSymbol? method;
        BoundExpression? receiver = null;
        bool direct = IsSuper(qualifier);
        if (direct)
        {
            method = ResolveSuper(member, null);
            if (method is not null)
                receiver = new BoundRead(qualifier.Location, _method!.Receiver!);
        }
        else if (qualifier is NameSyntax typeName &&
                 _module.GetValueOrDefault(Text(typeName.Name)) is ClassSymbol owner)
        {
            method = FindMember(owner, name, member.Location, report: true) as MethodSymbol;
            if (method?.Receiver is not null)
                return null;
        }
        else
        {
            receiver = BindExpression(qualifier);
            method = receiver.Type.Class?.EffectiveMembers.GetValueOrDefault(name) as MethodSymbol;
            if (method is not { Receiver: not null } || !AccessibleInstance(qualifier, method.Owner, method.Accessibility))
                return null;
        }

        return method is { IsPanic: false, IsConstructor: false, Accessor: null, FailureType: null } &&
            method.Result == Void && method.Parameters.Select(parameter => parameter.Type).SequenceEqual(signal.Parameters)
            ? new(method, receiver, direct) : null;
    }

    private BoundExpression BindSignalCall(InvocationSyntax syntax, MemberSyntax member, SignalAccess access, bool failureHandled)
    {
        var operation = Text(member.Name) switch
        {
            "add" => SignalOperation.Add,
            "remove" => SignalOperation.Remove,
            "removeAll" => SignalOperation.RemoveAll,
            "contains" => SignalOperation.Contains,
            "clear" => SignalOperation.Clear,
            "emit" => SignalOperation.Emit,
            _ => (SignalOperation?)null,
        };
        if (operation is null)
            return Fail(syntax, "Unknown signal operation.");
        if (operation is SignalOperation.Add or SignalOperation.Remove && !failureHandled)
            return Fail(syntax, "This signal operation requires a failed handler.");
        return (BoundExpression?)BindSignalAccess(member, access, operation.Value, syntax.Arguments) ??
            new BoundError(syntax.Location, Error);
    }

}
