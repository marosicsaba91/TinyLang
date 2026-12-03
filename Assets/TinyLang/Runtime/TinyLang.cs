using System;
using System.Collections;
using System.Collections.Generic;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    /// <summary>
    /// A TinyLang language. Used as it is (<c>TinyMethod&lt;TinyLang, int, bool&gt;</c>, or
    /// <c>TinyLang.Run&lt;TinyLang&gt;(code, vars)</c>), it has bool, int, float, string, the standard
    /// library and Log. A subclass extends it in <see cref="Define"/>: it whitelists every further
    /// type, function, operator, global and coroutine its scripts may use. Nothing is reflected.
    ///
    /// <code>
    /// public class CombatLang : TinyLang
    /// {
    ///     protected override void Define(TinyLangBuilder b)
    ///     {
    ///         base.Define(b); // the standard TinyLang (leave it out for a bare language)
    ///         b.AddInterface&lt;IStats&gt;();
    ///         b.AddFunction("Attack", (IStats s) => s.Attack);
    ///     }
    /// }
    /// </code>
    ///
    /// The engine-free core: a host layer (UniLang for Unity) adds its value types and conversions by
    /// overriding <see cref="ToRuntime"/>, <see cref="ToHost"/>, <see cref="Log"/> and
    /// <see cref="AdaptCoroutine"/>. There is one shared instance per language type
    /// (<see cref="Get{TLang}"/>), built on first use.
    /// </summary>
    public class TinyLang
    {
        LanguageSchema _schema;
        readonly Dictionary<Type, TinyType> _types = new Dictionary<Type, TinyType>();
        readonly object _lock = new object();
        Exception _defineError;

        /// <summary>
        /// Registers what scripts may use. The base version is the standard TinyLang: Min, Max, Clamp,
        /// Abs, Round and Select, and Log(text) / Log(text, value), which write through <see cref="Log"/>.
        /// </summary>
        protected virtual void Define(TinyLangBuilder b)
        {
            b.UseStandardLibrary();
            b.AddFunction("Log", (string text) => Log(text));
            b.AddFunction("Log", (string text, float value) => Log(text + " " + ValueText.Float(value)));
        }

        /// <summary>Where the scripts' Log goes. The base writes to the console.</summary>
        protected virtual void Log(string text) => Console.WriteLine(text);

        /// <summary>The language's name as shown in the Inspector header.</summary>
        public virtual string DisplayName => GetType().Name;

        /// <summary>
        /// The compiled-in definition. Building it runs <see cref="Define"/> once; a mistake in Define
        /// (for example registering a function before its parameter type) throws here, every time.
        /// </summary>
        public LanguageSchema Schema
        {
            get
            {
                lock (_lock)
                {
                    if (_schema != null) return _schema;
                    if (_defineError != null) throw new InvalidOperationException($"{GetType().Name}.Define failed: {_defineError.Message}", _defineError);
                    LanguageSchema schema = new LanguageSchema();
                    _types[typeof(bool)] = TinyType.Bool;
                    _types[typeof(int)] = TinyType.Int;
                    _types[typeof(float)] = TinyType.Float;
                    _types[typeof(string)] = TinyType.String;
                    try
                    {
                        Define(new TinyLangBuilder(this, schema));
                    }
                    catch (Exception e)
                    {
                        _defineError = e;
                        _types.Clear();
                        throw new InvalidOperationException($"{GetType().Name}.Define failed: {e.Message}", e);
                    }
                    _schema = schema;
                    return _schema;
                }
            }
        }

        // ---- Shared instances ---------------------------------------------------------------

        static readonly Dictionary<Type, TinyLang> Instances = new Dictionary<Type, TinyLang>();

        public static TLang Get<TLang>() where TLang : TinyLang, new() => (TLang)Get(typeof(TLang));

        public static TinyLang Get(Type langType)
        {
            lock (Instances)
            {
                if (Instances.TryGetValue(langType, out TinyLang lang)) return lang;
                if (!typeof(TinyLang).IsAssignableFrom(langType) || langType.IsAbstract)
                    throw new ArgumentException($"{langType.Name} is not a concrete TinyLang");
                lang = (TinyLang)Activator.CreateInstance(langType);
                Instances.Add(langType, lang);
                return lang;
            }
        }

        // ---- Type mapping -------------------------------------------------------------------

        internal void Map(Type clr, TinyType tiny) => _types[clr] = tiny;

        /// <summary>The TinyLang type of a C# type, or null when the language didn't register it.</summary>
        public TinyType FindType(Type clr)
        {
            LanguageSchema unused = Schema;
            return clr != null && _types.TryGetValue(clr, out TinyType t) ? t : null;
        }

        internal TinyType TypeOfForDefine(Type clr)
        {
            if (_types.TryGetValue(clr, out TinyType t)) return t;
            if (clr == typeof(double)) throw new ArgumentException("double is not supported: use float");
            throw new ArgumentException($"Type {clr.Name} is not registered in {GetType().Name}: add it with AddInterface / AddClass / AddValueType before using it");
        }

        // ---- Running code directly ----------------------------------------------------------

        /// <summary>
        /// Compiles <paramref name="code"/> in this language and runs it once, with its variables passed
        /// by name as C# values (converted with <see cref="ToRuntime"/>). Every [In] row and every
        /// "T name = @Ref" line needs an entry of a fitting type; other keys are ignored. When the run
        /// finishes, each [Out] row's value is written into <paramref name="variables"/> under its name.
        /// Errors throw (see <see cref="MethodRunner.Run(LanguageSchema, string, Dictionary{string, object}, ExecutionOptions)"/>).
        ///
        /// It compiles on every call: for code that runs often, use a <see cref="TinyMethod{TLang, TIn, TOut}"/>.
        /// <code>
        /// Dictionary&lt;string, object&gt; vars = new Dictionary&lt;string, object&gt; { ["count"] = 10 };
        /// TinyLang.Run&lt;TinyLang&gt;("[In] int count = 0\n[Out] int sum = 0\nsum = count * 2", vars);
        /// int sum = (int)vars["sum"];
        /// </code>
        /// </summary>
        public static void Run<TLang>(string code, Dictionary<string, object> variables) where TLang : TinyLang, new() =>
            Get<TLang>().Run(code, variables);

        /// <summary>The same as <see cref="Run{TLang}"/>, on this language instance.</summary>
        public void Run(string code, Dictionary<string, object> variables)
        {
            if (variables == null) throw new ArgumentNullException(nameof(variables));
            Dictionary<string, object> given = new Dictionary<string, object>(variables.Count);
            foreach (KeyValuePair<string, object> pair in variables) given[pair.Key] = ToRuntime(pair.Value);
            Dictionary<string, object> runtime = new Dictionary<string, object>(given);
            MethodRunner.Run(Schema, code, runtime);
            // Write back only what the run wrote: the [Out] values.
            foreach (KeyValuePair<string, object> pair in runtime)
                if (!given.TryGetValue(pair.Key, out object before) || !ReferenceEquals(before, pair.Value))
                    variables[pair.Key] = ToHost(pair.Value, typeof(object));
        }

        // ---- Value conversion (host <-> runtime) --------------------------------------------

        /// <summary>A C# value as the interpreter stores it. The base passes it through.</summary>
        public virtual object ToRuntime(object host) => host;

        /// <summary>An interpreter value as a C# value of type <paramref name="target"/>.</summary>
        public virtual object ToHost(object runtime, Type target)
        {
            switch (runtime)
            {
                case int i when target == typeof(float): return (float)i;
                case null when target == typeof(string): return "";
                default: return runtime;
            }
        }

        /// <summary>
        /// Turns a registered blocking C# coroutine into what the interpreter waits on (null or a number
        /// of seconds per yield, or a nested IEnumerator). The base passes it through.
        /// </summary>
        protected internal virtual IEnumerator AdaptCoroutine(IEnumerator routine) => routine;
    }
}
