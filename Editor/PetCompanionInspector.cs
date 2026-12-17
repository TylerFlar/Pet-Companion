using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace Lycanworks.Pets
{
    [CustomEditor(typeof(PetCompanion))]
    internal sealed class PetCompanionInspector : Editor
    {
        PetClips clips;
        string issue;
        bool motion, travel, extra, detail, speed;
        bool stale = true;
        double nextRefresh;
        static readonly string[] Roles = { "idle", "walk", "stay", "trot", "run", "turnLeft", "turnRight", "settle", "rise" };
        PetCompanion Pet => (PetCompanion)target;

        void OnEnable()
        {
            EditorApplication.projectChanged += Invalidate;
            EditorApplication.hierarchyChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
        }

        void OnDisable()
        {
            EditorApplication.projectChanged -= Invalidate;
            EditorApplication.hierarchyChanged -= Invalidate;
            Undo.undoRedoPerformed -= Invalidate;
        }

        void Invalidate()
        {
            stale = true;
            Repaint();
        }

        void Analyze(PetCompanion p)
        {
            stale = false;
            nextRefresh = EditorApplication.timeSinceStartup + 2;
            issue = null;
            clips = null;
            try
            {
                var host = p.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (host)
                    PetChecks.Installation(host.gameObject, host.GetComponentsInChildren<PetCompanion>(true));
                else PetChecks.Settings(p);
                clips = new PetClips(p);
                PetChecks.Gaits(p);
                foreach (var clip in p.idle.Concat(p.walk).Concat(p.stay).Concat(p.intermediate.Select(g => g.clip)))
                    clips.Validate(clip);
                foreach (var clip in new[] { p.turnLeft, p.turnRight, p.settle, p.rise, p.trot, p.run })
                    if (clip) clips.Validate(clip);
            }
            catch (Exception e) { issue = e.Message; }
        }

        void Field(string key) => EditorGUILayout.PropertyField(serializedObject.FindProperty(key), true);
        static bool Section(bool open, string title)
        {
            EditorGUILayout.Space(5);
            return EditorGUILayout.Foldout(open, title, true, EditorStyles.foldoutHeader);
        }

        string Choice(string role, string fallback)
        {
            var field = serializedObject.FindProperty(role);
            if (field.isArray)
            {
                if (field.arraySize > 0)
                    return field.arraySize > 1 ? field.arraySize + " variants" :
                        field.GetArrayElementAtIndex(0).objectReferenceValue?.name ?? "Empty";
            }
            else if (field.objectReferenceValue) return field.objectReferenceValue.name;
            var item = clips.Find(role);
            return item ? item.name + "  (auto)" : fallback;
        }

        public override void OnInspectorGUI()
        {
            var p = Pet;
            serializedObject.Update();
            if (stale || Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= nextRefresh)
                Analyze(p);
            Field("displayName");
            Field("id");
            Field("visibleByDefault");
            Field("height");
            string location = "Pets  /  " + p.displayName;
            if (issue != null) EditorGUILayout.HelpBox(issue, MessageType.Error);
            else if (!p.enabled || !p.gameObject.activeSelf || p.CompareTag("EditorOnly"))
                EditorGUILayout.HelpBox("Disabled. This model will be removed from the avatar build.", MessageType.Info);
            else if (!p.GetComponentInParent<VRCAvatarDescriptor>(true))
                EditorGUILayout.HelpBox("Place this model directly under the avatar root to install " + location + ".", MessageType.Info);
            else if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ||
                     EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS)
                EditorGUILayout.HelpBox("Mobile build. Only controls and synced parameters are included.", MessageType.Info);
            else EditorGUILayout.HelpBox(location + "   ·   Show, Stay, Call", MessageType.None);

            if (clips != null)
            {
                EditorGUILayout.Space(6);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    string kind = clips.humanoid ? "Humanoid" : clips.animator ? "Generic Animator" :
                        clips.origin.GetComponent<Animation>() ? "Legacy Animation" : "Transform";
                    EditorGUILayout.LabelField(kind, EditorStyles.boldLabel);
                    if (p.detectClips && clips.controller) EditorGUILayout.LabelField("Controller", clips.controller.name);
                    bool live = clips.CopiesWearer(p);
                    EditorGUILayout.LabelField("Idle", Choice("idle", clips.humanoid ? "VRChat standing pose" : "Hover"));
                    EditorGUILayout.LabelField("Walk", Choice("walk", live ? "Wearer motion" : "Glide"));
                    EditorGUILayout.LabelField("Stay", Choice("stay", "First idle clip"));
                    foreach (var role in Roles.Skip(3))
                    {
                        string value = Choice(role, null);
                        if (value != null) EditorGUILayout.LabelField(ObjectNames.NicifyVariableName(role), value);
                    }
                    if (live)
                        EditorGUILayout.HelpBox("This pet copies your steps. If you stop out of range, it waits briefly and returns to you. Assign a Humanoid walk to let it catch up on foot.", MessageType.Info);
                    else if (p.walk.Length == 0 && !clips.Find("walk") && (clips.animator || p.GetComponentInChildren<SkinnedMeshRenderer>(true)))
                        EditorGUILayout.HelpBox("This pet will glide. To animate its steps, assign a walk that fits this rig under Animation clips.", MessageType.Info);
                    foreach (var note in clips.notes) EditorGUILayout.HelpBox(note, MessageType.Warning);
                }
            }

            motion = Section(motion, "Animation clips");
            if (motion)
            {
                EditorGUILayout.HelpBox("Drag in clips in playback order. The build copies their motion onto the pet and leaves the source clips alone.", MessageType.None);
                Field("detectClips");
                if (clips != null && clips.humanoid && p.walk.Length == 0 && !clips.Find("walk"))
                    Field("copyWearerMotion");
                if (p.detectClips)
                {
                    Field("controller");
                    Field("clipLibrary");
                }
                foreach (var role in Roles) Field(role);
                Field("inPlace");
                if (p.inPlace) Field("motionRoot");
            }
            travel = Section(travel, "Follow and recall");
            if (travel)
            {
                Field("spawn");
                Field("followDistance");
                Field("startDelay");
                Field("stopDistance");
                Field("teleportDistance");
                Field("walkingSpeed");
            }
            detail = Section(detail, "Ground and obstacles");
            if (detail)
            {
                Field("bodyRadius");
                Field("obstacleHeight");
                Field("probeLength");
                Field("stepDown");
            }
            speed = Section(speed, "Stride speeds");
            if (speed)
            {
                Field("authoredSpeed");
                Field("trotSpeed");
                Field("runSpeed");
                Field("intermediate");
                Field("liftOnBlend");
            }
            extra = Section(extra, "Menu and extensions");
            if (extra)
            {
                Field("extras");
                Field("features");
                Field("material");
            }
            if (serializedObject.ApplyModifiedProperties()) Invalidate();
        }

        void OnSceneGUI()
        {
            var p = Pet;
            var parent = p.transform.parent;
            if (!p.enabled || !parent || !parent.GetComponent<VRCAvatarDescriptor>()) return;
            using (new Handles.DrawingScope(parent.localToWorldMatrix))
            {
                var center = Vector3.up * .01f;
                var spawn = center + new Vector3(p.spawn.x, 0, p.spawn.y);
                Handles.color = new Color(.22f,.85f,.72f,.7f);
                Handles.DrawWireDisc(center, Vector3.up, p.stopDistance);
                Handles.DrawWireDisc(spawn, Vector3.up, p.bodyRadius);
                Handles.Label(spawn, p.displayName);
                Handles.color = new Color(.28f,.65f,1,.85f);
                Handles.DrawWireDisc(center, Vector3.up, p.followDistance);
                Handles.Label(center + Vector3.right * p.followDistance, "Follow");
                Handles.color = new Color(1,.6f,.19f,.6f);
                Handles.DrawWireDisc(center, Vector3.up, p.teleportDistance);
            }
        }
    }
}
