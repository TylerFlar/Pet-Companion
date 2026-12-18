using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;
using Cond = UnityEditor.Animations.AnimatorCondition;

namespace Lycanworks.Pets
{
    public static partial class PetBuilder
    {
        // A visitor supplies hand locations. Only the wearer supplies finger gestures.
        internal static string VisitorKey(PetVisitorHands kind) => kind == PetVisitorHands.Together ? "Together" : "Wide";

        internal static (Vector3 position, float radius) HandZone(PetActivities options, PetVisitorHands kind, int side)
        {
            bool centre = kind == PetVisitorHands.Together;
            var point = centre ? new Vector3(0, .69f, .555f) : new Vector3(side * .40f, .96f, .50f);
            return (point * options.visitorScale + options.visitorOffset, (centre ? .165f : .212f) * options.visitorScale);
        }

        static void VisitorHands(PetCompanion pet, Transform feet)
        {
            foreach (var entry in pet.activities.gestures)
            {
                if (entry.visitors == PetVisitorHands.None) continue;
                foreach (int side in new[] { -1, 1 })
                {
                    string suffix = side < 0 ? "L" : "R";
                    string label = VisitorKey(entry.visitors) + suffix;
                    var zone = HandZone(pet.activities, entry.visitors, side);
                    var receiver = Child(feet, label, zone.position).gameObject.AddComponent<VRCContactReceiver>();
                    receiver.parameter = pet.Prefix + label;
                    receiver.allowSelf = false;
                    receiver.allowOthers = true;
                    receiver.localOnly = false;
                    receiver.radius = zone.radius;
                    receiver.minVelocity = 0;
                    string tag = entry.visitors == PetVisitorHands.Together ? "Hand" + suffix : "Hand";
                    receiver.collisionTags = new List<string> { tag };
                    receiver.receiverType = ContactReceiver.ReceiverType.Constant;
                }
            }
        }
    }

    sealed partial class PetAnimator
    {
        string[] VisitorPair(PetVisitorHands kind)
        {
            var key = P(PetBuilder.VisitorKey(kind));
            return new[] { key + "L", key + "R" };
        }

        IEnumerable<Cond[]> Triggers(PetGesture entry)
        {
            yield return new[] { Sign(leftHand, (int)entry.left), Sign(rightHand, (int)entry.right) };
            if (entry.visitors != PetVisitorHands.None)
                yield return VisitorPair(entry.visitors).Select(name => Is(name)).ToArray();
        }

        void Gestures()
        {
            var sm = ac.layers[0].stateMachine;
            var observer = new Cue(this, "Hands", P("Reply"));
            var ready = Allowed().Concat(new[] { Is(away, false), Lt(speed, .37f) }).ToArray();
            // Copy movement exits before adding transitions to other reactions.
            var exits = Home().transitions.Where(t => !t.hasExitTime).ToArray();
            var idle = Resting(false).Where(s => hooks.allowGesture == null ||
                hooks.allowGesture((AnimationClip)s.motion)).ToArray();
            for (int i = 0; i < options.gestures.Length; ++i)
            {
                var entry = options.gestures[i];
                int code = i + 1;
                string label = entry.left + " + " + entry.right;
                foreach (var pair in Triggers(entry))
                {
                    string trigger = pair[0].parameter == leftHand ? label : entry.visitors.ToString();
                    observer.Hold(trigger, code, options.gestureHold, .21f, options.gestureCooldown - .21f, ready, pair);
                }
                string name = entry.clip.name;
                if (string.IsNullOrWhiteSpace(name) || sm.states.Any(n => n.state.name == name))
                    name = "Mirror " + label;
                var reply = Node(sm, name, Body(entry.clip), -2, i * 2);
                if (entry.sounds?.Length > 0) Play(reply, entry.sounds, true);
                foreach (var exit in exits) Link(reply, exit.destinationState, exit.duration, -1, exit.conditions);
                if (!string.IsNullOrEmpty(hooks.enabledParameter)) To(reply, Home(), Is(hooks.enabledParameter, false));
                Link(reply, Home(), .08f, 1);
                var gate = ready.Concat(observer.Value(code)).ToArray();
                foreach (var rest in idle) Link(rest, reply, .135f, -1, gate);
            }
        }
    }
}
