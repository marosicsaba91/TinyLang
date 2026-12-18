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
            foreach (HeaderRow row in script.header)
            {
                a.Value(row.@default, false);
                a.Value(row.computed, false);
            }
            a.Statements(script.statements);
        }

        void Statements(List<Statement> statements)
        {
            foreach (Statement s in statements) Statement(s);
        }

        void Block(Block b)
        {
            if (b != null) Statements(b.statements);
        }

        void Statement(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    if (d.compound != null) Statement(d.compound);
                    else Value(d.initializer, true);
                    break;
                case Assignment a:
                    Expr(a.@object, false);
                    Expr(a.index, false);
                    if (a.isStringConcat)
                    {
                        bool marked = a.value.alloc == AllocKind.Alloc;
                        if (!marked)
                            _d.Error(a.operatorSpan, $"'+=' builds a new string on the heap: write 'alloc' before the value ({a.target.text} += alloc …)");
                        Expr(a.value, true, marked);
                    }
                    else Value(a.value, a.@operator == AssignmentOperator.Assign && a.@object == null && a.index == null);
                    break;
                case TupleAssignment t:
                    foreach (Assignment target in t.targets)
                    {
                        Expr(target.@object, false);
                        Expr(target.index, false);
                    }
                    Expr(t.value, false);
                    break;
                case ExpressionStatement e: Expr(e.expression, false); break;
                case ReturnStatement r: Value(r.value, true); break;
                case IfStatement i:
                    foreach (IfBranch b in i.branches)
                    {
                        Expr(b.condition, false);
                        Block(b.body);
                    }
                    Block(i.@else);
                    break;
                case WhileStatement w:
                    Expr(w.condition, false);
                    Block(w.body);
                    break;
                case ForStatement f:
                    if (f.initializer != null) Statement(f.initializer);
                    Expr(f.condition, false);
                    if (f.step != null) Statement(f.step);
                    Expr(f.collection, false);
                    Block(f.body);
                    break;
                case StopStatement st:
                    foreach (Expression t in st.tasks) Expr(t, false);
                    break;
                case LogStatement l:
                    if (l.value.type == null || l.value.type.IsError || l.value.type == TinyType.@string)
                        Expr(l.value, false);
                    else
                    {
                        bool marked = l.value.alloc == AllocKind.Alloc;
                        if (!marked)
                        {
                            _d.Error(l.value.span, $"'log' turns this {l.value.type.name} into a new string on the heap: write 'alloc' before it (log alloc …)");
                        }
                        Expr(l.value, true, true);
                    }
                    break;
            }
        }

        /// <summary>The value of '=' or of a declaration: 'reuse' is allowed when it refills a variable.</summary>
        void Value(Expression e, bool refills)
        {
            if (e == null) return;
            if (e.alloc != AllocKind.Reuse)
            {
                Expr(e, false);
                return;
            }
            if (!refills)
                _d.Error(e.allocSpan, "'reuse' refills the collection a variable holds: it is the value of '=' or of a declaration of a variable");
            else if (Site(e) == Kind.String)
                _d.Error(e.allocSpan, "A string can't be refilled: write 'alloc' to build a new one");
            else if (Site(e) == Kind.Object && Constructor(e).reset == null)
                _d.Error(e.allocSpan, $"'{e.convertedType.name}' has no reset registered from C#, so 'reuse' can't refill it: write 'alloc'");
            else if (Site(e) == Kind.None)
                _d.Error(e.allocSpan, "'reuse' refills a collection literal or a class object: this makes neither");
            Children(e, false);
        }

        enum Kind { None, Collection, Object, String }

        static Kind Site(Expression e)
        {
            switch (e)
            {
                case CollectionExpression { convertedType.IsCollection: true }: return Kind.Collection;
                case BinaryExpression { isStringConcat: true }: return Kind.String;
                case CallExpression c when c.constructor?.type.kind == TypeKind.Reference: return Kind.Object;
                case VectorExpression v when v.constructor?.type.kind == TypeKind.Reference: return Kind.Object;
                default: return Kind.None;
            }
        }

        static ConstructorSymbol Constructor(Expression e) => e is CallExpression c ? c.constructor : ((VectorExpression)e).constructor;

        static string What(Kind k, Expression e)
        {
            switch (k)
            {
                case Kind.Collection: return "This [ ] literal makes a new collection";
                case Kind.String: return "This builds a new string";
                default: return $"This makes a new {e.convertedType.name}";
            }
        }

        /// <summary>Reports an unmarked allocation in e; returns whether e allocates.</summary>
        bool Expr(Expression e, bool covered, bool markedByParent = false)
        {
            if (e == null) return false;
            if (e.alloc == AllocKind.Reuse)
                _d.Error(e.allocSpan, "'reuse' refills the collection a variable holds: it is the value of '=' or of a declaration of a variable");
            bool marked = e.alloc != AllocKind.None;
            Kind own = Site(e);
            bool report = own != Kind.None && !covered && !marked;
            if (report)
                _d.Error(e.span, $"{What(own, e)} on the heap: write 'alloc' before it (or 'reuse' to refill a variable's own)");
            bool inner = Children(e, covered || marked || report);
            if (e.alloc == AllocKind.Alloc && !covered && !markedByParent && own == Kind.None && !inner)
                _d.Warning(e.allocSpan, "Nothing here is made on the heap: 'alloc' isn't needed");
            return own != Kind.None || inner;
        }

        bool Children(Expression e, bool covered)
        {
            bool any = false;
            switch (e)
            {
                case CallExpression c:
                    foreach (Expression a in c.arguments) any |= Expr(a, covered);
                    break;
                case MemberExpression m: any = Expr(m.@object, covered); break;
                case UnaryExpression u: any = Expr(u.operand, covered); break;
                case BinaryExpression b:
                    any = Expr(b.left, covered);
                    any |= Expr(b.right, covered);
                    break;
                case ConditionalExpression c:
                    any = Expr(c.condition, covered);
                    any |= Expr(c.whenTrue, covered);
                    any |= Expr(c.whenFalse, covered);
                    break;
                case VectorExpression v:
                    foreach (Expression el in v.elements) any |= Expr(el, covered);
                    break;
                case PairExpression p:
                    any = Expr(p.key, covered);
                    any |= Expr(p.value, covered);
                    break;
                case CollectionExpression col:
                    foreach (Expression el in col.elements) any |= Expr(el, covered);
                    if (col.keys != null)
                        foreach (Expression k in col.keys) any |= Expr(k, covered);
                    break;
                case IndexExpression ix:
                    any = Expr(ix.@object, covered);
                    any |= Expr(ix.index, covered);
                    break;
                case ForkExpression f:
                    Block(f.body);
                    if (f.body == null) Expr(f.wait, false);
                    break;
            }
            return any;
        }
    }
}
