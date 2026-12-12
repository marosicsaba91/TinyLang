using UnityEngine;
using UnityEngine.EventSystems;

namespace Tiny.Samples;

/// <summary>
/// Lets the locked FPS cursor (the screen center) drag this Slider or other drag handler on a world-space canvas: the
/// input module sends no drag events while the cursor is locked, so this sends one each frame while it is pressed.
/// </summary>
public class LockedCursorDrag : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
	PointerEventData pressed;

	public void OnPointerDown(PointerEventData eventData) => pressed = eventData;
	public void OnPointerUp(PointerEventData eventData) => pressed = null;

	void Update()
	{
		if (pressed != null && Cursor.lockState == CursorLockMode.Locked)
			ExecuteEvents.Execute(gameObject, pressed, ExecuteEvents.dragHandler);
	}
}
