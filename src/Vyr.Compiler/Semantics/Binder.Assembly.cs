// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Syntax;

namespace Vyr.Compiler.Semantics;

internal sealed partial class Binder
{
    private BoundStatement BindInlineAssembly(InlineAssemblySyntax syntax)
    {
        if (syntax.Body.Raw is not { IsMalformed: false } raw)
            return new BoundCompileTimeStatement(syntax.Location);

        var clobbers = ImmutableArray.CreateBuilder<string>();
        var core = new HashSet<int> { 7 }; // Thumb frame pointer
        var single = new HashSet<int>();
        foreach (var token in syntax.Clauses.SelectMany(clause => clause.Clobbers))
        {
            var register = token.DecodedText!;
            bool valid = register is "flags" or "memory" or "lr";
            if (RegisterIndex(register, 'r', 12) is { } r)
            {
                core.Add(r);
                valid = true;
            }
            else if (RegisterIndex(register, 's', 31) is { } s)
            {
                single.Add(s);
                valid = true;
            }
            else if (RegisterIndex(register, 'd', 15) is { } d)
            {
                single.Add(d * 2);
                single.Add(d * 2 + 1);
                valid = true;
            }
            if (!valid)
                Report(new(_tree.Source, token.Span), $"Unsupported assembly clobber '{register}'.");
            else if (!clobbers.Contains(register))
                clobbers.Add(register);
        }

        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        var inputs = ImmutableArray.CreateBuilder<BoundAssemblyOperand>();
        foreach (var clause in syntax.Clauses)
        {
            string mode = Text(clause.Keyword);
            foreach (var operand in clause.Operands)
            {
                var value = BindExpression(operand.Value, storagePath: mode != "input");
                var type = value.Type;
                if (!(type.IsInteger && _types.Bits(type) <= 32) && type.Kind is not (PrimitiveKind.Float or PrimitiveKind.Address))
                {
                    if (type != Error)
                        Report(operand.Location, "Unsupported inline assembly operand type or width.");
                    continue;
                }
                if (mode != "input")
                {
                    var path = GetStoragePath(value);
                    if (!path.Addressable || path.Readonly)
                        Report(operand.Location, "An assembly output requires directly writable storage.");
                    ValidateStorageOperation(value);
                }

                string name = Text(operand.Name);
                if (!positions.TryAdd(name, inputs.Count))
                    Report(operand.Location, $"Duplicate assembly operand '{name}'.");
                inputs.Add(new(mode, value, ""));
            }
        }

        // Place doubles first so a pair of single-register operands does
        // not unnecessarily fragment registers available for doubles.
        for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < inputs.Count; i++)
        {
            var operand = inputs[i];
            var type = operand.Value.Type;
            bool wide = type == _types["f64"];
            if (wide != (pass == 0))
                continue;
            string? register = null;
            if (wide)
            {
                for (int d = 0; d < 16; d++)
                    if (!single.Contains(d * 2) && !single.Contains(d * 2 + 1))
                    {
                        single.Add(d * 2);
                        single.Add(d * 2 + 1);
                        register = $"d{d}";
                        break;
                    }
            }
            else
            {
                bool floating = type.Kind == PrimitiveKind.Float;
                var available = floating ? single : core;
                for (int index = 0; index < (floating ? 32 : 13); index++)
                    if (available.Add(index))
                    {
                        register = $"{(floating ? 's' : 'r')}{index}";
                        break;
                    }
            }
            if (register is null)
                Report(syntax.Location, "Insufficient distinct non-clobbered registers for inline assembly.");
            else
                inputs[i] = operand with { Register = register };
        }

        // LLVM numbers outputs before inputs, regardless of the order in
        // which Vyr evaluates the operands.
        var constraintIndexes = new int[inputs.Count];
        int next = 0;
        for (int i = 0; i < inputs.Count; i++)
            if (inputs[i].Mode != "input")
                constraintIndexes[i] = next++;
        for (int i = 0; i < inputs.Count; i++)
            if (inputs[i].Mode == "input")
                constraintIndexes[i] = next++;

        var template = new StringBuilder();
        int start = raw.Span.Start;
        foreach (var substitution in raw.Substitutions)
        {
            AppendLiteral(start, substitution.Span.Start);
            string name = _tree.Source.Slice(substitution.Name).ToString();
            if (positions.TryGetValue(name, out int index))
                template.Append("${").Append(constraintIndexes[index]).Append('}');
            else
                Report(new(_tree.Source, substitution.Name), $"Unknown assembly operand '{name}'.");
            start = substitution.Span.End;
        }
        AppendLiteral(start, raw.Span.End);
        return new BoundInlineAssembly(syntax.Location, template.ToString(), inputs.ToImmutable(), clobbers.ToImmutable());

        void AppendLiteral(int first, int last) =>
            template.Append(_tree.Source.Text[first..last].Replace("$", "$$", StringComparison.Ordinal));
    }

    private static int? RegisterIndex(string name, char prefix, int maximum)
    {
        if (name.Length < 2 || name[0] != prefix || !int.TryParse(name.AsSpan(1), out int number) ||
            number < 0 || number > maximum || name != $"{prefix}{number}")
            return null;
        return number;
    }
}
