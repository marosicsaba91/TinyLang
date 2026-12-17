# The runtime objects

A script is the body of one entry point, and C# makes it into one of four runtime objects. The kind decides how C#
uses the script and what the script may do.

|  | **Instant**: runs to its end in one call | **Continuous**: runs over time, can wait |
|---|---|---|
| **Called**: C# starts it with inputs | [`TinyMethod`](methods.md) | [`TinyCoroutine`](coroutines.md) |
| **Reactive**: it tells C# when something changed or happened | [`TinyObservable`](observables.md) | [`TinyEvent`](events.md) |

## Type arguments

The type arguments are the same for all four: the language, then the inputs, then the outputs. Each side is a tuple
(`(float damage, bool critical)`), a single type (`int`), or `System.ValueTuple` for nothing, aliased as `None`. The
reactive kinds have no inputs.

```csharp
TinyMethod<GameLang, (float damage, bool critical), float>
TinyCoroutine<GameLang, float, int>
TinyObservable<GameLang, bool>
TinyEvent<GameLang, int>          // TinyEvent<GameLang>: no outputs
```

## in, out and link per kind

The script declares the same sides as [rows](primitives.md#in-out-and-link-rows): `in` rows for the inputs and `out`
rows for the outputs, in the same order and with the same types. `link` rows are objects C# hands over by name.

| | `in` | `out` | `link` | Waits and `fork` | Changes its links |
|---|---|---|---|---|---|
| Method | yes | yes | yes | no | yes |
| Coroutine | yes | yes | yes | yes | yes |
| Observable | no | yes | yes | no | no |
| Event | no | yes, handed over by `invoke` | yes | yes, and it must wait | yes |

C# gives the links through `Refs` before running:

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
heatUp.Refs["heat"] = heat;
```

## The objects in order

1. [Methods](methods.md): a function. The simplest, and the one most scripts are.
2. [Coroutines](coroutines.md): a sequence over time, with [forks and tasks](forks.md).
3. [Observables](observables.md): a value computed from its links, cheap to listen to.
4. [Events](events.md): a script that decides when something happened.

All four keep their variables from one run to the next, have one run at a time (a new run restarts), and tell their
state: `IsRunning`, `IsPaused`, `IsDone`, `Status`, `Error`.

## Error handling

**Compile errors** come first. A script compiles on its first use (and again after its code changes); a mistake gives
a list of errors, each with its line and column.

- `Run`, `StartBroadcast` and `Value` throw an `InvalidOperationException` with the errors when the code doesn't
  compile.
- `GetCompiled()` compiles without running and returns null on errors; `CompileProblem()` says why in one message, and
  `LastCompileResult.Errors` lists them.

**Runtime errors** (an index out of range, a loop that never ends in a method) stop the run.

- A method's `Run` throws an `InvalidOperationException` naming the line.
- A coroutine or event ends with `Status` `Failed`, and `Error` holds the message and the line.
- The [Unity fields](../unity/index.md) log errors to the console instead of throwing, and have
  `TryRun(input, out output)`, which tells whether it worked.

**Finding the mistake.** A method or coroutine can be run in debug mode (`RunDebug`, for an event `StartBroadcast(debug: true)`) with `Breakpoints` (line numbers) set: the run
pauses on them and can be stepped and continued. In Unity the Inspector does this for you: see
[Debugging](../unity/debugging.md).
