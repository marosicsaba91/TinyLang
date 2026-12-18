# UniLang

`UniLang` is the ready-made Unity language: the math basics, `Vector2` / `Vector3`, `Vector2Int` / `Vector3Int`,
`time` / `deltaTime`, `wait Frame()`, `Warning` and `Error`, and `log` to the Unity console. It also makes the language
behave the Unity way: destroyed objects read as none, and registered C# coroutines may yield Unity's instructions
(`WaitForSeconds`, `AsyncOperation`...).

For anything more, derive your own from `UniLang` (not the bare `TinyLang`) and add what its scripts need
([what each library adds](libraries.md)):

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
public class GameplayLang : UniLang
{
    protected override void Define(TinyLangBuilder b)
    {
        base.Define(b);                           // UniLang: math, vectors, int vectors, time, Warning / Error
        TinyLibrary_Unity.AddColor(b);
        TinyLibrary_Unity.AddQuaternion(b);
        TinyLibrary_Unity.AddTransform(b);        // needs vectors and quaternions
        TinyLibrary_Unity.AddCamera(b);           // needs vectors and colors
        TinyLibrary_Unity.AddRandom(b);
        TinySharedState.Add(b);                   // IBool, IInt, IFloat, IString, IEvent
        TinySharedState_Unity.Add(b);             // IVector2, IVector3, IColor
        b.AddClass<Renderer>();
        b.AddProperty("Color", (Renderer r) => r.material.color, (Renderer r, Color c) => r.material.color = c);
    }
}
```

Keep a language as small as its scripts allow; [Define your own languages](../languages/index.md) has everything a
language can register.

## The UniLang runner

The shared runner, `TinyRunner`, is a hidden `DontDestroyOnLoad` object made on first use. Every frame it ticks the
waits that need time (`wait seconds`, `wait Frame()`, a polled `wait until`, C# coroutines) with `Time.deltaTime`, so
`wait seconds` runs on scaled time and freezes while `Time.timeScale` is 0.

A script waiting on an event or a shared state isn't ticked at all: the change resumes it at once, inside the call
that made it. A thousand waiting scripts cost nothing until they are woken.

In Edit mode, runs started from the Inspector are ticked by the editor instead, in real time.

## Lifecycle

A coroutine or event run started with an owner (`Run(input, this)`, `StartBroadcast(this)`) is tied to that object:

- **Destroyed**: the run stops.
- **Disabled** (a Behaviour, or its GameObject): the run holds where it is, and goes on when it is enabled again.
- **Entering or leaving Play mode** stops every run.

A run can also be ended by hand, the same two ways as in the core ([Halting vs. looping](../core/halting-looping.md)):

- **Halting**: a coroutine halts when its code ends; `StopBroadcast()` lets an event's current pass finish, then it
  halts.
- **Revoking**: `Stop()` ends a coroutine or event at once, wherever it waits.

A common pattern is to start in `OnEnable` and stop in `OnDisable`:

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
    void OnDisable()
    {
        tint.OnChanged -= ApplyTint;
        taunt.StopBroadcast();
    }
```

Methods and observables have no run to tie: a method runs inside the call, and an observable runs only while
something listens to it, so unsubscribe from `OnChanged` when the listener goes away.
