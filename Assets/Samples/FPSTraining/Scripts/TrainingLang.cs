using SharedState;

namespace Tiny.Samples;

/// <summary>Only what a UI training needs: events, the bool, int, float and string shared states, time, a little math and Log.</summary>
public class TrainingLang : UniLang
{
	protected override void Define(TinyLangBuilder b)
	{
		TinyLibrary.AddMathBasics(b);
		TinyLibrary_Unity.AddUnityTime(b);
		TinyLibrary_Unity.AddLogging(b);
		SharedStateLibrary.AddEvent(b);
		SharedStateLibrary.AddState<IBool, bool>(b);
		SharedStateLibrary.AddState<IInt, int>(b);
		SharedStateLibrary.AddState<IFloat, float>(b);
		SharedStateLibrary.AddState<IString, string>(b);
		TinyLibrary_Unity.AddVectors(b);
	}
}
