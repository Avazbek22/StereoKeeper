using System.Diagnostics;

namespace StereoKeeper.Core;

/// <summary>A connected headset microphone and the Hands-Free audio driver filter behind it.</summary>
/// <param name="FilterId">The device id of the Hands-Free kernel-streaming filter.</param>
/// <param name="MicrophoneId">The capture endpoint that exists while Hands-Free is connected.</param>
/// <param name="StereoEndpointId">The stereo playback endpoint of the same headset, when known.</param>
/// <param name="StereoFilterId">The filter behind <paramref name="StereoEndpointId"/> that accepts the requests, when known.</param>
public sealed record HandsFreeLink(
    string FilterId,
    string MicrophoneId,
    string MicrophoneName,
    string? StereoEndpointId = null,
    string? StereoFilterId = null);

public enum HandsFreeRequest
{
    Disconnect,
    Reconnect
}

public enum HandsFreeRequestStatus
{
    Sent,

    /// <summary>The driver does not implement the Bluetooth audio one-shot requests.</summary>
    NotSupported,

    Failed
}

public sealed record HandsFreeRequestResult(HandsFreeRequestStatus Status, string? Error = null)
{
    public static HandsFreeRequestResult Sent { get; } = new(HandsFreeRequestStatus.Sent);
}

/// <summary>
/// The Hands-Free connections of the connected headsets and the two one-shot requests
/// (KSPROPERTY_ONESHOT_DISCONNECT and KSPROPERTY_ONESHOT_RECONNECT) that every Bluetooth HFP audio
/// driver must support. They work for a standard user: no administrator rights, no UAC.
/// </summary>
public interface IHandsFreeLinks
{
    /// <summary>The headsets whose microphone is connected now and has stereo to bring back.</summary>
    IReadOnlyList<HandsFreeLink> Find();

    HandsFreeRequestResult Send(HandsFreeLink link, HandsFreeRequest request);

    bool IsMicrophoneActive(HandsFreeLink link);

    /// <summary>False when the stereo endpoint is unknown or not active.</summary>
    bool IsStereoActive(HandsFreeLink link);

    /// <summary>Asks the headset's stereo connection to connect again (the Sound control panel's Connect).</summary>
    HandsFreeRequestResult ReconnectStereo(HandsFreeLink link);
}

public enum HandsFreeReconnectStatus
{
    /// <summary>Hands-Free was disconnected and connected again: the headset plays stereo, the microphone is back.</summary>
    Reconnected,

    /// <summary>No connected headset has a Hands-Free microphone with stereo to bring back.</summary>
    NoHandsFree,

    /// <summary>The headset driver does not support the requests; another way is needed.</summary>
    NotSupported,

    Failed
}

public sealed record HandsFreeReconnectResult(
    HandsFreeReconnectStatus Status,
    IReadOnlyList<string> Microphones,
    TimeSpan Duration,
    string? Error = null)
{
    public bool Succeeded => Status == HandsFreeReconnectStatus.Reconnected;
}

public interface IHandsFreeReconnector
{
    /// <summary>
    /// True when an earlier call left a headset microphone or stereo connection that did not come
    /// back; <see cref="ReconnectMissing"/> asks for it again.
    /// </summary>
    bool HasMissingMicrophones { get; }

    /// <summary>Disconnects and reconnects Hands-Free. Blocks for a few seconds; call it off the UI thread.</summary>
    HandsFreeReconnectResult Reconnect();

    /// <summary>
    /// Sends the reconnect request again to whatever did not come back, without disconnecting
    /// anything. Blocks; call it off the UI thread.
    /// </summary>
    HandsFreeReconnectResult ReconnectMissing();

    /// <summary>Stops trying to bring back what is missing (the user has to reconnect the headset).</summary>
    void ForgetMissingMicrophones();
}

/// <summary>
/// Brings back stereo without administrator rights: it disconnects only the Hands-Free part of the
/// headset, so Windows falls back to A2DP stereo, and connects it again so the headset microphone
/// stays available for the next call. The stereo connection itself is not touched, but it is
/// checked: some headsets drop it together with Hands-Free, and then it is reconnected as well.
/// </summary>
/// <remarks>
/// Whatever happens after a disconnect request (an error, a timeout), the reconnect is always
/// attempted: the user must never be left without the headset microphone or without sound. What
/// still does not come back is remembered, so the caller can ask for it again later
/// (<see cref="ReconnectMissing"/>). Calls are expected one at a time.
/// </remarks>
public sealed class HandsFreeReconnector : IHandsFreeReconnector
{
    private const string MicrophoneNotBackError = "The headset microphone did not come back after reconnecting Hands-Free.";
    private const string StereoNotBackError = "The stereo connection of the headphones did not come back after reconnecting Hands-Free.";

    private readonly IHandsFreeLinks _links;
    private readonly Func<TimeSpan> _elapsed;
    private readonly Action<TimeSpan> _wait;
    private readonly Lock _missingLock = new();
    private readonly List<Missing> _missing = [];

    public HandsFreeReconnector(IHandsFreeLinks links)
        : this(links, StopwatchClock(), Thread.Sleep)
    {
    }

    /// <param name="elapsed">A monotonic clock; replaceable in tests together with <paramref name="wait"/>.</param>
    internal HandsFreeReconnector(IHandsFreeLinks links, Func<TimeSpan> elapsed, Action<TimeSpan> wait)
    {
        ArgumentNullException.ThrowIfNull(links);
        _links = links;
        _elapsed = elapsed;
        _wait = wait;
    }

    private enum Part
    {
        Microphone,
        Stereo
    }

    /// <summary>How long the microphone may take to disappear after the disconnect request.</summary>
    public TimeSpan DisconnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>A short pause between disconnect and reconnect so the driver settles.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>How long one reconnect request may take to bring the microphone (or stereo) back.</summary>
    public TimeSpan ReconnectTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Reconnect requests per connection, each followed by up to <see cref="ReconnectTimeout"/> of waiting.</summary>
    public int ReconnectAttempts { get; init; } = 3;

    /// <summary>How long stereo may take to return by itself once Hands-Free is back, before it is asked for.</summary>
    public TimeSpan StereoSettle { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    public bool HasMissingMicrophones
    {
        get
        {
            lock (_missingLock)
                return _missing.Count > 0;
        }
    }

    public HandsFreeReconnectResult Reconnect()
    {
        var started = _elapsed();

        // One filter gets one request, even if Windows shows it behind two microphones.
        var links = _links.Find().DistinctBy(link => link.FilterId, StringComparer.OrdinalIgnoreCase).ToList();
        var names = Names(links);
        if (links.Count == 0)
            return new HandsFreeReconnectResult(HandsFreeReconnectStatus.NoHandsFree, names, TimeSpan.Zero);

        // Whatever was missing since an earlier attempt and is back now needs no more requests.
        ForgetWhatIsBack();

        // Only stereo that plays now is guarded; a headset that was not playing stereo is left as it was.
        var stereoBefore = links.Where(link => link.StereoEndpointId is not null && IsUp(new Missing(link, Part.Stereo))).ToList();

        var disconnected = new List<HandsFreeLink>();
        HandsFreeReconnectResult? early = null;
        string? error = null;
        try
        {
            foreach (var link in links)
            {
                var sent = _links.Send(link, HandsFreeRequest.Disconnect);
                if (sent.Status == HandsFreeRequestStatus.Sent)
                {
                    disconnected.Add(link);
                    continue;
                }

                // Nothing more is disconnected; whatever already was is reconnected below.
                var status = sent.Status == HandsFreeRequestStatus.NotSupported && disconnected.Count == 0
                    ? HandsFreeReconnectStatus.NotSupported
                    : HandsFreeReconnectStatus.Failed;
                early = new HandsFreeReconnectResult(status, names, TimeSpan.Zero, sent.Error);
                break;
            }

            if (early is null &&
                !WaitUntil(() => disconnected.All(link => !_links.IsMicrophoneActive(link)), DisconnectTimeout))
            {
                // The driver accepted the request but kept Hands-Free: nothing changed for the user.
                error = "The headset driver did not disconnect Hands-Free.";
            }

            _wait(SettleDelay);
        }
        finally
        {
            var missing = Restore(disconnected.Select(link => new Missing(link, Part.Microphone)).ToList());
            missing.AddRange(CheckStereo(stereoBefore.Where(disconnected.Contains).ToList()));
            if (missing.Count > 0)
            {
                Remember(missing);
                error = Describe(missing);
            }
        }

        var duration = _elapsed() - started;
        if (early is not null)
            return early with { Duration = duration, Error = error ?? early.Error };

        return error is null
            ? new HandsFreeReconnectResult(HandsFreeReconnectStatus.Reconnected, names, duration)
            : new HandsFreeReconnectResult(HandsFreeReconnectStatus.Failed, names, duration, error);
    }

    public HandsFreeReconnectResult ReconnectMissing()
    {
        var started = _elapsed();
        List<Missing> missing;
        lock (_missingLock)
        {
            missing = [.. _missing];
            _missing.Clear();
        }

        var names = Names(missing.Select(item => item.Link));
        if (missing.Count == 0)
            return new HandsFreeReconnectResult(HandsFreeReconnectStatus.NoHandsFree, names, TimeSpan.Zero);

        // Whatever came back by itself in the meantime is left alone; the microphone goes first.
        var pending = missing.Where(item => !IsUp(item)).ToList();
        var stillMissing = Restore(pending.Where(item => item.Part == Part.Microphone).ToList());
        stillMissing.AddRange(Restore(pending.Where(item => item.Part == Part.Stereo).ToList()));
        Remember(stillMissing);

        var duration = _elapsed() - started;
        return stillMissing.Count == 0
            ? new HandsFreeReconnectResult(HandsFreeReconnectStatus.Reconnected, names, duration)
            : new HandsFreeReconnectResult(HandsFreeReconnectStatus.Failed, names, duration, Describe(stillMissing));
    }

    public void ForgetMissingMicrophones()
    {
        lock (_missingLock)
            _missing.Clear();
    }

    /// <summary>Stereo that played before should play again; a headset that dropped it gets it back.</summary>
    private List<Missing> CheckStereo(List<HandsFreeLink> links)
    {
        if (links.Count == 0)
            return [];

        var stereo = links.Select(link => new Missing(link, Part.Stereo)).ToList();
        if (WaitUntil(() => stereo.All(IsUp), StereoSettle))
            return [];

        return Restore(stereo.Where(item => !IsUp(item)).ToList());
    }

    /// <summary>Sends the reconnect requests and waits; returns what is still not back.</summary>
    private List<Missing> Restore(List<Missing> items)
    {
        if (items.Count == 0)
            return [];

        // The first request goes to everything without asking first: this runs in a finally block,
        // possibly right after Windows Audio failed, and must not be skipped. A request that cannot
        // be delivered is not waited for.
        var waiting = items.Where(TrySendReconnect).ToList();
        for (var attempt = 1; ; attempt++)
        {
            if (WaitUntil(() => waiting.All(IsUp), ReconnectTimeout) || attempt >= ReconnectAttempts)
                break;

            foreach (var item in waiting.Where(item => !IsUp(item)))
                TrySendReconnect(item);
        }

        return items.Where(item => !IsUp(item)).ToList();
    }

    private bool TrySendReconnect(Missing item)
    {
        try
        {
            var result = item.Part == Part.Microphone
                ? _links.Send(item.Link, HandsFreeRequest.Reconnect)
                : _links.ReconnectStereo(item.Link);
            return result.Status == HandsFreeRequestStatus.Sent;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // One headset failing must not keep the request from the others.
            return false;
        }
    }

    private bool IsUp(Missing item)
    {
        try
        {
            return item.Part == Part.Microphone
                ? _links.IsMicrophoneActive(item.Link)
                : _links.IsStereoActive(item.Link);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Unknown counts as "not back yet": at worst one more reconnect request is sent.
            return false;
        }
    }

    private void Remember(List<Missing> items)
    {
        if (items.Count == 0)
            return;

        lock (_missingLock)
        {
            foreach (var item in items)
            {
                if (!_missing.Any(known => known.Part == item.Part && SameFilter(known.Link, item.Link)))
                    _missing.Add(item);
            }
        }
    }

    private void ForgetWhatIsBack()
    {
        List<Missing> known;
        lock (_missingLock)
            known = [.. _missing];

        var back = known.Where(IsUp).ToList();
        if (back.Count == 0)
            return;

        lock (_missingLock)
            _missing.RemoveAll(back.Contains);
    }

    private static string Describe(List<Missing> missing)
        => missing.Any(item => item.Part == Part.Stereo) ? StereoNotBackError : MicrophoneNotBackError;

    private static bool SameFilter(HandsFreeLink first, HandsFreeLink second)
        => string.Equals(first.FilterId, second.FilterId, StringComparison.OrdinalIgnoreCase);

    private static List<string> Names(IEnumerable<HandsFreeLink> links)
        => links.Select(link => link.MicrophoneName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = _elapsed() + timeout;
        while (true)
        {
            if (condition())
                return true;

            if (_elapsed() >= deadline)
                return false;

            _wait(PollInterval);
        }
    }

    private static Func<TimeSpan> StopwatchClock()
    {
        var stopwatch = Stopwatch.StartNew();
        return () => stopwatch.Elapsed;
    }

    private readonly record struct Missing(HandsFreeLink Link, Part Part);
}
