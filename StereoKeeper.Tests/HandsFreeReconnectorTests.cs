using StereoKeeper.Core;
using Xunit;

namespace StereoKeeper.Tests;

public sealed class HandsFreeReconnectorTests
{
    private static readonly HandsFreeLink Walker = new("{2}.\\\\?\\bthhfenum#walker", "mic-walker", "Headset (WALKER WBT-93)");
    // A sideband (Intel Smart Sound) Hands-Free filter: a different driver, the same requests.
    private static readonly HandsFreeLink FreeBuds = new("{2}.\\\\?\\intelaudio#freebuds", "mic-freebuds", "Headset (FreeBuds Pro 4)");

    private static readonly HandsFreeLink WalkerStereo = Walker with
    {
        StereoEndpointId = "stereo-walker",
        StereoFilterId = "{2}.\\\\?\\bthenum#walker-a2dp"
    };

    private readonly FakeLinks _links = new();
    private TimeSpan _now;

    [Fact]
    public void DisconnectsAndReconnectsHandsFree()
    {
        _links.Add(Walker);

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal([Walker.MicrophoneName], result.Microphones);
        Assert.Equal(["Disconnect walker", "Reconnect walker"], _links.Requests);
        Assert.True(_links.IsMicrophoneActive(Walker));
    }

    [Fact]
    public void EveryConnectedHeadsetIsReconnected()
    {
        _links.Add(Walker);
        _links.Add(FreeBuds);

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal(
            ["Disconnect walker", "Disconnect freebuds", "Reconnect walker", "Reconnect freebuds"],
            _links.Requests);
    }

    [Fact]
    public void NothingIsSentWithoutAHeadsetMicrophone()
    {
        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.NoHandsFree, result.Status);
        Assert.Empty(_links.Requests);
    }

    [Fact]
    public void ADriverWithoutTheRequestsIsReportedAsNotSupported()
    {
        _links.Add(Walker);
        _links.NotSupported = true;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.NotSupported, result.Status);
        Assert.Equal(["Disconnect walker"], _links.Requests);
        Assert.True(_links.IsMicrophoneActive(Walker));
    }

    [Fact]
    public void ASecondHeadsetThatFailsStillGetsTheFirstOneReconnected()
    {
        _links.Add(Walker);
        _links.Add(FreeBuds);
        _links.FailDisconnectOf = FreeBuds;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, result.Status);
        Assert.Contains("Reconnect walker", _links.Requests);
        Assert.True(_links.IsMicrophoneActive(Walker));
        Assert.True(_links.IsMicrophoneActive(FreeBuds));
    }

    [Fact]
    public void ADriverThatIgnoresTheDisconnectIsReportedAsAFailure()
    {
        _links.Add(Walker);
        _links.IgnoreDisconnect = true;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, result.Status);
        Assert.Contains("did not disconnect", result.Error, StringComparison.Ordinal);

        // The safety reconnect still goes out once; for a connected headset it changes nothing.
        Assert.Equal(["Disconnect walker", "Reconnect walker"], _links.Requests);
        Assert.True(_links.IsMicrophoneActive(Walker));
    }

    [Fact]
    public void ASlowReconnectIsRequestedAgain()
    {
        _links.Add(Walker);
        _links.IgnoreReconnects = 1;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal(["Disconnect walker", "Reconnect walker", "Reconnect walker"], _links.Requests);
    }

    [Fact]
    public void AMicrophoneThatNeverComesBackIsReportedAfterAllAttempts()
    {
        _links.Add(Walker);
        _links.IgnoreReconnects = int.MaxValue;
        var reconnector = Reconnector();

        var result = reconnector.Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, result.Status);
        Assert.Contains("did not come back", result.Error, StringComparison.Ordinal);
        Assert.Equal(["Disconnect walker", "Reconnect walker", "Reconnect walker", "Reconnect walker"], _links.Requests);
        Assert.True(result.Duration >= TimeSpan.FromSeconds(45));
        Assert.True(reconnector.HasMissingMicrophones);
    }

    [Fact]
    public void AMissingMicrophoneIsAskedForAgainWithoutAnotherDisconnect()
    {
        _links.Add(Walker);
        _links.IgnoreReconnects = 3;
        var reconnector = Reconnector();
        reconnector.Reconnect();
        _links.Requests.Clear();

        var result = reconnector.ReconnectMissing();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal(["Reconnect walker"], _links.Requests);
        Assert.True(_links.IsMicrophoneActive(Walker));
        Assert.False(reconnector.HasMissingMicrophones);
    }

    [Fact]
    public void AMicrophoneThatCameBackByItselfGetsNoMoreRequests()
    {
        _links.Add(Walker);
        _links.IgnoreReconnects = 3;
        var reconnector = Reconnector();
        reconnector.Reconnect();
        _links.Requests.Clear();
        _links.BringBack(Walker);

        var result = reconnector.ReconnectMissing();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Empty(_links.Requests);
        Assert.False(reconnector.HasMissingMicrophones);
    }

    [Fact]
    public void AMicrophoneStillMissingStaysRememberedUntilForgotten()
    {
        _links.Add(Walker);
        _links.IgnoreReconnects = int.MaxValue;
        var reconnector = Reconnector();
        reconnector.Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, reconnector.ReconnectMissing().Status);
        Assert.True(reconnector.HasMissingMicrophones);

        reconnector.ForgetMissingMicrophones();

        Assert.False(reconnector.HasMissingMicrophones);
        Assert.Equal(HandsFreeReconnectStatus.NoHandsFree, reconnector.ReconnectMissing().Status);
    }

    [Fact]
    public void AnUndeliverableReconnectIsNotWaitedFor()
    {
        _links.Add(Walker);
        _links.FailReconnects = true;
        var reconnector = Reconnector();

        var result = reconnector.Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, result.Status);
        Assert.Equal(["Disconnect walker", "Reconnect walker"], _links.Requests);
        Assert.True(result.Duration < TimeSpan.FromSeconds(10));
        Assert.True(reconnector.HasMissingMicrophones);
    }

    [Fact]
    public void AThrowingReconnectForOneHeadsetStillReachesTheOther()
    {
        _links.Add(Walker);
        _links.Add(FreeBuds);
        _links.ThrowOnReconnectOf = Walker;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, result.Status);
        Assert.Contains("Reconnect freebuds", _links.Requests);
        Assert.True(_links.IsMicrophoneActive(FreeBuds));
    }

    [Fact]
    public void OneFilterBehindTwoMicrophonesGetsOneRequest()
    {
        _links.Add(Walker);
        _links.Add(Walker with { MicrophoneId = "mic-walker-2" });

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal(["Disconnect walker", "Reconnect walker"], _links.Requests);
    }

    [Fact]
    public void StereoThatDropsTogetherWithHandsFreeIsReconnected()
    {
        _links.Add(WalkerStereo);
        _links.DropStereoWithHandsFree = true;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal(["Disconnect walker", "Reconnect walker", "Stereo walker"], _links.Requests);
        Assert.True(_links.IsStereoActive(WalkerStereo));
    }

    [Fact]
    public void StereoThatReturnsByItselfGetsNoRequest()
    {
        _links.Add(WalkerStereo);
        _links.DropStereoWithHandsFree = true;
        _links.StereoReturnsWithHandsFree = true;

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.Equal(["Disconnect walker", "Reconnect walker"], _links.Requests);
    }

    [Fact]
    public void StereoThatDoesNotReturnIsReportedAndAskedForAgainLater()
    {
        _links.Add(WalkerStereo);
        _links.DropStereoWithHandsFree = true;
        _links.IgnoreStereoReconnects = 3;
        var reconnector = Reconnector();

        var result = reconnector.Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Failed, result.Status);
        Assert.Contains("stereo", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.True(reconnector.HasMissingMicrophones);

        _links.Requests.Clear();
        Assert.Equal(HandsFreeReconnectStatus.Reconnected, reconnector.ReconnectMissing().Status);
        Assert.Equal(["Stereo walker"], _links.Requests);
        Assert.False(reconnector.HasMissingMicrophones);
    }

    [Fact]
    public void StereoThatWasNotPlayingBeforeIsLeftAlone()
    {
        _links.Add(WalkerStereo);
        _links.StopStereo(WalkerStereo);

        var result = Reconnector().Reconnect();

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, result.Status);
        Assert.DoesNotContain(_links.Requests, request => request.StartsWith("Stereo", StringComparison.Ordinal));
    }

    [Fact]
    public void ANewRestoreForgetsAMicrophoneThatIsBack()
    {
        _links.Add(Walker);
        _links.IgnoreReconnects = 3;
        var reconnector = Reconnector();
        reconnector.Reconnect();
        _links.BringBack(Walker);

        Assert.Equal(HandsFreeReconnectStatus.Reconnected, reconnector.Reconnect().Status);
        Assert.False(reconnector.HasMissingMicrophones);
    }

    [Fact]
    public void AnExceptionAfterTheDisconnectStillReconnects()
    {
        _links.Add(Walker);
        _links.ThrowWhileWaiting = true;

        Assert.Throws<InvalidOperationException>(() => Reconnector().Reconnect());

        Assert.Equal(["Disconnect walker", "Reconnect walker"], _links.Requests);
        Assert.True(_links.IsMicrophoneActive(Walker));
    }

    private HandsFreeReconnector Reconnector()
        => new(_links, () => _now, wait => _now += wait);

    private sealed class FakeLinks : IHandsFreeLinks
    {
        private readonly List<HandsFreeLink> _links = [];
        private readonly HashSet<HandsFreeLink> _active = [];
        private int _ignoredReconnects;

        public List<string> Requests { get; } = [];
        public bool NotSupported { get; set; }
        public bool IgnoreDisconnect { get; set; }
        public int IgnoreReconnects { get; set; }
        public HandsFreeLink? FailDisconnectOf { get; set; }
        public HandsFreeLink? ThrowOnReconnectOf { get; set; }
        public bool FailReconnects { get; set; }
        public bool ThrowWhileWaiting { get; set; }

        public void Add(HandsFreeLink link)
        {
            _links.Add(link);
            _active.Add(link);
            if (link.StereoEndpointId is not null)
                _stereo.Add(link);
        }

        /// <summary>The microphone comes back without a request, as after turning the headphones off and on.</summary>
        public void BringBack(HandsFreeLink link) => _active.Add(link);

        public IReadOnlyList<HandsFreeLink> Find() => _links.Where(_active.Contains).ToList();

        public HandsFreeRequestResult Send(HandsFreeLink link, HandsFreeRequest request)
        {
            Requests.Add($"{request} {link.FilterId[(link.FilterId.IndexOf('#', StringComparison.Ordinal) + 1)..]}");

            if (NotSupported)
                return new HandsFreeRequestResult(HandsFreeRequestStatus.NotSupported, "not supported");

            if (request == HandsFreeRequest.Disconnect)
            {
                if (link == FailDisconnectOf)
                    return new HandsFreeRequestResult(HandsFreeRequestStatus.Failed, "failed");

                if (!IgnoreDisconnect)
                {
                    _active.Remove(link);
                    OnDisconnected(link);
                }
            }
            else if (link == ThrowOnReconnectOf)
            {
                throw new InvalidOperationException("The driver failed.");
            }
            else if (FailReconnects)
            {
                return new HandsFreeRequestResult(HandsFreeRequestStatus.Failed, "failed");
            }
            else if (_ignoredReconnects++ >= IgnoreReconnects)
            {
                _active.Add(link);
            }

            return HandsFreeRequestResult.Sent;
        }

        public bool IsMicrophoneActive(HandsFreeLink link)
        {
            if (ThrowWhileWaiting && !_active.Contains(link) && Requests.Count == 1)
                throw new InvalidOperationException("Windows Audio failed.");

            return _active.Contains(link);
        }

        /// <summary>The headset drops stereo together with Hands-Free.</summary>
        public bool DropStereoWithHandsFree { get; set; }

        /// <summary>Dropped stereo comes back by itself once Hands-Free is reconnected.</summary>
        public bool StereoReturnsWithHandsFree { get; set; }

        public int IgnoreStereoReconnects { get; set; }

        public void StopStereo(HandsFreeLink link) => _stereo.Remove(link);

        public bool IsStereoActive(HandsFreeLink link)
        {
            if (link.StereoEndpointId is null)
                return false;

            // Stereo that dropped with Hands-Free may return once the microphone is back.
            if (StereoReturnsWithHandsFree && _droppedStereo.Contains(link) && _active.Contains(link))
            {
                _droppedStereo.Remove(link);
                _stereo.Add(link);
            }

            return _stereo.Contains(link);
        }

        public HandsFreeRequestResult ReconnectStereo(HandsFreeLink link)
        {
            Requests.Add($"Stereo {link.FilterId[(link.FilterId.IndexOf('#', StringComparison.Ordinal) + 1)..]}");
            if (_ignoredStereoReconnects++ >= IgnoreStereoReconnects)
            {
                _droppedStereo.Remove(link);
                _stereo.Add(link);
            }

            return HandsFreeRequestResult.Sent;
        }

        private readonly HashSet<HandsFreeLink> _stereo = [];
        private readonly HashSet<HandsFreeLink> _droppedStereo = [];
        private int _ignoredStereoReconnects;

        private void OnDisconnected(HandsFreeLink link)
        {
            if (DropStereoWithHandsFree && _stereo.Remove(link))
                _droppedStereo.Add(link);
        }
    }
}
