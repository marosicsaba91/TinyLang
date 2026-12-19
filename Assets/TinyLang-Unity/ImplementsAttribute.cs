using System;
using UnityEngine;

namespace Tiny
{
	/// <summary>
	/// An Object field that takes only objects of this type (an interface: a component or an asset implementing it), and
	/// whose picker lists only them: <c>[SerializeField, Implements(typeof(IState&lt;float&gt;))] Object state;</c>
	/// </summary>
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class ImplementsAttribute : PropertyAttribute
	{
		public readonly Type type;

		public ImplementsAttribute(Type type) => this.type = type;
	}
}
