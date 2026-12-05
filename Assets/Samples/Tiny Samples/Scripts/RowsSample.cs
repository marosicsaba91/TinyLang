using UnityEngine;

namespace Tiny.Samples
{
	/// <summary>[In] rows take the C# inputs in order, [Out] rows give the outputs.</summary>
	public class RowsSample : MonoBehaviour
	{
		public UniMethod<UniLang, (float attack, float armor, bool isCrit), float> damage;

		void Start()
		{
			float normal = damage.Run((40, 8, false), this);
			float crit = damage.Run((40, 8, true), this);
			Debug.Log($"Damage: {normal}, crit: {crit}", this);
		}
	}
}
