# Define your own languages

A language is a `TinyLang` subclass. Its `Define` lists everything its scripts may use; nothing else is visible. Make
one language per task, as small as the task: a damage formula needs a few numbers and functions, a tutorial needs the
shared states and time. A small language keeps the scripts safe and the code completion short, and a designer can't
reach into systems the script has no business with.

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsLanguages.cs -->
```csharp
public class GameLang : TinyLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);   // Abs, Min, Max, Clamp, Round, Sin, Lerp, PI ...
		TinySharedState.Add(b);         // IBool, IInt, IFloat, IString states and IEvent
	}
```

This is the docs' own test language, the one every example of [TinyLang Core](../core/index.md) runs in.

## The basics

- The base `TinyLang` has only the operators, `log`, `wait seconds`, `wait until`, tasks and
  [collections](collections.md). Everything else comes from `Define`.
- Registration takes typed lambdas, so there is no reflection and no code generation, which suits IL2CPP (not tested
  in a build yet: see [Compatibility](../getting-started.md#compatibility)).
- `TinyLang.Get<T>()` gives the one shared instance of a language, built on first use. The runtime objects use it,
  so `Define` runs once per language.
- A mistake in `Define` throws an `InvalidOperationException` naming the language whenever the language is used (the
  Inspector shows it as an error).

## Inheriting from a language

A language can build on another: derive from it and call `base.Define(b)` first, then add more. Or derive without
calling it and register a narrower set: the Function Plotter's `PlotLang` derives from `UniLang` for its Unity
behaviour, but registers only curve math.

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
public class GameplayLang : UniLang
{
    protected override void Define(TinyLangBuilder b)
    {
        base.Define(b);                           // UniLang: math, vectors, int vectors, time, Warning / Error
```

## Small examples

A language for damage formulas, with one function of the program:

```csharp
public class DamageLang : TinyLang
{
    protected override void Define(TinyLangBuilder b)
    {
        TinyLibrary.AddMathBasics(b);
        b.AddFunction("ArmorOf", (int level) => 5 + level * 2);
    }
}
```

A language for a shop, with the program's own classes, an enum and a wait, is on
[Installing custom functionality](custom-functionality.md).

## In this part

- [Built-in libraries](libraries.md): the ready-made sets a language can add.
- [Collections](collections.md): lists, sets and maps, in every language.
- [Shared state](shared-state.md): values several systems share, the way scripts talk to the program.
- [Installing custom functionality](custom-functionality.md): your own types, functions, properties and waits.
- [Other overridable features](overridables.md): logging, display name, value conversion.
