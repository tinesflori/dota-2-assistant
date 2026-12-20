using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    public class GsiItem
    {
        public int Id;
        public string Key = "";
        public string RawName = "";
        public string Slot = "";
        public int Charges;
        public int Count;
        public int Order;
    }

    /// <summary>Способность героя из блока abilities GSI (кд, заряды, уровень).</summary>
    public class GsiAbility
    {
        public string Slot = "";
        public string Name = "";
        public int Level;
        public bool CanCast;
        public bool Passive;
        public bool AbilityActive;
        public double Cooldown;
        public int Charges;
        public int MaxCharges;
        public bool Ultimate;
        public int Order;
    }

    /// <summary>Снимок состояния игры, полученный от Dota 2 через официальный Game State Integration.</summary>
    public class GsiState
    {
        public DateTime ReceivedAt = DateTime.Now;
        public long Sequence;
        public int AppId;
        public string PlayerName = "";
        public string AccountId = "";
        public bool HeroAlive = true;
        public int RespawnSeconds = 0;
        public string Activity = "";
        public string TeamName = "";
        public string GameState = "";
        public string MatchId = "";
        public string HeroNpcName = "";
        public int HeroId;
        public int HeroLevel;
        public int HeroHealth;
        public int HeroMaxHealth;
        public int HeroMana;
        public int HeroMaxMana;
        public int Kills;
        public int Deaths;
        public int Assists;
        public int LastHits;
        public int Denies;
        public int Gold;
        public int Gpm;
        public int Xpm;
        public int ClockTime;
        public int GameTime;
        public int RadiantScore;
        public int DireScore;
        /// <summary>Команда-победитель из GSI (map.win_team): "radiant" / "dire" после конца матча.</summary>
        public string WinnerTeam = "";
        public bool Paused;
        public bool IsDay;
        public List<GsiItem> Items = new List<GsiItem>();
        public List<GsiAbility> Abilities = new List<GsiAbility>();
        public List<int> DraftTeam2 = new List<int>();
        public List<int> DraftTeam3 = new List<int>();

        public bool IsPlaying { get { return Activity == "playing"; } }
        public bool InGame { get { return Activity == "playing" && ClockTime >= 0 && HeroId > 0 && !IsMenuState; } }
        public bool IsMenuState
        {
            get
            {
                return GameState == "DOTA_GAMERULES_STATE_INIT" || GameState == "DOTA_GAMERULES_STATE_HERO_SELECTION" ||
                       GameState == "DOTA_GAMERULES_STATE_STRATEGY_TIME" || GameState == "DOTA_GAMERULES_STATE_WAIT_FOR_PLAYERS_TO_LOAD" ||
                       GameState == "DOTA_GAMERULES_STATE_CUSTOM_GAME_SETUP";
            }
        }
        public bool IsMainMenu { get { return Activity == "menu" || GameState == "DOTA_GAMERULES_STATE_MAIN_MENU" || GameState.Length == 0; } }
    }

    /// <summary>
    /// Локальный HTTP-приёмник для Dota 2 GSI (порт 59231, только 127.0.0.1).
    /// Dota 2 сама присылает сюда JSON с героем, предметами, золотом и таймером игры.
    /// </summary>
    public class GsiServer : IDisposable
    {
        public const int DefaultPort = 59231;
        private const int MaxRecentStates = 64;
        private TcpListener _listener;
        private Thread _thread;
        private volatile bool _running = false;
        private volatile GsiState _current = null;
        private long _seq = 0;
        private long _messages = 0;
        private readonly List<GsiState> _recent = new List<GsiState>();
        private readonly object _lock = new object();

        public int Port { get; private set; }
        public string StartError = "";
        public GsiState Current { get { return _current; } }
        public long MessageCount { get { return Interlocked.Read(ref _messages); } }
        public bool Running { get { return _running; } }

        public GsiServer(int port)
        {
            Port = port;
        }

        public void Start()
        {
            StartError = "";
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, Port);
                _listener.Start();
                _running = true;
                _thread = new Thread(AcceptLoop);
                _thread.IsBackground = true;
                _thread.Name = "GsiServer";
                _thread.Start();
            }
            catch (Exception ex)
            {
                _running = false;
                StartError = ex.Message;
            }
        }

        public void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
        }

        public void Dispose()
        {
            Stop();
        }

        /// <summary>Содержимое конфига gamestate_integration для Dota 2.</summary>
        public static string BuildConfig(int port)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("\"Dota 2 Integration Configuration\"");
            sb.AppendLine("{");
            sb.AppendLine("    \"uri\"       \"http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/\"");
            sb.AppendLine("    \"timeout\"   \"5.0\"");
            sb.AppendLine("    \"buffer\"    \"0.1\"");
            sb.AppendLine("    \"throttle\"  \"0.2\"");
            sb.AppendLine("    \"heartbeat\" \"5.0\"");
            sb.AppendLine("    \"data\"");
            sb.AppendLine("    {");
            sb.AppendLine("        \"provider\"      \"1\"");
            sb.AppendLine("        \"map\"           \"1\"");
            sb.AppendLine("        \"player\"        \"1\"");
            sb.AppendLine("        \"hero\"          \"1\"");
            sb.AppendLine("        \"abilities\"     \"1\"");
            sb.AppendLine("        \"items\"         \"1\"");
            sb.AppendLine("        \"draft\"         \"1\"");
            sb.AppendLine("        \"wearables\"     \"0\"");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(50);
                    continue;
                }
                try { HandleClient(client); }
                catch { }
                finally { try { client.Close(); } catch { } }
            }
        }

        private static int FindHeaderEnd(byte[] data)
        {
            for (int i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            }
            return -1;
        }

        private void HandleClient(TcpClient client)
        {
            client.ReceiveTimeout = 4000;
            client.SendTimeout = 4000;
            NetworkStream ns = client.GetStream();
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[8192];
            int headerEnd = -1;
            while (headerEnd < 0)
            {
                int n = ns.Read(buf, 0, buf.Length);
                if (n <= 0) return;
                ms.Write(buf, 0, n);
                if (ms.Length > 512 * 1024) return;
                headerEnd = FindHeaderEnd(ms.ToArray());
            }
            byte[] all = ms.ToArray();
            string headers = Encoding.ASCII.GetString(all, 0, headerEnd);
            int contentLength = 0;
            Match m = Regex.Match(headers, "Content-Length:\\s*(\\d+)", RegexOptions.IgnoreCase);
            if (m.Success) int.TryParse(m.Groups[1].Value, out contentLength);
            if (contentLength <= 0 || contentLength > 8 * 1024 * 1024)
            {
                Respond(ns, "ok");
                return;
            }
            MemoryStream body = new MemoryStream();
            int bodyStart = headerEnd + 4;
            if (all.Length > bodyStart) body.Write(all, bodyStart, all.Length - bodyStart);
            while (body.Length < contentLength)
            {
                int need = (int)Math.Min(buf.Length, contentLength - body.Length);
                int n = ns.Read(buf, 0, need);
                if (n <= 0) break;
                body.Write(buf, 0, n);
            }
            byte[] bodyBytes = body.ToArray();
            if (bodyBytes.Length > contentLength)
            {
                byte[] trimmed = new byte[contentLength];
                Array.Copy(bodyBytes, trimmed, contentLength);
                bodyBytes = trimmed;
            }
            string json = Encoding.UTF8.GetString(bodyBytes);
            GsiState st = Parse(json);
            if (st != null)
            {
                lock (_lock)
                {
                    _seq++;
                    st.Sequence = _seq;
                    _current = st;
                    // Короткая история состояний: нужна, чтобы не пропустить быстрое применение
                    // способностей (например, касты/смены слотов Invoker между тиками UI).
                    _recent.Add(st);
                    if (_recent.Count > MaxRecentStates) _recent.RemoveAt(0);
                }
                Interlocked.Increment(ref _messages);
            }
            Respond(ns, "ok");
        }

        /// <summary>Состояния GSI с Sequence больше указанного (в порядке поступления, не больше 64 последних).</summary>
        public List<GsiState> GetStatesAfter(long afterSequence)
        {
            List<GsiState> res = new List<GsiState>();
            lock (_lock)
            {
                for (int i = 0; i < _recent.Count; i++)
                {
                    GsiState s = _recent[i];
                    if (s != null && s.Sequence > afterSequence) res.Add(s);
                }
            }
            return res;
        }

        private static void Respond(NetworkStream ns, string text)
        {
            try
            {
                byte[] payload = Encoding.ASCII.GetBytes(text ?? "");
                string head = "HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: " + payload.Length +
                              "\r\nConnection: close\r\n\r\n";
                byte[] hb = Encoding.ASCII.GetBytes(head);
                ns.Write(hb, 0, hb.Length);
                ns.Write(payload, 0, payload.Length);
                ns.Flush();
            }
            catch { }
        }

        // ============================ РАЗБОР JSON ОТ DOTA 2 ============================

        public static GsiState Parse(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Trim().Length == 0) return null;
            Dictionary<string, object> root;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 8 * 1024 * 1024;
                root = ser.DeserializeObject(json) as Dictionary<string, object>;
            }
            catch { return null; }
            if (root == null) return null;

            GsiState st = new GsiState();
            Dictionary<string, object> provider = Dict(root, "provider");
            st.AppId = I(provider, "appid");
            if (st.AppId != 0 && st.AppId != 570) return null;

            Dictionary<string, object> map = Dict(root, "map");
            if (map != null)
            {
                st.MatchId = S(map, "matchid");
                st.ClockTime = I(map, "clock_time");
                st.GameTime = I(map, "game_time");
                st.GameState = S(map, "game_state");
                st.Paused = B(map, "paused");
                st.IsDay = B(map, "daytime");
                st.RadiantScore = I(map, "radiant_score");
                st.DireScore = I(map, "dire_score");
                st.WinnerTeam = S(map, "win_team");
            }

            Dictionary<string, object> player = Dict(root, "player");
            if (player != null)
            {
                st.PlayerName = S(player, "name");
                st.AccountId = S(player, "accountid");
                st.Activity = S(player, "activity");
                st.TeamName = S(player, "team_name");
                st.Kills = I(player, "kills");
                st.Deaths = I(player, "deaths");
                st.Assists = I(player, "assists");
                st.LastHits = I(player, "last_hits");
                st.Denies = I(player, "denies");
                st.Gold = I(player, "gold");
                st.Gpm = I(player, "gpm");
                st.Xpm = I(player, "xpm");
            }

            Dictionary<string, object> hero = Dict(root, "hero");
            if (hero != null)
            {
                st.HeroId = I(hero, "id");
                st.HeroNpcName = S(hero, "name");
                if (hero.ContainsKey("alive")) st.HeroAlive = B(hero, "alive");
                st.RespawnSeconds = I(hero, "respawn_seconds");
                st.HeroLevel = I(hero, "level");
                st.HeroHealth = I(hero, "health");
                st.HeroMaxHealth = I(hero, "max_health");
                st.HeroMana = I(hero, "mana");
                st.HeroMaxMana = I(hero, "max_mana");
            }

            Dictionary<string, object> items = Dict(root, "items");
            if (items != null)
            {
                foreach (KeyValuePair<string, object> kv in items)
                {
                    string key = kv.Key;
                    int order;
                    string slotLabel;
                    if (!ClassifySlot(key, out order, out slotLabel)) continue;
                    Dictionary<string, object> it = kv.Value as Dictionary<string, object>;
                    if (it == null) continue;
                    int id = I(it, "id");
                    if (id <= 0) continue;
                    GsiItem gi = new GsiItem();
                    gi.Id = id;
                    gi.RawName = S(it, "name");
                    gi.Key = gi.RawName.StartsWith("item_") ? gi.RawName.Substring(5) : gi.RawName;
                    gi.Slot = slotLabel;
                    gi.Order = order;
                    gi.Charges = I(it, "charges");
                    gi.Count = I(it, "count");
                    st.Items.Add(gi);
                }
                st.Items.Sort(delegate(GsiItem a, GsiItem b) { return a.Order.CompareTo(b.Order); });
            }

            Dictionary<string, object> abilities = Dict(root, "abilities");
            if (abilities != null)
            {
                List<GsiAbility> abs = new List<GsiAbility>();
                foreach (KeyValuePair<string, object> kv in abilities)
                {
                    Match am = Regex.Match(kv.Key, "^ability(\\d+)$");
                    if (!am.Success) continue;
                    Dictionary<string, object> ad = kv.Value as Dictionary<string, object>;
                    if (ad == null) continue;
                    GsiAbility ab = new GsiAbility();
                    ab.Slot = kv.Key;
                    int ord;
                    int.TryParse(am.Groups[1].Value, out ord);
                    ab.Order = ord;
                    ab.Name = S(ad, "name");
                    if (ab.Name.Length == 0) continue;
                    ab.Level = I(ad, "level");
                    ab.CanCast = B(ad, "can_cast");
                    ab.Passive = B(ad, "passive");
                    ab.AbilityActive = B(ad, "ability_active");
                    ab.Cooldown = Dbl(ad, "cooldown");
                    ab.Charges = I(ad, "charges");
                    ab.MaxCharges = I(ad, "max_charges");
                    ab.Ultimate = B(ad, "ultimate");
                    abs.Add(ab);
                }
                abs.Sort(delegate(GsiAbility a, GsiAbility b) { return a.Order.CompareTo(b.Order); });
                st.Abilities = abs;
            }

            Dictionary<string, object> draft = Dict(root, "draft");
            if (draft != null)
            {
                ParseDraftTeam(Dict(draft, "team2"), st.DraftTeam2);
                ParseDraftTeam(Dict(draft, "team3"), st.DraftTeam3);
            }
            return st;
        }

        private static void ParseDraftTeam(Dictionary<string, object> team, List<int> picks)
        {
            if (team == null) return;
            foreach (KeyValuePair<string, object> kv in team)
            {
                if (!Regex.IsMatch(kv.Key, "^pick\\d+_id$")) continue;
                int id = 0;
                try { if (kv.Value != null) id = Convert.ToInt32(kv.Value, CultureInfo.InvariantCulture); } catch { }
                if (id > 0 && !picks.Contains(id)) picks.Add(id);
            }
        }

        private static bool ClassifySlot(string key, out int order, out string label)
        {
            order = 99;
            label = "";
            Match m = Regex.Match(key, "^slot(\\d+)$");
            if (m.Success)
            {
                int n = int.Parse(m.Groups[1].Value);
                order = n;
                if (n <= 5) label = "Слот " + (n + 1);
                else label = "Рюкзак " + (n - 5);
                return true;
            }
            m = Regex.Match(key, "^stash(\\d+)$");
            if (m.Success)
            {
                int n = int.Parse(m.Groups[1].Value);
                order = 30 + n;
                label = "Тайник " + (n + 1);
                return true;
            }
            if (key == "teleport0") { order = 20; label = "Телепорт"; return true; }
            if (key == "neutral0") { order = 21; label = "Нейтральный"; return true; }
            return false;
        }

        private static Dictionary<string, object> Dict(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object o;
            if (d.TryGetValue(key, out o)) return o as Dictionary<string, object>;
            return null;
        }

        private static string S(Dictionary<string, object> d, string key)
        {
            if (d == null) return "";
            object o;
            if (d.TryGetValue(key, out o) && o != null) return o.ToString();
            return "";
        }

        private static int I(Dictionary<string, object> d, string key)
        {
            if (d == null) return 0;
            object o;
            if (d.TryGetValue(key, out o) && o != null)
            {
                try { return Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { }
            }
            return 0;
        }

        private static double Dbl(Dictionary<string, object> d, string key)
        {
            if (d == null) return 0;
            object o;
            if (d.TryGetValue(key, out o) && o != null)
            {
                try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { }
            }
            return 0;
        }

        private static bool B(Dictionary<string, object> d, string key)
        {
            if (d == null) return false;
            object o;
            if (d.TryGetValue(key, out o) && o != null)
            {
                try { return Convert.ToBoolean(o, CultureInfo.InvariantCulture); } catch { }
            }
            return false;
        }
    }
}
