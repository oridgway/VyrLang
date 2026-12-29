using System.Collections.Immutable;
using Vyr.Compiler.Lexing;
using Vyr.Compiler.Semantics;
using Vyr.Compiler.Source;

namespace Vyr.Compiler.Lowering;

public static class SemanticLowering
{
    public static LoweredProgram Lower(SemanticResult semantic)
    {
        if (!semantic.Success)
            throw new InvalidOperationException("Cannot lower an invalid compilation.");
        var program = semantic.Program;
        return new(program.Types, [.. program.Methods.Select(method => new MethodLowerer(program.Types, method).Lower())],
            program.Entry, program.Panic);
    }

    private sealed class MethodLowerer(PrimitiveTypes types, BoundMethod method)
    {
        private sealed class BlockBuilder(int id)
        {
            public int Id { get; } = id;
            public List<Instruction> Instructions { get; } = [];
            public Terminator? Exit { get; set; }
        }

        private readonly List<BlockBuilder> _blocks = [];
        private readonly List<VariableSymbol> _slots = [.. method.Symbol.Parameters];
        private BlockBuilder _current = null!;
        private int _temporary;
        private readonly ConstantEvaluator _ranges = new(types);

        internal LoweredMethod Lower()
        {
            _current = NewBlock();
            Statement(method.Body);
            if (_current.Exit is null)
                End(new Return(method.Body.Location, null));
            return new(method.Symbol, [.. _slots], [.. _blocks.Select(block =>
                new BasicBlock(block.Id, [.. block.Instructions], block.Exit ?? new Unreachable(method.Body.Location)))]);
        }

        private BlockBuilder NewBlock()
        {
            var block = new BlockBuilder(_blocks.Count);
            _blocks.Add(block);
            return block;
        }

        private Operand Temp(PrimitiveType type) => new(type, _temporary++, null);
        private void Add(Instruction instruction) => _current.Instructions.Add(instruction);
        private void End(Terminator terminator) => _current.Exit = terminator;

        private void Statement(BoundStatement statement)
        {
            if (_current.Exit is not null)
                return;

            switch (statement)
            {
                case BoundBlock block:
                    foreach (var child in block.Statements)
                        Statement(child);
                    break;
                case BoundCompileTimeStatement:
                    break;
                case BoundLocal local:
                    _slots.Add(local.Variable);
                    if (local.Initializer is { } initializer)
                        Add(new Store(local.Location, local.Variable, Value(initializer)));
                    break;
                case BoundAssign assign:
                    Add(new Store(assign.Location, assign.Variable, Value(assign.Value)));
                    break;
                case BoundReturn ret:
                    var value = ret.Value is null ? (Operand?)null : Expression(ret.Value);
                    if (_current.Exit is null)
                        End(new Return(ret.Location, value));
                    break;
                case BoundExpressionStatement expression:
                    Expression(expression.Expression);
                    break;
                case BoundIf branch:
                    LowerIf(branch);
                    break;
                case BoundWhile loop:
                    LowerWhile(loop);
                    break;
            }
        }

        private void LowerIf(BoundIf branch)
        {
            if (branch.Condition.Constant is { } known)
            {
                if (known.Boolean)
                    Statement(branch.Then);
                else if (branch.Else is { } alternative)
                    Statement(alternative);
                return;
            }

            var condition = Value(branch.Condition);
            var yes = NewBlock();
            var no = NewBlock();
            End(new Branch(branch.Location, condition, yes.Id, no.Id));
            _current = yes;
            Statement(branch.Then);
            var yesEnd = _current;
            _current = no;
            if (branch.Else is { } otherwise)
                Statement(otherwise);
            var noEnd = _current;

            if (yesEnd.Exit is not null && noEnd.Exit is not null)
                return;
            var join = NewBlock();
            yesEnd.Exit ??= new Jump(branch.Location, join.Id);
            noEnd.Exit ??= new Jump(branch.Location, join.Id);
            _current = join;
        }

        private void LowerWhile(BoundWhile loop)
        {
            if (loop.Condition.Constant is { Boolean: false })
                return;
            var test = NewBlock();
            var body = NewBlock();
            End(new Jump(loop.Location, test.Id));
            _current = test;
            BlockBuilder? done = null;
            if (loop.Condition.Constant is { Boolean: true })
                End(new Jump(loop.Location, body.Id));
            else
            {
                var condition = Value(loop.Condition);
                done = NewBlock();
                End(new Branch(loop.Location, condition, body.Id, done.Id));
            }

            _current = body;
            Statement(loop.Body);
            _current.Exit ??= new Jump(loop.Location, test.Id);
            if (done is not null)
                _current = done;
        }

        private Operand Value(BoundExpression expression) =>
            Expression(expression) ?? throw new InvalidOperationException("Expected a bound value.");

        private Operand? Expression(BoundExpression expression)
        {
            if (expression.Constant is { } constant)
                return Operand.From(constant);

            switch (expression)
            {
                case BoundRead read:
                    var readResult = Temp(read.Type);
                    Add(new Load(read.Location, readResult, read.Variable));
                    return readResult;
                case BoundPanicField field:
                    var receiver = Value(field.Receiver);
                    var fieldResult = Temp(field.Type);
                    Add(new ExtractField(field.Location, fieldResult, receiver, field.Index));
                    return fieldResult;
                case BoundUnary unary:
                    var operand = Value(unary.Operand);
                    var unaryResult = Temp(unary.Type);
                    Add(new Unary(unary.Location, unaryResult, unary.Operator, operand));
                    return unaryResult;
                case BoundBinary binary when binary.Operator is TokenKind.AmpersandAmpersand or TokenKind.PipePipe:
                    bool and = binary.Operator == TokenKind.AmpersandAmpersand;
                    var boolean = Operand.From(new(types["boolean"], and ? 0UL : 1UL));
                    return Choose(binary.Location, Value(binary.Left), binary.Type,
                        and ? () => Value(binary.Right) : () => boolean,
                        and ? () => boolean : () => Value(binary.Right));
                case BoundBinary binary:
                    var left = Value(binary.Left);
                    var right = Value(binary.Right);
                    if (left.Type.IsInteger && right.Immediate is null)
                    {
                        if (binary.Operator is TokenKind.Slash or TokenKind.Percent)
                            Check(binary.Location, CheckKind.Nonzero, right, left.Type, 2);
                        if (binary.Operator is TokenKind.ShiftLeft or TokenKind.ShiftRight)
                            Check(binary.Location, CheckKind.ShiftCount, right, left.Type, 3);
                    }
                    var binaryResult = Temp(binary.Type);
                    Add(new Binary(binary.Location, binaryResult, binary.Operator, left, right));
                    return binaryResult;
                case BoundConditional conditional:
                    return Choose(conditional.Location, Value(conditional.Condition), conditional.Type,
                        () => Value(conditional.WhenTrue), () => Value(conditional.WhenFalse));
                case BoundConversion conversion:
                    var source = Value(conversion.Operand);
                    CheckKind? kind = conversion.Conversion switch
                    {
                        ConversionKind.Integer when _ranges.Minimum(source.Type) < _ranges.Minimum(conversion.Type) ||
                            _ranges.Maximum(source.Type) > _ranges.Maximum(conversion.Type) => CheckKind.IntegerConversion,
                        ConversionKind.FloatToInt => CheckKind.FloatConversion,
                        ConversionKind.ToChar => CheckKind.UnicodeScalar,
                        _ => null,
                    };
                    if (kind is { } check)
                        Check(conversion.Location, check, source, conversion.Type, 4);
                    var converted = Temp(conversion.Type);
                    Add(new ConvertValue(conversion.Location, converted, conversion.Conversion, source));
                    return converted;
                case BoundCall call:
                    var arguments = call.Arguments.Select(Value).ToImmutableArray();
                    Operand? result = call.Type.Kind is PrimitiveKind.Void or PrimitiveKind.Never ? null : Temp(call.Type);
                    Add(new Call(call.Location, result, call.Method, arguments));
                    if (call.Type.Kind == PrimitiveKind.Never)
                        End(new Unreachable(call.Location));
                    return result;
                case BoundPanic panic:
                    End(new Panic(panic.Location, 1, panic.Message));
                    return null;
                default:
                    throw new InvalidOperationException("Unexpected bound expression in lowering.");
            }
        }

        private Operand Choose(SourceLocation location, Operand condition, PrimitiveType type, Func<Operand> yes, Func<Operand> no)
        {
            if (condition.Immediate is { } constant)
                return constant.Boolean ? yes() : no();
            var trueBlock = NewBlock();
            var falseBlock = NewBlock();
            End(new Branch(location, condition, trueBlock.Id, falseBlock.Id));
            _current = trueBlock;
            var first = yes();
            var firstEnd = _current;
            _current = falseBlock;
            var second = no();
            var secondEnd = _current;
            var join = NewBlock();
            firstEnd.Exit = new Jump(location, join.Id);
            secondEnd.Exit = new Jump(location, join.Id);
            _current = join;
            var merged = Temp(type);
            Add(new Merge(location, merged, first, firstEnd.Id, second, secondEnd.Id));
            return merged;
        }

        private void Check(SourceLocation location, CheckKind kind, Operand value, PrimitiveType target, uint reason)
        {
            var valid = NewBlock();
            var invalid = NewBlock();
            End(new Guard(location, kind, value, target, valid.Id, invalid.Id));
            invalid.Exit = new Panic(location, reason);
            _current = valid;
        }
    }
}
