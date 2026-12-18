**TinyLang** is a small interpreted scripting language that works alongside your compiled C#.  
You keep the core systems in C#, and hand small pieces of logic to tiny scripts you can edit while your program runs.
That gives you flexibility and rapid iteration, and it lets the end user change logic at runtime too.

Ideal for frameworks like **Unity**, which separate C# code from serialized designer data.
Pieces of code can be saved as plain text and run at any time. The core has no Unity dependency, though: it runs in
any .NET program, and Unity is one layer on top.

- Easily define Tiny programming languages tailor-made for specific problems.
- Hand over small parts of the functionality to scripts written in these Tiny languages.
- Call Tiny methods, coroutines, or subscribe to events and observables from the main C# codebase.
- Add, edit and debug Tiny code while your program runs.

## A short Unity example

Declare the entry point as a Unity MonoBehaviour field written in C# and call it:

```csharp
[SerializeField] TinyUnityMethod<UniLang, (float damage, bool critical, float armor), float> damageTaken;

void OnDamage()
{
	hp -= damageTaken.Run((damage, critical, armor));
}
```

Set up and test the Tiny script as serialized data in the Inspector.

<!-- check: method -->
```tiny
in float damage = 40
in bool critical = true
in float armor = 20

float hit = critical ? damage * 2 : damage
float blocked = Min(armor, hit * 0.75)   // armor never stops more than 3/4 of a hit
out float taken = hit - blocked
if (taken > 50)
	taken = 50 + (taken - 50) / 2   // soft cap above 50
taken = Max(1, Round(taken))   // every hit hurts a little
```
{: .inspector data-title="Damage Taken" data-signature="UniLang · Method" data-values="1=40;2=true;3=20;5=80;6=20;7=60;9=55;10=55"}

## What makes it different

The same points, with the reasons and examples, are on [The language basics](core/basics.md#main-features).

- **A companion to C#, not a standalone language.** A script is the body of one entry point that C# calls or listens
  to, and it touches only what C# registers for it.
- **Logic as data.** The code is saved with your project data, like any other setting (in Unity, with a scene or a
  prefab). There is no build step and no reload: change it, and the next call runs the new code.
- **Made for code and data kept apart.** In Unity and similar frameworks the deep logic is C# and the content is data.
  TinyLang puts small parts of the logic on the data side, where they are saved, run, debugged and changed while the
  program runs. It also lets the end user add or change logic.
- **Easy to hand over.** A programmer decides what a script may see. A designer or end user then owns the script: the
  numbers, the conditions and the order of events, without touching C#.
- **C#'s own types.** Values go back and forth with no conversion, and behave the way a C# developer expects.
- **Compact code.** No braces and no semicolons, so a script fits the small code box it usually lives in.
- **Waiting and parallel work built in.** Pause for two seconds, wait until a door opens, or do several things at once.
  A waiting script costs nothing until it is woken.
- **Easy to debug.** Pause, step, edit and resume. Every variable has one value, shown right next to its name.
- **Scripts can't freeze the program.** An endless loop stops with an error, or yields to the next frame.
- **No hidden allocations.** TinyLang itself never allocates behind your back. Only C# functions you call can.
- **Trades some speed for flexibility.** TinyLang is interpreted, so it's slower than C#. Use it freely, just keep it
  off your performance-critical paths. See [Performance](core/basics.md#performance).
- **A general tool instead of one more custom editor.** Teams build behaviour trees, animation state machines, dialog
  graphs and wave editors to give designers control over one kind of logic. TinyLang aims at the same need with one
  tool: a language you narrow down to the task, with a debugger built in.

## Compatibility

TinyLang Core needs .NET 9 or later and C# 14. The Unity layer is made and tested in Unity 7000.0, in the editor;
older Unity versions can't compile C# 14. Builds with IL2CPP haven't been tested yet. Details are on
[Getting started](getting-started.md#compatibility).

## Where next

Start with [Getting started](getting-started.md). Then read [TinyLang Core](core/index.md) for the language,
[Define your own languages](languages/index.md) to cut a language to its task, and [TinyLang Unity](unity/index.md)
for the fields, the editor and the debugger.

Every example on these pages is compiled and tested.
