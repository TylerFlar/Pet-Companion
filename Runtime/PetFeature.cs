using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Lycanworks.Pets
{
    // Feature assets are build inputs. Only their output reaches VRChat.
    public abstract class PetFeature : ScriptableObject
    {
#if UNITY_EDITOR
        public abstract void Install(PetCompanion settings, GameObject attachment,
                                     VRCExpressionsMenu controls, bool controlsOnly);
#endif
    }
}
