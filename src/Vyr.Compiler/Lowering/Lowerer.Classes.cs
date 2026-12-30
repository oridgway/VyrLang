// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static partial class SemanticLowering
{
    private sealed partial class MethodLowerer
    {
        private MemoryPlace Place(BoundObjectField field)
        {
            var owner = field.Receiver.Type.Class!;
            var receiver = new MemoryPlace(null, null, owner.ObjectStorage!, 0,
                owner.ObjectRepresentation!.Value.Alignment, IndirectAddress: Value(field.Receiver));
            return FieldPlace(receiver, field.Field);
        }

        private Operand ObjectAddress(SourceLocation location, MemoryPlace place, PrimitiveType type)
        {
            var reference = Temp(type);
            Add(new AddressOfPlace(location, reference, place));
            return reference;
        }

        private Operand ConstructObject(SourceLocation location, ClassSymbol owner, MemoryPlace storage,
            Func<ImmutableArray<Operand>> arguments)
        {
            var reference = ObjectAddress(location, storage, owner.ReferenceType!);
            if (owner.HasHeader)
                Add(new InstallDescriptor(location, storage, owner));
            var captured = arguments();
            if (_current.Exit is null)
                Add(new Call(location, null, owner.Constructor!, [reference, .. captured]));
            return reference;
        }

        private void LowerEmbeddedConstruction(BoundConstructObject operation)
        {
            var location = operation.Location;
            var place = Place(operation.Destination);
            if (operation.Destination.Type.Kind != PrimitiveKind.Array)
            {
                ConstructObject(location, operation.Class, place, () => [.. operation.Arguments.Select(Value)]);
                return;
            }

            ImmutableArray<Operand> arguments = [.. operation.Arguments.Select(Value)];
            if (_current.Exit is not null)
                return;
            var usize = types["usize"];
            var index = new VariableSymbol("", location, usize, false);
            var count = Integer(usize, operation.Destination.Type.Extent);
            LowerCollectionLoop(location, index, count, (current, _) =>
            {
                var element = ElementPlace(location, place, operation.Class.ObjectStorage!, current);
                ConstructObject(location, operation.Class, element, () => arguments);
            });
        }
    }
}
