[Home](../index.md) › [Language details](index.md) · **Language** · [Custom languages](custom-languages.md) · [Libraries](libraries.md)

# Language cheatsheet

Every example on this page compiles and runs in the docs' test language, `GameLang`: a bare `TinyLang` plus the
[math functions and the shared states](libraries.md). The comment above each one names the entry point it is written
for. A bare `TinyLang` has only the operators and the waits `Seconds`, `until` and `all` / `any`: functions such as
`Max` or `Round` come from the libraries a language adds.

- [Basics](#basics): for every entry point
- [Method](#method) · [Coroutine](#coroutine) · [Observable](#observable) · [Event](#event)
- [Rules worth knowing](#rules-worth-knowing)

## Basics

### Values and operators

<!-- check: method -->
```tiny
// Comments: to the end of the line, or /* inline, /* nested */ and multi-line */
int lives = 3              // int, float, bool, string
float speed = 2.5
bool ready = true
string name = "Ada"

float area = PI * speed ^ 2     // ^ is power, before * and /
int half = lives / 2            // 1: int / int stays int
float exact = (float) lives / 2 // 1.5: casts like C#; (int) truncates
int rounded = Round(exact)      // 2: float never turns into int by itself
bool go = ready & lives > 0     // & | ! are the lazy and / or / not; no && or ||
string mood = go ? "ready" : "waiting"
lives -= 1                      // = += -= *= /= ^=
lives++                         // ++ and -- are statements of their own
```

### Text and alloc

Everything a script makes on the heap is marked with `alloc`, otherwise it is a compile error. One `alloc` covers the
whole expression after it. Literals, value types and what C# functions do inside need no mark.

<!-- check: method -->
```tiny
int score = 1200
string name = "Ada"
string line = alloc name + " scored " + score    // building a string allocates
log line                                         // log prints any value
log alloc "Half: " + score / 2
log "A plain literal needs no alloc"
string multi = "A string can go on
	over several lines"
```

`log` goes to the language's `Log(string)`: the console by default, the Unity console in Unity.

### Control flow

Blocks are indented with one tab, like Python with tabs only. A statement may continue on lines indented exactly one
tab deeper.

<!-- check: method -->
```tiny
in int n = 10
out int evens = 0
out int odds = 0

for (int i = 1; i <= n; i++)
	if (i % 2 == 0)
		evens++
	else if (i == 7)
		continue             // break, continue and return may stand on the if line
	else
		odds++

int k = 0
while (k < 3)
	k++
loop                         // while (true)
	k--
	if (k <= 0) break

int total = evens * 100 +
	odds                     // continues the line above
if (total < 0) return        // ends the whole run
```

### Collections and pairs

`list<T>`, `set<T>` and `map<K, V>` are C#'s `List<T>`, `HashSet<T>` and `Dictionary<K, V>`. A literal is typed by
where it goes, and making one is an allocation.

<!-- check: method -->
```tiny
list<int> scores = alloc [3, 1, 2]
scores.Add(5, 8)                     // Add, Insert, Remove, RemoveAt, Clear, Contains, IndexOf
scores[0] = 4
set<string> tags = alloc ["fire", "ice"]
map<string, int> stock = alloc ["apple": 3, "pear": 0]
stock["apple"] += 2                  // only changes a key that is there
stock.Add("plum": 7)                 // only adds
stock.Merge("pear": 1, "fig": 2)     // adds or overwrites

int total = 0
for (int s in scores)
	total += s
for (string fruit, int count in stock)
	log alloc fruit + ": " + count
if (tags.Contains("ice"))
	log alloc "items: " + scores.Count

pair<string, int> best = "apple": stock["apple"]
log alloc best.key + " = " + best.value

list<int> buffer = reuse [1, 2, 3]   // refills the list the variable holds: no new list after the first run
```

### Rows: in, out and link

The rows connect a script to C#. They stand at the top level, anywhere, and run where they stand.

<!-- check: method -->
```tiny
in float damage = 10        // an input; the value is the default for test runs from the Inspector
in bool critical = false
link IFloat armor           // an object given by C# or picked in the Inspector, read-only
out float taken             // an output, read by C# when the run ends

float multiplier = critical ? 2 : 1
taken = Max(0, damage * multiplier - armor)
out bool blocked = taken == 0   // an out row may also compute its value
```

- `in` rows match the C# inputs and `out` rows the C# outputs, by position and type.
- `link` takes interfaces and classes the language registered, also `link list<T>`, `link set<T>` and
  `link map<K, T>`.
- An `in` row of a reference type (`in Item item`) has no default: it gets its object only from C#.

### Values persist

A script instance keeps its variables from one run to the next. Only an explicit `= value` (or `Reset()`) resets one.

<!-- check: method -->
```tiny
out int calls
calls++                 // 1, 2, 3 ... on each call
int fresh = 0           // starts from 0 every run
int total += calls      // a compound declaration works on the kept value
```

## Method

Runs to its end in one call: no waits, no `fork`. A loop that never ends stops with an error after 100 000 statements.

<!-- check: method -->
```tiny
in int level = 1
out int xp
out string rank = "Novice"

xp = 100 * level ^ 2
if (level >= 10)
	rank = "Veteran"
else if (level >= 5)
	rank = "Adept"
```

## Coroutine

A coroutine can wait. Every pause starts with `wait`, and nothing else pauses.

<!-- check: coroutine -->
```tiny
link IBool doorOpen
in float delay = 1
out int opened

wait Seconds(delay)
doorOpen = true          // setting a shared state sets its value
opened++
wait until !doorOpen     // checked again only when doorOpen changes
log "closed again"
```

### Waits

<!-- check: coroutine -->
```tiny
link IBool a
link IBool b
link IFloat level
link IEvent bell

wait Seconds(0.5)
wait until a & level > 3        // until a condition is true
wait until all a, b             // a & b
wait until any a, b             // a | b
wait until change level         // until the value changes
wait until change all a, b      // each changed at least once
wait until change any a, b
wait Raised(bell)               // waits that a library adds
wait Changed(level)
```

In Unity, `wait Frame()` waits for the next frame, and a language can register C# coroutines as waits
(`wait Spawn(left, 10)`). Calling a waiting function without `wait` is a compile error.

### Parallel tasks: fork

`fork` starts the indented block next to the main code. Tasks take turns one statement at a time, so there are no
races. `wait` joins them, `stop` ends them.

<!-- check: coroutine -->
```tiny
link IBool goal
out float elapsed

task clock = fork loop                    // fork loop, fork while (...), fork for (...)
	elapsed += 0.1
	wait Seconds(0.1)
task reach = fork wait until goal         // one wait on the fork line
task limit = fork wait Seconds(10)
task hint = fork                          // or a block
	wait Seconds(5)
	log "Hint: the goal is behind you"

wait any reach, limit                     // also: wait t, wait all a, b, wait all list
stop clock, reach, limit, hint
log goal ? "Made it" : "Too slow"
```

- `stop fork` ends the fork block it is in; `stop a, b` ends tasks from anywhere.
- `IsRunning(t)` and `Progress(t)` read a task, and a task converts to `bool` as "finished".
- A `fork` inside a loop must be joined or stopped in the same round.

### Progress

`prog` is a built-in float per flow (the main code and each fork block). C# reads the main one as `Progress`; the
Inspector shows them as bars. A wait is also a float: its own progress, 0 to 1.

<!-- check: coroutine -->
```tiny
in int steps = 4
for (int i = 0; i < steps; i++)
	prog = (wait Seconds(0.5) + i) / steps   // the line runs again on every frame of the wait
```

## Observable

No inputs, no waits, no `fork`, and it can't change its links: it only computes its `out` rows from them. While C#
listens to it, a change of a linked shared state runs it again.

<!-- check: observable -->
```tiny
link IInt hp
link IInt maxHp
out float ratio
out bool low

float current = hp
ratio = Clamp01(current / Max(1, maxHp))
low = ratio < 0.25
```

## Event

No inputs. It runs over and over while broadcasting, and `invoke` hands its `out` values to C#. Every way through the
main code must wait, and every fork needs a task variable that is waited for or stopped before the pass ends.

<!-- check: event -->
```tiny
link IInt score
out int milestone

wait until change score
if (score >= milestone + 100)
	milestone = score / 100 * 100
	invoke                      // raises Invoked with the out values
```

A timer, and an event that sleeps while nobody listens:

<!-- check: event -->
```tiny
out int ticks

wait until subscribers > 0      // the number of C# listeners
task timer = fork loop
	wait Seconds(1)
	ticks++
	invoke
	if (subscribers == 0)
		stop fork
wait timer
```

## Rules worth knowing

- **Declare before use**, and no shadowing: a name means one variable. Block variables live in their block.
- **Types are strict.** `int` converts to `float` by itself, never back: use `(int)`, `Round`, `Floor` or `Ceil`.
  An operator's type depends only on its operand types (`2 ^ -1` is `0`, `2 ^ -1.0` is `0.5`).
- **Tabs, not spaces**, for indentation; a block can't be empty (write `;` for an empty body).
- **One wait per statement.** A wait can be the value of an assignment (`prog = …`) but not inside a condition, a
  `+=` or an argument of a call that returns nothing.
- **Allocation is explicit**: `alloc` for new collections, objects and strings; `reuse` to refill what a variable holds.
- **Several results** from one C# call are taken apart at once: `(pos, velocity) = SmoothDamp(pos, goal, velocity, 0.3)`.
- **Globals are read-only**; shared states are the way to write shared values.
- A coroutine or event that runs 10 000 statements without waiting yields to the next tick instead of freezing.
