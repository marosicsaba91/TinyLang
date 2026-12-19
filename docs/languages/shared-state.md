# Shared state

Built into every language: `state<T>` and `IEvent`, in the core (namespace `Tiny`). Nothing to register.

A shared state is a value that several systems read and set, and that tells when it changes: a lever, a score, the
current message. C# owns the objects (in Unity: components and assets, see
[Shared state in Unity](../unity/libraries.md#shared-state-in-unity)), and scripts get them through `link` rows. They
are the way scripts talk to each other and to the program.

| In a script | In C# | |
|---|---|---|
| `state<T>` | `IGetState<T>`, `ISetState<T>`, `IState<T>` | A value of any type of the language: `state<bool>`, `state<Vector3>`, `state<Weather>` |
| `IEvent` | `IEvent` | No value: `Raise()` and the `Raised` event |

A state is used like its value: it converts to it by itself, and assigning a value sets it. Every wait on a state
resumes the script at once, inside the change: nothing is polled.

`IGetState<T>` can be read and tells when it changes (it is an `IChanging`), `ISetState<T>` can be set, and
`IState<T>` is both. The compiler records what a script does with each state link, and the link takes any object that
allows that: a script that only reads `speed` takes any `IGetState<float>`, a computed one too. The Inspector's picker
lists only such objects, and C# that hands over one that doesn't fit gets an error that says why.

`state`, `list`, `set`, `map` and `pair` are the only generic types: a language can't add others.

## In a method

<!-- check: method -->
```tiny
link state<int> coins
link state<float> speed
link state<string> message
link state<bool> doorOpen
link IEvent opened

int c = coins                 // reads the value
speed = speed * 2             // sets it
coins += 5
coins.Value = 0               // the same, written out
if (!doorOpen)
	doorOpen = true
	opened.Raise()
message = alloc "Coins: " + coins
```

## In a coroutine

<!-- check: coroutine -->
```tiny
link state<bool> plateA
link state<bool> plateB
link list<state<bool>> switches
link IEvent bell
link state<string> message

wait until plateA & plateB              // re-checked only when a state changes
wait until change plateA                // the next change
wait until change any plateA, plateB    // the next change of either
wait until change switches              // the next change of any state in a list or set
wait Raised(bell)                       // the next raise
int on = 0
for (state<bool> s in switches)
	if (s)
		on++
message = alloc on + " of " + switches.Count + " switches are on"
```

## In an observable

A change of any linked state runs it again while C# listens; it can read states but never set them.

<!-- check: observable -->
```tiny
link state<bool> powered
link state<float> temperature
out string status = "Off"

if (powered)
	status = temperature > 80 ? "Hot" : "Running"
```

## In an event

<!-- check: event -->
```tiny
link state<bool> leverA
link state<bool> leverB
link IEvent button
out string message

task levers = fork loop
	wait until change any leverA, leverB
	if (leverA & leverB)
		message = "Both levers are down"
		invoke
task press = fork loop
	wait Raised(button)
	message = "Button pressed"
	invoke
wait all levers, press
```

## A state of your own type

A state holds any type of the language. Register the value type, and `state<T>` of it works at once.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsLanguages.cs -->
```csharp
public enum Weather { Sun, Rain }

public class WeatherLang : TinyLang
{
    protected override void Define(TinyLangBuilder b)
    {
        b.AddEnum<Weather>();   // link state<Weather> weather ... if (weather == .Rain)
    }
}
```

## In C#

Any class becomes a state by implementing the interfaces: a get-only one is `IGetState<T>`, a full one `IState<T>`.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsLanguages.cs -->
```csharp
public class SimpleState<T> : IState<T>
{
    T _value;

    public T Value
    {
        get => _value;
        set
        {
            if (!EqualityComparer<T>.Default.Equals(_value, value)) SetValueWithForcedInvoke(value);
        }
    }

    public event Action OnChanged;

    public void SetValueWithForcedInvoke(T value)
    {
        _value = value;
        OnChanged?.Invoke();
    }
}
```
