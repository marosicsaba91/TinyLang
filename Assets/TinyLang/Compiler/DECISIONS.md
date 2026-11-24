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
- **Header rows** `[In] Type name = literal` / `[Out] ...` are part of the same source text and must come before any code. The default is optional (`[Out] int n` means `default(T)`). Defaults are literals only: numbers (with `-`), `true`/`false`, strings, vector literals of numbers, and `@UniRef` (only in `[In]` rows).
- **Line numbers** in diagnostics are source text lines, header rows included. The drawer, which shows header rows without numbers, maps them to its own numbering.

## Types

- Built-in types, shared by every language: `bool int float string Vector2 Vector3 task`. `Vector2(float, float)` and `Vector3(float, float, float)` constructors are built in; a language can't add constructors to built-in types.
- Implicit conversions: `int → float`, `task → bool` ("finished"), and a vector literal to any type with a matching constructor. Nothing else; in particular **no `float → int`** (use `Round`), and `int x; x += 1.5` is an error.
- **Vector literals** are typed from their target: declaration, assignment, argument, operator operand, `?:` branch, `==` with a typed side. Without a target (`"v" + (1, 2)`) it's an error.
- `int / int` stays `int`. Mixed arithmetic is `float`.
- `+` with a string on either side concatenates; `1 + 2 + "x"` is `"3x"` (left to right, like C#). `s += x` concatenates for a string `s`.
- `==` / `!=` work on any two values of the same type (after the conversions above). `< <= > >=` are numeric only. Other types get operators only through `LanguageSchema.AddOperator` (for example `Vector2 + Vector2`).
- **Overloads:** the candidate with the fewest implicit conversions wins; a tie is an "ambiguous" error.
- **Standard library** (`UseStandardLibrary()`): `Min Max Clamp Abs` for `int` and `float`, `Round(float, int)`, and `Select(bool, T, T)` for `int float bool string Vector2 Vector3`. No generics.
- **Intrinsics** (always present): `WaitSeconds(float)`, `WaitFrame()`, `WaitUntil(bool)`, `WaitAll(task…)`, `WaitAny(task…)`, `Stop(task…)`, `IsRunning(task)`, `Progress(task)`. Variadic ones take at least one argument.

## Rules

- **Declare before use.** The error says "used before it is declared" when the name is declared later, "not visible here" when it was declared in a block that has ended, otherwise "Unknown name".
- **No shadowing** of globals, type names or any variable in an enclosing scope (header rows included). Sibling blocks may reuse a name, and a name may be declared again after its block has ended.
- The `for` loop variable lives in its own scope around the body, so the body can't redeclare it, and two loops can both use `i`.
- **Globals are read-only** (open question in the spec: read-only is the safer start).
- **`@UniRef`** only as the whole initializer of a declaration at the **top level** of the code (not inside any block, since the reference dictionary is keyed by name), and only for `Reference` types (whitelisted interfaces / Object types).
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
- **`@UniRef` objects** come from `Execution.UniRefs` (name → object), filled by the engine layer; missing means none. An `[In] … = @UniRef` row without an input is none.
- **Runaway loops:** `RunToEnd()` fails with "Stopped after N statements without finishing. Is there an endless loop?" once it has run `ExecutionOptions.MaxSteps` steps (default 100 000, the spec's proposal). The error points at the statement the pointer was on. `Step()` itself has no budget, so manual stepping is unlimited.
- **Runtime errors never throw** out of `Execution`: they set `Status = Failed` and `Error` (message + span). Covered: int division or `%` by zero, host function exceptions ("'Attack' failed: …"), a host returning the wrong type, a missing implementation or global getter, wrong input types.
- **int arithmetic** is C#'s `unchecked` (overflow wraps); `int.MinValue / -1` gives `int.MinValue` instead of throwing; `%` keeps the dividend's sign. **float** follows IEEE (`x / 0` is infinity, `0 / 0` NaN).
- **`&` / `|` (and `&&` / `||`) short-circuit.** Arguments and operands evaluate left to right; `?:` evaluates only the chosen side.
- **Equality:** numbers by value (`NaN != NaN`), strings ordinally, vectors component-wise, references by `object.Equals`.
- **Text conversion** (string `+`): floats use at most 7 significant digits with `.` (`0.1`, `0.3333333`, `2`), no `-0`; bools `true` / `false`; vectors `(1, 2.5)`; null references `none`; tasks their status text (a null task is `finished`); other objects `ToString()`.
- **Standard library:** `Round(x, digits)` rounds half away from zero (`2.5 → 3`, `2.675 → 2.68`) with digits clamped to 0..7; `Clamp` with min > max returns max instead of throwing; `Abs(int.MinValue)` is `int.MaxValue`.
- **Host interop stub** (until the step 3 `TinyLangBuilder`): `FunctionSymbol.Implement(HostFunction)`, `ConstructorSymbol.Implement(...)`, `GlobalSymbol.Implement(HostGetter)`. A `HostFunction` gets an `object[]` already converted to the parameter types and returns null for void. Globals are read on every use. Standard library and task intrinsics are built in when a function has no `HostData`.
- **Not yet (seams left for steps 4–6):** waits, blocking coroutines and `fork` fail with "… needs the coroutine runner". Pausing is already just "not calling `Step()`", `SetValue` edits live values, and frames point at AST nodes so a recompile can remap them.
