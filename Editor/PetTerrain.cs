using UnityEngine;
using UnityEditor;
using VRC.SDK3.Dynamics.Constraint.Components;
using static Lycanworks.Pets.PetBuilder;
using Param=UnityEngine.AnimatorControllerParameterType;
using State=UnityEditor.Animations.AnimatorState;

namespace Lycanworks.Pets
{
    sealed partial class PetAnimator
    {
        void Ground()
        {
            var sm=Layer("Terrain");
            State Foot(string title,int src,bool paused)
            {
                var c=Clip(title);
                string path=interactive?RestPath:FeetPath;
                Constant<VRCPositionConstraint>(c,path,"FreezeToWorld",paused?1:0);
                Source<VRCPositionConstraint>(c,path,2,src,1);
                Source<VRCPositionConstraint>(c,NavPath+"/Compass",2,src,1);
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
        // Turning around or appearing partway down a staircase can put the
        // end of the probe several steps below the feet. Walk the sensor out
        // again from the pet, holding a real drop until the entire span clears.
        void GroundAhead()
        {
            ac.AddParameter(footing,Param.Float);
            var ahead=Layer(skeletal?"Stride footing":"Ground ahead");
            const string path=NavPath+"/Compass/Ahead";
            const float sweep=.24f;
            State Lip(string title,int index)
            {
                var c=Clip(title);
                Constant<Animator>(c,"",footing,index==2?1:0,sweep);
                if(!skeletal)
                {
                    Source<VRCPositionConstraint>(c,path,2,index==0?0:1,sweep);
                    if(index!=1)Source<VRCPositionConstraint>(c,path+"/Drop",2,index/2,sweep);
                    else for(int i=0;i<2;i++)
                        AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve(path+"/Drop",
                            typeof(VRCPositionConstraint),$"Sources.source{i}.Weight"),AnimationCurve.Linear(0,1-i,sweep,i));
                }
                return Node(ahead,title,c,1+index,1);
            }
            var reset=Lip("Measure from feet",0);
            var probe=Lip("Trace the slope",1);
            var step=Lip("Follow next tread",2);
            ahead.defaultState=reset;
            Link(reset,probe,0,-1,Is(Ray("Edge")));
            Link(probe,reset,0,-1,Is(Ray("Edge"),false));
            Link(probe,step,0,1,Is(Ray("Edge")));
            Link(step,reset,0,-1,Is(Ray("Edge"),false));
        }
        // The tread ray starts at the previous shoulder hit. Keep that
        // distance for one evaluation, including single-frame hits on posts.
        void SampleShoulder(string side)
        {
            var sm=Layer(side+" distance");
            string key=Sample(side);
            ac.AddParameter(new AnimatorControllerParameter{name=key,type=Param.Float,defaultFloat=1});
            Motion At(float amount)
            {
                var c=Clip(key+amount);
                Constant<Animator>(c,"",key,amount);
                return c;
            }
            var read=OneD(key,Depth(side),new[]{(0f,At(0),1f),(1f,At(1),1f)});
            sm.defaultState=Node(sm,"Distance",read,1,1);
        }
        void Shoulders()
        {
            // Sweep the whole width, including between the centre and the
            // knuckles. The beams reach the centre half a cycle apart.
            var sm=Layer("Shoulders");
            // Keep the normal sweep until a walkable step comes close. Moving
            // it back at the limit of sight can make that same step disappear.
            var c=Clip("Check the centre and both shoulders");
            var feet=Clip("Follow the riser");
            for(int i=0;i<2;i++)
            {
                var path=NavPath+"/Compass/Sweep "+(i==0?"L":"R");
                Constant<VRCPositionConstraint>(c,path,"Sources.source2.Weight",0,.2f);
                Source<VRCPositionConstraint>(feet,path,3,2,.1f);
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
            var scan=Node(sm,"Scan",c,1,1);
            var step=Node(sm,"Climb",feet,2,1);
            sm.defaultState=scan;
            foreach(var side in new[]{"Left","Right"})
                To(scan,step,Is(Ray("Tread"+side)),Lt(Sample(side),.60f));
            To(step,scan,Is(Ray("Left"),false),Is(Ray("Right"),false));
            To(step,scan,NoTread("Left"),NoTread("Right"));
        }
        // Avatar scaling changes the body radius and stride, but a staircase
        // in the world is still the same height. Only adjust sensor origins.
        void WorldHeights(Transform root)
        {
            const string inverse="ScaleFactorInverse";
            ac.AddParameter(new AnimatorControllerParameter{name=inverse,type=Param.Float,defaultFloat=1});
            var sm=Layer("Step heights");
            const string aim=NavPath+"/Compass/";
            Motion Position(float factor)
            {
                var c=Clip("Step heights "+factor);
                void Scale(string path,bool depth=false)
                {
                    var p=root.Find(path).localPosition;
                    // Unity evaluates local position as a vector. A Y-only
                    // binding can zero X and Z, collapsing both shoulders onto
                    // the centre line and moving the landing checks to the root.
                    p.y*=factor;
                    if(depth)p.z*=factor;
                    for(int i=0;i<3;i++)
                        Constant<Transform>(c,path,"m_LocalPosition."+"xyz"[i],p[i]);
                }
                foreach(var name in new[]{"Ground","Ahead/Drop","Centre","Shoulder L","Shoulder R"})
                    Scale(aim+name);
                Scale(aim+"Step",true);
                Scale(BendPath+"/Drop");
                Scale(BearingPath+"/Ledge L");
                Scale(BearingPath+"/Ledge R");
                foreach(var site in LandingSites)Scale("Recall/Ground "+site);
                // Tread origins are relative to the preceding low hit.
                foreach(var side in new[]{"Left","Right"})
                {
                    Scale(Probes+side+"/Contact/Tread"+side,true);
                }
                return c;
            }
            var blend=OneD("World heights",inverse,new[]{(.1f,Position(.1f),1f),(1f,Position(1),1f),(10f,Position(10),1f)});
            sm.defaultState=Node(sm,"World heights",blend,1,1);
        }
    }
}
