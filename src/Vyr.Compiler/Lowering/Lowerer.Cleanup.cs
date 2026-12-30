// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        // Registrations live in the lexical block that dominates their use.
        // Each normal exit emits the applicable suffix in reverse order.
        private readonly List<Action<SourceLocation>> _cleanups = [];

        private void EmitCleanup(SourceLocation location, int targetDepth)
        {
            for (int index = _cleanups.Count - 1; index >= targetDepth; index--)
                _cleanups[index](location);
        }

        private void CaptureDeferred(BoundStatement action)
        {
            var cleanup = action switch
            {
                BoundRelease release => CaptureRelease(release),
                BoundExpressionStatement invocation => CaptureInvocation(invocation.Expression),
                _ => throw new InvalidOperationException("Unexpected deferred operation."),
            };
            if (_current.Exit is null)
                _cleanups.Add(cleanup);
        }

        private Action<SourceLocation> CaptureInvocation(BoundExpression invocation)
        {
            Operand? Result() => invocation.Type.IsAggregate ? Temp(invocation.Type) : null;

            switch (invocation)
            {
                case BoundCall call:
                    var directArguments = call.Arguments.Select(Value).ToImmutableArray();
                    return location => Add(new Call(location, Result(), call.Method, directArguments));
                case BoundObjectCall call:
                    var receiver = Value(call.Receiver);
                    var arguments = call.Arguments.Select(Value).ToImmutableArray();
                    if (!call.Direct && (call.Method.DispatchSlot >= 0 || call.Method.InterfaceSlot >= 0))
                        return location => Add(new DispatchCall(location, Result(), call.Method, receiver, arguments));
                    return location => Add(new Call(location, Result(), call.Method, [receiver, .. arguments]));
                case BoundIndirectCall call:
                    var callee = Value(call.Callee);
                    var indirectArguments = call.Arguments.Select(Value).ToImmutableArray();
                    return location => Add(new IndirectCall(location, Result(), callee, indirectArguments));
                default:
                    throw new InvalidOperationException("Unexpected deferred invocation.");
            }
        }
    }
}
