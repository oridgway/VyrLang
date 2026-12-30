// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Vyr.Compiler.Semantics;

namespace Vyr.Compiler.CodeGen;

internal sealed partial class LlvmEmitter
{
    private void EmitBoundaries()
    {
        if (program.Entry is { } entry)
        {
            string never = entry.Result.Kind == PrimitiveKind.Never ? " noreturn" : "";
            Line($"define i32 @__vyr_entry() nounwind{never} section \".text.__vyr_entry\" {{");
            if (entry.Result.Kind == PrimitiveKind.Void)
            {
                Op($"call void @{entry.LinkName}()");
                Op("ret i32 0");
            }
            else if (entry.Result.Kind == PrimitiveKind.Never)
            {
                Op($"call void @{entry.LinkName}()");
                Op("unreachable");
            }
            else
            {
                Op($"%result = call i32 @{entry.LinkName}()");
                Op("ret i32 %result");
            }
            Line("}");
            Line();
        }

        if (program.Panic is not { } handler)
        {
            if (_implicitPanic)
                Line("declare void @__vyr_panic(i32, i32) nounwind noreturn");
            if (_explicitPanic)
                Line("declare hidden void @__vyr_raise(i32, i32) nounwind noreturn");
            return;
        }

        Line("define void @__vyr_panic(i32 %reason, i32 %location) nounwind noreturn section \".text.__vyr_panic\" {");
        Op("%known = icmp ule i32 %reason, 10");
        Op("%code = select i1 %known, i32 %reason, i32 0");
        Op("call void @vyr.panic.dispatch(i32 %code, i32 %location, i32 0, i32 0)");
        Op("unreachable");
        Line("}");
        Line();
        if (_explicitPanic)
        {
            Line("define hidden void @__vyr_raise(i32 %message, i32 %length) nounwind noreturn {");
            Op("call void @vyr.panic.dispatch(i32 1, i32 0, i32 %message, i32 %length)");
            Op("unreachable");
            Line("}");
            Line();
        }

        Line("define internal void @vyr.panic.dispatch(i32 %code, i32 %location, i32 %message, i32 %length) nounwind noreturn {");
        Op("%p0 = insertvalue %vyr.panicinfo zeroinitializer, i32 %code, 0");
        Op("%p1 = insertvalue %vyr.panicinfo %p0, i32 %location, 1");
        Op("%p2 = insertvalue %vyr.panicinfo %p1, i32 %message, 2");
        Op("%p3 = insertvalue %vyr.panicinfo %p2, i32 %length, 3");
        Op($"call void @{handler.LinkName}(%vyr.panicinfo %p3)");
        Op("unreachable");
        Line("}");
        Line();
    }

    private void EmitMessages()
    {
        if (_messages.Count == 0)
            return;
        for (int index = 0; index < _messages.Count; index++)
        {
            var bytes = _messages[index];
            var escaped = string.Concat(bytes.Select(value => "\\" + value.ToString("X2", CultureInfo.InvariantCulture)));
            Line($"@.vyr.message.{index} = private constant [{bytes.Length} x i8] c\"{escaped}\", align 1");
        }
        var retained = Enumerable.Range(0, _messages.Count).Select(index => $"ptr @.vyr.message.{index}");
        Line($"@llvm.used = appending global [{_messages.Count} x ptr] [{string.Join(", ", retained)}], section \"llvm.metadata\"");
    }
}
