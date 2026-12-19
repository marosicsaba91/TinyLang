using System.Globalization;
using UnityEngine;

namespace Tiny;

public class FloatState : State<float>
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0.00";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
