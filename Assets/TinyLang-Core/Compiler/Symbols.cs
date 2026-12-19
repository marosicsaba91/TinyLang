using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Tiny.Compiler
{
    public enum TypeKind
    {
        /// <summary>The type of an expression that already has an error. Never reported again.</summary>
        Error,
        /// <summary>The return type of a function that returns nothing.</summary>
        Void,
        /// <summary>A vector literal such as (1, 2) before it gets its type from its target.</summary>
        UntypedVector,
        /// <summary>A collection literal such as [1, 2] or ["a": 1] before it gets its type from its target.</summary>
        UntypedCollection,
        UntypedPair,
        /// <summary>An enum value written without its type, .Fire, before it gets its type from its target.</summary>
        UntypedEnum,
        Bool,
        Int,
        Float,
        String,
        Task,
        /// <summary>
        /// A whitelisted reference type (an interface, a class, a UnityEngine.Object type...): an opaque handle, can be a link row.
        /// The built-in state&lt;T&gt; is one too (see <see cref="TinyType.IsState"/>).
        /// </summary>
        Reference,
        /// <summary>Any other registered value type (for example a Vector2 or a Color). Built from a vector literal if it has a constructor.</summary>
        Value,
        /// <summary>A registered C# enum: Element.Fire, e.Value, Element(2), Element.All(). Compared with == and != only.</summary>
        Enum,
        /// <summary>List&lt;T&gt;: a reference, like C#'s List.</summary>
        List,
        /// <summary>Set&lt;T&gt;: a reference, like C#'s HashSet.</summary>
        Set,
        /// <summary>Map&lt;K, V&gt;: a reference, like C#'s Dictionary.</summary>
        Map,
        /// <summary>pair&lt;K, V&gt;: a read-only value with .key and .value, made by pair(k, v) or (k, v), and given by a for … in over a Map.</summary>
        Pair,
        /// <summary>Any value, for a C# function's object parameter (Log(object)). Never a variable's or a return type.</summary>
        Any,
        /// <summary>
        /// Several values (a C# tuple), only as a function's result: (Vector3, Vector3). Never stored as it is: a script
        /// takes the values apart at once with (a, b) = F(…).
        /// </summary>
        Tuple,
    }

    public sealed class TinyType
    {
        public readonly string name;
        public readonly TypeKind kind;
        /// <summary>Optional host type (for example typeof(UnityEngine.Vector2)), set by the engine layer.</summary>
        public object hostType;
        /// <summary>Its objects tell when they change (the host type implements IChanging): wait UntilChange takes it, and 'wait until' hears it without ticking.</summary>
        public bool isChanging;
        /// <summary>
        /// The runtime default of a registered <see cref="TypeKind.Value"/> type (for example a boxed default(Color)),
        /// set by the engine layer. Built-in and reference types have fixed defaults.
        /// </summary>
        public object defaultValue;

        /// <summary>Runtime helpers of a registered value type (Tiny.Runtime.ValueOps&lt;T&gt;), so a struct variable is written without boxing.</summary>
        public object valueOps;
        /// <summary>
        /// Optional text of a runtime value of this type, for string '+' and the Inspector (for example
        /// "(1, 2)" for a Vector2), set by the engine layer. Without it a value's ToString() is used.
        /// </summary>
        public Func<object, string> format;
        /// <summary>The value names of an Enum type, in the order of <see cref="enumValues"/>.</summary>
        public string[] EnumNames { get; internal set; }
        /// <summary>The runtime values of an Enum type (set by the engine layer); the first is its default.</summary>
        public object[] enumValues;
        /// <summary>The item type of a List or Set, the value type of a Map, a pair or a state.</summary>
        public TinyType ElementType { get; private set; }
        /// <summary>The key type of a Map or a pair.</summary>
        public TinyType KeyType { get; private set; }
        /// <summary>The value types of a Tuple, in order; null for any other type.</summary>
        public IReadOnlyList<TinyType> TupleElements { get; private set; }

        internal static TinyType CreateTuple(TinyType[] elements) =>
            new("(" + string.Join(", ", elements.Select(e => e.name)) + ")", TypeKind.Tuple) { TupleElements = elements };

        /// <summary>
        /// The built-in state&lt;T&gt;: a reference to a shared value (Tiny.IGetState / ISetState / IState in C#). It converts to
        /// its value by itself, assigning a value sets it, and it tells when it changes.
        /// </summary>
        public bool IsState => kind == TypeKind.Reference && ElementType != null;

        internal static TinyType CreateState(TinyType value) =>
            new($"state<{value.name}>", TypeKind.Reference) { ElementType = value, isChanging = true };

        readonly List<ConstructorSymbol> _constructors = new();
        public IReadOnlyList<ConstructorSymbol> Constructors => _constructors;

        TinyType(string name, TypeKind kind)
        {
            this.name = name;
            this.kind = kind;
        }

        internal static TinyType Create(string name, TypeKind kind) => new(name, kind);

        internal static TinyType CreateCollection(TypeKind kind, TinyType key, TinyType element)
        {
            string name = kind == TypeKind.Map ? $"map<{key.name}, {element.name}>" : kind == TypeKind.Pair ? $"pair<{key.name}, {element.name}>" : $"{kind.ToString().ToLowerInvariant()}<{element.name}>";
            return new TinyType(name, kind) { KeyType = key, ElementType = element };
        }

        internal ConstructorSymbol AddConstructor(TinyType[] parameters)
        {
            foreach (ConstructorSymbol c in _constructors)
                if (SameTypes(c.parameters, parameters))
                    throw new ArgumentException($"Type '{name}' already has a constructor ({string.Join(", ", (object[])parameters)})");
            var ctor = new ConstructorSymbol(this, parameters);
            _constructors.Add(ctor);
            return ctor;
        }

        readonly Dictionary<string, PropertySymbol> _properties = new();
        readonly Dictionary<string, List<FunctionSymbol>> _methods = new();
        // Members of the type itself (Element.Fire, Element.All()): they may share a name with an instance member.
        readonly Dictionary<string, PropertySymbol> _staticProperties = new();
        readonly Dictionary<string, List<FunctionSymbol>> _staticMethods = new();

        public IEnumerable<PropertySymbol> Properties => _properties.Values;
        public IEnumerable<FunctionSymbol> Methods => _methods.Values.SelectMany(m => m);
        public IEnumerable<PropertySymbol> StaticProperties => _staticProperties.Values;
        public IEnumerable<FunctionSymbol> StaticMethods => _staticMethods.Values.SelectMany(m => m);

        public PropertySymbol FindProperty(string name) => _properties.TryGetValue(name, out PropertySymbol p) ? p : null;

        public IReadOnlyList<FunctionSymbol> FindMethods(string name) =>
            _methods.TryGetValue(name, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        /// <summary>A property of the type itself, such as an enum value: Element.Fire.</summary>
        public PropertySymbol FindStaticProperty(string name) => _staticProperties.TryGetValue(name, out PropertySymbol p) ? p : null;

        /// <summary>A method of the type itself: Element.All().</summary>
        public IReadOnlyList<FunctionSymbol> FindStaticMethods(string name) =>
            _staticMethods.TryGetValue(name, out List<FunctionSymbol> list) ? list : (IReadOnlyList<FunctionSymbol>)Array.Empty<FunctionSymbol>();

        /// <summary>
        /// A static member's getter or method gets the type as its first parameter, and null as its object at runtime.
        /// A static property and a static method may share a name (Element.All and Element.All()): the ( ) tells them apart.
        /// </summary>
        internal PropertySymbol AddProperty(string name, TinyType type, bool settable, bool intrinsic = false, bool isStatic = false)
        {
            Dictionary<string, PropertySymbol> properties = isStatic ? _staticProperties : _properties;
            if (properties.ContainsKey(name) || (!isStatic && _methods.ContainsKey(name)))
                throw new ArgumentException($"Type '{this.name}' already has a member '{name}'");
            var p = new PropertySymbol(name, type,
                new FunctionSymbol(name, type, new[] { this }, FunctionKind.Normal, false, intrinsic),
                settable ? new FunctionSymbol(name, kind == TypeKind.Value ? this : @void, new[] { this, type }, FunctionKind.Normal, false, false) : null);
            properties.Add(name, p);
            return p;
        }

        /// <summary>A method is a function whose first parameter is the object.</summary>
        internal FunctionSymbol AddMethod(string name, TinyType returnType, TinyType[] parameters, bool intrinsic = false, bool isStatic = false, bool variadic = false)
        {
            Dictionary<string, List<FunctionSymbol>> methods = isStatic ? _staticMethods : _methods;
            if (!isStatic && _properties.ContainsKey(name)) throw new ArgumentException($"Type '{this.name}' already has a property '{name}'");
            if (!methods.TryGetValue(name, out List<FunctionSymbol> list))
                methods.Add(name, list = new List<FunctionSymbol>());
            var all = new TinyType[parameters.Length + 1];
            all[0] = this;
            parameters.CopyTo(all, 1);
            foreach (FunctionSymbol f in list)
                if (SameTypes(f.parameters, all))
                    throw new ArgumentException($"Method {this.name}.{f} is already registered");
            var fn = new FunctionSymbol(name, returnType, all, FunctionKind.Normal, variadic, intrinsic);
            list.Add(fn);
            return fn;
        }

        readonly Dictionary<TinyType, (FunctionSymbol function, bool isImplicit)> _casts = new();

        /// <summary>The registered cast from this type to 'to' (only an implicit one when implicitOnly), or null.</summary>
        public FunctionSymbol FindCast(TinyType to, bool implicitOnly) =>
            _casts.TryGetValue(to, out (FunctionSymbol function, bool isImplicit) c) && (c.isImplicit || !implicitOnly) ? c.function : null;

        /// <summary>A state's "Value": assigning a value to a variable of this type sets it (turned = 0 means turned.Value = 0).</summary>
        public PropertySymbol valueProperty;

        /// <summary>The value of a state&lt;T&gt;, the bool, int, float, string or enum this type implicitly converts to (a registered state's value), else this type.</summary>
        public TinyType ValueType
        {
            get
            {
                if (IsState) return ElementType;
                foreach (KeyValuePair<TinyType, (FunctionSymbol function, bool isImplicit)> c in _casts)
                    if (c.Value.isImplicit && c.Key.kind is TypeKind.Bool or TypeKind.Int or TypeKind.Float or TypeKind.String or TypeKind.Enum)
                        return c.Key;
                return this;
            }
        }

        internal void AddCast(FunctionSymbol fn, bool isImplicit) => _casts.Add(fn.returnType, (fn, isImplicit));

        internal static bool SameTypes(IReadOnlyList<TinyType> a, IReadOnlyList<TinyType> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        public bool IsNumeric => kind is TypeKind.Int or TypeKind.Float;
        public bool IsError => kind == TypeKind.Error;
        /// <summary>A type a variable can have.</summary>
        public bool IsStorable => kind != TypeKind.Error && kind != TypeKind.Void && kind != TypeKind.UntypedVector && kind != TypeKind.UntypedCollection && kind != TypeKind.UntypedPair && kind != TypeKind.UntypedEnum && kind != TypeKind.Any && kind != TypeKind.Tuple;
        public bool IsCollection => kind is TypeKind.List or TypeKind.Set or TypeKind.Map;
        /// <summary>A literal waiting for its type from its target: a vector or a collection literal.</summary>
        public bool IsUntyped => kind is TypeKind.UntypedVector or TypeKind.UntypedCollection or TypeKind.UntypedPair or TypeKind.UntypedEnum;

        public override string ToString() => name;

        // Built-in types. They are shared by every language.
        public static readonly TinyType error = new("?", TypeKind.Error);
        public static readonly TinyType @void = new("void", TypeKind.Void);
        public static readonly TinyType untypedVector = new("vector literal", TypeKind.UntypedVector);
        public static readonly TinyType untypedCollection = new("collection literal", TypeKind.UntypedCollection);
        public static readonly TinyType untypedPair = new("pair literal", TypeKind.UntypedPair);
        public static readonly TinyType untypedEnum = new("enum value", TypeKind.UntypedEnum);
        public static readonly TinyType @bool = new("bool", TypeKind.Bool);
        public static readonly TinyType @int = new("int", TypeKind.Int);
        public static readonly TinyType @float = new("float", TypeKind.Float);
        public static readonly TinyType @string = new("string", TypeKind.String);
        public static readonly TinyType task = new("task", TypeKind.Task);
        /// <summary>Not a name scripts can write: only C# functions take it, as an object parameter.</summary>
        public static readonly TinyType any = new("any", TypeKind.Any);

        internal static readonly TinyType[] builtIns = { @bool, @int, @float, @string, task };
    }

    /// <summary>Builds a value of a registered value type from a vector literal: Vector2 v = (1, 2).</summary>
    public sealed class ConstructorSymbol
    {
        public readonly TinyType type;
        public readonly TinyType[] parameters;
        /// <summary>Optional host data for the interpreter (for example the registered lambda).</summary>
        public object hostData;
        /// <summary>The registered reset (obj, args…) that "reuse" calls on the object a variable holds, or null.</summary>
        public object reset;

        internal ConstructorSymbol(TinyType type, TinyType[] parameters)
        {
            this.type = type;
            this.parameters = parameters;
        }

        public override string ToString() => $"{type.name}({string.Join(", ", (object[])parameters)})";
    }

    public enum FunctionKind
    {
        /// <summary>Runs at once and returns. Usable anywhere.</summary>
        Normal,
        /// <summary>
        /// wait seconds / until / all / any / UntilChange, or a wait the language registered (Frame in Unity). Coroutine only. Gives its overall
        /// progress (0..1, 1 when over), and may be the value of '=' or of a declaration; that statement
        /// runs again on every frame of the wait.
        /// </summary>
        Wait,
        /// <summary>A C# coroutine (for example Spawn), called after 'wait'. Coroutine only; gives its progress like a wait.</summary>
        Coroutine,
    }

    public sealed class FunctionSymbol
    {
        public readonly string name;
        public readonly TinyType[] parameters;
        public readonly TinyType returnType;
        public readonly FunctionKind kind;
        /// <summary>The last parameter repeats, at least once: Stop(a, b, c).</summary>
        public readonly bool isVariadic;
        /// <summary>Built into the compiler (waits and task functions) rather than registered by a language.</summary>
        public readonly bool isIntrinsic;
        /// <summary>Optional host data for the interpreter (for example the registered lambda).</summary>
        public object hostData;
        /// <summary>The parameters' names, one per parameter (a method's owner first), when the host gave them; else null.</summary>
        public string[] parameterNames;

        /// <summary>Gives the parameters names (shown by the editor: Remap(float value, ...)), and returns the function.</summary>
        public FunctionSymbol Named(params string[] names)
        {
            parameterNames = names;
            return this;
        }

        internal FunctionSymbol(string name, TinyType returnType, TinyType[] parameters, FunctionKind kind, bool variadic, bool intrinsic)
        {
            this.name = name;
            this.returnType = returnType;
            this.parameters = parameters;
            this.kind = kind;
            isVariadic = variadic;
            isIntrinsic = intrinsic;
        }

        public bool AcceptsArgumentCount(int count) =>
            isVariadic ? count >= parameters.Length : count == parameters.Length;

        public TinyType ParameterTypeAt(int index) =>
            index < parameters.Length ? parameters[index] : parameters[parameters.Length - 1];

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append(name).Append('(');
            for (int i = 0; i < parameters.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(parameters[i].name);
            }
            if (isVariadic) sb.Append(", …");
            sb.Append(')');
            if (returnType != TinyType.@void) sb.Append(" → ").Append(returnType.name);
            return sb.ToString();
        }
    }

    public sealed class GlobalSymbol
    {
        public readonly string name;
        public readonly TinyType type;
        public object hostData;

        internal GlobalSymbol(string name, TinyType type)
        {
            this.name = name;
            this.type = type;
        }

        public override string ToString() => $"{type.name} {name}";
    }

    public sealed class PropertySymbol
    {
        public readonly string name;
        public readonly TinyType type;
        public readonly FunctionSymbol getter;
        public readonly FunctionSymbol setter;

        internal PropertySymbol(string name, TinyType type, FunctionSymbol getter, FunctionSymbol setter)
        {
            this.name = name;
            this.type = type;
            this.getter = getter;
            this.setter = setter;
        }

        public override string ToString() => $"{type.name} {name}";
    }

    public enum VariableKind
    {
        Input,
        Output,
        Local,
        Progress,
        /// <summary>A TinyEvent's built-in 'subscribers': how many C# listeners it has, read-only.</summary>
        Subscribers,
    }

    /// <summary>What a script does with a state: reads its value (or waits for its change), sets it, or both.</summary>
    [Flags]
    public enum StateAccess
    {
        None = 0,
        Get = 1,
        Set = 2,
        GetSet = Get | Set,
    }

    public sealed class VariableSymbol
    {
        public readonly string name;
        public readonly TinyType type;
        public readonly VariableKind kind;
        public readonly TextSpan declarationSpan;
        /// <summary>A "link T name" row, or an in row of a reference type: its object comes from the refs.</summary>
        public readonly bool isRef;
        /// <summary>0 for header rows and top-level code variables, deeper for block variables.</summary>
        public readonly int scopeDepth;
        public bool IsRead { get; internal set; }
        /// <summary>
        /// For a state&lt;T&gt; (or a collection of them): whether the code reads or sets it. Binding checks the object:
        /// a state the code only reads may be any IGetState&lt;T&gt;.
        /// </summary>
        public StateAccess StateUse { get; internal set; }
        /// <summary>A name for a part of a loop's pair (for (string k, int v in map)): the code can't change it.</summary>
        public bool IsReadOnly { get; internal set; }

        internal VariableSymbol(string name, TinyType type, VariableKind kind, TextSpan span, bool isRef, int scopeDepth)
        {
            this.name = name;
            this.type = type;
            this.kind = kind;
            declarationSpan = span;
            this.isRef = isRef;
            this.scopeDepth = scopeDepth;
        }

        public override string ToString() => $"{type.name} {name}";
    }
}
