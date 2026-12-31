// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using Vyr.Compiler.Lexing;
using Vyr.Compiler.Source;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private int _interfaceSlotCount;

    private void ResolveClassRelationships()
    {
        foreach (var (owner, syntax, module) in _classes)
        {
            _current = module;
            if (syntax.BaseType is { } baseType)
            {
                if (ProbeClassType(baseType)?.Class is not { IsFinal: false, IsInterface: false, IsAllocator: false } parent ||
                    owner.ReferenceType is null || owner.IsInterface || owner.IsAllocator)
                    Report(baseType.Location, "A base must be an accessible ordinary or abstract class.");
                else
                {
                    owner.Base = parent;
                    if (baseType is NamedTypeSyntax namedBase && !namedBase.Name.IsMissing)
                        _model.RecordReference(parent, new SourceLocation(_tree.Source, namedBase.Name.Span));
                }
            }
            foreach (var item in syntax.Interfaces)
            {
                if (ProbeClassType(item)?.Class is not { IsInterface: true } contract ||
                    owner.ReferenceType is null || owner.IsInterface || owner.IsAllocator)
                    Report(item.Location, "implements requires an accessible interface and an instance class.");
                else if (owner.DirectInterfaces.Contains(contract))
                    Report(item.Location, "Duplicate interface participation.");
                else
                {
                    owner.DirectInterfaces.Add(contract);
                    if (item is NamedTypeSyntax namedIface && !namedIface.Name.IsMissing)
                        _model.RecordReference(contract, new SourceLocation(_tree.Source, namedIface.Name.Span));
                }
            }
        }

        var completed = new HashSet<ClassSymbol>();
        foreach (var (owner, _, _) in _classes)
        {
            var path = new HashSet<ClassSymbol>();
            var current = owner;
            while (!completed.Contains(current) && current.Base is { } parent)
            {
                path.Add(current);
                if (path.Contains(parent))
                {
                    Report(current.Location, "Cyclic class inheritance.");
                    current.Base = null;
                    break;
                }
                current = parent;
            }
            completed.UnionWith(path);
        }
    }

    private void CollectInterface(ClassSymbol owner, AggregateSyntax syntax)
    {
        foreach (var member in syntax.Members)
        {
            if (member is not FunctionSyntax { Body: null, Assembly: null } function)
            {
                Unsupported(member, "This interface member");
                continue;
            }
            var method = CollectMethod(owner, function, visible: true, instance: true);
            method.Accessibility = TokenKind.PublicKeyword;
            method.IsAbstract = true;
            if (method.Accessor is not null ? AddAccessor(owner, method) : DeclareMember(owner, method))
                method.InterfaceSlot = _interfaceSlotCount++;
        }
    }

    private void ValidateMethodContract(MethodSymbol method)
    {
        if (method.Owner.IsAllocator && (method.IsFinal || method.IsAbstract || method.IsOverride ||
            method.Accessibility == TokenKind.ProtectedKeyword))
            Report(method.Location, "Allocator methods are statically selected and cannot be protected or polymorphic.");
        if (method.IsFinal && (method.Receiver is null || method.Accessibility == TokenKind.PrivateKeyword ||
            method.Owner.IsFinal || method.IsAbstract))
            Report(method.Location, "Invalid final method or accessor.");
        if (method.IsAbstract && (!method.Owner.IsAbstract || method.Receiver is null ||
            method.Accessibility == TokenKind.PrivateKeyword || method.IsOverride || method.Inline || method.NoInline))
            Report(method.Location, "Invalid abstract method or accessor.");
        if (method.IsOverride && method.Receiver is null)
            Report(method.Location, "A static member cannot override an inherited contract.");
    }

    private void ResolveDispatchContracts()
    {
        var done = new HashSet<ClassSymbol>();
        foreach (var (owner, _, _) in _classes)
        {
            var chain = new Stack<ClassSymbol>();
            for (var current = owner; current is not null && !done.Contains(current); current = current.Base)
                chain.Push(current);
            while (chain.TryPop(out var current))
            {
                ResolveDispatch(current);
                done.Add(current);
            }
        }
    }

    private void ResolveDispatch(ClassSymbol owner)
    {
        if (owner.Base is { } parent)
        {
            owner.Dispatch.AddRange(parent.Dispatch);
            owner.Interfaces.UnionWith(parent.Interfaces);
            foreach (var (name, inherited) in parent.EffectiveMembers)
                owner.EffectiveMembers.Add(name, inherited);
        }
        foreach (var contract in owner.DirectInterfaces)
            if (!owner.Interfaces.Add(contract))
                Report(owner.Location, $"Interface '{contract.Name}' is already inherited.");

        foreach (var (name, declaration) in owner.Members)
        {
            var inherited = owner.EffectiveMembers.GetValueOrDefault(name);
            if (declaration is PropertySymbol property)
            {
                var previous = inherited as PropertySymbol;
                ResolveMethod(property.Getter, previous?.Getter, inherited is not null);
                ResolveMethod(property.Setter, previous?.Setter, inherited is not null);
                owner.EffectiveMembers[name] = new PropertySymbol(name, declaration.Location)
                {
                    Getter = property.Getter ?? previous?.Getter,
                    Setter = property.Setter ?? previous?.Setter,
                };
            }
            else
            {
                if (declaration is MethodSymbol method)
                    ResolveMethod(method, inherited as MethodSymbol, inherited is not null);
                else if (inherited is not null)
                    Report(declaration.Location, $"Member '{name}' hides an inherited member.");
                owner.EffectiveMembers[name] = declaration;
            }
        }
        if (owner.IsInterface)
            return;
        if (!owner.IsAbstract)
            foreach (var method in owner.Dispatch.Where(method => method.IsAbstract))
                Report(owner.Location, $"Concrete class must implement abstract member '{method.Name}'.");
        foreach (var contract in owner.Interfaces)
            foreach (var (name, declaration) in contract.Members)
            {
                var implementation = owner.EffectiveMembers.GetValueOrDefault(name);
                if (declaration is MethodSymbol method)
                    MatchInterface(method, implementation as MethodSymbol);
                else if (declaration is PropertySymbol property)
                {
                    var value = implementation as PropertySymbol;
                    if (property.Getter is { } getter)
                        MatchInterface(getter, value?.Getter);
                    if (property.Setter is { } setter)
                        MatchInterface(setter, value?.Setter);
                }
            }

        void ResolveMethod(MethodSymbol? method, MethodSymbol? previous, bool hides)
        {
            if (method is null || owner.IsInterface)
                return;
            if (method.IsOverride)
            {
                if (previous is null || previous.DispatchSlot < 0 || previous.IsFinal ||
                    method.Accessibility != previous.Accessibility || !SameContract(method, previous))
                    Report(method.Location, $"Override of '{method.Name}' requires an exact inherited overridable contract.");
                else
                {
                    method.DispatchSlot = previous.DispatchSlot;
                    owner.Dispatch[method.DispatchSlot] = method;
                }
            }
            else if (hides)
                Report(method.Location, $"Member '{method.Name}' hides an inherited member or requires override.");
            else if (method.Receiver is not null && method.Accessibility != TokenKind.PrivateKeyword &&
                !owner.IsFinal && !owner.IsAllocator && !method.IsFinal)
            {
                method.DispatchSlot = owner.Dispatch.Count;
                owner.Dispatch.Add(method);
            }
        }

        void MatchInterface(MethodSymbol contract, MethodSymbol? implementation)
        {
            if (implementation is not { IsPublic: true, Receiver: not null } ||
                !SameContract(implementation, contract) || !owner.IsAbstract && implementation.IsAbstract)
                Report(owner.Location, $"Class '{owner.Name}' does not fulfil interface contract '{contract.Owner.Name}.{contract.Name}'.");
            else
                owner.InterfaceDispatch.Add(contract.InterfaceSlot, implementation);
        }
    }

    private static bool SameContract(MethodSymbol left, MethodSymbol right) =>
        left.Receiver is not null && right.Receiver is not null && left.Accessor == right.Accessor &&
        left.Result == right.Result && left.FailureType == right.FailureType &&
        left.Parameters.Select(parameter => parameter.Type).SequenceEqual(right.Parameters.Select(parameter => parameter.Type));

    private static bool IsOrDerivesFrom(ClassSymbol? type, ClassSymbol ancestor)
    {
        while (type is not null)
        {
            if (type == ancestor)
                return true;
            type = type.Base;
        }
        return false;
    }

    private static bool IsReferenceConversion(PrimitiveType source, PrimitiveType target)
    {
        if (source.Class is not { } from || target.Class is not { } to)
            return false;
        if (from == to)
            return true;
        if (from.IsInterface)
            return false;
        if (!to.IsInterface)
            return IsOrDerivesFrom(from, to);
        for (var current = from; current is not null; current = current.Base)
            if (current.DirectInterfaces.Contains(to))
                return true;
        return false;
    }

    private bool AccessibleInstance(ExpressionSyntax receiver, ClassSymbol declaring, TokenKind access) =>
        access == TokenKind.PublicKeyword ||
        Unwrap(receiver) is NameSyntax { Name.Kind: TokenKind.ThisKeyword } &&
        (access == TokenKind.ProtectedKeyword ? IsOrDerivesFrom(_owner, declaring) : _owner == declaring);

    private static bool IsSuper(ExpressionSyntax syntax) =>
        Unwrap(syntax) is NameSyntax { Name.Kind: TokenKind.SuperKeyword };
    private bool _beforeSuper;

    private BoundStatement BindBaseConstruction(ConstructSyntax syntax)
    {
        if (!_beforeSuper || !ReferenceEquals(syntax, _outerConstruction) ||
            _owner?.Base?.Constructor is not { } constructor || _method?.Receiver is not { } receiver)
        {
            Report(syntax.Location, "super requires one outermost base constructor invocation.");
            return new BoundCompileTimeStatement(syntax.Location);
        }
        if (constructor.Accessibility == TokenKind.PrivateKeyword)
            Report(syntax.Location, "The base constructor is private.");
        var arguments = BindObjectArguments(syntax.Location, syntax.Arguments, constructor);
        return new BoundBaseConstruction(syntax.Location, new(syntax.Location, constructor,
            new BoundRead(syntax.Location, receiver), arguments, Direct: true));
    }

    private MethodSymbol? ResolveSuper(MemberSyntax syntax, string? accessor)
    {
        if (_beforeSuper || _method?.Receiver is null || _owner?.Base is not { } owner)
        {
            Report(syntax.Location, "super member access requires a derived instance after base construction.");
            return null;
        }
        var symbol = owner.EffectiveMembers.GetValueOrDefault(Text(syntax.Name));
        var method = accessor switch
        {
            "get" => (symbol as PropertySymbol)?.Getter,
            "set" => (symbol as PropertySymbol)?.Setter,
            _ => symbol as MethodSymbol,
        };
        if (method is not { Receiver: not null, IsAbstract: false } || method.Accessibility == TokenKind.PrivateKeyword)
        {
            Report(syntax.Location, "super requires an accessible concrete inherited method or accessor.");
            return null;
        }
        return method;
    }

    private BoundExpression BindSuperCall(MemberSyntax syntax, InvocationSyntax? invocation, bool allowFailure = false)
    {
        var method = ResolveSuper(syntax, invocation is null ? "get" : null);
        if (method is null)
            return new BoundError(syntax.Location, Error);
        if (method.FailureType is not null && !allowFailure)
            return Fail(syntax, "A failable call requires a failed handler.");
        return new BoundObjectCall(syntax.Location, method, new BoundRead(syntax.Location, _method!.Receiver!),
            invocation is null ? [] : BindObjectArguments(invocation.Location, invocation.Arguments, method), Direct: true);
    }

    private BoundStatement BindSuperAssignment(AssignmentSyntax syntax, MemberSyntax member)
    {
        if (ResolveSuper(member, "set") is not { } setter)
            return new BoundCompileTimeStatement(syntax.Location);
        RequireExplicitSliceAccess(syntax.Value, setter.Parameters[0].Type);
        return new BoundExpressionStatement(syntax.Location, new BoundObjectCall(syntax.Location, setter,
            new BoundRead(member.Location, _method!.Receiver!), [BindExpression(syntax.Value, setter.Parameters[0].Type)],
            Direct: true));
    }
}
