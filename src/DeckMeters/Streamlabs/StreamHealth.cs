namespace DeckMeters.Streamlabs;

/// <param name="Bitrate">In kbit per second, 0 while not streaming.</param>
/// <param name="DroppedPercent">Share of all frames of this stream, 0 to 100.</param>
internal sealed record StreamHealth(double Bitrate, double DroppedFrames, double DroppedPercent);
