using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace CodeRoute
{
    // Reading the road and the player's driving: speed vs posted limit, red lights, wrong way. Then who saw it.
    public sealed partial class LawScript
    {
        // ---- road under the player (refreshed every 250 ms)
        private string street = "", cross = "", zone = "";
        private RoadKind road;
        private int limit = 30;
        private bool onRoad;
        private int nextRoad, nextWitness, nextRed, nextWrong, nextCamCheck, redQuiet;

        private Vehicle[] around = new Vehicle[0];
        private readonly List<Vehicle> patrols = new List<Vehicle>();
        private readonly Dictionary<int, int> carSince = new Dictionary<int, int>();       // vehicle -> game time the player got in
        private readonly Dictionary<int, int> patrolDecided = new Dictionary<int, int>();  // patrol -> last decision (one per 20 s)
        private readonly Dictionary<int, string> patrolNames = new Dictionary<int, string>();
        private int lastStopEnd = -3600000;

        // Reused native out-arguments (no allocation per call).
        private readonly OutputArgument outA = new OutputArgument(), outB = new OutputArgument(), outLf = new OutputArgument(),
            outLb = new OutputArgument(), outW = new OutputArgument(), outDensity = new OutputArgument(), outFlags = new OutputArgument();

        private void InitWorld()
        {
            foreach (string n in new[] { "police", "police2", "police3", "police4", "policeb", "sheriff", "sheriff2", "pranger" })
                patrolNames[new Model(n).Hash] = n;
            lightModels = new Model[TrafficLightModels.Length];
            for (int i = 0; i < TrafficLightModels.Length; i++) lightModels[i] = new Model(TrafficLightModels[i]);
            for (int i = 0; i + 1 < HighwayCams.Length; i += 2)
                fixedCams.Add(new Cam { Pos = new Vector3(HighwayCams[i], HighwayCams[i + 1], 0f), Fixed = true });
        }

        private void DetectTick(Ped me, Vehicle v, int now)
        {
            if (!carSince.ContainsKey(v.Handle)) { if (carSince.Count > 100) carSince.Clear(); carSince[v.Handle] = now; }
            if (now >= nextRoad) { nextRoad = now + 250; ReadRoad(v); }
            if (now >= nextWitness) { nextWitness = now + 300; ScanAround(me, v); Speeding(v, now); }
            if (now >= nextRed) { nextRed = now + 200; RedLights(v, now); }
            if (now >= nextCamCheck) { nextCamCheck = now + 200; CameraCheck(me, v, now); }
            if (now >= nextWrong) { nextWrong = now + 500; WrongWay(v, now); }
        }

        private void ResetDetect()
        {
            red = null;
            wrongSince = 0;
            wrongReported = false;
        }

        // Same street lookup as the HumanTrafficAI sign, so the limit enforced is the limit shown.
        private void ReadRoad(Vehicle v)
        {
            Vector3 p = v.Position;
            string c;
            street = World.GetStreetName(p, out c) ?? "";
            cross = c ?? "";
            road = Rules.Classify(street);
            limit = Rules.LimitMph(road);
            zone = Zone(p);
            onRoad = Function.Call<bool>(Hash.IS_POINT_ON_ROAD, p.X, p.Y, p.Z, v);
        }

        private string StreetPair() { return cross.Length > 0 && cross != street ? street + " / " + cross : street; }

        // Patrols around: marked or unmarked units driven by an officer who is not already busy.
        private void ScanAround(Ped me, Vehicle v)
        {
            around = World.GetNearbyVehicles(me.Position, 160f);
            patrols.Clear();
            foreach (Vehicle c in around)
            {
                if (c == null || !c.Exists() || c.Handle == v.Handle || c.IsDead || !patrolNames.ContainsKey(c.Model.Hash)) continue;
                if (c.IsSirenActive) continue;                                  // on a call or another stop
                if (c.IsPersistent && !IsTrap(c)) continue;                     // Tactical Pursuit units, missions
                Ped d = c.Driver;
                if (d == null || !d.Exists() || d.IsDead || d.PedType != PedType.Cop || d.IsInCombat) continue;
                patrols.Add(c);
            }
        }

        private static bool Sees(Ped cop, Vehicle v) { return Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, cop, v, 17); }

        // ------------------------------------------------------------------ speeding in front of a patrol
        private void Speeding(Vehicle v, int now)
        {
            if (!onRoad || patrols.Count == 0) return;
            float trueMph = v.Speed * Rules.MphPerMs;
            if ((int)trueMph - limit < 10) return;
            foreach (Vehicle c in patrols)
            {
                Vector3 rel = v.Position - c.Position, f = c.ForwardVector;
                bool radar = Rules.InRadarBeam(rel.X, rel.Y, f.X, f.Y, 150f, 12f);
                bool eyes = Rules.InView(rel.X, rel.Y, f.X, f.Y, 90f, 70f);
                if (!radar && !eyes) continue;
                if (!Sees(c.Driver, v)) continue;
                int mph = radar ? Rules.RadarMph(trueMph, rng.NextDouble()) : Rules.PacedMph(trueMph);
                if (!Rules.Provable(Offense.Speeding, mph - limit, radar)) continue;
                Witnessed(c, Offense.Speeding, mph, now, radar ? "radar" : "by sight");
                return;
            }
        }

        private void Witnessed(Vehicle patrol, Offense o, int mph, int now, string how)
        {
            int last;
            if (patrolDecided.TryGetValue(patrol.Handle, out last) && now - last < 20000) return;
            if (patrolDecided.Count > 50) patrolDecided.Clear();
            patrolDecided[patrol.Handle] = now;
            if (!stopsOn || stop != null || now - lastStopEnd < cooldownMin * 60000f) return;
            double p = Rules.StopChance(o, mph, limit, strictness);
            bool go = rng.NextDouble() < p;
            Log("WITNESS " + o + " " + how + " mph=" + mph + " limit=" + limit + " road=" + road + " p=" + p.ToString("0.00", Inv) + (go ? " -> STOP" : " -> let go"));
            if (go) StartStop(patrol, o, mph, now);
        }

        // Every officer or camera that saw an offense at a given place.
        private void Report(Offense o, Vector3 at, Vehicle v, int now)
        {
            Log("OFFENSE " + o + " " + StreetPair() + " zone=" + zone);
            foreach (Vehicle c in patrols)
            {
                if (!Alive(c)) continue;
                Vector3 rel = v.Position - c.Position, f = c.ForwardVector;
                if (!Rules.InView(rel.X, rel.Y, f.X, f.Y, 90f, 100f) || !Sees(c.Driver, v)) continue;
                Witnessed(c, o, Rules.Mph(v.Speed), now, "by sight");
                if (stop != null) return;   // the officer handles it: no camera notice on top
                break;
            }
            if (o == Offense.RedLight) RedCameraCheck(at, v, now);
        }

        // ------------------------------------------------------------------ red lights
        // GTA's lights cannot be read directly; NPC drivers can: a car waiting at a light in your direction means red.
        private sealed class RedWatch
        {
            public readonly List<Vehicle> Queue = new List<Vehicle>();
            public Vector3 Front, Dir;
            public float HeadingIn, SpeedAtLine;
            public int ArmedAt, CrossedAt;
            public bool SameLane, FullStop, Crossed, QueueAtCross;
        }

        private RedWatch red;

        private static float Along(Vector3 d, Vector3 dir) { return d.X * dir.X + d.Y * dir.Y; }
        private static float Side(Vector3 d, Vector3 dir) { return Math.Abs(d.X * dir.Y - d.Y * dir.X); }

        // An NPC car waiting at a light, ahead of or beside the player, going the same way.
        private static bool QueueCar(Vehicle n, Vehicle v, Vector3 p, Vector3 dir, out float along, out float lateral)
        {
            along = 0f; lateral = 0f;
            if (n == null || !n.Exists() || n.Handle == v.Handle || !n.IsStoppedAtTrafficLights) return false;
            Vector3 rel = n.Position - p;
            if (Math.Abs(rel.Z) > 4f) return false;
            along = Along(rel, dir);
            lateral = Side(rel, dir);
            if (along < -6f || along > 45f || lateral > 7f) return false;
            return Math.Abs(Rules.Wrap180(n.Heading - v.Heading)) <= 30f;
        }

        private static bool AnyStopped(List<Vehicle> q)
        {
            foreach (Vehicle n in q) if (n != null && n.Exists() && n.IsStoppedAtTrafficLights) return true;
            return false;
        }

        private void RedLights(Vehicle v, int now)
        {
            Vector3 p = v.Position;
            float kmh = v.Speed * 3.6f;
            if (red == null)
            {
                if (now < redQuiet) return;
                Vector3 dir = v.ForwardVector; dir.Z = 0f; dir.Normalize();
                float along, lateral, head = float.MinValue;
                foreach (Vehicle n in around)
                    if (QueueCar(n, v, p, dir, out along, out lateral) && along > head) head = along;
                if (head == float.MinValue) return;
                // Only the cars at the head of the queue prove the colour: the ones further back
                // stay put for several seconds after the light turns green.
                RedWatch w = new RedWatch { Dir = dir, HeadingIn = v.Heading, ArmedAt = now };
                foreach (Vehicle n in around)
                {
                    if (!QueueCar(n, v, p, dir, out along, out lateral) || along < head - 8f) continue;
                    w.Queue.Add(n);
                    if (lateral < 2.5f) w.SameLane = true;
                    if (along >= head) w.Front = n.Position;
                }
                red = w;
                return;
            }
            RedWatch r = red;
            if (now - r.ArmedAt > 90000) { red = null; return; }
            if (!r.Crossed)
            {
                if (kmh < 2f) r.FullStop = true;
                Vector3 d = p - r.Front;
                float past = Along(d, r.Dir);
                if (past < -80f || Side(d, r.Dir) > 40f) { red = null; return; }   // turned away, reversed, parked
                if (past > 4f)
                {
                    r.Crossed = true;
                    r.CrossedAt = now;
                    r.SpeedAtLine = kmh;
                    r.QueueAtCross = AnyStopped(r.Queue);
                }
                return;
            }
            if (now - r.CrossedAt < 2000) return;
            red = null;
            redQuiet = now + 6000;
            Turn t = Rules.TurnOf(r.HeadingIn, v.Heading);
            // Separate turn arrows: cars in the next lane only prove a red for going straight.
            bool evidence = r.QueueAtCross && (r.SameLane || t == Turn.Straight);
            Offense o = Rules.RedLightVerdict(evidence, AnyStopped(r.Queue), t, r.FullStop, r.SpeedAtLine);
            if (o != Offense.None && !DeadSignalNear(r.Front)) Report(o, r.Front, v, now);
        }

        // City Works LS publishes the signals knocked out by a storm (x/y pairs): a dead signal is an all-way stop.
        private static bool DeadSignalNear(Vector3 p)
        {
            float[] xy = AppDomain.CurrentDomain.GetData("CityWorks.DeadSignals") as float[];
            if (xy == null) return false;
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                float dx = p.X - xy[i], dy = p.Y - xy[i + 1];
                if (dx * dx + dy * dy < 45f * 45f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ wrong way
        private int wrongSince, wrongLastSeen, laneAgree, laneDisagree, twoWayOk, twoWayWrong;
        private float wrongMeters;
        private bool wrongOneWay, wrongReported, lanesFlipped, twoWayOff;

        // Edge of the road graph under a point, with its lane counts (raw = as the game returns them).
        private bool RoadEdge(Vector3 pos, bool raw, out Vector3 a, out Vector3 b, out int ab, out int ba)
        {
            bool ok = Function.Call<bool>(Hash.GET_CLOSEST_ROAD, pos.X, pos.Y, pos.Z, 1f, 1, outA, outB, outLf, outLb, outW, false);
            if (!ok) { a = b = Vector3.Zero; ab = ba = 0; return false; }
            a = outA.GetResult<Vector3>(); b = outB.GetResult<Vector3>();
            ab = outLf.GetResult<int>(); ba = outLb.GetResult<int>();
            if (lanesFlipped && !raw) { int t = ab; ab = ba; ba = t; }
            return SegmentDistance(pos, a, b) < 14f;
        }

        private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            float ex = b.X - a.X, ey = b.Y - a.Y, l2 = ex * ex + ey * ey;
            float t = l2 < 1e-3f ? 0f : Rules.Clamp(((p.X - a.X) * ex + (p.Y - a.Y) * ey) / l2, 0f, 1f);
            float dx = a.X + ex * t - p.X, dy = a.Y + ey * t - p.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private bool Junction(Vector3 p)
        {
            if (!Function.Call<bool>(Hash.GET_VEHICLE_NODE_PROPERTIES, p.X, p.Y, p.Z, outDensity, outFlags)) return false;
            return (outFlags.GetResult<int>() & 128) != 0;   // VNP_JUNCTION
        }

        private void WrongWay(Vehicle v, int now)
        {
            Vector3 a, b, p = v.Position, vel = v.Velocity;
            int ab, ba;
            // Moving forward only: reversing out of a spot is not driving the wrong way.
            bool forward = vel.X * v.ForwardVector.X + vel.Y * v.ForwardVector.Y > 0f;
            if (!onRoad || v.Speed < 4f || !forward || !RoadEdge(p, false, out a, out b, out ab, out ba))
            {
                if (now - wrongLastSeen > 2000) { wrongSince = 0; wrongReported = false; }
                return;
            }
            if (laneAgree + laneDisagree < 60 || twoWayOk + twoWayWrong < 60) Calibrate(v);
            if (Junction(p)) return;   // lanes mean nothing in the middle of a junction: keep the current state
            bool twoWay = ab > 0 && ba > 0;
            if (twoWay && twoWayOff) return;
            if (Rules.WrongWay(vel.X, vel.Y, a.X, a.Y, b.X, b.Y, ab, ba, p.X, p.Y, 2.5f))
            {
                if (wrongSince == 0) { wrongSince = now; wrongMeters = 0f; wrongOneWay = ab <= 0 || ba <= 0; }
                wrongMeters += v.Speed * .5f;
                wrongLastSeen = now;
                if (!wrongReported && Rules.WrongWayConfirmed(wrongOneWay, (now - wrongSince) / 1000f, wrongMeters))
                {
                    wrongReported = true;
                    Report(Offense.WrongWay, p, v, now);
                }
            }
            else if (now - wrongLastSeen > 2000) { wrongSince = 0; wrongReported = false; }
        }

        // NPC traffic tells which way one-way edges really run (guards against swapped lane counts).
        private void Calibrate(Vehicle mine)
        {
            int done = 0;
            foreach (Vehicle n in around)
            {
                if (done >= 3) break;
                if (n == null || !n.Exists() || n.Handle == mine.Handle || n.Speed < 6f || n.ClassType == VehicleClass.Emergency) continue;
                Ped d = n.Driver;
                if (d == null || !d.Exists() || d.IsPlayer || Flat(n.Position, mine.Position) > 60f) continue;
                Vector3 a, b, q = n.Position, vel = n.Velocity;
                int ab, ba;
                if (!RoadEdge(q, true, out a, out b, out ab, out ba) || Junction(q)) continue;
                done++;
                bool wrong = Rules.WrongWay(vel.X, vel.Y, a.X, a.Y, b.X, b.Y, ab, ba, q.X, q.Y, 2.5f);
                if (ab > 0 && ba > 0) { if (wrong) twoWayWrong++; else twoWayOk++; }
                else if (wrong) laneDisagree++; else laneAgree++;
            }
            bool flip = Rules.FlipLanes(laneAgree, laneDisagree);
            if (flip != lanesFlipped) { lanesFlipped = flip; Log("LANES flipped=" + flip + " agree=" + laneAgree + " disagree=" + laneDisagree); }
            bool off = Rules.TwoWayUnreliable(twoWayOk, twoWayWrong);
            if (off != twoWayOff) { twoWayOff = off; Log("TWO_WAY detection off=" + off + " ok=" + twoWayOk + " wrong=" + twoWayWrong); }
        }
    }
}
