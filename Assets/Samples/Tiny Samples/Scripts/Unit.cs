using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using None = System.ValueTuple;

namespace Tiny.Samples;

/// <summary>A clickable unit. A click runs its method with the unit itself as input; the script changes HP through the unit, and the unit shows the change.</summary>
public class Unit : MonoBehaviour
{
	[SerializeField] Transform ball;
	[SerializeField] Text stats;
	[SerializeField] Text popup;
	[SerializeField] float maxHP = 300;
	[SerializeField] float startHP = 300;
	[SerializeField] float shield = 10;
	[SerializeField] float respawnDelay = 1.5f;
	[SerializeField] TinyUnityMethod<SampleLang, Unit, None> onClick;

	float _hp;
	float _changeTime = -10;
	Vector2 _popupStart;

	public float Shield => shield;

	public float HP
	{
		get => _hp;
		set
		{
			float hp = Mathf.Clamp(value, 0, maxHP);
			float change = hp - _hp;
			_hp = hp;
			_changeTime = Time.time;
			popup.text = change >= 0 ? $"+{change:0}" : $"{change:0}";
			popup.color = change >= 0 ? new Color(0.4f, 1, 0.5f) : new Color(1, 0.35f, 0.25f);
			ShowStats();
		}
	}

	void Awake()
	{
		_popupStart = popup.rectTransform.anchoredPosition;
		_hp = startHP;
		ShowStats();
	}

	void Update()
	{
		float since = Time.time - _changeTime;
		popup.rectTransform.anchoredPosition = _popupStart + new Vector2(0, since * 80);
		Color color = popup.color;
		color.a = Mathf.Clamp01(1 - since);
		popup.color = color;

		if (_hp <= 0 && since > respawnDelay)
		{
			_hp = startHP;
			ShowStats();
		}
		ball.gameObject.SetActive(_hp > 0);

		Mouse mouse = Mouse.current;
		if (_hp > 0 && mouse != null && mouse.leftButton.wasPressedThisFrame && IsUnder(mouse.position.ReadValue()))
			onClick.Run(this, this);
	}

	bool IsUnder(Vector2 screenPoint)
	{
		Camera cam = Camera.main;
		Vector2 center = cam.WorldToScreenPoint(ball.position);
		float radius = ball.lossyScale.x * 0.5f * Screen.height / (2 * cam.orthographicSize);
		return Vector2.Distance(center, screenPoint) < radius;
	}

	void ShowStats() => stats.text = _hp > 0 ? $"HP {_hp:0} / {maxHP:0}   Shield {shield:0}" : "Defeated";
}
