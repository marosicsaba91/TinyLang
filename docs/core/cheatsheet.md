# Cheat sheet

The whole language on one page: one script per runtime object, each a tour of what that kind can do. The comments
are the headings. Every script compiles and runs in `GameLang` (the math functions and the shared states).

<div class="tabs" markdown="1">

<div class="tab" data-tab="Method" markdown="1">

<!-- check: method -->
```tiny
// ---- Rows: inputs, outputs, links ----
in int level = 3               // the value is the default for test runs
in float damage = 10
link state<float> armor              // an object C# hands over
out int xp
out string rank = "Novice"     // an out row may compute its value

// ---- Values and operators ----
int lives = 3                  // int, float, bool, string
float exact = (float) lives / 2   // 1.5; int / int stays int
int rounded = Round(exact)     // float never turns into int by itself
float area = PI * exact ^ 2    // ^ is power, before * and /
bool alive = lives > 0 & !(damage > 100)   // & | !, lazy
string mood = alive ? "ready" : "out"
lives -= 1                     // = += -= *= /= ^=
lives++                        // ++ and -- are statements

// ---- Selections ----
xp = 100 * level ^ 2
if (level >= 10)
	rank = "Veteran"
else if (level >= 5)
	rank = "Adept"

// ---- Loops ----
int evens = 0
for (int i = 1; i <= level; i++)
	if (i % 2 == 1) continue
	evens++
int k = 0
while (k < 3)
	k++
loop                           // while (true)
	k--
	if (k <= 0) break

// ---- Text and memory ----
string line = alloc "Level " + level + " is " + rank   // building text allocates
log line
list<int> scores = alloc [3, 1, 2]
list<int> buffer = reuse [1, 2, 3]   // refills: no new list after the first run
map<string, int> stock = alloc ["apple": 3, "pear": 0]
for (string fruit, int count in stock)
	log alloc fruit + ": " + count
pair<string, int> best = "apple": stock["apple"]

// ---- Links and C# functions ----
float taken = Max(0, damage - armor)

// ---- Values persist ----
int calls += 1                 // kept from the last run
int fresh = 0                  // reset every run
```

</div>

<div class="tab" data-tab="Coroutine" markdown="1">

<!-- check: coroutine -->
```tiny
// ---- Rows ----
link state<bool> doorOpen
link state<float> heat
link IEvent bell
in float delay = 1
out int steps

// ---- Waits ----
wait seconds delay
wait until doorOpen & heat > 3     // checked again only when a state changes
wait until any doorOpen, heat > 10
wait until change heat             // the next change
wait Raised(bell)                  // a wait from a library

// ---- Progress ----
for (int i = 0; i < 4; i++)
	prog = ((wait seconds 0.5) + i) / 4   // a wait is a float: its progress

// ---- Forks and tasks ----
task clock = fork loop
	steps++
	wait seconds 0.1
task limit = fork wait seconds 10
task reach = fork wait until !doorOpen
wait any reach, limit              // wait t, wait all a, b, wait any a, b
stop clock, reach, limit

// ---- Looping until stopped ----
loop
	heat -= 1
	if (heat <= 0) break
	wait seconds 1
```

</div>

<div class="tab" data-tab="Observable" markdown="1">

<!-- check: observable -->
```tiny
// ---- Rows: no in, only links and outs ----
link state<int> hp
link state<int> maxHp
link state<bool> shielded
out float ratio
out string status = "Fine"

// ---- Pure computation: no waits, no fork, links are read-only ----
float current = hp
ratio = Clamp01(current / Max(1, maxHp))
if (shielded)
	status = "Shielded"
else if (ratio < 0.25)
	status = "Low"

// ---- Runs again when an IChanging link changes, while C# listens ----
```

</div>

<div class="tab" data-tab="Event" markdown="1">

<!-- check: event -->
```tiny
// ---- Rows: no in, only links and outs ----
link state<int> score
link IEvent hit
out int combo

// ---- Every pass must wait ----
wait until subscribers > 0         // the number of C# listeners
wait Raised(hit)
combo = 1

// ---- Forks are joined or stopped before the pass ends ----
task window = fork wait seconds 2
task counter = fork loop
	wait Raised(hit)
	combo++
	invoke                         // raises Invoked with the out values
wait window
stop counter

// ---- The pass ends: the code starts over while broadcasting ----
```

</div>

</div>

## Rules worth knowing

- **Declare before use**, and no shadowing: a name means one variable. Block variables can only be accessed in their block (they keep their value).
- **Types are strict.** `int` converts to `float` by itself, never back: use `(int)`, `Round`, `Floor` or `Ceil`.
- **Tabs, not spaces**, for indentation; a block can't be empty. A continued line is one tab deeper.
- **One wait per statement**, only in coroutines and events.
- **Allocation is explicit**: `alloc` for new collections, objects and strings; `reuse` to refill.
- **Several results** from one C# call: `(each, left) = Share(gold, 3)`.
- **Globals are read-only**; shared states are the way to write shared values.
