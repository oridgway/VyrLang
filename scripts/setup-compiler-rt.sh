#!/usr/bin/env bash
set -euo pipefail

version=21.1.8
triple=thumbv7em-unknown-none-eabihf
release="https://github.com/llvm/llvm-project/releases/download/llvmorg-$version"
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
cache=${VYR_RUNTIME_SOURCE_CACHE:-"$root/build/runtime-source-cache"}
llvm=${VYR_LLVM_DIR:-$(dirname "$(command -v clang)")}
destination="${XDG_DATA_HOME:-$HOME/.local/share}/vyr/toolchains/llvm-$version/teensy41"
archive=libclang_rt.builtins-armv7em.a
flags="--no-default-config --target=$triple -mcpu=cortex-m7 -mthumb -mfpu=fpv5-d16 -mfloat-abi=hard -ffreestanding"
if ! "$llvm/clang" --version | grep -E "^.*clang version $version([[:space:]]|$)" >/dev/null; then
    echo "Clang $version is required. Set VYR_LLVM_DIR to its bin directory." >&2
    exit 1
fi

work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
mkdir -p -- "$cache"

extract() {
    local component=$1 digest=$2
    local file="$component-$version.src.tar.xz"
    if [[ ! -f "$cache/$file" ]]; then
        curl --fail --location --retry 3 "$release/$file" --output "$work/$file"
        printf '%s  %s\n' "$digest" "$work/$file" | sha256sum --check
        mv -- "$work/$file" "$cache/$file"
    fi
    printf '%s  %s\n' "$digest" "$cache/$file" | sha256sum --check
    mkdir -- "$work/$component"
    tar -xf "$cache/$file" -C "$work/$component" --strip-components=1
}

extract compiler-rt dd54ae21aee1780fac59445b51ebff601ad016b31ac3a7de3b21126fd3ccb229
extract cmake 85735f20fd8c81ecb0a09abb0c267018475420e93b65050cc5b7634eab744de9
extract llvm d9022ddadb40a15015f6b27e6549a7144704ded8828ba036ffe4b8165707de21

# Upstream's architecture list uses armv7em. Clang compiles the sources
# with the Thumb triple and -mthumb from flags.
cmake_target=${triple/thumb/arm}
source_flags="$flags -ffile-prefix-map=\"$work\"=/llvm-$version"
cmake -S "$work/compiler-rt/lib/builtins" -B "$work/build" \
    -DCMAKE_SYSTEM_NAME=Generic -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_C_COMPILER="$llvm/clang" -DCMAKE_CXX_COMPILER="$llvm/clang++" \
    -DCMAKE_ASM_COMPILER="$llvm/clang" -DCMAKE_AR="$llvm/llvm-ar" \
    -DCMAKE_RANLIB="$llvm/llvm-ranlib" \
    -DCMAKE_C_COMPILER_TARGET="${cmake_target}" -DCMAKE_CXX_COMPILER_TARGET="$cmake_target" \
    -DCMAKE_ASM_COMPILER_TARGET="$cmake_target" \
    -DCMAKE_C_FLAGS="$source_flags" -DCMAKE_CXX_FLAGS="$source_flags" -DCMAKE_ASM_FLAGS="$source_flags" \
    -DCOMPILER_RT_DEFAULT_TARGET_ONLY=ON -DCOMPILER_RT_BAREMETAL_BUILD=ON \
    -DCOMPILER_RT_BUILTINS_ENABLE_PIC=OFF
cmake --build "$work/build" --parallel
built=$(find "$work/build" -type f -name 'libclang_rt.builtins*.a')
if [[ ! -f "$built" ]]; then
    echo "Expected one compiler-rt builtins archive for $triple." >&2
    exit 1
fi

mkdir -p -- "$destination"
digest=$(sha256sum "$built")
stage=$(mktemp -d "$destination/.install.XXXXXXXX")
trap 'rm -rf -- "$work" "$stage"' EXIT
cp -- "$built" "$stage/$archive"
cp -- "$work/compiler-rt/LICENSE.TXT" "$stage/LICENSE.compiler-rt.txt"
cp -- "$work/compiler-rt/CREDITS.TXT" "$stage/CREDITS.TXT"
cat > "$stage/$archive.json" <<JSON
{
  "version": "$version",
  "source": "$release/compiler-rt-$version.src.tar.xz",
  "configuration": "$triple, $flags, Release, bare-metal builtins only, PIC off, source root mapped to /llvm-$version",
  "sha256": "${digest%% *}"
}
JSON
for file in "$archive" "$archive.json" LICENSE.compiler-rt.txt CREDITS.TXT; do
    mv -- "$stage/$file" "$destination/$file"
done
printf 'Installed %s\n' "$destination/$archive"
