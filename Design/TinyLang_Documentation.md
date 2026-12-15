# TinyLang redesign

Status: implemented; the language part revised 2026-12-09 (collections, pairs, `for … in`, multi-line statements and strings; the decided [OPEN] items now say what was decided; `Assets/TinyLang/Compiler/DECISIONS.md` has the details). Earlier: draft, revised 2026-11-24 (tenth review: mockup PNGs linked into the text, section 6 updated, section 7 rewritten for the from-scratch rewrite; ninth review: warnings and orphans in the error panel with Select / Restore / Delete, gutter ▶ also while paused, `▷` for running forks; eighth review: error panel, one pointer per level; seventh review: `fork` replaces `run`, control flow and expressions in section 2, new example in 5.4). Open questions are marked **[OPEN]**.

## 1. Goal

TinyLang is no longer about speed. Bulk numeric work (for example deforming mesh vertices) belongs in compute shaders. TinyLang's job is **live iteration**: small pieces of "setting-like" game logic that you can read, pause, edit and resume in the Inspector while the game is running.

What changes compared to today's `TinyScript`:

| Today | Redesign |
|---|---|
| Everything is a `float` | Static types: `float`, `int`, `bool`, `string`, `Vector2`, `Vector3`, `task`, whitelisted interfaces and `UnityEngine.Object` types |
| Global `LibraryManager` with enum-based libraries | A per-language class (`MyTinyLang : TinyLang`) that whitelists types, functions and globals |
| `permanentVariables` string array, read/write by name | Typed entry points (`TinyMethod`, `TinyCoroutine`) with tuple inputs and outputs and editable `in`/`out` defaults |
| Runs to completion in one call | A `TinyMethod` runs to completion in one call. Only a `TinyCoroutine` runs over time: it can wait between statements, and can be paused, edited and resumed |
| No object references | A `link Type name` row declares an inline Object field in the Inspector |

## 2. Language definition: `TinyLang`

You derive from an abstract `TinyLang` class and declare what scripts may touch. Nothing is reflected automatically. Only whitelisted members are visible, which keeps scripts safe and the editor's autocomplete small.

```csharp
public class CombatLang : TinyLang
{
    protected override void Define(TinyLangBuilder b)
    {
        TinyLibrary.AddMathBasics(b);                 // Abs Min Max Clamp Sin Lerp Remap PI ...
        TinyLibrary_Unity.AddVectors(b);              // Vector2 / Vector3 value types, v.x v.y v.z, vector math
        TinyLibrary_Unity.AddUnityTime(b);            // time, deltaTime, fixedDeltaTime, unscaledDeltaTime
        TinyLibrary_Unity.AddLogging(b);              // Warning, Error (plain output is the log statement)
        b.AddInterface<IStats>();                     // an opaque handle
        b.AddFunction("Attack", (IStats s) => s.Attack);
        b.AddFunction("Armor",  (IStats s) => s.Armor);
        b.AddFunction("Push",   (IStats s, Vector2 force) => s.Push(force));
    }
}
```

- Registration uses typed lambdas, so there is no runtime reflection or codegen and it is IL2CPP safe.
- A bare `TinyLang` has no functions, only operators. Function sets are opt-in: `TinyLibrary.AddMathBasics` (`Abs Sign Min Max Clamp Clamp01 Round Floor Ceil Sin Cos Tan Pow Sqrt Lerp Remap`, `PI`, `Deg2Rad` and `Rad2Deg`), `TinyLibrary_Unity.AddVectors` (with the explicit casts `(Vector2) v3` and `(Vector3) v2`), `TinyLibrary_Unity.AddIntVectors` (`Vector2Int` / `Vector3Int`, implicit to the float vectors, back with `(Vector2Int) v`, `Round`, `Floor` or `Ceil`), `TinyLibrary_Unity.AddUnityTime` (`time`, `deltaTime`, `fixedDeltaTime`, `unscaledDeltaTime`) and `TinyLibrary_Unity.AddLogging` (`Warning`, `Error`; plain output is the `log` statement). `UniLang` is the ready-made Unity language with all four. `TinyLibrary_Unity.AddColor` and `AddQuaternion` register `Color` and `Quaternion` like the vectors (`(1, 0.5, 0)`; `Euler((0, 90, 0))`). `AddTransform` and `AddCamera` register `Transform` / `Camera` (usable in `link` rows) and their common members (`t.Position = p`, `t.LookAt(target)`, `c.ScreenToWorldPoint(p)`...). Raw fields are lowercase (`v.x`, `c.r`), other members PascalCase (`v.Normalized`, `v.Magnitude`, `t.Scale`); functions of two or more values stay global, like Unity's statics (`Distance(a, b)`, `Lerp`, `MoveTowards`, `Slerp`, `Euler`).
- **Functions, properties and methods, all registered.** A script calls only what the language registered: functions (`Flash(alarm, 3)`), properties (`v.x`, `v.x = 10`) and methods (`t.LookAt(p)`). A member is a function whose first argument is the object: `b.AddProperty("x", (Vector2 v) => v.x, (Vector2 v, float x) => { v.x = x; return v; })` (a struct's setter returns the changed copy; a class's is an `Action`), `b.AddMethod("LookAt", (Transform t, Vector3 p) => t.LookAt(p))`. Nothing is reflected, so a C# refactor only changes the registration.
  - Setting a property of a value type (`v.x = 10`, also `+=` and `++`) changes a copy and stores it back, so the object must be a variable or row: `GetDir().x = 1` is a compile error. A reference type's property can be set on any expression (`mainCamera.FieldOfView = 60`).
  - There are no methods that change a value type in place: `v.Normalized` gives a new vector.
- **Collections** are built in: `list<T>`, `set<T>` and `map<K, V>` (lowercase, like `int`; any storable type can be an item, collections too). One literal form for all three, typed from its target and marked as a heap allocation (see below): `alloc [1, 2, 3]` for a list or set, `alloc ["a": 1, "b": 2]` for a map, `alloc []` for an empty one, or `reuse [1, 2, 3]` to refill the collection the variable already holds. They are references like in C# (assignment shares, `==` compares identity) and are C#'s own `List<T>`, `HashSet<T>` and `Dictionary<K, V>` at run time, so `in` / `out` rows and registered functions pass them across directly. Reads: `list[i]`, `map[key]`, `.Count`; methods: list `Add Reset AddAll Insert RemoveAt Remove Clear Contains IndexOf`, set `Add Reset AddAll Remove Contains Clear`, map `Add Merge Reset AddAll MergeAll ContainsKey Remove Clear`. `Add`, `Merge` and `Reset` take their items one by one, as many as given and at least one (`a.Add(1, 2, 3)`, `a.Reset(4, 5)`, `m.Add("c": 3, "d": 4)`), so no collection is made for them; `Reset` clears first, and with nothing to add write `Clear()`. A whole collection goes in with `a.AddAll(b)` or `m.MergeAll(other)`. A map changes, adds and merges in three separate ways: `m[k] = v` only changes a key that is there; `m.Add("c": 3, "d": 4)` or `m.AddAll(other)` only adds (all or nothing); `m.Merge("c": 3)` or `m.MergeAll(other)` adds or overwrites. An index out of range, a missing key or a key added twice is a runtime error.
- **Pairs:** `pair<K, V>` is a built-in read-only value type with `.key` and `.value`, written only `key: value` (`pair<string, int> p = "a": 1`; there is no `(a, b)` or `pair(a, b)` form). The colon binds loosest, so `c ? ("a": 1) : ("b": 2)` needs the parentheses. A `["a": 1]` literal is a list or set of pairs when its target is one.
- **Strings:** `"..."` with the escapes `\" \\ \n \t \r \0`; a string can span lines (see the statements below).
- **Heap allocations are marked** (2026-12-15). Everything a script itself makes on the heap is written with `alloc`, or it is a compile error: collection literals (`[]` too), class objects built from `(a, b)` and string building (`+` with a string, `s += …`, `log` of a value that is not a string). One `alloc` covers the whole expression after it: `log alloc "hp: " + hp`. Plain string literals, passing strings around and value types (`Vector2 v = (1, 2)`) need nothing, and neither does what a C# function does inside. `reuse` is for the value of `=` or of a declaration of a variable: `list<int> a = reuse [1, 2, 3]` clears and refills the collection `a` holds (a new one while it holds none), and `Box b = reuse (1, 2)` calls the reset the class registered with its constructor (`.Constructor((float w, float h) => new Box(w, h), (Box b, float w, float h) => b.Set(w, h))`; without one it is a compile error). A string can\x27t be reused. C# functions that take any number of values are registered with a `ReadOnlySpan<T>` parameter (`b.AddFunction("Largest", (ReadOnlySpan<float> v) => …)`, also after one fixed parameter): the call fills a buffer it keeps, so it allocates nothing.
- Vector literals need no `new`: a bracketed, comma-separated list is typed from its target. `Vector2 v = (5, 5.25)` and `Vector3 p = (1, 2, 3)`. `(5)` stays an ordinary bracketed number. Vectors are not built in: any value type registered with a constructor (`b.AddValueType<Color>().Constructor((float r, float g, float b) => new Color(r, g, b))`) gets literals the same way; `TinyLibrary_Unity.AddVectors` registers Vector2 / Vector3 like that.
- **Statements:** declarations (`int count = 10`, or `int total += gain`: a compound operator in a declaration works on the value the variable keeps from its last time in scope, or the last run, `default(T)` at first; `int n = n + 1` reads it the same way), assignments (`=`, `+=`, `-=`, `*=`, `/=`, `^=`), `log value` (the value as text, to the language's `Log(string)`: the Unity console in `UniLang`), increment and decrement (`count++`, `count--`, on `int` and `float` variables only), function calls, waits (5.1), `fork` (5.4), and control flow:
  - `if (…)` / `else if (…)` / `else`
  - `while (…)`, and `loop`, which is `while (true)`
  - `for (int i = 1; i <= n; i++)`, C-style, with the loop variable scoped to the loop.
  - `for (int x in list)` goes over a list's or set's items, `for (string k in map)` over a map's keys and `for (pair<string, int> p in map)` over its pairs. Two shorthands still declare one variable, the pair: `for (pair<string k, int v> p in map)` and `for (string k, int v in map)`, where `k` and `v` are read-only names for its key and value. The loop goes over a copy taken when it starts; changing the looped collection itself in the body is a compile error.
  - **Blocks are indented, with tabs** (like Python, no braces). The body of an `if`, `else`, `while`, `loop`, `for` or `fork` is the lines under it, indented one tab more; the block ends at the first line indented less. Indentation must be tabs only: a line that starts with spaces is a compile error. Blank and comment-only lines don't end a block. Comments are `// …` to the end of the line or `/* … */`, which nest, may sit mid-line and may span lines without affecting indentation. A block can't be empty; a line holding only `;` is an empty body. The Inspector draws a tab 2 characters wide, and the Tab key inserts a tab.
  - **A statement can go on over several lines.** Its next lines are indented exactly one tab deeper than its first line, all at that level; no other depth is allowed, inside brackets either, so code keeps one look. Under a line that opens a block, a deeper line is the block, except inside that line's still open `(` (`if (a &` / `\tb)` / `\tbody`). A string literal can go on over lines the same way: the line break is part of the text, the indenting tabs are not. In the editor a statement's breakpoint, pointer and value are on its first line.

    ```
    instruction.Value = alloc "Run to the blue marker in " +
    	runLimit + " seconds"
    ```
  - **Several results:** a C# function returning a tuple (`b.AddFunction("SmoothDamp", (Vector3 c, Vector3 t, Vector3 v, float time) => (next, v))`, 2 to 7 values) gives them all at once, and a script takes them apart at once into existing variables, settable properties or items: `(self.Position, velocity) = SmoothDamp(current, goal, velocity, 0.3)`. Each place gets its value like a plain `=` (int converts to float), left to right. A tuple is never stored: there are no tuple variables or types to write, using such a call anywhere else, or with another count of places, is a compile error. This is TinyLang's way for C# `ref` / `out` parameters: register a lambda that returns them.
  - `x++` / `x--` are statements of their own (like `x += 1`), postfix only; they have no value, so `y = x++` is an error.
  - `return` ends the whole run at once, also from inside a loop or a `fork` block; running forks stop and every variable, `out` rows included, keeps its current value. Nothing can follow it on its line.
  - `break` leaves the innermost loop (`while`, `loop`, `for`, `for … in`); `continue` ends its round (a `for` runs its step, then the condition is checked again). Outside a loop they are compile errors, and they can't leave a `fork` block (use `stop fork`).
  - One-line `if`: only `break`, `continue` or `return` can stand on the line of an `if`, `else if` or `else`: `if (done) break`. Any other statement goes in an indented block.

  ```
  for (int i = 1; i <= n; i++)
  	if (i % 2 == 0)
  		evens++
  	else
  		odds++
  ```
- **Expressions:** arithmetic `+ - * / %` and power `^` (binds tighter than `* / %`, right-associative, unary minus binds tighter still: `-2^2` is 4; int `^` int is an int, so `2^-1` is 0 like `1/2`, while `2^-1.0` is 0.5), casts `(int) x` (truncates), `(float) x` and `(T) x` for casts a language registers with `b.AddCast` (bind like unary minus; `float → int` is never implicit), comparison `== != < <= > >=`, logic `&` `|` `!` on `bool` (`&` and `|` short-circuit like C#'s `&&` / `||`, which TinyLang doesn't accept: one form only; there are no bitwise operations), and the conditional `c ? a : b`. `+` with a `string` on either side concatenates and converts the other side to text (`alloc "Wave " + wave`: it builds a new string). Library functions (opt-in, see section 2) include `Min`, `Max`, `Clamp`, `Abs`, `Round(x)` / `Floor(x)` / `Ceil(x)` (to `int`), `Round(x, digits)`, `Sin`, `Lerp` and `Remap`.
- **Scoping:** using a variable before its declaration is a compile error, and so is declaring a variable with the same name as a global (e.g. `link ITimeSetting time` when the language defines `time`). Variables declared inside an `if`, loop or `fork` body are **block-scoped**: they are not visible after the block, and they keep their value when the block is entered again (each loop iteration, and the next run): only an explicit `= value` (or Reset) resets a variable. Shadowing an outer variable inside a block is also a compile error, so a name always means one variable.
- **Globals are read-only.** Writable globals (shared game state) may come later.
- **One shared instance per language type** (`TinyLang.Get<T>()`), built on first use.

## 3. Entry points

Two concrete `[Serializable]` generic classes (not abstract), so Unity can serialize them as fields:

| Class | Runs | Waits and `fork` |
|---|---|---|
| `TinyMethod<TLang, TIn, TOut>` | to completion in one call | compile error |
| `TinyCoroutine<TLang, TIn, TOut>` | over frames, can be paused, stepped and edited (section 5) | allowed |
| `TinyObservable<TLang, TOut>` | to completion, again whenever an IChanging link changes while observed | compile error |
| `TinyEvent<TLang, TOut>`, `TinyEvent<TLang>` | over frames while broadcasting (StartBroadcast), starting its main code over after each pass | allowed |

The Unity fields are `TinyUnityMethod`, `TinyUnityCoroutine`, `TinyUnityObservable` and `TinyUnityEvent`, each wrapping the core type.

**Observables and events** have no inputs; their `out` rows are what they give C#. Neither is a shared state: scripts still talk only through shared states, and C# forwards a value where needed (`isOpen.OnChanged += () => doorState.Value = isOpen.Value;`).

```csharp
[SerializeField] TinyUnityObservable<UniLang, bool> isOpen;      // link IBool a ... out bool open = a | b
[SerializeField] TinyUnityEvent<UniLang, (float out1, bool out2)> trigger;
[SerializeField] TinyUnityEvent<UniLang> ping;

isOpen.OnChanged += () => door.SetActive(isOpen.Value);
bool open = isOpen.Value;  isOpen.Recompute();
trigger.Invoked += o => Debug.Log(o.out1);
ping.Invoked += OnPing;                                           // void OnPing()
trigger.StartBroadcast(this);                                     // e.g. in Awake; nothing runs before
```

- **Observable.** Pure: a wait, a `fork`, or changing a link (setting its value or a property, calling a method that returns nothing on it) is a compile error. While something listens to `OnChanged` it listens to its IChanging links and runs again at once when one changes; `OnChanged` fires only when the value changed (any tuple element). The first listener makes it run once, so the cached value is fresh; after the last one leaves it stops listening. `Value` is the cached value while observed, otherwise it runs. `Recompute()` always runs. Links that can't tell when they change are read on every run but don't trigger one. Two links that change in one action run it twice.
- **Event.** Nothing runs until C# calls `StartBroadcast()`. While broadcasting, the main code starts over after each full pass, so every way through the main code must wait (a wait outside forks; `wait Frame()` makes a per-frame loop), and a pass ends only when its forks have: each fork needs a task variable that its block waits for (`wait all t`) or stops before it ends. These are compile errors, nothing is waited for implicitly. `StopBroadcast()` lets the current pass (and its forks) finish; `Stop()` ends it at once. In the Inspector, ▶ is `StartBroadcast()` with the field's object as owner (breakpoints pause it) and ■ is `Stop()`. A pass that never ends (`task t = fork loop …` then `wait t`) is a timer that keeps going until stopped. `invoke` (a keyword, only in a TinyEvent) raises `Invoked` with the current `out` values, from the main code or a fork. Listeners neither start nor stop it: the code reads their count as the read-only int `subscribers` (only in events), so `wait until subscribers > 0` pauses it without polling. `IsRunning` tells whether a run goes, `IsBroadcasting` whether it will start over. In the Inspector, an Observable's or Event's header ends with an eye and its listener count (`ListenerCount`), an Event that isn't broadcasting dimmed with "Not broadcasting". A wait that is over at once can't freeze the game: after 10 000 statements without a wait it yields to the next frame.

The compiler enforces the split: a `wait Seconds` / `wait Frame` / `wait until`, a `fork`, or a call to a blocking C# coroutine inside a `TinyMethod` is a compile error (`✕`). So the C# type alone tells the caller whether a call returns at once.

**Inputs and outputs are tuples.** `TIn` and `TOut` are each one type:

| Shape | Type | Example |
|---|---|---|
| several values | a tuple, names optional | `(string name, int count)` |
| one value | the plain type, no name | `int` |
| nothing | the non-generic `ValueTuple`, optionally aliased `using None = System.ValueTuple;` | `ValueTuple` |

```csharp
using None = System.ValueTuple;

public class EnemyCombat : MonoBehaviour
{
    public TinyMethod<CombatLang, (string name, int count), (bool success, int result)> check;
    public TinyMethod<CombatLang, int, bool> isEven;
    public TinyMethod<CombatLang, (Vector2 dir, bool crit), float> damageFormula;
    public TinyMethod<CombatLang, (string name, int count), None> log;      // an action
    public TinyMethod<CombatLang, None, (string name, int count)> getter;   // no parameters
    public TinyCoroutine<LevelLang, IDoor, None> openSequence;

    void OnHit(Vector2 dir, bool crit)
    {
        (bool success, int result) = check.Run(("aaa", 10));
        bool b = isEven.Run(4);
        float dmg = damageFormula.Run((dir, crit));
        log.Run(("wave", 3));
        var (name, count) = getter.Run(default);
    }

    void OnTrigger(IDoor door) => openSequence.Run(door);                 // over frames (5.2)
}
```

- **`Run`** is the only call. A `TinyMethod` returns `TOut`. A `TinyCoroutine` returns a run handle, and the outputs are read from the handle when it is done (5.2).
- **Signature rows take their names from the field.** The C# compiler stores tuple element names in a `TupleElementNamesAttribute` on the field. The header shows the signature with these names. The editor never writes rows into the code: the script declares its own rows, matched by order, not by name, so it can name them freely.
- **No `[InOut]`.** A reference type (a `List`, an `IStats`) is shared, so the script can mutate it anyway. A value type that should be changed is passed in and returned in `TOut`.
- **Packing.** The runtime packs and unpacks tuples through `ITuple`, or through a cached converter per tuple type. This costs a little per call, which is accepted because speed is not a goal (section 1).
- **Loose typing is accepted.** C# can't constrain `TIn` / `TOut` to "a tuple or a single value". Any type that is not a `ValueTuple` is treated as one value. Tuples nest after 7 elements, so more than 7 inputs or outputs are reported as an Inspector error.
- Inline definition: use the generic type directly as a field, like above.
- Reusable definition: subclass to lock the signature and the rules, then reuse it in many places:
  `[Serializable] public class DamageFormula : TinyMethod<CombatLang, (Vector2 dir, bool crit), float> { }`
  C# doesn't keep a subclass's tuple names, so its rows get default names (`in1`, `out1`, …) and are renamed in the Inspector.

**Rejected alternatives.**

- *One type with `Invoke` / `RunCoroutine` chosen by the caller:* waits under `Invoke` had no good meaning (skip, warn, stop at `wait until`?). A separate coroutine class makes it a compile error instead.
- *A generated family, `TinyAction<TLang, TIn1…>` / `TinyFunction<…, TOut1>` / `TinyFunction2/3` with `out` parameters:* about 40 generated classes, a number suffix to separate inputs from outputs, and no parameter names in the Inspector. Tuples need two classes and carry the names.
- *A delegate type plus a source generator, or marker types (`In<…>`, `Out<…>`) plus a generator:* a build-time generator and IL2CPP risk for nicer syntax.
- *Every parameter `ref`, or an args struct per signature:* unclear which values are results, or one extra type for each signature.

## 4. Inspector layout, signature rows and references

### 4.1 Field layout

- **Foldout header.** The field label, then gray text showing the language, the kind and the short signature, and one state icon at the end of the line: `CombatLang · Method · float → Vector3 · ✅`, `LevelLang · Coroutine · (...) → void · ▶️`. A side with one value shows its type, with several `(...)`, with none `void`; when both sides have none the signature is left out (`CombatLang · Method · ✅`). Hovering shows the language, then one line per signature row as the code writes it, with the C# tuple name when there is one (`in Vector2 hitDir`, `in bool isCrit`, `out float`). It does not show the C# type name. The icon stays visible when the foldout is collapsed:
  - `✅` the code compiles and nothing is running (never run, finished or stopped all look the same)
  - `▶️` running (including while waiting, since a wait is part of running)
  - `⏸` paused
  - `❌` the code does not compile. This wins over `⏸`, so a paused run with broken code shows `❌`.
- **Control bar**, always visible, even when nothing is running. There is no separate "Test Run" row. Play, Pause and Step look like Unity's own toolbar buttons: one joined group of narrow buttons with the editor's built-in icons. The arrow is always shown: `→ string label, int total` with no inputs, `string name, int count →` with no outputs.
  - `▶` / `❚❚` Play / Pause, one button. Play runs with the `in` default values: from the pointer when there is one (a paused run, or a pointer set by clicking a line number), otherwise from the top. While a run goes it shows Pause. Play works for both classes: the editor run of a `TinyMethod` can still be paused and stepped statement by statement, it just never waits. A `Run` from game code of a `TinyMethod` always runs to completion.
  - `■` Stop: ends the run and clears the pointers. The values stay.
  - `⏭` Step: executes exactly one statement, then pauses. If nothing is running, it starts a run and stops before the first statement.
  - `↺` Reset, a little apart from the group: stops the run, clears the pointers, and puts every variable back to its default (the field's `Reset()`).
- **No status row.** The run state (stopped, running, paused) is shown only by the control buttons, for example a pressed Stop while running and a pressed ⏸ while paused. The current statement is marked by the pointer in the gutter, which is always `▶`, also while paused. The gutter shows *where* the run is, and the buttons and header glyph show *what state* it is in.
- **Waiting is running, not paused.** While a statement waits, the header glyph and the control bar show ▶ (running). Only ❚❚ means paused.
- **Wait progress.** `wait Seconds` shows a progress bar with progress text in the value column (`1.2 / 2 s`). While paused, you can drag the bar to change the remaining time. `wait until cond` has no progress, so it shows the condition's current value (`false`), read-only. `wait Frame()` shows nothing.
- **Compile errors** are shown by a wavy red underline on the offending code, the `✕` in the header, and an **error panel** below the code box that lists each error with its line number, colored by severity with no icon prefix (`Line 2: 'bonus' is used before it is declared`). The same panel lists **warnings** in amber, for example an orphaned `link`, which has its own Select `→` / Restore `⇑` / Delete `×` buttons in its row (4.4). Warnings don't stop the code from running. The panel appears only when there is at least one error or warning. There is no hover tooltip and no gutter marker, because a dot there reads as a breakpoint. An error with no token to underline (e.g. a missing `)` at the end of a line) gets a short squiggle after the last character. Errors in `in` default values are underlined the same way.
- **One box, one text.** The `in` / `out` rows are lines of the code, saved with it and edited like any other line. There are no section titles ("signature", "code", "orphaned").
- **Line numbers** start at the first line of the code (1), rows included. Orphan entries have no numbers and no reorder handle.

![TinyMethod before a run](mockups/slice1.png)
*Before a run: a `TinyMethod` with `in`/`out` rows, a `link` row and the control bar (`mockups/slice1.png`).*

![TinyCoroutine running](mockups/slice2.png)
*Running: the gutter ▶ on a `wait Seconds` line with its progress bar (`mockups/slice2.png`).*

![Compile errors and an orphan warning](mockups/slice4.png)
*Errors: wavy underlines, `✕` in the header, and the error panel with an orphaned `link` warning and its Select / Restore / Delete buttons (4.4) (`mockups/slice4.png`).*

### 4.2 Signature rows (`in` / `out`)

One row per element of `TIn` and `TOut`. A row is a line of the code, like any other line:

```
in Vector2 hitDir = (1, 0)
link IStats target                (inline Object field)
damage = Attack(target) * hitDir.x
out float damage = 0               → 42.5
```

- **Anywhere in the code.** A row may stand on any line that is not inside a block (no indentation), before or after code lines. The row declares its variable, like `float x = 0` does: lines below it can use it, a line above it can't (it isn't declared yet). `in` / `out` only go on that declaration line; later lines use the name alone. The `in` rows must be in the order of the C# inputs and the `out` rows in the order of the C# outputs; the two sides may be mixed. A row's **type** must match the C# signature at its position, and the number of rows must match; otherwise it is a compile error.
- **Written by hand.** The editor never adds or rewrites rows. A new field's code, or code whose rows don't match the C# signature (also after a signature change), shows the signature compile error until it is edited.
- The value is the **default**. It is used only when the field is invoked from the editor ▶. A call from C# always passes real arguments. For `out`, the value is the start value of the result variable.
- **A row runs where it stands.** Its line is a step of the run like any other line, so ⏭ Step stops on it. When its line runs, an `in` row gets its input (passed in when the run started) and an `out` row its value.
- `in` default values must be literals (`3`, `true`, `(1, 2)`). They cannot reference other variables, so they can always be evaluated in the editor.
- An `out` row may also **compute** its value: `out float result = Max(0, attack * 1.5 * m - armor)`. The row's line computes it when the run gets there, so it can use the inputs given above it and every variable declared above it. Later lines may still change it.
- During and after a run, the value column of the `out` row shows the current result in the runtime color (4.5). It does **not** overwrite the serialized default.
- An `in` row of a reference type (`in IStats target`) has no default and no Inspector object: it gets its value only from C#. Without one it is none.
- `ValueTuple` (`None`) gives no rows on that side, so an action has no `out` row. A coroutine's outputs are read from its run handle (5.2).

### 4.3 Object references in code (`link`)

`link ILight lamp` written in the code is the object used **at runtime**. It is a row like `in` / `out`: it has no value (`= ...` is an error), stands only at the top level, and the code can't assign it. The editor draws an Object field inline at the end of that line. Healthy references have no extra buttons, and you clear one with the Object field's "None".

- Values are stored in a serialized dictionary keyed by variable name: `name → UnityEngine.Object`.
- `link list<ILight> lamps`, `link set<ILight>` and `link map<string, ILight>` (keys string, int or an enum) hold several objects. Their cell shows the item count and a ▾ dropdown that lists an object field per item (a Map's key in front of it). The code can read them, not change them.
- The declared type must be a whitelisted interface or `UnityEngine.Object` type. The Object field only accepts matching objects.
- **Renames keep the reference.** On each recompile the old and new reference lists are compared. A reference with the same name is kept. When one name disappears and a new one of the same type appears at the same position, it counts as a rename, and the dictionary key moves with it.
- **Deleting a reference line** removes its entry, recorded with Unity's Undo, so Ctrl+Z restores both the line and the object.
- A nameless inline form (an object picked inside an expression) is **out of scope for now**.
- **[OPEN]** A field on a prefab or ScriptableObject cannot reference scene objects (the normal Unity rule). The field should show the same warning Unity does.

### 4.4 Orphaned references

You should not be able to create orphans through the normal editor workflow. They only appear after something unusual, such as a merge, an edit to the asset file or code changed from outside the drawer. Then a dictionary entry has no matching line.

- Orphans are shown as **warnings** in the error panel (4.1), with the stored object and three buttons: `Orphaned link 'oldWeapon' (Rusty_Sword): no line declares it  [→] [⇑] [×]`.
  - See the error panel mockup in 4.1 (`mockups/slice4.png`).
  - **Select `→`** pings and selects the stored object in the Hierarchy or Project window.
  - **Restore `⇑`** inserts `link IWeapon oldWeapon` as the first code line, which turns it back into a healthy reference.
  - **Delete `×`** removes the stored entry (with Undo).

### 4.5 Inline value column

Every code line that declares a variable, and every `in`/`out` row, has a field in a right-hand column, aligned so long lines don't push it around. Vectors are compact (`(1, 0, 4.5)`) and expand into x/y/z only while being edited. The field shows one of four things:

| State | When | Example | Shows |
|---|---|---|---|
| **Default** | not declared yet, and the initializer is a constant | `int i = 10`, `Vector3 v = (1, 2, 3)`, `string s = "Test"`, `float f` | `10`, `(1, 2, 3)`, `Test`, `0` |
| **Setting** | a `link` row | `link ILight lamp` | the stored Object field |
| **"-"** | not declared yet, and the initializer needs evaluation | `float t = time * 10` | `-` |
| **Runtime** | the declaration has executed in the current run | any | the live value |

- "Not declared yet" means: nothing is running, or the declaration line is below the pointer. It is a **display** state only. Internally the variable still holds `default(T)`, so the "no unset value" rule still holds.
- **Runtime values use a different color** from default and setting values, so you can see at a glance which lines have executed: green while running, yellow while paused (the values are editable then). Rows that have not run yet keep the neutral color.
- Value fields are **never disabled**: before, during and after a run, declared or not, a field shows what the variable holds and can be edited.
- A script instance **keeps its values from run to run**: only an explicit `= value` in the code or `↺` Reset resets them. `in` variables are always overwritten by the caller, and an `out` row without a value keeps its value like any other variable. A shared instance shares its state.
- Pointers and values are not saved: they are lost on recompile, domain reload or restart. The code, the `link` objects, the shown line count and the breakpoints are saved.

## 5. Running over time: waits, pausing, live editing

### 5.1 Waiting

Only as a whole statement, and only in a `TinyCoroutine`. In a `TinyMethod` a wait is a compile error (section 3):

```
wait Seconds(2)
wait Frame()
wait t                             // a task ends
wait all a, b
wait any tasks
wait until IsOpen(door)
wait until all a, b                // a & b
wait until any a, b                // a | b
wait until change x                // x changes
wait until change all a, b         // each has changed at least once
wait until change any a, b         // the first change of any of them
wait Spawn(left, grunt, 10, 0.5)   // a C# coroutine
```

- Every pause starts with the `wait` keyword, and nothing else pauses. `wait` takes a task, `all <tasks>`, `any <tasks>`, `until <condition>`, `until all / any <conditions>`, `until change <object>`, `until change all / any <objects>`, or a call of a function that waits: `Seconds`, `Frame` and every C# coroutine the language registers (for example `Changed(state)` and `Raised(event)`). Calling such a function without `wait` is a compile error.
- Several tasks, conditions or objects need `all` or `any`: `wait a, b`, `wait until a, b` and `wait until change a, b` are compile errors. `until`, `all`, `any` and `change` are keywords only in a wait, so they stay usable as names elsewhere.
- `wait until change x` takes any value. An `IChanging` object changes at its `OnChanged`, without ticking; any other value is read again every frame and has changed when it differs from its value at the start of the wait (a collection by its items).
- Every expression runs atomically. Waits happen only **between** statements, so the value stack is always empty at a wait point.
- There are no user-defined functions, so there is no call stack. The full execution state is just **pointer (a statement, possibly inside nested blocks) + variable values + current wait**. Loops add no hidden state: a `for` loop's counter is an ordinary variable, and a `while` loop re-checks its condition each time.
- The pointer can stop on a loop or `if` header: evaluating its condition counts as one statement for `⏭` Step.
- A loop without a wait can't freeze the game: a `TinyMethod` run stops with an error after 100 000 statements ("Is there an endless loop?"), and a coroutine yields to the next frame after 10 000 statements without a wait.
- `wait Seconds` counts scaled time and freezes while paused.
- `wait until` checks its condition when the statement runs, then once per frame. Event-style waits may come later.

### 5.2 Runner and API

A single hidden `TinyRunner` MonoBehaviour (created on demand, `DontDestroyOnLoad`) ticks all active coroutine runs once per frame.

```csharp
TinyCoroutine<LevelLang, IDoor, None> r = openSequence.Run(door);  // pointer to the start, start running (values kept; ResetAndRun resets them)
yield return r;                       // the coroutine itself can be yielded from a Unity coroutine
bool running = r.IsRunning;  bool paused = r.IsPaused;  float done = r.Progress;
r.Pause();  r.Continue();  r.Stop();
r.ProgressChanged += p => bar.fill = p;   // at most once per tick, after it; 1 when the run finishes

TinyCoroutine<LevelLang, ILight, float> f = fadeOut.Run(lamp);
if (f.IsDone) Debug.Log(f.Result);
```

- `Run` while a run is in progress restarts from the beginning. There is no queuing. `RunDebug` instead plays on from an existing pointer (a paused run, or one set in the Inspector) with the new inputs. `Reset()` puts every variable back to default; `ResetAndRun(...)` resets, then runs.
- Each script instance is its run: there is no separate run handle. A new `Run` stops the current one and resets only the control state (pointers, tasks, status, error, progress); the variables keep their values. Each field instance has its own pointer and state. The same subclass used on two GameObjects runs independently.
- Reading the outputs before the run is done throws, the same way as reading a result that doesn't exist yet. There is no `onFinished` callback: `yield return` plus `ProgressChanged` cover it for now.
- A `TinyMethod` has no runner state. The inline values show its last `Run`.
- Running several copies of one field in parallel is **later** (inside a script, use tasks, 5.4).
- A destroyed owner stops the run; a disabled one holds it without ticking until it is enabled again.

### 5.3 Live editing

Editing is only possible while **paused**. Touching the code (typing, moving the pointer, editing a value) pauses the run automatically.

While paused you can:

1. Edit the code. It recompiles as you type.
2. Edit variable values in the inline value column (4.5). There is no separate State table.
3. Drag the pointer to another statement.

On recompile:

- The pointer stays on the **same statement**, matched by line text and position. If that statement was deleted, it moves to the next surviving statement.
- Existing variables keep their values if name and type still match.
- A new variable gets its declared initial value, or `default(T)`. There is no "unset" state anywhere.
- A variable whose type changed is reset to its new initial value.
- **Inside a loop**, the pointer stays at the same statement in the same iteration. Loop counters are ordinary variables, so they keep their values, and the loop continues with the edited code. If the edit removes the loop or `if` around the pointer, the pointer moves to its statement, if it survived, or else to the next surviving statement after the old block. Block variables that are no longer in scope are dropped. **[OPEN]** whether that fallback is good enough, or whether removing the enclosing block should move the pointer to the next statement after the block.
- **Continue** and **Step** are disabled while the code does not compile. **Stop** always works.

A new variable declared *above* the pointer gets its initializer evaluated during the recompile, or `default(T)` if that fails.

![TinyCoroutine paused](mockups/slice3.png)
*Paused: ❚❚ highlighted, the pointer still ▶, and editable values in the value column (`mockups/slice3.png`).*

### 5.4 Parallel tasks

A script can start work that runs next to the main flow. Parallelism is always explicit: a coroutine call **without** `fork` blocks as usual, so a reader can see at a glance what runs in parallel. The forked code is the indented block under `fork`. Two short forms fit on the `fork` line:

- **A single wait:** `task timer = fork wait Seconds(5)`. The task's progress is that wait's progress. It is one line: a block under it is a compile error, so for more write `fork` with the wait as the first line of its block. Nothing else can follow `fork` on its line.
- **A loop:** `fork loop`, `fork while (…)` or `fork for (…)` (every `for` form). The loop and its block under it run as the task, until it is stopped or ends itself.

`stop fork` ends the fork block it is in, also from inside its loops; outside a fork block it is a compile error. `stop a, b` ends those tasks from anywhere (`stop a` inside a's own block is `stop fork`). Stopping a task that already ended does nothing, and stopping a task also stops the forks it started. A stopped task has finished like any other: its progress is 1.

```
task limit = fork
	wait Seconds(runLimit)
	log "Time ran out"
task clock = fork loop
	message.Value = alloc "Time: " + Round(time - start, 1)
	wait Frame()
```

```
link ISpawnPoint left
link ISpawnPoint right
in int waveCount = 3
in bool hardMode = false
out float waveTime = 0
out int spawned = 0

link IEnemy grunt
link IEnemy brute
link ILight alarm
float startTime = time

// Alarm pulses in the background until stopped
task fx = fork
	while (true)
		Flash(alarm, hardMode ? 5 : 2)
		wait Seconds(1.5)

for (int wave = 1; wave <= waveCount; wave++)
	int count = 10 + wave * (hardMode ? 8 : 4)
	float gap = Max(0.2, 1 - wave * 0.15)

	task a = fork
		Spawn(left, grunt, count, gap)
	task b = fork
		Spawn(right, grunt, count, gap)
	spawned += count * 2

	if (wave == waveCount)
		// Final wave: a brute race on top
		task l = fork
			Spawn(left, brute, 2, 1)
		task r = fork
			Spawn(right, brute, 2, 1)
		wait any l, r
		log alloc "Brute side first: " + (IsRunning(l) ? "right" : "left")
		stop l, r
		spawned += 2
	else if (hardMode & wave % 2 == 0)
		Spawn(left, brute, 1, 0)      // blocks
		spawned += 1

	wait all a, b
	log alloc "Wave " + wave + " done at " + Round(time - startTime, 1) + " s"
	wait Seconds(wave < waveCount ? 3 : 0)

stop fx    // ends the endless alarm loop
waveTime = time - startTime
```

The keyword is `fork`: `run` did not signal parallelism (it reads like an ordinary call), and `async` carries C#'s `await` baggage. `fork` pairs with `wait all` / `wait any` as the join.

**Green threads, no races.** Tasks take turns one statement per tick, in the order they were started, with the main flow first. Every expression runs atomically (5.1), so two tasks can never interleave inside an expression and there are no race conditions.

**The `task` type.**

- It converts to `bool` as "finished", so `wait until fx` and `wait until a & b` read naturally.
- `stop a, b, …` (a statement) stops any number of tasks. Built-in functions, like everything else (section 2): `IsRunning(a)`. `Progress(a)`, from 0 to 1.
- Converting a task to a string (`"… " + l`) gives its status text, for example `fx: 2/3 · wait Seconds 0.4/1.5 s`. The Inspector shows this same text, so the UI and logs never disagree.

**Progress** for each kind of work:

| Work | Progress |
|---|---|
| `wait Seconds(t)` | elapsed / t |
| a C# coroutine | reported by the coroutine itself, through the `TinyLang` class registration |
| `wait until cond` | 0 until it finishes. The Inspector shows a pulsing bar instead of a fill |
| a `fork` block | finished statements / total statements, with the current wait filling its own step |
| `wait all a, b, …`, `wait all list` | average of its tasks (2 done + 1 half done = 5/6) |
| `wait any a, b, …`, `wait any list` | maximum of its tasks |

**Lifetime.** A task belongs to the script run that started it. The Inspector's `■` Stop and `↺` Reset end all of its tasks. The main flow does not finish (and its run handle is not done) until all of its tasks have finished.

**Scope.** A `fork` block can read the outer variables declared before it. Anything it declares stays local to the block. A task's lifetime does not follow the scope of its variable: `a` and `b` in the loop above keep running after their loop body ends, until they finish or are stopped. **[OPEN]** If a `fork` block reads a block-scoped variable of a loop (`count`) after that iteration ended, it sees the value from its own iteration. The proposal is that a fork captures the enclosing block variables at fork time, so each iteration's tasks keep their own `count`.

**Editing.** Pausing pauses every task, and editing pauses as usual (5.3). On recompile, each task's pointer is remapped by the same rule as the main pointer.

**Inspector.**

- There is only one pointer per level: the main flow has its ▶, and a running `fork` block has one ▶ inside the block. Tasks are not colored or labeled.
- Each line whose forked task is still running is marked with a hollow `▷` in the gutter instead of a pointer.
- The value cell of a `task` variable shows its status text and a progress bar, in the same neutral running / paused colors as any other wait.
- `wait all` / `wait any` lines show the combined progress bar.

![Running forks](mockups/slice5.png)
*Running forks: hollow `▷` on lines whose task is running, one ▶ inside the `fork` block, task status text and a combined `wait all` bar (`mockups/slice5.png`).*

![Forks inside loops](mockups/slice6.png)
*Loops: forked tasks inside a `for` loop with `if` / `else if`, paused (`mockups/slice6.png`).*


`fork` is only allowed in a `TinyCoroutine` (section 3).

**[OPEN]**

- Is there a limit on how many tasks one script can run at once?
- The main flow waits for all tasks before it ends, so an endless `fork` block with a `while (true)` loop must be stopped explicitly (`stop fx` above). Should a forgotten endless task log a warning when the main flow reaches its end?

## 6. Inspector mockups

The reference mockup is `Mockup.af` (Affinity) in this folder. The PNGs in `mockups/` are exported from it and match this document: free functions (`Attack(stats)`), `TinyMethod` / `TinyCoroutine` headers, the error panel and `fork`. Each one is also shown next to the section it illustrates.

| State | Image | Described in |
|---|---|---|
| Before a run (`TinyMethod`) | [slice1.png](mockups/slice1.png) | 4.1, 4.2, 4.5 |
| Running, `wait Seconds` progress | [slice2.png](mockups/slice2.png) | 4.1, 5.1 |
| Paused | [slice3.png](mockups/slice3.png) | 4.1, 5.3 |
| Compile errors and an orphan warning | [slice4.png](mockups/slice4.png) | 4.1, 4.4 |
| Running forks (`▷`, `wait all`) | [slice5.png](mockups/slice5.png) | 5.4 |
| Forks inside loops | [slice6.png](mockups/slice6.png) | 5.4 |

When the mockup changes, re-export the PNGs with the same names so these links stay valid.

## 7. Implementation plan

The core is rewritten from scratch in this project (`TinyLang TestProject`). The old implementation (`GardenGuard/Assets/Tools/TinyLang`) is a reference only, and no code is carried over as is. Ideas worth keeping from it:

- **The lexer's approach**, a single hand-written pass over the text. Fix its keyword-prefix bug: a keyword must match a whole word, so an identifier that starts with a keyword (for example `format` or `iffy`) is not split.
- **Live recompile and the drawing of the code field**: recompile as you type, the code box with line numbers, and the error line logic. The new drawer serves the shared base of `TinyMethod` and `TinyCoroutine` (4.1).
- **The function set**: the math functions (`Min Max Clamp …`) and the `Vector2` functions, registered again as opt-in sets (`TinyLibrary.AddMathBasics`, `TinyLibrary_Unity.AddVectors`, section 2).

What is not kept: the global enum IDs of `TinyLibrary` / `LibraryManager` (replaced by per-`TinyLang` registration), untyped instructions, `permanentVariables` and the old `.asset` test format. The old tests can be ported later as `TinyMethod` tests.

**Build order.** Each step is usable and tested before the next one starts. All six steps are done (December 2026).

1. Lexer, parser and type checker, with tests.
2. `TinyMethod` interpreter with `if` / `for` / `while`.
3. The `TinyLang` class, `link`, `in`/`out` header rows and the Inspector value column.
4. `TinyCoroutine` waits, pause / step and the runner.
5. `fork`, `wait all` / `wait any` and progress.
6. Edit-while-paused pointer remapping.

## 8. Open questions (summary)

The rest of the earlier list is decided and described in its section (and in `Assets/TinyLang/Compiler/DECISIONS.md`).

1. Writable globals (globals are read-only for now).
2. An `onFinished` callback on a coroutine run (`yield return` plus `ProgressChanged` cover it for now).
3. Parallel tasks: a limit on the number of tasks, and a warning for a forgotten endless task (5.4).
4. Event-style waits (`wait until` is a per-frame check).
5. Nameless inline references (an object picked inside an expression).
6. A field on a prefab or ScriptableObject that would reference scene objects (4.3).
