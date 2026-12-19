using System;
using System.Collections;
using Tiny.Compiler;

namespace Tiny.Runtime
{
    /// <summary>
    /// The shared states and events every language knows. state&lt;T&gt; is IGetState&lt;T&gt; / ISetState&lt;T&gt; / IState&lt;T&gt;
    /// in C#: a script reads it as its value, sets it by assigning a value, and waits for its change (wait until change open).
    /// The checker records what each link does with its state (<see cref="VariableSymbol.StateUse"/>), and binding checks
    /// the object against it: a state the script only reads may be get-only. IEvent: e.Raise() and wait Raised(e).
    /// </summary>
    public static class SharedState
    {
        /// <summary>The C# interface a state's object must have for what the code does with it.</summary>
        public static Type HostType(TinyType state, StateAccess use)
        {
            Type value = Collections.ClrType(state.ElementType);
            Type d = use switch
            {
                StateAccess.Set => typeof(ISetState<>),
                StateAccess.GetSet => typeof(IState<>),
                _ => typeof(IGetState<>),
            };
            return d.MakeGenericType(value);
        }

        /// <summary>
        /// The C# type a link row's object must have: for a state (or a collection of them) the interface that allows what
        /// the code does with it, otherwise the type's own host type. Null when any object fits.
        /// </summary>
        public static Type LinkType(VariableSymbol v)
        {
            TinyType t = v.type.IsCollection ? v.type.ElementType : v.type;
            return t.IsState ? HostType(t, v.StateUse) : t.hostType as Type;
        }

        /// <summary>Whether an object is a state of this type at all: readable or settable.</summary>
        public static bool IsState(object obj, TinyType state) =>
            HostType(state, StateAccess.Get).IsInstanceOfType(obj) || HostType(state, StateAccess.Set).IsInstanceOfType(obj);

        /// <summary>
        /// Why the object can't be the state of link v (it can't be read or set as the code does), or null if it can.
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
            if (obj == null) return null;
            Type need = HostType(t, v.StateUse);
            if (need.IsInstanceOfType(obj)) return null;
            string what = v.StateUse switch
            {
                StateAccess.Set => "sets",
                StateAccess.GetSet => "reads and sets",
                _ => "reads",
            };
            return $"'{v.name}' is {t.name}, and the script {what} it, so its object must be {TypeName(need)}: {obj.GetType().Name} is not";
        }

        static string TypeName(Type t) => t.IsGenericType ? $"{t.Name.Substring(0, t.Name.IndexOf('`'))}<{t.GetGenericArguments()[0].Name}>" : t.Name;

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
                state.hostType = typeof(IGetState<T>);
                Func<IGetState<T>, T> get = s => (s ?? throw new ArgumentNullException(nameof(s), $"no {state.name}")).Value;
                state.valueProperty.getter.Implement(new HostFn<IGetState<T>, T>(get, lang));
                state.valueProperty.setter.Implement(new HostAct<ISetState<T>, T>((s, v) =>
                    (s ?? throw new ArgumentNullException(nameof(s), $"no {state.name}")).Value = v, lang));
                state.FindCast(state.ElementType, true).Implement(new HostFn<IGetState<T>, T>(get, lang));
                // Log(open) and the Inspector show the value.
                state.format = o => o is IGetState<T> s ? lang.Text(HostValues.Ret(lang, s.Value)) : o.ToString();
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
