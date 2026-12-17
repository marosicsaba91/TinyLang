# TinyLang

TinyLang is a small, statically typed scripting language that lives next to C#. You keep the systems in C#, and hand
small pieces of logic to scripts that are stored as serialized data: a damage formula, a door that opens when two
levers are down, a tutorial sequence, the rules of a combo. In Unity such a script is a field in the Inspector, where
you can run, pause, step, debug and edit it while the game is running.

<div class="placeholder">IMAGE PLACEHOLDER: a TinyLang field in the Unity Inspector, paused on a breakpoint, with live values in the value column</div>

## Why

- **A companion to C#, not a language of its own.** A script can only touch what the C# side registers for it. It has
  no functions, classes or files of its own: it is the body of one entry point that C# calls or listens to.
- **Logic as serialized data.** The code is saved with the scene, prefab or asset, like any other setting. There is no
  build step and no reload: change it, and the next call runs the new code.
- **Made for engines that keep code and data apart.** In Unity (and similar frameworks) the deep logic is C# and the
  content is serialized data. TinyLang puts small parts of the logic on the data side, where they are saved, run,
  debugged and changed while the game runs.
- **Easy to hand over.** A programmer decides what a script may see. A designer then owns the script: the numbers, the
  conditions and the order of events, without touching C#.
- **Flexibility for a few spots, not speed.** TinyLang is interpreted and much slower than C#. It is meant for the
  small parts of a game that change most during development, not for its hot loops.
- **A general tool instead of one more custom editor.** Teams build behaviour trees, animation state machines, dialog
  graphs and wave editors to give designers control over one kind of logic. TinyLang aims at the same need with one
  tool: a language you narrow down to the task, with a debugger built in.

## A short example

C# declares the entry point and calls it:

```csharp
[SerializeField] TinyUnityMethod<UniLang, (float damage, bool critical), float> damageTaken;

void OnEvent()
{
	hp -= damageTaken.Run((damage, critical));
}
```

The script, written and tested in the Inspector, matches the signature with its `in` and `out` rows:

<!-- check: method -->
```tiny
in float damage = 10
in bool critical = false

out float taken = critical ? damage * 2 : damage
if (taken > 50)
	taken = 50 + (taken - 50) / 2   // soft cap
```
{: .inspector data-title="Damage Taken" data-signature="UniLang · Method" data-values="1=10;2=false;3=10"}

## The modules

| Module | What it is |
|---|---|
| [TinyLang](tinylang/index.md) | The engine-free core: the language, its four entry points, custom languages and the libraries. |
| [Unity TinyLang](unity/index.md) | The Unity fields, the Inspector editor and debugger, and the Unity libraries. |
| [Examples](examples/index.md) | The sample scenes of this project. |

The core (`Assets/TinyLang`, `Assets/TinyLang-SharedState`) has no Unity dependency and runs in any .NET host. The
Unity layer (`Assets/TinyLang-Unity`, `Assets/TinyLang-Unity-SharedState`) adds the serialized fields and the editor.

## About these pages

Every TinyLang block on these pages is compiled, and most are run, by the tests (`Tiny.Docs.DocsTests` and
`DocsUnityTests`), and the longer C# blocks are checked to be code of this repository. The comment above a block
(`<!-- check: coroutine -->`) says how; see `Assets/TinyLang/Tests/Editor/DocBlocks.cs`.
