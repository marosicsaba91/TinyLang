using Unity.Scripting.LifecycleManagement;
using System;
using System.Collections.Generic;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny
{
    /// <summary>
    /// Base class of a TinyLang language. A subclass whitelists, in <see cref="Define"/>, every type,
    /// function, operator, global and coroutine its scripts may use. Nothing is reflected.
    ///
    /// <code>
    /// public class CombatLang : TinyLang
    /// {
    ///     protected override void Define(TinyLangBuilder b)
    ///     {
    ///         b.UseStandardLibrary();
    ///         b.AddFunction("X", (Vector2 v) => v.x);
    ///         b.AddInterface&lt;IStats&gt;();
    ///         b.AddFunction("Attack", (IStats s) => s.Attack);
    ///         b.AddGlobal("time", () => Time.time);
    ///     }
    /// }
    /// </code>
    ///
    /// There is one shared instance per language type (<see cref="Get{TLang}"/>), built on first use.
    /// </summary>
    // Static caches and session state that may outlive a Play-mode change (runs are stopped on it).
    [NoAutoStaticsCleanup]
    public abstract class TinyLang
    {
        LanguageSchema _schema;
        readonly Dictionary<Type, TinyType> _types = new Dictionary<Type, TinyType>();
        readonly object _lock = new object();
        Exception _defineError;

        protected abstract void Define(TinyLangBuilder b);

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
                    var schema = new LanguageSchema();
                    _types[typeof(bool)] = TinyType.Bool;
                    _types[typeof(int)] = TinyType.Int;
                    _types[typeof(float)] = TinyType.Float;
                    _types[typeof(string)] = TinyType.String;
                    _types[typeof(Vector2)] = TinyType.Vector2;
                    _types[typeof(Vector3)] = TinyType.Vector3;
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
            throw new ArgumentException($"Type {clr.Name} is not registered in {GetType().Name}: add it with AddInterface / AddObjectType / AddValueType before using it");
        }

        // ---- Value conversion (host <-> runtime) --------------------------------------------

        /// <summary>A C# value as the interpreter stores it (Unity vectors become TinyVector2/3).</summary>
        public static object ToRuntime(object host)
        {
            switch (host)
            {
                case Vector2 v: return new TinyVector2(v.x, v.y);
                case Vector3 v: return new TinyVector3(v.x, v.y, v.z);
                default: return host;
            }
        }

        /// <summary>An interpreter value as a C# value of type <paramref name="target"/>.</summary>
        public static object ToHost(object runtime, Type target)
        {
            switch (runtime)
            {
                case TinyVector2 v: return new Vector2(v.X, v.Y);
                case TinyVector3 v: return new Vector3(v.X, v.Y, v.Z);
                case int i when target == typeof(float): return (float)i;
                case null when target == typeof(string): return "";
                default:
                    // A destroyed UnityEngine.Object compares equal to null: pass a real null.
                    if (runtime is UnityEngine.Object o && o == null) return null;
                    return runtime;
            }
        }
    }
}
