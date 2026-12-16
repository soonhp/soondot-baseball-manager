using System;
using System.Collections.Generic;

namespace Soondot.Baseball.Simulation
{
    // Trusted synthetic pre-pitch snapshot. Speed belongs to the batter;
    // Field represents the defense. No result or movement overrides.
    public sealed class PitchInput
    {
        public readonly string GameId, PitcherId, BatterId, Approach;
        public readonly long ExpectedLastSeq, PitchNo;
        public readonly int Contact, Power, Eye, Speed, Field, Stuff, Control, Stamina, Fatigue;

        public PitchInput(string gameId, long expectedLastSeq, long pitchNo, string pitcherId,
            string batterId, int contact, int power, int eye, int speed, int field, int stuff,
            int control, int stamina, int fatigue, string approach = "careful")
        {
            GameId = gameId;
            ExpectedLastSeq = expectedLastSeq;
            PitchNo = pitchNo;
            PitcherId = pitcherId;
            BatterId = batterId;
            Contact = contact;
            Power = power;
            Eye = eye;
            Speed = speed;
            Field = field;
            Stuff = stuff;
            Control = control;
            Stamina = stamina;
            Fatigue = fatigue;
            Approach = approach;
        }

        static bool Rating(int n) => n >= 1 && n <= 100;
        internal bool Valid => Id.Valid(GameId) && Id.Valid(PitcherId) && Id.Valid(BatterId) &&
            ExpectedLastSeq >= 0 && ExpectedLastSeq <= int.MaxValue && PitchNo >= 1 && PitchNo <= int.MaxValue &&
            (Approach == "careful" || Approach == "aggressive") && Fatigue >= 0 && Fatigue <= 100 &&
            Rating(Contact) && Rating(Power) && Rating(Eye) && Rating(Speed) && Rating(Field) &&
            Rating(Stuff) && Rating(Control) && Rating(Stamina);
    }

    public sealed class PitchStep
    {
        public readonly GameState State;
        public readonly RngV1 Match;
        public readonly IReadOnlyList<ProgressEvent> Events;

        internal PitchStep(GameState state, RngV1 match, IReadOnlyList<ProgressEvent> events)
        {
            State = state;
            Match = match;
            Events = events;
        }
    }

    public static class PitchResolver
    {
        public static string Validate(GameState game, RngV1 match, PitchInput input)
        {
            PitchStep ignored;
            return Project(game,match,input,out ignored);
        }

        public static PitchStep Step(GameState game, RngV1 match, PitchInput input)
        {
            PitchStep step;
            return Project(game,match,input,out step) == "ok" ? step :
                new PitchStep(game,match,new SnapshotList<ProgressEvent>(new ProgressEvent[0]));
        }

        internal static string Project(GameState game, RngV1 match, PitchInput p, out PitchStep step,
            bool pendingDecision = false)
        {
            step = null;
            if (game == null || match == null || p == null || !p.Valid) return "invalidPitch";
            string reason = GameProgress.CheckTurn(game,p.GameId,p.ExpectedLastSeq,p.PitchNo,p.PitcherId,p.BatterId,pendingDecision);
            if (reason != "ok") return reason;

            // The caller supplies the game's match stream. Stage even unused draws
            // locally; Next owns raw rejection and checked position accounting.
            try
            {
                int location = Draw(ref match);
                int swing = Draw(ref match);
                int contact = Draw(ref match);
                int batted = Draw(ref match);
                int advance = Draw(ref match);
                var pitch = Resolve(game,p,location,swing,contact,batted,advance);
                GameStep progress;
                reason = GameProgress.Project(game,pitch,out progress);
                if (reason == "ok") step = new PitchStep(progress.State,match,progress.Events);
                return reason;
            }
            catch (OverflowException) { return "overflow"; }
        }

        static int Draw(ref RngV1 cursor)
        {
            ulong value;
            cursor = cursor.Next(10000,out value);
            return (int)value;
        }

        // Synthetic v1: exclusive upper cuts in basis points, not fitted statistics.
        static ResolvedPitch Resolve(GameState g, PitchInput p, int location, int offer,
            int contact, int batted, int advance)
        {
            bool hitByPitch = location < 80;
            bool zone = location < 5580 + 20*(p.Control-50) + 4*(p.Stamina-50) - 10*p.Fatigue;
            int swingCut = zone ? 6500 : 2500 - 12*(p.Eye-50);
            if (p.Approach == "aggressive") swingCut += 1200;
            bool swing = !hitByPitch && offer < swingCut;
            string result;
            BattedPlay play = null;
            if (hitByPitch) result = "hbp";
            else if (!swing) result = zone ? "calledStrike" : "ball";
            else if (contact >= 7500 + 10*(p.Contact-p.Stuff)) result = "miss";
            else if (batted < 3500) result = "foul";
            else
            {
                result = "inPlay";
                play = Fair(g,p,batted,advance);
            }
            return new ResolvedPitch(p.GameId,p.ExpectedLastSeq,p.PitchNo,p.PitcherId,p.BatterId,swing,result,play);
        }

        static BattedPlay Fair(GameState g, PitchInput p, int ball, int advance)
        {
            int homer = 3800 + 4*(p.Power-50);
            int triple = homer + p.Speed;
            int single = 5600 + 4*(p.Speed-p.Field);
            bool extra = advance < 5000 - 30*(p.Field-50);
            if (ball < homer) return Reach(g,"homeRun",4,false);
            if (ball < triple) return Reach(g,"triple",3,false);
            if (ball < triple+450) return Reach(g,"double",2,extra);
            if (ball < single) return Reach(g,"single",1,extra);
            if (ball < single+200-p.Field) return Reach(g,"error",1,false);

            return FieldOut(g,ball < 7000 && extra);
        }

        internal static BattedPlay FieldOut(GameState g, bool fly)
        {
            var caught = new Move(g.BatterId,0,1,"out");
            if (fly && g.Outs < 2 && g.Bases[2] != null)
                return new BattedPlay("sacFly","CF",4,new[] {
                    caught, new Move(g.Bases[2].PlayerId,3,4,"safe") },null);
            return new BattedPlay("out","SS",1,new[] { caught },g.Outs == 2 ? "beforeFirst" : null);
        }

        internal static BattedPlay Reach(GameState g, string kind, int bags, bool extra)
        {
            var moves = new List<Move>();
            int? target = null;
            for (int i=3; i>=1; i--)
            {
                var runner = g.Bases[i-1];
                if (runner == null) continue;
                int to = Math.Min(4,i+bags);
                // A runner otherwise stopping at third beats the throw home.
                if (extra && to == 3) target = to = 4;
                moves.Add(new Move(runner.PlayerId,i,to,"safe"));
            }
            moves.Add(new Move(g.BatterId,0,bags,"safe"));
            return new BattedPlay(kind,bags == 4 ? null : "LF",target,moves,null);
        }
    }
}
