using System;
using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public sealed class Decision
    {
        public string GameId { get; }
        public string DecisionId { get; }
        public string TeamId { get; }
        public string Choice { get; }
        public int EffectivePitchNo { get; }

        internal Decision(Command command)
        {
            GameId = command.GameId;
            DecisionId = command.CommandId;
            TeamId = command.TeamId;
            Choice = command.Choice;
            EffectivePitchNo = (int)command.EffectivePitchNo;
        }
    }

    public sealed class PitcherChanged
    {
        public string GameId { get; }
        public string OutId { get; }
        public string InId { get; }
        public int EffectivePitchNo { get; }

        internal PitcherChanged(Command command, string outgoing)
        {
            GameId = command.GameId;
            OutId = outgoing;
            InId = command.TargetId;
            EffectivePitchNo = (int)command.EffectivePitchNo;
        }
    }

    public sealed class GameEvent
    {
        public int Seq { get; }
        public string Type { get; }
        public object Payload { get; }

        internal GameEvent(int seq, string type, object payload)
        {
            Seq = seq;
            Type = type;
            Payload = payload;
        }
    }

    public sealed class StepResult
    {
        public DefenseState State { get; }
        public IReadOnlyList<GameEvent> Events { get; }

        internal StepResult(DefenseState state, params GameEvent[] events)
        {
            State = state;
            Events = new SnapshotList<GameEvent>(events);
        }
    }

    public static class Defense
    {
        public static string Validate(DefenseState state, Command command)
        {
            return Check(state, command, false, state != null && state.PendingDefense);
        }

        internal static string Check(DefenseState state, Command command, bool offense, bool pending)
        {
            if (state == null || command == null || !Id.Valid(command.CommandId) || !Id.Valid(command.GameId) ||
                !Id.Valid(command.TeamId) || command.ExpectedLastSeq < 0 || command.ExpectedLastSeq > int.MaxValue ||
                command.EffectivePitchNo < 1 || command.EffectivePitchNo > int.MaxValue ||
                (offense ? command.Choice != "careful" && command.Choice != "aggressive" :
                    command.Choice != "keep" && command.Choice != "change") ||
                (command.Choice == "change" ? !Id.Valid(command.TargetId) : command.TargetId != null))
                return "invalidCommand";
            if (command.GameId != state.GameId) return "wrongGame";
            if (state.AcceptedCommands.Any(c => c.CommandId == command.CommandId)) return "duplicateCommand";
            if (command.ExpectedLastSeq != state.LastSeq) return "staleSeq";
            if (state.Ended) return "gameEnded";
            if (!pending) return "wrongPhase";
            if (command.TeamId != state.TeamId) return "wrongTeam";

            bool change = command.Choice == "change";
            if (change)
            {
                var target = state.Players.FirstOrDefault(p => p.PlayerId == command.TargetId);
                if (target == null || target.TeamId != state.TeamId) return "invalidTarget";
                if (target.Status == Participation.Removed) return "reentryDenied";
                if (!target.CanPitch || target.Status != Participation.Bench) return "invalidTarget";
            }

            // At the pitch limit no valid input can name the next pitch.
            if (state.PitchNo == int.MaxValue) return "overflow";
            if (command.EffectivePitchNo != state.PitchNo + 1) return "wrongPitch";
            if (state.LastSeq > int.MaxValue - (change ? 2 : 1)) return "overflow";
            return "ok";
        }

        public static StepResult Step(DefenseState state, Command command)
        {
            if (Validate(state, command) != "ok") return new StepResult(state);

            int seq = state.LastSeq;
            var decision = new GameEvent(++seq, "decision", new Decision(command));
            IEnumerable<Player> players = state.Players;
            GameEvent[] events;
            if (command.Choice == "change")
            {
                var change = new PitcherChanged(command, state.ActivePitcherId);
                events = new[] { decision, new GameEvent(++seq, "pitcherChanged", change) };
                players = state.Players.Select(p => Substitute(p, change));
            }
            else events = new[] { decision };

            var next = new DefenseState(state.GameId, state.TeamId, seq, state.PitchNo, state.Ended,
                false, state.Outs, state.Balls, state.Strikes, state.Bases, players,
                state.AcceptedCommands.Concat(new[] { command }), state.Match, state.Ai);
            return new StepResult(next, events);
        }

        internal static Player Substitute(Player player, PitcherChanged change)
        {
            if (player.PlayerId != change.OutId && player.PlayerId != change.InId) return player;
            var status = player.PlayerId == change.OutId ? Participation.Removed : Participation.ActivePitcher;
            return new Player(player.PlayerId, player.TeamId, player.CanPitch, status);
        }
    }
}
