; build/toolchain/vyr-hardware-extra.ll

target datalayout = "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64"
target triple = "thumbv7em-unknown-none-eabihf"

module asm ".syntax unified"
module asm ".thumb"
module asm ".pushsection .vyr_asm,\22ax\22,%progbits"
module asm ".global vyr_standalone"
module asm ".type vyr_standalone,%function"
module asm ".p2align 1"
module asm ".thumb_func"
module asm "vyr_standalone:"
module asm "    adds r0, r0, #1"
module asm "    bx lr"
module asm ".size vyr_standalone, .-vyr_standalone"
module asm ".popsection"

declare i32 @vyr_standalone(i32) nounwind

define i32 @vyr_call_standalone(i32 %value) nounwind {
    %result = call i32 @vyr_standalone(i32 %value)
    ret i32 %result
}

define float @vyr_atomic_add_f32(
    ptr %address, float %value
) nounwind {
    %old = atomicrmw fadd ptr %address,
        float %value acq_rel, align 4
    ret float %old
}

