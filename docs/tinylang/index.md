[Home](../index.md) › **Language details** · [Language](language.md) · [Custom languages](custom-languages.md) · [Libraries](libraries.md)

# Language details

The core of TinyLang is engine-free C# (`Assets/TinyLang`, assemblies `Tiny.Compiler` and `Tiny.Runtime`). It compiles
a script once, runs it as compiled closures, and gives C# a typed entry point object to call or to listen to.

## Main features

- **Static types**: `int`, `float`, `bool`, `string`, `task`, `list<T>`, `set<T>`, `map<K, V>`, `pair<K, V>`, and the
  C# types a language registers (structs, classes, interfaces, enums).
- **Whitelisted access**: a script sees only what its language registers. Nothing is found by reflection, so it is
  safe, IL2CPP friendly and the code completion stays short.
- **Indentation blocks** like Python (tabs only), C-like expressions, no braces and no semicolons.
- **Waiting and parallel work** in the language itself: `wait Seconds(2)`, `wait until door`, `fork`, `wait all a, b`.
- **Debuggable**: a run can be paused, stepped, edited and resumed; variables keep their values from run to run.
- **No hidden allocations**: everything a script allocates on the heap is marked with `alloc` (or refilled with
  `reuse`), the rest runs without garbage.
- **Language per task**: each `TinyLang` subclass is a small language of its own ([Custom languages](custom-languages.md)).

## The four entry points

A script is the body of one entry point. C# picks the kind, and the kind decides what the script may do:

|  | **Instant**: runs to its end in one call | **Continuous**: runs over time, can wait |
|---|---|---|
| **Called**: C# starts it with inputs | `TinyMethod` | `TinyCoroutine` |
| **Reactive**: it tells C# when something changed or happened | `TinyObservable` | `TinyEvent` |

The type arguments are the same for all: the language, then the inputs and the outputs, each a tuple
(`(float damage, bool critical)`), a single type (`int`) or `System.ValueTuple` for nothing (aliased as `None`).
The script declares them as `in` and `out` rows, in the same order and with the same types.

Pick an entry point. Each example is C# that makes the entry point object from a script, and the script as a `.tiny` file. In a game the script is usually serialized data instead (in Unity, an Inspector field).

<div class="tabs" markdown="1">

<div class="tab" data-tab="Method" markdown="1">

A **function**. C# calls `Run(input)` and gets the outputs back at once. Waits and `fork` are compile errors, so a method always returns.

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
TinyMethod<GameLang, int, int> xpForLevel = new(File.ReadAllText("xpForLevel.tiny"));
int xp = xpForLevel.Run(3);   // 900
```

<!-- check: method xpForLevel.tiny -->
```tiny
in int level = 1
out int xp = 100 * level ^ 2
```

#### Running without an entry point object

`TinyLang.Run<TLang>(code, variables)` runs code as a method without a `TinyMethod` object: each `in` row and `link`
line reads the dictionary entry of its name, and the `out` rows are written back into it. It is simpler, but it
compiles the code on every call, so it suits tests and tools. Code that runs more than once should keep a method
object, which compiles once.

</div>

<div class="tab" data-tab="Coroutine" markdown="1">

A **sequence over time**. `Run(input, onEnd)` starts it; it can `wait`, `fork` parallel tasks and report its progress (`prog`). It can be paused, stepped and stopped.

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
Amount heat = new();
TinyCoroutine<GameLang, float, int> heatUp = new(File.ReadAllText("heatUp.tiny"));
heatUp.Refs["heat"] = heat;
heatUp.Run(50, steps => Console.WriteLine($"Heated up in {steps} steps"));
while (heatUp.IsRunning) heatUp.Tick(0.1f);   // in Unity the shared runner ticks it
```

<!-- check: coroutine heatUp.tiny -->
```tiny
link IFloat heat
in float target = 100
out int steps = 0
while (heat < target)
	heat += 10
	steps++
	wait Seconds(0.5)
```

`IsRunning`, `IsPaused`, `IsDone`, `Progress`, `ProgressChanged`, `Pause()`, `Continue()`, `Stop()` and `Reset()`
tell and control the run. A new `Run` restarts it; there is one run per instance.

</div>

<div class="tab" data-tab="Observable" markdown="1">

A **value computed from its links**. It has no inputs; while something listens to `OnChanged`, it runs again whenever one of its links changes and raises `OnChanged` when the value changed. It is pure: it can't wait or change anything.

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
Lever leverA = new(), leverB = new();
TinyObservable<GameLang, bool> doorOpen = new(File.ReadAllText("doorOpen.tiny"));
doorOpen.Refs["leverA"] = leverA;
doorOpen.Refs["leverB"] = leverB;
doorOpen.OnChanged += () => Console.WriteLine("Door open: " + doorOpen.Value);
leverA.Value = true;
leverB.Value = true;   // Door open: True
```

<!-- check: observable doorOpen.tiny -->
```tiny
link IBool leverA
link IBool leverB
out bool open = leverA & leverB
```

`Value` is the cached value while observed (otherwise it runs), `Recompute()` always runs. Only links that implement
`IChanging` (such as the [shared states](libraries.md#shared-state)) trigger a new run.

</div>

<div class="tab" data-tab="Event" markdown="1">

A script that **decides when something happened**. It has no inputs; after `StartBroadcast()` its code runs over and over, and each `invoke` raises `Invoked` with its `out` values.

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
Signal hit = new();
TinyEvent<GameLang, int> combo = new(File.ReadAllText("combo.tiny"));
combo.Refs["hit"] = hit;
combo.Invoked += count => Console.WriteLine($"Combo x{count}");
combo.StartBroadcast();
hit.Raise();
hit.Raise();   // Combo x2
hit.Raise();   // Combo x3
```

<!-- check: event combo.tiny -->
```tiny
link IEvent hit
out int count
wait Raised(hit)
count = 1
task window = fork wait Seconds(2)
task counter = fork loop
	wait Raised(hit)
	count++
	invoke
wait window
stop counter
```

Nothing runs before `StartBroadcast()`. While broadcasting, the code starts over after each pass, so every way through
it must wait, and every `fork` must be waited for or stopped before the pass ends (both are compile errors).
`StopBroadcast()` lets the current pass finish, `Stop()` ends it at once. Listeners don't start or stop anything; the
script can read their count as `subscribers`. `TinyEvent<TLang>` (no outputs) has a plain `Action Invoked`.

</div>

</div>

`GameLang`, `Lever`, `Amount` and `Signal` are the docs' own types: a language with the math and shared state
libraries, and minimal `IBool`, `IFloat` and `IEvent` implementations. In Unity you use the Inspector fields instead
([Unity TinyLang](../unity/index.md)), and the shared states are components or assets.

## Next

- [Language cheatsheet](language.md): the syntax, by entry point.
- [Custom languages](custom-languages.md): registering your own types and functions.
- [Libraries](libraries.md): the math functions and the shared states.
