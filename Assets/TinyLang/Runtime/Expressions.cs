using System;
using System.Collections;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    // Expression evaluation. Every expression runs atomically (spec 5.1), so plain recursion is fine
    // here: the tree height is bounded by the parser (Parser.MaxDepth).
    public sealed partial class Execution
    {
        /// <summary>Evaluates e and converts the result to e.ConvertedType.</summary>
        object Evaluate(Expression e)
        {
            object v = EvaluateCore(e);
            return Convert(v, e.Type, e.ConvertedType);
        }

        bool EvaluateBool(Expression e) => (bool)Evaluate(e);

        static object Convert(object value, TinyType from, TinyType to)
        {
            if (from == to || to == null) return value;
            if (from == TinyType.@int && to == TinyType.@float) return (float)(int)value;
            if (from == TinyType.task && to == TinyType.@bool) return !(value is TaskHandle t) || !t.IsRunning;
            FunctionSymbol cast = from.FindCast(to, true);
            if (cast != null) return CallHost(cast, [value], default);
            if (to == TinyType.@float && (cast = from.FindCast(TinyType.@int, true)) != null) return (float)(int)CallHost(cast, [value], default);
            return value; // vector literals are built as their target type already
        }

        static float ToFloat(object v) => v is int i ? i : (float)v;

        object EvaluateCore(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                    return lit.Value;

                case NameExpression n:
                    if (n.Variable != null)
                    {
                        if (TryRead(n.Variable, out object v)) return v;
                        throw new TinyRuntimeException(n.Span, $"'{n.Variable.name}' is not in scope");
                    }
                    if (n.Global != null) return ReadGlobal(n.Global, n.Span);
                    if (n.TypeName != null) return null;
                    throw new TinyRuntimeException(n.Span, $"'{n.Name.Text}' is not bound");

                case CallExpression call:
                    return EvaluateCall(call);

                case TupleItemExpression item:
                    return _tupleValues[item.Index];

                case MemberExpression m:
                    return Get(m.Property, Evaluate(m.Object), m.Name.Span);

                case UnaryExpression u:
                    return EvaluateUnary(u);

                case BinaryExpression b:
                    return EvaluateBinary(b);

                case ConditionalExpression c:
                    return EvaluateBool(c.Condition) ? Evaluate(c.WhenTrue) : Evaluate(c.WhenFalse);

                case VectorExpression vec:
                    return Construct(vec);

                case CollectionExpression col:
                    return Build(col);

                case PairExpression p:
                    return new TinyPair(Evaluate(p.Key), Evaluate(p.Value));

                case IndexExpression ix:
                    return Collections.Get(Evaluate(ix.Object), Evaluate(ix.Index), ix.Object.Type, ix.Index.Span);

                case ForkExpression fork:
                    throw NotYet(fork.Span, "'fork'");

                default:
                    throw new TinyRuntimeException(e.Span, "This expression can't run");
            }
        }

        object ReadGlobal(GlobalSymbol g, TextSpan span)
        {
            if (!(g.hostData is HostGetter getter))
                throw new TinyRuntimeException(span, $"The global '{g.name}' has no value: the language didn't implement it");
            object value;
            try
            {
                value = getter();
            }
            catch (Exception ex)
            {
                throw new TinyRuntimeException(span, $"Reading '{g.name}' failed: {ex.Message}");
            }
            if (!RuntimeValues.Fits(value, g.type, out object converted))
                throw new TinyRuntimeException(span, $"The global '{g.name}' gave {Describe(value)} instead of {g.type.name}");
            return converted;
        }

        object Construct(VectorExpression v)
        {
            var args = new object[v.Elements.Count];
            for (int i = 0; i < args.Length; i++) args[i] = Evaluate(v.Elements[i]);
            if (v.Constructor == null) throw new TinyRuntimeException(v.Span, "This vector literal has no type");
            return Construct(v.Constructor, args, v.Span);
        }

        static object Construct(ConstructorSymbol ctor, object[] args, TextSpan span)
        {
            if (!(ctor.hostData is HostFunction f))
                throw new TinyRuntimeException(span, $"The constructor {ctor} has no implementation");
            object result;
            try
            {
                result = f(args);
            }
            catch (Exception ex)
            {
                throw new TinyRuntimeException(span, $"Making {ctor.type.name} failed: {ex.Message}");
            }
            return result;
        }

        /// <summary>A new collection of the literal's (target) type, with its items in order; a repeated map key keeps the last value.</summary>
        object Build(CollectionExpression c)
        {
            object made = Collections.Create(c.Type);
            for (int i = 0; i < c.Elements.Count; i++)
            {
                object item = Evaluate(c.Elements[i]);
                if (made is IDictionary map) map[Evaluate(c.Keys[i])] = item;
                else if (c.Keys != null && made is IList pairs) pairs.Add(new TinyPair(Evaluate(c.Keys[i]), item));
                else if (c.Keys != null) Collections.AddToSet(made, new TinyPair(Evaluate(c.Keys[i]), item));
                else if (made is IList list) list.Add(item);
                else Collections.AddToSet(made, item);
            }
            return made;
        }

        object EvaluateCall(CallExpression call)
        {
            FunctionSymbol fn = call.Function;
            if (fn == null && call.Constructor == null) throw new TinyRuntimeException(call.Span, $"'{call.Name.Text}' is not bound");
            if (fn != null && fn.kind != FunctionKind.Normal)
            {
                // A wait gives its progress: the flow's wait while it goes on, 1 once it is over.
                TinyWait w = Current.Wait;
                return w != null && w.Call == call ? w.Progress : 1f;
            }

            var args = new object[call.Arguments.Count];
            for (int i = 0; i < args.Length; i++) args[i] = Evaluate(call.Arguments[i]);
            if (call.Constructor != null) return Construct(call.Constructor, args, call.Name.Span);

            if (fn.hostData == null && call.IsMethod && fn.isIntrinsic) return Collections.Call(fn, args, call.Name.Span);
            if (fn.hostData == null && BuiltIns.TryInvoke(fn, args, out object builtIn)) return builtIn;
            object result = CallHost(fn, args, call.Name.Span);
            if (fn.returnType == TinyType.@void) return null;
            if (!RuntimeValues.Fits(result, fn.returnType, out object converted))
                throw new TinyRuntimeException(call.Name.Span, $"'{fn.name}' returned {Describe(result)} instead of {fn.returnType.name}");
            return converted;
        }

        static object Get(PropertySymbol p, object obj, TextSpan span)
        {
            if (p.getter.isIntrinsic) return obj is TinyPair pair ? (p.name == "key" ? pair.key : pair.value) : Collections.Count(obj);
            object result = CallHost(p.getter, [obj], span);
            if (!RuntimeValues.Fits(result, p.type, out object converted))
                throw new TinyRuntimeException(span, $"'{p.name}' gave {Describe(result)} instead of {p.type.name}");
            return converted;
        }

        static object CallHost(FunctionSymbol fn, object[] args, TextSpan span)
        {
            if (!(fn.hostData is HostFunction f))
                throw new TinyRuntimeException(span, $"'{fn.name}' has no implementation in this language");
            try
            {
                return f(args);
            }
            catch (TinyRuntimeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TinyRuntimeException(span, $"'{fn.name}' failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        object EvaluateUnary(UnaryExpression u)
        {
            object v = Evaluate(u.Operand);
            if (u.OperatorFunction != null) return CallHost(u.OperatorFunction, [v], u.OperatorSpan);
            if (u.Operator == UnaryOperator.Not) return !(bool)v;
            if (u.Operator == UnaryOperator.Cast) return u.Type == TinyType.@int && v is float f ? unchecked((int)f) : v;
            if (v is int i) return unchecked(-i);
            return -(float)v;
        }

        object EvaluateBinary(BinaryExpression b)
        {
            // & and | short-circuit, like C#'s && and ||.
            if (b.Operator == BinaryOperator.And) return EvaluateBool(b.Left) && EvaluateBool(b.Right);
            if (b.Operator == BinaryOperator.Or) return EvaluateBool(b.Left) || EvaluateBool(b.Right);

            object l = Evaluate(b.Left);
            object r = Evaluate(b.Right);

            if (b.OperatorFunction != null) return CallHost(b.OperatorFunction, [l, r], b.OperatorSpan);
            if (b.IsStringConcat) return ValueText.Of(l, b.Left.ConvertedType) + ValueText.Of(r, b.Right.ConvertedType);

            switch (b.Operator)
            {
                case BinaryOperator.Equal: return ValuesEqual(l, r);
                case BinaryOperator.NotEqual: return !ValuesEqual(l, r);
            }

            if (l is int li && r is int ri)
            {
                switch (b.Operator)
                {
                    case BinaryOperator.Less: return li < ri;
                    case BinaryOperator.LessEqual: return li <= ri;
                    case BinaryOperator.Greater: return li > ri;
                    case BinaryOperator.GreaterEqual: return li >= ri;
                    default: return IntArithmetic(b.Operator, li, ri, b.OperatorSpan);
                }
            }

            float lf = ToFloat(l), rf = ToFloat(r);
            switch (b.Operator)
            {
                case BinaryOperator.Less: return lf < rf;
                case BinaryOperator.LessEqual: return lf <= rf;
                case BinaryOperator.Greater: return lf > rf;
                case BinaryOperator.GreaterEqual: return lf >= rf;
                default: return FloatArithmetic(b.Operator, lf, rf);
            }
        }

        static bool ValuesEqual(object l, object r)
        {
            if (l is float lf && r is float rf) return lf == rf; // NaN != NaN, like C#
            if (l is int li && r is int ri) return li == ri;
            if (l is TaskHandle || r is TaskHandle) return ReferenceEquals(l, r);
            return Equals(l, r);
        }

        /// <summary>int arithmetic like C# (unchecked: overflow wraps), but division by zero is a runtime error.</summary>
        static int IntArithmetic(BinaryOperator op, int a, int b, TextSpan span)
        {
            switch (op)
            {
                case BinaryOperator.Add: return unchecked(a + b);
                case BinaryOperator.Subtract: return unchecked(a - b);
                case BinaryOperator.Multiply: return unchecked(a * b);
                case BinaryOperator.Divide:
                    if (b == 0) throw new TinyRuntimeException(span, "Division by zero");
                    if (b == -1) return unchecked(-a); // int.MinValue / -1 would throw in C#
                    return a / b;
                case BinaryOperator.Modulo:
                    if (b == 0) throw new TinyRuntimeException(span, "Division by zero (in %)");
                    if (b == -1) return 0;
                    return a % b;
                case BinaryOperator.Power:
                    if (b < 0)
                    {
                        // 1 / a^|b|, truncated like int division.
                        if (a == 0) throw new TinyRuntimeException(span, "Division by zero (0 ^ negative)");
                        if (a == 1) return 1;
                        if (a == -1) return (b & 1) == 0 ? 1 : -1;
                        return 0;
                    }
                    int result = 1;
                    for (; b > 0; b >>= 1, a = unchecked(a * a))
                        if ((b & 1) == 1) result = unchecked(result * a);
                    return result;
                default:
                    throw new TinyRuntimeException(span, $"'{LanguageSchema.OperatorText(op)}' is not arithmetic");
            }
        }

        /// <summary>float arithmetic like C# (IEEE: x / 0 is infinity, 0 / 0 is NaN).</summary>
        static float FloatArithmetic(BinaryOperator op, float a, float b)
        {
            switch (op)
            {
                case BinaryOperator.Add: return a + b;
                case BinaryOperator.Subtract: return a - b;
                case BinaryOperator.Multiply: return a * b;
                case BinaryOperator.Divide: return a / b;
                case BinaryOperator.Power: return (float)Math.Pow(a, b);
                default: return a % b;
            }
        }
    }
}
