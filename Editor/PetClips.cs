using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Lycanworks.Pets
{
    // Resolve animation assets on the pet or from an explicitly chosen library.
    internal sealed class PetClips
    {
        public readonly Animator animator;
        public readonly Transform origin;
        public readonly string prefix;
        public readonly bool humanoid;
        public readonly RuntimeAnimatorController controller;
        readonly HashSet<AnimationClip> skipped = new HashSet<AnimationClip>();
        public readonly Dictionary<string, AnimationClip> chosen = new Dictionary<string, AnimationClip>();
        readonly Dictionary<string, int> ranks = new Dictionary<string, int>();
        public readonly List<string> notes = new List<string>();

        public PetClips(PetCompanion p)
        {
            var animators = p.GetComponentsInChildren<Animator>(true);
            var legacy = p.GetComponentsInChildren<Animation>(true);
            if (animators.Length + legacy.Length > 1)
                throw new ArgumentException("Give this pet one animation root. Remove extra Animator or Animation components inside its model.");
            animator = animators.FirstOrDefault();
            origin = animator ? animator.transform : legacy.Length == 1 ? legacy[0].transform : p.transform;
            for (var joint = origin; joint != p.transform; joint = joint.parent)
                if (string.IsNullOrEmpty(joint.name) || joint.name.Contains("/") ||
                    joint.parent.Cast<Transform>().Count(t => t.name == joint.name) != 1)
                    throw new ArgumentException("Give the nested Animator a unique path under the pet.");
            prefix = AnimationUtility.CalculateTransformPath(origin, p.transform);
            if (p.motionRoot && !p.motionRoot.IsChildOf(origin))
                throw new ArgumentException("Choose a motion root on the pet's own Animator or one of its children.");
            humanoid = animator && animator.avatar && animator.avatar.isValid && animator.avatar.isHuman;
            if (animator && animator.avatar && !animator.avatar.isValid)
                throw new ArgumentException("The pet's Avatar is invalid. Check the Rig tab on its model.");
            if (animator && animator.avatar && !animator.hasTransformHierarchy)
                throw new ArgumentException("Disable Optimize Game Objects on the pet FBX and apply the Rig settings so its bones are available.");
            controller = p.controller ? p.controller : animator ? animator.runtimeAnimatorController : null;
            if (!p.detectClips) return;
            if (controller) ReadController(controller);
            if (legacy.Length == 1)
                foreach (AnimationState state in legacy[0]) Consider(state.clip, state.name, 70);

            var sources = new HashSet<string>();
            void Source(UnityEngine.Object asset)
            {
                if (!asset) return;
                string path = AssetDatabase.GetAssetPath(asset);
                if (string.IsNullOrEmpty(path) || !sources.Add(path) || !(AssetImporter.GetAtPath(path) is ModelImporter)) return;
                foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                    .OrderBy(c => c.name, StringComparer.Ordinal))
                    Consider(clip, "", 10);
            }
            Source(p.clipLibrary);
            if (animator) Source(animator.avatar);
            Source(PrefabUtility.GetCorrespondingObjectFromOriginalSource(origin.gameObject));
            foreach (var skin in origin.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Source(skin.sharedMesh);
            foreach (var filter in origin.GetComponentsInChildren<MeshFilter>(true)) Source(filter.sharedMesh);
        }

        void ReadController(RuntimeAnimatorController source)
        {
            var overrides = new Dictionary<AnimationClip, AnimationClip>();
            var visited = new HashSet<RuntimeAnimatorController>();
            while (source is AnimatorOverrideController over)
            {
                if (!visited.Add(source)) throw new ArgumentException("Check the override controller for a circular reference.");
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                over.GetOverrides(pairs);
                foreach (var pair in pairs)
                    if (pair.Value && !overrides.ContainsKey(pair.Key)) overrides.Add(pair.Key, pair.Value);
                source = over.runtimeAnimatorController;
            }
            if (!source) throw new ArgumentException("Assign a base controller for the pet's override controller.");
            void Record(AnimationClip original, string state)
            {
                if (!original) return;
                var resolved = overrides.TryGetValue(original, out var replacement) ? replacement : original;
                Consider(resolved, state, 80);
                if (resolved != original) Consider(resolved, original.name, 65);
            }

            var seen = new HashSet<AnimatorStateMachine>();
            void Scan(AnimatorStateMachine machine)
            {
                if (!machine || !seen.Add(machine)) return;
                foreach (var entry in machine.states)
                    if (entry.state.motion is AnimationClip clip) Record(clip, entry.state.name);
                foreach (var entry in machine.stateMachines) Scan(entry.stateMachine);
            }
            if (source is AnimatorController regular)
                foreach (var layer in regular.layers) Scan(layer.stateMachine);
            // Includes clips in nested blend trees.
            foreach (var clip in source.animationClips.Distinct()) Record(clip, "");
        }

        // Auto-detection must never select a similarly named motion for another
        // skeleton. Manual assignments report the same issue in the Inspector.
        internal string Problem(AnimationClip clip)
        {
            if (!clip) return "Assign a clip or remove the empty slot.";
            if (!(clip.length > 0))
                return clip.name.StartsWith("proxy_", StringComparison.OrdinalIgnoreCase)
                    ? clip.name + " is a VRChat placeholder. Clear the slot or assign a complete animation."
                    : clip.name + " has no duration. Clear the slot or assign a complete animation.";
            if (clip.isHumanMotion)
                return humanoid ? null : clip.name + " needs a Humanoid Avatar on the pet.";
            var paths = AnimationUtility.GetCurveBindings(clip).Where(b => b.type == typeof(Transform))
                .Select(b => b.path).Distinct().ToArray();
            if (paths.Length == 0) return clip.name + " has no skeletal or transform motion.";
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path)) continue;
                var root = origin;
                foreach (string part in path.Split('/'))
                {
                    var matches = root.Cast<Transform>().Where(t => t.name == part).Take(2).ToArray();
                    if (part.Length == 0 || matches.Length != 1)
                        return clip.name + " needs one unambiguous bone at “" + path + "” below the pet's animation root.";
                    root = matches[0];
                }
            }
            return null;
        }

        internal void Validate(AnimationClip clip)
        {
            string problem = Problem(clip);
            if (problem != null) throw new ArgumentException(problem);
        }

        internal bool CopiesWearer(PetCompanion pet) =>
            humanoid && pet.copyWearerMotion && pet.walk.Length == 0 && !Find("walk");

        void Consider(AnimationClip clip, string state, int rank)
        {
            if (!clip || clip.name.StartsWith("__preview__", StringComparison.Ordinal) || !(clip.length > 0)) return;
            var key = Classify(state);
            if (key != null) rank += 10;
            else key = Classify(clip.name);
            if (key == null) return;
            if (ranks.TryGetValue(key, out int old) && old >= rank) return;
            string problem = Problem(clip);
            if (problem != null)
            {
                if (notes.Count < 3 && skipped.Add(clip)) notes.Add("Skipped clip. " + problem);
                return;
            }
            chosen[key] = clip;
            ranks[key] = rank;
        }

        internal static string Classify(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string name = Regex.Replace(raw.Split('|', '/').Last(), "([a-z])([A-Z])", "$1 $2").ToLowerInvariant();
            var words = new HashSet<string>(Regex.Split(name, "[^a-z]+").Where(t => t.Length > 0));
            bool Any(params string[] values) => values.Any(words.Contains);
            if (Any("back", "backward", "backwards", "reverse", "strafe", "jump", "fall", "attack",
                    "swim", "crawl", "crouch", "sneak", "gesture", "hands", "face", "proxy", "afk")) return null;
            if (Any("turn", "pivot"))
                return Any("left", "l") ? "turnLeft" : Any("right", "r") ? "turnRight" : null;
            if (Any("left", "right")) return null;
            if (Any("rise", "getup", "standup") || Any("up") && Any("get", "stand")) return "rise";
            if (Any("settle", "sitdown") || Any("down", "enter") && Any("sit", "lie")) return "settle";
            if (Any("start", "stop", "end", "enter", "exit", "to")) return null;
            if (Any("stay", "sit", "sitting", "seated", "rest", "sleep", "lie")) return "stay";
            if (Any("run", "running", "sprint", "gallop")) return "run";
            if (Any("trot", "jog", "jogging")) return "trot";
            if (Any("walk", "walking", "stroll", "move", "waddle")) return "walk";
            if (Any("idle", "idling", "stand", "standing", "breathe", "breathing")) return "idle";
            return null;
        }

        public AnimationClip Find(string role) => chosen.TryGetValue(role, out var clip) ? clip : null;

        internal string PathOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return prefix;
            return string.IsNullOrEmpty(prefix) ? path : prefix + "/" + path;
        }
    }
}
