[Home](../index.md) › **Unity TinyLang** · [Cheatsheets](cheatsheets.md)

# Unity TinyLang

The Unity layer turns the four [entry points](../tinylang/index.md#the-four-entry-points) into serialized fields
with an Inspector editor and debugger. You write the script in the Inspector, run it there or from C#, pause it on a
breakpoint, change values and code, and let it go on.

## Setup

| Folder | Assembly | What it holds |
|---|---|---|
| `Assets/TinyLang` | `Tiny.Compiler`, `Tiny.Runtime` | The engine-free core |
| `Assets/TinyLang-SharedState` | `Tiny.SharedState` | The engine-free shared state interfaces and their TinyLang registration |
| `Assets/TinyLang-Unity` | `Tiny.Unity`, `Tiny.Unity.Editor`, `Tiny.Unity.UI` | The fields, `UniLang`, the Unity libraries, the runner and the Inspector |
| `Assets/TinyLang-Unity-SharedState` | `Tiny.Unity.SharedState` | The state components and assets, UI bindings, `UniRef<T>` |

Reference `Tiny.Runtime` and `Tiny.Unity` from your assembly (and the shared state assemblies if you use them). Code
without an assembly definition sees them all.

### Pick a language

`UniLang` is the ready-made Unity language: the math basics, `Vector2` / `Vector3`, `Vector2Int` / `Vector3Int`,
`time` / `deltaTime`, `wait Frame()`, `Warning` and `Error`, and `log` to the Unity console. For anything more, derive
your own and add what its scripts need ([what each library adds](cheatsheets.md)):

<!-- check: csharp Assets/TinyLang-Unity/Tests/DocsUnityExamples.cs -->
```csharp
public class GameplayLang : UniLang
{
    protected override void Define(TinyLangBuilder b)
    {
        base.Define(b);                           // UniLang: math, vectors, int vectors, time, Warning / Error
        TinyLibrary_Unity.AddColor(b);
        TinyLibrary_Unity.AddQuaternion(b);
        TinyLibrary_Unity.AddTransform(b);        // needs vectors and quaternions
        TinyLibrary_Unity.AddCamera(b);           // needs vectors and colors
        TinyLibrary_Unity.AddRandom(b);
        TinySharedState.Add(b);                   // IBool, IInt, IFloat, IString, IEvent
        TinySharedState_Unity.Add(b);             // IVector2, IVector3, IColor
        b.AddClass<Renderer>();
        b.AddProperty("Color", (Renderer r) => r.material.color, (Renderer r, Color c) => r.material.color = c);
    }
}
```

Keep a language as small as its scripts allow; the [custom languages](../tinylang/custom-languages.md) page lists
everything a language can register. Derive from `UniLang` (not the bare `TinyLang`) so that `log`, destroyed objects
and Unity yield instructions work the Unity way.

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
        ApplyTint();
        taunt.Invoked += text => Debug.Log(text, this);
        taunt.StartBroadcast(this);
    }

    void OnDisable()
    {
        tint.OnChanged -= ApplyTint;
        taunt.StopBroadcast();
    }

    void ApplyTint() => body.material.color = tint.Value;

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
- **The owner** (`this`) ties a coroutine or event run to an object: destroyed stops it, a disabled Behaviour holds it
  until it is enabled again. Entering or leaving Play mode stops every run.
- **One run per field.** A new `Run` restarts it. Variables keep their values between runs; `ResetAndRun` starts
  from the defaults.
- **The shared runner** (`TinyRunner`, a hidden `DontDestroyOnLoad` object) ticks the waits that need time with
  `Time.deltaTime`. A script waiting on an event or a shared state costs nothing until it is woken.

A reusable signature can be a subclass: `[Serializable] public class DamageFormula : TinyUnityMethod<GameplayLang,
(float damage, bool critical), float> { }`. C# doesn't keep a subclass's tuple names, so its header shows the types only.

## The Inspector

<div class="placeholder">IMAGE PLACEHOLDER: a TinyUnityCoroutine field: header, command row, code box with line numbers, breakpoints, pointer and the value column</div>

**Header**: the field name, then `Language · Kind · signature` and a state mark: ✓ compiles, ❌ doesn't, ▶ runs (also
while waiting), yellow while paused. An Observable or Event also shows an eye with its listener count, and an Event
that isn't broadcasting says so.

**Command row**:

| Button | Does |
|---|---|
| ▶ / ❚❚ | Runs with the `in` rows' default values (from the pointer, if there is one) / pauses. On an Event it is `StartBroadcast`. |
| ⏭ | Runs one statement, then pauses (starts a paused run when nothing runs). A wait gets 0.1 s per step. |
| ■ | Stops the run; the values stay. |
| ↺ | Resets every variable to its default. |
| ↩ ↕ ⤓ ⌕ ⚙ | Word wrap, follow the pointer, keep play mode edits, find and replace, Preferences > TinyLang. |

A run started here behaves the same as one started from C#, with the field's object as owner.

**Code box**:

- The **gutter** holds breakpoints (click left of a line number), the line numbers and the pointer ▶. While paused,
  click or drag in the gutter to move the pointer; a running fork gets its own ▶, and a line whose fork still runs a
  hollow ▷.
- The **value column** on the right shows every variable's value on its declaration line: green while running,
  yellow while paused, and editable while paused. Waits show their progress bar (drag a `wait Seconds` bar to change
  the time left), `task` variables their state, collections an item count with a ▾ list.
- **`link` rows** get an object field at the end of their line. It accepts only objects of the declared type
  (components or assets implementing an interface too). A `link list<T>` row gets a ▾ list of object fields.
- **Errors and warnings** are underlined and listed under the box. Warnings don't stop a run. A `link` object whose
  line is gone (after a merge, for example) shows as a warning with select →, restore ⇑ and delete × buttons.
- **Live editing**: touching the code pauses a run; the code recompiles as you type, and Continue goes on in the new
  code. The pointer stays on the same statement, and variables keep their values when name and type still match.
  While the code doesn't compile, the run waits.

<div class="placeholder">IMAGE PLACEHOLDER: a paused run with forks: two ▶ pointers, hollow ▷ marks and progress bars in the value column</div>

**Editing**: Tab inserts a tab (blocks are tab-indented), Ctrl+Space completes names, Ctrl+F finds, Ctrl+H
replaces, F2 renames a variable, F12 goes to a declaration, Ctrl+K Ctrl+I shows info, Ctrl+K Ctrl+D formats,
Alt+↑ / Alt+↓ move lines, Ctrl+wheel changes the font size. Ctrl+Z undoes code edits word by word.

**Preferences > TinyLang**: font size, word wrap, view (Code, State: a table of variables, or Both), follow
pointer, keep play mode edits (writes the code and `link` objects changed in Play mode back to the scene objects when
Play mode ends), and the shortcuts.

**What is saved** with the field: the code (rows included), the `link` objects, the box height and the breakpoints.
Pointers and values are not saved.

## Shared states in the scene

The [shared states](../tinylang/libraries.md#shared-state) are how scripts read and drive the game. In Unity they
are components (`BoolState`, `FloatState`... on a GameObject), assets (Create > Shared State > Global Bool...), or UI
controls used directly (`ToggleState`, `SliderState`, `DropdownState`, `TextState`, `ButtonEvent`). Drag one onto a
`link` row's object field. See the [Unity shared states](cheatsheets.md#unity-shared-states).

## Showing code at runtime

`Tiny.UI.TinyScriptView` (assembly `Tiny.Unity.UI`) shows a field's code, highlighted and with line numbers, in a
uGUI `ScrollRect`, also in a build: set its `Script` to the field. The [Tiny Samples](../examples/index.md#tiny-samples) sidebar uses it.
