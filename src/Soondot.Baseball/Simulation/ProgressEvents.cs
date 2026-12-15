using System.Collections.Generic;

namespace Soondot.Baseball.Simulation
{
    // Synthetic engine input, not a manager command.
    public sealed class ResolvedPitch
    {
        public readonly string GameId, PitcherId, BatterId, Result;
        public readonly long ExpectedLastSeq, PitchNo;
        public readonly bool Swing;
        public readonly BattedPlay BattedPlay;

        public ResolvedPitch(string gameId, long expectedLastSeq, long pitchNo, string pitcherId,
            string batterId, bool swing, string result, BattedPlay battedPlay = null)
        {
            GameId = gameId;
            ExpectedLastSeq = expectedLastSeq;
            PitchNo = pitchNo;
            PitcherId = pitcherId;
            BatterId = batterId;
            Swing = swing;
            Result = result;
            BattedPlay = battedPlay;
        }
    }

    public sealed class Move
    {
        public readonly string PlayerId, Call;
        public readonly int From, To;
        public Move(string playerId, int from, int to, string call)
        {
            PlayerId = playerId;
            From = from;
            To = to;
            Call = call;
        }
    }

    public sealed class BattedPlay
    {
        public readonly string Kind, FieldTo, ThirdOutKind;
        public readonly int? ThrowTo;
        public readonly IReadOnlyList<Move> Moves;

        public BattedPlay(string kind, string fieldTo, int? throwTo, IEnumerable<Move> moves, string thirdOutKind)
        {
            Kind = kind;
            FieldTo = fieldTo;
            ThrowTo = throwTo;
            if (moves != null) Moves = new SnapshotList<Move>(moves);
            ThirdOutKind = thirdOutKind;
        }
    }

    public abstract class ProgressEvent
    {
        public readonly int Seq;
        public readonly string GameId, Type;
        internal ProgressEvent(GameState next, string type)
        {
            Seq = checked(++next.LastSeq);
            GameId = next.GameId;
            Type = type;
        }
    }

    public sealed class PitchEvent : ProgressEvent
    {
        public readonly int PitchNo;
        public readonly string PitcherId, BatterId, Result;
        public readonly bool Swing;
        internal PitchEvent(GameState next, ResolvedPitch p) : base(next, "pitch")
        {
            PitchNo = next.PitchNo;
            PitcherId = p.PitcherId;
            BatterId = p.BatterId;
            Swing = p.Swing;
            Result = p.Result;
        }
    }

    public sealed class PlayEvent : ProgressEvent
    {
        public readonly int PitchNo, OutsAdded, RunsAdded;
        public readonly string Kind, FieldTo, ThirdOutKind;
        public readonly int? ThrowTo;
        public readonly IReadOnlyList<Move> Moves;
        internal PlayEvent(GameState next, BattedPlay play, int outs, int runs) : base(next, "play")
        {
            PitchNo = next.PitchNo;
            Kind = play.Kind;
            FieldTo = play.FieldTo;
            ThrowTo = play.ThrowTo;
            ThirdOutKind = play.ThirdOutKind;
            Moves = play.Moves;
            OutsAdded = outs;
            RunsAdded = runs;
        }
    }

    public sealed class HalfEndedEvent : ProgressEvent
    {
        public readonly int Inning;
        public readonly string Half;
        internal HalfEndedEvent(GameState next) : base(next, "halfEnded")
        {
            Inning = next.Inning;
            Half = next.Half;
        }
    }

    public sealed class GameEndedEvent : ProgressEvent
    {
        public readonly int AwayRuns, HomeRuns;
        public readonly string EndReason;
        internal GameEndedEvent(GameState next) : base(next, "gameEnded")
        {
            AwayRuns = next.AwayRuns;
            HomeRuns = next.HomeRuns;
            EndReason = next.EndReason;
        }
    }

    public sealed class GameStep
    {
        public readonly GameState State;
        public readonly IReadOnlyList<ProgressEvent> Events;
        internal GameStep(GameState state, IEnumerable<ProgressEvent> events)
        {
            State = state;
            Events = new SnapshotList<ProgressEvent>(events);
        }
    }
}
