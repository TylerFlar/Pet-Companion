using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Dynamics.Constraint.Components;
using static Lycanworks.Pets.PetBuilder;
using Cond=UnityEditor.Animations.AnimatorCondition;
using State=UnityEditor.Animations.AnimatorState;

namespace Lycanworks.Pets
{
    sealed partial class PetAnimator
    {
        void ReleaseOnDisable(State exit,params State[] nodes)
        {
            if(string.IsNullOrEmpty(hooks.enabledParameter))return;
            // Turning off interactions while a pet is held should set it
            // down once, even though the button stays off throughout.
            foreach(var s in nodes)
            {
                var release=s.transitions.Single(t=>t.conditions.Any(c=>
                    c.parameter==hooks.enabledParameter&&c.mode==UnityEditor.Animations.AnimatorConditionMode.IfNot));
                if(exit)release.destinationState=exit;
                else s.RemoveTransition(release);
            }
        }
        State Lower(string label,bool inside)
        {
            var pose=inside?Inside(EnclosurePose.Rest):Body(def.idle[0]);
            var s=Pose(label,pose,inside,blend:.105f,keep:true);
            ReleaseOnDisable(null,s);
            Link(s,Home(inside),.09f,.52f/pose.length);
            return s;
        }
        void Ride()
        {
            // VR or desktop, the same chord boards and dismounts. Require
            // release between commands and let Call cancel immediately.
            var ride=new Cue(this,"Shoulder");
            var safety=Allowed(false,false).Append(Is(away,false)).ToArray();
            // The trigger must expire before reaching the seat even if the
            // supplied takeoff is a very short pose.
            ride.Hold("Perch",1,.80f,.14f,.45f,safety,Sign(leftHand,7),Sign(rightHand,2));
            var flight=Body(Reply(PetResponse.LiftOff));
            float rate=Mathf.Min(1,flight.length/.40f);
            var climb=Pose("Climb aboard",flight,cue:PetSoundEvent.Lift,support:4,blend:.178f,rate:rate);
            var seat=ReplyPose("Ride along",PetResponse.Shoulder,support:3,blend:.068f);
            var down=Lower("Climb down",false);
            Begin(climb,false,ride.Active);
            bool approach=options.boardingOffset.sqrMagnitude>0;
            // Finish the change of pose out in the clear. Going straight to
            // the seat while the arms unfold swings them through the wearer.
            const float launch=.27f;
            Link(climb,seat,.18f,approach?launch*rate/flight.length:.74f);
            if(approach&&!skeletal)
            {
                void Curve(State state,string field,AnimationCurve values)
                {
                    var key=EditorCurveBinding.FloatCurve(FeetPath,typeof(VRCPositionConstraint),field);
                    AnimationUtility.SetEditorCurve((AnimationClip)state.motion,key,values);
                }
                // Shorten the trailing distance up to the apex. Let the
                // hands reach over the shoulders before taking the weight.
                Curve(climb,"SmoothingFactor",AnimationCurve.Linear(0,.225f,launch,.09f));
                Curve(seat,"Sources.source3.Weight",AnimationCurve.EaseInOut(.19f,0,.418f,1));
                Curve(seat,"Sources.source4.Weight",AnimationCurve.EaseInOut(.19f,1,.418f,0));
            }
            var leave=down;
            if(approach)
            {
                // Peel away from the wearer before reaching down. Otherwise
                // a long limb can cut across the torso on its way to the floor.
                var pose=Body(Reply(PetResponse.Shoulder));
                leave=Pose("Leave perch",pose,support:4,blend:.061f);
                ReleaseOnDisable(null,leave);
                Link(leave,down,.137f,.205f/pose.length);
            }
            ReleaseOnDisable(down,climb);
            ReleaseOnDisable(leave,seat);
            To(seat,leave,ride.Active);
            To(seat,leave,Is(away));
        }
        void GripHeight()
        {
            if(!skeletal)return;
            // Angle is a fraction of a half turn. Height above the anchor
            // is length times cos(angle). At each angle the curve is flat
            // below the floor stop and linear once the grip lifts clear.
            // This needs no additional ray, contact, or expression parameter.
            var sm=Layer("Lift height");
            var rows=new System.Collections.Generic.List<(float,Motion,float)>();
            var stretch=P("Grip_Stretch");
            AnimationClip Height(float scale)
            {
                var c=Clip($"Height {scale:F4}");
                Constant<Transform>(c,LiftPath,"m_LocalPosition.y",options.touchHeight*scale);
                return c;
            }
            for(int i=0;i<=16;i++)
            {
                float angle=i/36f;
                float bottom=1+.083f*Mathf.SmoothStep(0,1,Mathf.Clamp01(angle*6));
                float slope=Mathf.Cos(Mathf.PI*angle);
                float top=slope*(1+GripExtension);
                Motion row=Height(bottom);
                if(top>bottom+.0001f)
                {
                    float lift=(bottom/slope-1)/GripExtension;
                    row=OneD($"Lift at {5*i} degrees",stretch,new[]{
                        (lift,row,1f),(1f,(Motion)Height(top),1f)});
                }
                rows.Add((angle,row,1));
            }
            sm.defaultState=Node(sm,"Clear floor",OneD("Grip elevation",P("Grip_Angle"),rows),0,0);
        }
        Cond GripVisibility()
        {
            // Only accept a new grab. The last IsGrabbed value can survive
            // disabling a PhysBone until it has simulated another frame.
            var gate=new Cue(this,"Handle");
            var visible=gate.Wait("Allow lift",1);
            var armed=gate.Wait("Fresh grip",1,1);
            if(!skeletal)
            {
                foreach(var state in new[]{gate.rest,visible,armed})
                    Constant<GameObject>((AnimationClip)state.motion,GripPath,"m_IsActive",state==gate.rest?0:1);
            }
            var gates=Allowed(false,false).Where(c=>c.parameter!=hooks.enclosureParameter);
            if(options.rideOnShoulder)gates=gates.Append(Lt(P("OnPerch"),.5f));
            var active=gates.ToArray();
            gate.Go(gate.rest,visible,active);
            gate.Cancel(visible,active);gate.Cancel(armed,active);
            gate.Go(visible,armed,Is(grabbed,false));
            return gate.Active;
        }
        void Pickup()
        {
            GripHeight();
            var enabled=GripVisibility();
            var sm=ac.layers[0].stateMachine;
            var interrupt=sm.states.Select(c=>c.state).Where(s=>
                s.name.StartsWith("Idle",StringComparison.Ordinal)||s.name.StartsWith("Ball Idle",StringComparison.Ordinal)||
                s.name.StartsWith("Walk",StringComparison.Ordinal)||s.name=="Ball Walk"||
                (!bases.ContainsKey(s.name)&&s.name!="Climb aboard"&&s.name!="Ride along"&&s.name!="Leave perch")).ToArray();
            void Lift(bool inside,State into)
            {
                var when=Allowed(inside,false).Append(enabled).Append(Is(grabbed)).ToArray();
                State plant=null;
                if(inside&&skeletal)
                {
                    // The entry transition is uninterruptible. Exit on the
                    // live grip, since a short exit time can elapse inside
                    // that blend at low frame rates and stall a whole loop.
                    plant=Pose("Plant for pickup",Inside(EnclosurePose.Rest),true);
                    Link(plant,into,.11f,-1,Is(grabbed));
                    To(plant,Home(true),Is(grabbed,false));
                }
                foreach(var src in interrupt)
                {
                    // A quick grab beats a hand pose which has just qualified.
                    // Plant rolling feet first. Going straight from a stride
                    // to a brace sends the underside through the glass.
                    bool moving=plant&&(src.name=="Ball Walk"||src.name=="Roll away"||src.name=="Stop rolling");
                    var t=Link(src,moving?plant:into,.105f,-1,when);
                    if(moving)t.interruptionSource=TransitionInterruptionSource.None;
                    src.transitions=new[]{t}.Concat(src.transitions.Where(a=>a!=t)).ToArray();
                }
            }
            var down=Lower("Set down",false);
            var up=ReplyPose("Picked up",PetResponse.LiftOff,PetSoundEvent.Lift,support:1,blend:.069f);
            var held=ReplyPose("Tuck in",PetResponse.Held,support:1,blend:.047f);
            ReleaseOnDisable(down,up,held);
            Lift(false,up);
            To(up,down,Is(grabbed,false));To(held,down,Is(grabbed,false));
            Link(up,held,.15f,.89f);
            if(!hooks.enclosed)return;
            State Grip(string name,EnclosurePose pose,PetSoundEvent? cue=null,float rate=1)=>
                Pose(name,Inside(pose),true,cue:cue,support:1,blend:.046f,rate:rate,keep:true);
            var brace=Grip("Brace inside",EnclosurePose.Brace,PetSoundEvent.Lift);
            var rattle=Grip("Rattled",EnclosurePose.Shake);
            var tumble=Grip("Over his head",EnclosurePose.Tumble,rate:2.05f);
            var annoyed=Grip("Grumble",EnclosurePose.Brace,PetSoundEvent.Shaken);
            var rest=Grip("Hold steady",EnclosurePose.Brace);
            var released=Lower("Lower shell",true);
            ReleaseOnDisable(released,brace,rattle,annoyed,rest);
            Lift(true,brace);
            foreach(var node in new[]{brace,rattle,annoyed,rest})To(node,released,Is(grabbed,false));
            // One sustained lift or tilt is harmless. Two reversals within
            // the window cause a fall. Wait for quiet before arming again.
            var shake=new Cue(this,"Shake");
            var pulse=shake.Wait("Second swing",.32f,1);
            var cool=shake.Wait("Find balance",5.15f);
            var stretch=P("Grip_Stretch");
            var angle=P("Grip_Angle");
            var gate=Allowed(true,false).Append(Is(grabbed)).ToArray();
            void Reversal(string title,string param,float peak,float trough)
            {
                var high=shake.Wait(title+" out",.43f);
                var low=shake.Wait(title+" back",.45f);
                var longHold=shake.Wait(title+" held",1);
                var upstroke=Gt(param,peak);
                var downstroke=Lt(param,trough);
                shake.Go(shake.rest,high,gate.Append(upstroke).ToArray());
                foreach(var st in new[]{high,low,longHold})shake.Cancel(st,gate);
                shake.Go(high,low,downstroke);
                shake.Go(low,pulse,upstroke);
                // A prolonged lift is not the first half of a shake.
                // Crossing from a high lift into a tilt is not one either.
                shake.End(high,longHold);shake.Go(longHold,shake.rest,downstroke);
                shake.End(low,shake.rest);
            }
            Reversal("Lift",stretch,.30f,.20f);
            Reversal("Tilt",angle,.205f,.15f);
            // Do not loop a second fall while the first shake is still
            // going. Require half a second back at the release position.
            var restCheck=shake.Wait("Check for quiet",.55f);
            var wait=shake.Wait("Still shaking",1f);
            shake.End(pulse,cool);shake.End(cool,wait);
            shake.Go(wait,shake.rest,Is(grabbed,false));
            shake.Go(wait,restCheck,Lt(stretch,.20f),Lt(angle,.15f));
            shake.Go(restCheck,wait,Gt(stretch,.30f));
            shake.Go(restCheck,wait,Gt(angle,.205f));
            shake.End(restCheck,shake.rest);
            To(brace,rattle,shake.Active);To(rest,rattle,shake.Active);
            Link(rattle,tumble,.085f,.86f);
            // Navigation can stop now. Let the passenger finish the airborne
            // part before returning to an upright pose. A teleport or hide
            // cuts directly to the new pose without sweeping through the hull.
            if(skeletal)foreach(var t in tumble.transitions)
            {
                if(t.destinationState==Base("Arrive",true)||t.destinationState==Base("Out of view",true))
                    t.duration=0;
                else { t.hasExitTime=true;t.exitTime=.985f; }
            }
            Link(tumble,annoyed,.14f,.985f);
            Link(annoyed,rest,.12f,.97f);
        }
        void HandHeight()
        {
            if(!skeletal)return;
            // Losing the sender resets all its coordinates to zero. Preserve
            // the last height through the withdrawal so an extended wrist
            // never jumps to the middle of the shell in a single frame.
            var sm=Layer("Hand height");
            var low=Clip("Below centre");var high=Clip("Above centre");
            Constant<Animator>(low,"",reachHeight,-.38f);
            Constant<Animator>(high,"",reachHeight,.38f);
            Motion Value(string p)=>OneD("Read "+p,p,new (float,Motion,float)[]{(-.38f,low,1),(.38f,high,1)});
            var hold=Node(sm,"Keep wrist",Value(reachHeight),0,0);
            var now=Node(sm,"Place wrist",Value(vertical),1,0);
            sm.defaultState=hold;
            Link(hold,now,0,-1,Gt(hand,.416f));
            Link(now,hold,0,-1,Lt(hand,.393f));
        }
        Motion Heights(string name,AnimationClip low,AnimationClip high,float a,float b)
        {
            if(low==high)return low;
            return OneD(name,skeletal?reachHeight:vertical,new (float,Motion,float)[]{(a,low,1),(b,high,1)});
        }
        void Touch()
        {
            var arm=new Cue(this,"Touch");
            var ready=Allowed().Concat(new[]{Is(away,false),Lt(speed,.37f)}).ToArray();
            // A visitor's hand location is available across avatars. Their
            // finger shapes are not. Distinguish a knuckle at reach, a palm
            // held below the body and a stroke over the top of the pet.
            var check=arm.Wait("Read one hand",.46f);
            var pet=arm.Wait("Stroke",.32f,1);
            var bump=arm.Wait("Knuckles",.32f,2);
            var offer=arm.Wait("Offered palm",.32f,3);
            var cool=arm.Wait("Recover",2.2f);
            var release=arm.Wait("Wait for hand to leave",1);
            var inReach=ready.Concat(new[]{Gt(hand,.395f),Lt(vertical,.375f)}).ToArray();
            arm.Go(arm.rest,check,inReach);
            arm.Cancel(check,inReach);
            foreach(var gesture in options.gestures)
                foreach(var pair in Triggers(gesture))arm.Go(check,release,pair);
            arm.End(check,offer,Lt(vertical,-.115f),Gt(vertical,-.365f),Lt(velocity,.42f));
            arm.End(check,pet,Gt(hand,.664f),Gt(vertical,.028f));
            arm.End(check,bump,Lt(hand,.665f),Gt(vertical,-.113f),Lt(vertical,.29f),Lt(velocity,.68f));
            arm.End(check,arm.rest);
            foreach(var st in new[]{pet,bump,offer})arm.End(st,cool);
            arm.End(cool,release);arm.Go(release,arm.rest,Lt(hand,.328f));
            var lean=ReplyPose("Lean into stroke",PetResponse.LeanIn,PetSoundEvent.Stroke,3);
            var low=Body(Reply(PetResponse.ReachLow));
            var high=Body(reactions.ContainsKey(PetResponse.ReachHigh)?Reply(PetResponse.ReachHigh):Reply(PetResponse.ReachLow));
            var reach=Pose("Meet one hand",Heights("Follow knuckle height",low,high,-.025f,.18f),target:3,cue:PetSoundEvent.Touch,yaw:-8);
            var inspect=ReplyPose("Test the palm",PetResponse.InspectHand,target:3);
            var carried=Pose("Sit on palm",Body(Reply(PetResponse.Held)),support:2,blend:.135f,keep:true);
            var back=Lower("Step off",false);
            ReleaseOnDisable(back,carried);
            Begin(lean,false,arm.Value(1));Begin(reach,false,arm.Value(2).Append(Gt(hand,.353f)).ToArray());Begin(inspect,false,arm.Value(3));
            To(reach,Home(),Lt(hand,.316f));
            Finish(lean);Finish(reach);
            Depart(inspect);
            To(inspect,Home(),Lt(hand,.365f));
            To(inspect,Home(),Gt(vertical,.025f));
            Link(inspect,carried,.255f,.76f);
            To(carried,back,Lt(hand,.055f));
            To(carried,back,Lt(hand,.326f),Lt(vertical,.364f));
            To(carried,back,Lt(vertical,-.42f));
            To(carried,back,Lt(range,def.At(def.followDistance)));
            if(hooks.enclosed)Glass();
        }
        State[] glassReach;
        void ProtectGlass()
        {
            // Reuse one brief, artist-supplied recovery during interruptions.
            // FX stays responsive while the hand draws back. A normal tap or
            // release plays the artist's complete movement unchanged.
            var fold=Pose("Withdraw hand",hooks.withdraw,true);
            if(options.allowGrabbing)
            {
                var brace=ac.layers[0].stateMachine.states.Single(c=>c.state.name=="Brace inside").state;
                To(fold,brace,Is(grabbed));
            }
            Link(fold,Home(true),.105f,-1,Is(show));
            foreach(var s in glassReach)
                foreach(var t in s.transitions)
                {
                    if(t.hasExitTime||glassReach.Contains(t.destinationState))continue;
                    t.destinationState=fold;
                    t.duration=.094f;
                    t.interruptionSource=TransitionInterruptionSource.None;
                }
        }
        void Glass()
        {
            var pane=new Cue(this,"Glass");
            var gate=Allowed(true).Concat(new[]{Is(away,false),Lt(speed,.38f)}).ToArray();
            var touching=Gt(hand,.485f);
            var left=Lt(hand,.422f);
            var first=pane.Wait("Touch glass",.42f,1);
            var more=pane.Wait("Another tap",.37f,1);
            var tap=pane.Wait("Single",.35f,2);
            var pair=pane.Wait("Pair",.35f,3);
            var palm=pane.Wait("Open palm",.35f,4);
            var cool=pane.Wait("Wait for reply",1.95f);
            var release=pane.Wait("Clear",1);
            pane.Go(pane.rest,first,gate.Append(touching).ToArray());
            pane.Cancel(first,gate);pane.Cancel(more,gate);
            pane.Go(first,more,left);pane.End(first,palm);
            pane.Go(more,pair,touching);pane.End(more,tap);
            foreach(var st in new[]{tap,pair,palm})pane.End(st,cool);
            pane.End(cool,release);pane.Go(release,pane.rest,left);
            var notice=Pose("Turn to glass",Inside(EnclosurePose.Rest),true,3,yaw:14);
            var answer=Pose("Tap back",Inside(EnclosurePose.Tap),true,3,PetSoundEvent.GlassTap,14);
            var twice=Pose("Two taps back",Inside(EnclosurePose.DoubleTap),true,3,PetSoundEvent.GlassDoubleTap,14);
            var hands=Heights("Match palm height",Inside(EnclosurePose.PalmLow),Inside(EnclosurePose.PalmHigh),-.084f,.153f);
            var press=Pose("Palm to glass",hands,true,3,yaw:14);
            var hold=Pose("Palm against palm",hands,true,3,yaw:14);
            if(skeletal)hold.speed=0;
            var ease=Pose("Let go of glass",hands,true,3,yaw:14);
            glassReach=new[]{answer,twice,press,hold,ease};
            Begin(notice,true,pane.Value(1));
            Depart(notice,true);
            To(notice,answer,pane.Value(2));To(notice,twice,pane.Value(3));To(notice,press,pane.Value(4));
            To(notice,Home(true),pane.Quiet);
            Finish(answer,true);Finish(twice,true);
            Depart(press,true);Depart(hold,true);
            Link(press,hold,0,.56f,touching).offset=.56f;
            Link(press,Home(true),.1f,.985f);
            Link(hold,ease,.035f,-1,left).offset=.56f;
            Finish(ease,true);
        }
    }
}
