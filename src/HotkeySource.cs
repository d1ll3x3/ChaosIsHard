namespace ChaosIsHard
{
    /// <summary>
    /// Turns key presses into commands. It is a command source like any other rather than
    /// a special path into the runner, so adding a Twitch source later changes nothing here.
    /// </summary>
    internal sealed class HotkeySource : IChaosCommandSource
    {
        private ChaosSettings settings;

        public string Name => "hotkey";

        public void Start(ChaosSettings chaosSettings) => settings = chaosSettings;

        public void Stop() => settings = null;

        /// <summary>Called once per frame from the behaviour's Update.</summary>
        public void Poll()
        {
            if (settings == null)
            {
                return;
            }

            if (settings.LogAllKeyPresses.Value)
            {
                InputReader.LogPressedKeys();
            }

            foreach (EffectDef def in EffectCatalog.All)
            {
                EffectOptions options = settings.Effects[def.Id];

                if (!options.Enabled.Value)
                {
                    continue;
                }

                if (InputReader.WasPressedThisFrame(options.Key.Value))
                {
                    ChaosCommandQueue.Enqueue(new ChaosCommand(def.Id, Name));
                }
            }
        }
    }
}
