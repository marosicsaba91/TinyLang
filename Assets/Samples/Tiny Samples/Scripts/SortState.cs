using System.Collections.Generic;

namespace Tiny.Samples;

/// <summary>The items being sorted and the counters a sorting script keeps between its steps.</summary>
public class SortState
{
	public readonly List<int> Items = new();
	public int I, J, K;

	public void Restart() => I = J = K = 0;
}
