using UnityEngine;
using UnityEngine.UI;

namespace Tiny;

/// <summary>Raises an event on each click of the Button.</summary>
[RequireComponent(typeof(Button))]
public class ButtonEventBinding : MonoBehaviour
{
	[SerializeField, Implements(typeof(IEvent))] Object clicked;

	void Awake() => GetComponent<Button>().onClick.AddListener(((IEvent)clicked).Raise);
}
