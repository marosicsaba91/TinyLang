using ObjectPicker;
using UnityEditor;
using UnityEngine;

namespace Tiny.Editor
{
	[CustomPropertyDrawer(typeof(ImplementsAttribute))]
	public class ImplementsDrawer : PropertyDrawer
	{
		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			SerializedObject serializedObject = property.serializedObject;
			string path = property.propertyPath;
			EditorGUI.BeginProperty(position, label, property);
			Rect field = EditorGUI.PrefixLabel(position, label);
			bool sceneObjects = !EditorUtility.IsPersistent(serializedObject.targetObject);
			ObjectPickerField.Draw(field, property.objectReferenceValue, ((ImplementsAttribute)attribute).type, sceneObjects, picked =>
			{
				// The picker's dropdown calls back after this GUI pass: find the property again.
				serializedObject.Update();
				serializedObject.FindProperty(path).objectReferenceValue = picked;
				serializedObject.ApplyModifiedProperties();
			});
			EditorGUI.EndProperty();
		}
	}
}
