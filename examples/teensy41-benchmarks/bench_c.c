// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

// Equivalent independently compiled Clang C benchmarks for C-016F.
// Compiled with -ffp-contract=off to match Vyr strict floating-point defaults.
// Uses identical runtime-seeded inputs, loop bounds, and memory orderings.

#include <stdint.h>

typedef uint32_t (*c_dispatch_fn)(uint32_t state, uint32_t x);

static uint32_t c_op_add(uint32_t state, uint32_t x) { return state + x * 3u + 1u; }
static uint32_t c_op_xor(uint32_t state, uint32_t x) { return (state ^ (x + 7u)) * 5u; }

/* ID 1: Integer arithmetic (wrapping LCG + mix) */
__attribute__((noinline))
uint32_t c_bench_int(uint32_t seed) {
    uint32_t x = seed;
    uint32_t acc = 0;
    for (uint32_t i = 0; i < 128u; i++) {
        x = x * 1664525u + 1013904223u;
        acc = acc + (x ^ (x >> 13));
    }
    return acc;
}

/* ID 2: Floating-point arithmetic (strict IEEE, no contraction) */
__attribute__((noinline))
float c_bench_fp(float seed) {
    float x = seed;
    float acc = 0.0f;
    for (uint32_t i = 0; i < 64u; i++) {
        float y = x * 0.99123f;
        x = y + 0.015625f;
        acc = acc + x;
    }
    return acc;
}

/* ID 3: 16-tap FIR filter over 64-sample buffer */
__attribute__((noinline))
float c_bench_fir(const float *input, const float *coeffs, float *output) {
    float sum = 0.0f;
    for (uint32_t n = 0; n < 64u; n++) {
        float acc = 0.0f;
        for (uint32_t k = 0; k < 16u; k++) {
            uint32_t idx = (n + 64u - k) & 63u;
            acc = acc + input[idx] * coeffs[k];
        }
        output[n] = acc;
        sum = sum + acc;
    }
    return sum;
}

/* ID 4: 4-channel audio mixing into stereo 64-sample buffer */
__attribute__((noinline))
float c_bench_mix(
    const float *c0, const float *c1, const float *c2, const float *c3,
    float g0, float g1, float g2, float g3,
    float *outL, float *outR) {
    float checksum = 0.0f;
    for (uint32_t i = 0; i < 64u; i++) {
        float l = c0[i] * g0 + c2[i] * g2;
        float r = c1[i] * g1 + c3[i] * g3;
        outL[i] = l;
        outR[i] = r;
        checksum = checksum + l + r;
    }
    return checksum;
}

/* ID 5: Array / slice traversal (128 elements) */
__attribute__((noinline))
uint32_t c_bench_slice(const uint32_t *data, uint32_t len, uint32_t seed) {
    uint32_t acc = seed;
    for (uint32_t i = 0; i < len; i++) {
        acc = acc + data[i] + i;
    }
    return acc;
}

/* ID 6: Indirect function-pointer dispatch (64 iterations) */
__attribute__((noinline))
uint32_t c_bench_dispatch(uint32_t seed, uint32_t selector) {
    c_dispatch_fn table[2] = { c_op_add, c_op_xor };
    uint32_t state = seed;
    for (uint32_t i = 0; i < 64u; i++) {
        uint32_t idx = (i + selector) & 1u;
        state = table[idx](state, i);
    }
    return state;
}

/* ID 7: Native atomic operations with equivalent relaxed/acq_rel ordering */
__attribute__((noinline))
uint32_t c_bench_atomic(uint32_t *cell, uint32_t count) {
    uint32_t prev = 0;
    for (uint32_t i = 0; i < count; i++) {
        prev = __atomic_fetch_add(cell, 1u, __ATOMIC_RELAXED);
        uint32_t expected = prev + 1u;
        (void)__atomic_compare_exchange_n(cell, &expected, expected, 0, __ATOMIC_ACQ_REL, __ATOMIC_RELAXED);
    }
    return __atomic_load_n(cell, __ATOMIC_RELAXED);
}
