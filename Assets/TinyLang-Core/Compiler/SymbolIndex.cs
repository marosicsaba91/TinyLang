using System.Collections.Generic;

namespace Tiny.Compiler
{
    /// <summary>
    /// A name in the code and what it means: a <see cref="VariableSymbol"/>, <see cref="GlobalSymbol"/>,
    /// <see cref="FunctionSymbol"/> (or, for a call the checker could not resolve, the list of functions of that
    /// name), <see cref="ConstructorSymbol"/>, <see cref="PropertySymbol"/>, <see cref="TinyType"/>, or the
    /// name of a built-in generic ("list", "set", "map", "pair").
    /// </summary>
    public sealed class SymbolReference
    {
        public TextSpan Span;
        public object Symbol;
        public bool IsDeclaration;
    }

    /// <summary>Every name of a checked script with its symbol, in source order: for rename, go to declaration and info.</summary>
    public sealed class SymbolIndex
    {
        public readonly List<SymbolReference> References = new();
        readonly LanguageSchema _schema;
        readonly HashSet<int> _seen = new();

        SymbolIndex(LanguageSchema schema) => _schema = schema;

        public static SymbolIndex Build(Script script, LanguageSchema schema)
        {
            SymbolIndex index = new(schema);
            foreach (HeaderRow row in script.Header)
            {
                index.Type(row.TypeName);
                index.Add(row.Name?.Span ?? default, row.Symbol, true);
                index.Expression(row.Default);
                index.Expression(row.Computed);
            }

            index.Statements(script.Statements);
            index.References.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
            return index;
        }

        /// <summary>The name at a position of the code (inside it or right after it), or null.</summary>
        public SymbolReference At(int position)
        {
            foreach (SymbolReference r in References)
                if (r.Span.Start <= position && position <= r.Span.End)
                    return r;
            return null;
        }

        public IEnumerable<SymbolReference> ReferencesTo(object symbol)
        {
            foreach (SymbolReference r in References)
                if (Equals(r.Symbol, symbol))
                    yield return r;
        }

        public SymbolReference DeclarationOf(object symbol)
        {
            foreach (SymbolReference r in ReferencesTo(symbol))
                if (r.IsDeclaration)
                    return r;
            return null;
        }

        void Add(TextSpan span, object symbol, bool declaration = false)
        {
            if (symbol == null || span.Length == 0 || !_seen.Add(span.Start)) return;
            References.Add(new SymbolReference { Span = span, Symbol = symbol, IsDeclaration = declaration });
        }

        void Type(NameToken name)
        {
            if (name == null) return;
            int open = name.Text.IndexOf('<');
            if (open >= 0 || name.Arguments != null)
            {
                string kind = open < 0 ? name.Text : name.Text.Substring(0, open);
                Add(new TextSpan(name.Span.Start, kind.Length, name.Span.Line, name.Span.Column), kind);
                if (name.Arguments != null)
                    foreach (NameToken a in name.Arguments)
                        Type(a);
                return;
            }

            Add(name.Span, _schema.FindType(name.Text));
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
                    Type(d.TypeName);
                    Add(d.Name?.Span ?? default, d.Symbol, true);
                    Expression(d.Initializer);
                    if (d.Compound != null) Expression(d.Compound.Value);
                    break;
                case Assignment a:
                    Expression(a.Object);
                    Expression(a.Index);
                    if (a.Target != null && a.Index == null)
                        Add(a.Target.Span, a.Object == null ? a.Symbol : a.Property);
                    Expression(a.Value);
                    break;
                case TupleAssignment t:
                    Expression(t.Value);
                    foreach (Assignment ta in t.Targets) Statement(ta);
                    break;
                case ExpressionStatement e:
                    Expression(e.Expression);
                    break;
                case IfStatement i:
                    foreach (IfBranch b in i.Branches)
                    {
                        Expression(b.Condition);
                        Block(b.Body);
                    }

                    Block(i.Else);
                    break;
                case WhileStatement w:
                    Expression(w.Condition);
                    Block(w.Body);
                    break;
                case ForStatement f:
                    if (f.Initializer != null) Statement(f.Initializer);
                    if (f.KeyName != null) Add(f.KeyName.Span, f.KeySymbol, true);
                    if (f.ValueName != null) Add(f.ValueName.Span, f.ValueSymbol, true);
                    Expression(f.Collection);
                    Expression(f.Condition);
                    if (f.Step != null) Statement(f.Step);
                    Block(f.Body);
                    break;
                case StopStatement st:
                    foreach (Expression t in st.Tasks) Expression(t);
                    break;
            }
        }

        void Expression(Expression e)
        {
            switch (e)
            {
                case NameExpression n:
                    Add(n.Name.Span, (object)n.Variable ?? (object)n.Global ?? n.TypeName);
                    break;
                case CallExpression c:
                    if (c.IsMethod && c.Arguments.Count > 0) Expression(c.Arguments[0]);
                    object called = (object)c.Function ?? c.Constructor;
                    if (called == null && !c.IsMethod && _schema.FindFunctions(c.Name?.Text) is { Count: > 0 } candidates)
                        called = candidates;
                    if (c.Name != null) Add(c.Name.Span, called);
                    for (int i = c.IsMethod ? 1 : 0; i < c.Arguments.Count; i++) Expression(c.Arguments[i]);
                    break;
                case MemberExpression m:
                    Expression(m.Object);
                    Add(m.Name.Span, m.Property);
                    break;
                case UnaryExpression u:
                    Type(u.CastTypeName);
                    Expression(u.Operand);
                    break;
                case BinaryExpression b:
                    Expression(b.Left);
                    Expression(b.Right);
                    break;
                case ConditionalExpression c:
                    Expression(c.Condition);
                    Expression(c.WhenTrue);
                    Expression(c.WhenFalse);
                    break;
                case VectorExpression v:
                    foreach (Expression x in v.Elements) Expression(x);
                    break;
                case PairExpression p:
                    Expression(p.Key);
                    Expression(p.Value);
                    break;
                case CollectionExpression c:
                    for (int i = 0; i < c.Elements.Count; i++)
                    {
                        if (c.Keys != null) Expression(c.Keys[i]);
                        Expression(c.Elements[i]);
                    }

                    break;
                case IndexExpression x:
                    Expression(x.Object);
                    Expression(x.Index);
                    break;
                case ForkExpression f:
                    Block(f.Body);
                    break;
            }
        }
    }
}
