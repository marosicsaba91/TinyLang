# Getting started

TinyLang comes in four parts. The core runs in any .NET host; the Unity and shared state parts are optional. The
source is on GitHub: [marosicsaba91/TinyLang](https://github.com/marosicsaba91/TinyLang). In Unity, add the parts you
need with the [Package Manager](#with-unitys-package-manager); anywhere else, download the repository as a zip or
clone it, and copy the folders you need.

| Folder | Assembly | What it holds | Needs |
|---|---|---|---|
| `Assets/TinyLang-Core` | `Tiny.Core.Compiler`, `Tiny.Core.Runtime` | The language, the compiler, the runtime objects | nothing |
| `Assets/TinyLang-SharedState` | `Tiny.SharedState` | The shared state interfaces and their TinyLang registration | the core |
| `Assets/TinyLang-Unity` | `Tiny.Unity`, `Tiny.Unity.Editor`, `Tiny.Unity.UI` | The serialized fields, `UniLang`, the Unity libraries, the runner and the Inspector editor | the core, `Assets/ObjectPicker` (an Inspector object field filtered by type) |
| `Assets/TinyLang-Unity-SharedState` | `Tiny.Unity.SharedState` | State components and assets, UI bindings, `UniRef<T>` | all of the above |

## Compatibility

| | Needs | Tested with |
|---|---|---|
| TinyLang Core, Shared state | .NET 9 or later, C# 14 (the code uses `System.Threading.Lock` and `field`) | .NET 10 |
| TinyLang Unity, Unity shared state, Object picker | A Unity version with C# 14 | Unity 7000.0 (7000.0.0a22), in the editor (Mono) |
| Player builds | | Not tested yet, with Mono or with IL2CPP |

Unity 6 and older can't compile it: they support C# 9. The registration of types and functions uses typed lambdas,
not reflection, so IL2CPP code stripping keeps what scripts use. The runtime makes some generic types on the fly
(for example the typed copy of a `for … in` loop's items), which IL2CPP supports through generic sharing; until an
IL2CPP build is tested, treat IL2CPP as not yet verified.

## TinyLang Core

Without Unity, compile the `.cs` files of `Assets/TinyLang-Core/Compiler` and `Assets/TinyLang-Core/Runtime` into your project
(the repository's `DotNet/Core/Tiny.Core.csproj` does exactly that, for `net10.0` and C# 14). The core has no
dependencies. Then make a [language](languages/index.md): a class that registers what its scripts may use. The
examples on these pages use `GameLang`, a bare `TinyLang` plus the math functions and the shared states:

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsLanguages.cs -->
```csharp
public class GameLang : TinyLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);   // Abs, Min, Max, Clamp, Round, Sin, Lerp, PI ...
		TinySharedState.Add(b);         // IBool, IInt, IFloat, IString states and IEvent
	}

	public readonly List<string> logged = new();
	public override void Log(string text) => logged.Add(text);   // log in scripts lands here
}
```

Then make an entry point object that runs a script in that language:

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsTests.cs -->
```csharp
string code = File.ReadAllText("xpForLevel.tiny");
TinyMethod<GameLang, int, float> xpForLevel = new(code);
float xp = xpForLevel.Run(3);   // 900
```

Continue with [TinyLang Core](core/index.md).

## Unity

Add the core, the object picker and the Unity layer with the [Package Manager](#with-unitys-package-manager), or copy
`Assets/TinyLang-Core`, `Assets/ObjectPicker` and `Assets/TinyLang-Unity` into your project's `Assets`. Reference `Tiny.Core.Runtime` and
`Tiny.Unity` from your assembly definition; code without an assembly definition sees them all. Then declare a field
and write its script in the Inspector:

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
[SerializeField] TinyUnityMethod<GameplayLang, (float damage, bool critical), float> damageTaken;
```

Continue with [TinyLang Unity](unity/index.md).

## Shared state

Shared states are small C# objects, such as a bool, a number or an event, that many scripts and C# read and watch at
once: a door that is open, a score, a bell. A script can wait until one changes. You need this part only if your
scripts use them; see [Shared state](languages/shared-state.md).

Add or copy `Assets/TinyLang-SharedState` (engine-free) and, in Unity, `Assets/TinyLang-Unity-SharedState`. Reference
`Tiny.SharedState` (and `Tiny.Unity.SharedState`) and register the states in your language; nothing registers them on
its own:

```csharp
TinySharedState.Add(b);         // IBool, IInt, IFloat, IString, IEvent
TinySharedState_Unity.Add(b);   // IVector2, IVector3, IColor (Unity, after the vectors and colors)
```

See [Shared state](languages/shared-state.md) and its [Unity side](unity/libraries.md#shared-state-in-unity).

## With Unity's Package Manager

Each part is a package. In Unity, open **Window > Package Manager**, click **+**, choose **Install package from git
URL**, and add the parts you need, in this order:

| Part | Git URL |
|---|---|
| TinyLang Core | `https://github.com/marosicsaba91/TinyLang.git?path=/Assets/TinyLang-Core` |
| Shared state | `https://github.com/marosicsaba91/TinyLang.git?path=/Assets/TinyLang-SharedState` |
| Object picker | `https://github.com/marosicsaba91/TinyLang.git?path=/Assets/ObjectPicker` |
| TinyLang Unity | `https://github.com/marosicsaba91/TinyLang.git?path=/Assets/TinyLang-Unity` |
| Unity shared state | `https://github.com/marosicsaba91/TinyLang.git?path=/Assets/TinyLang-Unity-SharedState` |

The Package Manager doesn't fetch a git package's dependencies by itself, so add each part a later one needs first
(the **Needs** column of the table at the top). To pin a version, end a URL with `#` and a commit or tag.
