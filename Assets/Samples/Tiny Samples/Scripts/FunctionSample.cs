using System;
using SharedState;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace Tiny.Samples;

/// <summary>A function: in rows take the C# inputs in order, out rows give the outputs. Every click on an enemy runs damage with the sliders' values, and damage rolls the crit itself.</summary>
public class FunctionSample : MonoBehaviour
{
	[Serializable]
	public class Enemy
	{
		public Transform body;
		public Text stats;
		public Text popup;

		[NonSerialized] public float hp;
		[NonSerialized] public float armor;
		[NonSerialized] public float hitTime = -10;
		[NonSerialized] public float deathTime = -10;
		[NonSerialized] public Vector3 size;
		[NonSerialized] public Vector2 popupStart;
	}

	public TinyUnityMethod<SampleLang, (float attack, float armor, float critChance), (bool isCrit, float damage)> damage;
	[SerializeField] SliderState attack;
	[SerializeField] SliderState critChance;
	[SerializeField] Text attackLabel;
	[SerializeField] Text critLabel;
	[SerializeField] Text info;
	[SerializeField] Enemy[] enemies;
	[SerializeField] int[] hpChoices = { 200, 300, 400, 500 };
	[SerializeField] int maxArmor = 30;
	[SerializeField] float respawnDelay = 1.5f;

	void Start()
	{
		foreach (Enemy e in enemies)
		{
			e.size = e.body.localScale;
			e.popupStart = e.popup.rectTransform.anchoredPosition;
			Spawn(e);
		}
	}

	void Update()
	{
		attackLabel.text = $"Attack: {attack.Value}";
		critLabel.text = $"Crit chance: {critChance.Value}%";

		Mouse mouse = Mouse.current;
		if (mouse != null && mouse.leftButton.wasPressedThisFrame && !EventSystem.current.IsPointerOverGameObject())
		{
			Vector3 point = Camera.main.ScreenToWorldPoint(mouse.position.ReadValue());
			foreach (Enemy e in enemies)
			{
				Vector3 offset = point - e.body.position;
				if (e.hp > 0 && Mathf.Abs(offset.x) < e.size.x / 2 && Mathf.Abs(offset.y) < e.size.y / 2) Hit(e);
			}
		}

		foreach (Enemy e in enemies)
		{
			float since = Time.time - e.hitTime;
			e.body.localScale = e.size * (1 + 0.2f * Mathf.Max(0, 1 - since * 6));
			e.popup.rectTransform.anchoredPosition = e.popupStart + new Vector2(0, since * 80);
			Color color = e.popup.color;
			color.a = 1 - since;
			e.popup.color = color;
			if (e.hp <= 0 && Time.time - e.deathTime > respawnDelay) Spawn(e);
		}
	}

	void Hit(Enemy e)
	{
		(bool isCrit, float dealt) = damage.Run((attack.Value, e.armor, critChance.Value), this);
		e.hp = Mathf.Max(0, e.hp - dealt);
		e.hitTime = Time.time;
		e.popup.text = isCrit ? $"CRIT {dealt}!" : dealt.ToString();
		e.popup.color = isCrit ? new Color(1, 0.35f, 0.25f) : Color.white;
		info.text = $"damage(attack {attack.Value}, armor {e.armor}, crit chance {critChance.Value}%) = crit {isCrit}, {dealt}";
		if (e.hp > 0)
		{
			ShowStats(e);
			return;
		}
		e.deathTime = Time.time;
		e.body.gameObject.SetActive(false);
		e.stats.text = "";
	}

	void Spawn(Enemy e)
	{
		e.hp = hpChoices[Random.Range(0, hpChoices.Length)];
		e.armor = Random.Range(0, maxArmor + 1);
		e.body.gameObject.SetActive(true);
		ShowStats(e);
	}

	void ShowStats(Enemy e) => e.stats.text = $"HP {e.hp}\nArmor {e.armor}";
}
