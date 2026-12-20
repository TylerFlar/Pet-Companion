# Pet Companion

[Download the Unity package](https://github.com/TylerFlar/Pet-Companion/releases/latest/download/Pet-Companion.unitypackage) · [Install with Creator Companion](#creator-companion) · [Release notes](https://github.com/TylerFlar/Pet-Companion/releases)

Give your VRChat avatar a pet. It waits while you shift around, follows when you walk away and comes back if you get too far ahead.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/media/follow.png">
  <img src="docs/media/follow.gif" alt="A miniature Juniper in red follows Juniper in blue, goes around a wall, stays behind and returns." width="640">
</picture>

*Recorded in VRChat with two sizes of Juniper Cerva. Juniper in blue uses VRChat's default locomotion. The one in red copies her steps and picks her own path.*

Bring your own model. The package includes the framework and editor tools.

## Install

Start with a VRChat **Avatars** project in [Creator Companion](https://vcc.docs.vrchat.com/). Add [Modular Avatar](https://modular-avatar.nadena.dev/docs/intro) and its dependencies. Pick one install method per project.

### Unity package

1. Download [Pet-Companion.unitypackage](https://github.com/TylerFlar/Pet-Companion/releases/latest/download/Pet-Companion.unitypackage).
2. Open your project in Unity. Double-click the file and import everything.
3. Choose **Lycanworks → Pet Companion → Check installation**.

### Creator Companion

1. Open **Settings → Packages → Add Repository** and paste this URL.

   ```text
   https://github.com/TylerFlar/Pet-Companion/releases/latest/download/index.json
   ```

2. Confirm the Lycanworks repository. Open **Manage Project** and add **Pet Companion**.

If you switch to Creator Companion later, move any of your own files out of `Assets/Lycanworks/Pets` first. Remove the old framework folder before you add the package. Both installs use the same scripts and Unity asset IDs.

Tested in Unity 2022.3.22f1 with VRChat SDK Avatars 3.10.6, Modular Avatar 1.19.5 and NDMF 1.15.1. Those package versions are the minimums.

## Add your pet

1. Drag the pet's FBX or prefab directly under your avatar. Keep it beside your armature.
2. Select the **pet**. Choose **Add Component → Lycanworks → Pet Companion**. Skip this step if the prefab already has the component.
3. Check the Inspector to see how your pet will move. Set the size on the model. Face it along +Z with +Y up. If the origin sits above the floor, set **Height** to that distance.
4. Run **Build & Test** in the VRChat SDK. Open **Expressions → Pets → your pet's name**.

```text
Avatar  (VRC Avatar Descriptor, Humanoid Animator)
├── Armature
├── Body
└── Fawn  (Pet Companion)
    ├── Armature
    └── Body
```

Give each pet its own object name, display name and ID. Keep the ID stable if you rename a pet. Remove the model to remove its controls and parameters on the next build.

| Control | What it does |
| --- | --- |
| **Show** | Hides or shows the pet. It remembers your choice. |
| **Stay** | Holds the pet in place until you turn Stay off. |
| **Call** | Brings the pet back to you. Turn off **Stay** first. |

## Animation

Leave the slots empty for the first build. The Inspector shows which clips Pet Companion found and what it'll use for **Idle**, **Walk** and **Stay**.

| What the pet has | How it moves |
| --- | --- |
| A matching walk | It walks on its own, even after you stop. |
| A Humanoid rig without a walk | It copies your movements while following and stands when you stop. |
| A Generic rig or legacy Animation without a walk | It glides. You can add a walk made for its skeleton. |
| No rig or animation | It hovers and glides. |

**Want it to take its own steps?** Open **Animation clips → Walk** and drop in a looping walk. Use a full Humanoid clip for a Humanoid pet. For a Generic pet, use a clip with matching bone paths. The build copies the motion onto the pet and leaves your files alone.

[VRChat's SDK walk and run clips](https://creators.vrchat.com/avatars/#proxy-animations) are placeholders. Duplicating one in Unity gives you a single pose. Leave **Walk** empty to use **Copy Wearer Motion** on a Humanoid. Test this in VRChat with **Build & Test**.

When the pet copies your steps, it stops with you if it's in range. If you stop outside the follow distance, it waits 0.6 seconds and teleports back if you're still there. **Stay** keeps it in place.

### Clip settings

- **Detect Clips** looks at state names, clip names and FBX takes. You can point **Controller** or **Clip Library** at another source. Clips you assign by hand take priority.
- Add several clips to **Idle**, **Walk** or **Stay** to cycle through them. If there's no Stay animation, the pet uses its first idle.
- Your pet needs its own bones. Remove any Avatar Descriptor from the pet. Turn off **Optimize Game Objects** on animated FBXs. Use one Animator or legacy Animation component on the model or a child.
- The build copies bone and transform motion. Controller logic, events and face curves stay out.

If the feet slide, check **In Place** and **Motion Root**. Under **Stride speeds**, set **Authored Speed** to the distance a walk cycle covers in metres divided by its length in seconds.

## Interactions

Select the pet and turn on **Interactions → Enabled**. It's off by default. Add a **Replies** entry for each animation you have. Most missing replies use the first idle. **Reactions Toggle** gives you a switch in VRChat. **Stay** pauses interactions.

| What you want | What to try |
| --- | --- |
| A fist bump, head rub or lift on your palm | Turn on **Accept Touch**. Fit **Touch Height** to the middle of the pet and **Palm Height** to its resting pose. |
| Pick up the pet | Turn on **Allow Grabbing** and grab near the middle of its body. |
| Ride on your shoulder or back | Turn on **Ride On Shoulder**. For a back ride, check **Between Shoulders** and fit the offset to your avatar. Hold left thumbs up and right open for 0.8 seconds. Release and repeat to get down. |
| Send the pet somewhere | Turn on **Investigate Point**. Point your right index finger at the floor for about 0.7 seconds. Lower your hand once the pet turns. |
| Explore on its own | Turn on **Wander** and set **Idle Seconds**. Pointing and wandering both need an independent walk or glide. |
| Greet another pet | Give both pets the same **Greeting Tag**. Leave it empty to skip greetings. |
| Wait while you're away | Use **Watch When Away** for AFK and **Celebrate Return** for coming back after a long Stay. |
| Stumble on a long sprint | Assign a **Run** clip and a **Stumble** reply. |

### Hand gestures

To make your pet wave when you open both hands, add an entry to **Gestures**. Set **Left** and **Right** to **Open** and drop your wave into **Clip**. Hold the pose for a third of a second. Let go before you try it again.

You can mix signs and give each pair a sound. **Visitors** lets someone else trigger the same reply with their hands **Together** or **Apart**. Adjust the blue circles in the Scene view with **Visitor Scale** and **Visitor Offset**. Visitors need avatar interactions enabled. The pet can tell where their hands are. Only your own finger gestures are available.

### Sounds

Under **Sounds → Events**, pick **Idle** and drop in a clip. Set **Idle Index** to 0 for the first idle or 1 for the second. This works with Interactions off. Add several clips to the same event for variety.

For a voice reply, turn on **Interactions → Answer Voice** and add an **Answer** sound. Say something short and pause. The pet uses your volume and timing. It doesn't record your voice or recognise words. One answer covers every rhythm. You can give **Two Quick** or **Three Spaced** a different sound.

All sounds share one speaker. **Near** sets where the volume starts falling off. **Far** is where it goes quiet. Use **Stop On Exit** for sounds that should end with the pose.

## Following and limits

Change **Follow and recall** to adjust when the pet starts and stops. The default start distance is 1.65 m. A short delay lets you move around near that line. With its own walk the pet stops at 0.89 m. At 6.35 m it teleports back. Select it in the Scene view to see the distances.

The pet follows you up and down stairs and ramps. In **Ground and obstacles**, **Step Up** defaults to 30 cm and **Step Down** to 32 cm. These limits apply to each step, so you can change direction halfway up a flight. They stay the same when you resize your avatar in VRChat.

The pet follows the world's colliders. It can steer around a wall, but a closed door, a gap or a disconnected floor can still leave it stuck. Use **Call** to bring it back.

- **PC** gets the moving pet. **Android and iOS** keep the menu and synced parameters only.
- Each viewer calculates movement locally. The menu choices sync. The exact path can differ.
- Allow three synced booleans per pet. **Reactions Toggle** adds one. **Mute Toggle** adds one when the pet has sounds. The base setup also uses six raycasts, twenty constraints and two contact components. **Copy Wearer Motion** adds one or two rotation constraints per shared joint, up to 44 more. Assigning a walk or turning off the option skips these constraints. Check the whole avatar in the SDK.

Pointing uses a seventh raycast. Grabbing uses a PhysBone. Each visitor hand position adds two receivers. Turn off what you don't use.

For an extra submenu, assign a VRChat Expressions Menu to **Extras** and put the matching controller and parameters on the pet with Modular Avatar. For custom editor features, see [PetFeature](Runtime/PetFeature.cs). **Glass Tap**, **Glass Double Tap** and **Shaken** are for pets with a custom [rolling enclosure](Editor/InteractionRig.cs). You supply the model and its motions.

[Build and test the package](CONTRIBUTING.md) · [Report a problem](https://github.com/TylerFlar/Pet-Companion/issues)

## Licence

The code is [MIT licensed](LICENSE.txt). Keep the licence with copies of the code. Lycanworks reserves the [demo artwork](docs/media/NOTICE.md).
