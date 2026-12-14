namespace StereoKeeper.Core;

/// <summary>A playback endpoint as the headset matching sees it.</summary>
/// <param name="ContainerId">The physical device it belongs to; <c>null</c> for built-in or unknown devices.</param>
/// <param name="Channels">The device format's channel count, when Windows reports it.</param>
/// <param name="FilterIds">The kernel-streaming filters the endpoint is connected to.</param>
public sealed record PlaybackEndpoint(
    string Id,
    Guid? ContainerId,
    bool Active,
    int? Channels,
    IReadOnlyList<string> FilterIds);

/// <summary>What the auto mode can do for one headset microphone.</summary>
/// <param name="Skip">The headset plays only mono: there is no stereo to bring back.</param>
/// <param name="Stereo">The headset's stereo playback endpoint, when one is known.</param>
public sealed record HeadsetStereoMatch(bool Skip, PlaybackEndpoint? Stereo);

/// <summary>
/// Finds the stereo side of the headset that owns a Hands-Free microphone. Both sides share the
/// device container. On Windows 11 the stereo side is the unified playback endpoint; on Windows 10
/// it is the "Headphones" (A2DP) endpoint, next to a mono "Headset" endpoint that plays through the
/// Hands-Free filter itself.
/// </summary>
public static class HeadsetStereo
{
    public static HeadsetStereoMatch Match(Guid? containerId, string handsFreeFilterId, IEnumerable<PlaybackEndpoint> playback)
    {
        ArgumentNullException.ThrowIfNull(playback);

        // Without a container nothing ties playback to this headset: keep the restore, guard nothing.
        if (containerId is null)
            return new HeadsetStereoMatch(false, null);

        var sameHeadset = playback.Where(endpoint => endpoint.ContainerId == containerId).ToList();

        // Only clear evidence (every playback endpoint of the headset is mono) skips it; anything
        // unknown keeps the restore available.
        if (sameHeadset.Count > 0 && sameHeadset.All(endpoint => endpoint.Channels == 1))
            return new HeadsetStereoMatch(true, null);

        // Playback through the Hands-Free filter itself is the call side, never the stereo side.
        var stereo = sameHeadset
            .Where(endpoint => !endpoint.FilterIds.Contains(handsFreeFilterId, StringComparer.OrdinalIgnoreCase))
            .Where(endpoint => endpoint.Channels is null or >= 2)
            .OrderByDescending(endpoint => endpoint.Active)
            .ThenByDescending(endpoint => endpoint.Channels is not null)
            .FirstOrDefault();

        return new HeadsetStereoMatch(false, stereo);
    }
}
