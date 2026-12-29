; build/toolchain/vyr-hardware.ll

target datalayout = "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64"
target triple = "thumbv7em-unknown-none-eabihf"

@vyr_buffer = global [32 x i8] zeroinitializer,
    section ".dma", align 32

define i32 @vyr_volatile_reads(ptr %p8, ptr %p16, ptr %p32) nounwind {
    %a = load volatile i8, ptr %p8, align 1
    %b = load volatile i16, ptr %p16, align 2
    %c = load volatile i32, ptr %p32, align 4
    %d = load volatile i32, ptr %p32, align 4

    %a32 = zext i8 %a to i32
    %b32 = zext i16 %b to i32

    %sum1 = add i32 %a32, %b32
    %sum2 = add i32 %c, %d
    %result = add i32 %sum1, %sum2
    ret i32 %result
}

define void @vyr_volatile_write(ptr %address, i32 %value) nounwind {
    store volatile i32 %value, ptr %address, align 4
    ret void
}

define i8 @vyr_atomic_add8(ptr %address, i8 %value) nounwind {
    %old = atomicrmw add ptr %address, i8 %value acq_rel, align 1
    ret i8 %old
}

define i16 @vyr_atomic_add16(ptr %address, i16 %value) nounwind {
    %old = atomicrmw add ptr %address, i16 %value acq_rel, align 2
    ret i16 %old
}

define i32 @vyr_atomic_add32(ptr %address, i32 %value) nounwind {
    %old = atomicrmw add ptr %address, i32 %value acq_rel, align 4
    ret i32 %old
}

define i32 @vyr_compare_exchange(
    ptr %address, i32 %expected, i32 %replacement
) nounwind {
    %result = cmpxchg ptr %address, i32 %expected,
        i32 %replacement acq_rel acquire, align 4
    %success = extractvalue { i32, i1 } %result, 1
    %value = zext i1 %success to i32
    ret i32 %value
}

define void @vyr_fence() nounwind {
    fence seq_cst
    ret void
}

define i32 @vyr_inline_asm(i32 %value) nounwind {
    %result = call i32 asm sideeffect "rev $0, $1",
        "=&r,r"(i32 %value)
    ret i32 %result
}
