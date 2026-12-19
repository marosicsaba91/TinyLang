using Tiny;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tiny.Samples;

/// <summary>WASD to walk, Shift to sprint, the mouse to look, Space to jump. Adds each turn (in degrees) to turned and raises jumped.</summary>
[RequireComponent(typeof(CharacterController))]
public class FirstPersonPlayer : MonoBehaviour
{
	[SerializeField] UniRef<IState<float>> turned;
	[SerializeField] UniRef<IEvent> jumped;
	[SerializeField] Transform head;
	[SerializeField] float speed = 3;
	[SerializeField] float sprintSpeed = 6;
	[SerializeField] float jumpSpeed = 5;
	[SerializeField] float gravity = 15;
	[SerializeField] float lookSensitivity = 0.05f;

	CharacterController controller;
	float pitch;
	float verticalSpeed;

	void Awake() => controller = GetComponent<CharacterController>();

	void Update()
	{
		Keyboard keyboard = Keyboard.current;
		Vector2 look = Mouse.current.delta.ReadValue() * lookSensitivity;
		transform.Rotate(0, look.x, 0);
		turned.Interface.Value += Mathf.Abs(look.x);
		pitch = Mathf.Clamp(pitch - look.y, -80, 80);
		head.localRotation = Quaternion.Euler(pitch, 0, 0);

		float right = (keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0);
		float forward = (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0);
		Vector3 move = transform.TransformDirection(new Vector3(right, 0, forward).normalized) * (keyboard.leftShiftKey.isPressed ? sprintSpeed : speed);
		if (controller.isGrounded)
		{
			verticalSpeed = -1;
			if (keyboard.spaceKey.wasPressedThisFrame)
			{
				verticalSpeed = jumpSpeed;
				jumped.Interface.Raise();
			}
		}
		verticalSpeed -= gravity * Time.deltaTime;
		move.y = verticalSpeed;
		controller.Move(move * Time.deltaTime);
	}
}
