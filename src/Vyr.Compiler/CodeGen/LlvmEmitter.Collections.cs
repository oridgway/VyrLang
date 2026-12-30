// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

namespace Vyr.Compiler.CodeGen;

internal sealed partial class LlvmEmitter
{
    private bool _needsCharacterMove;
    private bool _needsCharacterCompare;

    private void EmitCollectionHelpers()
    {
        if (_needsCharacterMove)
            Line("""
                define internal void @vyr.move.characters(ptr %destination, ptr %source, i32 %count) nounwind null_pointer_is_valid {
                entry:
                  %backward = icmp ugt ptr %destination, %source
                  br label %test
                test:
                  %i = phi i32 [ 0, %entry ], [ %next, %copy ]
                  %more = icmp ult i32 %i, %count
                  br i1 %more, label %copy, label %done
                copy:
                  %next = add i32 %i, 1
                  %last = sub i32 %count, %next
                  %index = select i1 %backward, i32 %last, i32 %i
                  %from = getelementptr i32, ptr %source, i32 %index
                  %to = getelementptr i32, ptr %destination, i32 %index
                  %character = load volatile i32, ptr %from, align 1
                  store volatile i32 %character, ptr %to, align 1
                  br label %test
                done:
                  ret void
                }
                """);
        if (_needsCharacterCompare)
            Line("""
                define internal i1 @vyr.equal.characters(ptr %left, i32 %leftCount, ptr %right, i32 %rightCount) nounwind null_pointer_is_valid {
                entry:
                  %same = icmp eq i32 %leftCount, %rightCount
                  br i1 %same, label %test, label %different
                test:
                  %i = phi i32 [ 0, %entry ], [ %next, %compare ]
                  %more = icmp ult i32 %i, %leftCount
                  br i1 %more, label %compare, label %equal
                compare:
                  %first = getelementptr i32, ptr %left, i32 %i
                  %second = getelementptr i32, ptr %right, i32 %i
                  %a = load i32, ptr %first, align 1
                  %b = load i32, ptr %second, align 1
                  %match = icmp eq i32 %a, %b
                  %next = add i32 %i, 1
                  br i1 %match, label %test, label %different
                equal:
                  ret i1 true
                different:
                  ret i1 false
                }
                """);
    }
}
