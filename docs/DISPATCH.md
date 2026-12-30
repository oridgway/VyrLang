# Inheritance and dispatch

C-011 extends the class model with single inheritance, abstract classes,
explicit overrides, and nominal interfaces. The binder resolves bases and
interface names across participating modules before checking contracts. An
effective member view incorporates inherited methods and accessors. Static
lookup continues to use the declaring class. Visibility is checked against
each member's declaration and, for private or protected instance access,
the direct `this` expression.

## Representation

Derived objects preserve the full base prefix, including its trailing
padding and inherited field offsets. Direct fields and embedded objects
follow in declaration order. A final derived class or final interface
implementer retains the four-byte object header. A standalone final class
without interfaces has no header. Class and interface references remain one
four-byte word. Upcasts and eligible interface conversions preserve the
complete object address and need no pointer adjustment. Complete object
representation is an internal layout dependency for abstract bases. Source
queries for abstract and interface object size and alignment are rejected.

## Slot assignment and calls

For each class, resolution starts with the base class's slot list. A valid
override replaces that slot. A newly overridable method or accessor
appends a slot. A sealed override keeps its inherited slot. New statically
selected methods and accessors have no class slot. A getter and setter
are separate contracts.

The object header points to a stable anchor in the shared read-only
`.vyr.descriptors` section. Class dispatch slot `k` is at word offset
`-(k + 1)` from that anchor. The anchor word points to the concrete class's
interface table when it participates in any interfaces. Otherwise the
anchor word is zero.

The compiler assigns a dense whole-compilation index to every declared
interface method and accessor. The class's read-only
`.vyr.interface_tables` table maps each implemented index to the effective
concrete method or accessor, including eligible final implementations.
Unimplemented indices use zero entries and are unreachable through a valid
typed reference. Index assignments follow deterministic module and member
collection order. They are private to the compilation.

Class dispatch loads the descriptor and a fixed slot. Interface dispatch
loads the descriptor, then its table address, then a fixed slot. Neither
path depends on inheritance depth or interface count at runtime.
Function and table addresses are linker relocations. Objects contain no
per-interface data. Metadata contains dispatch entries only.

## Construction

Allocation installs the actual concrete descriptor before evaluating
constructor arguments. A derived constructor's pre-super statements and
arguments execute before its direct call to the base constructor. The
derived field initialisers then execute before the remaining derived
statements. A base constructor never replaces the descriptor, so its
virtual calls use the actual concrete implementation. Readonly
initialisation authority remains with the declaring constructor. Direct
`super` method and accessor calls bypass dispatch for that invocation.
Calls within the selected implementation use normal dispatch.

## Verification

| Authority | Coverage |
|---|---|
| LANGUAGE.md §§3 and 9.6, CV-31 | Imported bases and interfaces, complete base-prefix padding, cycles, protected access and exported contracts |
| §§9.4, 9.6 and 9.7, CV-32 and CV-34 | Constructor sequencing, base-call restrictions, actual-class dispatch, override exactness and sealing |
| §§9.3 and 9.7, CV-33 | Independent getter and setter overrides, direct super accessors and dynamic properties |
| §§9.8–9.9, CV-35 and CV-37 | Abstract fulfilment, inherited participation, multiple interfaces, final implementations, thin conversions and fixed slots |
| §§8.1, 9.5 and 9.9, CV-38–42 where applicable | Reference collections, argument sequencing, embedded derived objects, ELF sections and linker relocations |

The clean .NET 10 Release build passed with zero warnings and errors.
All 456 xUnit cases passed with the opt-in toolchain fixtures enabled.
Package restore used the local cache with NuGet audit disabled because the
audit endpoint was unreachable. The in-process runner avoids the sandbox's
named-pipe restriction.

The multi-module witness runs at O0 and O2 with host-retargeted execution
on a low-address stack. ARM tests inspect class and interface slot loads,
direct super calls, indirect branch instructions, read-only metadata
sections, function and table relocations, and resolved ELF symbols.
The witness checks receiver capture by changing the original interface slot
while evaluating a setter argument. Repeated builds produce byte-identical
HEX at each optimisation level.
Physical execution remains pending for the
[Teensy dispatch witness](../examples/teensy41-dispatch/README.md).

Voidable references, recoverable-failure contracts, aspects, section
placement of individual methods, allocator-backed acquisition, release and
general native interoperability remain outside this subset. Interface
contract flags requiring those later features are diagnosed. C-012 and
the C-012R runtime migration remain separate phases.
