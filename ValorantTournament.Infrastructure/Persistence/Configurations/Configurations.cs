using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ValorantTournament.Domain.Entites;

namespace ValorantTournament.Infrastructure.Persistence
{
    // Every user FK is Restrict: SQL Server refuses a cascade path that reaches
    // AspNetUsers from two directions, and deleting a user is never what you want
    // to do here anyway. Tournament-owned rows cascade from the tournament down.

    public class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
    {
        public void Configure(EntityTypeBuilder<AppUser> b)
        {
            // The service checks duplicates first for a friendly message; these
            // indexes are what make the check true under parallel requests.
            // Identity's own email index is not unique.
            b.HasIndex(x => x.NormalizedEmail).IsUnique();
            b.HasIndex(x => x.RiotId).IsUnique();
            b.HasIndex(x => x.DiscordId).IsUnique();

            // Refresh/revoke look the cookie up by its SHA256 hash on every
            // call; as nvarchar(max) with no index that was a full scan of
            // every session ever issued. The hash is 64 hex characters.
            b.OwnsMany(x => x.RefreshTokens, tokens =>
            {
                tokens.Property(t => t.Token).HasMaxLength(64);
                tokens.HasIndex(t => t.Token).IsUnique();
            });
            // Owned collections are eager-loaded by default, so every user
            // query (FindById/FindByEmail, the hub's 30-second recheck)
            // dragged every session row along. Tokens load only where a
            // flow actually reads them: Include in refresh/revoke, an
            // explicit collection load before login/reset/profile session
            // surgery. Anywhere else RefreshTokens is simply empty.
            b.Navigation(x => x.RefreshTokens).AutoInclude(false);
        }
    }

    public class MapConfiguration : IEntityTypeConfiguration<Map>
    {
        public void Configure(EntityTypeBuilder<Map> b)
        {
            b.HasIndex(x => x.Name).IsUnique();
        }
    }

    public class TournamentConfiguration : IEntityTypeConfiguration<Tournament>
    {
        public void Configure(EntityTypeBuilder<Tournament> b)
        {
            b.HasIndex(x => x.Slug).IsUnique();

            b.Property(x => x.Rules).HasMaxLength(10000);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.CreatedByUserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class TeamConfiguration : IEntityTypeConfiguration<Team>
    {
        public void Configure(EntityTypeBuilder<Team> b)
        {
            b.Property(x => x.Name)
             .UseCollation("SQL_Latin1_General_CP1_CI_AS")
             .HasMaxLength(50) 
             .IsRequired();

            b.HasIndex(x => new { x.TournamentId, x.Name }).IsUnique();

            // Team counts by status run on every tournament list row, and
            // the bracket/team projections read name + captain for every
            // team in the tournament; covering both stops a key lookup
            // per team at 300 teams.
            b.HasIndex(x => new { x.TournamentId, x.Status })
             .IncludeProperties(x => new { x.Name, x.CaptainUserId });

            // A join code is unique across the whole database: a player redeems it
            // without naming a tournament, so no two teams may ever share one. The
            // filter keeps the index happy for teams that still carry a null code.
            b.Property(x => x.JoinCode).HasMaxLength(8);
            b.HasIndex(x => x.JoinCode)
             .IsUnique()
             .HasFilter("[JoinCode] IS NOT NULL");

            b.HasOne(x => x.Tournament)
             .WithMany(t => t.Teams)
             .HasForeignKey(x => x.TournamentId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.CaptainUserId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.WithdrawalApprovedByUserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class TeamMemberConfiguration : IEntityTypeConfiguration<TeamMember>
    {
        public void Configure(EntityTypeBuilder<TeamMember> b)
        {
            // The rule the whole registration flow hangs on.
            b.HasIndex(x => new { x.TournamentId, x.UserId }).IsUnique();
            b.HasIndex(x => new { x.TeamId, x.UserId }).IsUnique();

            b.HasOne(x => x.Team)
             .WithMany(t => t.Members)
             .HasForeignKey(x => x.TeamId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.UserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class TeamInviteConfiguration : IEntityTypeConfiguration<TeamInvite>
    {
        public void Configure(EntityTypeBuilder<TeamInvite> b)
        {
            b.HasIndex(x => x.Token).IsUnique();
            // One pending invite per player per team, enforced by the
            // database: two parallel invites used to both pass the check.
            b.HasIndex(x => new { x.TeamId, x.InvitedUserId })
             .IsUnique()
             .HasFilter("[Status] = 0 AND [InvitedUserId] IS NOT NULL");
            b.HasIndex(x => new { x.TeamId, x.InvitedEmail });

            // GetMyInvites runs for every signed-in player and the seat
            // count for every invite/join. Unfiltered on purpose: EF
            // parameterizes Status == Pending, and SQL Server will not
            // match a filtered index (WHERE [Status] = 0) against a
            // parameter, so the status rides in the key instead.
            b.HasIndex(x => new { x.InvitedUserId, x.Status, x.ExpiresAt })
             .IncludeProperties(x => new { x.TeamId, x.CreatedAt });
            b.HasIndex(x => new { x.TeamId, x.Status, x.ExpiresAt })
             .IncludeProperties(x => x.CreatedAt);

            b.HasOne(x => x.Team)
             .WithMany(t => t.Invites)
             .HasForeignKey(x => x.TeamId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.InvitedUserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class RoundConfiguration : IEntityTypeConfiguration<Round>
    {
        public void Configure(EntityTypeBuilder<Round> b)
        {
            b.HasIndex(x => new { x.TournamentId, x.IsLowerBracket, x.RoundNumber }).IsUnique();

            b.HasOne(x => x.Tournament)
             .WithMany(t => t.Rounds)
             .HasForeignKey(x => x.TournamentId)
             .OnDelete(DeleteBehavior.Cascade);
        }
    }

    public class MatchConfiguration : IEntityTypeConfiguration<Match>
    {
        public void Configure(EntityTypeBuilder<Match> b)
        {
            b.HasIndex(x => new { x.RoundId, x.PositionInRound }).IsUnique();

            // Counts and unfinished checks per tournament (delete guard,
            // finished detection) seek instead of scanning 1,022 matches.
            b.HasIndex(x => new { x.TournamentId, x.Status });

            // The champion lookup on the home/list pages: the terminal
            // match of each finished tournament. The filter predicates
            // are literal IS NULL / IS NOT NULL in the query, so SQL
            // Server can match this filtered index even though the
            // tournament ids arrive as parameters.
            b.HasIndex(x => x.TournamentId)
             .IncludeProperties(x => x.WinnerTeamId)
             .HasFilter("[NextMatchId] IS NULL AND [LoserNextMatchId] IS NULL AND [WinnerTeamId] IS NOT NULL");

            b.HasOne(x => x.Tournament)
             .WithMany(t => t.Matches)
             .HasForeignKey(x => x.TournamentId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.Round)
             .WithMany(r => r.Matches)
             .HasForeignKey(x => x.RoundId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.TeamA)
             .WithMany()
             .HasForeignKey(x => x.TeamAId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.TeamB)
             .WithMany()
             .HasForeignKey(x => x.TeamBId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Winner)
             .WithMany()
             .HasForeignKey(x => x.WinnerTeamId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.NextMatch)
             .WithMany()
             .HasForeignKey(x => x.NextMatchId)
             .IsRequired(false)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.LoserNextMatch)
             .WithMany()
             .HasForeignKey(x => x.LoserNextMatchId)
             .IsRequired(false)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.ScoreEnteredByAdminId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class MatchMapConfiguration : IEntityTypeConfiguration<MatchMap>
    {
        public void Configure(EntityTypeBuilder<MatchMap> b)
        {
            // Covering: bracket/match reads project map, winner and
            // scores for every entered map in the tournament.
            b.HasIndex(x => new { x.MatchId, x.MapNumber }).IsUnique()
             .IncludeProperties(x => new
             {
                 x.MapId, x.MapName, x.WinnerTeamId,
                 x.TeamAScore, x.TeamBScore, x.SidePickedByTeamId, x.PickedSide
             });

            b.HasOne(x => x.Match)
             .WithMany(m => m.Maps)
             .HasForeignKey(x => x.MatchId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.Map)
             .WithMany()
             .HasForeignKey(x => x.MapId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Winner)
             .WithMany()
             .HasForeignKey(x => x.WinnerTeamId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.SidePickedByTeam)
             .WithMany()
             .HasForeignKey(x => x.SidePickedByTeamId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class VetoSessionConfiguration : IEntityTypeConfiguration<VetoSession>
    {
        public void Configure(EntityTypeBuilder<VetoSession> b)
        {
            // One veto per match.
            b.HasIndex(x => x.MatchId).IsUnique();

            // MapService asks "any veto in progress?" on every pool
            // edit and the resolver loads open vetoes per tournament;
            // covering MatchId keeps both off the clustered index.
            // Unfiltered: State == InProgress is parameterized, and a
            // WHERE [State] = 1 filtered index would never be matched.
            b.HasIndex(x => x.State)
             .IncludeProperties(x => x.MatchId);

            b.HasOne(x => x.Match)
             .WithOne(m => m.Veto)
             .HasForeignKey<VetoSession>(x => x.MatchId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.FirstPickTeam)
             .WithMany()
             .HasForeignKey(x => x.FirstPickTeamId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class VetoStepConfiguration : IEntityTypeConfiguration<VetoStep>
    {
        public void Configure(EntityTypeBuilder<VetoStep> b)
        {
            b.HasIndex(x => new { x.VetoSessionId, x.StepNumber }).IsUnique();

            b.HasOne(x => x.VetoSession)
             .WithMany(s => s.Steps)
             .HasForeignKey(x => x.VetoSessionId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.Team)
             .WithMany()
             .HasForeignKey(x => x.TeamId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Map)
             .WithMany()
             .HasForeignKey(x => x.MapId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class MatchRoomConfiguration : IEntityTypeConfiguration<MatchRoom>
    {
        public void Configure(EntityTypeBuilder<MatchRoom> b)
        {
            // One shared room per match, one private room per team in it.
            // SQL Server treats NULLs as equal in a unique index, so the
            // shared room needs its own filtered index instead of riding
            // on (MatchId, TeamId).
            b.HasIndex(x => x.MatchId)
             .IsUnique()
             .HasFilter("[TeamId] IS NULL");
            b.HasIndex(x => new { x.MatchId, x.TeamId })
             .IsUnique()
             .HasFilter("[TeamId] IS NOT NULL");
            // The room lookup passes TeamId as a parameter (null for the
            // shared room), which cannot prove the filtered indexes'
            // predicates; this plain copy is the one it can seek. Named
            // explicitly or EF merges it into the filtered unique index
            // over the same columns and it never reaches the database.
            b.HasIndex(x => new { x.MatchId, x.TeamId }, "IX_MatchRooms_MatchId_TeamId_Lookup");

            b.HasOne(x => x.Match)
             .WithMany(m => m.Rooms)
             .HasForeignKey(x => x.MatchId)
             .OnDelete(DeleteBehavior.Cascade);

            // Restrict, not Cascade: tournament -> team and tournament ->
            // match -> room would be two cascade paths into this table,
            // which SQL Server refuses. A team with a private room is in
            // the bracket, and drawn teams cannot be deleted anyway.
            b.HasOne(x => x.Team)
             .WithMany()
             .HasForeignKey(x => x.TeamId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class MatchMessageConfiguration : IEntityTypeConfiguration<MatchMessage>
    {
        public void Configure(EntityTypeBuilder<MatchMessage> b)
        {
            b.Property(x => x.ImagePublicId).HasMaxLength(200);

            b.HasIndex(x => new { x.MatchRoomId, x.SentAt });
            // The chat page query cursors and orders by Id alone
            // (WHERE MatchRoomId = @room AND Id < @beforeId ORDER BY
            // Id DESC, newest page first): the SentAt index above
            // cannot serve that order, so every page open sorted the
            // room's rows. This one walks the page straight off the
            // index. SentAt stays for the latest-screenshot lookup,
            // which orders by SentAt.
            b.HasIndex(x => new { x.MatchRoomId, x.Id })
             .IsDescending(false, true);

            b.HasOne(x => x.MatchRoom)
             .WithMany(r => r.Messages)
             .HasForeignKey(x => x.MatchRoomId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.SenderUserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class MatchResultLogConfiguration : IEntityTypeConfiguration<MatchResultLog>
    {
        public void Configure(EntityTypeBuilder<MatchResultLog> b)
        {
            // Latest-score projections and the history page both read
            // newest first per match; covering the score columns keeps
            // the bracket read off the clustered index.
            b.HasIndex(x => new { x.MatchId, x.CreatedAt, x.Id })
             .IsDescending(false, true, true)
             .IncludeProperties(x => new { x.TeamAScore, x.TeamBScore, x.WinnerTeamId });

            b.HasOne(x => x.Match)
             .WithMany()
             .HasForeignKey(x => x.MatchId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.EnteredByAdminId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class FeedbackConfiguration : IEntityTypeConfiguration<Feedback>
    {
        public void Configure(EntityTypeBuilder<Feedback> b)
        {
            b.Property(x => x.Name).HasMaxLength(60);
            b.Property(x => x.Email).HasMaxLength(120);
            b.Property(x => x.Message).HasMaxLength(2000).IsRequired();
            b.Property(x => x.IpAddress).HasMaxLength(45);

            // The admin list reads newest first.
            b.HasIndex(x => x.CreatedAt);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.UserId)
             .IsRequired(false)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class TournamentAdminConfiguration : IEntityTypeConfiguration<TournamentAdmin>
    {
        public void Configure(EntityTypeBuilder<TournamentAdmin> b)
        {
            // One row per person per tournament: this is the whole uniqueness rule.
            b.HasKey(x => new { x.TournamentId, x.UserId });

            // A deleted tournament takes its admin rows with it; nothing else cascades.
            b.HasOne<Tournament>()
             .WithMany()
             .HasForeignKey(x => x.TournamentId)
             .OnDelete(DeleteBehavior.Cascade);

            // Both user FKs are Restrict, like every other user FK in this file: SQL Server
            // refuses a cascade that reaches AspNetUsers from two directions.
            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.UserId)
             .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.AddedByUserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class UserProfileChangeLogConfiguration : IEntityTypeConfiguration<UserProfileChangeLog>
    {
        public void Configure(EntityTypeBuilder<UserProfileChangeLog> b)
        {
            b.Property(x => x.Field).HasMaxLength(50).IsRequired();
            b.Property(x => x.OldValue).HasMaxLength(256);
            b.Property(x => x.NewValue).HasMaxLength(256);

            // Both readers (the player's own page, an admin checking a dispute)
            // ask for one user's trail newest first.
            b.HasIndex(x => new { x.UserId, x.CreatedAt });

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.UserId)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class SupportTicketConfiguration : IEntityTypeConfiguration<SupportTicket>
    {
        public void Configure(EntityTypeBuilder<SupportTicket> b)
        {
            b.Property(x => x.Title).HasMaxLength(80).IsRequired();
            b.Property(x => x.GuestName).HasMaxLength(60);
            b.Property(x => x.GuestEmail).HasMaxLength(256);
            b.Property(x => x.GuestTokenHash).HasMaxLength(64);

            // One open ticket per player, enforced by the database: the
            // service check gives the friendly message, this index wins
            // the race between two simultaneous creates. Status 0 is Open.
            // Guests get the same rule keyed by email instead of account.
            b.HasIndex(x => x.UserId)
             .IsUnique()
             .HasFilter("[Status] = 0 AND [UserId] IS NOT NULL");
            b.HasIndex(x => x.GuestEmail)
             .IsUnique()
             .HasFilter("[Status] = 0 AND [GuestEmail] IS NOT NULL");

            // Guest access is by token hash lookup. Unique: one hash,
            // one ticket, enforced rather than assumed.
            b.HasIndex(x => x.GuestTokenHash)
             .IsUnique()
             .HasFilter("[GuestTokenHash] IS NOT NULL");

            // The admin queue reads open first, then recent activity.
            b.HasIndex(x => new { x.Status, x.LastMessageAt });
            // A tournament admin's queue is scoped by tournament, then
            // the same open-first/recent order.
            b.HasIndex(x => new { x.TournamentId, x.Status, x.LastMessageAt });
            // The player's own ticket page and the closed-ticket trim
            // read one user's rows by status and close time.
            b.HasIndex(x => new { x.UserId, x.Status, x.ClosedAt })
             .IncludeProperties(x => x.CreatedAt);
            // The hourly purge scans closed rows by close time.
            b.HasIndex(x => new { x.Status, x.ClosedAt });

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.UserId)
             .IsRequired(false)
             .OnDelete(DeleteBehavior.Restrict);

            // A deleted tournament unlinks its tickets instead of blocking
            // the delete or taking support history with it.
            b.HasOne<Tournament>()
             .WithMany()
             .HasForeignKey(x => x.TournamentId)
             .IsRequired(false)
             .OnDelete(DeleteBehavior.SetNull);
        }
    }

    public class SupportTicketMessageConfiguration : IEntityTypeConfiguration<SupportTicketMessage>
    {
        public void Configure(EntityTypeBuilder<SupportTicketMessage> b)
        {
            b.Property(x => x.Body).HasMaxLength(2000);
            b.Property(x => x.ImageUrl).HasMaxLength(300);
            b.Property(x => x.ImagePublicId).HasMaxLength(200);

            b.HasIndex(x => new { x.SupportTicketId, x.SentAt });

            // Purging a ticket takes its thread with it.
            b.HasOne(x => x.SupportTicket)
             .WithMany(t => t.Messages)
             .HasForeignKey(x => x.SupportTicketId)
             .OnDelete(DeleteBehavior.Cascade);

            b.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(x => x.SenderUserId)
             .IsRequired(false)
             .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
