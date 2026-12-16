using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SharedState;
using Tiny.Compiler;

namespace Tiny.Docs
{
	/// <summary>
	/// Keeps the GitHub Pages docs (docs/) working: every TinyLang block compiles and runs, every quoted C# block is
	/// code of this repository, and the C# examples of the pages run here (their text is what the pages quote).
	/// The Unity-flavoured blocks are checked by Tiny.Unity.Tests (DocsUnityTests).
	/// </summary>
	public class DocsTests
	{
		static readonly string[] Tags = { "", "shop", "unity" };
		static readonly string[] Kinds = { "method", "coroutine", "observable", "event", "none", "csharp" };

		public static IEnumerable<TestCaseData> CoreBlocks() => DocBlocks.Tiny("").Select(b => new TestCaseData(b).SetName("Docs " + b));
		public static IEnumerable<TestCaseData> ShopBlocks() => DocBlocks.Tiny("shop").Select(b => new TestCaseData(b).SetName("Docs " + b));

		/// <summary>The objects a docs script gets for its link rows and reference inputs.</summary>
		public static object MakeHost(Type type)
		{
			if (type == typeof(IBool)) return new Lever();
			if (type == typeof(IInt)) return new Score();
			if (type == typeof(IFloat)) return new Amount();
			if (type == typeof(IString)) return new Label();
			if (type == typeof(IEvent)) return new Signal();
			if (type.IsClass && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null) return Activator.CreateInstance(type);
			return null;
		}

		[Test]
		public void EveryTinyBlockSaysHowItIsChecked()
		{
			List<string> problems = new();
			foreach (DocBlock b in DocBlocks.All())
			{
				if (b.fence == "tiny" && b.check.Length == 0) problems.Add($"{b}: no <!-- check: ... --> above it");
				if (b.check.Length == 0) continue;
				if (!Kinds.Contains(b.check[0])) problems.Add($"{b}: unknown check '{b.check[0]}'");
				else if (b.check[0] == "csharp" ? b.check.Length != 2 : b.check.Length > 1 && !Tags.Contains(b.check[1])) problems.Add($"{b}: bad check '{string.Join(" ", b.check)}'");
			}
			Assert.That(problems, Is.Empty, string.Join("\n", problems));
			Assert.That(DocBlocks.Tiny("").Count(), Is.GreaterThan(10));
		}

		[TestCaseSource(nameof(CoreBlocks))]
		public void CoreBlock(DocBlock b) => Assert.That(DocBlocks.Check(b, TinyLang.Get<GameLang>(), MakeHost, true), Is.Null);

		[Test]
		public void WeatherLangDefines() => Assert.That(TinyLang.Get<WeatherLang>().Schema.FindType("IWeather"), Is.Not.Null);

[TestCaseSource(nameof(ShopBlocks))]
		public void ShopBlock(DocBlock b) => Assert.That(DocBlocks.Check(b, TinyLang.Get<ShopLang>(), MakeHost, true), Is.Null);

		[Test]
		public void CSharpBlocksAreRepositoryCode()
		{
			List<string> problems = DocBlocks.CSharpMismatches().ToList();
			Assert.That(problems, Is.Empty, string.Join("\n", problems));
		}

		// ---- The C# examples of docs/tinylang/index.md ------------------------------------------

		static string Printed(Action example)
		{
			TextWriter before = Console.Out;
			StringWriter text = new();
			Console.SetOut(text);
			try
			{
				example();
			}
			finally
			{
				Console.SetOut(before);
			}
			return text.ToString().Replace("\r\n", "\n");
		}

		[Test]
		public void MethodExample()
		{
			TinyMethod<GameLang, int, int> xpForLevel = new("""
				in int level = 1
				out int xp = 100 * level ^ 2
				""");
			int xp = xpForLevel.Run(3);   // 900
			Assert.That(xp, Is.EqualTo(900));
		}

		[Test]
		public void CoroutineExample()
		{
			string printed = Printed(() =>
			{
				Amount heat = new();
				TinyCoroutine<GameLang, float, int> heatUp = new("""
					link IFloat heat
					in float target = 100
					out int steps = 0
					while (heat < target)
						heat += 10
						steps++
						wait Seconds(0.5)
					""");
				heatUp.Refs["heat"] = heat;
				heatUp.Run(50, steps => Console.WriteLine($"Heated up in {steps} steps"));
				while (heatUp.IsRunning) heatUp.Tick(0.1f);   // in Unity the shared runner ticks it
			});
			Assert.That(printed, Is.EqualTo("Heated up in 5 steps\n"));
		}

		[Test]
		public void ObservableExample()
		{
			string printed = Printed(() =>
			{
				Lever leverA = new(), leverB = new();
				TinyObservable<GameLang, bool> doorOpen = new("""
					link IBool leverA
					link IBool leverB
					out bool open = leverA & leverB
					""");
				doorOpen.Refs["leverA"] = leverA;
				doorOpen.Refs["leverB"] = leverB;
				doorOpen.OnChanged += () => Console.WriteLine("Door open: " + doorOpen.Value);
				leverA.Value = true;
				leverB.Value = true;   // Door open: True
			});
			Assert.That(printed, Is.EqualTo("Door open: True\n"));
		}

		[Test]
		public void EventExample()
		{
			string printed = Printed(() =>
			{
				Signal hit = new();
				TinyEvent<GameLang, int> combo = new("""
					link IEvent hit
					out int count
					wait Raised(hit)
					count = 1
					task window = fork wait Seconds(2)
					task counter = fork loop
						wait Raised(hit)
						count++
						invoke
					wait window
					stop counter
					""");
				combo.Refs["hit"] = hit;
				combo.Invoked += count => Console.WriteLine($"Combo x{count}");
				combo.StartBroadcast();
				hit.Raise();
				hit.Raise();   // Combo x2
				hit.Raise();   // Combo x3
			});
			Assert.That(printed, Is.EqualTo("Combo x2\nCombo x3\n"));
		}

		[Test]
		public void ShopExample()
		{
			Item sword = new() { Price = 120 };
			Wallet wallet = new() { Gold = 100 };
			TinyMethod<ShopLang, (Item item, Wallet wallet), bool> buy = new("""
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
				""");
			Calendar.Day = 6;
			bool bought = buy.Run((sword, wallet));   // true: 90 gold on a weekend
			Assert.That(bought, Is.True);
			Assert.That(wallet.Gold, Is.EqualTo(10));
		}
	}
}
