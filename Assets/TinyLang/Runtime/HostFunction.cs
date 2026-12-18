using System;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// A registered C# function, operator, property accessor, constructor, cast, global, wait or coroutine, kept with
    /// its C# types. A script binds each call to the typed lambda once, when it is compiled: running the call neither
    /// boxes int, float and bool arguments nor allocates an argument array.
    /// </summary>
    public abstract class HostFunction
    {
        /// <summary>Converts values between C# and the interpreter; null on a bare schema (no conversion).</summary>
        internal readonly TinyLang lang;

        protected HostFunction(TinyLang lang) => this.lang = lang;

        /// <summary>Calls it with values as the interpreter stores them (for tools: it boxes).</summary>
        public virtual object Invoke(params object[] args) =>
            Call(At(args, 0), At(args, 1), At(args, 2), At(args, 3), At(args, 4));

        static object At(object[] args, int i) => i < args.Length ? args[i] : null;

        /// <summary>The call with values as the interpreter stores them; the result as the interpreter stores it.</summary>
        internal abstract object Call(object a, object b, object c, object d, object e);

        /// <summary>A Func&lt;Execution, TR&gt; of the C# result type.</summary>
        internal abstract Delegate Bind(IHostArgs args);

        /// <summary>The call with its result as the interpreter stores it.</summary>
        internal abstract Func<Execution, object> BindBoxed(IHostArgs args);

        internal T Arg<T>(object value)
        {
            if (lang != null) return (T)lang.ToHost(value, typeof(T));
            if (value is int i && typeof(T) == typeof(float)) return (T)(object)(float)i;
            return (T)value;
        }
    }

    /// <summary>The arguments of a bound call: each one as a closure of the type the C# lambda takes.</summary>
    interface IHostArgs
    {
        Func<Execution, T> Get<T>(int index, TinyLang lang);
        int Count { get; }
    }

    public abstract class HostFunction<TR> : HostFunction
    {
        protected HostFunction(TinyLang lang) : base(lang) { }

        internal abstract Func<Execution, TR> BindTyped(IHostArgs args);

        internal sealed override Delegate Bind(IHostArgs args) => BindTyped(args);

        internal sealed override Func<Execution, object> BindBoxed(IHostArgs args)
        {
            Func<Execution, TR> f = BindTyped(args);
            TinyLang l = lang;
            return x => HostValues.Ret(l, f(x));
        }

        protected object Ret(TR value) => HostValues.Ret(lang, value);
    }

    static class HostValues
    {
        /// <summary>A typed C# result as the interpreter stores it. An enum value is its one cached box (no allocation).</summary>
        public static object Ret<T>(TinyLang lang, T value) =>
            EnumBoxes<T>.isEnum ? EnumBoxes<T>.Of(value) : Ret(lang, (object)value);

        /// <summary>A C# result as the interpreter stores it; a C# tuple becomes its values, each converted (see LanguageSchema.TupleOf).</summary>
        public static object Ret(TinyLang lang, object value)
        {
            if (value == null) return null;
            TupleShape shape = TupleShape.Of(value.GetType());
            if (!shape.isTuple) return lang != null ? lang.ToRuntime(value) : value;
            object[] values = shape.Unpack(value);
            if (lang != null)
                for (int i = 0; i < values.Length; i++) values[i] = lang.ToRuntime(values[i]);
            return values;
        }
    }

    /// <summary>One box per enum value, made on first use and shared after: enum values are immutable, so sharing is safe.</summary>
    static class EnumBoxes<T>
    {
        public static readonly bool isEnum = typeof(T).IsEnum;
        static readonly System.Collections.Generic.Dictionary<T, object> _boxes = new();

        public static object Of(T value)
        {
            lock (_boxes)
            {
                if (!_boxes.TryGetValue(value, out object box)) _boxes[value] = box = value;
                return box;
            }
        }
    }

    sealed class HostFn<TR>(Func<TR> f, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) => Ret(f());
        internal override Func<Execution, TR> BindTyped(IHostArgs args) => _ => f();
    }

    sealed class HostFn<TA, TR>(Func<TA, TR> f, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) => Ret(f(Arg<TA>(a)));

        internal override Func<Execution, TR> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            return x => f(x0(x));
        }
    }

    sealed class HostFn<TA, TB, TR>(Func<TA, TB, TR> f, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) => Ret(f(Arg<TA>(a), Arg<TB>(b)));

        internal override Func<Execution, TR> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            return x => f(x0(x), x1(x));
        }
    }

    sealed class HostFn<TA, TB, TC, TR>(Func<TA, TB, TC, TR> f, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) => Ret(f(Arg<TA>(a), Arg<TB>(b), Arg<TC>(c)));

        internal override Func<Execution, TR> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            Func<Execution, TC> x2 = args.Get<TC>(2, lang);
            return x => f(x0(x), x1(x), x2(x));
        }
    }

    sealed class HostFn<TA, TB, TC, TD, TR>(Func<TA, TB, TC, TD, TR> f, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) =>
            Ret(f(Arg<TA>(a), Arg<TB>(b), Arg<TC>(c), Arg<TD>(d)));

        internal override Func<Execution, TR> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            Func<Execution, TC> x2 = args.Get<TC>(2, lang);
            Func<Execution, TD> x3 = args.Get<TD>(3, lang);
            return x => f(x0(x), x1(x), x2(x), x3(x));
        }
    }

    sealed class HostFn<TA, TB, TC, TD, TE, TR>(Func<TA, TB, TC, TD, TE, TR> f, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) =>
            Ret(f(Arg<TA>(a), Arg<TB>(b), Arg<TC>(c), Arg<TD>(d), Arg<TE>(e)));

        internal override Func<Execution, TR> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            Func<Execution, TC> x2 = args.Get<TC>(2, lang);
            Func<Execution, TD> x3 = args.Get<TD>(3, lang);
            Func<Execution, TE> x4 = args.Get<TE>(4, lang);
            return x => f(x0(x), x1(x), x2(x), x3(x), x4(x));
        }
    }

    // Functions returning nothing: their result is null.

    sealed class HostAct(Action f, TinyLang lang) : HostFunction<object>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            f();
            return null;
        }

        internal override Func<Execution, object> BindTyped(IHostArgs args) => _ =>
        {
            f();
            return null;
        };
    }

    sealed class HostAct<TA>(Action<TA> f, TinyLang lang) : HostFunction<object>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            f(Arg<TA>(a));
            return null;
        }

        internal override Func<Execution, object> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            return x =>
            {
                f(x0(x));
                return null;
            };
        }
    }

    sealed class HostAct<TA, TB>(Action<TA, TB> f, TinyLang lang) : HostFunction<object>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            f(Arg<TA>(a), Arg<TB>(b));
            return null;
        }

        internal override Func<Execution, object> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            return x =>
            {
                f(x0(x), x1(x));
                return null;
            };
        }
    }

    sealed class HostAct<TA, TB, TC>(Action<TA, TB, TC> f, TinyLang lang) : HostFunction<object>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            f(Arg<TA>(a), Arg<TB>(b), Arg<TC>(c));
            return null;
        }

        internal override Func<Execution, object> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            Func<Execution, TC> x2 = args.Get<TC>(2, lang);
            return x =>
            {
                f(x0(x), x1(x), x2(x));
                return null;
            };
        }
    }

    sealed class HostAct<TA, TB, TC, TD>(Action<TA, TB, TC, TD> f, TinyLang lang) : HostFunction<object>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            f(Arg<TA>(a), Arg<TB>(b), Arg<TC>(c), Arg<TD>(d));
            return null;
        }

        internal override Func<Execution, object> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            Func<Execution, TC> x2 = args.Get<TC>(2, lang);
            Func<Execution, TD> x3 = args.Get<TD>(3, lang);
            return x =>
            {
                f(x0(x), x1(x), x2(x), x3(x));
                return null;
            };
        }
    }

    sealed class HostAct<TA, TB, TC, TD, TE>(Action<TA, TB, TC, TD, TE> f, TinyLang lang) : HostFunction<object>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            f(Arg<TA>(a), Arg<TB>(b), Arg<TC>(c), Arg<TD>(d), Arg<TE>(e));
            return null;
        }

        internal override Func<Execution, object> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            Func<Execution, TB> x1 = args.Get<TB>(1, lang);
            Func<Execution, TC> x2 = args.Get<TC>(2, lang);
            Func<Execution, TD> x3 = args.Get<TD>(3, lang);
            Func<Execution, TE> x4 = args.Get<TE>(4, lang);
            return x =>
            {
                f(x0(x), x1(x), x2(x), x3(x), x4(x));
                return null;
            };
        }
    }

    /// <summary>A wait made once per wait site of a run and started again each time (see TinyLangBuilder.AddReusableWait).</summary>
    interface IReusedWait
    {
        /// <summary>Gives the reused wait the call's arguments, or null when it takes none.</summary>
        Action<Execution, TinyWait> BindRestart(IHostArgs args);
    }

    sealed class ReusedWait<TWait>() : HostFunction<TinyWait>(null), IReusedWait where TWait : TinyWait, new()
    {
        internal override object Call(object a, object b, object c, object d, object e) => new TWait();
        internal override Func<Execution, TinyWait> BindTyped(IHostArgs args) => _ => new TWait();
        public Action<Execution, TinyWait> BindRestart(IHostArgs args) => null;
    }

    sealed class ReusedWait<TWait, TA>(Action<TWait, TA> restart, TinyLang lang) : HostFunction<TinyWait>(lang), IReusedWait where TWait : TinyWait, new()
    {
        internal override object Call(object a, object b, object c, object d, object e)
        {
            TWait w = new();
            restart(w, Arg<TA>(a));
            return w;
        }

        internal override Func<Execution, TinyWait> BindTyped(IHostArgs args) => _ => new TWait();

        public Action<Execution, TinyWait> BindRestart(IHostArgs args)
        {
            Func<Execution, TA> x0 = args.Get<TA>(0, lang);
            return (x, w) => restart((TWait)w, x0(x));
        }
    }

    /// <summary>Typed implementations on a bare schema (no C# type conversion: the lambda takes the values as the interpreter stores them).</summary>
    public static class HostImplementations
    {
        public static FunctionSymbol Implement(this FunctionSymbol fn, HostFunction implementation)
        {
            fn.hostData = implementation;
            return fn;
        }

        public static FunctionSymbol Implement<TR>(this FunctionSymbol fn, Func<TR> f) => fn.Implement(new HostFn<TR>(f, null));
        public static FunctionSymbol Implement<TA, TR>(this FunctionSymbol fn, Func<TA, TR> f) => fn.Implement(new HostFn<TA, TR>(f, null));
        public static FunctionSymbol Implement<TA, TB, TR>(this FunctionSymbol fn, Func<TA, TB, TR> f) => fn.Implement(new HostFn<TA, TB, TR>(f, null));
        public static FunctionSymbol Implement<TA, TB, TC, TR>(this FunctionSymbol fn, Func<TA, TB, TC, TR> f) => fn.Implement(new HostFn<TA, TB, TC, TR>(f, null));
        public static FunctionSymbol Implement<TA, TB, TC, TD, TR>(this FunctionSymbol fn, Func<TA, TB, TC, TD, TR> f) => fn.Implement(new HostFn<TA, TB, TC, TD, TR>(f, null));
        public static FunctionSymbol Implement<TA, TB, TC, TD, TE, TR>(this FunctionSymbol fn, Func<TA, TB, TC, TD, TE, TR> f) => fn.Implement(new HostFn<TA, TB, TC, TD, TE, TR>(f, null));
        public static FunctionSymbol Implement(this FunctionSymbol fn, Action f) => fn.Implement(new HostAct(f, null));
        public static FunctionSymbol Implement<TA>(this FunctionSymbol fn, Action<TA> f) => fn.Implement(new HostAct<TA>(f, null));
        public static FunctionSymbol Implement<TA, TB>(this FunctionSymbol fn, Action<TA, TB> f) => fn.Implement(new HostAct<TA, TB>(f, null));
        public static FunctionSymbol Implement<TA, TB, TC>(this FunctionSymbol fn, Action<TA, TB, TC> f) => fn.Implement(new HostAct<TA, TB, TC>(f, null));
        public static FunctionSymbol Implement<TA, TB, TC, TD>(this FunctionSymbol fn, Action<TA, TB, TC, TD> f) => fn.Implement(new HostAct<TA, TB, TC, TD>(f, null));
        public static FunctionSymbol Implement<TA, TB, TC, TD, TE>(this FunctionSymbol fn, Action<TA, TB, TC, TD, TE> f) => fn.Implement(new HostAct<TA, TB, TC, TD, TE>(f, null));

        public static ConstructorSymbol Implement(this ConstructorSymbol ctor, HostFunction implementation)
        {
            ctor.hostData = implementation;
            return ctor;
        }

        public static ConstructorSymbol Implement<TA, TR>(this ConstructorSymbol ctor, Func<TA, TR> f) => ctor.Implement(new HostFn<TA, TR>(f, null));
        public static ConstructorSymbol Implement<TA, TB, TR>(this ConstructorSymbol ctor, Func<TA, TB, TR> f) => ctor.Implement(new HostFn<TA, TB, TR>(f, null));
        public static ConstructorSymbol Implement<TA, TB, TC, TR>(this ConstructorSymbol ctor, Func<TA, TB, TC, TR> f) => ctor.Implement(new HostFn<TA, TB, TC, TR>(f, null));
        public static ConstructorSymbol Implement<TA, TB, TC, TD, TR>(this ConstructorSymbol ctor, Func<TA, TB, TC, TD, TR> f) => ctor.Implement(new HostFn<TA, TB, TC, TD, TR>(f, null));

        /// <summary>A global, read again on every use.</summary>
        public static GlobalSymbol Implement<T>(this GlobalSymbol global, Func<T> getter)
        {
            global.hostData = new HostFn<T>(getter, null);
            return global;
        }

        internal static GlobalSymbol Implement(this GlobalSymbol global, HostFunction getter)
        {
            global.hostData = getter;
            return global;
        }
    }
}

namespace Tiny.Runtime
{
    /// <summary>A C# function that takes any number of T: Max(1, 2, 3). The span is over a buffer the call reuses, so the call allocates nothing.</summary>
    public delegate TR SpanFunc<T, TR>(ReadOnlySpan<T> items);

    /// <summary>A C# function with a first parameter, then any number of T: Pick(i, a, b, c).</summary>
    public delegate TR SpanFunc<TA, T, TR>(TA first, ReadOnlySpan<T> items);

    public delegate void SpanAction<T>(ReadOnlySpan<T> items);

    public delegate void SpanAction<TA, T>(TA first, ReadOnlySpan<T> items);

    /// <summary>A variadic call: its repeated arguments go into one buffer per call site, given to C# as a span.</summary>
    sealed class HostSpanFn<TA, T, TR>(SpanFunc<TA, T, TR> f, int fixedCount, TinyLang lang) : HostFunction<TR>(lang)
    {
        internal override object Call(object a, object b, object c, object d, object e) =>
            Invoke(a, b, c, d, e);

        public override object Invoke(params object[] args)
        {
            T[] items = new T[args.Length - fixedCount];
            for (int i = 0; i < items.Length; i++) items[i] = Arg<T>(args[fixedCount + i]);
            return Ret(f(fixedCount > 0 ? Arg<TA>(args[0]) : default, items));
        }

        internal override Func<Execution, TR> BindTyped(IHostArgs args)
        {
            Func<Execution, TA> first = fixedCount > 0 ? args.Get<TA>(0, lang) : null;
            Func<Execution, T>[] get = new Func<Execution, T>[args.Count - fixedCount];
            for (int i = 0; i < get.Length; i++) get[i] = args.Get<T>(fixedCount + i, lang);
            T[] buffer = new T[get.Length];
            return x =>
            {
                TA a = first != null ? first(x) : default;
                for (int i = 0; i < get.Length; i++) buffer[i] = get[i](x);
                try
                {
                    return f(a, buffer);
                }
                finally
                {
                    if (!typeof(T).IsValueType) Array.Clear(buffer, 0, buffer.Length);
                }
            };
        }
    }
}
