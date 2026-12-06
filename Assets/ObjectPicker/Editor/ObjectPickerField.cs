using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ObjectPicker
{
    /// <summary>
    /// An Object field for a type that may be an interface: it takes only matching objects (from a GameObject,
    /// its matching component), shows an empty interface field's type name, and its picker button lists only
    /// the matching scene components, prefab components and assets.
    /// </summary>
    public static class ObjectPickerField
    {
        public static void Draw(Rect rect, Object current, Type type, bool allowSceneObjects, Action<Object> set)
        {
            // An invisible button over the Object field's picker button opens the list of matching objects instead.
            Color color = GUI.color;
            GUI.color = Color.clear;
            if (GUI.Button(new Rect(rect.xMax - 20, rect.y, 20, rect.height), GUIContent.none))
                new ObjectPickerDropdown(type, allowSceneObjects, set).Show(rect);
            GUI.color = color;

            Type fieldType = typeof(Object).IsAssignableFrom(type) ? type : typeof(Object);
            EditorGUI.BeginChangeCheck();
            Object picked = EditorGUI.ObjectField(rect, GUIContent.none, current, fieldType, allowSceneObjects);
            if (EditorGUI.EndChangeCheck())
            {
                if (picked != null && !type.IsInstanceOfType(picked))
                {
                    Component component = picked is GameObject go ? go.GetComponent(type) : picked is Component c ? c.GetComponent(type) : null;
                    if (component == null) Debug.LogWarning($"{picked.name} is not {type.Name}");
                    picked = component;
                }
                if (picked != null || current != null) set(picked);
            }

            if (current == null && type.IsInterface)
                GUI.Label(new Rect(rect.x, rect.y, rect.width - 20, rect.height), ObjectNames.NicifyVariableName(type.Name),
                    new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight });
        }
    }

    /// <summary>The scene's components, prefabs' components and assets of a type (or implementing an interface), grouped by type.</summary>
    public sealed class ObjectPickerDropdown : AdvancedDropdown
    {
        readonly Type _type;
        readonly bool _allowSceneObjects;
        readonly Action<Object> _set;

        public ObjectPickerDropdown(Type type, bool allowSceneObjects, Action<Object> set) : base(new AdvancedDropdownState())
        {
            _type = type;
            _allowSceneObjects = allowSceneObjects;
            _set = set;
            minimumSize = new Vector2(260, 320);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            AdvancedDropdownItem root = new("Select " + ObjectNames.NicifyVariableName(_type.Name));
            IEnumerable<IGrouping<Type, Object>> groups = TypeCache.GetTypesDerivedFrom(_type).Append(_type)
                .Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition && typeof(Object).IsAssignableFrom(t))
                .SelectMany(Candidates).Distinct()
                .GroupBy(o => o.GetType()).OrderBy(g => g.Key.Name);
            foreach (IGrouping<Type, Object> group in groups)
            {
                string icon = typeof(ScriptableObject).IsAssignableFrom(group.Key) ? "ScriptableObject Icon" : "cs Script Icon";
                AdvancedDropdownItem groupItem = new(ObjectNames.NicifyVariableName(group.Key.Name)) { icon = EditorGUIUtility.IconContent(icon).image as Texture2D };
                foreach (Object candidate in group.OrderBy(o => o.name))
                    groupItem.AddChild(new ObjectItem(candidate is Component c ? c.gameObject.name : candidate.name, candidate)
                        { icon = EditorGUIUtility.ObjectContent(candidate, group.Key).image as Texture2D });
                root.AddChild(groupItem);
            }
            if (root.childList.Count == 0) root.AddChild(new AdvancedDropdownItem("<No matching objects>") { enabled = false });
            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is ObjectItem objectItem) _set(objectItem.Target);
        }

        IEnumerable<Object> Candidates(Type type)
        {
            bool isComponent = typeof(Component).IsAssignableFrom(type);
            if (isComponent && _allowSceneObjects)
                foreach (Object component in Object.FindObjectsByType(type, FindObjectsInactive.Include))
                    yield return component;
            foreach (string guid in AssetDatabase.FindAssets("t:" + type.Name))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!isComponent) yield return AssetDatabase.LoadAssetAtPath(path, type);
                else if (AssetDatabase.LoadAssetAtPath<GameObject>(path) is GameObject prefab && prefab.GetComponent(type) is Component component)
                    yield return component;
            }
        }

        sealed class ObjectItem : AdvancedDropdownItem
        {
            public Object Target { get; }
            public ObjectItem(string name, Object target) : base(name) => Target = target;
        }
    }
}
