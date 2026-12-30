// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private void LowerInlineAssembly(BoundInlineAssembly assembly)
        {
            var operands = ImmutableArray.CreateBuilder<AssemblyOperand>();
            var outputs = new List<(MemoryPlace Destination, Operand Result)>();
            foreach (var binding in assembly.Operands)
            {
                if (_current.Exit is not null)
                    return;
                var type = binding.Value.Type;
                var registerType = type.IsInteger && types.Bits(type) < 32
                    ? types[type.IsSigned ? "i32" : "u32"] : type;
                Operand? input = null;
                Operand? result = null;
                if (binding.Mode == "input")
                    input = Value(binding.Value);
                else
                {
                    var destination = CollectionPlace(binding.Value);
                    if (binding.Mode == "inout")
                        input = ReadAt(binding.Value.Location, destination);
                    result = Temp(registerType);
                    outputs.Add((destination, result.Value));
                }
                if (input is { } captured && captured.Type != registerType)
                    input = ConvertInteger(binding.Value.Location, captured, registerType);
                operands.Add(new(binding.Mode, binding.Register, input, result));
            }
            Add(new InlineAssembly(assembly.Location, assembly.Template, operands.ToImmutable(), assembly.Clobbers));
            foreach (var (destination, result) in outputs)
            {
                var written = result.Type == destination.Type ? result : ConvertInteger(assembly.Location, result, destination.Type);
                Add(new WritePlace(assembly.Location, destination, written));
            }
        }
    }
}
