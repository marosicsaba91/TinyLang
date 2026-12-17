# Primitives and instructions

## The value types

<!-- check: method -->
```tiny
int lives = 3               // C#'s int
float speed = 2.5           // C#'s float
bool ready = true
string name = "Ada"

float area = PI * speed ^ 2
int half = lives / 2            // 1: int / int stays int
float exact = (float) lives / 2 // 1.5
int rounded = Round(exact)      // 2: float never turns into int by itself
bool go = ready & lives > 0
string mood = go ? "ready" : "waiting"
lives -= 1
lives++
```

A variable declared without a value starts at its type's default, as in C# (`0`, `false`, `(0, 0)`), and keeps
its value from one run to the next (see [Values persist](#values-persist)).

## Strings

A string is C#'s `string`. A literal needs nothing, but building a new string allocates, so it is marked with
[`alloc`](memory.md). A literal may go on over several lines.

<!-- check: method -->
```tiny
int score = 1200
string name = "Ada"
string line = alloc name + " scored " + score    // + with a string makes text of any value
string multi = "A string can go on
	over several lines"
```

## log

`log` prints a string through the language's `Log(string)`: the console by default, the Unity console in Unity.

<!-- check: method -->
```tiny
int score = 1200
log alloc score               // a number turned into text allocates too
log alloc "Half: " + score / 2
log "A plain literal needs no alloc"
```

## in, out and link rows

The rows connect a script to C#. They stand at the top level of the script, anywhere, and run where they stand.

<!-- check: method -->
```tiny
in float damage = 10        // an input; the value is the default for test runs (Inspector, TinyLang.Run)
in bool critical = false
link IFloat armor           // an object given by C#, or picked in the Inspector
out float taken             // an output, read by C# when the run ends

float multiplier = critical ? 2 : 1
taken = Max(0, damage * multiplier - armor)
out bool blocked = taken == 0   // an out row may also compute its value
```

- **`in`** rows match the C# inputs, **`out`** rows the C# outputs, by position and type; the names are free. A
  missing or mismatched row is a compile error.
- An `in` value is set by the caller when the run starts. An `in` row of a reference type (`in Item item`) has no
  default: it gets its object only from C#.
- **`link`** rows are objects C# hands over by name (`Refs["armor"]`), or that the Inspector holds. The script can't
  assign the variable itself, but can use and change the object. `link` takes interfaces and classes the language
  registered, and `link list<T>`, `link set<T>`, `link map<K, T>`.
- How C# declares the matching types is on [The runtime objects](runtime.md).

## Values persist

A script instance keeps its variables from one run to the next. Only an explicit `= value` (or `Reset()` from C#)
resets one.

<!-- check: method -->
```tiny
out int calls
calls++                 // 1, 2, 3 ... on each call
int fresh = 0           // starts from 0 every run
int total += calls      // a compound declaration works on the kept value
```
