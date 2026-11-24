using System.Collections.Generic;

namespace Tiny.Compiler
{
    /// <summary>A range in the source text. Line and Column are 1-based and point at <see cref="Start"/>.</summary>
    public readonly struct TextSpan
    {
        public readonly int Start;
        public readonly int Length;
        public readonly int Line;
        public readonly int Column;

        public TextSpan(int start, int length, int line, int column)
        {
            Start = start;
            Length = length;
            Line = line;
            Column = column;
        }

        public int End => Start + Length;

        /// <summary>A span from the start of <paramref name="a"/> to the end of <paramref name="b"/>.</summary>
        public static TextSpan Cover(TextSpan a, TextSpan b)
        {
            int end = b.End > a.End ? b.End : a.End;
            return new TextSpan(a.Start, end - a.Start, a.Line, a.Column);
        }

        public override string ToString() => $"{Line}:{Column} (+{Length})";
    }

    public enum Severity
    {
        Warning,
        Error,
    }

    /// <summary>
    /// A compile error or warning. A <see cref="TextSpan.Length"/> of 0 means there is no token to
    /// underline (for example a missing ')' at the end of a line): the editor draws a short squiggle
    /// right after the position.
    /// </summary>
    public sealed class Diagnostic
    {
        public readonly Severity Severity;
        public readonly string Message;
        public readonly TextSpan Span;

        public Diagnostic(Severity severity, string message, TextSpan span)
        {
            Severity = severity;
            Message = message;
            Span = span;
        }

        public int Line => Span.Line;
        public int Column => Span.Column;
        public bool IsError => Severity == Severity.Error;

        public override string ToString() =>
            $"{(IsError ? "error" : "warning")} {Span.Line}:{Span.Column}: {Message}";
    }

    public sealed class DiagnosticBag
    {
        readonly List<Diagnostic> _items = new List<Diagnostic>();

        public IReadOnlyList<Diagnostic> Items => _items;
        public bool HasErrors { get; private set; }

        public void Error(TextSpan span, string message)
        {
            HasErrors = true;
            _items.Add(new Diagnostic(Severity.Error, message, span));
        }

        public void Warning(TextSpan span, string message) =>
            _items.Add(new Diagnostic(Severity.Warning, message, span));

        public void AddRange(IEnumerable<Diagnostic> diagnostics)
        {
            foreach (Diagnostic d in diagnostics)
            {
                if (d.IsError) HasErrors = true;
                _items.Add(d);
            }
        }

        /// <summary>Sorted by position, errors before warnings at the same position.</summary>
        public List<Diagnostic> ToSortedList()
        {
            var list = new List<Diagnostic>(_items);
            // Stable insertion sort: the lists are short and order of equal items must be kept.
            for (int i = 1; i < list.Count; i++)
            {
                Diagnostic d = list[i];
                int j = i - 1;
                while (j >= 0 && Compare(list[j], d) > 0)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = d;
            }
            return list;
        }

        static int Compare(Diagnostic a, Diagnostic b)
        {
            if (a.Span.Start != b.Span.Start) return a.Span.Start.CompareTo(b.Span.Start);
            return b.Severity.CompareTo(a.Severity);
        }
    }
}
