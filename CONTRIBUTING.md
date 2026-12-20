# Building Pet Companion

The Unity package and Creator Companion ZIP come from the same `Editor`, `Runtime` and `Setup` files. Keep every Unity `.meta` file with its asset. Keep the project you use for testing outside this checkout.

## Check a change

From the repository root, run these commands with Python 3.10 or newer and a .NET SDK.

```sh
dotnet run --project Tools/Syntax --configuration Release
python3 -m unittest discover -s Tools -v
python3 Tools/package.py
```

The first command checks C# syntax for the player, the editor, an Avatars project and an Android build. The Python tests compare both archives to the source tree, exercise a version upgrade and reject broken metadata. The downloads go in `dist/`.

## Test in Unity

Use a disposable Creator Companion Avatars project with the [dependencies](README.md#install) installed. The test opens scenes and writes sample assets.

1. Import `dist/Pet-Companion.unitypackage`. To check the VPM ZIP separately, extract its contents to `Packages/dev.lycanworks.pet-companion` in a second clean project.
2. Copy `Tests/Kit*.cs` and `Preview/PetYard.cs` to `Assets/Editor` in each project. Leave the test scripts out of the installers.
3. With the projects closed, run the Unity executable once per project. Replace the example paths below.

```sh
Unity -batchmode -buildTarget Win64 -projectPath "/path/to/test-project" -executeMethod KitSmoke.RunAll -logFile "/path/to/test.log"
Unity -batchmode -buildTarget Win64 -projectPath "/path/to/test-project" -executeMethod KitTerrain.Run -logFile "/path/to/terrain.log"
```

The test exits Unity on its own. Leave off `-quit` so the playback check has time to run. Look for `PETKIT Returned to Edit Mode with result 0`. The checks use the SDK's example robot, a generated test pet and the installed framework. They cover menu installation and removal, two pets, rig isolation, mobile controls, automatic clip selection, live Humanoid joints, animation playback, staying in place and recall. They also check gesture conflicts, hold and release, visitor contacts, sound variations, Mute and the voice reply fallback.

For a manual check, build an avatar with the VRChat SDK's **Build & Test**. Try **Stay**, walk away, release **Stay** and use **Call**. Test an unanimated Humanoid with **Copy Wearer Motion** on, then assign a full walk. Stop out of range. With live motion the pet should pause and return. With a walk clip it should catch up on foot. Remove the pet and check the avatar again.

Run the two commands in order. The terrain test drives the wearer through flights of stairs, a landing, ramps and a reversal. It also checks different avatar sizes and the stopping distance before a gap or a drop. Look for `TERRAIN result 0`. To run a subset, add `-courses up,down,turnUp,turnDown`. To check a particular model, add `-terrainPrefab Assets/Example/Pet.prefab` and optionally `-terrainToggle Name`.

## Cut a release

1. Update `version` and both version numbers in `url` in `package.json`. Add `docs/releases/X.Y.Z.md`.
2. Run the checks above. Merge the change into `main` and wait for the package job to pass.
3. Tag that commit `vX.Y.Z` and push the tag. Use a new, higher stable version each time.

Only a pushed version tag publishes. Branches, pull requests and manual runs produce test artifacts. A release includes the Unity package, the matching VPM ZIP, `SHA256SUMS` and a VPM listing with the previous versions. Keep old release assets available so pinned projects can still install them.

The hosted checks cover syntax and packaging. Unity compilation and playback run locally.
