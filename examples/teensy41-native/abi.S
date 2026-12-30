/* SPDX-FileCopyrightText: 2026 Oliver Ridgway
 * SPDX-License-Identifier: Apache-2.0
 */
.syntax unified
.thumb
.fpu fpv5-d16
.text
.global abi_preservation
.type abi_preservation,%function
.thumb_func
abi_preservation:
    push.w {r4-r11, lr}
    sub sp, #4
    vpush {d8-d15}
    mov.w r4, #20
    mov.w r5, #21
    mov.w r6, #22
    mov.w r7, #23
    mov.w r8, #24
    mov.w r9, #25
    mov.w r10, #26
    mov.w r11, #27
    movs r0, #91
    movs r1, #83
    vmov d8, r0, r1
    vmov d9, r0, r1
    vmov d10, r0, r1
    vmov d11, r0, r1
    vmov d12, r0, r1
    vmov d13, r0, r1
    vmov d14, r0, r1
    vmov d15, r0, r1
    bl vyr_preserve
    cmp.w r4, #20
    bne .Lfailed
    cmp.w r5, #21
    bne .Lfailed
    cmp.w r6, #22
    bne .Lfailed
    cmp.w r7, #23
    bne .Lfailed
    cmp.w r8, #24
    bne .Lfailed
    cmp.w r9, #25
    bne .Lfailed
    cmp.w r10, #26
    bne .Lfailed
    cmp.w r11, #27
    bne .Lfailed
    vmov r0, r1, d8
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d9
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d10
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d11
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d12
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d13
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d14
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    vmov r0, r1, d15
    cmp r0, #91
    bne .Lfailed
    cmp r1, #83
    bne .Lfailed
    movs r0, #0
    b .Ldone
.Lfailed:
    movs r0, #1
.Ldone:
    vpop {d8-d15}
    add sp, #4
    pop.w {r4-r11, pc}
.size abi_preservation, .-abi_preservation

.global abi_stack_mod8
.type abi_stack_mod8,%function
.thumb_func
abi_stack_mod8:
    mov r0, sp
    and r0, r0, #7
    bx lr
.size abi_stack_mod8, .-abi_stack_mod8

.section .note.GNU-stack,"",%progbits
