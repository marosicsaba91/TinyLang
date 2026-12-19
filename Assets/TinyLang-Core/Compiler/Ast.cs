using System.Collections.Generic;

namespace Tiny.Compiler
{
    // The syntax tree. The parser builds it; the type checker fills the "bound" fields
    // (Type, Symbol, Function, conversions) so that a later interpreter can run it directly.

    public abstract class Node
    {
        public TextSpan span;
        /// <summary>Nesting height of this subtree, used to reject absurdly deep input before it can overflow the stack.</summary>
        internal int height = 1;
    }

    public sealed class NameToken
    {
        public readonly string text;
        public readonly TextSpan span;
        /// <summary>A type name's type arguments: List&lt;int&gt;, Map&lt;string, float&gt;. Null for a plain name.</summary>
        public readonly NameToken[] arguments;

        public NameToken(string text, TextSpan span, NameToken[] arguments = null)
        {
            this.text = text;
            this.span = span;
            this.arguments = arguments;
        }

        public override string ToString() => text;
    }

    public sealed class Script : Node
    {
        public readonly List<HeaderRow> header = new();
        public readonly List<Statement> statements = new();

        // Bound
        /// <summary>The built-in 'prog' variable (one value per flow at run time).</summary>
        public VariableSymbol progress;
        /// <summary>The main code (outside the fork blocks) uses 'prog'.</summary>
        /// <summary>A TinyEvent's built-in 'subscribers' (null in the other kinds).</summary>
        public VariableSymbol subscribers;
        /// <summary>
        /// The output of a script with no out row that uses 'return value': its type and name come from the
        /// C# signature. It has no line, so it is not in <see cref="header"/>. Null otherwise.
        /// </summary>
        public HeaderRow result;
        public bool usesProgress;
    }

    /// <summary>in Vector2 hitDir = (1, 0)  or  out float damage = 0  or  out float damage = a * 2</summary>
    public sealed class HeaderRow : Node
    {
        public bool isOutput;
        public NameToken typeName;
        public NameToken name;
        /// <summary>The literal value; null when the row has no "= value" or its value is computed.</summary>
        public Expression @default;
        /// <summary>The value of an out row that is not a literal ("out float r = Max(0, a)"), computed when its line runs.</summary>
        public Expression computed;
        /// <summary>The row's line among the statements: running it gives the row its value.</summary>
        public RowStatement statement;

        // Bound
        /// <summary>The row's position among the in rows (or among the out rows): its place in the C# signature.</summary>
        public int index;

        // Bound
        public VariableSymbol symbol;
    }

    // ---- Statements -------------------------------------------------------------------------

    public abstract class Statement : Node
    {
        /// <summary>
        /// Bound: the wait (or blocking coroutine call) in this statement, or null. The statement runs
        /// again on every frame of the wait, the call giving the wait's progress (0..1), and once more,
        /// with 1, when it is over.
        /// </summary>
        public CallExpression waitCall;
    }

    /// <summary>
    /// An in / out row's line, run where it stands: an in row takes its input (given when the run
    /// started, or the row's default), an out row its literal or computed value. Before that line
    /// the row's variable holds default(T).
    /// </summary>
    public sealed class RowStatement : Statement
    {
        public HeaderRow row;
    }

    public sealed class Block : Node
    {
        public readonly List<Statement> statements = new();
    }

    /// <summary>int count = 10 / link ILight lamp / task t = fork (block under it) / float f</summary>
    public sealed class VariableDeclaration : Statement
    {
        public NameToken typeName;
        public NameToken name;
        /// <summary>Null when there is no initializer. May it be a <see cref="ForkExpression"/>.</summary>
        public Expression initializer;
        /// <summary>
        /// "int o += g" (also -=, *=, /=): declares, then works on the value the variable already holds
        /// (kept from its last time in scope, or default(T)). Then <see cref="initializer"/> is null.
        /// </summary>
        public Assignment compound;
        /// <summary>"link Type name": its object is set in the Inspector (no initializer).</summary>
        public bool isRef;

        // Bound
        public VariableSymbol symbol;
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
        public Expression @object;
        /// <summary>"list[i] = 1" / "map[k] = 1": the index or key (Target is then the brackets).</summary>
        public Expression index;
        public NameToken target;
        public AssignmentOperator @operator;
        public TextSpan operatorSpan;
        /// <summary>May be a <see cref="ForkExpression"/> for plain '='.</summary>
        public Expression value;

        // Bound
        /// <summary>The assigned variable; for a property of a value type, the variable its changed copy is stored back into.</summary>
        public VariableSymbol symbol;
        public PropertySymbol property;
        /// <summary>"turned = 0" on a state variable: sets the state's value property (Property), not the variable.</summary>
        public bool setsValue;
        /// <summary>For compound assignments: the operator function when it is a registered operator, otherwise null.</summary>
        public FunctionSymbol operatorFunction;
        /// <summary>For compound assignments: true when "+=" is string concatenation.</summary>
        public bool isStringConcat;
    }

    /// <summary>
    /// (a, b) = F(…): a function that gives several values (a C# tuple), each stored into a variable, a settable
    /// property or a collection item, left to right. Each target is a plain '=' whose value is a <see cref="TupleItemExpression"/>.
    /// </summary>
    public sealed class TupleAssignment : Statement
    {
        public readonly List<Assignment> targets = new();
        /// <summary>The number of parts in the parentheses (a part that can't take a value has no target).</summary>
        public int count;
        public TextSpan operatorSpan;
        public Expression value;
    }

    /// <summary>The value at <see cref="index"/> of a <see cref="TupleAssignment"/>'s result.</summary>
    public sealed class TupleItemExpression : Expression
    {
        public int index;
    }

    /// <summary>A function call or a fork used as a whole statement.</summary>
    public sealed class ExpressionStatement : Statement
    {
        public Expression expression;
    }

    public sealed class IfBranch
    {
        public Expression condition;
        public Block body;
        public TextSpan keywordSpan;
    }

    /// <summary>if (…) / else if (…) / else, each with an indented block. The else-if chain is flat, not nested.</summary>
    public sealed class IfStatement : Statement
    {
        public readonly List<IfBranch> branches = new();
        /// <summary>Null when there is no final else.</summary>
        public Block @else;
    }

    /// <summary>while (…) with an indented block; 'loop' is the same with the condition true.</summary>
    public sealed class WhileStatement : Statement
    {
        public Expression condition;
        public Block body;
    }

    /// <summary>
    /// for (int i = 1; i &lt;= n; i++) and an indented block. Each of the three parts may be empty.
    /// Or for (int x in list) / for (string k, float v in map): then <see cref="collection"/> is set, the
    /// </summary>
    public sealed class ForStatement : Statement
    {
        public Statement initializer;
        public Expression condition;
        public Statement step;
        public Block body;
        /// <summary>The collection after 'in', or null for a counting loop.</summary>
        public Expression collection;
        /// <summary>
        /// for (pair&lt;K k, V v&gt; p in map) or for (K k, V v in map): read-only names for the pair's key and value
        /// (either may be null). The loop still declares one variable, the pair: in the second form it has no name of its own.
        /// </summary>
        public NameToken keyName, valueName;
        public VariableSymbol keySymbol, valueSymbol;
    }

    /// <summary>`return` / `return value`: ends the whole run at once (its tasks too); the values stay. A value goes to the only out row first.</summary>
    public sealed class ReturnStatement : Statement
    {
        /// <summary>Null for a bare `return`.</summary>
        public Expression value;

        // Bound: the out row the value goes to.
        public VariableSymbol output;
    }

    /// <summary>`invoke`: a TinyEvent publishes its current outputs to C# (its Invoked event) and goes on.</summary>
    public sealed class InvokeStatement : Statement { }

    /// <summary>`log value`: the value as text, to the language's Log (the Unity console). Text it has to make is marked alloc.</summary>
    public sealed class LogStatement : Statement
    {
        public Expression value;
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
        public readonly List<Expression> tasks = [];
        public bool isFork;
    }

    /// <summary>Placeholder for a statement that could not be parsed.</summary>
    public sealed class ErrorStatement : Statement { }

    // ---- Expressions ------------------------------------------------------------------------

    public abstract class Expression : Node
    {
        /// <summary>The expression's own type, set by the type checker.</summary>
        public TinyType type;
        /// <summary>
        /// The type the value is implicitly converted to where it is used (int → float, task → bool,
        /// vector literal → Vector2 ...). Equals <see cref="type"/> when there is no conversion.
        /// </summary>
        public TinyType convertedType;
        /// <summary>"alloc" or "reuse" written before this expression (it covers all of it).</summary>
        public AllocKind alloc;
        public TextSpan allocSpan;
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
        public LiteralKind kind;
        /// <summary>int, float, bool or string.</summary>
        public object value;
    }

    public sealed class NameExpression : Expression
    {
        public NameToken name;

        // Bound: exactly one of these is set when checking succeeds.
        public VariableSymbol variable;
        public GlobalSymbol global;
        /// <summary>Instead, the type in Element.Fire or Element.All(); it evaluates to null.</summary>
        public TinyType typeName;
    }

    public sealed class CallExpression : Expression
    {
        public NameToken name;
        public readonly List<Expression> arguments = new();
        /// <summary>"v.Name(…)": the object v is the first argument.</summary>
        public bool isMethod;
        /// <summary>"wait Name(…)", or a keyword form named by its keyword: until, all, any ("wait t" is all), change all / change any.</summary>
        public bool isWait;

        // Bound
        public FunctionSymbol function;
        /// <summary>A constructor call, Vector2(1, 2) or pair(k, v), instead of a function.</summary>
        public ConstructorSymbol constructor;
    }

    /// <summary>v.x: a property of an object.</summary>
    public sealed class MemberExpression : Expression
    {
        public Expression @object;
        public NameToken name;
        /// <summary>
        /// .Fire: an enum value without its type, which comes from where it goes (Csaba, 2026-12-19). The object is
        /// a name with no text, on the '.', bound to that type like Element in Element.Fire.
        /// </summary>
        public bool isShorthand;

        // Bound
        public PropertySymbol property;
    }

    public sealed class UnaryExpression : Expression
    {
        public UnaryOperator @operator;
        public TextSpan operatorSpan;
        public Expression operand;
        /// <summary>The T of a cast (T) x.</summary>
        public NameToken castTypeName;

        // Bound: a registered operator or cast, or null for the built-in meaning.
        public FunctionSymbol operatorFunction;
    }

    public sealed class BinaryExpression : Expression
    {
        public BinaryOperator @operator;
        public TextSpan operatorSpan;
        public Expression left;
        public Expression right;

        // Bound
        /// <summary>A registered operator, or null for the built-in meaning.</summary>
        public FunctionSymbol operatorFunction;
        /// <summary>"+" with a string on either side.</summary>
        public bool isStringConcat;
    }

    public sealed class ConditionalExpression : Expression
    {
        public Expression condition;
        public Expression whenTrue;
        public Expression whenFalse;
    }

    /// <summary>A vector literal (1, 2) or (1, 2, 3), typed from its target.</summary>
    public sealed class VectorExpression : Expression
    {
        public readonly List<Expression> elements = new();

        // Bound
        public ConstructorSymbol constructor;
    }

    /// <summary>
    /// A pair literal key: value, the only way to write a pair. Typed from its target, else from its parts.
    /// The colon binds loosest: "a": c ? 1 : 2 is a pair whose value is the conditional.
    /// </summary>
    public sealed class PairExpression : Expression
    {
        public Expression key;
        public Expression value;
    }

    /// <summary>
    /// A collection literal [1, 2, 3] (a list or a set) or ["a": 1, "b": 2] (a map), typed from its target
    /// like a vector literal. [] is an empty one of any collection type.
    /// </summary>
    public sealed class CollectionExpression : Expression
    {
        /// <summary>The items, or a map's values.</summary>
        public readonly List<Expression> elements = new();
        /// <summary>A map's keys, one per element; null for a list or set literal.</summary>
        public List<Expression> keys;
    }

    /// <summary>list[i] or map[key].</summary>
    public sealed class IndexExpression : Expression
    {
        public Expression @object;
        public Expression index;
    }

    /// <summary>
    /// 'fork' with the indented block under it, or 'fork loop' / 'fork while (…)' / 'fork for (…)' with the loop's block, or 'fork wait …':
    /// a single wait on the fork's line, with no block. Its type is task.
    /// </summary>
    public sealed class ForkExpression : Expression
    {
        /// <summary>All of the forked code: for 'fork wait …' only that wait.</summary>
        public Block body;
        /// <summary>The wait of 'fork wait …', or null: the task's progress is that wait's.</summary>
        public CallExpression wait;

        // Bound
        /// <summary>The fork block uses 'prog' (its task's progress is that value).</summary>
        public bool usesProgress;
    }

    /// <summary>Placeholder for an expression that could not be parsed. Its type is the error type.</summary>
    public sealed class ErrorExpression : Expression { }
}
