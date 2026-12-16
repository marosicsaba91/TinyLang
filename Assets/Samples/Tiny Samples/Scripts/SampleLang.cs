using SharedState;
using UnityEngine;

namespace Tiny.Samples;

public class SampleLang : UniLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);
		TinyLibrary_Unity.AddVectors(b);
		TinyLibrary_Unity.AddQuaternion(b);
		TinyLibrary_Unity.AddTransform(b);
		TinyLibrary_Unity.AddColor(b);
		TinySharedState.Add(b);
		TinySharedState_Unity.Add(b);
		TinyLibrary_Unity.AddUnityTime(b);
		TinyLibrary_Unity.AddRandom(b);
		TinyLibrary_Unity.AddLogging(b);
		b.AddClass<Renderer>();
		b.AddProperty("Color", r => r.material.color, (Renderer r, Color c) => r.material.color = c);
		b.AddClass<Unit>();
		b.AddProperty("HP", u => u.HP, (Unit u, float hp) => u.HP = hp);
		b.AddProperty("Shield", (Unit u) => u.Shield);
		b.AddClass<SortState>();
		b.AddProperty("Items", (SortState s) => s.Items);
		b.AddProperty("I", s => s.I, (SortState s, int i) => s.I = i);
		b.AddProperty("J", s => s.J, (SortState s, int j) => s.J = j);
		b.AddProperty("K", s => s.K, (SortState s, int k) => s.K = k);
	}
}
