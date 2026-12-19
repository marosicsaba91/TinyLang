using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Tiny.Compiler;
using Tiny.Runtime;

namespace Tiny
{
    public class TinyLang
    {
	    readonly Dictionary<Type, TinyType> _types = new();
        readonly Lock _lock = new();
        Exception _defineError;

        /// <summary>
        /// Registers what the scripts may touch. The base adds nothing: a language has only its operators
        /// until it adds function sets (TinyLibrary.AddMathBasics...) or its own functions.
        /// </summary>
        protected virtual void Define(TinyLangBuilder b) { }

        public virtual string DisplayName => GetType().Name;

        /// <summary>The text of a script's 'log' statement. UniLang writes it to the Unity console.</summary>
        public virtual void Log(string text) => Console.WriteLine(text);

        public LanguageSchema Schema
        {
            get
            {
                lock (_lock)
                {
                    if (field != null) return field;
                    if (_defineError != null) throw new InvalidOperationException($"{GetType().Name}.Define failed: {_defineError.Message}", _defineError);
                    LanguageSchema schema = new();
                    _types[typeof(bool)] = TinyType.@bool;
                    _types[typeof(int)] = TinyType.@int;
                    _types[typeof(float)] = TinyType.@float;
                    _types[typeof(string)] = TinyType.@string;
                    schema.implementState = t => SharedState.Implement(this, t);
                    try
                    {
                        TinyLangBuilder builder = new(this, schema);
                        SharedState.AddEvents(builder);
                        Define(builder);
                    }
                    catch (Exception e)
                    {
                        _defineError = e;
                        _types.Clear();
                        throw new InvalidOperationException($"{GetType().Name}.Define failed: {e.Message}", e);
                    }
                    schema.log = Log;
                    field = schema;
                    return field;
                }
            }
        }

        // ---- Shared instances ---------------------------------------------------------------

        static readonly Dictionary<Type, TinyLang> _instances = new();

        public static TLang Get<TLang>() where TLang : TinyLang, new() => (TLang)Get(typeof(TLang));

        public static TinyLang Get(Type langType)
        {
            lock (_instances)
            {
                if (_instances.TryGetValue(langType, out TinyLang lang)) return lang;
                if (!typeof(TinyLang).IsAssignableFrom(langType) || langType.IsAbstract)
                    throw new ArgumentException($"{langType.Name} is not a concrete TinyLang");
                lang = (TinyLang)Activator.CreateInstance(langType);
                _instances.Add(langType, lang);
                return lang;
            }
        }

        // ---- Type mapping -------------------------------------------------------------------

        internal void Map(Type clr, TinyType tiny) => _types[clr] = tiny;

        /// <summary>The TinyLang type of a C# type, or null when the language didn't register it.</summary>
        public TinyType FindType(Type clr) => clr != null ? Lookup(clr, Schema) : null;

        /// <summary>
        /// A registered type, or List&lt;T&gt; / HashSet&lt;T&gt; / Dictionary&lt;K, V&gt; of them (a List, Set or Map), or
        /// IGetState&lt;T&gt; / ISetState&lt;T&gt; / IState&lt;T&gt; of one (a state&lt;T&gt;).
        /// </summary>
        TinyType Lookup(Type clr, LanguageSchema schema)
        {
            if (_types.TryGetValue(clr, out TinyType t)) return t;
            if (!clr.IsGenericType) return null;
            TupleShape tuple = TupleShape.Of(clr);
            if (tuple.isTuple)
            {
                if (tuple.error != null || tuple.Count < 2) return null;
                var items = new TinyType[tuple.Count];
                for (int i = 0; i < items.Length; i++)
                    if ((items[i] = Lookup(tuple.elementTypes[i], schema)) == null) return null;
                return schema.TupleOf(items);
            }
            Type d = clr.GetGenericTypeDefinition();
            Type[] args = clr.GetGenericArguments();
            TinyType first = Lookup(args[0], schema);
            if (first == null) return null;
            if (d == typeof(List<>)) return schema.ListOf(first);
            if (d == typeof(HashSet<>)) return schema.SetOf(first);
            if (d == typeof(IGetState<>) || d == typeof(ISetState<>) || d == typeof(IState<>))
                return LanguageSchema.CanBeState(first) ? schema.StateOf(first) : null;
            if (d != typeof(Dictionary<,>)) return null;
            TinyType second = Lookup(args[1], schema);
            return second != null ? schema.MapOf(first, second) : null;
        }

        /// <summary>Any value as text, as string '+' writes it (a registered type's Text, collections as [1, 2]).</summary>
        public string Text(object value)
        {
            if (value == null) return "none";
            TinyType t = FindType(value.GetType());
            if (t != null) return ValueText.Of(value, t);
            return value is TaskHandle task ? task.StatusText : value.ToString();
        }

        internal TinyType TypeOfForDefine(Type clr, LanguageSchema schema)
        {
            TinyType t = Lookup(clr, schema);
            if (t != null) return t;
            if (clr == typeof(double)) throw new ArgumentException("double is not supported: use float");
            throw new ArgumentException($"Type {clr.Name} is not registered in {GetType().Name}: add it with AddInterface / AddClass / AddValueType before using it");
        }

        // ---- Running code directly ----------------------------------------------------------
        public static void Run<TLang>(string code, Dictionary<string, object> variables) where TLang : TinyLang, new() =>
            Get<TLang>().Run(code, variables);

        /// <summary>The same as <see cref="Run{TLang}"/>, on this language instance.</summary>
        public void Run(string code, Dictionary<string, object> variables)
        {
            if (variables == null) throw new ArgumentNullException(nameof(variables));
            Dictionary<string, object> given = new(variables.Count);
            foreach (KeyValuePair<string, object> pair in variables) given[pair.Key] = ToRuntime(pair.Value);
            Dictionary<string, object> runtime = new(given);
            MethodRunner.Run(Schema, code, runtime);
            // Write back only what the run wrote: the out values.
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

        protected internal virtual IEnumerator AdaptCoroutine(IEnumerator routine) => routine;
    }
}
