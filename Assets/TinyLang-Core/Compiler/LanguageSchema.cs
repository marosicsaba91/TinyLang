using System;
using System.Collections.Generic;

namespace Tiny.Compiler
{
    public enum BinaryOperator
    {
        Add,
        Subtract,
        Multiply,
        Divide,
        Modulo,
        Power,
        Equal,
        NotEqual,
        Less,
        LessEqual,
        Greater,
        GreaterEqual,
        And,
        Or,
    }

    public enum UnaryOperator
    {
        Negate,
        Not,
        Cast,       // (T) x: (int) truncates toward zero; other casts are registered with AddCast
    }

    /// <summary>
    /// Everything a script may touch: types with their properties and methods, functions, operators on
    /// registered types and read-only globals. Nothing is reflected. This is the engine-agnostic core of a TinyLang definition; the
    /// Unity-side TinyLangBuilder registers typed lambdas and fills the HostData fields.
    ///
    /// Registration mistakes are C# programmer errors and throw <see cref="ArgumentException"/>.
    /// Compiling a script never throws.
    /// </summary>
    public sealed class LanguageSchema
    {
        /// <summary>Where 'log' writes its text: a TinyLang's Log; on a bare schema, whatever the host sets (nothing by default).</summary>
        public Action<string> log;

        readonly Dictionary<string, TinyType> _types = new();
        readonly Dictionary<string, List<FunctionSymbol>> _functions = new();
        readonly Dictionary<string, GlobalSymbol> _globals = new();
        readonly Dictionary<BinaryOperator, List<FunctionSymbol>> _binaryOperators = new();
        readonly Dictionary<UnaryOperator, List<FunctionSymbol>> _unaryOperators = new();

        /// <summary>
        /// A language with bool, int, float, string and task. Every other type (Vector2, Color, an
        /// interface...) is registered with <see cref="AddValueType"/> or <see cref="AddReferenceType"/>.
        /// </summary>
        public LanguageSchema()
        {
            foreach (TinyType t in TinyType.builtIns) _types.Add(t.name, t);
            AddIntrinsics();
        }

        // ---- Lookup -------------------------------------------------------------------------

        public IEnumerable<TinyType> Types => _types.Values;
        public IEnumerable<GlobalSymbol> Globals => _globals.Values;
        public IEnumerable<string> FunctionNames => _functions.Keys;

        public TinyType FindType(string name) => name != null && _types.TryGetValue(name, out TinyType t) ? t : null;

        // ---- Collections --------------------------------------------------------------------

        /// <summary>The generic collection types: list&lt;T&gt;, set&lt;T&gt; and map&lt;K, V&gt;.</summary>
        public static bool IsCollectionName(string name) => name is "list" or "set" or "map";

        /// <summary>List, Set and Map: the collections' names before they became lowercase (2026-12-09), or null.</summary>
        public static string OldCollectionName(string name) => name is "List" or "Set" or "Map" ? name.ToLowerInvariant() : null;

        /// <summary>The built-in generic types: the collections, pair&lt;K, V&gt; and state&lt;T&gt;. There are no others.</summary>
        public static bool IsGenericName(string name) => IsCollectionName(name) || name is "pair" or "state";

        public TinyType ListOf(TinyType item) => CollectionOf(TypeKind.List, null, item);
        public TinyType SetOf(TinyType item) => CollectionOf(TypeKind.Set, null, item);
        public TinyType MapOf(TinyType key, TinyType value) => CollectionOf(TypeKind.Map, key, value);
        public TinyType PairOf(TinyType key, TinyType value) => CollectionOf(TypeKind.Pair, key, value);

        /// <summary>Gives a new state&lt;T&gt; type its runtime (a TinyLang sets it): the Value getter and setter, and the cast to T.</summary>
        public Action<TinyType> implementState;

        /// <summary>Whether state&lt;T&gt; may hold a value of this type: any stored type but a task or another state.</summary>
        public static bool CanBeState(TinyType value) => value.IsStorable && value.kind != TypeKind.Task && !value.IsState;

        /// <summary>
        /// state&lt;T&gt;: a shared value. A script uses it like a T: it converts to its value (if open), assigning a value
        /// sets it (open = true), and wait until change open waits for its next change. Made on first use, like a collection.
        /// </summary>
        public TinyType StateOf(TinyType value)
        {
            CheckValueType(value);
            if (!CanBeState(value)) throw new ArgumentException($"A state can't hold {value.name}");
            if (_types.TryGetValue($"state<{value.name}>", out TinyType t)) return t;
            TinyType made = TinyType.CreateState(value);
            _types.Add(made.name, made);
            made.valueProperty = made.AddProperty("Value", value, true);
            AddCast(made, value, true);
            implementState?.Invoke(made);
            return made;
        }

        readonly Dictionary<string, TinyType> _tuples = new();

        /// <summary>
        /// Several values (two to seven) as a function's or method's result, for a C# tuple: a script takes them apart with
        /// (a, b) = F(…). One type per element types.
        /// </summary>
        public TinyType TupleOf(params TinyType[] elements)
        {
            if (elements == null || elements.Length < 2 || elements.Length > 7) throw new ArgumentException("A tuple has 2 to 7 values");
            foreach (TinyType e in elements) CheckValueType(e);
            TinyType made = TinyType.CreateTuple((TinyType[])elements.Clone());
            if (_tuples.TryGetValue(made.name, out TinyType t)) return t;
            _tuples.Add(made.name, made);
            return made;
        }

        /// <summary>One type per element types, made on first use with its members; afterwards found by name like any type.</summary>
        TinyType CollectionOf(TypeKind kind, TinyType key, TinyType element)
        {
            if (key != null) CheckValueType(key);
            CheckValueType(element);
            TinyType made = TinyType.CreateCollection(kind, key, element);
            if (_types.TryGetValue(made.name, out TinyType t)) return t;
            _types.Add(made.name, made);
            if (kind == TypeKind.Pair)
            {
                made.AddProperty("key", key, false, true);
                made.AddProperty("value", element, false, true);
                return made; // written key: value only (PairExpression), no constructor
            }
            made.AddProperty("Count", TinyType.@int, false, true);
            made.AddMethod("Clear", TinyType.@void, [], true);
            switch (kind)
            {
                case TypeKind.List:
                    // Add(1, 2, 3) and Reset(1, 2, 3) take their items one by one (no list is made for them); AddAll(other) takes a whole one.
                    made.AddMethod("Add", TinyType.@void, [element], true, variadic: true);
                    made.AddMethod("Reset", TinyType.@void, [element], true, variadic: true);
                    made.AddMethod("AddAll", TinyType.@void, [made], true);
                    made.AddMethod("Insert", TinyType.@void, [TinyType.@int, element], true);
                    made.AddMethod("RemoveAt", TinyType.@void, [TinyType.@int], true);
                    made.AddMethod("Remove", TinyType.@void, [element], true);
                    made.AddMethod("Contains", TinyType.@bool, [element], true);
                    made.AddMethod("IndexOf", TinyType.@int, [element], true);
                    break;
                case TypeKind.Set:
                    made.AddMethod("Add", TinyType.@void, [element], true, variadic: true);
                    made.AddMethod("Reset", TinyType.@void, [element], true, variadic: true);
                    made.AddMethod("AddAll", TinyType.@void, [made], true);
                    made.AddMethod("Remove", TinyType.@void, [element], true);
                    made.AddMethod("Contains", TinyType.@bool, [element], true);
                    break;
                default:
                    made.AddMethod("ContainsKey", TinyType.@bool, [key], true);
                    // map[key] = v only changes a key that is there; Add only adds (all the pairs or none); Merge adds or
                    // overwrites; Reset clears, then adds. Add("a": 1, "b": 2) takes pair literals; AddAll / MergeAll a whole map.
                    TinyType pair = PairOf(key, element);
                    made.AddMethod("Add", TinyType.@void, [pair], true, variadic: true);
                    made.AddMethod("Merge", TinyType.@void, [pair], true, variadic: true);
                    made.AddMethod("Reset", TinyType.@void, [pair], true, variadic: true);
                    made.AddMethod("AddAll", TinyType.@void, [made], true);
                    made.AddMethod("MergeAll", TinyType.@void, [made], true);
                    made.AddMethod("Remove", TinyType.@void, [key], true);
                    break;
            }
            return made;
        }
        public GlobalSymbol FindGlobal(string name) => name != null && _globals.TryGetValue(name, out GlobalSymbol g) ? g : null;

        public IReadOnlyList<FunctionSymbol> FindFunctions(string name) =>
            name != null && _functions.TryGetValue(name, out List<FunctionSymbol> list) ? list : Array.Empty<FunctionSymbol>();

        public IReadOnlyList<FunctionSymbol> FindOperators(BinaryOperator op) =>
            _binaryOperators.TryGetValue(op, out List<FunctionSymbol> list) ? list : Array.Empty<FunctionSymbol>();

        public IReadOnlyList<FunctionSymbol> FindOperators(UnaryOperator op) =>
            _unaryOperators.TryGetValue(op, out List<FunctionSymbol> list) ? list : Array.Empty<FunctionSymbol>();

        // ---- Registration -------------------------------------------------------------------

        /// <summary>Registers a whitelisted reference type (an opaque handle; scripts get values of it through link rows).</summary>
        public TinyType AddReferenceType(string name, object hostType = null) => AddType(name, TypeKind.Reference, hostType);

        /// <summary>Registers another value type. Give it a constructor to build it from a vector literal.</summary>
        public TinyType AddValueType(string name, object hostType = null) => AddType(name, TypeKind.Value, hostType);

        /// <summary>
        /// Registers an enum with its value names. It gets the static properties name.Value1..., the
        /// static method name.All() → List&lt;name&gt;, the property e.Value (int) and the function name(int).
        /// The engine layer implements them and sets <see cref="TinyType.enumValues"/>.
        /// </summary>
        public TinyType AddEnumType(string name, string[] names, object hostType = null)
        {
            if (names == null || names.Length == 0) throw new ArgumentException($"Enum '{name}' has no values");
            TinyType t = AddType(name, TypeKind.Enum, hostType);
            t.EnumNames = (string[])names.Clone();
            foreach (string n in names)
            {
                CheckName(n);
                t.AddProperty(n, t, false, isStatic: true);
            }
            t.AddMethod("All", ListOf(t), [], isStatic: true);
            t.AddProperty("Value", TinyType.@int, false);
            AddFunction(name, t, TinyType.@int);
            return t;
        }

        TinyType AddType(string name, TypeKind kind, object hostType)
        {
            CheckName(name);
            if (_types.ContainsKey(name) || IsGenericName(name)) throw new ArgumentException($"Type '{name}' is already registered");
            if (_globals.ContainsKey(name)) throw new ArgumentException($"'{name}' is already a global");
            TinyType t = TinyType.Create(name, kind);
            t.hostType = hostType;
            _types.Add(name, t);
            return t;
        }

        public ConstructorSymbol AddConstructor(TinyType type, params TinyType[] parameters)
        {
            CheckOwnType(type);
            if (Array.IndexOf(TinyType.builtIns, type) >= 0)
                throw new ArgumentException($"Built-in type '{type.name}' can't get new constructors");
            if (parameters == null || parameters.Length < 2)
                throw new ArgumentException("A constructor needs at least two parameters: (x) is an ordinary bracketed value");
            foreach (TinyType p in parameters) CheckValueType(p);
            return type.AddConstructor((TinyType[])parameters.Clone());
        }

        public FunctionSymbol AddFunction(string name, TinyType returnType, params TinyType[] parameters) =>
            AddFunction(name, FunctionKind.Normal, false, returnType, parameters);

        /// <summary>owner.name, readable and, when settable, assignable: v.x = 10.</summary>
        public PropertySymbol AddProperty(TinyType owner, string name, TinyType type, bool settable)
        {
            CheckName(name);
            CheckValueType(owner);
            CheckValueType(type);
            return owner.AddProperty(name, type, settable);
        }

        /// <summary>owner.name(parameters): a function whose first argument is the object.</summary>
        public FunctionSymbol AddMethod(TinyType owner, string name, TinyType returnType, params TinyType[] parameters)
        {
            CheckName(name);
            CheckValueType(owner);
            CheckReturnType(returnType);
            foreach (TinyType p in parameters) CheckParameterType(p);
            return owner.AddMethod(name, returnType, parameters);
        }

        /// <summary>Registers a blocking C# coroutine (for example Spawn). Coroutine scripts only.</summary>
        public FunctionSymbol AddCoroutine(string name, params TinyType[] parameters) =>
            AddFunction(name, FunctionKind.Coroutine, false, TinyType.@float, parameters);

        /// <summary>
        /// Registers a wait function (wait Name(…)): it gives its progress, a float. Coroutine scripts only.
        /// The runtime implements it with a wait it makes from the arguments.
        /// </summary>
        public FunctionSymbol AddWait(string name, params TinyType[] parameters) =>
            AddFunction(name, FunctionKind.Wait, false, TinyType.@float, parameters);

        public FunctionSymbol AddVariadicFunction(string name, TinyType returnType, params TinyType[] parameters) =>
            AddFunction(name, FunctionKind.Normal, true, returnType, parameters);

        FunctionSymbol AddFunction(string name, FunctionKind kind, bool variadic, TinyType returnType, TinyType[] parameters, bool intrinsic = false)
        {
            if (!intrinsic) CheckName(name);
            if (returnType == null) throw new ArgumentNullException(nameof(returnType));
            CheckReturnType(returnType);
            parameters = parameters ?? [];
            foreach (TinyType p in parameters) CheckParameterType(p);
            if (variadic && parameters.Length == 0) throw new ArgumentException("A variadic function needs a parameter to repeat");
            if (kind == FunctionKind.Coroutine && returnType != TinyType.@float)
                throw new ArgumentException("A blocking coroutine gives its progress: a float");

            if (!_functions.TryGetValue(name, out List<FunctionSymbol> list))
                _functions.Add(name, list = []);
            foreach (FunctionSymbol f in list)
                if (TinyType.SameTypes(f.parameters, parameters) && f.isVariadic == variadic)
                    throw new ArgumentException($"Function {f} is already registered");

            var fn = new FunctionSymbol(name, returnType, (TinyType[])parameters.Clone(), kind, variadic, intrinsic);
            list.Add(fn);
            return fn;
        }

        public FunctionSymbol AddOperator(BinaryOperator op, TinyType left, TinyType right, TinyType result)
        {
            if (op is BinaryOperator.And or BinaryOperator.Or)
                throw new ArgumentException("& and | work on bool only");
            CheckValueType(left);
            CheckValueType(right);
            CheckValueType(result);
            if (!_binaryOperators.TryGetValue(op, out List<FunctionSymbol> list))
                _binaryOperators.Add(op, list = []);
            var parameters = new[] { left, right };
            foreach (FunctionSymbol f in list)
                if (TinyType.SameTypes(f.parameters, parameters))
                    throw new ArgumentException($"Operator {op} ({left}, {right}) is already registered");
            var fn = new FunctionSymbol(OperatorText(op), result, parameters, FunctionKind.Normal, false, false);
            list.Add(fn);
            return fn;
        }

        public FunctionSymbol AddOperator(UnaryOperator op, TinyType operand, TinyType result)
        {
            if (op == UnaryOperator.Not) throw new ArgumentException("! works on bool only");
            if (op == UnaryOperator.Cast) throw new ArgumentException("Register a cast with AddCast");
            CheckValueType(operand);
            CheckValueType(result);
            if (!_unaryOperators.TryGetValue(op, out List<FunctionSymbol> list))
                _unaryOperators.Add(op, list = []);
            foreach (FunctionSymbol f in list)
                if (f.parameters[0] == operand)
                    throw new ArgumentException($"Operator {op} ({operand}) is already registered");
            var fn = new FunctionSymbol(OperatorText(op), result, [operand], FunctionKind.Normal, false, false);
            list.Add(fn);
            return fn;
        }

        /// <summary>A conversion scripts write as (to) x; an implicit one also applies wherever a 'to' is expected.</summary>
        public FunctionSymbol AddCast(TinyType from, TinyType to, bool isImplicit)
        {
            CheckValueType(from);
            CheckValueType(to);
            if (from == to || (from.IsNumeric && to.IsNumeric)) throw new ArgumentException($"A cast from {from} to {to} is built in");
            if (from.FindCast(to, false) != null) throw new ArgumentException($"A cast from {from} to {to} is already registered");
            var fn = new FunctionSymbol("(" + to.name + ")", to, [from], FunctionKind.Normal, false, false);
            from.AddCast(fn, isImplicit);
            return fn;
        }

        /// <summary>A read-only global, such as time.</summary>
        public GlobalSymbol AddGlobal(string name, TinyType type, object hostData = null)
        {
            CheckName(name);
            CheckValueType(type);
            if (_globals.ContainsKey(name)) throw new ArgumentException($"Global '{name}' is already registered");
            if (_types.ContainsKey(name)) throw new ArgumentException($"'{name}' is already a type");
            var g = new GlobalSymbol(name, type) { hostData = hostData };
            _globals.Add(name, g);
            return g;
        }

        void AddIntrinsics()
        {
            TinyType task = TinyType.task;
            // wait seconds t: a core implementation a language may replace (Unity's ticks with its main loop).
            AddFunction("seconds", FunctionKind.Wait, false, TinyType.@float, [TinyType.@float], true).Named("seconds");
            // The keyword forms: wait until c, wait all a, b, wait any list, wait until change all / any a, b.
            // The change forms have names with a space, so no script or host name can reach them.
            AddFunction(Parser.changeAll, FunctionKind.Wait, true, TinyType.@float, [TinyType.any], true).Named("values");
            AddFunction(Parser.changeAny, FunctionKind.Wait, true, TinyType.@float, [TinyType.any], true).Named("values");
            AddFunction("until", FunctionKind.Wait, false, TinyType.@float, [TinyType.@bool], true).Named("condition");
            AddFunction("all", FunctionKind.Wait, true, TinyType.@float, [task], true).Named("tasks");
            AddFunction("all", FunctionKind.Wait, false, TinyType.@float, [ListOf(task)], true).Named("tasks");
            AddFunction("any", FunctionKind.Wait, true, TinyType.@float, [task], true).Named("tasks");
            AddFunction("any", FunctionKind.Wait, false, TinyType.@float, [ListOf(task)], true).Named("tasks");
            AddFunction("IsRunning", FunctionKind.Normal, false, TinyType.@bool, [task], true).Named("task");
            AddFunction("Progress", FunctionKind.Normal, false, TinyType.@float, [task], true).Named("task");
        }

        void CheckOwnType(TinyType type)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            if (FindType(type.name) != type) throw new ArgumentException($"Type '{type.name}' is not registered in this language");
        }

        /// <summary>Nothing (void), a stored type, or a tuple of this language's.</summary>
        void CheckReturnType(TinyType type)
        {
            if (type == TinyType.@void) return;
            if (type?.kind != TypeKind.Tuple) CheckValueType(type);
            else if (!_tuples.TryGetValue(type.name, out TinyType own) || own != type)
                throw new ArgumentException($"Tuple type '{type.name}' is not made by this language: use TupleOf");
        }

        void CheckValueType(TinyType type)
        {
            CheckOwnType(type);
            if (!type.IsStorable) throw new ArgumentException($"'{type.name}' can't be used here");
        }

        /// <summary>A stored type, or any: a function's parameter may take every value.</summary>
        void CheckParameterType(TinyType type)
        {
            if (type != TinyType.any) CheckValueType(type);
        }

        static void CheckName(string name)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Name is empty");
            bool ok = IsIdentStart(name[0]);
            for (int k = 1; k < name.Length && ok; k++) ok = IsIdentStart(name[k]) || (name[k] >= '0' && name[k] <= '9');
            if (!ok) throw new ArgumentException($"'{name}' is not a valid name");
            if (Lexer.IsKeyword(name)) throw new ArgumentException($"'{name}' is a keyword");
        }

        static bool IsIdentStart(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_';

        public static string OperatorText(BinaryOperator op)
        {
            switch (op)
            {
                case BinaryOperator.Add: return "+";
                case BinaryOperator.Subtract: return "-";
                case BinaryOperator.Multiply: return "*";
                case BinaryOperator.Divide: return "/";
                case BinaryOperator.Modulo: return "%";
                case BinaryOperator.Power: return "^";
                case BinaryOperator.Equal: return "==";
                case BinaryOperator.NotEqual: return "!=";
                case BinaryOperator.Less: return "<";
                case BinaryOperator.LessEqual: return "<=";
                case BinaryOperator.Greater: return ">";
                case BinaryOperator.GreaterEqual: return ">=";
                case BinaryOperator.And: return "&";
                case BinaryOperator.Or: return "|";
                default: return op.ToString();
            }
        }

        public static string OperatorText(UnaryOperator op)
        {
            switch (op)
            {
                case UnaryOperator.Negate: return "-";
                case UnaryOperator.Not: return "!";
                default: return "(cast)";
            }
        }
    }
}
