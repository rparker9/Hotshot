using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.EditorTools
{
    /// <summary>
    /// [PickType] on a [SerializeReference] field: a foldout with a dropdown (right of the label) of every concrete
    /// [Serializable] class that fits the field's type, and the chosen one's fields under it. Picking another type
    /// starts it from its defaults (Undo brings the old one back).
    /// </summary>
    [CustomPropertyDrawer(typeof(PickTypeAttribute))]
    public sealed class PickTypeDrawer : PropertyDrawer
    {
        private static float Line => EditorGUIUtility.singleLineHeight;
        private static float Gap => EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.ManagedReference)
            {
                EditorGUI.LabelField(position, label.text, "[PickType] needs [SerializeReference]");
                return;
            }

            EditorGUI.BeginProperty(position, label, property);

            object current = property.managedReferenceValue;
            var header = new Rect(position.x, position.y, EditorGUIUtility.labelWidth, Line);
            if (current != null) property.isExpanded = EditorGUI.Foldout(header, property.isExpanded, label, true);
            else EditorGUI.LabelField(header, label);

            var button = new Rect(position.x + EditorGUIUtility.labelWidth + 2f, position.y,
                                  position.width - EditorGUIUtility.labelWidth - 2f, Line);
            string shown = current != null ? ObjectNames.NicifyVariableName(current.GetType().Name) : "(none: pick one)";
            if (EditorGUI.DropdownButton(button, new GUIContent(shown), FocusType.Keyboard))
                ShowMenu(property, current?.GetType());

            if (current != null && property.isExpanded)
            {
                EditorGUI.indentLevel++;
                float y = position.y + Line + Gap;
                foreach (SerializedProperty child in Children(property))
                {
                    float h = EditorGUI.GetPropertyHeight(child, true);
                    EditorGUI.PropertyField(new Rect(position.x, y, position.width, h), child, true);
                    y += h + Gap;
                }
                EditorGUI.indentLevel--;
            }

            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float height = Line;
            if (property.propertyType != SerializedPropertyType.ManagedReference) return height;
            if (property.managedReferenceValue == null || !property.isExpanded) return height;
            foreach (SerializedProperty child in Children(property))
                height += Gap + EditorGUI.GetPropertyHeight(child, true);
            return height;
        }

        /// <summary>The picked object's own visible fields, one level down.</summary>
        private static System.Collections.Generic.IEnumerable<SerializedProperty> Children(SerializedProperty property)
        {
            SerializedProperty it = property.Copy();
            SerializedProperty end = property.GetEndProperty();
            bool enter = true;
            while (it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end))
            {
                enter = false;
                yield return it.Copy();
            }
        }

        private void ShowMenu(SerializedProperty property, Type current)
        {
            Type field = fieldInfo.FieldType;
            Type baseType = field.IsArray ? field.GetElementType()
                          : field.IsGenericType && field.GetGenericTypeDefinition() == typeof(System.Collections.Generic.List<>)
                              ? field.GetGenericArguments()[0]
                              : field;
            var types = TypeCache.GetTypesDerivedFrom(baseType)
                .Append(baseType)
                .Where(t => !t.IsAbstract && !t.IsGenericType && t.IsSerializable &&
                            !typeof(UnityEngine.Object).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
                .Distinct()
                .OrderBy(t => t.Name);

            var menu = new GenericMenu();
            SerializedObject owner = property.serializedObject;
            string path = property.propertyPath;
            foreach (Type type in types)
            {
                Type picked = type;
                menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(type.Name)), type == current, () =>
                {
                    if (picked == current) return;   // already this: keep its settings
                    owner.Update();
                    owner.FindProperty(path).managedReferenceValue = Activator.CreateInstance(picked);
                    owner.ApplyModifiedProperties();
                });
            }
            if (menu.GetItemCount() == 0)
                menu.AddDisabledItem(new GUIContent($"No [Serializable] classes derive from {baseType.Name}"));
            menu.ShowAsContext();
        }
    }
}
