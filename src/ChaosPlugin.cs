using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using ChaosIsHard.Effects;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ChaosIsHard
{
    [BepInPlugin(Guid, "Chaos Is Hard", "1.0.0")]
    public class ChaosPlugin : BasePlugin
    {
        public const string Guid = "com.dani.chaosishard";

        internal static ChaosPlugin Instance { get; private set; }
        internal static ManualLogSource Logger { get; private set; }
        internal static ChaosSettings Settings { get; private set; }
        internal static EffectRunner Runner { get; private set; }

        public override void Load()
        {
            Instance = this;
            Logger = Log;

            // The config file lives next to the dll instead of BepInEx\config, so the whole
            // mod is one folder you can copy between installs and keep your binds.
            string folder = Path.GetDirectoryName(typeof(ChaosPlugin).Assembly.Location);
            string path = Path.Combine(folder ?? Paths.ConfigPath, "ChaosIsHard.cfg");

            Settings = new ChaosSettings(new ConfigFile(path, true));
            Settings.Validate();

            Runner = new EffectRunner(Settings);

            ClassInjector.RegisterTypeInIl2Cpp<ChaosBehaviour>();

            var host = new GameObject("ChaosIsHard");
            Object.DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            host.AddComponent<ChaosBehaviour>();

            Logger.LogInfo($"Loaded. {Settings.Summary()}. " +
                           $"Menu={Settings.MenuKey.Value} Panic={Settings.PanicKey.Value}");
            Logger.LogInfo($"Settings file: {path}");
        }

        public override bool Unload()
        {
            // Last chance to put the shared player settings asset back before the mod goes
            // away with an effect still applied.
            Runner?.RevertAll("unload");
            Settings?.Save();
            return true;
        }
    }
}
