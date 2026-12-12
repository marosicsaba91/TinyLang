using UnityEngine;
using UnityEngine.InputSystem;

namespace Tiny.Samples;

/// <summary>Look at a CarryBox and press E to pick it up: it is carried in front of the view until E puts it down.</summary>
public class Carrier : MonoBehaviour
{
	[SerializeField] float reach = 3;
	[SerializeField] float holdDistance = 1.5f;

	CarryBox held;

	void Update()
	{
		if (!Keyboard.current.eKey.wasPressedThisFrame) return;
		if (held)
		{
			held.Drop();
			held = null;
		}
		else if (Physics.Raycast(transform.position, transform.forward, out RaycastHit hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.collider.TryGetComponent(out held))
			held.Grab();
	}

	void LateUpdate()
	{
		if (held)
			held.transform.SetPositionAndRotation(transform.position + transform.forward * holdDistance, Quaternion.Euler(0, transform.eulerAngles.y, 0));
	}
}
