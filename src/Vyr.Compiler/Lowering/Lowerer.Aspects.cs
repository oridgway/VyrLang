// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private readonly List<(MethodSymbol Hook, ImmutableArray<Operand> Arguments)> _afterHooks = [];

        private void BeginAspects()
        {
            foreach (var aspect in method.Symbol.Aspects)
            {
                Operand? state = null;
                if (aspect.Before is { } before)
                {
                    if (before.Result.Kind != PrimitiveKind.Void)
                        state = Temp(before.Result);
                    Add(new Call(method.Symbol.Location, state, before, []));
                }
                if (aspect.After is { } after)
                    _afterHooks.Add((after, state is { } value ? [value] : []));
            }
        }

        private void Complete(Terminator completion)
        {
            for (int index = _afterHooks.Count - 1; index >= 0; index--)
            {
                var (hook, arguments) = _afterHooks[index];
                Add(new Call(completion.Location, null, hook, arguments));
            }
            End(completion);
        }
    }
}
