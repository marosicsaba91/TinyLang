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
                    sb.Append(c.Name.Text).Append('(');
                    for (int i = 0; i < c.Arguments.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        Print(c.Arguments[i], sb);
                    }
                    sb.Append(')');
                    break;
                case UnaryExpression u:
                    sb.Append('(').Append(LanguageSchema.OperatorText(u.Operator));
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
                case UniRefExpression _:
                    sb.Append("@UniRef");
                    break;
                case ForkExpression f:
                    sb.Append("fork ");
                    if (f.Call != null) Print(f.Call, sb);
                    else sb.Append("{…}");
                    break;
                default:
                    sb.Append("<error>");
                    break;
            }
        }
    }
}
