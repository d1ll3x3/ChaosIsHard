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
    [BepInPlugin(Guid, "Chaos Is Hard", "1.1.0")]
    public class ChaosPlugin : BasePlugin
    {
        public const string Guid = "com.dani.chaosishard";

        internal static ChaosPlugin Instance { get; private set; }
        internal static ManualLogSource Logger { get; private set; }
        internal static ChaosSettings Settings { get; private set; }
        internal static EffectRunner Runner { get; private set; }

        /// <summary>Where the config and the presets live: the mod's own folder.</summary>
        internal static string DataFolder { get; private set; }

        public override void Load()
        {
            Instance = this;
            Logger = Log;

            // The config file lives next to the dll instead of BepInEx\config, so the whole
            // mod is one folder you can copy between installs and keep your binds.
            DataFolder = Path.GetDirectoryName(typeof(ChaosPlugin).Assembly.Location) ?? Paths.ConfigPath;
            string path = Path.Combine(DataFolder, "ChaosIsHard.cfg");

            Settings = new ChaosSettings(new ConfigFile(path, true));
            Settings.Validate();

            Runner = new EffectRunner(Settings);

            // Has to come after the settings exist and before anything can edit them: it
            // watches for changes so the host pushes them out the moment they happen.
            ChaosNetwork.Start(Settings);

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
            SharedAssetGuard.RestoreVanilla(null);
            Settings?.Save();
            return true;
        }
    }
}
