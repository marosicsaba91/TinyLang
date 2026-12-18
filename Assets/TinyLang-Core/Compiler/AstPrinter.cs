using System.Globalization;
using System.Text;

namespace Tiny.Compiler
{
    /// <summary>Prints expressions fully bracketed, e.g. "(a + (b * c))". For tests and debugging.</summary>
    public static class AstPrinter
    {
        public static string Print(Expression e)
        {
            var sb = new StringBuilder();
            Print(e, sb);
            return sb.ToString();
        }

        static void Print(Expression e, StringBuilder sb)
        {
            if (e != null && e.Alloc != AllocKind.None) sb.Append(e.Alloc == AllocKind.Alloc ? "alloc " : "reuse ");
            switch (e)
            {
                case null:
                    sb.Append("<null>");
                    break;
                case LiteralExpression lit:
                    switch (lit.Kind)
                    {
                        case LiteralKind.String: sb.Append('"').Append((string)lit.Value).Append('"'); break;
                        case LiteralKind.Bool: sb.Append((bool)lit.Value ? "true" : "false"); break;
                        case LiteralKind.Float: sb.Append(((float)lit.Value).ToString("0.0###", CultureInfo.InvariantCulture)); break;
                        default: sb.Append(((int)lit.Value).ToString(CultureInfo.InvariantCulture)); break;
                    }
                    break;
                case NameExpression n:
                    sb.Append(n.Name.Text);
                    break;
                case CallExpression c:
                    int first = c.IsMethod ? 1 : 0;
                    if (c.IsWait) sb.Append("wait ");
                    if (c.IsMethod)
                    {
                        Print(c.Arguments[0], sb);
                        sb.Append('.');
                    }
                    sb.Append(c.Name.Text).Append('(');
                    for (int i = first; i < c.Arguments.Count; i++)
                    {
                        if (i > first) sb.Append(", ");
                        Print(c.Arguments[i], sb);
                    }
                    sb.Append(')');
                    break;
                case MemberExpression m:
                    Print(m.Object, sb);
                    sb.Append('.').Append(m.Name.Text);
                    break;
                case UnaryExpression u:
                    sb.Append('(').Append(u.Operator == UnaryOperator.Cast ? "(" + u.CastTypeName.Text + ")" : LanguageSchema.OperatorText(u.Operator));
                    Print(u.Operand, sb);
                    sb.Append(')');
                    break;
                case BinaryExpression b:
                    sb.Append('(');
                    Print(b.Left, sb);
                    sb.Append(' ').Append(LanguageSchema.OperatorText(b.Operator)).Append(' ');
                    Print(b.Right, sb);
                    sb.Append(')');
                    break;
                case ConditionalExpression q:
                    sb.Append('(');
                    Print(q.Condition, sb);
                    sb.Append(" ? ");
                    Print(q.WhenTrue, sb);
                    sb.Append(" : ");
                    Print(q.WhenFalse, sb);
                    sb.Append(')');
                    break;
                case VectorExpression v:
                    sb.Append('[');
                    for (int i = 0; i < v.Elements.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        Print(v.Elements[i], sb);
                    }
                    sb.Append(']');
                    break;
                case PairExpression p:
                    sb.Append('(');
                    Print(p.Key, sb);
                    sb.Append(": ");
                    Print(p.Value, sb);
                    sb.Append(')');
                    break;
                case CollectionExpression c:
                    sb.Append('[');
                    for (int i = 0; i < c.Elements.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        if (c.Keys != null)
                        {
                            Print(c.Keys[i], sb);
                            sb.Append(": ");
                        }
                        Print(c.Elements[i], sb);
                    }
                    sb.Append(']');
                    break;
                case IndexExpression ix:
                    Print(ix.Object, sb);
                    sb.Append('[');
                    Print(ix.Index, sb);
                    sb.Append(']');
                    break;
                case ForkExpression f:
                    sb.Append("fork {…}");
                    break;
                default:
                    sb.Append("<error>");
                    break;
            }
        }
    }
}
