# Memory: alloc and reuse

TinyLang runs without garbage unless a script asks for it. Everything a script makes on the heap is marked with
`alloc`; without it, an allocating expression is a compile error. One `alloc` covers the whole expression after it.

Literals, value types (numbers, bools, structs, pairs) and what C# functions do inside need no mark. What needs one:

- building a string: `alloc "Score: " + score`
- a collection literal: `alloc [1, 2, 3]`
- a new object of a registered class: `alloc (…)`

<!-- check: method -->
```tiny
int score = 1200
string line = alloc "Score: " + score
list<int> scores = alloc [3, 1, 2]
map<string, int> stock = alloc ["apple": 3]
log alloc "Items: " + scores.Count
```

## reuse

`reuse` refills what the variable already holds instead of making a new one: a list is cleared and filled again, an
object is reset by the reset function its language registered. Only the first run allocates.

<!-- check: method -->
```tiny
list<int> buffer = reuse [1, 2, 3]   // no new list after the first run
buffer.Add(4)
```

## Why it matters

A script that runs every frame (a per-frame coroutine, a method called by a plotter) should run without `alloc`, or
with `reuse`. The compiler makes every allocation visible, so the cost of a line is never hidden: look for `alloc`.
