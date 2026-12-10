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
        Bool,
        Int,
        Float,
        String,
        Task,
        /// <summary>A whitelisted reference type (an interface, a class, a UnityEngine.Object type...): an opaque handle, can be a [Ref] row.</summary>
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
    }

    public sealed class TinyType
    {
        public readonly string Name;
        public readonly TypeKind Kind;
        /// <summary>Optional host type (for example typeof(UnityEngine.Vector2)), set by the engine layer.</summary>
        public object HostType;
        /// <summary>
        /// The runtime default of a registered <see cref="TypeKind.Value"/> type (for example a boxed default(Color)),
        /// set by the engine layer. Built-in and reference types have fixed defaults.
        /// </summary>
        public object DefaultValue;
        /// <summary>
        /// Optional text of a runtime value of this type, for string '+' and the Inspector (for example
        /// "(1, 2)" for a Vector2), set by the engine layer. Without it a value's ToString() is used.
        /// </summary>
        public Func<object, string> Format;
        /// <summary>The value names of an Enum type, in the order of <see cref="EnumValues"/>.</summary>
        public string[] EnumNames { get; internal set; }
        /// <summary>The runtime values of an Enum type (set by the engine layer); the first is its default.</summary>
        public object[] EnumValues;
        /// <summary>The item type of a List or Set, the value type of a Map or a pair.</summary>
        public TinyType ElementType { get; private set; }
        /// <summary>The key type of a Map or a pair.</summary>
        public TinyType KeyType { get; private set; }

        readonly List<ConstructorSymbol> _constructors = new();
        public IReadOnlyList<ConstructorSymbol> Constructors => _constructors;

        TinyType(string name, TypeKind kind)
        {
            Name = name;
            Kind = kind;
        }

        internal static TinyType Create(string name, TypeKind kind) => new(name, kind);

        internal static TinyType CreateCollection(TypeKind kind, TinyType key, TinyType element)
        {
            string name = kind == TypeKind.Map ? $"map<{key.Name}, {element.Name}>" : kind == TypeKind.Pair ? $"pair<{key.Name}, {element.Name}>" : $"{kind.ToString().ToLowerInvariant()}<{element.Name}>";
            return new(name, kind) { KeyType = key, ElementType = element };
        }

        internal ConstructorSymbol AddConstructor(TinyType[] parameters)
        {
            foreach (ConstructorSymbol c in _constructors)
                if (SameTypes(c.Parameters, parameters))
                    throw new ArgumentException($"Type '{Name}' already has a constructor ({string.Join(", ", (object[])parameters)})");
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
                throw new ArgumentException($"Type '{Name}' already has a member '{name}'");
            var p = new PropertySymbol(name, type,
                new FunctionSymbol(name, type, new[] { this }, FunctionKind.Normal, false, intrinsic),
                settable ? new FunctionSymbol(name, Kind == TypeKind.Value ? this : Void, new[] { this, type }, FunctionKind.Normal, false, false) : null);
            properties.Add(name, p);
            return p;
        }

        /// <summary>A method is a function whose first parameter is the object.</summary>
        internal FunctionSymbol AddMethod(string name, TinyType returnType, TinyType[] parameters, bool intrinsic = false, bool isStatic = false)
        {
            Dictionary<string, List<FunctionSymbol>> methods = isStatic ? _staticMethods : _methods;
            if (!isStatic && _properties.ContainsKey(name)) throw new ArgumentException($"Type '{Name}' already has a property '{name}'");
            if (!methods.TryGetValue(name, out List<FunctionSymbol> list))
                methods.Add(name, list = new());
            var all = new TinyType[parameters.Length + 1];
            all[0] = this;
            parameters.CopyTo(all, 1);
            foreach (FunctionSymbol f in list)
                if (SameTypes(f.Parameters, all))
                    throw new ArgumentException($"Method {Name}.{f} is already registered");
            var fn = new FunctionSymbol(name, returnType, all, FunctionKind.Normal, false, intrinsic);
            list.Add(fn);
            return fn;
        }

        readonly Dictionary<TinyType, (FunctionSymbol function, bool isImplicit)> _casts = new();

        /// <summary>The registered cast from this type to 'to' (only an implicit one when implicitOnly), or null.</summary>
        public FunctionSymbol FindCast(TinyType to, bool implicitOnly) =>
            _casts.TryGetValue(to, out (FunctionSymbol function, bool isImplicit) c) && (c.isImplicit || !implicitOnly) ? c.function : null;

        internal void AddCast(FunctionSymbol fn, bool isImplicit) => _casts.Add(fn.ReturnType, (fn, isImplicit));

        internal static bool SameTypes(IReadOnlyList<TinyType> a, IReadOnlyList<TinyType> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        public bool IsNumeric => Kind == TypeKind.Int || Kind == TypeKind.Float;
        public bool IsError => Kind == TypeKind.Error;
        /// <summary>A type a variable can have.</summary>
        public bool IsStorable => Kind != TypeKind.Error && Kind != TypeKind.Void && Kind != TypeKind.UntypedVector && Kind != TypeKind.UntypedCollection && Kind != TypeKind.UntypedPair && Kind != TypeKind.Any;
        public bool IsCollection => Kind == TypeKind.List || Kind == TypeKind.Set || Kind == TypeKind.Map;
        /// <summary>A literal waiting for its type from its target: a vector or a collection literal.</summary>
        public bool IsUntyped => Kind == TypeKind.UntypedVector || Kind == TypeKind.UntypedCollection || Kind == TypeKind.UntypedPair;

        public override string ToString() => Name;

        // Built-in types. They are shared by every language.
        public static readonly TinyType Error = new("?", TypeKind.Error);
        public static readonly TinyType Void = new("void", TypeKind.Void);
        public static readonly TinyType UntypedVector = new("vector literal", TypeKind.UntypedVector);
        public static readonly TinyType UntypedCollection = new("collection literal", TypeKind.UntypedCollection);
        public static readonly TinyType UntypedPair = new("pair literal", TypeKind.UntypedPair);
        public static readonly TinyType Bool = new("bool", TypeKind.Bool);
        public static readonly TinyType Int = new("int", TypeKind.Int);
        public static readonly TinyType Float = new("float", TypeKind.Float);
        public static readonly TinyType String = new("string", TypeKind.String);
        public static readonly TinyType Task = new("task", TypeKind.Task);
        /// <summary>Not a name scripts can write: only C# functions take it, as an object parameter.</summary>
        public static readonly TinyType Any = new("any", TypeKind.Any);

        internal static readonly TinyType[] BuiltIns = { Bool, Int, Float, String, Task };
    }

    /// <summary>Builds a value of a registered value type from a vector literal: Vector2 v = (1, 2).</summary>
    public sealed class ConstructorSymbol
    {
        public readonly TinyType Type;
        public readonly TinyType[] Parameters;
        /// <summary>Optional host data for the interpreter (for example the registered lambda).</summary>
        public object HostData;

        internal ConstructorSymbol(TinyType type, TinyType[] parameters)
        {
            Type = type;
            Parameters = parameters;
        }

        public override string ToString() => $"{Type.Name}({string.Join(", ", (object[])Parameters)})";
    }

    public enum FunctionKind
    {
        /// <summary>Runs at once and returns. Usable anywhere.</summary>
        Normal,
        /// <summary>
        /// wait Seconds / Frame / until / all / any. Coroutine only. Gives its overall
        /// progress (0..1, 1 when over), and may be the value of '=' or of a declaration; that statement
        /// runs again on every frame of the wait.
        /// </summary>
        Wait,
        /// <summary>A C# coroutine (for example Spawn), called after 'wait'. Coroutine only; gives its progress like a wait.</summary>
        Coroutine,
    }

    public sealed class FunctionSymbol
    {
        public readonly string Name;
        public readonly TinyType[] Parameters;
        public readonly TinyType ReturnType;
        public readonly FunctionKind Kind;
        /// <summary>The last parameter repeats, at least once: Stop(a, b, c).</summary>
        public readonly bool IsVariadic;
        /// <summary>Built into the compiler (waits and task functions) rather than registered by a language.</summary>
        public readonly bool IsIntrinsic;
        /// <summary>Optional host data for the interpreter (for example the registered lambda).</summary>
        public object HostData;
        /// <summary>The parameters' names, one per parameter (a method's owner first), when the host gave them; else null.</summary>
        public string[] ParameterNames;

        internal FunctionSymbol(string name, TinyType returnType, TinyType[] parameters, FunctionKind kind, bool variadic, bool intrinsic)
        {
            Name = name;
            ReturnType = returnType;
            Parameters = parameters;
            Kind = kind;
            IsVariadic = variadic;
            IsIntrinsic = intrinsic;
        }

        public bool AcceptsArgumentCount(int count) =>
            IsVariadic ? count >= Parameters.Length : count == Parameters.Length;

        public TinyType ParameterTypeAt(int index) =>
            index < Parameters.Length ? Parameters[index] : Parameters[Parameters.Length - 1];

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append(Name).Append('(');
            for (int i = 0; i < Parameters.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Parameters[i].Name);
            }
            if (IsVariadic) sb.Append(", …");
            sb.Append(')');
            if (ReturnType != TinyType.Void) sb.Append(" → ").Append(ReturnType.Name);
            return sb.ToString();
        }
    }

    public sealed class GlobalSymbol
    {
        public readonly string Name;
        public readonly TinyType Type;
        public object HostData;

        internal GlobalSymbol(string name, TinyType type)
        {
            Name = name;
            Type = type;
        }

        public override string ToString() => $"{Type.Name} {Name}";
    }

    /// <summary>
    /// v.x: read with <see cref="Getter"/> (object) → value. <see cref="Setter"/> (object, value) is null
    /// when read-only; on a value type it returns the changed copy, which is stored back into the variable.
    /// </summary>
    public sealed class PropertySymbol
    {
        public readonly string Name;
        public readonly TinyType Type;
        public readonly FunctionSymbol Getter;
        public readonly FunctionSymbol Setter;

        internal PropertySymbol(string name, TinyType type, FunctionSymbol getter, FunctionSymbol setter)
        {
            Name = name;
            Type = type;
            Getter = getter;
            Setter = setter;
        }

        public override string ToString() => $"{Type.Name} {Name}";
    }

    public enum VariableKind
    {
        Input,
        Output,
        Local,
        /// <summary>The built-in 'prog' (one float per flow: the main code and every fork).</summary>
        Progress,
    }

    public sealed class VariableSymbol
    {
        public readonly string Name;
        public readonly TinyType Type;
        public readonly VariableKind Kind;
        public readonly TextSpan DeclarationSpan;
        /// <summary>A "[Ref] T name" row, or an [In] row of a reference type: its object comes from the refs.</summary>
        public readonly bool IsRef;
        /// <summary>0 for header rows and top-level code variables, deeper for block variables.</summary>
        public readonly int ScopeDepth;
        public bool IsRead { get; internal set; }
        /// <summary>A name for a part of a loop's pair (for (string k, int v in map)): the code can't change it.</summary>
        public bool IsReadOnly { get; internal set; }

        internal VariableSymbol(string name, TinyType type, VariableKind kind, TextSpan span, bool isRef, int scopeDepth)
        {
            Name = name;
            Type = type;
            Kind = kind;
            DeclarationSpan = span;
            IsRef = isRef;
            ScopeDepth = scopeDepth;
        }

        public override string ToString() => $"{Type.Name} {Name}";
    }
}
