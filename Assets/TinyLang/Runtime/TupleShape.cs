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
    public sealed class TupleShape
    {
        /// <summary>The C# tuples nest after 7 elements; more inputs or outputs are not supported.</summary>
        public const int maxElements = 7;

        public readonly Type type;
        public readonly bool isTuple;
        public readonly Type[] elementTypes;
        /// <summary>Set when the type can't be used (for example a tuple of more than 7 elements).</summary>
        public readonly string error;

        readonly FieldInfo[] _fields;

        static readonly Dictionary<Type, TupleShape> _cache = new();

        public static TupleShape Of(Type type)
        {
            lock (_cache)
            {
                if (!_cache.TryGetValue(type, out TupleShape shape))
                {
                    shape = new(type);
                    _cache.Add(type, shape);
                }
                return shape;
            }
        }

        TupleShape(Type type)
        {
            this.type = type;
            if (type == typeof(ValueTuple))
            {
                isTuple = true;
                elementTypes = [];
                _fields = [];
                return;
            }
            if (IsValueTupleType(type))
            {
                isTuple = true;
                Type[] args = type.GetGenericArguments();
                if (args.Length > maxElements)
                {
                    error = $"More than {maxElements} values are not supported";
                    elementTypes = [];
                    _fields = [];
                    return;
                }
                elementTypes = args;
                _fields = new FieldInfo[args.Length];
                for (int i = 0; i < args.Length; i++) _fields[i] = type.GetField("Item" + (i + 1));
                return;
            }
            elementTypes = [type];
        }

        static bool IsValueTupleType(Type t)
        {
            if (!t.IsGenericType) return false;
            Type d = t.GetGenericTypeDefinition();
            return d == typeof(ValueTuple<>) || d == typeof(ValueTuple<,>) || d == typeof(ValueTuple<,,>) ||
                   d == typeof(ValueTuple<,,,>) || d == typeof(ValueTuple<,,,,>) || d == typeof(ValueTuple<,,,,,>) ||
                   d == typeof(ValueTuple<,,,,,,>) || d == typeof(ValueTuple<,,,,,,,>);
        }

        public int Count => elementTypes.Length;

        /// <summary>The values of a TIn / TOut value, by position.</summary>
        public object[] Unpack(object value)
        {
            if (!isTuple) return [value];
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
            if (!isTuple) return values.Length > 0 ? values[0] : null;
            object boxed = Activator.CreateInstance(type); // default(ValueTuple<...>), boxed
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
            if (input.isTuple)
            {
                for (int i = 0; i < input.Count && k < names.Count; i++) inputNames[i] = names[k++];
            }
            if (output.isTuple)
            {
                for (int i = 0; i < output.Count && k < names.Count; i++) outputNames[i] = names[k++];
            }
        }
    }
}
