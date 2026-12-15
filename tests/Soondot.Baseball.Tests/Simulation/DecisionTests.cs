using System;
using System.Collections.Generic;
using Soondot.Baseball.Simulation;

internal static partial class SimulationTests
{
    private static Command Cmd(string id = "d1", string game = "g", long seq = 12,
        string team = "B", string choice = "change", string target = "relief", long pitch = 9)
    {
        return new Command(id, game, seq, team, choice, target, pitch);
    }

    private static DefenseState Fixture(int seq = 12, int pitch = 8, bool ended = false,
        bool pending = true, params Command[] history)
    {
        var players = new[] {
            new Player("starter", "B", true, Participation.ActivePitcher),
            new Player("relief", "B", true, Participation.Bench),
            new Player("other", "A", true, Participation.Bench),
            new Player("used", "B", true, Participation.InLineup),
            new Player("catcher", "B", false, Participation.Bench),
            new Player("old", "B", true, Participation.Removed)
        };
        var bases = new[] { null, new Runner("a", "old"), new Runner("b", "starter") };
        var state = new DefenseState("g", "B", seq, pitch, ended, pending, 1, 3, 2, bases,
            players, history, RngV1.Create("seed", "g", "match"), RngV1.Create("seed", "g", "ai"));
        players[0] = null;
        bases[1] = null;
        return state;
    }

    private static void Reject(DefenseState s, Command c, string reason)
    {
        Check(Defense.Validate(s, c) == reason, reason);
        var result = Defense.Step(s, c);
        Check(result.State == s && result.Events.Count == 0, "atomic " + reason);
    }

    // Mono's array-backed read-only wrapper exposes the array via SyncRoot.
    private static void Probe<T>(IReadOnlyList<T> view, int index, T replacement, string label)
    {
        var collection = view as System.Collections.ICollection;
        var array = collection == null ? null : collection.SyncRoot as T[];
        if (array != null)
        {
            array[index] = replacement;
            Console.WriteLine("SyncRoot write: " + label);
        }
    }

    private static void CheckView<T>(IReadOnlyList<T> view, string label)
    {
        Check(!(view is System.Collections.ICollection) && !(view is ICollection<T>), label);
        int i = 0;
        foreach (var item in (System.Collections.IEnumerable)view)
            Check(Object.Equals(item, view[i++]), label + " enumeration");
        Check(i == view.Count, label + " count");
    }

    private static void SnapshotIsolation()
    {
        foreach (var command in new[] { Cmd(), Cmd(choice: "keep", target: null) })
        {
            bool change = command.Choice == "change";
            var result = Defense.Step(Fixture(), command);
            var state = result.State;
            Probe(state.AcceptedCommands, 0, Cmd(id: "replacement"), "history");
            Probe(state.Bases, 2, new Runner("b", "relief"), "bases");
            Probe(state.Players, 0, state.Players[1], "players");
            Probe(result.Events, 0, change ? result.Events[1] : null, "events");

            Reject(state, command, "duplicateCommand");
            Check(state.AcceptedCommands.Count == 1 && state.AcceptedCommands[0] == command, "history");
            Check(state.Bases[1].ResponsiblePitcherId == "old" &&
                  state.Bases[2].ResponsiblePitcherId == "starter", "runner responsibility");
            Check(state.ActivePitcherId == (change ? "relief" : "starter") &&
                  state.Players[0].Status == (change ? Participation.Removed : Participation.ActivePitcher) &&
                  state.Players[1].Status == (change ? Participation.ActivePitcher : Participation.Bench), "pitchers");
            Check(result.Events.Count == (change ? 2 : 1) && result.Events[0].Type == "decision" &&
                  result.Events[0].Seq == 13 && (!change || (result.Events[1].Type == "pitcherChanged" &&
                  result.Events[1].Seq == 14)), "ordered events");
            CheckView(state.AcceptedCommands, "history");
            CheckView(state.Bases, "bases");
            CheckView(state.Players, "players");
            CheckView(result.Events, "events");
        }
    }

    private static void Decisions()
    {
        var prior = Cmd(id: "prior", seq: 11, team: "A", choice: "careful", target: null);
        var history = new[] { prior };
        var s = Fixture(history: history);
        history[0] = null;
        var c = Cmd();
        Check(Defense.Validate(s, c) == "ok", "valid change");
        var result = Defense.Step(s, c);
        var next = result.State;
        Check(next != s && next.LastSeq == 14 && !next.PendingDefense && !next.Ended, "commit");
        Check(next.ActivePitcherId == "relief" && next.Players[0].Status == Participation.Removed &&
              next.Players[1].Status == Participation.ActivePitcher, "substitution");
        Check(next.AcceptedCommands.Count == 2 && next.AcceptedCommands[0] == prior &&
              next.AcceptedCommands[1] == c, "complete immutable history");
        Check(next.PitchNo == 8 && next.Balls == 3 && next.Strikes == 2 && next.Outs == 1 &&
              next.Match == s.Match && next.Ai == s.Ai, "no pitch");
        Check(next.Bases[0] == null && next.Bases[1].ResponsiblePitcherId == "old" &&
              next.Bases[2].ResponsiblePitcherId == "starter" && next.Bases[2].PlayerId == "b", "inherited");
        Check(result.Events.Count == 2 && result.Events[0].Seq == 13 && result.Events[0].Type == "decision" &&
              result.Events[1].Seq == 14 && result.Events[1].Type == "pitcherChanged", "event order");
        var decision = (Decision)result.Events[0].Payload;
        var change = (PitcherChanged)result.Events[1].Payload;
        Check(decision.GameId == "g" && decision.TeamId == "B" && decision.DecisionId == "d1" &&
              decision.Choice == "change" && decision.EffectivePitchNo == 9, "decision payload");
        Check(change.GameId == "g" && change.OutId == "starter" && change.InId == "relief" &&
              change.EffectivePitchNo == 9, "change payload");
        Check(s.PendingDefense && s.ActivePitcherId == "starter" && s.LastSeq == 12 &&
              s.AcceptedCommands.Count == 1 && s.Players[1].Status == Participation.Bench, "source");
        Throws<InvalidCastException>(() => ((IList<Player>)next.Players)[0] = null);
        Throws<InvalidCastException>(() => ((IList<Runner>)next.Bases)[1] = null);
        Throws<InvalidCastException>(() => ((IList<Command>)next.AcceptedCommands).Clear());
        Reject(next, c, "duplicateCommand");
        Reject(next, Cmd(id: "fresh", seq: 14), "wrongPhase");
        var keep = Cmd(choice: "keep", target: null, seq: 0, pitch: 1);
        var kept = Defense.Step(Fixture(0, 0), keep);
        Check(kept.Events.Count == 1 && kept.Events[0].Seq == 1 && kept.Events[0].Type == "decision" &&
              ((Decision)kept.Events[0].Payload).Choice == "keep" && kept.State.ActivePitcherId == "starter" &&
              kept.State.AcceptedCommands[0] == keep && !kept.State.PendingDefense && kept.State.PitchNo == 0, "keep");
        var resumed = new DefenseState("g", "B", 15, 9, false, true, 1, 3, 2, next.Bases,
            next.Players, next.AcceptedCommands, next.Match, next.Ai);
        Reject(resumed, Cmd(id: "d2", seq: 15, target: "starter", pitch: 10), "reentryDenied");
        Reject(resumed, Cmd(id: "d2", seq: 15, target: "relief", pitch: 10), "invalidTarget");
        Check(Defense.Step(Fixture(int.MaxValue - 1), Cmd(seq: int.MaxValue - 1, choice: "keep", target: null))
              .State.LastSeq == int.MaxValue, "one slot remains");
        Errors(s);
    }

    private static void Errors(DefenseState s)
    {
        const int max = int.MaxValue;
        foreach (var bad in new[] { null, Cmd(id: ""), Cmd(game: "a\n"), Cmd(team: "가"),
            Cmd(id: new string('x', 65)), Cmd(target: null), Cmd(target: "a b"), Cmd(choice: "keep"),
            Cmd(choice: "aggressive", target: null), Cmd(choice: "careful", target: null), Cmd(choice: null),
            Cmd(seq: -1), Cmd(seq: max + 1L), Cmd(pitch: 0), Cmd(pitch: max + 1L), Cmd(game: "x", id: null) })
            Reject(s, bad, "invalidCommand");
        Check(Defense.Validate(s, Cmd(id: new string('_', 63) + "-")) == "ok", "ID limit");
        Reject(s, Cmd(id: "prior", game: "G"), "wrongGame");
        Reject(s, Cmd(id: "prior", seq: 11), "duplicateCommand");
        var ended = Fixture(ended: true, pending: false);
        Reject(ended, Cmd(seq: 13), "staleSeq");
        Reject(ended, Cmd(), "gameEnded");
        Reject(Fixture(pending: false), Cmd(team: "A"), "wrongPhase");
        Reject(s, Cmd(team: "b", target: "missing"), "wrongTeam");
        foreach (string target in new[] { "other", "starter", "used", "catcher", "missing", "Relief" })
            Reject(s, Cmd(target: target, pitch: 8), "invalidTarget");
        Reject(s, Cmd(target: "old", pitch: 8), "reentryDenied");
        Reject(Fixture(max), Cmd(seq: max, pitch: 8), "wrongPitch");
        Reject(Fixture(max - 1), Cmd(seq: max - 1), "overflow");
        Reject(Fixture(max), Cmd(seq: max, choice: "keep", target: null), "overflow");
        Reject(Fixture(max, max), Cmd(seq: max, pitch: max), "overflow");
        Check(Defense.Step(Fixture(max - 2, max - 1), Cmd(seq: max - 2, pitch: max)).State.LastSeq == max,
              "exact capacity");
    }
}
