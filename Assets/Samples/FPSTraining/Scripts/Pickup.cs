using SharedState;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tiny.Samples;

/// <summary>Look at it and press E to pick it up. The bool state is whether it is picked up: setting it false puts it back.</summary>
[RequireComponent(typeof(Collider))]
public class Pickup : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> pickedUp;
	public float reach = 3;

	void Awake()
	{
		pickedUp.Interface.Value = false;
		pickedUp.Interface.Changed += Show;
	}

	void OnDestroy() => pickedUp.Interface.Changed -= Show;

	void Show() => gameObject.SetActive(!pickedUp.Interface.Value);

	void Update()
	{
		if (!Keyboard.current.eKey.wasPressedThisFrame) return;
		Transform view = Camera.main.transform;
		if (Physics.Raycast(view.position, view.forward, out RaycastHit hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.transform == transform)
			pickedUp.Interface.Value = true;
	}
}
