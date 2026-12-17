using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEditor;
using Object = UnityEngine.Object;
using Bone = UnityEngine.HumanBodyBones;

namespace Lycanworks.Pets
{
    // Sample against a private copy of the *pet* skeleton. No renderer, behaviour,
    // controller, event or root-motion delta from this rig is merged onto the wearer.
    internal sealed class HumanSampler : IDisposable
    {
        readonly GameObject rig;
        readonly Animator driver;
        readonly PetClips inputs;
        readonly Transform[] bones;
        readonly Vector3[] positions;
        readonly Quaternion[] rotations;
        readonly Vector3[] scales;
        readonly List<Transform> mapped = new List<Transform>();

        static Transform Copy(Transform source, Transform parent)
        {
            var copy = new GameObject(source.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
            if (parent)
            {
                copy.SetParent(parent, false);
                copy.localPosition = source.localPosition;
                copy.localRotation = source.localRotation;
                copy.localScale = source.localScale;
            }
            foreach (Transform child in source) Copy(child, copy);
            return copy;
        }

        internal HumanSampler(PetClips inputs)
        {
            this.inputs = inputs;
            rig = Copy(inputs.origin, null).gameObject;
            try
            {
                driver = rig.AddComponent<Animator>();
                driver.avatar = inputs.animator.avatar;
                driver.applyRootMotion = false;
                driver.fireEvents = false;
                driver.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                driver.Rebind();
                if (!driver.isHuman || !driver.isInitialized)
                    throw new ArgumentException("Unity could not initialize the pet's Humanoid Avatar. Check the bone mapping.");
                bones = rig.GetComponentsInChildren<Transform>(true);
                positions = bones.Select(t => t.localPosition).ToArray();
                rotations = bones.Select(t => t.localRotation).ToArray();
                scales = bones.Select(t => t.localScale).ToArray();
                for (int i = 0; i < (int)Bone.LastBone; i++)
                {
                    var t = driver.GetBoneTransform((Bone)i);
                    while (t && t != rig.transform && !mapped.Contains(t))
                    {
                        mapped.Add(t);
                        t = t.parent;
                    }
                }
                if (mapped.Count == 0) throw new ArgumentException("No mapped humanoid bones in the pet.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void ResetPose()
        {
            for (int j = 0; j < bones.Length; ++j)
            {
                bones[j].SetLocalPositionAndRotation(positions[j], rotations[j]);
                bones[j].localScale = scales[j];
            }
        }

        sealed class Track
        {
            public Transform bone;
            public string path;
            public Quaternion previous;
            public Keyframe[][] values;
        }

        AnimationClip Record(string name, float duration, IEnumerable<Transform> joints, Action<float> sample, float fps = 60f)
        {
            // Keep the source cadence for high-rate recordings. Round at frame boundaries
            // so a fractional float at the end doesn't shift every intermediate key.
            int count = Mathf.Max(2, Mathf.RoundToInt(fps * duration));
            var tracks = joints.Distinct().Select(t =>
            {
                string local = AnimationUtility.CalculateTransformPath(t, rig.transform);
                if (t == rig.transform || rig.transform.Find(local) != t ||
                    t.name.Contains("/") || !inputs.origin.Find(local))
                    throw new ArgumentException("Give every animated pet bone a unique path. Check “" + local + "”.");
                return new Track { bone=t, path=inputs.PathOf(local),
                    values = Enumerable.Range(0, 7).Select(_ => new Keyframe[count+1]).ToArray() };
            }).ToArray();

            for (int frame = 0; frame <= count; frame++)
            {
                float f = frame / (float)count;
                sample(f);
                foreach (var t in tracks)
                {
                    var p = t.bone.localPosition;
                    var q = t.bone.localRotation.normalized;
                    if (frame > 0 && Quaternion.Dot(q, t.previous) < 0)
                        q = new Quaternion(-q.x,-q.y,-q.z,-q.w);
                    t.previous = q;
                    for (int k=0; k<7; k++)
                    {
                        float value = k < 3 ? p[k] : q[k-3];
                        if (float.IsNaN(value) || float.IsInfinity(value))
                            throw new ArgumentException("Invalid pose in " + name + " on " + t.path);
                        t.values[k][frame] = new Keyframe(f * duration, value);
                    }
                }
            }

            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            foreach (var t in tracks)
            {
                for (int k=0; k<7; k++)
                {
                    string key = k<3 ? "m_LocalPosition." + "xyz"[k] : "m_LocalRotation." + "xyzw"[k-3];
                    bindings.Add(EditorCurveBinding.FloatCurve(t.path, typeof(Transform), key));
                    var frames = t.values[k];
                    curves.Add(frames.All(v => Mathf.Abs(v.value-frames[0].value) < .000001f)
                        ? AnimationCurve.Constant(0, duration, frames[0].value) : new AnimationCurve(frames));
                }
            }
            var clip = new AnimationClip { name = name, frameRate = fps };
            AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            return clip;
        }

        internal AnimationClip Bake(AnimationClip source)
        {
            var animated = new List<Transform>(mapped);
            foreach (var track in AnimationUtility.GetCurveBindings(source)
                .Where(b => b.type == typeof(Transform) && b.path != ""))
            {
                var bone = rig.transform.Find(track.path);
                if (bone) animated.Add(bone);
            }
            ResetPose();
            var graph = PlayableGraph.Create("Pet motion");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(graph, "Skeleton", driver);
                var input = AnimationClipPlayable.Create(graph, source);
                input.SetApplyFootIK(false);
                input.SetApplyPlayableIK(false);
                input.SetSpeed(0);
                output.SetSourcePlayable(input);
                graph.Play();
                return Record(source.name, source.length, animated, f =>
                {
                    input.SetTime(f * source.length);
                    graph.Evaluate(0);
                }, Mathf.Clamp(source.frameRate, 60f, 120f));
            }
            finally
            {
                graph.Destroy();
                ResetPose();
            }
        }

        internal AnimationClip Basic(string role, PetCompanion pet)
        {
            ResetPose();
            var pose = new HumanStride(driver, pet, role);
            return Record("Companion " + role, pose.duration, mapped, phase =>
            {
                ResetPose();
                pose.Pose(phase);
            });
        }

        public void Dispose()
        {
            if (rig) Object.DestroyImmediate(rig);
        }
    }
}
