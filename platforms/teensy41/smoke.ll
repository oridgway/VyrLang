target datalayout = "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64"
target triple = "thumbv7em-unknown-none-eabihf"

@smoke_seed = global i32 3, align 4
@smoke_high = global i32 1, align 4
@smoke_float_bits = global i32 1069547520, align 4 ; 1.5f
@smoke_zero = global i32 0, align 4
@smoke_noinit = external global i32, align 4

%PanicInfo = type { i32, ptr, ptr, i32 }

declare void @smoke_panic_handler(ptr) noreturn nounwind

define void @__vyr_panic(i32 %reason, ptr %location) noreturn nounwind section ".text.__vyr_panic" {
entry:
    %info = alloca %PanicInfo, align 4
    %known = icmp ule i32 %reason, 10
    %code = select i1 %known, i32 %reason, i32 0
    %with_reason = insertvalue %PanicInfo { i32 0, ptr null, ptr null, i32 0 }, i32 %code, 0
    %with_location = insertvalue %PanicInfo %with_reason, ptr %location, 1
    store %PanicInfo %with_location, ptr %info, align 4
    call void @smoke_panic_handler(ptr %info)
    unreachable
}

define i32 @__vyr_entry() nounwind section ".text.__vyr_entry" {
entry:
    %seed = load volatile i32, ptr @smoke_seed, align 4
    %high = load volatile i32, ptr @smoke_high, align 4
    %zero = load volatile i32, ptr @smoke_zero, align 4
    %sum = add i32 %seed, %high
    %integer_ok = icmp eq i32 %sum, 4
    %zero_ok = icmp eq i32 %zero, 0

    %bits = load volatile i32, ptr @smoke_float_bits, align 4
    %number = bitcast i32 %bits to float
    %float_sum = fadd float %number, 2.500000e+00
    %float_ok = fcmp oeq float %float_sum, 4.000000e+00
    %first_ok = and i1 %integer_ok, %zero_ok
    %ready = and i1 %first_ok, %float_ok
    br i1 %ready, label %divide, label %failed

divide:
    %low_word = zext i32 %seed to i64
    %high_word = zext i32 %high to i64
    %shifted = shl i64 %high_word, 32
    %denominator = or i64 %shifted, %low_word
    %nonzero = icmp ne i64 %denominator, 0
    br i1 %nonzero, label %quotients, label %panic

quotients:
    %unsigned = udiv i64 30064771095, %denominator
    %signed = sdiv i64 -30064771095, %denominator
    %unsigned_ok = icmp eq i64 %unsigned, 7
    %signed_ok = icmp eq i64 %signed, -7
    %passed = and i1 %unsigned_ok, %signed_ok
    br i1 %passed, label %success, label %failed

success:
    store volatile i32 %sum, ptr @smoke_noinit, align 4
    ret i32 0

failed:
    ret i32 1

panic:
    call void @__vyr_panic(i32 2, ptr blockaddress(@__vyr_entry, %panic))
    unreachable
}
