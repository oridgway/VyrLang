/* SPDX-FileCopyrightText: 2026 Oliver Ridgway
 * SPDX-License-Identifier: Apache-2.0
 */
#include <stdint.h>

extern int8_t vyr_narrow(int8_t value, uint8_t offset);
extern double vyr_mix(int8_t lead, int64_t pair, uint16_t spilled,
                      float single, double wide, uint32_t tail);
extern uint32_t vyr_abi_data;

int32_t c_roundtrip(void)
{
    if (vyr_narrow(-100, 31) != -69)
        return 1;
    if (vyr_mix(-7, INT64_C(0x100000023), 11, 2.5f, 9.0, 17) != 15.5)
        return 2;
    if (vyr_abi_data != 0x13579bdf)
        return 3;
    return 0;
}

static volatile uint32_t rejected_calls;

__attribute__((noinline)) static double reject_mixed_arguments(void)
{
    rejected_calls++;
    return -100.0;
}

double c_mix(int8_t lead, int64_t pair, uint16_t spilled,
             float single, double wide, uint32_t tail)
{
    if (lead != -9 || pair != INT64_C(0x200000035) || spilled != 65000 || tail != 19)
        return reject_mixed_arguments();
    return (double)single + wide;
}
