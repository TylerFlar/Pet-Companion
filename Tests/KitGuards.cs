using System;
using System.Linq;
using System.Reflection;
using Lycanworks.Pets;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

public static class KitGuards
{
    static void Check(bool ok, string message) { if (!ok) throw new Exception("Guard: " + message); }
    const string Robot = "Packages/com.vrchat.avatars/Samples/Dynamics/Robot Avatar/Avatar Dynamics Robot Avatar PC.unity";

    static void Process(GameObject root, bool mobile)
    {
        var plugin = typeof(PetBuilder).Assembly.GetType("Lycanworks.Pets.PetPlugin");
        try
        {
            plugin.GetMethod("Process", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { root, mobile });
        }
        catch (TargetInvocationException e) { throw e.InnerException; }
    }

    static PetCompanion Child(Transform parent, string name)
    {
        var pet = new GameObject(name);
        pet.transform.SetParent(parent, false);
        return pet.AddComponent<PetCompanion>();
    }

    static void Block(Action attempt, string part)
    {
        try { attempt(); }
        catch (Exception e) when (e.Message.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) { return; }
        throw new Exception("Accepted invalid setup: " + part);
    }

    public static void Verify()
    {
        Check(Application.isBatchMode, "integration test only");
        Check(PetInstallation.Missing().Length == 0, "dependencies");
        var scene = EditorSceneManager.OpenScene(Robot, OpenSceneMode.Single);
        var template = scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<VRCAvatarDescriptor>(true)).First();
        var host = Object.Instantiate(template);
        var root = host.gameObject;
        var first = Child(host.transform, "First");
        var second = Child(host.transform, "Other");
        second.id = first.id;
        Block(() => Process(root, false), "another pet ID");
        second.id = "Other";
        first.name = second.name;
        Block(() => Process(root, false), "duplicate object");
        first.name = "First";
        second.transform.SetParent(first.transform);
        Block(() => Process(root, false), "nested");
        second.transform.SetParent(host.transform);
        var top = host.gameObject.AddComponent<PetCompanion>();
        Block(() => Process(root, false), "wearer");
        Object.DestroyImmediate(top);
        var clip = new AnimationClip { name = "Wrong" };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Missing", typeof(Transform), "m_LocalPosition.x"),
            AnimationCurve.Linear(0,0,1,1));
        second.walk = new[] { clip };
        Block(() => PetBuilder.Preview(second.gameObject), "unambiguous");
        second.walk = Array.Empty<AnimationClip>();
        var skin = second.gameObject.AddComponent<SkinnedMeshRenderer>();
        skin.rootBone = host.transform;
        Block(() => PetBuilder.Preview(second.gameObject), "own bones");
        Object.DestroyImmediate(skin);
        var control = second.gameObject.AddComponent<Animator>();
        var sub = new GameObject("Spare");
        sub.transform.SetParent(second.transform);
        sub.AddComponent<Animator>();
        Block(() => PetBuilder.Preview(second.gameObject), "animation root");
        Object.DestroyImmediate(sub);
        Object.DestroyImmediate(control);
        Check(!root.transform.Find("First/World") && !root.transform.Find("Other/World"), "invalid setup modified source");
        Debug.Log("PETKIT Rejected duplicate IDs, ambiguous names, nesting, wearer marker, missing paths, external skin and multiple animators");

        var model = new GameObject("Static");
        model.AddComponent<PetCompanion>();
        var result = PetBuilder.Preview(model);
        Check(result.GetComponentsInChildren<VRCRaycast>(true).Length == 4, "prop missing probes");
        Check(result.GetComponents<ModularAvatarMergeAnimator>().SelectMany(a => a.animator.animationClips)
            .Any(c => c.name == "Glide"), "prop fallback");
        Object.DestroyImmediate(model);
        Object.DestroyImmediate(result);

        var mobile = Object.Instantiate(root);
        Process(mobile, true);
        var copy = mobile.transform.Find("First");
        Check(copy && copy.childCount == 0 && copy.GetComponent<ModularAvatarParameters>().parameters.Count == 3 &&
            copy.GetComponent<ModularAvatarMenuInstaller>() && !copy.GetComponent<ModularAvatarMergeAnimator>() &&
            !copy.GetComponentInChildren<VRCRaycast>(true) && !copy.GetComponentInChildren<PetCompanion>(true),
            "mobile contains runtime content or lost controls");
        Object.DestroyImmediate(mobile);

        var hidden = Object.Instantiate(root);
        hidden.transform.Find("First").GetComponent<PetCompanion>().enabled = false;
        hidden.transform.Find("Other").gameObject.SetActive(false);
        Process(hidden, false);
        Check(!hidden.transform.Find("First") && !hidden.transform.Find("Other"), "disabled source survived");
        Object.DestroyImmediate(hidden);
        Debug.Log("PETKIT Mobile controls, prop fallback, disabled and inactive sources passed");

        using (new OverrideTemporaryDirectoryScope(null))
        {
            AvatarProcessor.ProcessAvatar(root);
            var pages = host.expressionsMenu.controls.Where(c => c.name == "Pets").ToArray();
            Debug.Log("PETKIT Two companions, Pets menu count " + pages.Length);
            Check(pages.Length == 1, "split menu");
            var names = pages[0].subMenu.controls.Select(c => c.name).ToArray();
            Check(names.Length == 2 && names.Contains("First") && names.Contains("Other"), "missing page");
            Check(host.expressionParameters.parameters.Count(p => p.name.StartsWith("LWP_")) == 6, "parameter cross-talk");
            Check(host.GetComponentsInChildren<VRCRaycast>(true).Length == 8, "two companions");
            Object.DestroyImmediate(root);
        }
        Debug.Log("PETKIT Multi-pet page and parameter separation passed");
    }
}
