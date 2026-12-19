using System;
using System.Collections.Generic;
using System.Globalization;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    // Runtime value representation (compiled code keeps int, float and bool unboxed; these are the boxed forms):
    //   int → int, float → float, bool → bool, string → string (never null),
    //   task → TaskHandle (null = a finished task), Reference → the host object (null = none),
    //   List / Set / Map → C#'s List<T> / HashSet<T> / Dictionary<K, V> (see Collections; never null),
    //   Value (Vector2, Color...) → whatever the host constructor returns, Enum → the boxed C# enum.

    /// <summary>A pair read without knowing its C# types (the Inspector, text, a map's untyped Add): its parts boxed.</summary>
    public interface ITinyPair
    {
        object Key { get; }
        object Value { get; }
    }

    /// <summary>
    /// A pair&lt;K, V&gt;: a key and a value that can't change, of their own C# types (2026-12-18, Csaba: "Pairs should be
    /// typed data types"), so a pair of numbers is never boxed. Equal when both parts are.
    /// </summary>
    public readonly struct TinyPair<TK, TV> : ITinyPair, IEquatable<TinyPair<TK, TV>>
    {
        public readonly TK key;
        public readonly TV value;

        public TinyPair(TK key, TV value)
        {
            this.key = key;
            this.value = value;
        }

        object ITinyPair.Key => key;
        object ITinyPair.Value => value;

        public bool Equals(TinyPair<TK, TV> other) =>
            EqualityComparer<TK>.Default.Equals(key, other.key) && EqualityComparer<TV>.Default.Equals(value, other.value);

        public override bool Equals(object obj) => obj is TinyPair<TK, TV> p && Equals(p);
        public override int GetHashCode() => EqualityComparer<TK>.Default.GetHashCode(key) * 31 + EqualityComparer<TV>.Default.GetHashCode(value);
    }

    /// <summary>Boxed pairs made from boxed parts, for the untyped paths (defaults, a map's snapshot).</summary>
    public static class TinyPairs
    {
        static readonly Dictionary<(Type, Type), Func<object, object, object>> _makers = new();

        public static object Box(Type keyType, Type valueType, object key, object value)
        {
            Func<object, object, object> make;
            lock (_makers)
                if (!_makers.TryGetValue((keyType, valueType), out make))
                    _makers[(keyType, valueType)] = make = (Func<object, object, object>)typeof(TinyPairs)
                        .GetMethod(nameof(Maker), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                        .MakeGenericMethod(keyType, valueType).Invoke(null, null);
            return make(key, value);
        }

        static Func<object, object, object> Maker<TK, TV>() => (k, v) => new TinyPair<TK, TV>((TK)k, (TV)v);

        /// <summary>A pair of a pair type with boxed parts.</summary>
        public static object Box(TinyType pairType, object key, object value) =>
            Box(Collections.ClrType(pairType.KeyType), Collections.ClrType(pairType.ElementType), key, value);
    }

    /// <summary>
    /// A forked task. Placeholder for the fork step: in a TinyMethod no task can be started, so every
    /// task value is null, which means "finished".
    /// </summary>
    public abstract class TaskHandle
    {
        public abstract bool IsRunning { get; }
        public abstract float Progress { get; }
        public abstract void Stop();
        public abstract string StatusText { get; }
    }

    public static class RuntimeValues
    {
        /// <summary>default(T) for a TinyLang type. There is no "unset" value anywhere.</summary>
        public static object Default(TinyType t)
        {
            switch (t.kind)
            {
                case TypeKind.Bool: return Boxes.False;
                case TypeKind.Int: return Boxes.ZeroInt;
                case TypeKind.Float: return Boxes.ZeroFloat;
                case TypeKind.String: return "";
                case TypeKind.Value:
                case TypeKind.Enum: return t.defaultValue;
                case TypeKind.List:
                case TypeKind.Set:
                case TypeKind.Map: return Collections.Create(t); // a new empty one: never null
                case TypeKind.Pair: return TinyPairs.Box(t, Default(t.KeyType), Default(t.ElementType));
                default: return null; // task (finished), reference (none), void
            }
        }

        /// <summary>Whether a host value fits a TinyLang type (used to check inputs coming from C#).</summary>
        public static bool Fits(object value, TinyType t, out object converted)
        {
            converted = value;
            switch (t.kind)
            {
                case TypeKind.Bool: return value is bool;
                case TypeKind.Int: return value is int;
                case TypeKind.Float:
                    if (value is float) return true;
                    if (value is int i) { converted = (float)i; return true; }
                    return false;
                case TypeKind.String:
                    if (value == null) { converted = ""; return true; }
                    return value is string;
                case TypeKind.Task: return value == null || value is TaskHandle;
                case TypeKind.Reference:
                    if (value == null) return true;
                    if (t.IsState) return SharedState.IsState(value, t); // get-only or set-only too: binding checks what the code does
                    return !(t.hostType is Type ht) || ht.IsInstanceOfType(value);
                case TypeKind.Value:
                case TypeKind.Enum:
                    if (t.hostType is Type vt) return value != null && vt.IsInstanceOfType(value);
                    return true;
                case TypeKind.List:
                case TypeKind.Set:
                case TypeKind.Map:
                    if (value == null) { converted = Collections.Create(t); return true; }
                    return Collections.ClrType(t).IsInstanceOfType(value);
                case TypeKind.Pair: return Collections.ClrType(t).IsInstanceOfType(value);
                case TypeKind.Tuple:
                    if (!(value is object[] items) || items.Length != t.TupleElements.Count) return false;
                    var fitted = new object[items.Length];
                    for (int k = 0; k < items.Length; k++)
                        if (!Fits(items[k], t.TupleElements[k], out fitted[k])) return false;
                    converted = fitted;
                    return true;
                default: return false;
            }
        }

        /// <summary>An int or float value as a float.</summary>
        public static float ToFloat(object v) => v is int i ? i : (float)v;
    }

    /// <summary>How values turn into text for string '+' (and, later, the Inspector's value column).</summary>
    public static class ValueText
    {
        /// <summary>At most 7 significant digits, '.' as the decimal point, no "-0".</summary>
        public static string Float(float f)
        {
            if (f == 0) return "0";
            return f.ToString("G7", CultureInfo.InvariantCulture);
        }

        public static string Of(object value, TinyType type)
        {
            switch (type.kind)
            {
                case TypeKind.Int: return ((int)value).ToString(CultureInfo.InvariantCulture);
                case TypeKind.Float: return Float((float)value);
                case TypeKind.Bool: return (bool)value ? "true" : "false";
                case TypeKind.String: return (string)value ?? "";
                case TypeKind.Task: return value is TaskHandle t ? t.StatusText : "finished";
                case TypeKind.List:
                case TypeKind.Set:
                case TypeKind.Map: return Collections.Text(value, type);
                case TypeKind.Pair:
                    var p = (ITinyPair)value;
                    return Collections.Item(p.Key, type.KeyType) + ": " + Collections.Item(p.Value, type.ElementType);
                default:
                    if (value == null) return "none";
                    return type.format != null ? type.format(value) : value.ToString();
            }
        }
    }
}
