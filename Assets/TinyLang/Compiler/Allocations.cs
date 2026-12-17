using System.Collections.Generic;

namespace Tiny.Compiler
{
    /// <summary>
    /// Every heap allocation a script makes itself is marked (Csaba, 2026-12-15): 'alloc' before a collection literal,
    /// a class constructor or string building, covering the whole expression after it; 'reuse' as the value of '=' or of a
    /// declaration refills the collection (or, with a registered reset, the object) the variable holds. What C# does
    /// inside a call doesn't count.
    /// </summary>
    sealed class Allocations
    {
        readonly DiagnosticBag _d;

        Allocations(DiagnosticBag d) => _d = d;

        public static void Check(Script script, DiagnosticBag d)
        {
            var a = new Allocations(d);
            foreach (HeaderRow row in script.Header)
            {
                a.Value(row.Default, false);
                a.Value(row.Computed, false);
            }
            a.Statements(script.Statements);
        }

        void Statements(List<Statement> statements)
        {
            foreach (Statement s in statements) Statement(s);
        }

        void Block(Block b)
        {
            if (b != null) Statements(b.Statements);
        }

        void Statement(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    if (d.Compound != null) Statement(d.Compound);
                    else Value(d.Initializer, true);
                    break;
                case Assignment a:
                    Expr(a.Object, false);
                    Expr(a.Index, false);
                    if (a.IsStringConcat)
                    {
                        bool marked = a.Value.Alloc == AllocKind.Alloc;
                        if (!marked)
                            _d.Error(a.OperatorSpan, $"'+=' builds a new string on the heap: write 'alloc' before the value ({a.Target.Text} += alloc …)");
                        Expr(a.Value, true, marked);
                    }
                    else Value(a.Value, a.Operator == AssignmentOperator.Assign && a.Object == null && a.Index == null);
                    break;
                case TupleAssignment t:
                    foreach (Assignment target in t.Targets)
                    {
                        Expr(target.Object, false);
                        Expr(target.Index, false);
                    }
                    Expr(t.Value, false);
                    break;
                case ExpressionStatement e: Expr(e.Expression, false); break;
                case IfStatement i:
                    foreach (IfBranch b in i.Branches)
                    {
                        Expr(b.Condition, false);
                        Block(b.Body);
                    }
                    Block(i.Else);
                    break;
                case WhileStatement w:
                    Expr(w.Condition, false);
                    Block(w.Body);
                    break;
                case ForStatement f:
                    if (f.Initializer != null) Statement(f.Initializer);
                    Expr(f.Condition, false);
                    if (f.Step != null) Statement(f.Step);
                    Expr(f.Collection, false);
                    Block(f.Body);
                    break;
                case StopStatement st:
                    foreach (Expression t in st.Tasks) Expr(t, false);
                    break;
                case LogStatement l:
                    if (l.Value.Type == null || l.Value.Type.IsError || l.Value.Type == TinyType.@string)
                        Expr(l.Value, false);
                    else
                    {
                        bool marked = l.Value.Alloc == AllocKind.Alloc;
                        if (!marked)
                        {
                            _d.Error(l.Value.Span, $"'log' turns this {l.Value.Type.name} into a new string on the heap: write 'alloc' before it (log alloc …)");
                        }
                        Expr(l.Value, true, true);
                    }
                    break;
            }
        }

        /// <summary>The value of '=' or of a declaration: 'reuse' is allowed when it refills a variable.</summary>
        void Value(Expression e, bool refills)
        {
            if (e == null) return;
            if (e.Alloc != AllocKind.Reuse)
            {
                Expr(e, false);
                return;
            }
            if (!refills)
                _d.Error(e.AllocSpan, "'reuse' refills the collection a variable holds: it is the value of '=' or of a declaration of a variable");
            else if (Site(e) == Kind.String)
                _d.Error(e.AllocSpan, "A string can't be refilled: write 'alloc' to build a new one");
            else if (Site(e) == Kind.Object && Constructor(e).reset == null)
                _d.Error(e.AllocSpan, $"'{e.ConvertedType.name}' has no reset registered from C#, so 'reuse' can't refill it: write 'alloc'");
            else if (Site(e) == Kind.None)
                _d.Error(e.AllocSpan, "'reuse' refills a collection literal or a class object: this makes neither");
            Children(e, false);
        }

        enum Kind { None, Collection, Object, String }

        static Kind Site(Expression e)
        {
            switch (e)
            {
                case CollectionExpression c when c.ConvertedType != null && c.ConvertedType.IsCollection: return Kind.Collection;
                case BinaryExpression b when b.IsStringConcat: return Kind.String;
                case CallExpression c when c.Constructor?.type.kind == TypeKind.Reference: return Kind.Object;
                case VectorExpression v when v.Constructor?.type.kind == TypeKind.Reference: return Kind.Object;
                default: return Kind.None;
            }
        }

        static ConstructorSymbol Constructor(Expression e) => e is CallExpression c ? c.Constructor : ((VectorExpression)e).Constructor;

        static string What(Kind k, Expression e)
        {
            switch (k)
            {
                case Kind.Collection: return "This [ ] literal makes a new collection";
                case Kind.String: return "This builds a new string";
                default: return $"This makes a new {e.ConvertedType.name}";
            }
        }

        /// <summary>Reports an unmarked allocation in e; returns whether e allocates.</summary>
        bool Expr(Expression e, bool covered, bool markedByParent = false)
        {
            if (e == null) return false;
            if (e.Alloc == AllocKind.Reuse)
                _d.Error(e.AllocSpan, "'reuse' refills the collection a variable holds: it is the value of '=' or of a declaration of a variable");
            bool marked = e.Alloc != AllocKind.None;
            Kind own = Site(e);
            bool report = own != Kind.None && !covered && !marked;
            if (report)
                _d.Error(e.Span, $"{What(own, e)} on the heap: write 'alloc' before it (or 'reuse' to refill a variable's own)");
            bool inner = Children(e, covered || marked || report);
            if (e.Alloc == AllocKind.Alloc && !covered && !markedByParent && own == Kind.None && !inner)
                _d.Warning(e.AllocSpan, "Nothing here is made on the heap: 'alloc' isn't needed");
            return own != Kind.None || inner;
        }

        bool Children(Expression e, bool covered)
        {
            bool any = false;
            switch (e)
            {
                case CallExpression c:
                    foreach (Expression a in c.Arguments) any |= Expr(a, covered);
                    break;
                case MemberExpression m: any = Expr(m.Object, covered); break;
                case UnaryExpression u: any = Expr(u.Operand, covered); break;
                case BinaryExpression b:
                    any = Expr(b.Left, covered);
                    any |= Expr(b.Right, covered);
                    break;
                case ConditionalExpression c:
                    any = Expr(c.Condition, covered);
                    any |= Expr(c.WhenTrue, covered);
                    any |= Expr(c.WhenFalse, covered);
                    break;
                case VectorExpression v:
                    foreach (Expression el in v.Elements) any |= Expr(el, covered);
                    break;
                case PairExpression p:
                    any = Expr(p.Key, covered);
                    any |= Expr(p.Value, covered);
                    break;
                case CollectionExpression col:
                    foreach (Expression el in col.Elements) any |= Expr(el, covered);
                    if (col.Keys != null)
                        foreach (Expression k in col.Keys) any |= Expr(k, covered);
                    break;
                case IndexExpression ix:
                    any = Expr(ix.Object, covered);
                    any |= Expr(ix.Index, covered);
                    break;
                case ForkExpression f:
                    Block(f.Body);
                    if (f.Body == null) Expr(f.Wait, false);
                    break;
            }
            return any;
        }
    }
}
