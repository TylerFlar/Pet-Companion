// Optional integration fixture. Use external walk and run recordings under Assets/Reference in the lab.
using System;
using System.Linq;
using Lycanworks.Pets;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Bone = UnityEngine.HumanBodyBones;

public static class KitRetarget
{
    const string Asset = "Packages/com.vrchat.avatars/Samples/Dynamics/Robot Avatar/Tutorial_Robot_Avatar_Dynamics_Demo_v1.fbx";
    static void Check(bool test, string issue) { if (!test) throw new Exception("Recording: " + issue); }

    public static void Embedded()
    {
        Check(Application.isBatchMode, "batch tests only");
        // Give a copy of a real FBX two takes. The original importer is never changed.
        string target = AssetDatabase.GenerateUniqueAssetPath("Assets/Embedded.fbx");
        Check(AssetDatabase.CopyAsset("Assets/Reference/07_01.fbx", target), "source copy");
        var importer = (ModelImporter)AssetImporter.GetAtPath(target);
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.optimizeGameObjects = false;
        var a = importer.defaultClipAnimations.First();
        var b = importer.defaultClipAnimations.First();
        a.name = "Body|Idle";
        b.name = "Body|WalkForward";
        a.lastFrame = Mathf.Min(80, a.lastFrame);
        b.firstFrame = a.lastFrame;
        importer.clipAnimations = new[] { a, b };
        importer.SaveAndReimport();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(target);
        var child = (GameObject)PrefabUtility.InstantiatePrefab(model);
        var author = child.AddComponent<PetCompanion>();
        Check(author.clipLibrary == model, "missing FBX library");
        var result = PetBuilder.Preview(child);
        var mov = result.GetComponents<ModularAvatarMergeAnimator>().Single(c =>
            c.layerType == VRCAvatarDescriptor.AnimLayerType.Gesture).animator;
        var selected = mov.animationClips.Distinct().Where(c => c.name.StartsWith("Body|")).ToArray();
        Check(selected.Length == 2, "embedded FBX actions");
        foreach (var clip in selected)
        {
            var curves = AnimationUtility.GetCurveBindings(clip);
            Check(curves.Length > 10 && curves.All(b => b.type == typeof(Transform) &&
                result.transform.Find(b.path) != null), "embedded targets");
            foreach (var position in curves.Where(k => k.propertyName.StartsWith("m_LocalPosition.")).GroupBy(b => b.path))
            {
                Vector3 At(float t)
                {
                    var point = Vector3.zero;
                    foreach (var channel in position)
                        point["xyz".IndexOf(channel.propertyName.Last())] = AnimationUtility.GetEditorCurve(clip, channel).Evaluate(t);
                    return point;
                }
                Vector3 delta = At(clip.length) - At(0);
                var parent = result.transform.Find(position.Key).parent;
                var axes = result.transform.Find("World/Anchor/Facing/Feet");
                var distance = axes.InverseTransformVector(parent.TransformVector(delta));
                if (position.Key.EndsWith("/Hips"))
                {
                    Debug.Log($"PETKIT {clip.name} endpoint delta in avatar space {distance:F5}");
                    Check(Vector3.ProjectOnPlane(distance, Vector3.up).magnitude < .001f, "hip travel");
                    Check(Mathf.Abs(distance.y) > .01f, "discarded vertical motion");
                }
            }
            Debug.Log($"PETKIT Embedded {clip.name} length {clip.length:F2}, {curves.Length} transform channels");
        }
        Object.DestroyImmediate(result);
        Object.DestroyImmediate(child);
    }

    public static void Verify()
    {
        Check(Application.isBatchMode, "batch tests only");
        foreach (var input in new[] { "07_01", "09_01" })
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath("Assets/Reference/" + input + ".fbx")
                .OfType<AnimationClip>().First(c => c.isHumanMotion && !c.name.StartsWith("__preview__"));
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Asset);
            var original = Object.Instantiate(model);
            var pet = new GameObject("Recorder");
            var child = Object.Instantiate(model, pet.transform, false);
            child.name = "Skeleton";
            child.transform.localScale = Vector3.one * .4f;
            var controller = new AnimatorController();
            controller.AddLayer("Base");
            string state = input == "07_01" ? "Walk" : "Run";
            var machine = controller.layers[0].stateMachine;
            var entry = machine.AddState(state);
            entry.motion = clip;
            machine.defaultState = entry;
            var author = pet.AddComponent<PetCompanion>();
            author.controller = controller;
            var source = original.GetComponent<Animator>();
            source.runtimeAnimatorController = controller;
            source.applyRootMotion = false;
            source.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            source.fireEvents = false;
            source.Rebind();
            source.Update(0);
            var result = PetBuilder.Preview(pet);
            var root = result.transform.Find("World/Anchor/Facing/Feet/Body/Skeleton");
            Check(root && Mathf.Abs(root.localScale.z - .4f) < .00001f, "lost scale");
            var baked = result.GetComponents<ModularAvatarMergeAnimator>()
                .Single(c => c.layerType == VRCAvatarDescriptor.AnimLayerType.Gesture).animator
                .animationClips.Distinct().Single(c => c.name == clip.name);
            Check(!baked.isHumanMotion && Mathf.Abs(baked.length - clip.length) < .001f, "motion duration or type");
            var body = new[] { Bone.Hips, Bone.Spine, Bone.Head, Bone.LeftHand, Bone.RightHand, Bone.LeftFoot,
                Bone.RightFoot, Bone.RightUpperLeg, Bone.LeftUpperArm };
            float angle = 0, error = 0, displacement = 0;
            Bone worst = Bone.Hips;
            for (int i = 1; i < 40; i++)
            {
                float fraction = i / 40f;
                source.Play(state, 0, fraction);
                source.Update(0);
                baked.SampleAnimation(result, clip.length * fraction);
                displacement = Mathf.Max(displacement, root.localPosition.magnitude);
                foreach (var b in body)
                {
                    var bone = source.GetBoneTransform(b);
                    var path = AnimationUtility.CalculateTransformPath(bone, source.transform);
                    var target = root.Find(path);
                    Check(target, "absent " + path);
                    float difference = Quaternion.Angle(bone.localRotation, target.localRotation);
                    if (difference > angle) { angle = difference; worst = b; }
                    var local = source.transform.InverseTransformPoint(bone.position);
                    var copied = root.InverseTransformPoint(target.position);
                    error = Mathf.Max(error, (copied - local).magnitude);
                }
            }
            Debug.Log($"PETKIT {state} recording {clip.length:F2}s at {clip.frameRate} Hz to {baked.frameRate} Hz, worst {worst} angle {angle:F3} deg, bone position {error*1000:F2} mm, origin travel {displacement:F5} m");
            Check(error < .002f && angle < .5f && displacement < .0001f, "pose accuracy or travel");
            Object.DestroyImmediate(result);
            Object.DestroyImmediate(pet);
            Object.DestroyImmediate(original);
        }
    }
}
