using System;
using System.Globalization;
using System.Text;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>One variable's value: int and bool in i, float in f, anything else in o. Unboxed.</summary>
    struct Cell
    {
        public int i;
        public float f;
        public object o;

        /// <summary>
        /// o is a struct's box that only this cell holds, so a typed write may overwrite it in place
        /// (Execution.SetStruct) instead of boxing again. Cleared whenever the box may be shared: a copy,
        /// an untyped read, a value written from elsewhere.
        /// </summary>
        public bool owned;
    }

    /// <summary>A value per variable of a script, by slot (see CompiledScript.SlotOf); has tells which slots hold one.</summary>
    sealed class Slots(int count)
    {
        public readonly Cell[] cells = new Cell[count];
        public readonly bool[] has = new bool[count];

        public int Count => cells.Length;

        public void Clear()
        {
            Array.Clear(cells, 0, cells.Length);
            Array.Clear(has, 0, has.Length);
        }

        public void Drop(int s)
        {
            cells[s] = default;
            has[s] = false;
        }

        /// <summary>A copy: both stores now hold the same box, so neither owns it.</summary>
        public void Copy(int s, Slots from)
        {
            cells[s] = from.cells[s];
            cells[s].owned = false;
            from.cells[s].owned = false;
            has[s] = true;
        }

        /// <summary>A move (the value parks in or comes back from the kept store): the ownership of a struct's box moves along.</summary>
        public void Take(int s, Slots from)
        {
            cells[s] = from.cells[s];
            from.cells[s].owned = false;
            has[s] = true;
        }

        public object Get(int s, TinyType t)
        {
            switch (t.kind)
            {
                case TypeKind.Int: return cells[s].i;
                case TypeKind.Bool: return Boxes.Of(cells[s].i != 0);
                case TypeKind.Float: return cells[s].f;
                case TypeKind.Task: return Task(s);
                default:
                    cells[s].owned = false; // the box may now be kept elsewhere
                    return cells[s].o;
            }
        }

        /// <summary>A task value: its handle, or null (finished) when its fork site has started again since it was stored.</summary>
        public TaskHandle Task(int s) =>
            cells[s].o is ForkTask t && t.generation != cells[s].i ? null : (TaskHandle)cells[s].o;

        public void SetTask(int s, object value)
        {
            cells[s].o = value;
            cells[s].i = value is ForkTask t ? t.generation : 0;
            has[s] = true;
        }

        public void Set(int s, TinyType t, object value)
        {
            switch (t.kind)
            {
                case TypeKind.Int: cells[s].i = (int)value; break;
                case TypeKind.Bool: cells[s].i = (bool)value ? 1 : 0; break;
                case TypeKind.Float: cells[s].f = value is int i ? i : (float)value; break;
                case TypeKind.Task: SetTask(s, value); break;
                default:
                    cells[s].o = value;
                    cells[s].owned = false;
                    break;
            }
            has[s] = true;
        }

        /// <summary>default(T), or the empty collection.</summary>
        public void SetDefault(int s, TinyType t)
        {
            cells[s] = default;
            if (t.kind is not (TypeKind.Int or TypeKind.Bool or TypeKind.Float)) cells[s].o = RuntimeValues.Default(t);
            has[s] = true;
        }
    }

    /// <summary>Shared boxes, so a bool or a zero never allocates when it is stored as an object.</summary>
    static class Boxes
    {
        public static readonly object True = true, False = false, ZeroInt = 0, ZeroFloat = 0f;
        public static object Of(bool b) => b ? True : False;
    }

    /// <summary>Reused StringBuilders for string '+' and value text.</summary>
    static class TextBuilder
    {
        [ThreadStatic] static StringBuilder[] _free;
        [ThreadStatic] static int _count;

        public static StringBuilder Rent()
        {
            if (_count > 0) return _free[--_count];
            return new StringBuilder(64);
        }

        public static string Release(StringBuilder sb)
        {
            string text = sb.ToString();
            sb.Clear();
            _free ??= new StringBuilder[8];
            if (_count < _free.Length && sb.Capacity <= 4096) _free[_count++] = sb;
            return text;
        }

        /// <summary>Like ValueText.Float, without an intermediate string.</summary>
        public static void AppendFloat(StringBuilder sb, float f)
        {
            if (f == 0)
            {
                sb.Append('0');
                return;
            }
            Span<char> buffer = stackalloc char[32];
            f.TryFormat(buffer, out int written, "G7", CultureInfo.InvariantCulture);
            sb.Append(buffer[..written]);
        }

        public static void AppendInt(StringBuilder sb, int i)
        {
            Span<char> buffer = stackalloc char[16];
            i.TryFormat(buffer, out int written, default, CultureInfo.InvariantCulture);
            sb.Append(buffer[..written]);
        }
    }
}
