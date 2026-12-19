using System.Globalization;
using UnityEngine;

namespace Tiny;

public class IntState : State<int>
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
