namespace ValorantTournament.Application.Interfaces
{
    // Immediate eviction from live match-chat (SignalR) rooms, for the
    // moments access is lost: captaincy handed over, a tournament admin
    // removed, a password changed/reset or an email change confirmed.
    // The hub's periodic sweep already drops those connections within
    // one interval; this closes that window so a removed admin or an
    // old captain does not keep receiving chat (lobby party codes
    // included) for up to another sweep.
    //
    // The interface lives here because the callers are Application/
    // Infrastructure services and the hub is in the API project, which
    // references Infrastructure — the implementation is registered by
    // the API, so no project references the hub backwards. It is an
    // optional constructor dependency in those services (null in unit
    // tests that construct them directly); when wired, eviction is
    // best-effort and must never fail the already-committed change
    // that triggered it — the sweep remains the backstop.
    public interface IMatchChatConnectionRevoker
    {
        // Every live connection of the user goes (session-ending
        // events: password change/reset, email-change confirm). The
        // client reconnects and rejoins only what its fresh token
        // still allows.
        Task RevokeUserAsync(string userId, CancellationToken cancellationToken = default);

        // The user leaves every channel of one match (shared room and
        // private chats). Other rooms on the same connection stay; a
        // connection left with no rooms is aborted so the client
        // reconnects clean instead of sitting joined to nothing.
        Task RevokeMatchAsync(int matchId, string userId,
            CancellationToken cancellationToken = default);

        // RevokeMatchAsync over a set of matches in one registry pass
        // (every match of a tournament, or of one team in it).
        Task RevokeUserFromMatchesAsync(string userId,
            IReadOnlyCollection<int> matchIds,
            CancellationToken cancellationToken = default);
    }
}
