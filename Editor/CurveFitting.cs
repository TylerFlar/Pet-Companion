using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lycanworks.Pets
{
    // Keep a shared key schedule for all channels of a transform property.
    // This avoids quaternion retiming and component-by-component overshoot.
    public static class CurveFitting
    {
        public static void Copy(AnimationClip source,AnimationClip output,string prefix)
        {
            var bindings=new List<EditorCurveBinding>();
            var curves=new List<AnimationCurve>();
            var groups=AnimationUtility.GetCurveBindings(source).Where(b=>b.type==typeof(Transform))
                .GroupBy(b=>(b.path,b.propertyName.Split('.')[0]));
            foreach(var group in groups)
            {
                var keys=group.OrderBy(b=>b.propertyName).ToArray();
                var input=keys.Select(b=>AnimationUtility.GetEditorCurve(source,b)).ToArray();
                var times=input.SelectMany(c=>c.keys).Select(k=>k.time).Distinct().OrderBy(f=>f).ToArray();
                if(times.Length==0)continue;
                // Preserve authored cubic/hard keys in short hand-edited tracks.
                bool dense=times.Length>8 && times.Length>source.length*24 &&
                    times.Zip(times.Skip(1),(a,b)=>b-a).Max()<.044f;
                if(dense)input=Fit(input,times,keys[0].propertyName.StartsWith("m_LocalRotation.")?.000083f:.000018f);
                for(int j=0;j<keys.Length;j++)
                {
                    var b=keys[j];
                    b.path=string.IsNullOrEmpty(prefix)?b.path:prefix+(string.IsNullOrEmpty(b.path)?"":"/"+b.path);
                    bindings.Add(b);
                    curves.Add(input[j]);
                }
            }
            if(bindings.Count==0)throw new ArgumentException("No transform tracks in "+source.name);
            AnimationUtility.SetEditorCurves(output,bindings.ToArray(),curves.ToArray());
        }
        static AnimationCurve[] Fit(AnimationCurve[] data,float[] times,float tolerance)
        {
            var samples=data.Select(c=>times.Select(t=>c.Evaluate(t)).ToArray()).ToArray();
            var keep=new SortedSet<int>{0,times.Length-1};
            var work=new Stack<(int a,int b)>();
            work.Push((0,times.Length-1));
            while(work.Count>0)
            {
                var (a,b)=work.Pop();
                float worst=tolerance*tolerance;
                int id=-1;
                for(int j=a+1;j<b;j++)
                {
                    float u=(times[j]-times[a])/(times[b]-times[a]),err=0;
                    foreach(var s in samples)
                    {
                        float delta=s[j]-Mathf.LerpUnclamped(s[a],s[b],u);
                        err+=delta*delta;
                    }
                    if(err>worst){id=j;worst=err;}
                }
                if(id<0)continue;
                keep.Add(id);
                work.Push((a,id));work.Push((id,b));
            }
            int[] ids=keep.ToArray();
            return samples.Select(s=>{
                float Tangent(int i,int j)=>(s[j]-s[i])/(times[j]-times[i]);
                var k=ids.Select((i,j)=>new Keyframe(times[i],s[i],
                    j==0?0:Tangent(ids[j-1],i),j+1==ids.Length?0:Tangent(i,ids[j+1]))).ToArray();
                return new AnimationCurve(k);
            }).ToArray();
        }
    }
}
