using SharedState;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>The player picks it up by walking into its trigger collider. The bool state is whether it is picked up: setting it false puts it back.</summary>
[RequireComponent(typeof(Collider))]
public class Pickup : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> pickedUp;

	void Awake()
	{
		pickedUp.Interface.Value = false;
		pickedUp.Interface.OnChanged += Show;
	}

	void OnDestroy() => pickedUp.Interface.OnChanged -= Show;

	void Show() => gameObject.SetActive(!pickedUp.Interface.Value);

	void OnTriggerEnter(Collider other)
	{
		if (other is CharacterController) pickedUp.Interface.Value = true;
	}
}
