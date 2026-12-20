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
        bool motion, travel, extra, detail, speed, interactions, sounds;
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
                if (p.activities?.enabled == true)
                {
                    foreach (var response in p.activities.replies) clips.Validate(response.clip);
                    foreach (var gesture in p.activities.gestures) clips.Validate(gesture.clip);
                }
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
            else
            {
                var labels = "Show, Stay, Call";
                if (p.activities?.enabled == true && p.activities.reactionsToggle) labels += ", Reactions";
                if (PetBuilder.HasSounds(p) && p.sounds.muteToggle) labels += ", Mute";
                EditorGUILayout.HelpBox(location + "   ·   " + labels, MessageType.None);
            }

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
                Field("stepUp");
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
            interactions = Section(interactions, "Interactions");
            if (interactions)
            {
                Field("activities.enabled");
                if (p.activities?.enabled == true) InteractionFields(p);
            }
            sounds = Section(sounds, "Sounds");
            if (sounds)
            {
                EditorGUILayout.HelpBox("Add an Idle sound by slot, starting at 0. Answer covers all speech rhythms until you give one its own sound. All replies share one speaker.", MessageType.None);
                foreach (string key in new[] { "events", "muteToggle", "volume", "position", "near", "far" })
                    Field("sounds." + key);
                if (p.activities?.enabled != true && p.sounds.events.Any(s => s != null && s.when != PetSoundEvent.Idle))
                    EditorGUILayout.HelpBox("Enable Interactions to play sounds other than Idle.", MessageType.Warning);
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

        void InteractionFields(PetCompanion p)
        {
            var a = p.activities;
            void Option(string key) => Field("activities." + key);
            Option("reactionsToggle");
            Option("gestures");
            if (a.gestures.Length > 0)
            {
                Option("gestureHold");
                Option("gestureCooldown");
                if (a.gestures.Any(g => g != null && g.visitors != PetVisitorHands.None))
                {
                    Option("visitorScale");
                    Option("visitorOffset");
                    EditorGUILayout.HelpBox("Visitors trigger a reply by holding both hands in the marked zones. Only the wearer's finger gestures are available.", MessageType.None);
                }
            }
            Option("acceptTouch");
            Option("allowGrabbing");
            if (a.acceptTouch || a.allowGrabbing) Option("touchHeight");
            if (a.acceptTouch) Option("palmHeight");
            Option("rideOnShoulder");
            if (a.rideOnShoulder)
            {
                Option("betweenShoulders");
                Option("shoulderOffset");
                Option("shoulderRotation");
                Option("boardingOffset");
                EditorGUILayout.HelpBox("Hold left thumbs up and right open for 0.8 seconds. Release and repeat to dismount. Call also brings the pet down.", MessageType.None);
            }
            Option("greetingTag");
            Option("answerVoice");
            if (a.answerVoice) { Option("voiceThreshold"); Option("replyCooldown"); }
            Option("watchWhenAway");
            Option("celebrateReturn");
            Option("investigatePoint");
            Option("wander");
            if (a.wander) Option("idleSeconds");
            if ((a.wander || a.investigatePoint) && clips != null && clips.CopiesWearer(p))
                EditorGUILayout.HelpBox("Pointing and wandering need an independent walk or glide. Assign a walk or turn off Copy Wearer Motion.", MessageType.Warning);
            EditorGUILayout.LabelField("Response clips", EditorStyles.boldLabel);
            Option("replies");
            EditorGUILayout.HelpBox("Assign the reactions you have. Missing clips use the first idle. Stay pauses interactions.", MessageType.None);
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
                if (p.activities?.enabled == true && interactions)
                {
                    Handles.color = new Color(.38f, .78f, 1, .85f);
                    var facing = Quaternion.LookRotation(-spawn.normalized, Vector3.up);
                    foreach (var entry in p.activities.gestures)
                    {
                        if (entry == null || entry.visitors == PetVisitorHands.None) continue;
                        foreach (var side in new[] { -1, 1 })
                        {
                            if (side == 1 && entry.visitors == PetVisitorHands.Together) continue;
                            var zone = PetBuilder.HandZone(p.activities, entry.visitors, side);
                            var spot = spawn + facing * zone.position;
                            Handles.DrawWireDisc(spot, Vector3.up, zone.radius);
                            Handles.DrawWireDisc(spot, facing * Vector3.forward, zone.radius);
                            Handles.Label(spot, entry.visitors.ToString());
                        }
                    }
                }
                Handles.color = new Color(1,.6f,.19f,.6f);
                Handles.DrawWireDisc(center, Vector3.up, p.teleportDistance);
            }
        }
    }
}
