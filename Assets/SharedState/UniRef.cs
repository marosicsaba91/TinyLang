using System;
using UnityEngine;
#if UNITY_EDITOR
using System.Collections.Generic;
using ObjectPicker;
using UnityEditor;
#endif
using Object = UnityEngine.Object;

namespace SharedState;

/// <summary>The non-generic base of <see cref="UniRef{T}"/>, for its drawer.</summary>
[Serializable]
public abstract class UniRef
{
	[SerializeField] protected Object target;
}

/// <summary>
/// A component or an asset that implements the interface T: <code>[SerializeField] UniRef&lt;IFloatState&gt; speed;</code>
/// The Inspector takes only such objects, and its picker lists only them.
/// </summary>
[Serializable]
public class UniRef<T> : UniRef where T : class
{
	public T Interface => target as T;
}

#if UNITY_EDITOR
[CustomPropertyDrawer(typeof(UniRef), true)]
public class UniRefDrawer : PropertyDrawer
{
	public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
	{
		SerializedProperty target = property.FindPropertyRelative("target");
		SerializedObject serializedObject = property.serializedObject;
		string path = target.propertyPath;
		EditorGUI.BeginProperty(position, label, property);
		Rect field = EditorGUI.PrefixLabel(position, label);
		ObjectPickerField.Draw(field, target.objectReferenceValue, InterfaceType(fieldInfo.FieldType), true, picked =>
		{
			serializedObject.Update();
			serializedObject.FindProperty(path).objectReferenceValue = picked;
			serializedObject.ApplyModifiedProperties();
		});
		EditorGUI.EndProperty();
	}

	static Type InterfaceType(Type fieldType)
	{
		if (fieldType.IsArray) fieldType = fieldType.GetElementType();
		else if (fieldType.IsGenericType && fieldType.GetGenericTypeDefinition() == typeof(List<>)) fieldType = fieldType.GetGenericArguments()[0];
		while (!fieldType.IsGenericType || fieldType.GetGenericTypeDefinition() != typeof(UniRef<>)) fieldType = fieldType.BaseType;
		return fieldType.GetGenericArguments()[0];
	}
}
#endif
