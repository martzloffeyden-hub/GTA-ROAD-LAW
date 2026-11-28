// ROAD LAW LS - pure rules (no GTA reference, unit tested by tests\CodeRouteTests.cs).
// California law as Los Santos' model: Vehicle Code sections, 2024 bail schedule totals,
// AB 645 automated speed cameras (civil), red-light cameras (CVC 21455.5), DMV negligent-operator points.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CodeRoute
{
    public enum RoadKind { Street, Avenue, Rural, Highway, Freeway }
    public enum Offense { None, Speeding, RedLight, RightOnRed, WrongWay }
    public enum Agency { LSPD, Sheriff, SAHP }
    public enum Turn { Straight, Left, Right, UTurn }
    public enum Conduct { Calm, Warned, Gunpoint, Arrest, Fled, Assault }
    public enum PlateResult { Clear, Stolen, Suspended }

    // What the officer can see of the driver during a stop.
    public struct Obs
    {
        public bool OrderGiven, EngineOn, OutOfCar, WeaponOut, AimingAtCop, Shooting, Phone;
        public float MovedM, SpeedKmh;
    }

    // A fine on its way (mail) or waiting for the bank debit. Times are real UTC ticks:
    // mail and debits keep going between game sessions, like real life.
    public sealed class Notice
    {
        public string Id = "";
        public int Amount;
        public long DeliverAt, DueAt;
        public bool Delivered;
        public string Text = "";
    }

    // One driving record per character (Michael, Franklin, Trevor each have their own licence and bank account).
    public sealed class Record
    {
        public string Who = "";
        public readonly List<long> Points = new List<long>();   // one entry per point, UTC ticks
        public long SuspendedUntil;
        public int Tickets;
        public readonly List<Notice> Notices = new List<Notice>();
    }

    public static class Rules
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ roads and limits
        // Same classification and numbers as HumanTrafficAI V5 (it draws the speed LIMIT sign the player sees).
        public static RoadKind Classify(string street)
        {
            if (string.IsNullOrEmpty(street)) return RoadKind.Street;
            string s = " " + street.ToLowerInvariant() + " ";
            if (s.Contains(" fwy ") || s.Contains("freeway")) return RoadKind.Freeway;
            if (s.Contains(" hwy ") || s.Contains("highway") || s.Contains(" route ") || s.Contains("interstate")) return RoadKind.Highway;
            if (s.Contains(" blvd ") || s.Contains("boulevard") || s.Contains(" ave ") || s.Contains("avenue") || s.Contains(" pkwy ") || s.Contains("parkway")) return RoadKind.Avenue;
            if (s.Contains(" rd ") || s.Contains(" road ") || s.Contains(" trail ")) return RoadKind.Rural;
            return RoadKind.Street;
        }

        public static int LimitMph(RoadKind k)
        {
            switch (k)
            {
                case RoadKind.Freeway: return 65;
                case RoadKind.Highway: return 55;
                case RoadKind.Rural: return 45;
                case RoadKind.Avenue: return 40;
                default: return 30;
            }
        }

        // The km/h numbers printed on the HumanTrafficAI sign.
        public static int LimitKmh(RoadKind k)
        {
            switch (k)
            {
                case RoadKind.Freeway: return 105;
                case RoadKind.Highway: return 89;
                case RoadKind.Rural: return 72;
                case RoadKind.Avenue: return 64;
                default: return 48;
            }
        }

        public static bool Divided(RoadKind r) { return r == RoadKind.Freeway || r == RoadKind.Highway; }

        public const float MphPerMs = 2.236936f;
        public static int Mph(float metersPerSecond) { return (int)Math.Floor(metersPerSecond * MphPerMs + .0001f); }
        public static int KmhOfMph(int mph) { return (int)Math.Round(mph * 1.609344); }
        public static string Speed(int mph) { return mph + " mph (" + KmhOfMph(mph) + " km/h)"; }

        // ------------------------------------------------------------------ fines, points, legal codes
        // Totals with California penalty assessments (2024 Uniform Bail Schedule, rounded like the courts print them).
        public static int CitationFine(Offense o, int mph, int limit, RoadKind road)
        {
            switch (o)
            {
                case Offense.Speeding:
                    if (mph >= 100) return 900;
                    int over = mph - limit;
                    if (over <= 0) return 0;
                    return over <= 15 ? 238 : over <= 25 ? 367 : 490;
                case Offense.RedLight: return 490;
                case Offense.RightOnRed: return 238;
                case Offense.WrongWay: return Divided(road) ? 490 : 238;
                default: return 0;
            }
        }

        // AB 645 (2023): civil penalty to the registered owner, from 11 mph over, no licence points.
        public static int SpeedCameraFine(int mph, int limit)
        {
            if (mph >= 100) return 500;
            int over = mph - limit;
            if (over < 11) return 0;
            return over <= 15 ? 50 : over <= 25 ? 100 : 200;
        }

        public const int RedLightCameraFine = 490;

        // DMV points: 1 per moving violation, 2 for 100 mph and over, none for an AB 645 camera.
        public static int Points(Offense o, int mph, bool speedCamera)
        {
            if (o == Offense.None || speedCamera) return 0;
            return o == Offense.Speeding && mph >= 100 ? 2 : 1;
        }

        public static string Code(Offense o, int mph, RoadKind road)
        {
            switch (o)
            {
                case Offense.Speeding: return mph >= 100 ? "CVC 22348(b)" : (Divided(road) && mph > 65 ? "CVC 22349(a)" : "CVC 22350");
                case Offense.RedLight: return "CVC 21453(a)";
                case Offense.RightOnRed: return "CVC 21453(b)";
                case Offense.WrongWay: return Divided(road) ? "CVC 21651(b)" : "CVC 21657";
                default: return "";
            }
        }

        public static string Label(Offense o)
        {
            switch (o)
            {
                case Offense.Speeding: return "Speeding";
                case Offense.RedLight: return "Red light violation";
                case Offense.RightOnRed: return "Right on red without a full stop";
                case Offense.WrongWay: return "Wrong-way driving";
                default: return "";
            }
        }

        // ------------------------------------------------------------------ what a patrol can prove and does
        // Radar: cited from 10 mph over. Without radar the officer paces/estimates, so only from 20 over.
        public static bool Provable(Offense o, int over, bool radar)
        {
            if (o != Offense.Speeding) return o != Offense.None;
            return over >= (radar ? 10 : 20);
        }

        // Officers do not stop every speeder: they pick the clear-cut and the dangerous.
        public static double StopChance(Offense o, int mph, int limit, double strictness)
        {
            double p;
            switch (o)
            {
                case Offense.Speeding:
                    int over = mph - limit;
                    p = mph >= 100 ? .97 : over >= 26 ? .85 : over >= 16 ? .55 : over >= 10 ? .25 : 0;
                    break;
                case Offense.RedLight: p = .80; break;
                case Offense.RightOnRed: p = .35; break;
                case Offense.WrongWay: p = .92; break;
                default: p = 0; break;
            }
            return Clamp01(p * strictness);
        }

        // A verbal warning instead of a citation: small excess, calm driver, clean record.
        public static double WarningChance(Offense o, int mph, int limit, bool compliant, int activePoints)
        {
            if (!compliant) return 0;
            double p;
            int over = mph - limit;
            switch (o)
            {
                case Offense.Speeding: p = mph >= 100 ? 0 : over <= 15 ? .35 : over <= 25 ? .15 : .04; break;
                case Offense.RedLight: p = .10; break;
                case Offense.RightOnRed: p = .40; break;
                case Offense.WrongWay: p = .05; break;
                default: p = 0; break;
            }
            if (p > 0) p += .10;
            if (activePoints >= 2) p *= .5;
            return Clamp01(p);
        }

        // Doppler radar, front and rear antennas: ~12 degree beam, usable to ~150 m in town.
        public static bool InRadarBeam(float dx, float dy, float fx, float fy, float range, float halfDeg)
        {
            float d = (float)Math.Sqrt(dx * dx + dy * dy), fl = (float)Math.Sqrt(fx * fx + fy * fy);
            if (d < 1f || d > range || fl < 1e-3f) return false;
            return Math.Abs(dx * fx + dy * fy) / (d * fl) >= (float)Math.Cos(halfDeg * Math.PI / 180.0);
        }

        // Officer's eyes: within range and inside his field of view (forward only).
        public static bool InView(float dx, float dy, float fx, float fy, float range, float halfFovDeg)
        {
            float d = (float)Math.Sqrt(dx * dx + dy * dy), fl = (float)Math.Sqrt(fx * fx + fy * fy);
            if (d > range || fl < 1e-3f) return false;
            if (d < 1f) return true;
            return (dx * fx + dy * fy) / (d * fl) >= (float)Math.Cos(halfFovDeg * Math.PI / 180.0);
        }

        // Radar display: +/- 1 mph.
        public static int RadarMph(float trueMph, double u) { return (int)Math.Round(trueMph + (u - .5) * 2.0); }

        // Pacing with the patrol's calibrated speedometer: the officer keeps a 2 mph margin.
        public static int PacedMph(float trueMph) { return (int)Math.Floor(trueMph) - 2; }

        // ------------------------------------------------------------------ red lights
        public static float Wrap180(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a <= -180f) a += 360f;
            return a;
        }

        // GTA headings grow counter-clockwise, so a left turn is a positive change.
        public static Turn TurnOf(float headingIn, float headingOut)
        {
            float d = Wrap180(headingOut - headingIn), a = Math.Abs(d);
            if (a < 35f) return Turn.Straight;
            if (a > 145f) return Turn.UTurn;
            return d > 0f ? Turn.Left : Turn.Right;
        }

        // The light was red for you if the cars queued in your direction were still waiting after you went through.
        public static Offense RedLightVerdict(bool queueStopped, bool stillStoppedAfter, Turn turn, bool fullStopBeforeLine, float speedAtLineKmh)
        {
            if (!queueStopped || !stillStoppedAfter) return Offense.None;
            if (turn == Turn.Right)
            {
                if (fullStopBeforeLine) return Offense.None;   // CVC 21453(b): right on red is legal after a full stop
                return speedAtLineKmh > 15f ? Offense.RightOnRed : Offense.None;
            }
            return Offense.RedLight;
        }

        // ------------------------------------------------------------------ wrong way
        // Road edge a->b with its lane counts. One-way: heading against the lanes. Two-way: on the left of the centre line.
        public static bool WrongWay(float hx, float hy, float ax, float ay, float bx, float by, int lanesAB, int lanesBA, float px, float py, float margin)
        {
            float ex = bx - ax, ey = by - ay, len = (float)Math.Sqrt(ex * ex + ey * ey), hl = (float)Math.Sqrt(hx * hx + hy * hy);
            if (len < 1f || hl < 1e-3f || (lanesAB <= 0 && lanesBA <= 0)) return false;
            ex /= len; ey /= len; hx /= hl; hy /= hl;
            float along = hx * ex + hy * ey;
            if (lanesBA <= 0) return along < -.5f;
            if (lanesAB <= 0) return along > .5f;
            if (Math.Abs(along) < .5f) return false;          // crossing or turning
            float dx = along > 0f ? ex : -ex, dy = along > 0f ? ey : -ey;
            float rx = dy, ry = -dx;                           // right of travel (X east, Y north)
            return (px - ax) * rx + (py - ay) * ry < -margin;
        }

        // Overtaking is legal on a broken line; a sustained run on the wrong side is not.
        public static bool WrongWayConfirmed(bool oneWay, float seconds, float meters)
        {
            return oneWay ? seconds >= 3f && meters >= 40f : seconds >= 8f && meters >= 120f;
        }

        // Self-check of the lane direction read from the road graph: if NPC traffic keeps "driving the wrong way"
        // on one-way edges, the forward/backward lane counts are swapped in this game build.
        public static bool FlipLanes(int agree, int disagree) { return disagree >= 6 && disagree > agree * 2; }

        // Two-way roads: NPCs keep right. If more than 1 in 10 of them looks "on the wrong side", the centre line
        // read from the road graph is off on this map area: two-way wrong-side detection is switched off.
        public static bool TwoWayUnreliable(int ok, int wrong) { return wrong >= 4 && wrong * 10 > ok + wrong; }

        // ------------------------------------------------------------------ cameras
        public static uint Hash(int a, int b, uint salt)
        {
            uint h = 2166136261u ^ salt;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return h;
        }

        public static double Unit(float x, float y, float grid, uint salt)
        {
            return Hash((int)Math.Floor(x / grid), (int)Math.Floor(y / grid), salt) / 4294967296.0;
        }

        // Cities that still run red-light cameras (Beverly Hills, West Hollywood, Culver City...).
        // The city of Los Angeles ended its program in 2011.
        public static double RedLightCameraRate(string zone)
        {
            switch (zone)
            {
                case "ROCKF": return .35;   // Rockford Hills = Beverly Hills
                case "WVINE": return .30;   // West Vinewood = West Hollywood
                case "BURTON": return .15;
                case "MORN": return .12;
                case "RICHM": return .10;
                default: return 0;
            }
        }

        public static bool RedLightCamera(string zone, float poleX, float poleY)
        {
            return Unit(poleX, poleY, 4f, 0xC0FFEEu) < RedLightCameraRate(zone);
        }

        private static readonly HashSet<string> LaCityZones = new HashSet<string>
        {
            "DOWNT", "DTVINE", "PBOX", "SKID", "TEXTI", "LMESA", "STRAW", "DAVIS", "RANCHO", "CHAMH", "KOREAT",
            "VESP", "VCANA", "BEACH", "HAWICK", "ALTA", "VINE", "EAST_V", "MIRR", "LEGSQU", "CYPRE", "ELYSIAN", "MURRI"
        };

        public static bool LaCity(string zone) { return zone != null && LaCityZones.Contains(zone); }

        // AB 645 pilot: city of Los Angeles streets only (high-injury corridors), never freeways.
        public static bool SpeedCamera(string zone, RoadKind road, float nodeX, float nodeY, double perNode)
        {
            if (!LaCity(zone) || (road != RoadKind.Street && road != RoadKind.Avenue)) return false;
            double rate = road == RoadKind.Avenue ? perNode : perNode * .4;
            return Unit(nodeX, nodeY, 2f, 0x5EED5u) < rate;
        }

        // ------------------------------------------------------------------ agencies
        private static readonly HashSet<string> CountyZones = new HashSet<string>
        {
            "SANDY", "GRAPES", "PALETO", "PALFOR", "PALCOV", "PROCOB", "HARMO", "DESRT", "ZANCUDO", "LAGO", "CHU", "NCHU",
            "MTCHIL", "MTGORDO", "MTJOSE", "BRADP", "BRADT", "ALAMO", "CALAFB", "GALFISH", "SLAB", "ZQ_UAR", "JAIL", "RTRAK",
            "HUMLAB", "WINDF", "ELGORL", "SANCHIA", "CMSW", "CCREAK", "CANNY", "GREATC", "TONGVAH", "TONGVAV", "BHAMCA",
            "PALMPOW", "SANAND", "ARMYB", "NOOSE", "LACT", "LDAM", "TATAMO"
        };

        public static bool County(string zone) { return zone != null && CountyZones.Contains(zone); }

        public static Agency AgencyOf(string copCarModel, RoadKind road)
        {
            string m = copCarModel == null ? "" : copCarModel.ToLowerInvariant();
            if (m.StartsWith("sheriff") || m == "pranger") return Agency.Sheriff;
            if (m == "policeb" && Divided(road)) return Agency.SAHP;
            return Agency.LSPD;
        }

        public static string AgencyName(Agency a)
        {
            switch (a)
            {
                case Agency.Sheriff: return "LS County Sheriff";
                case Agency.SAHP: return "San Andreas Highway Patrol";
                default: return "LSPD";
            }
        }

        // Radar trap crew: SAHP on freeways and highways, the sheriff in the county, LSPD in town.
        public static Agency TrapAgency(string zone, RoadKind road)
        {
            if (Divided(road)) return Agency.SAHP;
            return County(zone) ? Agency.Sheriff : Agency.LSPD;
        }

        public static string TrapCar(Agency a) { return a == Agency.SAHP ? "policeb" : a == Agency.Sheriff ? "sheriff" : "police"; }
        public static string TrapOfficer(Agency a) { return a == Agency.SAHP ? "s_m_y_hwaycop_01" : a == Agency.Sheriff ? "s_m_y_sheriff_01" : "s_m_y_cop_01"; }

        // CHP practice: passenger-side approach on freeways and highways (traffic side is deadly).
        public static bool PassengerSideApproach(RoadKind r) { return Divided(r); }

        // ------------------------------------------------------------------ the stop
        // The owner usually notices and reports within the hour: ~33 % after 10 min, ~70 % after 30.
        public static bool ReportedStolen(double minutes, double u) { return u < 1.0 - Math.Exp(-Math.Max(0, minutes) / 25.0); }

        public static PlateResult PlateCheck(bool stolen, double minutesInCar, bool suspended, double u)
        {
            if (stolen && ReportedStolen(minutesInCar, u)) return PlateResult.Stolen;
            return suspended ? PlateResult.Suspended : PlateResult.Clear;
        }

        public static int PlateCheckMs(double u) { return 8000 + (int)(Clamp01(u) * 12000); }
        public static int WriteMs(double u) { return 20000 + (int)(Clamp01(u) * 20000); }
        public static bool Night(int hour) { return hour >= 20 || hour < 6; }

        // "Hands on the wheel": no weapon, no phone, inside, engine off once ordered, car not moving.
        public static bool Bad(Obs o) { return o.WeaponOut || o.OutOfCar || (o.OrderGiven && o.EngineOn) || o.Phone || o.MovedM > 3f; }

        public static float GunpointAfter(Obs o)
        {
            if (o.WeaponOut) return 0f;
            if (o.OutOfCar || o.MovedM > 3f) return 4f;
            return 8f;
        }

        // Escalation ladder. badSeconds / calmSeconds = how long the current behaviour has lasted.
        public static Conduct Judge(Conduct c, Obs o, float badSeconds, float calmSeconds)
        {
            if (c == Conduct.Arrest || c == Conduct.Fled || c == Conduct.Assault) return c;
            if (o.Shooting || o.AimingAtCop) return Conduct.Assault;
            if (o.MovedM > 25f && o.SpeedKmh > 20f) return Conduct.Fled;
            if (Bad(o))
            {
                if (c == Conduct.Gunpoint) return badSeconds >= 15f ? Conduct.Arrest : Conduct.Gunpoint;
                return badSeconds >= GunpointAfter(o) ? Conduct.Gunpoint : Conduct.Warned;
            }
            if (c == Conduct.Gunpoint) return calmSeconds >= 8f ? Conduct.Calm : Conduct.Gunpoint;
            if (c == Conduct.Warned) return calmSeconds >= 2f ? Conduct.Calm : Conduct.Warned;
            return c;
        }

        public static string Order(Obs o)
        {
            if (o.WeaponOut) return "DROP THAT WEAPON!";
            if (o.OutOfCar) return "Get back in the vehicle, right now!";
            if (o.MovedM > 3f) return "Do not move! Stop the vehicle!";
            if (o.OrderGiven && o.EngineOn) return "Turn off the engine!";
            if (o.Phone) return "Put that phone down, hands on the wheel!";
            return "";
        }

        public static string Transition(Conduct from, Conduct to, Obs o)
        {
            if (from == to) return "";
            switch (to)
            {
                case Conduct.Warned: return Order(o);
                case Conduct.Gunpoint: return "DO NOT MOVE! HANDS ON THE WHEEL! " + Order(o);
                case Conduct.Calm: return from == Conduct.Gunpoint ? "That is better. Keep your hands on the wheel, we are continuing." : "Thank you.";
                case Conduct.Arrest: return "You are refusing to comply: you are under arrest!";
                case Conduct.Fled: return "Failure to yield (CVC 2800.1): pursuit engaged.";
                case Conduct.Assault: return "WEAPON! WEAPON! He is threatening us!";
                default: return "";
            }
        }

        public static int WantedFor(Conduct c)
        {
            switch (c)
            {
                case Conduct.Arrest: return 1;
                case Conduct.Fled: return 2;
                case Conduct.Assault: return 3;
                default: return 0;
            }
        }

        // ------------------------------------------------------------------ licence points
        public static int ActivePoints(Record r, long now, double expireHours)
        {
            long life = (long)(expireHours * TimeSpan.TicksPerHour);
            int n = 0;
            foreach (long t in r.Points) if (now - t < life) n++;
            return n;
        }

        public static bool IsSuspended(Record r, long now) { return now < r.SuspendedUntil; }

        // Negligent operator (CVC 12810.5): too many points in the window -> suspension. Points are served by it.
        public static bool AddPoints(Record r, int n, long now, double expireHours, int threshold, double suspendHours)
        {
            for (int i = 0; i < n; i++) r.Points.Add(now);
            long life = (long)(expireHours * TimeSpan.TicksPerHour);
            r.Points.RemoveAll(t => now - t >= life);
            if (threshold <= 0 || r.Points.Count < threshold || IsSuspended(r, now)) return false;
            r.SuspendedUntil = now + (long)(suspendHours * TimeSpan.TicksPerHour);
            r.Points.Clear();
            return true;
        }

        // ------------------------------------------------------------------ notices
        public static string CitationText(Agency a, Offense o, int mph, int limit, RoadKind road, int fine, string street, string plate, int number)
        {
            StringBuilder b = new StringBuilder();
            b.Append("Citation No. ").Append(number.ToString("00000", Inv)).Append(" - ").Append(AgencyName(a)).Append('\n');
            b.Append(Label(o)).Append(" (").Append(Code(o, mph, road)).Append(')');
            if (o == Offense.Speeding) b.Append(": ").Append(Speed(mph)).Append(" against a limit of ").Append(Speed(limit));
            b.Append('\n').Append(Clean(street)).Append(" - plate ").Append(Clean(plate));
            b.Append("\nFine $").Append(fine);
            return b.ToString();
        }

        public static string CameraText(bool redLight, int mph, int limit, int fine, string street, string plate, string clock, int number, bool identifiedOnPhoto)
        {
            StringBuilder b = new StringBuilder();
            b.Append(redLight ? "Red-light camera" : "Automated speed camera (AB 645)").Append(" - notice No. ").Append(number.ToString("00000", Inv)).Append('\n');
            if (redLight) b.Append("Red light violation (CVC 21453(a)) at ").Append(Clean(clock));
            else b.Append(Speed(mph)).Append(" against a limit of ").Append(Speed(limit)).Append(" at ").Append(Clean(clock));
            b.Append('\n').Append(Clean(street)).Append(" - plate ").Append(Clean(plate));
            if (identifiedOnPhoto) b.Append(" - driver identified on the photo");
            b.Append("\nFine $").Append(fine);
            return b.ToString();
        }

        // ------------------------------------------------------------------ save file
        // R|who|suspendedUntil|tickets   P|who|ticks   N|who|id|amount|deliverAt|dueAt|delivered|text
        public static string Serialize(IEnumerable<Record> records)
        {
            StringBuilder b = new StringBuilder();
            b.Append("# Road Law LS - record (do not edit by hand)\n");
            foreach (Record r in records)
            {
                b.Append("R|").Append(Clean(r.Who)).Append('|').Append(r.SuspendedUntil.ToString(Inv)).Append('|').Append(r.Tickets.ToString(Inv)).Append('\n');
                foreach (long p in r.Points) b.Append("P|").Append(Clean(r.Who)).Append('|').Append(p.ToString(Inv)).Append('\n');
                foreach (Notice n in r.Notices)
                    b.Append("N|").Append(Clean(r.Who)).Append('|').Append(Clean(n.Id)).Append('|').Append(n.Amount.ToString(Inv)).Append('|')
                     .Append(n.DeliverAt.ToString(Inv)).Append('|').Append(n.DueAt.ToString(Inv)).Append('|').Append(n.Delivered ? '1' : '0').Append('|')
                     .Append(n.Text.Replace("|", "/").Replace("\r", "").Replace("\n", "~n~")).Append('\n');
            }
            return b.ToString();
        }

        public static List<Record> Parse(string text)
        {
            Dictionary<string, Record> map = new Dictionary<string, Record>();
            List<Record> list = new List<Record>();
            if (text == null) return list;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length < 3 || line[0] == '#') continue;
                string[] f = line.Split('|');
                if (f.Length < 3) continue;
                Record r;
                if (!map.TryGetValue(f[1], out r)) { r = new Record { Who = f[1] }; map[f[1]] = r; list.Add(r); }
                long l; int i;
                if (f[0] == "R" && f.Length >= 4)
                {
                    if (long.TryParse(f[2], NumberStyles.Integer, Inv, out l)) r.SuspendedUntil = l;
                    if (int.TryParse(f[3], NumberStyles.Integer, Inv, out i)) r.Tickets = i;
                }
                else if (f[0] == "P")
                {
                    if (long.TryParse(f[2], NumberStyles.Integer, Inv, out l)) r.Points.Add(l);
                }
                else if (f[0] == "N" && f.Length >= 8)
                {
                    Notice n = new Notice { Id = f[2], Text = f[7].Replace("~n~", "\n"), Delivered = f[6] == "1" };
                    if (!int.TryParse(f[3], NumberStyles.Integer, Inv, out n.Amount)) continue;
                    if (!long.TryParse(f[4], NumberStyles.Integer, Inv, out n.DeliverAt)) continue;
                    if (!long.TryParse(f[5], NumberStyles.Integer, Inv, out n.DueAt)) continue;
                    r.Notices.Add(n);
                }
            }
            return list;
        }

        // ------------------------------------------------------------------ helpers
        // Poisson event over one check interval.
        public static bool Roll(double perHour, double intervalSeconds, double u) { return u < perHour * intervalSeconds / 3600.0; }

        public static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "?";
            return s.Replace("|", "/").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}
