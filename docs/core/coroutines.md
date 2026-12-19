# Coroutines

A **sequence over time**. `Run(input, onEnd)` starts it; it can `wait`, [`fork`](forks.md) parallel tasks and report
its progress (`prog`). It can be paused, stepped and stopped.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsTests.cs -->
```csharp
Amount heat = new();
string code = File.ReadAllText("heatUp.tiny");
TinyCoroutine<GameLang, float, int> heatUp = new(code);
heatUp.Refs["heat"] = heat;
heatUp.Run(50, steps => Console.WriteLine($"Heated up in {steps} steps"));
while (heatUp.IsRunning) heatUp.Tick(0.1f);   // in Unity the shared runner ticks it
```

<!-- check: coroutine heatUp.tiny -->
```tiny
link state<float> heat
in float target = 100
out int steps = 0
while (heat < target)
	heat += 10
	steps++
	wait seconds 0.5
```

- `Run(input, onEnd)` starts from the top and runs at once up to the first wait. `onEnd` gets the outputs when the run
  finishes (not when it is stopped or fails). A new `Run` restarts it: there is one run per instance.
- `IsRunning`, `IsPaused`, `IsDone`, `Progress`, `ProgressChanged`, `Pause()`, `Continue()`, `Stop()` and `Reset()`
  tell and control the run.
- `Tick(deltaTime)` gives time to the waits that need it (`wait seconds`). A wait on an event or a shared state needs
  no ticks: it resumes the script at once, inside the change.

## Waits

Every pause starts with `wait`, and nothing else pauses.

<!-- check: coroutine -->
```tiny
link state<bool> a
link state<bool> b
link state<float> level
link IEvent bell

wait seconds 0.5
wait until a & level > 3        // until a condition is true
wait until all a, b             // a & b
wait until any a, b             // a | b
wait until change level         // until the value changes
wait until change all a, b      // each changed at least once
wait until change any a, b
wait Raised(bell)               // waits that a language adds
```

- A `wait until` is checked again only when one of its shared states changes, not every frame.
- A language can register C# coroutines and its own waits (`wait Spawn(left, 10)`, see
  [Installing custom functionality](../languages/custom-functionality.md)). Calling a waiting function without `wait`
  is a compile error.
- One wait per statement. A wait can be the value of an assignment but not inside a condition, a `+=` or the argument
  of a call that returns nothing.

## Progress

`prog` is a built-in float per flow (the main code and each fork block). C# reads the main one as `Progress`; the
Inspector shows them as bars. A wait is also a float: its own progress, 0 to 1.

<!-- check: coroutine -->
```tiny
in int steps = 4
for (int i = 0; i < steps; i++)
	prog = ((wait seconds 0.5) + i) / steps   // the line runs again on every frame of the wait
```

## More

- [Forks and tasks](forks.md): parallel work inside one coroutine.
- [Halting vs. looping](halting-looping.md): how a coroutine ends, and how to keep one going.

## Errors

`Run` throws an `InvalidOperationException` with the list of errors when the code doesn't compile. A runtime error
ends the run instead of throwing: `Status` becomes `Failed`, and `Error` holds the message and the line.
`RunDebug(input, onEnd)` runs it in debug mode: it pauses on the line numbers in `Breakpoints`, and can be stepped
and continued. The general picture is on [The runtime objects](runtime.md#error-handling).
