using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Lycanworks.Pets
{
    // A feature can opt in to movement cues, supply sounds or provide a
    // rolling enclosure. No playable graphs or scene scripts run on the avatar.
    public interface IPetActivityExtension
    {
        void Configure(PetCompanion pet,GameObject attachment,PetActivityBindings bindings);
    }
    public enum EnclosurePose { Rest, Tap, DoubleTap, PalmLow, PalmHigh, Brace, Shake, Tumble, Roll }
    public sealed class PetActivityBindings
    {
        public string enabledParameter, enclosureParameter;
        public Dictionary<EnclosurePose,AnimationClip> enclosure=new Dictionary<EnclosurePose,AnimationClip>();
        // Optional safe intermediate pose for interrupting a hand pressed
        // against the inside of the shell. Never needed by a ground pet.
        public AnimationClip withdraw;
        public float metresPerRoll=1;
        public Action<AnimatorState,PetSoundEvent> cue;
        public Action<AnimationClip> decorate;
        public Predicate<AnimationClip> allowGesture;
        internal bool enclosed=>!string.IsNullOrEmpty(enclosureParameter);
    }
    public static partial class PetBuilder
    {
        internal const string RestPath=NavPath+"/Rest";
        internal const string GripPath=RestPath+"/Grip";
        internal const string LiftPath=RestPath+"/Lift plane/Height";
        internal const float GripExtension=4f;
        internal const string HandPath=RestPath+"/Hand";
        internal const string PeerPath=RestPath+"/Neighbour";
        internal const string HelloPath=FeetPath+"/Greeting";
        internal const string GoalPath="World/Destination";
        internal const string MarkerPath="World/Last touch";
        internal const float PointLength=4f;

        static void Activities(PetCompanion pet,GameObject root,PetAnimator fx,PetAnimator gesture)
        {
            var options=pet.activities;
            var hooks=new PetActivityBindings();
            if(options.reactionsToggle)hooks.enabledParameter=pet.Prefix+"Reactions";
            foreach(var feature in pet.features.OfType<IPetActivityExtension>())
                feature.Configure(pet,root,hooks);
            if(hooks.enclosed && (hooks.metresPerRoll<=0 || Enum.GetValues(typeof(EnclosurePose)).Cast<EnclosurePose>()
                .Any(k=>!hooks.enclosure.TryGetValue(k,out var c)||!c)))
                throw new ArgumentException("Assign every enclosure pose and a positive roll distance.");
            var origin=root.transform;
            var host=origin.parent?origin.parent.GetComponent<Animator>():null;
            Transform Bone(HumanBodyBones b)=>host&&host.isHuman?host.GetBoneTransform(b):null;
            var anchor=origin.Find(NavPath);
            var rest=origin.Find(RestPath);
            var facing=origin.Find(FacingPath);
            var feet=origin.Find(FeetPath);
            VisitorHands(pet,feet);
            var world=origin.Find("World");
            var route=origin.Find(GuidePath);
            var centre=Vector3.up*options.touchHeight;
            void Add(VRCConstraintBase c,Transform source)
            {
                var input=VRCConstraintSource.CreateDefault();
                input.SourceTransform=source;
                input.Weight=0;
                c.AddSource(input);
            }
            VRCContactReceiver Sense(Transform node,string key,string tag,bool own,bool others,bool velocity=false)
            {
                var c=node.gameObject.AddComponent<VRCContactReceiver>();
                c.radius=1;
                c.localOnly=false;
                c.parameter=pet.Prefix+key;
                c.allowSelf=own;
                c.allowOthers=others;
                c.minVelocity=0;
                c.receiverType=ContactReceiver.ReceiverType.Proximity;
                c.collisionTags=new List<string>{tag};
                if(others)c.advancedParameters=ContactReceiver.AdvancedParameter.SenderLocalPosition;
                if(velocity)c.advancedParameters|=ContactReceiver.AdvancedParameter.SenderVelocity|
                    ContactReceiver.AdvancedParameter.ProximitySpeed;
                return c;
            }
            void Send(Transform node,string tag,float radius)
            {
                var c=node.gameObject.AddComponent<VRCContactSender>();
                c.radius=radius;
                c.collisionTags=new List<string>{tag};
            }
            // The receiver lives beside Facing so an arm reaching out cannot
            // move its own target. The three axes are animated independently.
            Transform Target(Transform sensor,bool useHeight)
            {
                var point=sensor;
                foreach(var axis in useHeight?"XYZ":"XZ")point=Child(point,axis.ToString());
                return point;
            }
            var hand=Child(rest,"Hand",centre);
            var visitor=Child(rest,"Neighbour",centre);
            var marker=Child(world,"Last touch");
            var fingertip=Target(hand,true);
            var friend=Target(visitor,false);
            if(options.acceptTouch)Sense(hand,"Hand","Hand",true,true,true);
            if(!string.IsNullOrEmpty(options.greetingTag))
            {
                var tag="LWP_Greet_"+options.greetingTag;
                // Sense from a stable floor position, but let other pets see
                // the actual body even while it is held or riding.
                var hello=Child(feet,"Greeting",centre);
                hello.gameObject.SetActive(pet.visibleByDefault);
                Send(hello,tag,.48f);
                Sense(visitor,"Near",tag,false,true);
            }
            Constrain<VRCPositionConstraint>(marker,fingertip);
            var palm=Child(marker,"Palm",Vector3.down*options.palmHeight);
            var azimuth=Child(anchor,"Hand bearing");
            // Apply an arm's horizontal offset in the floor plane. An aim
            // based on a raised palm would otherwise amplify the yaw.
            Constrain<VRCPositionConstraint>(azimuth,marker).AffectsPositionY=false;
            var grip=Child(rest,"Grip");
            var handle=Child(grip,"Handle",centre);
            if(options.allowGrabbing)
            {
                var p=grip.gameObject.AddComponent<VRCPhysBone>();
                p.rootTransform=grip;
                p.parameter=pet.Prefix+"Grip";
                p.radius=Mathf.Clamp(options.touchHeight*.27f,.055f,.20f);
                p.pull=1;
                p.spring=p.stiffness=p.stretchMotion=0;
                p.immobile=1;
                p.maxStretch=GripExtension;
                p.maxSquish=.68f;
                p.grabMovement=1;
                p.snapToHand=true;
                // Never let a grab in progress become the next rest length
                // when Show, Call, Stay or the interaction toggle hides it.
                p.resetWhenDisabled=true;
                p.allowCollision=p.allowPosing=VRCPhysBoneBase.AdvancedBool.False;
                p.allowGrabbing=VRCPhysBoneBase.AdvancedBool.True;
            }
            // The grip may stretch. The pet keeps its size and turns about
            // its centre, with the floor under the anchor as the lower stop.
            var gripPlane=Child(rest,"Lift plane");
            var lifted=Child(gripPlane,"Height",centre);
            if(options.allowGrabbing)
            {
                Constrain<VRCPositionConstraint>(gripPlane,handle).AffectsPositionY=false;
                Constrain<VRCRotationConstraint>(lifted,facing,grip);
            }
            var carried=Child(lifted,"Resting height",-centre);
            var perch=Child(origin,"Shoulder",new Vector3(options.betweenShoulders?0:-.19f,1.36f,0));
            var leftArm=Bone(HumanBodyBones.LeftUpperArm)??Bone(HumanBodyBones.LeftShoulder);
            var rightArm=Bone(HumanBodyBones.RightUpperArm)??Bone(HumanBodyBones.RightShoulder);
            var tilt=Quaternion.identity;
            if(options.rideOnShoulder && leftArm)
            {
                if(options.betweenShoulders && rightArm)
                {
                    var middle=Constrain<VRCPositionConstraint>(perch,leftArm,rightArm);
                    for(int i=0;i<2;i++)
                    {
                        var source=middle.GetSource(i);
                        source.Weight=.5f;
                        middle.SetSource(i,source);
                    }
                    var spine=Bone(HumanBodyBones.Chest)??Bone(HumanBodyBones.Spine);
                    if(spine)
                    {
                        // A back ride needs the plane through the upper arms
                        // and sternum. The avatar root stays upright in a run.
                        var lean=Constrain<VRCAimConstraint>(perch,rightArm);
                        lean.AffectsRotationX=lean.AffectsRotationZ=true;
                        lean.AimAxis=Vector3.right;
                        lean.UpAxis=Vector3.down;
                        lean.WorldUp=VRCConstraintBase.WorldUpType.ObjectUp;
                        lean.WorldUpTransform=spine;
                        tilt=Quaternion.Euler(options.shoulderRotation);
                    }
                }
                else Constrain<VRCPositionConstraint>(perch,leftArm);
            }
            var seat=Child(perch,"Seat",tilt*options.shoulderOffset);
            seat.localRotation=options.betweenShoulders?tilt:Quaternion.Euler(options.shoulderRotation);
            var boarding=Child(perch,"Approach",tilt*(options.shoulderOffset+options.boardingOffset));
            Constrain<VRCPositionConstraint>(feet,rest,carried,palm,seat,boarding);
            Constrain<VRCRotationConstraint>(feet,facing,lifted,seat);

            var hit=Child(world,"Point hit");
            if(options.investigatePoint&&!fx.CopiesSteps)
            {
                var finger=Bone(HumanBodyBones.RightIndexDistal);
                var knuckle=Bone(HumanBodyBones.RightIndexProximal);
                var aim=Child(origin,"Point",new Vector3(.25f,1.15f,.35f));
                Vector3 direction=new Vector3(0,-.55f,1);
                if(finger&&knuckle)
                {
                    // The distal tip can be bent in the imported rest pose.
                    // Use the last straight segment, expressed in its axes.
                    var middle=Bone(HumanBodyBones.RightIndexIntermediate);
                    direction=finger.InverseTransformDirection(finger.position-(middle?middle:knuckle).position);
                    Constrain<VRCParentConstraint>(aim,finger);
                }
                else if(Bone(HumanBodyBones.RightHand))
                {
                    var wrist=Bone(HumanBodyBones.RightHand);
                    var elbow=Bone(HumanBodyBones.RightLowerArm);
                    if(elbow)direction=wrist.InverseTransformDirection(wrist.position-elbow.position);
                    Constrain<VRCParentConstraint>(aim,wrist);
                }
                var ray=aim.gameObject.AddComponent<VRCRaycast>();
                ray.RootTransform=aim;
                ray.RaycastDirection=direction.normalized;
                ray.Distance=PointLength;
                ray.ApplyTransformScale=true;
                ray.RaycastCollisionMode=VRCRaycast.CollisionMode.HitWorlds;
                // Point_Hit gates a new command. A missed frame while
                // latching one must preserve the last valid floor sample.
                ray.BehaviorOnMiss=VRCRaycast.MissBehavior.DoNothing;
                ray.ResultTransform=hit;
                ray.Parameter=pet.Prefix+"Point";
            }
            var goal=Child(world,"Destination");
            var yaw=route.Find("Owner line");
            // The preceding ground sample breaks the dependency between a
            // new destination and the moving navigator. The goal is frozen
            // in world space once the pet has decided where to go.
            var across=Mathf.Clamp(pet.followDistance*.70f,.5f,1.4f);
            var left=Child(yaw,"Explore L",new Vector3(-across,0,across*.47f));
            var right=Child(yaw,"Explore R",new Vector3(across,0,across*.47f));
            var push=Target(Child(route,"Impulse"),false);
            Constrain<VRCPositionConstraint>(goal,left,right,hit,push);
            // Keep the point on the wearer's navigation plane. Only the
            // downwards probe may set ground height, even for a high wall.
            var planar=Child(origin,"Destination XZ");
            var plane=Constrain<VRCPositionConstraint>(planar,goal);
            plane.AffectsPositionY=false;
            Add(anchor.GetComponent<VRCPositionConstraint>(),planar);
            Add(anchor.Find("Compass").GetComponent<VRCAimConstraint>(),planar);
            var yawControl=facing.GetComponent<VRCAimConstraint>();
            Add(yawControl,planar);Add(yawControl,azimuth);Add(yawControl,friend);
            if(!fx.CopiesSteps && (options.wander||options.investigatePoint||hooks.enclosed))
            {
                var gauge=Child(world,"Destination range");
                var dist=Constrain<VRCPositionConstraint>(gauge,anchor,planar);
                var a=dist.GetSource(0);a.Weight=1-pet.Ratio;dist.SetSource(0,a);
                var b=dist.GetSource(1);b.Weight=pet.Ratio;dist.SetSource(1,b);
                string key=pet.Prefix+"Destination";
                Send(gauge,key,PetCompanion.SenderSize);
                Sense(Child(anchor,"Distance"),"Distance",key,true,false);
            }
            fx.AddActivities(hooks);
            gesture.AddActivities(hooks);
        }
    }
}
