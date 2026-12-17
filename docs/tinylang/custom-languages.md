[Home](../index.md) › [Language details](index.md) · [Language](language.md) · **Custom languages** · [Libraries](libraries.md)

# Custom languages

A language is a `TinyLang` subclass. Its `Define` lists everything its scripts may use; nothing else is visible. Make one
language per task, as small as the task: a damage formula needs a few numbers and functions, a tutorial needs the
shared states and time. A small language keeps the scripts safe, the code completion short, and a designer can't reach
into systems the script has no business with.

- The base `TinyLang` has only the operators, `log`, `wait Seconds`, `wait until`, tasks and collections.
- `TinyLang.Get<T>()` gives the one shared instance of a language, built on first use. A mistake in `Define` throws an
  `InvalidOperationException` naming the language whenever it is used (the Inspector shows it as an error).
- A language can build on another: derive from it and call `base.Define(b)` first, or don't call it and register a
  narrower set (the Function Plotter's `PlotLang` derives from `UniLang` but registers only curve math).
- Registration takes typed lambdas, so there is no reflection, no code generation, and it works with IL2CPP.

## An example: a shop

The C# side of a small game: items, a wallet, a discount and a day counter.

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsLanguages.cs -->
```csharp
public enum Rarity { Common, Rare, Epic }

public class Item
{
    public string Name = "Sword";
    public Rarity Rarity;
    public int Price = 100;
}

public class Wallet
{
    public int Gold = 250;
}
```

The language makes a chosen part of it visible to scripts:

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsLanguages.cs -->
```csharp
public class ShopLang : TinyLang
{
    protected override void Define(TinyLangBuilder b)
    {
        TinyLibrary.AddMathBasics(b);

        // An enum: Rarity.Rare, compared with == and !=
        b.AddEnum<Rarity>();

        // A class: scripts hold it, read and set what is registered
        b.AddClass<Item>();
        b.AddProperty("Name", (Item i) => i.Name);
        b.AddProperty("Rarity", (Item i) => i.Rarity);
        b.AddProperty("Price", (Item i) => i.Price, (Item i, int p) => i.Price = p);

        b.AddClass<Wallet>();
        b.AddProperty("Gold", (Wallet w) => w.Gold, (Wallet w, int g) => w.Gold = g);
        b.AddMethod("CanPay", (Wallet w, int price) => w.Gold >= price);

        // A value type with a literal: Discount d = (20, 50)
        b.AddValueType<Discount>()
            .Constructor((float percent, int lowest) => new Discount(percent, lowest))
            .Text(d => d.Percent + "% off");
        b.AddMethod("Apply", (Discount d, int price) => d.Apply(price));

        // Functions: any number of values through a span, several results as a tuple
        b.AddFunction("IsWeekend", (int day) => day % 7 >= 5);
        b.AddFunction("Cheapest", (ReadOnlySpan<int> prices) => Min(prices));
        b.AddFunction("Share", (int gold, int people) => (gold / people, gold % people));

        // A read-only global, read again on every use
        b.AddGlobal("day", () => Calendar.Day);

        // A wait: a C# coroutine
        b.AddCoroutine("Restock", (Item i, int seconds) => Restock(i, seconds));
    }
```

C# calls a script of it like any other entry point:

<!-- check: csharp Assets/TinyLang/Tests/Editor/DocsTests.cs -->
```csharp
TinyMethod<ShopLang, (Item item, Wallet wallet), bool> buy = new(File.ReadAllText("buy.tiny"));
Calendar.Day = 6;
bool bought = buy.Run((sword, wallet));   // true: 90 gold on a weekend
```

<!-- check: method shop buy.tiny -->
```tiny
in Item item
in Wallet wallet
out bool bought = false

Discount sale = (25, 50)
int price = item.Price
if (item.Rarity == Rarity.Common & IsWeekend(day))
	price = sale.Apply(price)
if (wallet.CanPay(price))
	wallet.Gold -= price
	bought = true
```

The rest of `ShopLang` in scripts:

<!-- check: coroutine shop -->
```tiny
link Item item
link Wallet wallet

int lowest = Cheapest(120, 80, item.Price)   // as many values as you like
int each
int left
(each, left) = Share(wallet.Gold, 3)         // a tuple result goes into several places at once
log alloc "Each gets " + each + ", " + left + " left over"

item.Price = 0
wait Restock(item, 3)                         // a registered C# coroutine
log alloc item.Name + " is back for " + item.Price
```

## What a language can register

| C# | In scripts |
|---|---|
| `b.AddInterface<IStats>()`, `b.AddClass<Item>()` | An object type: `link IStats target`, `in Item item`, variables. Used by reference. |
| `b.AddValueType<Discount>().Constructor((float p, int l) => …).Text(d => …)` | A struct with a literal `(25, 50)` or `Discount(25, 50)`; `Text` is how it prints. A class with a constructor is made with `alloc (…)`. |
| `.Constructor(make, reset)` | `reuse (…)` calls `reset` on the object the variable holds instead of making a new one. |
| `b.AddEnum<Rarity>()` | `Rarity.Rare`, `r.Value` (the int), `Rarity(2)`, `Rarity.All()`. |
| `b.AddType<T>()` | Picks the right one of the above. |
| `b.AddFunction("Name", (A a, B b) => …)` | `Name(a, b)`: 0 to 5 parameters, `Func` returns a value, `Action` doesn't. Overloads are fine. |
| `(ReadOnlySpan<T> values) => …`, also after one fixed parameter | `Name(1, 2, 3)`: any number of values, no allocation. |
| A lambda returning a tuple `(a, b)` | `(x, y) = Name(…)`: the results go into variables, properties or items at once. |
| `b.AddProperty("Gold", get)`, `b.AddProperty("Gold", get, set)` | `w.Gold`, `w.Gold = 3`, `w.Gold += 3`. A struct's setter returns the changed copy. |
| `b.AddMethod("CanPay", (Wallet w, int p) => …)` | `w.CanPay(10)`. |
| `b.AddGlobal("day", () => …)` | A read-only global, read on every use. |
| `b.AddOperator(BinaryOperator.Add, (A a, B b) => …)` | `a + b`; also unary operators. A registered operator wins over the built-in one. |
| `b.AddCast((A a) => (B)…, isImplicit)` | `(B) a`, or without the cast when implicit. |
| `b.AddValue((S s) => s.Value, (s, v) => s.Value = v)` | The object converts to its value and assigning a value sets it (how shared states work). |
| `b.AddCoroutine("Name", (…) => IEnumerator)` | `wait Name(…)`. `yield return null` is a tick, a number that many seconds, `ProgressReport.Of(p)` its progress. |
| `b.AddWait("Name", (…) => new MyWait(…))`, `b.AddReusableWait<MyWait>("Name")` | `wait Name(…)` ended by a `TinyWait` subclass (below). |
| `b.AddWait("Name", (Action resume) => …)` | `wait Name()` ended when C# calls `resume`. |
| A parameter of type `object` | Takes any value (shown as `any`); `b.Text(value)` gives its text as `+` would. |

A `TinyWait` subscribes in `Begin`, unsubscribes in `End`, and calls `Complete()` to resume the script, at once and
inside the call that ended it. This is the shared events' `wait Raised(e)`:

<!-- check: csharp Assets/TinyLang-SharedState/TinySharedState.cs -->
```csharp
sealed class RaiseWait(IEvent e) : TinyWait
{
    protected override void Begin() => e.Raised += Complete;
    protected override void End() => e.Raised -= Complete;
}
```

A wait that needs time calls `StartTicking()` in `Begin` and gets `Tick(deltaTime)` calls from the host (in Unity, the
shared runner).

## Overridable members

| Member | Use |
|---|---|
| `Define(TinyLangBuilder b)` | The registrations. |
| `Log(string text)` | Where `log` writes. The core writes to the console, `UniLang` to the Unity console. |
| `DisplayName` | The name the Inspector shows. |
| `ToRuntime(object)`, `ToHost(object, Type)` | Value conversion at the boundary (`UniLang` turns destroyed Unity objects into none). |
