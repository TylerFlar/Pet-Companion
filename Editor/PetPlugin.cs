using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(Lycanworks.Pets.PetPlugin))]

namespace Lycanworks.Pets
{
    internal sealed class PetPlugin : Plugin<PetPlugin>
    {
        public override string QualifiedName => "dev.lycanworks.pet-companion";
        public override string DisplayName => "Pet Companion";

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("Assemble companions", context =>
                {
                    var target = EditorUserBuildSettings.activeBuildTarget;
                    Process(context.AvatarRootObject, target == BuildTarget.Android || target == BuildTarget.iOS);
                });
        }

        internal static void Process(GameObject root, bool mobile)
        {
            var all = root.GetComponentsInChildren<PetCompanion>(true);
            if (all.Length == 0) return;
            PetChecks.Installation(root, all);
            var menu = PetBuilder.NewMenu("Pets");
            foreach (var pet in all)
            {
                if (!pet.enabled || !pet.gameObject.activeSelf || pet.CompareTag("EditorOnly"))
                {
                    Object.DestroyImmediate(pet.gameObject);
                    continue;
                }
                string label = pet.displayName;
                try
                {
                    PetBuilder.Assemble(pet, mobile, menu);
                }
                catch (Exception error)
                {
                    throw new InvalidOperationException("Pet Companion — " + label + ". " + error.Message, error);
                }
            }
        }
    }

    internal static class PetChecks
    {
        internal static void Installation(GameObject root, PetCompanion[] all)
        {
            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            var host = root.GetComponent<Animator>();
            if (!descriptor || !host || !host.isHuman)
                throw new ArgumentException("Put the pet directly under a Humanoid avatar with a VRChat Avatar Descriptor.");
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hips = host.GetBoneTransform(HumanBodyBones.Hips);
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var existing = root.GetComponentsInChildren<ModularAvatarParameters>(true)
                .SelectMany(group => group.parameters).Select(p => p.nameOrPrefix)
                .Concat(descriptor.expressionParameters
                    ? descriptor.expressionParameters.parameters.Select(p => p.name)
                    : Array.Empty<string>()).Where(s => !string.IsNullOrEmpty(s)).ToArray();
            foreach (var pet in all)
            {
                if (pet.transform.parent != root.transform || (hips && hips.IsChildOf(pet.transform)))
                    throw new ArgumentException("Put Pet Companion on the pet model directly under the avatar root. Keep it off the wearer and their armature.");
                if (!pet.enabled || !pet.gameObject.activeSelf || pet.CompareTag("EditorOnly")) continue;
                Settings(pet);
                if (!reserved.Add(pet.id) || existing.Any(p => p.StartsWith(pet.Prefix, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Choose another pet ID. " + pet.id + " already owns parameters on this avatar.");
                if (!labels.Add(pet.displayName.Trim()))
                    throw new ArgumentException("Use distinct menu names for the companions on this avatar.");
                if (root.transform.Cast<Transform>().Count(t => t.name == pet.name) > 1)
                    throw new ArgumentException("Rename the duplicate object “" + pet.name + "” under the avatar. Animation paths must be unique.");
            }
        }

        internal static void Settings(PetCompanion p)
        {
            if (!p || p.GetComponentInChildren<VRCAvatarDescriptor>(true))
                throw new ArgumentException("Choose a pet model without an Avatar Descriptor. Never attach this component to the wearer.");
            if (string.IsNullOrWhiteSpace(p.displayName) || !Regex.IsMatch(p.id ?? "", @"\A[A-Za-z][A-Za-z0-9_]{0,27}\z"))
                throw new ArgumentException("Set a menu name and an ID of 1 to 28 letters, numbers or underscores starting with a letter.");
            if (string.IsNullOrWhiteSpace(p.name) || p.name.Contains("/"))
                throw new ArgumentException("Give the pet object a name without a slash.");
            var scale = p.transform.localScale;
            if (!(scale.x > 0 && scale.y > 0 && scale.z > 0) || !Finite(scale.sqrMagnitude))
                throw new ArgumentException("Give the model a positive local scale.");
            if (!(p.spawn.magnitude >= p.bodyRadius + .05f && p.spawn.magnitude < p.followDistance))
                throw new ArgumentException("Place the spawn beyond the body radius plus 5 cm and inside the follow distance.");
            if (!(p.stopDistance > p.bodyRadius + .1f && p.followDistance > p.stopDistance + .1f &&
                  p.teleportDistance > p.followDistance + .55f && p.teleportDistance < 40))
                throw new ArgumentException("Leave 10 cm between radius, stop and follow. Put recall at least 55 cm past follow and below 40 m.");
            if (!(p.bodyRadius > 0 && p.obstacleHeight > 0 && p.probeLength > p.bodyRadius + .1f &&
                  p.probeLength <= p.stopDistance + .01f && p.stepDown > .04f))
                throw new ArgumentException("Keep probe length above the radius plus 10 cm and within stopping distance. Check obstacle and step heights.");
            if (!(p.startDelay >= 0 && p.startDelay <= .65f && p.walkingSpeed > 0 && p.authoredSpeed > 0 &&
                  p.liftOnBlend >= 0 && p.liftOnBlend <= p.bodyRadius * .25f) ||
                !new[] { p.height, p.obstacleHeight, p.stepDown, p.authoredSpeed, p.walkingSpeed, p.trotSpeed, p.runSpeed }.All(Finite))
                throw new ArgumentException("Check height, speeds and start delay. Limit blend lift to a quarter of the body radius.");
            if (p.idle == null || p.walk == null || p.stay == null || p.intermediate == null)
                throw new ArgumentException("Initialize the clip lists. Use empty lists for automatic selection.");
            if (p.features == null || p.features.Any(f => !f) || p.features.Distinct().Count() != p.features.Length)
                throw new ArgumentException("Assign each feature once. Remove any empty feature slots.");
            if (p.material && (p.GetComponentsInChildren<Renderer>(true).Length != 1 ||
                p.GetComponentInChildren<Renderer>(true).sharedMaterials.Length != 1))
                throw new ArgumentException("A material override requires exactly one renderer with one material slot.");
            foreach (var skin in p.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if ((skin.rootBone && !skin.rootBone.IsChildOf(p.transform)) ||
                    skin.bones.Any(t => t && !t.IsChildOf(p.transform)))
                    throw new ArgumentException("The skin on " + skin.name + " must use the pet's own bones.");
            if (p.GetComponentsInChildren<PetCompanion>(true).Length != 1)
                throw new ArgumentException("Keep companions beside each other under the avatar. Remove the nested Pet Companion.");
        }

        internal static void Gaits(PetCompanion p)
        {
            var speeds = new HashSet<float> { p.authoredSpeed };
            if ((p.trot && (!(p.trotSpeed > p.authoredSpeed) || !speeds.Add(p.trotSpeed))) ||
                (p.run && (!(p.runSpeed > (p.trot ? p.trotSpeed : p.authoredSpeed)) || !speeds.Add(p.runSpeed))))
                throw new ArgumentException("Increase the gait speeds from Walk to Trot to Run.");
            if (p.intermediate == null || p.intermediate.Any(g => !g.clip || !Finite(g.speed) ||
                !(g.speed > p.authoredSpeed) || !speeds.Add(g.speed)))
                throw new ArgumentException("Set a clip and a distinct speed above Walk for every intermediate gait.");
        }

        static bool Finite(float n) => !float.IsInfinity(n) && !float.IsNaN(n);
    }
}
