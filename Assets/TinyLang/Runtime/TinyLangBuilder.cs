using System;
using System.Collections;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// Registers what a <see cref="TinyLang"/>'s scripts may touch, with typed lambdas: no runtime
    /// reflection or code generation, so it is IL2CPP safe. Register a type before any function that
    /// uses it. bool, int, float and string are always available; vectors come with <see cref="UseVectors{TVector2, TVector3}"/>.
    /// </summary>
    public sealed class TinyLangBuilder
    {
        readonly TinyLang _lang;
        public LanguageSchema Schema { get; }

        internal TinyLangBuilder(TinyLang lang, LanguageSchema schema)
        {
            _lang = lang;
            Schema = schema;
        }

        // ---- Types --------------------------------------------------------------------------

        /// <summary>Min, Max, Clamp, Abs, Round(x, digits) and Select.</summary>
        public TinyLangBuilder UseStandardLibrary()
        {
            Schema.UseStandardLibrary();
            return this;
        }

        /// <summary>
        /// The built-in Vector2 / Vector3 types and their vector literals, stored as TinyVector2 /
        /// TinyVector3 and shown to C# as <typeparamref name="TVector2"/> / <typeparamref name="TVector3"/>
        /// (the language converts them in ToRuntime / ToHost). Their functions and operators are
        /// registered separately.
        /// </summary>
        public TinyLangBuilder UseVectors<TVector2, TVector3>()
        {
            Schema.UseVectors();
            _lang.Map(typeof(TVector2), TinyType.Vector2);
            _lang.Map(typeof(TVector3), TinyType.Vector3);
            return this;
        }

        /// <summary>An interface as an opaque handle: scripts only pass it to registered functions, and can @Ref it.</summary>
        public TinyLangBuilder AddInterface<T>() where T : class
        {
            if (!typeof(T).IsInterface) throw new ArgumentException($"{typeof(T).Name} is not an interface: use AddClass or AddValueType");
            Register(typeof(T), TypeKind.Reference);
            return this;
        }

        /// <summary>A class as an opaque handle (in Unity, for example a component or a ScriptableObject), usable with @Ref.</summary>
        public TinyLangBuilder AddClass<T>() where T : class
        {
            Register(typeof(T), TypeKind.Reference);
            return this;
        }

        /// <summary>Another value type, such as Color. Give it a constructor to write it as a vector literal.</summary>
        public TypeBuilder<T> AddValueType<T>() where T : struct
        {
            TinyType t = Register(typeof(T), TypeKind.Value);
            t.DefaultValue = default(T);
            return new(this, t);
        }

        /// <summary>
        /// Any type: a vector type mapped with UseVectors (its constructor is built in), an interface,
        /// a class or a struct.
        /// </summary>
        public TypeBuilder<T> AddType<T>()
        {
            Type clr = typeof(T);
            TinyType existing = TryGet(clr);
            if (existing != null) return new(this, existing);
            TinyType t;
            if (clr.IsInterface || clr.IsClass) t = Register(clr, TypeKind.Reference);
            else if (clr.IsValueType)
            {
                t = Register(clr, TypeKind.Value);
                t.DefaultValue = default(T);
            }
            else throw new ArgumentException($"{clr.Name} must be an interface, a class or a struct");
            return new(this, t);
        }

        TinyType TryGet(Type clr)
        {
            try { return _lang.TypeOfForDefine(clr); }
            catch (ArgumentException) { return null; }
        }

        TinyType Register(Type clr, TypeKind kind)
        {
            if (TryGet(clr) != null) throw new ArgumentException($"{clr.Name} is already registered");
            TinyType t = kind == TypeKind.Reference ? Schema.AddReferenceType(clr.Name, clr) : Schema.AddValueType(clr.Name, clr);
            _lang.Map(clr, t);
            return t;
        }

        internal TinyType T(Type clr) => _lang.TypeOfForDefine(clr);

        internal TinyType[] Ts(params Type[] clr)
        {
            var result = new TinyType[clr.Length];
            for (int i = 0; i < clr.Length; i++) result[i] = T(clr[i]);
            return result;
        }

        internal A Arg<A>(object[] args, int i) => (A)_lang.ToHost(args[i], typeof(A));
        internal object Ret(object value) => _lang.ToRuntime(value);

        // ---- Globals ------------------------------------------------------------------------

        /// <summary>A read-only global, read again on every use: b.AddGlobal("time", () => Time.time).</summary>
        public TinyLangBuilder AddGlobal<TValue>(string name, Func<TValue> getter)
        {
            Schema.AddGlobal(name, T(typeof(TValue))).Implement(() => Ret(getter()));
            return this;
        }

        // ---- Functions returning a value ----------------------------------------------------

        TinyLangBuilder Fn(string name, Type ret, Type[] ps, HostFunction impl)
        {
            Schema.AddFunction(name, T(ret), Ts(ps)).Implement(impl);
            return this;
        }

        TinyLangBuilder Act(string name, Type[] ps, HostFunction impl)
        {
            Schema.AddFunction(name, TinyType.Void, Ts(ps)).Implement(impl);
            return this;
        }

        public TinyLangBuilder AddFunction<R>(string name, Func<R> f) =>
            Fn(name, typeof(R), new Type[0], a => Ret(f()));

        public TinyLangBuilder AddFunction<A, R>(string name, Func<A, R> f) =>
            Fn(name, typeof(R), new[] { typeof(A) }, a => Ret(f(Arg<A>(a, 0))));

        public TinyLangBuilder AddFunction<A, B, R>(string name, Func<A, B, R> f) =>
            Fn(name, typeof(R), new[] { typeof(A), typeof(B) }, a => Ret(f(Arg<A>(a, 0), Arg<B>(a, 1))));

        public TinyLangBuilder AddFunction<A, B, C, R>(string name, Func<A, B, C, R> f) =>
            Fn(name, typeof(R), new[] { typeof(A), typeof(B), typeof(C) }, a => Ret(f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2))));

        public TinyLangBuilder AddFunction<A, B, C, D, R>(string name, Func<A, B, C, D, R> f) =>
            Fn(name, typeof(R), new[] { typeof(A), typeof(B), typeof(C), typeof(D) },
                a => Ret(f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2), Arg<D>(a, 3))));

        public TinyLangBuilder AddFunction<A, B, C, D, E, R>(string name, Func<A, B, C, D, E, R> f) =>
            Fn(name, typeof(R), new[] { typeof(A), typeof(B), typeof(C), typeof(D), typeof(E) },
                a => Ret(f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2), Arg<D>(a, 3), Arg<E>(a, 4))));

        // ---- Functions returning nothing (actions) ------------------------------------------

        public TinyLangBuilder AddFunction(string name, Action f) =>
            Act(name, new Type[0], a => { f(); return null; });

        public TinyLangBuilder AddFunction<A>(string name, Action<A> f) =>
            Act(name, new[] { typeof(A) }, a => { f(Arg<A>(a, 0)); return null; });

        public TinyLangBuilder AddFunction<A, B>(string name, Action<A, B> f) =>
            Act(name, new[] { typeof(A), typeof(B) }, a => { f(Arg<A>(a, 0), Arg<B>(a, 1)); return null; });

        public TinyLangBuilder AddFunction<A, B, C>(string name, Action<A, B, C> f) =>
            Act(name, new[] { typeof(A), typeof(B), typeof(C) }, a => { f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2)); return null; });

        public TinyLangBuilder AddFunction<A, B, C, D>(string name, Action<A, B, C, D> f) =>
            Act(name, new[] { typeof(A), typeof(B), typeof(C), typeof(D) },
                a => { f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2), Arg<D>(a, 3)); return null; });

        public TinyLangBuilder AddFunction<A, B, C, D, E>(string name, Action<A, B, C, D, E> f) =>
            Act(name, new[] { typeof(A), typeof(B), typeof(C), typeof(D), typeof(E) },
                a => { f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2), Arg<D>(a, 3), Arg<E>(a, 4)); return null; });

        // ---- Blocking coroutines ------------------------------------------------------------

        TinyLangBuilder Co(string name, Type[] ps, Func<object[], IEnumerator> start)
        {
            Schema.AddCoroutine(name, Ts(ps)).Implement(a => _lang.AdaptCoroutine(start(a)));
            return this;
        }

        public TinyLangBuilder AddCoroutine(string name, Func<IEnumerator> f) =>
            Co(name, new Type[0], a => f());

        public TinyLangBuilder AddCoroutine<A>(string name, Func<A, IEnumerator> f) =>
            Co(name, new[] { typeof(A) }, a => f(Arg<A>(a, 0)));

        public TinyLangBuilder AddCoroutine<A, B>(string name, Func<A, B, IEnumerator> f) =>
            Co(name, new[] { typeof(A), typeof(B) }, a => f(Arg<A>(a, 0), Arg<B>(a, 1)));

        public TinyLangBuilder AddCoroutine<A, B, C>(string name, Func<A, B, C, IEnumerator> f) =>
            Co(name, new[] { typeof(A), typeof(B), typeof(C) }, a => f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2)));

        public TinyLangBuilder AddCoroutine<A, B, C, D>(string name, Func<A, B, C, D, IEnumerator> f) =>
            Co(name, new[] { typeof(A), typeof(B), typeof(C), typeof(D) }, a => f(Arg<A>(a, 0), Arg<B>(a, 1), Arg<C>(a, 2), Arg<D>(a, 3)));

        // ---- Operators ----------------------------------------------------------------------

        /// <summary>For example b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y).</summary>
        public TinyLangBuilder AddOperator<A, B, R>(BinaryOperator op, Func<A, B, R> f)
        {
            Schema.AddOperator(op, T(typeof(A)), T(typeof(B)), T(typeof(R))).Implement(a => Ret(f(Arg<A>(a, 0), Arg<B>(a, 1))));
            return this;
        }

        /// <summary>Unary minus on a registered type.</summary>
        public TinyLangBuilder AddOperator<A, R>(UnaryOperator op, Func<A, R> f)
        {
            Schema.AddOperator(op, T(typeof(A)), T(typeof(R))).Implement(a => Ret(f(Arg<A>(a, 0))));
            return this;
        }
    }

    public sealed class TypeBuilder<T>
    {
        readonly TinyLangBuilder _builder;
        public TinyType Type { get; }

        internal TypeBuilder(TinyLangBuilder builder, TinyType type)
        {
            _builder = builder;
            Type = type;
        }

        bool IsBuiltIn => Type == TinyType.Vector2 || Type == TinyType.Vector3;

        TypeBuilder<T> Ctor(Type[] ps, HostFunction impl)
        {
            // Vector2 / Vector3 literals are built in: accept the doc's AddType<Vector2>().Constructor(...) as a no-op.
            if (IsBuiltIn) return this;
            if (Type.Kind != TypeKind.Value) throw new ArgumentException($"{Type.Name} is a reference type: it can't be built from a vector literal");
            _builder.Schema.AddConstructor(Type, _builder.Ts(ps)).Implement(impl);
            return this;
        }

        public TypeBuilder<T> Constructor<A, B>(Func<A, B, T> f) =>
            Ctor(new[] { typeof(A), typeof(B) }, a => _builder.Ret(f(_builder.Arg<A>(a, 0), _builder.Arg<B>(a, 1))));

        public TypeBuilder<T> Constructor<A, B, C>(Func<A, B, C, T> f) =>
            Ctor(new[] { typeof(A), typeof(B), typeof(C) },
                a => _builder.Ret(f(_builder.Arg<A>(a, 0), _builder.Arg<B>(a, 1), _builder.Arg<C>(a, 2))));

        public TypeBuilder<T> Constructor<A, B, C, D>(Func<A, B, C, D, T> f) =>
            Ctor(new[] { typeof(A), typeof(B), typeof(C), typeof(D) },
                a => _builder.Ret(f(_builder.Arg<A>(a, 0), _builder.Arg<B>(a, 1), _builder.Arg<C>(a, 2), _builder.Arg<D>(a, 3))));
    }
}
