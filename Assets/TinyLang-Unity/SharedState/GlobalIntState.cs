using System.Globalization;
using UnityEngine;

namespace Tiny;

[CreateAssetMenu(menuName = "Shared State/Global Int")]
public class GlobalIntState : GlobalState<int>
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
