; build/toolchain/vyr-helpers.ll

target datalayout = "e-m:e-p:32:32-Fi8-i64:64-v128:64:128-a:0:32-n32-S64"
target triple = "thumbv7em-unknown-none-eabihf"

define i64 @vyr_udiv64(i64 %a, i64 %b) nounwind {
    %result = udiv i64 %a, %b
    ret i64 %result
}

define i64 @vyr_sdiv64(i64 %a, i64 %b) nounwind {
    %result = sdiv i64 %a, %b
    ret i64 %result
}

