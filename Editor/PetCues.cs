using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Cond=UnityEditor.Animations.AnimatorCondition;
using State=UnityEditor.Animations.AnimatorState;

namespace Lycanworks.Pets
{
    sealed partial class PetAnimator
    {
        // State time does the counting. Cues are transient controller
        // parameters, never synced expressions or local parameter drivers.
        // Each playable layer can run alone (including in a preview).
        sealed class Cue
        {
            readonly PetAnimator owner;
            internal readonly State rest;
            readonly AnimatorStateMachine sm;
            readonly string parameter;
            int index;
            internal Cue(PetAnimator a,string key,string poseParameter=null)
            {
                owner=a;
                var name=a.P(key+"Cue");
                parameter=poseParameter??name+(a.skeletal?"G":"F");
                if(poseParameter!=null)owner.Input(parameter);
                else
                {
                    owner.Input(name+"F");
                    owner.Input(name+"G");
                }
                sm=a.Layer(key+(a.skeletal?" pose":" cue"));
                rest=Wait("Ready",1);
                sm.defaultState=rest;
            }
            internal State Wait(string label,float time,int value=0)
            {
                var c=owner.Clip(sm.name+" "+label);
                Constant<Animator>(c,"",parameter,value,time);
                return owner.Node(sm,label,c,index%5,index++/5);
            }
            internal Cond[] Value(int value)=>new[]{Gt(parameter,value-.4f),Lt(parameter,value+.4f)};
            internal Cond Active=>Gt(parameter,.5f);
            internal Cond Quiet=>Lt(parameter,.5f);
            internal void Go(State from,State to,params Cond[] when)=>owner.Link(from,to,0,-1,when);
            internal void End(State from,State to,params Cond[] when)=>owner.Link(from,to,0,1,when);
            internal void Cancel(State node,params Cond[] required)
            {
                foreach(var c in required)Go(node,rest,Inverse(c));
            }
            // Release one element of the original chord to re-arm. Even a
            // hand held against the sensor for minutes makes just one cue.
            internal void Hold(string action,int code,float hold,float pulseWidth,float cooldown,Cond[] allowed,params Cond[] signs)
            {
                var check=Wait("Read "+action,hold);
                var pulse=Wait(action,pulseWidth,code);
                var cool=Wait("Pause "+action,cooldown);
                var all=allowed.Concat(signs).ToArray();
                Go(rest,check,all);
                Cancel(check,all);
                End(check,pulse);
                End(pulse,cool);
                if(signs.Length==0){End(cool,rest);return;}
                var release=Wait("Release "+action,1);
                End(cool,release);
                Cancel(release,signs);
            }
        }
        void Neighbour()
        {
            var visitor=new Cue(this,"Visit");
            // Co-located avatars can share a spawn or be replicas in the
            // emulator. There is no useful bearing until their bodies part.
            var gate=Allowed().Concat(new[]{Is(away,false),Lt(P("Near"),.82f)}).ToArray();
            visitor.Hold("Notice",1,.38f,.34f,15,gate,Gt(P("Near"),.025f));
            var s=ReplyPose("Greet neighbour",PetResponse.Greet,PetSoundEvent.Greet,4);
            Begin(s,false,visitor.Active);Finish(s);
        }
        void Reunion()
        {
            var happy=ReplyPose("Welcome back",PetResponse.Celebrate,PetSoundEvent.WelcomeBack);
            Finish(happy);
            if(options.watchWhenAway)
            {
                var watch=ReplyPose("Keep watch",PetResponse.KeepWatch);
                Begin(watch,false,Is(away));
                Depart(watch);
                Link(watch,happy,.21f,-1,Is(away,false));
            }
            if(!options.celebrateReturn)return;
            var visit=new Cue(this,"Reunion");
            // Count an actual absence, rather than every brief use of Stay.
            float far=Mathf.Min(def.teleportDistance*.78f,Mathf.Max(3.1f,def.followDistance*1.8f));
            var count=visit.Wait("Out of sight",2.15f);
            var pending=visit.Wait("Waiting for return",1);
            var near=visit.Wait("Rejoined",2.35f,1);
            var allowed=Allowed(false,false).Where(c=>c.parameter!=stay).ToArray();
            var separated=allowed.Concat(new[]{Is(stay),Lt(range,def.At(far))}).ToArray();
            visit.Go(visit.rest,count,separated);
            visit.Cancel(count,separated);
            visit.End(count,pending);
            visit.Cancel(pending,allowed);
            visit.Go(pending,near,Is(stay,false),Is(away,false),Gt(range,def.At(def.followDistance)));
            visit.End(near,visit.rest);
            Begin(happy,false,visit.Active,Is(away,false));
        }
        void Conversation()
        {
            var listener=new Cue(this,"Cadence");
            var gates=Allowed().Concat(new[]{Is(away,false),Lt(speed,.32f)}).ToArray();
            float threshold=options.voiceThreshold;
            var sound=Gt(voice,threshold);
            var silence=Lt(voice,threshold*.63f);
            var excited=Gt(voice,Mathf.Max(.48f,threshold*1.42f));
            // Discard transients, merge tiny breaks within a syllable and
            // distinguish two spacing lengths between the first three beats.
            State Beat(string key,float duration)
            {
                var st=listener.Wait(key,duration,1);
                listener.Cancel(st,gates);
                return st;
            }
            var cooldown=listener.Wait("Let them talk",options.replyCooldown);
            listener.End(cooldown,listener.rest);
            var listen=ReplyPose("Listening",PetResponse.Listen);
            Begin(listen,false,listener.Value(1));
            Depart(listen);
            var attention=Pose("Listening at rest",Body(def.idle[0]));
            Link(listen,attention,.16f,.96f);
            Depart(attention);
            int next=2;
            State Pattern(string name,PetSoundEvent soundKey)
            {
                int number=next++;
                var pulse=listener.Wait("Heard "+name,.38f,number);
                var action=soundKey==PetSoundEvent.LoudAnswer&&reactions.ContainsKey(PetResponse.Celebrate)?
                    PetResponse.Celebrate:PetResponse.Answer;
                var say=ReplyPose(name,action,soundKey);
                Link(listen,say,.11f,-1,listener.Value(number));
                Link(attention,say,.11f,-1,listener.Value(number));
                Finish(say);
                listener.End(pulse,cooldown);
                return pulse;
            }
            var answer=Pattern("Answer",PetSoundEvent.Answer);
            var cheer=Pattern("Delighted",PetSoundEvent.LoudAnswer);
            var first=Beat("First note",1);
            var louder=Beat("Loud note",1);
            var start=listener.Wait("Check voice",.085f);
            listener.Go(listener.rest,start,gates.Append(sound).ToArray());
            listener.Cancel(start,gates);
            listener.Go(start,listener.rest,silence);
            listener.End(start,first);
            listener.Go(first,louder,excited);
            // A single long response must wait until the wearer stops.
            // For a pair or triple, finish matching the gaps before replying.
            State Pause(string key,State note,State answerState,State quick,State slow)
            {
                var breath=Beat(key+" breath",.105f);
                var shortGap=Beat(key+" short gap",.235f);
                var longGap=Beat(key+" long gap",.33f);
                listener.Go(note,breath,silence);
                listener.Go(breath,note,sound);listener.End(breath,shortGap);
                listener.Go(shortGap,quick,sound);listener.End(shortGap,longGap);
                listener.Go(longGap,slow,sound);listener.End(longGap,answerState);
                return breath;
            }
            State Last(string key,PetSoundEvent audio)
            {
                var note=Beat(key+" last",1);
                var quiet=Beat(key+" tail",.36f);
                var pulse=Pattern(key,audio);
                listener.Go(note,quiet,silence);
                // Four or more beats are ordinary speech. Repeated spoken
                // phrases should not keep retriggering a three-beat answer.
                var talking=Beat(key+" talking",1);
                var waiting=Beat(key+" wait",.63f);
                listener.Go(quiet,talking,sound);
                listener.Go(talking,waiting,silence);
                listener.Go(waiting,talking,sound);listener.End(waiting,answer);
                listener.End(quiet,pulse);
                return note;
            }
            var quick=Beat("Close pair",1);
            var slow=Beat("Spaced pair",1);
            Pause("Quiet",first,answer,quick,slow);
            Pause("Bright",louder,cheer,quick,slow);
            Pause("Quick",quick,Pattern("Two quick beats",PetSoundEvent.TwoQuick),Last("Three quick beats",PetSoundEvent.ThreeQuick),Last("Short then long",PetSoundEvent.ShortThenLong));
            Pause("Slow",slow,Pattern("Two spaced beats",PetSoundEvent.TwoSpaced),Last("Long then short",PetSoundEvent.LongThenShort),Last("Three spaced beats",PetSoundEvent.ThreeSpaced));
            To(listen,Home(),listener.Quiet);
            To(attention,Home(),listener.Quiet);
        }
        void Trip()
        {
            var stride=Base("Walk");
            var sm=ac.layers[0].stateMachine;
            var fast=Node(sm,"Long sprint",stride.motion,14,6);
            var stumble=Node(sm,"Lose footing",Body(Reply(PetResponse.Stumble)),14,7);
            var steady=Node(sm,"Found footing",stride.motion,14,8);
            Sound(stumble,PetSoundEvent.Stumble);
            // Preserve every normal exit, especially the mode change, Stay
            // and the abrupt end of a run. Enter each pose at stride zero.
            foreach(var state in new[]{fast,stumble,steady})
                foreach(var t in stride.transitions.Where(t=>!t.hasExitTime))
                    Link(state,t.destinationState,t.duration,-1,t.conditions);
            var tests=Allowed(false,false).Append(Gt(speed,def.runSpeed*.92f)).ToArray();
            Link(stride,fast,0,1,tests);
            foreach(var s in new[]{fast,stumble,steady})
            {
                if(!string.IsNullOrEmpty(hooks.enabledParameter))
                {
                    var quiet=Is(hooks.enabledParameter,false);
                    if(s==stumble)Link(s,stride,.078f,-1,quiet);
                    else Link(s,stride,0,1,quiet);
                }
                // A pace change is already blended inside the same gait
                // tree. Rejoin at phase zero instead of folding a trailing
                // foot across a planted one midway through the stride.
                if(s==stumble)Link(s,stride,.078f,-1,Lt(speed,def.runSpeed*.81f));
                else Link(s,stride,0,1,Lt(speed,def.runSpeed*.81f));
            }
            Link(fast,stumble,0,17,Gt(speed,def.runSpeed*.88f));
            Link(fast,steady,0,18);
            Link(stumble,steady,0,1);
        }
    }
}
