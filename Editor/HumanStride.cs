using System;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace Lycanworks.Pets
{
    // A neutral in-place stride for a mapped biped that arrived without locomotion.
    // The foot moves at -v for the planted portion. The knee solves for that ankle
    // position with the actual femur and shin lengths of this particular rig.
    internal sealed class HumanStride
    {
        readonly Transform hips, spine, head;
        readonly Side left, right;
        readonly bool moving, run;
        readonly float leg, span, contact;
        internal readonly float duration;

        sealed class Side
        {
            public readonly int sign;
            public readonly Transform thigh, knee, foot, upper, elbow, hand;
            public readonly Vector3 ankle;
            public readonly Quaternion level;
            public readonly float a, b;
            public Side(Animator rig, int sign)
            {
                this.sign = sign;
                Transform Joint(Bone l, Bone r) => rig.GetBoneTransform(sign < 0 ? l : r);
                thigh = Joint(Bone.LeftUpperLeg, Bone.RightUpperLeg);
                knee = Joint(Bone.LeftLowerLeg, Bone.RightLowerLeg);
                foot = Joint(Bone.LeftFoot, Bone.RightFoot);
                upper = Joint(Bone.LeftUpperArm, Bone.RightUpperArm);
                elbow = Joint(Bone.LeftLowerArm, Bone.RightLowerArm);
                hand = Joint(Bone.LeftHand, Bone.RightHand);
                if (!thigh || !knee || !foot || !upper || !elbow || !hand)
                    throw new ArgumentException("Check the humanoid limb mapping, or assign your own walk clip.");
                ankle = foot.position;
                level = foot.rotation;
                a = Vector3.Distance(thigh.position, knee.position);
                b = Vector3.Distance(knee.position, foot.position);
                if (a < .00001f || b < .00001f) throw new ArgumentException("Check the leg lengths in the humanoid rig.");
            }

            static void Aim(Transform from, Transform end, Vector3 direction)
            {
                from.rotation = Quaternion.FromToRotation(end.position - from.position, direction) * from.rotation;
            }

            public void Plant(Vector3 point, float toe)
            {
                var delta = point - thigh.position;
                float length = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + .000001f, (a + b) * .99998f);
                var axis = delta.normalized;
                var forward = Vector3.ProjectOnPlane(Vector3.forward, axis).normalized;
                float straight = (a*a - b*b + length*length) / (2 * length);
                float bend = Mathf.Sqrt(Mathf.Max(0, a*a - straight*straight));
                Aim(thigh, knee, axis*straight + forward*bend);
                Aim(knee, foot, axis*length + thigh.position - knee.position);
                foot.rotation = Quaternion.AngleAxis(toe, Vector3.right) * level;
            }

            public void Swing(float swing, float bend)
            {
                var away = Vector3.right * (sign * .122f);
                Aim(upper, elbow, Quaternion.AngleAxis(-swing, Vector3.right) * Vector3.down + away);
                Aim(elbow, hand, Quaternion.AngleAxis(-swing-bend, Vector3.right) * Vector3.down + away*.18f);
            }
        }

        public HumanStride(Animator driver, PetCompanion pet, string role)
        {
            hips = driver.GetBoneTransform(Bone.Hips);
            spine = driver.GetBoneTransform(Bone.Spine);
            head = driver.GetBoneTransform(Bone.Head);
            left = new Side(driver,-1);
            right = new Side(driver,1);
            moving = role != "idle";
            run = role == "run";
            leg = Mathf.Min(left.a + left.b, right.a + right.b);
            contact = run ? .34f : .5f;
            duration = !moving ? 3.6f : run ? .64f : 1.04f;
            span = moving ? leg * (run ? .80f : .62f) : 0;
            float modelScale = 1;
            for (var t = pet.GetComponentInChildren<Animator>(true).transform; t != pet.transform.parent; t = t.parent)
                modelScale *= Mathf.Abs(t.localScale.z);
            if (moving)
            {
                float pace = span * modelScale / (duration * contact);
                if (run) pet.runSpeed = pace;
                else pet.authoredSpeed = pace;
            }
        }

        public void Pose(float phase)
        {
            float a = phase * Mathf.PI * 2;
            float wave = Mathf.Sin(a);
            float stride = Mathf.Cos(a);
            float lift = run ? -.09f - .032f*Mathf.Cos((phase-.17f)*4*Mathf.PI)
                             : moving ? -.05f-.02f*Mathf.Cos(2*a) : -.016f+.0035f*wave;
            hips.position += leg * new Vector3(moving ? -.041f*wave : .012f*stride, lift, 0);
            float turn = moving ? 5.6f*stride : 1.6f*wave;
            hips.rotation = Quaternion.AngleAxis(turn, Vector3.up) * hips.rotation;
            if (spine) spine.rotation = Quaternion.Euler(run ? 11 : moving ? 4 : -.78f*wave, -1.8f*turn, moving ? 2.2f*wave : 0) * spine.rotation;
            if (head) head.rotation = Quaternion.Euler(run ? -7 : moving ? -2 : .95f*wave, moving ? .65f*turn : 6*stride, -1.1f*wave) * head.rotation;

            void Limb(Side side, float step)
            {
                float z = 0, up = 0, tip = 0;
                if (moving && step < contact)
                {
                    z = (.5f - step/contact) * span;
                }
                else if (moving)
                {
                    float u = (step-contact) / (1-contact);
                    float arch = Mathf.Sin(Mathf.PI * u);
                    z = (Mathf.SmoothStep(0,1,u)-.5f) * span;
                    up = (run ? .24f : .126f) * leg * arch * arch;
                    tip = (run ? 25 : 12) * arch * arch * (1-u);
                }
                var target = side.ankle;
                // Do not let the planted foot inherit the sway of the pelvis.
                target += new Vector3(0,up,z);
                side.Plant(target, tip);
                float arc = Mathf.Cos(2*Mathf.PI*(step + .025f));
                side.Swing(moving ? (run ? -36 : -22)*arc - (run ? 17 : 4) : -5+1.7f*wave, run ? 62 : moving ? 19 : 13);
            }
            Limb(left, phase % 1);
            Limb(right, (phase + .5f) % 1);
        }
    }
}
