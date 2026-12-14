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
/// <para>
/// A headset microphone (capture endpoint) is connected to one KS filter: the Hands-Free audio
/// driver. That is Microsoft's driver (enumerated by BthHFEnum) or, on laptops that route call audio
/// through the sound chip, a sideband driver such as Intel Smart Sound Technology for Bluetooth
/// Audio. The filter names differ; both answer the BtAudio property set, so that is what identifies
/// them. Bluetooth LE Audio filters are left alone: LE Audio keeps stereo while the microphone is on.
/// </para>
/// <para>
/// The stereo side of the same headset is the playback endpoint in the same device container with
/// two or more channels: the Windows 11 unified endpoint or the Windows 10 "Headphones" (A2DP)
/// endpoint. A headset whose playback is all mono has no stereo to bring back and is skipped.
/// </para>
/// </remarks>
public sealed class WindowsHandsFreeLinks : IHandsFreeLinks
{
    private const uint KsPropertyTypeGet = 0x1;
    private const uint KsPropertyTypeBasicSupport = 0x200;
    private const uint OneshotReconnect = 0;
    private const uint OneshotDisconnect = 1;
    private const uint DeviceStateUnplugged = 0x8;
    private const string LeAudioMarker = "bthle";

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
        return SendTo(link.FilterId, request);
    }

    public HandsFreeRequestResult ReconnectStereo(HandsFreeLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return link.StereoFilterId is { } filterId
            ? SendTo(filterId, HandsFreeRequest.Reconnect)
            : new HandsFreeRequestResult(HandsFreeRequestStatus.NotSupported, "The stereo connection of the headphones is unknown.");
    }

    public bool IsMicrophoneActive(HandsFreeLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return IsEndpointActive(link.MicrophoneId);
    }

    public bool IsStereoActive(HandsFreeLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return link.StereoEndpointId is { } id && IsEndpointActive(id);
    }

    private static HandsFreeRequestResult SendTo(string filterId, HandsFreeRequest request)
        => WithEnumerator(enumerator => SendCore(enumerator, filterId, request))
           ?? new HandsFreeRequestResult(HandsFreeRequestStatus.Failed, "Windows Audio is not available.");

    private static bool IsEndpointActive(string endpointId)
        => WithEnumerator(enumerator =>
        {
            if (enumerator.GetDevice(endpointId, out var rawDevice) < 0)
                return false;

            using var device = ComRef<IMMDevice>.TryWrap(rawDevice);
            return device is not null &&
                   device.Value.GetState(out var state) >= 0 &&
                   state == DeviceStateActive;
        });

    private static List<HandsFreeLink> FindCore(IMMDeviceEnumerator enumerator)
    {
        var links = new List<HandsFreeLink>();
        List<Endpoint>? playback = null;

        foreach (var microphone in ReadEndpoints(enumerator, DataFlowCapture, DeviceStateActive))
        {
            var filterId = microphone.FilterIds.FirstOrDefault(id => IsHandsFreeFilter(enumerator, id));
            if (filterId is null)
                continue;

            playback ??= ReadEndpoints(enumerator, DataFlowRender, DeviceStateActive | DeviceStateUnplugged);
            var match = HeadsetStereo.Match(
                microphone.ContainerId,
                filterId,
                playback.Select(endpoint => new PlaybackEndpoint(endpoint.Id, endpoint.ContainerId, endpoint.Active, endpoint.Channels, endpoint.FilterIds)));
            if (match.Skip)
                continue;

            var stereo = match.Stereo;
            links.Add(new HandsFreeLink(
                filterId,
                microphone.Id,
                microphone.Name ?? microphone.Id,
                stereo?.Id,
                stereo?.FilterIds.FirstOrDefault(id => AnswersOneshotRequests(enumerator, id))));
        }

        return links;
    }

    private static bool IsHandsFreeFilter(IMMDeviceEnumerator enumerator, string filterId)
        => !filterId.Contains(LeAudioMarker, StringComparison.OrdinalIgnoreCase) &&
           AnswersOneshotRequests(enumerator, filterId);

    private static List<Endpoint> ReadEndpoints(IMMDeviceEnumerator enumerator, int dataFlow, uint stateMask)
    {
        var endpoints = new List<Endpoint>();
        if (enumerator.EnumAudioEndpoints(dataFlow, stateMask, out var rawCollection) < 0)
            return endpoints;

        using var collection = ComRef<IMMDeviceCollection>.TryWrap(rawCollection);
        if (collection is null || collection.Value.GetCount(out var count) < 0)
            return endpoints;

        for (uint index = 0; index < count; index++)
        {
            if (collection.Value.Item(index, out var rawDevice) < 0)
                continue;

            using var device = ComRef<IMMDevice>.TryWrap(rawDevice);
            if (device is null || device.Value.GetId(out var rawId) < 0 || TakeString(rawId) is not { } id)
                continue;

            var active = device.Value.GetState(out var state) >= 0 && state == DeviceStateActive;
            var (name, containerId, channels) = ReadProperties(device.Value);
            endpoints.Add(new Endpoint(id, name, containerId, active, channels, ReadFilterIds(device.Value)));
        }

        return endpoints;
    }

    private static List<string> ReadFilterIds(IMMDevice device)
    {
        var filterIds = new List<string>();
        var topologyId = typeof(IDeviceTopology).GUID;
        if (device.Activate(in topologyId, ClsctxAll, IntPtr.Zero, out var rawTopology) < 0)
            return filterIds;

        using var topology = ComRef<IDeviceTopology>.TryWrap(rawTopology);
        if (topology is null || topology.Value.GetConnectorCount(out var connectors) < 0)
            return filterIds;

        for (uint index = 0; index < connectors; index++)
        {
            if (topology.Value.GetConnector(index, out var rawConnector) < 0)
                continue;

            using var connector = ComRef<IConnector>.TryWrap(rawConnector);
            if (connector is not null &&
                connector.Value.GetDeviceIdConnectedTo(out var rawOther) >= 0 &&
                TakeString(rawOther) is { } other)
            {
                filterIds.Add(other);
            }
        }

        return filterIds;
    }

    private static (string? Name, Guid? ContainerId, int? Channels) ReadProperties(IMMDevice device)
    {
        if (device.OpenPropertyStore(StgmRead, out var rawStore) < 0)
            return (null, null, null);

        using var store = ComRef<IPropertyStore>.TryWrap(rawStore);
        if (store is null)
            return (null, null, null);

        var containerId = TryGetGuid(store.Value, DeviceContainerId);

        // The computer's own container holds every built-in device; it says nothing about a headset.
        if (containerId == BluetoothDeviceIndex.ComputerContainerId)
            containerId = null;

        return (
            TryGetString(store.Value, DeviceFriendlyName),
            containerId,
            TryGetFormatChannels(store.Value, AudioEngineDeviceFormat));
    }

    /// <summary>True for a Hands-Free (or stereo) filter: it reports both one-shot requests as supported.</summary>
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
            error = "The Bluetooth audio filter is not available.";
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

    private static HandsFreeRequestResult SendCore(IMMDeviceEnumerator enumerator, string filterId, HandsFreeRequest request)
    {
        using var control = OpenControl(enumerator, filterId, out var error);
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
            : new HandsFreeRequestResult(HandsFreeRequestStatus.Failed, FormatHResult("IKsControl.KsProperty", hr));
    }

    private sealed record Endpoint(string Id, string? Name, Guid? ContainerId, bool Active, int? Channels, List<string> FilterIds);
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
