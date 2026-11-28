using System;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace CodeRoute
{
    // The traffic stop, US style: lights behind you, you pull over, the officer runs your plate from his car,
    // walks up (passenger side on freeways), asks for licence/registration/insurance, writes the citation at his door,
    // brings it back for your signature. Engine off and hands on the wheel the whole time, or he draws on you.
    public sealed partial class LawScript
    {
        private sealed class Stop
        {
            public Vehicle Patrol, Car;
            public Ped Officer, Partner;
            public Offense Off;
            public int Mph, Limit;
            public RoadKind Road;
            public string Street = "", Hero = "";
            public Agency Agency;
            public int Stage, Sub, Next, Since, OrderAt, LastChirp, SlowSince, LastOrder, LastTick, LastLeave;
            public Vector3 StopPos;
            public bool Passenger, Warning, Loud, EverBad;
            public Conduct Conduct = Conduct.Calm;
            public float Bad, Calm;
        }

        private sealed class Trap
        {
            public Vehicle Car;
            public Ped Officer;
            public int Since;
        }

        private Stop stop;
        private Trap trap;
        private int nextTrap;

        private bool IsTrap(Vehicle c) { return trap != null && Same(trap.Car, c); }

        private void Say(Stop s, string text, int ms)
        {
            string who = s.Agency == Agency.SAHP ? "SAHP" : s.Agency == Agency.Sheriff ? "Sheriff" : "LSPD";
            Screen.ShowSubtitle("~b~" + who + "~s~: " + text, ms);
        }

        private static void Speak(Ped p, string line, bool shout)
        {
            if (Alive(p)) Function.Call(Hash.PLAY_PED_AMBIENT_SPEECH_NATIVE, p, line, shout ? "SPEECH_PARAMS_FORCE_SHOUTED" : "SPEECH_PARAMS_FORCE_NORMAL", 0);
        }

        private static void Own(Entity e)
        {
            if (e == null || !e.Exists()) return;
            e.IsPersistent = true;
            Ped p = e as Ped;
            if (p != null) p.BlockPermanentEvents = true;
        }

        private string Reason(Stop s)
        {
            switch (s.Off)
            {
                case Offense.Speeding: return "speeding: " + Rules.Speed(s.Mph) + " against a limit of " + Rules.Speed(s.Limit);
                case Offense.RedLight: return "running a red light";
                case Offense.RightOnRed: return "turning right on red without a full stop";
                case Offense.WrongWay: return "driving the wrong way";
                default: return "a check";
            }
        }

        private Vector3 Window(Stop s) { return s.Car.GetOffsetPosition(new Vector3(s.Passenger ? 1.35f : -1.35f, .25f, 0f)); }

        // ------------------------------------------------------------------ start
        private void StartStop(Vehicle patrol, Offense o, int mph, int now)
        {
            Ped me = Game.Player.Character;
            Vehicle car = me.CurrentVehicle;
            Ped officer = patrol.Driver;
            if (car == null || !Alive(officer)) return;
            string model;
            patrolNames.TryGetValue(patrol.Model.Hash, out model);
            Stop s = new Stop
            {
                Patrol = patrol, Car = car, Officer = officer, Off = o, Mph = mph, Limit = limit, Road = road, Street = StreetPair(),
                Agency = Rules.AgencyOf(model, road), Passenger = Rules.PassengerSideApproach(road), Since = now, LastTick = now, Next = now + 60000,
                Hero = Who(me)
            };
            Ped partner = patrol.GetPedOnSeat(VehicleSeat.Passenger);
            if (Alive(partner) && partner.PedType == PedType.Cop) s.Partner = partner;
            Own(patrol); Own(officer); Own(s.Partner);
            Function.Call(Hash.SET_VEHICLE_SIREN, patrol, true);
            Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, patrol, true);   // lights only: a traffic stop, not a pursuit
            Function.Call(Hash.TASK_VEHICLE_ESCORT, officer, patrol, car, -1, 35f, 786468, 8f, 0, 20f);
            stop = s;
            Say(s, "Lights behind you (" + Rules.Label(o) + "). Pull over to the right and stop.", 7000);
            Log("STOP_START " + s.Agency + " " + o + " mph=" + mph + "/" + limit + " " + s.Street);
        }

        // ------------------------------------------------------------------ every frame
        private void StopTick(Ped me, int now)
        {
            Stop s = stop;
            float dt = Math.Min(.5f, (now - s.LastTick) / 1000f);
            s.LastTick = now;
            if (!Alive(s.Patrol) || !Alive(s.Officer) || s.Car == null || !s.Car.Exists()) { EndStop("patrol or car lost", false, false); return; }
            if (me.IsDead || Game.IsMissionActive || Game.Player.Wanted.WantedLevel > 0) { EndStop("mission, death or wanted level", false, false); return; }
            if (Who(me) != s.Hero || Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS)) { EndStop("character switch", false, false); return; }
            if (now - s.Since > 480000) { EndStop("stop too long (8 min)", false, false); return; }   // watchdog
            if (s.Stage >= 1 && s.Stage <= 7 && Rules.Night(Function.Call<int>(Hash.GET_CLOCK_HOURS))) Spotlight(s);
            switch (s.Stage)
            {
                case 0: Lights(me, s, now); return;
                case 1: Parking(s, now); break;
                case 2: PlateCheck(me, s, now); break;
                case 3: Approach(me, s, now); break;
                case 4: Talk(me, s, now); break;
                case 5: Write(me, s, now); break;
                case 6: Deliver(me, s, now); break;
                case 7: Goodbye(s, now); return;
                default: Leave(me, s, now); return;
            }
            if (stop == s) Watch(me, s, now, dt);
        }

        // Stage 0: lights on, waiting for the driver to pull over.
        private void Lights(Ped me, Stop s, int now)
        {
            float d = Flat(s.Patrol.Position, s.Car.Position), sp = s.Car.Speed;
            bool onFoot = !me.IsInVehicle(s.Car);
            if ((sp < .6f && d < 45f) || onFoot)
            {
                if (s.SlowSince == 0) s.SlowSince = now;
                else if (now - s.SlowSince > 1500 || onFoot) { PullOver(s, now); return; }
            }
            else s.SlowSince = 0;
            if (sp > 3f && now - s.LastChirp > 6000) { s.LastChirp = now; Function.Call(Hash.BLIP_SIREN, s.Patrol); }
            if (!s.Loud && now - s.Since > 15000)
            {
                s.Loud = true;
                Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, s.Patrol, false);
                Speak(s.Officer, "STOP_VEHICLE_CAR_MEGAPHONE", true);
                Say(s, "LOUDSPEAKER: vehicle ahead, pull over to the right, NOW!", 6000);
            }
            if (now > s.Next || (d > 250f && now - s.Since > 20000)) Escalate(me, s, Conduct.Fled, new Obs(), true);
        }

        private void PullOver(Stop s, int now)
        {
            s.Stage = 1;
            s.StopPos = s.Car.Position;
            s.Next = now + 12000;
            s.OrderAt = now;
            // Behind, a little to the traffic side: the patrol car shields the officer.
            Vector3 behind = s.Car.Position - s.Car.ForwardVector * 9f - s.Car.RightVector * .8f;
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD, s.Officer, s.Patrol, behind.X, behind.Y, behind.Z, 6f, 1, s.Patrol.Model.Hash, 786603, 2f, 1f);
            Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, s.Patrol, true);
            Say(s, "LOUDSPEAKER: turn off the engine [" + engineKey + "], hands on the wheel, stay in the vehicle.", 9000);
            Log("STOP_PULLED_OVER");
        }

        // Stage 1: the patrol tucks in behind.
        private void Parking(Stop s, int now)
        {
            Vector3 behind = s.Car.Position - s.Car.ForwardVector * 9f;
            if ((s.Patrol.Speed < .5f && Flat(s.Patrol.Position, behind) < 8f) || now > s.Next)
            {
                Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, s.Officer, s.Patrol, 1, 2000);
                s.Stage = 2;
                s.Next = now + Rules.PlateCheckMs(rng.NextDouble());
            }
        }

        // Stage 2: plate run on the in-car terminal (MDT).
        private void PlateCheck(Ped me, Stop s, int now)
        {
            if (now < s.Next) return;
            int since;
            double minutes = carSince.TryGetValue(s.Car.Handle, out since) ? (now - since) / 60000.0 : 0;
            if (Rules.PlateCheck(s.Car.IsStolen, minutes, false, rng.NextDouble()) == PlateResult.Stolen)
            {
                Say(s, "10-851, vehicle reported stolen! DRIVER: ENGINE OFF, HANDS OUT THE WINDOW!", 8000);
                Log("STOP_PLATE stolen (" + minutes.ToString("0", Inv) + " min)");
                Escalate(me, s, Conduct.Arrest, new Obs(), false);
                return;
            }
            s.Officer.Task.LeaveVehicle(s.Patrol, LeaveVehicleFlags.LeaveDoorOpen);
            if (Alive(s.Partner)) s.Partner.Task.LeaveVehicle(s.Patrol, LeaveVehicleFlags.LeaveDoorOpen);
            s.LastLeave = now;
            s.Stage = 3;
            s.Sub = 0;
            s.Next = now + 25000;
        }

        // Stage 3: contact officer walks to the window, cover officer to the rear corner on the other side.
        private void Approach(Ped me, Stop s, int now)
        {
            if (s.Conduct == Conduct.Gunpoint) return;
            if (s.Sub == 0)
            {
                if (s.Officer.IsInVehicle())
                {
                    if (now > s.Next)
                    {
                        Say(s, "(radio) Priority call: the patrol is leaving without citing you.", 5000);
                        EndStop("officer stayed seated", true, false);
                    }
                    else if (now - s.LastLeave > 5000) { s.LastLeave = now; s.Officer.Task.LeaveVehicle(s.Patrol, LeaveVehicleFlags.LeaveDoorOpen); }
                    return;
                }
                s.Sub = 1;
                s.Officer.Task.FollowNavMeshTo(Window(s), PedMoveBlendRatio.Walk, 20000, .4f, (FollowNavMeshFlags)0, 40000f);
                if (Alive(s.Partner) && !s.Partner.IsInVehicle())
                    s.Partner.Task.FollowNavMeshTo(s.Car.GetOffsetPosition(new Vector3(s.Passenger ? -1.7f : 1.7f, -2.4f, 0f)), PedMoveBlendRatio.Walk, 20000, .5f, (FollowNavMeshFlags)0, 40000f);
                return;
            }
            if (s.Officer.Position.DistanceTo(Window(s)) > 1.6f && now < s.Next) return;
            s.Officer.Task.TurnTo(me, 2000);
            if (Alive(s.Partner)) s.Partner.Task.TurnTo(me, -1);
            Function.Call(Hash.ROLL_DOWN_WINDOW, s.Car, s.Passenger ? 1 : 0);
            if (Rules.Night(Function.Call<int>(Hash.GET_CLOCK_HOURS))) Function.Call(Hash.SET_VEHICLE_INTERIORLIGHT, s.Car, true);
            Speak(s.Officer, "GENERIC_HI", false);
            Say(s, "Hello. " + Rules.AgencyName(s.Agency) + ". I am stopping you for " + Reason(s) + ". Licence, registration and insurance, please.", 7000);
            s.Stage = 4;
            s.Next = now + 7000;
        }

        // Stage 4: licence check through dispatch.
        private void Talk(Ped me, Stop s, int now)
        {
            if (now < s.Next || s.Conduct == Conduct.Gunpoint) return;
            if (Rules.IsSuspended(Rec(me), UtcNow))
            {
                Say(s, "Your licence is suspended (CVC 14601.1). Turn off the engine and step out of the vehicle: you are under arrest.", 8000);
                Escalate(me, s, Conduct.Arrest, new Obs(), false);
                return;
            }
            // Justice LS publishes your open warrant (stars, 0 = none): the records check finds it.
            object warrant = AppDomain.CurrentDomain.GetData("Justice.Warrant");
            if (warrant is int && (int)warrant > 0)
            {
                Say(s, "There is an arrest warrant in your name. Turn off the engine, step out slowly: you are under arrest.", 8000);
                Escalate(me, s, Conduct.Arrest, new Obs(), false);
                return;
            }
            Say(s, "Stay in the vehicle, I will be right back.", 4000);
            s.Officer.Task.FollowNavMeshTo(s.Patrol.GetOffsetPosition(new Vector3(-1.4f, .6f, 0f)), PedMoveBlendRatio.Walk, 20000, .5f, (FollowNavMeshFlags)0, 40000f);
            s.Stage = 5;
            s.Sub = 0;
            s.Next = now + 15000;
        }

        // Stage 5: writing the citation at his door.
        private void Write(Ped me, Stop s, int now)
        {
            if (s.Conduct == Conduct.Gunpoint) return;
            if (s.Sub == 0)
            {
                if (s.Officer.Position.DistanceTo(s.Patrol.GetOffsetPosition(new Vector3(-1.4f, .6f, 0f))) > 1.6f && now < s.Next) return;
                s.Sub = 1;
                s.Officer.Task.StartScenarioInPlace("CODE_HUMAN_MEDIC_TIME_OF_DEATH", 0, true);
                s.Next = now + Rules.WriteMs(rng.NextDouble());
                return;
            }
            if (now < s.Next) return;
            int pts = Rules.ActivePoints(Rec(me), UtcNow, expireHours);
            s.Warning = rng.NextDouble() < Rules.WarningChance(s.Off, s.Mph, s.Limit, !s.EverBad, pts);
            s.Officer.Task.ClearAll();
            s.Officer.Task.FollowNavMeshTo(Window(s), PedMoveBlendRatio.Walk, 20000, .4f, (FollowNavMeshFlags)0, 40000f);
            s.Stage = 6;
            s.Next = now + 18000;
        }

        // Stage 6: back at the window with the citation (or a warning).
        private void Deliver(Ped me, Stop s, int now)
        {
            if (s.Conduct == Conduct.Gunpoint) return;
            if (s.Officer.Position.DistanceTo(Window(s)) > 1.6f && now < s.Next) return;
            s.Officer.Task.TurnTo(me, 1500);
            if (s.Warning)
            {
                Say(s, "I am letting you go with a verbal warning. Ease off the gas, all right?", 7000);
                Log("STOP_WARNING");
            }
            else
            {
                int fine = Citation(me, s);
                Say(s, "Here is your citation: " + Rules.Label(s.Off) + " (" + Rules.Code(s.Off, s.Mph, s.Road) + "), $" + fine + ". Sign here: it is not an admission, only a promise to pay. The details will arrive on your phone.", 9000);
                s.Officer.Task.PlayAnimation("mp_common", "givetake1_a");
            }
            s.Stage = 7;
            s.Next = now + 8000;
        }

        // Stage 7: dismissal. From here you are free to go.
        private void Goodbye(Stop s, int now)
        {
            if (now < s.Next) return;
            Say(s, "You are free to go. Drive safely.", 4000);
            Speak(s.Officer, "GENERIC_BYE", false);
            s.Officer.Task.EnterVehicle(s.Patrol, VehicleSeat.Driver, 20000, 1f, EnterVehicleFlags.None);
            if (Alive(s.Partner)) s.Partner.Task.EnterVehicle(s.Patrol, VehicleSeat.Passenger, 20000, 1f, EnterVehicleFlags.None);
            Function.Call(Hash.ROLL_UP_WINDOW, s.Car, s.Passenger ? 1 : 0);
            Function.Call(Hash.SET_VEHICLE_INTERIORLIGHT, s.Car, false);
            s.Stage = 8;
            s.Next = now + 60000;
        }

        // Stage 8: they leave once back in the car and you are gone (or after a minute).
        private void Leave(Ped me, Stop s, int now)
        {
            bool seated = s.Officer.IsInVehicle(s.Patrol);
            if ((seated && Flat(me.Position, s.Patrol.Position) > 40f) || now > s.Next) EndStop("termine", true, false);
        }

        private int Citation(Ped me, Stop s)
        {
            Record r = Rec(me);
            r.Tickets++;
            int fine = Rules.CitationFine(s.Off, s.Mph, s.Limit, s.Road);
            string text = Rules.CitationText(s.Agency, s.Off, s.Mph, s.Limit, s.Road, fine, s.Street, Plate(s.Car), r.Tickets);
            long u = UtcNow;
            r.Notices.Add(new Notice
            {
                Id = "C" + r.Tickets.ToString("00000", Inv), Amount = fine, DeliverAt = u, DueAt = u + (long)(dueMin * TimeSpan.TicksPerMinute),
                Delivered = true, Text = text
            });
            Phone("Citation", text);
            AddPoints(me, r, Rules.Points(s.Off, s.Mph, false));
            dirty = true;
            Log("STOP_CITATION " + s.Off + " $" + fine);
            return fine;
        }

        // ------------------------------------------------------------------ hands on the wheel
        private void Watch(Ped me, Stop s, int now, float dt)
        {
            bool inCar = me.IsInVehicle(s.Car);
            Obs o = new Obs();
            o.OutOfCar = !inCar;
            o.OrderGiven = now - s.OrderAt > 6000;   // a few seconds to find the key
            o.EngineOn = s.Car.IsEngineRunning;
            o.Phone = Function.Call<bool>(Hash.IS_PED_RUNNING_MOBILE_PHONE_TASK, me);
            o.Shooting = me.IsShooting;
            o.WeaponOut = inCar ? Game.Player.IsAiming || o.Shooting : me.Weapons.Current.Hash != WeaponHash.Unarmed;
            o.AimingAtCop = Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player, s.Officer)
                         || (Alive(s.Partner) && Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING_AT_ENTITY, Game.Player, s.Partner));
            o.MovedM = Flat(s.Car.Position, s.StopPos);
            o.SpeedKmh = s.Car.Speed * 3.6f;
            if (Rules.Bad(o)) { s.Bad += dt; s.Calm = 0f; s.EverBad = true; }
            else { s.Calm += dt; s.Bad = 0f; }

            Conduct next = Rules.Judge(s.Conduct, o, s.Bad, s.Calm);
            if (next == s.Conduct)
            {
                if (next != Conduct.Calm && Rules.Bad(o) && now - s.LastOrder > 5000) { s.LastOrder = now; Say(s, Rules.Order(o), 4500); }
                return;
            }
            if (next == Conduct.Arrest || next == Conduct.Fled || next == Conduct.Assault) { Escalate(me, s, next, o, true); return; }
            Say(s, Rules.Transition(s.Conduct, next, o), 6000);
            s.LastOrder = now;
            Conduct before = s.Conduct;
            s.Conduct = next;
            Log("STOP_CONDUCT " + before + " -> " + next);
            if (next == Conduct.Gunpoint)
            {
                Aim(s.Officer, me);
                Aim(s.Partner, me);
                Speak(s.Officer, "DRAW_GUN", true);
            }
            else if (before == Conduct.Gunpoint && next == Conduct.Calm) Resume(me, s, now);
        }

        private static void Aim(Ped cop, Ped me)
        {
            if (!Alive(cop)) return;
            if (cop.IsInVehicle()) cop.Task.LeaveVehicle(LeaveVehicleFlags.DontWaitForVehicleToStop);
            Function.Call(Hash.TASK_AIM_GUN_AT_ENTITY, cop, me, -1, false);
        }

        // Weapons down: back to what each officer was doing.
        private void Resume(Ped me, Stop s, int now)
        {
            s.Officer.Task.ClearAll();
            if (Alive(s.Partner)) { s.Partner.Task.ClearAll(); s.Partner.Task.TurnTo(me, -1); }
            switch (s.Stage)
            {
                case 3: s.Sub = 0; s.Next = now + 25000; break;
                case 4: s.Next = now + 4000; break;
                case 5: s.Sub = 0; s.Next = now + 15000; s.Officer.Task.FollowNavMeshTo(s.Patrol.GetOffsetPosition(new Vector3(-1.4f, .6f, 0f)), PedMoveBlendRatio.Walk, 20000, .5f, (FollowNavMeshFlags)0, 40000f); break;
                case 6: s.Next = now + 18000; s.Officer.Task.FollowNavMeshTo(Window(s), PedMoveBlendRatio.Walk, 20000, .4f, (FollowNavMeshFlags)0, 40000f); break;
            }
        }

        // The stop is over: the police AI (and Tactical Pursuit) take it from here.
        // say = false when the caller already announced why (stolen plate, suspended licence).
        private void Escalate(Ped me, Stop s, Conduct c, Obs o, bool say)
        {
            string msg = Rules.Transition(s.Conduct, c, o);
            if (say && msg.Length > 0) Say(s, msg, 7000);
            s.Conduct = c;
            if (c == Conduct.Assault)
                foreach (Ped cop in new[] { s.Officer, s.Partner })
                    if (Alive(cop)) Function.Call(Hash.TASK_COMBAT_PED, cop, me, 0, 16);
            if (c == Conduct.Arrest) { Aim(s.Officer, me); Aim(s.Partner, me); }
            if (c == Conduct.Fled) Function.Call(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, s.Patrol, false);
            int w = Rules.WantedFor(c);
            Log("STOP_ESCALATE " + c + " wanted=" + w);
            EndStop(c.ToString(), false, true);
            if (w > 0)
            {
                Game.Player.Wanted.SetWantedLevel(w, false);
                Game.Player.Wanted.ApplyWantedLevelChangeNow(false);
            }
        }

        private void EndStop(string why, bool ok, bool keepTasks)
        {
            Stop s = stop;
            stop = null;
            lastStopEnd = Game.GameTime;
            if (s == null) return;
            try
            {
                if (s.Car != null && s.Car.Exists() && ok) Function.Call(Hash.SET_VEHICLE_INTERIORLIGHT, s.Car, false);
                bool trapCar = IsTrap(s.Patrol);
                foreach (Ped cop in new[] { s.Officer, s.Partner })
                {
                    if (cop == null || !cop.Exists()) continue;
                    cop.BlockPermanentEvents = false;
                    if (!keepTasks && !cop.IsDead && Alive(s.Patrol))
                    {
                        if (cop.IsInVehicle(s.Patrol)) { if (Same(s.Patrol.Driver, cop)) Function.Call(Hash.TASK_VEHICLE_DRIVE_WANDER, cop, s.Patrol, 14f, 786603); }
                        else cop.Task.EnterVehicle(s.Patrol, Same(cop, s.Officer) ? VehicleSeat.Driver : VehicleSeat.Passenger, 20000, 1f, EnterVehicleFlags.None);
                    }
                    if (!(trapCar && Same(cop, trap.Officer))) cop.MarkAsNoLongerNeeded();
                }
                if (Alive(s.Patrol))
                {
                    if (!keepTasks) Function.Call(Hash.SET_VEHICLE_SIREN, s.Patrol, false);
                    if (!trapCar) s.Patrol.MarkAsNoLongerNeeded();
                }
            }
            catch (Exception ex) { Log("ENDSTOP_ERROR " + ex.Message); }
            Log("STOP_END " + why);
        }

        private static void Spotlight(Stop s)
        {
            Vector3 from = s.Patrol.GetOffsetPosition(new Vector3(-.9f, .9f, .9f));
            Vector3 d = s.Car.Position + new Vector3(0f, 0f, .6f) - from;
            d.Normalize();
            Function.Call(Hash.DRAW_SPOT_LIGHT, from.X, from.Y, from.Z, d.X, d.Y, d.Z, 255, 255, 255, 45f, 12f, 0f, 9f, 1f);
        }

        // ------------------------------------------------------------------ radar traps
        // A patrol parked on the shoulder ahead, radar on, facing the traffic.
        private void TrapTick(Ped me, Vehicle v, int now)
        {
            if (trap != null)
            {
                bool busy = stop != null && Same(stop.Patrol, trap.Car);
                if (!Alive(trap.Car) || !Alive(trap.Officer)) { DropTrap(); return; }
                float d = Flat(me.Position, trap.Car.Position);
                if (!busy && (d > 450f || (now - trap.Since > 480000 && d > 200f))) DropTrap();
                return;
            }
            if (!trapsOn || !stopsOn || stop != null || v == null || !v.Exists() || v.Speed < 8f || Blocked(me)) return;
            if (!Rules.Roll(trapsPerHour, 30, rng.NextDouble())) return;
            Vector3 ahead = v.Position + v.ForwardVector * 320f;
            if (!Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, ahead.X, ahead.Y, ahead.Z, outNode, outW, 1, 3f, 0)) return;
            Vector3 node = outNode.GetResult<Vector3>();
            if (Flat(node, v.Position) < 220f) return;
            Vector3 spot = Function.Call<bool>(Hash.GET_POSITION_BY_SIDE_OF_ROAD, node.X, node.Y, node.Z, 1, outSide) ? outSide.GetResult<Vector3>() : node;
            RoadKind k = Rules.Classify(World.GetStreetName(node));
            Agency a = Rules.TrapAgency(Zone(node), k);
            Model cm = new Model(Rules.TrapCar(a)), pm = new Model(Rules.TrapOfficer(a));
            if (!cm.Request(1000) || !pm.Request(1000)) { cm.MarkAsNoLongerNeeded(); pm.MarkAsNoLongerNeeded(); return; }
            Vehicle car = Vehicle.Create(cm, spot, v.Heading + 180f);   // facing the oncoming traffic: front radar antenna on you
            Ped cop = car != null && car.Exists() ? Ped.Create(pm, spot + new Vector3(0f, 0f, 2f), 0f) : null;
            cm.MarkAsNoLongerNeeded();
            pm.MarkAsNoLongerNeeded();
            if (car == null || cop == null || !cop.Exists())
            {
                if (car != null && car.Exists()) car.Delete();
                return;
            }
            cop.SetIntoVehicle(car, VehicleSeat.Driver);
            car.IsPersistent = true;
            cop.IsPersistent = true;
            car.IsEngineRunning = true;
            trap = new Trap { Car = car, Officer = cop, Since = now };
            Log("TRAP " + a + " " + World.GetStreetName(node) + " (" + k + ")");
        }

        private void DropTrap()
        {
            Trap t = trap;
            trap = null;
            if (t == null) return;
            if (t.Officer != null && t.Officer.Exists()) t.Officer.Delete();
            if (t.Car != null && t.Car.Exists()) t.Car.Delete();
        }
    }
}
