namespace ValorantTournament.Domain.Enums
{
    public enum TournamentStatus
    {
        Draft = 0,
        Registration = 1,
        Running = 2,
        Finished = 3
    }

    public enum TeamStatus
    {
        Incomplete = 0,
        Registered = 1,
        WithdrawalRequested = 2,
        Withdrawn = 3
    }

    public enum TeamMemberRole
    {
        Captain = 0,
        Player = 1
    }

    public enum InviteStatus
    {
        Pending = 0,
        Accepted = 1,
        Declined = 2,
        Expired = 3,
        Cancelled = 4
    }

    public enum MatchStatus
    {
        Scheduled = 0,
        AwaitingResult = 1,
        Done = 2,
        Bye = 3,
        Forfeit = 4
    }

    public enum VetoState
    {
        Pending = 0,
        InProgress = 1,
        Completed = 2,
        Cancelled = 3
    }

    public enum VetoAction
    {
        Ban = 0,
        Pick = 1,
        SidePick = 2
    }

    public enum MapSide
    {
        Attack = 0,
        Defense = 1
    }

    public enum MessageType
    {
        Text = 0,
        Image = 1,
        System = 2
    }

    public enum TicketCategory
    {
        Account = 0,
        Tournament = 1,
        Match = 2,
        Other = 3
    }

    public enum TicketStatus
    {
        Open = 0,
        Closed = 1
    }
}
