// Play Mode regression tests. Uses the compiled controllers, SDK raycasts,
// avatar constraints and contacts. Only the wearer's path is scripted.
using System;
using System.Collections.Generic;
using System.Linq;
using Lycanworks.Pets;
using Lycanworks.Pets.Lab;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class KitTerrain
{
    const string Job = "Lycanworks/Pets/Terrain", ExitKey = Job + "/Exit";
    const float Entry = 3.6f, Landing = 1.5f;

    enum Path { Flight, Ramp, Return, Turn, Curb, Drop, Gap }
    sealed class Trial
    {
        public string name;
        public Path path;
        public float rise, run, speed, scale, angle;
        public int fps;
        public bool wide, open, middle;
        public bool Hazard => path == Path.Drop || path == Path.Gap;

        public Trial(string name, float rise, Path path = Path.Flight, float run = .30f,
            float speed = 2, int fps = 60, float scale = 1, float angle = 0,
            bool wide = false, bool open = false, bool middle = false)
        {
            this.name = name;
            this.rise = rise;
            this.run = run;
            this.path = path;
            this.speed = speed;
            this.fps = fps;
            this.scale = scale;
            this.angle = angle;
            this.wide = wide;
            this.open = open;
            this.middle = middle;
        }
    }

    static readonly Trial[] Tracks = {
        new Trial("up", .18f), new Trial("down", -.18f),
        new Trial("upOpen", .18f, open:true, wide:true),
        new Trial("downOpen", -.18f, open:true, wide:true),
        new Trial("upRun", .20f, run:.245f, speed:4, fps:30, wide:true),
        new Trial("downRun", -.20f, run:.245f, speed:4, fps:30, wide:true),
        new Trial("upAcross", .18f, angle:-40, wide:true),
        new Trial("downAcross", -.18f, angle:32, wide:true),
        new Trial("upRamp", .18f, Path.Ramp), new Trial("downRamp", -.18f, Path.Ramp),
        new Trial("reverse", .18f, Path.Return, speed:4, fps:30, wide:true),
        new Trial("reverseDown", -.18f, Path.Return, wide:true),
        new Trial("startUp", .18f, middle:true, wide:true),
        new Trial("startDown", -.18f, middle:true, wide:true),
        new Trial("turnUp", .18f, Path.Turn, wide:true),
        new Trial("turnDown", -.18f, Path.Turn, wide:true),
        new Trial("curb", .24f, Path.Curb),
        new Trial("small", .30f, scale:.5f, wide:true),
        new Trial("large", -.30f, scale:1.7f, wide:true),
        new Trial("drop", -.42f, Path.Drop, scale:1.7f, wide:true),
        new Trial("gap", 0, Path.Gap, wide:true)
    };

    static Queue<Trial> queue;
    static Trial test;
    static PetYard yard;
    static Transform course;
    static Animator avatar;
    static Dictionary<int,string> states;
    static Vector3 previous, goal;
    static int frame, lastFrame = -1, failures, blocked, recalled, misses;
    static float start, end, bend, stop, radius, previousFloor, error, jump, pause, clearance;
    static Vector2 spawn;
    static float lead, halfWidth;
    static string last;
    static double began;

    static string Option(string key)
    {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, key);
        return index < 0 ? "" : args[index + 1];
    }

    static KitTerrain()
    {
        if (SessionState.GetInt(ExitKey, -1) >= 0) EditorApplication.update += Finish;
        else if (SessionState.GetBool(Job, false)) Hook();
    }

    static void Hook()
    {
        began = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use a disposable batch project.");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(Job, true);
        Hook();
        EditorApplication.EnterPlaymode();
    }

    static void Slab(Vector3 from, Vector3 to, float width)
    {
        var t = new GameObject("Floor").transform;
        t.SetParent(course, false);
        float depth = test.open ? .08f : 6;
        t.rotation = Quaternion.LookRotation(to - from, Vector3.up);
        t.position = (from + to) * .5f - t.up * (depth * .5f);
        t.gameObject.AddComponent<BoxCollider>().size = new Vector3(width, depth, Vector3.Distance(from, to));
    }

    static void BuildCourse()
    {
        var f = Vector3.forward;
        var r = Vector3.right;
        var u = Vector3.up;
        start = test.middle ? -2.35f : Entry;
        int count = test.path == Path.Turn ? 8 : test.path == Path.Curb ? 1 : 15;
        float width = test.path == Path.Turn ? 2 * Landing : 32;
        var first = f * start;
        if (test.middle) first -= u * (test.rise * Mathf.Ceil(-start / test.run));
        Slab(first - 10 * f, first, width);

        Vector3 Flight(Vector3 p, Vector3 dir)
        {
            for (int i = 0; i < count; i++)
            {
                p += u * test.rise;
                Slab(p, p + dir * test.run, width);
                p += dir * test.run;
            }
            return p;
        }
        if (test.Hazard)
        {
            Slab(first + u * test.rise + f * (test.path == Path.Gap ? 1.3f : 0),
                first + u * test.rise + f * 20, width);
            end = Entry + 4;
        }
        else if (test.path == Path.Turn)
        {
            var top = Flight(first, f);
            Slab(top, top + 2 * Landing * f, width);
            bend = top.z + Landing;
            var finish = Flight(top + (f + r) * Landing, r);
            Slab(finish, finish + 10 * r, width);
            end = bend + finish.x + 3.5f;
        }
        else
        {
            var top = first + count * (test.run * f + test.rise * u);
            if (test.path == Path.Ramp) Slab(first, top, width);
            else Flight(first, f);
            Slab(top, top + 14 * f, width);
            course.RotateAround(first, u, test.angle);
            end = start + count * test.run / Mathf.Cos(test.angle * Mathf.Deg2Rad) + 3.5f;
            if (test.path == Path.Return) end = 2 * (start + .72f * count * test.run);
        }
        Physics.SyncTransforms();
    }

    // Independent reference from above every tread, including the inside of
    // the corner. The pet never reads this result.
    static float Height(Vector3 p)
    {
        if (Physics.Raycast(new Vector3(p.x, 10, p.z), Vector3.down, out var hit, 20,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.transform.parent == course)
            return hit.point.y;
        return float.NaN;
    }

    static void Setup()
    {
        if (queue == null)
        {
            var names = Option("-courses");
            queue = new Queue<Trial>(names.Length == 0 ? Tracks :
                names.Split(',').Select(name => Tracks.Single(t => t.name == name)));
        }
        test = queue.Dequeue();
        began = EditorApplication.timeSinceStartup;
        Time.captureFramerate = test.fps;
        Time.fixedDeltaTime = 1f / test.fps;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var path = Option("-terrainPrefab");
        var pet = path.Length == 0 ? new GameObject("Test Pet") :
            Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        var spec = pet.GetComponent<PetCompanion>();
        if (path.Length == 0)
        {
            new GameObject("Model").transform.SetParent(pet.transform, false);
            spec = pet.AddComponent<PetCompanion>();
            spec.id = spec.displayName = "Trail";
            if (test.wide)
            {
                spec.spawn = new Vector2(.90f, -.54f);
                spec.stopDistance = 1.20f;
                spec.followDistance = 1.90f;
                spec.probeLength = 1.10f;
                spec.bodyRadius = .68f;
            }
        }
        stop = spec.stopDistance * test.scale;
        radius = spec.bodyRadius * test.scale;
        halfWidth = spec.bodyRadius;
        spawn = spec.spawn;
        lead = Mathf.Min(spec.probeLength * .86f, spec.bodyRadius + .36f);
        yard = new PetYard(pet, 160);
        Object.Destroy(pet);
        var toggle = Option("-terrainToggle");
        if (toggle.Length > 0)
        {
            if (!yard.options.ContainsKey(toggle)) throw new ArgumentException(toggle);
            yard.options[toggle] = true;
        }
        yard.Owner.localScale = Vector3.one * test.scale;
        var root = yard.Owner.parent;
        root.Find("Metre grid").gameObject.SetActive(false);
        root.Find("Detour").gameObject.SetActive(false);
        yard.wall = false;
        course = new GameObject("Course").transform;
        course.SetParent(root, false);
        BuildCourse();
        avatar = yard.Owner.GetComponent<Animator>();
        states = ((AnimatorController)avatar.runtimeAnimatorController).layers[0].stateMachine.states
            .ToDictionary(s => Animator.StringToHash(s.state.name), s => s.state.name);
        previous = yard.Anchor.position;
        previousFloor = 0;
        last = "";
        frame = blocked = recalled = misses = 0;
        jump = error = pause = 0;
        clearance = float.PositiveInfinity;
        Debug.Log("TERRAIN start " + test.name);
    }

    // Unity can fill in missing vector components with zero during playback.
    // Validate the actual offsets, not just the presence of the bindings.
    static void CheckSensors()
    {
        const string route = "World/Sensor Results/Ground/Route/";
        void Offset(string key, float x, float z)
        {
            var v = yard.Owner.Find(key).localPosition;
            if (Mathf.Abs(v.x - x) > .001f || Mathf.Abs(v.z - z) > .001f)
                throw new InvalidOperationException($"{key} lost its offset. Got {v}, expected X {x} Z {z}");
        }
        Offset("World/Anchor/Compass/Shoulder L", -halfWidth, 0);
        Offset("World/Anchor/Compass/Shoulder R", halfWidth, 0);
        Offset("World/Anchor/Compass/Step", 0, -.18f / test.scale);
        Offset(route + "Pass bearing/Ledge L", -lead, 0);
        Offset(route + "Pass bearing/Ledge R", lead, 0);
        Offset(route + "Course/Drop", 0, lead);
        Offset("Recall/Ground First", spawn.x, spawn.y);
    }

    static void Frame()
    {
        float t = frame / (float)test.fps, dt = 1f / test.fps;
        if (frame == test.fps || frame == 3 * test.fps) CheckSensors();
        var p = yard.Anchor.position;
        float surface = Height(p);
        var state = states[avatar.GetCurrentAnimatorStateInfo(0).shortNameHash];
        if (t > 1.1f)
        {
            if (state == "Obstructed" || state.StartsWith("Pass ") || state.StartsWith("Check ")) blocked++;
            if (state == "Arrive" && last != state) recalled++;
            if (recalled == 0) clearance = Mathf.Min(clearance, Entry - p.z);
            jump = Mathf.Max(jump, Vector3.Distance(p, previous));
            if (float.IsNaN(surface)) misses++;
            else if (!float.IsNaN(previousFloor))
            {
                // Constraints can consume the preceding physics sample.
                float y = yard.Feet.position.y;
                error = Mathf.Max(error, Mathf.Min(Mathf.Abs(y - surface), Mathf.Abs(y - previousFloor)));
            }
            if (test.path != Path.Return && state == "Walk" && Vector3.Distance(previous, p) < .001f) pause += dt;
        }
        previous = p;
        previousFloor = surface;
        last = state;

        float distance = Mathf.Clamp((t - 1) * test.speed, 0, end);
        if (test.path == Path.Return) distance = Mathf.Min(distance, end - distance);
        goal = test.path == Path.Turn && distance > bend ?
            new Vector3(distance - bend, 0, bend) : Vector3.forward * distance;
        goal.y = Height(goal);
        if (float.IsNaN(goal.y))
        {
            if (test.path != Path.Gap) throw new InvalidOperationException("Owner left course at " + goal);
            goal.y = 0;
        }
        var delta = goal - yard.Owner.position;
        yard.Move(new Vector3(delta.x, 0, delta.z) / dt, dt, true, false, false, Vector3.up * delta.y);
        avatar.SetFloat("ScaleFactor", test.scale);
        avatar.SetFloat("ScaleFactorInverse", 1 / test.scale);
        if (++frame < test.fps * (1 + end / test.speed + (test.Hazard ? .5f : 3.5f))) return;

        float remaining = Vector3.Distance(goal, yard.Feet.position);
        bool ok = test.Hazard ? blocked > 0 && clearance > radius :
            blocked == 0 && recalled == 0 && misses == 0 && jump < .32f && error < .025f &&
            pause < .05f && remaining > 0 && remaining < stop + .1f && Mathf.Abs(yard.Feet.position.y - goal.y) < .02f;
        Debug.Log($"TERRAIN {(ok ? "PASS" : "FAIL")} {test.name} blocked={blocked} recalls={recalled} " +
            $"misses={misses} jump={jump:F3} error={error:F3} pause={pause:F3} end={remaining:F3} edge={clearance:F3}");
        if (!ok) failures++;
        yard.Dispose();
        yard = null;
        if (queue.Count == 0) Exit(failures == 0 ? 0 : 1);
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - began > 180) throw new TimeoutException();
            if (!Application.isPlaying || lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            if (yard == null) Setup();
            else Frame();
        }
        catch (Exception e) { Debug.LogException(e); Exit(2); }
    }

    static void Exit(int result)
    {
        SessionState.EraseBool(Job);
        EditorApplication.update -= Tick;
        SessionState.SetInt(ExitKey, result);
        EditorApplication.update += Finish;
        EditorApplication.ExitPlaymode();
    }

    static void Finish()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isPlaying || EditorApplication.isCompiling) return;
        EditorApplication.update -= Finish;
        int result = SessionState.GetInt(ExitKey, 2);
        SessionState.EraseInt(ExitKey);
        Debug.Log("TERRAIN result " + result);
        EditorApplication.Exit(result);
    }
}
