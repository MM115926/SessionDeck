namespace SessionDeck.Core;

public enum ChatStatus { Closed, Starting, Working, NeedsYou, Finished, Idle, Elsewhere, Failed }

/// <summary>Works out the visible status of a chat from what its process reports.</summary>
public sealed class StatusTracker
{
    /// <summary>With no record after this long, it is usually a question asked before startup (trusting the folder).</summary>
    public static readonly TimeSpan SilentStartLimit = TimeSpan.FromSeconds(12);

    private bool _wasBusy;
    private bool _unread;

    public ChatStatus Update(LiveSession? live, TimeSpan sinceStart, bool isBeingViewed)
    {
        if (live is null) return sinceStart > SilentStartLimit ? ChatStatus.NeedsYou : ChatStatus.Starting;

        switch (live.Status)
        {
            case "waiting":
                _wasBusy = true;
                _unread = false;
                return ChatStatus.NeedsYou;
            case null or "idle":
                if (_wasBusy) _unread = true;
                _wasBusy = false;
                if (isBeingViewed) _unread = false;
                return _unread ? ChatStatus.Finished : ChatStatus.Idle;
            default:
                _wasBusy = true;
                _unread = false;
                return ChatStatus.Working;
        }
    }

    public void Reset() => _wasBusy = _unread = false;
}
