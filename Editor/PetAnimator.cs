using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using VRC.SDK3.Dynamics.Constraint.Components;
using static Lycanworks.Pets.PetBuilder;
using Cond=UnityEditor.Animations.AnimatorCondition;
using Mode=UnityEditor.Animations.AnimatorConditionMode;
using Param=UnityEngine.AnimatorControllerParameterType;
using State=UnityEditor.Animations.AnimatorState;

namespace Lycanworks.Pets
{
    // Both playable layers read the same avatar parameters. Only Gesture writes bone transforms.
    sealed partial class PetAnimator
    {
        readonly PetCompanion def;
        readonly bool skeletal;
        readonly AnimatorController ac;
        readonly Dictionary<AnimationClip,AnimationClip> cache=new Dictionary<AnimationClip,AnimationClip>();
        readonly string range,show,stay,call,x,z;
        string intent=>def.Prefix+"Departure";
        const string speed="VelocityMagnitude", scale="ScaleFactor";
        string Ray(string k)=>def.Prefix+k+"_Hit";
        string Depth(string k)=>def.Prefix+k+"_Ratio";
        readonly List<string> joints;
        bool copyMotion=>joints?.Count>0;
        string live=>def.Prefix+"Following";
        internal PetAnimator(PetCompanion d,bool motion,List<string> links=null)
        {
            def=d; skeletal=motion;
            // These objects live only on the avatar build clone. NDMF serializes the
            // reachable graph after Modular Avatar has resolved the relative paths.
            ac=new AnimatorController{name=motion?"Movement":"Follow"};
            ac.AddLayer("Base Layer");
            range=d.Prefix+"Range";show=d.Prefix+"Show";stay=d.Prefix+"Stay";call=d.Prefix+"Call";
            x=range+"_SenderLocalPositionX";z=range+"_SenderLocalPositionZ";
            foreach(var param in new[]{show,stay,call})
                ac.AddParameter(new AnimatorControllerParameter{name=param,type=Param.Bool,defaultBool=param==show&&d.visibleByDefault});
            foreach(var p in new[]{range,x,z,range+"_SenderLocalPositionY",speed})
                ac.AddParameter(new AnimatorControllerParameter{name=p,type=Param.Float,defaultFloat=p==range?def.At(def.spawn.magnitude):0});
            ac.AddParameter(new AnimatorControllerParameter{name=scale,type=Param.Float,defaultFloat=1});
            if(d.startDelay>0)ac.AddParameter(intent,Param.Float);
            joints=links;
            if(!skeletal&&copyMotion)ac.AddParameter(live,Param.Float);
            foreach(string k in Rays)
            {
                ac.AddParameter(Ray(k),Param.Bool);
                ac.AddParameter(def.Prefix+k+"_Ratio",Param.Float);
                ac.AddParameter(def.Prefix+k+"_Distance",Param.Float);
            }
        }
        AnimationClip Body(AnimationClip clip)
        {
            if(cache.TryGetValue(clip,out var c))return c;
            c=new AnimationClip{name=clip.name,frameRate=clip.frameRate};
            CurveFitting.Copy(clip,c,def.liftOnBlend>0?BodyPath+"/Balance/Model":BodyPath);
            if(def.liftOnBlend>0)
            {
                bool moving=def.walk.Contains(clip)||def.run==clip||def.trot==clip||
                    def.intermediate.Any(k=>k.clip==clip)||
                    (interactive&&def.activities.replies.Any(r=>r.action==PetResponse.Stumble&&r.clip==clip));
                // Two counter-rotating pivots cancel exactly at every key. In a
                // crossfade, rotation takes the arc while translation takes the
                // chord. Their difference lifts the sole as the bent leg opens.
                // This follows the actual Mecanim blend, even on interruptions.
                float length=def.liftOnBlend*32;
                float angle=Mathf.Acos(1-def.liftOnBlend/length)*Mathf.Rad2Deg*(moving?1:-1);
                var axis=Vector3.forward;
                if(interactive&&reactions!=null)
                {
                    // A deep rest transfers weight across a different set of
                    // supports. Reserve a clearance arc when entering and when
                    // coming back up into the returning greeting.
                    if((clip==Reply(PetResponse.KeepWatch)&&reactions.ContainsKey(PetResponse.KeepWatch))||
                       (clip==Reply(PetResponse.LiftOff)&&reactions.ContainsKey(PetResponse.LiftOff))||
                       (clip==Reply(PetResponse.Held)&&reactions.ContainsKey(PetResponse.Held))||
                       (clip==Reply(PetResponse.Listen)&&reactions.ContainsKey(PetResponse.Listen)))
                        angle=Mathf.Abs(angle);
                    if(reactions.Any(pair=>pair.Value==clip && (pair.Key==PetResponse.Celebrate ||
                       pair.Key==PetResponse.ReachLow || pair.Key==PetResponse.ReachHigh ||
                       pair.Key==PetResponse.LeanIn || pair.Key==PetResponse.Listen ||
                       pair.Key==PetResponse.Greet || pair.Key==PetResponse.Answer)))
                        axis=Vector3.right;
                }
                var q=Quaternion.AngleAxis(angle,axis);
                var arm=Vector3.up*length;
                void Pivot(string key,Vector3 pos,Quaternion rotation)
                {
                    foreach(var i in new[]{0,1,2})
                        Constant<Transform>(c,key,"m_LocalPosition."+"xyz"[i],pos[i],clip.length);
                    foreach(var i in new[]{0,1,2,3})
                        Constant<Transform>(c,key,"m_LocalRotation."+"xyzw"[i],rotation[i],clip.length);
                }
                Pivot(BodyPath,-(q*arm),q);
                Pivot(BodyPath+"/Balance",arm,Quaternion.Inverse(q));
            }
            var config=AnimationUtility.GetAnimationClipSettings(c);
            config.loopTime=clip!=def.settle&&clip!=def.rise;
            if(interactive && (def.activities.replies.Any(r=>r.clip==clip) || def.activities.gestures.Any(g=>g.clip==clip)))
                config.loopTime=clip.isLooping;
            AnimationUtility.SetAnimationClipSettings(c,config);
            // The source is already continuous. A second continuity pass
            // would change the tangents fitted to these sampled rotations.
            cache[clip]=c;
            return c;
        }
        AnimationClip Clip(string title)=>new AnimationClip{name=title,frameRate=60};
        static void Constant<T>(AnimationClip clip,string path,string key,float value,float seconds=1f)
        {
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(T),key),
                AnimationCurve.Constant(0,seconds,value));
        }
        static void Source<T>(AnimationClip c,string path,int count,int source,float duration)
        {
            for(int i=0;i<count;i++)Constant<T>(c,path,$"Sources.source{i}.Weight",source==i?1:0,duration);
        }
        enum View { Forward, TestLeft, TestRight, LeadLeft, LeadRight, PassLeft, PassRight, RoundLeft, RoundRight, MergeLeft, MergeRight }
        float Sight => Mathf.Max(def.probeLength*LookAhead,def.spawn.magnitude+def.bodyRadius);
        AnimationClip Steering(string name,int position,float tau,int target,float turn,bool park=false,bool lockYaw=false,
            float duration=1,View view=View.Forward,int landing=-1,bool testing=false,float bend=0)
        {
            var c=Clip(name);
            if(!skeletal&&copyMotion)Constant<Animator>(c,"",live,!park&&tau>0?1:0,duration);
            Constant<VRCPositionConstraint>(c,NavPath,"FreezeToWorld",park?1:0,duration);
            Constant<VRCPositionConstraint>(c,NavPath,"SmoothingFactor",tau,duration);
            Source<VRCPositionConstraint>(c,NavPath,interactive?4:3,position,duration);
            Constant<VRCAimConstraint>(c,FacingPath,"FreezeToWorld",lockYaw?1:0,duration);
            Constant<VRCAimConstraint>(c,FacingPath,"SmoothingFactor",turn,duration);
            Source<VRCAimConstraint>(c,FacingPath,interactive?5:2,target,duration);
            if(interactive && !skeletal) Defaults(c,duration);
            // Keep the first bearing through the turn in case the inside
            // shoulder finds another lip of the same wall. Once straight,
            // sample new normals before the hand-off to normal travel.
            if(view==View.MergeLeft||view==View.MergeRight)
            {
                var release=new AnimationCurve(
                    new Keyframe(0,1,0,float.PositiveInfinity),
                    new Keyframe(duration*.81f,0,0,0),new Keyframe(duration,0));
                AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve(BearingPath,
                    typeof(VRCRotationConstraint),"FreezeToWorld"),release);
            }
            else Constant<VRCRotationConstraint>(c,BearingPath,"FreezeToWorld",view==View.Forward?0:1,duration);
            Constant<VRCAimConstraint>(c,BendPath,"SmoothingFactor",bend,duration);
            int l=0,r=0,e=0,yaw=0;
            switch(view)
            {
                case View.TestLeft: l=1;r=2;e=1;yaw=1;break;
                case View.LeadLeft: l=6;r=4;e=6;yaw=1;break;
                case View.PassLeft: l=6;r=4;e=6;yaw=3;break;
                case View.RoundLeft: l=6;e=6;yaw=5;break;
                case View.TestRight: l=2;r=1;e=2;yaw=2;break;
                case View.LeadRight: l=7;r=3;e=6;yaw=2;break;
                case View.PassRight: l=7;r=3;e=6;yaw=4;break;
                case View.RoundRight: r=3;e=6;yaw=6;break;
                case View.MergeLeft: l=6;e=6;break;
                case View.MergeRight: r=3;e=6;break;
            }
            if(landing>=0)l=e=3+landing;
            Source<VRCAimConstraint>(c,BendPath,7,yaw,duration);
            Source<VRCParentConstraint>(c,Probes+"Left",8,l,duration);
            Source<VRCParentConstraint>(c,Probes+"Right",5,r,duration);
            Source<VRCParentConstraint>(c,Probes+"Edge",7,e,duration);
            Source<VRCPositionConstraint>(c,"Home",3,Mathf.Max(0,landing),duration);
            Constant<GameObject>(c,FeetPath,"m_IsActive",testing?0:1,duration);
            return c;
        }
        AnimationClip Hold(string title,float duration,bool turn=false)
        {
            return Steering(title,1,0,0,turn?.31f:0,true,!turn,duration);
        }
        BlendTree OneD(string name,string parameter,IEnumerable<(float threshold,Motion motion,float rate)> list)
        {
            var tree=new BlendTree{name=name,blendType=BlendTreeType.Simple1D,blendParameter=parameter,useAutomaticThresholds=false};
            tree.children=list.OrderBy(k=>k.threshold).Select(k=>new ChildMotion{
                motion=k.motion,threshold=k.threshold,timeScale=k.rate,directBlendParameter=parameter
            }).ToArray();
            return tree;
        }
        // X is metres per second, Y is world metres per avatar unit. The
        // direction of this vector encodes speed in avatar units per second.
        // Put each pair of neighbours on a common line close to the origin,
        // so the blend uses their direction independent of the avatar size.
        Motion Pace(string title,IEnumerable<(float threshold,Motion motion,float rate)> samples)
        {
            var row=samples.OrderBy(k=>k.threshold).ToArray();
            var tree=new BlendTree{name=title,blendType=BlendTreeType.SimpleDirectional2D,
                blendParameter=speed,blendParameterY=scale,useAutomaticThresholds=false};
            var keys=row.Select(k=>new ChildMotion{motion=k.motion,position=new Vector2(k.threshold,1)*.035f,
                timeScale=k.rate,directBlendParameter=speed}).ToList();
            var last=keys[keys.Count-1];
            last.position=new Vector2(1,0);
            keys.Add(last);
            tree.children=keys.ToArray();
            return tree;
        }
        Motion Travel(View course=View.Forward)
        {
            // The SDK interpolates exponentially. Sample both distance and speed to approximate tau=d/v.
            // A modest distance bias closes excess space after a turn without running past the wearer.
            var samples=new List<(float,Motion,float)>();
            foreach(float requested in new[]{0,.05f,.075f,.1f,.125f,.15f,.2f,.25f,.3f,.375f,.45f,.5f,.6f,2f/3,def.walkingSpeed,.8f,.9f,1,1.125f,
                    1.25f,4f/3,1.5f,5f/3,11f/6,2,2.25f,2.5f,8f/3,2.75f,3,3.5f,4,4.5f,5,5.5f,6,7,8,10,12}.Distinct())
            {
                float v=requested==0?def.walkingSpeed:requested;
                if(course!=View.Forward)
                {
                    // The goal is always the same distance down the current
                    // tangent. Easing its yaw describes a bend at full pace.
                    bool check=course==View.TestLeft||course==View.TestRight;
                    bool lead=course==View.LeadLeft||course==View.LeadRight;
                    bool round=course==View.RoundLeft||course==View.RoundRight;
                    bool merge=course==View.MergeLeft||course==View.MergeRight;
                    float tau=GuideReach/v-.00833f;
                    float radius=Mathf.Clamp(def.probeLength*.47f,.25f,.78f);
                    float bend=Mathf.Clamp((round?1.30f:merge?1.25f:1)*radius/v,.046f,.6f);
                    float span=check?.067f:lead?.70f*def.probeLength/v:round?Mathf.Clamp(.62f/v,.245f,.4f):
                        merge?Mathf.Clamp(radius*4.2f/v,.16f,1.95f):1;
                    var c=Steering($"{course} at {v:G3}",2,Mathf.Max(.003f,tau),1,.045f,
                        duration:span,view:course,bend:bend);
                    samples.Add((requested,c,1));
                    continue;
                }
                var line=new List<(float,Motion,float)>();
                // Allow the lateral offset to settle behind the wearer
                // without slowing the first few strides on the inside.
                float run=Mathf.InverseLerp(1,4,v);
                // A pet using live steps needs room to stop with the wearer.
                float target=Mathf.Lerp(def.stopDistance,def.followDistance,copyMotion ? .58f : .985f-.052f*run);
                foreach(float d in new[]{def.stopDistance,target,Mathf.Lerp(target,def.teleportDistance,.085f),def.teleportDistance})
                {
                    // Position constraints use a discrete exponential step. A
                    // small speed error should settle to a slightly different
                    // following distance at 30/90/120 Hz, never accumulate.
                    float gain=d<target?Mathf.Lerp(.38f,.62f,run):d<def.teleportDistance?Mathf.Lerp(.29f,.49f,run):.48f;
                    float bias=requested==0?.28f*Mathf.Max(0,d-target):(d-target)*gain;
                    float tau=(d-bias)/v+(requested==0?-.00833f:.00833f);
                    line.Add((def.At(d),Steering($"Follow {v:G3} mps at {d:G3}",1,tau,0,.115f),1));
                }
                samples.Add((requested,OneD($"Distance at {v:G3}",range,line),1));
            }
            return Pace(course==View.Forward?"Match wearer speed":course.ToString(),samples);
        }
        Motion Stride(AnimationClip walk)
        {
            var speeds=new List<(float,AnimationClip)>{(def.authoredSpeed,walk)};
            if(def.trot)speeds.Add((def.trotSpeed,def.trot));
            if(def.run)speeds.Add((def.runSpeed,def.run));
            speeds.AddRange(def.intermediate.Select(g=>(g.speed,g.clip)));
            speeds.Sort((a,b)=>a.Item1.CompareTo(b.Item1));
            var samples=new SortedDictionary<float,(Motion clip,float rate)>();
            void At(float v,int i)
            {
                var src=speeds[i];
                samples[v]=(Body(src.Item2),(v==0?def.walkingSpeed:v)/src.Item1);
            }
            At(0,0);
            foreach(float v in new[]{.05f,.075f,.1f,.125f,.15f,.2f,.25f})
                At(Mathf.Min(v,def.authoredSpeed),0);
            At(Mathf.Min(.3f,def.authoredSpeed),0);
            At(Mathf.Min(.4f,def.authoredSpeed),0);
            At(Mathf.Min(.5f,def.authoredSpeed),0);
            At(Mathf.Min(.6f,def.authoredSpeed),0);
            for(int i=0;i<speeds.Count;i++)
            {
                At(speeds[i].Item1,i);
                if(i+1>=speeds.Count||def.intermediate.Length>0)continue;
                At(Mathf.Lerp(speeds[i].Item1,speeds[i+1].Item1,.39f),i);
                At(Mathf.Lerp(speeds[i].Item1,speeds[i+1].Item1,.61f),i+1);
            }
            var last=speeds.Count-1;
            At(Mathf.Max(12,speeds[last].Item1*2),last);
            // Unity interpolates the duration of neighbouring clips. Insert
            // cadence samples on either side of a change in footfall pattern.
            foreach(float v in new[]{2f/3,.8f,.9f,1,1.125f,1.25f,4f/3,1.5f,5f/3,11f/6,2,2.25f,2.5f,8f/3,2.75f,3,3.5f,4,4.5f,5,5.5f,6,7,8,10})
            {
                if(samples.ContainsKey(v))continue;
                var a=samples.Last(k=>k.Key<v).Value.clip;
                var b=samples.First(k=>k.Key>v).Value.clip;
                if(a==b)At(v,speeds.FindIndex(q=>Body(q.Item2)==a));
            }
            return Pace("Gait "+walk.name,samples.Select(k=>(k.Key,k.Value.clip,k.Value.rate)));
        }
        static Cond Is(string p,bool value=true)=>new Cond{parameter=p,mode=value?Mode.If:Mode.IfNot};
        static Cond Lt(string p,float value)=>new Cond{parameter=p,mode=Mode.Less,threshold=value};
        static Cond Gt(string p,float value)=>new Cond{parameter=p,mode=Mode.Greater,threshold=value};
        State Node(AnimatorStateMachine sm,string title,Motion clip,int col,int row,float rate=1)
        {
            var st=sm.AddState(title,new Vector3(255*col,78*row,0));
            st.motion=clip;
            st.speed=rate;
            st.writeDefaultValues=false;
            return st;
        }
        AnimatorStateTransition Link(State a,State b,float seconds,float end,params Cond[] conditions)
        {
            var t=a.AddTransition(b);
            if(b.name=="Arrive")seconds=0;
            t.hasExitTime=end>=0;
            if(t.hasExitTime)t.exitTime=end;
            t.hasFixedDuration=true;
            t.duration=skeletal?seconds:0;
            t.conditions=conditions;
            t.canTransitionToSelf=false;
            // Let new navigation decisions interrupt a pose crossfade at its destination.
            t.interruptionSource=skeletal ? TransitionInterruptionSource.Destination : TransitionInterruptionSource.None;
            t.orderedInterruption=false;
            return t;
        }
        void To(State a,State b,params Cond[] conditions)=>Link(a,b,.095f,-1,conditions);
        void End(State a,State b,float phase=1,params Cond[] conditions)=>Link(a,b,.06f,phase,conditions);
        AnimatorStateMachine Layer(string title)
        {
            var name=def.displayName+" / "+title;
            ac.AddLayer(name);
            var list=ac.layers;
            var layer=list.Last();
            layer.defaultWeight=1;
            ac.layers=list;
            return layer.stateMachine;
        }
        void LiveMotion()
        {
            var sm=Layer("VRChat motion");
            AnimationClip Blend(string name,float amount)
            {
                var clip=Clip(name);
                foreach(var path in joints)
                {
                    Constant<VRCRotationConstraint>(clip,path,"GlobalWeight",amount);
                    Constant<VRCRotationConstraint>(clip,path,"IsActive",amount);
                }
                return clip;
            }
            var off=Blend("Pet pose",0);
            var on=Blend("Wearer motion",1);
            Motion travel=on;
            var faster=def.intermediate.Select(g=>g.speed).ToList();
            if(def.trot)faster.Add(def.trotSpeed);
            if(def.run)faster.Add(def.runSpeed);
            if(faster.Count>0)
                travel=Pace("Blend into supplied gait",new (float,Motion,float)[]{
                    (0,on,1),(def.authoredSpeed,on,1),(faster.Min(),off,1)});
            var rest=Node(sm,"Rest",off,1,1);
            var follow=Node(sm,"Follow",travel,2,1);
            sm.defaultState=rest;
            foreach(var t in new[]{Link(rest,follow,0,-1,Gt(live,.5f),Is(stay,false),Is(show)),
                Link(follow,rest,0,-1,Lt(live,.5f)),Link(follow,rest,0,-1,Is(stay)),Link(follow,rest,0,-1,Is(show,false))})
            {
                t.duration=.115f;
                t.interruptionSource=TransitionInterruptionSource.Destination;
            }
        }
        void Visibility()
        {
            var sm=Layer("Visibility");
            var on=Clip("Show");var off=Clip("Hide");
            Constant<GameObject>(on,BodyPath,"m_IsActive",1);
            Constant<GameObject>(off,BodyPath,"m_IsActive",0);
            if(interactive&&peers)
            {
                Constant<GameObject>(on,HelloPath,"m_IsActive",1);
                Constant<GameObject>(off,HelloPath,"m_IsActive",0);
            }
            var visible=Node(sm,"Shown",on,1,1);
            var hidden=Node(sm,"Hidden",off,2,1);
            sm.defaultState=def.visibleByDefault?visible:hidden;
            To(visible,hidden,Is(show,false));
            To(hidden,visible,Is(show));
        }
        void Ground()
        {
            var sm=Layer("Terrain");
            State Foot(string title,int src,bool paused)
            {
                var c=Clip(title);
                string path=interactive?RestPath:FeetPath;
                Constant<VRCPositionConstraint>(c,path,"FreezeToWorld",paused?1:0);
                Source<VRCPositionConstraint>(c,path,2,src,1);
                return Node(sm,title,c,1+src,paused?2:1);
            }
            var air=Foot("Owner height",0,false);
            var land=Foot("Follow floor",1,false);
            var held=Foot("Keep height",1,true);
            sm.defaultState=air;
            To(land,held,Is(stay));
            To(air,held,Is(stay));
            To(land,air,Is(Ray("Ground"),false));
            To(air,land,Is(Ray("Ground")));
            To(held,land,Is(stay,false),Is(Ray("Ground")));
            To(held,air,Is(stay,false),Is(Ray("Ground"),false));
        }
        void Shoulders()
        {
            // Sweep the whole width, including between the centre and the
            // knuckles. The beams reach the centre half a cycle apart.
            var sm=Layer("Shoulders");
            var c=Clip("Check the centre and both shoulders");
            for(int i=0;i<2;i++)
            {
                var path=NavPath+"/Compass/Sweep "+(i==0?"L":"R");
                for(int source=0;source<2;source++)
                {
                    float a=i==source?1:0;
                    float rate=(1-2*a)*10;
                    var curve=new AnimationCurve(new Keyframe(0,a,rate,rate),
                        new Keyframe(.10f,1-a,rate,-rate),new Keyframe(.20f,a,-rate,-rate));
                    AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve(path,typeof(VRCPositionConstraint),
                        $"Sources.source{source}.Weight"),curve);
                }
            }
            var settings=AnimationUtility.GetAnimationClipSettings(c);
            settings.loopTime=true;
            AnimationUtility.SetAnimationClipSettings(c,settings);
            sm.defaultState=Node(sm,"Scan",c,1,1);
        }
        State[] Variants(AnimatorStateMachine sm,string title,AnimationClip[] source,int column,int row,Motion fx)
        {
            if(!skeletal)return new[]{Node(sm,title,fx,column,row)};
            return source.Select((c,i)=>Node(sm,title+(i==0?"":" "+(i+1)),title=="Walk"?Stride(c):(Motion)Body(c),column,row+i)).ToArray();
        }
        void Departure()
        {
            // Time the boundary crossing on its own layer so small excursions
            // never interrupt an idle, turn the head or restart a gesture.
            var sm=Layer(skeletal?"Stride delay":"Follow delay");
            var near=Clip("Inside radius");
            Constant<Animator>(near,"",intent,0,1);
            var wait=Clip("Leaving radius");
            AnimationUtility.SetEditorCurve(wait,EditorCurveBinding.FloatCurve("",typeof(Animator),intent),
                AnimationCurve.Linear(0,0,def.startDelay,1));
            var inside=Node(sm,"Close",near,0,1);
            var outside=Node(sm,"Leaving",wait,1,1);
            sm.defaultState=inside;
            Link(inside,outside,0,-1,Lt(range,def.At(def.followDistance)),Is(stay,false),Is(show),Is(call,false));
            foreach(var cancel in new[]{Gt(range,def.At(def.followDistance)),Is(stay),Is(show,false),Is(call)})
                Link(outside,inside,0,-1,cancel);
        }
        void Navigation(AnimatorStateMachine sm)
        {
            Motion Pause(string title,AnimationClip clip,bool rotate=false)=>
                skeletal?(Motion)Body(clip):Hold(title,clip.length,rotate);
            var id=def.idle[0];
            var idle=Variants(sm,"Idle",def.idle,1,2,skeletal?null:Hold("Idle",1));
            var move=Variants(sm,"Walk",def.walk,3,2,skeletal?null:Travel());
            var resting=Variants(sm,"Stay",def.stay,1,7,skeletal?null:Hold("Stay",1));
            var spots=new State[3];var place=new State[4];
            const float sensing=.065f,arrival=.09f;
            for(int i=0;i<3;i++)
            {
                spots[i]=Node(sm,i==0?"Arrive":"Check "+LandingSites[i],skeletal?Body(id):
                    Steering("Check "+LandingSites[i],1,0,0,0,true,true,sensing,landing:i,testing:true),i+1,-2);
                place[i]=Node(sm,"Land "+LandingSites[i],skeletal?Body(id):
                    Steering("Place at "+LandingSites[i],0,0,0,0,duration:arrival,landing:i),i+1,-1);
            }
            place[3]=Node(sm,"At feet",skeletal?Body(id):
                Steering("Place by feet",1,0,0,0,duration:arrival),4,-1);
            var spawn=spots[0];
            var called=Node(sm,"Called",Pause("Held call",id),0,0);
            var turnL=Node(sm,"Turn left",Pause("Turn left",def.turnLeft?def.turnLeft:def.walk[0],true),2,1);
            var turnR=Node(sm,"Turn right",Pause("Turn right",def.turnRight?def.turnRight:def.walk[0],true),2,4);
            var sit=Node(sm,"Settle",Pause("Settle",def.settle?def.settle:def.stay[0]),1,6);
            var up=Node(sm,"Rise",Pause("Rise",def.rise?def.rise:id),2,6);
            State scanL=null,scanR=null;
            var blocked=Node(sm,"Obstructed",Pause("Obstructed",id),5,5);
            var hide=Node(sm,"Out of view",Pause("Out of view",id),0,5);
            var home=idle[0];var travel=move[0];
            sm.defaultState=spawn;
            var following=Lt(range,def.At(def.followDistance));
            var close=Gt(range,def.At(def.stopDistance));
            var far=Lt(range,def.At(def.teleportDistance));
            var flank=def.Ratio*.87f;
            var clear=new[]{Is(Ray("Left"),false),Is(Ray("Right"),false)};
            float trigger=def.probeLength*2.22f/Sight;
            float broad=def.probeLength*2.71f/Sight;
            float imminent=(def.bodyRadius+def.probeLength*.28f)/Sight;
            // Without a walk clip, there are no steps to borrow at rest.
            // Let the wearer change direction before using normal recall.
            const float pause=.6f,still=.05f;
            var wait=copyMotion ? Node(sm,"Wait for steps",Pause("Wait for steps",id),2,0) : null;
            if(wait)
            {
                Common(wait);
                To(wait,home,Gt(range,def.At(def.followDistance)));
                To(wait,home,Gt(speed,still));
                Link(wait,spawn,0,pause/id.length);
            }
            if(!skeletal)Detours();
            void Common(State a)
            {
                To(a,sit,Is(stay));
                To(a,hide,Is(show,false));
                To(a,spawn,Is(call));
                To(a,spawn,far);
                if(wait&&a!=wait&&!idle.Contains(a))
                {
                    To(a,home,Lt(speed,still),Gt(range,def.At(def.followDistance)));
                    To(a,wait,Lt(speed,still));
                }
            }
            void Next(State[] variants,int i)
            {
                if(variants.Length>1)End(variants[i],variants[(i+1)%variants.Length]);
            }
            void Turn(State a,params Cond[] when)
            {
                void Choose(State b,params Cond[] trigger)=>To(a,b,when.Concat(trigger).ToArray());
                Choose(turnL,Lt(x,-flank),Lt(z,def.Ratio*1.3f));
                Choose(turnR,Gt(x, flank),Lt(z,def.Ratio*1.3f));
                Choose(turnL,Lt(x,0),Lt(z,-.015f));
                Choose(turnR,Lt(z,-.015f));
            }
            void Obstacle(State a,params Cond[] ready)
            {
                void Avoid(State next,params Cond[] when)=>To(a,next,ready.Concat(when).ToArray());
                Avoid(blocked,Is(Ray("Ground")),Is(Ray("Edge"),false));
                // The side step and the straight stride must share one clock.
                // Only FX steers the probes. Gesture keeps the feet in phase.
                if(skeletal)return;
                Avoid(scanR,Is(Ray("Left")),Lt(Depth("Left"),trigger),Is(Ray("Right"),false));
                Avoid(scanL,Is(Ray("Right")),Lt(Depth("Right"),trigger),Is(Ray("Left"),false));
                foreach(var key in new[]{"Left","Right"})
                    Avoid(def.spawn.x>=0?scanR:scanL,Is(Ray("Left")),Is(Ray("Right")),Lt(Depth(key),broad));
            }
            void ContinueIfClear(State from,State to)
            {
                To(from,to,clear.Concat(new[]{Is(Ray("Edge"))}).ToArray());
                To(from,to,clear.Concat(new[]{Is(Ray("Ground"),false)}).ToArray());
            }
            // Stay always wins, including when the owner teleports or hides the model.
            // Survey one landing per short interval. The anchor is parked and the
            // model hidden until the result has arrived. Fall back to the owner
            // if none of the three positions has both a clear path and a floor.
            for(int i=0;i<spots.Length;i++)
            {
                var a=spots[i];
                var next=i==2?place[3]:spots[i+1];
                var phase=skeletal?sensing/id.length:1;
                To(a,sit,Is(stay));
                Link(a,next,0,phase,Is(Ray("Left")),Lt(Depth("Left"),(def.spawn.magnitude+def.bodyRadius)/Sight));
                Link(a,next,0,phase,Is(Ray("Edge"),false));
                Link(a,place[i],0,phase);
            }
            foreach(var a in place)
            {
                To(a,sit,Is(stay));
                Link(a,called,0,skeletal?arrival/id.length:1,Is(call));
                Link(a,home,.04f,skeletal?arrival/id.length:1);
            }
            To(called,sit,Is(stay));
            To(called,home,Is(call,false));
            To(hide,sit,Is(stay));
            To(hide,spawn,Is(show));
            for(int i=0;i<idle.Length;i++)
            {
                var a=idle[i];Common(a);
                void Leave(params Cond[] check)
                {
                    if(wait)To(a,wait,check.Concat(new[]{Lt(speed,still)}).ToArray());
                    Turn(a,check.Concat(new[]{Lt(speed,.7f)}).ToArray());
                    // Use the latest sweep on the very first step. A narrow
                    // corner can be out of both rays on the next frame.
                    Obstacle(a,check);
                    To(a,travel,check);
                }
                if(def.startDelay>0)
                {
                    Leave(following,Gt(intent,.999f));
                    // No full wait for a wearer already pulling away.
                    Leave(Lt(range,def.At(def.followDistance+.085f)),Gt(intent,.15f));
                }
                else Leave(following);
                Next(idle,i);
            }
            foreach(var a in new[]{turnL,turnR})
            {
                Common(a);To(a,home,close);
                To(a,travel,Gt(speed,.7f));
                To(a,travel,Gt(z,.015f),Gt(x,-def.Ratio*.29f),Lt(x,def.Ratio*.29f));
                End(a,travel,1);
            }
            for(int i=0;i<move.Length;i++)
            {
                var a=move[i];Common(a);
                To(a,home,close);
                Obstacle(a);
                // Turn in place only from rest. A moving pet can round the
                // corner after the wearer has already stopped beyond it.
                Next(move,i);
            }
            void Detours()
            {
                var senseLeft=Travel(View.TestLeft);
                var senseRight=Travel(View.TestRight);
                State Survey(string name,bool port,int row)=>Node(sm,name,port?senseLeft:senseRight,4,row);
                scanL=Survey("Check left",true,1);
                scanR=Survey("Check right",false,3);
                var tryL=Survey("Try left",true,4);
                var tryR=Survey("Try right",false,0);
                var left=Node(sm,"Pass left",Travel(View.PassLeft),5,1);
                var right=Node(sm,"Pass right",Travel(View.PassRight),5,3);
                var clearL=Node(sm,"Clear left",Travel(View.RoundLeft),6,1);
                var clearR=Node(sm,"Clear right",Travel(View.RoundRight),6,3);
                var arcL=Node(sm,"Round left",clearL.motion,6,0);
                var arcR=Node(sm,"Round right",clearR.motion,6,4);
                var leadL=Node(sm,"Lead left",Travel(View.LeadLeft),5,0);
                var leadR=Node(sm,"Lead right",Travel(View.LeadRight),5,4);
                var widenL=Node(sm,"Widen left",leadL.motion,6,-1);
                var widenR=Node(sm,"Widen right",leadR.motion,6,5);
                var mergeL=Node(sm,"Merge left",Travel(View.MergeLeft),7,1);
                var mergeR=Node(sm,"Merge right",Travel(View.MergeRight),7,3);
                void Choose(State from,State destination,State alternative)
                {
                    Common(from);To(from,home,close);
                    foreach(var beam in new[]{"Left","Right"})
                        End(from,alternative,1,Is(Ray(beam)),Lt(Depth(beam),(def.bodyRadius+def.probeLength*.69f)/Sight));
                    End(from,alternative,1,Is(Ray("Ground")),Is(Ray("Edge"),false));
                    End(from,destination);
                }
                Choose(scanL,leadL,tryR);
                Choose(scanR,leadR,tryL);
                Choose(tryL,leadL,blocked);
                Choose(tryR,leadR,blocked);
                foreach(var a in new[]{leadL,leadR,widenL,widenR})
                {
                    Common(a);To(a,home,close);
                    bool port=a==leadL||a==widenL;
                    var dst=port?left:right;
                    To(a,blocked,Is(Ray("Ground")),Is(Ray("Edge"),false));
                    if(a==leadL||a==leadR)
                        foreach(var k in new[]{"Left","Right"})To(a,dst,Is(Ray(k)),Lt(Depth(k),def.probeLength*1.46f/Sight));
                    End(a,dst);
                }
                foreach(var a in new[]{left,right,clearL,clearR,arcL,arcR})
                {
                    bool port=a==left||a==clearL||a==arcL;
                    string key=port?"Left":"Right";
                    Common(a);
                    To(a,home,close);
                    if(a!=left&&a!=right)
                        To(a,port?left:right,Is(Ray(key)),Lt(Depth(key),imminent));
                    To(a,blocked,Is(Ray(key)),Lt(Depth(key),imminent));
                    To(a,blocked,Is(Ray("Ground")),Is(Ray("Edge"),false));
                    string inside=Ray(port?"Right":"Left");
                    // A sweep back toward the wearer can reveal the second
                    // face of a corner. Keep the full shoulder clear while
                    // the curved course changes direction.
                    if(a!=left&&a!=right)
                        To(a,port?widenL:widenR,Is(inside),Lt(Depth(port?"Right":"Left"),
                            (def.bodyRadius+def.probeLength*.56f)/Sight));
                    if(a==clearL||a==clearR)
                    {
                        // An isolated miss might just be the beam passing beside
                        // a narrow post. Require a complete sweep free of hits.
                        To(a,port?arcL:arcR,Is(inside));
                        End(a,port?mergeL:mergeR,1);
                    }
                    else if(a==arcL||a==arcR)
                    {
                        To(a,port?clearL:clearR,Is(inside,false));
                        // A long oblique face can keep the inside sweep
                        // occupied even while we move away from it. Start a
                        // guarded bend back as soon as we have turning room.
                        End(a,port?mergeL:mergeR,6,
                            Gt(Depth(port?"Right":"Left"),(def.bodyRadius+.49f*def.probeLength)/Sight));
                        End(a,blocked,10);
                    }
                    else
                    {
                        To(a,port?arcL:arcR,Is(inside,false));
                        End(a,spawn,3.6f);
                    }
                }
                foreach(var a in new[]{mergeL,mergeR})
                {
                    Common(a);To(a,home,close);
                    bool port=a==mergeL;
                    var ahead=port?"Left":"Right";
                    var inner=port?"Right":"Left";
                    To(a,blocked,Is(Ray("Ground")),Is(Ray("Edge"),false));
                    To(a,port?left:right,Is(Ray(ahead)),Lt(Depth(ahead),imminent));
                    To(a,port?arcL:arcR,Is(Ray(inner)),Lt(Depth(inner),imminent));
                    // The path is straight again. Transfer the guide to the
                    // wearer gradually so closing the extra gap does not
                    // cause a one-frame step in speed.
                    var resume=Link(a,travel,0,1);
                    resume.duration=.18f;
                    resume.interruptionSource=TransitionInterruptionSource.Destination;
                }
            }
            Common(blocked);
            To(blocked,home,close);
            ContinueIfClear(blocked,travel);
            End(blocked,spawn,1.25f/id.length);
            To(sit,up,Is(stay,false));
            End(sit,resting[0],def.settle?1:.01f);
            for(int i=0;i<resting.Length;i++)
            {
                To(resting[i],up,Is(stay,false));
                Next(resting,i);
            }
            To(up,sit,Is(stay));
            To(up,hide,Is(show,false));
            To(up,spawn,far);
            To(up,spawn,Is(call));
            End(up,home,def.rise?1:.01f);
        }
        internal AnimatorController Build()
        {
            var layers=ac.layers;
            layers[0].name=def.displayName+(skeletal?" / Motion":" / Follow");
            layers[0].defaultWeight=1;
            ac.layers=layers;
            Navigation(ac.layers[0].stateMachine);
            if(def.startDelay>0)Departure();
            if(!skeletal){Ground();Visibility();Shoulders();}
            if(!skeletal&&copyMotion)LiveMotion();
            EditorUtility.SetDirty(ac);
            return ac;
        }
    }
}
