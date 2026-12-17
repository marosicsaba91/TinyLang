**TinyLang** is a small interpreted scripting language complementing the precompiled C#.  
You keep the core systems in C#, and hand small pieces of logic to specific tiny scripts, easily editable while the core software runs.

Ideal for frameworks like **Unity** separating C# code and serialized designer data.
Pieces of code can be saved as plain text and run at any time.

- Easily define specific Tiny programming languages tailor-made for specific problems.
- Hand over small parts of the functionality to scripts written in these specific Tiny languages.
- Call Tiny methods, coroutines, or subscribe to events and observables from the main C# codebase.
- Add, edit and debug Tiny code while the main software runs.
- Use this workflow for flexibility, rapid iteration or logic that changes at runtime.

## A short Unity example

Declare the entry point as a Unity MonoBehaviour field written in C# and calls it:

```csharp
[SerializeField] TinyUnityMethod<UniLang, (float damage, bool critical), float> damageTaken;

void OnDamage()
{
	hp -= damageTaken.Run((damage, critical));
}
```

Set up and test the Tiny script as serialized data in the Inspector.

<!-- check: method -->
```tiny
in float damage = 10
in bool critical = false

out float taken = critical ? damage * 2 : damage
if (taken > 50)
	taken = 50 + (taken - 50) / 2   // soft cap
```
{: .inspector data-title="Damage Taken" data-signature="UniLang · Method" data-values="1=10;2=false;4=10"}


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

## The parts

| Part | What it is |
|---|---|
| [Getting started](getting-started.md) | Installing the core, the Unity layer and the shared states. |
| [Pure TinyLang](pure/index.md) | The engine-free core: the language and its four runtime objects. |
| [Define your own languages](languages/index.md) | Languages cut to their task: libraries, collections, shared state and your own C#. |
| [TinyLang Unity](unity/index.md) | The Unity fields, the Inspector editor and debugger, UniLang and its libraries, the example project. |

The core (`Assets/TinyLang`, `Assets/TinyLang-SharedState`) has no Unity dependency and runs in any .NET host. The
Unity layer (`Assets/TinyLang-Unity`, `Assets/TinyLang-Unity-SharedState`) adds the serialized fields and the editor.

## About these pages

Every TinyLang block on these pages is compiled, and most are run, by the tests (`Tiny.Docs.DocsTests` and
`DocsUnityTests`), and the longer C# blocks are checked to be code of this repository. The comment above a block
(`<!-- check: coroutine -->`) says how; see `Assets/TinyLang/Tests/Editor/DocBlocks.cs`.
