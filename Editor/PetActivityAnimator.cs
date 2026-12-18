using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Dynamics.Constraint.Components;
using static Lycanworks.Pets.PetBuilder;
using Cond=UnityEditor.Animations.AnimatorCondition;
using Mode=UnityEditor.Animations.AnimatorConditionMode;
using Param=UnityEngine.AnimatorControllerParameterType;
using State=UnityEditor.Animations.AnimatorState;

namespace Lycanworks.Pets
{
    sealed partial class PetAnimator
    {
        internal bool CopiesSteps=>copyMotion;
        bool interactive=>def.activities?.enabled==true;
        PetActivities options=>def.activities;
        PetActivityBindings hooks;
        Dictionary<string,State> bases;
        Dictionary<PetResponse,AnimationClip> reactions;
        int cell;
        string P(string name)=>def.Prefix+name;
        string hand=>P("Hand");
        string vertical=>hand+"_SenderLocalPositionY";
        string onPalm=>P("OnPalm");
        string reachHeight=>P("ReachHeight");
        string velocity=>hand+"_SenderVelocityMagnitude";
        string approach=>hand+"_ProximitySpeed";
        string distance=>P("Distance");
        string grabbed=>P("Grip_IsGrabbed");
        bool peers=>!string.IsNullOrEmpty(options.greetingTag);
        bool explore=>!copyMotion&&(options.wander||options.investigatePoint);
        bool roll=>!copyMotion&&options.acceptTouch&&hooks.enclosed;
        const string leftHand="GestureLeft", rightHand="GestureRight", away="AFK", voice="Voice";
        static Cond Sign(string name,int sign)=>new Cond{parameter=name,mode=Mode.Equals,threshold=sign};
        static Cond Inverse(Cond c)
        {
            switch(c.mode)
            {
                case Mode.If:c.mode=Mode.IfNot;break;
                case Mode.IfNot:c.mode=Mode.If;break;
                case Mode.Less:c.mode=Mode.Greater;break;
                case Mode.Greater:c.mode=Mode.Less;break;
                case Mode.Equals:c.mode=Mode.NotEqual;break;
                case Mode.NotEqual:c.mode=Mode.Equals;break;
            }
            return c;
        }
        IEnumerable<Cond> Allowed(bool enclosed=false,bool near=true)
        {
            yield return Is(show);
            yield return Is(stay,false);
            yield return Is(call,false);
            if(!string.IsNullOrEmpty(hooks.enabledParameter))yield return Is(hooks.enabledParameter);
            if(hooks.enclosed)yield return Is(hooks.enclosureParameter,enclosed);
            if(near)yield return Gt(range,def.At(def.followDistance));
        }
        State Base(string key,bool inside=false)=>bases[inside&&skeletal?"Ball "+key:key];
        State Home(bool inside=false)=>Base("Idle",inside);
        AnimationClip Reply(PetResponse role)=>reactions.TryGetValue(role,out var clip)?clip:def.idle[0];
        AnimationClip Inside(EnclosurePose role)=>hooks.enclosure[role];
        // All changes of support have a corresponding reset in ordinary
        // steering clips. This works with Write Defaults disabled.
        void Defaults(AnimationClip c,float seconds)
        {
            if(options.acceptTouch)Constant<Animator>(c,"",onPalm,0,seconds);
            if(options.rideOnShoulder&&options.allowGrabbing)Constant<Animator>(c,"",P("OnPerch"),0,seconds);
            Source<VRCPositionConstraint>(c,FeetPath,5,0,seconds);
            Constant<VRCPositionConstraint>(c,FeetPath,"SmoothingFactor",0,seconds);
            Source<VRCRotationConstraint>(c,FeetPath,3,0,seconds);
            if(options.allowGrabbing)Source<VRCRotationConstraint>(c,LiftPath,2,0,seconds);
            Constant<VRCRotationConstraint>(c,FeetPath,"SmoothingFactor",0,seconds);
            Constant<VRCAimConstraint>(c,FacingPath,"RotationOffset.y",0,seconds);
            Source<VRCAimConstraint>(c,NavPath+"/Compass",2,0,seconds);
            // While at rest, keep the prospective push vector sampled.
            Source<VRCPositionConstraint>(c,GoalPath,4,3,seconds);
            Constant<VRCPositionConstraint>(c,GoalPath,"FreezeToWorld",0,seconds);
        }
        // The two playable layers see the same inputs. FX owns heading,
        // height and probes, Gesture owns all model curves and audio events.
        State Act(string label,Motion pose,Motion steering,float rate=1,PetSoundEvent? cue=null)
        {
            var sm=ac.layers[0].stateMachine;
            var s=Node(sm,label,skeletal?pose:steering,16+cell/11,cell%11,skeletal?rate:1);
            ++cell;
            if(skeletal && cue.HasValue)Sound(s,cue.Value);
            return s;
        }
        State Pose(string name,Motion clip,bool inside=false,int target=0,PetSoundEvent? cue=null,
            float yaw=0,int support=0,float blend=0,float rate=1,bool keep=false)
        {
            AnimationClip nav=null;
            if(!skeletal)
            {
                float t=clip.averageDuration/rate;
                nav=Steering(name,support>=3?0:1,support>=3?.08f:0,target,.105f,support<3,keep,t);
                if(yaw!=0)Constant<VRCAimConstraint>(nav,FacingPath,"RotationOffset.y",yaw,t);
                if(support!=0||blend!=0)
                {
                    Source<VRCPositionConstraint>(nav,FeetPath,5,support,t);
                    Constant<VRCPositionConstraint>(nav,FeetPath,"SmoothingFactor",blend,t);
                    Constant<VRCRotationConstraint>(nav,FeetPath,"SmoothingFactor",.085f,t);
                }
                if(support==1)
                {
                    // Let the feet clear the ground before a lift can
                    // bank the body into the floor.
                    float tilt=inside?.53f:clip==Body(Reply(PetResponse.LiftOff))?0:.32f;
                    Constant<VRCRotationConstraint>(nav,LiftPath,"Sources.source0.Weight",1-tilt,t);
                    Constant<VRCRotationConstraint>(nav,LiftPath,"Sources.source1.Weight",tilt,t);
                    Source<VRCRotationConstraint>(nav,FeetPath,3,1,t);
                    Constant<VRCRotationConstraint>(nav,FeetPath,"SmoothingFactor",blend,t);
                }
                if(support==2)
                {
                    Constant<Animator>(nav,"",onPalm,1,t);
                    // Ease onto an offered hand, then follow its lift closely.
                    var follow=AnimationCurve.EaseInOut(0,blend,.17f,.006f);
                    AnimationUtility.SetEditorCurve(nav,EditorCurveBinding.FloatCurve(FeetPath,
                        typeof(VRCPositionConstraint),"SmoothingFactor"),follow);
                }
                if(support>=3)
                {
                    Source<VRCRotationConstraint>(nav,FeetPath,3,2,t);
                    if(options.allowGrabbing)Constant<Animator>(nav,"",P("OnPerch"),1,t);
                }
                if(support==3 || (support==0 && blend>0))
                {
                    // Ease into the seat once. Keeping exponential smoothing
                    // while riding would pull the pet off a turning shoulder.
                    // Also finish a dismount on the floor before returning to idle.
                    var settle=support==3?AnimationCurve.EaseInOut(.115f,blend,.418f,0):
                        new AnimationCurve(new Keyframe(0,.57f,-2.1f,-2.1f),
                            new Keyframe(.126f,.233f,-1.68f,-1.68f),
                            new Keyframe(.248f,.083f,-.72f,-.72f),
                            new Keyframe(.392f,0,-.48f,0));
                    AnimationUtility.SetEditorCurve(nav,EditorCurveBinding.FloatCurve(FeetPath,typeof(VRCPositionConstraint),
                        "SmoothingFactor"),settle);
                    // The hands need to be level before the first knuckle lands.
                    Constant<VRCRotationConstraint>(nav,FeetPath,"SmoothingFactor",support==3?0:.032f,t);
                }
            }
            var state=Act(name,clip,nav,rate,cue);
            Cancel(state,inside,support>=3);
            return state;
        }
        State ReplyPose(string title,PetResponse role,PetSoundEvent? cue=null,int target=0,int support=0,float blend=0)=>
            Pose(title,Body(Reply(role)),target:target,cue:cue,support:support,blend:blend);
        void Cancel(State s,bool inside=false,bool shoulder=false)
        {
            To(s,Base("Settle",inside),Is(stay));
            To(s,Base("Out of view",inside),Is(show,false));
            To(s,Base("Arrive",inside),Is(call));
            if(!shoulder)To(s,Base("Arrive",inside),Lt(range,def.At(def.teleportDistance)));
            if(!string.IsNullOrEmpty(hooks.enabledParameter))To(s,Home(inside),Is(hooks.enabledParameter,false));
            if(hooks.enclosed)Link(s,Home(!inside),.2f,-1,Is(hooks.enclosureParameter,!inside));
        }
        void Depart(State s,bool inside=false)
        {
            To(s,Home(inside),Lt(range,def.At(def.followDistance)));
        }
        void Finish(State s,bool inside=false,float end=.98f)
        {
            Depart(s,inside);
            Link(s,Home(inside),.115f,end);
        }
        IEnumerable<State> Resting(bool inside)=>bases.Values.Where(s=>
            s.name.StartsWith(inside&&skeletal?"Ball Idle":"Idle",StringComparison.Ordinal));
        void Begin(State dest,bool inside,params Cond[] when)
        {
            var entry=Allowed(inside).Concat(when).ToArray();
            foreach(var source in Resting(inside))Link(source,dest,.13f,-1,entry);
        }
        void Input(string name,Param type=Param.Float)
        {
            var found=ac.parameters.FirstOrDefault(p=>p.name==name);
            if(found==null)ac.AddParameter(name,type);
            else if(found.type!=type)throw new ArgumentException("Conflicting pet input "+name);
        }
        void Inputs()
        {
            Input(away,Param.Bool);
            Input(voice);
            Input(leftHand,Param.Int);Input(rightHand,Param.Int);
            if(options.reactionsToggle)
                ac.AddParameter(new AnimatorControllerParameter{name=P("Reactions"),type=Param.Bool,defaultBool=true});
            if(!string.IsNullOrEmpty(hooks.enabledParameter))Input(hooks.enabledParameter,Param.Bool);
            foreach(var pair in options.gestures.Where(g=>g.visitors!=PetVisitorHands.None))
                foreach(var parameter in VisitorPair(pair.visitors))Input(parameter,Param.Bool);
            if(hooks.enclosed)Input(hooks.enclosureParameter,Param.Bool);
            if(options.allowGrabbing)
            {
                if(options.rideOnShoulder)Input(P("OnPerch"));
                Input(grabbed,Param.Bool);
                Input(P("Grip_Stretch"));Input(P("Grip_Angle"));
            }
            void Coordinates(string sensor,string axes)
            {
                Input(P(sensor));
                foreach(char axis in axes)Input(P(sensor)+"_SenderLocalPosition"+axis);
            }
            if(options.acceptTouch)
            {
                Coordinates("Hand","XYZ");
                if(skeletal)Input(reachHeight);else Input(onPalm);
                Input(velocity);Input(approach);
            }
            if(peers)Coordinates("Near","XZ");
            if(explore || roll)Input(distance);
            if(explore && options.investigatePoint)
            {
                Input(Ray("Point"),Param.Bool);Input(Depth("Point"));Input(P("Point_Distance"));
            }
        }
        void Targets(string sensor,string path,string axes)
        {
            if(!skeletal)return;
            foreach(char axis in axes)
            {
                path+="/"+axis;
                var label=sensor+" "+axis;
                var sm=Layer(label);
                var key=P(sensor)+"_SenderLocalPosition"+axis;
                var size=sensor=="Hand"?1.15f:1.6f;
                var list=new List<(float,Motion,float)>();
                foreach(float d in new[]{-size,size})
                {
                    var c=Clip(label+" "+(d>0?"positive":"negative"));
                    void Place(string root,float value)
                    {
                        foreach(char k in "XYZ")Constant<Transform>(c,root,"m_LocalPosition."+char.ToLowerInvariant(k),axis==k?value:0);
                    }
                    Place(path,d);
                    if(roll&&sensor=="Hand"&&axis!='Y')
                        Place(GuidePath+"/Impulse/X"+(axis=='Z'?"/Z":""),-5.35f*d);
                    list.Add((d,c,1));
                }
                sm.defaultState=Node(sm,"Follow",OneD(label,key,list),0,0);
            }
        }
        void RememberTouch()
        {
            if(skeletal)return;
            var sm=Layer("Last touch");
            State Track(bool hold)
            {
                var c=Clip(hold?"Keep target":"Track hand");
                Constant<VRCPositionConstraint>(c,MarkerPath,"FreezeToWorld",hold?1:0);
                return Node(sm,c.name,c,hold?1:0,0);
            }
            var wait=Track(true);var follow=Track(false);sm.defaultState=wait;
            // A distant resting hand often remains in the outer part of
            // the receiver after a visitor leaves. Ignore that hand so a
            // tap is answered on the same panel where it was felt.
            To(wait,follow,Gt(hand,.36f));
            To(follow,wait,Lt(hand,.326f),Lt(onPalm,.5f));
            To(follow,wait,Lt(hand,.055f));
        }
        internal void AddActivities(PetActivityBindings bindings)
        {
            hooks=bindings;
            reactions=options.replies.ToDictionary(r=>r.action,r=>r.clip);
            bases=ac.layers[0].stateMachine.states.ToDictionary(s=>s.state.name,s=>s.state);
            Inputs();
            var previous=new HashSet<AnimationClip>(ac.animationClips);
            if(skeletal && options.gestures.Length>0)Gestures();
            if(options.acceptTouch){Targets("Hand",HandPath,"XYZ");RememberTouch();HandHeight();}
            if(peers)Targets("Near",PeerPath,"XZ");
            if(options.rideOnShoulder)Ride();
            if(options.watchWhenAway||options.celebrateReturn)Reunion();
            if(options.acceptTouch)Touch();
            if(peers)Neighbour();
            if(explore)Explore();
            if(roll)Catch();
            if(options.answerVoice)Conversation();
            if(skeletal&&def.run&&reactions.ContainsKey(PetResponse.Stumble))Trip();
            if(options.allowGrabbing)Pickup();
            if(skeletal&&hooks.withdraw&&glassReach!=null)ProtectGlass();
            if(skeletal&&hooks.decorate!=null)
                foreach(var clip in cache.Values.Distinct().Where(c=>!previous.Contains(c)))hooks.decorate(clip);
            EditorUtility.SetDirty(ac);
        }
    }
}
