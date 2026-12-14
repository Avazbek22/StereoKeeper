using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using StereoKeeper.Core;
using static StereoKeeper.Windows.CoreAudioInterop;

namespace StereoKeeper.Windows;

/// <summary>
/// Finds the Hands-Free filters behind the headset microphones through the device topology API and
/// sends them the KSPROPSETID_BtAudio one-shot requests through IKsControl, the same way the Sound
/// control panel's Connect and Disconnect commands do. Runs as a standard user.
/// </summary>
/// <remarks>
/// A headset microphone (capture endpoint) is connected to one KS filter: the Hands-Free audio
/// driver. That is Microsoft's driver (enumerated by BthHFEnum) or, on laptops that route call audio
/// through the sound chip, a sideband driver such as Intel Smart Sound Technology for Bluetooth
/// Audio. The filter names differ; both answer the BtAudio property set, so that is what identifies
/// them. Only capture endpoints are looked at, so the stereo (A2DP) filter is never addressed.
/// </remarks>
public sealed class WindowsHandsFreeLinks : IHandsFreeLinks
{
    private const uint KsPropertyTypeGet = 0x1;
    private const uint KsPropertyTypeBasicSupport = 0x200;
    private const uint OneshotReconnect = 0;
    private const uint OneshotDisconnect = 1;

    private static readonly Guid KsPropertySetBtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

    // What a driver without the BtAudio property set answers.
    private static readonly HashSet<int> NotSupportedResults =
    [
        unchecked((int)0x80070490), // ERROR_NOT_FOUND
        unchecked((int)0x80070492), // ERROR_SET_NOT_FOUND
        unchecked((int)0x80004001), // E_NOTIMPL
        unchecked((int)0x80070032), // ERROR_NOT_SUPPORTED
        unchecked((int)0x80070001)  // ERROR_INVALID_FUNCTION
    ];

    public IReadOnlyList<HandsFreeLink> Find()
        => WithEnumerator(FindCore) ?? [];

    public HandsFreeRequestResult Send(HandsFreeLink link, HandsFreeRequest request)
    {
        ArgumentNullException.ThrowIfNull(link);

        return WithEnumerator(enumerator => SendCore(enumerator, link, request))
               ?? new HandsFreeRequestResult(HandsFreeRequestStatus.Failed, "Windows Audio is not available.");
    }

    public bool IsMicrophoneActive(HandsFreeLink link)
    {
        ArgumentNullException.ThrowIfNull(link);

        return WithEnumerator(enumerator =>
        {
            if (enumerator.GetDevice(link.MicrophoneId, out var rawDevice) < 0)
                return false;

            using var device = ComRef<IMMDevice>.TryWrap(rawDevice);
            return device is not null &&
                   device.Value.GetState(out var state) >= 0 &&
                   state == DeviceStateActive;
        });
    }

    private static List<HandsFreeLink> FindCore(IMMDeviceEnumerator enumerator)
    {
        var links = new List<HandsFreeLink>();
        if (enumerator.EnumAudioEndpoints(DataFlowCapture, DeviceStateActive, out var rawCollection) < 0)
            return links;

        using var collection = ComRef<IMMDeviceCollection>.TryWrap(rawCollection);
        if (collection is null || collection.Value.GetCount(out var count) < 0)
            return links;

        for (uint index = 0; index < count; index++)
        {
            if (collection.Value.Item(index, out var rawDevice) < 0)
                continue;

            using var device = ComRef<IMMDevice>.TryWrap(rawDevice);
            if (device is null || device.Value.GetId(out var rawId) < 0 || TakeString(rawId) is not { } id)
                continue;

            var filterId = FindHandsFreeFilter(enumerator, device.Value);
            if (filterId is null)
                continue;

            links.Add(new HandsFreeLink(filterId, id, ReadName(device.Value) ?? id));
        }

        return links;
    }

    private static string? FindHandsFreeFilter(IMMDeviceEnumerator enumerator, IMMDevice device)
    {
        var topologyId = typeof(IDeviceTopology).GUID;
        if (device.Activate(in topologyId, ClsctxAll, IntPtr.Zero, out var rawTopology) < 0)
            return null;

        using var topology = ComRef<IDeviceTopology>.TryWrap(rawTopology);
        if (topology is null || topology.Value.GetConnectorCount(out var connectors) < 0)
            return null;

        for (uint index = 0; index < connectors; index++)
        {
            if (topology.Value.GetConnector(index, out var rawConnector) < 0)
                continue;

            using var connector = ComRef<IConnector>.TryWrap(rawConnector);
            if (connector is null || connector.Value.GetDeviceIdConnectedTo(out var rawOther) < 0)
                continue;

            if (TakeString(rawOther) is { } other && AnswersOneshotRequests(enumerator, other))
                return other;
        }

        return null;
    }

    /// <summary>True for a Hands-Free filter: it reports both one-shot requests as supported.</summary>
    private static bool AnswersOneshotRequests(IMMDeviceEnumerator enumerator, string filterId)
    {
        using var control = OpenControl(enumerator, filterId, out _);
        return control is not null &&
               IsSupported(control.Value, OneshotDisconnect) &&
               IsSupported(control.Value, OneshotReconnect);
    }

    private static unsafe bool IsSupported(IKsControl control, uint id)
    {
        var property = new KsPropertyHeader(KsPropertySetBtAudio, id, KsPropertyTypeBasicSupport);
        uint access = 0;
        var hr = control.KsProperty(in property, (uint)Marshal.SizeOf<KsPropertyHeader>(), (IntPtr)(&access), sizeof(uint), out var returned);
        return hr >= 0 && returned >= sizeof(uint) && (access & KsPropertyTypeGet) != 0;
    }

    private static ComRef<IKsControl>? OpenControl(IMMDeviceEnumerator enumerator, string filterId, out string? error)
    {
        var hr = enumerator.GetDevice(filterId, out var rawFilter);
        if (hr < 0)
        {
            error = FormatHResult("IMMDeviceEnumerator.GetDevice", hr);
            return null;
        }

        using var filter = ComRef<IMMDevice>.TryWrap(rawFilter);
        if (filter is null)
        {
            error = "The Hands-Free filter is not available.";
            return null;
        }

        var controlId = typeof(IKsControl).GUID;
        hr = filter.Value.Activate(in controlId, ClsctxAll, IntPtr.Zero, out var rawControl);
        if (hr < 0)
        {
            error = FormatHResult("IMMDevice.Activate(IKsControl)", hr);
            return null;
        }

        var control = ComRef<IKsControl>.TryWrap(rawControl);
        error = control is null ? "IKsControl is not available." : null;
        return control;
    }

    private static HandsFreeRequestResult SendCore(IMMDeviceEnumerator enumerator, HandsFreeLink link, HandsFreeRequest request)
    {
        using var control = OpenControl(enumerator, link.FilterId, out var error);
        if (control is null)
            return new HandsFreeRequestResult(HandsFreeRequestStatus.Failed, error);

        var property = new KsPropertyHeader(
            KsPropertySetBtAudio,
            request == HandsFreeRequest.Disconnect ? OneshotDisconnect : OneshotReconnect,
            KsPropertyTypeGet);

        var hr = control.Value.KsProperty(in property, (uint)Marshal.SizeOf<KsPropertyHeader>(), IntPtr.Zero, 0, out _);
        if (hr >= 0)
            return HandsFreeRequestResult.Sent;

        return NotSupportedResults.Contains(hr)
            ? new HandsFreeRequestResult(HandsFreeRequestStatus.NotSupported, FormatHResult("IKsControl.KsProperty", hr))
            : Failed("IKsControl.KsProperty", hr);
    }

    private static HandsFreeRequestResult Failed(string operation, int hr)
        => new(HandsFreeRequestStatus.Failed, FormatHResult(operation, hr));

    private static string? ReadName(IMMDevice device)
    {
        if (device.OpenPropertyStore(StgmRead, out var rawStore) < 0)
            return null;

        using var store = ComRef<IPropertyStore>.TryWrap(rawStore);
        return store is null ? null : TryGetString(store.Value, DeviceFriendlyName);
    }

    /// <summary>Runs <paramref name="action"/> with COM initialized on this thread and a fresh enumerator.</summary>
    private static T? WithEnumerator<T>(Func<IMMDeviceEnumerator, T> action)
    {
        var comInitialized = CoInitializeEx(IntPtr.Zero, CoinitMultithreaded);
        try
        {
            if (CoCreateInstance(in MMDeviceEnumeratorClsid, IntPtr.Zero, ClsctxAll, typeof(IMMDeviceEnumerator).GUID, out var rawEnumerator) < 0)
                return default;

            using var enumerator = ComRef<IMMDeviceEnumerator>.TryWrap(rawEnumerator);
            return enumerator is null ? default : action(enumerator.Value);
        }
        finally
        {
            if (comInitialized >= 0)
                CoUninitialize();
        }
    }
}

/// <summary>KSPROPERTY (KSIDENTIFIER): the property set, the property id and the request flags.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct KsPropertyHeader(Guid Set, uint Id, uint Flags);

[GeneratedComInterface]
[Guid("2A07407E-6497-4A18-9787-32F79BD0D98F")]
internal partial interface IDeviceTopology
{
    [PreserveSig]
    int GetConnectorCount(out uint count);

    [PreserveSig]
    int GetConnector(uint index, out IntPtr connector);
}

[GeneratedComInterface]
[Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E")]
internal partial interface IConnector
{
    [PreserveSig]
    int GetConnectorType(out int type);

    [PreserveSig]
    int GetDataFlow(out int flow);

    [PreserveSig]
    int ConnectTo(IntPtr connectTo);

    [PreserveSig]
    int Disconnect();

    [PreserveSig]
    int IsConnected(out int connected);

    [PreserveSig]
    int GetConnectedTo(out IntPtr connectedTo);

    [PreserveSig]
    int GetConnectorIdConnectedTo(out IntPtr connectorId);

    [PreserveSig]
    int GetDeviceIdConnectedTo(out IntPtr deviceId);
}

/// <summary>IKsControl from ks.h; only KsProperty is used.</summary>
[GeneratedComInterface]
[Guid("28F54685-06FD-11D2-B27A-00A0C9223196")]
internal partial interface IKsControl
{
    [PreserveSig]
    int KsProperty(in KsPropertyHeader property, uint propertyLength, IntPtr propertyData, uint dataLength, out uint bytesReturned);
}
