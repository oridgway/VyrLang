#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 Oliver Ridgway
# SPDX-License-Identifier: Apache-2.0
set -euo pipefail

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
clang=clang
if [[ -n ${VYR_LLVM_DIR:-} ]]; then
    clang="$VYR_LLVM_DIR/clang"
fi
if ! "$clang" --version | grep -E 'clang version 21\.1\.8([[:space:]]|$)' >/dev/null; then
    echo 'Clang 21.1.8 is required.' >&2
    exit 1
fi
out="$root/build/teensy41-native"
mkdir -p -- "$out"
for level in O0 O2; do
    "$clang" --target=thumbv7em-unknown-none-eabihf -mcpu=cortex-m7 -mthumb \
        -mfpu=fpv5-d16 -mfloat-abi=hard -ffreestanding -fno-unwind-tables \
        -fno-asynchronous-unwind-tables "-$level" -c "$root/examples/teensy41-native/abi.c" \
        -o "$out/abi-$level.o"
done
