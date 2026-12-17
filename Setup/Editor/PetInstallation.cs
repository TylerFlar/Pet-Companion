using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lycanworks.Pets
{
    // Keep this menu available in a project where the VRChat assemblies are still missing.
    public static class PetInstallation
    {
        public static string[] Missing()
        {
            var packages = new List<string>();
#if !LWP_AVATARS
            packages.Add("VRChat SDK - Avatars 3.10.6+");
#endif
#if !LWP_MA
            packages.Add("Modular Avatar 1.19.5+");
#endif
#if !LWP_NDMF
            packages.Add("NDMF 1.15.1+");
#endif
            return packages.ToArray();
        }

        [InitializeOnLoadMethod]
        static void OnLoad()
        {
            if (Missing().Length > 0 && !SessionState.GetBool("Lycanworks.Pets.Checked", false))
            {
                SessionState.SetBool("Lycanworks.Pets.Checked", true);
                Debug.LogWarning(Report());
            }
        }

        static string Report()
        {
            var missing = Missing();
            if (missing.Length != 0)
                return "Pet Companion needs these packages in Creator Companion.\n\n" + string.Join("\n", missing);
            if (Type.GetType("Lycanworks.Pets.PetCompanion, Lycanworks.Pets") == null ||
                Type.GetType("Lycanworks.Pets.PetPlugin, Lycanworks.Pets.Editor") == null)
                return "Import the complete Pet Companion package and check the Console for compile errors.";
            return "Pet Companion is installed. Put the pet model directly under your avatar, then add Pet Companion to the model.";
        }

        [MenuItem("Lycanworks/Pet Companion/Check installation")]
        public static void Check()
        {
            if (Application.isBatchMode) Debug.Log("PETKIT " + Report());
            else EditorUtility.DisplayDialog("Pet Companion", Report(), "OK");
        }
    }
}
