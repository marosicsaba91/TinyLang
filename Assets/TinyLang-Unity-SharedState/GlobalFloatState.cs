using System.Globalization;
using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Float")]
public class GlobalFloatState : GlobalState<float>, IFloat
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0.00";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
