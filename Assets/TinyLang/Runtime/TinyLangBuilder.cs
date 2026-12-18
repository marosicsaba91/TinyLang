using System;
using System.Collections;
using System.Collections.Generic;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// Registers what a <see cref="TinyLang"/>'s scripts may touch, with typed lambdas: no runtime
    /// reflection or code generation, so it is IL2CPP safe. Register a type before any function that
    /// uses it. bool, int, float and string are always available; every other type (vectors too) is
    /// registered, and ready-made sets come with TinyLibrary.AddMathBasics (and TinyLibrary_Unity in Unity).
    /// A function or coroutine parameter of type object takes any value; object is never a script type.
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

        /// <summary>An interface as an opaque handle: scripts only pass it to registered functions, and can be a link row.</summary>
        public TinyLangBuilder AddInterface<T>() where T : class
        {
            if (!typeof(T).IsInterface) throw new ArgumentException($"{typeof(T).Name} is not an interface: use AddClass or AddValueType");
            Register(typeof(T), TypeKind.Reference);
            return this;
        }

        /// <summary>A class as an opaque handle (in Unity, for example a component or a ScriptableObject), usable in a link row.</summary>
        public TinyLangBuilder AddClass<T>() where T : class
        {
            Register(typeof(T), TypeKind.Reference);
            return this;
        }

        /// <summary>
        /// A value type, such as Vector2 or Color. Give it a constructor to write it as a vector literal,
        /// and a Text to show it in strings: b.AddValueType&lt;Vector2&gt;().Constructor((float x, float y) => new Vector2(x, y)).
        /// </summary>
        public TypeBuilder<T> AddValueType<T>() where T : struct
        {
            TinyType t = Register(typeof(T), TypeKind.Value);
            t.valueOps = new ValueOps<T>();
            t.defaultValue = Ret(default(T));
            return new(this, t);
        }

        /// <summary>
        /// A C# enum. Scripts write Element.Fire, compare with == and !=, read e.Value (int), make one
        /// from an int with Element(2) and list all values with Element.All(). Its default is its first value.
        /// </summary>
        public TypeBuilder<T> AddEnum<T>() where T : struct, Enum => new(this, RegisterEnum(typeof(T)));

        TinyType RegisterEnum(Type clr)
        {
            if (TryGet(clr) != null) throw new ArgumentException($"{clr.Name} is already registered");
            Array values = Enum.GetValues(clr);
            string[] names = new string[values.Length];
            object[] runtime = new object[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                runtime[i] = Ret(values.GetValue(i));
                names[i] = runtime[i].ToString();
            }
            TinyType t = Schema.AddEnumType(clr.Name, names, clr);
            _lang.Map(clr, t);
            t.enumValues = runtime;
            t.defaultValue = runtime[0];
            for (int i = 0; i < names.Length; i++)
            {
                object value = runtime[i];
                t.FindStaticProperty(names[i]).getter.Implement(() => value);
            }
            t.FindStaticMethods("All")[0].Implement(() =>
            {
                IList list = (IList)Collections.Create(Schema.ListOf(t));
                foreach (object v in runtime) list.Add(v);
                return list;
            });
            // Element(n) and e.Value use the boxes made above, so neither allocates.
            var byValue = new System.Collections.Generic.Dictionary<int, object>();
            var toInt = new System.Collections.Generic.Dictionary<object, int>();
            foreach (object v in runtime)
            {
                int n = Convert.ToInt32(v);
                byValue[n] = v;
                toInt[v] = n;
            }
            t.FindProperty("Value").getter.Implement((object v) => toInt.TryGetValue(v, out int n) ? n : Convert.ToInt32(v));
            Schema.FindFunctions(clr.Name)[0].Implement((int n) =>
                byValue.TryGetValue(n, out object v) ? v : throw new ArgumentException($"{clr.Name} has no value {n}"));
            return t;
        }

        /// <summary>Any type: an interface, a class, a struct or an enum (the same type again returns its builder).</summary>
        public TypeBuilder<T> AddType<T>()
        {
            Type clr = typeof(T);
            TinyType existing = TryGet(clr);
            if (existing != null) return new(this, existing);
            TinyType t;
            if (clr.IsEnum) t = RegisterEnum(clr);
            else if (clr.IsInterface || clr.IsClass) t = Register(clr, TypeKind.Reference);
            else if (clr.IsValueType)
            {
                t = Register(clr, TypeKind.Value);
                t.defaultValue = Ret(default(T));
            }
            else throw new ArgumentException($"{clr.Name} must be an interface, a class or a struct");
            return new(this, t);
        }

        TinyType TryGet(Type clr)
        {
            try { return _lang.TypeOfForDefine(clr, Schema); }
            catch (ArgumentException) { return null; }
        }

        TinyType Register(Type clr, TypeKind kind)
        {
            if (TryGet(clr) != null) throw new ArgumentException($"{clr.Name} is already registered");
            TinyType t = kind == TypeKind.Reference ? Schema.AddReferenceType(clr.Name, clr) : Schema.AddValueType(clr.Name, clr);
            t.isChanging = typeof(IChanging).IsAssignableFrom(clr);
            _lang.Map(clr, t);
            return t;
        }

        internal TinyType T(Type clr) => _lang.TypeOfForDefine(clr, Schema);

        /// <summary>Parameter types: an object parameter takes any value (passed as it is stored).</summary>
        internal TinyType[] Ts(params Type[] clr)
        {
            var result = new TinyType[clr.Length];
            for (int i = 0; i < clr.Length; i++) result[i] = clr[i] == typeof(object) ? TinyType.any : T(clr[i]);
            return result;
        }


        /// <summary>Any value as text, as string '+' writes it: for a function's object parameter, Log(object) for example.</summary>
        public string Text(object value) => _lang.Text(value);

        internal TinyLang Lang => _lang;
        internal TA Arg<TA>(object value) => (TA)_lang.ToHost(value, typeof(TA));
        /// <summary>A lambda's result as the interpreter stores it; a C# tuple becomes its values, each converted (see LanguageSchema.TupleOf).</summary>
        internal object Ret(object value) => HostValues.Ret(_lang, value);

        // ---- Globals ------------------------------------------------------------------------

        /// <summary>A read-only global, read again on every use: b.AddGlobal("time", () => Time.time).</summary>
        public TinyLangBuilder AddGlobal<TValue>(string name, Func<TValue> getter)
        {
            Schema.AddGlobal(name, T(typeof(TValue))).Implement(new HostFn<TValue>(getter, _lang));
            return this;
        }

        // ---- Functions returning a value ----------------------------------------------------

        TinyLangBuilder Fn(Delegate source, string name, Type ret, Type[] ps, HostFunction impl, bool method = false)
        {
            Named(Register(name, T(ret), ps, method), source).Implement(impl);
            return this;
        }

        TinyLangBuilder Act(Delegate source, string name, Type[] ps, HostFunction impl, bool method = false)
        {
            Named(Register(name, TinyType.@void, ps, method), source).Implement(impl);
            return this;
        }

        /// <summary>The registered lambda's parameter names, for the editor to show: Log(any value).</summary>
        static FunctionSymbol Named(FunctionSymbol fn, Delegate source)
        {
            System.Reflection.ParameterInfo[] ps = source.Method.GetParameters();
            if (ps.Length >= fn.parameters.Length) fn.parameterNames = Array.ConvertAll(ps[..fn.parameters.Length], p => p.Name); // a wait's resume callback comes last
            return fn;
        }

        FunctionSymbol Register(string name, TinyType ret, Type[] ps, bool method) =>
            method ? Schema.AddMethod(T(ps[0]), name, ret, Ts(ps[1..])) : Schema.AddFunction(name, ret, Ts(ps));

        TinyLangBuilder Variadic(Delegate source, string name, Type ret, Type[] ps, HostFunction impl)
        {
            Named(Schema.AddVariadicFunction(name, ret == typeof(void) ? TinyType.@void : T(ret), Ts(ps)), source).Implement(impl);
            return this;
        }

        /// <summary>Any number of T, at least one: Max(1, 2, 3) with (ReadOnlySpan&lt;float&gt; v) => …. The call allocates nothing.</summary>
        public TinyLangBuilder AddFunction<T, TR>(string name, SpanFunc<T, TR> f) =>
            Variadic(f, name, typeof(TR), [typeof(T)], new HostSpanFn<bool, T, TR>((_, items) => f(items), 0, _lang));

        public TinyLangBuilder AddFunction<TA, T, TR>(string name, SpanFunc<TA, T, TR> f) =>
            Variadic(f, name, typeof(TR), [typeof(TA), typeof(T)], new HostSpanFn<TA, T, TR>(f, 1, _lang));

        public TinyLangBuilder AddFunction<T>(string name, SpanAction<T> f) =>
            Variadic(f, name, typeof(void), [typeof(T)], new HostSpanFn<bool, T, object>((_, items) =>
            {
                f(items);
                return null;
            }, 0, _lang));

        public TinyLangBuilder AddFunction<TA, T>(string name, SpanAction<TA, T> f) =>
            Variadic(f, name, typeof(void), [typeof(TA), typeof(T)], new HostSpanFn<TA, T, object>((a, items) =>
            {
                f(a, items);
                return null;
            }, 1, _lang));

        public TinyLangBuilder AddFunction<TR>(string name, Func<TR> f) =>
            Fn(f, name, typeof(TR), [], new HostFn<TR>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TR>(string name, Func<TA, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA)], new HostFn<TA, TR>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TR>(string name, Func<TA, TB, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB)], new HostFn<TA, TB, TR>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TC, TR>(string name, Func<TA, TB, TC, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB), typeof(TC)], new HostFn<TA, TB, TC, TR>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TC, TD, TR>(string name, Func<TA, TB, TC, TD, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB), typeof(TC), typeof(TD)], new HostFn<TA, TB, TC, TD, TR>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TC, TD, TE, TR>(string name, Func<TA, TB, TC, TD, TE, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB), typeof(TC), typeof(TD), typeof(TE)], new HostFn<TA, TB, TC, TD, TE, TR>(f, _lang));

        // ---- Functions returning nothing (actions) ------------------------------------------

        public TinyLangBuilder AddFunction(string name, Action f) =>
            Act(f, name, [], new HostAct(f, _lang));

        public TinyLangBuilder AddFunction<TA>(string name, Action<TA> f) =>
            Act(f, name, [typeof(TA)], new HostAct<TA>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB>(string name, Action<TA, TB> f) =>
            Act(f, name, [typeof(TA), typeof(TB)], new HostAct<TA, TB>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TC>(string name, Action<TA, TB, TC> f) =>
            Act(f, name, [typeof(TA), typeof(TB), typeof(TC)], new HostAct<TA, TB, TC>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TC, TD>(string name, Action<TA, TB, TC, TD> f) =>
            Act(f, name, [typeof(TA), typeof(TB), typeof(TC), typeof(TD)], new HostAct<TA, TB, TC, TD>(f, _lang));

        public TinyLangBuilder AddFunction<TA, TB, TC, TD, TE>(string name, Action<TA, TB, TC, TD, TE> f) =>
            Act(f, name, [typeof(TA), typeof(TB), typeof(TC), typeof(TD), typeof(TE)], new HostAct<TA, TB, TC, TD, TE>(f, _lang));

        // ---- Members: the first parameter is the object ---------------------------------------

        /// <summary>A read-only property: b.AddProperty("magnitude", (Vector2 v) => v.magnitude).</summary>
        public TinyLangBuilder AddProperty<TO, TV>(string name, Func<TO, TV> get)
        {
            Prop(name, get, false);
            return this;
        }

        /// <summary>A property of a struct; the setter returns the changed copy: b.AddProperty("x", (Vector2 v) => v.x, (Vector2 v, float x) => { v.x = x; return v; }).</summary>
        public TinyLangBuilder AddProperty<TO, TV>(string name, Func<TO, TV> get, Func<TO, TV, TO> set) where TO : struct
        {
            Prop(name, get, true).setter.Implement(new HostFn<TO, TV, TO>(set, _lang));
            return this;
        }

        /// <summary>A property of a class or interface: b.AddProperty("position", (Transform t) => t.position, (Transform t, Vector3 p) => t.position = p).</summary>
        public TinyLangBuilder AddProperty<TO, TV>(string name, Func<TO, TV> get, Action<TO, TV> set) where TO : class
        {
            Prop(name, get, true).setter.Implement(new HostAct<TO, TV>(set, _lang));
            return this;
        }

        PropertySymbol Prop<TO, TV>(string name, Func<TO, TV> get, bool settable)
        {
            PropertySymbol p = Schema.AddProperty(T(typeof(TO)), name, T(typeof(TV)), settable);
            p.getter.Implement(new HostFn<TO, TV>(get, _lang));
            return p;
        }

        public TinyLangBuilder AddMethod<TO, TR>(string name, Func<TO, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TO)], new HostFn<TO, TR>(f, _lang), true);

        public TinyLangBuilder AddMethod<TO, TA, TR>(string name, Func<TO, TA, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TO), typeof(TA)], new HostFn<TO, TA, TR>(f, _lang), true);

        public TinyLangBuilder AddMethod<TO, TA, TB, TR>(string name, Func<TO, TA, TB, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TO), typeof(TA), typeof(TB)], new HostFn<TO, TA, TB, TR>(f, _lang), true);

        public TinyLangBuilder AddMethod<TO>(string name, Action<TO> f) =>
            Act(f, name, [typeof(TO)], new HostAct<TO>(f, _lang), true);

        public TinyLangBuilder AddMethod<TO, TA>(string name, Action<TO, TA> f) =>
            Act(f, name, [typeof(TO), typeof(TA)], new HostAct<TO, TA>(f, _lang), true);

        public TinyLangBuilder AddMethod<TO, TA, TB>(string name, Action<TO, TA, TB> f) =>
            Act(f, name, [typeof(TO), typeof(TA), typeof(TB)], new HostAct<TO, TA, TB>(f, _lang), true);

        // ---- Blocking coroutines ------------------------------------------------------------

        TinyLangBuilder Co(Delegate source, string name, Type[] ps, HostFunction<IEnumerator> start)
        {
            Named(Schema.AddCoroutine(name, Ts(ps)), source).Implement(start);
            return this;
        }

        public TinyLangBuilder AddCoroutine(string name, Func<IEnumerator> f) =>
            Co(f, name, [], new HostFn<IEnumerator>(() => _lang.AdaptCoroutine(f()), _lang));

        public TinyLangBuilder AddCoroutine<TA>(string name, Func<TA, IEnumerator> f) =>
            Co(f, name, [typeof(TA)], new HostFn<TA, IEnumerator>(a => _lang.AdaptCoroutine(f(a)), _lang));

        public TinyLangBuilder AddCoroutine<TA, TB>(string name, Func<TA, TB, IEnumerator> f) =>
            Co(f, name, [typeof(TA), typeof(TB)], new HostFn<TA, TB, IEnumerator>((a, b) => _lang.AdaptCoroutine(f(a, b)), _lang));

        public TinyLangBuilder AddCoroutine<TA, TB, TC>(string name, Func<TA, TB, TC, IEnumerator> f) =>
            Co(f, name, [typeof(TA), typeof(TB), typeof(TC)],
                new HostFn<TA, TB, TC, IEnumerator>((a, b, c) => _lang.AdaptCoroutine(f(a, b, c)), _lang));

        public TinyLangBuilder AddCoroutine<TA, TB, TC, TD>(string name, Func<TA, TB, TC, TD, IEnumerator> f) =>
            Co(f, name, [typeof(TA), typeof(TB), typeof(TC), typeof(TD)],
                new HostFn<TA, TB, TC, TD, IEnumerator>((a, b, c, d) => _lang.AdaptCoroutine(f(a, b, c, d)), _lang));

        // ---- Waits --------------------------------------------------------------------------

        /// <summary>
        /// wait name(…), implemented by the wait <paramref name="start"/> makes (a <see cref="TinyWait"/>
        /// subclass: event-driven, or ticking). A wait of an intrinsic's name and parameters (seconds, the wait seconds form)
        /// replaces the intrinsic's implementation for this language.
        /// </summary>
        TinyLangBuilder Wait(string name, Delegate signature, Type[] parameters, HostFunction<TinyWait> start)
        {
            TinyType[] types = Ts(parameters);
            FunctionSymbol fn = null;
            foreach (FunctionSymbol f in Schema.FindFunctions(name))
                if (f.isIntrinsic && f.kind == FunctionKind.Wait && ((IStructuralEquatable)f.parameters).Equals(types, EqualityComparer<TinyType>.Default)) fn = f;
            if (fn == null)
            {
                fn = Schema.AddWait(name, types);
                if (signature != null) Named(fn, signature);
            }
            fn.hostData = start;
            return this;
        }

        public TinyLangBuilder AddWait(string name, Func<TinyWait> f) =>
            Wait(name, f, [], new HostFn<TinyWait>(f, _lang));

        public TinyLangBuilder AddWait<TA>(string name, Func<TA, TinyWait> f) =>
            Wait(name, f, [typeof(TA)], new HostFn<TA, TinyWait>(f, _lang));

        public TinyLangBuilder AddWait<TA, TB>(string name, Func<TA, TB, TinyWait> f) =>
            Wait(name, f, [typeof(TA), typeof(TB)], new HostFn<TA, TB, TinyWait>(f, _lang));

        /// <summary>
        /// A wait made once per wait site of a run and started again each time it is reached, so waiting allocates
        /// nothing: b.AddReusableWait&lt;FrameWait&gt;("Frame"). Its <see cref="TinyWait.Begin"/> must start it afresh.
        /// </summary>
        public TinyLangBuilder AddReusableWait<TWait>(string name) where TWait : TinyWait, new() =>
            Wait(name, null, [], new ReusedWait<TWait>());

        /// <summary>A reused wait with an argument, given to it before each start: b.AddReusableWait&lt;MySecondsWait, float&gt;("seconds", (w, s) => w.Restart(s)).</summary>
        public TinyLangBuilder AddReusableWait<TWait, TA>(string name, Action<TWait, TA> restart) where TWait : TinyWait, new() =>
            Wait(name, null, [typeof(TA)], new ReusedWait<TWait, TA>(restart, _lang));

        /// <summary>A wait the host ends by calling resume: b.AddWait("Signal", (Action resume) => door.Opened += resume). A call after the run stopped does nothing.</summary>
        public TinyLangBuilder AddWait(string name, Action<Action> f) =>
            Wait(name, f, [], new HostFn<TinyWait>(() => new ResumeWait(f), _lang));

        public TinyLangBuilder AddWait<TA>(string name, Action<TA, Action> f) =>
            Wait(name, f, [typeof(TA)], new HostFn<TA, TinyWait>(x => new ResumeWait(resume => f(x, resume)), _lang));

        public TinyLangBuilder AddWait<TA, TB>(string name, Action<TA, TB, Action> f) =>
            Wait(name, f, [typeof(TA), typeof(TB)], new HostFn<TA, TB, TinyWait>((x, y) => new ResumeWait(resume => f(x, y, resume)), _lang));

        // ---- Operators ----------------------------------------------------------------------

        /// <summary>For example b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y).</summary>
        public TinyLangBuilder AddOperator<TA, TB, TR>(BinaryOperator op, Func<TA, TB, TR> f)
        {
            Schema.AddOperator(op, T(typeof(TA)), T(typeof(TB)), T(typeof(TR))).Implement(new HostFn<TA, TB, TR>(f, _lang));
            return this;
        }

        /// <summary>Unary minus on a registered type.</summary>
        public TinyLangBuilder AddOperator<TA, TR>(UnaryOperator op, Func<TA, TR> f)
        {
            Schema.AddOperator(op, T(typeof(TA)), T(typeof(TR))).Implement(new HostFn<TA, TR>(f, _lang));
            return this;
        }

        /// <summary>
        /// A state's value: the property "Value" and an implicit cast to it, and with a setter, assigning a value to a
        /// variable of the state sets it: b.AddValue((IFloat s) => s.Value, (IFloat s, float v) => s.Value = v).
        /// </summary>
        public TinyLangBuilder AddValue<TO, TV>(Func<TO, TV> get, Action<TO, TV> set = null) where TO : class
        {
            PropertySymbol p = Prop("Value", get, set != null);
            if (set != null) p.setter.Implement(new HostAct<TO, TV>(set, _lang));
            T(typeof(TO)).valueProperty = p;
            return AddCast(get, true);
        }

        /// <summary>
        /// A conversion scripts write as (TR) x, for example b.AddCast((Vector3 v) => (Vector2)v).
        /// An implicit one also applies without the cast, wherever a TR is expected.
        /// </summary>
        public TinyLangBuilder AddCast<TA, TR>(Func<TA, TR> f, bool isImplicit = false)
        {
            Schema.AddCast(T(typeof(TA)), T(typeof(TR)), isImplicit).Implement(new HostFn<TA, TR>(f, _lang));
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

        TypeBuilder<T> Ctor(Type[] ps, HostFunction impl, HostFunction reset)
        {
            if (Type.kind is not (TypeKind.Value or TypeKind.Reference))
                throw new ArgumentException($"{Type.name} is not a struct or a class: it can't be built from a vector literal");
            ConstructorSymbol ctor = _builder.Schema.AddConstructor(Type, _builder.Ts(ps)).Implement(impl);
            ctor.reset = reset;
            return this;
        }

        /// <summary>
        /// Built from (a, b): Vector2 v = (1, 2). A class is made with "alloc"; with a reset, "o = reuse (1, 2)" calls it on
        /// the object o already holds instead of making a new one.
        /// </summary>
        public TypeBuilder<T> Constructor<TA, TB>(Func<TA, TB, T> f, Action<T, TA, TB> reset = null) =>
            Ctor([typeof(TA), typeof(TB)], new HostFn<TA, TB, T>(f, _builder.Lang), reset == null ? null : new HostAct<T, TA, TB>(reset, _builder.Lang));

        public TypeBuilder<T> Constructor<TA, TB, TC>(Func<TA, TB, TC, T> f, Action<T, TA, TB, TC> reset = null) =>
            Ctor([typeof(TA), typeof(TB), typeof(TC)], new HostFn<TA, TB, TC, T>(f, _builder.Lang), reset == null ? null : new HostAct<T, TA, TB, TC>(reset, _builder.Lang));

        public TypeBuilder<T> Constructor<TA, TB, TC, TD>(Func<TA, TB, TC, TD, T> f, Action<T, TA, TB, TC, TD> reset = null) =>
            Ctor([typeof(TA), typeof(TB), typeof(TC), typeof(TD)], new HostFn<TA, TB, TC, TD, T>(f, _builder.Lang), reset == null ? null : new HostAct<T, TA, TB, TC, TD>(reset, _builder.Lang));

        /// <summary>How a value shows in strings and the Inspector, for example v => $"({v.x}, {v.y})". Without it, ToString().</summary>
        public TypeBuilder<T> Text(Func<T, string> format)
        {
            Type.format = value => format(_builder.Arg<T>(value));
            return this;
        }
    }
}
