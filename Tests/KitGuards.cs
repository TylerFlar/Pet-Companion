using System;
using System.Linq;
using System.Reflection;
using Lycanworks.Pets;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using VRC.SDK3.Dynamics.Contact.Components;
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

    static void Feedback(GameObject root)
    {
        var copy = Object.Instantiate(root);
        var pet = copy.transform.Find("First").GetComponent<PetCompanion>();
        var clip = new AnimationClip { name = "Stand tall" };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalPosition.y"),
            AnimationCurve.Linear(0, 0, 1, .1f));
        var a = AudioClip.Create("A", 2400, 1, 24000, false);
        var b = AudioClip.Create("B", 2400, 1, 24000, false);
        var first = new PetSound { when=PetSoundEvent.Idle, clips=new[]{a, b} };
        pet.sounds.events = new[] { first };
        var built = PetBuilder.Preview(pet.gameObject);
        Check(built.GetComponentInChildren<AudioSource>(true) && !built.transform.Find("World/Anchor/Rest"),
            "idle-only sound installed interaction rig");
        Object.DestroyImmediate(built);
        first.idleIndex = 1;
        Block(() => PetBuilder.Preview(pet.gameObject), "idle sound index");
        first.idleIndex = 0;
        pet.sounds.events = new[] { first, first };
        Block(() => PetBuilder.Preview(pet.gameObject), "per slot");
        var second = new PetSound { when=PetSoundEvent.Answer, clips=new[]{a} };
        pet.sounds.events = new[] { first, second };
        pet.sounds.far = pet.sounds.near;
        Block(() => PetBuilder.Preview(pet.gameObject), "far");
        pet.sounds.far = 5;
        var pair = new PetGesture { left=PetHandSign.Fist, right=PetHandSign.Fist,
            clip=clip, visitors=PetVisitorHands.Together, sounds=new[]{b} };
        var other = new PetGesture { left=pair.left, right=pair.right, clip=clip, visitors=pair.visitors };
        pet.activities = new PetActivities { enabled=true, reactionsToggle=true, gestures=new[]{pair,other} };
        Block(() => PetBuilder.Preview(pet.gameObject), "pair once");
        other.left = PetHandSign.ThumbsUp;
        Block(() => PetBuilder.Preview(pet.gameObject), "visitor hand position");
        other.visitors = PetVisitorHands.None;
        other.right = PetHandSign.Open;
        Block(() => PetBuilder.Preview(pet.gameObject), "control riding");
        other.right = PetHandSign.Point;
        Block(() => PetBuilder.Preview(pet.gameObject), "directs the pet");
        other.right = PetHandSign.Neutral;
        built = PetBuilder.Preview(pet.gameObject);
        var voice = built.GetComponentsInChildren<AudioSource>(true).Single();
        Check(!voice.loop && !voice.playOnAwake && voice.volume == .5f && voice.maxDistance == 5 &&
            voice.GetComponent<VRCSpatialAudioSource>().UseAudioSourceVolumeCurve, "spatial speaker setup");
        var receivers = built.GetComponentsInChildren<VRCContactReceiver>(true).Where(c =>
            c.parameter.StartsWith(pet.Prefix+"Together")).ToArray();
        Check(receivers.Length == 2 && receivers.All(r => !r.allowSelf && r.allowOthers) &&
            receivers.SelectMany(r => r.collisionTags).OrderBy(n=>n).SequenceEqual(new[]{"HandL","HandR"}),
            "visitor pair must require two hands");
        var graphs = built.GetComponents<ModularAvatarMergeAnimator>().Select(m => (AnimatorController)m.animator).ToArray();
        foreach (var g in graphs)
        {
            Check(g.parameters.Single(q => q.name==pet.Prefix+"Reactions").defaultBool, "reactions should start on");
            var keys = g.parameters.Select(q => q.name).ToArray();
            Check(keys.Distinct().Count()==keys.Length && !keys.Any(k => k.StartsWith(pet.Prefix+"Wide")),
                "duplicate or unused hand signals");
            Check(g.layers.SelectMany(l=>l.stateMachine.states).SelectMany(s=>s.state.transitions)
                .SelectMany(t=>t.conditions).All(c=>keys.Contains(c.parameter)), "unbound gesture input");
        }
        var sounds = graphs.SelectMany(g => g.layers).SelectMany(l=>l.stateMachine.states)
            .SelectMany(s=>s.state.behaviours).OfType<VRCAnimatorPlayAudio>().ToArray();
        Check(sounds.Length==10 && sounds.All(s => built.transform.Find(s.SourcePath)==voice.transform) &&
            sounds.Count(s=>s.StopOnExit && s.Clips.Single()==b)==1 &&
            sounds.Count(s=>s.Clips.Length==1 && s.Clips[0]==a)==8 &&
            sounds.Single(s=>s.Clips.Length==2).PlaybackOrder==VRCAnimatorPlayAudio.Order.UniqueRandom,
            "gesture, idle variations or voice fallback");
        Object.DestroyImmediate(built);
        pet.sounds.muteToggle = pet.activities.reactionsToggle = false;
        built = PetBuilder.Preview(pet.gameObject);
        Check(built.GetComponent<ModularAvatarParameters>().parameters.Count==3 &&
            built.GetComponentInChildren<AudioSource>(true), "optional switches required for audio");
        Object.DestroyImmediate(built);
        pet.sounds.muteToggle = pet.activities.reactionsToggle = true;
        Process(copy, true);
        var empty = copy.transform.Find("First");
        var names = empty.GetComponent<ModularAvatarParameters>().parameters.Select(q=>q.nameOrPrefix).ToArray();
        Check(empty.childCount == 0 && names.Length==5 && names.Contains("LWP_First_Reactions") &&
            names.Contains("LWP_First_Mute") && !empty.GetComponentInChildren<AudioSource>(true) &&
            !empty.GetComponentInChildren<VRCContactReceiver>(true), "mobile gesture or audio controls");
        Object.DestroyImmediate(copy);
        Object.DestroyImmediate(clip);
        Object.DestroyImmediate(a);
        Object.DestroyImmediate(b);
        Debug.Log("PETKIT Audio events, voice fallback, visitor positions, gesture guards and mobile switches passed");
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
        second.stepUp = 0;
        Block(() => PetBuilder.Preview(second.gameObject), "step heights");
        second.stepUp = float.PositiveInfinity;
        Block(() => PetBuilder.Preview(second.gameObject), "height");
        second.stepUp = .30f;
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
        Check(result.GetComponentsInChildren<VRCRaycast>(true).Length == 6, "prop missing probes");
        Check(result.GetComponentsInChildren<VRC.Dynamics.VRCConstraintBase>(true).Length == 20, "base constraint count");
        Check(result.GetComponents<ModularAvatarMergeAnimator>().SelectMany(a => a.animator.animationClips)
            .Any(c => c.name == "Glide"), "prop fallback");
        Object.DestroyImmediate(model);
        Object.DestroyImmediate(result);

        Feedback(root);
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
            Check(host.GetComponentsInChildren<VRCRaycast>(true).Length == 12, "two companions");
            Object.DestroyImmediate(root);
        }
        Debug.Log("PETKIT Multi-pet page and parameter separation passed");
    }
}
