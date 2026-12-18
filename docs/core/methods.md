# Methods

A **function**. C# calls `Run(input)` and gets the outputs back at once. Waits and `fork` are compile errors, so a
method always returns.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsTests.cs -->
```csharp
string code = File.ReadAllText("xpForLevel.tiny");
TinyMethod<GameLang, int, float> xpForLevel = new(code);
float xp = xpForLevel.Run(3);   // 900
```

<!-- check: method xpForLevel.tiny -->
```tiny
in int level = 1
out float xp = 100 * level ^ 2
```

A method may have any number of inputs and outputs, links and its own variables:

<!-- check: method -->
```tiny
in int level = 1
out int xp
out string rank = "Novice"

xp = 100 * level ^ 2
if (level >= 10)
	rank = "Veteran"
else if (level >= 5)
	rank = "Adept"
```

- `Run(input)` runs from the top and returns the outputs: a tuple for several, the value for one.
- `ResetAndRun(input)` puts every variable back to its default first; the variables otherwise keep their values from
  the last run.
- A compile or runtime error throws an `InvalidOperationException` (see [Error handling](runtime.md#error-handling)).
- A loop that never ends stops with an error after 100 000 statements.
- `RunDebug(input, onEnd)` pauses on the `Breakpoints` and hands the outputs to `onEnd` when it finishes.

## Running without an entry point object

`TinyLang.Run<TLang>(code, variables)` runs code as a method without a `TinyMethod` object: each `in` row and `link`
line reads the dictionary entry of its name, and the `out` rows are written back into it. It is simpler, but it
compiles the code on every call, so it suits tests and tools. Code that runs more than once should keep a method
object, which compiles once.

## Errors

`Run` throws an `InvalidOperationException`: with the list of errors when the code doesn't compile, or naming the
line when the run fails (a loop that never ends stops after 100 000 statements). `RunDebug(input, onEnd)` runs it in
debug mode: it pauses on the line numbers in `Breakpoints`, and can be stepped and continued. The general picture is
on [The runtime objects](runtime.md#error-handling).
