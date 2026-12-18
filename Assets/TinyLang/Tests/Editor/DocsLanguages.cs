using System;
using System.Collections;
using System.Collections.Generic;
using SharedState;
using Tiny.Compiler;
using Tiny.Runtime;

// The C# code of the docs/ pages. The pages quote it (checked by DocsTests), so change both together.
namespace Tiny.Docs
{
	// ---- docs/languages/index.md and docs/core/ (GameLang) ----------------------------------

	public class GameLang : TinyLang
	{
		protected override void Define(TinyLangBuilder b)
		{
			TinyLibrary.AddMathBasics(b);   // Abs, Min, Max, Clamp, Round, Sin, Lerp, PI ...
			TinySharedState.Add(b);         // IBool, IInt, IFloat, IString states and IEvent
		}

		public readonly List<string> logged = new();
		public override void Log(string text) => logged.Add(text);   // log in scripts lands here
	}

	/// <summary>A minimal shared state, as a game keeps them (in Unity: the BoolState component, the Global Bool asset...).</summary>
	public class SimpleState<T> : IStateSettable<T>
	{
		T _value;

		public T Value
		{
			get => _value;
			set
			{
				if (!EqualityComparer<T>.Default.Equals(_value, value)) SetValueWithForcedInvoke(value);
			}
		}

		public event ValueChanged<T> ValueChangedFromTo;
		public event Action OnChanged;

		public void SetValueWithForcedInvoke(T value)
		{
			T old = _value;
			_value = value;
			ValueChangedFromTo?.Invoke(old, value);
			OnChanged?.Invoke();
		}
	}

	public class Lever : SimpleState<bool>, IBool { }
	public class Score : SimpleState<int>, IInt { }
	public class Amount : SimpleState<float>, IFloat { }
	public class Label : SimpleState<string>, IString { }

	public class Signal : IEvent
	{
		public event Action Raised;
		public float LastRaisedTime { get; private set; } = -1;

		public void Raise()
		{
			LastRaisedTime = 0;
			Raised?.Invoke();
		}
	}

	// ---- docs/languages/shared-state.md ----------------------------------------------------------

	public enum Weather { Sun, Rain }
	public interface IWeather : IStateSettable<Weather> { }

	public class WeatherLang : TinyLang
	{
		protected override void Define(TinyLangBuilder b)
		{
			TinySharedState.Add(b);
			b.AddEnum<Weather>();
			TinySharedState.AddState<IWeather, Weather>(b);   // link IWeather weather ... if (weather == Weather.Rain)
		}
	}

	// ---- docs/languages/custom-functionality.md -------------------------------------------------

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

	/// <summary>Percent off, but never below a lowest price.</summary>
	public struct Discount
	{
		public float Percent;
		public int Lowest;

		public Discount(float percent, int lowest)
		{
			Percent = percent;
			Lowest = lowest;
		}

		public int Apply(int price) => Math.Max(Lowest, (int)(price * (1 - Percent / 100)));
	}

	public static class Calendar
	{
		public static int Day = 1;
	}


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

		static int Min(ReadOnlySpan<int> values)
		{
			int min = int.MaxValue;
			foreach (int v in values) min = Math.Min(min, v);
			return min;
		}

		static IEnumerator Restock(Item item, int seconds)
		{
			for (int s = 0; s < seconds; s++)
			{
				yield return ProgressReport.Of((float)s / seconds);   // the Inspector's bar
				yield return 1f;                                      // one second
			}
			item.Price = 100;
		}

		public override void Log(string text) => Console.WriteLine(text);
	}
}
