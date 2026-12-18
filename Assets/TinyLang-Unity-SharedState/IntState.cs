using System.Globalization;
using UnityEngine;

namespace SharedState;

public class IntState : State<int>, IInt
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
