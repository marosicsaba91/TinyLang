using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// A script's List, Set and Map are C#'s own List&lt;T&gt;, HashSet&lt;T&gt; and Dictionary&lt;K, V&gt;
    /// of the items' C# types (object for a value type with no host type), so they pass to and from C# as they are.
    /// </summary>
    public static class Collections
    {
        static readonly Dictionary<Type, SetOps> _setOps = new();

        /// <summary>The C# type of a TinyLang value.</summary>
        public static Type ClrType(TinyType t)
        {
            switch (t.kind)
            {
                case TypeKind.Bool: return typeof(bool);
                case TypeKind.Int: return typeof(int);
                case TypeKind.Float: return typeof(float);
                case TypeKind.String: return typeof(string);
                case TypeKind.Task: return typeof(TaskHandle);
                case TypeKind.List: return typeof(List<>).MakeGenericType(ClrType(t.ElementType));
                case TypeKind.Set: return typeof(HashSet<>).MakeGenericType(ClrType(t.ElementType));
                case TypeKind.Map: return typeof(Dictionary<,>).MakeGenericType(ClrType(t.KeyType), ClrType(t.ElementType));
                case TypeKind.Pair: return typeof(TinyPair<,>).MakeGenericType(ClrType(t.KeyType), ClrType(t.ElementType));
                default: return t.hostType as Type ?? typeof(object);
            }
        }

        /// <summary>A new, empty collection of a List, Set or Map type.</summary>
        public static object Create(TinyType t)
        {
            Type d = t.kind == TypeKind.List ? typeof(TinyList<>) : t.kind == TypeKind.Set ? typeof(TinySet<>) : typeof(TinyMap<,>);
            var made = (ITinyCollection)Activator.CreateInstance(d.MakeGenericType(ClrType(t).GetGenericArguments()));
            made.Type = t;
            return made;
        }

        static void Clear(object c)
        {
            if (c is IList list) list.Clear();
            else if (c is IDictionary map) map.Clear();
            else Ops(c).Clear(c);
        }

        public static int Count(object c)
        {
            switch (c)
            {
                case ICollection col: return col.Count;
                default: return Ops(c).Count(c);
            }
        }

        /// <summary>list[i] or map[key].</summary>
        public static object Get(object c, object index, TinyType type, TextSpan span)
        {
            if (c is IList list)
            {
                int i = (int)index;
                CheckIndex(list.Count, i, span);
                return list[i];
            }
            var map = (IDictionary)c;
            if (!map.Contains(index)) throw new TinyRuntimeException(span, $"The map has no key {Item(index, type.KeyType)}");
            return map[index];
        }

        /// <summary>list[i] = value (i must exist) or map[key] = value (adds or replaces).</summary>
        /// <summary>list[i] = v or map[key] = v: only an index or a key that is there (a map adds with Add or Merge).</summary>
        public static void Set(object c, object index, object value, TinyType type, TextSpan span)
        {
            if (c is IList list)
            {
                int i = (int)index;
                CheckIndex(list.Count, i, span);
                list[i] = value;
                return;
            }
            var map = (IDictionary)c;
            if (!map.Contains(index))
                throw new TinyRuntimeException(span, $"The map has no key {Item(index, type.KeyType)}: add it with Add or Merge");
            map[index] = value;
        }

        internal static void CheckIndex(int count, int i, TextSpan span)
        {
            if (i < 0 || i >= count)
                throw new TinyRuntimeException(span, $"Index {i} is out of range: the list has {count} item{(count == 1 ? "" : "s")}");
        }

        public static void AddToSet(object set, object item) => Ops(set).Add(set, item);

        /// <summary>A Map key from its text: the string, the int (0 if it isn't one), the enum value (the first if the name is gone).</summary>
        public static object KeyFromText(TinyType type, string text)
        {
            switch (type.kind)
            {
                case TypeKind.Int: return int.TryParse(text, out int i) ? i : 0;
                case TypeKind.Enum: return type.enumValues[Math.Max(0, Array.IndexOf(type.EnumNames, text))];
                default: return text ?? "";
            }
        }

        /// <summary>A Map key as text (see <see cref="KeyFromText"/>).</summary>
        public static string KeyToText(TinyType type, object key) =>
            type.kind == TypeKind.Enum ? type.EnumNames[Array.IndexOf(type.enumValues, key)] : Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>A collection method (Add, Remove, Contains...) on <paramref name="c"/>, with its arguments a and b.</summary>
        internal static object Call(FunctionSymbol fn, object c, object a, object b, TextSpan span)
        {
            switch (c)
            {
                case IList list:
                    switch (fn.name)
                    {
                        case "Add":
                        case "Reset": list.Add(a); return null;
                        case "Insert":
                            int at = (int)a;
                            if (at < 0 || at > list.Count)
                                throw new TinyRuntimeException(span, $"Index {at} is out of range: Insert takes 0 to {list.Count}");
                            list.Insert(at, b);
                            return null;
                        case "RemoveAt":
                            CheckIndex(list.Count, (int)a, span);
                            list.RemoveAt((int)a);
                            return null;
                        case "Remove": list.Remove(a); return null;
                        case "Contains": return Boxes.Of(list.Contains(a));
                        case "IndexOf": return list.IndexOf(a);
                        case "Clear": list.Clear(); return null;
                    }
                    break;
                case IDictionary map:
                    switch (fn.name)
                    {
                        case "ContainsKey": return Boxes.Of(map.Contains(a));
                        case "Add" when a is ITinyPair pair:
                            if (map.Contains(pair.Key))
                                throw new TinyRuntimeException(span, $"The map already has the key {Item(pair.Key, fn.parameters[0].KeyType)}: change it with [ ] or Merge");
                            map[pair.Key] = pair.Value;
                            return null;
                        case "Reset" or "Merge" when a is ITinyPair pair:
                            map[pair.Key] = pair.Value;
                            return null;
                        case "Remove": map.Remove(a); return null;
                        case "Clear": map.Clear(); return null;
                    }
                    break;
                default:
                    SetOps set = Ops(c);
                    switch (fn.name)
                    {
                        case "Add":
                        case "Reset": set.Add(c, a); return null;
                        case "Remove": set.Remove(c, a); return null;
                        case "Contains": return Boxes.Of(set.Contains(c, a));
                        case "Clear": set.Clear(c); return null;
                    }
                    break;
            }
            throw new TinyRuntimeException(span, $"'{fn.name}' has no implementation");
        }

        /// <summary>list.Contains(x) or set.Contains(x).</summary>
        internal static bool Contains(object c, object item) =>
            c is IList list ? list.Contains(item) : c is IDictionary map ? map.Contains(item) : Ops(c).Contains(c, item);

        /// <summary>A collection method (Add, Remove, Contains...): args[0] is the collection (for tools: it boxes).</summary>
        public static object Call(FunctionSymbol fn, object[] args, TextSpan span)
        {
            if (!fn.isVariadic) return Call(fn, args[0], args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : null, span);
            if (fn.name == "Reset") Clear(args[0]);
            for (int i = 1; i < args.Length; i++) Call(fn, args[0], args[i], null, span);
            return null;
        }

        /// <summary>A copy of the items (a map's keys and values) (for tools).</summary>
        public static object[] Snapshot(object c, bool pairs)
        {
            List<object> all = new();
            Snapshot(c, pairs, all);
            return all.ToArray();
        }

        /// <summary>A copy of the items (a map's keys or pairs) into <paramref name="into"/>, for a 'for … in' loop: changing the collection doesn't change the loop.</summary>
        internal static void Snapshot(object c, bool pairs, List<object> into)
        {
            into.Clear();
            if (c is IDictionary map)
            {
                Type[] kv = map.GetType().GetGenericArguments();
                foreach (DictionaryEntry e in map) into.Add(pairs ? TinyPairs.Box(kv[0], kv[1], e.Key, e.Value) : e.Key);
            }
            else
                foreach (object item in (IEnumerable)c) into.Add(item);
        }

        /// <summary>[1, 2, 3] or ["a": 1, "b": 2]: strings in quotes, like the literals.</summary>
        public static string Text(object c, TinyType type)
        {
            StringBuilder sb = TextBuilder.Rent();
            sb.Append('[');
            if (c is IDictionary map)
            {
                foreach (DictionaryEntry e in map)
                {
                    if (sb.Length > 1) sb.Append(", ");
                    sb.Append(Item(e.Key, type.KeyType)).Append(": ").Append(Item(e.Value, type.ElementType));
                }
            }
            else
            {
                foreach (object item in (IEnumerable)c)
                {
                    if (sb.Length > 1) sb.Append(", ");
                    sb.Append(Item(item, type.ElementType));
                }
            }
            return TextBuilder.Release(sb.Append(']'));
        }

        internal static string Item(object value, TinyType type) =>
            type.kind == TypeKind.String ? "\"" + value + "\"" : ValueText.Of(value, type);

        // HashSet<T> has no non-generic interface: one small typed helper per item type.
        static SetOps Ops(object set)
        {
            Type item = set.GetType().GetGenericArguments()[0];
            lock (_setOps)
            {
                if (!_setOps.TryGetValue(item, out SetOps ops))
                    _setOps.Add(item, ops = (SetOps)Activator.CreateInstance(typeof(SetOps<>).MakeGenericType(item)));
                return ops;
            }
        }

        abstract class SetOps
        {
            public abstract int Count(object set);
            public abstract void Add(object set, object item);
            public abstract void Remove(object set, object item);
            public abstract bool Contains(object set, object item);
            public abstract void Clear(object set);
        }

        sealed class SetOps<T> : SetOps
        {
            public override int Count(object set) => ((HashSet<T>)set).Count;
            public override void Add(object set, object item) => ((HashSet<T>)set).Add((T)item);
            public override void Remove(object set, object item) => ((HashSet<T>)set).Remove((T)item);
            public override bool Contains(object set, object item) => ((HashSet<T>)set).Contains((T)item);
            public override void Clear(object set) => ((HashSet<T>)set).Clear();
        }
    }

    // The collections scripts make: C#'s own, with a ToString that reads like the literals.
    interface ITinyCollection
    {
        TinyType Type { set; }
    }

    sealed class TinyList<T> : List<T>, ITinyCollection
    {
        TinyType _type;
        TinyType ITinyCollection.Type { set => _type = value; }
        public override string ToString() => Collections.Text(this, _type);
    }

    sealed class TinySet<T> : HashSet<T>, ITinyCollection
    {
        TinyType _type;
        TinyType ITinyCollection.Type { set => _type = value; }
        public override string ToString() => Collections.Text(this, _type);
    }

    sealed class TinyMap<TKey, TValue> : Dictionary<TKey, TValue>, ITinyCollection
    {
        TinyType _type;
        TinyType ITinyCollection.Type { set => _type = value; }
        public override string ToString() => Collections.Text(this, _type);
    }
}
