# Events

A script that **decides when something happened**. An event has no inputs, only `link` rows. After `StartBroadcast()`
its code runs over and over, and each `invoke` raises `Invoked` with its `out` values.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsTests.cs -->
```csharp
Signal hit = new();
string code = File.ReadAllText("combo.tiny");
TinyEvent<GameLang, int> combo = new(code);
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
task window = fork wait seconds 2
task counter = fork loop
	wait Raised(hit)
	count++
	invoke
wait window
stop counter
```

`TinyEvent<TLang>` (no outputs) has a plain `Action Invoked`.

## Broadcasting and invoking

- Nothing runs before `StartBroadcast()`. While broadcasting, the main code starts over after each pass: the event
  [loops by itself](halting-looping.md).
- Every way through the main code must wait, and every `fork` must be waited for or stopped before the pass ends (both
  are compile errors). A pass that doesn't wait would run forever without giving anything back.
- `invoke` raises `Invoked` with the current `out` values, at once, and the script goes on.
- Listeners don't start or stop anything. The script can read their count as `subscribers`, and wait for it:

<!-- check: event -->
```tiny
out int ticks

wait until subscribers > 0      // the number of C# listeners
task timer = fork loop
	wait seconds 1
	ticks++
	invoke
	if (subscribers == 0)
		stop fork
wait timer
```

## Halting and revoking

- `StopBroadcast()` halts without looping again: the current pass and its tasks finish, then the run ends.
- `Stop()` revokes it at once, wherever it waits. `IsBroadcasting` goes false either way.

## IChanging

An event waits on what its links tell: shared states and events implement `IChanging` (or raise their own C# event),
so `wait until change score` or `wait Raised(hit)` resumes the script at once, inside the change. A waiting event costs
nothing until then.

<!-- check: event -->
```tiny
link state<int> score
out int milestone

wait until change score
if (score >= milestone + 100)
	milestone = score / 100 * 100
	invoke                      // raises Invoked with the out values
```

## Errors

`StartBroadcast` throws an `InvalidOperationException` with the list of errors when the code doesn't compile. A
runtime error ends the broadcast instead of throwing: `Status` becomes `Failed`, and `Error` holds the message and
the line. `StartBroadcast(debug: true)` runs it in debug mode: it pauses on the line numbers in `Breakpoints`. The
general picture is on [The runtime objects](runtime.md#error-handling).
