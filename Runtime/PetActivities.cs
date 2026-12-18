using System;
using UnityEngine;

namespace Lycanworks.Pets
{
    // These labels describe when a clip plays. Its rig can be anything the
    // usual importer supports. A missing response falls back to a regular pose.
    public enum PetResponse
    {
        Listen, Answer, Greet, Celebrate, KeepWatch, LeanIn, ReachLow, ReachHigh,
        InspectHand, LiftOff, Held, Shoulder, Stumble, Investigate, InspectWall
    }

    // These values match GestureLeft and GestureRight in the avatar SDK.
    public enum PetHandSign { Neutral, Fist, Open, Point, Victory, RockAndRoll, FingerGun, ThumbsUp }
    public enum PetVisitorHands { None, Together, Apart }

    [Serializable]
    public sealed class PetGesture
    {
        public PetHandSign left = PetHandSign.Fist;
        public PetHandSign right = PetHandSign.Fist;
        [Tooltip("Optional second trigger. Visitors can bring both hands together or spread them in front of the pet. Each choice adds two receivers.")]
        public PetVisitorHands visitors;
        public AnimationClip clip;
        [Tooltip("Optional. The pet plays one of these sounds when it starts this gesture.")]
        public AudioClip[] sounds = Array.Empty<AudioClip>();
    }

    [Serializable]
    public sealed class PetActivities
    {
        [Serializable] public struct Reply
        {
            public PetResponse action;
            public AnimationClip clip;
        }

        [Tooltip("Install optional PC reactions. Uses avatar signals instead of adding synced menu parameters.")]
        public bool enabled;
        [Tooltip("Add a saved Reactions switch to this pet's menu. Costs one synced boolean.")]
        public bool reactionsToggle;
        [Header("Hand gestures")]
        [Tooltip("Match the wearer's left and right gestures. Each pair triggers once until released.")]
        public PetGesture[] gestures = Array.Empty<PetGesture>();
        [Range(.12f, 2)] public float gestureHold = .315f;
        [Range(.25f, 30)] public float gestureCooldown = 4.25f;
        [Tooltip("Scale both visitor hand zones about the pet's feet.")]
        [Range(.12f, 3)] public float visitorScale = 1;
        [Tooltip("Move both visitor hand zones in the pet's local axes, in metres.")]
        public Vector3 visitorOffset;
        [Header("Visitors")]
        public bool acceptTouch = true;
        public bool allowGrabbing = true;
        public bool rideOnShoulder = true;
        [Tooltip("Centre of the pet's upper body above the floor, in avatar metres.")]
        [Min(.08f)] public float touchHeight = .52f;
        [Tooltip("Vertical distance from the pet origin to the resting place on a palm.")]
        [Min(0)] public float palmHeight = .35f;
        [Tooltip("Centre the riding pose between both shoulders for a companion that clings to the back.")]
        public bool betweenShoulders;
        [Tooltip("Offset from the left shoulder or the centre of both shoulders, in avatar axes.")]
        public Vector3 shoulderOffset = new Vector3(-.16f, -.13f, -.19f);
        [Tooltip("Pitch, yaw and roll in degrees. For a back ride the offset also turns with the chest.")]
        public Vector3 shoulderRotation;
        [Tooltip("Approach the seat from this direction in avatar space. Use a negative Z distance for a back ride.")]
        public Vector3 boardingOffset;
        [Tooltip("Pets with the same greeting tag acknowledge one another on different avatars. Leave empty to disable.")]
        public string greetingTag = "Companion";
        [Header("Attention")]
        public bool answerVoice = true;
        [Range(.01f,.7f),Tooltip("Minimum microphone level to start listening. No recording or speech recognition.")]
        public float voiceThreshold = .095f;
        [Range(5,90),Tooltip("Minimum quiet interval between replies, in seconds.")]
        public float replyCooldown = 18;
        public bool watchWhenAway = true;
        public bool celebrateReturn = true;
        [Header("Exploration")]
        public bool investigatePoint = true;
        public bool wander = true;
        [Range(15,180),Tooltip("Seconds at rest before exploring. The pet needs its own gait or glide.")]
        public float idleSeconds = 36;
        [Tooltip("Assign only the responses your pet has. Keep ordinary Walk and Stay in the animation slots.")]
        public Reply[] replies = Array.Empty<Reply>();
    }
}
