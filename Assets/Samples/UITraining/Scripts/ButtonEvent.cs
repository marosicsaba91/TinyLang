using UnityEngine;
using UnityEngine.UI;
using SharedState;

namespace Tiny.Samples;

/// <summary>Raises an event on each click of the Button, so a script can wait Raised(button).</summary>
[RequireComponent(typeof(Button))]
public class ButtonEvent : MonoBehaviour
{
	[SerializeField] UniRef<IEvent> clicked;

	void Awake() => GetComponent<Button>().onClick.AddListener(clicked.Interface.Raise);
}
