using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lycanworks.Pets
{
    // Give long lists a useful collapsed label. An idle slot only matters
    // for the Idle event, and uses the same index as the clip list.
    [CustomPropertyDrawer(typeof(PetGesture))]
    [CustomPropertyDrawer(typeof(PetSound))]
    [CustomPropertyDrawer(typeof(PetActivities.Reply))]
    internal sealed class PetReplyDrawer : PropertyDrawer
    {
        static string Label(SerializedProperty row)
        {
            string Name(SerializedProperty value)
            {
                int i = value.enumValueIndex;
                return i < 0 || i >= value.enumDisplayNames.Length ? "Choose a value" : value.enumDisplayNames[i];
            }
            var when = row.FindPropertyRelative("when");
            if (when != null)
                return Name(when) + (when.intValue == (int)PetSoundEvent.Idle ?
                    " [" + row.FindPropertyRelative("idleIndex").intValue + "]" : "");
            var action = row.FindPropertyRelative("action");
            var pair = action != null ? Name(action) :
                Name(row.FindPropertyRelative("left")) + " + " + Name(row.FindPropertyRelative("right"));
            var clip = row.FindPropertyRelative("clip").objectReferenceValue;
            return pair + "   /   " + (clip ? clip.name : "Assign a clip");
        }

        static IEnumerable<SerializedProperty> Fields(SerializedProperty row)
        {
            if (!row.isExpanded) yield break;
            var field = row.Copy();
            if (!field.NextVisible(true)) yield break;
            do
            {
                if (field.depth <= row.depth) yield break;
                if (field.name == "idleIndex" && row.FindPropertyRelative("when").intValue != (int)PetSoundEvent.Idle)
                    continue;
                yield return field.Copy();
            } while (field.NextVisible(false));
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float height = EditorGUIUtility.singleLineHeight;
            foreach (var field in Fields(property))
                height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(field, true);
            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            try
            {
                position.height = EditorGUIUtility.singleLineHeight;
                property.isExpanded = EditorGUI.Foldout(position, property.isExpanded, Label(property), true);
                using (new EditorGUI.IndentLevelScope())
                {
                    foreach (var field in Fields(property))
                    {
                        position.y += position.height + EditorGUIUtility.standardVerticalSpacing;
                        position.height = EditorGUI.GetPropertyHeight(field, true);
                        EditorGUI.PropertyField(position, field, true);
                    }
                }
            }
            finally { EditorGUI.EndProperty(); }
        }
    }
}
