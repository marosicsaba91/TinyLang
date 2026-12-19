using System;
using System.Collections;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// The shared states and events every language knows. state&lt;T&gt; is IState&lt;T&gt; in C#: a script reads it as its
    /// value, sets it by assigning a value, and waits for its change (wait until change open). Binding checks that a link's
    /// object is an IState&lt;T&gt;. IEvent: e.Raise() and wait Raised(e).
    /// </summary>
    public static class SharedState
    {
        /// <summary>IState&lt;T&gt; of the state's value type.</summary>
        public static Type HostType(TinyType state) => typeof(IState<>).MakeGenericType(Collections.ClrType(state.ElementType));

        /// <summary>
        /// The C# type a link row's object must have: IState&lt;T&gt; for a state (or a collection of them), otherwise the
        /// type's own host type. Null when any object fits.
        /// </summary>
        public static Type LinkType(VariableSymbol v)
        {
            TinyType t = v.type.IsCollection ? v.type.ElementType : v.type;
            return t.IsState ? HostType(t) : t.hostType as Type;
        }

        /// <summary>
        /// Why the object can't be the state of link v (it isn't an IState&lt;T&gt;), or null if it can.
        /// For a collection of states, each of its items is checked.
        /// </summary>
        public static string Problem(VariableSymbol v, object obj)
        {
            TinyType t = v.type.IsCollection ? v.type.ElementType : v.type;
            if (obj == null || !t.IsState) return null;
            if (v.type.IsCollection)
            {
                if (obj is not IEnumerable items) return null;
                foreach (object item in obj is IDictionary map ? map.Values : items)
                    if (Problem(v, t, item) is string problem) return problem;
                return null;
            }
            return Problem(v, t, obj);
        }

        static string Problem(VariableSymbol v, TinyType t, object obj)
        {
            Type need = HostType(t);
            if (obj == null || need.IsInstanceOfType(obj)) return null;
            return $"'{v.name}' is {t.name}, so its object must be IState<{need.GetGenericArguments()[0].Name}>: {obj.GetType().Name} is not";
        }

        /// <summary>Gives a new state&lt;T&gt; type of the language its runtime (see <see cref="LanguageSchema.implementState"/>).</summary>
        internal static void Implement(TinyLang lang, TinyType state)
        {
            Type value = Collections.ClrType(state.ElementType);
            ((StateOps)Activator.CreateInstance(typeof(StateOps<>).MakeGenericType(value))).Implement(lang, state);
        }

        /// <summary>IEvent, its Raise() and wait Raised(e).</summary>
        internal static void AddEvents(TinyLangBuilder b)
        {
            b.AddInterface<IEvent>();
            b.AddMethod("Raise", (IEvent e) => e.Raise());
            b.AddWait("Raised", (IEvent e) => new RaiseWait(e ?? throw new ArgumentNullException(nameof(e), "no event")));
        }

        abstract class StateOps
        {
            public abstract void Implement(TinyLang lang, TinyType state);
        }

        sealed class StateOps<T> : StateOps
        {
            public override void Implement(TinyLang lang, TinyType state)
            {
                state.hostType = typeof(IState<T>);
                Func<IState<T>, T> get = s => (s ?? throw new ArgumentNullException(nameof(s), $"no {state.name}")).Value;
                state.valueProperty.getter.Implement(new HostFn<IState<T>, T>(get, lang));
                state.valueProperty.setter.Implement(new HostAct<IState<T>, T>((s, v) =>
                    (s ?? throw new ArgumentNullException(nameof(s), $"no {state.name}")).Value = v, lang));
                state.FindCast(state.ElementType, true).Implement(new HostFn<IState<T>, T>(get, lang));
                // Log(open) and the Inspector show the value.
                state.format = o => o is IState<T> s ? lang.Text(HostValues.Ret(lang, s.Value)) : o.ToString();
            }
        }

        /// <summary>Over at the event's next raise.</summary>
        sealed class RaiseWait(IEvent e) : TinyWait
        {
            protected internal override void Begin() => e.Raised += Complete;
            protected override void End() => e.Raised -= Complete;
        }
    }
}
