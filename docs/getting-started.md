# Getting started

TinyLang comes in four parts. The core runs in any .NET host; the Unity and shared state parts are optional.

| Folder | Assembly | What it holds | Needs |
|---|---|---|---|
| `Assets/TinyLang` | `Tiny.Compiler`, `Tiny.Runtime` | The language, the compiler, the runtime objects | nothing |
| `Assets/TinyLang-SharedState` | `Tiny.SharedState` | The shared state interfaces and their TinyLang registration | the core |
| `Assets/TinyLang-Unity` | `Tiny.Unity`, `Tiny.Unity.Editor`, `Tiny.Unity.UI` | The serialized fields, `UniLang`, the Unity libraries, the runner and the Inspector editor | the core |
| `Assets/TinyLang-Unity-SharedState` | `Tiny.Unity.SharedState` | State components and assets, UI bindings, `UniRef<T>` | all of the above |

## TinyLang Core

Without Unity, compile the `.cs` files of `Assets/TinyLang/Compiler` and `Assets/TinyLang/Runtime` into your project
(the repository's `DotNet/Core/Tiny.Core.csproj` does exactly that, for `net10.0` and C# 14). The core has no
dependencies. Then make a [language](languages/index.md) and an entry point object:

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
string code = File.ReadAllText("xpForLevel.tiny");
TinyMethod<GameLang, int, float> xpForLevel = new(code);
float xp = xpForLevel.Run(3);   // 900
```

Continue with [TinyLang Core](core/index.md).

## Unity

Copy `Assets/TinyLang` and `Assets/TinyLang-Unity` into your project's `Assets`. Reference `Tiny.Runtime` and
`Tiny.Unity` from your assembly definition; code without an assembly definition sees them all. Then declare a field
and write its script in the Inspector:

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
[SerializeField] TinyUnityMethod<GameplayLang, (float damage, bool critical), float> damageTaken;
```

Continue with [TinyLang Unity](unity/index.md).

## Shared state

Copy `Assets/TinyLang-SharedState` (engine-free) and, in Unity, `Assets/TinyLang-Unity-SharedState`. Reference
`Tiny.SharedState` (and `Tiny.Unity.SharedState`) and register the states in your language; nothing registers them on
its own:

```csharp
TinySharedState.Add(b);         // IBool, IInt, IFloat, IString, IEvent
TinySharedState_Unity.Add(b);   // IVector2, IVector3, IColor (Unity, after the vectors and colors)
```

See [Shared state](languages/shared-state.md) and its [Unity side](unity/libraries.md#shared-state-in-unity).

## Running the tests

The repository's tests cover every code block on these pages.

- Outside Unity: `dotnet test DotNet` from the repository root.
- In Unity: Window > General > Test Runner, EditMode.
