using System;
using System.Globalization;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    // Runtime value representation (boxed, speed is not a goal):
    //   int → int, float → float, bool → bool, string → string (never null),
    //   task → TaskHandle (null = a finished task), Reference → the host object (null = none),
    //   List / Set / Map → C#'s List<T> / HashSet<T> / Dictionary<K, V> (see Collections; never null),
    //   Value (Vector2, Color...) → whatever the host constructor returns, Enum → the boxed C# enum.

    /// <summary>A registered function, operator or constructor. Arguments arrive already converted to the parameter types. Returns null for void.</summary>
    public delegate object HostFunction(object[] args);

    /// <summary>Reads a global's current value.</summary>
    public delegate object HostGetter();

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
            switch (t.Kind)
            {
                case TypeKind.Bool: return false;
                case TypeKind.Int: return 0;
                case TypeKind.Float: return 0f;
                case TypeKind.String: return "";
                case TypeKind.Value:
                case TypeKind.Enum: return t.DefaultValue;
                case TypeKind.List:
                case TypeKind.Set:
                case TypeKind.Map: return Collections.Create(t); // a new empty one: never null
                default: return null; // task (finished), reference (none), void
            }
        }

        /// <summary>Whether a host value fits a TinyLang type (used to check inputs coming from C#).</summary>
        public static bool Fits(object value, TinyType t, out object converted)
        {
            converted = value;
            switch (t.Kind)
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
                    return !(t.HostType is Type ht) || ht.IsInstanceOfType(value);
                case TypeKind.Value:
                case TypeKind.Enum:
                    if (t.HostType is Type vt) return value != null && vt.IsInstanceOfType(value);
                    return true;
                case TypeKind.List:
                case TypeKind.Set:
                case TypeKind.Map:
                    if (value == null) { converted = Collections.Create(t); return true; }
                    return Collections.ClrType(t).IsInstanceOfType(value);
                default: return false;
            }
        }

        public static FunctionSymbol Implement(this FunctionSymbol function, HostFunction implementation)
        {
            function.HostData = implementation;
            return function;
        }

        public static ConstructorSymbol Implement(this ConstructorSymbol constructor, HostFunction implementation)
        {
            constructor.HostData = implementation;
            return constructor;
        }

        public static GlobalSymbol Implement(this GlobalSymbol global, HostGetter getter)
        {
            global.HostData = getter;
            return global;
        }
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
            switch (type.Kind)
            {
                case TypeKind.Int: return ((int)value).ToString(CultureInfo.InvariantCulture);
                case TypeKind.Float: return Float((float)value);
                case TypeKind.Bool: return (bool)value ? "true" : "false";
                case TypeKind.String: return (string)value ?? "";
                case TypeKind.Task: return value is TaskHandle t ? t.StatusText : "finished";
                case TypeKind.List:
                case TypeKind.Set:
                case TypeKind.Map: return Collections.Text(value, type);
                default:
                    if (value == null) return "none";
                    return type.Format != null ? type.Format(value) : value.ToString();
            }
        }
    }
}
