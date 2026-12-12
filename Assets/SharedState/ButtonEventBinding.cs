using UnityEngine;
using UnityEngine.UI;

namespace SharedState;

[RequireComponent(typeof(Button))]
public class ButtonEventBinding : MonoBehaviour
{
	[SerializeField] UniRef<IEvent> clicked;

	void Awake() => GetComponent<Button>().onClick.AddListener(clicked.Interface.Raise);
}
