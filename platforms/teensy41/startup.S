.syntax unified
.thumb

.equ GPR14, 0x400ac038
.equ GPR16, 0x400ac040
.equ GPR17, 0x400ac044
.equ GPR27, 0x400ac06c
.equ VTOR, 0xe000ed08
.equ CPACR, 0xe000ed88
.equ FPDSCR, 0xe000ef3c
.equ SYST_CSR, 0xe000e010

.equ LED_MUX, 0x401f8148          /* GPIO_B0_03, digital pin 13 */
.equ LED_PAD, 0x401f8338
.equ GPIO7, 0x42004000
.equ LED_MASK, 8
.equ GPIO_GDIR, 4
.equ GPIO_SET, 0x84
.equ GPIO_CLEAR, 0x88
.equ GPIO_TOGGLE, 0x8c

.section .vectors,"a",%progbits
.balign 1024
.global vector_table
vector_table:
    .word __stack_top, reset_handler
    .word default_handler         /* NMI */
    .word default_handler         /* HardFault */
    .word default_handler         /* MemManage */
    .word default_handler         /* BusFault */
    .word default_handler         /* UsageFault */
    .space 16                     /* reserved core vectors 7–10 */
    .word default_handler         /* SVCall */
    .word default_handler         /* DebugMonitor */
    .word 0                       /* reserved */
    .word default_handler         /* PendSV */
    .word default_handler         /* SysTick */
    .rept 160
    .word default_handler
    .endr

.section .text.reset,"ax",%progbits
.global reset_handler
.type reset_handler,%function
.thumb_func
reset_handler:
    cpsid i
    /* Configure all 16 FlexRAM banks as DTCM before touching the stack. */
    ldr r0, =GPR17
    ldr r1, =0xaaaaaaaa
    str r1, [r0]
    ldr r0, =GPR16
    ldr r1, =0x00200007
    str r1, [r0]
    ldr r0, =GPR14
    ldr r1, =0x00aa0000
    str r1, [r0]
    dsb sy
    isb sy
    ldr r0, =__stack_top
    msr msp, r0
    movs r1, #0
    msr control, r1
    isb sy

    ldr r0, =VTOR
    ldr r2, =vector_table
    str r2, [r0]
    ldr r0, =SYST_CSR
    str r1, [r0]                  /* Leave SysTick and IRQ delivery disabled. */

    ldr r0, =CPACR
    ldr r2, [r0]
    orr r2, r2, #0x00f00000
    str r2, [r0]
    dsb sy
    isb sy
    ldr r0, =FPDSCR
    str r1, [r0]
    vmsr fpscr, r1                /* RN-even, no default NaN, no flush-to-zero. */

    ldr r0, =__data_load
    ldr r1, =__data_start
    ldr r2, =__data_end
.Lcopy:
    cmp r1, r2
    bhs .Lcopy_done
    ldr r3, [r0], #4
    str r3, [r1], #4
    b .Lcopy
.Lcopy_done:
    ldr r1, =__bss_start
    ldr r2, =__bss_end
    movs r3, #0
.Lclear:
    cmp r1, r2
    bhs .Lenter
    str r3, [r1], #4
    b .Lclear

.Lenter:
    bl configure_led
    bl __vyr_entry
    cmp r0, #0
    bne signal_failure
    bl configure_led
    movs r1, #LED_MASK
    str r1, [r0, #GPIO_SET]
.Lpassed:
    b .Lpassed
.size reset_handler, . - reset_handler
.ltorg

.section .text.led,"ax",%progbits
.type configure_led,%function
.thumb_func
configure_led:
    ldr r0, =LED_MUX
    movs r1, #5
    str r1, [r0]
    ldr r0, =LED_PAD
    movs r1, #0x38                /* Drive strength 7. */
    str r1, [r0]
    ldr r0, =GPR27
    ldr r1, [r0]
    orr r1, r1, #LED_MASK         /* Route bit 3 to fast GPIO7. */
    str r1, [r0]
    ldr r0, =GPIO7
    movs r1, #LED_MASK
    str r1, [r0, #GPIO_CLEAR]
    ldr r2, [r0, #GPIO_GDIR]
    orr r2, r2, r1
    str r2, [r0, #GPIO_GDIR]
    bx lr
.size configure_led, . - configure_led

.global default_handler
.type default_handler,%function
.thumb_func
default_handler:
    b signal_failure
.size default_handler, . - default_handler

/* A debugger can inspect the PanicInfo packet at r0 on entry. */
.global smoke_panic_handler
.type smoke_panic_handler,%function
.thumb_func
smoke_panic_handler:
    b signal_failure
.size smoke_panic_handler, . - smoke_panic_handler

.global signal_failure
.type signal_failure,%function
.thumb_func
signal_failure:
    cpsid i
    bl configure_led
.Lblink:
    movs r1, #LED_MASK
    str r1, [r0, #GPIO_TOGGLE]
    mov.w r2, #0x01000000         /* Visible delay at ROM clock settings. */
.Ldelay:
    subs r2, r2, #1
    bne .Ldelay
    b .Lblink
.size signal_failure, . - signal_failure
.ltorg

/* Explicitly uninitialised storage has no file bytes or startup writes. */
.section .vyr.noinit,"aw",%nobits
.balign 4
.global smoke_noinit
.type smoke_noinit,%object
smoke_noinit:
    .space 4
.size smoke_noinit, . - smoke_noinit

.section .note.GNU-stack,"",%progbits
