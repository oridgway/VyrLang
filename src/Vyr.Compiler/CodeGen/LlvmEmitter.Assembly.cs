// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Vyr.Compiler.Lowering;

namespace Vyr.Compiler.CodeGen;

internal sealed partial class LlvmEmitter
{
    private static string EscapeLlvmString(string value) =>
        string.Concat(Encoding.UTF8.GetBytes(value).Select(octet => octet is >= 32 and <= 126 and not (34 or 92)
            ? ((char)octet).ToString() : $"\\{octet:X2}"));

    private void EmitInlineAssembly(InlineAssembly assembly)
    {
        var outputs = assembly.Operands.Where(operand => operand.Result.HasValue).ToArray();
        var inputs = assembly.Operands.Where(operand => operand.Mode == "input").ToArray();
        var tied = outputs.Select((operand, index) => (operand, index)).Where(item => item.operand.Input.HasValue).ToArray();
        var constraints = outputs.Select(operand => $"=&{{{operand.Register}}}")
            .Concat(inputs.Select(operand => $"{{{operand.Register}}}"))
            .Concat(tied.Select(item => item.index.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .Concat(assembly.Clobbers.Select(clobber => $"~{{{(clobber == "flags" ? "cc" : clobber)}}}"));
        var arguments = inputs.Select(operand => Typed(operand.Input!.Value))
            .Concat(tied.Select(item => Typed(item.operand.Input!.Value)));
        string resultType = outputs.Length switch
        {
            0 => "void",
            1 => Type(outputs[0].Result!.Value.Type),
            _ => $"{{ {string.Join(", ", outputs.Select(operand => Type(operand.Result!.Value.Type)))} }}",
        };
        string result = outputs.Length switch { 0 => "", 1 => Value(outputs[0].Result!.Value), _ => Scratch() };
        string prefix = result.Length == 0 ? "" : $"{result} = ";
        Op($"{prefix}call {resultType} asm sideeffect \"{EscapeLlvmString(assembly.Template)}\", \"{string.Join(",", constraints)}\"({string.Join(", ", arguments)})");
        if (outputs.Length > 1)
            for (int i = 0; i < outputs.Length; i++)
                Op($"{Value(outputs[i].Result!.Value)} = extractvalue {resultType} {result}, {i}");
    }
}
