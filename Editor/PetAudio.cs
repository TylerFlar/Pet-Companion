using System.Linq;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using static Lycanworks.Pets.PetBuilder;

namespace Lycanworks.Pets
{
    public static partial class PetBuilder
    {
        internal const string VoicePath = FeetPath + "/Voice";

        internal static bool HasSounds(PetCompanion pet)
        {
            bool active = pet.activities?.enabled == true;
            return pet.sounds != null && (pet.sounds.events.Any(e => active || e.when == PetSoundEvent.Idle)
                || (active && pet.activities.gestures.Any(g => g.sounds?.Length > 0)));
        }

        static void Speaker(PetCompanion pet, Transform root)
        {
            var settings = pet.sounds;
            var at = Child(root.Find(FeetPath), "Voice", settings.position).gameObject;
            var source = at.AddComponent<AudioSource>();
            source.playOnAwake = source.loop = false;
            source.spatialBlend = 1;
            source.spatialize = true;
            source.dopplerLevel = 0;
            source.volume = settings.volume;
            source.minDistance = settings.near;
            source.maxDistance = settings.far;
            source.rolloffMode = AudioRolloffMode.Custom;
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                new Keyframe(0, 1), new Keyframe(settings.near / settings.far, 1), new Keyframe(1, 0)));
            var space = at.AddComponent<VRCSpatialAudioSource>();
            space.Gain = 0;
            space.Near = settings.near;
            space.Far = settings.far;
            space.VolumetricRadius = 0;
            space.EnableSpatialization = true;
            space.UseAudioSourceVolumeCurve = true;
        }
    }

    sealed partial class PetAnimator
    {
        internal void AudioGate()
        {
            var sm = Layer("Audio");
            AnimatorState Volume(bool mute)
            {
                var c = Clip(mute ? "Mute" : "Audible");
                Constant<AudioSource>(c, VoicePath, "Mute", mute ? 1 : 0);
                return Node(sm, c.name, c, mute ? 2 : 1, 1);
            }
            var on = Volume(false);
            var off = Volume(true);
            sm.defaultState = on;
            var blocked = new System.Collections.Generic.List<AnimatorCondition> { Is(show, false), Is(stay) };
            if (def.sounds.muteToggle)
            {
                Input(P("Mute"), AnimatorControllerParameterType.Bool);
                blocked.Add(Is(P("Mute")));
            }
            foreach (var condition in blocked) To(on, off, condition);
            To(off, on, blocked.Select(Inverse).ToArray());
        }

        internal void IdleSounds()
        {
            var states = ac.layers[0].stateMachine.states;
            foreach (var entry in def.sounds.events.Where(e => e.when == PetSoundEvent.Idle))
            {
                string name = entry.idleIndex == 0 ? "Idle" : "Idle " + (entry.idleIndex + 1);
                var state = states.Single(s => s.state.name == name).state;
                Play(state, entry.clips, entry.stopOnExit);
            }
        }

        void Sound(AnimatorState state, PetSoundEvent key)
        {
            var entries = def.sounds.events;
            var entry = entries.FirstOrDefault(e => e.when == key);
            // A single Answer can cover every rhythm. More specific sounds win.
            if (entry == null && key >= PetSoundEvent.LoudAnswer && key <= PetSoundEvent.ThreeSpaced)
                entry = entries.FirstOrDefault(e => e.when == PetSoundEvent.Answer);
            if (entry != null) Play(state, entry.clips, entry.stopOnExit);
            hooks.cue?.Invoke(state, key);
        }

        // One source per pet. Stopping on exit is opt-in because the previous
        // state's exit can occur after the next state's sound has started.
        static void Play(AnimatorState state, AudioClip[] clips, bool stopOnExit)
        {
            var audio = state.AddStateMachineBehaviour<VRCAnimatorPlayAudio>();
            audio.SourcePath = VoicePath;
            audio.Clips = clips;
            audio.ClipsApplySettings = VRCAnimatorPlayAudio.ApplySettings.AlwaysApply;
            audio.VolumeApplySettings = VRCAnimatorPlayAudio.ApplySettings.NeverApply;
            audio.PitchApplySettings = VRCAnimatorPlayAudio.ApplySettings.NeverApply;
            audio.LoopApplySettings = VRCAnimatorPlayAudio.ApplySettings.NeverApply;
            audio.PlaybackOrder = clips.Length == 1 ? VRCAnimatorPlayAudio.Order.Random : VRCAnimatorPlayAudio.Order.UniqueRandom;
            audio.StopOnEnter = audio.PlayOnEnter = true;
            audio.StopOnExit = stopOnExit;
            audio.PlayOnExit = false;
        }
    }
}
