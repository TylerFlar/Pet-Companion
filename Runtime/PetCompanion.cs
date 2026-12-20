using System;
using System.Text.RegularExpressions;
using UnityEngine;
using nadena.dev.ndmf;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Lycanworks.Pets
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Lycanworks/Pet Companion")]
    public sealed class PetCompanion : MonoBehaviour, INDMFEditorOnly
    {
        [Serializable] public struct Gait
        {
            [Min(.05f)] public float speed;
            public AnimationClip clip;
        }
        [Tooltip("Stable, unique identifier for the prefab, contact tag and avatar parameters.")]
        public string id;
        public string displayName;
        [Tooltip("Use matching clips from the pet for any unassigned roles. Turn off to use only manual slots and the built-in fallbacks.")]
        public bool detectClips=true;
        [Tooltip("When this Humanoid has no walk, copy the wearer's steps. Clear this to glide. Assign a full walk clip for independent steps.")]
        public bool copyWearerMotion=true;
        [Tooltip("Clip source only. Leave empty to read the model's Animator and embedded clips.")]
        public RuntimeAnimatorController controller;
        [Tooltip("Optional imported model to look in for embedded clips. The model itself stays on this GameObject.")]
        public GameObject clipLibrary;
        [Tooltip("Remove horizontal travel on the animation root of a Generic clip. Humanoid travel is always removed.")]
        public bool inPlace=true;
        [Tooltip("Optional Generic motion bone. Leave empty to detect the shared root of the animated skeleton.")]
        public Transform motionRoot;
        [Tooltip("Height of the model's origin above the ground, in metres.")]
        public float height;
        [Tooltip("Additional editor features applied to the pet during the avatar build.")]
        public PetFeature[] features=Array.Empty<PetFeature>();
        [Tooltip("Optional replacement for a single material on the model.")]
        public Material material;
        public bool visibleByDefault=true;
        [Tooltip("Optional submenu. Installs under Options.")]
        public VRCExpressionsMenu extras;
        [Tooltip("Initial position relative to the wearer's feet. X is right, Y is forward.")]
        public Vector2 spawn=new Vector2(.69f,-.48f);
        [Min(.2f)] public float stopDistance=.89f;
        [Min(.25f)] public float followDistance=1.65f;
        [Min(1)] public float teleportDistance=6.35f;
        [Min(.05f)] public float bodyRadius=.26f;
        [Min(.05f),Tooltip("Height of the wall probes during a detour or recall. Forward sweeps also check lower risers.")]
        public float obstacleHeight=.20f;
        [Min(.2f)] public float probeLength=.84f;
        [Min(.05f),Tooltip("Maximum rise of a single step in metres at normal avatar scale.")]
        public float stepUp=.30f;
        [Min(.1f),Tooltip("Maximum drop between consecutive ground samples in metres at normal avatar scale.")]
        public float stepDown=.32f;
        [Range(0,.65f),Tooltip("Seconds to wait just outside the follow distance. A clear departure can shorten the wait. Zero starts immediately.")]
        public float startDelay=.20f;
        [Min(.05f),Tooltip("Approach pace when the wearer has slowed down or stopped.")] public float walkingSpeed=.72f;
        [Min(.05f),Tooltip("Metres travelled per second of the walk clip at speed 1.")]
        public float authoredSpeed=.72f;
        [Min(0),Tooltip("Additional rise, in metres, halfway through blends between planted and travelling poses. Leave at zero for short legs or a shallow stance.")]
        public float liftOnBlend;
        [Tooltip("Optional faster gaits, blended according to VRChat's VelocityMagnitude.")]
        public AnimationClip trot,run;
        [Min(.1f)] public float trotSpeed=2f,runSpeed=4f;
        [Tooltip("Optional in-between strides with their own planted feet. Give each a distinct reference speed above the walk.")]
        public Gait[] intermediate=Array.Empty<Gait>();
        [Tooltip("Clips on the pet. Empty sets use automatic selection. Variants cycle in this order.")]
        public AnimationClip[] idle=Array.Empty<AnimationClip>();
        public AnimationClip[] walk=Array.Empty<AnimationClip>();
        public AnimationClip[] stay=Array.Empty<AnimationClip>();
        public AnimationClip turnLeft,turnRight,settle,rise;
        public PetActivities activities = new PetActivities();
        public PetSounds sounds = new PetSounds();
        public string Prefix => "LWP_"+id+"_";
        public float Ratio => .81f/teleportDistance;
        public const float SenderSize=.008f;
        public float At(float distance) => Mathf.Clamp01(1f+SenderSize-distance*Ratio);

        public static string IdFor(string label)
        {
            var key=Regex.Replace(label??"", @"[^A-Za-z0-9_]", "");
            if(key.Length==0)key="Companion";
            if(!char.IsLetter(key[0]))key="Pet_"+key;
            return key.Substring(0,Math.Min(28,key.Length));
        }

        void Reset()
        {
            displayName=gameObject.name;
            id=IdFor(displayName);
#if UNITY_EDITOR
            var source=UnityEditor.PrefabUtility.GetCorrespondingObjectFromOriginalSource(gameObject);
            if(source && UnityEditor.AssetImporter.GetAtPath(UnityEditor.AssetDatabase.GetAssetPath(source)) is UnityEditor.ModelImporter)
                clipLibrary=source;
#endif
        }
    }
}
