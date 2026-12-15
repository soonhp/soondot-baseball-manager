using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    // Do not implement ICollection: on Mono, SyncRoot can expose backing storage.
    internal sealed class SnapshotList<T> : IReadOnlyList<T>
    {
        private readonly List<T> items = new List<T>();

        internal SnapshotList(IEnumerable<T> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            // Never pass our storage to a caller-supplied ICollection<T>.CopyTo.
            foreach (var item in source) items.Add(item);
        }

        public int Count => items.Count;
        public T this[int index] => items[index];
        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class Command
    {
        public string CommandId { get; }
        public string GameId { get; }
        public long ExpectedLastSeq { get; }
        public string TeamId { get; }
        public string Choice { get; }
        public string TargetId { get; }
        public long EffectivePitchNo { get; }

        // Wider inputs let Validate reject values outside the counter domain.
        public Command(string commandId, string gameId, long expectedLastSeq, string teamId,
                       string choice, string targetId, long effectivePitchNo)
        {
            CommandId = commandId;
            GameId = gameId;
            ExpectedLastSeq = expectedLastSeq;
            TeamId = teamId;
            Choice = choice;
            TargetId = targetId;
            EffectivePitchNo = effectivePitchNo;
        }
    }

    public enum Participation { Bench, InLineup, ActivePitcher, Removed }

    public sealed class Player
    {
        public string PlayerId { get; }
        public string TeamId { get; }
        public bool CanPitch { get; }
        public Participation Status { get; }

        public Player(string playerId, string teamId, bool canPitch, Participation status)
        {
            PlayerId = playerId;
            TeamId = teamId;
            CanPitch = canPitch;
            Status = status;
        }
    }

    public sealed class Runner
    {
        public string PlayerId { get; }
        public string ResponsiblePitcherId { get; }

        public Runner(string playerId, string responsiblePitcherId)
        {
            PlayerId = playerId;
            ResponsiblePitcherId = responsiblePitcherId;
        }
    }

    // Decision-only projection of a validated game. Bench means unused this game.
    public sealed class DefenseState
    {
        public string GameId { get; }
        public string TeamId { get; }
        public int LastSeq { get; }
        public int PitchNo { get; }
        public bool Ended { get; }
        public bool PendingDefense { get; }
        public int Outs { get; }
        public int Balls { get; }
        public int Strikes { get; }
        public IReadOnlyList<Runner> Bases { get; }
        public IReadOnlyList<Player> Players { get; }
        public string ActivePitcherId { get; }
        public IReadOnlyList<Command> AcceptedCommands { get; }
        public RngV1 Match { get; }
        public RngV1 Ai { get; }

        public DefenseState(string gameId, string teamId, int lastSeq, int pitchNo, bool ended,
            bool pendingDefense, int outs, int balls, int strikes, IEnumerable<Runner> bases,
            IEnumerable<Player> players, IEnumerable<Command> acceptedCommands, RngV1 match, RngV1 ai)
        {
            GameId = gameId;
            TeamId = teamId;
            LastSeq = lastSeq;
            PitchNo = pitchNo;
            Ended = ended;
            PendingDefense = pendingDefense;
            Outs = outs;
            Balls = balls;
            Strikes = strikes;
            Bases = new SnapshotList<Runner>(bases);
            Players = new SnapshotList<Player>(players);
            AcceptedCommands = new SnapshotList<Command>(acceptedCommands);
            Match = match;
            Ai = ai;

            if (!Id.Valid(gameId) || !Id.Valid(teamId) || lastSeq < 0 || pitchNo < 0 ||
                outs < 0 || outs > 2 || balls < 0 || balls > 3 || strikes < 0 || strikes > 2 ||
                Bases.Count != 3 || match == null || ai == null ||
                Players.Any(p => p == null || !Id.Valid(p.PlayerId)) ||
                Players.Select(p => p.PlayerId).Distinct().Count() != Players.Count ||
                AcceptedCommands.Any(c => c == null || c.GameId != gameId))
                throw new ArgumentException("Invalid defense snapshot");

            var active = Players.Single(p => p.TeamId == teamId && p.Status == Participation.ActivePitcher);
            if (!active.CanPitch) throw new ArgumentException("Ineligible active pitcher");
            ActivePitcherId = active.PlayerId;
        }
    }
}
