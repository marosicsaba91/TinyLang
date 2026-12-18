using NUnit.Framework;
using SharedState;
using Tiny.Docs;

namespace Tiny.Compiler.Tests
{
	public class SharedStateTests
	{
		[Test]
		public void NumberReadsBoolIntAndFloatStatesAsFloat()
		{
			Lever lever = new();
			Score score = new();
			Amount amount = new();
			TinyObservable<GameLang, float> sum = new("link INumber a\nlink INumber b\nlink INumber c\nout float sum = a + b + c");
			sum.Refs["a"] = lever;
			sum.Refs["b"] = score;
			sum.Refs["c"] = amount;
			int changes = 0;
			sum.OnChanged += () => changes++;
			lever.Value = true;
			score.Value = 2;
			amount.Value = 0.5f;
			Assert.That(sum.Value, Is.EqualTo(3.5f));
			Assert.That(changes, Is.EqualTo(3));
		}
	}
}
