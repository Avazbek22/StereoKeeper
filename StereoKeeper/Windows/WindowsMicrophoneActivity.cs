using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using StereoKeeper.App;
using StereoKeeper.Core;
using static StereoKeeper.Windows.CoreAudioInterop;

namespace StereoKeeper.Windows;

/// <summary>
/// Subscribes to the WASAPI session events of the headset microphones, so a recording is noticed
/// the moment it starts, even when it ends before the next status check.
/// </summary>
/// <remarks>
/// <para>
/// All COM work (subscribing, enumerating sessions, unsubscribing) happens on one dedicated MTA
/// thread. The callbacks arrive on Windows Audio's threads and only set a flag and wake that thread
/// or the status monitor; they never block and never throw.
/// </para>
/// <para>
/// Windows sends session notifications only to a client that has enumerated the sessions once, and
/// a subscription dies with its endpoint (a restore removes and re-adds the microphone), so the
/// sessions are enumerated before subscribing and everything is renewed after a disconnection, on
/// <see cref="Reset"/>, and every 30 seconds as a safety net. If anything here fails, the auto mode
/// simply keeps working on its regular status checks.
/// </para>
/// </remarks>
public sealed class WindowsMicrophoneActivity : IMicrophoneActivity
{
    private static readonly TimeSpan ResyncInterval = TimeSpan.FromSeconds(30);

    private readonly Thread _worker;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, EndpointWatch> _endpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly SessionSink _sink;
    private string[] _requested = [];
    private bool _resetRequested;
    private volatile bool _resyncRequested;
    private volatile bool _disposed;
    private bool _failureLogged;
    private int _activity;

    public WindowsMicrophoneActivity()
    {
        _sink = new SessionSink(this);
        _worker = new Thread(Run) { IsBackground = true, Name = "StereoKeeper microphone activity" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public event EventHandler? Changed;

    public void Watch(IReadOnlyCollection<string> endpointIds)
    {
        ArgumentNullException.ThrowIfNull(endpointIds);

        lock (_lock)
        {
            if (endpointIds.Count == _requested.Length &&
                endpointIds.All(id => _requested.Contains(id, StringComparer.OrdinalIgnoreCase)))
            {
                return;
            }

            _requested = [.. endpointIds];
        }

        Wake();
    }

    public bool TakeActivity() => Interlocked.Exchange(ref _activity, 0) != 0;

    public void Reset()
    {
        lock (_lock)
            _resetRequested = true;

        Wake();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Wake();

        // The worker unsubscribes from Windows Audio before it ends.
        if (_worker.Join(TimeSpan.FromSeconds(3)))
            _wake.Dispose();
    }

    /// <summary>Called from Windows Audio's threads: an app started recording.</summary>
    internal void OnRecordingStarted()
    {
        Interlocked.Exchange(ref _activity, 1);
        RaiseChanged();
    }

    /// <summary>Called from Windows Audio's threads: a session changed its state.</summary>
    internal void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A handler must never break Windows Audio's thread.
        }
    }

    /// <summary>Called from Windows Audio's threads: a new session appears; subscribe to it soon.</summary>
    internal void OnSessionCreated() => Wake();

    /// <summary>Called from Windows Audio's threads: a session or its device went away; renew everything.</summary>
    internal void OnSessionDisconnected()
    {
        _resyncRequested = true;
        Wake();
    }

    private void Wake()
    {
        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
            // A late callback after shutdown.
        }
    }

    private void Run()
    {
        var comInitialized = CoInitializeEx(IntPtr.Zero, CoinitMultithreaded);
        var notification = IntPtr.Zero;
        var events = IntPtr.Zero;
        try
        {
            notification = CreateInterface(typeof(IAudioSessionNotification).GUID);
            events = CreateInterface(typeof(IAudioSessionEvents).GUID);

            while (!_disposed)
            {
                try
                {
                    Sync(notification, events);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    if (!_failureLogged)
                    {
                        _failureLogged = true;
                        CrashLog.Write("Microphone activity: subscribing failed; status checks still work", exception);
                    }

                    _resyncRequested = true;
                }

                _wake.WaitOne(ResyncInterval);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // This is a background thread: an escaping exception would end the process.
            CrashLog.Write("Microphone activity: the watcher stopped; status checks still work", exception);
        }
        finally
        {
            UnwatchAll(notification, events);
            if (notification != IntPtr.Zero)
                Marshal.Release(notification);
            if (events != IntPtr.Zero)
                Marshal.Release(events);
            if (comInitialized >= 0)
                CoUninitialize();
        }
    }

    private IntPtr CreateInterface(Guid interfaceId)
    {
        var unknown = CoreAudioInterop.ComWrappers.GetOrCreateComInterfaceForObject(_sink, CreateComInterfaceFlags.None);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, interfaceId, out var pointer));
            return pointer;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    private void Sync(IntPtr notification, IntPtr events)
    {
        string[] requested;
        bool reset;
        lock (_lock)
        {
            requested = _requested;
            reset = _resetRequested;
            _resetRequested = false;
        }

        if (reset || _resyncRequested)
        {
            _resyncRequested = false;
            UnwatchAll(notification, events);
        }

        foreach (var id in _endpoints.Keys.Where(id => !requested.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList())
            Unwatch(id, notification, events);

        if (requested.Length == 0)
            return;

        if (CoCreateInstance(in MMDeviceEnumeratorClsid, IntPtr.Zero, ClsctxAll, typeof(IMMDeviceEnumerator).GUID, out var rawEnumerator) < 0)
            return;

        using var enumerator = ComRef<IMMDeviceEnumerator>.TryWrap(rawEnumerator);
        if (enumerator is null)
            return;

        foreach (var id in requested)
        {
            if (!_endpoints.TryGetValue(id, out var watch))
            {
                watch = WatchEndpoint(enumerator.Value, id, notification);
                if (watch is null)
                    continue;

                _endpoints[id] = watch;
            }

            SyncSessions(watch, events);
        }
    }

    private static EndpointWatch? WatchEndpoint(IMMDeviceEnumerator enumerator, string id, IntPtr notification)
    {
        if (enumerator.GetDevice(id, out var rawDevice) < 0)
            return null;

        using var device = ComRef<IMMDevice>.TryWrap(rawDevice);
        if (device is null ||
            device.Value.Activate(typeof(IAudioSessionManager2).GUID, ClsctxAll, IntPtr.Zero, out var rawManager) < 0)
        {
            return null;
        }

        var manager = ComRef<IAudioSessionManager2>.TryWrap(rawManager);
        if (manager is null)
            return null;

        // Windows notifies only clients that have enumerated the sessions once.
        if (manager.Value.GetSessionEnumerator(out var rawSessions) >= 0)
            ComRef<IAudioSessionEnumerator>.TryWrap(rawSessions)?.Dispose();

        return new EndpointWatch(manager, manager.Value.RegisterSessionNotification(notification) >= 0);
    }

    private void SyncSessions(EndpointWatch watch, IntPtr events)
    {
        if (watch.Manager.Value.GetSessionEnumerator(out var rawSessions) < 0)
            return;

        using var sessions = ComRef<IAudioSessionEnumerator>.TryWrap(rawSessions);
        if (sessions is null || sessions.Value.GetCount(out var count) < 0)
            return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
        {
            if (sessions.Value.GetSession(index, out var rawSession) < 0)
                continue;

            var session = ComRef<IAudioSessionControl2>.TryWrap(rawSession);
            if (session is null)
                continue;

            var key = session.Value.GetSessionInstanceIdentifier(out var rawKey) >= 0 ? TakeString(rawKey) : null;
            if (key is null || !seen.Add(key) || watch.Sessions.ContainsKey(key) || watch.Ignored.Contains(key))
            {
                session.Dispose();
                continue;
            }

            if (!IsAppSession(session.Value) || session.Value.RegisterAudioSessionNotification(events) < 0)
            {
                watch.Ignored.Add(key);
                session.Dispose();
                continue;
            }

            watch.Sessions[key] = session;

            // Already recording when first seen: it started before it could be watched.
            if (session.Value.GetState(out var state) >= 0 && state == AudioSessionStateActive)
                OnRecordingStarted();
        }

        foreach (var key in watch.Sessions.Keys.Where(key => !seen.Contains(key)).ToList())
        {
            var session = watch.Sessions[key];
            _ = session.Value.UnregisterAudioSessionNotification(events);
            session.Dispose();
            watch.Sessions.Remove(key);
        }

        watch.Ignored.IntersectWith(seen);
    }

    /// <summary>Recordings of apps only: not the system sounds, not Windows itself, not this app.</summary>
    private static bool IsAppSession(IAudioSessionControl2 session)
    {
        if (session.IsSystemSoundsSession() == SOk)
            return false;

        var hr = session.GetProcessId(out var processId);
        return (hr == SOk || hr == AudclntSNoSingleProcess) &&
               processId != 0 &&
               processId != (uint)Environment.ProcessId;
    }

    private void UnwatchAll(IntPtr notification, IntPtr events)
    {
        foreach (var id in _endpoints.Keys.ToList())
            Unwatch(id, notification, events);
    }

    private void Unwatch(string id, IntPtr notification, IntPtr events)
    {
        if (!_endpoints.Remove(id, out var watch))
            return;

        // The endpoint may be gone already; failures only mean there is nothing left to undo.
        foreach (var session in watch.Sessions.Values)
        {
            _ = session.Value.UnregisterAudioSessionNotification(events);
            session.Dispose();
        }

        if (watch.NotificationRegistered)
            _ = watch.Manager.Value.UnregisterSessionNotification(notification);

        watch.Manager.Dispose();
    }

    private sealed class EndpointWatch(ComRef<IAudioSessionManager2> manager, bool notificationRegistered)
    {
        public ComRef<IAudioSessionManager2> Manager { get; } = manager;
        public bool NotificationRegistered { get; } = notificationRegistered;
        public Dictionary<string, ComRef<IAudioSessionControl2>> Sessions { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Ignored { get; } = new(StringComparer.Ordinal);
    }
}

/// <summary>The COM callback object handed to Windows Audio; it forwards to its owner and never throws.</summary>
[GeneratedComClass]
internal sealed partial class SessionSink(WindowsMicrophoneActivity owner) : IAudioSessionNotification, IAudioSessionEvents
{
    public int OnSessionCreated(IntPtr newSession)
    {
        owner.OnSessionCreated();
        return SOk;
    }

    public int OnStateChanged(int newState)
    {
        if (newState == AudioSessionStateActive)
            owner.OnRecordingStarted();
        else
            owner.RaiseChanged();

        return SOk;
    }

    public int OnSessionDisconnected(int disconnectReason)
    {
        owner.OnSessionDisconnected();
        return SOk;
    }

    public int OnDisplayNameChanged(IntPtr newDisplayName, IntPtr eventContext) => SOk;

    public int OnIconPathChanged(IntPtr newIconPath, IntPtr eventContext) => SOk;

    public int OnSimpleVolumeChanged(float newVolume, int newMute, IntPtr eventContext) => SOk;

    public int OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolumes, uint changedChannel, IntPtr eventContext) => SOk;

    public int OnGroupingParamChanged(IntPtr newGroupingParam, IntPtr eventContext) => SOk;
}
