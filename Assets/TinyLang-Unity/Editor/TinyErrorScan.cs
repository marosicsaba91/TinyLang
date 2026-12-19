using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Tiny.Compiler;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Tiny.Editor
{
	/// <summary>
	/// Compiles every Tiny script field and logs each one that doesn't compile, so a change to TinyLang
	/// that breaks existing code shows up without opening every Inspector.
	/// The project scan reads the open scenes as they are (unsaved edits included) and opens each other
	/// scene additively, then closes it again: the open scenes are neither saved nor reloaded.
	/// </summary>
	static class TinyErrorScan
	{
		const int MaxDepth = 8;

		sealed class Scan
		{
			/// <summary>In the project scan a prefab instance's unchanged script is left to its prefab asset, which is scanned too.</summary>
			public bool skipInherited;
			public int scripts, failed;
		}

		[MenuItem("TinyLang/Scan Scene for Errors")]
		static void ScanScene()
		{
			Scan scan = new();
			for (int i = 0; i < SceneManager.sceneCount; i++)
			{
				Scene scene = SceneManager.GetSceneAt(i);
				if (scene.isLoaded) ScanRoots(scan, scene.GetRootGameObjects(), ScenePath(scene), null);
			}
			PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
			if (stage != null) ScanRoots(scan, new[] { stage.prefabContentsRoot }, stage.assetPath, null);
			Report(scan, "the open scenes");
		}

		[MenuItem("TinyLang/Scan Project for Errors")]
		static void ScanProject()
		{
			Scan scan = new() { skipInherited = true };
			HashSet<string> openScenes = new();
			for (int i = 0; i < SceneManager.sceneCount; i++)
			{
				Scene scene = SceneManager.GetSceneAt(i);
				if (!scene.isLoaded) continue;
				openScenes.Add(scene.path);
				ScanRoots(scan, scene.GetRootGameObjects(), ScenePath(scene), null);
			}

			string[] scenes = Paths("t:Scene");
			string[] prefabs = Paths("t:Prefab");
			string[] assets = Paths("t:ScriptableObject");
			int total = scenes.Length + prefabs.Length + assets.Length;
			int done = 0;
			try
			{
				foreach (string path in scenes)
				{
					if (Progress(path, done++, total)) return;
					if (openScenes.Contains(path)) continue;
					Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
					try
					{
						ScanRoots(scan, scene.GetRootGameObjects(), path, AssetDatabase.LoadAssetAtPath<SceneAsset>(path));
					}
					finally
					{
						EditorSceneManager.CloseScene(scene, true);
					}
				}
				foreach (string path in prefabs)
				{
					if (Progress(path, done++, total)) return;
					GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
					if (root != null) ScanRoots(scan, new[] { root }, path, null);
				}
				foreach (string path in assets)
				{
					if (Progress(path, done++, total)) return;
					foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
						if (asset is ScriptableObject so) ScanObject(scan, so, path + ": " + so.name, so);
				}
			}
			finally
			{
				EditorUtility.ClearProgressBar();
			}
			Report(scan, "the project");
		}

		[MenuItem("TinyLang/Scan Project for Errors", true)]
		static bool CanScanProject() => !EditorApplication.isPlayingOrWillChangePlaymode;

		static string[] Paths(string filter)
		{
			string[] guids = AssetDatabase.FindAssets(filter, new[] { "Assets" });
			string[] paths = new string[guids.Length];
			for (int i = 0; i < guids.Length; i++) paths[i] = AssetDatabase.GUIDToAssetPath(guids[i]);
			return paths;
		}

		static bool Progress(string path, int done, int total)
		{
			if (!EditorUtility.DisplayCancelableProgressBar("TinyLang: scanning for errors", path, (float)done / total)) return false;
			Debug.LogWarning("TinyLang: the scan was cancelled.");
			return true;
		}

		static string ScenePath(Scene scene) => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;

		static void Report(Scan scan, string where)
		{
			string summary = $"TinyLang: scanned {scan.scripts} scripts in {where}, {scan.failed} don't compile.";
			if (scan.failed > 0) Debug.LogWarning(summary);
			else Debug.Log(summary);
		}

		// ---- Finding the scripts ----------------------------------------------------------------

		/// <summary><paramref name="context"/>: what a log entry points at, when the components won't outlive the scan (null: the component).</summary>
		static void ScanRoots(Scan scan, GameObject[] roots, string assetPath, Object context)
		{
			foreach (GameObject root in roots)
			foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true))
			{
				if (component == null) continue; // missing script
				string where = $"{assetPath}: {HierarchyPath(component.transform)} ({component.GetType().Name})";
				ScanObject(scan, component, where, context ? context : component);
			}
		}

		static string HierarchyPath(Transform t)
		{
			string path = t.name;
			for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
			return path;
		}

		static void ScanObject(Scan scan, Object target, string where, Object context)
		{
			Walk(target, "", 0, (field, fieldInfo, path) =>
			{
				if (scan.skipInherited && Inherited(target, path)) return;
				scan.scripts++;
				string errors = Errors(field, fieldInfo);
				if (errors == null) return;
				scan.failed++;
				Debug.LogError($"TinyLang compile error in {where}.{path}\n{errors}", context);
			});
		}

		/// <summary>Visits every serialized Tiny script field of <paramref name="obj"/>, in nested classes and lists too, with its path (shots[2].formula).</summary>
		static void Walk(object obj, string path, int depth, Action<TinyUnityScript, FieldInfo, string> found)
		{
			if (depth > MaxDepth) return;
			for (Type type = obj.GetType(); type != null && type != typeof(MonoBehaviour) && type != typeof(ScriptableObject); type = type.BaseType)
			foreach (FieldInfo f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				if (!IsSerialized(f)) continue;
				object value = f.GetValue(obj);
				string fieldPath = path.Length == 0 ? f.Name : path + "." + f.Name;
				if (value is IList list && !(value is string))
				{
					for (int i = 0; i < list.Count; i++) Visit(list[i], f, $"{fieldPath}[{i}]", depth, found);
				}
				else Visit(value, f, fieldPath, depth, found);
			}
		}

		static void Visit(object value, FieldInfo f, string path, int depth, Action<TinyUnityScript, FieldInfo, string> found)
		{
			if (value is TinyUnityScript script) found(script, f, path);
			else if (value != null && !(value is Object) && IsNested(value.GetType())) Walk(value, path, depth + 1, found);
		}

		static bool IsSerialized(FieldInfo f) =>
			!f.IsNotSerialized && (f.IsPublic || f.IsDefined(typeof(SerializeField)) || f.IsDefined(typeof(SerializeReference)));

		static bool IsNested(Type t) => !t.IsPrimitive && !t.IsEnum && t != typeof(string) && t.IsDefined(typeof(SerializableAttribute), false);

		/// <summary>True when the script is a prefab instance's, unchanged from a prefab asset in Assets (which the project scan reads itself).</summary>
		static bool Inherited(Object target, string path)
		{
			if (!PrefabUtility.IsPartOfPrefabInstance(target)) return false;
			Object source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(target);
			if (source == null || !AssetDatabase.GetAssetPath(source).StartsWith("Assets/")) return false;
			SerializedObject so = new(target);
			SerializedProperty code = so.FindProperty(path.Replace("[", ".Array.data[") + ".code");
			return code != null && !code.prefabOverride;
		}

		// ---- Compiling ---------------------------------------------------------------------------

		/// <summary>The compile errors of the script, one per line, or null when it compiles.</summary>
		static string Errors(TinyUnityScript field, FieldInfo fieldInfo)
		{
			TinyScript script = field.Script;
			try
			{
				TupleShape.ReadNames(fieldInfo, script.InputShape, script.OutputShape, out string[] inNames, out string[] outNames);
				script.SetSignatureNames(inNames, outNames);
			}
			catch (Exception) { script.SetSignatureNames(null, null); }

			if (script.GetCompiled() != null) return null;
			if (script.SignatureError != null) return script.SignatureError;
			StringBuilder text = new();
			if (script.LastCompileResult != null)
				foreach (Diagnostic d in script.LastCompileResult.Errors)
					text.Append($"  line {d.Line}: {d.Message}\n");
			return text.Length > 0 ? text.ToString() : "the code doesn't compile";
		}
	}
}
