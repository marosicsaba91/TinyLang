# TinyLang

A small, statically typed scripting language next to C#: small pieces of logic stored as serialized data, and
written, run, debugged and changed while the program runs (in Unity, right in the Inspector).

**Documentation:** [docs/index.md](docs/index.md), published with GitHub Pages at
<https://marosicsaba91.github.io/TinyLang/>.

- [Getting started](docs/getting-started.md): installing the core, the Unity layer and the shared states
- [TinyLang Core](docs/core/index.md): the language and its four runtime objects
- [Define your own languages](docs/languages/index.md): libraries, collections, shared state and your own C#
- [TinyLang Unity](docs/unity/index.md): the Inspector fields, the debugger, UniLang and the example project

## Running the tests

- Outside Unity: `dotnet test DotNet` from the repository root.
- In Unity: Window > General > Test Runner, EditMode.

## Contributing to the docs

Every code block of the docs is checked by the tests (`Tiny.Docs.DocsTests` and `DocsUnityTests`), so change a page
and its tests together. The comment above a block says how it is checked:

- `<!-- check: method -->` (or `coroutine`, `observable`, `event`): compiled and run in the docs' `GameLang`.
- `<!-- check: method shop -->`: with `ShopLang`; `<!-- check: event unity -->`: compiled by the Unity tests only.
- `<!-- check: none -->`: a fragment, not checked.
- A word ending in `.tiny` names the block as a file that the C# examples read (`DocsFile.cs`).
- `<!-- check: csharp <path> -->` above a C# block: its lines must appear, in order, in that file of the repository.

See `Assets/TinyLang-Core/Tests/Editor/DocBlocks.cs`.
