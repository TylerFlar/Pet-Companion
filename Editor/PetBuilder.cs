using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using nadena.dev.modular_avatar.core;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using Object=UnityEngine.Object;
using Menu=VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu;
using Control=VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control;

namespace Lycanworks.Pets
{
    // Both the play yard and the avatar build run this same compiler on an expendable clone.
    public static partial class PetBuilder
    {
        internal const string NavPath="World/Anchor";
        internal const string FacingPath=NavPath+"/Facing";
        internal const string FeetPath=FacingPath+"/Feet";
        internal const string BodyPath=FeetPath+"/Body";
        internal const string GuidePath="World/Sensor Results/Ground/Route";
        internal const string BendPath=GuidePath+"/Course";
        internal const string BearingPath=GuidePath+"/Pass bearing";
        internal const float LookAhead=2.9f;
        internal const float GuideReach=2.5f;
        internal static readonly string[] LandingSites={"First","Second","Third"};
        internal static readonly string[] Rays={"Ground","Left","Right","Edge"};
        internal const string Probes="World/Probes/";
        static Transform Child(Transform parent,string name,Vector3 p=default)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false);
            t.localPosition=p;
            return t;
        }
        static T Constrain<T>(Transform target,params Transform[] sources) where T:VRCConstraintBase
        {
            var c=target.gameObject.AddComponent<T>();
            c.IsActive=false;
            c.RebakeOffsetsWhenUnfrozen=false;
            c.SolveInLocalSpace=false;
            c.Locked=true;
            c.GlobalWeight=1;
            for(int i=0;i<sources.Length;i++)
            {
                var s=VRCConstraintSource.CreateDefault();
                s.SourceTransform=sources[i];
                s.Weight=i==0?1:0;
                c.AddSource(s);
            }
            if(c is VRCAimConstraint aim)
            {
                aim.AffectsRotationX=aim.AffectsRotationZ=false;
                aim.AffectsRotationY=true;
                aim.AimAxis=Vector3.forward;
                aim.UpAxis=Vector3.up;
                aim.RotationOffset=Vector3.zero;
            }
            if(c is VRCPositionConstraint pos)pos.PositionOffset=Vector3.zero;
            c.IsActive=true;
            return c;
        }
        static List<string> Frame(PetCompanion spec,Transform root,Animator live)
        {
            var home=Child(root,"Home",new Vector3(spec.spawn.x,0,spec.spawn.y));
            // Isolate the integrator from motion inherited from the wearer.
            // Otherwise the pet inherits one complete stride before smoothing.
            var world=Child(root,"World");
            var frame=Constrain<VRCParentConstraint>(world,root);
            frame.FreezeToWorld=true;
            var anchor=Child(world,"Anchor",home.localPosition);
            var compass=Child(anchor,"Compass");
            var heading=Child(anchor,"Facing");
            var feet=Child(heading,"Feet");
            var hits=Child(world,"Sensor Results");
            var gauge=Child(root,"Range Scale");
            var elevation=Vector3.up*spec.obstacleHeight;
            float reach=spec.probeLength, radius=spec.bodyRadius;
            Transform Ray(Transform pivot,string key,Vector3 offset,Vector3 dir,float len)
            {
                var origin=Child(pivot,key,offset);
                var dst=Child(hits,key,home.localPosition+offset+dir.normalized*len);
                var ray=origin.gameObject.AddComponent<VRCRaycast>();
                ray.RootTransform=origin;
                ray.RaycastDirection=dir.normalized;
                ray.Distance=len;
                ray.ApplyTransformScale=true;
                ray.RaycastCollisionMode=VRCRaycast.CollisionMode.HitWorlds;
                ray.BehaviorOnMiss=VRCRaycast.MissBehavior.SnapToEnd;
                ray.ResultTransform=dst;
                ray.ApplyRotation=key=="Left"||key=="Right";
                ray.AlignmentAxis=Vector3.back;
                ray.Parameter=spec.Prefix+key;
                return dst;
            }
            // One downward ray always measures the actual supporting surface.
            // The other three change aim for a straight, a detour or a recall.
            float y=Mathf.Max(.5f,spec.obstacleHeight*1.7f);
            float lead=Mathf.Min(reach*.86f,radius+.36f);
            var floor=Ray(anchor,"Ground",Vector3.up*y,Vector3.down,y+1.4f);
            // The last floor sample is independent of the current constraint
            // pass. A steer target under Anchor would introduce a cycle.
            // Preserve wearer height if there is no floor under the sample.
            var route=Child(floor,"Route");
            var along=Constrain<VRCPositionConstraint>(route,root);
            along.AffectsPositionX=along.AffectsPositionZ=false;
            var pass=Child(route,"Pass bearing");
            var course=Child(route,"Course");
            var probes=Child(world,"Probes");
            var center=Child(compass,"Centre",elevation);
            var insideL=Child(compass,"Shoulder L",elevation+Vector3.left*radius);
            var insideR=Child(compass,"Shoulder R",elevation+Vector3.right*radius);
            var sweepL=Child(compass,"Sweep L",insideL.localPosition);
            var sweepR=Child(compass,"Sweep R",insideR.localPosition);
            Constrain<VRCPositionConstraint>(sweepL,insideL,center);
            Constrain<VRCPositionConstraint>(sweepR,insideR,center);
            // Keep a chosen passing line fixed until the inside shoulder clears.
            var L=Quaternion.Euler(0,-90,0)*Vector3.forward;
            var R=Quaternion.Euler(0,90,0)*Vector3.forward;
            var port=Child(pass,"Port",elevation);
            var starboard=Child(pass,"Starboard",elevation);
            port.localRotation=Quaternion.LookRotation(L);
            starboard.localRotation=Quaternion.LookRotation(R);
            var checkPort=Child(pass,"Check port",elevation+Vector3.forward*radius);
            var checkStarboard=Child(pass,"Check starboard",elevation+Vector3.forward*radius);
            checkPort.localRotation=port.localRotation;
            checkStarboard.localRotation=starboard.localRotation;
            Transform Way(string label,float angle)=>Child(pass,label,Quaternion.Euler(0,angle,0)*Vector3.forward*GuideReach);
            Constrain<VRCAimConstraint>(course,root,Way("Lead left",-78),Way("Lead right",78),
                Way("Skirt left",-94),Way("Skirt right",94),Way("Round left",5),Way("Round right",-5));
            var guide=Child(course,"Aim ahead",Vector3.forward*GuideReach);
            var guideDrop=Child(course,"Drop",Vector3.up*y+Vector3.forward*lead);
            var guideRay=Child(course,"Path",elevation);
            // While passing, look for the end of the actual wall. The line
            // back to the wearer can still cut across half the obstacle.
            Transform Rim(string name,int side)
            {
                var beam=Child(pass,name,elevation+Vector3.right*(side*radius*.64f));
                beam.localRotation=Quaternion.Euler(0,side*7,0);
                return beam;
            }
            var rimL=Rim("Inner edge L",-1);
            var rimR=Rim("Inner edge R",1);
            var lip=Child(compass,"Ahead",Vector3.up*y+Vector3.forward*lead);
            var lipL=Child(pass,"Ledge L",Vector3.up*y+L*lead);
            var lipR=Child(pass,"Ledge R",Vector3.up*y+R*lead);
            var landing=Child(root,"Recall");
            var destinations=new Transform[LandingSites.Length];
            var lines=new List<Transform>{sweepL,port,checkStarboard};
            var drops=new List<Transform>{lip,lipL,lipR};
            for(int i=0;i<destinations.Length;i++)
            {
                var point=Quaternion.Euler(0,120*i,0)*home.localPosition;
                var key=LandingSites[i];
                destinations[i]=Child(landing,key,point);
                var line=Child(landing,"Path "+key,elevation);
                line.localRotation=Quaternion.LookRotation(point);
                lines.Add(line);
                drops.Add(Child(landing,"Ground "+key,point+Vector3.up*y));
            }
            Constrain<VRCPositionConstraint>(home,destinations);
            float sight=Mathf.Max(reach*LookAhead,spec.spawn.magnitude+radius);
            lines.Add(guideRay);
            lines.Add(rimL);
            drops.Add(guideDrop);
            var left=Ray(probes,"Left",Vector3.zero,Vector3.forward,sight);
            var right=Ray(probes,"Right",Vector3.zero,Vector3.forward,sight);
            Ray(probes,"Edge",Vector3.zero,Vector3.down,y+spec.stepDown);
            Constrain<VRCParentConstraint>(probes.Find("Left"),lines.ToArray());
            Constrain<VRCParentConstraint>(probes.Find("Right"),sweepR,starboard,checkPort,guideRay,rimR);
            Constrain<VRCParentConstraint>(probes.Find("Edge"),drops.ToArray());
            Constrain<VRCPositionConstraint>(anchor,home,root,guide);
            Constrain<VRCAimConstraint>(compass,root);
            var forward=Child(route,"Owner line");
            Constrain<VRCAimConstraint>(forward,root);
            var surface=Constrain<VRCRotationConstraint>(pass,left,right,forward);
            surface.AffectsRotationX=surface.AffectsRotationZ=false;
            for(int i=0;i<3;i++)
            {
                var sample=surface.GetSource(i);
                // Two beams can land on perpendicular faces. Their normals
                // should trim the passing line without pointing it straight
                // into the nearer lip of a recess.
                sample.Weight=i<2?.05f:.90f;
                surface.SetSource(i,sample);
            }
            Constrain<VRCAimConstraint>(heading,root,guide);
            var support=spec.activities?.enabled==true?Child(anchor,"Rest"):feet;
            var ground=Constrain<VRCPositionConstraint>(support,anchor,floor);
            ground.AffectsPositionX=ground.AffectsPositionZ=false;
            ground.AffectsPositionY=true;
            // Compress distance before the contact. A 1 m sensor can now represent the entire recall range.
            var dist=Constrain<VRCPositionConstraint>(gauge,anchor,root);
            var a=dist.GetSource(0);a.Weight=1-spec.Ratio;dist.SetSource(0,a);
            var b=dist.GetSource(1);b.Weight=spec.Ratio;dist.SetSource(1,b);
            string tag=spec.Prefix+"Origin";
            var tx=gauge.gameObject.AddComponent<VRCContactSender>();
            tx.radius=PetCompanion.SenderSize;
            tx.collisionTags=new List<string>{tag};
            var rx=heading.gameObject.AddComponent<VRCContactReceiver>();
            rx.radius=1;
            rx.collisionTags=new List<string>{tag};
            rx.allowSelf=true;
            rx.allowOthers=false;
            rx.localOnly=false;
            rx.minVelocity=0;
            rx.receiverType=ContactReceiver.ReceiverType.Proximity;
            rx.advancedParameters=ContactReceiver.AdvancedParameter.SenderLocalPosition;
            rx.parameter=spec.Prefix+"Range";
            var gate=spec.liftOnBlend>0?Child(feet,"Body"):null;
            var frameParent=gate?Child(gate,"Balance"):feet;
            var body=spec.gameObject;
            body.transform.SetParent(frameParent,false);
            body.transform.localPosition=Vector3.up*spec.height;
            body.name=gate?"Model":"Body";
            var links=live?HumanStride.Connect(root,live):null;
            foreach(var sub in body.GetComponentsInChildren<Animator>(true))Object.DestroyImmediate(sub);
            foreach(var sub in body.GetComponentsInChildren<Animation>(true))Object.DestroyImmediate(sub);
            spec.idle[0].SampleAnimation(body,0);
            if(links!=null)foreach(string path in links)
            {
                var joint=root.Find(path);
                var c=joint.GetComponent<VRCRotationConstraint>();
                c.RotationAtRest=joint.localEulerAngles;
            }
            if(spec.material)body.GetComponentInChildren<Renderer>(true).sharedMaterial=spec.material;
            foreach(var smr in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var bounds=smr.localBounds;
                bounds.Expand(spec.bodyRadius*.92f);
                smr.localBounds=bounds;
            }
            (gate?gate.gameObject:body).SetActive(spec.visibleByDefault);
            return links;
        }
        internal static Menu NewMenu(string title)
        {
            var menu=ScriptableObject.CreateInstance<Menu>();
            menu.name=title;
            menu.controls=new List<Control>();
            return menu;
        }

        static void ControlFor(PetCompanion s,GameObject root,Menu page,string name,bool initial=false,bool saved=false,bool button=false)
        {
            string id=s.Prefix+name;
            root.GetComponent<ModularAvatarParameters>().parameters.Add(new ParameterConfig {
                nameOrPrefix=id,remapTo="",syncType=ParameterSyncType.Bool,
                hasExplicitDefaultValue=true,defaultValue=initial?1:0,saved=saved,
                localOnly=false,bitWidth=1
            });
            page.controls.Add(new Control{
                name=name,type=button?Control.ControlType.Button:Control.ControlType.Toggle,
                parameter=new Control.Parameter{name=id},value=1
            });
        }
        static Menu Controls(PetCompanion s, GameObject root, Menu pets)
        {
            var par=root.AddComponent<ModularAvatarParameters>();
            par.parameters=new List<ParameterConfig>();
            void Sub(Menu parent,string title,Menu child)
            {
                parent.controls.Add(new Control{name=title,type=Control.ControlType.SubMenu,subMenu=child});
            }
            var page=NewMenu("Controls");
            ControlFor(s,root,page,"Show",s.visibleByDefault,true);
            ControlFor(s,root,page,"Stay");
            ControlFor(s,root,page,"Call",button:true);
            if(s.extras)Sub(page,"Options",s.extras);
            // One installer on the first active attachment owns the avatar's Pets page.
            if(pets.controls.Count==0)
            {
                var main=NewMenu("Menu");
                Sub(main,"Pets",pets);
                root.AddComponent<ModularAvatarMenuInstaller>().menuToAppend=main;
            }
            Sub(pets,s.displayName,page);
            return page;
        }
        static void Merge(GameObject root,AnimatorController controller,VRCAvatarDescriptor.AnimLayerType layer)
        {
            var m=root.AddComponent<ModularAvatarMergeAnimator>();
            m.animator=controller;
            m.layerType=layer;
            m.pathMode=MergeAnimatorPathMode.Relative;
            m.matchAvatarWriteDefaults=true;
            m.deleteAttachedAnimator=false;
        }
        // Used on the build clone only. A public preview always makes a copy first.
        internal static GameObject Assemble(PetCompanion settings,bool controlsOnly,Menu pets=null)
        {
            if(EditorUtility.IsPersistent(settings))throw new InvalidOperationException("Cannot process a source asset in place.");
            var root=new GameObject(settings.name);
            var model=settings.gameObject;
            root.transform.SetParent(model.transform.parent,false);
            root.transform.SetSiblingIndex(model.transform.GetSiblingIndex());
            try
            {
                var controls=Controls(settings,root,pets?pets:NewMenu("Pets"));
                using(var motion=new PetMotion(settings))
                {
                    PetAnimator fx=null, gesture=null;
                    if(!controlsOnly)
                    {
                        motion.Resolve();
                        var links=Frame(settings,root.transform,motion.LiveSource);
                        fx=new PetAnimator(settings,false,links);
                        gesture=new PetAnimator(settings,true,links);
                        Merge(root,fx.Build(),VRCAvatarDescriptor.AnimLayerType.FX);
                        Merge(root,gesture.Build(),VRCAvatarDescriptor.AnimLayerType.Gesture);
                    }
                    foreach(var feature in settings.features)
                        feature.Install(settings,root,controls,controlsOnly);
                    bool active=settings.activities?.enabled==true;
                    bool audio=HasSounds(settings);
                    if(active && settings.activities.reactionsToggle)
                        ControlFor(settings,root,controls,"Reactions",true,true);
                    if(audio && settings.sounds.muteToggle)
                        ControlFor(settings,root,controls,"Mute",saved:true);
                    if(!controlsOnly && audio)
                    {
                        Speaker(settings,root.transform);
                        fx.AudioGate();
                        gesture.IdleSounds();
                    }
                    if(!controlsOnly && active)
                        Activities(settings,root,fx,gesture);
                }
                if(controlsOnly)Object.DestroyImmediate(model);
                else Object.DestroyImmediate(settings);
                return root;
            }
            catch
            {
                Object.DestroyImmediate(root);
                throw;
            }
        }

        // Developer preview and regression tests only. No output asset is written.
        public static GameObject Preview(GameObject source,Transform parent=null)
        {
            var settings=source?source.GetComponent<PetCompanion>():null;
            if(!settings)throw new ArgumentException("Choose a model with Pet Companion.");
            PetChecks.Settings(settings);
            var clone=Object.Instantiate(source,parent,false);
            clone.name=source.name;
            try { return Assemble(clone.GetComponent<PetCompanion>(),false); }
            catch
            {
                if(clone)Object.DestroyImmediate(clone);
                throw;
            }
        }
    }
}
