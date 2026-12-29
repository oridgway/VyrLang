
; build/toolchain/vyr-smoke.ll

target datalayout = "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64"
target triple = "thumbv7em-unknown-none-eabihf"

define i32 @vyr_add_u32(i32 %a, i32 %b) {
entry:
    %result = add i32 %a, %b
    ret i32 %result
}

define float @vyr_add_f32(float %a, float %b) {
entry:
    %result = fadd float %a, %b
    ret float %result
}

define double @vyr_add_f64(double %a, double %b) {
entry:
    %result = fadd double %a, %b
    ret double %result
}

define void @vyr_infinite_loop() {
entry:
    br label %loop

loop:
    br label %loop
}

