using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public sealed class RosterEntry
    {
        public readonly string TeamId, PlayerId;
        public readonly IReadOnlyList<string> Eligible;

        public RosterEntry(string teamId, string playerId, params string[] eligible)
        {
            TeamId = teamId;
            PlayerId = playerId;
            if (eligible != null) Eligible = new SnapshotList<string>(eligible);
        }
    }

    public sealed class Slot
    {
        public readonly string PlayerId, Position;
        public Slot(string playerId, string position)
        {
            PlayerId = playerId;
            Position = position;
        }
    }

    public sealed class Lineup
    {
        public readonly string TeamId, StarterId;
        public readonly IReadOnlyList<Slot> Order;
        public Lineup(string teamId, string starterId, IEnumerable<Slot> order)
        {
            TeamId = teamId;
            StarterId = starterId;
            if (order != null) Order = new SnapshotList<Slot>(order);
        }
    }

    public sealed class GameSide
    {
        public readonly string TeamId;
        public readonly IReadOnlyList<RosterEntry> Roster;
        public readonly Lineup Lineup;

        public GameSide(string teamId, IEnumerable<RosterEntry> roster, Lineup lineup)
        {
            TeamId = teamId;
            if (roster != null) Roster = new SnapshotList<RosterEntry>(roster);
            Lineup = lineup;
        }

        internal static bool Position(string pos)
        {
            switch (pos)
            {
                case "P": case "C": case "1B": case "2B": case "3B": case "SS":
                case "LF": case "CF": case "RF": case "DH": return true;
                default: return false;
            }
        }

        internal bool Valid(HashSet<string> allPlayers)
        {
            if (!Id.Valid(TeamId) || Roster == null || Lineup == null || Lineup.TeamId != TeamId ||
                !Id.Valid(Lineup.StarterId) || Lineup.Order == null || Lineup.Order.Count != 9) return false;
            var players = new Dictionary<string, RosterEntry>();
            foreach (var p in Roster)
            {
                if (p == null || p.TeamId != TeamId || !Id.Valid(p.PlayerId) || !allPlayers.Add(p.PlayerId) ||
                    p.Eligible == null || p.Eligible.Count == 0 || !p.Eligible.All(Position) ||
                    p.Eligible.Distinct().Count() != p.Eligible.Count) return false;
                players.Add(p.PlayerId, p);
            }
            var used = new HashSet<string>();
            var positions = new HashSet<string>();
            foreach (var slot in Lineup.Order.Concat(new[] { new Slot(Lineup.StarterId, "P") }))
            {
                RosterEntry p;
                if (slot == null || !Id.Valid(slot.PlayerId) || !players.TryGetValue(slot.PlayerId, out p) ||
                    !used.Add(slot.PlayerId) || !positions.Add(slot.Position) || !p.Eligible.Contains(slot.Position))
                    return false;
            }
            return true;
        }
    }

    public sealed class GameState
    {
        public readonly string GameId;
        public readonly GameSide Away, Home;
        public int Inning { get; internal set; } = 1;
        public string Half { get; internal set; } = "top";
        public int AwaySlot { get; internal set; } = 1;
        public int HomeSlot { get; internal set; } = 1;
        public int AwayRuns { get; internal set; }
        public int HomeRuns { get; internal set; }
        public int Outs { get; internal set; }
        public int Balls { get; internal set; }
        public int Strikes { get; internal set; }
        public int LastSeq { get; internal set; }
        public int PitchNo { get; internal set; }
        public string EndReason { get; internal set; }
        public bool Ended => EndReason != null;
        public GameSide Fielding => Half == "top" ? Home : Away;
        public GameSide Batting => Half == "top" ? Away : Home;
        public IReadOnlyList<Player> Players { get; internal set; }
        public string PitcherId => Players.Single(p => p.TeamId == Fielding.TeamId &&
            p.Status == Participation.ActivePitcher).PlayerId;
        public string BatterId => (Half == "top" ? Away.Lineup.Order[AwaySlot-1] : Home.Lineup.Order[HomeSlot-1]).PlayerId;
        public IReadOnlyList<Runner> Bases { get; internal set; } = new SnapshotList<Runner>(new Runner[3]);

        internal GameState(string gameId, GameSide away, GameSide home)
        {
            GameId = gameId;
            Away = away;
            Home = home;
            Players = new SnapshotList<Player>(Initial(away).Concat(Initial(home)));
        }

        static IEnumerable<Player> Initial(GameSide team)
        {
            foreach (var p in team.Roster)
            {
                var status = p.PlayerId == team.Lineup.StarterId ? Participation.ActivePitcher :
                    team.Lineup.Order.Any(x => x.PlayerId == p.PlayerId) ? Participation.InLineup : Participation.Bench;
                yield return new Player(p.PlayerId, team.TeamId, p.Eligible.Contains("P"), status);
            }
        }

        internal GameState Copy() => (GameState)MemberwiseClone();
    }

    public sealed class GameStart
    {
        public readonly GameState State;
        public string Reason => State == null ? "invalidLineup" : "ok";
        internal GameStart(GameState state) { State = state; }
    }

    public static partial class GameProgress
    {
        public static GameStart Start(string gameId, GameSide away, GameSide home)
        {
            var ids = new HashSet<string>();
            if (!Id.Valid(gameId) || away == null || home == null || away.TeamId == home.TeamId ||
                !away.Valid(ids) || !home.Valid(ids)) return new GameStart(null);
            return new GameStart(new GameState(gameId, away, home));
        }
    }
}
