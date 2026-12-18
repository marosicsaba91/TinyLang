# Built-in libraries

A language starts empty and adds the sets it needs in `Define`, one call each.

| Call in `Define` | Adds | Assembly |
|---|---|---|
| `TinyLibrary.AddMathBasics(b)` | [Math functions and constants](#math-basics) | `Tiny.Core.Runtime` |
| `TinySharedState.Add(b)` | `IBool`, `IInt`, `IFloat`, `IString` states and `IEvent`: [Shared state](shared-state.md) | `Tiny.SharedState` |
| `TinySharedState.AddState<TState, T>(b)` | One more state type, for example of an enum | `Tiny.SharedState` |

The Unity libraries (vectors, colors, quaternions, transforms, the camera, random, time, the Unity shared states) are
on [UniLang libraries](../unity/libraries.md).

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
