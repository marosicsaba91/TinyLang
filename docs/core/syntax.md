# Syntax rules

## Lines and blocks

One statement per line, no semicolons. A block is indented one tab deeper than the line that opens it, like Python
with tabs only (spaces don't indent). A block can't be empty: write `;` for an empty body.

A statement may go on over several lines: each line after the first is indented exactly one tab deeper than the
statement's first line.

<!-- check: method -->
```tiny
in int n = 10
out int total = 0

for (int i = 1; i <= n; i++)
	if (i % 2 == 0)
		total += i
	else
		;                    // an empty body

int score = total * 100 +
	n                        // continues the line above
```

## Comments

<!-- check: method -->
```tiny
// To the end of the line
int lives = 3 /* inline, /* nested */ and
	multi-line */
```

## Operators

| Operators | Meaning |
|---|---|
| `+ - * / %` | Arithmetic, like C#: `int / int` stays an `int` (`3 / 2` is `1`). |
| `^` | Power, before `*` and `/` (`PI * r ^ 2`); `int ^ int` stays an `int` (`2 ^ -1` is `0`, `2 ^ -1.0` is `0.5`). |
| `== != < <= > >=` | Comparison. |
| `& \| !` | The lazy and / or / not of `bool`s. There is no `&&` or `\|\|`. |
| `c ? a : b` | Choice. |
| `= += -= *= /= ^=` | Assignment, also of a property or an item. |
| `++ --` | Statements of their own (`lives++`), not values. |
| `(float) x`, `(int) x` | Casts, like C#. `(int)` truncates. |

An operator's type depends only on its operand types, and `int` converts to `float` by itself, never back: use
`(int)`, `Round`, `Floor` or `Ceil`.

## Names

Declare before use, and no shadowing: a name means one variable in a script. Block variables live in their block.
Globals a language registers (`PI`, `time`) are read-only.

## Member access

`.` reads and sets what the language registered for a type: properties (`item.Price`), methods (`wallet.CanPay(10)`)
and the fields of value types (`p.x`). A value type is a copy, so setting a member of one changes that variable only.

## Enums

An enum the language registered is written like C#: `Rarity.Rare`, compared with `==` and `!=`. `r.Value` is its
`int`, `Rarity(2)` makes one from an `int`, and `Rarity.All()` lists every value.

<!-- check: method shop -->
```tiny
in Item item
out bool special = item.Rarity != Rarity.Common

Rarity best = Rarity(2)              // Rarity.Epic
int rank = item.Rarity.Value         // 0, 1 or 2
for (Rarity r in Rarity.All())
	if (r == item.Rarity)
		log alloc "Rarity " + r
```

## Pairs

`key: value` is a `pair<K, V>`, read with `.key` and `.value`. It is a value type, and the item of a `map`.

<!-- check: method -->
```tiny
pair<string, int> best = "apple": 5
string fruit = best.key
int count = best.value
map<string, int> stock = alloc ["apple": 3, "pear": 0]
```

## Several results at once

A C# function the language registered may return a tuple; its results go into several places at once:

<!-- check: method shop -->
```tiny
int each
int left
(each, left) = Share(250, 3)
```
