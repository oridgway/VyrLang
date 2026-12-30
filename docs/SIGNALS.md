# Fixed-capacity signals

C-014 implements §12.2. Signals are named class members with ordinary
accessibility and non-virtual inheritance. The declaring class controls
`emit` and `clear`, through direct `this` for an instance. A signal name
does not denote a first-class value.

## Representation and identity

On Teensy 4.1, a signal occupies an eight-byte header followed by eight
bytes per subscription, aligned to four bytes. The header stores a
`usize` count at offset 0 and an eight-bit dispatch depth at offset 4.
The compiler includes instance storage in object layout, preserving base
prefixes. At each declaring construction level the constructor writes the
empty count and depth in member order. Static lists start zero-initialized.

Each registration stores a receiver word and a concrete implementation
address word. Zero in the receiver word denotes a static subscription.
For instance subscriptions, binding captures the receiver and selects the
implementation through ordinary direct, virtual or interface resolution.
Matching compares both words. The stored implementation address already
includes any aspect composition. Recording an identity does not extend
the receiver's lifetime.

## Operations and delivery

`add` appends duplicates up to capacity. `remove` removes the latest match,
and `removeAll` compacts stably. `add` and `remove` use the C-013
`SignalError` handling machinery. Structural mutations test activity after
capturing operands, before checking capacity or matching. Inspections do
not change the list.

Each emission captures converted arguments once before reading occupancy.
A nonempty emission increments the depth after checking the representable
limit of 255, then walks the live list in order. Each callee receives the
usual copies of value arguments. The caller's captured arguments stay
live across reentrant invocations. On normal return the interrupted
subscriber resumes and the prior depth is restored. An empty emission
does not write activity. The lowering uses ordinary branches, memory
operations and calls. It allocates no heap storage and supplies no
synchronisation.

## Verification

The [normal witness](../examples/teensy41-signals/README.md) exercises
CV-48 identity, duplication, mutation and inspection, value copying,
reentrant delivery, and subscriber aspects. The
[activity panic](../examples/teensy41-signal-panic/README.md) and
[depth panic](../examples/teensy41-signal-depth/README.md) witnesses check
the reasons and observable effects before signaling success. The latter
uses a 128 KiB reserved DTCM stack to exercise 255 active deliveries.
Managed tests cover representative eligibility, layout and authority
rules from CV-48 and CV-56. All witnesses built reproducibly at O0 and O2
with no undefined ELF symbols and passed Cortex-M7 emulation. Physical
verification is pending. Lifetime and concurrency UB cases have no
prescribed runtime result.
