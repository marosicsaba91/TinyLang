[Home](../index.md) › [Language details](index.md) · [Language](language.md) · [Custom languages](custom-languages.md) · **Libraries**

# Libraries

A language starts empty and adds the sets it needs in `Define`. The engine-free ones are here; the Unity ones
(vectors, colors, transforms, time, the Unity shared states...) are on the [Unity cheatsheets](../unity/cheatsheets.md).

| Call in `Define` | Adds | Assembly |
|---|---|---|
| `TinyLibrary.AddMathBasics(b)` | Math functions and constants | `Tiny.Runtime` |
| `TinySharedState.Add(b)` | `IBool`, `IInt`, `IFloat`, `IString` states and `IEvent` | `Tiny.SharedState` |
| `TinySharedState.AddState<TState, T>(b)` | One more state type, for example of an enum | `Tiny.SharedState` |

## Math basics

`TinyLibrary.AddMathBasics(b)`

<!-- check: method -->
```tiny
int i = Abs(-3) + Sign(-3) + Min(2, 5) + Max(2, 5) + Clamp(12, 0, 10)   // int and float overloads
float f = Abs(-1.5) + Min(0.5, 2) + Clamp(1.7, 0, 1) + Clamp01(1.7)
int whole = Round(2.5) + Floor(2.7) + Ceil(2.1)    // to int; Round goes half away from zero
float cents = Round(3.14159, 2)                    // 3.14, stays float
float wave = Sin(PI / 2) + Cos(0) + Tan(0)         // radians
float angle = 90 * Deg2Rad * Rad2Deg               // the constants PI, Deg2Rad, Rad2Deg
float p = Pow(2, 10) + Sqrt(16)
float mid = Lerp(0, 10, 0.25)                      // 2.5, unclamped
float pct = Remap(15, 10, 20, 0, 100)               // 50, unclamped
```

`^` is the power operator of the language itself (`2 ^ 10`), no library needed.

## Shared state

`TinySharedState.Add(b)`, in `Assets/TinyLang-SharedState` (assembly `Tiny.SharedState`, namespace `SharedState`).

A shared state is a value that several systems read and set, and that tells when it changes: a lever, a score, the
current message. C# owns the objects (in Unity: components and assets, see the
[Unity shared states](../unity/cheatsheets.md#unity-shared-states)), and scripts get them through `link` rows. They
are the way scripts talk to each other and to the game.

| Interface | Value |
|---|---|
| `IBool`, `IInt`, `IFloat`, `IString` | `bool`, `int`, `float`, `string`, each an `IStateSettable<T>` |
| `IEvent` | No value: `Raise()` and the `Raised` event |

A state converts to its value by itself, and assigning a value sets it. Setting fires its events only on a change.
Every wait on a state resumes the script at once, inside the change: nothing is polled.

### In a method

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

### In a coroutine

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

### In an observable

A change of any linked state runs it again while C# listens; it can read states but never set them.

<!-- check: observable -->
```tiny
link IBool powered
link IFloat temperature
out string status = "Off"

if (powered)
	status = temperature > 80 ? "Hot" : "Running"
```

### In an event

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

### More state types

`TinySharedState.AddState<TState, T>(b)` registers any other state: declare an interface for it and register its
value type first.

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsLanguages.cs -->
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
