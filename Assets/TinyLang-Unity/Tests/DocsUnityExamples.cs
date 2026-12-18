using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SharedState;
using UnityEngine;
using None = System.ValueTuple;

// The Unity C# code of the docs/ pages. The pages quote it (checked by Tiny.Docs.DocsTests), so change both together.
namespace Tiny.Docs
{
	// ---- docs/unity/ (index, unilang) ----------------------------------------------------------

	public class GameplayLang : UniLang
	{
		protected override void Define(TinyLangBuilder b)
		{
			base.Define(b);                           // UniLang: math, vectors, int vectors, time, Warning / Error
			TinyLibrary_Unity.AddColor(b);
			TinyLibrary_Unity.AddQuaternion(b);
			TinyLibrary_Unity.AddTransform(b);        // needs vectors and quaternions
			TinyLibrary_Unity.AddCamera(b);           // needs vectors and colors
			TinyLibrary_Unity.AddRandom(b);
			TinySharedState.Add(b);                   // IBool, IInt, IFloat, IString, IEvent
			TinySharedState_Unity.Add(b);             // IVector2, IVector3, IColor
			b.AddClass<Renderer>();
			b.AddProperty("Color", (Renderer r) => r.material.color, (Renderer r, Color c) => r.material.color = c);
		}
	}

	public class Enemy : MonoBehaviour
	{
		[SerializeField] TinyUnityMethod<GameplayLang, (float damage, bool critical), float> damageTaken;
		[SerializeField] TinyUnityCoroutine<GameplayLang, None, None> patrol;
		[SerializeField] TinyUnityObservable<GameplayLang, Color> tint;
		[SerializeField] TinyUnityEvent<GameplayLang, string> taunt;
		[SerializeField] Renderer body;
		float hp = 100;

		void OnEnable()
		{
			patrol.Run(default, this);                // the shared runner ticks it; destroying this stops it
			tint.OnChanged += ApplyTint;              // runs again when a linked state changes
			ApplyTint(tint.Value);
			taunt.Invoked += text => Debug.Log(text, this);
			taunt.StartBroadcast(this);
		}

		void OnDisable()
		{
			tint.OnChanged -= ApplyTint;
			taunt.StopBroadcast();
		}

		void ApplyTint(Color color) => body.material.color = color;

		public void Hit(float damage, bool critical) => hp -= damageTaken.Run((damage, critical), this);
	}

	// ---- The checks ----------------------------------------------------------------------------

	/// <summary>The TinyLang blocks of docs/ marked "unity" compile with GameplayLang (they need scene objects to run).</summary>
	public class DocsUnityTests
	{
		public static IEnumerable<TestCaseData> UnityBlocks() => DocBlocks.Tiny("unity").Select(b => new TestCaseData(b).SetName("Docs " + b));

		[TestCaseSource(nameof(UnityBlocks))]
		public void UnityBlock(DocBlock b) => Assert.That(DocBlocks.Check(b, TinyLang.Get<GameplayLang>(), _ => null, false), Is.Null);

		[Test]
		public void ThereAreUnityBlocks() => Assert.That(DocBlocks.Tiny("unity").Count(), Is.GreaterThan(5));
	}
}
