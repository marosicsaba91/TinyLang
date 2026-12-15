using System.Collections.Generic;

namespace Tiny.Compiler
{
    // The syntax tree. The parser builds it; the type checker fills the "bound" fields
    // (Type, Symbol, Function, conversions) so that a later interpreter can run it directly.

    public abstract class Node
    {
        public TextSpan Span;
        /// <summary>Nesting height of this subtree, used to reject absurdly deep input before it can overflow the stack.</summary>
        internal int Height = 1;
    }

    public sealed class NameToken
    {
        public readonly string Text;
        public readonly TextSpan Span;
        /// <summary>A type name's type arguments: List&lt;int&gt;, Map&lt;string, float&gt;. Null for a plain name.</summary>
        public readonly NameToken[] Arguments;

        public NameToken(string text, TextSpan span, NameToken[] arguments = null)
        {
            Text = text;
            Span = span;
            Arguments = arguments;
        }

        public override string ToString() => Text;
    }

    public sealed class Script : Node
    {
        public readonly List<HeaderRow> Header = new();
        public readonly List<Statement> Statements = new();

        // Bound
        /// <summary>The built-in 'prog' variable (one value per flow at run time).</summary>
        public VariableSymbol Progress;
        /// <summary>The main code (outside the fork blocks) uses 'prog'.</summary>
        /// <summary>A TinyEvent's built-in 'subscribers' (null in the other kinds).</summary>
        public VariableSymbol Subscribers;
        public bool UsesProgress;
    }

    /// <summary>in Vector2 hitDir = (1, 0)  or  out float damage = 0  or  out float damage = a * 2</summary>
    public sealed class HeaderRow : Node
    {
        public bool IsOutput;
        public NameToken TypeName;
        public NameToken Name;
        /// <summary>The literal value; null when the row has no "= value" or its value is computed.</summary>
        public Expression Default;
        /// <summary>The value of an out row that is not a literal ("out float r = Max(0, a)"), computed when its line runs.</summary>
        public Expression Computed;
        /// <summary>The row's line among the statements: running it gives the row its value.</summary>
        public RowStatement Statement;

        // Bound
        /// <summary>The row's position among the in rows (or among the out rows): its place in the C# signature.</summary>
        public int Index;

        // Bound
        public VariableSymbol Symbol;
    }

    // ---- Statements -------------------------------------------------------------------------

    public abstract class Statement : Node
    {
        /// <summary>
        /// Bound: the wait (or blocking coroutine call) in this statement, or null. The statement runs
        /// again on every frame of the wait, the call giving the wait's progress (0..1), and once more,
        /// with 1, when it is over.
        /// </summary>
        public CallExpression WaitCall;
    }

    /// <summary>
    /// An in / out row's line, run where it stands: an in row takes its input (given when the run
    /// started, or the row's default), an out row its literal or computed value. Before that line
    /// the row's variable holds default(T).
    /// </summary>
    public sealed class RowStatement : Statement
    {
        public HeaderRow Row;
    }

    public sealed class Block : Node
    {
        public readonly List<Statement> Statements = new();
    }

    /// <summary>int count = 10 / link ILight lamp / task t = fork (block under it) / float f</summary>
    public sealed class VariableDeclaration : Statement
    {
        public NameToken TypeName;
        public NameToken Name;
        /// <summary>Null when there is no initializer. May be a <see cref="ForkExpression"/>.</summary>
        public Expression Initializer;
        /// <summary>
        /// "int o += g" (also -=, *=, /=): declares, then works on the value the variable already holds
        /// (kept from its last time in scope, or default(T)). Then <see cref="Initializer"/> is null.
        /// </summary>
        public Assignment Compound;
        /// <summary>"link Type name": its object is set in the Inspector (no initializer).</summary>
        public bool IsRef;

        // Bound
        public VariableSymbol Symbol;
    }

    public enum AssignmentOperator
    {
        Assign,
        Add,
        Subtract,
        Multiply,
        Divide,
        Power,
        Increment,  // x++ (Value is the implied int 1)
        Decrement,  // x--
    }

    public sealed class Assignment : Statement
    {
        /// <summary>"v.x = 1": the object v (Target is then the property x); "list[i] = 1": the collection; null for a variable.</summary>
        public Expression Object;
        /// <summary>"list[i] = 1" / "map[k] = 1": the index or key (Target is then the brackets).</summary>
        public Expression Index;
        public NameToken Target;
        public AssignmentOperator Operator;
        public TextSpan OperatorSpan;
        /// <summary>May be a <see cref="ForkExpression"/> for plain '='.</summary>
        public Expression Value;

        // Bound
        /// <summary>The assigned variable; for a property of a value type, the variable its changed copy is stored back into.</summary>
        public VariableSymbol Symbol;
        public PropertySymbol Property;
        /// <summary>"turned = 0" on a state variable: sets the state's value property (Property), not the variable.</summary>
        public bool SetsValue;
        /// <summary>For compound assignments: the operator function when it is a registered operator, otherwise null.</summary>
        public FunctionSymbol OperatorFunction;
        /// <summary>For compound assignments: true when "+=" is string concatenation.</summary>
        public bool IsStringConcat;
    }

    /// <summary>
    /// (a, b) = F(…): a function that gives several values (a C# tuple), each stored into a variable, a settable
    /// property or a collection item, left to right. Each target is a plain '=' whose value is a <see cref="TupleItemExpression"/>.
    /// </summary>
    public sealed class TupleAssignment : Statement
    {
        public readonly List<Assignment> Targets = new();
        /// <summary>The number of parts in the parentheses (a part that can't take a value has no target).</summary>
        public int Count;
        public TextSpan OperatorSpan;
        public Expression Value;
    }

    /// <summary>The value at <see cref="Index"/> of a <see cref="TupleAssignment"/>'s result.</summary>
    public sealed class TupleItemExpression : Expression
    {
        public int Index;
    }

    /// <summary>A function call or a fork used as a whole statement.</summary>
    public sealed class ExpressionStatement : Statement
    {
        public Expression Expression;
    }

    public sealed class IfBranch
    {
        public Expression Condition;
        public Block Body;
        public TextSpan KeywordSpan;
    }

    /// <summary>if (…) / else if (…) / else, each with an indented block. The else-if chain is flat, not nested.</summary>
    public sealed class IfStatement : Statement
    {
        public readonly List<IfBranch> Branches = new();
        /// <summary>Null when there is no final else.</summary>
        public Block Else;
    }

    /// <summary>while (…) with an indented block; 'loop' is the same with the condition true.</summary>
    public sealed class WhileStatement : Statement
    {
        public Expression Condition;
        public Block Body;
    }

    /// <summary>
    /// for (int i = 1; i &lt;= n; i++) and an indented block. Each of the three parts may be empty.
    /// Or for (int x in list) / for (string k, float v in map): then <see cref="Collection"/> is set, the
    /// initializer declares the item (the key), <see cref="Value"/> the map's value, and there is no condition or step.
    /// </summary>
    public sealed class ForStatement : Statement
    {
        public Statement Initializer;
        public Expression Condition;
        public Statement Step;
        public Block Body;
        /// <summary>The collection after 'in', or null for a counting loop.</summary>
        public Expression Collection;
        /// <summary>
        /// for (pair&lt;K k, V v&gt; p in map) or for (K k, V v in map): read-only names for the pair's key and value
        /// (either may be null). The loop still declares one variable, the pair: in the second form it has no name of its own.
        /// </summary>
        public NameToken KeyName, ValueName;
        public VariableSymbol KeySymbol, ValueSymbol;
    }

    /// <summary>`return`: ends the whole run at once (its tasks too); the values stay.</summary>
    public sealed class ReturnStatement : Statement { }

    /// <summary>`invoke`: a TinyEvent publishes its current outputs to C# (its Invoked event) and goes on.</summary>
    public sealed class InvokeStatement : Statement { }

    /// <summary>`log value`: the value as text, to the language's Log (the Unity console). Text it has to make is marked alloc.</summary>
    public sealed class LogStatement : Statement
    {
        public Expression Value;
    }

    /// <summary>`break`: leaves the innermost loop (while, loop, for, for … in) at once.</summary>
    public sealed class BreakStatement : Statement { }

    /// <summary>`continue`: ends this round of the innermost loop; a for runs its step, then the condition is checked again.</summary>
    public sealed class ContinueStatement : Statement { }

    /// <summary>
    /// `stop fork`: ends the task of the innermost fork block it is in, from any loop depth. `stop a, b`: ends
    /// those tasks (one that already ended is left as it is). A stopped task has finished, and so have the forks it started.
    /// </summary>
    public sealed class StopStatement : Statement
    {
        /// <summary>The tasks after 'stop'; empty for 'stop fork'.</summary>
        public readonly List<Expression> Tasks = new();
        public bool IsFork;
    }

    /// <summary>Placeholder for a statement that could not be parsed.</summary>
    public sealed class ErrorStatement : Statement { }

    // ---- Expressions ------------------------------------------------------------------------

    public abstract class Expression : Node
    {
        /// <summary>The expression's own type, set by the type checker.</summary>
        public TinyType Type;
        /// <summary>
        /// The type the value is implicitly converted to where it is used (int → float, task → bool,
        /// vector literal → Vector2 ...). Equals <see cref="Type"/> when there is no conversion.
        /// </summary>
        public TinyType ConvertedType;
        /// <summary>"alloc" or "reuse" written before this expression (it covers all of it).</summary>
        public AllocKind Alloc;
        public TextSpan AllocSpan;
    }

    /// <summary>
    /// Every heap allocation a script makes itself is marked: "alloc" makes a new collection, object or string,
    /// "reuse" refills the collection (or object) the assigned variable holds.
    /// </summary>
    public enum AllocKind
    {
        None,
        Alloc,
        Reuse,
    }

    public enum LiteralKind
    {
        Int,
        Float,
        Bool,
        String,
    }

    public sealed class LiteralExpression : Expression
    {
        public LiteralKind Kind;
        /// <summary>int, float, bool or string.</summary>
        public object Value;
    }

    public sealed class NameExpression : Expression
    {
        public NameToken Name;

        // Bound: exactly one of these is set when checking succeeds.
        public VariableSymbol Variable;
        public GlobalSymbol Global;
        /// <summary>Instead, the type in Element.Fire or Element.All(); it evaluates to null.</summary>
        public TinyType TypeName;
    }

    public sealed class CallExpression : Expression
    {
        public NameToken Name;
        public readonly List<Expression> Arguments = new();
        /// <summary>"v.Name(…)": the object v is the first argument.</summary>
        public bool IsMethod;
        /// <summary>"wait Name(…)", or a keyword form named by its keyword: until, all, any ("wait t" is all), change all / change any.</summary>
        public bool IsWait;

        // Bound
        public FunctionSymbol Function;
        /// <summary>A constructor call, Vector2(1, 2) or pair(k, v), instead of a function.</summary>
        public ConstructorSymbol Constructor;
    }

    /// <summary>v.x: a property of an object.</summary>
    public sealed class MemberExpression : Expression
    {
        public Expression Object;
        public NameToken Name;

        // Bound
        public PropertySymbol Property;
    }

    public sealed class UnaryExpression : Expression
    {
        public UnaryOperator Operator;
        public TextSpan OperatorSpan;
        public Expression Operand;
        /// <summary>The T of a cast (T) x.</summary>
        public NameToken CastTypeName;

        // Bound: a registered operator or cast, or null for the built-in meaning.
        public FunctionSymbol OperatorFunction;
    }

    public sealed class BinaryExpression : Expression
    {
        public BinaryOperator Operator;
        public TextSpan OperatorSpan;
        public Expression Left;
        public Expression Right;

        // Bound
        /// <summary>A registered operator, or null for the built-in meaning.</summary>
        public FunctionSymbol OperatorFunction;
        /// <summary>"+" with a string on either side.</summary>
        public bool IsStringConcat;
    }

    public sealed class ConditionalExpression : Expression
    {
        public Expression Condition;
        public Expression WhenTrue;
        public Expression WhenFalse;
    }

    /// <summary>A vector literal (1, 2) or (1, 2, 3), typed from its target.</summary>
    public sealed class VectorExpression : Expression
    {
        public readonly List<Expression> Elements = new();

        // Bound
        public ConstructorSymbol Constructor;
    }

    /// <summary>
    /// A pair literal key: value, the only way to write a pair. Typed from its target, else from its parts.
    /// The colon binds loosest: "a": c ? 1 : 2 is a pair whose value is the conditional.
    /// </summary>
    public sealed class PairExpression : Expression
    {
        public Expression Key;
        public Expression Value;
    }

    /// <summary>
    /// A collection literal [1, 2, 3] (a list or a set) or ["a": 1, "b": 2] (a map), typed from its target
    /// like a vector literal. [] is an empty one of any collection type.
    /// </summary>
    public sealed class CollectionExpression : Expression
    {
        /// <summary>The items, or a map's values.</summary>
        public readonly List<Expression> Elements = new();
        /// <summary>A map's keys, one per element; null for a list or set literal.</summary>
        public List<Expression> Keys;
    }

    /// <summary>list[i] or map[key].</summary>
    public sealed class IndexExpression : Expression
    {
        public Expression Object;
        public Expression Index;
    }

    /// <summary>
    /// 'fork' with the indented block under it, or 'fork loop' / 'fork while (…)' / 'fork for (…)' with the loop's block, or 'fork wait …':
    /// a single wait on the fork's line, with no block. Its type is task.
    /// </summary>
    public sealed class ForkExpression : Expression
    {
        /// <summary>All of the forked code: for 'fork wait …' only that wait.</summary>
        public Block Body;
        /// <summary>The wait of 'fork wait …', or null: the task's progress is that wait's.</summary>
        public CallExpression Wait;

        // Bound
        /// <summary>The fork block uses 'prog' (its task's progress is that value).</summary>
        public bool UsesProgress;
    }

    /// <summary>Placeholder for an expression that could not be parsed. Its type is the error type.</summary>
    public sealed class ErrorExpression : Expression { }
}
