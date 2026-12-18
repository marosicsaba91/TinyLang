# Memory: alloc and reuse

TinyLang itself makes no garbage unless a script asks for it (C# functions it calls may). Everything a script makes on the heap is marked with
`alloc`; without it, an allocating expression is a compile error. One `alloc` covers the whole expression after it.

Literals, value types (numbers, bools, structs such as `Vector3`, enums) and what C# functions do inside need no mark:
they make no garbage. A struct variable keeps one box of its own and overwrites it, and every enum value is made once.
What needs a mark:

- building a string: `alloc "Score: " + score`
- a collection literal: `alloc [1, 2, 3]`
- a new object of a registered class: `alloc (…)`

One exception is left: a `pair` holds its key and value as objects, so making a pair of numbers allocates a little
without a mark. To go over a map, write `for (K k, V v in map)`, which allocates nothing, rather than a `pair`
loop variable.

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
object is reset by the reset function its language registered. Only the first run allocates. `reuse` on an object
whose class has no reset function registered is a compile error.

<!-- check: method -->
```tiny
list<int> buffer = reuse [1, 2, 3]   // no new list after the first run
buffer.Add(4)
```

## Why it matters

A script that runs often, for example every frame (a per-frame coroutine, a method called by a plotter), should run
without `alloc`, or with `reuse`. The compiler makes every allocation of TinyLang's own visible, so the cost of a line
is never hidden: look for `alloc`, and for the C# functions the line calls, which may allocate inside.
