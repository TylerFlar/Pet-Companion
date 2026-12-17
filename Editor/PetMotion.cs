using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Lycanworks.Pets
{
    // Temporary motion inputs live only until PetAnimator has copied their transform tracks.
    internal sealed class PetMotion : IDisposable
    {
        readonly PetCompanion pet;
        readonly Dictionary<AnimationClip, AnimationClip> resolved = new Dictionary<AnimationClip, AnimationClip>();
        readonly List<AnimationClip> owned = new List<AnimationClip>();
        PetClips clips;
        HumanSampler human;
        HumanSampler Human => human ?? (human = new HumanSampler(clips));

        internal PetMotion(PetCompanion pet) { this.pet = pet; }

        internal void Resolve()
        {
            clips = new PetClips(pet);
            var suppliedWalk = pet.walk.Length != 0 || clips.Find("walk");
            pet.idle = Set("idle", pet.idle);
            pet.walk = Set("walk", pet.walk);
            pet.stay = Set("stay", pet.stay);
            pet.turnLeft = Optional("turnLeft", pet.turnLeft);
            pet.turnRight = Optional("turnRight", pet.turnRight);
            pet.settle = Optional("settle", pet.settle);
            pet.rise = Optional("rise", pet.rise);
            pet.trot = Optional("trot", pet.trot);
            pet.run = Optional("run", pet.run);
            if (!suppliedWalk && clips.humanoid && !pet.run && !pet.trot && pet.intermediate.Length == 0)
                pet.run = Default("run");
            PetChecks.Gaits(pet);
            for (int i = 0; i < pet.intermediate.Length; ++i)
                pet.intermediate[i].clip = Prepare(pet.intermediate[i].clip);
        }

        AnimationClip Optional(string key, AnimationClip value)
        {
            if (!value) value = clips.Find(key);
            return value ? Prepare(value) : null;
        }

        AnimationClip[] Set(string role, AnimationClip[] selected)
        {
            if (selected.Any(c => !c)) throw new ArgumentException("Remove empty " + role + " slots or assign clips.");
            if (selected.Length != 0) return selected.Select(Prepare).ToArray();
            AnimationClip match = clips.Find(role);
            if (match) return new[] { Prepare(match) };
            if (role == "stay") return new[] { pet.idle[0] };
            return new[] { Default(role) };
        }

        AnimationClip Default(string role)
        {
            AnimationClip result;
            if (clips.humanoid)
            {
                result = Human.Basic(role, pet);
            }
            else
            {
                // A prop or an unanimated generic rig can follow without invented bone mappings.
                result = new AnimationClip { name = role == "walk" ? "Glide" : "Hover", frameRate = 60 };
                float travel = role == "walk" ? .56f : 3.3f;
                float lift = Mathf.Min(.032f, pet.bodyRadius * .10f) * (role == "walk" ? 1 : .25f);
                var rise = new AnimationCurve(new Keyframe(0, pet.height),
                    new Keyframe(.5f * travel, pet.height + lift), new Keyframe(travel, pet.height));
                AnimationUtility.SetEditorCurve(result,
                    EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalPosition.y"), rise);
            }
            owned.Add(result);
            return result;
        }

        static void RequirePath(Transform root, string path, string source)
        {
            if (string.IsNullOrEmpty(path)) return;
            foreach (string part in path.Split('/'))
            {
                var matches = root.Cast<Transform>().Where(t => t.name == part).ToArray();
                if (string.IsNullOrEmpty(part) || matches.Length != 1)
                    throw new ArgumentException(source + " needs one unambiguous bone at “" + path + "” below the pet Animator.");
                root = matches[0];
            }
        }

        // Imported Generic clips can carry travel on the hips, below an FBX axis
        // conversion. Remove the linear part in the ground plane, preserving sway,
        // vertical motion, original timing and the slopes of the authored curves.
        bool InPlace(AnimationClip clip, EditorCurveBinding[] tracks, AnimationCurve[] curves)
        {
            var paths = tracks.Select(b => b.path).Where(path => path.Length != 0).Distinct().ToArray();
            string bone = null;
            if (pet.motionRoot) bone = AnimationUtility.CalculateTransformPath(pet.motionRoot, clips.origin);
            else if (paths.Length > 1)
                bone = paths.FirstOrDefault(root => paths.All(path => root == path ||
                    path.StartsWith(root + "/", StringComparison.Ordinal)));
            bool changed = false;
            var groups = Enumerable.Range(0, tracks.Length)
                .Where(i => tracks[i].propertyName.StartsWith("m_LocalPosition.") &&
                    (tracks[i].path == "" || tracks[i].path == bone))
                .GroupBy(i => tracks[i].path);
            foreach (var group in groups)
            {
                var joint = group.Key == "" ? clips.origin : clips.origin.Find(group.Key);
                bool top = joint == pet.transform;
                var basis = top ? Matrix4x4.identity : joint.parent.localToWorldMatrix;
                if (!top && pet.transform.parent)
                    basis = pet.transform.parent.worldToLocalMatrix * basis;
                Vector3 Horizontal(Vector3 v)
                {
                    var inAvatar = basis.MultiplyVector(v);
                    inAvatar.y = 0;
                    return basis.inverse.MultiplyVector(inAvatar);
                }
                int Axis(int index) => "xyz".IndexOf(tracks[index].propertyName.Last());
                Vector3 rest = top ? Vector3.zero : joint.localPosition;
                Vector3 from = rest, to = rest;
                foreach (int i in group)
                {
                    from[Axis(i)] = curves[i].Evaluate(0);
                    to[Axis(i)] = curves[i].Evaluate(clip.length);
                }
                Vector3 bias = top ? Vector3.up * pet.height : Vector3.zero;
                Vector3 rate = Vector3.zero;
                var delta = Horizontal(to - from);
                // Don't centre small, deliberately offset motions on a guessed bone.
                if (pet.inPlace && (group.Key == "" || pet.motionRoot ||
                    basis.MultiplyVector(delta).magnitude > .035f))
                {
                    bias += Horizontal(rest - from);
                    rate = delta / clip.length;
                }
                foreach (int i in group)
                {
                    float offset = bias[Axis(i)], slope = rate[Axis(i)];
                    if (Mathf.Abs(offset) + Mathf.Abs(slope) < .0000001f) continue;
                    var keys = curves[i].keys.ToList();
                    if (keys[0].time > .000001f) keys.Insert(0, new Keyframe(0, keys[0].value));
                    if (keys.Last().time < clip.length - .000001f)
                        keys.Add(new Keyframe(clip.length, keys.Last().value));
                    curves[i].keys = keys.Select(k =>
                    {
                        k.value += offset - slope * k.time;
                        k.inTangent -= slope;
                        k.outTangent -= slope;
                        return k;
                    }).ToArray();
                    changed = true;
                }
            }
            return changed;
        }

        AnimationClip Prepare(AnimationClip source)
        {
            if (resolved.TryGetValue(source, out var cached)) return cached;
            if (!(source.length > 0)) throw new ArgumentException("The clip " + source.name + " has no duration.");
            AnimationClip result;
            if (source.isHumanMotion)
            {
                if (!clips.humanoid) throw new ArgumentException(source.name + " needs a Humanoid Avatar on the pet model.");
                result = Human.Bake(source);
                owned.Add(result);
            }
            else
            {
                var all = AnimationUtility.GetCurveBindings(source);
                var tracks = all.Where(b => b.type == typeof(Transform)).ToArray();
                if (tracks.Length == 0) throw new ArgumentException(source.name + " has no skeletal or transform motion.");
                foreach (string path in tracks.Select(b => b.path).Distinct()) RequirePath(clips.origin, path, source.name);
                var curves = tracks.Select(b => AnimationUtility.GetEditorCurve(source, b)).ToArray();
                bool adjusted = InPlace(source, tracks, curves);
                if (!adjusted && clips.prefix.Length == 0 && all.Length == tracks.Length &&
                    AnimationUtility.GetObjectReferenceCurveBindings(source).Length == 0 && source.events.Length == 0)
                {
                    result = source;
                }
                else
                {
                    result = new AnimationClip { name = source.name, frameRate = source.frameRate };
                    owned.Add(result);
                    for (int i = 0; i < tracks.Length; i++) tracks[i].path = clips.PathOf(tracks[i].path);
                    AnimationUtility.SetEditorCurves(result, tracks, curves);
                }
            }
            resolved.Add(source, result);
            return result;
        }

        public void Dispose()
        {
            human?.Dispose();
            foreach (var clip in owned) if (clip) Object.DestroyImmediate(clip);
        }
    }
}
