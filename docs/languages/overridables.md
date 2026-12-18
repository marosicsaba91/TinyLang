# Other overridable features

Besides `Define`, a language can override how it meets its host.

| Member | Use |
|---|---|
| `Define(TinyLangBuilder b)` | The registrations. |
| `Log(string text)` | Where `log` writes. The core writes to the console, `UniLang` to the Unity console. |
| `DisplayName` | The name the Inspector shows. |
| `ToRuntime(object)`, `ToHost(object, Type)` | Value conversion at the boundary (`UniLang` turns destroyed Unity objects into none). |
| `AdaptCoroutine(IEnumerator)` | How a registered C# coroutine is run (`UniLang` translates Unity yield instructions such as `WaitForSeconds`). |

<!-- check: csharp Assets/TinyLang-Core/Tests/Editor/DocsLanguages.cs -->
```csharp
		public readonly List<string> logged = new();
		public override void Log(string text) => logged.Add(text);   // log in scripts lands here
```

The docs' `GameLang` keeps what its scripts log in a list, so the tests can check it.
