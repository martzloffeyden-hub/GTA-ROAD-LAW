using System;
using System.Collections.Generic;
using CodeRoute;

// Console tests of the pure rules (no game needed). Exit code 1 if any check fails.
public static class CodeRouteTests
{
    private static int pass, fail;
    private const long Base = 638000000000000000L;

    private static void Check(bool ok, string what)
    {
        if (ok) pass++; else { fail++; Console.WriteLine("FAIL " + what); }
    }

    private static bool Near(double a, double b) { return Math.Abs(a - b) < 1e-6; }

    private static Record Find(List<Record> list, string who)
    {
        foreach (Record r in list) if (r.Who == who) return r;
        return new Record();
    }

    public static int Main()
    {
        Roads(); Speeds(); Fines(); Cameras(); Stops(); Radar(); Lights(); Lanes(); Hashing(); Agencies();
        Plates(); Judge(); Orders(); Points(); Texts(); Save(); Misc(); TwoWay();
        Console.WriteLine("TESTS " + pass + " ok, " + fail + " failure(s)");
        return fail == 0 ? 0 : 1;
    }

    private static void TwoWay()
    {
        Check(!Rules.TwoWayUnreliable(100, 3), "two-way reliable: only 3 errors");
        Check(!Rules.TwoWayUnreliable(90, 9), "two-way reliable: 9 % errors");
        Check(Rules.TwoWayUnreliable(30, 4), "two-way off: more than 10 % errors");
        Check(!Rules.TwoWayUnreliable(0, 0), "no sample: detection active");
    }

    private static void Roads()
    {
        Check(Rules.Classify("Del Perro Fwy") == RoadKind.Freeway, "Del Perro Fwy = freeway");
        Check(Rules.Classify("Great Ocean Hwy") == RoadKind.Highway && Rules.Classify("Route 68") == RoadKind.Highway, "Hwy and Route = highway");
        Check(Rules.Classify("Vespucci Blvd") == RoadKind.Avenue && Rules.Classify("Senora Rd") == RoadKind.Rural && Rules.Classify("Power St") == RoadKind.Street, "Blvd = avenue, Rd = rural, St = street");
        Check(Rules.Classify(null) == RoadKind.Street && Rules.Classify("") == RoadKind.Street, "null and empty = street");
        RoadKind[] kinds = { RoadKind.Street, RoadKind.Avenue, RoadKind.Rural, RoadKind.Highway, RoadKind.Freeway };
        int[] mph = { 30, 40, 45, 55, 65 };
        int[] kmh = { 48, 64, 72, 89, 105 };
        bool[] divided = { false, false, false, true, true };
        bool okMph = true, okKmh = true, okDiv = true;
        for (int i = 0; i < kinds.Length; i++)
        {
            if (Rules.LimitMph(kinds[i]) != mph[i]) okMph = false;
            if (Rules.LimitKmh(kinds[i]) != kmh[i]) okKmh = false;
            if (Rules.Divided(kinds[i]) != divided[i]) okDiv = false;
        }
        Check(okMph, "limits mph 30/40/45/55/65");
        Check(okKmh, "limits km/h 48/64/72/89/105");
        Check(okDiv, "only freeway and highway are divided");
    }

    private static void Speeds()
    {
        Check(Rules.Mph(26.8224f) == 60 && Rules.Mph(0f) == 0, "Mph: 26.8224 m/s = 60 mph (rounded down)");
        Check(Rules.KmhOfMph(65) == 105 && Rules.Speed(65) == "65 mph (105 km/h)", "65 mph = 105 km/h, displayed text");
    }

    private static void Fines()
    {
        Check(Rules.CitationFine(Offense.Speeding, 66, 65, RoadKind.Street) == 238 && Rules.CitationFine(Offense.Speeding, 80, 65, RoadKind.Street) == 238, "excess 1 to 15 mph: $238");
        Check(Rules.CitationFine(Offense.Speeding, 81, 65, RoadKind.Street) == 367 && Rules.CitationFine(Offense.Speeding, 90, 65, RoadKind.Street) == 367, "excess 16 to 25 mph: $367");
        Check(Rules.CitationFine(Offense.Speeding, 91, 65, RoadKind.Street) == 490, "excess 26 mph: $490");
        Check(Rules.CitationFine(Offense.Speeding, 100, 65, RoadKind.Freeway) == 900, "100 mph and over: $900 even with a 65 limit");
        Check(Rules.CitationFine(Offense.Speeding, 65, 65, RoadKind.Freeway) == 0 && Rules.CitationFine(Offense.Speeding, 40, 65, RoadKind.Street) == 0, "no excess: $0");
        Check(Rules.CitationFine(Offense.RedLight, 0, 0, RoadKind.Street) == 490 && Rules.CitationFine(Offense.RightOnRed, 0, 0, RoadKind.Street) == 238, "red light $490, right on red $238");
        Check(Rules.CitationFine(Offense.WrongWay, 0, 0, RoadKind.Freeway) == 490 && Rules.CitationFine(Offense.WrongWay, 0, 0, RoadKind.Street) == 238 && Rules.CitationFine(Offense.None, 90, 65, RoadKind.Street) == 0, "wrong way freeway $490, street $238, none $0");
    }

    private static void Cameras()
    {
        Check(Rules.SpeedCameraFine(75, 65) == 0 && Rules.SpeedCameraFine(76, 65) == 50 && Rules.SpeedCameraFine(80, 65) == 50, "AB 645 camera: $0 under 11 mph, $50 from 11 to 15");
        Check(Rules.SpeedCameraFine(81, 65) == 100 && Rules.SpeedCameraFine(90, 65) == 100 && Rules.SpeedCameraFine(91, 65) == 200 && Rules.SpeedCameraFine(100, 65) == 500, "camera: $100 from 16 to 25, $200 from 26, $500 at 100 mph");
        Check(Rules.Points(Offense.Speeding, 80, true) == 0 && Rules.Points(Offense.Speeding, 120, true) == 0 && Rules.Points(Offense.RedLight, 0, true) == 0, "AB 645 camera: never any point");
        Check(Rules.Points(Offense.Speeding, 99, false) == 1 && Rules.Points(Offense.Speeding, 100, false) == 2 && Rules.Points(Offense.RedLight, 0, false) == 1 && Rules.Points(Offense.None, 0, false) == 0, "points: 1, 2 at 100 mph, 1 red light, 0 none");
        Check(Rules.Code(Offense.Speeding, 100, RoadKind.Street) == "CVC 22348(b)" && Rules.Code(Offense.Speeding, 70, RoadKind.Freeway) == "CVC 22349(a)", "100 mph: 22348(b); 70 mph freeway: 22349(a)");
        Check(Rules.Code(Offense.Speeding, 50, RoadKind.Avenue) == "CVC 22350" && Rules.Code(Offense.Speeding, 65, RoadKind.Freeway) == "CVC 22350", "ordinary excess: 22350");
        Check(Rules.Code(Offense.RedLight, 0, RoadKind.Street) == "CVC 21453(a)" && Rules.Code(Offense.RightOnRed, 0, RoadKind.Street) == "CVC 21453(b)" && Rules.Code(Offense.None, 0, RoadKind.Street) == "", "red light 21453(a), right 21453(b), none empty");
        Check(Rules.Code(Offense.WrongWay, 0, RoadKind.Freeway) == "CVC 21651(b)" && Rules.Code(Offense.WrongWay, 0, RoadKind.Street) == "CVC 21657", "wrong way: 21651(b) freeway, 21657 street");
        Check(Rules.Label(Offense.Speeding).Length > 0 && Rules.Label(Offense.RedLight).Length > 0 && Rules.Label(Offense.RightOnRed).Length > 0 && Rules.Label(Offense.WrongWay).Length > 0 && Rules.Label(Offense.None) == "", "labels not empty, except no offense");
        Check(!Rules.Provable(Offense.Speeding, 9, true) && Rules.Provable(Offense.Speeding, 10, true), "radar: citable from 10 mph");
        Check(!Rules.Provable(Offense.Speeding, 19, false) && Rules.Provable(Offense.Speeding, 20, false) && Rules.Provable(Offense.RedLight, 0, false) && !Rules.Provable(Offense.None, 50, true), "without radar: 20 mph; red light always; no offense never");
    }

    private static void Stops()
    {
        double a = Rules.StopChance(Offense.Speeding, 75, 65, 1);
        double b = Rules.StopChance(Offense.Speeding, 81, 65, 1);
        double c = Rules.StopChance(Offense.Speeding, 91, 65, 1);
        double d = Rules.StopChance(Offense.Speeding, 100, 65, 1);
        Check(Rules.StopChance(Offense.Speeding, 70, 65, 1) == 0 && a > 0 && a < b && b < c && c < d, "stop: 0 under 10 mph, then growing with the excess");
        Check(Rules.StopChance(Offense.Speeding, 100, 65, 0) == 0 && Rules.StopChance(Offense.RedLight, 0, 0, 0) == 0, "strictness 0: never a stop");
        Check(Rules.StopChance(Offense.Speeding, 100, 65, 10) == 1 && Rules.StopChance(Offense.RedLight, 0, 0, 10) == 1, "strictness 10: capped at 1");
        Check(Rules.StopChance(Offense.None, 0, 0, 1) == 0 && Near(Rules.StopChance(Offense.RedLight, 0, 0, .5), .4), "no offense: 0; red light at half strictness: 0.4");
        Check(Rules.WarningChance(Offense.Speeding, 70, 65, false, 0) == 0 && Rules.WarningChance(Offense.Speeding, 100, 65, true, 0) == 0, "warning: never if uncooperative nor at 100 mph");
        Check(Rules.WarningChance(Offense.Speeding, 70, 65, true, 0) > Rules.WarningChance(Offense.Speeding, 85, 65, true, 0), "warning: small excess more often");
        Check(Near(Rules.WarningChance(Offense.Speeding, 70, 65, true, 2), Rules.WarningChance(Offense.Speeding, 70, 65, true, 0) * .5), "2 active points: warning halved");
    }

    private static void Radar()
    {
        Check(Rules.InRadarBeam(0, 100, 0, 1, 150, 6) && Rules.InRadarBeam(0, -100, 0, 1, 150, 6), "radar: target ahead and behind (rear antenna) at 100 m");
        Check(!Rules.InRadarBeam(100, 0, 0, 1, 150, 6) && !Rules.InRadarBeam(0, 200, 0, 1, 150, 6) && !Rules.InRadarBeam(0, .5f, 0, 1, 150, 6), "radar: not on the side, not beyond 150 m, not under 1 m");
        Check(Rules.InView(0, 100, 0, 1, 150, 60) && !Rules.InView(0, -100, 0, 1, 150, 60) && Rules.InView(.5f, 0, 0, 1, 150, 60), "view: ahead yes, behind no, very close yes");
        Random r = new Random(7);
        bool okRadar = true;
        for (int i = 0; i < 1000; i++)
        {
            int m = Rules.RadarMph(70f, r.NextDouble());
            if (Math.Abs(m - 70) > 1) okRadar = false;
        }
        Check(okRadar && Rules.RadarMph(70f, .5) == 70, "radar: +/- 1 mph over 1000 draws");
        Check(Rules.PacedMph(70.9f) == 68 && Rules.PacedMph(60f) == 58, "pacing: 2 mph margin under the speed");
    }

    private static void Lights()
    {
        Check(Rules.Wrap180(190) == -170 && Rules.Wrap180(-190) == 170 && Rules.Wrap180(540) == 180 && Rules.Wrap180(0) == 0, "Wrap180: 190 -> -170, -190 -> 170, 540 -> 180, 0 -> 0");
        Check(Rules.TurnOf(0, 0) == Turn.Straight && Rules.TurnOf(0, 90) == Turn.Left && Rules.TurnOf(90, 0) == Turn.Right, "turn: straight, left (+90), right (-90)");
        Check(Rules.TurnOf(0, 180) == Turn.UTurn && Rules.TurnOf(350, 10) == Turn.Straight, "U-turn at 180; 350 -> 10 stays straight (wrap through 0)");
        Check(Rules.RedLightVerdict(false, true, Turn.Straight, false, 30) == Offense.None && Rules.RedLightVerdict(true, false, Turn.Straight, false, 30) == Offense.None, "light: nothing if the queue was not stopped or moves off right away");
        Check(Rules.RedLightVerdict(true, true, Turn.Straight, false, 30) == Offense.RedLight && Rules.RedLightVerdict(true, true, Turn.Left, false, 30) == Offense.RedLight, "red light violation: straight or left");
        Check(Rules.RedLightVerdict(true, true, Turn.Right, true, 0) == Offense.None, "right on red with a full stop: legal");
        Check(Rules.RedLightVerdict(true, true, Turn.Right, false, 30) == Offense.RightOnRed && Rules.RedLightVerdict(true, true, Turn.Right, false, 10) == Offense.None, "right on red while rolling: 30 km/h = offense, 10 km/h = not");
    }

    private static void Lanes()
    {
        // Edge a=(0,0) -> b=(0,100): X east, Y north.
        Check(!Rules.WrongWay(0, 1, 0, 0, 0, 100, 2, 0, 0, 50, 1.5f) && Rules.WrongWay(0, -1, 0, 0, 0, 100, 2, 0, 0, 50, 1.5f) && !Rules.WrongWay(1, 0, 0, 0, 0, 100, 2, 0, 0, 50, 1.5f), "one-way (2 lanes a-b): wrong way only southbound");
        Check(Rules.WrongWay(0, 1, 0, 0, 0, 100, 0, 2, 0, 50, 1.5f) && !Rules.WrongWay(0, -1, 0, 0, 0, 100, 0, 2, 0, 50, 1.5f), "one-way (2 lanes b-a): wrong way northbound");
        Check(!Rules.WrongWay(0, 1, 0, 0, 0, 100, 1, 1, 3, 50, 1.5f) && Rules.WrongWay(0, 1, 0, 0, 0, 100, 1, 1, -3, 50, 1.5f), "two-way, northbound: right (+3) no, left (-3) yes");
        Check(!Rules.WrongWay(0, -1, 0, 0, 0, 100, 1, 1, -3, 50, 1.5f) && Rules.WrongWay(0, -1, 0, 0, 0, 100, 1, 1, 3, 50, 1.5f), "two-way, southbound: left (-3) no, right (+3) yes");
        Check(!Rules.WrongWay(1, 0, 0, 0, 0, 100, 1, 1, 3, 50, 1.5f) && !Rules.WrongWay(0, 1, 0, 0, 0, 100, 0, 0, -3, 50, 1.5f) && !Rules.WrongWay(0, 1, 5, 5, 5, 5, 1, 1, 3, 50, 1.5f), "crossing, no lane, null segment: never wrong way");
        Check(Rules.WrongWayConfirmed(true, 3f, 40f) && !Rules.WrongWayConfirmed(true, 2.9f, 40f) && Rules.WrongWayConfirmed(false, 8f, 120f) && !Rules.WrongWayConfirmed(false, 7f, 200f), "wrong way confirmed: 3 s / 40 m one-way, 8 s / 120 m two-way");
        Check(Rules.FlipLanes(0, 6) && !Rules.FlipLanes(5, 6) && !Rules.FlipLanes(0, 5), "lanes flipped: at least 6 wrong ways and more than double the good ones");
    }

    private static void Hashing()
    {
        Check(Rules.Hash(3, 4, 1) == Rules.Hash(3, 4, 1) && Rules.Hash(3, 4, 1) != Rules.Hash(3, 4, 2), "hash: stable, changes with the salt");
        Random r = new Random(11);
        bool okUnit = true;
        for (int i = 0; i < 500; i++)
        {
            double u = Rules.Unit((float)(r.NextDouble() * 4000 - 2000), (float)(r.NextDouble() * 4000 - 2000), 4f, 0xC0FFEEu);
            if (u < 0 || u >= 1) okUnit = false;
        }
        Check(okUnit && Rules.Unit(1f, 1f, 4f, 9u) == Rules.Unit(2f, 3f, 4f, 9u), "Unit in [0,1) and constant within a cell");

        int downt = 0, rockf = 0;
        Random p = new Random(5);
        for (int i = 0; i < 500; i++)
            if (Rules.RedLightCamera("DOWNT", (float)(p.NextDouble() * 4000 - 2000), (float)(p.NextDouble() * 4000 - 2000))) downt++;
        Check(downt == 0, "red-light cameras: never downtown (LA no longer has them)");
        Random q = new Random(6);
        for (int i = 0; i < 2000; i++)
            if (Rules.RedLightCamera("ROCKF", (float)(q.NextDouble() * 4000 - 2000), (float)(q.NextDouble() * 4000 - 2000))) rockf++;
        Check(rockf > 500 && rockf < 900, "Rockford: ~35 % of the poles (" + rockf + "/2000)");
        Check(Near(Rules.RedLightCameraRate("ROCKF"), .35) && Rules.RedLightCameraRate("DOWNT") == 0, "red-light rates: Rockford 0.35, downtown 0");
        Check(Rules.LaCity("DOWNT") && !Rules.LaCity("ROCKF") && !Rules.LaCity(null), "LA city: DOWNT yes, ROCKF no, null no");
        Check(!Rules.SpeedCamera("DOWNT", RoadKind.Freeway, 0, 0, 1.0) && !Rules.SpeedCamera("SANDY", RoadKind.Avenue, 0, 0, 1.0), "AB 645 camera: never on a freeway, never outside LA");
        Check(Rules.SpeedCamera("DOWNT", RoadKind.Avenue, 12f, 34f, 1.0), "AB 645 camera: LA avenue with rate 1");
    }

    private static void Agencies()
    {
        Check(Rules.AgencyOf("sheriff2", RoadKind.Street) == Agency.Sheriff && Rules.AgencyOf("pranger", RoadKind.Street) == Agency.Sheriff, "sheriff: sheriff2 and pranger");
        Check(Rules.AgencyOf("policeb", RoadKind.Freeway) == Agency.SAHP && Rules.AgencyOf("policeb", RoadKind.Street) == Agency.LSPD && Rules.AgencyOf("police", RoadKind.Street) == Agency.LSPD && Rules.AgencyOf(null, RoadKind.Street) == Agency.LSPD, "policeb on a freeway = CHP, in town = LSPD");
        Check(Rules.TrapAgency("DOWNT", RoadKind.Freeway) == Agency.SAHP && Rules.TrapAgency("SANDY", RoadKind.Street) == Agency.Sheriff && Rules.TrapAgency("DOWNT", RoadKind.Street) == Agency.LSPD, "radar trap: CHP on a freeway, sheriff in the county, LSPD in town");
        bool okCrew = true;
        Agency[] all = { Agency.LSPD, Agency.Sheriff, Agency.SAHP };
        foreach (Agency ag in all)
            if (Rules.TrapCar(ag).Length == 0 || Rules.TrapOfficer(ag).Length == 0 || Rules.AgencyName(ag).Length == 0) okCrew = false;
        Check(okCrew, "every agency has a car, an officer and a name");
        Check(Rules.PassengerSideApproach(RoadKind.Highway) && Rules.PassengerSideApproach(RoadKind.Freeway) && !Rules.PassengerSideApproach(RoadKind.Street), "passenger-side approach on highway and freeway only");
    }

    private static void Plates()
    {
        Check(!Rules.ReportedStolen(0, .0001) && Rules.ReportedStolen(600, .99) && Rules.ReportedStolen(25, .5) && !Rules.ReportedStolen(25, .7), "reported stolen: never at 0 min, almost sure at 10 h, 63 % at 25 min");
        Check(Rules.PlateCheck(false, 0, false, .5) == PlateResult.Clear && Rules.PlateCheck(true, 0, false, .5) == PlateResult.Clear, "clean plate: Clear; just stolen: not reported yet");
        Check(Rules.PlateCheck(true, 600, false, .5) == PlateResult.Stolen && Rules.PlateCheck(false, 0, true, .5) == PlateResult.Suspended, "reported stolen plate: Stolen; suspended licence: Suspended");
        Check(Rules.PlateCheckMs(0) == 8000 && Rules.PlateCheckMs(1) == 20000 && Rules.PlateCheckMs(-1) == 8000 && Rules.PlateCheckMs(2) == 20000, "plate check 8 to 20 s, bounded");
        Check(Rules.WriteMs(0) == 20000 && Rules.WriteMs(1) == 40000 && Rules.WriteMs(-1) == 20000 && Rules.WriteMs(2) == 40000, "writing the citation 20 to 40 s, bounded");
        Check(Rules.Night(22) && Rules.Night(5) && !Rules.Night(12) && Rules.Night(20) && !Rules.Night(6), "night: 8 pm to 6 am");
    }

    private static void Judge()
    {
        Obs none = new Obs();
        Check(Rules.Judge(Conduct.Calm, none, 0, 0) == Conduct.Calm && !Rules.Bad(new Obs { EngineOn = true }) && Rules.Judge(Conduct.Calm, new Obs { EngineOn = true }, 100, 0) == Conduct.Calm, "engine on without an order: not bad");
        Obs order = new Obs { OrderGiven = true, EngineOn = true };
        Check(Rules.Judge(Conduct.Calm, order, 1, 0) == Conduct.Warned && Rules.Judge(Conduct.Calm, order, 8, 0) == Conduct.Gunpoint, "engine not off after the order: warned, then 8 s = gunpoint");
        Check(Rules.Judge(Conduct.Calm, new Obs { WeaponOut = true }, 0, 0) == Conduct.Gunpoint && Rules.Judge(Conduct.Calm, new Obs { OutOfCar = true }, 4, 0) == Conduct.Gunpoint && Rules.Judge(Conduct.Calm, new Obs { OutOfCar = true }, 1, 0) == Conduct.Warned, "weapon out: straight to gunpoint; out of the vehicle: 4 s; 1 s = warned");
        Check(Rules.Judge(Conduct.Gunpoint, new Obs { WeaponOut = true }, 15, 0) == Conduct.Arrest && Rules.Judge(Conduct.Gunpoint, new Obs { WeaponOut = true }, 14, 0) == Conduct.Gunpoint, "gunpoint, still bad: arrest at 15 s");
        Check(Rules.Judge(Conduct.Gunpoint, none, 0, 8) == Conduct.Calm && Rules.Judge(Conduct.Gunpoint, none, 0, 3) == Conduct.Gunpoint && Rules.Judge(Conduct.Warned, none, 0, 2) == Conduct.Calm && Rules.Judge(Conduct.Warned, none, 0, 1) == Conduct.Warned, "back to calm: 8 s from gunpoint, 2 s from warned");
        Check(Rules.Judge(Conduct.Calm, new Obs { AimingAtCop = true }, 0, 0) == Conduct.Assault && Rules.Judge(Conduct.Calm, new Obs { Shooting = true }, 0, 0) == Conduct.Assault, "aiming or shooting at a cop: assault");
        Check(Rules.Judge(Conduct.Calm, new Obs { MovedM = 30, SpeedKmh = 40 }, 0, 0) == Conduct.Fled && Rules.Judge(Conduct.Calm, new Obs { MovedM = 30, SpeedKmh = 10 }, 0, 0) == Conduct.Warned, "flight: 30 m at 40 km/h; 30 m at 10 km/h is only a warning");
        Check(Rules.Judge(Conduct.Arrest, none, 0, 99) == Conduct.Arrest && Rules.Judge(Conduct.Fled, none, 0, 99) == Conduct.Fled && Rules.Judge(Conduct.Assault, none, 0, 99) == Conduct.Assault && Rules.Judge(Conduct.Arrest, new Obs { Shooting = true }, 0, 0) == Conduct.Arrest, "final states: arrest, flight, assault no longer change");
    }

    private static void Orders()
    {
        Obs none = new Obs();
        Check(Rules.Order(new Obs { WeaponOut = true }).Contains("WEAPON") && Rules.Order(none) == "" && Rules.Order(new Obs { Phone = true }).Contains("wheel"), "order: weapon -> WEAPON; nothing -> empty; phone -> wheel");
        Check(Rules.Transition(Conduct.Calm, Conduct.Calm, none) == "" && Rules.Transition(Conduct.Calm, Conduct.Gunpoint, none).Contains("HANDS ON THE WHEEL"), "transition: nothing if same state; gunpoint announces hands on the wheel");
        Check(Rules.Transition(Conduct.Calm, Conduct.Fled, none).Contains("CVC 2800.1") && Rules.Transition(Conduct.Calm, Conduct.Assault, none).Contains("WEAPON"), "flight cites CVC 2800.1; assault announced");
        Check(Rules.WantedFor(Conduct.Arrest) == 1 && Rules.WantedFor(Conduct.Fled) == 2 && Rules.WantedFor(Conduct.Assault) == 3 && Rules.WantedFor(Conduct.Calm) == 0, "stars: arrest 1, flight 2, assault 3, calm 0");
    }

    private static void Points()
    {
        long h = TimeSpan.TicksPerHour;
        Record r = new Record { Who = "Michael" };
        Check(!Rules.AddPoints(r, 3, Base, 24, 4, 24) && r.Points.Count == 3 && Rules.ActivePoints(r, Base, 24) == 3 && !Rules.IsSuspended(r, Base), "3 points: no suspension");
        Check(Rules.AddPoints(r, 1, Base, 24, 4, 24) && r.Points.Count == 0 && r.SuspendedUntil == Base + 24 * h, "4th point: 24 h suspension, points cleared");
        Check(Rules.IsSuspended(r, Base + h) && !Rules.IsSuspended(r, Base + 24 * h), "suspended for 24 h, then free");
        Check(!Rules.AddPoints(r, 4, Base + h, 24, 4, 24) && r.SuspendedUntil == Base + 24 * h, "no new suspension during the suspension");
        Record old = new Record { Who = "Trevor" };
        old.Points.Add(Base - 30 * h);
        old.Points.Add(Base - h);
        Check(Rules.ActivePoints(old, Base, 24) == 1, "point older than 24 h not counted");
        Rules.AddPoints(old, 0, Base, 24, 4, 24);
        Check(old.Points.Count == 1 && old.Points[0] == Base - h, "expired point removed from the record");
    }

    private static void Texts()
    {
        string ct = Rules.CitationText(Agency.Sheriff, Offense.Speeding, 80, 65, RoadKind.Freeway, 238, "Vespucci Blvd", "ABC123", 42);
        Check(ct.Contains("Citation No. 00042") && ct.Contains("LS County Sheriff") && ct.Contains("CVC 22349(a)") && ct.Contains("Vespucci Blvd") && ct.Contains("ABC123") && ct.Contains("$238"), "citation: number, agency, code, street, plate, amount");
        Check(ct.Contains("80 mph") && ct.Contains("65 mph"), "speeding: both speeds");
        string rl = Rules.CitationText(Agency.LSPD, Offense.RedLight, 0, 0, RoadKind.Street, 490, "Power St", "XYZ9", 7);
        Check(rl.Contains("Red light violation") && rl.Contains("CVC 21453(a)") && !rl.Contains("mph"), "red light: no speed shown");
        string cr = Rules.CameraText(true, 0, 0, 490, "Power St", "XYZ9", "14:32", 7, false);
        Check(cr.Contains("CVC 21453(a)") && cr.Contains("00007") && !cr.Contains("identified"), "red-light camera: CVC 21453(a), notice number");
        string cs = Rules.CameraText(false, 80, 65, 238, "Power St", "XYZ9", "14:32", 7, true);
        Check(cs.Contains("AB 645") && cs.Contains("80 mph") && cs.Contains("identified") && cs.Contains("$238"), "speed camera: AB 645, speed, driver identified");
    }

    private static void Save()
    {
        Record a = new Record { Who = "Michael", SuspendedUntil = Base + 5, Tickets = 3 };
        a.Points.Add(Base + 1);
        a.Points.Add(Base + 2);
        a.Notices.Add(new Notice { Id = "N1", Amount = 238, DeliverAt = Base + 10, DueAt = Base + 20, Delivered = true, Text = "Line1\nLine2 | rest" });
        a.Notices.Add(new Notice { Id = "N2", Amount = 490, DeliverAt = Base + 30, DueAt = Base + 40, Delivered = false, Text = "Autre" });
        Record b = new Record { Who = "Franklin", Tickets = 1 };
        b.Points.Add(Base + 5);
        b.Notices.Add(new Notice { Id = "N3", Amount = 367, DeliverAt = Base + 50, DueAt = Base + 60, Delivered = false, Text = "Trois" });

        string text = Rules.Serialize(new List<Record> { a, b });
        List<Record> got = Rules.Parse(text);
        Record ga = Find(got, "Michael");
        Record gb = Find(got, "Franklin");
        Check(got.Count == 2 && got[0].Who == "Michael" && got[1].Who == "Franklin", "2 records read back in order");
        Check(ga.Tickets == 3 && ga.SuspendedUntil == Base + 5 && ga.Points.Count == 2 && ga.Points[0] == Base + 1 && ga.Points[1] == Base + 2, "Michael record: tickets, suspension, points");
        Check(gb.Tickets == 1 && gb.Points.Count == 1 && gb.Points[0] == Base + 5 && gb.Notices.Count == 1 && gb.Notices[0].Amount == 367, "Franklin record: points and notice");
        Check(ga.Notices.Count == 2 && ga.Notices[0].Id == "N1" && ga.Notices[0].Amount == 238 && ga.Notices[1].Amount == 490, "notice: ids and amounts");
        Check(ga.Notices.Count == 2 && ga.Notices[0].DeliverAt == Base + 10 && ga.Notices[0].DueAt == Base + 20 && ga.Notices[0].Delivered && ga.Notices[1].DeliverAt == Base + 30 && ga.Notices[1].DueAt == Base + 40 && !ga.Notices[1].Delivered, "notice: dates and delivered state");
        Check(ga.Notices.Count == 2 && ga.Notices[0].Text == "Line1\nLine2 / rest", "text: line break restored, | replaced by /");
        Check(Rules.Parse(null).Count == 0 && Rules.Clean(null) == "?" && Rules.Clean("a|b\nc") == "a/b c", "Parse(null) empty, Clean(null) = ?, Clean replaces | and line breaks");
        bool threw = false;
        try { Rules.Parse("zz\n|||\nR|\nP|A|x\nN|A|1|x|y|z|1|t\nR|A|x|y\n\n#c"); }
        catch (Exception) { threw = true; }
        Check(!threw, "Parse: damaged lines without exception");
    }

    private static void Misc()
    {
        Check(Rules.Roll(3600, 1, .5) && !Rules.Roll(0, 1, .5) && !Rules.Roll(3600, 0, .5), "draw: 3600/h over 1 s yes; 0/h no; interval 0 no");
        Random r = new Random(21);
        int hits = 0;
        for (int i = 0; i < 1000; i++) if (Rules.Roll(1800, 1, r.NextDouble())) hits++;
        Check(hits > 400 && hits < 600, "draw: 1800/h over 1 s = ~50 % (" + hits + "/1000)");
        Check(Rules.Clamp01(-1) == 0 && Rules.Clamp01(2) == 1 && Rules.Clamp01(.3) == .3 && Rules.Clamp(5f, 0f, 3f) == 3f, "Clamp01 and Clamp bounds");
    }
}
