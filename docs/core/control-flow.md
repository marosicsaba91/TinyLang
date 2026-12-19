# Loops and selections

## if and else

<!-- check: method -->
```tiny
in int level = 1
out string rank = "Novice"

if (level >= 10)
	rank = "Veteran"
else if (level >= 5)
	rank = "Adept"
else
	rank = "Novice"
if (level < 0) return        // break, continue and return may stand on the if line
```

## Loops

<!-- check: method -->
```tiny
in int n = 10
out int evens = 0
out int odds = 0

for (int i = 1; i <= n; i++)
	if (i % 2 == 0)
		evens++
	else if (i == 7)
		continue
	else
		odds++

int k = 0
while (k < 3)
	k++
loop                         // while (true)
	k--
	if (k <= 0) break
```

- `for (init; condition; step)` like C#, `while (condition)`, and `loop` for a loop without a condition.
- `break` leaves the innermost loop, `continue` starts its next round.
- `return` ends the whole run (its forks too); the values set so far stay.
- Scripts can't freeze the program. A method whose loop never ends stops with an error after 100 000 statements. A
  coroutine or event that runs 10 000 statements without waiting yields to the next tick instead of freezing.

## return with a value

When the C# signature has exactly one output, `return value` gives it the value and ends the run. The script needs no
out row for it: the type comes from C# (here a `TinyMethod` whose output is a `string`), and the debugger names the
value after its C# tuple name, or `result`.

<!-- check: none -->
```tiny
in float health = 40

if (health <= 0) return "dead"
if (health < 50) return "hurt"
return "fine"
```

An out row is still allowed, and then `return value` sets it: `return "fine"` is `state = "fine"` and then `return`.
With no output, or with several (a tuple, one out row each), write `return` alone.

<!-- check: method -->
```tiny
in float health = 40
out string state

if (health <= 0) return "dead"
return "fine"
```

## for in

`for (T x in collection)` goes over a list, a set or anything enumerable the language registered; over a map it takes a
key and a value. It allocates nothing on a rerun: the loop copies the items into a list of its own, made once and
reused. Changing the collection inside a loop over it is a compile error: make the changes after the loop.

<!-- check: method -->
```tiny
list<int> scores = alloc [3, 1, 2]
map<string, int> stock = alloc ["apple": 3, "pear": 0]

int total = 0
for (int s in scores)
	total += s
for (string fruit, int count in stock)
	log alloc fruit + ": " + count
```

More on lists, sets and maps: [Collections](../languages/collections.md).
