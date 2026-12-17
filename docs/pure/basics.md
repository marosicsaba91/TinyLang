# The language basics

## Philosophy

TinyLang is a companion to C#, not a language to build a program in. A script is the body of one entry point that C#
calls or listens to: it has no functions, classes or files of its own, and it sees only what its language registers.
C# keeps the systems; the script holds the small piece of logic that changes most often: a formula, a sequence, a
condition.

## Main features

- **C#'s types, C#'s rules.** `int`, `float`, `bool` and `string` are C#'s, `list<T>`, `set<T>` and `map<K, V>` are
  `List<T>`, `HashSet<T>` and `Dictionary<K, V>`, and every other type is a C# type the language registered. They keep
  their C# meaning: a value type (`int`, `float`, a registered struct such as `Vector3`) is copied on assignment, a
  reference type (a class, an interface, a collection) is shared. What a script changes on an object it got from C#,
  C# sees.
- **Static types.** Every variable has one type, checked before the script runs. Mistakes are compile errors with a
  line, not surprises at runtime.
- **Whitelisted access.** Nothing is found by reflection. A script reaches only the types, functions and properties its
  language registered, so it is safe, IL2CPP friendly and the code completion stays short.
- **Indentation blocks** (tabs), C-like expressions, no braces and no semicolons. See [Syntax rules](syntax.md).
- **Waiting and parallel work** in the language itself: `wait seconds 2`, `wait until door`, `fork`, `wait all a, b`.
- **Debuggable.** A run can be paused, stepped, edited and resumed; variables keep their values from run to run.
- **No hidden allocations.** Everything a script makes on the heap is marked with `alloc` (or refilled with `reuse`).
  See [Memory](memory.md).

## Performance

A script is compiled once, when its code changes, into a tree of C# closures. Variables live in slots of an array, not
in a dictionary, values are typed (no boxing of numbers, bools or structs), and registered C# functions are called
through typed delegates. A run therefore allocates nothing unless the script says `alloc`.

It is still an interpreter: pure arithmetic and loops are many times slower than the same C#. That is the price of
editing logic while the program runs, and it is small for what TinyLang is for: formulas, decisions and sequences that
spend most of their time in the C# functions they call, or waiting. A coroutine or event that waits costs nothing until
it is woken. Heavy loops over big data belong in C#.

The [Function Plotter](../unity/examples.md#function-plotter) sample measures it: a TinyLang curve and its C# twin,
thousands of calls per frame, with both timings on screen.

## The rest of the basics

- [Syntax rules](syntax.md): tabs, continued lines, comments, operators, enums, pairs and member access.
- [Primitives and instructions](primitives.md): the value types, strings, `in` and `out` rows, `log`.
- [Memory: alloc and reuse](memory.md): what allocates and how to avoid it.
- [Loops and selections](control-flow.md): `if`, `while`, `for`, `loop`, `break`, `continue`, `return`.
