# Collections

`list<T>`, `set<T>` and `map<K, V>` are built into every language, also the bare `TinyLang`. They are C#'s
`List<T>`, `HashSet<T>` and `Dictionary<K, V>`, so they are reference types: C# and the script share the same object.

A literal is typed by where it goes, and making one is an [allocation](../core/memory.md).

<!-- check: method -->
```tiny
list<int> scores = alloc [3, 1, 2]
scores.Add(5, 8)                     // Add, Insert, Remove, RemoveAt, Clear, Contains, IndexOf
scores[0] = 4
int n = scores.Count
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

list<int> buffer = reuse [1, 2, 3]   // refills the list the variable holds
```

- The item type is any type of the language: `list<Item>`, `map<string, state<bool>>`.
- The item of a `map` is a [pair](../core/syntax.md#pairs): `"apple": 3`.
- C# hands over its own collections as links: `link list<T>`, `link set<T>`, `link map<K, T>`.

<!-- check: method -->
```tiny
link list<state<bool>> switches
int on = 0
for (state<bool> s in switches)
	if (s)
		on++
```
