using Unity.Scripting.LifecycleManagement;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Tiny
{
    /// <summary>
    /// How a TIn / TOut type maps to rows: a ValueTuple is one row per element, the non-generic
    /// ValueTuple ("None") is no rows, anything else is one row. Cached per type.
    /// </summary>
    // Static caches and session state that may outlive a Play-mode change (runs are stopped on it).
    [NoAutoStaticsCleanup]
    public sealed class TupleShape
    {
        /// <summary>The C# tuples nest after 7 elements; more inputs or outputs are not supported.</summary>
        public const int MaxElements = 7;

        public readonly Type Type;
        public readonly bool IsTuple;
        public readonly Type[] ElementTypes;
        /// <summary>Set when the type can't be used (for example a tuple of more than 7 elements).</summary>
        public readonly string Error;

        readonly FieldInfo[] _fields;

        static readonly Dictionary<Type, TupleShape> Cache = new Dictionary<Type, TupleShape>();

        public static TupleShape Of(Type type)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue(type, out TupleShape shape))
                {
                    shape = new TupleShape(type);
                    Cache.Add(type, shape);
                }
                return shape;
            }
        }

        TupleShape(Type type)
        {
            Type = type;
            if (type == typeof(ValueTuple))
            {
                IsTuple = true;
                ElementTypes = new Type[0];
                _fields = new FieldInfo[0];
                return;
            }
            if (IsValueTupleType(type))
            {
                IsTuple = true;
                Type[] args = type.GetGenericArguments();
                if (args.Length > MaxElements)
                {
                    Error = $"More than {MaxElements} values are not supported";
                    ElementTypes = new Type[0];
                    _fields = new FieldInfo[0];
                    return;
                }
                ElementTypes = args;
                _fields = new FieldInfo[args.Length];
                for (int i = 0; i < args.Length; i++) _fields[i] = type.GetField("Item" + (i + 1));
                return;
            }
            ElementTypes = new[] { type };
        }

        static bool IsValueTupleType(Type t)
        {
            if (!t.IsGenericType) return false;
            Type d = t.GetGenericTypeDefinition();
            return d == typeof(ValueTuple<>) || d == typeof(ValueTuple<,>) || d == typeof(ValueTuple<,,>) ||
                   d == typeof(ValueTuple<,,,>) || d == typeof(ValueTuple<,,,,>) || d == typeof(ValueTuple<,,,,,>) ||
                   d == typeof(ValueTuple<,,,,,,>) || d == typeof(ValueTuple<,,,,,,,>);
        }

        public int Count => ElementTypes.Length;

        /// <summary>The values of a TIn / TOut value, by position.</summary>
        public object[] Unpack(object value)
        {
            if (!IsTuple) return new[] { value };
            var result = new object[_fields.Length];
            if (value is ITuple tuple)
            {
                for (int i = 0; i < result.Length; i++) result[i] = tuple[i];
            }
            else if (value != null)
            {
                for (int i = 0; i < result.Length; i++) result[i] = _fields[i].GetValue(value);
            }
            return result;
        }

        /// <summary>Builds a TIn / TOut value from values by position.</summary>
        public object Pack(object[] values)
        {
            if (!IsTuple) return values.Length > 0 ? values[0] : null;
            object boxed = Activator.CreateInstance(Type); // default(ValueTuple<...>), boxed
            for (int i = 0; i < _fields.Length && i < values.Length; i++)
                if (values[i] != null) _fields[i].SetValue(boxed, values[i]);
            return boxed;
        }

        /// <summary>
        /// The tuple element names of TIn and TOut from the field's [TupleElementNames], or null where
        /// unnamed. The C# compiler stores them depth-first over the field type's generic arguments;
        /// a non-tuple TIn / TOut takes no names.
        /// </summary>
        public static void ReadNames(MemberInfo field, TupleShape input, TupleShape output, out string[] inputNames, out string[] outputNames)
        {
            inputNames = new string[input.Count];
            outputNames = new string[output.Count];
            var attr = field?.GetCustomAttribute<TupleElementNamesAttribute>();
            if (attr == null || attr.TransformNames == null) return;
            IList<string> names = attr.TransformNames;
            int k = 0;
            if (input.IsTuple)
            {
                for (int i = 0; i < input.Count && k < names.Count; i++) inputNames[i] = names[k++];
            }
            if (output.IsTuple)
            {
                for (int i = 0; i < output.Count && k < names.Count; i++) outputNames[i] = names[k++];
            }
        }
    }
}
