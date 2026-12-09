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
            foreach (TinyType t in TinyType.BuiltIns) _types.Add(t.Name, t);
            AddIntrinsics();
        }

        // ---- Lookup -------------------------------------------------------------------------

        public IEnumerable<TinyType> Types => _types.Values;
        public IEnumerable<GlobalSymbol> Globals => _globals.Values;
        public IEnumerable<string> FunctionNames => _functions.Keys;

        public TinyType FindType(string name) => name != null && _types.TryGetValue(name, out TinyType t) ? t : null;

        // ---- Collections --------------------------------------------------------------------

        /// <summary>The generic collection types: list&lt;T&gt;, set&lt;T&gt; and map&lt;K, V&gt;.</summary>
        public static bool IsCollectionName(string name) => name == "list" || name == "set" || name == "map";

        /// <summary>List, Set and Map: the collections' names before they became lowercase (2026-12-09), or null.</summary>
        public static string OldCollectionName(string name) => name == "List" || name == "Set" || name == "Map" ? name.ToLowerInvariant() : null;

        /// <summary>The built-in generic types: the collections and pair&lt;K, V&gt;.</summary>
        public static bool IsGenericName(string name) => IsCollectionName(name) || name == "pair";

        public TinyType ListOf(TinyType item) => CollectionOf(TypeKind.List, null, item);
        public TinyType SetOf(TinyType item) => CollectionOf(TypeKind.Set, null, item);
        public TinyType MapOf(TinyType key, TinyType value) => CollectionOf(TypeKind.Map, key, value);
        public TinyType PairOf(TinyType key, TinyType value) => CollectionOf(TypeKind.Pair, key, value);

        /// <summary>One type per element types, made on first use with its members; afterwards found by name like any type.</summary>
        TinyType CollectionOf(TypeKind kind, TinyType key, TinyType element)
        {
            if (key != null) CheckValueType(key);
            CheckValueType(element);
            TinyType made = TinyType.CreateCollection(kind, key, element);
            if (_types.TryGetValue(made.Name, out TinyType t)) return t;
            _types.Add(made.Name, made);
            if (kind == TypeKind.Pair)
            {
                made.AddProperty("key", key, false, true);
                made.AddProperty("value", element, false, true);
                return made; // written key: value only (PairExpression), no constructor
            }
            made.AddProperty("Count", TinyType.Int, false, true);
            made.AddMethod("Clear", TinyType.Void, Array.Empty<TinyType>(), true);
            switch (kind)
            {
                case TypeKind.List:
                    made.AddMethod("Add", TinyType.Void, new[] { element }, true);
                    made.AddMethod("Insert", TinyType.Void, new[] { TinyType.Int, element }, true);
                    made.AddMethod("RemoveAt", TinyType.Void, new[] { TinyType.Int }, true);
                    made.AddMethod("Remove", TinyType.Void, new[] { element }, true);
                    made.AddMethod("Contains", TinyType.Bool, new[] { element }, true);
                    made.AddMethod("IndexOf", TinyType.Int, new[] { element }, true);
                    break;
                case TypeKind.Set:
                    made.AddMethod("Add", TinyType.Void, new[] { element }, true);
                    made.AddMethod("Remove", TinyType.Void, new[] { element }, true);
                    made.AddMethod("Contains", TinyType.Bool, new[] { element }, true);
                    break;
                default:
                    made.AddMethod("ContainsKey", TinyType.Bool, new[] { key }, true);
                    // map[key] = v only changes a key that is there; Add only adds (a pair, or all the items of a map
                    // or none); Merge adds or overwrites. Add("F": 23) takes a pair literal.
                    TinyType pair = PairOf(key, element);
                    made.AddMethod("Add", TinyType.Void, new[] { pair }, true);
                    made.AddMethod("Add", TinyType.Void, new[] { made }, true);
                    made.AddMethod("Merge", TinyType.Void, new[] { pair }, true);
                    made.AddMethod("Merge", TinyType.Void, new[] { made }, true);
                    made.AddMethod("Remove", TinyType.Void, new[] { key }, true);
                    break;
            }
            return made;
        }
        public GlobalSymbol FindGlobal(string name) => name != null && _globals.TryGetValue(name, out GlobalSymbol g) ? g : null;

        public IReadOnlyList<FunctionSymbol> FindFunctions(string name) =>
            name != null && _functions.TryGetValue(name, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        public IReadOnlyList<FunctionSymbol> FindOperators(BinaryOperator op) =>
            _binaryOperators.TryGetValue(op, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        public IReadOnlyList<FunctionSymbol> FindOperators(UnaryOperator op) =>
            _unaryOperators.TryGetValue(op, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        // ---- Registration -------------------------------------------------------------------

        /// <summary>Registers a whitelisted reference type (an opaque handle; scripts get values of it through [Ref] rows).</summary>
        public TinyType AddReferenceType(string name, object hostType = null) => AddType(name, TypeKind.Reference, hostType);

        /// <summary>Registers another value type. Give it a constructor to build it from a vector literal.</summary>
        public TinyType AddValueType(string name, object hostType = null) => AddType(name, TypeKind.Value, hostType);

        /// <summary>
        /// Registers an enum with its value names. It gets the static properties name.Value1..., the
        /// static method name.All() → List&lt;name&gt;, the property e.Value (int) and the function name(int).
        /// The engine layer implements them and sets <see cref="TinyType.EnumValues"/>.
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
            t.AddMethod("All", ListOf(t), Array.Empty<TinyType>(), isStatic: true);
            t.AddProperty("Value", TinyType.Int, false);
            AddFunction(name, t, TinyType.Int);
            return t;
        }

        TinyType AddType(string name, TypeKind kind, object hostType)
        {
            CheckName(name);
            if (_types.ContainsKey(name) || IsGenericName(name)) throw new ArgumentException($"Type '{name}' is already registered");
            if (_globals.ContainsKey(name)) throw new ArgumentException($"'{name}' is already a global");
            TinyType t = TinyType.Create(name, kind);
            t.HostType = hostType;
            _types.Add(name, t);
            return t;
        }

        public ConstructorSymbol AddConstructor(TinyType type, params TinyType[] parameters)
        {
            CheckOwnType(type);
            if (Array.IndexOf(TinyType.BuiltIns, type) >= 0)
                throw new ArgumentException($"Built-in type '{type.Name}' can't get new constructors");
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
            if (returnType != TinyType.Void) CheckValueType(returnType);
            foreach (TinyType p in parameters) CheckParameterType(p);
            return owner.AddMethod(name, returnType, parameters);
        }

        /// <summary>Registers a blocking C# coroutine (for example Spawn). Coroutine scripts only.</summary>
        public FunctionSymbol AddCoroutine(string name, params TinyType[] parameters) =>
            AddFunction(name, FunctionKind.Coroutine, false, TinyType.Float, parameters);

        public FunctionSymbol AddVariadicFunction(string name, TinyType returnType, params TinyType[] parameters) =>
            AddFunction(name, FunctionKind.Normal, true, returnType, parameters);

        FunctionSymbol AddFunction(string name, FunctionKind kind, bool variadic, TinyType returnType, TinyType[] parameters, bool intrinsic = false)
        {
            CheckName(name);
            if (returnType == null) throw new ArgumentNullException(nameof(returnType));
            if (returnType != TinyType.Void) CheckValueType(returnType);
            parameters = parameters ?? Array.Empty<TinyType>();
            foreach (TinyType p in parameters) CheckParameterType(p);
            if (variadic && parameters.Length == 0) throw new ArgumentException("A variadic function needs a parameter to repeat");
            if (kind == FunctionKind.Coroutine && returnType != TinyType.Float)
                throw new ArgumentException("A blocking coroutine gives its progress: a float");

            if (!_functions.TryGetValue(name, out List<FunctionSymbol> list))
                _functions.Add(name, list = new());
            foreach (FunctionSymbol f in list)
                if (TinyType.SameTypes(f.Parameters, parameters) && f.IsVariadic == variadic)
                    throw new ArgumentException($"Function {f} is already registered");

            var fn = new FunctionSymbol(name, returnType, (TinyType[])parameters.Clone(), kind, variadic, intrinsic);
            list.Add(fn);
            return fn;
        }

        public FunctionSymbol AddOperator(BinaryOperator op, TinyType left, TinyType right, TinyType result)
        {
            if (op == BinaryOperator.And || op == BinaryOperator.Or)
                throw new ArgumentException("& and | work on bool only");
            CheckValueType(left);
            CheckValueType(right);
            CheckValueType(result);
            if (!_binaryOperators.TryGetValue(op, out List<FunctionSymbol> list))
                _binaryOperators.Add(op, list = new());
            var parameters = new[] { left, right };
            foreach (FunctionSymbol f in list)
                if (TinyType.SameTypes(f.Parameters, parameters))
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
                _unaryOperators.Add(op, list = new());
            foreach (FunctionSymbol f in list)
                if (f.Parameters[0] == operand)
                    throw new ArgumentException($"Operator {op} ({operand}) is already registered");
            var fn = new FunctionSymbol(OperatorText(op), result, new[] { operand }, FunctionKind.Normal, false, false);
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
            var fn = new FunctionSymbol("(" + to.Name + ")", to, new[] { from }, FunctionKind.Normal, false, false);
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
            var g = new GlobalSymbol(name, type) { HostData = hostData };
            _globals.Add(name, g);
            return g;
        }

        void AddIntrinsics()
        {
            TinyType task = TinyType.Task;
            AddFunction("Seconds", FunctionKind.Wait, false, TinyType.Float, new[] { TinyType.Float }, true);
            AddFunction("Frame", FunctionKind.Wait, false, TinyType.Float, Array.Empty<TinyType>(), true);
            // The keyword forms: wait until c, wait all a, b, wait any list.
            AddFunction("until", FunctionKind.Wait, false, TinyType.Float, new[] { TinyType.Bool }, true);
            AddFunction("all", FunctionKind.Wait, true, TinyType.Float, new[] { task }, true);
            AddFunction("all", FunctionKind.Wait, false, TinyType.Float, new[] { ListOf(task) }, true);
            AddFunction("any", FunctionKind.Wait, true, TinyType.Float, new[] { task }, true);
            AddFunction("any", FunctionKind.Wait, false, TinyType.Float, new[] { ListOf(task) }, true);
            AddFunction("IsRunning", FunctionKind.Normal, false, TinyType.Bool, new[] { task }, true);
            AddFunction("Progress", FunctionKind.Normal, false, TinyType.Float, new[] { task }, true);
        }

        void CheckOwnType(TinyType type)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            if (FindType(type.Name) != type) throw new ArgumentException($"Type '{type.Name}' is not registered in this language");
        }

        void CheckValueType(TinyType type)
        {
            CheckOwnType(type);
            if (!type.IsStorable) throw new ArgumentException($"'{type.Name}' can't be used here");
        }

        /// <summary>A stored type, or any: a function's parameter may take every value.</summary>
        void CheckParameterType(TinyType type)
        {
            if (type != TinyType.Any) CheckValueType(type);
        }

        static void CheckName(string name)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Name is empty");
            bool ok = IsIdentStart(name[0]);
            for (int k = 1; k < name.Length && ok; k++) ok = IsIdentStart(name[k]) || (name[k] >= '0' && name[k] <= '9');
            if (!ok) throw new ArgumentException($"'{name}' is not a valid name");
            if (Lexer.IsKeyword(name)) throw new ArgumentException($"'{name}' is a keyword");
        }

        static bool IsIdentStart(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';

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
