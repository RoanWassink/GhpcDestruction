using FMODUnity;
using UnityEngine;

namespace GhpcDestruction.GameTest
{
    /// <summary>Test bed only. Keeps a background run silent without touching the player's saved volume settings.</summary>
    static class Silence
    {
        /// <summary>Called every frame: the game unmutes its own master bus after each scene load, so this mutes the mixer output behind it.</summary>
        public static void Apply()
        {
            AudioListener.volume = 0f;
            if (!RuntimeManager.IsInitialized) return;
            if (RuntimeManager.CoreSystem.getMasterChannelGroup(out var master) == FMOD.RESULT.OK) master.setMute(true);
        }
    }
}
