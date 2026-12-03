# TinyLang compiler: decisions where the spec is silent

Spec: `Design/TinyLang_Documentation.md`. This file lists only the choices the spec doesn't make. Each one is the simplest option that fit; change them freely once a real script needs something else.

## Layout

- `Tiny.Compiler` (asmdef, `noEngineReferences: true`, namespace `Tiny.Compiler`): lexer, parser, AST, type checker. No UnityEngine. The namespace is not `TinyLang` so that a future `TinyLang` base class doesn't collide with it.
- `LanguageSchema` is the engine-agnostic core of a language definition: types, functions, operators, globals. The Unity-side `TinyLangBuilder` (typed lambdas) is a later step; it will fill the `HostType` / `HostData` fields.
- Tests: `Assets/TinyLang/Tests/Editor` (Unity EditMode). The same files run outside Unity with `dotnet test DotNet`.
- Entry point: `TinyCompiler.Compile(source, schema, options)` returns the checked AST plus sorted diagnostics. It never throws on any text; a compiler bug becomes an "Internal compiler error" diagnostic.

## Syntax

- **Statement ends.** A new line or `;` ends a statement. New lines inside `( )` are ignored, so argument lists and `for` headers may span lines. A `{` or `}` resets that, and a token that starts a new line can also end a statement, so a missing `)` doesn't swallow the following lines.
- **Braces** may be on the same line or on the next line (`if (a)` / `{`). `else` may start on the line after `}`.
- **Comments:** `//` only. No `/* */`.
- **Numbers:** `10` is `int`; `1.5`, `0.25f` and `3f` are `float`. No exponent, no hex, no `.5`. Parsed with the invariant culture.
- **Strings:** `"..."` on one line. Escapes: `\" \\ \n \t \r \0`.
- **`&&` / `||`** are accepted as exact synonyms of `&` / `|` (open question in the spec). Precedence follows C#: `?:` < `|` < `&` < `== !=` < `< <= > >=` < `+ -` < `* / %` < unary `! -`. All binary operators are left-associative; `?:` is right-associative.
- **`i++` / `i--`** are not in the language; they get a specific error ("write += 1") and are read as `+= 1` so the rest parses.
- **No bare `{ }` blocks**: a block needs `if`, `while`, `for` or `fork` in front of it.
- **`for (;;)`**: each of the three parts may be empty; a missing condition means `true`. The first part may be a declaration or an assignment, the last an assignment or a call.
- **Expression statements** must be calls (or `fork`). `x + 1` and `x == 1` alone are errors.
- **Header rows** `[In] Type name = literal` / `[Out] ...` are part of the same source text and must come before any code. The default is optional (`[Out] int n` means `default(T)`). Defaults are literals only: numbers (with `-`), `true`/`false`, strings, vector literals of numbers, and `@Ref` (only in `[In]` rows).
- **Line numbers** in diagnostics are source text lines, header rows included. The drawer, which shows header rows without numbers, maps them to its own numbering.

## Types

- Built-in types: `bool int float string task` in every language. `Vector2` / `Vector3` are built into the compiler (with their `(float, float)` / `(float, float, float)` constructors) but only exist in a language that calls `LanguageSchema.UseVectors()` (the builder's `UseVectors<TVector2, TVector3>()`); the plain core `TinyLang` doesn't, `UniLang` does. A language can't add constructors to built-in types.
- Implicit conversions: `int → float`, `task → bool` ("finished"), and a vector literal to any type with a matching constructor. Nothing else; in particular **no `float → int`** (use `Round`), and `int x; x += 1.5` is an error.
- **Vector literals** are typed from their target: declaration, assignment, argument, operator operand, `?:` branch, `==` with a typed side. Without a target (`"v" + (1, 2)`) it's an error.
- `int / int` stays `int`. Mixed arithmetic is `float`.
- `+` with a string on either side concatenates; `1 + 2 + "x"` is `"3x"` (left to right, like C#). `s += x` concatenates for a string `s`.
- `==` / `!=` work on any two values of the same type (after the conversions above). `< <= > >=` are numeric only. Other types get operators only through `LanguageSchema.AddOperator` (for example `Vector2 + Vector2`).
- **Overloads:** the candidate with the fewest implicit conversions wins; a tie is an "ambiguous" error.
- **Standard library** (`UseStandardLibrary()`): `Min Max Clamp Abs` for `int` and `float`, `Round(float, int)`, and `Select(bool, T, T)` for `int float bool string`, plus `Vector2 Vector3` when the language uses vectors. No generics.
- **Intrinsics** (always present): `WaitSeconds(float)`, `WaitFrame()`, `WaitUntil(bool)`, `WaitAll(task…)`, `WaitAny(task…)`, `Stop(task…)`, `IsRunning(task)`, `Progress(task)`. Variadic ones take at least one argument.

## Rules

- **Declare before use.** The error says "used before it is declared" when the name is declared later, "not visible here" when it was declared in a block that has ended, otherwise "Unknown name".
- **No shadowing** of globals, type names or any variable in an enclosing scope (header rows included). Sibling blocks may reuse a name, and a name may be declared again after its block has ended.
- The `for` loop variable lives in its own scope around the body, so the body can't redeclare it, and two loops can both use `i`.
- **Globals are read-only** (open question in the spec: read-only is the safer start).
- **`@Ref`** only as the whole initializer of a declaration at the **top level** of the code (not inside any block, since the reference dictionary is keyed by name), and only for `Reference` types (whitelisted interfaces / Object types).
- **Waits** (`WaitX`) and **blocking coroutines** (registered with `AddCoroutine`) are errors in a `TinyMethod`, and in a coroutine they must be whole statements. A blocking coroutine can't return a value.
- **`fork`**: only in a `TinyCoroutine`; only as a statement or as the whole value of `task t = …` / `t = …`. `fork Call()` needs a coroutine or a wait (`fork WaitSeconds(5)` is a timer task); forking a normal function is an error because it would finish at once.
- A **`fork { }` block** may read and also assign outer variables (tasks are green threads, so there are no races). How it captures loop variables is left to the interpreter (open question 8).
- `task` variables may be declared without a value (`task t`).
- **Warning:** a local variable that is never read gets "'x' is never used" (header rows are exempt; `CompileOptions.WarnUnusedVariables = false` turns it off). No other warnings yet.
- **Signature check:** when `CompileOptions.ExpectedInputs` / `ExpectedOutputs` are set (from the C# field's tuple types), the `[In]` / `[Out]` rows must match them in count and type, by position.

## Robustness

- Errors carry line, column and length. Length 0 means "nothing to underline": the editor draws a short squiggle right after that position (for example a missing `)` at the end of a line).
- One error per position, and errors in operands don't cascade into the expressions around them (an error type absorbs later checks).
- Nesting deeper than 128 levels (blocks, brackets, or the height of one expression) is rejected with one error, so absurd input can't overflow the stack.

## Interpreter (`Tiny.Runtime`, step 2)

- **Assembly:** `Assets/TinyLang/Runtime`, asmdef `Tiny.Runtime` (references `Tiny.Compiler`, `noEngineReferences`). Runs the checked AST directly; no separate bytecode.
- **Compiled vs. per-instance state.** `CompiledScript` is immutable and shared (AST + precomputed scope tables). `Execution` holds one run: the pointer, the variable values, status, error and step count. One script can back many field instances.
- **Explicit pointer.** An `Execution` has a `Flow` (the main flow; forked tasks will each get one) holding a stack of frames: `BlockFrame` (statement list + index), `WhileFrame`, `ForFrame` (phase: initializer / condition / body / step). No C# recursion over statements, so a run can stop between any two statements. `Step()` runs exactly one unit; `RunToEnd()` is a loop over it.
- **What one step is:** a simple statement; a `while` / `for` condition check; a `for` initializer or step; and the whole `if / else if / else` decision (all conditions up to the first true one) as **one** step. Entering or leaving a block costs nothing. Expressions are evaluated recursively and atomically (bounded by the parser's depth limit).
- **Variables are keyed by declaration** (`VariableSymbol`). A scope's variables are created at `default(T)` when the scope is entered and removed when it is left, so every loop iteration gets fresh block variables and there is never an unset value. Top-level variables exist from the start of the run. A `for` loop variable lives in its loop frame.
- **Defaults:** `int 0`, `float 0`, `bool false`, `string ""` (never null), vectors `(0, 0[, 0])`, `task` null (= a finished task), references null (shown as `none`), registered value types `TinyType.DefaultValue` (set by the host).
- **Runtime values:** `int`, `float`, `bool`, `string`, `TinyVector2` / `TinyVector3` (engine-agnostic; the Unity layer converts to `UnityEngine.Vector2/3`), host objects for references.
- **Inputs** are bound by position in `Start(inputs)`. A missing or short list uses the `[In]` rows' defaults (the Inspector ▶ case). An `int` is accepted for a `float` row; any other mismatch, or too many inputs, fails the run with a runtime error. `[Out]` variables start at their row's default; `GetOutputs()` reads them back by position (also after a failure: their values at that moment).
- **`@Ref` objects** come from `Execution.Refs` (name → object), filled by the engine layer; missing means none. An `[In] … = @Ref` row without an input is none.
- **Runaway loops:** `RunToEnd()` fails with "Stopped after N statements without finishing. Is there an endless loop?" once it has run `ExecutionOptions.MaxSteps` steps (default 100 000, the spec's proposal). The error points at the statement the pointer was on. `Step()` itself has no budget, so manual stepping is unlimited.
- **Runtime errors never throw** out of `Execution`: they set `Status = Failed` and `Error` (message + span). Covered: int division or `%` by zero, host function exceptions ("'Attack' failed: …"), a host returning the wrong type, a missing implementation or global getter, wrong input types.
- **int arithmetic** is C#'s `unchecked` (overflow wraps); `int.MinValue / -1` gives `int.MinValue` instead of throwing; `%` keeps the dividend's sign. **float** follows IEEE (`x / 0` is infinity, `0 / 0` NaN).
- **`&` / `|` (and `&&` / `||`) short-circuit.** Arguments and operands evaluate left to right; `?:` evaluates only the chosen side.
- **Equality:** numbers by value (`NaN != NaN`), strings ordinally, vectors component-wise, references by `object.Equals`.
- **Text conversion** (string `+`): floats use at most 7 significant digits with `.` (`0.1`, `0.3333333`, `2`), no `-0`; bools `true` / `false`; vectors `(1, 2.5)`; null references `none`; tasks their status text (a null task is `finished`); other objects `ToString()`.
- **Standard library:** `Round(x, digits)` rounds half away from zero (`2.5 → 3`, `2.675 → 2.68`) with digits clamped to 0..7; `Clamp` with min > max returns max instead of throwing; `Abs(int.MinValue)` is `int.MaxValue`.
- **Host interop stub** (until the step 3 `TinyLangBuilder`): `FunctionSymbol.Implement(HostFunction)`, `ConstructorSymbol.Implement(...)`, `GlobalSymbol.Implement(HostGetter)`. A `HostFunction` gets an `object[]` already converted to the parameter types and returns null for void. Globals are read on every use. Standard library and task intrinsics are built in when a function has no `HostData`.
- **Not yet (seams left for steps 4–6):** waits, blocking coroutines and `fork` fail with "… needs the coroutine runner". Pausing is already just "not calling `Step()`", `SetValue` edits live values, and frames point at AST nodes so a recompile can remap them.

## Core and Unity split (2026-11-28)

- **The core has no UnityEngine.** `Tiny.Compiler` and `Tiny.Runtime` (both `noEngineReferences`) hold the compiler, the executor, `TinyLang` (concrete: standard library and `Log` to the console, no vectors), `TinyLangBuilder`, `TupleShape`, `TinyScript` (the shared signature, compile cache and last run), `TinyMethod` / `TinyCoroutine` (plain C#: `Source`, `Refs` by name, errors throw, the host ticks a coroutine) and `TinyLang.Run`. Core tests use vanilla `TinyLang` and `TestLang_Extended : TinyLang`.
- **Host hooks** on `TinyLang`: `ToRuntime` / `ToHost` (value conversion), `Log`, `AdaptCoroutine` (yield instructions). `UniLang : TinyLang` in `Tiny.Unity` overrides them for Unity vectors, destroyed Objects, `Debug.Log` and Unity yield instructions, and adds the vector functions and `time`.
- **Unity fields** are `UniMethod` / `UniCoroutine` (`TinyScriptField : TinyScript`): serialized rows, code and `@Ref` objects, Inspector, logging, `TinyRunner`. The serialized list was renamed `uniRefs` → `refs` with `FormerlySerializedAs`.
- **No `[NoAutoStaticsCleanup]` in the core.** Its statics are constants (`TinyType.Int`...) and stateless caches, so the core assemblies suppress `UAL0013` with an assembly-level `SuppressMessage` in `AssemblyInfo.cs` instead of a stand-in attribute.
- **`@UniRef` is now `@Ref`**: a platform-independent named, typed slot. `TinyLang.Run` fills it from the dictionary, `TinyMethod.Refs` by name, the Unity field from its Inspector objects.

## Unity layer (`Tiny.Unity`, `Tiny.Unity.Editor`, step 3)

The first two bullets describe step 3; since the split above, `TinyLang`, `TinyLangBuilder` and `TupleShape` live in the core and the fields are `UniMethod` / `UniCoroutine`.

- **Assemblies.** `Tiny.Unity` (runtime, references UnityEngine): `TinyLang`, `TinyLangBuilder`, `TinyMethod` / `TinyCoroutine`, `TupleShape`. `Tiny.Unity.Editor` (editor only): the property drawer. `Tiny.Samples`: the sample language and component. Compiler and Runtime stay engine-agnostic.
- **`TinyLang`** (namespace `Tiny`): subclasses override `Define(TinyLangBuilder b)`. One shared instance per type (`TinyLang.Get<T>()`), built on first use; a mistake in `Define` throws an `InvalidOperationException` naming the language, every time it is used. The Inspector shows it as an error instead of crashing.
- **`TinyLangBuilder`** registers typed lambdas (0–5 parameters): `AddFunction` (Func = returns a value, Action = returns nothing), `AddCoroutine` (Func returning `IEnumerator`; it compiles now and runs in a later step), `AddGlobal`, `AddOperator`, `AddInterface<T>`, `AddObjectType<T>` (UnityEngine.Object types), `AddValueType<T>().Constructor(...)`, and the doc's `AddType<T>()` that picks the right one. A type must be registered before a function uses it. `AddType<Vector2>().Constructor(...)` is accepted as a no-op: Vector2 / Vector3 and their literals are built in. Script type names are the C# type's short name (`IStats`, `Light`, `Color`).
- The low-level `FunctionSymbol.Implement(HostFunction)` (step 2) stays as the engine-agnostic hook that the builder uses; scripts and games use the builder.
- **Values across the boundary:** `UnityEngine.Vector2/3 ↔ TinyVector2/3`, an `int` widens to `float` where needed, a destroyed UnityEngine.Object becomes null, a null string becomes `""`.
- **Rows.** `[In]` / `[Out]` rows are serialized by position as `TinyRow { name, value, reference, typeName }`. Their types come from the C# signature (`TupleShape`: a `ValueTuple` is one row per element, the non-generic `ValueTuple` / `None` is no rows, anything else is one row; more than 7 elements is an Inspector error). Names come from the field's `[TupleElementNames]`; a single (non-tuple) value is named `input` / `result`; an unnamed tuple element `in1` / `out1`. The script renames rows in the Inspector (they are matched by position). A row keeps its name and value while its type matches; when the type at that position changes it is reset. A row still named `inN` / `outN` adopts the field's tuple name when the Inspector first sees the field.
- **Subclass row names** (open question in section 3): no attribute. C# doesn't keep a subclass's tuple names, so its rows get the defaults above and are renamed in the Inspector.
- **Compiling.** The compiled text is one generated line per row (`[In] Vector2 hitDir = (1, 0)`) followed by the code; errors on those lines are shown as "[In] hitDir: …", code errors as "Line N: …" counted from the first code line. The compile is cached per text.
- **`TinyMethod.Run(input, context)`** returns `TOut`. If the code doesn't compile, or the run fails, it logs an error (with the line) and returns `default(TOut)`; it never throws for script problems.
- **`TinyCoroutine.Run`** is a shell for now: it runs like a method and returns a `TinyRun<TOut>` (a `CustomYieldInstruction`) whose `Result` throws until the run is done. The first wait fails with "needs the coroutine runner" until step 4.
- **The last run is kept on the field instance** (`LastRun`) so the Inspector shows the values of the last `Run`, from game code or from the Inspector.
- **`@Ref`** objects are a serialized list `TinyRef { name, value, typeName }`, matched by variable name. Entries are created when an object is assigned in the Inspector. When the code is edited **in the Inspector** and still compiles: a ref renamed in place (same position and type) keeps its object, and deleting a ref's line deletes its entry (Undo restores both). Changes from anywhere else never delete anything: entries without a line are orphans, shown as warnings with Select → / Restore ⇑ / Delete ×. `typeName` is stored so Restore can rebuild the line. An `[In] … = @Ref` row stores its test object in the row (by position).
- **Inspector runs of a TinyMethod** (spec 4.1): ▶ runs with the row defaults and test objects (or continues a paused run to the end); ⏭ starts a run stopped before the first statement, then runs one statement per click; a TinyMethod never waits, so an Inspector run is always either paused (between steps) or done, and ❚❚ is shown but never enabled; ■ stops a paused run; ↺ stops and clears the run values. Values stay after a run until ↺.
- **Editing code or rows while paused ends the run** (remapping the pointer onto edited code is step 6).
- **Value column colors:** values from the current run are green, yellow while paused (and then editable for int / float / bool / string / vectors), neutral otherwise. Default cells show the constant initializer's value, `default(T)` for a declaration without one, or `-`.
- **Code box:** IMGUI. A highlighted rich-text label is drawn behind a real `TextArea` whose text is transparent; both use the same font and style, so the glyphs line up. Tab inserts four spaces. Squiggles use `GUIStyle.GetCursorPixelPosition`, so they work with any font. The resize grip snaps to whole lines (stored as `visibleLines` on the field, 3–200), and the box scrolls when the code is longer. Accepted limits: the caret doesn't scroll the box, and a line longer than the code column is clipped (the TextArea scrolls sideways under the static highlight).
- **Multi-object editing** of a TinyLang field shows a note instead of the editor.

## Coroutines (step 4)

- **Ticks.** `Execution.Tick(deltaTime)` is one frame: the current wait gets the (scaled) delta, then statements run until the next wait, the end, or `ExecutionOptions.MaxStepsPerTick` statements (default 10 000) without a wait. In that last case the run **yields to the next frame** (the spec's proposal) instead of failing: a coroutine loop that never waits slows down but can't freeze the game. `RunToEnd` (TinyMethod) keeps its 100 000-statement error, and fails with "This script waits: only a TinyCoroutine can run it" if a wait starts.
- **Waits** are per flow (`Flow.Wait`), whole statements only; the pointer stays on the wait statement while it waits.
  - `WaitSeconds(t)`: counts scaled time from the next tick (time of the frame in which it starts doesn't count). `t <= 0` doesn't wait at all.
  - `WaitFrame()`: resumes on the next tick.
  - `WaitUntil(c)`: checked when the statement runs (already true: no wait), then once per tick (the spec's v1 proposal).
  - Blocking C# coroutine (`AddCoroutine`): runs like Unity's StartCoroutine: at once until its first yield, then once per tick. `yield return null` (or anything unknown) = one tick, a number = that many scaled seconds, a nested `IEnumerator` runs right away and its parent continues when it ends. The Unity layer translates `WaitForSeconds` (its seconds), `AsyncOperation` (until done), and wraps nested enumerators; a `CustomYieldInstruction` (`WaitForSecondsRealtime`, `WaitUntil`...) works as an IEnumerator. Other yield instructions (`WaitForEndOfFrame`, a started `Coroutine`) wait one tick. A C# exception becomes a runtime error on the call's line.
  - `WaitAll` / `WaitAny`: wait on tasks; until fork exists every task is finished, so they don't wait.
- **Pause** (`Pause()` / `Continue()`, `IsPaused`): a paused run isn't ticked, so WaitSeconds freezes. While paused, `ActiveWait.Remaining` can be changed (the Inspector's draggable bar).
- **Step while waiting** (the spec is silent): ⏭ on a wait ends the wait (WaitSeconds / WaitFrame / WaitUntil) and the pointer moves to the next statement without running it. On a blocking C# coroutine, ⏭ advances the coroutine by one of its own steps (ignoring its pending yield); the pointer moves on when it ends.
- **`TinyCoroutine.Run(input, owner)`** restarts from the beginning (no queue) and, like StartCoroutine, runs at once until the first wait. It returns a `TinyRun<TOut>` (`IsRunning` (false while paused), `IsPaused`, `IsDone`, `Failed`, `Result` (throws until done), `Pause / Continue / Stop`; it is a `CustomYieldInstruction`, so `yield return run` works). A handle from an earlier run of the same field reports not running after a restart (`Execution.RunId`). The field also has `IsRunning / IsPaused / Pause / Continue / Stop` for its current run.
- **`TinyRunner`**: one hidden `DontDestroyOnLoad` GameObject, created on the first Run in Play mode, ticks all runs in `Update` with `Time.deltaTime`. Owner lifecycle (open question 6, the spec's proposal): a destroyed owner stops the run; a disabled owner (a Behaviour that is not active and enabled) holds it without ticking. Runtime errors are logged (with the line) when the run ends. Entering or leaving Play mode stops every run.
- **Inspector runs of a TinyCoroutine** are ticked by the editor (`EditorApplication.update`, real time) and repaint the Inspector about 20 times a second while any run is active. ▶ runs / continues, ❚❚ pauses, ⏭ starts paused before the first statement or steps (pausing a running run first), ■ stops. The header glyph is ▶ while running (waiting included) and ❚❚ while paused; the pointer and live values are green while running and yellow while paused (values are editable only while paused). The wait's line shows its progress: a bar with "1.2 / 2 s" for WaitSeconds (drag it while paused to change the time left), the condition for WaitUntil, the coroutine's name for a C# coroutine, nothing for WaitFrame.

## Fork and tasks (step 5)

- **A task is a flow** (`ForkTask`, a `TaskHandle`): `fork { … }` gets a flow with its own frames; `fork Call()` gets a flow holding just that call's wait (a C# coroutine starts at once, until its first yield, like StartCoroutine). The task value is what `task t = fork …` stores; a bare `fork …` statement starts an unnamed task (named after the function, or `fork`).
- **Scheduling** ("green threads, no races"): each tick, every flow's wait first gets the frame's time (the main flow first, then tasks in start order); then the flows **take turns one statement each**, main first, then tasks in start order, round after round, until every flow waits or has ended (or the per-frame budget runs out). A task forked during a round joins the next round. Expressions are atomic, so there are no races.
- **Variables** (open question 8, the spec's proposal): top-level variables and `[In]` / `[Out]` rows are shared by all flows (a task may read and write them). A task's own block variables live in the task, and at fork time it takes a **copy of every block variable visible there** (for example a loop's `count`), so each iteration's task keeps its own values; writes to those copies stay in the task.
- **The run ends when the main flow and all its tasks have ended**; an endless `fork { while (true) … }` must be stopped (`Stop(fx)`). No warning yet for a forgotten endless task (open question). No limit on the number of tasks (open question).
- **A runtime error in a task fails the whole run**, reported at the task's line.
- `Stop(a, b, …)` stops tasks (stopping a finished or stopped task does nothing); stopping, restarting or resetting the run stops all of its tasks. `IsRunning(t)`, and `t` as a bool means "finished" (false while running).
- **Progress:** `WaitSeconds` elapsed / t; a `fork { }` block finished top-level statements / its top-level statements, with the current wait filling its own step; `WaitAll` the average of its tasks, `WaitAny` the maximum; a forked C# coroutine or `WaitUntil` 0 until done (progress reported by a registered coroutine is not supported yet).
- **Status text** (also for string `+` and the Inspector): `fx: 2/3 · WaitSeconds 0.4/1.5 s`, `timer: WaitSeconds 1.0/4 s`, `t: done`, `t: stopped`.
- **⏭ with tasks:** one Step moves every flow (main, then tasks) by one statement; a flow that is waiting ends its wait instead. Pausing pauses all tasks.
- **Inspector:** one ▶ per level: the main flow's, and one inside each running `fork { }` block; a line whose forked task still runs gets a hollow ▷. A `task` variable's value cell shows its status text over a progress bar; a WaitAll / WaitAny line shows the combined progress bar and "n/m done".

## Editing while paused (step 6)

- **`Execution.Recompile(newProgram)`** moves a running run (normally paused) onto the recompiled code **in place**, so the runner registration and every `TinyRun` handle stay valid. A run that isn't running is not remapped (the next Run starts fresh on the new code).
- **Line matching:** the old and new texts (header rows included) are compared line by line, ignoring indentation; unchanged lines are matched by a longest common subsequence, and edited lines between two matches are paired by position. A statement maps to the statement on its mapped line (by order when a line holds several).
- **The pointer** stays on its statement when it maps. When it doesn't (deleted), it moves to the next statement in execution order that survived: a later sibling (or something inside it), else the enclosing loop's step / condition (so a loop goes on with its next iteration), else what follows the enclosing block; none → the flow ends. The frames are rebuilt from the new code, so a removed or added `if` / loop around the pointer is handled the same way (open question 9: this is the spec's first option).
- **A wait in progress** keeps going when its line is unchanged (elapsed time, a C# coroutine's state); an edited wait line runs again from the start when the run continues.
- **Variables** keep their values when name and type match (scope depth breaks ties when a name repeats). Rows match by position and type, so renaming an `[In]` / `[Out]` row keeps its value. A variable whose type changed counts as new. A **new variable above the pointer** gets its initializer evaluated during the recompile (open question 5, the spec's proposal; a fork initializer gives a finished task, a failing one gives default(T)); one below the pointer starts at default(T) and is initialized when reached. Variables no longer in scope are dropped.
- **Tasks:** each running task follows its fork statement; a block task's pointer is remapped inside its new fork body by the same rules, a forked call keeps its wait (rebound to the new call). A task whose fork disappeared (or changed between call and block) is stopped. Captured copies and task variables are remapped by name and type.
- **Inspector:** touching the code or a row pauses the run (it no longer stops it). While the code doesn't compile the run waits on its old version: the header shows ✕, Continue and Step are disabled, Stop still works. As soon as the code compiles again the run follows the edit.
- **Join timing (added after the Unity run):** in a tick, `WaitAll` / `WaitAny` waits are checked after every other wait, so a task that ends in a frame releases its join in the same frame instead of one frame later.

## Filled gaps (after step 6)

- **Dragging the pointer** (spec 5.3, item 3): while paused, click or drag in the gutter to move the main pointer to the statement on that line (`Execution.MovePointer`, `StatementAtLine`). Variables keep their values (a skipped declaration leaves its default); a scope entered this way gets the variables declared above the new position initialized and the rest at default(T); the current wait is abandoned. The pointer can't be moved into a `fork { }` block (tasks keep their own pointers).
- **Progress from a C# coroutine** (spec 5.4 progress table): a registered coroutine reports its progress by yielding `ProgressReport.Of(0..1)` (`Tiny.Runtime`); this doesn't wait, the coroutine continues in the same tick. A forked call's progress and the Inspector's bar on a waiting coroutine line use it; 0 until the first report.

## Still open (left as the spec's [OPEN] items)

- A warning when the main flow ends while an endless task is still running, and a limit on the number of tasks.
- `onFinished` callback on a coroutine run (the handle plus `yield return` covers it for now).
- Writable globals (globals stay read-only).
- Nameless inline references (`Position(@Ref)`).
- `WaitUntil` stays a per-frame check; no event-style waits.

## Editing comfort (Csaba's feedback, 2026-11-25)

- **Typing broken code never takes the focus away.** IMGUI keyboard focus belongs to a control id, so nothing drawn before the code box may change in number with the compile state: the gutter's drag control always takes its id, the code box's scrollbar is always shown, and the row value cells (which become editable fields while paused) are drawn after the code box. And the drawer's height doesn't change while the code box has focus: the error panel keeps the number of rows it had when typing began; meanwhile errors show as squiggles and, on lines without a value cell, as "✕ message" in the value column; the panel catches up when the focus leaves the code ("… n more" if there are more problems than rows).
- **The last version that compiled keeps running while the code is broken** (this replaces "Continue and Step are disabled while the code does not compile" from spec 5.3). ▶ / ⏭ / ■ work on it, the run follows the edit as soon as the code compiles again, and `Run` from game code also uses it, logging one warning per broken text ("running the last version that did"). Only a field whose code never compiled logs an error and returns default.
- **No cell backgrounds** in the value column (cells touch now): runtime values are green (running) or yellow (paused) text instead; defaults are muted text; progress bars (WaitSeconds, tasks) keep their fill.
- **Layout (2026-11-25):** the `[In]` / `[Out]` rows and the code share one background and **one scroll view** (one vertical scrollbar, always shown); a 1-px separator line stays between them. Row name and value fields are a full line tall. A **splitter** between the code and the value column sets the value column's width; it is remembered for all TinyLang fields (EditorPrefs `Tiny.ValueColumnWidth`).
- **One text (2026-11-25, Csaba):** the `[In]` / `[Out]` lines and the code are a single selectable, editable text area (exactly the compiled text). The row lines have no line numbers (that marks them; no separator line). In a row line only the name and the default value can be edited: `TinyScriptField.TrySplitEdit` rejects any edit that changes `[In]` / `[Out]`, the type, the ` = `, a line break between the rows, an `@UniRef` value, or touches rows and code at once; a rejected edit is undone in the text area (caret and selection restored). A row of a type without a literal (registered value type) has no ` = value` part. An empty name stays empty (no `_` placeholder): the compile error points at it.
- **Value cells are always normal input fields** (Csaba): enabled only while paused for a variable in scope, disabled (greyed) otherwise, including before the declaration ran (showing its constant default, or `-`).
- **Scrollbar only when the text doesn't fit.** It is drawn by hand after the text area, so it appearing or disappearing doesn't take the focus away. **↺ Reset** sits right of **■ Stop**.
- **Samples live outside the library** (2026-11-25): `Assets/TinyLangSamples` (asmdef `Tiny.Samples`) holds `Combat/` (CombatLang, EnemyCombat, CombatSample scene) and `Shapes/` (ShapeLang, TinyCurve: a LineRenderer whose shape is a TinyLang function, TinyMover: a position over time, ShapesSample scene). `Assets/TinyLang` is only the library and its tests (the Unity-layer tests still use the samples' languages).
- **`TinyMethod.TryRun(input, out output)`** runs without logging (for many calls per frame); while an Inspector run of the field is paused it runs on a side state so stepping isn't disturbed. **`TinyScriptField.SyncRows(owner)`** names every TinyLang field's rows from the C# fields, for scripts that run before the Inspector has shown them.
