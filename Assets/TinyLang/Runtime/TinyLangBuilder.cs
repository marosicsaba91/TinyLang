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
                t.FindStaticProperty(names[i]).getter.Implement(_ => value);
            }
            t.FindStaticMethods("All")[0].Implement(_ =>
            {
                IList list = (IList)Collections.Create(Schema.ListOf(t));
                foreach (object v in runtime) list.Add(v);
                return list;
            });
            t.FindProperty("Value").getter.Implement(a => Convert.ToInt32(a[0]));
            Schema.FindFunctions(clr.Name)[0].Implement(a =>
            {
                object v = Enum.ToObject(clr, (int)a[0]);
                if (!Enum.IsDefined(clr, v)) throw new ArgumentException($"{clr.Name} has no value {a[0]}");
                return Ret(v);
            });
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

        internal TA Arg<TA>(object[] args, int i) => (TA)_lang.ToHost(args[i], typeof(TA));
        /// <summary>A lambda's result as the interpreter stores it; a C# tuple becomes its values, each converted (see LanguageSchema.TupleOf).</summary>
        internal object Ret(object value)
        {
            if (value == null || !TupleShape.Of(value.GetType()).isTuple) return _lang.ToRuntime(value);
            object[] values = TupleShape.Of(value.GetType()).Unpack(value);
            for (int i = 0; i < values.Length; i++) values[i] = _lang.ToRuntime(values[i]);
            return values;
        }

        // ---- Globals ------------------------------------------------------------------------

        /// <summary>A read-only global, read again on every use: b.AddGlobal("time", () => Time.time).</summary>
        public TinyLangBuilder AddGlobal<TValue>(string name, Func<TValue> getter)
        {
            Schema.AddGlobal(name, T(typeof(TValue))).Implement(() => Ret(getter()));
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

        public TinyLangBuilder AddFunction<TR>(string name, Func<TR> f) =>
            Fn(f, name, typeof(TR), [], _ => Ret(f()));

        public TinyLangBuilder AddFunction<TA, TR>(string name, Func<TA, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA)], a => Ret(f(Arg<TA>(a, 0))));

        public TinyLangBuilder AddFunction<TA, TB, TR>(string name, Func<TA, TB, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB)], a => Ret(f(Arg<TA>(a, 0), Arg<TB>(a, 1))));

        public TinyLangBuilder AddFunction<TA, TB, TC, TR>(string name, Func<TA, TB, TC, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB), typeof(TC)], a => Ret(f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2))));

        public TinyLangBuilder AddFunction<TA, TB, TC, TD, TR>(string name, Func<TA, TB, TC, TD, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB), typeof(TC), typeof(TD)],
                a => Ret(f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2), Arg<TD>(a, 3))));

        public TinyLangBuilder AddFunction<TA, TB, TC, TD, TE, TR>(string name, Func<TA, TB, TC, TD, TE, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TA), typeof(TB), typeof(TC), typeof(TD), typeof(TE)],
                a => Ret(f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2), Arg<TD>(a, 3), Arg<TE>(a, 4))));

        // ---- Functions returning nothing (actions) ------------------------------------------

        public TinyLangBuilder AddFunction(string name, Action f) =>
            Act(f, name, [], _ => { f(); return null; });

        public TinyLangBuilder AddFunction<TA>(string name, Action<TA> f) =>
            Act(f, name, [typeof(TA)], a => { f(Arg<TA>(a, 0)); return null; });

        public TinyLangBuilder AddFunction<TA, TB>(string name, Action<TA, TB> f) =>
            Act(f, name, [typeof(TA), typeof(TB)], a => { f(Arg<TA>(a, 0), Arg<TB>(a, 1)); return null; });

        public TinyLangBuilder AddFunction<TA, TB, TC>(string name, Action<TA, TB, TC> f) =>
            Act(f, name, [typeof(TA), typeof(TB), typeof(TC)], a => { f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2)); return null; });

        public TinyLangBuilder AddFunction<TA, TB, TC, TD>(string name, Action<TA, TB, TC, TD> f) =>
            Act(f, name, [typeof(TA), typeof(TB), typeof(TC), typeof(TD)],
                a => { f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2), Arg<TD>(a, 3)); return null; });

        public TinyLangBuilder AddFunction<TA, TB, TC, TD, TE>(string name, Action<TA, TB, TC, TD, TE> f) =>
            Act(f, name, [typeof(TA), typeof(TB), typeof(TC), typeof(TD), typeof(TE)],
                a => { f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2), Arg<TD>(a, 3), Arg<TE>(a, 4)); return null; });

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
            Prop(name, get, true).setter.Implement(a => Ret(set(Arg<TO>(a, 0), Arg<TV>(a, 1))));
            return this;
        }

        /// <summary>A property of a class or interface: b.AddProperty("position", (Transform t) => t.position, (Transform t, Vector3 p) => t.position = p).</summary>
        public TinyLangBuilder AddProperty<TO, TV>(string name, Func<TO, TV> get, Action<TO, TV> set) where TO : class
        {
            Prop(name, get, true).setter.Implement(a => { set(Arg<TO>(a, 0), Arg<TV>(a, 1)); return null; });
            return this;
        }

        PropertySymbol Prop<TO, TV>(string name, Func<TO, TV> get, bool settable)
        {
            PropertySymbol p = Schema.AddProperty(T(typeof(TO)), name, T(typeof(TV)), settable);
            p.getter.Implement(a => Ret(get(Arg<TO>(a, 0))));
            return p;
        }

        public TinyLangBuilder AddMethod<TO, TR>(string name, Func<TO, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TO)], a => Ret(f(Arg<TO>(a, 0))), true);

        public TinyLangBuilder AddMethod<TO, TA, TR>(string name, Func<TO, TA, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TO), typeof(TA)], a => Ret(f(Arg<TO>(a, 0), Arg<TA>(a, 1))), true);

        public TinyLangBuilder AddMethod<TO, TA, TB, TR>(string name, Func<TO, TA, TB, TR> f) =>
            Fn(f, name, typeof(TR), [typeof(TO), typeof(TA), typeof(TB)], a => Ret(f(Arg<TO>(a, 0), Arg<TA>(a, 1), Arg<TB>(a, 2))), true);

        public TinyLangBuilder AddMethod<TO>(string name, Action<TO> f) =>
            Act(f, name, [typeof(TO)], a => { f(Arg<TO>(a, 0)); return null; }, true);

        public TinyLangBuilder AddMethod<TO, TA>(string name, Action<TO, TA> f) =>
            Act(f, name, [typeof(TO), typeof(TA)], a => { f(Arg<TO>(a, 0), Arg<TA>(a, 1)); return null; }, true);

        public TinyLangBuilder AddMethod<TO, TA, TB>(string name, Action<TO, TA, TB> f) =>
            Act(f, name, [typeof(TO), typeof(TA), typeof(TB)], a => { f(Arg<TO>(a, 0), Arg<TA>(a, 1), Arg<TB>(a, 2)); return null; }, true);

        // ---- Blocking coroutines ------------------------------------------------------------

        TinyLangBuilder Co(Delegate source, string name, Type[] ps, Func<object[], IEnumerator> start)
        {
            Named(Schema.AddCoroutine(name, Ts(ps)), source).Implement(a => _lang.AdaptCoroutine(start(a)));
            return this;
        }

        public TinyLangBuilder AddCoroutine(string name, Func<IEnumerator> f) =>
            Co(f, name, [], _ => f());

        public TinyLangBuilder AddCoroutine<TA>(string name, Func<TA, IEnumerator> f) =>
            Co(f, name, [typeof(TA)], a => f(Arg<TA>(a, 0)));

        public TinyLangBuilder AddCoroutine<TA, TB>(string name, Func<TA, TB, IEnumerator> f) =>
            Co(f, name, [typeof(TA), typeof(TB)], a => f(Arg<TA>(a, 0), Arg<TB>(a, 1)));

        public TinyLangBuilder AddCoroutine<TA, TB, TC>(string name, Func<TA, TB, TC, IEnumerator> f) =>
            Co(f, name, [typeof(TA), typeof(TB), typeof(TC)], a => f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2)));

        public TinyLangBuilder AddCoroutine<TA, TB, TC, TD>(string name, Func<TA, TB, TC, TD, IEnumerator> f) =>
            Co(f, name, [typeof(TA), typeof(TB), typeof(TC), typeof(TD)], a => f(Arg<TA>(a, 0), Arg<TB>(a, 1), Arg<TC>(a, 2), Arg<TD>(a, 3)));

        // ---- Waits --------------------------------------------------------------------------

        /// <summary>
        /// wait name(…), implemented by the wait <paramref name="start"/> makes (a <see cref="TinyWait"/>
        /// subclass: event-driven, or ticking). A wait of an intrinsic's name and parameters (Seconds)
        /// replaces the intrinsic's implementation for this language.
        /// </summary>
        public TinyLangBuilder AddWait(string name, Delegate signature, Type[] parameters, Func<object[], TinyWait> start)
        {
            TinyType[] types = Ts(parameters);
            FunctionSymbol fn = null;
            foreach (FunctionSymbol f in Schema.FindFunctions(name))
                if (f.isIntrinsic && f.kind == FunctionKind.Wait && ((IStructuralEquatable)f.parameters).Equals(types, EqualityComparer<TinyType>.Default)) fn = f;
            fn ??= Named(Schema.AddWait(name, types), signature);
            fn.hostData = (WaitStart)(a => start(a));
            return this;
        }

        public TinyLangBuilder AddWait(string name, Func<TinyWait> f) =>
            AddWait(name, f, [], _ => f());

        public TinyLangBuilder AddWait<TA>(string name, Func<TA, TinyWait> f) =>
            AddWait(name, f, [typeof(TA)], a => f(Arg<TA>(a, 0)));

        public TinyLangBuilder AddWait<TA, TB>(string name, Func<TA, TB, TinyWait> f) =>
            AddWait(name, f, [typeof(TA), typeof(TB)], a => f(Arg<TA>(a, 0), Arg<TB>(a, 1)));

        /// <summary>A wait the host ends by calling resume: b.AddWait("Signal", (Action resume) => door.Opened += resume). A call after the run stopped does nothing.</summary>
        public TinyLangBuilder AddWait(string name, Action<Action> f) =>
            AddWait(name, f, [], _ => new ResumeWait(f));

        public TinyLangBuilder AddWait<TA>(string name, Action<TA, Action> f) =>
            AddWait(name, f, [typeof(TA)], a =>
            {
                TA x = Arg<TA>(a, 0);
                return new ResumeWait(resume => f(x, resume));
            });

        public TinyLangBuilder AddWait<TA, TB>(string name, Action<TA, TB, Action> f) =>
            AddWait(name, f, [typeof(TA), typeof(TB)], a =>
            {
                TA x = Arg<TA>(a, 0);
                TB y = Arg<TB>(a, 1);
                return new ResumeWait(resume => f(x, y, resume));
            });

        /// <summary>The C# value of a wait's argument (for <see cref="AddWait(string, Delegate, Type[], Func{object[], TinyWait})"/>).</summary>
        public TA Argument<TA>(object[] args, int index) => Arg<TA>(args, index);

        // ---- Operators ----------------------------------------------------------------------

        /// <summary>For example b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y).</summary>
        public TinyLangBuilder AddOperator<TA, TB, TR>(BinaryOperator op, Func<TA, TB, TR> f)
        {
            Schema.AddOperator(op, T(typeof(TA)), T(typeof(TB)), T(typeof(TR))).Implement(a => Ret(f(Arg<TA>(a, 0), Arg<TB>(a, 1))));
            return this;
        }

        /// <summary>Unary minus on a registered type.</summary>
        public TinyLangBuilder AddOperator<TA, TR>(UnaryOperator op, Func<TA, TR> f)
        {
            Schema.AddOperator(op, T(typeof(TA)), T(typeof(TR))).Implement(a => Ret(f(Arg<TA>(a, 0))));
            return this;
        }

        /// <summary>
        /// A conversion scripts write as (TR) x, for example b.AddCast((Vector3 v) => (Vector2)v).
        /// An implicit one also applies without the cast, wherever a TR is expected.
        /// </summary>
        /// <summary>
        /// A state's value: the property "Value" and an implicit cast to it, and with a setter, assigning a value to a
        /// variable of the state sets it: b.AddValue((IFloatState s) => s.Value, (IFloatState s, float v) => s.Value = v).
        /// </summary>
        public TinyLangBuilder AddValue<TO, TV>(Func<TO, TV> get, Action<TO, TV> set = null) where TO : class
        {
            PropertySymbol p = Prop("Value", get, set != null);
            if (set != null) p.setter.Implement(a => { set(Arg<TO>(a, 0), Arg<TV>(a, 1)); return null; });
            T(typeof(TO)).valueProperty = p;
            return AddCast(get, true);
        }

        public TinyLangBuilder AddCast<TA, TR>(Func<TA, TR> f, bool isImplicit = false)
        {
            Schema.AddCast(T(typeof(TA)), T(typeof(TR)), isImplicit).Implement(a => Ret(f(Arg<TA>(a, 0))));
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

        TypeBuilder<T> Ctor(Type[] ps, HostFunction impl)
        {
            if (Type.kind != TypeKind.Value) throw new ArgumentException($"{Type.name} is not a struct: it can't be built from a vector literal");
            _builder.Schema.AddConstructor(Type, _builder.Ts(ps)).Implement(impl);
            return this;
        }

        public TypeBuilder<T> Constructor<TA, TB>(Func<TA, TB, T> f) =>
            Ctor([typeof(TA), typeof(TB)], a => _builder.Ret(f(_builder.Arg<TA>(a, 0), _builder.Arg<TB>(a, 1))));

        public TypeBuilder<T> Constructor<TA, TB, TC>(Func<TA, TB, TC, T> f) =>
            Ctor([typeof(TA), typeof(TB), typeof(TC)],
                a => _builder.Ret(f(_builder.Arg<TA>(a, 0), _builder.Arg<TB>(a, 1), _builder.Arg<TC>(a, 2))));

        public TypeBuilder<T> Constructor<TA, TB, TC, TD>(Func<TA, TB, TC, TD, T> f) =>
            Ctor([typeof(TA), typeof(TB), typeof(TC), typeof(TD)],
                a => _builder.Ret(f(_builder.Arg<TA>(a, 0), _builder.Arg<TB>(a, 1), _builder.Arg<TC>(a, 2), _builder.Arg<TD>(a, 3))));

        /// <summary>How a value shows in strings and the Inspector, for example v => $"({v.x}, {v.y})". Without it, ToString().</summary>
        public TypeBuilder<T> Text(Func<T, string> format)
        {
            Type.format = value => format(_builder.Arg<T>(new[] { value }, 0));
            return this;
        }
    }
}
