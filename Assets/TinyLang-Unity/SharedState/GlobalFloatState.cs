using System.Globalization;
using UnityEngine;

namespace Tiny;

[CreateAssetMenu(menuName = "Shared State/Global Float")]
public class GlobalFloatState : GlobalState<float>
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0.00";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
