using System;
using System.Linq;
using NUnit.Framework;
using Tiny.Docs;

namespace Tiny.Compiler.Tests
{
	public class SharedStateTests
	{
		/// <summary>Only readable: a computed state.</summary>
		sealed class ReadOnlyState<T>(T value) : IGetState<T>
		{
			public T Value => value;
			public event Action OnChanged { add { } remove { } }
		}

		/// <summary>Only settable: a sink.</summary>
		sealed class Sink<T> : ISetState<T>
		{
			public T last;
			public T Value { set => last = value; }
		}

		static VariableSymbol Link(TinyScript script, string name) => script.GetCompiled().variables.First(v => v.name == name);

		[Test]
		public void AStateIsUsedLikeItsValue()
		{
			Lever lever = new();
			Score score = new() { Value = 2 };
			TinyMethod<GameLang, ValueTuple, float> method = new("link state<bool> lever\nlink state<int> score\nlever = !lever\nscore += 3\nreturn score * 0.5 + (lever ? 1 : 0)");
			method.Refs["lever"] = lever;
			method.Refs["score"] = score;
			Assert.That(method.Run(default), Is.EqualTo(3.5f));
			Assert.That(lever.Value, Is.True);
			Assert.That(score.Value, Is.EqualTo(5));
		}

		[Test]
		public void AStateOfAnEnumComparesWithItsValues()
		{
			SimpleState<Weather> weather = new() { Value = Weather.Rain };
			TinyMethod<WeatherLang, ValueTuple, bool> method = new("link state<Weather> weather\nreturn weather == .Rain & weather.Value != Weather.Sun");
			method.Refs["weather"] = weather;
			Assert.That(method.Run(default), Is.True);
		}

		[Test]
		public void TwoStatesCompareTheirValues()
		{
			TinyMethod<GameLang, ValueTuple, bool> method = new("link state<int> a\nlink state<int> b\nreturn a == b");
			method.Refs["a"] = new Score { Value = 4 };
			method.Refs["b"] = new Score { Value = 4 };
			Assert.That(method.Run(default), Is.True);
		}

		[Test]
		public void AnObservableHearsItsStates()
		{
			Lever lever = new();
			Amount amount = new() { Value = 1 };
			TinyObservable<GameLang, float> sum = new("link state<bool> lever\nlink state<float> amount\nout float sum = amount + (lever ? 10 : 0)");
			sum.Refs["lever"] = lever;
			sum.Refs["amount"] = amount;
			int changes = 0;
			sum.OnChanged += _ => changes++;
			lever.Value = true;
			amount.Value = 0.5f;
			Assert.That(sum.Value, Is.EqualTo(10.5f));
			Assert.That(changes, Is.EqualTo(2));
		}

		[Test]
		public void TheCheckerRecordsWhatTheCodeDoesWithEachState()
		{
			TinyMethod<GameLang, ValueTuple, bool> method = new("link state<bool> read\nlink state<bool> written\nlink state<bool> both\nlink state<int> unused\nwritten = true\nboth = !both\nreturn read");
			Assert.That(Link(method, "read").StateUse, Is.EqualTo(StateAccess.Get));
			Assert.That(Link(method, "written").StateUse, Is.EqualTo(StateAccess.Set));
			Assert.That(Link(method, "both").StateUse, Is.EqualTo(StateAccess.GetSet));
			Assert.That(Link(method, "unused").StateUse, Is.EqualTo(StateAccess.None));
			Assert.That(Runtime.SharedState.LinkType(Link(method, "read")), Is.EqualTo(typeof(IGetState<bool>)));
			Assert.That(Runtime.SharedState.LinkType(Link(method, "written")), Is.EqualTo(typeof(ISetState<bool>)));
			Assert.That(Runtime.SharedState.LinkType(Link(method, "both")), Is.EqualTo(typeof(IState<bool>)));
		}

		[Test]
		public void AReadOnlyStateIsEnoughForAScriptThatOnlyReadsIt()
		{
			TinyMethod<GameLang, ValueTuple, int> method = new("link state<int> hp\nreturn hp + 1");
			method.Refs["hp"] = new ReadOnlyState<int>(41);
			Assert.That(method.Run(default), Is.EqualTo(42));
		}

		[Test]
		public void ASinkIsEnoughForAScriptThatOnlySetsIt()
		{
			Sink<string> sink = new();
			TinyMethod<GameLang, ValueTuple, bool> method = new("link state<string> label\nlabel = \"hi\"\nreturn true");
			method.Refs["label"] = sink;
			method.Run(default);
			Assert.That(sink.last, Is.EqualTo("hi"));
		}

		[Test]
		public void BindingAStateThatCantDoWhatTheCodeDoesThrows()
		{
			TinyMethod<GameLang, ValueTuple, bool> method = new("link state<bool> open\nopen = !open\nreturn open");
			method.Refs["open"] = new ReadOnlyState<bool>(true);
			ArgumentException e = Assert.Throws<ArgumentException>(() => method.Run(default));
			Assert.That(e.Message, Does.Contain("reads and sets it").And.Contain("IState<Boolean>"));
		}

		[Test]
		public void StateTypeErrors()
		{
			LanguageSchema lang = TinyLang.Get<GameLang>().Schema;
			TestUtil.AssertError(TestUtil.Method("link state s", lang), "A state needs its value type");
			TestUtil.AssertError(TestUtil.Method("link state<task> s", lang), "A state can't hold a task");
			TestUtil.AssertError(TestUtil.Method("link state<state<int>> s", lang), "A state can't hold");
			TestUtil.AssertError(TestUtil.Method("int state = 1", lang), "type name");
		}

		[Test]
		public void AListOfStatesChangesWhenAnyOfThemDoes()
		{
			Lever a = new(), b = new();
			TinyCoroutine<GameLang, ValueTuple, int> waiting = new("link list<state<bool>> levers\nwait until change levers\nreturn 1");
			waiting.Refs["levers"] = new System.Collections.Generic.List<IState<bool>> { a, b };
			int result = 0;
			waiting.Run(default, r => result = r);
			Assert.That(result, Is.EqualTo(0));
			b.Value = true;
			Assert.That(result, Is.EqualTo(1));
		}

		[Test]
		public void EventsAreBuiltIn()
		{
			Signal signal = new();
			TinyMethod<GameLang, ValueTuple, bool> method = new("link IEvent start\nstart.Raise()\nreturn true");
			method.Refs["start"] = signal;
			int raised = 0;
			signal.Raised += () => raised++;
			method.Run(default);
			Assert.That(raised, Is.EqualTo(1));
		}
	}
}
