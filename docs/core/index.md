# TinyLang Core

TinyLang Core is the engine-free core: `Assets/TinyLang-Core`, the assemblies `Tiny.Core.Compiler` and `Tiny.Core.Runtime`. There
is no big, global runtime behind it: each script compiles into its own small, independent runtime object, with its own
code and variables, that C# calls or listens to. Scripts share no state. What is shared is only the setup: one
instance of each language (its registered types and functions), and in Unity one runner that ticks every running
script. Everything here works in any .NET host, and everything here also holds in [Unity](../unity/index.md), which
adds fields, an editor and libraries on top.

Every example in this part runs in the docs' test language, `GameLang`: a bare `TinyLang` plus the
[math functions](../languages/libraries.md) and the [shared states](../languages/shared-state.md).

| Part | What it covers |
|---|---|
| [The language basics](basics.md) | The philosophy and main features, then the syntax, the values, memory and control flow. |
| [The runtime objects](runtime.md) | The four entry points C# uses to run scripts: methods, coroutines, observables and events. |
| [Cheat sheet](cheatsheet.md) | One script per entry point with every feature on one page. |

A bare `TinyLang` has only the operators, `log`, the waits (`wait seconds`, `wait until`, `wait all` / `any`),
[parallel tasks](forks.md) and [collections](../languages/collections.md). Functions such as `Max` or `Round` come
from what a language adds: see [Define your own languages](../languages/index.md).
