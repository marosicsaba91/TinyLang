using System.Globalization;
using UnityEngine;

namespace SharedState;

public class FloatState : State<float>, IFloat
{
	[Tooltip(IBoxedState.FormatTooltip)]
	[SerializeField] string format = "0.00";

	public override string ToDisplayString() => Value.ToString(format, CultureInfo.InvariantCulture);
}
