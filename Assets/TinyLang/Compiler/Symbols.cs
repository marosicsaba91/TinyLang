using System;
using System.Collections.Generic;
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
        Bool,
        Int,
        Float,
        String,
        Vector2,
        Vector3,
        Task,
        /// <summary>A whitelisted reference type (an interface, a class, a UnityEngine.Object type...): an opaque handle, can be @Ref.</summary>
        Reference,
        /// <summary>Any other registered value type (for example a Color). Built from a vector literal if it has a constructor.</summary>
        Value,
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

        readonly List<ConstructorSymbol> _constructors = new List<ConstructorSymbol>();
        public IReadOnlyList<ConstructorSymbol> Constructors => _constructors;

        TinyType(string name, TypeKind kind)
        {
            Name = name;
            Kind = kind;
        }

        internal static TinyType Create(string name, TypeKind kind) => new TinyType(name, kind);

        internal ConstructorSymbol AddConstructor(TinyType[] parameters)
        {
            foreach (ConstructorSymbol c in _constructors)
                if (SameTypes(c.Parameters, parameters))
                    throw new ArgumentException($"Type '{Name}' already has a constructor ({string.Join(", ", (object[])parameters)})");
            var ctor = new ConstructorSymbol(this, parameters);
            _constructors.Add(ctor);
            return ctor;
        }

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
        public bool IsStorable => Kind != TypeKind.Error && Kind != TypeKind.Void && Kind != TypeKind.UntypedVector;

        public override string ToString() => Name;

        // Built-in types. They are shared by every language.
        public static readonly TinyType Error = new TinyType("?", TypeKind.Error);
        public static readonly TinyType Void = new TinyType("void", TypeKind.Void);
        public static readonly TinyType UntypedVector = new TinyType("vector literal", TypeKind.UntypedVector);
        public static readonly TinyType Bool = new TinyType("bool", TypeKind.Bool);
        public static readonly TinyType Int = new TinyType("int", TypeKind.Int);
        public static readonly TinyType Float = new TinyType("float", TypeKind.Float);
        public static readonly TinyType String = new TinyType("string", TypeKind.String);
        public static readonly TinyType Vector2 = new TinyType("Vector2", TypeKind.Vector2);
        public static readonly TinyType Vector3 = new TinyType("Vector3", TypeKind.Vector3);
        public static readonly TinyType Task = new TinyType("task", TypeKind.Task);

        static TinyType()
        {
            Vector2.AddConstructor(new[] { Float, Float });
            Vector3.AddConstructor(new[] { Float, Float, Float });
        }

        internal static readonly TinyType[] BuiltIns = { Bool, Int, Float, String, Vector2, Vector3, Task };
    }

    /// <summary>Builds a value of a type from a vector literal: Vector2 v = (1, 2).</summary>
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
        /// WaitSeconds / WaitFrame / WaitUntil / WaitAll / WaitAny. Coroutine only. Gives its overall
        /// progress (0..1, 1 when over), and may be the value of '=' or of a declaration; that statement
        /// runs again on every frame of the wait.
        /// </summary>
        Wait,
        /// <summary>A blocking C# coroutine (for example Spawn). Coroutine only; gives its progress like a wait.</summary>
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

    public enum VariableKind
    {
        Input,
        Output,
        Local,
        /// <summary>The built-in 'progress' (one float per flow: the main code and every fork).</summary>
        Progress,
    }

    public sealed class VariableSymbol
    {
        public readonly string Name;
        public readonly TinyType Type;
        public readonly VariableKind Kind;
        public readonly TextSpan DeclarationSpan;
        /// <summary>Declared as "T name = @Ref".</summary>
        public readonly bool IsRef;
        /// <summary>0 for header rows and top-level code variables, deeper for block variables.</summary>
        public readonly int ScopeDepth;
        public bool IsRead { get; internal set; }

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
