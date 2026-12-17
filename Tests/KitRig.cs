// Headless integration tests. Models are read from the installed SDK and never exported.
using System;
using System.Linq;
using System.Collections.Generic;
using Lycanworks.Pets;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using Object = UnityEngine.Object;
using Bone = UnityEngine.HumanBodyBones;

public static class KitRig
{
    const string Folder = "Packages/com.vrchat.avatars/Samples/Dynamics/Robot Avatar/";
    const string Body = "World/Anchor/Facing/Feet/Body";
    static void Check(bool ok, string message) { if (!ok) throw new Exception("Rig: " + message); }

    static AnimationClip[] Actions(GameObject root)
    {
        var motion = root.GetComponents<ModularAvatarMergeAnimator>()
            .Single(m => m.layerType == VRCAvatarDescriptor.AnimLayerType.Gesture).animator;
        var clips = motion.animationClips.Distinct()
            .Where(c => AnimationUtility.GetCurveBindings(c).Any(b => b.type == typeof(Transform))).ToArray();
        Check(!root.GetComponentInChildren<Animator>(true), "second Animator survived");
        foreach (var c in clips)
        {
            Check(!c.isHumanMotion, "Humanoid bindings in " + c.name);
            foreach (var b in AnimationUtility.GetCurveBindings(c))
                Check(b.type == typeof(Transform) && (b.path == Body || b.path.StartsWith(Body + "/")) &&
                    root.transform.Find(b.path), "bad path " + b.path);
        }
        return clips;
    }

    static void Generic()
    {
        var model = new GameObject("Small Steps");
        var p = model.AddComponent<PetCompanion>();
        Check(p.id == "SmallSteps" && p.displayName == model.name, "Add Component defaults");
        var rig = new GameObject("Rig").AddComponent<Animator>();
        rig.transform.SetParent(model.transform, false);
        new GameObject("Paw").transform.SetParent(rig.transform, false);
        var controller = new AnimatorController { name = "Nested" };
        controller.AddLayer("Base");
        var states = controller.layers[0].stateMachine.AddStateMachine("Locomotion");
        AnimationClip Make(string name, float lift)
        {
            var c = new AnimationClip { name = name };
            AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve("Paw", typeof(Transform), "m_LocalPosition.y"),
                new AnimationCurve(new Keyframe(0, 0), new Keyframe(.5f, lift), new Keyframe(1, 0)));
            return c;
        }
        var original = Make("A", .12f);
        var swap = Make("Alternate", .32f);
        states.AddState("Walking").motion = original;
        states.AddState("Idle").motion = Make("B", .05f);
        states.AddState("Sit").motion = Make("C", .02f);
        states.AddState("Walk Back").motion = Make("D", .9f);
        var replacement = new AnimatorOverrideController(controller);
        replacement[original] = swap;
        rig.runtimeAnimatorController = replacement;
        var result = PetBuilder.Preview(model);
        var clips = Actions(result);
        var selected = clips.Select(c => c.name).OrderBy(s => s).ToArray();
        Check(selected.SequenceEqual(new[] { "Alternate", "B", "C" }), "controller picked " + string.Join(",", selected));
        var walk = clips.Single(c => c.name == "Alternate");
        walk.SampleAnimation(result, .5f);
        var paw = result.transform.Find(Body + "/Rig/Paw");
        Check(Mathf.Abs(paw.localPosition.y - .32f) < .0001f, "override not applied");
        Check(rig.runtimeAnimatorController == replacement && p.walk.Length == 0, "source controller changed");
        Object.DestroyImmediate(result);
        p.walk = new[] { Make("Manual", .4f) };
        result = PetBuilder.Preview(model);
        Check(Actions(result).Any(c => c.name == "Manual"), "manual selection lost to controller");
        Object.DestroyImmediate(result);
        p.detectClips = false;
        result = PetBuilder.Preview(model);
        Check(Actions(result).All(c => c.name == "Manual" || c.name == "Hover"), "automatic clips not disabled");
        Object.DestroyImmediate(result);
        Object.DestroyImmediate(model);
        var item = new GameObject("Pocket");
        var anim = item.AddComponent<Animation>();
        var target = new GameObject("Paw");
        target.transform.SetParent(item.transform, false);
        var legacy = Make("Walk", .27f);
        legacy.legacy = true;
        anim.AddClip(legacy, "Walk");
        item.AddComponent<PetCompanion>();
        var animated = PetBuilder.Preview(item);
        Check(!animated.GetComponentInChildren<Animation>(true) && Actions(animated).Any(c => c.name == "Walk"),
            "legacy clip source");
        Object.DestroyImmediate(animated);
        Object.DestroyImmediate(item);
        Debug.Log("PETKIT Legacy Animation and automatic selection opt-out passed");
        Debug.Log("PETKIT Nested Generic Animator, state names, override clips and manual selection passed");
    }

    static AnimationClip Muscle()
    {
        var c = new AnimationClip { name = "Stride", frameRate = 60 };
        var muscle = HumanTrait.MuscleName.First(s => s.StartsWith("Left Upper Leg Front-Back"));
        AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve("", typeof(Animator), muscle),
            new AnimationCurve(new Keyframe(0, -.45f), new Keyframe(.5f, .5f), new Keyframe(1, -.45f)));
        string path = AssetDatabase.GenerateUniqueAssetPath("Assets/Stride.anim");
        AssetDatabase.CreateAsset(c, path);
        AssetDatabase.SaveAssets();
        Check(c.isHumanMotion, "muscle fixture has no Humanoid curves");
        return c;
    }

    static void Human()
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "Tutorial_Robot_Avatar_Dynamics_Demo_v1.fbx");
        var source = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        source.name = "Buddy";
        source.transform.localScale = Vector3.one * .35f;
        var driver = source.GetComponent<Animator>();
        var p = source.AddComponent<PetCompanion>();
        Check(p.clipLibrary == asset && driver.isHuman, "imported Humanoid not recognized");
        string PathOf(Bone bone) => Body + "/" + AnimationUtility.CalculateTransformPath(driver.GetBoneTransform(bone), driver.transform);
        var anklePath = PathOf(Bone.LeftFoot);
        var hipPath = PathOf(Bone.LeftUpperLeg);
        var before = driver.GetBoneTransform(Bone.LeftUpperLeg).localRotation;
        var first = PetBuilder.Preview(source);
        var motions = Actions(first);
        Check(motions.Any(c => c.name == "Companion idle") && motions.Any(c => c.name == "Companion run"),
            "automatic idle/run missing: " + string.Join(",", motions.Select(c => c.name)));
        var walk = motions.Single(c => c.name == "Companion walk");
        var ankle = first.transform.Find(anklePath);
        var feet = first.transform.Find(Body).parent;
        var points = Enumerable.Range(0, 41).Select(i =>
        {
            walk.SampleAnimation(first, walk.length * i / 40f);
            return feet.InverseTransformPoint(ankle.position);
        }).ToArray();
        var stride = points[0].z - points[20].z;
        var lift = points.Max(v => v.y) - points[0].y;
        float slip = Enumerable.Range(0, 21).Max(i =>
            (points[i] - Vector3.Lerp(points[0], points[20], i / 20f)).magnitude);
        Debug.Log($"PETKIT Humanoid stride {stride:F4} lift {lift:F4} plant error {slip:F5} m");
        Check(stride > .03f && lift > .008f && slip < .005f && (points[0]-points[40]).magnitude < .002f,
            "leg did not plant, lift and loop");
        Object.DestroyImmediate(first);
        var muscle = Muscle();
        p.walk = new[] { muscle };
        var result = PetBuilder.Preview(source);
        var baked = Actions(result).Single(c => c.name == muscle.name);
        var thigh = result.transform.Find(hipPath);
        baked.SampleAnimation(result, 0);
        var start = thigh.localRotation;
        baked.SampleAnimation(result, .5f);
        float arc = Quaternion.Angle(start, thigh.localRotation);
        Debug.Log($"PETKIT Retargeted thigh swing {arc:F2} degrees, {AnimationUtility.GetCurveBindings(baked).Length} bindings");
        Check(arc > 10f, "motion was not retargeted");
        Check(Quaternion.Angle(before, driver.GetBoneTransform(Bone.LeftUpperLeg).localRotation) < .1f &&
            p.walk[0] == muscle && muscle.isHumanMotion, "changed original skeleton or clip");
        Object.DestroyImmediate(result);
        string path = AssetDatabase.GenerateUniqueAssetPath("Assets/Buddy.prefab");
        var saved = PrefabUtility.SaveAsPrefabAsset(source, path);
        Object.DestroyImmediate(source);
        var scene = EditorSceneManager.OpenScene(Folder + "Avatar Dynamics Robot Avatar PC.unity", OpenSceneMode.Single);
        var robot = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<VRCAvatarDescriptor>(true)).First();
        using (new OverrideTemporaryDirectoryScope(null))
        {
            var sample = Object.Instantiate(robot);
            sample.gameObject.name = "RigCheck";
            var companion = Object.Instantiate(saved, sample.transform, false);
            companion.name = "Buddy";
            AvatarProcessor.ProcessAvatar(sample.gameObject);
            var merged = sample.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.Gesture).animatorController;
            var actions = merged.animationClips.Distinct().Where(c => c.name.Contains("Stride")).ToArray();
            Check(actions.Length != 0, "missing merged stride");
            foreach (var clip in actions)
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    Check(b.type == typeof(Transform) && b.path.StartsWith("Buddy/" + Body + "/") &&
                        sample.transform.Find(b.path), "wearer binding " + b.path);
            Check(sample.GetComponentsInChildren<Animator>(true).Length == robot.GetComponentsInChildren<Animator>(true).Length,
                "extra animator");
            // Exercise the compiled path on a live Humanoid Animator with the SDK gesture mask.
            // The pet and wearer deliberately have identical skeleton names.
            var owner = sample.GetComponent<Animator>();
            var ownerBone = owner.GetBoneTransform(Bone.LeftUpperLeg);
            var petBone = sample.transform.Find("Buddy/" + hipPath);
            var gesture = sample.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.Gesture);
            owner.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var graph = PlayableGraph.Create("Pet isolation");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(graph, "Gesture", owner);
                var layers = AnimationLayerMixerPlayable.Create(graph, 2);
                var input = AnimationClipPlayable.Create(graph, actions.First());
                input.SetSpeed(0);
                input.SetApplyFootIK(false);
                input.SetApplyPlayableIK(false);
                graph.Connect(input, 0, layers, 1);
                layers.SetInputWeight(1, 1f);
                if (gesture.mask) layers.SetLayerMaskFromAvatarMask(1, gesture.mask);
                output.SetSourcePlayable(layers);
                graph.Play();
                input.SetTime(0);
                graph.Evaluate(1f/60);
                var ownerPose = ownerBone.localRotation;
                var buddyPose = petBone.localRotation;
                input.SetTime(.5);
                graph.Evaluate(1f/60);
                float wearerDelta = Quaternion.Angle(ownerPose, ownerBone.localRotation);
                float petDelta = Quaternion.Angle(buddyPose, petBone.localRotation);
                Debug.Log($"PETKIT Masked Animator thigh swing, pet {petDelta:F3}, wearer {wearerDelta:F3} degrees");
                Check(wearerDelta < .1f && Mathf.Abs(petDelta - arc) < .1f, "Gesture mask or skeletal cross-talk");
            }
            finally { graph.Destroy(); }
            Object.DestroyImmediate(sample.gameObject);
        }
        Debug.Log("PETKIT Imported Humanoid, generated walk, muscle clip and isolated merged paths passed");
    }

    public static void Verify()
    {
        Check(Application.isBatchMode, "run only in the integration lab");
        Generic();
        Human();
    }
}
