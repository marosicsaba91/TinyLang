using Tiny;
using UnityEngine;

namespace SharedState;

/// <summary>The Vector2, Vector3 and Color states for TinyLang, opt-in like TinySharedState.Add.</summary>
public static class TinySharedState_Unity
{
	/// <summary>The Vector2, Vector3 and Color states. Call TinyLibrary_Unity.AddVectors and AddColor first.</summary>
	public static void Add(TinyLangBuilder b)
	{
		TinySharedState.AddState<IVector2, Vector2>(b);
		TinySharedState.AddState<IVector3, Vector3>(b);
		TinySharedState.AddState<IColor, Color>(b);
	}
}
