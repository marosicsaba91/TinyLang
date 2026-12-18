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
            if (e != null && e.alloc != AllocKind.None) sb.Append(e.alloc == AllocKind.Alloc ? "alloc " : "reuse ");
            switch (e)
            {
                case null:
                    sb.Append("<null>");
                    break;
                case LiteralExpression lit:
                    switch (lit.kind)
                    {
                        case LiteralKind.String: sb.Append('"').Append((string)lit.value).Append('"'); break;
                        case LiteralKind.Bool: sb.Append((bool)lit.value ? "true" : "false"); break;
                        case LiteralKind.Float: sb.Append(((float)lit.value).ToString("0.0###", CultureInfo.InvariantCulture)); break;
                        default: sb.Append(((int)lit.value).ToString(CultureInfo.InvariantCulture)); break;
                    }
                    break;
                case NameExpression n:
                    sb.Append(n.name.text);
                    break;
                case CallExpression c:
                    int first = c.isMethod ? 1 : 0;
                    if (c.isWait) sb.Append("wait ");
                    if (c.isMethod)
                    {
                        Print(c.arguments[0], sb);
                        sb.Append('.');
                    }
                    sb.Append(c.name.text).Append('(');
                    for (int i = first; i < c.arguments.Count; i++)
                    {
                        if (i > first) sb.Append(", ");
                        Print(c.arguments[i], sb);
                    }
                    sb.Append(')');
                    break;
                case MemberExpression m:
                    Print(m.@object, sb);
                    sb.Append('.').Append(m.name.text);
                    break;
                case UnaryExpression u:
                    sb.Append('(').Append(u.@operator == UnaryOperator.Cast ? "(" + u.castTypeName.text + ")" : LanguageSchema.OperatorText(u.@operator));
                    Print(u.operand, sb);
                    sb.Append(')');
                    break;
                case BinaryExpression b:
                    sb.Append('(');
                    Print(b.left, sb);
                    sb.Append(' ').Append(LanguageSchema.OperatorText(b.@operator)).Append(' ');
                    Print(b.right, sb);
                    sb.Append(')');
                    break;
                case ConditionalExpression q:
                    sb.Append('(');
                    Print(q.condition, sb);
                    sb.Append(" ? ");
                    Print(q.whenTrue, sb);
                    sb.Append(" : ");
                    Print(q.whenFalse, sb);
                    sb.Append(')');
                    break;
                case VectorExpression v:
                    sb.Append('[');
                    for (int i = 0; i < v.elements.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        Print(v.elements[i], sb);
                    }
                    sb.Append(']');
                    break;
                case PairExpression p:
                    sb.Append('(');
                    Print(p.key, sb);
                    sb.Append(": ");
                    Print(p.value, sb);
                    sb.Append(')');
                    break;
                case CollectionExpression c:
                    sb.Append('[');
                    for (int i = 0; i < c.elements.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        if (c.keys != null)
                        {
                            Print(c.keys[i], sb);
                            sb.Append(": ");
                        }
                        Print(c.elements[i], sb);
                    }
                    sb.Append(']');
                    break;
                case IndexExpression ix:
                    Print(ix.@object, sb);
                    sb.Append('[');
                    Print(ix.index, sb);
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
