using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Dynamics.Constraint.Components;
using static Lycanworks.Pets.PetBuilder;
using State=UnityEditor.Animations.AnimatorState;

namespace Lycanworks.Pets
{
    sealed partial class PetAnimator
    {
        // A decision samples one destination. Following a finger again on
        // every frame would drag the pet behind a moving hand and let an
        // innocent gesture steer it all the way out of recall range.
        AnimationClip Aim(string key,int source,bool freeze,bool park,float tau,float duration)
        {
            if(skeletal)return null;
            var clip=Steering(key,3,tau,2,park?.085f:.054f,park,false,duration);
            Source<VRCAimConstraint>(clip,NavPath+"/Compass",2,1,duration);
            Source<VRCPositionConstraint>(clip,GoalPath,4,source,duration);
            if(source==2&&!freeze)
            {
                // Sample the index ray once. Keep that world point while
                // turning, even when the wearer immediately drops their hand.
                var locked=new AnimationCurve(new Keyframe(0,0,0,float.PositiveInfinity),
                    new Keyframe(.045f,1,0,0),new Keyframe(duration,1));
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(GoalPath,
                    typeof(VRCPositionConstraint),"FreezeToWorld"),locked);
            }
            else Constant<VRCPositionConstraint>(clip,GoalPath,"FreezeToWorld",freeze?1:0,duration);
            return clip;
        }
        Motion Approach(float pace,float seconds)
        {
            if(skeletal)return null;
            var line=new List<(float,Motion,float)>();
            foreach(float d in new[]{def.teleportDistance,.15f})
            {
                float tau=Mathf.Max(.026f,d/pace-.00833f);
                line.Add((def.At(d),Aim($"Approach {pace:G3} at {d:G3}",3,true,false,tau,seconds),1));
            }
            return OneD("Distance to destination",distance,line);
        }
        void Sweep(State state,State clear,State wall,float minimum)
        {
            To(state,clear,Is(Ray("Ground"),false));
            To(state,clear,Is(Ray("Edge"),false));
            To(state,clear,Lt(footing,.5f));
            foreach(var side in new[]{"Left","Right"})
                To(state,wall,Is(Ray(side)),NoTread(side),Lt(Depth(side),minimum/Sight));
        }
        void Explore()
        {
            var walk=Body(def.walk[0]);
            var stop=Home();
            var peer=Pose("Inspect find",Body(Reply(PetResponse.Investigate)),cue:PetSoundEvent.Investigate,keep:true);
            var measure=Pose("Check clearance",Body(Reply(PetResponse.InspectWall)),cue:PetSoundEvent.InspectWall,keep:true);
            // Pause for a fraction of a second before abandoning a discovery,
            // but never override a recall or a missing ledge.
            foreach(var look in new[]{peer,measure})
            {
                To(look,stop,Gt(speed,1.35f));
                To(look,stop,Lt(range,def.At(Mathf.Min(def.teleportDistance,def.followDistance+.76f))));
                Link(look,stop,.13f,.98f);
            }
            float pace=Mathf.Min(1.45f,def.walkingSpeed*1.28f);
            float clearance=def.bodyRadius+.19f;
            float max=Mathf.Min(def.teleportDistance*.79f,Mathf.Max(def.followDistance*1.88f,2.5f));
            var move=Act("Go investigate",walk,Approach(pace,1),pace/def.authoredSpeed);
            Cancel(move);
            To(move,stop,Gt(speed,.64f));
            To(move,stop,Lt(range,def.At(max)));
            To(move,stop,Lt(distance,.01f));
            Sweep(move,stop,measure,clearance);
            To(move,peer,Gt(distance,def.At(Mathf.Max(.42f,def.bodyRadius*.89f))));
            Link(move,stop,.11f,(PointLength+1.4f)/pace/(skeletal?walk.length*def.authoredSpeed/pace:1));
            State Decide(string name,int choice)
            {
                float pause=.255f;
                var glance=choice==2?Body(Reply(PetResponse.Listen)):Body(def.idle[0]);
                var look=Act(name,glance,Aim(name,choice,false,true,0,pause));
                float exit=skeletal?pause/glance.length:1;
                Cancel(look);
                Link(look,stop,.08f,exit,Lt(distance,.01f));
                Link(look,stop,.08f,exit,Is(Ray("Ground"),false));
                Link(look,stop,.08f,exit,Is(Ray("Edge"),false));
                Link(look,stop,.08f,exit,Lt(footing,.5f));
                foreach(var beam in new[]{"Left","Right"})
                    Link(look,measure,.095f,exit,Is(Ray(beam)),NoTread(beam),Lt(Depth(beam),clearance/Sight));
                Link(look,peer,.11f,exit,Gt(distance,def.At(Mathf.Max(.42f,def.bodyRadius*.89f))));
                Link(look,move,.09f,exit);
                return look;
            }
            var ready=Allowed().Concat(new[]{Is(away,false),Lt(speed,.10f),Is(Ray("Ground"))}).ToArray();
            if(options.investigatePoint)
            {
                var point=new Cue(this,"Pointing");
                var test=ready.Concat(new[]{Is(Ray("Point")),Gt(Depth("Point"),.095f)}).ToArray();
                point.Hold("Follow point",1,.67f,.34f,2.65f,test,Sign(rightHand,3));
                var follow=Decide("Follow point",2);
                Begin(follow,false,point.Active,Is(Ray("Point")));
                // A deliberate instruction can interrupt an earlier greeting
                // or inspection without waiting for the entire pose to play.
                var readyToLeave=Allowed().Concat(new[]{point.Active,Is(Ray("Point"))}).ToArray();
                foreach(var source in ac.layers[0].stateMachine.states.Select(c=>c.state)
                    .Where(s=>s==peer||s==measure||s.name=="Welcome back"||s.name=="Greet neighbour"||s.name=="Lean into stroke"))
                    Link(source,follow,.14f,-1,readyToLeave);
            }
            if(options.wander)
            {
                var quiet=ready.Concat(new[]{Lt(voice,options.voiceThreshold)}).ToList();
                if(options.acceptTouch)quiet.Add(Lt(hand,.24f));
                var search=new Cue(this,"Curiosity");
                var left=Decide("Notice left",0);var right=Decide("Notice right",1);
                var other=search.Wait("Look the other way",1);
                // Alternate rather than clicking back and forth in a loop.
                void Next(State start,State finish,State state,int sign,string title)
                {
                    var wait=search.Wait("Rest "+title,options.idleSeconds);
                    var pulse=search.Wait(title,.52f,sign);
                    search.Go(start,wait,quiet.ToArray());
                    foreach(var test in quiet)search.Go(wait,start,Inverse(test));
                    search.End(wait,pulse);
                    search.End(pulse,finish);
                    Begin(state,false,search.Value(sign));
                }
                Next(search.rest,other,left,1,"Left");
                Next(other,search.rest,right,2,"Right");
            }
        }
        void Catch()
        {
            var input=new Cue(this,"Push");
            var arm=input.Wait("Near shell",1);
            var fire=input.Wait("Shove",.23f,1);
            var cool=input.Wait("Hands off",2.4f);
            var release=input.Wait("Release",1);
            var gates=Allowed(true).Concat(new[]{Is(away,false),Lt(speed,.24f)}).ToArray();
            input.Go(input.rest,arm,gates.Append(Gt(hand,.11f)).ToArray());
            input.Cancel(arm,gates);
            input.Go(arm,input.rest,Lt(hand,.06f));
            // A glancing blow or rap on the glass is not a throw. Require
            // an inward push reaching well past the outside of the shell.
            input.Go(arm,fire,Gt(hand,.605f),Lt(hand,.82f),Gt(velocity,1.82f),Gt(approach,1.55f));
            input.End(fire,cool);input.End(cool,release);input.Go(release,input.rest,Lt(hand,.28f));
            var idle=Inside(EnclosurePose.Rest);
            var rollClip=Inside(EnclosurePose.Roll);
            var caught=Pose("Caught",Inside(EnclosurePose.Brace),true,3);
            Finish(caught,true,.67f);
            var stop=Home(true);
            const float look=.169f,pace=1.95f;
            float stopAt=def.bodyRadius+.23f;
            var launch=Act("Ready to roll",idle,Aim("Prepare pass",3,true,true,0,look));
            Begin(launch,true,input.Active);
            var turn=ac.layers[0].stateMachine.states.First(s=>s.state.name=="Turn to glass").state;
            To(turn,launch,input.Active);
            Cancel(launch,true);
            var travel=Act("Roll away",rollClip,Approach(pace,1),pace*rollClip.length/hooks.metresPerRoll);
            Cancel(travel,true);
            float exit=skeletal?look/idle.length:1;
            Link(launch,stop,.1f,exit,Lt(distance,.01f));
            Link(launch,stop,.1f,exit,Gt(distance,def.At(.52f)));
            Link(launch,stop,.1f,exit,Is(Ray("Ground"),false));
            Link(launch,stop,.1f,exit,Is(Ray("Edge"),false));
            Link(launch,stop,.1f,exit,Lt(footing,.5f));
            foreach(var beam in new[]{"Left","Right"})
                Link(launch,stop,.1f,exit,Is(Ray(beam)),NoTread(beam),Lt(Depth(beam),stopAt/Sight));
            Link(launch,travel,.064f,exit);
            To(travel,stop,Gt(speed,.7f));
            To(travel,stop,Lt(range,def.At(Mathf.Min(3.8f,def.teleportDistance*.8f))));
            To(travel,stop,Lt(distance,.01f));
            Sweep(travel,stop,stop,stopAt);
            To(travel,stop,Gt(distance,def.At(.345f)));
            // Allow the throwing hand to fall behind before catching.
            var free=input.Wait("In flight",1);
            var stopNow=input.Wait("Caught",.31f,2);
            input.Go(cool,free,Lt(hand,.32f));
            input.Go(free,stopNow,Gt(hand,.482f));
            input.End(free,release);input.End(stopNow,release);
            // Let the walking feet plant before he spreads his arms to brace.
            var plant=Pose("Stop rolling",idle,true,3);
            Link(travel,plant,.084f,-1,input.Value(2)).interruptionSource=TransitionInterruptionSource.None;
            if(skeletal)Link(plant,caught,.115f,-1,Is(show));
            else Link(plant,caught,.115f,.102f/idle.length);
            Link(travel,stop,.085f,1.82f/(skeletal?hooks.metresPerRoll/pace:1));
        }
    }
}
