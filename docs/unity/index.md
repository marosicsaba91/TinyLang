# TinyLang Unity

The Unity layer turns the four [runtime objects](../core/runtime.md) into serialized fields with an Inspector
editor and debugger. You write the script in the Inspector, run it there or from C#, pause it on a breakpoint, change
values and code, and let it go on. Everything on [TinyLang Core](../core/index.md) holds here too.

Install it as on [Getting started](../getting-started.md#unity).

<div class="placeholder">IMAGE PLACEHOLDER: a MonoBehaviour in the Inspector with a TinyUnityMethod and a TinyUnityCoroutine field</div>

## The fields

| Field | Core type | C# uses it with |
|---|---|---|
| `TinyUnityMethod<TLang, TIn, TOut>` | `TinyMethod` | `TOut Run(input, context)`, `bool TryRun(input, out output, context)` |
| `TinyUnityCoroutine<TLang, TIn, TOut>` | `TinyCoroutine` | `Run(input, owner, onEnd)`, `Stop()`, `IsRunning`, `Progress` |
| `TinyUnityObservable<TLang, TOut>` | `TinyObservable` | `OnChanged`, `Value`, `Recompute()` |
| `TinyUnityEvent<TLang, TOut>`, `TinyUnityEvent<TLang>` | `TinyEvent` | `Invoked`, `StartBroadcast(owner)`, `StopBroadcast()` |

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
public class Enemy : MonoBehaviour
{
    [SerializeField] TinyUnityMethod<GameplayLang, (float damage, bool critical), float> damageTaken;
    [SerializeField] TinyUnityCoroutine<GameplayLang, None, None> patrol;
    [SerializeField] TinyUnityObservable<GameplayLang, Color> tint;
    [SerializeField] TinyUnityEvent<GameplayLang, string> taunt;
    [SerializeField] Renderer body;
    float hp = 100;

    void OnEnable()
    {
        patrol.Run(default, this);                // the shared runner ticks it; destroying this stops it
        tint.OnChanged += ApplyTint;              // runs again when a linked state changes
        ApplyTint(tint.Value);
        taunt.Invoked += text => Debug.Log(text, this);
        taunt.StartBroadcast(this);
    }

    void OnDisable()
    {
        tint.OnChanged -= ApplyTint;
        taunt.StopBroadcast();
    }

    void ApplyTint(Color color) => body.material.color = color;

    public void Hit(float damage, bool critical) => hp -= damageTaken.Run((damage, critical), this);
}
```

(`using None = System.ValueTuple;` names the empty side.)

- **Signatures are tuples.** `(float damage, bool critical)` for several values, `float` for one, `None` for nothing.
  Up to 7 values a side. The tuple names show in the Inspector header's tooltip.
- **The script declares the same rows.** `in float damage`, `in bool critical`, `out float taken`, in that order and
  with those types (the names are free). Missing or mismatched rows are compile errors; the editor never writes rows
  for you. A new, empty field shows these errors until you write the rows.
- **Errors are logged, not thrown.** A compile or runtime error goes to the console with its line, and `Run` returns
  `default(TOut)`. The core types throw instead.
- **The owner** (`this`) ties a coroutine or event run to an object: see [Lifecycle](unilang.md#lifecycle).
- **One run per field.** A new `Run` restarts it. Variables keep their values between runs; `ResetAndRun` starts
  from the defaults.
- **The shared runner** ticks the waits that need time: see [The UniLang runner](unilang.md#the-unilang-runner).

A reusable signature can be a subclass: `[Serializable] public class DamageFormula : TinyUnityMethod<GameplayLang,
(float damage, bool critical), float> { }`. C# doesn't keep a subclass's tuple names, so its header shows the types only.

## In this part

- [The Editor](editor.md): the Inspector field, its buttons and editing, and [Debugging](debugging.md).
- [UniLang](unilang.md): the ready-made Unity language, the runner and the lifecycle of runs.
- [UniLang libraries](libraries.md): vectors, colors, transforms, time and the Unity shared states.
- [Example project](examples.md): the sample scenes of this repository.
- [Cheat sheet](cheatsheet.md): one Unity script per runtime object.
