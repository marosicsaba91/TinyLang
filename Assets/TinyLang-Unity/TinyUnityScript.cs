using System;
using System.Collections.Generic;
using System.Linq;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>A "link T name" object, or the items of a "link list&lt;T&gt; name" (set, map), matched by variable name.</summary>
    [Serializable]
    public sealed class TinyRef
    {
        public string name;
        public Object value;
        /// <summary>The declared type, kept so an orphan can be restored as a line.</summary>
        public string typeName;
        /// <summary>A List's or Set's items, a Map's values.</summary>
        public List<Object> items = new();
        /// <summary>A Map's keys as text, one per item: a string, an int, or an enum value's name.</summary>
        public List<string> keys = new();

        /// <summary>The C# value the core builds the link value from: the object, the items, or a Map's items by key text (a missing object is none).</summary>
        public object HostValue(TinyType type)
        {
            if (!type.IsCollection) return value ? value : null;
            List<object> list = items.Select(o => o ? (object)o : null).ToList();
            if (type.kind != TypeKind.Map) return list;
            Dictionary<string, object> map = new();
            for (int i = 0; i < list.Count; i++) map[i < keys.Count ? keys[i] ?? "" : ""] = list[i];
            return map;
        }
    }

    /// <summary>
    /// The serialized, Inspector-editable part shared by <see cref="TinyUnityMethod{TLang,TIn,TOut}"/> and
    /// <see cref="TinyUnityCoroutine{TLang,TIn,TOut}"/>: the code (its in / out rows are lines of it,
    /// like any other), the link objects and the breakpoints. It runs them on a core
    /// <see cref="TinyScript"/> it holds (<see cref="Script"/>): compiling, link values, breakpoints and
    /// the run state are the core's; this adds the Unity storage and logging.
    /// </summary>
    [Serializable]
    public abstract class TinyUnityScript : IRefProvider, ISerializationCallbackReceiver
    {
        [SerializeField, TextArea] internal string code = "";
        /// <summary>The objects of the code's "link T name" rows, by name.</summary>
        [SerializeField] internal List<TinyRef> refs = new();
        /// <summary>How many code lines the Inspector's code box shows.</summary>
        [SerializeField] internal int visibleLines = 8;
        /// <summary>The breakpoint lines (1-based): a run started in debug mode (RunDebug, the Inspector's ▶) pauses there.</summary>
        [SerializeField, HideInInspector] internal List<int> breakpoints = new();

        TinyScript _core;
        string _syncedCode;

        protected abstract TinyScript CreateScript();

        TinyScript Core
        {
            get
            {
                if (_core != null) return _core;
                _core = CreateScript();
                _core.RefProvider = this;
                _core.Ticker = TinyRunner.Ticker;
                return _core;
            }
        }

        /// <summary>The core script this field runs, with the field's code and breakpoints.</summary>
        public TinyScript Script
        {
            get
            {
                TinyScript core = Core;
                if (!ReferenceEquals(_syncedCode, code))
                {
                    core.Source = code;
                    _syncedCode = code;
                }
                if (core.Breakpoints != breakpoints) core.Breakpoints = breakpoints ??= new();
                return core;
            }
        }

        // The field is the handle of its one run.
        public bool IsRunning => Core.IsRunning;
        public bool IsPaused => Core.IsPaused;
        public bool IsDone => Core.IsDone;
        public float Progress => Core.Progress;

        /// <summary>Raised when the run's prog changes (the script sets prog, or a wait reports).</summary>
        public event Action<float> ProgressChanged
        {
            add => Core.ProgressChanged += value;
            remove => Core.ProgressChanged -= value;
        }

        public void Pause() => Core.Pause();
        public void Continue() => Core.Continue();
        public void Stop() => Core.Stop();

        public string Code
        {
            get => code;
            set => code = value ?? "";
        }

        /// <summary>How many code lines the Inspector shows.</summary>
        public int VisibleLines => visibleLines;

        public IReadOnlyList<TinyRef> Refs => refs;

        /// <summary>The breakpoint lines (1-based) a debug run pauses at.</summary>
        public IReadOnlyList<int> Breakpoints => breakpoints ??= new();

        /// <summary>
        /// A constructor of a value type that takes only int / float (the one with <paramref name="count"/>
        /// parameters, or the first when count is -1), or null. Such a type is written and edited as numbers.
        /// </summary>
        public static ConstructorSymbol NumericConstructor(TinyType t, int count)
        {
            if (t == null || t.kind != TypeKind.Value) return null;
            foreach (ConstructorSymbol c in t.Constructors)
                if ((count < 0 || c.parameters.Length == count) && c.parameters.All(p => p.IsNumeric)) return c;
            return null;
        }

        // ---- Older saves ---------------------------------------------------------------------

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            // Loading may replace the list: a run in progress reads the current one.
            if (_core != null) _core.Breakpoints = breakpoints ??= new();
        }

        // ---- Running ------------------------------------------------------------------------

        bool IRefProvider.TryGetRef(string name, TinyType type, out object value)
        {
            TinyRef r = refs?.Find(x => x.name == name);
            value = r?.HostValue(type);
            return r != null;
        }

        /// <summary>
        /// Hands the started run, unless it has ended, to the <see cref="TinyRunner"/>: <paramref name="owner"/>
        /// gates it (destroyed stops it, disabled holds it) and a runtime error is logged when it ends.
        /// </summary>
        public void Track(Object owner)
        {
            TinyScript core = Core;
            if (core.Status == ExecutionStatus.Failed && core.Error != null) Debug.LogError(core.RuntimeProblem(), owner);
            TinyRunner.Track(core.Execution, owner, ended =>
            {
                if (ended.Status == ExecutionStatus.Failed && ended.Error != null) Debug.LogError(core.RuntimeProblem(), owner);
            });
        }

        /// <summary>Runs <paramref name="start"/>; a compile error is logged (with <paramref name="context"/>) instead of thrown. Returns false then.</summary>
        protected static bool TryStart(Action start, Object context)
        {
            try
            {
                start();
                return true;
            }
            catch (InvalidOperationException e)
            {
                Debug.LogError(e.Message, context);
                return false;
            }
        }
    }
}
