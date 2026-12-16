# TinyLang

A small, statically typed scripting language next to C#: small pieces of game logic stored as serialized data, and
written, run, debugged and changed in the Unity Inspector while the game runs.

**Documentation:** [docs/index.md](docs/index.md), published with GitHub Pages at
<https://marosicsaba91.github.io/TinyLang-TestProject/>.

- [TinyLang](docs/tinylang/index.md): the language, its four entry points, custom languages and libraries
- [Unity TinyLang](docs/unity/index.md): the Inspector fields, the debugger and the Unity libraries
- [Examples](docs/examples/index.md): the sample scenes in `Assets/Samples`

Tests: `dotnet test DotNet` outside Unity, or the Unity Test Runner (EditMode). They also compile and run every code
block of the docs.
