# The language basics

## Philosophy

TinyLang is a companion to C#, not a language to build a program in. A script is the body of one entry point that C#
calls or listens to, and it sees only what its language registers. C# keeps the systems; the script holds the small
piece of logic that changes most often: a formula, a sequence, a condition. Complex logic belongs in C#. TinyLang is
for the small bits.

So a script has no methods (functions) and no type definitions of its own. That is by design, and the main reason is
one idea the whole language is built on: **every variable written in the code has exactly one, live value.**

- Methods would break it. The same method could run twice at once, each with its own copy of its variables, and the
  language has nothing like a call stack.
- Type definitions would break it too. One field would have many values, one for each instance.

With one value per name, you can always point at a variable and say what it holds. The debugger does exactly that: it
shows each value right next to its name, in the code. A script reads like a page of settings that happen to run.

There are two more reasons. Methods and types would slowly grow the scripts into a second codebase next to C#, while
reusable logic and data shapes are better off in C#, where they are compiled, typed and shared. And with C#'s types
only, values pass back and forth with no conversion.

## Main features

The same points as on the [Home page](../index.md#what-makes-it-different), with the reasons. A taste of the syntax
first:

<!-- check: coroutine -->
```tiny
link state<bool> doorOpen
in float delay = 1
out int opened

wait seconds delay
if (!doorOpen)
	wait until doorOpen
opened += 1
log alloc "Opened " + opened + " times"
```

- **A companion to C#, not a standalone language.** A script is the body of one entry point: a
  [method, coroutine, observable or event](runtime.md) that C# calls or listens to. It touches only what C#
  registers for it (see the Philosophy above).
- **Logic as data.** The code is a string, saved with your project data like any other setting (in Unity, with a
  scene, a prefab or an asset). There is no build step and no reload: change it, and the next call runs the new code,
  even while the program runs.
- **Made for code and data kept apart.** Frameworks like Unity keep the deep logic in C# and the content in data.
  TinyLang puts small parts of the logic on the data side. The same makes it a way to let the end user add or change
  logic in a finished program.
- **Easy to hand over: whitelisted access.** TinyLang is for making tools for designers and end users. They don't need
  to know most of the program, only what is there for the task at hand, which can be a small part of the whole
  software. So nothing is found by reflection: a script reaches only the types, functions and properties its language
  registered. That gives the focus, and it also keeps scripts safe, friendly to IL2CPP code stripping and the code completion short (IL2CPP builds
  aren't tested yet: see [Compatibility](../getting-started.md#compatibility)).
  See [Define your own languages](../languages/index.md).
- **C#'s own types.** `int`, `float`, `bool` and `string` are C#'s, `list<T>`, `set<T>` and `map<K, V>` are
  `List<T>`, `HashSet<T>` and `Dictionary<K, V>`, and every other type is a C# type the language registered. They keep
  their C# meaning: a value type (`int`, `float`, a registered struct such as `Vector3`) is copied on assignment, a
  reference type (a class, an interface, a collection) is shared. What a script changes on an object it got from C#,
  C# sees. This is fast, because nothing is converted or wrapped at the C# boundary and values stay typed. And it is
  easy to understand, because a C# developer already knows how every type behaves.
- **Compact code.** A script usually lives in a small code box, such as a field in the Unity Inspector. So the syntax
  lets the same logic take as few and as short lines as it can: blocks by indentation (tabs), no braces, no semicolons,
  C-like expressions. See [Syntax rules](syntax.md).
- **Waiting and parallel work built in.** A script can pause for two seconds, wait until a door opens, or start several
  things at once and wait for them all: `wait seconds 2`, `wait until doorOpen`, `fork`, `wait all a, b`. Waiting is
  cheap. It needs no polling, and wherever it can be it is reactive: a wait on a shared state or an event resumes the
  moment it changes, and costs nothing until then. See [Coroutines](coroutines.md) and [Forks](forks.md).
- **Easy to debug.** A run can be paused, stepped, edited and resumed. Because every variable has one value, the
  debugger shows all of them right in the code.
- **Scripts can't freeze the program.** A method whose loop never ends stops with an error; a coroutine or event that
  runs too long without waiting yields to the next tick. See [Loops](control-flow.md#loops).
- **Values persist between runs.** A script instance keeps its variables from one run to the next, so a counter or a
  cooldown needs no storage of its own, and nothing is made again for each run. See
  [Values persist](primitives.md#values-persist).
- **No hidden allocations.** TinyLang itself never allocates behind your back. Only C# functions you call can.
  Everything a script makes on the heap is marked with `alloc` (or refilled with `reuse`), so a script that runs every
  frame causes no garbage collection spikes. See [Memory](memory.md).
- **Static types.** Every variable has one type, checked before the script runs. Mistakes are compile errors with a
  line, not surprises at runtime.
- **Trades some speed for flexibility.** It is an interpreter, so it is slower than C#. See [Performance](#performance).
- **A general tool instead of one more custom editor.** One language, narrowed down to each task, with a debugger built
  in, instead of a behaviour tree editor, a dialog graph and a wave editor.

## Performance

A script is compiled once, when its code changes, into a tree of C# closures. Variables live in slots of an array, not
in a dictionary, values are typed (no boxing of numbers, bools, structs or enums), and registered C# functions are
called through typed delegates. A run therefore allocates nothing unless the script says `alloc`, or a C# function it
calls allocates.

It is still an interpreter. A script that is only small math, or long expressions in a loop, runs several times slower
than the same C#. But most scripts spend their time in the C# functions they call, or waiting. When a script calls even
one heavy C# function, the interpreter's share hardly matters: the whole difference can be a few percent or less. A
coroutine or event that waits costs nothing until it is woken. Heavy loops over big data belong in C#.

The [Function Plotter](../unity/examples.md#function-plotter) sample measures it: a TinyLang curve and its C# twin,
thousands of calls per frame, with both timings on screen.

## The rest of the basics

- [Syntax rules](syntax.md): tabs, continued lines, comments, operators, enums, pairs and member access.
- [Primitives and instructions](primitives.md): the value types, strings, `in` and `out` rows, `log`.
- [Memory: alloc and reuse](memory.md): what allocates and how to avoid it.
- [Loops and selections](control-flow.md): `if`, `while`, `for`, `loop`, `break`, `continue`, `return`.
