# Observables

A **value computed from its links**. An observable has no inputs, only `link` rows, and its `out` rows are the value.
It is pure: it can't wait, fork or change anything, not even its links. That makes it limited, and cheap: while
something listens to `OnChanged`, it runs only when one of its links changes.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsTests.cs -->
```csharp
Lever leverA = new(), leverB = new();
string code = File.ReadAllText("doorOpen.tiny");
TinyObservable<GameLang, bool> doorOpen = new(code);
doorOpen.Refs["leverA"] = leverA;
doorOpen.Refs["leverB"] = leverB;
doorOpen.OnChanged += open => Console.WriteLine("Door open: " + open);
leverA.Value = true;
leverB.Value = true;   // Door open: True
```

<!-- check: observable doorOpen.tiny -->
```tiny
link state<bool> leverA
link state<bool> leverB
out bool open = leverA & leverB
```

- `Value` is the cached value while observed; otherwise reading it runs the script. `Recompute()` always runs it.
- `OnChanged` is raised with the new value, only when the value really changed.

## IChanging

Only links that implement `IChanging` trigger a new run: they tell when they change. The
[shared states](../languages/shared-state.md) do, and so can any C# class of yours: it has one `event Action OnChanged`. A link that doesn't is read on each
run, but changing it doesn't run the observable again.

<!-- check: observable -->
```tiny
link state<int> hp
link state<int> maxHp
out float ratio
out bool low

float current = hp
ratio = Clamp01(current / Max(1, maxHp))
low = ratio < 0.25
```

Nothing is polled: an observed observable costs nothing until a link changes, and nothing at all while nobody listens.

## Errors

`Value` throws an `InvalidOperationException` when the code doesn't compile or the run fails. While the observable
is listened to, it runs on its own when a link changes: handle `Failed` to get such an error as one message (the value
stays the last one); without a handler, it throws. The general picture is on
[The runtime objects](runtime.md#error-handling).
