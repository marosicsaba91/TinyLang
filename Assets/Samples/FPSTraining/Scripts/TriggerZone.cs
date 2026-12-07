using SharedState;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>The bool state is whether something (the player) is inside the trigger collider.</summary>
[RequireComponent(typeof(Collider))]
public class TriggerZone : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> inside;

	void Awake() => inside.Interface.Value = false;
	void OnTriggerEnter(Collider other) => inside.Interface.Value = true;
	void OnTriggerExit(Collider other) => inside.Interface.Value = false;
}
