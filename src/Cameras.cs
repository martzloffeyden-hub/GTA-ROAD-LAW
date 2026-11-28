using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace CodeRoute
{
    // Automated enforcement:
    //  - red-light cameras on real traffic-light poles, in the cities that still use them (Rockford Hills, West Vinewood...);
    //  - AB 645 speed cameras on Los Angeles city streets (fixed spots from the road graph, always the same);
    //  - the 9 highway cameras of "Speed Camera Highway" (its own limits are set to 500 = off): enforced here, real limits.
    // Owner liability: a flashed stolen car sends the notice to its owner, unless the red-light photo shows your face.
    public sealed partial class LawScript
    {
        private sealed class Cam
        {
            public Vector3 Pos;
            public bool Red, Fixed, Failed;
            public Prop Prop;
            public int LastShot = -600000;
        }

        private sealed class Flash
        {
            public Vector3 Pos;
            public int Start, End;
            public bool White;
        }

        // Speed Camera Highway points (X, Y), read from its DLL. Z is found on the ground at runtime.
        private static readonly float[] HighwayCams =
        {
            1465.37f, 779.07f, 1618.69f, -957.07f, 2536.28f, 467.63f, 2633.24f, 429.62f, 2115.15f, 2671.62f,
            2672.80f, 4915.60f, 1584.56f, 6410.63f, -785.07f, 5483.90f, -2470.34f, -217.65f
        };

        private static readonly string[] TrafficLightModels =
        {
            "prop_traffic_01a", "prop_traffic_01b", "prop_traffic_01d", "prop_traffic_02a", "prop_traffic_02b", "prop_traffic_03a", "prop_traffic_03b"
        };

        private const int MaxProps = 6;
        private Model[] lightModels;
        private readonly List<Cam> fixedCams = new List<Cam>();
        private readonly Dictionary<long, Cam> cams = new Dictionary<long, Cam>();
        private readonly HashSet<long> noCam = new HashSet<long>();
        private readonly List<Flash> flashes = new List<Flash>();
        private readonly OutputArgument outNode = new OutputArgument(), outSide = new OutputArgument();
        private int nextCamScan, propCount;

        private static long Key(Vector3 p, int kind)
        {
            return ((long)Math.Floor(p.X / 2f) << 33) ^ ((long)Math.Floor(p.Y / 2f) << 2) ^ kind;
        }

        // ------------------------------------------------------------------ discovery, props
        private void CamerasTick(Ped me, bool driving, int now)
        {
            Vector3 p = me.Position;
            if (driving)
            {
                if (speedCamsOn && camDensity > 0f) ScanNodes(p);
                if (redCamsOn) ScanPoles(p);
            }
            List<long> gone = null;
            foreach (KeyValuePair<long, Cam> kv in cams)
            {
                Cam c = kv.Value;
                float d = Flat(c.Pos, p);
                if (d > 320f) { if (gone == null) gone = new List<long>(); gone.Add(kv.Key); continue; }
                if (c.Prop != null && !c.Prop.Exists()) { c.Prop = null; propCount = Math.Max(0, propCount - 1); }   // removed by the engine
                if (camProps && driving && c.Prop == null && !c.Failed && d < 170f && propCount < MaxProps) Build(c);
            }
            if (gone != null) foreach (long k in gone) { Unbuild(cams[k]); cams.Remove(k); }
            if (noCam.Count > 4000) noCam.Clear();
        }

        // AB 645 cameras sit on fixed road-graph nodes: the same streets are watched every session.
        private void ScanNodes(Vector3 p)
        {
            for (int n = 1; n <= 40; n++)
            {
                int id = Function.Call<int>(Hash.GET_NTH_CLOSEST_VEHICLE_NODE_ID, p.X, p.Y, p.Z, n, 0, 3f, 0f);
                if (!Function.Call<bool>(Hash.IS_VEHICLE_NODE_ID_VALID, id)) continue;
                Function.Call(Hash.GET_VEHICLE_NODE_POSITION, id, outNode);
                Vector3 q = outNode.GetResult<Vector3>();
                if (Rules.Unit(q.X, q.Y, 2f, 0x5EED5u) >= camDensity) continue;   // cheap filter, same hash as Rules.SpeedCamera
                long key = Key(q, 1);
                if (cams.ContainsKey(key) || noCam.Contains(key)) continue;
                if (Rules.SpeedCamera(Zone(q), Rules.Classify(World.GetStreetName(q)), q.X, q.Y, camDensity))
                {
                    cams[key] = new Cam { Pos = q };
                    Log("SPEEDCAM at " + World.GetStreetName(q) + " " + q.X.ToString("0", Inv) + "," + q.Y.ToString("0", Inv));
                }
                else noCam.Add(key);
            }
        }

        // Red-light cameras: on the real traffic-light poles of the map.
        private void ScanPoles(Vector3 p)
        {
            foreach (Prop pole in World.GetNearbyProps(p, 130f, lightModels))
            {
                if (pole == null || !pole.Exists()) continue;
                Vector3 q = pole.Position;
                long key = Key(q, 2);
                if (cams.ContainsKey(key) || noCam.Contains(key)) continue;
                if (Rules.RedLightCamera(Zone(q), q.X, q.Y)) cams[key] = new Cam { Pos = q, Red = true };
                else noCam.Add(key);
            }
        }

        private void Build(Cam c)
        {
            Vector3 pos;
            string model;
            if (c.Red)
            {
                pos = c.Pos + new Vector3(0f, 0f, 5.6f);   // camera box high on the signal pole
                model = "prop_cctv_cam_05a";
            }
            else
            {
                pos = Function.Call<bool>(Hash.GET_POSITION_BY_SIDE_OF_ROAD, c.Pos.X, c.Pos.Y, c.Pos.Z, 1, outSide) ? outSide.GetResult<Vector3>() : c.Pos + new Vector3(7f, 0f, 0f);
                float gz;
                if (World.GetGroundHeight(pos + new Vector3(0f, 0f, 3f), out gz, GetGroundHeightMode.Normal)) pos.Z = gz;
                model = "prop_cctv_pole_01a";
            }
            Model m = new Model(model);
            if (!m.IsInCdImage || !m.Request(500)) { m.MarkAsNoLongerNeeded(); c.Failed = true; return; }
            Prop pr = Prop.Create(m, pos, false, false);
            m.MarkAsNoLongerNeeded();
            if (pr == null || !pr.Exists()) { c.Failed = true; return; }
            pr.IsPersistent = true;
            pr.IsPositionFrozen = true;
            Vector3 to = c.Pos - pos;
            pr.Heading = (float)(Math.Atan2(-to.X, to.Y) * 180.0 / Math.PI);   // face the road
            c.Prop = pr;
            propCount++;
        }

        private void Unbuild(Cam c)
        {
            if (c.Prop == null) return;
            if (c.Prop.Exists()) c.Prop.Delete();
            c.Prop = null;
            propCount = Math.Max(0, propCount - 1);
        }

        private void ClearCams()
        {
            foreach (Cam c in cams.Values) Unbuild(c);
            cams.Clear();
            propCount = 0;
        }

        // ------------------------------------------------------------------ enforcement
        private void CameraCheck(Ped me, Vehicle v, int now)
        {
            if (!onRoad) return;
            int mph = Rules.Mph(v.Speed);
            int fine = Rules.SpeedCameraFine(mph, limit);
            if (fine <= 0) return;
            Vector3 p = v.Position;
            if (speedCamsOn)
                foreach (Cam c in cams.Values)
                    if (!c.Red && now - c.LastShot > 60000 && Flat(c.Pos, p) < 25f && Math.Abs(c.Pos.Z - p.Z) < 6f) { Shoot(me, c, v, false, mph, fine, now); return; }
            if (hwyCamsOn)
                foreach (Cam c in fixedCams)
                    if (now - c.LastShot > 60000 && Flat(c.Pos, p) < 45f) { Shoot(me, c, v, false, mph, fine, now); return; }
        }

        private void RedCameraCheck(Vector3 stopLine, Vehicle v, int now)
        {
            if (!redCamsOn) return;
            foreach (Cam c in cams.Values)
                if (c.Red && now - c.LastShot > 60000 && Flat(c.Pos, stopLine) < 45f)
                {
                    Shoot(Game.Player.Character, c, v, true, Rules.Mph(v.Speed), Rules.RedLightCameraFine, now);
                    return;
                }
        }

        private void Shoot(Ped me, Cam c, Vehicle v, bool redLight, int mph, int fine, int now)
        {
            c.LastShot = now;
            Vector3 at = c.Prop != null && c.Prop.Exists() ? c.Prop.Position + new Vector3(0f, 0f, c.Red ? .2f : 4.5f) : c.Pos + new Vector3(0f, 0f, 5f);
            if (redLight)
            {
                // Two photos: car behind the line, then car in the intersection.
                flashes.Add(new Flash { Pos = at, Start = now, End = now + 90, White = true });
                flashes.Add(new Flash { Pos = at, Start = now + 450, End = now + 540, White = true });
            }
            else flashes.Add(new Flash { Pos = at, Start = now, End = now + 120, White = false });   // infrared: a faint red glow only

            bool identified = false;
            if (v.IsStolen)
            {
                // The notice goes to the registered owner. A red-light photo shows the driver's face.
                identified = redLight && rng.NextDouble() < .35;
                if (!identified) { Log((redLight ? "REDCAM" : "SPEEDCAM") + " stolen car flashed: notice to the owner"); return; }
            }
            Record r = Rec(me);
            r.Tickets++;
            long u = UtcNow, deliver = u + (long)(mailMin * (1.0 + rng.NextDouble() * .5) * TimeSpan.TicksPerMinute);
            r.Notices.Add(new Notice
            {
                Id = (redLight ? "R" : "S") + r.Tickets.ToString("00000", Inv),
                Amount = fine,
                DeliverAt = deliver,
                DueAt = deliver + (long)(dueMin * TimeSpan.TicksPerMinute),
                Text = Rules.CameraText(redLight, mph, limit, fine, StreetPair(), Plate(v), Clock(), r.Tickets, identified)
            });
            dirty = true;
            Log((redLight ? "REDCAM" : "SPEEDCAM") + " flash " + mph + "/" + limit + " mph $" + fine + " " + StreetPair());
        }

        private void DrawFlashes(int now)
        {
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                Flash f = flashes[i];
                if (now > f.End) { flashes.RemoveAt(i); continue; }
                if (now < f.Start) continue;
                if (f.White) Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, f.Pos.X, f.Pos.Y, f.Pos.Z, 255, 255, 255, 35f, 30f);
                else Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, f.Pos.X, f.Pos.Y, f.Pos.Z, 255, 30, 30, 4f, 2f);
            }
        }
    }
}
