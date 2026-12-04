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
    }

    /// <summary>
    /// Everything a script may touch: types, functions, operators on registered types and read-only
    /// globals. Nothing is reflected. This is the engine-agnostic core of a TinyLang definition; the
    /// Unity-side TinyLangBuilder registers typed lambdas and fills the HostData fields.
    ///
    /// Registration mistakes are C# programmer errors and throw <see cref="ArgumentException"/>.
    /// Compiling a script never throws.
    /// </summary>
    public sealed class LanguageSchema
    {
        readonly Dictionary<string, TinyType> _types = new Dictionary<string, TinyType>();
        readonly Dictionary<string, List<FunctionSymbol>> _functions = new Dictionary<string, List<FunctionSymbol>>();
        readonly Dictionary<string, GlobalSymbol> _globals = new Dictionary<string, GlobalSymbol>();
        readonly Dictionary<BinaryOperator, List<FunctionSymbol>> _binaryOperators = new Dictionary<BinaryOperator, List<FunctionSymbol>>();
        readonly Dictionary<UnaryOperator, List<FunctionSymbol>> _unaryOperators = new Dictionary<UnaryOperator, List<FunctionSymbol>>();

        public bool HasStandardLibrary { get; private set; }
        /// <summary>Whether Vector2 / Vector3 (and their vector literals) are available, see <see cref="UseVectors"/>.</summary>
        public bool HasVectors { get; private set; }

        /// <summary>A language with bool, int, float, string and task. Vectors are opt-in (<see cref="UseVectors"/>).</summary>
        public LanguageSchema()
        {
            foreach (TinyType t in TinyType.BuiltIns)
                if (t != TinyType.Vector2 && t != TinyType.Vector3) _types.Add(t.Name, t);
            AddIntrinsics();
        }

        // ---- Lookup -------------------------------------------------------------------------

        public IEnumerable<TinyType> Types => _types.Values;
        public IEnumerable<GlobalSymbol> Globals => _globals.Values;
        public IEnumerable<string> FunctionNames => _functions.Keys;

        public TinyType FindType(string name) => name != null && _types.TryGetValue(name, out TinyType t) ? t : null;
        public GlobalSymbol FindGlobal(string name) => name != null && _globals.TryGetValue(name, out GlobalSymbol g) ? g : null;

        public IReadOnlyList<FunctionSymbol> FindFunctions(string name) =>
            name != null && _functions.TryGetValue(name, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        public IReadOnlyList<FunctionSymbol> FindOperators(BinaryOperator op) =>
            _binaryOperators.TryGetValue(op, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        public IReadOnlyList<FunctionSymbol> FindOperators(UnaryOperator op) =>
            _unaryOperators.TryGetValue(op, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        // ---- Registration -------------------------------------------------------------------

        /// <summary>Registers a whitelisted reference type (an opaque handle; scripts get values of it through @Ref).</summary>
        public TinyType AddReferenceType(string name, object hostType = null) => AddType(name, TypeKind.Reference, hostType);

        /// <summary>Registers another value type. Give it a constructor to build it from a vector literal.</summary>
        public TinyType AddValueType(string name, object hostType = null) => AddType(name, TypeKind.Value, hostType);

        TinyType AddType(string name, TypeKind kind, object hostType)
        {
            CheckName(name);
            if (_types.ContainsKey(name)) throw new ArgumentException($"Type '{name}' is already registered");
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
            foreach (TinyType p in parameters) CheckValueType(p);
            if (variadic && parameters.Length == 0) throw new ArgumentException("A variadic function needs a parameter to repeat");
            if (kind == FunctionKind.Coroutine && returnType != TinyType.Float)
                throw new ArgumentException("A blocking coroutine gives its progress: a float");

            if (!_functions.TryGetValue(name, out List<FunctionSymbol> list))
                _functions.Add(name, list = new List<FunctionSymbol>());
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
                _binaryOperators.Add(op, list = new List<FunctionSymbol>());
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
            CheckValueType(operand);
            CheckValueType(result);
            if (!_unaryOperators.TryGetValue(op, out List<FunctionSymbol> list))
                _unaryOperators.Add(op, list = new List<FunctionSymbol>());
            foreach (FunctionSymbol f in list)
                if (f.Parameters[0] == operand)
                    throw new ArgumentException($"Operator {op} ({operand}) is already registered");
            var fn = new FunctionSymbol(OperatorText(op), result, new[] { operand }, FunctionKind.Normal, false, false);
            list.Add(fn);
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

        /// <summary>Min, Max, Clamp, Abs, Round(x, digits) and Select. Calling it twice does nothing.</summary>
        public LanguageSchema UseStandardLibrary()
        {
            if (HasStandardLibrary) return this;
            HasStandardLibrary = true;
            TinyType i = TinyType.Int, f = TinyType.Float;
            foreach (TinyType t in new[] { i, f })
            {
                AddFunction("Min", t, t, t);
                AddFunction("Max", t, t, t);
                AddFunction("Clamp", t, t, t, t);
                AddFunction("Abs", t, t);
            }
            AddFunction("Round", f, f, i);
            foreach (TinyType t in new[] { i, f, TinyType.Bool, TinyType.String })
                AddFunction("Select", t, TinyType.Bool, t, t);
            if (HasVectors) AddVectorSelects();
            return this;
        }

        /// <summary>
        /// Adds the built-in Vector2 and Vector3 types: their names, their vector literals (1, 2) and,
        /// with the standard library, Select on them. Their functions and operators are registered by the
        /// language that wants them. Calling it twice does nothing.
        /// </summary>
        public LanguageSchema UseVectors()
        {
            if (HasVectors) return this;
            HasVectors = true;
            _types.Add(TinyType.Vector2.Name, TinyType.Vector2);
            _types.Add(TinyType.Vector3.Name, TinyType.Vector3);
            if (HasStandardLibrary) AddVectorSelects();
            return this;
        }

        void AddVectorSelects()
        {
            foreach (TinyType t in new[] { TinyType.Vector2, TinyType.Vector3 })
                AddFunction("Select", t, TinyType.Bool, t, t);
        }

        void AddIntrinsics()
        {
            TinyType task = TinyType.Task;
            AddFunction("WaitSeconds", FunctionKind.Wait, false, TinyType.Float, new[] { TinyType.Float }, true);
            AddFunction("WaitFrame", FunctionKind.Wait, false, TinyType.Float, Array.Empty<TinyType>(), true);
            AddFunction("WaitUntil", FunctionKind.Wait, false, TinyType.Float, new[] { TinyType.Bool }, true);
            AddFunction("WaitAll", FunctionKind.Wait, true, TinyType.Float, new[] { task }, true);
            AddFunction("WaitAny", FunctionKind.Wait, true, TinyType.Float, new[] { task }, true);
            AddFunction("Stop", FunctionKind.Normal, true, TinyType.Void, new[] { task }, true);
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

        public static string OperatorText(UnaryOperator op) => op == UnaryOperator.Negate ? "-" : "!";
    }
}
