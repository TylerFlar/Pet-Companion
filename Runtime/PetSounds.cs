using System;
using UnityEngine;

namespace Lycanworks.Pets
{
    public enum PetSoundEvent
    {
        Idle, Greet, WelcomeBack, Stroke, Touch, Lift, Stumble, Investigate, InspectWall,
        Answer, LoudAnswer, TwoQuick, TwoSpaced, ThreeQuick, ShortThenLong, LongThenShort, ThreeSpaced,
        GlassTap, GlassDoubleTap, Shaken
    }

    [Serializable]
    public sealed class PetSound
    {
        public PetSoundEvent when;
        [Tooltip("Only used for Idle. Zero is the first slot in the Idle list, including automatic idle.")]
        [Min(0)] public int idleIndex;
        [Tooltip("One clip plays on entry. Assign several for variety.")]
        public AudioClip[] clips = Array.Empty<AudioClip>();
        [Tooltip("Cut the sound short if this pose ends. Useful for contact sounds tied to a moving part.")]
        public bool stopOnExit;
    }

    [Serializable]
    public sealed class PetSounds
    {
        [Tooltip("Leave empty for a silent pet. A gesture can also have sounds of its own.")]
        public PetSound[] events = Array.Empty<PetSound>();
        [Tooltip("Offer a saved Mute switch when the pet has sounds. Costs one synced boolean.")]
        public bool muteToggle = true;
        [Range(0, 1)] public float volume = .5f;
        [Tooltip("Speaker position from the pet's feet, in metres.")]
        public Vector3 position = new Vector3(0, .5f, 0);
        [Min(.01f)] public float near = 1.35f;
        [Min(.02f)] public float far = 4.25f;
    }
}
