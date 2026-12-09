using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Unity.Scripting.LifecycleManagement;

namespace Tiny.Editor
{
	/// <summary>
	/// Keeps the play mode edits of TinyLang fields on scene MonoBehaviours (Preferences > TinyLang, and a button on
	/// each field). Entering play mode notes every field's code and [Ref] objects; leaving it collects the fields that
	/// changed, and back in edit mode they are written to the same objects, found by scene and hierarchy path, as one
	/// undo step. A field whose object no longer exists in the edit-mode scene is skipped. The scene is marked
	/// changed, not saved.
	/// </summary>
	[InitializeOnLoad]
	[NoAutoStaticsCleanup]
	static class PlayModeEdits
	{
		/// <summary>An asset by its GlobalObjectId, a scene object by its scene, hierarchy path and component.</summary>
		[Serializable]
		sealed class ObjectKey
		{
			public string asset;
			public string scene;
			public List<int> path = new();
			public List<string> names = new();
			public string component;
			public int componentIndex;
		}

		[Serializable]
		sealed class RefCopy
		{
			public string name, typeName;
			public ObjectKey value;
			public List<ObjectKey> items = new();
			public List<string> keys = new();
		}

		[Serializable]
		sealed class FieldCopy
		{
			public ObjectKey owner;
			public string propertyPath, code;
			public List<RefCopy> refs = new();
		}

		[Serializable]
		sealed class Pending
		{
			public List<FieldCopy> fields = new();
		}

		const string _pendingKey = "TinyLang.PlayModeEdits";

		/// <summary>Each field's copy as JSON when play mode started, by owner and property path.</summary>
		static Dictionary<string, string> _entered;

		static PlayModeEdits() => EditorApplication.playModeStateChanged += Changed;

		static void Changed(PlayModeStateChange change)
		{
			switch (change)
			{
				case PlayModeStateChange.EnteredPlayMode:
					_entered = new Dictionary<string, string>();
					foreach (FieldCopy f in Collect()) _entered[Key(f)] = JsonUtility.ToJson(f);
					break;
				case PlayModeStateChange.ExitingPlayMode:
					SessionState.EraseString(_pendingKey);
					if (!CodeStyles.KeepPlayModeEdits || _entered == null) break;
					Pending pending = new();
					foreach (FieldCopy f in Collect())
						if (_entered.TryGetValue(Key(f), out string before) && before != JsonUtility.ToJson(f))
							pending.fields.Add(f);
					_entered = null;
					if (pending.fields.Count > 0) SessionState.SetString(_pendingKey, JsonUtility.ToJson(pending));
					break;
				case PlayModeStateChange.EnteredEditMode:
					string json = SessionState.GetString(_pendingKey, "");
					SessionState.EraseString(_pendingKey);
					if (json.Length > 0) Apply(JsonUtility.FromJson<Pending>(json));
					break;
			}
		}

		static string Key(FieldCopy f) => JsonUtility.ToJson(f.owner) + "|" + f.propertyPath;

		/// <summary>Every TinyLang field on the MonoBehaviours of the loaded scenes.</summary>
		static List<FieldCopy> Collect()
		{
			List<FieldCopy> list = new();
			for (int s = 0; s < SceneManager.sceneCount; s++)
			{
				Scene scene = SceneManager.GetSceneAt(s);
				if (!scene.isLoaded) continue;
				foreach (GameObject root in scene.GetRootGameObjects())
				foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
				{
					if (behaviour == null) continue; // a missing script
					SerializedObject so = new(behaviour);
					SerializedProperty p = so.GetIterator();
					while (p.Next(true))
						if (IsScriptField(p))
							list.Add(Copy(behaviour, p));
				}
			}

			return list;
		}

		static bool IsScriptField(SerializedProperty p) =>
			p.propertyType == SerializedPropertyType.Generic &&
			p.FindPropertyRelative("code") is { propertyType: SerializedPropertyType.String } &&
			p.FindPropertyRelative("refs") is { isArray: true };

		static FieldCopy Copy(MonoBehaviour owner, SerializedProperty p)
		{
			FieldCopy f = new() { owner = KeyOf(owner), propertyPath = p.propertyPath, code = p.FindPropertyRelative("code").stringValue };
			SerializedProperty refs = p.FindPropertyRelative("refs");
			for (int i = 0; i < refs.arraySize; i++)
			{
				SerializedProperty r = refs.GetArrayElementAtIndex(i);
				RefCopy copy = new()
				{
					name = r.FindPropertyRelative("name").stringValue,
					typeName = r.FindPropertyRelative("typeName").stringValue,
					value = KeyOf(r.FindPropertyRelative("value").objectReferenceValue),
				};
				SerializedProperty items = r.FindPropertyRelative("items");
				for (int j = 0; j < items.arraySize; j++) copy.items.Add(KeyOf(items.GetArrayElementAtIndex(j).objectReferenceValue));
				SerializedProperty keys = r.FindPropertyRelative("keys");
				for (int j = 0; j < keys.arraySize; j++) copy.keys.Add(keys.GetArrayElementAtIndex(j).stringValue);
				f.refs.Add(copy);
			}

			return f;
		}

		static void Apply(Pending pending)
		{
			int group = Undo.GetCurrentGroup();
			int kept = 0;
			foreach (FieldCopy f in pending.fields)
			{
				if (!(Resolve(f.owner) is MonoBehaviour owner)) continue;
				SerializedObject so = new(owner);
				SerializedProperty p = so.FindProperty(f.propertyPath);
				if (p == null || !IsScriptField(p)) continue;
				p.FindPropertyRelative("code").stringValue = f.code;
				SerializedProperty refs = p.FindPropertyRelative("refs");
				refs.arraySize = f.refs.Count;
				for (int i = 0; i < f.refs.Count; i++)
				{
					RefCopy copy = f.refs[i];
					SerializedProperty r = refs.GetArrayElementAtIndex(i);
					r.FindPropertyRelative("name").stringValue = copy.name;
					r.FindPropertyRelative("typeName").stringValue = copy.typeName;
					r.FindPropertyRelative("value").objectReferenceValue = Resolve(copy.value);
					SerializedProperty items = r.FindPropertyRelative("items");
					items.arraySize = copy.items.Count;
					for (int j = 0; j < copy.items.Count; j++) items.GetArrayElementAtIndex(j).objectReferenceValue = Resolve(copy.items[j]);
					SerializedProperty keys = r.FindPropertyRelative("keys");
					keys.arraySize = copy.keys.Count;
					for (int j = 0; j < copy.keys.Count; j++) keys.GetArrayElementAtIndex(j).stringValue = copy.keys[j];
				}

				so.ApplyModifiedProperties();
				kept++;
			}

			if (kept == 0) return;
			Undo.SetCurrentGroupName("Keep TinyLang play mode edits");
			Undo.CollapseUndoOperations(group);
			Debug.Log($"TinyLang: kept the play mode edits of {kept} script field{(kept == 1 ? "" : "s")} (the scene is not saved yet).");
		}

		static ObjectKey KeyOf(Object o)
		{
			if (o == null) return null;
			if (EditorUtility.IsPersistent(o)) return new ObjectKey { asset = GlobalObjectId.GetGlobalObjectIdSlow(o).ToString() };
			GameObject go = o as GameObject ?? (o as Component)?.gameObject;
			if (go == null) return null; // made in play mode, not a scene object
			ObjectKey key = new() { scene = go.scene.path };
			for (Transform t = go.transform; t != null; t = t.parent)
			{
				key.path.Insert(0, t.GetSiblingIndex());
				key.names.Insert(0, t.name);
			}

			if (o is Component c)
			{
				key.component = c.GetType().FullName;
				foreach (Component other in go.GetComponents(c.GetType()))
				{
					if (other == c) break;
					if (other.GetType() == c.GetType()) key.componentIndex++;
				}
			}

			return key;
		}

		static Object Resolve(ObjectKey key)
		{
			if (key == null) return null;
			if (!string.IsNullOrEmpty(key.asset))
				return GlobalObjectId.TryParse(key.asset, out GlobalObjectId id) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) : null;
			Scene scene = SceneManager.GetSceneByPath(key.scene);
			if (!scene.IsValid() || !scene.isLoaded || key.path.Count == 0) return null;
			GameObject[] roots = scene.GetRootGameObjects();
			if (key.path[0] >= roots.Length) return null;
			// The names must match too: a moved or renamed object is not the same one.
			Transform t = roots[key.path[0]].transform;
			if (t.name != key.names[0]) return null;
			for (int i = 1; i < key.path.Count; i++)
			{
				if (key.path[i] >= t.childCount) return null;
				t = t.GetChild(key.path[i]);
				if (t.name != key.names[i]) return null;
			}

			if (string.IsNullOrEmpty(key.component)) return t.gameObject;
			int index = 0;
			foreach (Component c in t.GetComponents<Component>())
			{
				if (c == null || c.GetType().FullName != key.component) continue;
				if (index++ == key.componentIndex) return c;
			}

			return null;
		}
	}
}
