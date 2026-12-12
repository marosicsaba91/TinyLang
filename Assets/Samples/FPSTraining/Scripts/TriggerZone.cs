using SharedState;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>The bool state is whether the player (its CharacterController) is inside the trigger collider.</summary>
[RequireComponent(typeof(Collider))]
public class TriggerZone : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> inside;

	void Awake() => inside.Interface.Value = false;

	void OnTriggerEnter(Collider other)
	{
		if (other is CharacterController) inside.Interface.Value = true;
	}

	void OnTriggerExit(Collider other)
	{
		if (other is CharacterController) inside.Interface.Value = false;
	}
}
