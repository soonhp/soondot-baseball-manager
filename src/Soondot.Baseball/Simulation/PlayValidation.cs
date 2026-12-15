using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public static partial class GameProgress
    {
        // One final destination per mover. A runner omitted from the list holds.
        // Calls are chronological, but occupancy changes as a single transaction.
        static bool ValidPlay(GameState s, BattedPlay play)
        {
            if (play.Moves == null || play.Moves.Count < 1 || play.Moves.Count > 4 ||
                play.ThrowTo < 1 || play.ThrowTo > 4 || play.FieldTo == "DH" ||
                (play.FieldTo != null && !GameSide.Position(play.FieldTo))) return false;

            var moves = new Move[4];
            int outs = 0;
            string third = null;
            foreach (var m in play.Moves)
            {
                if (m == null || m.From < 0 || m.From > 3 || moves[m.From] != null ||
                    m.To <= m.From || m.To > 4 || (m.Call != "safe" && m.Call != "out")) return false;
                string source = m.From == 0 ? s.BatterId : s.Bases[m.From-1]?.PlayerId;
                if (source == null || m.PlayerId != source) return false;
                moves[m.From] = m;
                if (m.Call == "safe" && m.To == 4)
                {
                    for (int lead = m.From+1; lead <= 3; lead++)
                        if (s.Bases[lead-1] != null && moves[lead] == null) return false;
                }
                if (m.Call == "out")
                {
                    // Until this call the runner was live. No earlier call for
                    // a trailing runner could have gone beyond this bag.
                    for (int behind = 0; behind < m.From; behind++)
                        if (moves[behind]?.To > m.To) return false;
                    outs++;
                    if (s.Outs+outs > 3) return false;
                    if (s.Outs+outs == 3) third = ThirdOut(s, moves, m);
                }
            }
            if (moves[0] == null || third != play.ThirdOutKind) return false;

            // Even a tag attempt cannot go beyond a live lead runner. Only
            // survivors occupy a bag; a tag at the same bag is possible.
            int leadBase = 4;
            for (int i=3; i>=0; i--)
            {
                if (i > 0 && s.Bases[i-1] == null) continue;
                int destination = moves[i]?.To ?? i;
                if (destination > leadBase) return false;
                if (moves[i]?.Call == "out") continue;
                if (destination == leadBase && destination != 4) return false;
                leadBase = destination;
            }
            var batter = moves[0];
            bool safe = batter.Call == "safe";
            switch (play.Kind)
            {
                case "single": return safe && batter.To == 1;
                case "double": return safe && batter.To == 2;
                case "triple": return safe && batter.To == 3;
                case "homeRun": return outs == 0 && play.ThrowTo == null &&
                    play.Moves.Count == 1+s.Bases.Count(r => r != null) && play.Moves.All(m => m.To == 4);
                case "error": return safe && batter.To < 4;
                case "out": return outs > 0 && (!safe || batter.To == 1);
                case "sacFly": case "sacBunt":
                    if (play.Kind == "sacFly" && play.Moves[0].From != 0) return false;
                    return !safe && batter.To == 1 && s.Outs < 2 && play.Moves.Any(m =>
                        m.From > 0 && m.Call == "safe" && (play.Kind == "sacBunt" || m.To == 4));
                default: return false;
            }
        }

        static string ThirdOut(GameState s, Move[] seen, Move m)
        {
            if (m.From == 0) return m.To == 1 ? "beforeFirst" : "tag";
            // A gap or an earlier retirement behind this runner removes the force.
            if (m.To != m.From+1 || seen[0]?.Call == "out") return "tag";
            for (int i=1; i<m.From; i++)
                if (s.Bases[i-1] == null || seen[i]?.Call == "out") return "tag";
            return "force";
        }
    }
}
