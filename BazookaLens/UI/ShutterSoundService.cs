using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace BazookaLens.UI;

internal sealed class ShutterSoundService
{
    public const int NativeScreenshotSoundEffectId = 33;

    public unsafe bool TryPlayNativeShutterSound()
    {
        if (!PluginServices.Framework.IsInFrameworkUpdateThread)
        {
            _ = PluginServices.Framework.RunOnFrameworkThread(() => this.PlayOnFrameworkThread());
            return true;
        }

        return this.PlayOnFrameworkThread();
    }

    public void PlayIfEnabled(bool enabled)
    {
        if (enabled)
            this.TryPlayNativeShutterSound();
    }

    private unsafe bool PlayOnFrameworkThread()
    {
        try
        {
            var module = RaptureAtkModule.Instance();
            if (module is null)
                return false;

            AtkValue result = default;
            module->PlaySoundEffect(&result, NativeScreenshotSoundEffectId);
            return true;
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "Failed to play native FF14 screenshot sound.");
            return false;
        }
    }
}
