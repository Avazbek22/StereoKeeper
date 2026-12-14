using StereoKeeper.Core;
using Xunit;

namespace StereoKeeper.Tests;

public sealed class HeadsetStereoTests
{
    private static readonly Guid Walker = new("BFFC936F-EE86-5BC2-ABDD-003CCBE65036");
    private static readonly Guid Other = new("9B883A64-C50E-11F0-8E9A-806E6F6E6963");

    private const string MicrosoftHandsFree = @"{2}.\\?\bthhfenum#bthhfpaudio#walker\topo";
    private const string IntelHandsFree = @"{2}.\\?\intelaudio#ctlr_dev_7a50&linktype_03#walker\intcbttopocapture_1";
    private const string IntelHandsFreePlayback = @"{2}.\\?\intelaudio#ctlr_dev_7a50&linktype_03#walker\intcbttoporender_1";
    private const string A2dp = @"{2}.\\?\bthenum#{0000110b-0000-1000-8000-00805f9b34fb}#walker\src";

    [Fact]
    public void Windows11UnifiedEndpointIsTheStereoSide()
    {
        var unified = Playback("unified", Walker, channels: 2, A2dp);

        var match = HeadsetStereo.Match(Walker, IntelHandsFree, [unified, Playback("speaker", null, 2, "realtek")]);

        Assert.False(match.Skip);
        Assert.Equal(unified, match.Stereo);
    }

    [Fact]
    public void Windows10HeadphonesAreChosenOverTheMonoHeadsetEndpoint()
    {
        var headset = Playback("headset", Walker, channels: 1, MicrosoftHandsFree);
        var headphones = Playback("headphones", Walker, channels: 2, A2dp);

        var match = HeadsetStereo.Match(Walker, MicrosoftHandsFree, [headset, headphones]);

        Assert.False(match.Skip);
        Assert.Equal(headphones, match.Stereo);
    }

    [Fact]
    public void Windows10WithSidebandCallAudioStillFindsTheHeadphones()
    {
        var headset = Playback("headset", Walker, channels: 1, IntelHandsFreePlayback);
        var headphones = Playback("headphones", Walker, channels: 2, A2dp);

        var match = HeadsetStereo.Match(Walker, IntelHandsFree, [headset, headphones]);

        Assert.Equal(headphones, match.Stereo);
    }

    [Fact]
    public void AMonoOnlyHeadsetIsSkipped()
    {
        // A one-ear call headset: its only playback is the call side, through the Hands-Free filter.
        var match = HeadsetStereo.Match(Walker, MicrosoftHandsFree, [Playback("headset", Walker, channels: 1, MicrosoftHandsFree)]);

        Assert.True(match.Skip);
    }

    [Fact]
    public void AMonoOnlyHeadsetWithASeparatePlaybackFilterIsSkipped()
    {
        var match = HeadsetStereo.Match(Walker, IntelHandsFree, [Playback("headset", Walker, channels: 1, IntelHandsFreePlayback)]);

        Assert.True(match.Skip);
    }

    [Fact]
    public void AnUnknownFormatIsNeverTakenAsMono()
    {
        var unknown = Playback("unified", Walker, channels: null, A2dp);

        var match = HeadsetStereo.Match(Walker, IntelHandsFree, [unknown]);

        Assert.False(match.Skip);
        Assert.Equal(unknown, match.Stereo);
    }

    [Fact]
    public void WithoutAContainerTheRestoreStaysAvailableButNothingIsGuarded()
    {
        var match = HeadsetStereo.Match(null, IntelHandsFree, [Playback("unified", null, 2, A2dp)]);

        Assert.False(match.Skip);
        Assert.Null(match.Stereo);
    }

    [Fact]
    public void AHeadsetWithoutAnyPlaybackEndpointIsNotSkipped()
    {
        var match = HeadsetStereo.Match(Walker, IntelHandsFree, [Playback("other", Other, 2, A2dp)]);

        Assert.False(match.Skip);
        Assert.Null(match.Stereo);
    }

    [Fact]
    public void ActiveStereoIsPreferredOverUnplugged()
    {
        var unplugged = Playback("old", Walker, channels: 2, A2dp) with { Active = false };
        var active = Playback("new", Walker, channels: 2, A2dp);

        Assert.Equal(active, HeadsetStereo.Match(Walker, IntelHandsFree, [unplugged, active]).Stereo);
    }

    [Fact]
    public void AnotherHeadsetsStereoIsNeverTaken()
    {
        var match = HeadsetStereo.Match(Walker, IntelHandsFree, [Playback("freebuds", Other, channels: 2, A2dp)]);

        Assert.Null(match.Stereo);
    }

    private static PlaybackEndpoint Playback(string id, Guid? container, int? channels, params string[] filters)
        => new(id, container, Active: true, channels, filters);
}
