using System;
using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public enum MatchPhase { Offense, Defense, Pitch, Ended }
    [Flags]
    public enum MatchWarning { None = 0, ScoringPosition = 1, Fatigue = 2, Candidate = 4 }

    // Synthetic data only. Normally one constant fatigue value. Boundary fixtures
    // can supply a predeclared series, holding the last sample indefinitely.
    public sealed class MatchRatings
    {
        public readonly string PlayerId;
        public readonly int Contact, Power, Eye, Speed, Stuff, Control, Stamina;
        public readonly IReadOnlyList<int> Fatigue;

        public MatchRatings(string playerId, int contact, int power, int eye, int speed,
            int stuff, int control, int stamina, params int[] fatigue)
        {
            PlayerId = playerId;
            Contact = contact;
            Power = power;
            Eye = eye;
            Speed = speed;
            Stuff = stuff;
            Control = control;
            Stamina = stamina;
            Fatigue = new SnapshotList<int>(fatigue);
            if (!Id.Valid(playerId) || Fatigue.Count == 0 || Fatigue.Any(x => x < 0 || x > 100) ||
                new[] {contact,power,eye,speed,stuff,control,stamina}.Any(x => x < 1 || x > 100))
                throw new ArgumentException("Invalid synthetic ratings");
        }

        internal int At(int completed) => Fatigue[Math.Min(completed,Fatigue.Count-1)];
    }

    public sealed class MatchState
    {
        public GameState Game { get; internal set; }
        public RngV1 Match { get; internal set; }
        public RngV1 Ai { get; internal set; }
        public MatchPhase Phase { get; internal set; }
        public string Approach { get; internal set; } = "careful";
        public int AwayField { get; internal set; }
        public int HomeField { get; internal set; }
        public IReadOnlyList<MatchRatings> Ratings { get; internal set; }
        public IReadOnlyList<string> FatigueAcknowledged { get; internal set; } = new SnapshotList<string>(new string[0]);
        public bool ScoringAcknowledged { get; internal set; }
        public IReadOnlyList<Command> AcceptedCommands { get; internal set; } = new SnapshotList<Command>(new Command[0]);
        public IReadOnlyList<GameEvent> Ledger { get; internal set; } = new SnapshotList<GameEvent>(new GameEvent[0]);

        internal MatchState() { }
        internal MatchState Copy() => (MatchState)MemberwiseClone();
        internal MatchRatings For(string id) => Ratings.Single(p => p.PlayerId == id);
        internal bool Tired(string id) => For(id).At(Game.PitchNo) >= 70;
        internal bool Scoring => Game.Bases[1] != null || Game.Bases[2] != null;
    }

    public sealed class MatchStep
    {
        public readonly string Reason;
        public readonly MatchState State;
        public readonly IReadOnlyList<GameEvent> Events;

        internal MatchStep(MatchState state, string reason, IEnumerable<GameEvent> events = null)
        {
            State = state;
            Reason = reason;
            Events = new SnapshotList<GameEvent>(events ?? new GameEvent[0]);
            if (reason == "ok") state.Ledger = new SnapshotList<GameEvent>(state.Ledger.Concat(Events));
        }
    }
}
