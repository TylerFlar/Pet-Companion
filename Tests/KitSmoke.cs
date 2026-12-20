// Run in a blank Avatars project with the editor package installed.
// This test intentionally has no dependency on any studio model.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Lycanworks.Pets;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using Object=UnityEngine.Object;
using Menu=VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu;

public static class KitSmoke
{
    const string Robot="Packages/com.vrchat.avatars/Samples/Dynamics/Robot Avatar/Avatar Dynamics Robot Avatar PC.unity";
    static void Check(bool ok,string what){if(!ok)throw new Exception("Kit: "+what);}
    // Entry point for a complete release check in the disposable project. Playback exits Unity.
    public static void RunAll()
    {
        Check(Application.isBatchMode,"only run in the integration lab");
        Check(PetInstallation.Missing().Length==0,"dependencies");
        PetInstallation.Check();
        Verify();
        KitRig.Verify();
        KitGuards.Verify();
        if(File.Exists("Assets/Reference/07_01.fbx") && File.Exists("Assets/Reference/09_01.fbx"))
        {
            KitRetarget.Embedded();
            KitRetarget.Verify();
        }
        Debug.Log("PETKIT Edit Mode checks passed. Starting Play Mode.");
        KitPlayback.Play();
    }

    public static void Verify()
    {
        Check(Application.isBatchMode,"only run in the integration lab");
        var dir=AssetDatabase.GenerateUniqueAssetPath("Assets/KitTrial");
        AssetDatabase.CreateFolder("Assets",Path.GetFileName(dir));
        var model=new GameObject("Tester");
        var child=GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(child.GetComponent<Collider>());
        child.name="Stone";child.transform.SetParent(model.transform,false);
        child.transform.localScale=Vector3.one*.14f;
        model.name="TestPet";
        AnimationClip Lift(string key,float lift)
        {
            var clip=new AnimationClip{name=key};
            var binding=EditorCurveBinding.FloatCurve("Stone",typeof(Transform),"m_LocalPosition.y");
            AnimationUtility.SetEditorCurve(clip,binding,new AnimationCurve(new Keyframe(0,.1f),
                new Keyframe(.5f,.1f+lift),new Keyframe(1,.1f)));
            AssetDatabase.CreateAsset(clip,dir+"/"+key+".anim");
            return clip;
        }
        var spec=model.AddComponent<PetCompanion>();
        spec.id="TestPet";spec.displayName="Pebble";
        spec.visibleByDefault=false;
        spec.idle=new[]{Lift("Low",.01f),Lift("High",.025f)};
        spec.walk=new[]{Lift("Hop",.08f),Lift("Skip",.04f)};
        spec.stay=new[]{Lift("Rest",-.02f),Lift("Look",.005f)};
        spec.extras=ScriptableObject.CreateInstance<Menu>();
        spec.extras.controls=new List<Menu.Control>{
            new Menu.Control{name="Visibility test",type=Menu.Control.ControlType.Toggle,
                parameter=new Menu.Control.Parameter{name=spec.Prefix+"Show"},value=1}};
        AssetDatabase.CreateAsset(spec.extras,dir+"/Extra.asset");
        spec.id="../Bad";
        bool held=false;
        try{PetBuilder.Preview(model);}catch(ArgumentException){held=true;}
        Check(held,"unsafe name accepted");
        spec.id="TestPet";
        string prefix=spec.Prefix;
        var source=PrefabUtility.SaveAsPrefabAsset(model,dir+"/TestPet.prefab");
        var asset=PetBuilder.Preview(source);
        Check(asset.GetComponents<ModularAvatarMergeAnimator>().Length==2,"playable layers");
        Check(!asset.transform.Find("World/Anchor/Facing/Feet/Body").gameObject.activeSelf,"initial visibility");
        var moves=(AnimatorController)asset.GetComponents<ModularAvatarMergeAnimator>().Single(m=>m.layerType==VRCAvatarDescriptor.AnimLayerType.Gesture).animator;
        var clips=moves.animationClips.Distinct().ToArray();
        var heights=clips.Where(c=>c.name.StartsWith("Step heights ")).ToArray();
        Check(heights.Length==3 && heights.All(c=>AnimationUtility.GetCurveBindings(c).All(b=>
            b.type==typeof(Transform)&&b.propertyName.StartsWith("m_LocalPosition.")&&
            !b.path.Contains("/Body")&&asset.transform.Find(b.path))),"sensor origins only");
        var actions=clips.Except(heights).Where(c=>AnimationUtility.GetCurveBindings(c).Any(b=>b.type==typeof(Transform))).ToArray();
        var timing=clips.Except(actions).Except(heights).ToArray();
        Check(actions.Length==6&&new[]{"Low","High","Hop","Skip","Rest","Look"}.All(n=>actions.Count(c=>c.name==n)==1),
            "six unique motions");
        var controls=timing.Select(c=>AnimationUtility.GetCurveBindings(c).Single()).ToArray();
        int Controls(string name)=>controls.Count(b=>b.type==typeof(Animator)&&b.propertyName==spec.Prefix+name);
        Check(timing.Length==5&&Controls("Departure")==2&&Controls("Footing")==3,
            "two delay clips and three terrain samples on the motion layer");
        Check(moves.parameters.Any(p=>p.name==spec.Prefix+"Departure"&&p.type==AnimatorControllerParameterType.Float),
            "timer parameter");
        Check(Mathf.Approximately(spec.startDelay,.20f)&&timing.Any(c=>Mathf.Approximately(c.length,spec.startDelay)),
            "timer length");
        var instant=Object.Instantiate(model).GetComponent<PetCompanion>();
        instant.startDelay=0;
        var noWait=PetBuilder.Preview(instant.gameObject);
        foreach(var layer in noWait.GetComponents<ModularAvatarMergeAnimator>())
        {
            var controller=(AnimatorController)layer.animator;
            Check(!controller.parameters.Any(p=>p.name==spec.Prefix+"Departure"),"timer with zero delay");
            Check(!controller.layers.Any(l=>l.name.EndsWith(" delay")),"delay layer with zero delay");
        }
        Object.DestroyImmediate(instant.gameObject);
        Object.DestroyImmediate(noWait);
        Debug.Log("PETTEST Kit checked the default delay and the zero-delay option");
        var names=moves.layers[0].stateMachine.states.Select(s=>s.state.name).ToArray();
        Check(new[]{"Idle 2","Walk 2","Stay 2"}.All(n=>names.Contains(n)),"variant cycle");
        Check(!asset.GetComponentInChildren<PetCompanion>(true),"authoring component in runtime");
        Check(!source.transform.Find("World") && source.GetComponent<PetCompanion>(),"mutated source");
        Object.DestroyImmediate(asset);
        Object.DestroyImmediate(model);
        var scene=EditorSceneManager.OpenScene(Robot,OpenSceneMode.Single);
        var robot=scene.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<VRCAvatarDescriptor>(true)).First();
        using(new OverrideTemporaryDirectoryScope(null))
        {
            for(int pass=0;pass<2;pass++)
            {
                var sample=Object.Instantiate(robot);
                sample.gameObject.name="KitCheck";
                var pet=Object.Instantiate(source,sample.transform,false);
                pet.name="TestPet";
                if(pass==1)Object.DestroyImmediate(pet);
                nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(sample.gameObject);
                Check(!sample.GetComponentInChildren<PetCompanion>(true),"marker survived NDMF");
                Check(sample.GetComponentsInChildren<VRCRaycast>(true).Length==(pass==0?6:0),"ray count after merge or removal");
                int count=sample.expressionParameters?.parameters?.Count(p=>p.name.StartsWith(prefix)) ?? 0;
                Check(count==(pass==0?3:0),"parameter count "+count);
                var menu=sample.expressionsMenu?.controls.SingleOrDefault(c=>c.name=="Pets")?.subMenu;
                if(pass==0)
                {
                    var page=menu.controls.Single(c=>c.name=="Pebble").subMenu;
                    var extra=page.controls.Single(c=>c.name=="Options").subMenu;
                    Check(extra.controls[0].parameter.name==prefix+"Show","extra menu mapping");
                    Check(page.controls.Count==4,"control count");
                    Check(sample.expressionParameters.parameters.Single(p=>p.name==prefix+"Show").defaultValue==0,"default boolean");
                }
                else Check(!menu,"menu remained after removing pet");
                Debug.Log($"PETTEST Kit {(pass==0?"install":"removal")} verified {count} booleans");
                Object.DestroyImmediate(sample.gameObject);
            }
        }
        Debug.Log("PETTEST Kit passed with a new model, two variants per state and Options.");
    }
}
