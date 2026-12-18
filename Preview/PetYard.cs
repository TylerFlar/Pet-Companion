// Local Play Mode workbench for Pet Companion.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;
using UnityEngine.SceneManagement;
using UnityEditor.Animations;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;
using Object=UnityEngine.Object;

namespace Lycanworks.Pets.Lab
{
    // Both playable layers come from the same build pass. Only the wearer’s root,
    // velocity and expressions come from the preview. The SDK runs the pet.
    internal sealed class PetYard : IDisposable
    {
        public Transform Owner {get;private set;}
        public Transform Anchor {get;private set;}
        public Transform Feet {get;private set;}
        public Transform Visible {get;private set;}
        public readonly RenderTexture output;
        public bool wall=true;
        public bool trails;
        public readonly Dictionary<string,bool> options=new Dictionary<string,bool>();
        readonly float radius,half;
        public bool follow=true;
        public float angle=31, pitch=31, zoom=1;
        public float distance=>Vector3.Distance(Anchor.position,Owner.position);
        public float actualSpeed {get;private set;}
        public string phase {get;private set;}
        public bool first;
        readonly Camera cam;
        readonly GameObject barrier;
        readonly GameObject root;
        readonly Animator animator;
        readonly AnimatorController controller;
        readonly string prefix;
        readonly List<Object> allocated=new List<Object>();
        readonly Trace wearerTrail,petTrail;
        // Fixed spacing keeps the curves comparable as frame rate changes.
        // A warp, a hidden pet or a disabled trail starts a fresh line.
        sealed class Trace
        {
            readonly LineRenderer line;
            readonly List<Vector3> points=new List<Vector3>(128);
            public Trace(GameObject node,Material material,float width)
            {
                line=node.AddComponent<LineRenderer>();
                line.sharedMaterial=material;
                line.useWorldSpace=true;
                line.alignment=LineAlignment.TransformZ;
                node.transform.rotation=Quaternion.Euler(90,0,0);
                line.shadowCastingMode=ShadowCastingMode.Off;
                line.widthMultiplier=width;
                line.widthCurve=new AnimationCurve(new Keyframe(0,0),new Keyframe(.35f,.84f),new Keyframe(1,1));
                line.numCornerVertices=3;
                line.numCapVertices=4;
                line.positionCount=0;
            }
            public void Record(Vector3 point,bool show)
            {
                line.enabled=show;
                if(!show){points.Clear();line.positionCount=0;return;}
                point.y=.004f;
                if(points.Count>0&&(point-points[points.Count-1]).sqrMagnitude>.45f)points.Clear();
                if(points.Count==0||(point-points[points.Count-1]).sqrMagnitude>.0016f)
                {
                    points.Add(point);
                    float length=0;
                    for(int i=points.Count-1;i>0;i--)
                    {
                        length+=Vector3.Distance(points[i],points[i-1]);
                        if(length>4.75f){points.RemoveRange(0,i);break;}
                    }
                }
                line.positionCount=points.Count+1;
                for(int i=0;i<points.Count;i++)line.SetPosition(i,points[i]);
                line.SetPosition(points.Count,point);
            }
        }
        Vector3 previous,focus;
        float span;
        readonly Scene scene,prior;
        public static bool Fits(GameObject pet)
        {
            return pet && pet.GetComponent<PetCompanion>();
        }
        T Own<T>(T obj) where T:Object {allocated.Add(obj);return obj;}
        Material Paint(Color color,float smooth=.12f)
        {
            var m=Own(new Material(Shader.Find("Standard")));
            m.color=color;
            m.SetFloat("_Glossiness",smooth);
            return m;
        }
        GameObject Node(string name,Transform parent,Vector3 p)
        {
            var go=new GameObject(name);
            go.transform.SetParent(parent,false);
            go.transform.localPosition=p;
            return go;
        }
        GameObject Block(string title,Transform parent,Vector3 p,Vector3 size,Material surface,bool solid=true)
        {
            var block=GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name=title;
            block.transform.SetParent(parent,false);
            block.transform.localPosition=p;
            block.transform.localScale=size;
            block.GetComponent<Renderer>().sharedMaterial=surface;
            if(!solid)Object.DestroyImmediate(block.GetComponent<Collider>());
            return block;
        }
        void WearerMark()
        {
            var m=Paint(new Color(.08f,.62f,.64f));
            var pale=Paint(new Color(.79f,.99f,1f));
            var holder=Node("Player",Owner,Vector3.up*.008f);
            var ring=holder.AddComponent<LineRenderer>();
            ring.loop=true;
            ring.useWorldSpace=false;
            ring.alignment=LineAlignment.TransformZ;
            ring.transform.localRotation=Quaternion.Euler(90,0,0);
            ring.positionCount=64;
            ring.widthMultiplier=.042f;
            ring.sharedMaterial=m;
            ring.shadowCastingMode=ShadowCastingMode.Off;
            for(int i=0;i<64;i++)
            {
                float a=i*Mathf.PI/32;
                ring.SetPosition(i,new Vector3(Mathf.Sin(a),Mathf.Cos(a),0)*.21f);
            }
            for(int sign=-1;sign<=1;sign+=2)
            {
                var pin=Block("Direction",Owner,new Vector3(.04f*sign,.014f,.04f),
                    new Vector3(.031f,.014f,.13f),pale,false);
                pin.transform.localRotation=Quaternion.Euler(0,-sign*41,0);
            }
            var baseDisk=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            baseDisk.name="Footprint";
            Object.DestroyImmediate(baseDisk.GetComponent<Collider>());
            baseDisk.transform.SetParent(Owner,false);
            baseDisk.transform.localScale=new Vector3(.35f,.005f,.35f);
            baseDisk.transform.localPosition=Vector3.up*.003f;
            baseDisk.GetComponent<Renderer>().sharedMaterial=Paint(new Color(.04f,.29f,.37f));
        }
        void Ground()
        {
            var map=Own(new Texture2D(512,512,TextureFormat.RGBA32,true));
            var pixels=new Color32[512*512];
            for(int v=0;v<512;v++)for(int u=0;u<512;u++)
            {
                byte b=(byte)(u<3||v<3?213:u%128<2||v%128<2?244:255);
                pixels[u+512*v]=new Color32(b,b,b,255);
            }
            map.SetPixels32(pixels);
            map.Apply(true,true);
            map.anisoLevel=8;map.filterMode=FilterMode.Trilinear;map.wrapMode=TextureWrapMode.Repeat;
            var mat=Paint(new Color(.45f,.50f,.60f),.05f);
            mat.mainTexture=map;mat.mainTextureScale=new Vector2(200,200);
            Block("Metre grid",root.transform,new Vector3(0,-.1f,0),new Vector3(200,.2f,200),mat);
        }
        public PetYard(GameObject prefab,int width=1280)
        {
            if(!Application.isPlaying||!Fits(prefab))throw new ArgumentException("Pick a model with Pet Companion.");
            prior=SceneManager.GetActiveScene();
            scene=SceneManager.CreateScene("Pet preview "+Guid.NewGuid().ToString("N").Substring(0,6));
            SceneManager.SetActiveScene(scene);
            root=new GameObject("Pet preview");
            root.SetActive(false);
            cam=Node("View",root.transform,Vector3.zero).AddComponent<Camera>();
            cam.enabled=false;cam.nearClipPlane=.024f;cam.farClipPlane=80;cam.fieldOfView=32;
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.63f,.71f,.81f);
            cam.allowHDR=false;
            output=Own(new RenderTexture(width,width*9/16,24,RenderTextureFormat.ARGB32){antiAliasing=4});
            cam.targetTexture=output;
            var sun=Node("Sun",root.transform,Vector3.zero).AddComponent<Light>();
            sun.type=LightType.Directional;
            sun.transform.rotation=Quaternion.Euler(47,226,0);
            sun.intensity=1.03f;
            sun.color=new Color(1,.933f,.856f);
            sun.shadows=LightShadows.Soft;
            sun.shadowStrength=.45f;
            sun.shadowBias=.006f;
            sun.shadowNormalBias=.06f;
            sun.shadowNearPlane=.03f;
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.70f,.74f,.86f);
            RenderSettings.sun=sun;
            Ground();
            barrier=Node("Detour",root.transform,new Vector3(0,0,2.25f));
            Block("Wall",barrier.transform,new Vector3(0,.274f,0),new Vector3(1.5f,.548f,.19f),
                Paint(new Color(.25f,.33f,.435f)));
            Block("Lip",barrier.transform,new Vector3(0,.541f,0),new Vector3(1.501f,.022f,.191f),
                Paint(new Color(.60f,.72f,.84f)),false);
            var player=PetBuilder.Preview(prefab,root.transform);
            var merges=player.GetComponents<ModularAvatarMergeAnimator>();
            AnimatorController Layer(VRCAvatarDescriptor.AnimLayerType t)=>
                (AnimatorController)merges.Single(m=>m.layerType==t).animator;
            var fx=Layer(VRCAvatarDescriptor.AnimLayerType.FX);
            var motion=Layer(VRCAvatarDescriptor.AnimLayerType.Gesture);
            // In the client these are separate playables. Preserve inputs
            // private to either controller when testing them in one Animator.
            var parameters=fx.parameters.Concat(motion.parameters).GroupBy(p=>p.name).ToArray();
            foreach(var group in parameters)
                if(group.Any(p=>p.type!=group.First().type))
                    throw new InvalidOperationException("Conflicting FX and Gesture types for "+group.Key);
            controller=Own(new AnimatorController{name="Local pet preview",parameters=parameters.Select(g=>g.First()).ToArray()});
            controller.layers=fx.layers.Concat(motion.layers).ToArray();
            prefix=fx.parameters.Single(p=>p.name.EndsWith("_Show")).name;
            prefix=prefix.Substring(0,prefix.Length-4);
            var config=player.GetComponent<ModularAvatarParameters>();
            if(config)foreach(var p in config.parameters)
            {
                if(p.syncType!=ParameterSyncType.Bool||!p.nameOrPrefix.StartsWith(prefix))continue;
                var key=p.nameOrPrefix.Substring(prefix.Length);
                if(key=="Stay"||key=="Call"||key=="Show")continue;
                if(fx.parameters.Any(q=>q.name==p.nameOrPrefix))
                    options[key]=p.defaultValue>.5f;
            }
            player.name="Wearer";
            player.SetActive(true);
            Owner=player.transform;
            foreach(var c in player.GetComponents<Component>().Where(t=>t.GetType().Namespace=="nadena.dev.modular_avatar.core").ToArray())
                Object.DestroyImmediate(c);
            animator=player.AddComponent<Animator>();
            animator.runtimeAnimatorController=controller;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            player.AddComponent<VRCAvatarDescriptor>();
            Anchor=Owner.Find("World/Anchor");
            Feet=Anchor.Find("Facing/Feet");
            Visible=Feet.Find("Body");
            var side=Anchor.Find("Compass/Shoulder R");
            radius=side?Mathf.Max(.39f,side.localPosition.x):.39f;
            half=Mathf.Max(.213f,radius*.72f);
            WearerMark();
            wearerTrail=new Trace(Node("Wearer trail",root.transform,Vector3.zero),Paint(new Color(.11f,.72f,.75f)),.025f);
            petTrail=new Trace(Node("Pet trail",root.transform,Vector3.zero),Paint(new Color(1f,.70f,.29f)),.038f);
            root.SetActive(true);
            Physics.SyncTransforms();
            previous=Anchor.position;
            first=true;
        }
        public Vector3 Forward=>Quaternion.Euler(0,angle,0)*Vector3.forward;
        public void Move(Vector3 velocity,float dt,bool show,bool stay,bool call,Vector3 warp)
        {
            barrier.SetActive(wall);
            if(velocity.sqrMagnitude>.0001f)
                Owner.rotation=Quaternion.RotateTowards(Owner.rotation,Quaternion.LookRotation(velocity),dt*510);
            Owner.position+=velocity*dt+warp;
            animator.SetFloat("ScaleFactor",1);
            animator.SetFloat("VelocityMagnitude",velocity.magnitude);
            animator.SetBool(prefix+"Show",show);
            animator.SetBool(prefix+"Stay",stay);
            animator.SetBool(prefix+"Call",call);
            foreach(var pair in options)animator.SetBool(prefix+pair.Key,pair.Value);
        }
        public void Draw(float dt)
        {
            var state=animator.GetCurrentAnimatorStateInfo(0);
            phase=controller.layers[0].stateMachine.states.FirstOrDefault(x=>Animator.StringToHash(x.state.name)==state.shortNameHash).state?.name??"";
            actualSpeed=Vector3.Distance(previous,Anchor.position)/Mathf.Max(dt,.001f);
            previous=Anchor.position;
            var view=Quaternion.Euler(pitch,angle,0);
            bool wide=follow&&distance<10;
            wearerTrail.Record(Owner.position,trails&&wide);
            petTrail.Record(Feet.position,trails&&wide&&Visible.gameObject.activeInHierarchy);
            Vector3 subject=Feet.position+Vector3.up*half;
            Vector3 target=wide?Vector3.Lerp(subject,Owner.position,.442f):subject;
            float size=wide?Mathf.Clamp(1.58f+distance*.72f,2.35f,8f):1.66f;
            if(first||(target-focus).sqrMagnitude>16){focus=target;span=size;first=false;}
            float k=1-Mathf.Exp(-dt*(wide?11:18));
            focus=Vector3.Lerp(focus,target,k);
            float Fit(Vector3 point,float across,float high)
            {
                Vector3 camSpace=Quaternion.Inverse(view)*(point-focus);
                float vertical=high*Mathf.Cos(pitch*Mathf.Deg2Rad)+across*Mathf.Sin(pitch*Mathf.Deg2Rad);
                return Mathf.Max((Mathf.Abs(camSpace.y)+vertical)/.259f,(Mathf.Abs(camSpace.x)+across)/.46f)-camSpace.z+across;
            }
            float required=Fit(subject,radius,half);
            if(wide)required=Mathf.Max(required,Fit(Owner.position,.255f,.02f));
            span=Mathf.Max(required,Mathf.Lerp(span,Mathf.Max(required,size),k));
            cam.transform.SetPositionAndRotation(focus-view*Vector3.forward*span*zoom,view);
            cam.Render();
        }
        public void Dispose()
        {
            if(root)root.SetActive(false);
            if(cam)cam.targetTexture=null;
            if(output)output.Release();
            // A receiver clears its avatar parameter on the next SDK tick.
            // Keep its disabled Animator alive until Play Mode unloads the
            // scene. Disposing the preview always ends the play session.
            foreach(var asset in allocated)if(asset)Object.Destroy(asset);
            if(prior.IsValid()&&prior.isLoaded)SceneManager.SetActiveScene(prior);
        }
    }
}
