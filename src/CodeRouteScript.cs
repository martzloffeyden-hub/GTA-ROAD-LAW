using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Graphics;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace CodeRoute
{
    // ROAD LAW LS: a red light, wrong-way driving or speeding seen by a patrol or a camera
    // -> violation notice on the phone, or a traffic stop (engine off, hands on the wheel, otherwise held at gunpoint).
    // Nothing restricts the player: these are consequences, and only when a witness (officer or camera) caught him.
    public sealed partial class LawScript : Script
    {
        private const string IniPath = @"scripts\CodeRoute.ini";
        private const string LogPath = @"scripts\CodeRoute.log";
        private const string SavePath = @"scripts\CodeRoute.dossier";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly Random rng = new Random();

        // ---- config
        private bool enabled = true, stopsOn = true, trapsOn = true, redCamsOn = true, speedCamsOn = true, hwyCamsOn = true, camProps = true, pointsOn = true;
        private float strictness = 1f, trapsPerHour = 2f, cooldownMin = 4f, mailMin = 6f, dueMin = 10f, expireHours = 24f, suspendHours = 6f, camDensity = .006f;
        private int suspendAt = 4;
        private Keys engineKey = Keys.J;

        // ---- driving records (one per character), saved to scripts\CodeRoute.dossier
        private List<Record> records = new List<Record>();
        private bool dirty;
        private int nextMail, nextSave;
        private readonly int michael, franklin, trevor;

        public LawScript()
        {
            michael = new Model("player_zero").Hash;
            franklin = new Model("player_one").Hash;
            trevor = new Model("player_two").Hash;
            LoadConfig();
            Load();
            InitWorld();
            Tick += OnTick;
            KeyDown += OnKeyDown;
            Aborted += (s, e) => Shutdown();
            Log("INIT CodeRoute 1.0 stops=" + stopsOn + " traps=" + trapsOn + " redCams=" + redCamsOn + " speedCams=" + speedCamsOn + " hwyCams=" + hwyCamsOn + " records=" + records.Count);
        }

        private void LoadConfig()
        {
            try
            {
                ScriptSettings c = ScriptSettings.Load(IniPath);
                enabled = c.GetValue("General", "Enabled", true);
                strictness = Rules.Clamp(c.GetValue<float>("General", "Strictness", 1f, Inv), 0f, 3f);
                stopsOn = c.GetValue("Police", "TrafficStops", true);
                trapsOn = c.GetValue("Police", "SpeedTraps", true);
                trapsPerHour = Rules.Clamp(c.GetValue<float>("Police", "TrapsPerHour", 2f, Inv), 0f, 20f);
                cooldownMin = Rules.Clamp(c.GetValue<float>("Police", "MinutesBetweenStops", 4f, Inv), 0f, 60f);
                redCamsOn = c.GetValue("Cameras", "RedLightCameras", true);
                speedCamsOn = c.GetValue("Cameras", "SpeedCameras", true);
                hwyCamsOn = c.GetValue("Cameras", "HighwayCameras", true);
                camProps = c.GetValue("Cameras", "ShowCameras", true);
                camDensity = Rules.Clamp(c.GetValue<float>("Cameras", "SpeedCameraDensity", .006f, Inv), 0f, .1f);
                mailMin = Rules.Clamp(c.GetValue<float>("Fines", "MailDelayMinutes", 6f, Inv), 0f, 240f);
                dueMin = Rules.Clamp(c.GetValue<float>("Fines", "DebitAfterMinutes", 10f, Inv), 0f, 1440f);
                pointsOn = c.GetValue("Fines", "LicencePoints", true);
                suspendAt = Math.Max(0, c.GetValue("Fines", "SuspendAtPoints", 4));
                expireHours = Rules.Clamp(c.GetValue<float>("Fines", "PointsLastHours", 24f, Inv), .1f, 10000f);
                suspendHours = Rules.Clamp(c.GetValue<float>("Fines", "SuspensionHours", 6f, Inv), .1f, 10000f);
                Keys k;
                if (Enum.TryParse(c.GetValue("Keys", "EngineOnOff", "J"), true, out k)) engineKey = k;
            }
            catch (Exception ex) { Log("CONFIG_ERROR " + ex.Message); }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (!enabled) return;
            Ped me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            int now = Game.GameTime;
            if (stop != null)
            {
                // A stop that throws is ended, so it can never freeze detection, mail and saving.
                try { StopTick(me, now); }
                catch (Exception ex) { Log("STOP_ERROR " + ex.GetType().Name + " " + ex.Message); EndStop("error", false, false); }
            }
            try
            {
                DrawFlashes(now);
                Vehicle v = me.CurrentVehicle;
                bool driving = v != null && v.Exists() && Same(v.Driver, me);
                if (!Blocked(me) && driving && Enforceable(v, me)) DetectTick(me, v, now);
                else ResetDetect();
                if (now >= nextCamScan) { nextCamScan = now + 1000; CamerasTick(me, driving, now); }
                if (now >= nextTrap) { nextTrap = now + 30000; TrapTick(me, v, now); }
                if (now >= nextMail) { nextMail = now + 4000; MailTick(me); }
                if (dirty && now >= nextSave) { nextSave = now + 3000; Save(); }
            }
            catch (Exception ex)
            {
                Log("TICK_ERROR " + ex.GetType().Name + " " + ex.Message + " @ " + ex.StackTrace);
                nextCamScan = now + 3000; nextTrap = now + 30000; nextMail = now + 4000;
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!enabled || stop == null || e.KeyCode != engineKey || e.Control || e.Shift || e.Alt) return;
            Ped me = Game.Player.Character;
            Vehicle v = me.CurrentVehicle;
            if (v == null || !v.Exists() || !Same(v.Driver, me)) return;
            bool on = v.IsEngineRunning;
            // disableAutoStart = false: pressing the accelerator still restarts the engine (the officer will notice).
            Function.Call(Hash.SET_VEHICLE_ENGINE_ON, v, !on, true, false);
            GTA.UI.Screen.ShowSubtitle(on ? "Engine off." : "You restart the engine...", 1500);
        }

        // =================================================================== when the law looks away
        private bool Blocked(Ped me)
        {
            if (me.IsDead || Game.IsMissionActive || Game.Player.Wanted.WantedLevel > 0) return true;
            if (me.PedType == PedType.Cop) return true;   // LSPDFR: you are the police
            object duty = AppDomain.CurrentDomain.GetData("RageBridge.OnDuty");
            if (duty is bool && (bool)duty) return true;  // Rage Bridge V: on duty in story mode, you are the police
            if (Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) || Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS)) return true;
            object phase = AppDomain.CurrentDomain.GetData("TacticalPursuit.Phase");
            return phase is int && (int)phase != 0;
        }

        private static bool Enforceable(Vehicle v, Ped me)
        {
            VehicleClass k = v.ClassType;
            if (k == VehicleClass.Cycles || k == VehicleClass.Boats || k == VehicleClass.Helicopters || k == VehicleClass.Planes || k == VehicleClass.Trains) return false;
            // CVC 21055: an emergency vehicle running its siren is exempt.
            return !(k == VehicleClass.Emergency && v.IsSirenActive);
        }

        // =================================================================== records, mail and bank debits
        private string Who(Ped me)
        {
            int h = me.Model.Hash;
            return h == michael ? "Michael" : h == franklin ? "Franklin" : h == trevor ? "Trevor" : "Autre";
        }

        private Record Rec(Ped me)
        {
            string w = Who(me);
            foreach (Record r in records) if (r.Who == w) return r;
            Record n = new Record { Who = w };
            records.Add(n);
            return n;
        }

        private static long UtcNow { get { return DateTime.UtcNow.Ticks; } }

        // Mail reaches the character you play (each one has his own address and Maze Bank account).
        private void MailTick(Ped me)
        {
            long now = UtcNow;
            Record r = Rec(me);
            for (int i = 0; i < r.Notices.Count; i++)
            {
                Notice n = r.Notices[i];
                if (!n.Delivered)
                {
                    if (now < n.DeliverAt) continue;
                    n.Delivered = true;
                    dirty = true;
                    Phone("Traffic violation notice", n.Text);
                    if (n.Id.StartsWith("R")) AddPoints(me, r, 1);   // red-light camera: a moving violation, 1 point
                    return;                                          // one message at a time
                }
                if (now < n.DueAt) continue;
                int cash = Game.Player.Money;
                if (cash >= n.Amount)
                {
                    // The dossier records the payment before the money moves: a crash can never charge twice.
                    r.Notices.RemoveAt(i);
                    if (!Save()) { r.Notices.Insert(i, n); return; }
                    Game.Player.Money = cash - n.Amount;
                    Post("CHAR_BANK_MAZE", "Maze Bank", "Debit", "-$" + n.Amount + ": fine " + n.Id + " settled with the Los Santos court.", false, FeedTextIcon.Cash);
                    Log("PAID " + r.Who + " " + n.Id + " $" + n.Amount);
                    return;
                }
                else
                {
                    n.DueAt = now + TimeSpan.TicksPerMinute * 10;
                    Post("CHAR_BANK_MAZE", "Maze Bank", "Debit declined", "Insufficient balance for fine " + n.Id + " ($" + n.Amount + "). Retrying in 10 min.", true, FeedTextIcon.Cash);
                }
                dirty = true;
                return;
            }
        }

        private void Phone(string subject, string text)
        {
            Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "Text_Arrive_Tone", "Phone_SoundSet_Default", true);
            Post("CHAR_CALL911", "Los Santos Court", subject, text.Replace("\n", "~n~"), true, FeedTextIcon.Message);
        }

        // Phone-style feed message with a contact picture (the texture dictionary is streamed first).
        private static void Post(string dict, string sender, string subject, string text, bool flash, FeedTextIcon icon)
        {
            Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, dict, false);
            Notification.PostMessageText(text, new TextureAsset(dict, dict), flash, icon, sender, subject);
        }

        private void AddPoints(Ped me, Record r, int n)
        {
            if (!pointsOn || n <= 0) return;
            dirty = true;
            if (!Rules.AddPoints(r, n, UtcNow, expireHours, suspendAt, suspendHours)) return;
            Post("CHAR_DEFAULT", "DMV", "Licence suspended", suspendAt + " points: licence of " + r.Who + " suspended for " + suspendHours.ToString("0.#", Inv) + " h (CVC 12810.5). A stop during the suspension means arrest (CVC 14601.1).", true, FeedTextIcon.Email);
            Log("SUSPENDED " + r.Who);
        }

        private void Load()
        {
            try { if (File.Exists(SavePath)) records = Rules.Parse(File.ReadAllText(SavePath)); }
            catch (Exception ex)
            {
                // Unreadable dossier: keep a copy before the next save replaces it.
                Log("LOAD_ERROR " + ex.Message);
                try { File.Copy(SavePath, SavePath + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv), true); } catch { }
            }
        }

        private bool Save()
        {
            try
            {
                string tmp = SavePath + ".tmp";
                File.WriteAllText(tmp, Rules.Serialize(records));
                if (File.Exists(SavePath)) File.Replace(tmp, SavePath, null); else File.Move(tmp, SavePath);
                dirty = false;
                return true;
            }
            catch (Exception ex) { Log("SAVE_ERROR " + ex.Message); return false; }
        }

        private void Shutdown()
        {
            try
            {
                if (stop != null) EndStop("script stopped", true, false);
                ClearCams();
                DropTrap();
                if (dirty) Save();
                Log("SHUTDOWN");
            }
            catch { }
        }

        // =================================================================== small helpers
        private static bool Same(Entity a, Entity b) { return a != null && b != null && a.Handle == b.Handle; }
        private static bool Alive(Entity e) { return e != null && e.Exists() && !e.IsDead; }

        private static float Flat(Vector3 a, Vector3 b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }

        private static string Zone(Vector3 p) { return Function.Call<string>(Hash.GET_NAME_OF_ZONE, p.X, p.Y, p.Z); }

        private static string Plate(Vehicle v) { return Function.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, v); }

        private static string Clock()
        {
            return Function.Call<int>(Hash.GET_CLOCK_HOURS).ToString("00", Inv) + ":" + Function.Call<int>(Hash.GET_CLOCK_MINUTES).ToString("00", Inv);
        }

        private static void Log(string line)
        {
            try
            {
                FileInfo fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 1024 * 1024) File.Delete(LogPath);
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss", Inv) + " " + line + Environment.NewLine);
            }
            catch { }
        }
    }
}
