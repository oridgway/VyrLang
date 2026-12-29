.syntax unified
.thumb

/* Teensy 4.1 flash parameters from PJRC's public bootdata.c and RT1060 RM §9.6.3. */
.section .flashconfig,"a",%progbits
.Lfcb:
    .word 0x42464346, 0x56010000  /* tag, version */
    .org .Lfcb + 0x0c
    .word 0x00020101              /* sample clock and chip-select timing */
    .org .Lfcb + 0x44
    .word 0x01060401              /* serial NOR, four pads, flash clock */
    .org .Lfcb + 0x50
    .word 0x00800000              /* 8 MiB on FlexSPI A1 */
    .org .Lfcb + 0x80
    .word 0x0a1804eb, 0x32041eff, 0x00002601  /* quad I/O read LUT */
    .org .Lfcb + 0x1c0
    .word 256, 4096, 1            /* page, sector and IP command clock */
    .org .Lfcb + 0x1d0
    .word 65536                   /* erase block */
    .org .Lfcb + 512

.section .ivt,"a",%progbits
.global image_vector_table
image_vector_table:
    .word 0x432000d1
    .word reset_handler
    .word 0                       /* reserved */
    .word 0                       /* no DCD */
    .word boot_data
    .word image_vector_table
    .word hab_placeholder
    .word 0                       /* reserved */
.global boot_data
boot_data:
    .word __flash_start
    .word __flash_image_size
    .word 0                       /* execute in place, no plugin */

.section .csf,"a",%progbits
.global hab_placeholder
hab_placeholder:
    .space 3072                   /* unsigned image, PJRC-compatible reservation */
