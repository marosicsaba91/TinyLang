# Shared state

`TinySharedState.Add(b)`, in `Assets/TinyLang-SharedState` (assembly `Tiny.SharedState`, namespace `SharedState`).

A shared state is a value that several systems read and set, and that tells when it changes: a lever, a score, the
current message. C# owns the objects (in Unity: components and assets, see
[Shared state in Unity](../unity/libraries.md#shared-state-in-unity)), and scripts get them through `link` rows. They
are the way scripts talk to each other and to the program.

| Interface | Value |
|---|---|
| `IBool`, `IInt`, `IFloat`, `IString` | `bool`, `int`, `float`, `string`, each an `IStateSettable<T>` |
| `INumber` | Any `IBool`, `IInt` or `IFloat` read as a `float` (`true` is 1, `false` 0), read-only |
| `IEvent` | No value: `Raise()` and the `Raised` event |

A state converts to its value by itself, and assigning a value sets it. Setting fires its events only on a change.
Every wait on a state resumes the script at once, inside the change: nothing is polled.

## In a method

<!-- check: method -->
```tiny
link IInt coins
link IFloat speed
link IString message
link IBool doorOpen
link IEvent opened

int c = coins                 // reads the value
speed = speed * 2             // sets it
coins += 5
coins.Value = 0               // the same, written out
coins.ForceSet(0)             // sets it and fires its events even without a change
if (!doorOpen)
	doorOpen = true
	opened.Raise()
message = alloc "Coins: " + coins
```

## In a coroutine

<!-- check: coroutine -->
```tiny
link IBool plateA
link IBool plateB
link list<IBool> switches
link IEvent bell
link IString message

wait until plateA & plateB              // re-checked only when a state changes
wait until change plateA                // the next change
wait Changed(plateB)                    // the same as a wait
wait Changed(switches)                  // the next change of any state in a list or set
wait Raised(bell)                       // the next raise
int on = 0
for (IBool s in switches)
	if (s)
		on++
message = alloc on + " of " + switches.Count + " switches are on"
```

## In an observable

A change of any linked state runs it again while C# listens; it can read states but never set them.

<!-- check: observable -->
```tiny
link IBool powered
link IFloat temperature
out string status = "Off"

if (powered)
	status = temperature > 80 ? "Hot" : "Running"
```

## Any state as a number

An `INumber` link takes a bool, int or float state, and reads it as a `float`. A script that only reads a number
then works with any of them: a lever, a counter or a slider.

<!-- check: observable -->
```tiny
link INumber input
link IFloat scale
out float output = 0

output = input * scale
```

## In an event

<!-- check: event -->
```tiny
link IBool leverA
link IBool leverB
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

## More state types

`TinySharedState.AddState<TState, T>(b)` registers any other state: declare an interface for it and register its
value type first.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsLanguages.cs -->
```csharp
public enum Weather { Sun, Rain }
public interface IWeather : IStateSettable<Weather> { }

public class WeatherLang : TinyLang
{
    protected override void Define(TinyLangBuilder b)
    {
        TinySharedState.Add(b);
        b.AddEnum<Weather>();
        TinySharedState.AddState<IWeather, Weather>(b);   // link IWeather weather ... if (weather == Weather.Rain)
    }
}
```
