namespace DeckMeters.VoiceMeeter;

/// <summary>
/// Which input channels belong to a strip, from the tables in VoicemeeterRemote.h: hardware strips have
/// 2 channels, virtual strips 8.
/// </summary>
public static class VoiceMeeterLayout
{
    private const int HardwareChannels = 2;
    private const int VirtualChannels = 8;

    /// <param name="edition">1 is VoiceMeeter, 2 Banana, 3 Potato, as the Remote API reports it.</param>
    /// <param name="strip">Counted from the left, starting at 1.</param>
    /// <returns>Null when this edition does not have the strip.</returns>
    public static (int First, int Count)? Channels(int edition, int strip)
    {
        var (hardware, total) = edition switch
        {
            1 => (2, 3),
            2 => (3, 5),
            3 => (5, 8),
            _ => (0, 0),
        };
        if (strip < 1 || strip > total)
        {
            return null;
        }

        return strip <= hardware
            ? ((strip - 1) * HardwareChannels, HardwareChannels)
            : ((hardware * HardwareChannels) + ((strip - hardware - 1) * VirtualChannels), VirtualChannels);
    }
}
