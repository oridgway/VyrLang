ENTRY(image_vector_table)
PROVIDE(__vyr_stack_size = 4K);
PROVIDE(vyr_systick_handler = default_handler);

MEMORY
{
    FLASH (rx) : ORIGIN = 0x60000000, LENGTH = 7936K
    OCRAM (rw) : ORIGIN = 0x20200000, LENGTH = 512K
    DTCM (rw)  : ORIGIN = 0x20000000, LENGTH = 512K
}

PHDRS
{
    code PT_LOAD FLAGS(5);
    data PT_LOAD FLAGS(6);
    csf  PT_LOAD FLAGS(4);
}

SECTIONS
{
    __flash_start = ORIGIN(FLASH);
    .flashconfig __flash_start : { KEEP(*(.flashconfig)) } > FLASH :code
    .ivt (__flash_start + 0x1000) : { KEEP(*(.ivt)) } > FLASH :code
    .text (__flash_start + 0x1400) :
    {
        KEEP(*(.text.reset))
        KEEP(*(.text.__vyr_entry .text.__vyr_panic))
        *(.text .text.*)
    } > FLASH :code
    .vectors ALIGN(1024) : { KEEP(*(.vectors)) } > FLASH :code
    .custom_rodata ALIGN(16) : { KEEP(*(.custom_rodata)) } > FLASH :code
    .rodata : { *(.rodata .rodata.*) } > FLASH :code
    /* Alternate valid DTCM metadata placement for dispatch descriptors (ABI-A10). */
    .data : ALIGN(8)
    {
        __data_start = .;
        *(.data .data.*)
        . = ALIGN(8);
        KEEP(*(.custom_data))
        . = ALIGN(4);
        KEEP(*(.vyr.descriptors))
        KEEP(*(.vyr.interface_tables))
        . = ALIGN(4);
        __data_end = .;
    } > DTCM AT> FLASH :data
    __data_load = LOADADDR(.data);

    .bss (NOLOAD) : ALIGN(8)
    {
        __bss_start = .;
        *(.bss .bss.* COMMON)
        . = ALIGN(4);
        __bss_end = .;
    } > DTCM :NONE

    .custom_noinit (NOLOAD) : ALIGN(32)
    {
        KEEP(*(.custom_noinit))
    } > DTCM :NONE

    .vyr.noinit (NOLOAD) : ALIGN(8)
    {
        KEEP(*(.vyr.noinit .vyr.noinit.*))
    } > DTCM :NONE

    .stack (ORIGIN(DTCM) + LENGTH(DTCM) - __vyr_stack_size) (NOLOAD) :
    {
        __stack_bottom = .;
        . += __vyr_stack_size;
        __stack_top = .;
    } > DTCM :NONE

    .csf ALIGN(__data_load + SIZEOF(.data), 1024) :
    {
        KEEP(*(.csf))
    } > FLASH :csf
    __flash_image_size = ADDR(.csf) + SIZEOF(.csf) - __flash_start;

    ASSERT(DEFINED(__vyr_entry) && DEFINED(__vyr_panic), "Missing native Vyr boundary")
    ASSERT(SIZEOF(.flashconfig) == 512, "Missing or invalid FlexSPI configuration block")
    ASSERT(SIZEOF(.ivt) == 44, "Missing or invalid IVT and boot data")
    ASSERT(SIZEOF(.vectors) == (16 + 160) * 4, "Invalid Cortex-M vector table")
    ASSERT(ADDR(.vyr.noinit) + SIZEOF(.vyr.noinit) <= __stack_bottom, "DTCM storage overlaps stack")
}
