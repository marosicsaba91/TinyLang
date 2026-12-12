using SharedState;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tiny.Samples;

/// <summary>
/// Look at it and press E to pick it up, or with byTouch, walk into its trigger collider. The bool state is whether
/// it is picked up: setting it false puts it back.
/// </summary>
[RequireComponent(typeof(Collider))]
public class Pickup : MonoBehaviour
{
	[SerializeField] UniRef<IBoolState> pickedUp;
	public bool byTouch;
	public float reach = 3;

	void Awake()
	{
		pickedUp.Interface.Value = false;
		pickedUp.Interface.OnChanged += Show;
	}

	void OnDestroy() => pickedUp.Interface.OnChanged -= Show;

	void Show() => gameObject.SetActive(!pickedUp.Interface.Value);

	void OnTriggerEnter(Collider other)
	{
		if (byTouch) pickedUp.Interface.Value = true;
	}

	void Update()
	{
		if (byTouch || !Keyboard.current.eKey.wasPressedThisFrame) return;
		Transform view = Camera.main.transform;
		if (Physics.Raycast(view.position, view.forward, out RaycastHit hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.transform == transform)
			pickedUp.Interface.Value = true;
	}
}
