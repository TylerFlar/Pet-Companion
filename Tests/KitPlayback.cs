// Play the independent model produced by KitSmoke. Requires the local Preview folder.
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using Lycanworks.Pets;
using Lycanworks.Pets.Lab;

[InitializeOnLoad]
public static class KitPlayback
{
    const string Job="Lycanworks/Pets/KitPlayback";
    const string PendingExit=Job+"/Close";
    static int frame,previous=-1;
    static double start;
    static PetYard room;
    static HashSet<string> found=new HashSet<string>();
    static string last;
    static Animator animator;
    static AnimatorState[] states;
    static int motionLayer;
    static int replies;
    static AudioSource speaker;
    static Vector3 held;
    static float drift;
    static KitPlayback()
    {
        if(SessionState.GetInt(PendingExit,-1)>=0)
        {
            EditorApplication.update+=Finish;
            return;
        }
        if(SessionState.GetBool(Job,false))
        {
            start=EditorApplication.timeSinceStartup;
            EditorApplication.update+=Tick;
        }
    }
    public static void Play()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Only in the temporary test project");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        SessionState.SetBool(Job,true);
        start=EditorApplication.timeSinceStartup;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
        EditorApplication.EnterPlaymode();
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-start>120)throw new TimeoutException();
            if(!Application.isPlaying||previous==Time.frameCount)return;
            previous=Time.frameCount;
            float t=frame/60f;
            if(room==null)
            {
                Time.captureFramerate=60;
                QualitySettings.vSyncCount=0;
                var file=Directory.GetDirectories("Assets","KitTrial*")
                    .Select(dir=>dir.Replace('\\','/')+"/TestPet.prefab")
                    .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).First();
                var pet=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(file));
                var spec=pet.GetComponent<PetCompanion>();
                // Exercise a custom asymmetric gesture with the ordinary test
                // model and a silent generated clip, without any extension.
                spec.activities=new PetActivities {
                    enabled=true,reactionsToggle=true,gestureCooldown=.75f,
                    acceptTouch=false,allowGrabbing=false,rideOnShoulder=false,
                    greetingTag="",watchWhenAway=false,celebrateReturn=false,
                    investigatePoint=false,wander=false,answerVoice=false,
                    gestures=new[]{new PetGesture{left=PetHandSign.Victory,right=PetHandSign.Open,
                        clip=spec.idle[1],sounds=new[]{AudioClip.Create("Signal",2400,1,24000,false)}}}
                };
                room=new PetYard(pet,400);
                UnityEngine.Object.Destroy(pet);
                room.wall=false;
                speaker=room.Owner.GetComponentsInChildren<AudioSource>(true).Single();
                animator=room.Owner.GetComponent<Animator>();
                var layers=((AnimatorController)animator.runtimeAnimatorController).layers;
                motionLayer=Array.FindIndex(layers,l=>l.name.EndsWith(" / Motion"));
                states=layers[motionLayer].stateMachine.states.Select(x=>x.state).ToArray();
                Debug.Log("PETTEST Kit loaded "+file);
                return;
            }
            room.Draw(1/60f);
            bool show=t>=.65f;
            bool stay=t>=9.6f&&t<14.3f;
            float pace=t>=4&&t<8?1.5f:t>=10.2f&&t<13.7f?3:0;
            if(frame==24&&room.Visible.gameObject.activeInHierarchy)throw new Exception("Expected hidden start");
            if(frame==102&&!room.Visible.gameObject.activeInHierarchy)throw new Exception("Missing after turning on");
            var info=animator.GetCurrentAnimatorStateInfo(motionLayer);
            var name=states.SingleOrDefault(s=>Animator.StringToHash(s.name)==info.shortNameHash)?.name;
            if(name!=last)
            {
                if(name=="High")
                {
                    ++replies;
                    if(frame<1100)throw new Exception("A short or disabled gesture fired");
                }
                Debug.Log($"PETTEST Kit {t:F2} motion {name} while {room.phase}");
                last=name;
                found.Add(name);
            }
            if(frame==605)held=room.Anchor.position;
            if(frame>605&&t<14.25f)drift=Mathf.Max(drift,Vector3.Distance(held,room.Anchor.position));
            if(frame>=995)
            {
                bool pose=(frame>=1000&&frame<1008)||(frame>=1020&&frame<1060)||
                    (frame>=1090&&frame<1260)||(frame>=1290&&frame<1330);
                animator.SetInteger("GestureLeft",pose?4:0);
                animator.SetInteger("GestureRight",pose?2:0);
                room.options["Reactions"]=frame<1010||frame>=1070;
                room.options["Mute"]=frame>=1100&&frame<1190;
                if((frame==1150&&!speaker.mute)||(frame==1240&&speaker.mute))
                    throw new Exception("Speaker did not follow Mute");
                if(frame==1270&&replies!=1)throw new Exception("Held gesture fired "+replies+" times");
            }
            room.Move(Vector3.forward*pace,1/60f,show,stay,false,Vector3.zero);
            if(frame++>=1390)
            {
                foreach(var n in new[]{"Idle","Walk","Stay","Idle 2","Walk 2","Stay 2"})
                    if(!found.Contains(n))throw new Exception("Missing motion "+n);
                if(drift>.0001||room.distance>.90f)throw new Exception($"Park drift {drift:F5}. Final distance {room.distance:F3}.");
                if(replies!=2)throw new Exception("Expected two distinct gestures. Got "+replies);
                Debug.Log("PETKIT Gesture hold, release, repeat, Reactions and Mute passed");
                Debug.Log($"PETTEST Kit passed. Six motions, hidden start, recall after stay, drift {drift:F6} m.");
                Exit(0);
            }
        }
        catch(Exception e){Debug.LogException(e);Exit(1);}
    }
    static void Exit(int rc)
    {
        SessionState.EraseBool(Job);
        EditorApplication.update-=Tick;
        room?.Dispose();
        // Let the SDK release the play-mode dynamics managers before shutting down Unity.
        if(!Application.isPlaying){EditorApplication.Exit(rc);return;}
        SessionState.SetInt(PendingExit,rc);
        EditorApplication.update+=Finish;
        EditorApplication.ExitPlaymode();
    }
    static void Finish()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode||Application.isPlaying||EditorApplication.isCompiling)return;
        EditorApplication.update-=Finish;
        int rc=SessionState.GetInt(PendingExit,1);
        SessionState.EraseInt(PendingExit);
        Debug.Log("PETKIT Returned to Edit Mode with result "+rc);
        EditorApplication.Exit(rc);
    }
}
