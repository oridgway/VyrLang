// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

#include <stdint.h>

extern int32_t vyr_hw_stress(
    int8_t a, uint8_t b, int16_t c, uint16_t d,
    int32_t e, int32_t f, int32_t g, int32_t h,
    float s0, float s1, float s2, float s3,
    float s4, float s5, float s6, float s7,
    double d0, double d1, double d2, double d3,
    int32_t stackArg);

int32_t c_abi_cb(int8_t x, uint16_t y, int32_t z, float w) {
    return (int32_t)x + (int32_t)y + z + (int32_t)w;
}

int32_t c_abi_drive(void) {
    /*
     * sum = (-5) + 250 + (-300) + 50000 + 1+2+3+4 + 77 + 36 + 42 = 50110
     * cb  = (-5) + 50000 + 77 + 1 = 50073
     * wait: let's double-check: 50110 + 50073 = 100183
     * Keep exact arithmetic documented in README.
     */
    return vyr_hw_stress(-5, 250, -300, 50000, 1, 2, 3, 4,
        1.0f, 2.0f, 3.0f, 4.0f, 5.0f, 6.0f, 7.0f, 8.0f,
        9.0, 10.0, 11.0, 12.0, 77);
}
