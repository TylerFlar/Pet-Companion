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
using VRC.SDK3.Dynamics.Constraint.Components;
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
            .Where(c => !c.name.StartsWith("Step heights ") &&
                AnimationUtility.GetCurveBindings(c).Any(b => b.type == typeof(Transform))).ToArray();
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
        // No avatar-specific extension is needed to assign a response on
        // a nested Generic clip. Inputs remain outside expression storage.
        Check(!p.activities.enabled, "old models opted into new contacts");
        p.activities.enabled = true;
        p.activities.replies = new[] { new PetActivities.Reply {
            action = PetResponse.Greet, clip = Make("Wave", .37f)
        } };
        result = PetBuilder.Preview(model);
        Check(result.GetComponent<ModularAvatarParameters>().parameters.Count == 3, "interaction expression cost");
        var rays=result.GetComponentsInChildren<VRCRaycast>(true);
        Check(rays.Length == 7, "point ray");
        var probe=rays.Single(r=>r.Parameter == p.Prefix+"Point");
        var setting=probe.BehaviorOnMiss;
        Debug.Log($"PETKIT Pointer uses {setting} ({(int)setting}) on {probe.name} at {probe.Distance} m");
        Check(setting == VRCRaycast.MissBehavior.DoNothing, "lost point replaced a valid floor hit: "+setting);
        var pb = result.GetComponentsInChildren<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>(true).Single();
        Check(pb.parameter == p.Prefix+"Grip" && pb.resetWhenDisabled && pb.rootTransform && pb.rootTransform.childCount == 1, "grab handle");
        foreach (var graph in result.GetComponents<ModularAvatarMergeAnimator>().Select(m => (AnimatorController)m.animator))
        {
            var bankNames = graph.parameters.Select(q => q.name).ToArray();
            Check(bankNames.Distinct().Count() == bankNames.Length, "duplicate inputs");
            var instrumented = graph.layers.SelectMany(l => l.stateMachine.states).Select(n => n.state).ToArray();
            Check(instrumented.Any(s => s.name == "Follow point") && instrumented.Any(s => s.name == "Greet neighbour"), "activity states");
            foreach(var tree in instrumented.Select(s=>s.motion).OfType<BlendTree>())
                Check(bankNames.Contains(tree.blendParameter), "missing blend input "+tree.blendParameter);
            foreach (var transition in instrumented.SelectMany(s => s.transitions))
                Check(transition.destinationState && transition.conditions.All(c => bankNames.Contains(c.parameter)), "unbound transition");
            foreach (var clip in graph.animationClips.Distinct())
                foreach (var track in AnimationUtility.GetCurveBindings(clip).Where(t => t.path.Length > 0))
                    Check(result.transform.Find(track.path), "missing interaction path " + track.path);
        }
        var welcome = result.GetComponents<ModularAvatarMergeAnimator>().SelectMany(m => m.animator.animationClips)
            .First(c => c.name == "Wave");
        welcome.SampleAnimation(result, .5f);
        Check(Mathf.Abs(result.transform.Find(Body + "/Rig/Paw").localPosition.y - .37f) < .0001f, "guest motion retarget");
        Object.DestroyImmediate(result);
        p.activities = new PetActivities { enabled=true, acceptTouch=false, allowGrabbing=false, rideOnShoulder=false,
            greetingTag="", investigatePoint=false, wander=false };
        result = PetBuilder.Preview(model);
        Check(result.GetComponentsInChildren<VRCRaycast>(true).Length == 6 &&
            result.GetComponentsInChildren<VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver>(true).Length == 1 &&
            !result.GetComponentInChildren<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>(true), "unwanted activity sensors");
        Object.DestroyImmediate(result);
        p.activities = new PetActivities();
        Debug.Log("PETKIT Optional gestures, contact rig, response clips and unchanged expression cost passed");
        var wrong = Make("Walk", .2f);
        var binding = AnimationUtility.GetCurveBindings(wrong)[0];
        var curves = AnimationUtility.GetEditorCurve(wrong, binding);
        AnimationUtility.SetEditorCurve(wrong, binding, null);
        binding.path = "Missing";
        AnimationUtility.SetEditorCurve(wrong, binding, curves);
        var backup = new AnimatorController();
        backup.AddLayer("Clips");
        var bank = backup.layers[0].stateMachine;
        bank.AddState("Walk").motion = wrong;
        bank.AddState("Stroll").motion = swap;
        p.walk = Array.Empty<AnimationClip>();
        p.controller = backup;
        result = PetBuilder.Preview(model);
        Check(Actions(result).Any(c => c.name == "Alternate"), "incompatible automatic clip blocked a compatible walk");
        Object.DestroyImmediate(result);
        p.walk = new[] { Make("Manual", .4f) };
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
        // A standalone preview has no wearer, so it should show the SDK stance.
        Check(motions.Length == 1 && motions[0].name == "VRChat standing pose", "unexpected automatic clip");
        var ankle = first.transform.Find(anklePath);
        var head = first.transform.Find(PathOf(Bone.Head));
        motions[0].SampleAnimation(first, 0);
        Vector3 initial = ankle.position;
        motions[0].SampleAnimation(first, .5f);
        Check(head.position.y > ankle.position.y + .1f && Vector3.Distance(initial, ankle.position) < .0001f,
            "the standing pose moved or collapsed");
        Object.DestroyImmediate(first);

        const string Walk = "Packages/com.vrchat.avatars/Samples/AV3 Demo Assets/Animation/ProxyAnim/proxy_walk_forward.anim";
        var proxy = AssetDatabase.LoadAssetAtPath<AnimationClip>(Walk);
        if (proxy && proxy.length == 0)
        {
            p.walk = new[] { Object.Instantiate(proxy) };
            try
            {
                PetBuilder.Preview(source);
                throw new Exception("accepted a cloned single-frame walk");
            }
            catch (ArgumentException e) when (e.Message.Contains("placeholder")) { }
            Object.DestroyImmediate(p.walk[0]);
            p.walk = Array.Empty<AnimationClip>();
        }
        var wearer = Object.Instantiate(asset);
        var ownerAnim = wearer.GetComponent<Animator>();
        var ownerLeg = ownerAnim.GetBoneTransform(Bone.LeftUpperLeg);
        var child = PetBuilder.Preview(source, wearer.transform);
        var leg = child.transform.Find(hipPath);
        var bindings = child.transform.Find(Body).GetComponentsInChildren<VRCRotationConstraint>(true);
        var link = leg.GetComponent<VRCRotationConstraint>();
        Check(bindings.Length >= 15 && bindings.Length <= 22 && link && link.SolveInLocalSpace &&
            link.Sources[0].SourceTransform == ownerLeg && !link.IsActive &&
            Quaternion.Angle(leg.localRotation, Quaternion.Euler(link.RotationAtRest)) < .1f,
            "live leg source or standing rotation");
        Check(bindings.All(b => b.Sources[0].SourceTransform.IsChildOf(wearer.transform) &&
            !b.Sources[0].SourceTransform.IsChildOf(child.transform)), "unexpected joint source");
        var fx = child.GetComponents<ModularAvatarMergeAnimator>()
            .Single(m => m.layerType == VRCAvatarDescriptor.AnimLayerType.FX).animator;
        // Both layers have to stop together. Stay and Call must still interrupt a pause.
        foreach (var merge in child.GetComponents<ModularAvatarMergeAnimator>())
        {
            var machine = ((AnimatorController)merge.animator).layers[0].stateMachine;
            var wait = machine.states.Single(x => x.state.name == "Wait for steps").state;
            var walk = machine.states.Single(x => x.state.name == "Walk").state;
            Check(walk.transitions.Any(t => t.destinationState == wait &&
                t.conditions.Any(c => c.parameter == "VelocityMagnitude" && c.mode == AnimatorConditionMode.Less)),
                "no stationary fallback");
            Check(wait.transitions.Any(t => t.hasExitTime && t.destinationState.name == "Arrive" &&
                Mathf.Abs(t.exitTime * wait.motion.averageDuration - .6f) < .01f), "no delayed recall");
            foreach (string control in new[] { "Stay", "Call", "Show" })
                Check(wait.transitions.Any(t => !t.hasExitTime && t.conditions.Any(c => c.parameter == p.Prefix + control)),
                    "pause ignored " + control);
        }
        var on = fx.animationClips.First(c => c.name == "Wearer motion");
        var off = fx.animationClips.First(c => c.name == "Pet pose");
        on.SampleAnimation(child, 0);
        Check(bindings.All(b => b.IsActive && b.GlobalWeight == 1), "motion links did not switch on");
        off.SampleAnimation(child, 0);
        Check(bindings.All(b => !b.IsActive && b.GlobalWeight == 0), "motion links did not switch off");
        Debug.Log($"PETKIT SDK pose, cloned proxy guard and {bindings.Length} live Humanoid joints passed");
        Object.DestroyImmediate(child);
        p.copyWearerMotion = false;
        var glide = PetBuilder.Preview(source, wearer.transform);
        Check(!glide.transform.Find(Body).GetComponentInChildren<VRCRotationConstraint>(true), "copy opt-out ignored");
        Check(!glide.GetComponents<ModularAvatarMergeAnimator>()
            .SelectMany(m => ((AnimatorController)m.animator).layers[0].stateMachine.states)
            .Any(s => s.state.name == "Wait for steps"), "glide took the live motion path");
        Object.DestroyImmediate(glide);
        p.copyWearerMotion = true;
        Object.DestroyImmediate(wearer);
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
        Check(!result.GetComponents<ModularAvatarMergeAnimator>()
            .SelectMany(m => ((AnimatorController)m.animator).layers[0].stateMachine.states)
            .Any(s => s.state.name == "Wait for steps"), "supplied walk lost independent movement");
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
            var live = Object.Instantiate(robot);
            var twin = Object.Instantiate(saved, live.transform, false);
            twin.name = "Mini";
            twin.GetComponent<PetCompanion>().walk = Array.Empty<AnimationClip>();
            AvatarProcessor.ProcessAvatar(live.gameObject);
            var driven = live.transform.Find("Mini/" + hipPath).GetComponent<VRCRotationConstraint>();
            Check(driven && driven.Sources[0].SourceTransform == live.GetComponent<Animator>().GetBoneTransform(Bone.LeftUpperLeg),
                "merged joint source");
            var liveFx = live.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            var active = liveFx.animatorController.animationClips.Distinct()
                .Where(c => c.name.Contains("Wearer motion")).SelectMany(c => AnimationUtility.GetCurveBindings(c)).ToArray();
            Check(active.Length >= 30 && active.All(b => b.type == typeof(VRCRotationConstraint) &&
                b.path.StartsWith("Mini/" + Body + "/") && live.transform.Find(b.path)), "merged live paths");
            Object.DestroyImmediate(live.gameObject);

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
            Check(!petBone.GetComponent<VRCRotationConstraint>(), "live motion overrode the assigned walk");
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
        Debug.Log("PETKIT Imported Humanoid, live motion, assigned clip and isolated merged paths passed");
    }

    public static void Verify()
    {
        Check(Application.isBatchMode, "run only in the integration lab");
        Generic();
        Human();
    }
}
