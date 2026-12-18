using System.Globalization;
using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Int")]
public class GlobalIntState : GlobalState<int>, IInt
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
