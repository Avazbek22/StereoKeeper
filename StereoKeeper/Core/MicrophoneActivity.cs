namespace StereoKeeper.Core;

/// <summary>
/// Notices when an app starts recording from a headset microphone, also between two status
/// checks: a short recording (a voice command, an app testing the microphone at start) can leave
/// the headset in Hands-Free although no check ever saw it in use.
/// </summary>
public interface IMicrophoneActivity : IDisposable
{
    /// <summary>An app started or stopped recording from a watched microphone. Raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>Watches exactly these capture endpoints (the headset microphones). Cheap when nothing changed.</summary>
    void Watch(IReadOnlyCollection<string> endpointIds);

    /// <summary>Whether an app started recording since the last call; clears the mark.</summary>
    bool TakeActivity();

    /// <summary>Drops and renews every subscription, for example after a restore removed and re-added the microphone.</summary>
    void Reset();
}
