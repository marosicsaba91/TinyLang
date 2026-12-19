# Syntax rules

## Lines and blocks

One statement per line, no semicolons. A block is indented one tab deeper than the line that opens it, like Python
with tabs only. Spaces don't indent: indentation is easy to get wrong by accident, and the classic cause is a mix of
spaces and tabs that looks right but isn't. Tabs only, so mixed indentation can't happen. A block can't be empty: a
line that opens one needs at least one statement under it. In the Unity Inspector, colored
[indent guides](../unity/editor.md#code-box) show which lines belong to which block.

A statement may go on over several lines: each line after the first is indented exactly one tab deeper than the
statement's first line. A line that opens a block (`if`, `else`, `while`, `for`, `loop`, `fork`) must fit on one line,
though: wrapped, it would sit at the same depth as its own body. Put a long condition in a variable first.

<!-- check: method -->
```tiny
in int n = 10
out int total = 0

for (int i = 1; i <= n; i++)
	if (i % 2 == 0)
		total += i

int score = total * 100 +
	n                        // continues the line above

bool big = score > 500 &
	total > 20               // a long condition goes in a variable
if (big)
	total = 0
```

## Comments

Block comments nest, unlike C#'s. So you can comment out a chunk that already holds a block comment, which comes
in handy when you tweak and test live.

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

**Careful, C# developers:**

- `&` and `|` are the lazy (short-circuit) and / or, like C#'s `&&` and `||`. The right side runs only when needed.
- `^` is power, not XOR.
- Unary minus binds tighter than `^`: `-2 ^ 2` is `4`, not `-4`. Write `-(2 ^ 2)` for `-4`.
- `int ^ int` stays an `int`, so `2 ^ -1` is `0`. Make one side a `float` for a fraction: `2 ^ -1.0` or
  `(float)2 ^ -1` is `0.5`.

## Names

Declare before use, and no shadowing: a name means one variable in a script (see
[one value per variable](basics.md#philosophy)). Block variables can only be accessed in their block; they keep their
value, though (see [Values persist](primitives.md#values-persist)). Globals a language registers (`PI`, `time`) are read-only.

## Member access

`.` reads and sets what the language registered for a type: properties (`item.Price`), methods (`wallet.CanPay(10)`)
and the fields of value types (`p.x`). A class's fields are reachable only through the properties the language
registers for them. A value type is a copy, so setting a member of one changes that variable only.

## Enums

An enum the language registered is named like C#: `Rarity.Rare`, compared with `==` and `!=`. The rest is
TinyLang's own (in C# you would cast and call `Enum.GetValues`): `r.Value` is its `int`, `Rarity(2)` makes one from an
`int`, and `Rarity.All()` lists every value.

Where the type is clear from the other side, the value can leave it out, like in Swift: `.Rare`. That works after `==`
or `!=` with an enum, in an assignment, a declaration or a row's default of an enum type, as a function's enum
argument, and inside a list, a map or `?:` going to one. Anywhere else (`log .Rare`, `"x" + .Rare`) the type is
unknown, and it is a compile error that asks for `Rarity.Rare`.

<!-- check: method shop -->
```tiny
in Item item
out bool special = item.Rarity != Rarity.Common

Rarity best = Rarity(2)              // Rarity.Epic
Rarity common = .Common              // the type comes from the variable
bool isEpic = item.Rarity == .Epic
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

A C# function the language registered may return a tuple; its results go into several variables at once:

<!-- check: method shop -->
```tiny
int each
int left
(each, left) = Share(250, 3)
```
