using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using Bone = UnityEngine.HumanBodyBones;

namespace Lycanworks.Pets
{
    // The SDK walk and run proxies each hold a single pose on a secondary
    // Animator. Read the wearer's evaluated rotations during travel instead.
    // Never share the wearer's root, movement, eye tracking or hand gestures.
    internal static class HumanStride
    {
        static readonly Bone[] Joints =
        {
            Bone.Hips, Bone.Spine, Bone.Chest, Bone.UpperChest, Bone.Neck, Bone.Head,
            Bone.LeftShoulder, Bone.LeftUpperArm, Bone.LeftLowerArm, Bone.LeftHand,
            Bone.RightShoulder, Bone.RightUpperArm, Bone.RightLowerArm, Bone.RightHand,
            Bone.LeftUpperLeg, Bone.LeftLowerLeg, Bone.LeftFoot, Bone.LeftToes,
            Bone.RightUpperLeg, Bone.RightLowerLeg, Bone.RightFoot, Bone.RightToes
        };

        internal static AnimationClip StandingPose(HumanSampler sampler)
        {
            const string path = "Packages/com.vrchat.avatars/Samples/AV3 Demo Assets/Animation/ProxyAnim/proxy_stand_still2.anim";
            var pose = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!pose || !pose.isHumanMotion)
                throw new ArgumentException("The VRChat SDK idle pose is missing. Restore the Avatars package or assign idle and walk clips.");
            return sampler.Bake(pose, true);
        }

        static VRCRotationConstraint CopyRotation(Transform target, Transform from, bool local, Quaternion offset)
        {
            var copy = target.gameObject.AddComponent<VRCRotationConstraint>();
            copy.IsActive = false;
            copy.Locked = true;
            copy.SolveInLocalSpace = local;
            copy.RebakeOffsetsWhenUnfrozen = false;
            var source = VRCConstraintSource.CreateDefault();
            source.SourceTransform = from;
            source.Weight = 1;
            copy.AddSource(source);
            copy.RotationAtRest = target.localEulerAngles;
            copy.RotationOffset = offset.eulerAngles;
            copy.GlobalWeight = 1;
            copy.IsActive = true;
            return copy;
        }

        internal static List<string> Connect(Transform root, Animator model)
        {
            var bindings = new List<string>();
            // An isolated preview has no live source. Leave the SDK pose visible.
            var owner = root.parent ? root.parent.GetComponent<Animator>() : null;
            if (!owner || !owner.isHuman || !model || !model.isHuman) return bindings;
            foreach (var bone in Joints)
            {
                var from = owner.GetBoneTransform(bone);
                var to = model.GetBoneTransform(bone);
                if (!from || !to) continue;
                if (from.IsChildOf(root) || !to.IsChildOf(root) || to == model.transform)
                    throw new ArgumentException("The wearer and pet must have separate Humanoid skeletons.");
                if (to.GetComponent<VRCRotationConstraint>())
                    throw new ArgumentException("Remove the extra rotation constraint on " + to.name + " or supply a walk.");
                var rel = Quaternion.Inverse(model.transform.rotation) * to.rotation;
                var src = Quaternion.Inverse(owner.transform.rotation) * from.rotation;
                var left = to.localRotation * Quaternion.Inverse(rel) * src * Quaternion.Inverse(from.localRotation);
                var right = Quaternion.Inverse(src) * rel;
                // Convert the local joint axes of two different FBXs. A sibling
                // carries the pre-rotation so the original hierarchy stays intact.
                bool direct = Quaternion.Angle(Quaternion.identity, left) < .05f;
                if (!direct)
                {
                    var basis = new GameObject("Axes " + bone).transform;
                    basis.SetParent(to.parent, false);
                    basis.localRotation = left;
                    var proxy = new GameObject("Rotation").transform;
                    proxy.SetParent(basis, false);
                    CopyRotation(proxy, from, true, Quaternion.identity);
                    from = proxy;
                }
                var copy = CopyRotation(to, from, direct, right);
                copy.IsActive = false;
                copy.GlobalWeight = 0;
                bindings.Add(AnimationUtility.CalculateTransformPath(to, root));
            }
            return bindings;
        }
    }
}
