using Tiny;
using UnityEngine;

namespace Tiny.Samples;

/// <summary>
/// A box the Carrier picks up and puts down. The bool state is whether it lies in the target area: setting it false
/// while it lies there puts the box back where it started.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class CarryBox : MonoBehaviour
{
	[SerializeField] UniRef<IState<bool>> delivered;
	[SerializeField] Collider targetArea;

	Rigidbody body;
	Collider boxCollider;
	Vector3 startPosition;
	Quaternion startRotation;
	bool held;

	bool InTarget => !held && targetArea.bounds.Contains(transform.position);

	void Awake()
	{
		body = GetComponent<Rigidbody>();
		boxCollider = GetComponent<Collider>();
		transform.GetPositionAndRotation(out startPosition, out startRotation);
		delivered.Interface.Value = false;
		delivered.Interface.OnChanged += PutBack;
	}

	void OnDestroy() => delivered.Interface.OnChanged -= PutBack;

	void Update() => delivered.Interface.Value = InTarget;

	void PutBack()
	{
		if (!delivered.Interface.Value && InTarget)
			transform.SetPositionAndRotation(startPosition, startRotation);
	}

	public void Grab()
	{
		held = true;
		body.isKinematic = true;
		boxCollider.enabled = false;
	}

	public void Drop()
	{
		held = false;
		boxCollider.enabled = true;
		body.isKinematic = false;
	}
}
