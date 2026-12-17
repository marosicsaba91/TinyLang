# TinyLang

A small, statically typed scripting language next to C#: small pieces of game logic stored as serialized data, and
written, run, debugged and changed in the Unity Inspector while the game runs.

**Documentation:** [docs/index.md](docs/index.md), published with GitHub Pages at
<https://marosicsaba91.github.io/TinyLang/>.

- [Getting started](docs/getting-started.md): installing the core, the Unity layer and the shared states
- [Pure TinyLang](docs/pure/index.md): the language and its four runtime objects
- [Define your own languages](docs/languages/index.md): libraries, collections, shared state and your own C#
- [TinyLang Unity](docs/unity/index.md): the Inspector fields, the debugger, UniLang and the example project

Tests: `dotnet test DotNet` outside Unity, or the Unity Test Runner (EditMode). They also compile and run every code
block of the docs.
