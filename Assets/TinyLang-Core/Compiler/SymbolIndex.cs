using System.Collections.Generic;
using System.Linq;
using System.Text;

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
            foreach (HeaderRow row in script.header)
            {
                index.Type(row.typeName);
                index.Add(row.name?.span ?? default, row.symbol, true);
                index.Expression(row.@default);
                index.Expression(row.computed);
            }

            index.Statements(script.statements);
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

        /// <summary>A variable the code can rename: not a built-in one ('prog', 'subscribers').</summary>
        public static bool CanRename(object symbol) =>
            symbol is VariableSymbol { kind: not (VariableKind.Progress or VariableKind.Subscribers) };

        /// <summary>The code with every name of the symbol (its declaration and each use) replaced by the new name.</summary>
        public string Renamed(string code, object symbol, string name)
        {
            StringBuilder sb = new(code);
            foreach (SymbolReference r in ReferencesTo(symbol).OrderByDescending(r => r.Span.Start))
                sb.Remove(r.Span.Start, r.Span.Length).Insert(r.Span.Start, name);
            return sb.ToString();
        }

        /// <summary>
        /// Why the variable can't take the name (null: it can): not a name, or the renamed code would get an error the
        /// code doesn't have. Pass the options the script is compiled with (its kind and C# signature).
        /// </summary>
        public string RenameError(string code, VariableSymbol v, string name, CompileOptions options = null)
        {
            List<Token> tokens = Lexer.Tokenize(name ?? "", new DiagnosticBag());
            if (tokens.Count != 2 || tokens[0].kind != TokenKind.Identifier || tokens[0].text != name)
                return $"'{name}' is not a name";
            if (name == v.name) return null;

            // An error the code already has stays: after the rename its message names the variable by its new name.
            List<string> before = TinyCompiler.Compile(code, _schema, options).Errors
                .Select(d => d.Message.Replace("'" + v.name + "'", "'" + name + "'")).ToList();
            foreach (Diagnostic d in TinyCompiler.Compile(Renamed(code, v, name), _schema, options).Errors)
                if (!before.Remove(d.Message))
                    return d.Message;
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
            int open = name.text.IndexOf('<');
            if (open >= 0 || name.arguments != null)
            {
                string kind = open < 0 ? name.text : name.text.Substring(0, open);
                Add(new TextSpan(name.span.Start, kind.Length, name.span.Line, name.span.Column), kind);
                if (name.arguments != null)
                    foreach (NameToken a in name.arguments)
                        Type(a);
                return;
            }

            Add(name.span, _schema.FindType(name.text));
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
                    Type(d.typeName);
                    Add(d.name?.span ?? default, d.symbol, true);
                    Expression(d.initializer);
                    if (d.compound != null) Expression(d.compound.value);
                    break;
                case Assignment a:
                    Expression(a.@object);
                    Expression(a.index);
                    if (a.target != null && a.index == null)
                        Add(a.target.span, a.@object == null ? a.symbol : a.property);
                    Expression(a.value);
                    break;
                case TupleAssignment t:
                    Expression(t.value);
                    foreach (Assignment ta in t.targets) Statement(ta);
                    break;
                case ExpressionStatement e:
                    Expression(e.expression);
                    break;
                case IfStatement i:
                    foreach (IfBranch b in i.branches)
                    {
                        Expression(b.condition);
                        Block(b.body);
                    }

                    Block(i.@else);
                    break;
                case WhileStatement w:
                    Expression(w.condition);
                    Block(w.body);
                    break;
                case ForStatement f:
                    if (f.initializer != null) Statement(f.initializer);
                    if (f.keyName != null) Add(f.keyName.span, f.keySymbol, true);
                    if (f.valueName != null) Add(f.valueName.span, f.valueSymbol, true);
                    Expression(f.collection);
                    Expression(f.condition);
                    if (f.step != null) Statement(f.step);
                    Block(f.body);
                    break;
                case StopStatement st:
                    foreach (Expression t in st.tasks) Expression(t);
                    break;
                case ReturnStatement r:
                    Expression(r.value);
                    break;
                case LogStatement l:
                    Expression(l.value);
                    break;
            }
        }

        void Expression(Expression e)
        {
            switch (e)
            {
                case NameExpression n:
                    Add(n.name.span, (object)n.variable ?? (object)n.global ?? n.typeName);
                    break;
                case CallExpression c:
                    if (c.isMethod && c.arguments.Count > 0) Expression(c.arguments[0]);
                    object called = (object)c.function ?? c.constructor;
                    if (called == null && !c.isMethod && _schema.FindFunctions(c.name?.text) is { Count: > 0 } candidates)
                        called = candidates;
                    if (c.name != null) Add(c.name.span, called);
                    for (int i = c.isMethod ? 1 : 0; i < c.arguments.Count; i++) Expression(c.arguments[i]);
                    break;
                case MemberExpression m:
                    Expression(m.@object);
                    Add(m.name.span, m.property);
                    break;
                case UnaryExpression u:
                    Type(u.castTypeName);
                    Expression(u.operand);
                    break;
                case BinaryExpression b:
                    Expression(b.left);
                    Expression(b.right);
                    break;
                case ConditionalExpression c:
                    Expression(c.condition);
                    Expression(c.whenTrue);
                    Expression(c.whenFalse);
                    break;
                case VectorExpression v:
                    foreach (Expression x in v.elements) Expression(x);
                    break;
                case PairExpression p:
                    Expression(p.key);
                    Expression(p.value);
                    break;
                case CollectionExpression c:
                    for (int i = 0; i < c.elements.Count; i++)
                    {
                        if (c.keys != null) Expression(c.keys[i]);
                        Expression(c.elements[i]);
                    }

                    break;
                case IndexExpression x:
                    Expression(x.@object);
                    Expression(x.index);
                    break;
                case ForkExpression f:
                    Block(f.body);
                    break;
            }
        }
    }
}
