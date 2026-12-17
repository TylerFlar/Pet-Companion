# Pet Companion

[Download the Unity package](https://github.com/TylerFlar/Pet-Companion/releases/latest/download/Pet-Companion.unitypackage) · [Install with Creator Companion](#creator-companion) · [Release notes](https://github.com/TylerFlar/Pet-Companion/releases) · [![Package checks](https://github.com/TylerFlar/Pet-Companion/actions/workflows/release.yml/badge.svg?branch=main)](https://github.com/TylerFlar/Pet-Companion/actions/workflows/release.yml)

Give your VRChat avatar a pet. It waits while you shift around, follows when you walk away and comes back if you get too far ahead.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/media/follow.png">
  <img src="docs/media/follow.gif" alt="A miniature Juniper in red follows Juniper through the snow. She stays behind as Juniper walks away, then returns when called." width="704">
</picture>

*Both models are Juniper Cerva. The small one uses the generated Humanoid stride. Bring your own model when you install Pet Companion.*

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
3. Check the rig and clips shown in the Inspector. Set the size on the model. It should face forward along +Z with +Y up. Set **Height** to the distance from the floor to its origin.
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

Give the pet its own bones. Remove any Avatar Descriptor from the pet and turn off **Optimize Game Objects** on animated FBXs. You can put one Animator or legacy Animation component on the model or on a child.

| Model | What happens when you leave the clip slots empty |
| --- | --- |
| Humanoid | Uses matching animations. A mapped biped can idle, walk and run without clips. |
| Generic or legacy Animation | Looks for matching transform clips on the pet. Supply a walk for your rig if it glides. |
| Static model | Hovers in place and glides along behind you. |

Open **Animation clips** to set the playback order. Drag in several idle, walk or stay clips to cycle through them. An empty Stay slot falls back to the first idle if there's no matching clip.

**Detect Clips** checks state names, clip names and embedded FBX takes. You can supply a different **Controller** or **Clip Library**. Manual slots win. The build reads motion from the clips and leaves out controller logic, events and face curves.

If the feet slide, check **In Place** and **Motion Root**. Under **Stride speeds**, set **Authored Speed** to the distance a walk cycle covers in metres divided by its length in seconds.

## Following and limits

Change **Follow and recall** to adjust when the pet starts and stops. The default start distance is 1.65 m. A short delay lets you move around near that line. The pet stops at 0.89 m and comes back at 6.35 m. Select it in the Scene view to see the distances.

The pet looks ahead for obstacles and drops. It can steer around a wall, but a closed room or a gap between floors can still leave it stuck. Use **Call** to bring it back.

- **PC** gets the moving pet. **Android and iOS** keep the menu and synced parameters only.
- Each viewer calculates movement locally. The menu choices sync. The exact path can differ.
- Allow three synced booleans per pet. The base setup also uses four raycasts, sixteen constraints and two contact components. Check the whole avatar in the SDK.

For an extra submenu, assign a VRChat Expressions Menu to **Extras** and put the matching controller and parameters on the pet with Modular Avatar. For custom editor features, see [PetFeature](Runtime/PetFeature.cs).

[Build and test the package](CONTRIBUTING.md) · [Report a problem](https://github.com/TylerFlar/Pet-Companion/issues)

## Licence

The code is [MIT licensed](LICENSE.txt). Keep the licence with copies of the code. Lycanworks reserves the [demo artwork](docs/media/NOTICE.md).
